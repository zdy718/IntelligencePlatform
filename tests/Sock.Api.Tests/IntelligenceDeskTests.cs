using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sock.Infrastructure.Data;

namespace Sock.Api.Tests;

/// <summary>Milestone 5: temporal graph, room map, corrections, case replay and revision history.</summary>
[Collection("api")]
public sealed class IntelligenceDeskTests(ApiFixture fx, Xunit.Abstractions.ITestOutputHelper output)
{
    static readonly string[] All6 = ["S011", "S012", "S027", "S028", "S041", "S042"];

    /// <summary>Times in the recent past, so every occurrence precedes the moment it is entered.</summary>
    sealed class Clock
    {
        readonly DateTimeOffset _base = DateTimeOffset.UtcNow.AddHours(-5);
        public DateTimeOffset T(int minutes) => _base.AddMinutes(minutes);
    }

    static string Q(DateTimeOffset t) => Uri.EscapeDataString(t.ToString("O"));

    static async Task<DateTimeOffset> Mark()
    {
        await Task.Delay(30);
        var t = DateTimeOffset.UtcNow;
        await Task.Delay(30);
        return t;
    }

    /// <summary>Permanent Press up to the short folding count and one empty basket.</summary>
    static async Task<(Bureau B, Clock C)> PermanentPress(ApiFixture fx, string name)
    {
        var b = await fx.NewHousehold(name);
        var c = new Clock();
        await HouseholdAuditTests.Inventory(b);
        (await b.Post("/loads", new { displayCode = "L17", socks = All6, travelers = new[] { "D03", "B02" }, occurredAt = c.T(0) })).Is(HttpStatusCode.Created);
        await b.Checkpoint("L17", new { stage = "intake", scope = "whole basket", complete = true, locationId = "B02", occurredAt = c.T(5), observations = Bureau.Ids(All6) });
        await b.Checkpoint("L17", new { stage = "washing", scope = "washer drum", complete = true, locationId = "W01", occurredAt = c.T(14), observations = Bureau.Ids(All6) });
        var folding = await b.Checkpoint("L17", new
        {
            stage = "folding", scope = "folding surface", complete = true, locationId = "FOLDING", occurredAt = c.T(91),
            observations = Bureau.Ids("S011", "S012", "S027", "S028", "S041"),
        });
        Assert.Equal(["C0001"], folding["cases"]["opened"]!.AsArray().Select(x => x!.GetValue<string>()));
        (await b.Post("/cases/C0001/inspections", new { targetId = "B02", method = "empty_and_inspect", coverage = "interior_and_rim", outcome = "not_found", occurredAt = c.T(95) }, 1))
            .Is(HttpStatusCode.Created);
        return (b, c);
    }

    static string[] Targets(Reply replay) =>
        replay["recommendations"]["targets"]!.AsArray().Select(t => t!["target"]?["code"]?.GetValue<string>() ?? "Elsewhere").ToArray();

    static string RuleOf(Reply replay, string code) =>
        replay["recommendations"]["targets"]!.AsArray().First(t => t!["target"]?["code"]?.GetValue<string>() == code)!["rule"]!.GetValue<string>();

    [Fact]
    public async Task Exit_test_replay_the_same_case_before_and_after_late_evidence()
    {
        var (b, c) = await PermanentPress(fx, "Late evidence household");
        var beforeLate = await Mark();

        // The dryer count was written on paper at 21:58 and entered now.
        var late = await b.Checkpoint("L17", new
        {
            stage = "drying", scope = "counted into the dryer", complete = true, locationId = "Y01", occurredAt = c.T(58),
            note = "Paper tally from the dryer door", observations = Bureau.Ids(All6),
        });
        Assert.True(late["late"]!.GetValue<bool>());
        Assert.Equal("folding", late.Str("loadStage")); // a late count does not move the load backwards
        Assert.Equal(["C0001"], late["cases"]["annotated"]!.AsArray().Select(x => x!.GetValue<string>()));
        var afterLate = await Mark();

        // Before: as the investigator knew it before the tally was entered.
        var before = (await b.Get($"/cases/C0001/replay?at={Q(beforeLate)}")).Is(HttpStatusCode.OK);
        Assert.Equal("as_known_then", before.Str("mode"));
        Assert.Equal("The evidence stops between CP2 (washing) and CP3 (folding).", before["evidenceStops"]["summary"]!.GetValue<string>());
        Assert.Equal(2, before["case"]["version"]!.GetValue<int>());
        Assert.Contains("W01", Targets(before));
        Assert.Equal("LastVerifiedPoint", RuleOf(before, "W01"));
        Assert.DoesNotContain(before["checkpoints"]!.AsArray(), x => x!["label"]!.GetValue<string>() == "CP4");
        Assert.True(before.Int("hiddenCount") >= 1);
        Assert.Contains("entered later", before.Str("notice"));

        // After: the same case once the late tally is known.
        var after = (await b.Get($"/cases/C0001/replay?at={Q(afterLate)}")).Is(HttpStatusCode.OK);
        Assert.Equal("The evidence stops between CP4 (drying) and CP3 (folding).", after["evidenceStops"]["summary"]!.GetValue<string>());
        Assert.Equal(3, after["case"]["version"]!.GetValue<int>());
        Assert.DoesNotContain("W01", Targets(after)); // the washer is before the last sighting now
        Assert.Equal("LastVerifiedPoint", RuleOf(after, "Y01"));
        Assert.Equal(0, after.Int("hiddenCount"));
        Assert.Equal(["D03", "Y01"], Targets(after).Take(2)); // the searched basket sits below everything not yet searched

        // Retrospective view of the earlier moment reveals the tally, marked as learned later.
        var retro = (await b.Get($"/cases/C0001/replay?at={Q(beforeLate)}&retrospective=true")).Is(HttpStatusCode.OK);
        Assert.Equal("retrospective", retro.Str("mode"));
        var cp4 = retro["checkpoints"]!.AsArray().Single(x => x!["label"]!.GetValue<string>() == "CP4")!;
        Assert.True(cp4["learnedLater"]!.GetValue<bool>());
        Assert.True(cp4["minutesLate"]!.GetValue<int>() > 200);
        Assert.True(retro["evidenceStops"]["lastSeen"]!["learnedLater"]!.GetValue<bool>());

        // Counts are listed in the order they happened, not the order they were entered.
        Assert.Equal(["CP1", "CP2", "CP4", "CP3"], after["checkpoints"]!.AsArray().Select(x => x!["label"]!.GetValue<string>()));

        // Before the folding count happened, there was no case to replay.
        var early = (await b.Get($"/cases/C0001/replay?at={Q(c.T(60))}&retrospective=true")).Is(HttpStatusCode.OK);
        Assert.Null(early.Body!["case"]);
        Assert.Contains("had not been opened", early.Str("notice"));

        // The live case view is the replay with no cutoff.
        var live = await b.Get("/cases/C0001");
        Assert.Equal(after["evidenceStops"]["summary"]!.GetValue<string>(), live["evidenceStops"]["summary"]!.GetValue<string>());

        // The timeline exposes both clocks for the slider.
        var timeline = (await b.Get("/cases/C0001/timeline")).Is(HttpStatusCode.OK);
        var tally = timeline["moments"]!.AsArray().Single(m => m!["label"]!.GetValue<string>() == "CP4 drying")!;
        Assert.True(tally["minutesLate"]!.GetValue<int>() > 200);

        // Question 3 moves with the evidence; question 1 answers from the narrower interval.
        var qs = (await b.Get("/cases/C0001/questions")).Is(HttpStatusCode.OK);
        Assert.StartsWith("CP3, the folding count", qs["answers"][2]!["text"]!.GetValue<string>());
        Assert.Contains("after CP4 (drying", qs["answers"][0]!["text"]!.GetValue<string>());
        var qsBefore = await b.Get($"/cases/C0001/questions?at={Q(beforeLate)}");
        Assert.Contains("after CP2 (washing", qsBefore["answers"][0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_late_count_must_keep_the_stages_in_order()
    {
        var (b, c) = await PermanentPress(fx, "Stage order household");
        var wrong = await b.Post("/loads/L17/checkpoints",
            new { stage = "folding", scope = "folding surface", complete = true, occurredAt = c.T(10), observations = Bureau.Ids(All6) }, await b.LoadVersion("L17"));
        wrong.Is(HttpStatusCode.UnprocessableEntity);
        Assert.Contains("out of order", wrong.Str("detail"));
        var early = await b.Post("/loads/L17/checkpoints",
            new { stage = "washing", scope = "x", complete = true, occurredAt = c.T(-30), observations = Bureau.Ids(All6) }, await b.LoadVersion("L17"));
        early.Is(HttpStatusCode.UnprocessableEntity);
        Assert.Contains("before the load was opened", early.Str("detail"));
    }

    [Fact]
    public async Task Correcting_the_short_count_withdraws_the_shortage_and_both_versions_stay_replayable()
    {
        var (b, c) = await PermanentPress(fx, "Miscount household");
        var load = await b.Get("/loads/L17");
        var cp3 = load["checkpoints"]!.AsArray().Single(x => x!["label"]!.GetValue<string>() == "CP3")!;
        var beforeFix = await Mark();

        var fix = await b.Post($"/events/{cp3["eventId"]!.GetValue<string>()}/corrections", new
        {
            action = "amend", reason = "S042 was under S041 on the folding surface; it was counted as one.", observations = Bureau.Ids(All6),
        }, await b.LoadVersion("L17"));
        fix.Is(HttpStatusCode.Created);
        Assert.Equal(2, fix.Int("revision"));
        Assert.Equal("balanced", fix["result"]["status"]!.GetValue<string>());
        Assert.Equal(["C0001"], fix["cases"]["closed"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("reconciled", fix.Str("loadStage"));

        var closed = await b.Get("/cases/C0001");
        Assert.Equal("closed", closed.Str("status"));
        Assert.Equal("false_alarm", closed.Str("disposition"));
        Assert.Equal("No count known at this point shows the subject short.", closed["evidenceStops"]["summary"]!.GetValue<string>());

        // Both revisions are kept; the load shows the current one and keeps the first under history.
        var after = await b.Get("/loads/L17");
        Assert.Equal(2, after["checkpoints"]!.AsArray().Single(x => x!["label"]!.GetValue<string>() == "CP3")!["revision"]!.GetValue<int>());
        var old = after["history"]!.AsArray().Single()!;
        Assert.Equal(1, old["revision"]!.GetValue<int>());
        Assert.Equal("amend", old["correction"]!["action"]!.GetValue<string>());

        // Replayed as known before the correction, the case is still open and short.
        var then = await b.Get($"/cases/C0001/replay?at={Q(beforeFix)}");
        Assert.Equal("investigating", then["case"]["status"]!.GetValue<string>());
        Assert.Equal("The evidence stops between CP2 (washing) and CP3 (folding).", then["evidenceStops"]["summary"]!.GetValue<string>());

        await fx.RunOutbox();
        var memo = (await b.Get("/cases/C0001/reports/1")).Is(HttpStatusCode.OK);
        Assert.Equal("false_alarm", memo["body"]["disposition"]!.GetValue<string>());
        Assert.Contains("corrected or retracted", memo["body"]["sentences"]![0]!["text"]!.GetValue<string>());

        var qs = await b.Get("/cases/C0001/questions");
        Assert.Contains("CP3 revision 1 (folding) was amended", qs["answers"][3]!["items"]!.AsArray().Select(x => x!.GetValue<string>()));

        var history = (await b.Get("/cases/C0001/history")).Is(HttpStatusCode.OK);
        Assert.Contains("status: investigating → closed", history["versions"]!.AsArray().Last()!["changes"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("amend", history["corrections"]!.AsArray().Single()!["action"]!.GetValue<string>());

        // The superseded revision cannot be corrected again; its replacement can.
        var again = await b.Post($"/events/{cp3["eventId"]!.GetValue<string>()}/corrections", new { action = "retract", reason = "again" }, await b.LoadVersion("L17"));
        again.Is(HttpStatusCode.UnprocessableEntity);
        Assert.StartsWith("correct the current revision", again["missingPrerequisite"]!.GetValue<string>());
    }

    [Fact]
    public async Task Retracting_a_search_returns_the_basket_to_the_list_and_allows_the_same_search_again()
    {
        var (b, _) = await PermanentPress(fx, "Retracted search household");
        var before = await b.Get("/cases/C0001/recommendations");
        Assert.NotEmpty(before["targets"]!.AsArray().Single(t => t!["target"]?["code"]?.GetValue<string>() == "B02")!["alreadySearchedWith"]!.AsArray());

        var search = (await b.Get("/cases/C0001")).Body!["inspections"]!.AsArray().Single()!;
        var eventId = search["eventId"]!.GetValue<string>();
        var stale = await b.Post($"/events/{eventId}/corrections", new { action = "retract", reason = "That was the other basket." }, 1);
        stale.Is(HttpStatusCode.PreconditionFailed);
        Assert.Equal(2, stale["latestVersion"]!.GetValue<int>());

        var key = Guid.NewGuid().ToString();
        var retract = await b.Post($"/events/{eventId}/corrections", new { action = "retract", reason = "That was the other basket." }, 2, key);
        retract.Is(HttpStatusCode.Created);
        Assert.Equal(3, retract.Int("version"));
        var replayed = await b.Post($"/events/{eventId}/corrections", new { action = "retract", reason = "That was the other basket." }, 2, key);
        Assert.Equal(retract.Str("correctionId"), replayed.Str("correctionId"));
        Assert.Equal("true", replayed.Raw.Headers.GetValues("Idempotent-Replayed").Single());

        var now = await b.Get("/cases/C0001/recommendations");
        Assert.Empty(now["targets"]!.AsArray().Single(t => t!["target"]?["code"]?.GetValue<string>() == "B02")!["alreadySearchedWith"]!.AsArray());
        Assert.Empty((await b.Get("/cases/C0001")).Body!["inspections"]!.AsArray());

        var repeat = await b.Post("/cases/C0001/inspections", new { targetId = "B02", method = "empty_and_inspect", coverage = "interior_and_rim", outcome = "not_found" }, 3);
        repeat.Is(HttpStatusCode.Created);
        Assert.False(repeat["duplicate"]!.GetValue<bool>());

        // The EV: reference that memos cite also finds the event.
        var short8 = "EV:" + Guid.Parse(eventId).ToString("N")[..8];
        var ev = (await b.Get($"/events/{short8}")).Is(HttpStatusCode.OK);
        Assert.Equal("retract", ev["correctedBy"]!["action"]!.GetValue<string>());
    }

    [Fact]
    public async Task An_overturned_recovery_reopens_the_case_and_the_old_memo_is_withdrawn_not_erased()
    {
        var (b, _) = await PermanentPress(fx, "Overturned household");
        (await b.Post("/cases/C0001/inspections", new { targetId = "D03", method = "unfold", coverage = "both_inner_corners", outcome = "candidate_found", description = "black crew sock" }, 2))
            .Is(HttpStatusCode.Created);
        (await b.Post("/cases/C0001/identifications", new { decision = "confirm" }, 3)).Is(HttpStatusCode.OK);
        await fx.RunOutbox();
        Assert.Equal("current", (await b.Get("/cases/C0001/reports/1")).Str("status"));

        var find = (await b.Get("/cases/C0001")).Body!["inspections"]!.AsArray().Single(i => i!["outcome"]!.GetValue<string>() == "candidate_found")!;
        var fix = await b.Post($"/events/{find["eventId"]!.GetValue<string>()}/corrections",
            new { action = "amend", outcome = "not_found", reason = "The sock in the duvet was S041 with a similar cuff; no yellow repair." }, 4);
        fix.Is(HttpStatusCode.Created);
        Assert.Equal("investigating", fix.Str("status"));
        Assert.Contains("Previous declaration of victory withdrawn", fix.Str("notice"));

        var memo = await b.Get("/cases/C0001/reports/1");
        Assert.Equal("withdrawn", memo.Str("status"));
        Assert.NotEmpty(memo["dependsOnCorrected"]!.AsArray()); // the recovery sentence cites the corrected search
        var recovered = await fx.WithDb(db => db.Edges.IgnoreQueryFilters()
            .Where(e => e.HouseholdId == b.HouseholdId && e.Predicate == Predicates.RecoveredFrom && e.ValidTo == null && e.SupersededAt == null).CountAsync());
        Assert.Equal(0, recovered);

        var history = await b.Get("/cases/C0001/history");
        Assert.Contains(history["versions"]!.AsArray(), v => v!["kind"]!.GetValue<string>() == "CaseReopened");
        Assert.Equal("withdrawn", history["reports"]!.AsArray().Single()!["status"]!.GetValue<string>());

        // Found for real this time: a second revision; the first is kept.
        var v = await b.CaseVersion("C0001");
        (await b.Post("/cases/C0001/inspections", new { targetId = "D03", method = "unfold_and_shake", coverage = "entire_cover", outcome = "candidate_found" }, v)).Is(HttpStatusCode.Created);
        (await b.Post("/cases/C0001/identifications", new { decision = "confirm" }, v + 1)).Is(HttpStatusCode.OK);
        await fx.RunOutbox();
        var reports = await b.Get("/cases/C0001/reports");
        Assert.Equal(["withdrawn", "current"], reports.Body!.AsArray().Select(r => r!["status"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Corrections_refuse_what_they_cannot_correct_and_stay_inside_the_household()
    {
        var (b, _) = await PermanentPress(fx, "Correction limits household");
        await b.Post("/cases/C0001/dispositions", new { action = "close", reason = "written_off", note = "Gave up." }, 2);
        var closedEvent = (await b.Get("/cases/C0001/events")).Body!.AsArray().Last()!["id"]!.GetValue<string>();
        var refused = await b.Post($"/events/{closedEvent}/corrections", new { action = "retract", reason = "no" }, 3);
        refused.Is(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("reopen", refused["missingPrerequisite"]!.GetValue<string>());

        var other = await fx.NewHousehold("Nosy neighbours");
        (await other.Get($"/events/{closedEvent}")).Is(HttpStatusCode.NotFound);
        (await other.Post($"/events/{closedEvent}/corrections", new { action = "retract", reason = "x" }, 1)).Is(HttpStatusCode.NotFound);
        (await other.Get("/cases/C0001/replay")).Is(HttpStatusCode.NotFound);
        (await other.Get("/cases/C0001/graph")).Is(HttpStatusCode.NotFound);

        var bad = await b.Get("/cases/C0001/replay?at=yesterday");
        bad.Is(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_duvet_moves_to_a_chair_and_its_contents_move_with_it_without_duplicating_the_target()
    {
        var (b, c) = await PermanentPress(fx, "Moving duvet household");
        await b.Register("place", "BED", new { attributes = new { name = "Bed, exposed surface" }, locatedIn = "BEDROOM" });
        await b.Register("place", "CHAIR", new { attributes = new { name = "Bedroom chair" }, locatedIn = "BEDROOM" });
        (await b.Put("/objects/D03/location", new { parentId = "BED", occurredAt = c.T(92) }, 1)).Is(HttpStatusCode.OK);

        // Floor plan: rooms and fixed zones only; the duvet is placed by containment.
        double[][] Rect(double x, double y, double w, double h) => [[x, y], [x + w, y], [x + w, y + h], [x, y + h]];
        async Task Draw(string code, double[][] poly) =>
            (await b.Put($"/objects/{code}/geometry", new { polygon = poly }, (await b.Get($"/objects/{code}")).Int("version"))).Is(HttpStatusCode.OK);
        await Draw("BEDROOM", Rect(0.0, 0.0, 0.5, 1.0));
        await Draw("LAUNDRY", Rect(0.5, 0.0, 0.5, 0.6));
        await Draw("BED", Rect(0.05, 0.1, 0.3, 0.4));
        await Draw("CHAIR", Rect(0.35, 0.7, 0.1, 0.1));
        await Draw("FOLDING", Rect(0.05, 0.75, 0.25, 0.15));
        await Draw("Y01", Rect(0.8, 0.1, 0.15, 0.15));
        (await b.Put("/objects/D03/geometry", new { polygon = Rect(0.1, 0.1, 0.1, 0.1) }, 2)).Is(HttpStatusCode.UnprocessableEntity);
        (await b.Put("/objects/CHAIR/geometry", new { polygon = new[] { new[] { 0.1, 0.1 }, new[] { 1.4, 0.1 }, new[] { 0.2, 0.3 } } }, 2)).Is(HttpStatusCode.BadRequest);

        foreach (var (a, z, s) in new[] { ("FOLDING", "BEDROOM", 2.0), ("FOLDING", "CHAIR", 4.0), ("FOLDING", "BED", 5.0), ("BEDROOM", "LAUNDRY", 20.0), ("LAUNDRY", "Y01", 2.0) })
            (await b.Post("/map/links", new { a, b = z, seconds = s })).Is(HttpStatusCode.Created);
        (await b.Post("/map/links", new { a = "CHAIR", b = "FOLDING", seconds = 9 })).Is(HttpStatusCode.Conflict);

        var beforeMove = await Mark();
        // At 22:40 the duvet was carried to the chair; it is entered now.
        (await b.Put("/objects/D03/location", new { parentId = "CHAIR", occurredAt = c.T(100) }, 2)).Is(HttpStatusCode.OK);

        static string LocatedIn(Reply graph, string code)
        {
            var nodes = graph["nodes"]!.AsArray().ToDictionary(n => n!["id"]!.GetValue<string>(), n => n!["code"]!.GetValue<string>());
            var d03 = nodes.Single(n => n.Value == code).Key;
            return nodes[graph["edges"]!.AsArray().Single(e => e!["predicate"]!.GetValue<string>() == "LOCATED_IN" && e["from"]!.GetValue<string>() == d03)!["to"]!.GetValue<string>()];
        }
        Assert.Equal("BED", LocatedIn(await b.Get($"/cases/C0001/graph?focus=D03&at={Q(beforeMove)}"), "D03"));
        Assert.Equal("CHAIR", LocatedIn(await b.Get("/cases/C0001/graph?focus=D03"), "D03"));
        Assert.Equal("BED", LocatedIn(await b.Get($"/cases/C0001/graph?focus=D03&at={Q(c.T(99))}&retrospective=true"), "D03"));

        var planThen = await b.Get($"/map?case=C0001&at={Q(beforeMove)}");
        var planNow = (await b.Get("/map?case=C0001")).Is(HttpStatusCode.OK);
        JsonNode Item(Reply plan, string code) => plan["items"]!.AsArray().Single(i => i!["code"]!.GetValue<string>() == code)!;
        Assert.Equal("BED", Item(planThen, "D03")["anchor"]!.GetValue<string>());
        Assert.Equal("CHAIR", Item(planNow, "D03")["anchor"]!.GetValue<string>());
        Assert.Equal("somewhere in zone", Item(planNow, "D03")["precision"]!.GetValue<string>());
        Assert.Equal(1, Item(planNow, "D03")["rank"]!.GetValue<int>());
        var zones = planNow["zones"]!.AsArray().ToDictionary(z => z!["code"]!.GetValue<string>(), z => z!);
        Assert.Equal(1, zones["CHAIR"]["tier"]!.GetValue<int>());
        Assert.Null(zones["BED"]["tier"]); // the duvet's rank moved with it, it is not counted in both places
        Assert.Equal("room", zones["BEDROOM"]["kind"]!.GetValue<string>());
        Assert.Equal("zone", zones["CHAIR"]["kind"]!.GetValue<string>());

        Assert.Equal("FOLDING", planNow.Str("origin"));
        var routes = planNow["routes"]!.AsArray().ToDictionary(r => r!["target"]!.GetValue<string>(), r => r!);
        Assert.Equal(4, routes["D03"]["seconds"]!.GetValue<double>());
        // W01 has no drawn zone or link of its own: the route ends at the room that contains it.
        Assert.Equal(["FOLDING", "BEDROOM", "LAUNDRY"], routes["W01"]["path"]!.AsArray().Select(p => p!.GetValue<string>()));
        Assert.Equal("LAUNDRY", routes["W01"]["via"]!.GetValue<string>());
        Assert.Equal(22, routes["W01"]["seconds"]!.GetValue<double>());

        var qs = await b.Get("/cases/C0001/questions");
        // Registration placed every object after the short count; only the duvet actually moved.
        Assert.Equal(["D03 → CHAIR"], qs["answers"][1]!["items"]!.AsArray().Select(i => i!.GetValue<string>()));
        Assert.Contains("D03 moved from BED to CHAIR", qs["answers"][1]!["text"]!.GetValue<string>());

        // A removed link stays in replays from before its removal.
        var link = planNow["links"]!.AsArray().First(l => l!["b"]!.GetValue<string>() == "LAUNDRY")!["id"]!.GetValue<string>();
        var beforeRemoval = await Mark();
        (await b.Send(HttpMethod.Delete, $"/map/links/{link}", null)).Is(HttpStatusCode.OK);
        Assert.False((await b.Get("/map?case=C0001")).Body!["routes"]!.AsArray().Single(r => r!["target"]!.GetValue<string>() == "W01")!["reachable"]!.GetValue<bool>());
        Assert.True((await b.Get($"/map?case=C0001&at={Q(beforeRemoval)}")).Body!["routes"]!.AsArray().Single(r => r!["target"]!.GetValue<string>() == "W01")!["reachable"]!.GetValue<bool>());
    }

    [Fact]
    public async Task The_graph_expands_one_hop_at_a_time_and_filters_by_evidence_type()
    {
        var (b, _) = await PermanentPress(fx, "Graph household");
        var g = (await b.Get("/cases/C0001/graph")).Is(HttpStatusCode.OK);
        Assert.Equal("S042", g["nodes"]![0]!["code"]!.GetValue<string>());
        Assert.True(g["nodes"]![0]!["focus"]!.GetValue<bool>());
        var predicates = g["edges"]!.AsArray().Select(e => e!["predicate"]!.GetValue<string>()).ToHashSet();
        Assert.Superset(new HashSet<string> { "MEMBER_OF", "CO_TRAVELED_WITH", "SEARCHED", "POSSIBLY_IN", "OBSERVED_IN" }, predicates);
        Assert.All(g["edges"]!.AsArray().Where(e => e!["kind"]!.GetValue<string>() != "observed"), e => Assert.NotEmpty(e!["sources"]!.AsArray()));
        Assert.Contains(g["nodes"]!.AsArray(), n => n!["hiddenNeighbors"]!.GetValue<int>() > 0); // more to expand

        var observedOnly = await b.Get("/cases/C0001/graph?include=observed");
        Assert.All(observedOnly["edges"]!.AsArray(), e => Assert.Equal("observed", e!["kind"]!.GetValue<string>()));
        var proposed = g["edges"]!.AsArray().First(e => e!["kind"]!.GetValue<string>() == "proposed")!;
        Assert.Contains("not a probability", proposed["detail"]!.GetValue<string>());

        var two = await b.Get("/cases/C0001/graph?hops=2");
        Assert.True(two["nodes"]!.AsArray().Count > g["nodes"]!.AsArray().Count);
        (await b.Get("/cases/C0001/graph?include=rumour")).Is(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Two_investigations_counting_the_same_shortage_are_flagged()
    {
        var (b, c) = await PermanentPress(fx, "Double count household");
        (await b.Post("/loads", new { displayCode = "L18", socks = new[] { "S042" }, occurredAt = c.T(120) })).Is(HttpStatusCode.Created);
        var second = await b.Checkpoint("L18", new { stage = "folding", scope = "the whole rack", complete = true, occurredAt = c.T(150), observations = Array.Empty<object>() });
        Assert.Equal(["C0002"], second["cases"]["opened"]!.AsArray().Select(x => x!.GetValue<string>()));
        var qs = await b.Get("/cases/C0001/questions");
        Assert.StartsWith("Possibly: C0002 (load L18) is also an active case for S042.", qs["answers"][4]!["text"]!.GetValue<string>());
    }

    /// <summary>§13: profile graph expansion with 10,000 synthetic events, bounded to 50 visible nodes.</summary>
    [Fact]
    public async Task Graph_expansion_stays_bounded_with_ten_thousand_events()
    {
        var (b, c) = await PermanentPress(fx, "Large household");
        await fx.WithDb(async db =>
        {
            db.CurrentHousehold = b.HouseholdId;
            var load = await db.Objects.SingleAsync(o => o.DisplayCode == "L17");
            var now = DateTimeOffset.UtcNow;
            for (var i = 0; i < 2000; i++)
            {
                var o = new SockObject { Id = Guid.NewGuid(), HouseholdId = b.HouseholdId, Type = ObjectTypes.Garment, DisplayCode = $"T{i:0000}", Version = 1, CreatedAt = now };
                db.Objects.Add(o);
                for (var k = 1; k <= 5; k++)
                    db.Events.Add(new EventRecord { Id = Guid.NewGuid(), HouseholdId = b.HouseholdId, StreamId = o.Id, Version = k, Kind = "Synthetic", OccurredAt = now, RecordedAt = now });
                db.Edges.Add(EdgeHistory.New(b.HouseholdId, o, Predicates.ManifestedIn, load, c.T(0), c.T(0), null));
            }
            await db.SaveChangesAsync();
            return 0;
        });
        var watch = Stopwatch.StartNew();
        var g = (await b.Get("/cases/C0001/graph?limit=50")).Is(HttpStatusCode.OK);
        watch.Stop();
        Assert.Equal(50, g["nodes"]!.AsArray().Count);
        Assert.True(g["truncated"]!.GetValue<bool>());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"graph took {watch.Elapsed}");
        output.WriteLine($"Graph over 10,000 synthetic events and 2,000 co-travelers: {watch.ElapsedMilliseconds} ms");
    }
}

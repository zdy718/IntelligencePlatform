using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace Sock.Api.Tests;

/// <summary>§14 milestone 4 exit test: audit one real load from intake to folding with photos disabled.</summary>
[Collection("api")]
public sealed class HouseholdAuditTests(ApiFixture fx)
{
    /// <summary>Registers the household inventory used by Permanent Press, by hand.</summary>
    public static async Task Inventory(Bureau b)
    {
        await b.Register("place", "LAUNDRY", new { attributes = new { name = "Laundry room" } });
        await b.Register("place", "BEDROOM", new { attributes = new { name = "Bedroom" } });
        await b.Register("place", "FOLDING", new { attributes = new { name = "Folding surface" }, locatedIn = "BEDROOM" });
        await b.Register("appliance", "W01", new { attributes = new { name = "Washer" }, locatedIn = "LAUNDRY" });
        await b.Register("appliance", "Y01", new { attributes = new { name = "Dryer" }, locatedIn = "LAUNDRY" });
        await b.Register("container", "B02", new { attributes = new { name = "Blue basket", portable = true }, locatedIn = "LAUNDRY" });
        await b.Register("garment", "D03", new { attributes = new { name = "Duvet cover", concealment = "two inner corners" } });
        foreach (var s in new[] { "S011", "S012", "S027", "S028", "S041", "S042" })
            await b.Register("sock", s, new { attributes = new { colorFamily = s.StartsWith("S04") ? "black" : "grey" } });
        await b.Register("pair", "P05", new { members = new[] { "S011", "S012" } });
        await b.Register("pair", "P13", new { members = new[] { "S027", "S028" } });
        await b.Register("pair", "P21", new { members = new[] { "S041", "S042" }, pairingReason = "purchased together" });
    }

    [Fact]
    public async Task Audit_one_real_load_from_intake_to_folding_with_photos_disabled()
    {
        var b = await fx.NewHousehold("Permanent Press household");
        await Inventory(b);

        // Photos are disabled: the Bureau says so instead of pretending.
        var photo = await b.Post("/evidence", new { sourceType = "photo", note = "unloading image" });
        photo.Is(HttpStatusCode.UnprocessableEntity);

        var load = await b.Post("/loads", new
        {
            displayCode = "L17",
            socks = new[] { "S011", "S012", "S027", "S028", "S041", "S042" },
            travelers = new[] { "D03", "B02" },
        });
        load.Is(HttpStatusCode.Created);
        Assert.Equal(6, load["manifest"]["expected"].GetValue<int>());
        Assert.Equal("planned", load.Str("stage"));

        var all6 = Bureau.Ids("S011", "S012", "S027", "S028", "S041", "S042");
        var cp1 = await b.Checkpoint("L17", new { stage = "intake", scope = "whole basket at intake", complete = true, locationId = "B02", observations = all6 });
        Assert.Equal("balanced", cp1["checkpoint"]["result"]["status"].GetValue<string>());

        var cp2 = await b.Checkpoint("L17", new { stage = "washing", scope = "washer drum before cycle", complete = true, locationId = "W01", observations = all6 });
        Assert.Equal("All 6 accounted for.", cp2["checkpoint"]["result"]["summary"].GetValue<string>());

        // A partial count proves a lower bound only.
        var cp3 = await b.Checkpoint("L17", new
        {
            stage = "drying", scope = "glance into the dryer", complete = false, locationId = "Y01",
            observations = new object[] { new { kind = "unspecified", quantity = 4 } },
        });
        Assert.Equal("partial", cp3["checkpoint"]["result"]["status"].GetValue<string>());
        Assert.Equal(4, cp3["checkpoint"]["result"]["lowerBound"].GetValue<int>());
        Assert.Empty(cp3["cases"]["opened"]!.AsArray());

        var cp4 = await b.Checkpoint("L17", new
        {
            stage = "folding", scope = "everything on the folding surface", complete = true, locationId = "FOLDING",
            observations = Bureau.Ids("S011", "S012", "S027", "S028", "S041"),
        });
        var result = cp4["checkpoint"]["result"];
        Assert.Equal("short", result["status"].GetValue<string>());
        Assert.Equal("individual", result["subjectKind"].GetValue<string>());
        Assert.Equal(["S042"], result["definitelyMissing"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(["C0001"], cp4["cases"]["opened"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("folding", cp4.Str("loadStage"));

        // The case picture: discrepancy and where the evidence stops.
        var c = await b.Get("/cases/C0001");
        c.Is(HttpStatusCode.OK);
        Assert.Equal("S042", c["subject"]["code"].GetValue<string>());
        Assert.Equal("6 entered · 5 accounted for", c.Str("discrepancy"));
        Assert.Equal("open", c.Str("status"));
        Assert.Equal(2, c["evidenceStops"]["lastSeen"]["checkpoint"].GetValue<int>());
        Assert.Equal("W01", c["evidenceStops"]["lastSeen"]["location"]["code"].GetValue<string>());
        Assert.Equal(4, c["evidenceStops"]["firstShort"]["checkpoint"].GetValue<int>());
        Assert.Contains("between CP2 (washing) and CP4 (folding)", c["evidenceStops"]["summary"].GetValue<string>());
        Assert.Equal("\"1\"", c.Raw.Headers.ETag?.Tag);
        // Times render in the household's zone.
        Assert.EndsWith("-06:00", c["openedAt"].GetValue<string>());

        // Heuristic recommendations: no percentages for a household without history.
        var recs = await b.Get("/cases/C0001/recommendations");
        recs.Is(HttpStatusCode.OK);
        Assert.True(recs["heuristic"].GetValue<bool>());
        Assert.DoesNotContain("probability", recs.Body!.ToJsonString());
        var order = recs["targets"]!.AsArray().Select(t => t!["label"]!.GetValue<string>()).ToList();
        Assert.StartsWith("D03", order[0]);
        Assert.StartsWith("B02", order[1]);
        Assert.Equal("Elsewhere", order[^1]);
        Assert.Contains(order, l => l.StartsWith("W01"));    // last verified point
        Assert.Contains(order, l => l.StartsWith("Y01"));    // appliance after the sighting
        Assert.Contains(order, l => l.StartsWith("LAUNDRY")); // route
        Assert.Contains(order, l => l.StartsWith("BEDROOM"));

        // Basket empty. Same search again adds nothing.
        var miss = await b.Post("/cases/C0001/inspections",
            new { targetId = "B02", method = "empty_and_inspect", coverage = "interior_and_rim", outcome = "not_found" }, 1);
        miss.Is(HttpStatusCode.Created);
        Assert.Equal(2, miss.Int("version"));
        Assert.Equal("investigating", miss.Str("status"));
        Assert.Equal("D03", miss["nextAction"]["targetId"].GetValue<string>());

        var again = await b.Post("/cases/C0001/inspections",
            new { targetId = "B02", method = "empty_and_inspect", coverage = "interior_and_rim", outcome = "not_found" }, 2);
        again.Is(HttpStatusCode.OK);
        Assert.True(again["duplicate"].GetValue<bool>());
        Assert.Equal(2, again.Int("version"));
        Assert.Contains("continued distrust of B02", again.Str("notice"));

        recs = await b.Get("/cases/C0001/recommendations");
        var basket = recs["targets"]!.AsArray().First(t => t!["label"]!.GetValue<string>().StartsWith("B02"))!;
        Assert.Equal(["empty_and_inspect (interior_and_rim)"], basket["alreadySearchedWith"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.StartsWith("D03", recs["targets"]![0]!["label"]!.GetValue<string>());

        // Duvet corners: a candidate, then identity confirmed.
        var found = await b.Post("/cases/C0001/inspections", new
        {
            targetId = "D03", method = "unfold", coverage = "both_inner_corners", outcome = "candidate_found",
            description = "black crew sock, yellow heel repair",
        }, 2);
        found.Is(HttpStatusCode.Created);
        Assert.Equal("candidate_found", found.Str("status"));

        var confirmed = await b.Post("/cases/C0001/identifications", new { decision = "confirm", note = "yellow heel repair matches intake record" }, 3);
        confirmed.Is(HttpStatusCode.OK);
        Assert.Equal("closed", confirmed.Str("status"));
        Assert.Equal("recovered", confirmed.Str("disposition"));

        var loadAfter = await b.Get("/loads/L17");
        Assert.Equal("reconciled", loadAfter.Str("stage"));
        Assert.Equal(4, loadAfter["checkpoints"]!.AsArray().Count);

        // The worker issues one dated briefing for the closing version.
        await fx.RunOutbox();
        var reports = await b.Get("/cases/C0001/reports");
        Assert.Single(reports.Body!.AsArray());
        var report = await b.Get("/cases/C0001/reports/1");
        report.Is(HttpStatusCode.OK);
        Assert.Equal(4, report.Int("basisVersion"));
        var sentences = report["body"]["sentences"]!.AsArray().Select(s => s!["text"]!.GetValue<string>()).ToList();
        Assert.Contains(sentences, s => s.Contains("accounted for 5 of 6 expected items"));
        Assert.Contains(sentences, s => s.Contains("S042 was last positively counted at the washing checkpoint"));
        Assert.Contains(sentences, s => s.Contains("1 search found nothing: B02"));
        Assert.Contains(sentences, s => s.Contains("S042 was recovered from D03 by unfold (both_inner_corners)"));
        Assert.All(report["body"]["sentences"]!.AsArray(), s => Assert.NotEmpty(s!["refs"]!.AsArray()));

        // The case history is an append-only event stream with one event per accepted change.
        var events = await b.Get("/cases/C0001/events");
        Assert.Equal(["CaseOpened", "InspectionRecorded", "CandidateRecorded", "CaseClosed"],
            events.Body!.AsArray().Select(e => e!["kind"]!.GetValue<string>()));

        // RECOVERED_FROM links the subject to where it was found.
        var edge = await fx.WithDb(db => db.Edges.IgnoreQueryFilters()
            .AnyAsync(e => e.HouseholdId == b.HouseholdId && e.Predicate == "RECOVERED_FROM" && e.ValidTo == null));
        Assert.True(edge);
    }

    [Fact]
    public async Task Six_identical_socks_become_five_and_a_red_sock_appears()
    {
        var b = await fx.NewHousehold("Blackout household");
        await b.Register("group", "G09", new { attributes = new { name = "Black crew socks", compatibility = "visually identical", baselineQuantity = 6 } });
        await b.Register("appliance", "W01");
        await b.Post("/loads", new { displayCode = "L18", groups = new[] { new { groupId = "G09", quantity = 6 } } }).ContinueWith(t => t.Result.Is(HttpStatusCode.Created));

        await b.Checkpoint("L18", new { stage = "intake", scope = "basket", complete = true, observations = new[] { new { groupId = "G09", quantity = 6 } } });
        var folding = new
        {
            stage = "folding", scope = "folding surface", complete = true,
            observations = new object[] { new { groupId = "G09", quantity = 5 }, new { kind = "unknown", description = "red ankle sock" } },
        };
        var cp = await b.Checkpoint("L18", folding);
        var r = cp["checkpoint"]["result"];
        Assert.Equal("group", r["subjectKind"].GetValue<string>());
        Assert.Equal(1, r["shortage"].GetValue<int>());
        Assert.Equal(1, r["surplus"].GetValue<int>());
        Assert.Empty(r["definitelyMissing"]!.AsArray()); // no invented missing ID

        var c = await b.Get("/cases/C0001");
        Assert.Equal("G09", c["subject"]["code"].GetValue<string>());
        Assert.Equal("group", c.Str("subjectKind"));
        Assert.Equal(1, c.Int("missingQuantity"));
        Assert.Equal("6 entered · 5 accounted for (1 unresolved) · 1 surplus", c.Str("discrepancy"));

        var intake = await b.Get("/intake");
        var red = Assert.Single(intake.Body!.AsArray());
        Assert.Equal("red ankle sock", red!["description"]!.GetValue<string>());

        // Repeating the count never opens a second investigation for the same missing unit.
        var repeat = await b.Checkpoint("L18", folding);
        Assert.Empty(repeat["cases"]["opened"]!.AsArray());
        Assert.Equal(["C0001"], repeat["cases"]["unchanged"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Single((await b.Get("/cases?status=all")).Body!.AsArray());

        // Found in the washer seal: accepted into the group, identity stays unresolved.
        await b.Post("/cases/C0001/inspections", new { targetId = "W01", method = "seal_fold", coverage = "full_gasket", outcome = "candidate_found" }, 1).ContinueWith(t => t.Result.Is(HttpStatusCode.Created));
        var accept = await b.Post("/cases/C0001/identifications", new { decision = "confirm" }, 2);
        Assert.Equal("count_reconciled", accept.Str("disposition"));
        Assert.Equal("Inventory reconciled. Individual identity unresolved.", accept.Str("notice"));
    }

    [Fact]
    public async Task A_newly_available_individual_ID_refines_the_group_case()
    {
        var b = await fx.NewHousehold();
        await b.Register("group", "G09");
        foreach (var s in new[] { "S101", "S102", "S103", "S104", "S105", "S106" }) await b.Register("sock", s, new { groups = new[] { "G09" } });
        await b.Post("/loads", new { displayCode = "L1", socks = new[] { "S101", "S102", "S103", "S104", "S105", "S106" } }).ContinueWith(t => t.Result.Is(HttpStatusCode.Created));

        var anonymous = await b.Checkpoint("L1", new { stage = "drying", scope = "dryer", complete = true, observations = new[] { new { groupId = "G09", quantity = 5 } } });
        Assert.Equal("group", anonymous["checkpoint"]["result"]["subjectKind"].GetValue<string>());
        Assert.Equal(6, anonymous["checkpoint"]["result"]["possiblyMissing"]!.AsArray().Count);

        var identified = await b.Checkpoint("L1", new { stage = "folding", scope = "folding surface", complete = true, observations = Bureau.Ids("S101", "S102", "S103", "S104", "S105") });
        Assert.Equal(["C0001"], identified["cases"]["refined"]!.AsArray().Select(x => x!.GetValue<string>()));
        var c = await b.Get("/cases/C0001");
        Assert.Equal("S106", c["subject"]["code"].GetValue<string>());
        Assert.Equal("individual", c.Str("subjectKind"));
        Assert.Single((await b.Get("/cases?status=all")).Body!.AsArray());
    }

    [Fact]
    public async Task A_later_complete_count_that_balances_closes_the_case()
    {
        var b = await fx.NewHousehold();
        foreach (var s in new[] { "S1", "S2" }) await b.Register("sock", s);
        await b.Post("/loads", new { displayCode = "L2", socks = new[] { "S1", "S2" } });
        await b.Checkpoint("L2", new { stage = "washing", scope = "drum", complete = true, observations = Bureau.Ids("S1") });
        var later = await b.Checkpoint("L2", new { stage = "folding", scope = "surface", complete = true, observations = Bureau.Ids("S1", "S2") });
        Assert.Equal(["C0001"], later["cases"]["closed"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal("reconciled", later.Str("loadStage"));
        var c = await b.Get("/cases/C0001");
        Assert.Equal("count_reconciled", c.Str("disposition"));

        await fx.RunOutbox();
        var report = await b.Get("/cases/C0001/reports/1");
        Assert.Contains(report["body"]["sentences"]!.AsArray(), s => s!["text"]!.GetValue<string>().Contains("A later complete count accounted for S2"));
    }

    [Fact]
    public async Task Checkpoints_only_move_forward_and_need_a_scope()
    {
        var b = await fx.NewHousehold();
        await b.Register("sock", "S1");
        await b.Post("/loads", new { displayCode = "L3", socks = new[] { "S1" } });
        await b.Checkpoint("L3", new { stage = "drying", scope = "dryer", complete = true, observations = Bureau.Ids("S1"), skippedStages = new[] { "transferring" } });

        var back = await b.Post("/loads/L3/checkpoints", new { stage = "washing", scope = "drum", complete = true, observations = Bureau.Ids("S1") }, 2);
        back.Is(HttpStatusCode.UnprocessableEntity);
        var noScope = await b.Post("/loads/L3/checkpoints", new { stage = "folding", complete = true }, 2);
        noScope.Is(HttpStatusCode.BadRequest);
        Assert.Equal(["transferring"], (await b.Get("/loads/L3"))["skippedStages"]!.AsArray().Select(x => x!.GetValue<string>()));
    }
}

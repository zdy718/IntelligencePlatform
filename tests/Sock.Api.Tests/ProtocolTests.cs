using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

namespace Sock.Api.Tests;

/// <summary>§10 HTTP contract and §12–13 privacy and failure handling.</summary>
[Collection("api")]
public sealed class ProtocolTests(ApiFixture fx)
{
    /// <summary>One sock missing from a two-sock load: case C0001 at version 1.</summary>
    static async Task<Bureau> OneOpenCase(ApiFixture fx)
    {
        var b = await fx.NewHousehold();
        await b.Register("sock", "S1");
        await b.Register("sock", "S2");
        await b.Register("container", "B02");
        await b.Register("garment", "D03");
        await b.Post("/loads", new { displayCode = "L1", socks = new[] { "S1", "S2" }, travelers = new[] { "B02", "D03" } }).ContinueWith(t => t.Result.Is(HttpStatusCode.Created));
        await b.Checkpoint("L1", new { stage = "intake", scope = "basket", complete = true, observations = Bureau.Ids("S1", "S2") });
        await b.Checkpoint("L1", new { stage = "folding", scope = "surface", complete = true, observations = Bureau.Ids("S1") });
        return b;
    }

    static object Miss(string target = "B02", string method = "empty_and_inspect") =>
        new { targetId = target, method, coverage = "interior_and_rim", outcome = "not_found" };

    [Fact]
    public async Task Same_key_and_body_returns_the_prior_result_once()
    {
        var b = await OneOpenCase(fx);
        var first = await b.Post("/cases/C0001/inspections", Miss(), 1, key: "inspection-0001-basket-01");
        first.Is(HttpStatusCode.Created);

        // An offline retry: same key, same body, now-stale version. The retry wins over the version check.
        var retry = await b.Post("/cases/C0001/inspections", Miss(), 1, key: "inspection-0001-basket-01");
        retry.Is(HttpStatusCode.Created);
        Assert.Equal("true", retry.Raw.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(first.Str("eventId"), retry.Str("eventId"));

        var events = await b.Get("/cases/C0001/events");
        Assert.Single(events.Body!.AsArray(), e => e!["kind"]!.GetValue<string>() == "InspectionRecorded");
        Assert.Equal(2, await b.CaseVersion("C0001"));
    }

    [Fact]
    public async Task Same_key_with_a_changed_body_is_a_conflict()
    {
        var b = await OneOpenCase(fx);
        (await b.Post("/cases/C0001/inspections", Miss(), 1, key: "k1")).Is(HttpStatusCode.Created);
        var changed = await b.Post("/cases/C0001/inspections", Miss("D03", "unfold"), 2, key: "k1");
        changed.Is(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Stale_version_returns_412_with_the_latest_version()
    {
        var b = await OneOpenCase(fx);
        (await b.Post("/cases/C0001/inspections", Miss(), 1)).Is(HttpStatusCode.Created);
        var stale = await b.Post("/cases/C0001/inspections", Miss("D03", "unfold"), 1);
        stale.Is(HttpStatusCode.PreconditionFailed);
        Assert.Equal(2, stale.Int("latestVersion"));

        var missing = await b.Send(HttpMethod.Post, "/cases/C0001/inspections", Miss("D03", "unfold"));
        Assert.Equal((HttpStatusCode)428, missing.Status);
        var noKey = await b.Send(HttpMethod.Post, "/cases/C0001/inspections", Miss("D03", "unfold"), 2, withKey: false);
        noKey.Is(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Invalid_transition_returns_422_with_the_missing_prerequisite()
    {
        var b = await OneOpenCase(fx);
        var r = await b.Post("/cases/C0001/identifications", new { decision = "confirm" }, 1);
        r.Is(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("candidate_found inspection", r.Str("missingPrerequisite"));

        var declared = await b.Post("/cases/C0001/dispositions", new { action = "close", reason = "recovered", note = "trust me" }, 1);
        declared.Is(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("positive inspection and accepted identification", declared.Str("missingPrerequisite"));
    }

    [Fact]
    public async Task Another_household_guessing_a_case_ID_gets_nothing()
    {
        var a = await OneOpenCase(fx);
        var caseId = (await a.Get("/cases/C0001")).Str("id");
        var intruder = await fx.NewHousehold("Neighbors");

        (await intruder.Get("/cases/C0001")).Is(HttpStatusCode.NotFound);
        (await intruder.Get($"/cases/{caseId}")).Is(HttpStatusCode.NotFound);
        (await intruder.Get($"/cases/{caseId}/events")).Is(HttpStatusCode.NotFound);
        (await intruder.Get($"/cases/{caseId}/reports/1")).Is(HttpStatusCode.NotFound);
        (await intruder.Get("/objects/S1")).Is(HttpStatusCode.NotFound);
        (await intruder.Get("/loads/L1")).Is(HttpStatusCode.NotFound);
        (await intruder.Get("/evidence/E1")).Is(HttpStatusCode.NotFound);
        (await intruder.Post($"/cases/{caseId}/inspections", Miss(), 1)).Is(HttpStatusCode.NotFound);
        Assert.Empty((await intruder.Get("/cases?status=all")).Body!.AsArray());
        Assert.Empty((await intruder.Get("/objects")).Body!.AsArray());

        // The database itself refuses a cross-household reference.
        var crossFk = await fx.WithDb(async db =>
        {
            var load = await db.Loads.IgnoreQueryFilters().FirstAsync(l => l.HouseholdId == a.HouseholdId);
            db.ManifestSlots.Add(new Sock.Infrastructure.Data.ManifestSlotRecord
            {
                Id = Guid.NewGuid(), HouseholdId = intruder.HouseholdId, LoadId = load.Id, Slot = "X", GroupId = load.Id,
            });
            try { await db.SaveChangesAsync(); return false; }
            catch (DbUpdateException) { return true; }
        });
        Assert.True(crossFk);
    }

    [Fact]
    public async Task Roles_limit_what_members_can_do()
    {
        var owner = await OneOpenCase(fx);
        var viewerReply = await owner.Post("/members", new { pseudonym = "Visiting aunt", role = "viewer" });
        viewerReply.Is(HttpStatusCode.Created);
        var viewer = owner.As(viewerReply["token"].GetValue<string>());

        (await viewer.Get("/cases/C0001")).Is(HttpStatusCode.OK);
        Assert.Empty((await viewer.Get("/cases/C0001"))["availableActions"]!.AsArray());
        (await viewer.Post("/cases/C0001/inspections", Miss(), 1)).Is(HttpStatusCode.Forbidden);
        (await viewer.Get("/members")).Is(HttpStatusCode.Forbidden);

        var investigatorReply = await owner.Post("/members", new { pseudonym = "Operator B", role = "investigator" });
        var investigator = owner.As(investigatorReply["token"].GetValue<string>());
        (await investigator.Post("/cases/C0001/inspections", Miss(), 1)).Is(HttpStatusCode.Created);
        (await investigator.Post("/members", new { pseudonym = "x", role = "owner" })).Is(HttpStatusCode.Forbidden);

        // Revocation takes effect on the next request.
        (await owner.Delete($"/members/{investigatorReply["member"]["id"].GetValue<string>()}")).Is(HttpStatusCode.NoContent);
        (await investigator.Get("/cases/C0001")).Is(HttpStatusCode.Unauthorized);

        // The last owner cannot be removed.
        var me = await owner.Get("/household");
        (await owner.Delete($"/members/{me["me"]["id"].GetValue<string>()}")).Is(HttpStatusCode.UnprocessableEntity);

        // Tokens are stored only as hashes.
        var stored = await fx.WithDb(db => db.Members.IgnoreQueryFilters().AnyAsync(m => m.TokenHash == owner.Token));
        Assert.False(stored);
    }

    [Fact]
    public async Task Unauthenticated_requests_are_refused()
    {
        var anon = fx.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/cases")).StatusCode);
        anon.DefaultRequestHeaders.Authorization = new("Bearer", "sip_not-a-real-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/api/v1/cases")).StatusCode);
    }

    [Fact]
    public async Task Operator_cannot_place_B02_inside_itself_or_its_own_contents()
    {
        var b = await fx.NewHousehold();
        await b.Register("place", "BEDROOM");
        await b.Register("container", "B02", new { locatedIn = "BEDROOM" });
        await b.Register("garment", "D03", new { locatedIn = "B02" });

        var self = await b.Put("/objects/B02/location", new { parentId = "B02" }, 1);
        self.Is(HttpStatusCode.UnprocessableEntity);
        var cycle = await b.Put("/objects/BEDROOM/location", new { parentId = "D03" }, 1);
        cycle.Is(HttpStatusCode.UnprocessableEntity);
        Assert.Contains("containment cycle", cycle.Str("detail"));

        // A legal move closes the old placement and keeps it as history.
        await b.Register("place", "CHAIR");
        var moved = await b.Put("/objects/D03/location", new { parentId = "CHAIR" }, 1);
        moved.Is(HttpStatusCode.OK);
        Assert.Equal("CHAIR", moved.Str("locatedIn"));
        var history = await fx.WithDb(db => db.Edges.IgnoreQueryFilters()
            .Where(e => e.HouseholdId == b.HouseholdId && e.Predicate == "LOCATED_IN")
            .Select(e => new { e.ValidTo, e.SupersededAt }).ToListAsync());
        // B02→BEDROOM; D03→B02 as first believed (superseded), D03→B02 closed at the move; D03→CHAIR.
        Assert.Equal(4, history.Count);
        Assert.Single(history, e => e.SupersededAt != null && e.ValidTo == null);
        Assert.Single(history, e => e.SupersededAt == null && e.ValidTo != null);
    }

    [Fact]
    public async Task A_sock_has_at_most_one_active_designated_pair()
    {
        var b = await fx.NewHousehold();
        foreach (var s in new[] { "S041", "S042", "S043" }) await b.Register("sock", s);
        await b.Register("pair", "P21", new { members = new[] { "S041", "S042" } });
        var second = await b.Post("/objects", new { type = "pair", displayCode = "P22", members = new[] { "S042", "S043" } });
        second.Is(HttpStatusCode.UnprocessableEntity);

        // After its partner retires, the survivor can be re-paired; the old pairing stays in history.
        (await b.Post("/objects/S041/retirement", new { reason = "hole beyond repair" }, 1)).Is(HttpStatusCode.OK);
        (await b.Post("/objects", new { type = "pair", displayCode = "P22", members = new[] { "S042", "S043" } })).Is(HttpStatusCode.UnprocessableEntity);
        // S042's membership in P21 is still active (only S041's ended), so re-pairing first needs P21 to end.
        (await b.Post("/objects/P21/retirement", new { reason = "partner retired" }, 1)).Is(HttpStatusCode.OK);
        (await b.Post("/objects", new { type = "pair", displayCode = "P22", members = new[] { "S042", "S043" } })).Is(HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.Conflict, (await b.Post("/objects", new { type = "sock", displayCode = "s041" })).Status);
    }

    [Fact]
    public async Task Incorrect_recovery_overturned_keeps_the_prior_report_and_issues_a_new_revision()
    {
        var b = await OneOpenCase(fx);
        await b.Post("/cases/C0001/inspections", new { targetId = "D03", method = "unfold", coverage = "corners", outcome = "candidate_found" }, 1);
        await b.Post("/cases/C0001/identifications", new { decision = "confirm" }, 2);
        await fx.RunOutbox();

        var noEvidence = await b.Post("/cases/C0001/dispositions", new { action = "reopen", reason = "wrong sock" }, 3);
        noEvidence.Is(HttpStatusCode.UnprocessableEntity);

        var evidence = await b.Post("/evidence", new { note = "Recovered sock has a blue toe; S2 has none." });
        evidence.Is(HttpStatusCode.Created);
        var reopened = await b.Post("/cases/C0001/dispositions", new { action = "reopen", reason = "wrong sock", evidenceId = evidence.Str("code") }, 3);
        reopened.Is(HttpStatusCode.OK);
        Assert.Equal("investigating", reopened.Str("status"));
        Assert.Equal("Previous declaration of victory withdrawn.", reopened.Str("notice"));

        await b.Post("/cases/C0001/inspections", new { targetId = "B02", method = "invert", coverage = "liner_removed", outcome = "candidate_found" }, 4);
        await b.Post("/cases/C0001/identifications", new { decision = "confirm" }, 5);
        await fx.RunOutbox();

        var reports = (await b.Get("/cases/C0001/reports")).Body!.AsArray();
        Assert.Equal(2, reports.Count);
        Assert.NotNull(reports[0]!["withdrawnAt"]);
        Assert.Null(reports[1]!["withdrawnAt"]);
        Assert.Equal("withdrawn", (await b.Get("/cases/C0001/reports/1")).Str("status"));
        Assert.Contains("recovered from B02", (await b.Get("/cases/C0001/reports/2"))["body"]["sentences"]!.ToJsonString());
    }

    [Fact]
    public async Task Worker_restart_during_report_generation_yields_one_revision()
    {
        var b = await OneOpenCase(fx);
        await b.Post("/cases/C0001/dispositions", new { action = "close", reason = "written_off", note = "presumed eaten by the dryer" }, 1);
        await fx.RunOutbox();

        // Simulate a crash and redelivery: the job is handed out again.
        await fx.WithDb(db => db.Outbox.IgnoreQueryFilters()
            .Where(j => j.HouseholdId == b.HouseholdId && j.Kind == "report")
            .ExecuteUpdateAsync(u => u.SetProperty(j => j.CompletedAt, (DateTimeOffset?)null).SetProperty(j => j.LockedUntil, (DateTimeOffset?)null)));
        await fx.RunOutbox();

        var reports = (await b.Get("/cases/C0001/reports")).Body!.AsArray();
        Assert.Single(reports);
        var body = (await b.Get("/cases/C0001/reports/1"))["body"]["sentences"]!.ToJsonString();
        Assert.Contains("written off: presumed eaten by the dryer", body);
        Assert.Contains("remains in the household record as unresolved", body);
    }

    [Fact]
    public async Task Superseded_estimate_jobs_are_discarded()
    {
        var b = await OneOpenCase(fx);
        await b.Post("/cases/C0001/inspections", Miss(), 1);
        await b.Post("/cases/C0001/inspections", Miss("D03", "shake"), 2);
        await fx.RunOutbox();

        var (versions, notes) = await fx.WithDb(async db =>
        {
            var v = await db.Estimates.IgnoreQueryFilters().Where(e => e.HouseholdId == b.HouseholdId).Select(e => e.CaseVersion).Distinct().ToListAsync();
            var n = await db.Outbox.IgnoreQueryFilters().Where(j => j.HouseholdId == b.HouseholdId && j.Kind == "estimates")
                .OrderBy(j => j.JobKey).Select(j => j.LastError).ToListAsync();
            return (v, n);
        });
        Assert.Equal([3], versions);                       // only the current version has a snapshot
        Assert.Equal(2, notes.Count(n => n == "superseded")); // versions 1 and 2 were discarded
    }

    [Fact]
    public async Task Two_investigators_closing_at_once_one_wins_the_other_sees_the_new_state()
    {
        var owner = await OneOpenCase(fx);
        var other = owner.As((await owner.Post("/members", new { pseudonym = "Operator B", role = "investigator" }))["token"].GetValue<string>());
        var close = new { action = "close", reason = "false_alarm", note = "it was on the other foot" };
        var write = new { action = "close", reason = "written_off", note = "gone" };

        var results = await Task.WhenAll(owner.Post("/cases/C0001/dispositions", close, 1), other.Post("/cases/C0001/dispositions", write, 1));
        Assert.Single(results, r => r.Status == HttpStatusCode.OK);
        var loser = Assert.Single(results, r => r.Status != HttpStatusCode.OK);
        Assert.Equal(HttpStatusCode.PreconditionFailed, loser.Status);

        var c = await owner.Get("/cases/C0001");
        Assert.Equal("closed", c.Str("status"));
        Assert.Equal(2, c.Int("version"));
        Assert.Single((await owner.Get("/cases/C0001/events")).Body!.AsArray(), e => e!["kind"]!.GetValue<string>() == "CaseClosed");
    }

    [Fact]
    public async Task Household_deletion_removes_everything_including_queued_jobs()
    {
        var b = await OneOpenCase(fx);
        (await b.Delete("/household?confirm=wrong")).Is(HttpStatusCode.BadRequest);
        (await b.Delete("/household?confirm=Test%20household")).Is(HttpStatusCode.NoContent);
        (await b.Get("/cases")).Is(HttpStatusCode.Unauthorized);

        var leftovers = await fx.WithDb(async db =>
            await db.Events.IgnoreQueryFilters().CountAsync(e => e.HouseholdId == b.HouseholdId)
            + await db.Outbox.IgnoreQueryFilters().CountAsync(e => e.HouseholdId == b.HouseholdId)
            + await db.Objects.IgnoreQueryFilters().CountAsync(e => e.HouseholdId == b.HouseholdId)
            + await db.Requests.IgnoreQueryFilters().CountAsync(e => e.HouseholdId == b.HouseholdId));
        Assert.Equal(0, leftovers);
    }

    [Fact]
    public async Task OpenAPI_document_is_served()
    {
        var res = await fx.Factory.CreateClient().GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var doc = JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
        Assert.NotNull(doc["paths"]!["/api/v1/loads/{idOrCode}/checkpoints"]);
    }
}

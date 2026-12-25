using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Domain;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;

namespace Sock.Api.Features;

public sealed record RecordInspection(string? TargetId, string? Method, string? Coverage, string? Outcome, DateTimeOffset? OccurredAt, int? Scene, string? Description);
public sealed record RecordIdentification(string? Decision, string? Note);
public sealed record RecordDisposition(string? Action, string? Reason, string? Note, string? EvidenceId);

public static class CaseEndpoints
{
    static async Task<string> Tz(SockDb db, Guid household) => (await db.Households.SingleAsync(h => h.Id == household)).TimeZone;

    static async Task<CaseRecord> Load(SockDb db, string id) =>
        await new CaseQueries(db).Find(id) ?? throw ApiError.NotFound();

    static Func<Task<int?>> LatestVersion(SockDb db, string id) => async () =>
    {
        db.ChangeTracker.Clear();
        return (await new CaseQueries(db).Find(id))?.Version;
    };

    static void RequireVersion<T>(CommandContext<T> ctx, CaseRecord c)
    {
        if (ctx.ExpectedVersion != c.Version) throw ApiError.Stale(c.Version);
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/cases", async (HttpContext http, SockDb db, string? status) =>
        {
            var tz = await Tz(db, Actor.From(http.User).HouseholdId);
            var q = db.Cases.AsQueryable();
            q = status switch
            {
                null or "" or "active" => q.Where(c => c.Status != CaseStatuses.Closed),
                "closed" => q.Where(c => c.Status == CaseStatuses.Closed),
                "all" => q,
                _ => q.Where(c => c.Status == status),
            };
            var rows = await (from c in q
                              join s in db.Objects on c.SubjectId equals s.Id
                              join l in db.Objects on c.LoadId equals l.Id
                              orderby c.Number descending
                              select new { c, subject = s.DisplayCode, load = l.DisplayCode }).ToListAsync();
            return Results.Ok(rows.Select(x => new
            {
                x.c.Id, number = Db.CaseNumber(x.c.Number), x.c.Status, x.c.Disposition, x.c.Version, x.subject,
                x.c.SubjectKind, x.c.MissingQuantity, x.load, openedAt = Clock.Local(x.c.OpenedAt, tz),
            }));
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}", async (HttpContext http, string id, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            var actor = Actor.From(http.User);
            http.Response.Headers.ETag = $"\"{c.Version}\"";
            return Results.Ok(await new CaseQueries(db).View(c, await Tz(db, actor.HouseholdId), actor.Role));
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/recommendations", async (string id, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            if (c.Status == CaseStatuses.Closed)
                return ApiError.Unprocessable("The case is closed. There is nothing left to search for.").ToResult();
            return Results.Ok((await new Recommendations(db).For(c)).Set);
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/events", async (HttpContext http, string id, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            var tz = await Tz(db, c.HouseholdId);
            var events = await (from e in db.Events
                                join m in db.Members on e.ActorId equals m.Id into mj from m in mj.DefaultIfEmpty()
                                where e.StreamId == c.Id orderby e.Version
                                select new { e, actor = m == null ? null : m.Pseudonym }).ToListAsync();
            return Results.Ok(events.Select(x => new
            {
                x.e.Id, x.e.Version, x.e.Kind, occurredAt = Clock.Local(x.e.OccurredAt, tz), recordedAt = Clock.Local(x.e.RecordedAt, tz),
                x.actor, payload = JsonSerializer.Deserialize<JsonElement>(x.e.Payload), x.e.SchemaVersion,
            }));
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/reports", async (string id, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            var tz = await Tz(db, c.HouseholdId);
            var reports = await db.Reports.Where(r => r.CaseId == c.Id).OrderBy(r => r.Revision).ToListAsync();
            return Results.Ok(reports.Select(r => new
            {
                r.Revision, r.BasisVersion, issuedAt = Clock.Local(r.IssuedAt, tz),
                withdrawnAt = r.WithdrawnAt is { } w ? Clock.Local(w, tz) : (DateTimeOffset?)null,
            }));
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/reports/{revision:int}", async (string id, int revision, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            var r = await db.Reports.FirstOrDefaultAsync(x => x.CaseId == c.Id && x.Revision == revision);
            if (r is null) return ApiError.NotFound().ToResult();
            var tz = await Tz(db, c.HouseholdId);
            return Results.Ok(new
            {
                r.Revision, r.BasisVersion, issuedAt = Clock.Local(r.IssuedAt, tz),
                withdrawnAt = r.WithdrawnAt is { } w ? Clock.Local(w, tz) : (DateTimeOffset?)null,
                status = r.WithdrawnAt is null ? "current" : "withdrawn",
                body = Json.Read<ReportBody>(r.Body),
            });
        }).RequireAuthorization(Policies.Viewer);

        api.MapPost("/cases/{id}/inspections", (HttpContext http, string id, Commands commands, SockDb db) =>
            commands.Run<RecordInspection>(http, async ctx =>
            {
                var c = await Load(db, id);
                RequireVersion(ctx, c);
                var b = ctx.Body;
                var target = await Objects.Resolve(db, b.TargetId, "targetId",
                    ObjectTypes.Garment, ObjectTypes.Container, ObjectTypes.Appliance, ObjectTypes.Place);
                var method = (b.Method ?? "").Trim().ToLowerInvariant();
                var coverage = (b.Coverage ?? "").Trim().ToLowerInvariant();
                if (method.Length is 0 or > 60 || coverage.Length is 0 or > 60)
                    throw ApiError.BadRequest("method and coverage are required, for example \"empty_and_inspect\" and \"interior_and_rim\".");
                if (b.Outcome is not ("not_found" or "candidate_found")) throw ApiError.BadRequest("outcome must be not_found or candidate_found.");
                var scene = b.Scene ?? 0;
                if (scene < 0) throw ApiError.BadRequest("scene must be zero or positive.");
                var at = b.OccurredAt ?? ctx.Now;
                if (at > ctx.Now.AddMinutes(5)) throw ApiError.BadRequest("An inspection cannot occur in the future.");

                // A repeated glance is not new evidence: same target, method and coverage in the same scene.
                if (b.Outcome == "not_found" && await db.Inspections.AnyAsync(i => i.CaseId == c.Id && i.TargetId == target.Id
                        && i.Method == method && i.Coverage == coverage && i.Scene == scene && i.Outcome == "not_found"))
                {
                    if (c.Status == CaseStatuses.Closed) throw new TransitionException("Case is closed");
                    return new CommandResult(200, new
                    {
                        caseId = Db.CaseNumber(c.Number), c.Version, c.Status, duplicate = true,
                        notice = $"The Bureau acknowledges your continued distrust of {target.DisplayCode}. Repeating the same search adds no evidence. Try a different method or coverage.",
                    }, c.Version);
                }

                var command = b.Outcome == "not_found" ? CaseCommand.RecordNegativeInspection : CaseCommand.RecordCandidate;
                c.Status = CaseOps.FromDomain(CaseLifecycle.Transition(CaseOps.ToDomain(c.Status), command));
                var inspection = new InspectionRecord
                {
                    Id = Guid.NewGuid(), HouseholdId = c.HouseholdId, CaseId = c.Id, TargetId = target.Id, Method = method,
                    Coverage = coverage, Scene = scene, Outcome = b.Outcome, ActorId = ctx.Actor.MemberId, OccurredAt = at,
                };
                var ev = CaseOps.Bump(db, c, b.Outcome == "not_found" ? "InspectionRecorded" : "CandidateRecorded",
                    new { target = target.DisplayCode, method, coverage, scene, outcome = b.Outcome, description = b.Description }, ctx.Actor, at, ctx.Now);
                inspection.EventId = ev.Id;
                db.Inspections.Add(inspection);
                if (b.Outcome == "candidate_found")
                    c.Candidate = Json.Write(new CandidateState(inspection.Id, target.Id, b.Description, at));
                await db.SaveChangesAsync();

                object? next = null;
                if (c.Status != CaseStatuses.CandidateFound)
                {
                    var top = (await new Recommendations(db).For(c)).Set.Targets.First();
                    next = new { targetId = top.Target?.Code, top.Label, top.Instruction, top.Basis, reasons = top.Reasons };
                }
                return new CommandResult(201, new
                {
                    caseId = Db.CaseNumber(c.Number), c.Version, eventId = ev.Id, c.Status, duplicate = false,
                    model = Recommender.ModelVersion, nextAction = next,
                    notice = c.Status == CaseStatuses.CandidateFound
                        ? "Candidate recorded. Compare it against the subject before declaring victory."
                        : null,
                }, c.Version);
            }, LatestVersion(db, id), requireVersion: true)).RequireAuthorization(Policies.Investigator);

        api.MapPost("/cases/{id}/identifications", (HttpContext http, string id, Commands commands, SockDb db) =>
            commands.Run<RecordIdentification>(http, async ctx =>
            {
                var c = await Load(db, id);
                RequireVersion(ctx, c);
                var decision = ctx.Body.Decision;
                if (decision is not ("confirm" or "reject" or "defer")) throw ApiError.BadRequest("decision must be confirm, reject or defer.");
                if (c.Candidate is null) throw ApiError.Unprocessable("No candidate is awaiting identification.", "candidate_found inspection");
                var candidate = Json.Read<CandidateState>(c.Candidate);
                var target = await db.Objects.SingleAsync(o => o.Id == candidate.TargetId);
                EventRecord ev;
                switch (decision)
                {
                    case "confirm":
                        var disposition = c.SubjectKind == "individual" ? Dispositions.Recovered : Dispositions.CountReconciled;
                        ev = await CaseOps.Close(db, c, disposition,
                            new { reason = disposition, via = "identification", inspection = candidate.InspectionId, recoveredFrom = target.DisplayCode, note = ctx.Body.Note },
                            ctx.Actor, ctx.Now, ctx.Now, CaseCommand.ConfirmMatch);
                        var subject = await db.Objects.SingleAsync(o => o.Id == c.SubjectId);
                        if (subject.Type is ObjectTypes.Sock or ObjectTypes.Group)
                            db.Edges.Add(new Edge
                            {
                                Id = Guid.NewGuid(), HouseholdId = c.HouseholdId, FromId = subject.Id, FromType = subject.Type,
                                Predicate = Predicates.RecoveredFrom, ToId = target.Id, ToType = target.Type, ValidFrom = ctx.Now, SourceEventId = ev.Id,
                            });
                        break;
                    case "reject":
                        c.Status = CaseOps.FromDomain(CaseLifecycle.Transition(CaseOps.ToDomain(c.Status), CaseCommand.RejectMatch));
                        c.Candidate = null;
                        ev = CaseOps.Bump(db, c, "IdentificationRejected", new { inspection = candidate.InspectionId, target = target.DisplayCode, note = ctx.Body.Note }, ctx.Actor, ctx.Now, ctx.Now);
                        break;
                    default:
                        CaseLifecycle.Transition(CaseOps.ToDomain(c.Status), CaseCommand.DeferMatch);
                        ev = CaseOps.Bump(db, c, "IdentificationDeferred", new { inspection = candidate.InspectionId, note = ctx.Body.Note }, ctx.Actor, ctx.Now, ctx.Now);
                        break;
                }
                await db.SaveChangesAsync();
                return new CommandResult(200, new
                {
                    caseId = Db.CaseNumber(c.Number), c.Version, eventId = ev.Id, c.Status, c.Disposition,
                    notice = decision switch
                    {
                        "confirm" when c.SubjectKind == "individual" => "Identity confirmed. The closing memorandum is being prepared.",
                        "confirm" => "Inventory reconciled. Individual identity unresolved.",
                        "reject" => "Not the subject. The investigation continues.",
                        _ => "Identification deferred. The candidate remains under review.",
                    },
                }, c.Version);
            }, LatestVersion(db, id), requireVersion: true)).RequireAuthorization(Policies.Investigator);

        api.MapPost("/cases/{id}/dispositions", (HttpContext http, string id, Commands commands, SockDb db) =>
            commands.Run<RecordDisposition>(http, async ctx =>
            {
                var c = await Load(db, id);
                RequireVersion(ctx, c);
                var b = ctx.Body;
                EventRecord ev;
                if (b.Action == "close")
                {
                    if (b.Reason is Dispositions.Recovered or Dispositions.CountReconciled)
                        throw ApiError.Unprocessable($"A {b.Reason} closure comes from an accepted identification or a complete count, not a declaration.",
                            b.Reason == Dispositions.Recovered ? "positive inspection and accepted identification" : "complete checkpoint");
                    if (b.Reason is not (Dispositions.FalseAlarm or Dispositions.WrittenOff))
                        throw ApiError.BadRequest("reason must be false_alarm or written_off.");
                    if (string.IsNullOrWhiteSpace(b.Note)) throw ApiError.BadRequest("note is required when closing without a recovery.");
                    string? evidence = null;
                    if (b.EvidenceId is not null)
                        evidence = (await db.Evidence.FirstOrDefaultAsync(e => e.Code == b.EvidenceId.ToUpper()) ?? throw new ApiError(422, "Unknown evidence", $"No evidence {b.EvidenceId}.")).Code;
                    ev = await CaseOps.Close(db, c, b.Reason, new { reason = b.Reason, note = b.Note, evidence }, ctx.Actor, ctx.Now, ctx.Now);
                }
                else if (b.Action == "reopen")
                {
                    if (string.IsNullOrWhiteSpace(b.Reason) || string.IsNullOrWhiteSpace(b.EvidenceId))
                        throw ApiError.Unprocessable("Reopening requires a reason and an evidence reference.", "reason and evidenceId");
                    var evidence = await db.Evidence.FirstOrDefaultAsync(e => e.Code == b.EvidenceId.ToUpper())
                        ?? throw new ApiError(422, "Unknown evidence", $"No evidence {b.EvidenceId}. Record it first with POST /evidence.");
                    c.Status = CaseOps.FromDomain(CaseLifecycle.Transition(CaseOps.ToDomain(c.Status), CaseCommand.Reopen, b.Reason, evidence.Code));
                    var previousDisposition = c.Disposition;
                    c.Disposition = null;
                    c.ClosedAt = null;
                    // The old briefing is kept and marked withdrawn; the next closure issues a new revision.
                    await db.Reports.Where(r => r.CaseId == c.Id && r.WithdrawnAt == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(r => r.WithdrawnAt, ctx.Now));
                    ev = CaseOps.Bump(db, c, "CaseReopened", new { reason = b.Reason, evidence = evidence.Code, previousDisposition }, ctx.Actor, ctx.Now, ctx.Now);
                    await db.Edges.Where(e => e.FromId == c.SubjectId && e.Predicate == Predicates.RecoveredFrom && e.ValidTo == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(e => e.ValidTo, ctx.Now));
                }
                else throw ApiError.BadRequest("action must be close or reopen.");

                try { await db.SaveChangesAsync(); }
                catch (DbUpdateException e) when (Db.IsUniqueViolation(e, "ux_cases_one_active_per_load_subject"))
                {
                    throw ApiError.Unprocessable("Another active case already covers this subject in this load.", "close the other case");
                }
                return new CommandResult(200, new
                {
                    caseId = Db.CaseNumber(c.Number), c.Version, eventId = ev.Id, c.Status, c.Disposition,
                    notice = b.Action == "reopen" ? "Previous declaration of victory withdrawn." : null,
                }, c.Version);
            }, LatestVersion(db, id), requireVersion: true)).RequireAuthorization(Policies.Investigator);
    }
}

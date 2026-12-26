using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Domain;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;

namespace Sock.Api.Features;

public sealed record RecordCorrection(
    string? Action, string? Reason, string? EvidenceId, DateTimeOffset? OccurredAt,
    // Amending a count
    bool? Complete, string? Scope, string? LocationId, ObservationInput[]? Observations,
    // Amending a search
    string? TargetId, string? Method, string? Coverage, string? Outcome, int? Scene, string? Description);

/// <summary>
/// POST /events/{id}/corrections (§10). A correction appends a SUPERSEDES record: the old row
/// is kept with the time it was superseded, a replacement row is added for an amendment, and
/// every conclusion built on it is recomputed: the load's cases, the case's estimates and,
/// for a closed case, a restated memo.
/// </summary>
public static class CorrectionEndpoints
{
    public static async Task<EventRecord?> FindEvent(SockDb db, string reference)
    {
        if (Guid.TryParse(reference, out var id)) return await db.Events.FirstOrDefaultAsync(e => e.Id == id);
        var hex = reference.Trim();
        if (hex.StartsWith("EV:", StringComparison.OrdinalIgnoreCase)) hex = hex[3..];
        if (hex.Length is < 8 or > 32 || !hex.All(Uri.IsHexDigit)) return null;
        // Reports cite events by the first eight hex digits of their id.
        var matches = await db.Events.FromSql($"SELECT * FROM events WHERE replace(id::text, '-', '') LIKE {hex.ToLowerInvariant() + "%"}").ToListAsync();
        return matches.Count == 1 ? matches[0] : null;
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/events/{reference}", async (string reference, SockDb db) =>
        {
            var ev = await FindEvent(db, reference);
            if (ev is null) return ApiError.NotFound().ToResult();
            var tz = (await db.Households.SingleAsync(h => h.Id == ev.HouseholdId)).TimeZone;
            var correctedBy = await db.Corrections.FirstOrDefaultAsync(x => x.TargetEventId == ev.Id);
            var corrects = await db.Corrections.FirstOrDefaultAsync(x => x.CorrectionEventId == ev.Id);
            async Task<object?> Describe(Correction? x) => x is null ? null : new
            {
                x.Id, x.Action, x.Reason, x.TargetKind, targetEventId = x.TargetEventId, correctionEventId = x.CorrectionEventId,
                evidence = (await db.Evidence.SingleAsync(e => e.Id == x.EvidenceId)).Code, recordedAt = Clock.Local(x.RecordedAt, tz),
                changes = JsonSerializer.Deserialize<JsonElement>(x.Changes),
            };
            return Results.Ok(new
            {
                ev.Id, reference = "EV:" + ev.Id.ToString("N")[..8], ev.StreamId, ev.Version, ev.Kind,
                occurredAt = Clock.Local(ev.OccurredAt, tz), recordedAt = Clock.Local(ev.RecordedAt, tz),
                payload = JsonSerializer.Deserialize<JsonElement>(ev.Payload),
                correctedBy = await Describe(correctedBy), corrects = await Describe(corrects),
            });
        }).RequireAuthorization(Policies.Viewer);

        api.MapPost("/events/{reference}/corrections", (HttpContext http, string reference, Commands commands, SockDb db) =>
            commands.Run<RecordCorrection>(http, async ctx =>
            {
                var ev = await FindEvent(db, reference) ?? throw ApiError.NotFound();
                var checkpoint = await db.Checkpoints.FirstOrDefaultAsync(c => c.EventId == ev.Id);
                if (checkpoint is not null) return await CorrectCheckpoint(db, ev, checkpoint, ctx);
                var inspection = await db.Inspections.FirstOrDefaultAsync(i => i.EventId == ev.Id);
                if (inspection is not null) return await CorrectInspection(db, ev, inspection, ctx);
                throw ApiError.Unprocessable(ev.Kind switch
                {
                    "CaseClosed" => "A closure is not corrected; reopen the case with a reason and evidence.",
                    "ObjectMoved" => "Record the move again with its real time; the earlier placement stays in the history.",
                    _ => $"{ev.Kind} records cannot be corrected. Counts and searches can.",
                }, ev.Kind == "CaseClosed" ? "reopen" : "a count or search event");
            }, async () =>
            {
                db.ChangeTracker.Clear();
                var ev = await FindEvent(db, reference);
                if (ev is null) return null;
                return await db.Loads.Where(l => l.Id == ev.StreamId).Select(l => (int?)l.Version).FirstOrDefaultAsync()
                    ?? await db.Cases.Where(c => c.Id == ev.StreamId).Select(c => (int?)c.Version).FirstOrDefaultAsync();
            }, requireVersion: true)).RequireAuthorization(Policies.Investigator);
    }

    static (string Action, string Reason) Validate(RecordCorrection b)
    {
        if (b.Action is not (CorrectionActions.Retract or CorrectionActions.Amend)) throw ApiError.BadRequest("action must be retract or amend.");
        var reason = (b.Reason ?? "").Trim();
        if (reason.Length is 0 or > 500) throw ApiError.BadRequest("reason is required (at most 500 characters): say what was wrong.");
        return (b.Action, reason);
    }

    static async Task<Evidence> CorrectionEvidence(SockDb db, Actor actor, RecordCorrection b, string note, DateTimeOffset now)
    {
        if (b.EvidenceId is not null)
            return await db.Evidence.FirstOrDefaultAsync(e => e.Code == b.EvidenceId.ToUpper())
                ?? throw new ApiError(422, "Unknown evidence", $"No evidence {b.EvidenceId}. Record it first with POST /evidence.");
        return await HouseholdEndpoints.NewEvidence(db, actor, "correction", note, now, now);
    }

    static async Task<CommandResult> CorrectCheckpoint(SockDb db, EventRecord ev, CheckpointRecord cp, CommandContext<RecordCorrection> ctx)
    {
        var (action, reason) = Validate(ctx.Body);
        var b = ctx.Body;
        var now = ctx.Now;
        var load = await db.Loads.SingleAsync(l => l.Id == cp.LoadId);
        var loadObj = await db.Objects.SingleAsync(o => o.Id == load.Id);
        if (ctx.ExpectedVersion != load.Version) throw ApiError.Stale(load.Version);
        if (cp.SupersededAt is not null)
        {
            var next = await db.Checkpoints.Where(c => c.LoadId == cp.LoadId && c.Sequence == cp.Sequence && c.SupersededAt == null).Select(c => (Guid?)c.EventId).FirstOrDefaultAsync();
            throw ApiError.Unprocessable($"{Labels.Checkpoint(cp.Sequence)} revision {cp.Revision} was already corrected.",
                next is { } n ? $"correct the current revision (event {n})" : "nothing left to correct: it was retracted");
        }
        if (b.TargetId is not null || b.Method is not null || b.Coverage is not null || b.Outcome is not null)
            throw ApiError.BadRequest("This event is a count. Amend occurredAt, complete, scope, locationId or observations.");

        var others = await db.Checkpoints.Where(c => c.LoadId == load.Id && c.SupersededAt == null && c.Id != cp.Id).ToListAsync();
        CheckpointRecord? replacement = null;
        List<LoadEndpoints.ObsLine>? lines = null;
        SockObject? location = null;
        if (action == CorrectionActions.Amend)
        {
            var at = b.OccurredAt ?? cp.OccurredAt;
            if (at > now.AddMinutes(5)) throw ApiError.BadRequest("A checkpoint cannot occur in the future.");
            if (at < load.OpenedAt) throw ApiError.Unprocessable("A checkpoint cannot occur before the load was opened.");
            if (b.LocationId is not null)
                location = await Objects.Resolve(db, b.LocationId, "locationId", ObjectTypes.Appliance, ObjectTypes.Container, ObjectTypes.Place, ObjectTypes.Garment);
            var scope = b.Scope?.Trim() ?? cp.Scope;
            if (scope.Length is 0 or > 200) throw ApiError.BadRequest("scope must be 1–200 characters.");
            if (b.OccurredAt is null && b.Complete is null && b.Scope is null && b.LocationId is null && b.Observations is null)
                throw ApiError.BadRequest("An amendment must change something: occurredAt, complete, scope, locationId or observations.");
            LoadEndpoints.RequireStageOrder(others, cp.Stage, at);
            lines = b.Observations is not null ? await LoadEndpoints.ParseObservations(db, b.Observations) : await LoadEndpoints.LinesFromRows(db, cp.Id);
            replacement = new CheckpointRecord
            {
                Id = Guid.NewGuid(), HouseholdId = cp.HouseholdId, LoadId = cp.LoadId, Sequence = cp.Sequence, Revision = cp.Revision + 1,
                Stage = cp.Stage, Scope = scope, Complete = b.Complete ?? cp.Complete, LocationId = location?.Id ?? cp.LocationId,
                OccurredAt = at, RecordedAt = now, SupersedesId = cp.Id,
            };
        }
        else if (b.OccurredAt is not null || b.Complete is not null || b.Scope is not null || b.LocationId is not null || b.Observations is not null)
            throw ApiError.BadRequest("A retraction withdraws the count as recorded in error; it takes only a reason (and optionally evidenceId).");

        var label = Labels.Checkpoint(cp.Sequence);
        var evidence = await CorrectionEvidence(db, ctx.Actor, b, $"Correction of {label} ({action}): {reason}", now);
        var correctionId = Guid.NewGuid();
        cp.SupersededAt = now;
        cp.SupersededBy = correctionId;
        await db.SaveChangesAsync(); // the old revision steps aside before its replacement takes the sequence

        load.Version++;
        var correctionEvent = EventLog.Append(db, cp.HouseholdId, load.Id, load.Version, "CheckpointCorrected", new
        {
            sequence = cp.Sequence, revision = replacement?.Revision, action, reason, evidence = evidence.Code,
            correction = correctionId, supersedes = ev.Id, occurredAt = replacement?.OccurredAt,
        }, ctx.Actor.MemberId, now, now);

        CheckpointResult? stored = null;
        Sock.Domain.ReconcileResult? amendedResult = null;
        var manifest = await LoadEndpoints.ReadManifest(db, load.Id);
        if (replacement is not null)
        {
            replacement.EvidenceId = evidence.Id;
            replacement.EventId = correctionEvent.Id;
            var (result, s, rows) = LoadEndpoints.Reconcile(manifest, replacement, lines!);
            (amendedResult, stored) = (result, s);
            db.Checkpoints.Add(replacement);
            db.Observations.AddRange(rows);
        }
        db.Corrections.Add(new Correction
        {
            Id = correctionId, HouseholdId = cp.HouseholdId, TargetEventId = ev.Id, CorrectionEventId = correctionEvent.Id,
            TargetKind = "checkpoint", Action = action, Reason = reason, EvidenceId = evidence.Id, ActorId = ctx.Actor.MemberId, RecordedAt = now,
            Changes = Json.Write(new
            {
                checkpoint = label, fromRevision = cp.Revision, toRevision = replacement?.Revision,
                occurredAt = b.OccurredAt, complete = b.Complete, scope = b.Scope, locationId = location?.DisplayCode,
                observations = b.Observations is null ? null : "replaced",
            }),
        });
        await db.SaveChangesAsync();

        // Dependent conclusions: the stage, the load's cases, and every case's estimates or memo.
        var current = await db.Checkpoints.Where(c => c.LoadId == load.Id && c.SupersededAt == null).ToListAsync();
        load.Stage = current.Count == 0 ? LoadStages.Planned : current.MaxBy(c => LoadStages.IndexOf(c.Stage))!.Stage;
        var closure = new LoadEndpoints.CorrectionClosure(correctionId, evidence.Code, reason);
        var deciding = current.Where(c => c.Complete).MaxBy(c => (c.OccurredAt, c.Sequence));
        var changes = new LoadEndpoints.CaseChanges();
        if (deciding is not null)
        {
            var result = deciding.Id == replacement?.Id ? amendedResult!
                : LoadEndpoints.Reconcile(manifest, new CheckpointRecord { Complete = deciding.Complete, HouseholdId = deciding.HouseholdId },
                    await LoadEndpoints.LinesFromRows(db, deciding.Id)).Result;
            changes = await LoadEndpoints.ApplyToCases(db, load, loadObj, deciding, result, manifest.SlotRows, ctx.Actor, now, closure);
        }
        else
        {
            foreach (var c in await db.Cases.Where(c => c.LoadId == load.Id && c.Status != CaseStatuses.Closed).ToListAsync())
            {
                await CaseOps.Close(db, c, Dispositions.FalseAlarm,
                    new { reason = Dispositions.FalseAlarm, via = "correction", correction = correctionId, evidence = evidence.Code, note = "No complete count supports the shortage any more." },
                    ctx.Actor, now, now);
                changes.Closed.Add(Db.CaseNumber(c.Number));
            }
        }
        var touched = changes.Opened.Concat(changes.Updated).Concat(changes.Refined).Concat(changes.Closed).ToHashSet();
        foreach (var c in await db.Cases.Where(c => c.LoadId == load.Id).OrderBy(c => c.Number).ToListAsync())
        {
            var number = Db.CaseNumber(c.Number);
            if (touched.Contains(number)) continue;
            CaseOps.Annotate(db, c, "CorrectionApplied", new { correction = correctionId, checkpoint = label, action, reason, evidence = evidence.Code }, ctx.Actor, now);
            changes.Annotated.Add(number);
        }
        if (load.Stage == LoadStages.Folding && await CaseOps.MaybeReconcileLoad(db, load.Id))
        {
            load.Version++;
            EventLog.Append(db, cp.HouseholdId, load.Id, load.Version, "LoadReconciled", new { correction = correctionId }, ctx.Actor.MemberId, now, now);
        }
        await db.SaveChangesAsync();

        return new CommandResult(201, new
        {
            correctionId, eventId = correctionEvent.Id, action, target = label, load = loadObj.DisplayCode, loadVersion = load.Version, loadStage = load.Stage,
            evidence = evidence.Code, revision = replacement?.Revision, result = stored, cases = changes,
            notice = action == CorrectionActions.Retract
                ? $"{label} withdrawn as recorded in error. The original stays in the history, marked superseded."
                : $"{label} restated as revision {replacement!.Revision}. Conclusions built on the earlier revision were recomputed.",
        }, load.Version, $"/api/v1/events/{correctionEvent.Id}");
    }

    static async Task<CommandResult> CorrectInspection(SockDb db, EventRecord ev, InspectionRecord insp, CommandContext<RecordCorrection> ctx)
    {
        var (action, reason) = Validate(ctx.Body);
        var b = ctx.Body;
        var now = ctx.Now;
        var c = await db.Cases.SingleAsync(x => x.Id == insp.CaseId);
        if (ctx.ExpectedVersion != c.Version) throw ApiError.Stale(c.Version);
        if (insp.SupersededAt is not null)
            throw ApiError.Unprocessable("This search was already corrected.", "correct the current revision");
        if (b.Complete is not null || b.Scope is not null || b.LocationId is not null || b.Observations is not null)
            throw ApiError.BadRequest("This event is a search. Amend targetId, method, coverage, outcome, scene or occurredAt.");

        var oldTarget = await db.Objects.SingleAsync(o => o.Id == insp.TargetId);
        InspectionRecord? replacement = null;
        SockObject target = oldTarget;
        if (action == CorrectionActions.Amend)
        {
            if (b.TargetId is null && b.Method is null && b.Coverage is null && b.Outcome is null && b.Scene is null && b.OccurredAt is null)
                throw ApiError.BadRequest("An amendment must change something: targetId, method, coverage, outcome, scene or occurredAt.");
            if (b.TargetId is not null)
                target = await Objects.Resolve(db, b.TargetId, "targetId", ObjectTypes.Garment, ObjectTypes.Container, ObjectTypes.Appliance, ObjectTypes.Place);
            var outcome = b.Outcome ?? insp.Outcome;
            if (outcome is not ("not_found" or "candidate_found")) throw ApiError.BadRequest("outcome must be not_found or candidate_found.");
            var at = b.OccurredAt ?? insp.OccurredAt;
            if (at > now.AddMinutes(5)) throw ApiError.BadRequest("A search cannot occur in the future.");
            replacement = new InspectionRecord
            {
                Id = Guid.NewGuid(), HouseholdId = insp.HouseholdId, CaseId = c.Id, TargetId = target.Id,
                Method = (b.Method ?? insp.Method).Trim().ToLowerInvariant(), Coverage = (b.Coverage ?? insp.Coverage).Trim().ToLowerInvariant(),
                Scene = b.Scene ?? insp.Scene, Outcome = outcome, ActorId = insp.ActorId, OccurredAt = at, RecordedAt = now,
                Revision = insp.Revision + 1, SupersedesId = insp.Id,
            };
        }
        else if (b.TargetId is not null || b.Method is not null || b.Coverage is not null || b.Outcome is not null || b.Scene is not null || b.OccurredAt is not null)
            throw ApiError.BadRequest("A retraction withdraws the search as recorded in error; it takes only a reason (and optionally evidenceId).");

        var evidence = await CorrectionEvidence(db, ctx.Actor, b, $"Correction of the {oldTarget.DisplayCode} search ({action}): {reason}", now);
        var correctionId = Guid.NewGuid();
        insp.SupersededAt = now;
        insp.SupersededBy = correctionId;
        await db.SaveChangesAsync();

        var candidate = c.Candidate is null ? null : Json.Read<CandidateState>(c.Candidate);
        var closing = await db.Events.Where(e => e.StreamId == c.Id && e.Kind == "CaseClosed").OrderByDescending(e => e.Version).FirstOrDefaultAsync();
        var closedVia = c.Status == CaseStatuses.Closed && closing is not null
            && Json.Read<Dictionary<string, JsonElement>>(closing.Payload).TryGetValue("inspection", out var via) && via.ToString() == insp.Id.ToString();
        var nowCandidate = replacement?.Outcome == "candidate_found";
        var payload = new { correction = correctionId, action, reason, evidence = evidence.Code, target = oldTarget.DisplayCode, replacementTarget = replacement is null ? null : target.DisplayCode };
        EventRecord caseEvent;
        string notice;
        if (closedVia && !nowCandidate)
        {
            // The recovery rested on this search: the declaration of victory is withdrawn.
            caseEvent = await CaseOps.Reopen(db, c, $"Correction: {reason}", evidence.Code, payload, ctx.Actor, now);
            notice = "Previous declaration of victory withdrawn. The search it rested on was corrected.";
        }
        else if (closedVia)
        {
            caseEvent = CaseOps.Annotate(db, c, "CorrectionApplied", payload, ctx.Actor, now);
            if (target.Id != oldTarget.Id)
            {
                var subject = await db.Objects.SingleAsync(o => o.Id == c.SubjectId);
                foreach (var e in await db.Edges.Current().Where(e => e.FromId == c.SubjectId && e.Predicate == Predicates.RecoveredFrom).ToListAsync())
                    await EdgeHistory.End(db, e, now, now, caseEvent.Id);
                db.Edges.Add(EdgeHistory.New(c.HouseholdId, subject, Predicates.RecoveredFrom, target, now, now, caseEvent.Id));
            }
            notice = "The recovery stands. The memo will be restated with the corrected search.";
        }
        else if (c.Status == CaseStatuses.CandidateFound && candidate?.InspectionId == insp.Id)
        {
            if (nowCandidate)
            {
                c.Candidate = Json.Write(new CandidateState(replacement!.Id, target.Id, candidate.Description, replacement.OccurredAt));
                notice = "Candidate restated. It still awaits identification.";
            }
            else
            {
                c.Status = CaseOps.FromDomain(CaseLifecycle.Transition(CaseOps.ToDomain(c.Status), CaseCommand.RejectMatch));
                c.Candidate = null;
                notice = "The candidate was withdrawn with the search that produced it. The investigation continues.";
            }
            caseEvent = CaseOps.Bump(db, c, "CorrectionApplied", payload, ctx.Actor, now, now);
        }
        else if (nowCandidate && c.Status != CaseStatuses.Closed)
        {
            c.Status = CaseOps.FromDomain(CaseLifecycle.Transition(CaseOps.ToDomain(c.Status), CaseCommand.RecordCandidate));
            c.Candidate = Json.Write(new CandidateState(replacement!.Id, target.Id, b.Description, replacement.OccurredAt));
            caseEvent = CaseOps.Bump(db, c, "CorrectionApplied", payload, ctx.Actor, now, now);
            notice = "Restated as a candidate find. Compare it against the subject before declaring victory.";
        }
        else
        {
            caseEvent = CaseOps.Annotate(db, c, "CorrectionApplied", payload, ctx.Actor, now);
            notice = action == CorrectionActions.Retract
                ? $"The {oldTarget.DisplayCode} search is withdrawn as recorded in error. It no longer counts against {oldTarget.DisplayCode}."
                : "Search restated. The recommendations were recomputed.";
        }

        if (replacement is not null)
        {
            replacement.EventId = caseEvent.Id;
            db.Inspections.Add(replacement);
        }
        db.Corrections.Add(new Correction
        {
            Id = correctionId, HouseholdId = insp.HouseholdId, TargetEventId = ev.Id, CorrectionEventId = caseEvent.Id,
            TargetKind = "inspection", Action = action, Reason = reason, EvidenceId = evidence.Id, ActorId = ctx.Actor.MemberId, RecordedAt = now,
            Changes = Json.Write(new
            {
                fromRevision = insp.Revision, toRevision = replacement?.Revision, targetId = b.TargetId is null ? null : target.DisplayCode,
                b.Method, b.Coverage, b.Outcome, b.Scene, b.OccurredAt,
            }),
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException e) when (Db.IsUniqueViolation(e, "ux_inspections_no_repeated_glance"))
        {
            throw ApiError.Unprocessable("An identical search is already recorded for this case. Amend to a different method, coverage or scene.");
        }

        return new CommandResult(201, new
        {
            correctionId, eventId = caseEvent.Id, action, caseId = Db.CaseNumber(c.Number), c.Version, c.Status, c.Disposition,
            evidence = evidence.Code, revision = replacement?.Revision, notice,
        }, c.Version, $"/api/v1/events/{caseEvent.Id}");
    }
}

using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Api.Features;

/// <summary>Case mutations. Each one bumps the case version, appends one event and queues its background work.</summary>
public static class CaseOps
{
    public static CaseStatus ToDomain(string s) => s switch
    {
        CaseStatuses.Open => CaseStatus.Open,
        CaseStatuses.Investigating => CaseStatus.Investigating,
        CaseStatuses.CandidateFound => CaseStatus.CandidateFound,
        CaseStatuses.Closed => CaseStatus.Closed,
        _ => throw new InvalidOperationException(s),
    };

    public static string FromDomain(CaseStatus s) => s switch
    {
        CaseStatus.Open => CaseStatuses.Open,
        CaseStatus.Investigating => CaseStatuses.Investigating,
        CaseStatus.CandidateFound => CaseStatuses.CandidateFound,
        _ => CaseStatuses.Closed,
    };

    public static async Task<CaseRecord> Open(SockDb db, Guid household, Guid loadId, Guid subjectId, string subjectKind, int quantity,
        CheckpointRecord checkpoint, Actor actor, DateTimeOffset now, object payload)
    {
        var c = new CaseRecord
        {
            Id = Guid.NewGuid(), HouseholdId = household, Number = await Db.NextNumber(db, household, "case"),
            LoadId = loadId, SubjectId = subjectId, SubjectKind = subjectKind, MissingQuantity = quantity,
            Status = CaseStatuses.Open, Version = 1, OpenedCheckpointId = checkpoint.Id, OpenedAt = checkpoint.OccurredAt,
        };
        db.Cases.Add(c);
        EventLog.Append(db, household, c.Id, 1, "CaseOpened", payload, actor.MemberId, checkpoint.OccurredAt, now);
        OutboxWriter.Estimates(db, c, now);
        return c;
    }

    /// <summary>Appends an event at the next case version. Does not change status.</summary>
    public static EventRecord Bump(SockDb db, CaseRecord c, string kind, object payload, Actor actor, DateTimeOffset occurredAt, DateTimeOffset now)
    {
        c.Version++;
        var ev = EventLog.Append(db, c.HouseholdId, c.Id, c.Version, kind, payload, actor.MemberId, occurredAt, now);
        if (c.Status != CaseStatuses.Closed) OutboxWriter.Estimates(db, c, now);
        return ev;
    }

    public static async Task<EventRecord> Close(SockDb db, CaseRecord c, string disposition, object payload, Actor actor,
        DateTimeOffset occurredAt, DateTimeOffset now, CaseCommand command = CaseCommand.Close)
    {
        c.Status = FromDomain(CaseLifecycle.Transition(ToDomain(c.Status), command, reason: disposition));
        c.Disposition = disposition;
        c.Candidate = null;
        c.ClosedAt = occurredAt;
        var ev = Bump(db, c, "CaseClosed", payload, actor, occurredAt, now);
        OutboxWriter.Report(db, c, now);
        if (await MaybeReconcileLoad(db, c.LoadId))
        {
            var load = await db.Loads.SingleAsync(l => l.Id == c.LoadId);
            load.Version++;
            EventLog.Append(db, c.HouseholdId, load.Id, load.Version, "LoadReconciled", new { closedCase = Db.CaseNumber(c.Number) },
                actor.MemberId, occurredAt, now);
        }
        return ev;
    }

    /// <summary>Sets the stage to reconciled if it applies; the caller records the load event.</summary>
    public static async Task<bool> MaybeReconcileLoad(SockDb db, Guid loadId)
    {
        var load = await db.Loads.SingleAsync(l => l.Id == loadId);
        if (load.Stage != LoadStages.Folding) return false;
        var tracked = db.ChangeTracker.Entries<CaseRecord>().Select(e => e.Entity).Where(c => c.LoadId == loadId).ToList();
        var trackedIds = tracked.Select(c => c.Id).ToList();
        var otherActive = await db.Cases.AnyAsync(c => c.LoadId == loadId && c.Status != CaseStatuses.Closed && !trackedIds.Contains(c.Id));
        if (otherActive || tracked.Any(c => c.Status != CaseStatuses.Closed)) return false;
        load.Stage = LoadStages.Reconciled;
        return true;
    }
}

using Microsoft.EntityFrameworkCore;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record ReportSentence(string Text, IReadOnlyList<string> Refs);
public sealed record ReportBody(string Title, string CaseNumber, string Disposition, int BasisVersion, IReadOnlyList<ReportSentence> Sentences);

/// <summary>
/// Template closing memorandum. Every sentence is assembled from stored records and cites
/// them; nothing is written that the records do not support.
/// </summary>
public sealed class ReportWriter(SockDb db)
{
    public async Task<ReportBody> Compose(CaseRecord c, CancellationToken ct = default)
    {
        var household = await db.Households.SingleAsync(h => h.Id == c.HouseholdId, ct);
        var tz = household.TimeZone;
        string T(DateTimeOffset t) => Clock.Local(t, tz).ToString("yyyy-MM-dd HH:mm");

        var facts = await CaseFacts.Read(db, c, ct);
        var state = Replay.At(facts, Sock.Domain.Cutoff.Current);
        var subject = facts.Objects[c.SubjectId];
        var load = facts.Load;
        var stops = state.EvidenceStops!;
        var events = await db.Events.Where(e => e.StreamId == c.Id).OrderBy(e => e.Version).ToListAsync(ct);
        var inspections = facts.Inspections.Where(x => x.Row.SupersededAt is null)
            .Select(x => new { i = x.Row, t = facts.Objects[x.Row.TargetId] }).OrderBy(x => x.i.OccurredAt).ToList();
        var shortCount = stops.FirstShort is { } fs
            ? facts.Checkpoints.First(x => x.Row.SupersededAt is null && x.Row.Sequence == fs.Checkpoint) : null;

        string Cp(Sighting s) => s.Evidence ?? Labels.Checkpoint(s.Checkpoint);
        string Ev(Guid id) => "EV:" + id.ToString("N")[..8];
        var s = new List<ReportSentence>();
        if (stops.FirstShort is { } first && shortCount is not null)
        {
            s.Add(new($"At {T(shortCount.Row.OccurredAt)} the complete {first.Stage} count of load {load.DisplayCode} accounted for {shortCount.Result.Matched} of {shortCount.Result.Expected} expected items.",
                [Cp(first), Ev(events[0].Id)]));
            s.Add(stops.LastSeen is { } seen
                ? new($"{subject.DisplayCode} was last positively counted at the {seen.Stage} checkpoint at {T(facts.Checkpoints.First(x => x.Row.SupersededAt is null && x.Row.Sequence == seen.Checkpoint).Row.OccurredAt)}.", [Cp(seen)])
                : new($"No checkpoint before the short count positively identified {subject.DisplayCode}.", [Cp(first)]));
            var late = new[] { stops.LastSeen, stops.FirstShort }.Where(x => x is not null)
                .Select(x => facts.Checkpoints.First(y => y.Row.SupersededAt is null && y.Row.Sequence == x!.Checkpoint))
                .Where(x => (x.Row.RecordedAt - x.Row.OccurredAt).TotalMinutes > 30).ToList();
            foreach (var x in late)
                s.Add(new($"The {x.Row.Stage} count ({Labels.Checkpoint(x.Row.Sequence)}) was entered {(int)(x.Row.RecordedAt - x.Row.OccurredAt).TotalMinutes} minutes after it was taken; it is placed where it happened.",
                    [x.EvidenceCode ?? Labels.Checkpoint(x.Row.Sequence)]));
        }
        else
            s.Add(new($"No current count shows {subject.DisplayCode} short: the count that opened this case was corrected or retracted.",
                [Ev(events[0].Id), .. facts.Corrections.Select(x => facts.EvidenceCodes[x.EvidenceId]).Distinct()]));

        var misses = inspections.Where(x => x.i.Outcome == "not_found").ToList();
        if (misses.Count > 0)
            s.Add(new($"{misses.Count} search{(misses.Count == 1 ? "" : "es")} found nothing: {string.Join("; ", misses.Select(x => $"{x.t.DisplayCode} ({x.i.Method}, {x.i.Coverage})"))}.",
                misses.Select(x => Ev(x.i.EventId)).ToList()));

        var closing = events.LastOrDefault(e => e.Kind == "CaseClosed");
        var closingPayload = closing is null ? null : Json.Read<Dictionary<string, System.Text.Json.JsonElement>>(closing.Payload);
        string? P(string k) => closingPayload is not null && closingPayload.TryGetValue(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
        var closingRefs = closing is null ? new List<string>() : [Ev(closing.Id)];
        if (P("evidence") is { } ev) closingRefs.Add(ev);

        switch (c.Disposition)
        {
            case Dispositions.Recovered:
                var found = inspections.LastOrDefault(x => x.i.Outcome == "candidate_found");
                s.Add(found is null
                    ? new($"{subject.DisplayCode} was counted again and the case closed as recovered.", closingRefs)
                    : new($"{subject.DisplayCode} was recovered from {found.t.DisplayCode} by {found.i.Method} ({found.i.Coverage}), and its identity was confirmed.",
                        [Ev(found.i.EventId), .. closingRefs]));
                var appliancesCleared = misses.Where(x => x.t.Type == ObjectTypes.Appliance).Select(x => x.t.DisplayCode).Distinct().ToList();
                if (found is not null && found.t.Type != ObjectTypes.Appliance && appliancesCleared.Count > 0)
                    s.Add(new($"The Bureau withdraws its suspicion of {string.Join(" and ", appliancesCleared)}.", [Ev(found.i.EventId)]));
                break;
            case Dispositions.CountReconciled:
                s.Add(new(c.SubjectKind == "individual"
                    ? $"A later complete count accounted for {subject.DisplayCode}. Inventory reconciled."
                    : "Inventory reconciled. Individual identity unresolved.", closingRefs));
                break;
            case Dispositions.FalseAlarm:
                s.Add(new($"The shortage was withdrawn as a false alarm: {P("note") ?? "no further note"}.", closingRefs));
                break;
            case Dispositions.WrittenOff:
                s.Add(new($"The case was written off: {P("note") ?? "no further note"}. The loss remains in the household record as unresolved.", closingRefs));
                break;
        }

        return new($"Closing memorandum · {Db.CaseNumber(c.Number)}", Db.CaseNumber(c.Number), c.Disposition ?? "open", c.Version, s);
    }

    /// <summary>Issues the revision for this basis version once. Returns false if it already exists or the case moved on.</summary>
    public async Task<bool> Issue(Guid caseId, int basisVersion, DateTimeOffset now, CancellationToken ct = default)
    {
        var c = await db.Cases.SingleAsync(x => x.Id == caseId, ct);
        if (c.Version != basisVersion || c.Status != CaseStatuses.Closed) return false; // superseded
        if (await db.Reports.AnyAsync(r => r.CaseId == caseId && r.BasisVersion == basisVersion, ct)) return false;
        var body = await Compose(c, ct);
        var revision = (await db.Reports.Where(r => r.CaseId == caseId).MaxAsync(r => (int?)r.Revision, ct) ?? 0) + 1;
        // The previous memo is kept, marked as restated by this revision.
        foreach (var prev in await db.Reports.Where(r => r.CaseId == caseId && r.WithdrawnAt == null && r.SupersededAt == null).ToListAsync(ct))
        {
            prev.SupersededAt = now;
            prev.Note = $"Restated by revision {revision} after the record changed.";
        }
        db.Reports.Add(new Report
        {
            Id = Guid.NewGuid(), HouseholdId = c.HouseholdId, CaseId = c.Id, Revision = revision,
            BasisVersion = basisVersion, Body = Json.Write(body), IssuedAt = now,
        });
        return true;
    }
}

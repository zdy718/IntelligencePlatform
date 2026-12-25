using Microsoft.EntityFrameworkCore;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record ObjectRef(Guid Id, string Code, string Type, string? Name);
public sealed record LoadRef(Guid Id, string Code, string Stage);
public sealed record Sighting(int Checkpoint, string Stage, DateTimeOffset At, ObjectRef? Location, string? Evidence, string Statement);
public sealed record EvidenceStops(Sighting? LastSeen, Sighting FirstShort, string Summary);
public sealed record InspectionView(Guid Id, Guid EventId, ObjectRef Target, string Method, string Coverage, int Scene, string Outcome, DateTimeOffset OccurredAt, string Investigator);
public sealed record CandidateView(Guid InspectionId, ObjectRef Target, string? Description, DateTimeOffset At);
public sealed record CandidateState(Guid InspectionId, Guid TargetId, string? Description, DateTimeOffset At);

public sealed record CaseView(
    Guid Id, string Number, string Status, string? Disposition, int Version,
    ObjectRef Subject, string SubjectKind, int MissingQuantity, LoadRef Load,
    string Discrepancy, EvidenceStops EvidenceStops, CandidateView? Candidate,
    IReadOnlyList<string> AvailableActions, IReadOnlyList<InspectionView> Inspections,
    DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, int? LatestReportRevision);

public sealed record CheckpointResult(
    string Status, int Expected, int Observed, int Matched, int Shortage, int Surplus, int LowerBound,
    string SubjectKind, IReadOnlyList<string> DefinitelyMissing, IReadOnlyList<string> PossiblyMissing, string Summary);

public static class Clock
{
    public static DateTimeOffset Local(DateTimeOffset t, string timeZone) =>
        TimeZoneInfo.ConvertTime(t, TimeZoneInfo.FindSystemTimeZoneById(timeZone));

    public static bool IsValidZone(string tz)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(tz); return true; }
        catch (Exception) { return false; }
    }
}

public static class Labels
{
    public static ObjectRef Ref(SockObject o) => new(o.Id, o.DisplayCode, o.Type, Name(o));

    public static string? Name(SockObject o)
    {
        try
        {
            var attrs = Json.Read<Dictionary<string, System.Text.Json.JsonElement>>(o.Attributes);
            return attrs.TryGetValue("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String ? n.GetString() : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    public static string Label(SockObject o) => Name(o) is { } n ? $"{o.DisplayCode} · {n}" : o.DisplayCode;
    public static string Checkpoint(int seq) => $"CP{seq}";
}

/// <summary>Reads the case picture: discrepancy, where the evidence stops, inspections and available actions.</summary>
public sealed class CaseQueries(SockDb db)
{
    public async Task<CaseRecord?> Find(string idOrNumber, CancellationToken ct = default)
    {
        if (Guid.TryParse(idOrNumber, out var id)) return await db.Cases.FirstOrDefaultAsync(c => c.Id == id, ct);
        var s = idOrNumber.Trim().ToUpperInvariant();
        if (s.StartsWith('C') && int.TryParse(s[1..], out var n)) return await db.Cases.FirstOrDefaultAsync(c => c.Number == n, ct);
        return null;
    }

    public async Task<CaseView> View(CaseRecord c, string timeZone, string? role, CancellationToken ct = default)
    {
        var load = await db.Objects.SingleAsync(o => o.Id == c.LoadId, ct);
        var loadState = await db.Loads.SingleAsync(l => l.Id == c.LoadId, ct);
        var subject = await db.Objects.SingleAsync(o => o.Id == c.SubjectId, ct);
        var stops = await EvidenceStops(c, ct);
        var opening = await db.Checkpoints.SingleAsync(x => x.Id == c.OpenedCheckpointId, ct);
        var result = Json.Read<CheckpointResult>(opening.Result);

        var inspections = await (
            from i in db.Inspections
            join t in db.Objects on i.TargetId equals t.Id
            join m in db.Members on i.ActorId equals m.Id
            where i.CaseId == c.Id
            orderby i.OccurredAt, i.Id
            select new { i, t, m.Pseudonym }).ToListAsync(ct);

        CandidateView? candidate = null;
        if (c.Candidate is not null)
        {
            var st = Json.Read<CandidateState>(c.Candidate);
            var target = await db.Objects.SingleAsync(o => o.Id == st.TargetId, ct);
            candidate = new(st.InspectionId, Labels.Ref(target), st.Description, Clock.Local(st.At, timeZone));
        }

        var latestReport = await db.Reports.Where(r => r.CaseId == c.Id).MaxAsync(r => (int?)r.Revision, ct);
        var unit = c.SubjectKind == "individual" ? "" : $" ({c.MissingQuantity} unresolved)";
        return new CaseView(
            c.Id, Db.CaseNumber(c.Number), c.Status, c.Disposition, c.Version,
            Labels.Ref(subject), c.SubjectKind, c.MissingQuantity,
            new LoadRef(load.Id, load.DisplayCode, loadState.Stage),
            $"{result.Expected} entered · {result.Matched} accounted for{unit}" + (result.Surplus > 0 ? $" · {result.Surplus} surplus" : ""),
            Localize(stops, timeZone), candidate, Actions(c.Status, role),
            inspections.Select(x => new InspectionView(x.i.Id, x.i.EventId, Labels.Ref(x.t), x.i.Method, x.i.Coverage, x.i.Scene,
                x.i.Outcome, Clock.Local(x.i.OccurredAt, timeZone), x.Pseudonym)).ToList(),
            Clock.Local(c.OpenedAt, timeZone), c.ClosedAt is { } closed ? Clock.Local(closed, timeZone) : null, latestReport);
    }

    static EvidenceStops Localize(EvidenceStops s, string tz)
    {
        Sighting L(Sighting x) => x with { At = Clock.Local(x.At, tz) };
        return s with { LastSeen = s.LastSeen is { } ls ? L(ls) : null, FirstShort = L(s.FirstShort) };
    }

    public static IReadOnlyList<string> Actions(string status, string? role)
    {
        if (role is not (Roles.Owner or Roles.Investigator)) return [];
        return status switch
        {
            CaseStatuses.Open or CaseStatuses.Investigating => ["record_inspection", "close"],
            CaseStatuses.CandidateFound => ["identify", "record_inspection"],
            CaseStatuses.Closed => ["reopen"],
            _ => [],
        };
    }

    /// <summary>The last checkpoint that positively counted the subject, and the first that came up short.</summary>
    public async Task<EvidenceStops> EvidenceStops(CaseRecord c, CancellationToken ct = default)
    {
        var checkpoints = await db.Checkpoints.Where(x => x.LoadId == c.LoadId).OrderBy(x => x.Sequence).ToListAsync(ct);
        var opening = checkpoints.Single(x => x.Id == c.OpenedCheckpointId);
        var locations = await LocationRefs(checkpoints, ct);
        var evidence = await EvidenceCodes(checkpoints, ct);

        CheckpointRecord? lastSeen = null;
        if (c.SubjectKind == "individual")
        {
            var seenAt = await db.Observations.Where(o => o.SubjectId == c.SubjectId)
                .Select(o => o.CheckpointId).ToListAsync(ct);
            lastSeen = checkpoints.Where(x => x.Sequence < opening.Sequence && seenAt.Contains(x.Id)).LastOrDefault();
        }
        else
        {
            lastSeen = checkpoints.Where(x => x.Sequence < opening.Sequence && x.Complete
                && Json.Read<CheckpointResult>(x.Result).Shortage == 0).LastOrDefault();
        }

        Sighting S(CheckpointRecord x, string statement) =>
            new(x.Sequence, x.Stage, x.OccurredAt, x.LocationId is { } l ? locations[l] : null,
                x.EvidenceId is { } e ? evidence[e] : null, statement);

        var openingResult = Json.Read<CheckpointResult>(opening.Result);
        var first = S(opening, $"Complete {opening.Stage} count: {openingResult.Matched} of {openingResult.Expected} accounted for.");
        var last = lastSeen is null ? null : S(lastSeen, c.SubjectKind == "individual"
            ? $"Positively identified at the {lastSeen.Stage} checkpoint."
            : $"Complete {lastSeen.Stage} count balanced.");
        var summary = last is null
            ? $"No checkpoint before {Labels.Checkpoint(opening.Sequence)} positively counted the subject. The evidence stops at intake."
            : $"The evidence stops between {Labels.Checkpoint(last.Checkpoint)} ({last.Stage}) and {Labels.Checkpoint(first.Checkpoint)} ({first.Stage}).";
        return new(last, first, summary);
    }

    async Task<Dictionary<Guid, ObjectRef>> LocationRefs(IEnumerable<CheckpointRecord> cps, CancellationToken ct)
    {
        var ids = cps.Where(x => x.LocationId.HasValue).Select(x => x.LocationId!.Value).Distinct().ToList();
        return (await db.Objects.Where(o => ids.Contains(o.Id)).ToListAsync(ct)).ToDictionary(o => o.Id, Labels.Ref);
    }

    async Task<Dictionary<Guid, string>> EvidenceCodes(IEnumerable<CheckpointRecord> cps, CancellationToken ct)
    {
        var ids = cps.Where(x => x.EvidenceId.HasValue).Select(x => x.EvidenceId!.Value).Distinct().ToList();
        return await db.Evidence.Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
    }
}

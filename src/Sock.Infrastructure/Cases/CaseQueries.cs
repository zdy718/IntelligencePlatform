using Microsoft.EntityFrameworkCore;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record ObjectRef(Guid Id, string Code, string Type, string? Name);
public sealed record LoadRef(Guid Id, string Code, string Stage);
public sealed record Sighting(int Checkpoint, string Stage, DateTimeOffset At, ObjectRef? Location, string? Evidence, string Statement,
    int Revision = 1, bool LearnedLater = false);
public sealed record EvidenceStops(Sighting? LastSeen, Sighting? FirstShort, string Summary, Sighting? ResolvedBy = null);
public sealed record InspectionView(Guid Id, Guid EventId, ObjectRef Target, string Method, string Coverage, int Scene, string Outcome,
    DateTimeOffset OccurredAt, string Investigator, DateTimeOffset RecordedAt, int Revision, bool LearnedLater);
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
        var facts = await CaseFacts.Read(db, c, ct);
        var now = Replay.At(facts, Sock.Domain.Cutoff.Current);
        var loadState = await db.Loads.SingleAsync(l => l.Id == c.LoadId, ct);
        var subject = facts.Objects[c.SubjectId];

        CandidateView? candidate = null;
        if (c.Candidate is not null)
        {
            var st = Json.Read<CandidateState>(c.Candidate);
            candidate = new(st.InspectionId, Labels.Ref(facts.Objects[st.TargetId]), st.Description, Clock.Local(st.At, timeZone));
        }

        var latestReport = await db.Reports.Where(r => r.CaseId == c.Id).MaxAsync(r => (int?)r.Revision, ct);
        return new CaseView(
            c.Id, Db.CaseNumber(c.Number), c.Status, c.Disposition, c.Version,
            Labels.Ref(subject), c.SubjectKind, c.MissingQuantity,
            new LoadRef(facts.Load.Id, facts.Load.DisplayCode, loadState.Stage),
            now.Discrepancy ?? "No complete count is on record.",
            now.EvidenceStops!, candidate, Actions(c.Status, role), now.Inspections,
            Clock.Local(c.OpenedAt, timeZone), c.ClosedAt is { } closed ? Clock.Local(closed, timeZone) : null, latestReport);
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
}

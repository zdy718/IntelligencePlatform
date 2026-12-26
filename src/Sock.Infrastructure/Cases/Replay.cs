using Microsoft.EntityFrameworkCore;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record CheckpointFact(CheckpointRecord Row, CheckpointResult Result, IReadOnlySet<Guid> Identified, string? EvidenceCode)
{
    public Bitemporal Time => new(Row.OccurredAt, Row.RecordedAt, Row.SupersededAt);
}

public sealed record InspectionFact(InspectionRecord Row, string Investigator)
{
    public Bitemporal Time => new(Row.OccurredAt, Row.RecordedAt, Row.SupersededAt);
}

/// <summary>
/// Everything the Bureau ever recorded that bears on one case, superseded rows included.
/// Replay filters this by the two clocks and runs the same pure rules as the live view, so
/// the present is simply the replay with no cutoff.
/// </summary>
public sealed class CaseFacts
{
    public required CaseRecord Case { get; init; }
    public required string TimeZone { get; init; }
    public required IReadOnlyList<CaseVersion> Versions { get; init; }
    public required IReadOnlyList<CheckpointFact> Checkpoints { get; init; }
    public required IReadOnlyList<InspectionFact> Inspections { get; init; }
    public required IReadOnlyList<Edge> Edges { get; init; }
    public required IReadOnlyDictionary<Guid, SockObject> Objects { get; init; }
    public required IReadOnlyList<Correction> Corrections { get; init; }
    public required IReadOnlyDictionary<Guid, string> EvidenceCodes { get; init; }

    public SockObject Load => Objects[Case.LoadId];

    public static async Task<CaseFacts> Read(SockDb db, CaseRecord c, CancellationToken ct = default)
    {
        var tz = (await db.Households.SingleAsync(h => h.Id == c.HouseholdId, ct)).TimeZone;
        var versions = await db.CaseVersions.AsNoTracking().Where(v => v.CaseId == c.Id).OrderBy(v => v.Version).ToListAsync(ct);
        var cps = await db.Checkpoints.AsNoTracking().Where(x => x.LoadId == c.LoadId).OrderBy(x => x.Sequence).ThenBy(x => x.Revision).ToListAsync(ct);
        var cpIds = cps.Select(x => x.Id).ToList();
        var seen = (await db.Observations.AsNoTracking().Where(o => cpIds.Contains(o.CheckpointId) && o.SubjectId != null)
                .Select(o => new { o.CheckpointId, Subject = o.SubjectId!.Value }).ToListAsync(ct))
            .GroupBy(x => x.CheckpointId).ToDictionary(g => g.Key, g => (IReadOnlySet<Guid>)g.Select(x => x.Subject).ToHashSet());
        var inspections = await (from i in db.Inspections.AsNoTracking()
                                 join m in db.Members on i.ActorId equals m.Id
                                 where i.CaseId == c.Id
                                 orderby i.OccurredAt, i.Revision
                                 select new { i, m.Pseudonym }).ToListAsync(ct);
        var edges = await db.Edges.AsNoTracking().Where(e => e.Predicate != Predicates.ManifestedIn || e.ToId == c.LoadId).ToListAsync(ct);
        var objects = await db.Objects.AsNoTracking().ToDictionaryAsync(o => o.Id, ct);
        var evidence = await db.Evidence.AsNoTracking().Select(e => new { e.Id, e.Code }).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
        var eventIds = cps.Select(x => x.EventId).Concat(inspections.Select(x => x.i.EventId)).ToList();
        var corrections = await db.Corrections.AsNoTracking().Where(x => eventIds.Contains(x.TargetEventId)).ToListAsync(ct);

        return new CaseFacts
        {
            Case = c, TimeZone = tz, Versions = versions,
            Checkpoints = cps.Select(x => new CheckpointFact(x, Json.Read<CheckpointResult>(x.Result),
                seen.GetValueOrDefault(x.Id) ?? new HashSet<Guid>(), x.EvidenceId is { } e ? evidence.GetValueOrDefault(e) : null)).ToList(),
            Inspections = inspections.Select(x => new InspectionFact(x.i, x.Pseudonym)).ToList(),
            Edges = edges, Objects = objects, Corrections = corrections, EvidenceCodes = evidence,
        };
    }
}

public sealed record ReplayCase(
    Guid Id, string Number, int Version, string Status, string? Disposition,
    ObjectRef Subject, string SubjectKind, int MissingQuantity, CandidateView? Candidate, string LastChange);

public sealed record ReplayCheckpoint(
    int Sequence, int Revision, string Label, string Stage, string Scope, bool Complete, ObjectRef? Location,
    string? Evidence, Guid EventId, DateTimeOffset OccurredAt, DateTimeOffset RecordedAt, int MinutesLate,
    bool LearnedLater, bool SeenSubject, bool ShortOfSubject, bool Future, CheckpointResult Result);

public sealed record ReplayState(
    string Mode, DateTimeOffset? At, DateTimeOffset? KnownAt, string Notice,
    ReplayCase? Case, string? Discrepancy, EvidenceStops? EvidenceStops,
    IReadOnlyList<ReplayCheckpoint> Checkpoints, IReadOnlyList<InspectionView> Inspections,
    RecommendationSet? Recommendations, int HiddenCount, IReadOnlyList<string> HiddenKinds, int FutureCount)
{
    internal IReadOnlyList<Recommendation> Raw { get; init; } = [];
}

/// <summary>Reconstructs a case at a cutoff on both clocks.</summary>
public static class Replay
{
    public static string SlotGroup(string slot) => slot.Contains('#') ? slot[..slot.IndexOf('#')] : "";

    sealed record Subject(SockObject Object, string Kind, IReadOnlySet<string> Groups);

    public static ReplayState At(CaseFacts f, Cutoff cut)
    {
        var tz = f.TimeZone;
        DateTimeOffset L(DateTimeOffset t) => Clock.Local(t, tz);
        var c = f.Case;
        var retroAll = new Cutoff(cut.At, DateTimeOffset.MaxValue);

        // The case as it stood: the latest version visible on both clocks.
        var visibleVersions = f.Versions.Where(v => new Bitemporal(v.OccurredAt, v.RecordedAt).Visible(cut)).ToList();
        var version = visibleVersions.MaxBy(v => v.Version);
        if (f.Versions.Count == 0 && (cut.IsCurrent || c.OpenedAt <= cut.At))
            version = new CaseVersion
            {
                // Cases opened before milestone 5 have no stored versions: use the current row.
                CaseId = c.Id, Version = c.Version, Kind = "Current", Status = c.Status, Disposition = c.Disposition, SubjectId = c.SubjectId,
                SubjectKind = c.SubjectKind, MissingQuantity = c.MissingQuantity, Candidate = c.Candidate, OccurredAt = c.OpenedAt, RecordedAt = c.OpenedAt,
            };

        var cps = f.Checkpoints.Where(x => x.Time.Visible(cut)).ToList();
        var inspections = f.Inspections.Where(x => x.Time.Visible(cut)).ToList();

        // Counts of what this replay leaves out.
        var hiddenKinds = new List<string>();
        void Hidden<T>(IEnumerable<T> all, Func<T, Bitemporal> time, Func<T, string> key, string label)
        {
            var later = all.Where(x => time(x).Visible(retroAll) && !time(x).Known(cut)).Select(key).Distinct().Count();
            for (var i = 0; i < later; i++) hiddenKinds.Add(label);
        }
        if (!cut.IsCurrent)
        {
            Hidden(f.Checkpoints, x => x.Time, x => $"{x.Row.Sequence}.{x.Row.Revision}", "count");
            Hidden(f.Inspections, x => x.Time, x => x.Row.Id.ToString(), "search");
            Hidden(f.Versions, v => new Bitemporal(v.OccurredAt, v.RecordedAt), v => v.Version.ToString(), "case update");
        }
        var future = cut.IsCurrent ? 0
            : f.Checkpoints.Count(x => x.Time.Known(cut) && x.Row.OccurredAt > cut.At)
              + f.Inspections.Count(x => x.Time.Known(cut) && x.Row.OccurredAt > cut.At);

        var mode = cut.IsCurrent ? "current" : cut.Retrospective ? "retrospective" : "as_known_then";
        var whenText = cut.IsCurrent ? "" : L(cut.At).ToString("yyyy-MM-dd HH:mm");
        var hiddenText = hiddenKinds.Count switch
        {
            0 => "",
            1 => " 1 record about this period was entered later and is hidden.",
            var n => $" {n} records about this period were entered later and are hidden.",
        };
        var notice = mode switch
        {
            "current" => "Everything the Bureau knows now.",
            "retrospective" => $"Retrospective view of {whenText}: includes records and corrections entered afterwards, marked as learned later.",
            _ => $"As known at {whenText}.{hiddenText}" + (hiddenKinds.Count > 0 ? " Switch on the retrospective view to reveal them." : ""),
        };

        if (version is null)
            return new ReplayState(mode, cut.IsCurrent ? null : L(cut.At), cut.IsCurrent ? null : L(cut.KnownAt),
                $"{notice} The case had not been opened yet.", null, null, null,
                Checkpoints(f, cps, null, cut, tz), [], null, hiddenKinds.Count, hiddenKinds.Distinct().ToList(), future);

        var subjectObj = f.Objects[version.SubjectId];
        var groups = subjectObj.Type == ObjectTypes.Group
            ? new HashSet<string> { subjectObj.DisplayCode }
            : f.Edges.Where(e => e.FromId == subjectObj.Id && e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group && e.HeldAt(cut))
                .Select(e => f.Objects[e.ToId].DisplayCode).ToHashSet();
        var subject = new Subject(subjectObj, version.SubjectKind, groups);

        // Where the evidence stops, by occurrence time.
        var counts = cps.Select(x => new CountFact(x.Row.Id.ToString(), x.Row.OccurredAt, x.Row.Sequence, Seen(x, subject), Short(x, subject))).ToList();
        var interval = EvidenceInterval.Compute(counts);
        CheckpointFact? Of(CountFact? cf) => cf is null ? null : cps.Single(x => x.Row.Id.ToString() == cf.Id);
        var lastSeen = Of(interval.LastSeen);
        var firstShort = Of(interval.FirstShort);
        var lastShort = Of(interval.LastShort);
        var resolved = Of(interval.ResolvedBy);

        ObjectRef? Loc(CheckpointFact x) => x.Row.LocationId is { } l ? Labels.Ref(f.Objects[l]) : null;
        Sighting S(CheckpointFact x, string statement) =>
            new(x.Row.Sequence, x.Row.Stage, L(x.Row.OccurredAt), Loc(x), x.EvidenceCode, statement, x.Row.Revision, x.Time.LearnedLater(cut));
        var first = firstShort is null ? null
            : S(firstShort, $"Complete {firstShort.Row.Stage} count: {firstShort.Result.Matched} of {firstShort.Result.Expected} accounted for.");
        var last = lastSeen is null ? null : S(lastSeen, subject.Kind == "individual"
            ? $"Positively identified at the {lastSeen.Row.Stage} checkpoint."
            : $"Complete {lastSeen.Row.Stage} count balanced.");
        var res = resolved is null ? null : S(resolved, subject.Kind == "individual"
            ? $"Counted again at the {resolved.Row.Stage} checkpoint."
            : $"Complete {resolved.Row.Stage} count balanced.");
        var summary = first is null
            ? "No count known at this point shows the subject short."
            : last is null
                ? $"No checkpoint before {Labels.Checkpoint(first.Checkpoint)} positively counted the subject. The evidence stops at intake."
                : $"The evidence stops between {Labels.Checkpoint(last.Checkpoint)} ({last.Stage}) and {Labels.Checkpoint(first.Checkpoint)} ({first.Stage}).";
        if (res is not null) summary += $" A later count ({Labels.Checkpoint(res.Checkpoint)}) accounted for it.";
        var stops = new EvidenceStops(last, first, summary, res);

        var basis = lastShort ?? cps.Where(x => x.Row.Complete).MaxBy(x => (x.Row.OccurredAt, x.Row.Sequence));
        string? discrepancy = basis is null ? null
            : $"{basis.Result.Expected} entered · {basis.Result.Matched} accounted for"
              + (subject.Kind == "individual" ? "" : $" ({version.MissingQuantity} unresolved)")
              + (basis.Result.Surplus > 0 ? $" · {basis.Result.Surplus} surplus" : "");

        CandidateView? candidate = null;
        if (version.Candidate is not null)
        {
            var st = Json.Read<CandidateState>(version.Candidate);
            candidate = new(st.InspectionId, Labels.Ref(f.Objects[st.TargetId]), st.Description, L(st.At));
        }
        var replayCase = new ReplayCase(c.Id, Db.CaseNumber(c.Number), version.Version, version.Status, version.Disposition,
            Labels.Ref(subjectObj), version.SubjectKind, version.MissingQuantity, candidate, version.Kind);

        var inspectionViews = inspections.Select(x => new InspectionView(x.Row.Id, x.Row.EventId, Labels.Ref(f.Objects[x.Row.TargetId]),
            x.Row.Method, x.Row.Coverage, x.Row.Scene, x.Row.Outcome, L(x.Row.OccurredAt), x.Investigator,
            L(x.Row.RecordedAt), x.Row.Revision, x.Time.LearnedLater(cut))).ToList();

        var (set, raw) = Recommend(f, cut, subject, cps, inspections, lastSeen, lastShort ?? firstShort, version.Version);

        return new ReplayState(mode, cut.IsCurrent ? null : L(cut.At), cut.IsCurrent ? null : L(cut.KnownAt), notice,
            replayCase, discrepancy, stops, Checkpoints(f, cps, subject, cut, tz), inspectionViews, set,
            hiddenKinds.Count, hiddenKinds.Distinct().ToList(), future) { Raw = raw };
    }

    static bool Seen(CheckpointFact x, Subject s) => s.Kind switch
    {
        "individual" => x.Identified.Contains(s.Object.Id),
        "group" => x.Row.Complete && !x.Result.PossiblyMissing.Any(slot => s.Groups.Contains(SlotGroup(slot))),
        _ => x.Row.Complete && x.Result.Shortage == 0,
    };

    static bool Short(CheckpointFact x, Subject s) => x.Row.Complete && !Seen(x, s) && s.Kind switch
    {
        "individual" => x.Result.PossiblyMissing.Any(slot => slot == s.Object.DisplayCode || s.Groups.Contains(SlotGroup(slot))),
        "group" => x.Result.PossiblyMissing.Any(slot => s.Groups.Contains(SlotGroup(slot))),
        _ => x.Result.Shortage > 0,
    };

    static IReadOnlyList<ReplayCheckpoint> Checkpoints(CaseFacts f, List<CheckpointFact> visible, Subject? s, Cutoff cut, string tz) =>
        f.Checkpoints.Where(x => x.Time.Known(cut))
            .OrderBy(x => x.Row.OccurredAt).ThenBy(x => x.Row.Sequence)
            .Select(x =>
            {
                var shown = visible.Contains(x);
                return new ReplayCheckpoint(x.Row.Sequence, x.Row.Revision, Labels.Checkpoint(x.Row.Sequence), x.Row.Stage, x.Row.Scope, x.Row.Complete,
                    x.Row.LocationId is { } l ? Labels.Ref(f.Objects[l]) : null, x.EvidenceCode, x.Row.EventId,
                    Clock.Local(x.Row.OccurredAt, tz), Clock.Local(x.Row.RecordedAt, tz),
                    (int)Math.Max(0, (x.Row.RecordedAt - x.Row.OccurredAt).TotalMinutes), x.Time.LearnedLater(cut),
                    shown && s is not null && Seen(x, s), shown && s is not null && Short(x, s), !shown, x.Result);
            }).ToList();

    /// <summary>The rules-v1 target list from what was known at the cutoff (§6 "First version").</summary>
    static (RecommendationSet, IReadOnlyList<Recommendation>) Recommend(CaseFacts f, Cutoff cut, Subject subject,
        List<CheckpointFact> cps, List<InspectionFact> inspections, CheckpointFact? lastSeen, CheckpointFact? shortCount, int caseVersion)
    {
        var load = f.Load;
        var code = subject.Object.DisplayCode;
        string Cite(CheckpointFact x) => x.EvidenceCode ?? Labels.Checkpoint(x.Row.Sequence);
        var targets = new List<RuleTarget>();

        foreach (var e in f.Edges.Where(e => e.Predicate == Predicates.ManifestedIn && e.ToId == load.Id
                     && e.FromType is ObjectTypes.Garment or ObjectTypes.Container
                     && new Bitemporal(e.ValidFrom, e.RecordedAt, e.SupersededAt).Known(cut)))
        {
            var o = f.Objects[e.FromId];
            var garment = o.Type == ObjectTypes.Garment;
            var basis = new List<string> { "MANIFEST:" + load.DisplayCode };
            if (shortCount is not null) basis.Add(Cite(shortCount));
            targets.Add(new(o.Id.ToString(), Labels.Label(o), o.Type, garment ? SearchRule.ConcealingGarment : SearchRule.TraveledContainer,
                [garment
                    ? $"{o.DisplayCode} traveled in {load.DisplayCode} with {code} after its last confirmed sighting. Folds and corners can conceal a sock."
                    : $"{o.DisplayCode} traveled in {load.DisplayCode} with {code} after its last confirmed sighting."],
                basis));
        }

        void Route(SockObject location, CheckpointFact cp)
        {
            var current = location.Id;
            for (var depth = 0; depth < 8; depth++)
            {
                var parent = f.Edges.FirstOrDefault(e => e.Predicate == Predicates.LocatedIn && e.FromId == current && e.HeldAt(cut));
                if (parent is null) break;
                var p = f.Objects[parent.ToId];
                if (p.Type == ObjectTypes.Place)
                    targets.Add(new(p.Id.ToString(), Labels.Label(p), p.Type, SearchRule.Route,
                        [$"{p.DisplayCode} encloses {location.DisplayCode}, on the route of {load.DisplayCode}. Inspect exposed surfaces separately from the containers inside it."],
                        [Cite(cp)]));
                current = parent.ToId;
            }
        }

        if (lastSeen?.Row.LocationId is { } lastLoc)
        {
            var o = f.Objects[lastLoc];
            targets.Add(new(o.Id.ToString(), Labels.Label(o), o.Type, SearchRule.LastVerifiedPoint,
                [$"Last confirmed sighting: the {lastSeen.Row.Stage} count at {o.DisplayCode}."], [Cite(lastSeen)]));
            Route(o, lastSeen);
        }

        if (shortCount is not null)
        {
            var from = lastSeen is null ? DateTimeOffset.MinValue : lastSeen.Row.OccurredAt;
            foreach (var cp in cps.Where(x => x.Row.OccurredAt > from && x.Row.OccurredAt <= shortCount.Row.OccurredAt && x.Row.LocationId.HasValue && x != lastSeen)
                         .OrderBy(x => x.Row.OccurredAt))
            {
                var o = f.Objects[cp.Row.LocationId!.Value];
                var rule = o.Type switch
                {
                    ObjectTypes.Appliance => SearchRule.ApplianceAfterSighting,
                    ObjectTypes.Container => SearchRule.TraveledContainer,
                    ObjectTypes.Garment => SearchRule.ConcealingGarment,
                    _ => SearchRule.Route,
                };
                targets.Add(new(o.Id.ToString(), Labels.Label(o), o.Type, rule,
                    [$"{load.DisplayCode} passed through {o.DisplayCode} at the {cp.Row.Stage} stage, after the last confirmed sighting."], [Cite(cp)]));
                Route(o, cp);
            }
        }

        var prior = inspections.Select(i => new PriorInspection(i.Row.TargetId.ToString(), i.Row.Method, i.Row.Coverage, i.Row.Scene, i.Row.Outcome));
        var ranked = Recommender.Rank(targets, prior);
        var views = ranked.Select(r => new RecommendationView(
            r.Rank, r.TargetId is null ? null : Labels.Ref(f.Objects[Guid.Parse(r.TargetId)]), r.Label,
            r.Rule.ToString(), r.Instruction, r.Reasons, r.Basis, r.InspectedWith)).ToList();
        var set = new RecommendationSet(f.Case.Id, caseVersion, Recommender.ModelVersion, true,
            "Heuristic ordering from an explicit rule list. This household has no resolved-case history, so no percentages are shown.",
            views,
            [
                "Garments that traveled with the subject are suggested before containers, then the last verified point, appliances, and the route.",
                "A target already searched moves down the list. Repeating the same method and coverage adds no evidence.",
                "Nested containment: an enclosing place is a separate target from the containers inside it.",
                "Counts are ordered by when they happened, not when they were entered, so late evidence lands where it belongs.",
            ]);
        return (set, ranked);
    }
}

using Microsoft.EntityFrameworkCore;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record RecommendationSet(
    Guid CaseId, int CaseVersion, string Model, bool Heuristic, string Disclaimer,
    IReadOnlyList<RecommendationView> Targets, IReadOnlyList<string> Assumptions);

public sealed record RecommendationView(
    int Rank, ObjectRef? Target, string Label, string Rule, string Instruction,
    IReadOnlyList<string> Reasons, IReadOnlyList<string> Basis, IReadOnlyList<string> AlreadySearchedWith);

/// <summary>
/// Builds the rules-v1 target list from the household's own records: what traveled in the
/// load, where the subject was last counted, and what the load passed through afterwards.
/// </summary>
public sealed class Recommendations(SockDb db)
{
    public async Task<(RecommendationSet Set, IReadOnlyList<Recommendation> Raw)> For(CaseRecord c, CancellationToken ct = default)
    {
        var load = await db.Objects.SingleAsync(o => o.Id == c.LoadId, ct);
        var subject = await db.Objects.SingleAsync(o => o.Id == c.SubjectId, ct);
        var stops = await new CaseQueries(db).EvidenceStops(c, ct);
        var checkpoints = await db.Checkpoints.Where(x => x.LoadId == c.LoadId).OrderBy(x => x.Sequence).ToListAsync(ct);
        var evidence = await db.Evidence.Where(e => checkpoints.Select(x => x.EvidenceId).Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Code, ct);
        string Cite(CheckpointRecord x) => x.EvidenceId is { } e && evidence.TryGetValue(e, out var code) ? code : Labels.Checkpoint(x.Sequence);

        var lastSeenSeq = stops.LastSeen?.Checkpoint ?? 0;
        var openingSeq = stops.FirstShort.Checkpoint;
        var targets = new List<RuleTarget>();
        var objects = new Dictionary<Guid, SockObject>();
        async Task<SockObject> Obj(Guid id) => objects.TryGetValue(id, out var o) ? o : objects[id] = await db.Objects.SingleAsync(x => x.Id == id, ct);

        // 1. Garments and containers manifested with the load traveled with the subject throughout.
        var openingCp = checkpoints.Single(x => x.Sequence == openingSeq);
        var traveled = await db.Edges.Where(e => e.Predicate == Predicates.ManifestedIn && e.ToId == c.LoadId
                && (e.FromType == ObjectTypes.Garment || e.FromType == ObjectTypes.Container))
            .Select(e => e.FromId).ToListAsync(ct);
        foreach (var id in traveled)
        {
            var o = await Obj(id);
            var garment = o.Type == ObjectTypes.Garment;
            targets.Add(new(o.Id.ToString(), Labels.Label(o), o.Type, garment ? SearchRule.ConcealingGarment : SearchRule.TraveledContainer,
                [garment
                    ? $"{o.DisplayCode} traveled in {load.DisplayCode} with {subject.DisplayCode} after its last confirmed sighting. Folds and corners can conceal a sock."
                    : $"{o.DisplayCode} traveled in {load.DisplayCode} with {subject.DisplayCode} after its last confirmed sighting."],
                ["MANIFEST:" + load.DisplayCode, Cite(openingCp)]));
        }

        // 2. Where the subject was last positively counted.
        var lastSeen = checkpoints.FirstOrDefault(x => x.Sequence == lastSeenSeq);
        if (lastSeen?.LocationId is { } lastLoc)
        {
            var o = await Obj(lastLoc);
            targets.Add(new(o.Id.ToString(), Labels.Label(o), o.Type, SearchRule.LastVerifiedPoint,
                [$"Last confirmed sighting: the {lastSeen.Stage} count at {o.DisplayCode}."], [Cite(lastSeen)]));
            await AddRoute(o, lastSeen);
        }

        // 3. Everything the load passed through after that, up to the short count.
        foreach (var cp in checkpoints.Where(x => x.Sequence > lastSeenSeq && x.Sequence <= openingSeq && x.LocationId.HasValue))
        {
            var o = await Obj(cp.LocationId!.Value);
            var rule = o.Type switch
            {
                ObjectTypes.Appliance => SearchRule.ApplianceAfterSighting,
                ObjectTypes.Container => SearchRule.TraveledContainer,
                ObjectTypes.Garment => SearchRule.ConcealingGarment,
                _ => SearchRule.Route,
            };
            targets.Add(new(o.Id.ToString(), Labels.Label(o), o.Type, rule,
                [$"{load.DisplayCode} passed through {o.DisplayCode} at the {cp.Stage} stage, after the last confirmed sighting."], [Cite(cp)]));
            await AddRoute(o, cp);
        }

        async Task AddRoute(SockObject location, CheckpointRecord cp)
        {
            // Enclosing places along the route: walk LOCATED_IN upwards from the checkpoint location.
            var current = location.Id;
            for (var depth = 0; depth < 8; depth++)
            {
                var parent = await db.Edges.Where(e => e.Predicate == Predicates.LocatedIn && e.FromId == current && e.ValidTo == null)
                    .Select(e => (Guid?)e.ToId).FirstOrDefaultAsync(ct);
                if (parent is null) break;
                var p = await Obj(parent.Value);
                if (p.Type == ObjectTypes.Place)
                    targets.Add(new(p.Id.ToString(), Labels.Label(p), p.Type, SearchRule.Route,
                        [$"{p.DisplayCode} encloses {location.DisplayCode}, on the route of {load.DisplayCode}. Inspect exposed surfaces separately from the containers inside it."],
                        [Cite(cp)]));
                current = parent.Value;
            }
        }

        var prior = await db.Inspections.Where(i => i.CaseId == c.Id)
            .Select(i => new PriorInspection(i.TargetId.ToString(), i.Method, i.Coverage, i.Scene, i.Outcome)).ToListAsync(ct);
        var ranked = Recommender.Rank(targets, prior);
        foreach (var t in ranked.Where(r => r.TargetId is not null)) await Obj(Guid.Parse(t.TargetId!));

        var views = ranked.Select(r => new RecommendationView(
            r.Rank, r.TargetId is null ? null : Labels.Ref(objects[Guid.Parse(r.TargetId)]), r.Label,
            r.Rule.ToString(), r.Instruction, r.Reasons, r.Basis, r.InspectedWith)).ToList();

        var set = new RecommendationSet(c.Id, c.Version, Recommender.ModelVersion, true,
            "Heuristic ordering from an explicit rule list. This household has no resolved-case history, so no percentages are shown.",
            views,
            [
                "Garments that traveled with the subject are suggested before containers, then the last verified point, appliances, and the route.",
                "A target already searched moves down the list. Repeating the same method and coverage adds no evidence.",
                "Nested containment: an enclosing place is a separate target from the containers inside it.",
            ]);
        return (set, ranked);
    }
}

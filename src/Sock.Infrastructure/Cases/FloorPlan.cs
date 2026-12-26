using System.Text.Json;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record PlanZone(Guid Id, string Code, string Type, string Label, string Kind, string? Parent,
    IReadOnlyList<double[]> Polygon, double[] Centroid, int? Tier, IReadOnlyList<string> Targets, IReadOnlyList<string> Items);

public sealed record PlanItem(Guid Id, string Code, string Type, string Label, string? Location, string? Anchor,
    string Precision, IReadOnlyList<string> Chain, int? Rank, bool Searched, bool Movable);

public sealed record PlanLink(Guid Id, string A, string B, double Seconds);

public sealed record PlanRoute(string Target, bool Reachable, double? Seconds, IReadOnlyList<string> Path, string Via);

public sealed record FloorPlanView(
    string Mode, string Notice, string? Origin, IReadOnlyList<PlanZone> Zones, IReadOnlyList<PlanItem> Items,
    IReadOnlyList<PlanLink> Links, IReadOnlyList<PlanRoute> Routes, IReadOnlyList<string> Legend);

/// <summary>
/// The floor plan of §8: fixed zones are polygons in normalized coordinates; movable
/// containers and bedding are placed by their containment, so they are drawn inside a zone
/// and never at a point the evidence cannot support.
/// </summary>
public static class FloorPlan
{
    public static IReadOnlyList<double[]>? PolygonOf(SockObject o)
    {
        try
        {
            using var doc = JsonDocument.Parse(o.Attributes);
            if (!doc.RootElement.TryGetProperty("geometry", out var g) || !g.TryGetProperty("polygon", out var p)) return null;
            return p.EnumerateArray().Select(pt => pt.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public static FloorPlanView Build(IReadOnlyDictionary<Guid, SockObject> objects, IReadOnlyList<Edge> edges, Cutoff cut,
        ReplayState? state, Guid? originId, string mode, string notice)
    {
        var located = edges.Where(e => e.Predicate == Predicates.LocatedIn && e.HeldAt(cut)).GroupBy(e => e.FromId).ToDictionary(g => g.Key, g => g.First().ToId);
        List<Guid> Chain(Guid id)
        {
            var chain = new List<Guid>();
            for (var cur = id; located.TryGetValue(cur, out var p) && chain.Count < 16; cur = p) chain.Add(p);
            return chain;
        }
        var polygons = objects.Values.Where(o => o.Type is ObjectTypes.Place or ObjectTypes.Appliance)
            .Select(o => (o, poly: PolygonOf(o))).Where(x => x.poly is not null).ToDictionary(x => x.o.Id, x => x.poly!);
        Guid? Anchor(Guid id) => polygons.ContainsKey(id) ? id : Chain(id).FirstOrDefault(polygons.ContainsKey) is var a && a != Guid.Empty ? a : null;

        var ranks = new Dictionary<Guid, int>();
        foreach (var t in state?.Recommendations?.Targets.Where(t => t.Target is not null) ?? []) ranks.TryAdd(t.Target!.Id, t.Rank);
        var searched = state?.Inspections.Select(i => i.Target.Id).ToHashSet() ?? [];
        var active = state?.Case is { Status: not CaseStatuses.Closed };

        var items = objects.Values
            .Where(o => o.Type is ObjectTypes.Container or ObjectTypes.Garment || (o.Type is ObjectTypes.Appliance or ObjectTypes.Place && !polygons.ContainsKey(o.Id)))
            .Where(o => o.RetiredAt is null)
            .Select(o =>
            {
                var chain = Chain(o.Id);
                var anchor = Anchor(o.Id);
                var precision = anchor is null ? "unplaced" : polygons.ContainsKey(o.Id) ? "exact zone" : "somewhere in zone";
                return new PlanItem(o.Id, o.DisplayCode, o.Type, Labels.Label(o),
                    chain.Count > 0 ? objects[chain[0]].DisplayCode : null, anchor is { } a ? objects[a].DisplayCode : null, precision,
                    chain.Select(c => objects[c].DisplayCode).ToList(), active ? ranks.GetValueOrDefault(o.Id) is var r && r > 0 ? r : null : null,
                    searched.Contains(o.Id), o.Type is ObjectTypes.Container or ObjectTypes.Garment);
            })
            .OrderBy(i => i.Rank ?? int.MaxValue).ThenBy(i => i.Code, StringComparer.Ordinal).ToList();

        var zones = polygons.Select(kv =>
        {
            var o = objects[kv.Key];
            var parent = Chain(o.Id).FirstOrDefault(polygons.ContainsKey);
            var anchored = items.Where(i => i.Anchor == o.DisplayCode).ToList();
            // A zone is shaded by the best-ranked target drawn inside it. Each target sits in
            // exactly one zone (its nearest drawn ancestor), so nothing is counted twice.
            var zoneTargets = anchored.Where(i => i.Rank is not null).Select(i => (i.Code, Rank: i.Rank!.Value)).ToList();
            if (active && ranks.TryGetValue(o.Id, out var own)) zoneTargets.Add((o.DisplayCode, own));
            var c = Geometry.Centroid(kv.Value.Select(p => new Point(p[0], p[1])).ToList());
            return new PlanZone(o.Id, o.DisplayCode, o.Type, Labels.Label(o), parent == Guid.Empty ? "room" : "zone",
                parent == Guid.Empty ? null : objects[parent].DisplayCode, kv.Value, [Math.Round(c.X, 4), Math.Round(c.Y, 4)],
                zoneTargets.Count == 0 ? null : zoneTargets.Min(t => t.Rank), zoneTargets.OrderBy(t => t.Rank).Select(t => t.Code).ToList(),
                anchored.Select(i => i.Code).ToList());
        }).OrderBy(z => z.Kind == "room" ? 0 : 1).ThenBy(z => z.Code, StringComparer.Ordinal).ToList();

        var links = edges.Where(e => e.Predicate == Predicates.Connects && e.HeldAt(cut))
            .Select(e => new PlanLink(e.Id, objects[e.FromId].DisplayCode, objects[e.ToId].DisplayCode, e.Weight ?? 0)).ToList();

        // Walking routes from the origin: by default where the shortage was counted.
        var origin = originId ?? state?.Checkpoints.LastOrDefault(c => c.ShortOfSubject)?.Location?.Id;
        var routes = new List<PlanRoute>();
        if (origin is { } from && active)
        {
            var nav = Navigation.ShortestPaths(from.ToString(), edges.Where(e => e.Predicate == Predicates.Connects && e.HeldAt(cut))
                .Select(e => new Link(e.FromId.ToString(), e.ToId.ToString(), e.Weight ?? 0)));
            foreach (var t in items.Where(i => i.Rank is not null).Select(i => (i.Id, i.Code, i.Rank))
                         .Concat(zones.Where(z => active && ranks.ContainsKey(z.Id)).Select(z => (z.Id, z.Code, Rank: (int?)ranks[z.Id])))
                         .OrderBy(x => x.Rank))
            {
                var stop = new[] { t.Id }.Concat(Chain(t.Id)).FirstOrDefault(id => nav.ContainsKey(id.ToString()));
                if (stop == Guid.Empty) { routes.Add(new(t.Code, false, null, [], "no recorded route")); continue; }
                var r = nav[stop.ToString()];
                routes.Add(new(t.Code, true, r.Seconds, r.Path.Select(p => objects[Guid.Parse(p)].DisplayCode).ToList(),
                    stop == t.Id ? t.Code : objects[stop].DisplayCode));
            }
        }

        return new FloorPlanView(mode, notice, origin is { } og && objects.TryGetValue(og, out var oo) ? oo.DisplayCode : null,
            zones, items, links, routes,
        [
            "Rooms and fixed zones are drawn from household-entered polygons (fractions of the plan, not measurements).",
            "Movable items are shown inside the nearest drawn zone that contains them, never at a point.",
            "Shading follows the rules-v1 ordering of the best target in each zone. It is a rank, not a probability.",
            "Walking times come from links the household recorded. No link means no recorded route.",
        ]);
    }
}

namespace Sock.Domain;

/// <summary>Rule families from §6 "First version", in the order they are suggested.</summary>
public enum SearchRule
{
    ConcealingGarment = 0,   // bedding or clothing that traveled in the load
    TraveledContainer = 1,   // basket, bag or hamper that traveled in the load
    LastVerifiedPoint = 2,   // where the subject was last positively counted
    ApplianceAfterSighting = 3, // appliances the load passed through after that
    Route = 4,               // places along the transfer route
    Elsewhere = 5,           // open category so the model can be surprised
}

public sealed record RuleTarget(string TargetId, string Label, string Kind, SearchRule Rule, IReadOnlyList<string> Reasons, IReadOnlyList<string> Basis);

public sealed record PriorInspection(string TargetId, string Method, string Coverage, int Scene, string Outcome);

public sealed record Recommendation(
    int Rank,
    string? TargetId,
    string Label,
    string Kind,
    SearchRule Rule,
    string Instruction,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> Basis,
    IReadOnlyList<string> InspectedWith,
    double OrderingScore);

/// <summary>
/// Heuristic ranking for a household without resolved-case history. It orders targets by
/// rule and pushes already-searched targets down, but it does not claim probabilities:
/// callers must not display <see cref="Recommendation.OrderingScore"/> as a percentage.
/// </summary>
public static class Recommender
{
    public const string ModelVersion = "rules-v1";

    public static string InstructionFor(string kind) => kind switch
    {
        "garment" => "Unfold it completely and check every inside corner and sleeve.",
        "container" => "Empty it, then inspect the interior, rim and any liner.",
        "appliance" => "Check the drum, the door seal and the lint filter.",
        "place" => "Check the floor, under furniture and along the edges.",
        _ => "Check anywhere not listed. The Bureau has been surprised before.",
    };

    public static IReadOnlyList<Recommendation> Rank(IEnumerable<RuleTarget> targets, IEnumerable<PriorInspection> inspections)
    {
        var misses = inspections.Where(i => i.Outcome == "not_found")
            .GroupBy(i => i.TargetId)
            .ToDictionary(g => g.Key, g => g.Select(i => $"{i.Method} ({i.Coverage})").Distinct().ToList());

        // One entry per target: keep its strongest rule and every reason.
        var merged = targets
            .Where(t => t.Rule != SearchRule.Elsewhere)
            .GroupBy(t => t.TargetId)
            .Select(g =>
            {
                var best = g.MinBy(t => t.Rule)!;
                return best with
                {
                    Reasons = g.SelectMany(t => t.Reasons).Distinct().ToList(),
                    Basis = g.SelectMany(t => t.Basis).Distinct().ToList(),
                };
            })
            .OrderBy(t => misses.ContainsKey(t.TargetId) ? 1 : 0)
            .ThenBy(t => t.Rule)
            .ThenBy(t => t.Label, StringComparer.Ordinal)
            .ToList();

        var result = new List<Recommendation>();
        var n = merged.Count + 1;
        var scores = Enumerable.Range(0, n).Select(i => 1.0 / (i + 1)).ToList();
        var total = scores.Sum();
        for (var i = 0; i < merged.Count; i++)
        {
            var t = merged[i];
            var searched = misses.GetValueOrDefault(t.TargetId) ?? [];
            var reasons = searched.Count == 0 ? t.Reasons
                : [.. t.Reasons, $"Already searched without result: {string.Join(", ", searched)}. Only a different method adds evidence."];
            result.Add(new(i + 1, t.TargetId, t.Label, t.Kind, t.Rule, InstructionFor(t.Kind), reasons, t.Basis, searched, scores[i] / total));
        }
        result.Add(new(n, null, "Elsewhere", "elsewhere", SearchRule.Elsewhere, InstructionFor("elsewhere"),
            ["Open category. Nothing on this list has been ruled out by the list itself."], [], [], scores[n - 1] / total));
        return result;
    }
}

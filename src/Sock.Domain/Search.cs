namespace Sock.Domain;

/// <summary>Search weights over mutually exclusive locations. Mirrors apps/web/src/core/search.ts.</summary>
public sealed class SearchModel
{
    readonly Dictionary<string, double> _weights;
    readonly HashSet<string> _performed = new();

    public SearchModel(IReadOnlyDictionary<string, double> priors)
    {
        _weights = Normalize(priors);
    }

    public IReadOnlyDictionary<string, double> Weights => _weights;
    public int AcceptedInspections => _performed.Count;

    public static Dictionary<string, double> Normalize(IReadOnlyDictionary<string, double> w)
    {
        if (w.Values.Any(v => v < 0)) throw new ArgumentException("Negative weight");
        var total = w.Values.Sum();
        if (!(total > 0)) throw new ArgumentException("Cannot normalize an empty or zero distribution");
        return w.ToDictionary(kv => kv.Key, kv => kv.Value / total);
    }

    /// <summary>
    /// Records a negative inspection. The same target, method and coverage in the same
    /// scene adds no information and is ignored. Returns whether the inspection counted.
    /// </summary>
    public bool RecordMiss(string targetId, string method, string coverage, double detection, int scene = 0)
    {
        if (!_weights.ContainsKey(targetId)) throw new ArgumentException($"Unknown target {targetId}");
        if (detection is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(detection));
        if (!_performed.Add($"{targetId}|{method}|{coverage}|scene{scene}")) return false;
        var updated = new Dictionary<string, double>(_weights) { [targetId] = _weights[targetId] * (1 - detection) };
        foreach (var (k, v) in Normalize(updated)) _weights[k] = v;
        return true;
    }

    /// <summary>Expected finds per minute of search effort. A rate, not a probability.</summary>
    public static double PayoffRate(double probability, double detection, double seconds) => 60 * probability * detection / seconds;
}

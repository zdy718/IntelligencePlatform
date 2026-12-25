namespace Sock.Domain;

/// <summary>An expected slot in a load manifest. Individual slots carry a subject ID.</summary>
public sealed record ManifestSlot(string Slot, string? SubjectId, IReadOnlyList<string> Groups);

/// <summary>An observation at a checkpoint: identified (SubjectId) or anonymous (Group; "*" fits any slot).</summary>
public sealed record Observation(string Id, string? SubjectId = null, string? Group = null);

public sealed record Checkpoint(bool Complete, IReadOnlyList<Observation> Observations);

public enum ReconcileStatus { Balanced, Short, Surplus, Partial }
public enum SubjectKind { None, Individual, Group }

public sealed record ReconcileResult(
    ReconcileStatus Status,
    int ExpectedQuantity,
    int ObservedQuantity,
    int Matched,
    int Shortage,
    int Surplus,
    int LowerBound,
    IReadOnlyList<string> DefinitelyMissing,
    IReadOnlyList<string> PossiblyMissing,
    SubjectKind SubjectKind,
    string? Subject,
    IReadOnlyList<string> SurplusObservations);

/// <summary>
/// Matches observations to expected slots as a maximum bipartite matching so one
/// observation never satisfies two slots, then asks which slots are unmatched in
/// every (or some) maximum matching. Mirrors apps/web/src/core/reconcile.ts.
/// </summary>
public static class Reconciler
{
    static bool Fits(Observation o, ManifestSlot s) =>
        o.SubjectId is not null ? s.SubjectId == o.SubjectId
        : o.Group == "*" || (o.Group is not null && s.Groups.Contains(o.Group));

    static (int Size, Dictionary<string, string> SlotOf) MaxMatching(
        IReadOnlyList<ManifestSlot> slots, IReadOnlyList<Observation> obs,
        string? excludedSlot = null, string? excludedObs = null)
    {
        var owner = new Dictionary<string, string>(); // slot -> obs
        // Identified observations first, then anonymous ones (stable order).
        var ordered = obs.Select((o, i) => (o, i)).OrderBy(x => x.o.SubjectId is null ? 1 : 0).ThenBy(x => x.i).Select(x => x.o).ToList();
        var adj = ordered.ToDictionary(o => o.Id, o => slots.Where(s => s.Slot != excludedSlot && Fits(o, s)).ToList());

        bool TryAssign(string oid, HashSet<string> seen)
        {
            foreach (var s in adj[oid])
            {
                if (!seen.Add(s.Slot)) continue;
                if (!owner.TryGetValue(s.Slot, out var cur) || TryAssign(cur, seen))
                {
                    owner[s.Slot] = oid;
                    return true;
                }
            }
            return false;
        }

        foreach (var o in ordered)
            if (o.Id != excludedObs) TryAssign(o.Id, new HashSet<string>());
        return (owner.Count, owner.ToDictionary(kv => kv.Value, kv => kv.Key));
    }

    public static ReconcileResult Reconcile(IReadOnlyList<ManifestSlot> manifest, Checkpoint checkpoint)
    {
        var obs = checkpoint.Observations;
        var (m, slotOf) = MaxMatching(manifest, obs);
        var surplusObs = obs.Where(o => !slotOf.ContainsKey(o.Id)).Select(o => o.Id).ToList();

        if (!checkpoint.Complete)
            return new(ReconcileStatus.Partial, manifest.Count, obs.Count, m, 0, 0, obs.Count, [], [], SubjectKind.None, null, []);

        var shortage = Math.Max(0, manifest.Count - m);
        var surplus = obs.Count - m;
        var possibly = new List<string>();
        var definitely = new List<string>();
        if (shortage > 0)
        {
            foreach (var s in manifest)
            {
                if (MaxMatching(manifest, obs, s.Slot).Size != m) continue;
                possibly.Add(s.Slot);
                var canBeMatched = obs.Any(o => Fits(o, s) && 1 + MaxMatching(manifest, obs, s.Slot, o.Id).Size == m);
                if (!canBeMatched) definitely.Add(s.Slot);
            }
        }

        var kind = SubjectKind.None;
        string? subject = null;
        if (shortage > 0)
        {
            var bySlot = manifest.ToDictionary(s => s.Slot);
            var individuals = definitely.Where(id => bySlot[id].SubjectId is not null).ToList();
            if (individuals.Count == shortage && possibly.Count == shortage)
            {
                kind = SubjectKind.Individual;
                subject = string.Join(",", individuals.Select(id => bySlot[id].SubjectId));
            }
            else
            {
                kind = SubjectKind.Group;
                var common = possibly.Select(id => (IEnumerable<string>)bySlot[id].Groups).Aggregate((a, b) => a.Intersect(b)).ToList();
                subject = common.FirstOrDefault() ?? "load";
            }
        }

        var status = shortage > 0 ? ReconcileStatus.Short : surplus > 0 ? ReconcileStatus.Surplus : ReconcileStatus.Balanced;
        return new(status, manifest.Count, obs.Count, m, shortage, surplus, obs.Count, definitely, possibly, kind, subject, surplusObs);
    }
}

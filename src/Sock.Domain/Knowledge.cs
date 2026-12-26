namespace Sock.Domain;

/// <summary>
/// The two clocks of §4. <see cref="At"/> limits occurrence time (what had happened);
/// <see cref="KnownAt"/> limits record time (what the Bureau had been told). A replay "as
/// known then" uses the same instant for both; the retrospective view keeps At and moves
/// KnownAt to the present so later records and corrections show up.
/// </summary>
public readonly record struct Cutoff(DateTimeOffset At, DateTimeOffset KnownAt)
{
    public static readonly Cutoff Current = new(DateTimeOffset.MaxValue, DateTimeOffset.MaxValue);
    public static Cutoff AsKnownAt(DateTimeOffset t) => new(t, t);
    public bool IsCurrent => At == DateTimeOffset.MaxValue && KnownAt == DateTimeOffset.MaxValue;
    public bool Retrospective => KnownAt > At;
}

/// <summary>
/// A record with both clocks. A correction never edits a record: it sets SupersededAt on the
/// old one (in record time) and adds a replacement, so earlier knowledge stays reproducible.
/// </summary>
public readonly record struct Bitemporal(DateTimeOffset OccurredAt, DateTimeOffset RecordedAt, DateTimeOffset? SupersededAt = null)
{
    /// <summary>The Bureau held this record at KnownAt: entered by then and not yet superseded.</summary>
    public bool Known(Cutoff c) => RecordedAt <= c.KnownAt && (SupersededAt is null || SupersededAt > c.KnownAt);

    /// <summary>Known at KnownAt and about something that had happened by At.</summary>
    public bool Visible(Cutoff c) => OccurredAt <= c.At && Known(c);

    /// <summary>Visible, but entered after the moment being replayed (only possible in the retrospective view).</summary>
    public bool LearnedLater(Cutoff c) => Visible(c) && RecordedAt > c.At;
}

/// <summary>A count reduced to what it says about one subject.</summary>
public sealed record CountFact(string Id, DateTimeOffset OccurredAt, int Sequence, bool Seen, bool Short);

/// <summary>
/// The latest shortage episode: the last count that positively saw the subject before it,
/// the first and last counts that came up short, and the count that resolved it if any.
/// </summary>
public sealed record Interval(CountFact? LastSeen, CountFact? FirstShort, CountFact? LastShort, CountFact? ResolvedBy)
{
    public bool Ongoing => FirstShort is not null && ResolvedBy is null;
}

public static class EvidenceInterval
{
    /// <summary>
    /// Orders counts by occurrence time, not by when they were entered, so a count entered
    /// late lands where it happened and can narrow (or widen) the interval.
    /// </summary>
    public static Interval Compute(IEnumerable<CountFact> facts)
    {
        var informative = facts.Where(f => f.Seen || f.Short)
            .OrderBy(f => f.OccurredAt).ThenBy(f => f.Sequence).ToList();
        var lastShort = informative.FindLastIndex(f => f.Short);
        if (lastShort < 0) return new(informative.LastOrDefault(f => f.Seen), null, null, null);
        var start = lastShort;
        while (start > 0 && informative[start - 1].Short) start--;
        return new(
            informative.Take(start).LastOrDefault(f => f.Seen),
            informative[start],
            informative[lastShort],
            informative.Skip(lastShort + 1).FirstOrDefault(f => f.Seen));
    }
}

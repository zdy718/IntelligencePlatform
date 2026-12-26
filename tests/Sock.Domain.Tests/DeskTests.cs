using Sock.Domain;

namespace Sock.Domain.Tests;

public sealed class KnowledgeTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 20, 21, 0, 0, TimeSpan.FromHours(-6));
    static DateTimeOffset M(int minutes) => T0.AddMinutes(minutes);

    [Fact]
    public void Evidence_recorded_after_the_replay_cutoff_is_hidden_as_known_then_and_shown_retrospectively()
    {
        // A count taken at 21:58 and entered at 23:05 cannot appear in a replay of 22:31.
        var late = new Bitemporal(M(58), M(125));
        Assert.False(late.Visible(Cutoff.AsKnownAt(M(91))));
        var retro = new Cutoff(M(91), M(200));
        Assert.True(late.Visible(retro));
        Assert.True(late.LearnedLater(retro));
        Assert.True(late.Visible(Cutoff.Current));
    }

    [Fact]
    public void A_superseded_record_stays_visible_to_replays_before_the_correction()
    {
        var original = new Bitemporal(M(91), M(91), SupersededAt: M(150));
        Assert.True(original.Visible(Cutoff.AsKnownAt(M(120))));
        Assert.False(original.Visible(Cutoff.AsKnownAt(M(150))));
        Assert.False(original.Visible(Cutoff.Current));
    }

    static CountFact Seen(string id, int m, int seq) => new(id, M(m), seq, true, false);
    static CountFact Short(string id, int m, int seq) => new(id, M(m), seq, false, true);
    static CountFact Partial(string id, int m, int seq) => new(id, M(m), seq, false, false);

    [Fact]
    public void Interval_runs_from_the_last_sighting_to_the_first_short_count()
    {
        var i = EvidenceInterval.Compute([Seen("CP1", 5, 1), Seen("CP2", 14, 2), Partial("CP3", 50, 3), Short("CP4", 91, 4)]);
        Assert.Equal("CP2", i.LastSeen!.Id);
        Assert.Equal("CP4", i.FirstShort!.Id);
        Assert.True(i.Ongoing);
    }

    [Fact]
    public void A_late_count_lands_where_it_happened_and_narrows_the_interval()
    {
        // CP5 was entered last but happened at 21:58, between CP2 and CP4.
        var i = EvidenceInterval.Compute([Seen("CP1", 5, 1), Seen("CP2", 14, 2), Short("CP4", 91, 4), Seen("CP5", 58, 5)]);
        Assert.Equal("CP5", i.LastSeen!.Id);
        Assert.Equal("CP4", i.FirstShort!.Id);
    }

    [Fact]
    public void A_late_short_count_moves_the_earliest_definite_shortage_earlier()
    {
        var i = EvidenceInterval.Compute([Seen("CP2", 14, 2), Short("CP4", 91, 4), Short("CP5", 58, 5)]);
        Assert.Equal("CP2", i.LastSeen!.Id);
        Assert.Equal("CP5", i.FirstShort!.Id);
        Assert.Equal("CP4", i.LastShort!.Id);
    }

    [Fact]
    public void A_later_sighting_resolves_the_episode()
    {
        var i = EvidenceInterval.Compute([Seen("CP1", 5, 1), Short("CP2", 30, 2), Seen("CP3", 60, 3)]);
        Assert.False(i.Ongoing);
        Assert.Equal("CP3", i.ResolvedBy!.Id);
        Assert.Null(EvidenceInterval.Compute([Seen("CP1", 5, 1)]).FirstShort);
    }

    /// <summary>
    /// §13 property test: random transfers, late observations and corrections. Replay is
    /// deterministic for a fixed sequence, knowledge only grows when nothing is superseded,
    /// and the retrospective view at the end equals the current view.
    /// </summary>
    [Fact]
    public void Replay_properties_hold_for_generated_histories()
    {
        for (var seed = 1; seed <= 300; seed++)
        {
            var rng = new Random(seed);
            var facts = new List<(CountFact Fact, Bitemporal Time)>();
            for (var k = 1; k <= rng.Next(1, 9); k++)
            {
                var occurred = M(rng.Next(0, 180));
                var recorded = occurred.AddMinutes(rng.Next(0, 3) == 0 ? rng.Next(30, 200) : rng.Next(0, 3));
                var seen = rng.Next(3) == 0;
                var shortage = !seen && rng.Next(2) == 0;
                DateTimeOffset? superseded = rng.Next(6) == 0 ? recorded.AddMinutes(rng.Next(1, 60)) : null;
                facts.Add((new CountFact($"CP{k}", occurred, k, seen, shortage), new Bitemporal(occurred, recorded, superseded)));
            }

            Interval Replay(Cutoff c) => EvidenceInterval.Compute(facts.Where(f => f.Time.Visible(c)).Select(f => f.Fact));
            var shuffled = facts.OrderBy(_ => rng.Next()).ToList();
            for (var m = 0; m <= 400; m += 20)
            {
                var c = Cutoff.AsKnownAt(M(m));
                var a = Replay(c);
                var b = EvidenceInterval.Compute(shuffled.Where(f => f.Time.Visible(c)).Select(f => f.Fact));
                Assert.Equal(a, b); // input order never matters

                if (facts.All(f => f.Time.SupersededAt is null))
                {
                    var now = facts.Where(f => f.Time.Visible(c)).Select(f => f.Fact.Id).ToHashSet();
                    var later = facts.Where(f => f.Time.Visible(Cutoff.AsKnownAt(M(m + 20)))).Select(f => f.Fact.Id).ToHashSet();
                    Assert.Subset(later, now);
                }
            }
            Assert.Equal(Replay(Cutoff.Current), Replay(new Cutoff(DateTimeOffset.MaxValue, DateTimeOffset.MaxValue)));
            Assert.Equal(Replay(new Cutoff(M(10_000), M(10_000))), Replay(Cutoff.Current));
        }
    }
}

public sealed class SpatialTests
{
    static double[][] Rect(double x, double y, double w, double h) => [[x, y], [x + w, y], [x + w, y + h], [x, y + h]];

    [Fact]
    public void Polygons_are_normalized_and_simple()
    {
        var bed = Geometry.Validate(Rect(0.1, 0.1, 0.4, 0.3));
        Assert.Equal(0.12, Geometry.Area(bed), 6);
        var c = Geometry.Centroid(bed);
        Assert.Equal(0.3, c.X, 6);
        Assert.Equal(0.25, c.Y, 6);
        Assert.True(Geometry.Contains(bed, new Point(0.2, 0.2)));
        Assert.False(Geometry.Contains(bed, new Point(0.6, 0.2)));

        Assert.Throws<ArgumentException>(() => Geometry.Validate([[0, 0], [1, 1]]));
        Assert.Throws<ArgumentException>(() => Geometry.Validate([[0, 0], [1.5, 0], [1, 1]]));
        Assert.Throws<ArgumentException>(() => Geometry.Validate([[0, 0], [0.5, 0.5], [1, 1]])); // no area
        Assert.Throws<ArgumentException>(() => Geometry.Validate([[0, 0], [1, 1], [1, 0], [0, 1]])); // bow tie
    }

    [Fact]
    public void Walking_routes_use_the_shortest_path()
    {
        var routes = Navigation.ShortestPaths("FOLDING", [
            new Link("FOLDING", "HALL", 4), new Link("HALL", "LAUNDRY", 6), new Link("LAUNDRY", "Y01", 2),
            new Link("FOLDING", "Y01", 30), new Link("HALL", "BED", 3),
        ]);
        Assert.Equal(12, routes["Y01"].Seconds);
        Assert.Equal(["FOLDING", "HALL", "LAUNDRY", "Y01"], routes["Y01"].Path);
        Assert.Equal(7, routes["BED"].Seconds);
        Assert.False(routes.ContainsKey("GARAGE"));
        Assert.Throws<ArgumentException>(() => Navigation.ShortestPaths("A", [new Link("A", "B", -1)]));
    }
}

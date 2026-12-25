using System.Text.Json;
using Sock.Domain;

namespace Sock.Domain.Tests;

/// <summary>
/// Runs the same JSON vectors as apps/web/src/core/core.test.ts so the C# and
/// TypeScript implementations make the same decisions.
/// </summary>
public class SharedVectorTests
{
    static readonly string VectorDir = FindVectors();

    static string FindVectors()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "test-vectors");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("fixtures/test-vectors not found");
    }

    static JsonElement Load(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(VectorDir, name))).RootElement;

    static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static List<string> Strs(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).ToList();

    public static IEnumerable<object[]> ReconciliationCases() =>
        Load("reconciliation.json").GetProperty("cases").EnumerateArray().Select(c => new object[] { c.GetProperty("name").GetString()! });

    [Theory]
    [MemberData(nameof(ReconciliationCases))]
    public void Reconciliation(string name)
    {
        var c = Load("reconciliation.json").GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        var manifest = c.GetProperty("manifest").EnumerateArray()
            .Select(m => new ManifestSlot(m.GetProperty("slot").GetString()!, Str(m, "subjectId"), Strs(m.GetProperty("groups")))).ToList();
        var cp = c.GetProperty("checkpoint");
        var obs = cp.GetProperty("observations").EnumerateArray()
            .Select(o => new Observation(o.GetProperty("id").GetString()!, Str(o, "subjectId"), Str(o, "group"))).ToList();

        var r = Reconciler.Reconcile(manifest, new Checkpoint(cp.GetProperty("complete").GetBoolean(), obs));
        var e = c.GetProperty("expected");

        Assert.Equal(e.GetProperty("status").GetString(), r.Status.ToString().ToLowerInvariant());
        Assert.Equal(e.GetProperty("expectedQuantity").GetInt32(), r.ExpectedQuantity);
        Assert.Equal(e.GetProperty("observedQuantity").GetInt32(), r.ObservedQuantity);
        Assert.Equal(e.GetProperty("matched").GetInt32(), r.Matched);
        Assert.Equal(e.GetProperty("shortage").GetInt32(), r.Shortage);
        Assert.Equal(e.GetProperty("surplus").GetInt32(), r.Surplus);
        Assert.Equal(e.GetProperty("lowerBound").GetInt32(), r.LowerBound);
        Assert.Equal(Strs(e.GetProperty("definitelyMissing")), r.DefinitelyMissing);
        Assert.Equal(Strs(e.GetProperty("possiblyMissing")), r.PossiblyMissing);
        Assert.Equal(e.GetProperty("subjectKind").GetString(), r.SubjectKind.ToString().ToLowerInvariant());
        Assert.Equal(Str(e, "subject"), r.Subject);
        Assert.Equal(Strs(e.GetProperty("surplusObservations")), r.SurplusObservations);
    }

    [Fact]
    public void PayoffRatesMatchSpecTable()
    {
        foreach (var t in Load("search.json").GetProperty("targets").EnumerateArray())
            Assert.Equal(t.GetProperty("rate").GetDouble(),
                SearchModel.PayoffRate(t.GetProperty("prior").GetDouble(), t.GetProperty("detection").GetDouble(), t.GetProperty("seconds").GetDouble()), 10);
    }

    public static IEnumerable<object[]> SearchUpdates() =>
        Load("search.json").GetProperty("updates").EnumerateArray().Select(u => new object[] { u.GetProperty("name").GetString()! });

    [Theory]
    [MemberData(nameof(SearchUpdates))]
    public void SearchUpdate(string name)
    {
        var v = Load("search.json");
        var priors = v.GetProperty("targets").EnumerateArray().ToDictionary(t => t.GetProperty("id").GetString()!, t => t.GetProperty("prior").GetDouble());
        priors[v.GetProperty("elsewhere").GetProperty("id").GetString()!] = v.GetProperty("elsewhere").GetProperty("prior").GetDouble();
        var model = new SearchModel(priors);
        var u = v.GetProperty("updates").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        foreach (var i in u.GetProperty("inspections").EnumerateArray())
            model.RecordMiss(i.GetProperty("targetId").GetString()!, i.GetProperty("method").GetString()!, i.GetProperty("coverage").GetString()!, i.GetProperty("detection").GetDouble());

        Assert.Equal(u.GetProperty("acceptedInspections").GetInt32(), model.AcceptedInspections);
        foreach (var p in u.GetProperty("posterior").EnumerateObject())
            Assert.Equal(p.Value.GetDouble(), model.Weights[p.Name], 12);
    }

    static CaseStatus ParseStatus(string s) => s switch
    {
        "open" => CaseStatus.Open,
        "investigating" => CaseStatus.Investigating,
        "candidate_found" => CaseStatus.CandidateFound,
        "closed" => CaseStatus.Closed,
        _ => throw new ArgumentException(s),
    };

    static CaseCommand ParseCommand(string s) =>
        Enum.Parse<CaseCommand>(string.Concat(s.Split('_').Select(p => char.ToUpperInvariant(p[0]) + p[1..])));

    [Fact]
    public void LifecycleTransitions()
    {
        foreach (var t in Load("lifecycle.json").GetProperty("transitions").EnumerateArray())
        {
            var from = ParseStatus(t.GetProperty("from").GetString()!);
            var cmd = ParseCommand(t.GetProperty("command").GetString()!);
            var needs = t.TryGetProperty("requires", out _);
            if (Str(t, "error") is { } error)
            {
                var ex = Assert.Throws<TransitionException>(() => CaseLifecycle.Transition(from, cmd, "late evidence", "E99"));
                Assert.Equal(error, ex.Message);
            }
            else
            {
                Assert.Equal(ParseStatus(t.GetProperty("to").GetString()!),
                    CaseLifecycle.Transition(from, cmd, needs ? "late evidence" : null, needs ? "E99" : null));
            }
        }
    }

    [Fact]
    public void ReopenWithoutReasonIsRefused() =>
        Assert.Throws<TransitionException>(() => CaseLifecycle.Transition(CaseStatus.Closed, CaseCommand.Reopen, "", "E01"));

    [Fact]
    public void ContainmentCyclesAreRejected()
    {
        var v = Load("lifecycle.json").GetProperty("containment");
        var c = new Containment();
        foreach (var e in v.GetProperty("edges").EnumerateArray()) c.Place(e[0].GetString()!, e[1].GetString()!);
        foreach (var a in v.GetProperty("attempts").EnumerateArray())
        {
            void Act() => c.Place(a.GetProperty("child").GetString()!, a.GetProperty("parent").GetString()!);
            if (a.GetProperty("accepted").GetBoolean()) Act();
            else Assert.Throws<TransitionException>(Act);
        }
        Assert.Equal(["chair"], c.Chain("D03"));
    }
}

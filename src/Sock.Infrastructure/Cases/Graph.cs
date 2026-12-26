using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Cases;

public sealed record GraphNode(Guid Id, string Code, string Type, string Label, bool Focus, int Hop, int HiddenNeighbors);

/// <summary>
/// One relationship at the cutoff. Kind is observed (recorded directly), derived (computed
/// from records with the same load or checkpoint) or proposed (a heuristic suggestion).
/// </summary>
public sealed record GraphEdge(
    string Id, Guid From, Guid To, string Predicate, string Kind, string Detail, IReadOnlyList<string> Sources,
    DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo, DateTimeOffset? RecordedAt, bool LearnedLater);

public sealed record CaseGraph(
    string Mode, string Notice, Guid Focus, int Hops, int Limit, bool Truncated,
    IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphEdge> Edges, IReadOnlyList<string> Legend);

public static class GraphBuilder
{
    public static readonly string[] Kinds = ["observed", "derived", "proposed"];

    public static CaseGraph Build(CaseFacts f, ReplayState state, Cutoff cut, Guid? focus, int hops, int limit, IReadOnlySet<string> include)
    {
        var tz = f.TimeZone;
        DateTimeOffset? L(DateTimeOffset? t) => t is { } v ? Clock.Local(v, tz) : null;
        var subjectId = f.Objects.Values.FirstOrDefault(o => o.DisplayCode == state.Case?.Subject.Code && o.Type == state.Case?.Subject.Type)?.Id ?? f.Case.SubjectId;
        var edges = new List<GraphEdge>();

        foreach (var e in f.Edges.Where(e => e.HeldAt(cut)))
        {
            var src = e.SourceEventId is { } s ? new[] { "EV:" + s.ToString("N")[..8] } : [];
            var detail = e.Predicate == Predicates.Connects ? $"{e.Weight:0} s walk" : e.Predicate.Replace('_', ' ').ToLowerInvariant();
            edges.Add(new(e.Id.ToString(), e.FromId, e.ToId, e.Predicate, "observed", detail, src, L(e.ValidFrom), L(e.ValidTo), L(e.RecordedAt),
                new Bitemporal(e.ValidFrom, e.RecordedAt, e.SupersededAt).LearnedLater(cut)));
        }

        var load = f.Load;
        foreach (var cp in state.Checkpoints.Where(x => !x.Future))
        {
            if (cp.Location is null) continue;
            var src = new[] { cp.Evidence ?? cp.Label };
            edges.Add(new($"count:{cp.Sequence}.{cp.Revision}", load.Id, cp.Location.Id, "OBSERVED_IN", "derived",
                $"{cp.Label} {cp.Stage} count: {cp.Result.Summary}", src, cp.OccurredAt, null, cp.RecordedAt, cp.LearnedLater));
            if (cp.SeenSubject && state.Case?.SubjectKind == "individual")
                edges.Add(new($"seen:{cp.Sequence}.{cp.Revision}", subjectId, cp.Location.Id, "OBSERVED_IN", "derived",
                    $"positively identified at {cp.Label} ({cp.Stage})", src, cp.OccurredAt, null, cp.RecordedAt, cp.LearnedLater));
        }
        foreach (var e in f.Edges.Where(e => e.Predicate == Predicates.ManifestedIn && e.ToId == load.Id && e.FromId != subjectId
                     && e.FromType is ObjectTypes.Garment or ObjectTypes.Container && new Bitemporal(e.ValidFrom, e.RecordedAt, e.SupersededAt).Known(cut)))
            edges.Add(new($"cotravel:{e.FromId:N}", subjectId, e.FromId, "CO_TRAVELED_WITH", "derived",
                $"both recorded in load {load.DisplayCode}", ["MANIFEST:" + load.DisplayCode], L(e.ValidFrom), null, L(e.RecordedAt), false));
        foreach (var i in state.Inspections)
            edges.Add(new($"search:{i.Id:N}", subjectId, i.Target.Id, "SEARCHED", "observed",
                $"{i.Outcome.Replace('_', ' ')} · {i.Method} ({i.Coverage})", ["EV:" + i.EventId.ToString("N")[..8]], i.OccurredAt, null, i.RecordedAt, i.LearnedLater));
        if (state.Case is { Status: not CaseStatuses.Closed } && state.Recommendations is { } recs)
            foreach (var r in recs.Targets.Where(t => t.Target is not null).Take(3))
                edges.Add(new($"proposed:{r.Target!.Id:N}", subjectId, r.Target.Id, "POSSIBLY_IN", "proposed",
                    $"rank {r.Rank} under {recs.Model}: an ordering, not a probability", r.Basis, null, null, null, false));

        edges = edges.Where(e => include.Contains(e.Kind)).ToList();

        // Breadth-first from the focus, one hop at a time, bounded by the node limit.
        var start = focus is { } fid && f.Objects.ContainsKey(fid) ? fid : subjectId;
        var adjacency = edges.SelectMany(e => new[] { (A: e.From, B: e.To), (A: e.To, B: e.From) })
            .GroupBy(x => x.A).ToDictionary(g => g.Key, g => g.Select(x => x.B).Distinct().ToList());
        var hop = new Dictionary<Guid, int> { [start] = 0 };
        var frontier = new List<Guid> { start };
        var truncated = false;
        for (var h = 1; h <= hops && frontier.Count > 0; h++)
        {
            var next = new List<Guid>();
            foreach (var n in frontier.OrderBy(n => f.Objects.TryGetValue(n, out var o) ? o.DisplayCode : ""))
                foreach (var m in (adjacency.GetValueOrDefault(n) ?? []).OrderBy(m => f.Objects[m].DisplayCode, StringComparer.Ordinal))
                {
                    if (hop.ContainsKey(m)) continue;
                    if (hop.Count >= limit) { truncated = true; break; }
                    hop[m] = h;
                    next.Add(m);
                }
            frontier = next;
        }
        var shownEdges = edges.Where(e => hop.ContainsKey(e.From) && hop.ContainsKey(e.To)).ToList();
        var nodes = hop.OrderBy(kv => kv.Value).ThenBy(kv => f.Objects[kv.Key].DisplayCode, StringComparer.Ordinal).Select(kv =>
        {
            var o = f.Objects[kv.Key];
            var hidden = (adjacency.GetValueOrDefault(kv.Key) ?? []).Count(m => !hop.ContainsKey(m));
            return new GraphNode(o.Id, o.DisplayCode, o.Type, Labels.Label(o), kv.Key == start, kv.Value, hidden);
        }).ToList();

        return new CaseGraph(state.Mode, state.Notice, start, hops, limit, truncated, nodes, shownEdges,
        [
            "observed — recorded directly (solid line)",
            "derived — computed from records sharing a load or checkpoint (solid, lighter)",
            "proposed — a rules-v1 suggestion, not a sighting (dashed line)",
            "No line means no recorded route. The Bureau does not draw what it has not seen.",
        ]);
    }
}

public sealed record Answer(int Number, string Question, string Text, IReadOnlyList<string> Refs, IReadOnlyList<string> Items);

public sealed record OtherCase(CaseRecord Case, SockObject Subject, string LoadCode, IReadOnlySet<string> SubjectGroups);

/// <summary>The five questions of §4, answered from the records held at the cutoff.</summary>
public static class Questions
{
    public static IReadOnlyList<Answer> Answer(CaseFacts f, ReplayState s, Cutoff cut, IReadOnlyList<OtherCase> others, IReadOnlyList<Report> reports)
    {
        var tz = f.TimeZone;
        string T(DateTimeOffset t) => Clock.Local(t, tz).ToString("HH:mm");
        var subject = s.Case?.Subject.Code ?? f.Objects[f.Case.SubjectId].DisplayCode;
        var load = f.Load.DisplayCode;
        var stops = s.EvidenceStops;
        var answers = new List<Answer>();

        // 1. Bedding that shared the load after the last sighting.
        var bedding = f.Edges.Where(e => e.Predicate == Predicates.ManifestedIn && e.ToId == f.Load.Id && e.FromType == ObjectTypes.Garment
                && new Bitemporal(e.ValidFrom, e.RecordedAt, e.SupersededAt).Known(cut))
            .Select(e => Labels.Label(f.Objects[e.FromId])).OrderBy(x => x).ToList();
        var since = stops?.LastSeen is { } ls ? $"after {Labels.Checkpoint(ls.Checkpoint)} ({ls.Stage}, {ls.At:HH:mm})" : "since intake (no confirmed sighting)";
        answers.Add(new(1, $"Which bedding shared a load with {subject} after its last confirmed sighting?",
            bedding.Count == 0 ? $"No bedding is recorded in {load}." : $"{string.Join(", ", bedding)} traveled in {load} {since}.",
            ["MANIFEST:" + load, .. stops?.LastSeen?.Evidence is { } e1 ? new[] { e1 } : []], bedding));

        // 2. Inspection targets moved after the shortage was recorded.
        var targetIds = (s.Recommendations?.Targets.Where(t => t.Target is not null).Select(t => t.Target!.Id) ?? [])
            .Concat(s.Inspections.Select(i => i.Target.Id)).ToHashSet();
        var shortAt = f.Checkpoints.FirstOrDefault(x => x.Row.Sequence == stops?.FirstShort?.Checkpoint && x.Time.Visible(cut))?.Row.OccurredAt;
        // A move needs an earlier location: the first placement at registration is not a move.
        var placements = f.Edges.Where(e => e.Predicate == Predicates.LocatedIn && targetIds.Contains(e.FromId)
                                            && new Bitemporal(e.ValidFrom, e.RecordedAt, e.SupersededAt).Known(cut)).ToList();
        Edge? Before(Edge e) => placements.Where(p => p.FromId == e.FromId && p.ValidFrom < e.ValidFrom)
            .OrderByDescending(p => p.ValidFrom).FirstOrDefault();
        var moves = shortAt is null ? [] : placements
            .Where(e => e.ValidFrom > shortAt && e.ValidFrom <= cut.At && Before(e) is { } prev && prev.ToId != e.ToId)
            .OrderBy(e => e.ValidFrom).ToList();
        answers.Add(new(2, "Which inspection targets were moved after the shortage was recorded?",
            shortAt is null ? "No shortage is on record at this point."
            : moves.Count == 0 ? "None of the targets on the list moved after the short count."
            : string.Join(" ", moves.Select(e => $"{f.Objects[e.FromId].DisplayCode} moved from {f.Objects[Before(e)!.ToId].DisplayCode} to {f.Objects[e.ToId].DisplayCode} at {T(e.ValidFrom)}.")),
            moves.Where(e => e.SourceEventId.HasValue).Select(e => "EV:" + e.SourceEventId!.Value.ToString("N")[..8]).ToList(),
            moves.Select(e => $"{f.Objects[e.FromId].DisplayCode} → {f.Objects[e.ToId].DisplayCode}").ToList()));

        // 3. The earliest checkpoint where the count was definitely short.
        var lateNote = stops?.FirstShort is { LearnedLater: true } ? " That count was entered later than the moment being replayed." : "";
        answers.Add(new(3, "What was the earliest checkpoint where the count was definitely short?",
            stops?.FirstShort is { } fs ? $"{Labels.Checkpoint(fs.Checkpoint)}, the {fs.Stage} count at {fs.At:HH:mm}: {fs.Statement}{lateNote}" : "No complete count is short at this point.",
            stops?.FirstShort?.Evidence is { } e3 ? [e3] : [], []));

        // 4. Claims resting on a record that has since been corrected.
        var corrected = CorrectedRefs(f, cut);
        var dependent = reports.Where(r => r.IssuedAt <= cut.KnownAt)
            .SelectMany(r => Json.Read<ReportBody>(r.Body).Sentences.Where(x => x.Refs.Any(corrected.ContainsKey))
                .Select(x => $"Memo revision {r.Revision}: \"{x.Text}\" cites {string.Join(", ", x.Refs.Where(corrected.ContainsKey))}")).ToList();
        var supersededCounts = f.Checkpoints.Where(x => x.Row.SupersededAt is { } at && at <= cut.KnownAt)
            .Select(x => $"{Labels.Checkpoint(x.Row.Sequence)} revision {x.Row.Revision} ({x.Row.Stage}) was {(f.Corrections.FirstOrDefault(k => k.TargetEventId == x.Row.EventId)?.Action == CorrectionActions.Retract ? "retracted" : "amended")}").ToList();
        var supersededSearches = f.Inspections.Where(x => x.Row.SupersededAt is { } at && at <= cut.KnownAt)
            .Select(x => $"the {f.Objects[x.Row.TargetId].DisplayCode} search (revision {x.Row.Revision}) was corrected").ToList();
        var items = dependent.Concat(supersededCounts).Concat(supersededSearches).ToList();
        answers.Add(new(4, "Which claims depend on a record the investigator has since corrected?",
            items.Count == 0 ? "No record behind this case has been corrected."
            : dependent.Count == 0 ? $"Corrections on record: {string.Join("; ", supersededCounts.Concat(supersededSearches))}. No issued memo cites the superseded versions."
            : $"{dependent.Count} memo sentence{(dependent.Count == 1 ? "" : "s")} cite a superseded record. Restated revisions replace them.",
            corrected.Keys.Order().ToList(), items));

        // 5. The same shortage counted twice by separate investigations.
        var mine = s.Case;
        var overlaps = new List<string>();
        if (mine is { Status: not CaseStatuses.Closed })
        {
            var myGroups = f.Edges.Where(e => e.FromId == f.Case.SubjectId && e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group && e.HeldAt(cut))
                .Select(e => f.Objects[e.ToId].DisplayCode).ToHashSet();
            foreach (var o in others.Where(o => o.Case.Id != f.Case.Id && o.Case.Status != CaseStatuses.Closed && o.Case.OpenedAt <= cut.At))
            {
                var number = Db.CaseNumber(o.Case.Number);
                if (o.Subject.Id == f.Case.SubjectId)
                    overlaps.Add($"{number} (load {o.LoadCode}) is also an active case for {subject}.");
                else if (o.Case.LoadId == f.Case.LoadId && mine.SubjectKind == "individual" && o.Subject.Type == ObjectTypes.Group && myGroups.Contains(o.Subject.DisplayCode))
                    overlaps.Add($"{number} counts a shortage in {o.Subject.DisplayCode} in the same load; {subject} belongs to {o.Subject.DisplayCode}, so the two may be one missing sock.");
                else if (o.Case.LoadId == f.Case.LoadId && mine.SubjectKind == "group" && o.SubjectGroups.Contains(subject))
                    overlaps.Add($"{number} is an individual case for {o.Subject.DisplayCode}, a member of {subject}, in the same load; the two may be one missing sock.");
            }
        }
        answers.Add(new(5, "Have two apparently separate investigations counted the same shortage twice?",
            mine is null ? "The case was not open at this point."
            : mine.Status == CaseStatuses.Closed ? "This case is closed, so it no longer counts a shortage."
            : overlaps.Count == 0 ? "No. No other active case covers this subject or its group."
            : $"Possibly: {string.Join(" ", overlaps)}",
            [], overlaps));
        return answers;
    }

    /// <summary>References (evidence codes and event ids) of records superseded by the cutoff, with what replaced them.</summary>
    public static Dictionary<string, string> CorrectedRefs(CaseFacts f, Cutoff cut)
    {
        var refs = new Dictionary<string, string>();
        foreach (var x in f.Checkpoints.Where(x => x.Row.SupersededAt is { } at && at <= cut.KnownAt))
        {
            var why = $"{Labels.Checkpoint(x.Row.Sequence)} revision {x.Row.Revision} was corrected";
            if (x.EvidenceCode is { } code) refs.TryAdd(code, why);
            refs.TryAdd("EV:" + x.Row.EventId.ToString("N")[..8], why);
        }
        foreach (var x in f.Inspections.Where(x => x.Row.SupersededAt is { } at && at <= cut.KnownAt))
            refs.TryAdd("EV:" + x.Row.EventId.ToString("N")[..8], $"the {f.Objects[x.Row.TargetId].DisplayCode} search was corrected");
        return refs;
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Domain;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;

namespace Sock.Api.Features;

public sealed record SetGeometry(double[][]? Polygon);
public sealed record RecordLink(string? A, string? B, double? Seconds);
public sealed record Moment(string Kind, string Label, DateTimeOffset OccurredAt, DateTimeOffset RecordedAt, DateTimeOffset? SupersededAt,
    string? Reference, Guid EventId, int MinutesLate);

/// <summary>
/// The intelligence desk (milestone 5): replay on two clocks, the temporal graph, the five
/// questions, revision history and the floor plan.
/// </summary>
public static class DeskEndpoints
{
    static async Task<string> Tz(SockDb db, Guid household) => (await db.Households.SingleAsync(h => h.Id == household)).TimeZone;

    /// <summary>
    /// at limits occurrence time, knownAt limits record time. With only at, the replay is "as
    /// known then"; retrospective=true keeps at and reveals everything entered since.
    /// Times without an offset are read in the household's time zone.
    /// </summary>
    public static Cutoff ParseCutoff(string? at, string? knownAt, bool? retrospective, string tz)
    {
        if (at is null && knownAt is null) return Cutoff.Current;
        var a = at is null ? DateTimeOffset.MaxValue : Parse(at, "at", tz);
        var k = knownAt is not null ? Parse(knownAt, "knownAt", tz) : retrospective == true ? DateTimeOffset.MaxValue : a;
        return new Cutoff(a, k);
    }

    static DateTimeOffset Parse(string s, string field, string tz)
    {
        var hasOffset = s.EndsWith('Z') || s.EndsWith('z') || System.Text.RegularExpressions.Regex.IsMatch(s, @"T.*[+-]\d\d:?\d\d$");
        if (hasOffset && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var o)) return o.ToUniversalTime();
        if (!hasOffset && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d, DateTimeKind.Unspecified), TimeZoneInfo.FindSystemTimeZoneById(tz)), TimeSpan.Zero);
        throw ApiError.BadRequest($"{field} must be an ISO 8601 time, for example 2026-12-20T22:31:00-06:00.");
    }

    static async Task<(CaseRecord Case, CaseFacts Facts, Cutoff Cut)?> Open(SockDb db, string id, string? at, string? knownAt, bool? retrospective)
    {
        var c = await new CaseQueries(db).Find(id);
        if (c is null) return null;
        var facts = await CaseFacts.Read(db, c);
        return (c, facts, ParseCutoff(at, knownAt, retrospective, facts.TimeZone));
    }

    static IResult Guarded(Func<IResult> f)
    {
        try { return f(); } catch (ApiError e) { return e.ToResult(); }
    }

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/cases/{id}/replay", async (string id, string? at, string? knownAt, bool? retrospective, SockDb db) =>
        {
            try
            {
                var o = await Open(db, id, at, knownAt, retrospective);
                if (o is null) return ApiError.NotFound().ToResult();
                return Results.Ok(Replay.At(o.Value.Facts, o.Value.Cut));
            }
            catch (ApiError e) { return e.ToResult(); }
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/timeline", async (string id, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            var f = await CaseFacts.Read(db, c);
            var tz = f.TimeZone;
            DateTimeOffset L(DateTimeOffset t) => Clock.Local(t, tz);
            var moments = new List<Moment>();
            foreach (var x in f.Checkpoints)
                moments.Add(new("count", $"{Labels.Checkpoint(x.Row.Sequence)} {x.Row.Stage}" + (x.Row.Revision > 1 ? $" (revision {x.Row.Revision})" : ""),
                    L(x.Row.OccurredAt), L(x.Row.RecordedAt), x.Row.SupersededAt is { } s ? L(s) : null,
                    x.EvidenceCode, x.Row.EventId, (int)Math.Max(0, (x.Row.RecordedAt - x.Row.OccurredAt).TotalMinutes)));
            foreach (var x in f.Inspections)
                moments.Add(new("search", $"{f.Objects[x.Row.TargetId].DisplayCode} {x.Row.Outcome.Replace('_', ' ')}" + (x.Row.Revision > 1 ? $" (revision {x.Row.Revision})" : ""),
                    L(x.Row.OccurredAt), L(x.Row.RecordedAt), x.Row.SupersededAt is { } s ? L(s) : null,
                    "EV:" + x.Row.EventId.ToString("N")[..8], x.Row.EventId, (int)Math.Max(0, (x.Row.RecordedAt - x.Row.OccurredAt).TotalMinutes)));
            foreach (var v in f.Versions)
                moments.Add(new("case", $"v{v.Version} {v.Kind}", L(v.OccurredAt), L(v.RecordedAt), null,
                    "EV:" + v.EventId.ToString("N")[..8], v.EventId, (int)Math.Max(0, (v.RecordedAt - v.OccurredAt).TotalMinutes)));
            var instants = f.Checkpoints.SelectMany(x => new[] { x.Row.OccurredAt, x.Row.RecordedAt })
                .Concat(f.Inspections.SelectMany(x => new[] { x.Row.OccurredAt, x.Row.RecordedAt }))
                .Concat(f.Versions.SelectMany(v => new[] { v.OccurredAt, v.RecordedAt }))
                .Distinct().Order().Select(L).ToList();
            return Results.Ok(new
            {
                caseId = Db.CaseNumber(c.Number), timeZone = tz,
                start = instants.FirstOrDefault(), end = instants.LastOrDefault(), instants,
                moments = moments.OrderBy(m => m.OccurredAt).ThenBy(m => m.RecordedAt),
            });
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/history", async (string id, SockDb db) =>
        {
            var c = await new CaseQueries(db).Find(id);
            if (c is null) return ApiError.NotFound().ToResult();
            var tz = await Tz(db, c.HouseholdId);
            var versions = await (from v in db.CaseVersions
                                  join e in db.Events on v.EventId equals e.Id
                                  join s in db.Objects on v.SubjectId equals s.Id
                                  join m in db.Members on e.ActorId equals m.Id into mj from m in mj.DefaultIfEmpty()
                                  where v.CaseId == c.Id orderby v.Version
                                  select new { v, e.Payload, subject = s.DisplayCode, actor = m == null ? null : m.Pseudonym }).ToListAsync();
            var rows = new List<object>();
            for (var i = 0; i < versions.Count; i++)
            {
                var (cur, prev) = (versions[i], i > 0 ? versions[i - 1] : null);
                var changes = new List<string>();
                void Diff(string name, object? a, object? b) { if (prev is not null && !Equals(a, b)) changes.Add($"{name}: {a ?? "—"} → {b ?? "—"}"); }
                Diff("status", prev?.v.Status, cur.v.Status);
                Diff("disposition", prev?.v.Disposition, cur.v.Disposition);
                Diff("subject", prev?.subject, cur.subject);
                Diff("missing", prev?.v.MissingQuantity, cur.v.MissingQuantity);
                if (prev is not null && (prev.v.Candidate is null) != (cur.v.Candidate is null))
                    changes.Add(cur.v.Candidate is null ? "candidate cleared" : "candidate recorded");
                rows.Add(new
                {
                    cur.v.Version, cur.v.Kind, cur.v.Status, cur.v.Disposition, cur.subject, cur.v.SubjectKind, cur.v.MissingQuantity,
                    occurredAt = Clock.Local(cur.v.OccurredAt, tz), recordedAt = Clock.Local(cur.v.RecordedAt, tz), cur.actor,
                    eventId = cur.v.EventId, reference = "EV:" + cur.v.EventId.ToString("N")[..8], changes,
                    payload = JsonSerializer.Deserialize<JsonElement>(cur.Payload),
                });
            }
            var reports = await db.Reports.Where(r => r.CaseId == c.Id).OrderBy(r => r.Revision).ToListAsync();
            var eventIds = await db.Events.Where(e => e.StreamId == c.Id || e.StreamId == c.LoadId).Select(e => e.Id).ToListAsync();
            var corrections = await (from x in db.Corrections join ev in db.Evidence on x.EvidenceId equals ev.Id
                                     join m in db.Members on x.ActorId equals m.Id
                                     where eventIds.Contains(x.TargetEventId) orderby x.RecordedAt
                                     select new { x, evidence = ev.Code, actor = m.Pseudonym }).ToListAsync();
            return Results.Ok(new
            {
                caseId = Db.CaseNumber(c.Number), c.Version,
                versions = rows,
                reports = reports.Select(r => new
                {
                    r.Revision, r.BasisVersion, issuedAt = Clock.Local(r.IssuedAt, tz), status = ReportStatus(r), r.Note,
                    withdrawnAt = r.WithdrawnAt is { } w ? Clock.Local(w, tz) : (DateTimeOffset?)null,
                    supersededAt = r.SupersededAt is { } s ? Clock.Local(s, tz) : (DateTimeOffset?)null,
                }),
                corrections = corrections.Select(k => new
                {
                    k.x.Id, k.x.TargetKind, k.x.Action, k.x.Reason, k.evidence, k.actor, recordedAt = Clock.Local(k.x.RecordedAt, tz),
                    targetEventId = k.x.TargetEventId, correctionEventId = k.x.CorrectionEventId,
                    changes = JsonSerializer.Deserialize<JsonElement>(k.x.Changes),
                }),
            });
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/graph", async (string id, string? at, string? knownAt, bool? retrospective, string? focus, int? hops, int? limit, string? include, SockDb db) =>
        {
            try
            {
                var o = await Open(db, id, at, knownAt, retrospective);
                if (o is null) return ApiError.NotFound().ToResult();
                var (_, facts, cut) = o.Value;
                Guid? focusId = null;
                if (focus is not null)
                {
                    focusId = Guid.TryParse(focus, out var g) ? g
                        : facts.Objects.Values.Where(x => x.DisplayCode == focus.ToUpperInvariant()).Select(x => (Guid?)x.Id).FirstOrDefault();
                    if (focusId is null || !facts.Objects.ContainsKey(focusId.Value)) throw new ApiError(422, "Unknown object", $"focus: no object '{focus}' in this household.");
                }
                var kinds = (include ?? string.Join(',', GraphBuilder.Kinds)).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                if (kinds.Count == 0 || kinds.Except(GraphBuilder.Kinds).Any()) throw ApiError.BadRequest("include is a comma list of observed, derived, proposed.");
                var state = Replay.At(facts, cut);
                return Results.Ok(GraphBuilder.Build(facts, state, cut, focusId, Math.Clamp(hops ?? 1, 1, 4), Math.Clamp(limit ?? 50, 5, 200), kinds));
            }
            catch (ApiError e) { return e.ToResult(); }
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/cases/{id}/questions", async (string id, string? at, string? knownAt, bool? retrospective, SockDb db) =>
        {
            try
            {
                var o = await Open(db, id, at, knownAt, retrospective);
                if (o is null) return ApiError.NotFound().ToResult();
                var (c, facts, cut) = o.Value;
                var state = Replay.At(facts, cut);
                var others = (await (from x in db.Cases join s in db.Objects on x.SubjectId equals s.Id join l in db.Objects on x.LoadId equals l.Id
                                     where x.Id != c.Id select new { x, s, load = l.DisplayCode }).ToListAsync())
                    .Select(x => new OtherCase(x.x, x.s, x.load, facts.Edges
                        .Where(e => e.FromId == x.s.Id && e.Predicate == Predicates.MemberOf && e.ToType == ObjectTypes.Group && e.HeldAt(cut))
                        .Select(e => facts.Objects[e.ToId].DisplayCode).ToHashSet())).ToList();
                var reports = await db.Reports.Where(r => r.CaseId == c.Id).OrderBy(r => r.Revision).ToListAsync();
                return Results.Ok(new { state.Mode, state.Notice, caseId = Db.CaseNumber(c.Number), answers = Questions.Answer(facts, state, cut, others, reports) });
            }
            catch (ApiError e) { return e.ToResult(); }
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/map", async (HttpContext http, string? @case, string? at, string? knownAt, bool? retrospective, string? from, SockDb db) =>
        {
            try
            {
                var tz = await Tz(db, Actor.From(http.User).HouseholdId);
                IReadOnlyDictionary<Guid, SockObject> objects;
                IReadOnlyList<Edge> edges;
                ReplayState? state = null;
                var cut = ParseCutoff(at, knownAt, retrospective, tz);
                if (@case is not null)
                {
                    var c = await new CaseQueries(db).Find(@case) ?? throw ApiError.NotFound();
                    var facts = await CaseFacts.Read(db, c);
                    state = Replay.At(facts, cut);
                    objects = facts.Objects;
                    edges = facts.Edges;
                }
                else
                {
                    objects = await db.Objects.AsNoTracking().ToDictionaryAsync(o => o.Id);
                    edges = await db.Edges.AsNoTracking().Where(e => e.Predicate == Predicates.LocatedIn || e.Predicate == Predicates.Connects).ToListAsync();
                }
                Guid? origin = null;
                if (from is not null)
                    origin = (await Objects.Resolve(db, from, "from", ObjectTypes.Place, ObjectTypes.Appliance)).Id;
                var mode = cut.IsCurrent ? "current" : cut.Retrospective ? "retrospective" : "as_known_then";
                var notice = state?.Notice ?? (cut.IsCurrent ? "Placements as recorded now." : $"Placements as known at {Clock.Local(cut.KnownAt == DateTimeOffset.MaxValue ? cut.At : cut.KnownAt, tz):yyyy-MM-dd HH:mm}.");
                return Results.Ok(FloorPlan.Build(objects, edges, cut, state, origin, mode, notice));
            }
            catch (ApiError e) { return e.ToResult(); }
        }).RequireAuthorization(Policies.Viewer);

        api.MapPut("/objects/{idOrCode}/geometry", (HttpContext http, string idOrCode, Commands commands, SockDb db) =>
            commands.Run<SetGeometry>(http, async ctx =>
            {
                var o = await Objects.Resolve(db, idOrCode, "id");
                if (ctx.ExpectedVersion != o.Version) throw ApiError.Stale(o.Version);
                if (o.Type is not (ObjectTypes.Place or ObjectTypes.Appliance))
                    throw ApiError.Unprocessable($"Only fixed zones (places and appliances) have floor-plan geometry. A {o.Type} is drawn inside the zone that contains it; record its location instead.",
                        "a LOCATED_IN placement");
                IReadOnlyList<Point>? polygon = null;
                if (ctx.Body.Polygon is not null)
                {
                    try { polygon = Geometry.Validate(ctx.Body.Polygon); }
                    catch (ArgumentException e) { throw ApiError.BadRequest($"polygon: {e.Message}"); }
                }
                var attrs = JsonNode.Parse(o.Attributes)!.AsObject();
                if (polygon is null) attrs.Remove("geometry");
                else attrs["geometry"] = new JsonObject
                {
                    ["polygon"] = new JsonArray(polygon.Select(p => (JsonNode)new JsonArray(Math.Round(p.X, 4), Math.Round(p.Y, 4))).ToArray()),
                };
                o.Attributes = attrs.ToJsonString();
                o.Version++;
                EventLog.Append(db, o.HouseholdId, o.Id, o.Version, "GeometryChanged",
                    new { polygon = polygon?.Select(p => new[] { p.X, p.Y }) }, ctx.Actor.MemberId, ctx.Now, ctx.Now);
                await db.SaveChangesAsync();
                return new CommandResult(200, await Objects.View(db, o), o.Version);
            }, async () => (await db.Objects.AsNoTracking().FirstOrDefaultAsync(x => x.DisplayCode == idOrCode.ToUpper() || x.Id.ToString() == idOrCode))?.Version,
            requireVersion: true)).RequireAuthorization(Policies.Investigator);

        api.MapPost("/map/links", (HttpContext http, Commands commands, SockDb db) => commands.Run<RecordLink>(http, async ctx =>
        {
            var a = await Objects.Resolve(db, ctx.Body.A, "a", ObjectTypes.Place, ObjectTypes.Appliance);
            var b = await Objects.Resolve(db, ctx.Body.B, "b", ObjectTypes.Place, ObjectTypes.Appliance);
            if (a.Id == b.Id) throw ApiError.BadRequest("A link joins two different points.");
            if (ctx.Body.Seconds is not { } seconds || !double.IsFinite(seconds) || seconds is < 0 or > 3600)
                throw ApiError.BadRequest("seconds is the walking time between the two points, 0–3600.");
            if (await db.Edges.Current().AnyAsync(e => e.Predicate == Predicates.Connects && ((e.FromId == a.Id && e.ToId == b.Id) || (e.FromId == b.Id && e.ToId == a.Id))))
                throw ApiError.Conflict($"{a.DisplayCode} and {b.DisplayCode} are already linked. Remove the link to change its time.");
            var ev = await MapEvent(db, ctx, "LinkRecorded", new { a = a.DisplayCode, b = b.DisplayCode, seconds });
            var edge = EdgeHistory.New(ctx.Actor.HouseholdId, a, Predicates.Connects, b, ctx.Now, ctx.Now, ev.Id, seconds);
            db.Edges.Add(edge);
            await db.SaveChangesAsync();
            return new CommandResult(201, new { edge.Id, a = a.DisplayCode, b = b.DisplayCode, seconds }, Location: $"/api/v1/map/links/{edge.Id}");
        })).RequireAuthorization(Policies.Investigator);

        api.MapDelete("/map/links/{id:guid}", (HttpContext http, Guid id, Commands commands, SockDb db) => commands.Run<JsonElement?>(http, async ctx =>
        {
            var edge = await db.Edges.Current().FirstOrDefaultAsync(e => e.Id == id && e.Predicate == Predicates.Connects) ?? throw ApiError.NotFound();
            var ev = await MapEvent(db, ctx, "LinkRemoved", new { link = id });
            await EdgeHistory.End(db, edge, ctx.Now, ctx.Now, ev.Id);
            await db.SaveChangesAsync();
            return new CommandResult(200, new { removed = id, notice = "Link removed. Replays before now still show it." });
        })).RequireAuthorization(Policies.Investigator);
    }

    /// <summary>Navigation links have no object of their own; their events go on the household's map stream.</summary>
    static async Task<EventRecord> MapEvent<T>(SockDb db, CommandContext<T> ctx, string kind, object payload)
    {
        var stream = ctx.Actor.HouseholdId;
        var version = (await db.Events.Where(e => e.StreamId == stream).MaxAsync(e => (int?)e.Version) ?? 0) + 1;
        return EventLog.Append(db, ctx.Actor.HouseholdId, stream, version, kind, payload, ctx.Actor.MemberId, ctx.Now, ctx.Now);
    }

    public static string ReportStatus(Report r) => r.WithdrawnAt is not null ? "withdrawn" : r.SupersededAt is not null ? "superseded" : "current";
}

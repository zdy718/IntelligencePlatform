using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Domain;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;

namespace Sock.Api.Features;

public sealed record RegisterObject(
    string? Type, string? DisplayCode, JsonElement? Attributes,
    string[]? Members, string[]? Groups, string? LocatedIn, string? PairingReason);

public sealed record MoveObject(string? ParentId, DateTimeOffset? OccurredAt);
public sealed record RetireObject(string? Reason);

public static partial class Objects
{
    [GeneratedRegex("^[A-Z0-9][A-Z0-9._-]{0,39}$")]
    private static partial Regex CodePattern();

    public static string NormalizeCode(string? code)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!CodePattern().IsMatch(c)) throw ApiError.BadRequest("displayCode must be 1–40 letters, digits, '.', '_' or '-', starting with a letter or digit.");
        return c;
    }

    /// <summary>Accepts an opaque ID or a display code. Another household's objects are simply not found.</summary>
    public static async Task<SockObject> Resolve(SockDb db, string? idOrCode, string field, params string[] types)
    {
        if (string.IsNullOrWhiteSpace(idOrCode)) throw ApiError.BadRequest($"{field} is required.");
        List<SockObject> found;
        if (Guid.TryParse(idOrCode, out var id)) found = await db.Objects.Where(o => o.Id == id).ToListAsync();
        else
        {
            var code = idOrCode.Trim().ToUpperInvariant();
            found = await db.Objects.Where(o => o.DisplayCode == code).ToListAsync();
        }
        if (types.Length > 0) found = found.Where(o => types.Contains(o.Type)).ToList();
        return found.Count switch
        {
            1 => found[0],
            0 => throw new ApiError(422, "Unknown object", $"{field}: no {(types.Length > 0 ? string.Join(" or ", types) : "object")} '{idOrCode}' is registered in this household."),
            _ => throw new ApiError(422, "Ambiguous object", $"{field}: '{idOrCode}' names several objects. Use the opaque ID."),
        };
    }

    public static async Task<object> View(SockDb db, SockObject o)
    {
        var outgoing = await (from e in db.Edges.Current()
                              join t in db.Objects on e.ToId equals t.Id
                              where e.FromId == o.Id && e.Predicate != Predicates.ManifestedIn
                              select new { e.Predicate, t }).ToListAsync();
        var members = o.Type == ObjectTypes.Pair || o.Type == ObjectTypes.Group
            ? await (from e in db.Edges.Current() join s in db.Objects on e.FromId equals s.Id
                     where e.ToId == o.Id && e.Predicate == Predicates.MemberOf
                     orderby s.DisplayCode select s.DisplayCode).ToListAsync()
            : null;
        return new
        {
            o.Id, o.Type, o.DisplayCode, name = Labels.Name(o),
            attributes = JsonSerializer.Deserialize<JsonElement>(o.Attributes),
            o.Version, o.CreatedAt, o.RetiredAt,
            locatedIn = outgoing.Where(x => x.Predicate == Predicates.LocatedIn).Select(x => x.t.DisplayCode).FirstOrDefault(),
            pair = outgoing.Where(x => x.Predicate == Predicates.MemberOf && x.t.Type == ObjectTypes.Pair).Select(x => x.t.DisplayCode).FirstOrDefault(),
            groups = outgoing.Where(x => x.Predicate == Predicates.MemberOf && x.t.Type == ObjectTypes.Group).Select(x => x.t.DisplayCode).ToList(),
            members,
        };
    }

    static Edge NewEdge(Guid household, SockObject from, string predicate, SockObject to, DateTimeOffset at, Guid? evt) =>
        EdgeHistory.New(household, from, predicate, to, at, at, evt);

    static async Task<Containment> CurrentContainment(SockDb db)
    {
        var tree = new Containment();
        var edges = await db.Edges.Current().Where(e => e.Predicate == Predicates.LocatedIn).ToListAsync();
        foreach (var e in edges) tree.Place(e.FromId.ToString(), e.ToId.ToString());
        return tree;
    }

    static readonly string[] Locatable = [ObjectTypes.Container, ObjectTypes.Appliance, ObjectTypes.Place, ObjectTypes.Garment];

    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/objects", async (SockDb db, string? type) =>
        {
            var q = db.Objects.Where(o => o.Type != ObjectTypes.Load);
            if (!string.IsNullOrWhiteSpace(type)) q = q.Where(o => o.Type == type);
            var list = await q.OrderBy(o => o.Type).ThenBy(o => o.DisplayCode).ToListAsync();
            var result = new List<object>();
            foreach (var o in list) result.Add(await View(db, o));
            return Results.Ok(result);
        }).RequireAuthorization(Policies.Viewer);

        api.MapGet("/objects/{idOrCode}", async (string idOrCode, SockDb db) =>
        {
            SockObject o;
            try { o = await Resolve(db, idOrCode, "id"); }
            catch (ApiError) { return ApiError.NotFound().ToResult(); }
            return Results.Ok(await View(db, o));
        }).RequireAuthorization(Policies.Viewer);

        api.MapPost("/objects", (HttpContext http, Commands commands, SockDb db) => commands.Run<RegisterObject>(http, async ctx =>
        {
            var b = ctx.Body;
            if (b.Type is null || !ObjectTypes.Registrable.Contains(b.Type))
                throw ApiError.BadRequest($"type must be one of: {string.Join(", ", ObjectTypes.Registrable)}.");
            var code = NormalizeCode(b.DisplayCode);
            if (await db.Objects.AnyAsync(o => o.Type == b.Type && o.DisplayCode == code))
                throw ApiError.Conflict($"A {b.Type} with display code {code} is already registered.");
            var attrs = b.Attributes is { ValueKind: JsonValueKind.Object } a ? a.GetRawText() : "{}";
            if (attrs.Length > 4000) throw ApiError.BadRequest("attributes must be at most 4000 characters of JSON.");
            if (b.Type == ObjectTypes.Pair && b.PairingReason is { } reason)
                attrs = Json.Write(new Dictionary<string, object?>(JsonSerializer.Deserialize<Dictionary<string, object?>>(attrs)!) { ["pairingReason"] = reason });

            var o = new SockObject
            {
                Id = Guid.NewGuid(), HouseholdId = ctx.Actor.HouseholdId, Type = b.Type, DisplayCode = code,
                Attributes = attrs, Version = 1, CreatedAt = ctx.Now,
            };
            db.Objects.Add(o);
            var ev = EventLog.Append(db, o.HouseholdId, o.Id, 1, "ObjectRegistered",
                new { type = o.Type, displayCode = code }, ctx.Actor.MemberId, ctx.Now, ctx.Now);

            if (b.Groups is { Length: > 0 })
            {
                if (o.Type != ObjectTypes.Sock) throw ApiError.BadRequest("Only socks join compatibility groups.");
                foreach (var g in b.Groups.Distinct())
                    db.Edges.Add(NewEdge(o.HouseholdId, o, Predicates.MemberOf, await Resolve(db, g, "groups", ObjectTypes.Group), ctx.Now, ev.Id));
            }
            if (b.Members is { Length: > 0 })
            {
                if (o.Type != ObjectTypes.Pair) throw ApiError.BadRequest("Only a pair lists members.");
                var socks = new List<SockObject>();
                foreach (var s in b.Members.Distinct()) socks.Add(await Resolve(db, s, "members", ObjectTypes.Sock));
                if (socks.Count != 2) throw ApiError.BadRequest("A pair has exactly two distinct socks.");
                if (socks.Any(s => s.RetiredAt is not null)) throw ApiError.Unprocessable("A retired sock cannot join a pair.");
                foreach (var s in socks) db.Edges.Add(NewEdge(o.HouseholdId, s, Predicates.MemberOf, o, ctx.Now, ev.Id));
            }
            else if (o.Type == ObjectTypes.Pair) throw ApiError.BadRequest("A pair needs members: two sock IDs or codes.");
            if (b.LocatedIn is not null)
            {
                if (!Locatable.Contains(o.Type)) throw ApiError.BadRequest($"A {o.Type} has no LOCATED_IN placement.");
                db.Edges.Add(NewEdge(o.HouseholdId, o, Predicates.LocatedIn, await Resolve(db, b.LocatedIn, "locatedIn", Locatable), ctx.Now, ev.Id));
            }

            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException ex) when (Db.IsExclusionViolation(ex))
            {
                throw ApiError.Unprocessable("A sock may belong to only one active designated pair. End its current pairing first.", "end existing pair");
            }
            return new CommandResult(201, await View(db, o), o.Version, $"/api/v1/objects/{o.Id}");
        })).RequireAuthorization(Policies.Investigator);

        api.MapPut("/objects/{idOrCode}/location", (HttpContext http, string idOrCode, Commands commands, SockDb db) =>
            commands.Run<MoveObject>(http, async ctx =>
            {
                var o = await Resolve(db, idOrCode, "id");
                if (ctx.ExpectedVersion != o.Version) throw ApiError.Stale(o.Version);
                if (!Locatable.Contains(o.Type)) throw ApiError.Unprocessable($"A {o.Type} has no LOCATED_IN placement.");
                var at = ctx.Body.OccurredAt ?? ctx.Now;
                SockObject? parent = ctx.Body.ParentId is null ? null : await Resolve(db, ctx.Body.ParentId, "parentId", Locatable);
                if (parent is not null) (await CurrentContainment(db)).Place(o.Id.ToString(), parent.Id.ToString());

                o.Version++;
                var ev = EventLog.Append(db, o.HouseholdId, o.Id, o.Version, "ObjectMoved",
                    new { to = parent?.DisplayCode }, ctx.Actor.MemberId, at, ctx.Now);
                if (at > ctx.Now.AddMinutes(5)) throw ApiError.BadRequest("A move cannot occur in the future.");
                // A move entered late keeps its real time: replays before it was entered still show the old placement.
                var current = await db.Edges.Current().Where(e => e.FromId == o.Id && e.Predicate == Predicates.LocatedIn).ToListAsync();
                foreach (var e in current)
                {
                    if (at <= e.ValidFrom) throw ApiError.Unprocessable("A move must happen after the current placement began.");
                    await EdgeHistory.End(db, e, at, ctx.Now, ev.Id);
                }
                if (parent is not null) db.Edges.Add(EdgeHistory.New(o.HouseholdId, o, Predicates.LocatedIn, parent, at, ctx.Now, ev.Id));
                await db.SaveChangesAsync();
                return new CommandResult(200, await View(db, o), o.Version);
            }, async () => (await db.Objects.AsNoTracking().FirstOrDefaultAsync(x => x.DisplayCode == idOrCode.ToUpper() || x.Id.ToString() == idOrCode))?.Version,
            requireVersion: true)).RequireAuthorization(Policies.Investigator);

        api.MapPost("/objects/{idOrCode}/retirement", (HttpContext http, string idOrCode, Commands commands, SockDb db) =>
            commands.Run<RetireObject>(http, async ctx =>
            {
                var o = await Resolve(db, idOrCode, "id");
                if (ctx.ExpectedVersion != o.Version) throw ApiError.Stale(o.Version);
                if (o.RetiredAt is not null) throw ApiError.Unprocessable($"{o.DisplayCode} is already retired.");
                if (string.IsNullOrWhiteSpace(ctx.Body.Reason)) throw ApiError.BadRequest("reason is required.");
                o.RetiredAt = ctx.Now;
                o.Version++;
                var retired = EventLog.Append(db, o.HouseholdId, o.Id, o.Version, "ObjectRetired", new { reason = ctx.Body.Reason }, ctx.Actor.MemberId, ctx.Now, ctx.Now);
                // Pair membership ends with retirement; the historical edge is kept.
                foreach (var e in await db.Edges.Current().Where(e => (e.FromId == o.Id || e.ToId == o.Id) && e.Predicate == Predicates.MemberOf).ToListAsync())
                    await EdgeHistory.End(db, e, ctx.Now, ctx.Now, retired.Id);
                await db.SaveChangesAsync();
                return new CommandResult(200, await View(db, o), o.Version);
            }, requireVersion: true)).RequireAuthorization(Policies.Investigator);
    }
}

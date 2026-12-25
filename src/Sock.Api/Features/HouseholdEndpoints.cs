using Microsoft.EntityFrameworkCore;
using Sock.Api.Http;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;

namespace Sock.Api.Features;

public sealed record CreateHousehold(string? Name, string? TimeZone, string? OwnerPseudonym);
public sealed record CreateMember(string? Pseudonym, string? Role);
public sealed record CreateEvidence(string? SourceType, string? Note, DateTimeOffset? CapturedAt);

public static class HouseholdEndpoints
{
    public static object MemberView(Member m) => new { m.Id, m.Pseudonym, m.Role, m.CreatedAt, revoked = m.RevokedAt is not null };

    public static void Map(RouteGroupBuilder api)
    {
        // Bootstrap: create a household and its first owner. The token is returned once.
        api.MapPost("/households", async (CreateHousehold req, SockDb db, TimeProvider time) =>
        {
            var name = (req.Name ?? "").Trim();
            var pseudonym = (req.OwnerPseudonym ?? "").Trim();
            var tz = string.IsNullOrWhiteSpace(req.TimeZone) ? "UTC" : req.TimeZone.Trim();
            if (name.Length is 0 or > 120) return ApiError.BadRequest("name is required (at most 120 characters).").ToResult();
            if (pseudonym.Length is 0 or > 60) return ApiError.BadRequest("ownerPseudonym is required (at most 60 characters). A pseudonym is fine.").ToResult();
            if (!Clock.IsValidZone(tz)) return ApiError.BadRequest($"Unknown time zone '{tz}'. Use an IANA name such as America/Chicago.").ToResult();

            var now = time.GetUtcNow();
            var household = new Household { Id = Guid.NewGuid(), Name = name, TimeZone = tz, CreatedAt = now };
            var token = Tokens.New();
            var owner = new Member
            {
                Id = Guid.NewGuid(), HouseholdId = household.Id, Pseudonym = pseudonym, Role = Roles.Owner,
                TokenHash = Tokens.Hash(token), CreatedAt = now,
            };
            db.Households.Add(household);
            db.Members.Add(owner);
            await db.SaveChangesAsync();
            return Results.Created("/api/v1/household", new
            {
                household = new { household.Id, household.Name, household.TimeZone },
                member = MemberView(owner),
                token,
                notice = "Store this token now. The Bureau keeps only a hash and cannot show it again.",
            });
        }).AllowAnonymous().RequireRateLimiting("bootstrap");

        api.MapGet("/household", async (HttpContext http, SockDb db) =>
        {
            var actor = Actor.From(http.User);
            var h = await db.Households.SingleAsync(x => x.Id == actor.HouseholdId);
            return Results.Ok(new
            {
                household = new { h.Id, h.Name, h.TimeZone, h.CreatedAt },
                me = new { id = actor.MemberId, actor.Pseudonym, actor.Role },
            });
        }).RequireAuthorization(Policies.Viewer);

        // Full deletion, including queued jobs, events and stored requests (cascade from households).
        api.MapDelete("/household", async (HttpContext http, SockDb db, string? confirm) =>
        {
            var actor = Actor.From(http.User);
            var h = await db.Households.SingleAsync(x => x.Id == actor.HouseholdId);
            if (confirm != h.Name)
                return ApiError.BadRequest("Pass ?confirm=<household name> to delete the household and everything it recorded.").ToResult();
            await db.Households.Where(x => x.Id == h.Id).ExecuteDeleteAsync();
            return Results.NoContent();
        }).RequireAuthorization(Policies.Owner);

        api.MapGet("/members", async (SockDb db) =>
            Results.Ok((await db.Members.OrderBy(m => m.CreatedAt).ToListAsync()).Select(MemberView)))
            .RequireAuthorization(Policies.Owner);

        // Not routed through the idempotency store: the response carries a one-time token
        // that must not be kept in plaintext. A duplicate member can simply be revoked.
        api.MapPost("/members", async (HttpContext http, CreateMember req, SockDb db, TimeProvider time) =>
        {
            var actor = Actor.From(http.User);
            var pseudonym = (req.Pseudonym ?? "").Trim();
            if (pseudonym.Length is 0 or > 60) return ApiError.BadRequest("pseudonym is required (at most 60 characters).").ToResult();
            if (req.Role is null || !Roles.All.Contains(req.Role)) return ApiError.BadRequest("role must be owner, investigator or viewer.").ToResult();
            var token = Tokens.New();
            var m = new Member
            {
                Id = Guid.NewGuid(), HouseholdId = actor.HouseholdId, Pseudonym = pseudonym, Role = req.Role,
                TokenHash = Tokens.Hash(token), CreatedAt = time.GetUtcNow(),
            };
            db.Members.Add(m);
            await db.SaveChangesAsync();
            return Results.Created($"/api/v1/members/{m.Id}", new { member = MemberView(m), token });
        }).RequireAuthorization(Policies.Owner);

        api.MapDelete("/members/{id:guid}", async (HttpContext http, Guid id, SockDb db, TimeProvider time) =>
        {
            var m = await db.Members.FirstOrDefaultAsync(x => x.Id == id);
            if (m is null) return ApiError.NotFound().ToResult();
            if (m.RevokedAt is not null) return Results.NoContent();
            if (m.Role == Roles.Owner && await db.Members.CountAsync(x => x.Role == Roles.Owner && x.RevokedAt == null) == 1)
                return ApiError.Unprocessable("A household keeps at least one owner.", "another owner").ToResult();
            m.RevokedAt = time.GetUtcNow();
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization(Policies.Owner);

        api.MapPost("/evidence", (HttpContext http, Commands commands, SockDb db) => commands.Run<CreateEvidence>(http, async ctx =>
        {
            var source = ctx.Body.SourceType ?? "note";
            if (source == "photo")
                throw ApiError.Unprocessable("Photo capture is disabled in this build. Record a manual count or a note.", "photo pipeline");
            if (source is not ("note" or "manual_count")) throw ApiError.BadRequest("sourceType must be note or manual_count.");
            var note = (ctx.Body.Note ?? "").Trim();
            if (note.Length is 0 or > 2000) throw ApiError.BadRequest("note is required (at most 2000 characters).");
            var e = await NewEvidence(db, ctx.Actor, source, note, ctx.Body.CapturedAt ?? ctx.Now, ctx.Now);
            await db.SaveChangesAsync();
            return new CommandResult(201, EvidenceView(e), Location: $"/api/v1/evidence/{e.Code}");
        })).RequireAuthorization(Policies.Investigator);

        api.MapGet("/evidence/{code}", async (string code, SockDb db) =>
        {
            var e = await db.Evidence.FirstOrDefaultAsync(x => x.Code == code.ToUpperInvariant());
            return e is null ? ApiError.NotFound().ToResult() : Results.Ok(EvidenceView(e));
        }).RequireAuthorization(Policies.Viewer);
    }

    public static object EvidenceView(Evidence e) => new
    {
        e.Id, e.Code, e.SourceType,
        note = e.DeletedAt is null ? e.Note : "[redacted]",
        e.CapturedAt, e.RecordedAt,
    };

    public static async Task<Evidence> NewEvidence(SockDb db, Actor actor, string source, string? note, DateTimeOffset capturedAt, DateTimeOffset now)
    {
        if (capturedAt > now.AddMinutes(5)) throw ApiError.BadRequest("Evidence cannot be captured in the future.");
        var e = new Evidence
        {
            Id = Guid.NewGuid(), HouseholdId = actor.HouseholdId,
            Code = $"E{await Db.NextNumber(db, actor.HouseholdId, "evidence")}",
            SourceType = source, Note = note, CapturedAt = capturedAt, RecordedAt = now, RecordedBy = actor.MemberId,
        };
        db.Evidence.Add(e);
        return e;
    }
}

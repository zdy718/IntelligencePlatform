using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sock.Domain;
using Sock.Infrastructure.Data;

namespace Sock.Api.Http;

/// <summary>An error with an HTTP status, rendered as RFC 9457 problem details.</summary>
public sealed class ApiError(int status, string title, string? detail = null, IDictionary<string, object?>? extensions = null) : Exception(detail ?? title)
{
    public int Status { get; } = status;
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public IDictionary<string, object?>? Extensions { get; } = extensions;

    public static ApiError BadRequest(string detail) => new(400, "Invalid request", detail);
    public static ApiError NotFound() => new(404, "Not found", "No such record in this household.");
    public static ApiError Conflict(string detail) => new(409, "Conflict", detail);
    public static ApiError Unprocessable(string detail, string? prerequisite = null) =>
        new(422, "Invalid transition", detail, prerequisite is null ? null : new Dictionary<string, object?> { ["missingPrerequisite"] = prerequisite });
    public static ApiError Stale(int latest) => new(412, "Stale version",
        $"This record has moved on to version {latest}. Fetch it again before changing it.",
        new Dictionary<string, object?> { ["latestVersion"] = latest });

    public IResult ToResult() => Results.Problem(statusCode: Status, title: Title, detail: Detail, extensions: Extensions);
}

public sealed record CommandContext<T>(T Body, int? ExpectedVersion, Actor Actor, DateTimeOffset Now);

public sealed record CommandResult(int Status, object Body, int? Version = null, string? Location = null);

/// <summary>
/// Runs a mutating request: idempotency key first, then the expected version, then the
/// command itself, all in one transaction with the stored response.
/// </summary>
public sealed class Commands(SockDb db, TimeProvider time)
{
    public const string ReplayHeader = "Idempotent-Replayed";

    public async Task<IResult> Run<T>(HttpContext http, Func<CommandContext<T>, Task<CommandResult>> handler,
        Func<Task<int?>>? latestVersion = null, bool requireVersion = false)
    {
        var actor = Actor.From(http.User);
        var key = http.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 200)
            return ApiError.BadRequest("Mutating requests need an Idempotency-Key header of at most 200 characters.").ToResult();

        using var reader = new StreamReader(http.Request.Body, Encoding.UTF8);
        var raw = await reader.ReadToEndAsync(http.RequestAborted);
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{http.Request.Method} {http.Request.Path}\n{raw}")));

        // 1. An idempotent retry wins over every other check, including a stale version.
        var prior = await db.Requests.AsNoTracking().FirstOrDefaultAsync(r => r.ActorId == actor.MemberId && r.RequestKey == key, http.RequestAborted);
        if (prior is not null) return Replay(http, prior, digest);

        int? expected = null;
        var ifMatch = http.Request.Headers.IfMatch.ToString();
        if (!string.IsNullOrWhiteSpace(ifMatch))
        {
            if (!int.TryParse(ifMatch.Replace("W/", "").Trim().Trim('"'), out var v))
                return ApiError.BadRequest("If-Match must carry a version number, for example \"7\".").ToResult();
            expected = v;
        }
        else if (requireVersion)
            return new ApiError(428, "Precondition required", "Changing an existing record needs an If-Match header with the version you last read.").ToResult();

        T body;
        try { body = JsonSerializer.Deserialize<T>(string.IsNullOrWhiteSpace(raw) ? "{}" : raw, Json.Options)!; }
        catch (JsonException ex) { return ApiError.BadRequest($"Body is not valid JSON for this request: {ex.Message}").ToResult(); }

        await using var tx = await db.Database.BeginTransactionAsync(http.RequestAborted);
        try
        {
            var result = await handler(new CommandContext<T>(body, expected, actor, time.GetUtcNow()));
            var json = Json.Write(result.Body);
            db.Requests.Add(new IdempotentRequest
            {
                HouseholdId = actor.HouseholdId, ActorId = actor.MemberId, RequestKey = key, BodyDigest = digest,
                StatusCode = result.Status, Response = json, CreatedAt = time.GetUtcNow(),
            });
            await db.SaveChangesAsync(http.RequestAborted);
            await tx.CommitAsync(http.RequestAborted);
            if (result.Version is { } ver) http.Response.Headers.ETag = $"\"{ver}\"";
            if (result.Location is { } loc) http.Response.Headers.Location = loc;
            return Results.Content(json, "application/json", Encoding.UTF8, result.Status);
        }
        catch (ApiError e)
        {
            await tx.RollbackAsync();
            return e.ToResult();
        }
        catch (TransitionException e)
        {
            await tx.RollbackAsync();
            return ApiError.Unprocessable(e.Message).ToResult();
        }
        catch (DbUpdateException e) when (Db.IsUniqueViolation(e, "PK_requests") || Db.IsUniqueViolation(e, "pk_requests"))
        {
            // The same key raced us and committed first: return its response.
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
            var winner = await db.Requests.AsNoTracking().FirstAsync(r => r.ActorId == actor.MemberId && r.RequestKey == key);
            return Replay(http, winner, digest);
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException || (e is DbUpdateException u && Db.IsUniqueViolation(u, "ix_events_stream_id_version")))
        {
            await tx.RollbackAsync();
            db.ChangeTracker.Clear();
            var latest = latestVersion is null ? null : await latestVersion();
            return latest is { } l ? ApiError.Stale(l).ToResult()
                : new ApiError(412, "Stale version", "Someone else changed this record first. Fetch it again.").ToResult();
        }
    }

    static IResult Replay(HttpContext http, IdempotentRequest prior, string digest)
    {
        if (prior.BodyDigest != digest)
            return ApiError.Conflict("This Idempotency-Key was already used with a different request body.").ToResult();
        http.Response.Headers[ReplayHeader] = "true";
        return Results.Content(prior.Response, "application/json", Encoding.UTF8, prior.StatusCode);
    }
}

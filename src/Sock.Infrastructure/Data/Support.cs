using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;

namespace Sock.Infrastructure.Data;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)!;
}

public static class EventLog
{
    public static EventRecord Append(SockDb db, Guid household, Guid stream, int version, string kind, object payload,
        Guid? actor, DateTimeOffset occurredAt, DateTimeOffset recordedAt)
    {
        var ev = new EventRecord
        {
            Id = Guid.NewGuid(), HouseholdId = household, StreamId = stream, Version = version, Kind = kind,
            OccurredAt = occurredAt, RecordedAt = recordedAt, ActorId = actor, Payload = Json.Write(payload),
        };
        db.Events.Add(ev);
        return ev;
    }
}

public static class OutboxKinds
{
    public const string Estimates = "estimates", Report = "report";
}

public sealed record EstimatesJob(Guid CaseId, int CaseVersion);
public sealed record ReportJob(Guid CaseId, int BasisVersion);

public static class OutboxWriter
{
    public static void Enqueue(SockDb db, Guid household, string jobKey, string kind, object payload, DateTimeOffset now) =>
        db.Outbox.Add(new OutboxJob
        {
            Id = Guid.NewGuid(), HouseholdId = household, JobKey = jobKey, Kind = kind,
            Payload = Json.Write(payload), AvailableAt = now,
        });

    public static void Estimates(SockDb db, CaseRecord c, DateTimeOffset now) =>
        Enqueue(db, c.HouseholdId, $"estimates:{c.Id}:{c.Version}", OutboxKinds.Estimates, new EstimatesJob(c.Id, c.Version), now);

    public static void Report(SockDb db, CaseRecord c, DateTimeOffset now) =>
        Enqueue(db, c.HouseholdId, $"report:{c.Id}:{c.Version}", OutboxKinds.Report, new ReportJob(c.Id, c.Version), now);
}

public static class Db
{
    /// <summary>Takes the next per-household number. The row lock serializes concurrent writers until commit.</summary>
    public static async Task<int> NextNumber(SockDb db, Guid household, string sequence, CancellationToken ct = default)
    {
        var column = sequence switch { "case" => "next_case_number", "evidence" => "next_evidence_number", _ => throw new ArgumentException(sequence) };
        // Not composable (UPDATE … RETURNING), so materialize without LINQ operators.
        var rows = await db.Database.SqlQueryRaw<int>(
            $"UPDATE households SET {column} = {column} + 1 WHERE id = {{0}} RETURNING {column} - 1 AS \"Value\"", household)
            .ToListAsync(ct);
        return rows.Single();
    }

    public static bool IsUniqueViolation(DbUpdateException ex, string? constraint = null) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && (constraint is null || pg.ConstraintName == constraint);

    public static bool IsExclusionViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation };

    public static string CaseNumber(int n) => $"C{n:0000}";
}

/// <summary>Used by `dotnet ef migrations add`. Set SOCK_DB to point at a different server.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<SockDb>
{
    public SockDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<SockDb>()
        .UseNpgsql(Environment.GetEnvironmentVariable("SOCK_DB") ?? "Host=localhost;Port=5432;Database=sock;Username=sock;Password=sock")
        .UseSnakeCaseNamingConvention().Options);
}

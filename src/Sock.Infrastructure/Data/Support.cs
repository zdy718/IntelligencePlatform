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

/// <summary>Edges are bitemporal: ending one supersedes the open row and adds a closed copy.</summary>
public static class EdgeHistory
{
    /// <summary>Edges that are open now and not superseded.</summary>
    public static IQueryable<Edge> Current(this IQueryable<Edge> q) => q.Where(e => e.ValidTo == null && e.SupersededAt == null);

    /// <summary>The edge held at the cutoff and true at its At (occurrence) time.</summary>
    public static bool HeldAt(this Edge e, Sock.Domain.Cutoff c) =>
        new Sock.Domain.Bitemporal(e.ValidFrom, e.RecordedAt, e.SupersededAt).Known(c)
        && e.ValidFrom <= c.At && (e.ValidTo is null || e.ValidTo > c.At);

    public static Edge New(Guid household, SockObject from, string predicate, SockObject to, DateTimeOffset validFrom, DateTimeOffset now, Guid? sourceEvent, double? weight = null) => new()
    {
        Id = Guid.NewGuid(), HouseholdId = household, FromId = from.Id, FromType = from.Type, Predicate = predicate,
        ToId = to.Id, ToType = to.Type, ValidFrom = validFrom, RecordedAt = now, SourceEventId = sourceEvent, Weight = weight,
    };

    /// <summary>
    /// Ends an open edge at <paramref name="validTo"/>. The supersede is written immediately so
    /// the closed copy never overlaps it under the one-location and one-pair constraints.
    /// </summary>
    public static async Task<Edge> End(SockDb db, Edge e, DateTimeOffset validTo, DateTimeOffset now, Guid? sourceEvent, CancellationToken ct = default)
    {
        await db.Edges.Where(x => x.Id == e.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.SupersededAt, now), ct);
        var entry = db.Entry(e);
        e.SupersededAt = now;
        if (entry.State != EntityState.Detached) entry.Property(x => x.SupersededAt).IsModified = false;
        var copy = new Edge
        {
            Id = Guid.NewGuid(), HouseholdId = e.HouseholdId, FromId = e.FromId, FromType = e.FromType, Predicate = e.Predicate,
            ToId = e.ToId, ToType = e.ToType, ValidFrom = e.ValidFrom, ValidTo = validTo, RecordedAt = now,
            SourceEventId = sourceEvent ?? e.SourceEventId, Weight = e.Weight,
        };
        db.Edges.Add(copy);
        return copy;
    }
}

public static class CaseHistory
{
    /// <summary>Stores the case as it stands after the event: replay and revision history read these.</summary>
    public static void Snapshot(SockDb db, CaseRecord c, EventRecord ev) => db.CaseVersions.Add(new CaseVersion
    {
        HouseholdId = c.HouseholdId, CaseId = c.Id, Version = c.Version, Kind = ev.Kind, Status = c.Status,
        Disposition = c.Disposition, SubjectId = c.SubjectId, SubjectKind = c.SubjectKind, MissingQuantity = c.MissingQuantity,
        Candidate = c.Candidate, EventId = ev.Id, OccurredAt = ev.OccurredAt, RecordedAt = ev.RecordedAt,
    });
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

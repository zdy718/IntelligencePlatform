using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sock.Infrastructure.Cases;
using Sock.Infrastructure.Data;

namespace Sock.Infrastructure.Outbox;

/// <summary>
/// Claims outbox jobs with FOR UPDATE SKIP LOCKED and applies each job's effect and its
/// completion in one transaction. A job whose case version has moved on is discarded.
/// </summary>
public sealed class OutboxProcessor(IDbContextFactory<SockDb> factory, TimeProvider time, ILogger<OutboxProcessor> log)
{
    public const int MaxAttempts = 5;

    public async Task<int> RunOnce(CancellationToken ct = default)
    {
        var processed = 0;
        while (!ct.IsCancellationRequested && await ProcessNext(ct)) processed++;
        return processed;
    }

    async Task<bool> ProcessNext(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = time.GetUtcNow();
        var lease = now.AddSeconds(60);
        var job = (await db.Outbox.FromSql($"""
            UPDATE outbox SET attempts = attempts + 1, locked_until = {lease}
            WHERE id = (
                SELECT id FROM outbox
                WHERE completed_at IS NULL AND available_at <= {now} AND attempts < {MaxAttempts}
                  AND (locked_until IS NULL OR locked_until < {now})
                ORDER BY available_at, id
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING *
            """).IgnoreQueryFilters().AsNoTracking().ToListAsync(ct)).FirstOrDefault();
        if (job is null) return false;

        db.CurrentHousehold = job.HouseholdId;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var outcome = await Handle(db, job, now, ct);
            await db.Outbox.Where(j => j.Id == job.Id).ExecuteUpdateAsync(u => u
                .SetProperty(j => j.CompletedAt, now).SetProperty(j => j.LastError, outcome), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Outbox job {JobKey} failed on attempt {Attempt}", job.JobKey, job.Attempts);
            await using var retry = await factory.CreateDbContextAsync(ct);
            await retry.Outbox.IgnoreQueryFilters().Where(j => j.Id == job.Id).ExecuteUpdateAsync(u => u
                .SetProperty(j => j.LastError, ex.GetType().Name)
                .SetProperty(j => j.LockedUntil, (DateTimeOffset?)null)
                .SetProperty(j => j.AvailableAt, now.AddSeconds(Math.Pow(2, job.Attempts))), ct);
        }
        return true;
    }

    /// <summary>Returns a note stored with the completed job (null when the effect was applied).</summary>
    static async Task<string?> Handle(SockDb db, OutboxJob job, DateTimeOffset now, CancellationToken ct)
    {
        switch (job.Kind)
        {
            case OutboxKinds.Report:
            {
                var p = Json.Read<ReportJob>(job.Payload);
                return await new ReportWriter(db).Issue(p.CaseId, p.BasisVersion, now, ct) ? null : "superseded or already issued";
            }
            case OutboxKinds.Estimates:
            {
                var p = Json.Read<EstimatesJob>(job.Payload);
                var c = await db.Cases.SingleAsync(x => x.Id == p.CaseId, ct);
                if (c.Version != p.CaseVersion) return "superseded";
                if (await db.Estimates.AnyAsync(e => e.CaseId == c.Id && e.CaseVersion == c.Version, ct)) return "already computed";
                var (_, raw) = await new Recommendations(db).For(c, ct);
                foreach (var r in raw)
                    db.Estimates.Add(new Estimate
                    {
                        HouseholdId = c.HouseholdId, CaseId = c.Id, CaseVersion = c.Version, ModelVersion = Sock.Domain.Recommender.ModelVersion,
                        TargetId = r.TargetId is null ? null : Guid.Parse(r.TargetId), TargetKey = r.TargetId ?? "elsewhere",
                        Rank = r.Rank, Weight = r.OrderingScore, Reasons = Json.Write(r.Reasons), ComputedAt = now,
                    });
                return null;
            }
            default:
                return $"unknown job kind {job.Kind}";
        }
    }
}

public sealed class OutboxWorker(OutboxProcessor processor, ILogger<OutboxWorker> log) : BackgroundService
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await processor.RunOnce(stoppingToken); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Outbox worker pass failed"); }
            try { await Task.Delay(Interval, stoppingToken); } catch (OperationCanceledException) { }
        }
    }
}

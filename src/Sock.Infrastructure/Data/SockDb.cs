using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Sock.Infrastructure.Data;

public sealed class SockDb(DbContextOptions<SockDb> options) : DbContext(options)
{
    /// <summary>
    /// The authenticated household. Every query on private rows is filtered by it; with no
    /// household set, private queries return nothing. Background jobs opt out explicitly
    /// with IgnoreQueryFilters and then filter by the job's own household.
    /// </summary>
    public Guid? CurrentHousehold { get; set; }

    public DbSet<Household> Households => Set<Household>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<SockObject> Objects => Set<SockObject>();
    public DbSet<Edge> Edges => Set<Edge>();
    public DbSet<EventRecord> Events => Set<EventRecord>();
    public DbSet<Load> Loads => Set<Load>();
    public DbSet<ManifestSlotRecord> ManifestSlots => Set<ManifestSlotRecord>();
    public DbSet<Evidence> Evidence => Set<Evidence>();
    public DbSet<CheckpointRecord> Checkpoints => Set<CheckpointRecord>();
    public DbSet<ObservationRecord> Observations => Set<ObservationRecord>();
    public DbSet<CaseRecord> Cases => Set<CaseRecord>();
    public DbSet<InspectionRecord> Inspections => Set<InspectionRecord>();
    public DbSet<Estimate> Estimates => Set<Estimate>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<OutboxJob> Outbox => Set<OutboxJob>();
    public DbSet<IdempotentRequest> Requests => Set<IdempotentRequest>();
    public DbSet<CaseVersion> CaseVersions => Set<CaseVersion>();
    public DbSet<Correction> Corrections => Set<Correction>();

    sealed class UtcConverter() : ValueConverter<DateTimeOffset, DateTimeOffset>(v => v.ToUniversalTime(), v => v);

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        // PostgreSQL timestamptz stores instants; Npgsql only writes offset zero.
        b.Properties<DateTimeOffset>().HaveConversion<UtcConverter>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.HasPostgresExtension("btree_gist");

        m.Entity<Household>(e =>
        {
            e.ToTable("households");
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.TimeZone).HasMaxLength(64);
        });

        Owned<Member>(m, "members", e =>
        {
            e.Property(x => x.Pseudonym).HasMaxLength(60);
            e.Property(x => x.Role).HasMaxLength(20);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_members_role", "role IN ('owner','investigator','viewer')"));
        });

        Owned<SockObject>(m, "objects", e =>
        {
            e.Property(x => x.Type).HasMaxLength(20);
            e.Property(x => x.DisplayCode).HasMaxLength(40);
            e.Property(x => x.Attributes).HasColumnType("jsonb");
            e.HasIndex(x => new { x.HouseholdId, x.Type, x.DisplayCode }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_objects_type",
                "type IN ('sock','pair','group','garment','container','appliance','place','load')"));
        });

        Owned<Edge>(m, "edges", e =>
        {
            e.Property(x => x.Predicate).HasMaxLength(30);
            RefObject(e, x => new { x.HouseholdId, x.FromId });
            RefObject(e, x => new { x.HouseholdId, x.ToId });
            RefEvent(e, x => new { x.HouseholdId, x.SourceEventId });
            e.HasIndex(x => new { x.HouseholdId, x.FromId, x.Predicate });
            e.HasIndex(x => new { x.HouseholdId, x.ToId, x.Predicate });
            e.HasIndex(x => new { x.HouseholdId, x.RecordedAt });
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_edges_interval", "valid_to IS NULL OR valid_to > valid_from");
                t.HasCheckConstraint("ck_edges_weight", "(predicate = 'CONNECTS') = (weight IS NOT NULL) AND (weight IS NULL OR weight >= 0)");
                t.HasCheckConstraint("ck_edges_typed", """
                    (predicate = 'MEMBER_OF' AND from_type = 'sock' AND to_type IN ('pair','group'))
                    OR (predicate = 'MANIFESTED_IN' AND to_type = 'load' AND from_type IN ('sock','group','garment','container'))
                    OR (predicate = 'LOCATED_IN' AND from_type IN ('container','appliance','place','garment') AND to_type IN ('place','container','appliance','garment'))
                    OR (predicate = 'RECOVERED_FROM' AND from_type IN ('sock','group') AND to_type <> 'load')
                    OR (predicate = 'CONNECTS' AND from_type IN ('place','appliance') AND to_type IN ('place','appliance'))
                    """);
                t.HasCheckConstraint("ck_edges_not_self", "from_id <> to_id");
            });
        });

        Owned<EventRecord>(m, "events", e =>
        {
            e.Property(x => x.Kind).HasMaxLength(40);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.StreamId, x.Version }).IsUnique();
            e.HasIndex(x => new { x.HouseholdId, x.RecordedAt });
            e.ToTable(t => t.HasCheckConstraint("ck_events_version", "version > 0"));
        });

        Owned<Load>(m, "loads", e =>
        {
            e.Property(x => x.Stage).HasMaxLength(20);
            e.Property(x => x.Version).IsConcurrencyToken();
            RefObject(e, x => new { x.HouseholdId, x.Id });
        });

        Owned<ManifestSlotRecord>(m, "manifest_slots", e =>
        {
            e.HasOne<Load>().WithMany().HasForeignKey(x => new { x.HouseholdId, x.LoadId })
                .HasPrincipalKey(x => new { x.HouseholdId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            RefObject(e, x => new { x.HouseholdId, x.SubjectId });
            RefObject(e, x => new { x.HouseholdId, x.GroupId });
            e.HasIndex(x => new { x.LoadId, x.Slot }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_slots_subject", "subject_id IS NOT NULL OR group_id IS NOT NULL"));
        });

        Owned<Evidence>(m, "evidence", e =>
        {
            e.Property(x => x.Code).HasMaxLength(20);
            e.HasIndex(x => new { x.HouseholdId, x.Code }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_evidence_source", "source_type IN ('manual_count','note','photo','correction')"));
        });

        Owned<CheckpointRecord>(m, "checkpoints", e =>
        {
            e.Property(x => x.Result).HasColumnType("jsonb");
            e.HasOne<Load>().WithMany().HasForeignKey(x => new { x.HouseholdId, x.LoadId })
                .HasPrincipalKey(x => new { x.HouseholdId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            RefObject(e, x => new { x.HouseholdId, x.LocationId });
            RefEvent(e, x => new { x.HouseholdId, x.EventId });
            RefEvidence(e, x => new { x.HouseholdId, x.EvidenceId });
            e.HasIndex(x => new { x.LoadId, x.Sequence }).IsUnique()
                .HasFilter("superseded_at IS NULL").HasDatabaseName("ux_checkpoints_current_sequence");
            e.HasIndex(x => new { x.LoadId, x.Sequence, x.Revision }).IsUnique();
            e.HasIndex(x => x.EventId).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_checkpoints_scope", "length(btrim(scope)) > 0");
                t.HasCheckConstraint("ck_checkpoints_revision", "revision > 0");
                t.HasCheckConstraint("ck_checkpoints_superseded", "(superseded_at IS NULL) = (superseded_by IS NULL)");
            });
        });

        Owned<ObservationRecord>(m, "observations", e =>
        {
            e.HasOne<CheckpointRecord>().WithMany().HasForeignKey(x => new { x.HouseholdId, x.CheckpointId })
                .HasPrincipalKey(x => new { x.HouseholdId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            RefObject(e, x => new { x.HouseholdId, x.SubjectId });
            RefObject(e, x => new { x.HouseholdId, x.GroupId });
            RefEvidence(e, x => new { x.HouseholdId, x.EvidenceId });
            e.HasIndex(x => new { x.HouseholdId, x.SubjectId });
            e.HasIndex(x => new { x.HouseholdId, x.Status });
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_observations_quantity", "quantity > 0");
                t.HasCheckConstraint("ck_observations_individual", "subject_id IS NULL OR quantity = 1");
                t.HasCheckConstraint("ck_observations_unassigned", "unassigned_quantity BETWEEN 0 AND quantity");
            });
        });

        Owned<CaseRecord>(m, "cases", e =>
        {
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Property(x => x.Candidate).HasColumnType("jsonb");
            e.HasOne<Load>().WithMany().HasForeignKey(x => new { x.HouseholdId, x.LoadId })
                .HasPrincipalKey(x => new { x.HouseholdId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            RefObject(e, x => new { x.HouseholdId, x.SubjectId });
            e.HasOne<CheckpointRecord>().WithMany().HasForeignKey(x => new { x.HouseholdId, x.OpenedCheckpointId })
                .HasPrincipalKey(x => new { x.HouseholdId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.HouseholdId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.HouseholdId, x.LoadId, x.SubjectId }).IsUnique()
                .HasFilter("status <> 'closed'").HasDatabaseName("ux_cases_one_active_per_load_subject");
            e.HasIndex(x => new { x.HouseholdId, x.Status });
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_cases_quantity", "missing_quantity > 0");
                t.HasCheckConstraint("ck_cases_status", "status IN ('open','investigating','candidate_found','closed')");
                t.HasCheckConstraint("ck_cases_disposition", "(status = 'closed') = (disposition IS NOT NULL)");
            });
        });

        Owned<InspectionRecord>(m, "inspections", e =>
        {
            RefCase(e, x => new { x.HouseholdId, x.CaseId });
            RefObject(e, x => new { x.HouseholdId, x.TargetId });
            RefEvent(e, x => new { x.HouseholdId, x.EventId });
            e.HasIndex(x => new { x.CaseId, x.TargetId, x.Method, x.Coverage, x.Scene }).IsUnique()
                .HasFilter("outcome = 'not_found' AND superseded_at IS NULL").HasDatabaseName("ux_inspections_no_repeated_glance");
            e.HasIndex(x => x.EventId).IsUnique();
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_inspections_outcome", "outcome IN ('not_found','candidate_found')");
                t.HasCheckConstraint("ck_inspections_superseded", "(superseded_at IS NULL) = (superseded_by IS NULL)");
            });
        });

        m.Entity<Estimate>(e =>
        {
            e.ToTable("estimates", t => t.HasCheckConstraint("ck_estimates_weight", "weight >= 0"));
            e.HasKey(x => new { x.CaseId, x.CaseVersion, x.ModelVersion, x.TargetKey });
            e.Property(x => x.Reasons).HasColumnType("jsonb");
            e.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Cascade);
            RefCase(e, x => new { x.HouseholdId, x.CaseId });
            e.HasQueryFilter(x => x.HouseholdId == CurrentHousehold);
        });

        Owned<Report>(m, "reports", e =>
        {
            e.Property(x => x.Body).HasColumnType("jsonb");
            RefCase(e, x => new { x.HouseholdId, x.CaseId });
            e.HasIndex(x => new { x.CaseId, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.CaseId, x.BasisVersion }).IsUnique();
        });

        m.Entity<CaseVersion>(e =>
        {
            e.ToTable("case_versions");
            e.HasKey(x => new { x.CaseId, x.Version });
            e.Property(x => x.Candidate).HasColumnType("jsonb");
            e.Property(x => x.Kind).HasMaxLength(40);
            e.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Cascade);
            RefCase(e, x => new { x.HouseholdId, x.CaseId });
            RefObject(e, x => new { x.HouseholdId, x.SubjectId });
            RefEvent(e, x => new { x.HouseholdId, x.EventId });
            e.HasQueryFilter(x => x.HouseholdId == CurrentHousehold);
        });

        Owned<Correction>(m, "corrections", e =>
        {
            e.Property(x => x.TargetKind).HasMaxLength(20);
            e.Property(x => x.Action).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Changes).HasColumnType("jsonb");
            RefEvent(e, x => new { x.HouseholdId, x.TargetEventId });
            RefEvent(e, x => new { x.HouseholdId, x.CorrectionEventId });
            RefEvidence(e, x => new { x.HouseholdId, x.EvidenceId });
            e.HasIndex(x => x.TargetEventId).IsUnique(); // a record is corrected once; correct the replacement next
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_corrections_action", "action IN ('retract','amend')");
                t.HasCheckConstraint("ck_corrections_reason", "length(btrim(reason)) > 0");
            });
        });

        Owned<OutboxJob>(m, "outbox", e =>
        {
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => x.JobKey).IsUnique();
            e.HasIndex(x => x.AvailableAt).HasFilter("completed_at IS NULL");
        });

        m.Entity<IdempotentRequest>(e =>
        {
            e.ToTable("requests");
            e.HasKey(x => new { x.ActorId, x.RequestKey });
            e.Property(x => x.RequestKey).HasMaxLength(200);
            e.Property(x => x.Response).HasColumnType("jsonb");
            e.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Member>().WithMany().HasForeignKey(x => new { x.HouseholdId, x.ActorId })
                .HasPrincipalKey(x => new { x.HouseholdId, x.Id }).OnDelete(DeleteBehavior.NoAction);
            e.HasQueryFilter(x => x.HouseholdId == CurrentHousehold);
        });
    }

    void Owned<T>(ModelBuilder m, string table, Action<EntityTypeBuilder<T>> configure) where T : class, IHouseholdOwned
    {
        m.Entity<T>(e =>
        {
            e.ToTable(table);
            e.HasKey("Id");
            e.HasAlternateKey("HouseholdId", "Id");
            e.HasOne<Household>().WithMany().HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => x.HouseholdId == CurrentHousehold);
            configure(e);
        });
    }

    static void RefObject<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, object?>> fk) where T : class =>
        e.HasOne<SockObject>().WithMany().HasForeignKey(fk).HasPrincipalKey(o => new { o.HouseholdId, o.Id }).OnDelete(DeleteBehavior.NoAction);

    static void RefEvent<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, object?>> fk) where T : class =>
        e.HasOne<EventRecord>().WithMany().HasForeignKey(fk).HasPrincipalKey(o => new { o.HouseholdId, o.Id }).OnDelete(DeleteBehavior.NoAction);

    static void RefEvidence<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, object?>> fk) where T : class =>
        e.HasOne<Evidence>().WithMany().HasForeignKey(fk).HasPrincipalKey(o => new { o.HouseholdId, o.Id }).OnDelete(DeleteBehavior.NoAction);

    static void RefCase<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, object?>> fk) where T : class =>
        e.HasOne<CaseRecord>().WithMany().HasForeignKey(fk).HasPrincipalKey(o => new { o.HouseholdId, o.Id }).OnDelete(DeleteBehavior.NoAction);
}

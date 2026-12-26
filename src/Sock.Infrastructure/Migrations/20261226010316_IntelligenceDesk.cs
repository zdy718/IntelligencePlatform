using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sock.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class IntelligenceDesk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_inspections_no_repeated_glance",
                table: "inspections");

            migrationBuilder.DropCheckConstraint(
                name: "ck_evidence_source",
                table: "evidence");

            migrationBuilder.DropCheckConstraint(
                name: "ck_edges_typed",
                table: "edges");

            migrationBuilder.DropIndex(
                name: "ix_checkpoints_load_id_sequence",
                table: "checkpoints");

            migrationBuilder.AddColumn<string>(
                name: "note",
                table: "reports",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "reports",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "recorded_at",
                table: "inspections",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "inspections",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "inspections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "superseded_by",
                table: "inspections",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "supersedes_id",
                table: "inspections",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "recorded_at",
                table: "edges",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "edges",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "weight",
                table: "edges",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "recorded_at",
                table: "checkpoints",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<int>(
                name: "revision",
                table: "checkpoints",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "checkpoints",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "superseded_by",
                table: "checkpoints",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "supersedes_id",
                table: "checkpoints",
                type: "uuid",
                nullable: true);

            // Record time for rows written before milestone 5: take it from the event that created them.
            migrationBuilder.Sql("""
                UPDATE checkpoints c SET recorded_at = e.recorded_at FROM events e WHERE e.id = c.event_id;
                UPDATE inspections i SET recorded_at = e.recorded_at FROM events e WHERE e.id = i.event_id;
                UPDATE edges x SET recorded_at = COALESCE(
                    (SELECT e.recorded_at FROM events e WHERE e.id = x.source_event_id), x.valid_from);
                """);

            migrationBuilder.CreateTable(
                name: "case_versions",
                columns: table => new
                {
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    disposition = table.Column<string>(type: "text", nullable: true),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_kind = table.Column<string>(type: "text", nullable: false),
                    missing_quantity = table.Column<int>(type: "integer", nullable: false),
                    candidate = table.Column<string>(type: "jsonb", nullable: true),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_case_versions", x => new { x.case_id, x.version });
                    table.ForeignKey(
                        name: "fk_case_versions_cases_household_id_case_id",
                        columns: x => new { x.household_id, x.case_id },
                        principalTable: "cases",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_case_versions_events_household_id_event_id",
                        columns: x => new { x.household_id, x.event_id },
                        principalTable: "events",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_case_versions_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_case_versions_objects_household_id_subject_id",
                        columns: x => new { x.household_id, x.subject_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "corrections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    correction_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    changes = table.Column<string>(type: "jsonb", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_corrections", x => x.id);
                    table.UniqueConstraint("ak_corrections_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_corrections_action", "action IN ('retract','amend')");
                    table.CheckConstraint("ck_corrections_reason", "length(btrim(reason)) > 0");
                    table.ForeignKey(
                        name: "fk_corrections_events_household_id_correction_event_id",
                        columns: x => new { x.household_id, x.correction_event_id },
                        principalTable: "events",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_corrections_events_household_id_target_event_id",
                        columns: x => new { x.household_id, x.target_event_id },
                        principalTable: "events",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_corrections_evidence_household_id_evidence_id",
                        columns: x => new { x.household_id, x.evidence_id },
                        principalTable: "evidence",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_corrections_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_inspections_event_id",
                table: "inspections",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_inspections_no_repeated_glance",
                table: "inspections",
                columns: new[] { "case_id", "target_id", "method", "coverage", "scene" },
                unique: true,
                filter: "outcome = 'not_found' AND superseded_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_inspections_superseded",
                table: "inspections",
                sql: "(superseded_at IS NULL) = (superseded_by IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evidence_source",
                table: "evidence",
                sql: "source_type IN ('manual_count','note','photo','correction')");

            migrationBuilder.CreateIndex(
                name: "ix_edges_household_id_recorded_at",
                table: "edges",
                columns: new[] { "household_id", "recorded_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_edges_typed",
                table: "edges",
                sql: "(predicate = 'MEMBER_OF' AND from_type = 'sock' AND to_type IN ('pair','group'))\nOR (predicate = 'MANIFESTED_IN' AND to_type = 'load' AND from_type IN ('sock','group','garment','container'))\nOR (predicate = 'LOCATED_IN' AND from_type IN ('container','appliance','place','garment') AND to_type IN ('place','container','appliance','garment'))\nOR (predicate = 'RECOVERED_FROM' AND from_type IN ('sock','group') AND to_type <> 'load')\nOR (predicate = 'CONNECTS' AND from_type IN ('place','appliance') AND to_type IN ('place','appliance'))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_edges_weight",
                table: "edges",
                sql: "(predicate = 'CONNECTS') = (weight IS NOT NULL) AND (weight IS NULL OR weight >= 0)");

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_event_id",
                table: "checkpoints",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_load_id_sequence_revision",
                table: "checkpoints",
                columns: new[] { "load_id", "sequence", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_checkpoints_current_sequence",
                table: "checkpoints",
                columns: new[] { "load_id", "sequence" },
                unique: true,
                filter: "superseded_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_checkpoints_revision",
                table: "checkpoints",
                sql: "revision > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_checkpoints_superseded",
                table: "checkpoints",
                sql: "(superseded_at IS NULL) = (superseded_by IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_case_versions_household_id_case_id",
                table: "case_versions",
                columns: new[] { "household_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_case_versions_household_id_event_id",
                table: "case_versions",
                columns: new[] { "household_id", "event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_case_versions_household_id_subject_id",
                table: "case_versions",
                columns: new[] { "household_id", "subject_id" });

            migrationBuilder.CreateIndex(
                name: "ix_corrections_household_id_correction_event_id",
                table: "corrections",
                columns: new[] { "household_id", "correction_event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_corrections_household_id_evidence_id",
                table: "corrections",
                columns: new[] { "household_id", "evidence_id" });

            migrationBuilder.CreateIndex(
                name: "ix_corrections_household_id_target_event_id",
                table: "corrections",
                columns: new[] { "household_id", "target_event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_corrections_target_event_id",
                table: "corrections",
                column: "target_event_id",
                unique: true);

            // Only rows not yet superseded take part in the one-pair and one-location rules;
            // superseded rows are history and may overlap the corrected version.
            migrationBuilder.Sql("""
                ALTER TABLE edges DROP CONSTRAINT ex_edges_one_active_pair;
                ALTER TABLE edges ADD CONSTRAINT ex_edges_one_active_pair
                EXCLUDE USING gist (
                    household_id WITH =,
                    from_id WITH =,
                    tstzrange(valid_from, valid_to, '[)') WITH &&)
                WHERE (predicate = 'MEMBER_OF' AND to_type = 'pair' AND superseded_at IS NULL);
                ALTER TABLE edges DROP CONSTRAINT ex_edges_one_location;
                ALTER TABLE edges ADD CONSTRAINT ex_edges_one_location
                EXCLUDE USING gist (
                    household_id WITH =,
                    from_id WITH =,
                    tstzrange(valid_from, valid_to, '[)') WITH &&)
                WHERE (predicate = 'LOCATED_IN' AND superseded_at IS NULL);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE edges DROP CONSTRAINT ex_edges_one_active_pair;
                ALTER TABLE edges DROP CONSTRAINT ex_edges_one_location;
                DELETE FROM edges WHERE superseded_at IS NOT NULL;
                ALTER TABLE edges ADD CONSTRAINT ex_edges_one_active_pair
                EXCLUDE USING gist (household_id WITH =, from_id WITH =, tstzrange(valid_from, valid_to, '[)') WITH &&)
                WHERE (predicate = 'MEMBER_OF' AND to_type = 'pair');
                ALTER TABLE edges ADD CONSTRAINT ex_edges_one_location
                EXCLUDE USING gist (household_id WITH =, from_id WITH =, tstzrange(valid_from, valid_to, '[)') WITH &&)
                WHERE (predicate = 'LOCATED_IN');
                """);

            migrationBuilder.DropTable(
                name: "case_versions");

            migrationBuilder.DropTable(
                name: "corrections");

            migrationBuilder.DropIndex(
                name: "ix_inspections_event_id",
                table: "inspections");

            migrationBuilder.DropIndex(
                name: "ux_inspections_no_repeated_glance",
                table: "inspections");

            migrationBuilder.DropCheckConstraint(
                name: "ck_inspections_superseded",
                table: "inspections");

            migrationBuilder.DropCheckConstraint(
                name: "ck_evidence_source",
                table: "evidence");

            migrationBuilder.DropIndex(
                name: "ix_edges_household_id_recorded_at",
                table: "edges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_edges_typed",
                table: "edges");

            migrationBuilder.DropCheckConstraint(
                name: "ck_edges_weight",
                table: "edges");

            migrationBuilder.DropIndex(
                name: "ix_checkpoints_event_id",
                table: "checkpoints");

            migrationBuilder.DropIndex(
                name: "ix_checkpoints_load_id_sequence_revision",
                table: "checkpoints");

            migrationBuilder.DropIndex(
                name: "ux_checkpoints_current_sequence",
                table: "checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "ck_checkpoints_revision",
                table: "checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "ck_checkpoints_superseded",
                table: "checkpoints");

            migrationBuilder.DropColumn(
                name: "note",
                table: "reports");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "reports");

            migrationBuilder.DropColumn(
                name: "recorded_at",
                table: "inspections");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "inspections");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "inspections");

            migrationBuilder.DropColumn(
                name: "superseded_by",
                table: "inspections");

            migrationBuilder.DropColumn(
                name: "supersedes_id",
                table: "inspections");

            migrationBuilder.DropColumn(
                name: "recorded_at",
                table: "edges");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "edges");

            migrationBuilder.DropColumn(
                name: "weight",
                table: "edges");

            migrationBuilder.DropColumn(
                name: "recorded_at",
                table: "checkpoints");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "checkpoints");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "checkpoints");

            migrationBuilder.DropColumn(
                name: "superseded_by",
                table: "checkpoints");

            migrationBuilder.DropColumn(
                name: "supersedes_id",
                table: "checkpoints");

            migrationBuilder.CreateIndex(
                name: "ux_inspections_no_repeated_glance",
                table: "inspections",
                columns: new[] { "case_id", "target_id", "method", "coverage", "scene" },
                unique: true,
                filter: "outcome = 'not_found'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_evidence_source",
                table: "evidence",
                sql: "source_type IN ('manual_count','note','photo')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_edges_typed",
                table: "edges",
                sql: "(predicate = 'MEMBER_OF' AND from_type = 'sock' AND to_type IN ('pair','group'))\nOR (predicate = 'MANIFESTED_IN' AND to_type = 'load' AND from_type IN ('sock','group','garment','container'))\nOR (predicate = 'LOCATED_IN' AND from_type IN ('container','appliance','place','garment') AND to_type IN ('place','container','appliance','garment'))\nOR (predicate = 'RECOVERED_FROM' AND from_type IN ('sock','group') AND to_type <> 'load')");

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_load_id_sequence",
                table: "checkpoints",
                columns: new[] { "load_id", "sequence" },
                unique: true);
        }
    }
}

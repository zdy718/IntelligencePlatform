using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sock.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.CreateTable(
                name: "households",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    time_zone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    next_case_number = table.Column<int>(type: "integer", nullable: false),
                    next_evidence_number = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_households", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stream_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    schema_version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_events", x => x.id);
                    table.UniqueConstraint("ak_events_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_events_version", "version > 0");
                    table.ForeignKey(
                        name: "fk_events_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "evidence",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    source_type = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    media_key = table.Column<string>(type: "text", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_evidence", x => x.id);
                    table.UniqueConstraint("ak_evidence_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_evidence_source", "source_type IN ('manual_count','note','photo')");
                    table.ForeignKey(
                        name: "fk_evidence_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "members",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pseudonym = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    token_hash = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_members", x => x.id);
                    table.UniqueConstraint("ak_members_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_members_role", "role IN ('owner','investigator','viewer')");
                    table.ForeignKey(
                        name: "fk_members_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "objects",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    display_code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    attributes = table.Column<string>(type: "jsonb", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_objects", x => x.id);
                    table.UniqueConstraint("ak_objects_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_objects_type", "type IN ('sock','pair','group','garment','container','appliance','place','load')");
                    table.ForeignKey(
                        name: "fk_objects_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "outbox",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_key = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox", x => x.id);
                    table.UniqueConstraint("ak_outbox_household_id_id", x => new { x.household_id, x.id });
                    table.ForeignKey(
                        name: "fk_outbox_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "requests",
                columns: table => new
                {
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    body_digest = table.Column<string>(type: "text", nullable: false),
                    status_code = table.Column<int>(type: "integer", nullable: false),
                    response = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_requests", x => new { x.actor_id, x.request_key });
                    table.ForeignKey(
                        name: "fk_requests_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_requests_members_household_id_actor_id",
                        columns: x => new { x.household_id, x.actor_id },
                        principalTable: "members",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "edges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_type = table.Column<string>(type: "text", nullable: false),
                    predicate = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    to_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_type = table.Column<string>(type: "text", nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    source_event_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_edges", x => x.id);
                    table.UniqueConstraint("ak_edges_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_edges_interval", "valid_to IS NULL OR valid_to > valid_from");
                    table.CheckConstraint("ck_edges_not_self", "from_id <> to_id");
                    table.CheckConstraint("ck_edges_typed", "(predicate = 'MEMBER_OF' AND from_type = 'sock' AND to_type IN ('pair','group'))\nOR (predicate = 'MANIFESTED_IN' AND to_type = 'load' AND from_type IN ('sock','group','garment','container'))\nOR (predicate = 'LOCATED_IN' AND from_type IN ('container','appliance','place','garment') AND to_type IN ('place','container','appliance','garment'))\nOR (predicate = 'RECOVERED_FROM' AND from_type IN ('sock','group') AND to_type <> 'load')");
                    table.ForeignKey(
                        name: "fk_edges_events_household_id_source_event_id",
                        columns: x => new { x.household_id, x.source_event_id },
                        principalTable: "events",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_edges_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_edges_objects_household_id_from_id",
                        columns: x => new { x.household_id, x.from_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_edges_objects_household_id_to_id",
                        columns: x => new { x.household_id, x.to_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "loads",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    skipped_stages = table.Column<List<string>>(type: "text[]", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_loads", x => x.id);
                    table.UniqueConstraint("ak_loads_household_id_id", x => new { x.household_id, x.id });
                    table.ForeignKey(
                        name: "fk_loads_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_loads_objects_household_id_id",
                        columns: x => new { x.household_id, x.id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "checkpoints",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    load_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    stage = table.Column<string>(type: "text", nullable: false),
                    scope = table.Column<string>(type: "text", nullable: false),
                    complete = table.Column<bool>(type: "boolean", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    result = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_checkpoints", x => x.id);
                    table.UniqueConstraint("ak_checkpoints_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_checkpoints_scope", "length(btrim(scope)) > 0");
                    table.ForeignKey(
                        name: "fk_checkpoints_events_household_id_event_id",
                        columns: x => new { x.household_id, x.event_id },
                        principalTable: "events",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_checkpoints_evidence_household_id_evidence_id",
                        columns: x => new { x.household_id, x.evidence_id },
                        principalTable: "evidence",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_checkpoints_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_checkpoints_loads_household_id_load_id",
                        columns: x => new { x.household_id, x.load_id },
                        principalTable: "loads",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_checkpoints_objects_household_id_location_id",
                        columns: x => new { x.household_id, x.location_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "manifest_slots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    load_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot = table.Column<string>(type: "text", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_manifest_slots", x => x.id);
                    table.UniqueConstraint("ak_manifest_slots_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_slots_subject", "subject_id IS NOT NULL OR group_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_manifest_slots_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_manifest_slots_loads_household_id_load_id",
                        columns: x => new { x.household_id, x.load_id },
                        principalTable: "loads",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_manifest_slots_objects_household_id_group_id",
                        columns: x => new { x.household_id, x.group_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_manifest_slots_objects_household_id_subject_id",
                        columns: x => new { x.household_id, x.subject_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "cases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    load_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_kind = table.Column<string>(type: "text", nullable: false),
                    missing_quantity = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    disposition = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    opened_checkpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    candidate = table.Column<string>(type: "jsonb", nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cases", x => x.id);
                    table.UniqueConstraint("ak_cases_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_cases_disposition", "(status = 'closed') = (disposition IS NOT NULL)");
                    table.CheckConstraint("ck_cases_quantity", "missing_quantity > 0");
                    table.CheckConstraint("ck_cases_status", "status IN ('open','investigating','candidate_found','closed')");
                    table.ForeignKey(
                        name: "fk_cases_checkpoints_household_id_opened_checkpoint_id",
                        columns: x => new { x.household_id, x.opened_checkpoint_id },
                        principalTable: "checkpoints",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_cases_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_cases_loads_household_id_load_id",
                        columns: x => new { x.household_id, x.load_id },
                        principalTable: "loads",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_cases_objects_household_id_subject_id",
                        columns: x => new { x.household_id, x.subject_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "observations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checkpoint_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject_id = table.Column<Guid>(type: "uuid", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    unassigned_quantity = table.Column<int>(type: "integer", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_observations", x => x.id);
                    table.UniqueConstraint("ak_observations_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_observations_individual", "subject_id IS NULL OR quantity = 1");
                    table.CheckConstraint("ck_observations_quantity", "quantity > 0");
                    table.CheckConstraint("ck_observations_unassigned", "unassigned_quantity BETWEEN 0 AND quantity");
                    table.ForeignKey(
                        name: "fk_observations_checkpoints_household_id_checkpoint_id",
                        columns: x => new { x.household_id, x.checkpoint_id },
                        principalTable: "checkpoints",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_observations_evidence_household_id_evidence_id",
                        columns: x => new { x.household_id, x.evidence_id },
                        principalTable: "evidence",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_observations_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_observations_objects_household_id_group_id",
                        columns: x => new { x.household_id, x.group_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_observations_objects_household_id_subject_id",
                        columns: x => new { x.household_id, x.subject_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "estimates",
                columns: table => new
                {
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_version = table.Column<int>(type: "integer", nullable: false),
                    model_version = table.Column<string>(type: "text", nullable: false),
                    target_key = table.Column<string>(type: "text", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rank = table.Column<int>(type: "integer", nullable: false),
                    weight = table.Column<double>(type: "double precision", nullable: false),
                    reasons = table.Column<string>(type: "jsonb", nullable: false),
                    computed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_estimates", x => new { x.case_id, x.case_version, x.model_version, x.target_key });
                    table.CheckConstraint("ck_estimates_weight", "weight >= 0");
                    table.ForeignKey(
                        name: "fk_estimates_cases_household_id_case_id",
                        columns: x => new { x.household_id, x.case_id },
                        principalTable: "cases",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_estimates_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "inspections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_id = table.Column<Guid>(type: "uuid", nullable: false),
                    method = table.Column<string>(type: "text", nullable: false),
                    coverage = table.Column<string>(type: "text", nullable: false),
                    scene = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<string>(type: "text", nullable: false),
                    event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inspections", x => x.id);
                    table.UniqueConstraint("ak_inspections_household_id_id", x => new { x.household_id, x.id });
                    table.CheckConstraint("ck_inspections_outcome", "outcome IN ('not_found','candidate_found')");
                    table.ForeignKey(
                        name: "fk_inspections_cases_household_id_case_id",
                        columns: x => new { x.household_id, x.case_id },
                        principalTable: "cases",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_inspections_events_household_id_event_id",
                        columns: x => new { x.household_id, x.event_id },
                        principalTable: "events",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_inspections_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_inspections_objects_household_id_target_id",
                        columns: x => new { x.household_id, x.target_id },
                        principalTable: "objects",
                        principalColumns: new[] { "household_id", "id" });
                });

            migrationBuilder.CreateTable(
                name: "reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    household_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    basis_version = table.Column<int>(type: "integer", nullable: false),
                    body = table.Column<string>(type: "jsonb", nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    withdrawn_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reports", x => x.id);
                    table.UniqueConstraint("ak_reports_household_id_id", x => new { x.household_id, x.id });
                    table.ForeignKey(
                        name: "fk_reports_cases_household_id_case_id",
                        columns: x => new { x.household_id, x.case_id },
                        principalTable: "cases",
                        principalColumns: new[] { "household_id", "id" });
                    table.ForeignKey(
                        name: "fk_reports_households_household_id",
                        column: x => x.household_id,
                        principalTable: "households",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cases_household_id_number",
                table: "cases",
                columns: new[] { "household_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cases_household_id_opened_checkpoint_id",
                table: "cases",
                columns: new[] { "household_id", "opened_checkpoint_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_household_id_status",
                table: "cases",
                columns: new[] { "household_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_cases_household_id_subject_id",
                table: "cases",
                columns: new[] { "household_id", "subject_id" });

            migrationBuilder.CreateIndex(
                name: "ux_cases_one_active_per_load_subject",
                table: "cases",
                columns: new[] { "household_id", "load_id", "subject_id" },
                unique: true,
                filter: "status <> 'closed'");

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_household_id_event_id",
                table: "checkpoints",
                columns: new[] { "household_id", "event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_household_id_evidence_id",
                table: "checkpoints",
                columns: new[] { "household_id", "evidence_id" });

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_household_id_load_id",
                table: "checkpoints",
                columns: new[] { "household_id", "load_id" });

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_household_id_location_id",
                table: "checkpoints",
                columns: new[] { "household_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "ix_checkpoints_load_id_sequence",
                table: "checkpoints",
                columns: new[] { "load_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_edges_household_id_from_id_predicate",
                table: "edges",
                columns: new[] { "household_id", "from_id", "predicate" });

            migrationBuilder.CreateIndex(
                name: "ix_edges_household_id_source_event_id",
                table: "edges",
                columns: new[] { "household_id", "source_event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_edges_household_id_to_id_predicate",
                table: "edges",
                columns: new[] { "household_id", "to_id", "predicate" });

            migrationBuilder.CreateIndex(
                name: "ix_estimates_household_id_case_id",
                table: "estimates",
                columns: new[] { "household_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_events_household_id_recorded_at",
                table: "events",
                columns: new[] { "household_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "ix_events_stream_id_version",
                table: "events",
                columns: new[] { "stream_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_evidence_household_id_code",
                table: "evidence",
                columns: new[] { "household_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_inspections_household_id_case_id",
                table: "inspections",
                columns: new[] { "household_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inspections_household_id_event_id",
                table: "inspections",
                columns: new[] { "household_id", "event_id" });

            migrationBuilder.CreateIndex(
                name: "ix_inspections_household_id_target_id",
                table: "inspections",
                columns: new[] { "household_id", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ux_inspections_no_repeated_glance",
                table: "inspections",
                columns: new[] { "case_id", "target_id", "method", "coverage", "scene" },
                unique: true,
                filter: "outcome = 'not_found'");

            migrationBuilder.CreateIndex(
                name: "ix_manifest_slots_household_id_group_id",
                table: "manifest_slots",
                columns: new[] { "household_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_slots_household_id_load_id",
                table: "manifest_slots",
                columns: new[] { "household_id", "load_id" });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_slots_household_id_subject_id",
                table: "manifest_slots",
                columns: new[] { "household_id", "subject_id" });

            migrationBuilder.CreateIndex(
                name: "ix_manifest_slots_load_id_slot",
                table: "manifest_slots",
                columns: new[] { "load_id", "slot" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_members_token_hash",
                table: "members",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_objects_household_id_type_display_code",
                table: "objects",
                columns: new[] { "household_id", "type", "display_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_observations_household_id_checkpoint_id",
                table: "observations",
                columns: new[] { "household_id", "checkpoint_id" });

            migrationBuilder.CreateIndex(
                name: "ix_observations_household_id_evidence_id",
                table: "observations",
                columns: new[] { "household_id", "evidence_id" });

            migrationBuilder.CreateIndex(
                name: "ix_observations_household_id_group_id",
                table: "observations",
                columns: new[] { "household_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_observations_household_id_status",
                table: "observations",
                columns: new[] { "household_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_observations_household_id_subject_id",
                table: "observations",
                columns: new[] { "household_id", "subject_id" });

            migrationBuilder.CreateIndex(
                name: "ix_outbox_available_at",
                table: "outbox",
                column: "available_at",
                filter: "completed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_job_key",
                table: "outbox",
                column: "job_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reports_case_id_basis_version",
                table: "reports",
                columns: new[] { "case_id", "basis_version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reports_case_id_revision",
                table: "reports",
                columns: new[] { "case_id", "revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_reports_household_id_case_id",
                table: "reports",
                columns: new[] { "household_id", "case_id" });

            migrationBuilder.CreateIndex(
                name: "ix_requests_household_id_actor_id",
                table: "requests",
                columns: new[] { "household_id", "actor_id" });

            // At most one active designated pair per sock: no two MEMBER_OF→pair edges for the same
            // sock may overlap in time. Historical (closed) memberships remain queryable.
            migrationBuilder.Sql("""
                ALTER TABLE edges ADD CONSTRAINT ex_edges_one_active_pair
                EXCLUDE USING gist (
                    household_id WITH =,
                    from_id WITH =,
                    tstzrange(valid_from, valid_to, '[)') WITH &&)
                WHERE (predicate = 'MEMBER_OF' AND to_type = 'pair');
                """);

            // One immediate LOCATED_IN parent at a time.
            migrationBuilder.Sql("""
                ALTER TABLE edges ADD CONSTRAINT ex_edges_one_location
                EXCLUDE USING gist (
                    household_id WITH =,
                    from_id WITH =,
                    tstzrange(valid_from, valid_to, '[)') WITH &&)
                WHERE (predicate = 'LOCATED_IN');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "edges");

            migrationBuilder.DropTable(
                name: "estimates");

            migrationBuilder.DropTable(
                name: "inspections");

            migrationBuilder.DropTable(
                name: "manifest_slots");

            migrationBuilder.DropTable(
                name: "observations");

            migrationBuilder.DropTable(
                name: "outbox");

            migrationBuilder.DropTable(
                name: "reports");

            migrationBuilder.DropTable(
                name: "requests");

            migrationBuilder.DropTable(
                name: "cases");

            migrationBuilder.DropTable(
                name: "members");

            migrationBuilder.DropTable(
                name: "checkpoints");

            migrationBuilder.DropTable(
                name: "events");

            migrationBuilder.DropTable(
                name: "evidence");

            migrationBuilder.DropTable(
                name: "loads");

            migrationBuilder.DropTable(
                name: "objects");

            migrationBuilder.DropTable(
                name: "households");
        }
    }
}

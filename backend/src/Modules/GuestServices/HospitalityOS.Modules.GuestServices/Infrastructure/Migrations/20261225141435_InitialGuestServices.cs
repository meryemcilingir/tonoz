using System;
using System.Collections.Generic;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.GuestServices.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class InitialGuestServices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "guestservices");

            migrationBuilder.CreateTable(
                name: "category_routes",
                schema: "guestservices",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    department = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_category_routes", x => new { x.tenant_id, x.property_id, x.category });
                });

            migrationBuilder.CreateTable(
                name: "room_privacy",
                schema: "guestservices",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    do_not_disturb_since = table.Column<DateOnly>(type: "date", nullable: true),
                    welfare_signalled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_room_privacy", x => new { x.tenant_id, x.room_id });
                });

            migrationBuilder.CreateTable(
                name: "service_requests",
                schema: "guestservices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reservation_line_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    channel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    department = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    routed_entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requested_for = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    target_minutes = table.Column<int>(type: "integer", nullable: false),
                    level2_after_minutes = table.Column<int>(type: "integer", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    breached_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    escalation_level = table.Column<int>(type: "integer", nullable: false),
                    reopen_count = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    clock_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_service_requests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sla_policies",
                schema: "guestservices",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    target_minutes = table.Column<int>(type: "integer", nullable: false),
                    level2_after_minutes = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sla_policies", x => new { x.tenant_id, x.property_id, x.category });
                    table.CheckConstraint("ck_sla_policies_minutes", "target_minutes BETWEEN 5 AND 1440 AND level2_after_minutes BETWEEN 5 AND 1440");
                });

            migrationBuilder.CreateTable(
                name: "stay_request_gates",
                schema: "guestservices",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stay_request_gates", x => new { x.tenant_id, x.stay_id });
                });

            migrationBuilder.CreateTable(
                name: "request_escalations",
                schema: "guestservices",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    level = table.Column<int>(type: "integer", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_request_escalations", x => new { x.tenant_id, x.request_id, x.level });
                    table.ForeignKey(
                        name: "fk_request_escalations_requests_request_id",
                        column: x => x.request_id,
                        principalSchema: "guestservices",
                        principalTable: "service_requests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_request_escalations_request_id",
                schema: "guestservices",
                table: "request_escalations",
                column: "request_id");

            migrationBuilder.CreateIndex(
                name: "ix_room_privacy_tenant_id_property_id_state",
                schema: "guestservices",
                table: "room_privacy",
                columns: new[] { "tenant_id", "property_id", "state" });

            migrationBuilder.CreateIndex(
                name: "ix_service_requests_tenant_id_property_id_status_due_at",
                schema: "guestservices",
                table: "service_requests",
                columns: new[] { "tenant_id", "property_id", "status", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_service_requests_tenant_id_reservation_id",
                schema: "guestservices",
                table: "service_requests",
                columns: new[] { "tenant_id", "reservation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_service_requests_tenant_id_stay_id_created_at",
                schema: "guestservices",
                table: "service_requests",
                columns: new[] { "tenant_id", "stay_id", "created_at" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            foreach (var table in new[] { "service_requests", "request_escalations", "sla_policies", "category_routes", "stay_request_gates", "room_privacy" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity(table, "guestservices");
            }

            migrationBuilder.CreateOutbox("guestservices");
            migrationBuilder.CreateInbox("guestservices");

            // The SLA sweep and the welfare checks (property jobs) list (tenant, property) pairs as hos_platform: these two
            // columns only (ADR-0014 note). USAGE on the schema is granted with the outbox.
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON guestservices.service_requests TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON guestservices.room_privacy TO hos_platform;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropInbox("guestservices");
            migrationBuilder.DropOutbox("guestservices");
            foreach (var table in new[] { "service_requests", "request_escalations", "sla_policies", "category_routes", "stay_request_gates", "room_privacy" })
            {
                migrationBuilder.DisableTenantRowLevelSecurity(table, "guestservices");
            }

            migrationBuilder.DropTable(
                name: "category_routes",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "request_escalations",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "room_privacy",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "sla_policies",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "stay_request_gates",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "service_requests",
                schema: "guestservices");
        }
    }
}

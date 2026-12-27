using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.GuestServices.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class GuestRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recovery_actions",
                schema: "guestservices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", nullable: true),
                    currency = table.Column<string>(type: "char(3)", nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recovery_actions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "recovery_cases",
                schema: "guestservices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    score = table.Column<int>(type: "integer", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_signal_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recovery_cases", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "recovery_settings",
                schema: "guestservices",
                columns: table => new
                {
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unresolved_hours = table.Column<int>(type: "integer", nullable: false),
                    threshold = table.Column<int>(type: "integer", nullable: false),
                    weights = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recovery_settings", x => x.property_id);
                });

            migrationBuilder.CreateTable(
                name: "recovery_signals",
                schema: "guestservices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    weight = table.Column<int>(type: "integer", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    found_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_recovery_signals", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_recovery_actions_case_id_created_at",
                schema: "guestservices",
                table: "recovery_actions",
                columns: new[] { "case_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_recovery_actions_property_id_status",
                schema: "guestservices",
                table: "recovery_actions",
                columns: new[] { "property_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_recovery_cases_property_id_status_opened_at",
                schema: "guestservices",
                table: "recovery_cases",
                columns: new[] { "property_id", "status", "opened_at" });

            migrationBuilder.CreateIndex(
                name: "ix_recovery_cases_tenant_id_stay_id",
                schema: "guestservices",
                table: "recovery_cases",
                columns: new[] { "tenant_id", "stay_id" },
                unique: true,
                filter: "status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_recovery_signals_stay_id_occurred_at",
                schema: "guestservices",
                table: "recovery_signals",
                columns: new[] { "stay_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_recovery_signals_tenant_id_key",
                schema: "guestservices",
                table: "recovery_signals",
                columns: new[] { "tenant_id", "key" },
                unique: true);

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("recovery_settings", "guestservices");
            migrationBuilder.EnableTenantRowLevelSecurity("recovery_signals", "guestservices");
            migrationBuilder.EnableTenantRowLevelSecurity("recovery_cases", "guestservices");
            migrationBuilder.EnableTenantRowLevelSecurity("recovery_actions", "guestservices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity("recovery_settings", "guestservices");
            migrationBuilder.DisableTenantRowLevelSecurity("recovery_signals", "guestservices");
            migrationBuilder.DisableTenantRowLevelSecurity("recovery_cases", "guestservices");
            migrationBuilder.DisableTenantRowLevelSecurity("recovery_actions", "guestservices");
            migrationBuilder.DropTable(
                name: "recovery_actions",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "recovery_cases",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "recovery_settings",
                schema: "guestservices");

            migrationBuilder.DropTable(
                name: "recovery_signals",
                schema: "guestservices");
        }
    }
}

using System;
using System.Collections.Generic;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Automation.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class InitialAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "automation");

            migrationBuilder.CreateTable(
                name: "executions",
                schema: "automation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_version = table.Column<int>(type: "integer", nullable: false),
                    rule_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    trigger_event_id = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger_event_type = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    trigger_occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    depth = table.Column<int>(type: "integer", nullable: false),
                    chain = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    results = table.Column<string>(type: "jsonb", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_executions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rule_versions",
                schema: "automation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    trigger = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    conditions = table.Column<string>(type: "jsonb", nullable: true),
                    actions = table.Column<string>(type: "jsonb", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    saved_by = table.Column<Guid>(type: "uuid", nullable: false),
                    saved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule_versions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rules",
                schema: "automation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    trigger = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    conditions = table.Column<string>(type: "jsonb", nullable: true),
                    actions = table.Column<string>(type: "jsonb", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    template_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rules", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settings",
                schema: "automation",
                columns: table => new
                {
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_hourly_limit = table.Column<int>(type: "integer", nullable: false),
                    property_hourly_limit = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settings", x => x.property_id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_executions_property_id_created_at",
                schema: "automation",
                table: "executions",
                columns: new[] { "property_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_executions_rule_id_created_at",
                schema: "automation",
                table: "executions",
                columns: new[] { "rule_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_executions_tenant_id_rule_id_trigger_event_id",
                schema: "automation",
                table: "executions",
                columns: new[] { "tenant_id", "rule_id", "trigger_event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rule_versions_tenant_id_rule_id_version",
                schema: "automation",
                table: "rule_versions",
                columns: new[] { "tenant_id", "rule_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rules_tenant_id_property_id_trigger",
                schema: "automation",
                table: "rules",
                columns: new[] { "tenant_id", "property_id", "trigger" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("rules", "automation");
            migrationBuilder.EnableTenantRowLevelSecurity("rule_versions", "automation");
            migrationBuilder.EnableTenantRowLevelSecurity("executions", "automation");
            migrationBuilder.EnableTenantRowLevelSecurity("settings", "automation");

            // AU4: a saved version is history — insert-only for the application role.
            migrationBuilder.Sql("REVOKE UPDATE, DELETE, TRUNCATE ON automation.rule_versions FROM hos_app;");

            // Integration events of the module (automation.*), rule E1; the trigger consumer's inbox, rule E2.
            migrationBuilder.CreateOutbox("automation");
            migrationBuilder.CreateInbox("automation");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropInbox("automation");
            migrationBuilder.DropOutbox("automation");
            migrationBuilder.DisableTenantRowLevelSecurity("rules", "automation");
            migrationBuilder.DisableTenantRowLevelSecurity("rule_versions", "automation");
            migrationBuilder.DisableTenantRowLevelSecurity("executions", "automation");
            migrationBuilder.DisableTenantRowLevelSecurity("settings", "automation");

            migrationBuilder.DropTable(
                name: "executions",
                schema: "automation");

            migrationBuilder.DropTable(
                name: "rule_versions",
                schema: "automation");

            migrationBuilder.DropTable(
                name: "rules",
                schema: "automation");

            migrationBuilder.DropTable(
                name: "settings",
                schema: "automation");
        }
    }
}

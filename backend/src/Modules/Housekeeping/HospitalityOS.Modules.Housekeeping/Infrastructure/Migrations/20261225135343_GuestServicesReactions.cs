using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Housekeeping.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class GuestServicesReactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "early_check_ins",
                schema: "housekeeping",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_for = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_early_check_ins", x => new { x.tenant_id, x.request_id, x.line_id });
                });

            migrationBuilder.CreateTable(
                name: "room_privacy",
                schema: "housekeeping",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_room_privacy", x => new { x.tenant_id, x.room_id });
                });

            migrationBuilder.CreateTable(
                name: "task_deferrals",
                schema: "housekeeping",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cleaning_task_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    deferred_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deferred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_task_deferrals", x => x.id);
                    table.ForeignKey(
                        name: "fk_task_deferrals_cleaning_tasks_cleaning_task_id",
                        column: x => x.cleaning_task_id,
                        principalSchema: "housekeeping",
                        principalTable: "cleaning_tasks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cleaning_tasks_tenant_id_source_request_id",
                schema: "housekeeping",
                table: "cleaning_tasks",
                columns: new[] { "tenant_id", "source_request_id" });

            migrationBuilder.CreateIndex(
                name: "ix_early_check_ins_tenant_id_line_id",
                schema: "housekeeping",
                table: "early_check_ins",
                columns: new[] { "tenant_id", "line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_task_deferrals_cleaning_task_id",
                schema: "housekeeping",
                table: "task_deferrals",
                column: "cleaning_task_id");

            migrationBuilder.CreateIndex(
                name: "ix_task_deferrals_tenant_id_cleaning_task_id",
                schema: "housekeeping",
                table: "task_deferrals",
                columns: new[] { "tenant_id", "cleaning_task_id" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("room_privacy", "housekeeping");
            migrationBuilder.EnableTenantRowLevelSecurity("early_check_ins", "housekeeping");
            migrationBuilder.EnableTenantRowLevelSecurity("task_deferrals", "housekeeping");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity("room_privacy", "housekeeping");
            migrationBuilder.DisableTenantRowLevelSecurity("early_check_ins", "housekeeping");
            migrationBuilder.DisableTenantRowLevelSecurity("task_deferrals", "housekeeping");

            migrationBuilder.DropTable(
                name: "early_check_ins",
                schema: "housekeeping");

            migrationBuilder.DropTable(
                name: "room_privacy",
                schema: "housekeeping");

            migrationBuilder.DropTable(
                name: "task_deferrals",
                schema: "housekeeping");

            migrationBuilder.DropIndex(
                name: "ix_cleaning_tasks_tenant_id_source_request_id",
                schema: "housekeeping",
                table: "cleaning_tasks");
        }
    }
}

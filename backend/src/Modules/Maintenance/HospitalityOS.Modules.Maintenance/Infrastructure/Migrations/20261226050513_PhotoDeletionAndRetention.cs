using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Maintenance.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class PhotoDeletionAndRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_order_photo_deletions",
                schema: "maintenance",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    photo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    deleted_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_work_order_photo_deletions", x => x.id);
                    table.ForeignKey(
                        name: "fk_work_order_photo_deletions_work_orders_work_order_id",
                        column: x => x.work_order_id,
                        principalSchema: "maintenance",
                        principalTable: "work_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_photo_deletions_photo_id",
                schema: "maintenance",
                table: "work_order_photo_deletions",
                column: "photo_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_work_order_photo_deletions_tenant_id_work_order_id",
                schema: "maintenance",
                table: "work_order_photo_deletions",
                columns: new[] { "tenant_id", "work_order_id" });

            migrationBuilder.CreateIndex(
                name: "ix_work_order_photo_deletions_work_order_id",
                schema: "maintenance",
                table: "work_order_photo_deletions",
                column: "work_order_id");

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("work_order_photo_deletions", "maintenance");

            // Owner, 2026-12-26: a deletion record is evidence of the erasure — written once, never changed or removed.
            migrationBuilder.Sql("REVOKE UPDATE, DELETE, TRUNCATE ON maintenance.work_order_photo_deletions FROM hos_app;");

            // Photos are still never edited, but a manager (with a reason) or the retention job removes them.
            migrationBuilder.Sql("GRANT DELETE ON maintenance.work_order_photos TO hos_app;");

            // The retention job runs per property (PropertyJob): the platform role lists exactly these two columns.
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON maintenance.work_order_photos TO hos_platform;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE SELECT (tenant_id, property_id) ON maintenance.work_order_photos FROM hos_platform;");
            migrationBuilder.Sql("REVOKE DELETE ON maintenance.work_order_photos FROM hos_app;");

            migrationBuilder.DropTable(
                name: "work_order_photo_deletions",
                schema: "maintenance");
        }
    }
}

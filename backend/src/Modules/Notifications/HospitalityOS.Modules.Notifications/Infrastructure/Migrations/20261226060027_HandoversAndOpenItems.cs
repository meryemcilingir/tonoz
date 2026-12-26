using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Notifications.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class HandoversAndOpenItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "handovers",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    shift = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    prepared_by = table.Column<Guid>(type: "uuid", nullable: false),
                    prepared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_handovers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "open_items",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    detail = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_open_items", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "handover_items",
                schema: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    handover_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    detail = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_handover_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_handover_items_handovers_handover_id",
                        column: x => x.handover_id,
                        principalSchema: "notifications",
                        principalTable: "handovers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_handover_items_handover_id",
                schema: "notifications",
                table: "handover_items",
                column: "handover_id");

            migrationBuilder.CreateIndex(
                name: "ix_handover_items_tenant_id_handover_id",
                schema: "notifications",
                table: "handover_items",
                columns: new[] { "tenant_id", "handover_id" });

            migrationBuilder.CreateIndex(
                name: "ix_handovers_tenant_id_property_id_prepared_at",
                schema: "notifications",
                table: "handovers",
                columns: new[] { "tenant_id", "property_id", "prepared_at" });

            migrationBuilder.CreateIndex(
                name: "ix_open_items_property_id_closed_at",
                schema: "notifications",
                table: "open_items",
                columns: new[] { "property_id", "closed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_open_items_tenant_id_kind_source_id",
                schema: "notifications",
                table: "open_items",
                columns: new[] { "tenant_id", "kind", "source_id" },
                unique: true);

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("open_items", "notifications");
            migrationBuilder.EnableTenantRowLevelSecurity("handovers", "notifications");
            migrationBuilder.EnableTenantRowLevelSecurity("handover_items", "notifications");

            // The retention job runs per property (PropertyJob): the platform role lists these two columns only (no outbox
            // here, so it gets the schema's USAGE too).
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA notifications TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON notifications.notifications TO hos_platform;");
        }


        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE SELECT (tenant_id, property_id) ON notifications.notifications FROM hos_platform;");
            migrationBuilder.Sql("REVOKE USAGE ON SCHEMA notifications FROM hos_platform;");
            migrationBuilder.DropTable(
                name: "handover_items",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "open_items",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "handovers",
                schema: "notifications");
        }
    }
}

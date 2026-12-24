using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.FrontDesk.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class GuestVerificationRelease : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "guest_verification_releases",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    failures_cleared = table.Column<int>(type: "integer", nullable: false),
                    released_by = table.Column<Guid>(type: "uuid", nullable: true),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guest_verification_releases", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_guest_verification_releases_tenant_id_room_id_released_at",
                schema: "frontdesk",
                table: "guest_verification_releases",
                columns: new[] { "tenant_id", "room_id", "released_at" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("guest_verification_releases", "frontdesk");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity("guest_verification_releases", "frontdesk");

            migrationBuilder.DropTable(
                name: "guest_verification_releases",
                schema: "frontdesk");
        }
    }
}

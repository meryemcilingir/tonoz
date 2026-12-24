using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.FrontDesk.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class GuestAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "guest_access_tokens",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    channel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: true),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revocation_reason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guest_access_tokens", x => x.id);
                    table.ForeignKey(
                        name: "fk_guest_access_tokens_stays_stay_id",
                        column: x => x.stay_id,
                        principalSchema: "frontdesk",
                        principalTable: "stays",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "guest_verification_failures",
                schema: "frontdesk",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    room_id = table.Column<Guid>(type: "uuid", nullable: false),
                    failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guest_verification_failures", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_guest_access_tokens_stay_id",
                schema: "frontdesk",
                table: "guest_access_tokens",
                column: "stay_id");

            migrationBuilder.CreateIndex(
                name: "ix_guest_access_tokens_tenant_id_stay_id",
                schema: "frontdesk",
                table: "guest_access_tokens",
                columns: new[] { "tenant_id", "stay_id" });

            migrationBuilder.CreateIndex(
                name: "ix_guest_access_tokens_token_hash",
                schema: "frontdesk",
                table: "guest_access_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_guest_verification_failures_tenant_id_room_id_failed_at",
                schema: "frontdesk",
                table: "guest_verification_failures",
                columns: new[] { "tenant_id", "room_id", "failed_at" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("guest_access_tokens", "frontdesk");
            migrationBuilder.EnableTenantRowLevelSecurity("guest_verification_failures", "frontdesk");

            // ADR-0022 (owner decision): the platform role finds the tenant of a scanned guest token through exactly these
            // three columns — never the stay, the channel or the revocation (TenantLocator; DatabaseRoleTests lists the grant).
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA frontdesk TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (token_hash, tenant_id, property_id) ON frontdesk.guest_access_tokens TO hos_platform;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE SELECT (token_hash, tenant_id, property_id) ON frontdesk.guest_access_tokens FROM hos_platform;");
            migrationBuilder.DisableTenantRowLevelSecurity("guest_access_tokens", "frontdesk");
            migrationBuilder.DisableTenantRowLevelSecurity("guest_verification_failures", "frontdesk");

            migrationBuilder.DropTable(
                name: "guest_access_tokens",
                schema: "frontdesk");

            migrationBuilder.DropTable(
                name: "guest_verification_failures",
                schema: "frontdesk");
        }
    }
}

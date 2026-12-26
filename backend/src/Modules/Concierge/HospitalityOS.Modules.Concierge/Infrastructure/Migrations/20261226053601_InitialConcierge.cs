using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Concierge.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class InitialConcierge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "concierge");

            migrationBuilder.CreateTable(
                name: "translation_cache",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_language = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    target_language = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    text = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    simulated = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_translation_cache", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "translation_jobs",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_translation_jobs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_translation_cache_property_id_created_at",
                schema: "concierge",
                table: "translation_cache",
                columns: new[] { "property_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_translation_cache_tenant_id_property_id_key_hash",
                schema: "concierge",
                table: "translation_cache",
                columns: new[] { "tenant_id", "property_id", "key_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_translation_jobs_property_id_status_created_at",
                schema: "concierge",
                table: "translation_jobs",
                columns: new[] { "property_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_translation_jobs_tenant_id_source_type_source_id",
                schema: "concierge",
                table: "translation_jobs",
                columns: new[] { "tenant_id", "source_type", "source_id" },
                unique: true);

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("translation_jobs", "concierge");
            migrationBuilder.EnableTenantRowLevelSecurity("translation_cache", "concierge");

            // The translation and retention jobs run per property (PropertyJob): the platform role lists these two columns only.
            // (The module has no outbox, so the platform role gets the schema's USAGE here.)
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA concierge TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON concierge.translation_jobs TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON concierge.translation_cache TO hos_platform;");

            migrationBuilder.CreateInbox("concierge");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropInbox("concierge");
            migrationBuilder.Sql("REVOKE USAGE ON SCHEMA concierge FROM hos_platform;");
            migrationBuilder.DisableTenantRowLevelSecurity("translation_jobs", "concierge");
            migrationBuilder.DisableTenantRowLevelSecurity("translation_cache", "concierge");
            migrationBuilder.DropTable(
                name: "translation_cache",
                schema: "concierge");

            migrationBuilder.DropTable(
                name: "translation_jobs",
                schema: "concierge");
        }
    }
}

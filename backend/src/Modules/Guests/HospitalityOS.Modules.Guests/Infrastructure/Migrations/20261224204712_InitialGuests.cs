using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Guests.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class InitialGuests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "guests");

            migrationBuilder.CreateTable(
                name: "profiles",
                schema: "guests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    normalized_last_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    normalized_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    vip_level = table.Column<int>(type: "integer", nullable: false),
                    possible_duplicate_of = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    erased_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_profiles", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "consents",
                schema: "guests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    granted = table.Column<bool>(type: "boolean", nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_consents", x => x.id);
                    table.ForeignKey(
                        name: "fk_consents_profiles_guest_id",
                        column: x => x.guest_id,
                        principalSchema: "guests",
                        principalTable: "profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "preferences",
                schema: "guests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    allergy_tag = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    department = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    value = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    recorded_by = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_preferences", x => x.id);
                    table.CheckConstraint("ck_preferences_allergy_tagged", "category <> 'Allergy' OR allergy_tag IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_preferences_profiles_guest_id",
                        column: x => x.guest_id,
                        principalSchema: "guests",
                        principalTable: "profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reservations",
                schema: "guests",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reservations", x => new { x.tenant_id, x.reservation_id });
                    table.ForeignKey(
                        name: "fk_reservations_profiles_guest_id",
                        column: x => x.guest_id,
                        principalSchema: "guests",
                        principalTable: "profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stay_history",
                schema: "guests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guest_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: true),
                    departure = table.Column<DateOnly>(type: "date", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stay_history", x => x.id);
                    table.ForeignKey(
                        name: "fk_stay_history_profiles_guest_id",
                        column: x => x.guest_id,
                        principalSchema: "guests",
                        principalTable: "profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_consents_guest_id",
                schema: "guests",
                table: "consents",
                column: "guest_id");

            migrationBuilder.CreateIndex(
                name: "ix_consents_tenant_id_guest_id_type_recorded_at",
                schema: "guests",
                table: "consents",
                columns: new[] { "tenant_id", "guest_id", "type", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "ix_preferences_guest_id",
                schema: "guests",
                table: "preferences",
                column: "guest_id");

            migrationBuilder.CreateIndex(
                name: "ix_preferences_tenant_id_guest_id",
                schema: "guests",
                table: "preferences",
                columns: new[] { "tenant_id", "guest_id" });

            migrationBuilder.CreateIndex(
                name: "ix_profiles_tenant_id_normalized_email_normalized_last_name",
                schema: "guests",
                table: "profiles",
                columns: new[] { "tenant_id", "normalized_email", "normalized_last_name" });

            migrationBuilder.CreateIndex(
                name: "ix_profiles_tenant_id_normalized_last_name",
                schema: "guests",
                table: "profiles",
                columns: new[] { "tenant_id", "normalized_last_name" });

            migrationBuilder.CreateIndex(
                name: "ix_reservations_guest_id",
                schema: "guests",
                table: "reservations",
                column: "guest_id");

            migrationBuilder.CreateIndex(
                name: "ix_reservations_tenant_id_guest_id",
                schema: "guests",
                table: "reservations",
                columns: new[] { "tenant_id", "guest_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stay_history_guest_id",
                schema: "guests",
                table: "stay_history",
                column: "guest_id");

            migrationBuilder.CreateIndex(
                name: "ix_stay_history_tenant_id_guest_id_occurred_at",
                schema: "guests",
                table: "stay_history",
                columns: new[] { "tenant_id", "guest_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_stay_history_tenant_id_stay_id",
                schema: "guests",
                table: "stay_history",
                columns: new[] { "tenant_id", "stay_id" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("profiles", "guests");
            migrationBuilder.EnableTenantRowLevelSecurity("reservations", "guests");
            migrationBuilder.EnableTenantRowLevelSecurity("stay_history", "guests");
            migrationBuilder.EnableTenantRowLevelSecurity("preferences", "guests");
            migrationBuilder.EnableTenantRowLevelSecurity("consents", "guests");

            migrationBuilder.CreateOutbox("guests");
            migrationBuilder.CreateInbox("guests");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropInbox("guests");
            migrationBuilder.DropOutbox("guests");
            migrationBuilder.DisableTenantRowLevelSecurity("profiles", "guests");
            migrationBuilder.DisableTenantRowLevelSecurity("reservations", "guests");
            migrationBuilder.DisableTenantRowLevelSecurity("stay_history", "guests");
            migrationBuilder.DisableTenantRowLevelSecurity("preferences", "guests");
            migrationBuilder.DisableTenantRowLevelSecurity("consents", "guests");

            migrationBuilder.DropTable(
                name: "consents",
                schema: "guests");

            migrationBuilder.DropTable(
                name: "preferences",
                schema: "guests");

            migrationBuilder.DropTable(
                name: "reservations",
                schema: "guests");

            migrationBuilder.DropTable(
                name: "stay_history",
                schema: "guests");

            migrationBuilder.DropTable(
                name: "profiles",
                schema: "guests");
        }
    }
}

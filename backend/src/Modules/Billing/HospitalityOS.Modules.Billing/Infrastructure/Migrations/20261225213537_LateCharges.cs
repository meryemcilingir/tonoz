using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Billing.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class LateCharges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "late_charges",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    folio_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    source_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    room_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                    currency = table.Column<string>(type: "char(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_late_charges", x => x.id);
                    table.CheckConstraint("ck_late_charges_amount_positive", "amount > 0");
                    table.ForeignKey(
                        name: "fk_late_charges_folios_folio_id",
                        column: x => x.folio_id,
                        principalSchema: "billing",
                        principalTable: "folios",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "late_charge_resolutions",
                schema: "billing",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    late_charge_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    payment_method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    payment_reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    resolved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_late_charge_resolutions", x => x.id);
                    table.CheckConstraint("ck_late_charge_resolutions_reason", "outcome = 'Settled' OR reason IS NOT NULL");
                    table.CheckConstraint("ck_late_charge_resolutions_settled", "(outcome = 'Settled') = (payment_method IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_late_charge_resolutions_late_charges_late_charge_id",
                        column: x => x.late_charge_id,
                        principalSchema: "billing",
                        principalTable: "late_charges",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_late_charge_resolutions_late_charge_id",
                schema: "billing",
                table: "late_charge_resolutions",
                column: "late_charge_id");

            migrationBuilder.CreateIndex(
                name: "ux_late_charge_resolutions_once",
                schema: "billing",
                table: "late_charge_resolutions",
                columns: new[] { "tenant_id", "late_charge_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_late_charges_folio_id",
                schema: "billing",
                table: "late_charges",
                column: "folio_id");

            migrationBuilder.CreateIndex(
                name: "ix_late_charges_tenant_id_property_id_recorded_at",
                schema: "billing",
                table: "late_charges",
                columns: new[] { "tenant_id", "property_id", "recorded_at" });

            migrationBuilder.CreateIndex(
                name: "ix_late_charges_tenant_id_stay_id",
                schema: "billing",
                table: "late_charges",
                columns: new[] { "tenant_id", "stay_id" });

            migrationBuilder.CreateIndex(
                name: "ux_late_charges_source",
                schema: "billing",
                table: "late_charges",
                columns: new[] { "tenant_id", "kind", "source_type", "source_id" },
                unique: true);

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("late_charges", "billing");
            migrationBuilder.EnableTenantRowLevelSecurity("late_charge_resolutions", "billing");

            // B7 / ADR-0010: late charges and their resolutions are insert-only for the application role, like folio entries.
            migrationBuilder.Sql("REVOKE UPDATE, DELETE, TRUNCATE ON billing.late_charges, billing.late_charge_resolutions FROM hos_app;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "late_charge_resolutions",
                schema: "billing");

            migrationBuilder.DropTable(
                name: "late_charges",
                schema: "billing");
        }
    }
}

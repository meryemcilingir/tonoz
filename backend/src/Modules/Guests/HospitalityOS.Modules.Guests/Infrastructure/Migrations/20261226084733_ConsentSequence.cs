using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Guests.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class ConsentSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_consents_tenant_id_guest_id_type_recorded_at",
                schema: "guests",
                table: "consents");

            // Existing decisions are numbered in the order they were shown so far (time, then id), so no current consent
            // changes; FORCE RLS applies to the owner too, so the numbering runs with it lifted inside this transaction.
            // New decisions take the next numbers from the identity (rule GU4, owner 2026-12-26).
            migrationBuilder.Sql("""
                ALTER TABLE guests.consents NO FORCE ROW LEVEL SECURITY;
                ALTER TABLE guests.consents ADD COLUMN sequence bigint;
                UPDATE guests.consents AS consent SET sequence = ordered.position
                FROM (SELECT id, row_number() OVER (ORDER BY recorded_at, id) AS position FROM guests.consents) AS ordered
                WHERE ordered.id = consent.id;
                ALTER TABLE guests.consents ALTER COLUMN sequence SET NOT NULL;
                ALTER TABLE guests.consents ALTER COLUMN sequence ADD GENERATED ALWAYS AS IDENTITY;
                SELECT setval(pg_get_serial_sequence('guests.consents', 'sequence'), (SELECT coalesce(max(sequence), 0) + 1 FROM guests.consents), false);
                ALTER TABLE guests.consents FORCE ROW LEVEL SECURITY;
                """);

            migrationBuilder.CreateIndex(
                name: "ix_consents_sequence",
                schema: "guests",
                table: "consents",
                column: "sequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_consents_tenant_id_guest_id_type_sequence",
                schema: "guests",
                table: "consents",
                columns: new[] { "tenant_id", "guest_id", "type", "sequence" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_consents_sequence",
                schema: "guests",
                table: "consents");

            migrationBuilder.DropIndex(
                name: "ix_consents_tenant_id_guest_id_type_sequence",
                schema: "guests",
                table: "consents");

            migrationBuilder.DropColumn(
                name: "sequence",
                schema: "guests",
                table: "consents");

            migrationBuilder.CreateIndex(
                name: "ix_consents_tenant_id_guest_id_type_recorded_at",
                schema: "guests",
                table: "consents",
                columns: new[] { "tenant_id", "guest_id", "type", "recorded_at" });
        }
    }
}

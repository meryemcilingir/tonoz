using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.PropertySetup.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class RoomQrCodeHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ADR-0022: the static room code is stored only as the SHA-256 of a random secret. Existing codes were stored
            // in clear (and audited at room creation), so every room gets a new code nobody knows instead of the hash of
            // the old one; staff rotate a room's code to print its card. ADD COLUMN with a volatile default fills each
            // row with its own value without reading the rows (an UPDATE would see none: forced RLS applies to the
            // migrator too); the default is not part of the model.
            migrationBuilder.DropIndex(
                name: "ix_rooms_static_qr_code",
                schema: "property",
                table: "rooms");

            migrationBuilder.DropColumn(
                name: "static_qr_code",
                schema: "property",
                table: "rooms");

            migrationBuilder.AddColumn<byte[]>(
                name: "static_qr_code_hash",
                schema: "property",
                table: "rooms",
                type: "bytea",
                maxLength: 32,
                nullable: false,
                defaultValueSql: "sha256(uuid_send(gen_random_uuid()) || uuid_send(gen_random_uuid()))");
            migrationBuilder.Sql("ALTER TABLE property.rooms ALTER COLUMN static_qr_code_hash DROP DEFAULT;");

            migrationBuilder.CreateIndex(
                name: "ix_rooms_static_qr_code_hash",
                schema: "property",
                table: "rooms",
                column: "static_qr_code_hash",
                unique: true);

            // ADR-0022 (owner decision): the platform role finds the tenant of a scanned code through exactly these three
            // columns, nothing else of the room (TenantLocator; DatabaseRoleTests lists the grant).
            migrationBuilder.Sql("GRANT USAGE ON SCHEMA property TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (static_qr_code_hash, tenant_id, property_id) ON property.rooms TO hos_platform;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("REVOKE SELECT (static_qr_code_hash, tenant_id, property_id) ON property.rooms FROM hos_platform;");
            migrationBuilder.DropIndex(
                name: "ix_rooms_static_qr_code_hash",
                schema: "property",
                table: "rooms");

            migrationBuilder.DropColumn(
                name: "static_qr_code_hash",
                schema: "property",
                table: "rooms");

            migrationBuilder.AddColumn<string>(
                name: "static_qr_code",
                schema: "property",
                table: "rooms",
                type: "character varying(22)",
                maxLength: 22,
                nullable: false,
                defaultValueSql: "substr(md5(gen_random_uuid()::text), 1, 22)");

            migrationBuilder.CreateIndex(
                name: "ix_rooms_static_qr_code",
                schema: "property",
                table: "rooms",
                column: "static_qr_code",
                unique: true);
        }
    }
}

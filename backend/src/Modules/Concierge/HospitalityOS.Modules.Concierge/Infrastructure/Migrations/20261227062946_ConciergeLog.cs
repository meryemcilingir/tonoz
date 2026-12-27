using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Concierge.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class ConciergeLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "provider_ms",
                schema: "concierge",
                table: "messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "room_number",
                schema: "concierge",
                table: "conversations",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "provider_ms",
                schema: "concierge",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "room_number",
                schema: "concierge",
                table: "conversations");
        }
    }
}

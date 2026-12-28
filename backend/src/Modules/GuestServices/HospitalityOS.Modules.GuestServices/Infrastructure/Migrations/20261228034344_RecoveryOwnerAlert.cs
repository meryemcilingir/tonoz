using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.GuestServices.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class RecoveryOwnerAlert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "owner_alert_amount",
                schema: "guestservices",
                table: "recovery_settings",
                type: "numeric(19,4)",
                nullable: false,
                defaultValue: 500m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "owner_alert_amount",
                schema: "guestservices",
                table: "recovery_settings");
        }
    }
}

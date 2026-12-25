using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Housekeeping.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class DeliveryRequestTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_delivery",
                schema: "housekeeping",
                table: "cleaning_tasks",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_delivery",
                schema: "housekeeping",
                table: "cleaning_tasks");
        }
    }
}

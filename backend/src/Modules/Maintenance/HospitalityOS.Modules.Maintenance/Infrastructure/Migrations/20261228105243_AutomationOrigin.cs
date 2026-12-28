using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Maintenance.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AutomationOrigin : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "automation_execution_id",
                schema: "maintenance",
                table: "work_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "automation_rule_name",
                schema: "maintenance",
                table: "work_orders",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "automation_rule_version",
                schema: "maintenance",
                table: "work_orders",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "automation_execution_id",
                schema: "maintenance",
                table: "work_orders");

            migrationBuilder.DropColumn(
                name: "automation_rule_name",
                schema: "maintenance",
                table: "work_orders");

            migrationBuilder.DropColumn(
                name: "automation_rule_version",
                schema: "maintenance",
                table: "work_orders");
        }
    }
}

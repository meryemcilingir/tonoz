using System;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Dining.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class InitialDining : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "dining");

            migrationBuilder.CreateTable(
                name: "outlets",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "jsonb", nullable: false),
                    accept_timeout_minutes = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outlets", x => x.id);
                    table.CheckConstraint("ck_outlets_accept_timeout", "accept_timeout_minutes BETWEEN 1 AND 240");
                });

            migrationBuilder.CreateTable(
                name: "stock_items",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    unit = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    quantity_on_hand = table.Column<int>(type: "integer", nullable: false),
                    low_threshold = table.Column<int>(type: "integer", nullable: false),
                    low_signalled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_items", x => x.id);
                    table.CheckConstraint("ck_stock_items_quantity", "quantity_on_hand >= 0");
                    table.CheckConstraint("ck_stock_items_threshold", "low_threshold >= 0");
                });

            migrationBuilder.CreateTable(
                name: "menu_sections",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "jsonb", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_sections", x => x.id);
                    table.ForeignKey(
                        name: "fk_menu_sections_outlets_outlet_id",
                        column: x => x.outlet_id,
                        principalSchema: "dining",
                        principalTable: "outlets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: true),
                    room_id = table.Column<Guid>(type: "uuid", nullable: true),
                    room_number = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    channel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    business_date = table.Column<DateOnly>(type: "date", nullable: false),
                    language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    allergy_snapshot = table.Column<string>(type: "jsonb", nullable: true),
                    allergy_snapshot_cleared_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    charge_to_room = table.Column<bool>(type: "boolean", nullable: false),
                    source_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    placed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    placed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    preparing_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    picked_up_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    unbilled_loss = table.Column<bool>(type: "boolean", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                    total_currency = table.Column<string>(type: "char(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_orders", x => x.id);
                    table.CheckConstraint("ck_orders_total", "total_amount >= 0");
                    table.ForeignKey(
                        name: "fk_orders_outlets_outlet_id",
                        column: x => x.outlet_id,
                        principalSchema: "dining",
                        principalTable: "outlets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "menu_items",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    outlet_id = table.Column<Guid>(type: "uuid", nullable: false),
                    section_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "jsonb", nullable: false),
                    description = table.Column<string>(type: "jsonb", nullable: false),
                    allergens = table.Column<string[]>(type: "text[]", nullable: false),
                    is_available = table.Column<bool>(type: "boolean", nullable: false),
                    stock_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    station = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    price_amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                    price_currency = table.Column<string>(type: "char(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_menu_items", x => x.id);
                    table.CheckConstraint("ck_menu_items_price", "price_amount >= 0");
                    table.ForeignKey(
                        name: "fk_menu_items_outlets_outlet_id",
                        column: x => x.outlet_id,
                        principalSchema: "dining",
                        principalTable: "outlets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_menu_items_sections_section_id",
                        column: x => x.section_id,
                        principalSchema: "dining",
                        principalTable: "menu_sections",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_menu_items_stock_stock_item_id",
                        column: x => x.stock_item_id,
                        principalSchema: "dining",
                        principalTable: "stock_items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "kitchen_tickets",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    station = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_kitchen_tickets", x => x.id);
                    table.ForeignKey(
                        name: "fk_kitchen_tickets_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "dining",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "order_lines",
                schema: "dining",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    menu_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    station = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    allergens = table.Column<string[]>(type: "text[]", nullable: false),
                    stock_item_id = table.Column<Guid>(type: "uuid", nullable: true),
                    unit_price_amount = table.Column<decimal>(type: "numeric(19,4)", nullable: false),
                    unit_price_currency = table.Column<string>(type: "char(3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_lines", x => x.id);
                    table.CheckConstraint("ck_order_lines_quantity", "quantity BETWEEN 1 AND 20");
                    table.ForeignKey(
                        name: "fk_order_lines_orders_order_id",
                        column: x => x.order_id,
                        principalSchema: "dining",
                        principalTable: "orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_kitchen_tickets_order_id",
                schema: "dining",
                table: "kitchen_tickets",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_kitchen_tickets_tenant_id_order_id_station",
                schema: "dining",
                table: "kitchen_tickets",
                columns: new[] { "tenant_id", "order_id", "station" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_kitchen_tickets_tenant_id_property_id_status",
                schema: "dining",
                table: "kitchen_tickets",
                columns: new[] { "tenant_id", "property_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_outlet_id",
                schema: "dining",
                table: "menu_items",
                column: "outlet_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_section_id",
                schema: "dining",
                table: "menu_items",
                column: "section_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_stock_item_id",
                schema: "dining",
                table: "menu_items",
                column: "stock_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_items_tenant_id_outlet_id",
                schema: "dining",
                table: "menu_items",
                columns: new[] { "tenant_id", "outlet_id" });

            migrationBuilder.CreateIndex(
                name: "ix_menu_sections_outlet_id",
                schema: "dining",
                table: "menu_sections",
                column: "outlet_id");

            migrationBuilder.CreateIndex(
                name: "ix_menu_sections_tenant_id_outlet_id",
                schema: "dining",
                table: "menu_sections",
                columns: new[] { "tenant_id", "outlet_id" });

            migrationBuilder.CreateIndex(
                name: "ix_order_lines_order_id",
                schema: "dining",
                table: "order_lines",
                column: "order_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_lines_tenant_id_order_id_line_number",
                schema: "dining",
                table: "order_lines",
                columns: new[] { "tenant_id", "order_id", "line_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_orders_outlet_id",
                schema: "dining",
                table: "orders",
                column: "outlet_id");

            migrationBuilder.CreateIndex(
                name: "ix_orders_tenant_id_property_id_status_placed_at",
                schema: "dining",
                table: "orders",
                columns: new[] { "tenant_id", "property_id", "status", "placed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_tenant_id_reservation_id",
                schema: "dining",
                table: "orders",
                columns: new[] { "tenant_id", "reservation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_orders_tenant_id_stay_id",
                schema: "dining",
                table: "orders",
                columns: new[] { "tenant_id", "stay_id" });

            migrationBuilder.CreateIndex(
                name: "ix_outlets_tenant_id_property_id_code",
                schema: "dining",
                table: "outlets",
                columns: new[] { "tenant_id", "property_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_items_tenant_id_property_id",
                schema: "dining",
                table: "stock_items",
                columns: new[] { "tenant_id", "property_id" });

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            foreach (var table in new[] { "outlets", "menu_sections", "menu_items", "stock_items", "orders", "order_lines", "kitchen_tickets" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity(table, "dining");
            }

            migrationBuilder.CreateOutbox("dining");
            migrationBuilder.CreateInbox("dining");

            // The accept timeout and the allergy retention (property jobs) list (tenant, property) pairs as hos_platform: these
            // two columns only (ADR-0014 note). USAGE on the schema is granted with the outbox.
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON dining.orders TO hos_platform;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropInbox("dining");
            migrationBuilder.DropOutbox("dining");
            foreach (var table in new[] { "outlets", "menu_sections", "menu_items", "stock_items", "orders", "order_lines", "kitchen_tickets" })
            {
                migrationBuilder.DisableTenantRowLevelSecurity(table, "dining");
            }

            migrationBuilder.DropTable(
                name: "kitchen_tickets",
                schema: "dining");

            migrationBuilder.DropTable(
                name: "menu_items",
                schema: "dining");

            migrationBuilder.DropTable(
                name: "order_lines",
                schema: "dining");

            migrationBuilder.DropTable(
                name: "menu_sections",
                schema: "dining");

            migrationBuilder.DropTable(
                name: "stock_items",
                schema: "dining");

            migrationBuilder.DropTable(
                name: "orders",
                schema: "dining");

            migrationBuilder.DropTable(
                name: "outlets",
                schema: "dining");
        }
    }
}

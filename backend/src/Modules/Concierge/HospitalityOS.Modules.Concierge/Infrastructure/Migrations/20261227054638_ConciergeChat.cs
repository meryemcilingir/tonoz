using System;
using System.Collections.Generic;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HospitalityOS.Modules.Concierge.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class ConciergeChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conversations",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_message_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_conversations", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "knowledge_entries",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    body = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_knowledge_entries", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "messages",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    redacted_text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    simulated = table.Column<bool>(type: "boolean", nullable: false),
                    input_tokens = table.Column<int>(type: "integer", nullable: false),
                    output_tokens = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "settings",
                schema: "concierge",
                columns: table => new
                {
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    disabled_tools = table.Column<List<string>>(type: "text[]", nullable: false),
                    messages_per_day = table.Column<int>(type: "integer", nullable: false),
                    tool_calls_per_hour = table.Column<int>(type: "integer", nullable: false),
                    chat_order_daily_limit = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    emergency_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_settings", x => x.property_id);
                });

            migrationBuilder.CreateTable(
                name: "token_usage",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    provider = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    input_tokens = table.Column<long>(type: "bigint", nullable: false),
                    output_tokens = table.Column<long>(type: "bigint", nullable: false),
                    calls = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_token_usage", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tool_invocations",
                schema: "concierge",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    property_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stay_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tool = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    arguments = table.Column<string>(type: "jsonb", nullable: false),
                    details = table.Column<string>(type: "jsonb", nullable: true),
                    result = table.Column<string>(type: "jsonb", nullable: true),
                    failure_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    executed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tool_invocations", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_property_id_last_message_at",
                schema: "concierge",
                table: "conversations",
                columns: new[] { "property_id", "last_message_at" });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_tenant_id_reservation_id",
                schema: "concierge",
                table: "conversations",
                columns: new[] { "tenant_id", "reservation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_conversations_tenant_id_stay_id",
                schema: "concierge",
                table: "conversations",
                columns: new[] { "tenant_id", "stay_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_knowledge_entries_property_id_language_is_active",
                schema: "concierge",
                table: "knowledge_entries",
                columns: new[] { "property_id", "language", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_messages_conversation_id_created_at",
                schema: "concierge",
                table: "messages",
                columns: new[] { "conversation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_messages_property_id_created_at",
                schema: "concierge",
                table: "messages",
                columns: new[] { "property_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_token_usage_tenant_id_day",
                schema: "concierge",
                table: "token_usage",
                columns: new[] { "tenant_id", "day" });

            migrationBuilder.CreateIndex(
                name: "ix_token_usage_tenant_id_property_id_day_provider",
                schema: "concierge",
                table: "token_usage",
                columns: new[] { "tenant_id", "property_id", "day", "provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tool_invocations_conversation_id_created_at",
                schema: "concierge",
                table: "tool_invocations",
                columns: new[] { "conversation_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_tool_invocations_property_id_status_created_at",
                schema: "concierge",
                table: "tool_invocations",
                columns: new[] { "property_id", "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_tool_invocations_stay_id_created_at",
                schema: "concierge",
                table: "tool_invocations",
                columns: new[] { "stay_id", "created_at" });

            // ADR-0033 §2: full-text search per entry language — a stored tsvector the database computes from title and body
            // with the language's configuration (constant per branch, so the expression is immutable), and a GIN index.
            migrationBuilder.Sql("""
                ALTER TABLE concierge.knowledge_entries ADD COLUMN search_vector tsvector GENERATED ALWAYS AS (
                    CASE language
                        WHEN 'tr' THEN to_tsvector('turkish', title || ' ' || body)
                        WHEN 'de' THEN to_tsvector('german', title || ' ' || body)
                        WHEN 'ru' THEN to_tsvector('russian', title || ' ' || body)
                        WHEN 'ar' THEN to_tsvector('arabic', title || ' ' || body)
                        ELSE to_tsvector('english', title || ' ' || body)
                    END) STORED;
                CREATE INDEX ix_knowledge_entries_search_vector ON concierge.knowledge_entries USING gin (search_vector);
                """);

            // Rule T2 / ADR-0012: forced RLS on every tenant-scoped table.
            migrationBuilder.EnableTenantRowLevelSecurity("conversations", "concierge");
            migrationBuilder.EnableTenantRowLevelSecurity("messages", "concierge");
            migrationBuilder.EnableTenantRowLevelSecurity("tool_invocations", "concierge");
            migrationBuilder.EnableTenantRowLevelSecurity("knowledge_entries", "concierge");
            migrationBuilder.EnableTenantRowLevelSecurity("settings", "concierge");
            migrationBuilder.EnableTenantRowLevelSecurity("token_usage", "concierge");

            // Retention (A12) and proposal expiry run per property (PropertyJob): the platform role lists these two columns only.
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON concierge.messages TO hos_platform;");
            migrationBuilder.Sql("GRANT SELECT (tenant_id, property_id) ON concierge.tool_invocations TO hos_platform;");

            // A11: concierge.emergency-reported goes through the module's outbox (new in task 4.1).
            migrationBuilder.CreateOutbox("concierge");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropOutbox("concierge");
            migrationBuilder.Sql("REVOKE SELECT (tenant_id, property_id) ON concierge.messages FROM hos_platform;");
            migrationBuilder.Sql("REVOKE SELECT (tenant_id, property_id) ON concierge.tool_invocations FROM hos_platform;");
            migrationBuilder.DisableTenantRowLevelSecurity("conversations", "concierge");
            migrationBuilder.DisableTenantRowLevelSecurity("messages", "concierge");
            migrationBuilder.DisableTenantRowLevelSecurity("tool_invocations", "concierge");
            migrationBuilder.DisableTenantRowLevelSecurity("knowledge_entries", "concierge");
            migrationBuilder.DisableTenantRowLevelSecurity("settings", "concierge");
            migrationBuilder.DisableTenantRowLevelSecurity("token_usage", "concierge");

            migrationBuilder.DropTable(
                name: "conversations",
                schema: "concierge");

            migrationBuilder.DropTable(
                name: "knowledge_entries",
                schema: "concierge");

            migrationBuilder.DropTable(
                name: "messages",
                schema: "concierge");

            migrationBuilder.DropTable(
                name: "settings",
                schema: "concierge");

            migrationBuilder.DropTable(
                name: "token_usage",
                schema: "concierge");

            migrationBuilder.DropTable(
                name: "tool_invocations",
                schema: "concierge");
        }
    }
}

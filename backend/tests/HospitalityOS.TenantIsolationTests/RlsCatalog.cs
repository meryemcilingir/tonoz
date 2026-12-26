using Npgsql;

namespace HospitalityOS.TenantIsolationTests;

/// <summary>Catalog queries behind the migration test (rule T2). Kept separate so a test can prove they can fail.</summary>
internal static class RlsCatalog
{
    /// <summary>
    /// Tables keyed by the tenant id itself instead of a <c>tenant_id</c> column. Each must be listed here; the
    /// migration test checks them like any <c>tenant_id</c> table.
    /// </summary>
    public static readonly string[] TenantKeyedTables = ["platform.tenants"];

    /// <summary>
    /// Tables that are deliberately global: no tenant, no RLS, used by one module only. Each entry needs a decision
    /// (ADR-0013 for the identity tables); the classification test fails for any other table without tenant isolation.
    /// Migration history tables (<c>__ef_migrations_history</c>) are infrastructure and always allowed.
    /// </summary>
    /// <remarks>
    /// Task 2.9 (ADR-0018): <c>platform.demo_templates</c> and <c>platform.demo_sandboxes</c> are the platform's demo
    /// registry — no rights at all for <c>hos_app</c>, read and written by <c>hos_platform</c>;
    /// <c>platform.tenant_clone_rows</c> is the clone's staging table, filled and emptied inside one transaction;
    /// <c>platform.demo_template_rows</c> holds the frozen templates' rows (demo data only), staged once.
    /// Task 3.8 (ADR-0024): <c>identity.password_reset_tokens</c> belong to the global user, like refresh tokens.
    /// Task 3.13 (ADR-0032 §4, owner): <c>platform.demo_guest_stays</c> — the demo guest's pinned stay per sandbox tenant,
    /// part of the same demo registry (no rights for <c>hos_app</c>; deleted with its tenant).
    /// </remarks>
    public static readonly string[] TenantlessTables =
    [
        "identity.password_reset_tokens", "identity.refresh_tokens", "identity.sessions", "identity.users",
        "platform.demo_guest_stays", "platform.demo_sandboxes", "platform.demo_template_rows", "platform.demo_templates", "platform.tenant_clone_rows",
    ];

    private const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>Every ordinary table that has a <c>tenant_id</c> column, as <c>schema.table</c>.</summary>
    public static async Task<List<string>> TenantScopedTablesAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        const string Sql = """
            SELECT n.nspname || '.' || c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
            WHERE c.relkind IN ('r', 'p')
              AND n.nspname NOT IN ('pg_catalog', 'information_schema')
            ORDER BY 1
            """;

        return await ReadStringsAsync(connection, transaction, Sql, cancellationToken);
    }

    /// <summary>
    /// Tenant tables (with <c>tenant_id</c>, or listed in <see cref="TenantKeyedTables"/>) that miss RLS enabled, RLS
    /// forced, or a policy covering all commands. Empty means compliant.
    /// </summary>
    public static async Task<List<string>> FindViolationsAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        const string Sql = """
            WITH tenant_tables AS (
                SELECT c.oid
                FROM pg_class c
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE c.relkind IN ('r', 'p')
                  AND n.nspname NOT IN ('pg_catalog', 'information_schema')
                  AND (EXISTS (SELECT 1 FROM pg_attribute a
                               WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
                       OR (n.nspname || '.' || c.relname) = ANY(@tenant_keyed))
            )
            SELECT n.nspname || '.' || c.relname || ': '
                   || concat_ws(', ',
                        CASE WHEN NOT c.relrowsecurity THEN 'RLS not enabled' END,
                        CASE WHEN NOT c.relforcerowsecurity THEN 'RLS not forced' END,
                        CASE WHEN NOT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid AND p.polcmd = '*')
                             THEN 'no policy for all commands' END)
            FROM tenant_tables t
            JOIN pg_class c ON c.oid = t.oid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE NOT c.relrowsecurity
               OR NOT c.relforcerowsecurity
               OR NOT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid AND p.polcmd = '*')
            ORDER BY 1
            """;

        return await ReadStringsAsync(connection, transaction, Sql, cancellationToken, TenantKeyedTables);
    }

    /// <summary>
    /// Ordinary tables in the module schemas that are neither tenant tables (<c>tenant_id</c> column or
    /// <see cref="TenantKeyedTables"/>) nor listed in <see cref="TenantlessTables"/>. Empty means every table is classified.
    /// </summary>
    public static async Task<List<string>> FindUnclassifiedTablesAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        const string Sql = """
            SELECT n.nspname || '.' || c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p')
              AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
              AND c.relname <> @history
              AND NOT EXISTS (SELECT 1 FROM pg_attribute a
                              WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
              AND NOT (n.nspname || '.' || c.relname) = ANY(@tenant_keyed)
              AND NOT (n.nspname || '.' || c.relname) = ANY(@tenantless)
            ORDER BY 1
            """;

        await using var command = new NpgsqlCommand(Sql, connection, transaction);
        command.Parameters.AddWithValue("history", MigrationsHistoryTable);
        command.Parameters.AddWithValue("tenant_keyed", TenantKeyedTables);
        command.Parameters.AddWithValue("tenantless", TenantlessTables);

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    /// <summary>Tables of <see cref="TenantlessTables"/> that unexpectedly have RLS or a tenant column (the list is stale).</summary>
    public static async Task<List<string>> FindMisclassifiedTenantlessTablesAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        const string Sql = """
            SELECT n.nspname || '.' || c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE (n.nspname || '.' || c.relname) = ANY(@tenantless)
              AND (c.relrowsecurity
                   OR EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped))
            """;

        return await ReadStringsAsync(connection, null, Sql, cancellationToken, TenantlessTables, "tenantless");
    }

    private static async Task<List<string>> ReadStringsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken,
        string[]? tenantKeyed = null,
        string parameterName = "tenant_keyed")
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        if (tenantKeyed is not null)
        {
            command.Parameters.AddWithValue(parameterName, tenantKeyed);
        }

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }
}

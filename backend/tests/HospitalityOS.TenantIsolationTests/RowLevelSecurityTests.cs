using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.TenantIsolationTests;

/// <summary>
/// Rule T2 in the database: the migration test (every tenant table has forced RLS) and the behaviour of the policies
/// for the application and the owner role, with raw SQL so the application layer (T1) cannot help.
/// </summary>
public sealed class RowLevelSecurityTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task T2_every_table_with_tenant_id_has_rls_enabled_and_forced_with_a_policy()
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);

        var tenantTables = await RlsCatalog.TenantScopedTablesAsync(connection, null, Token);
        var violations = await RlsCatalog.FindViolationsAsync(connection, null, Token);

        // Not vacuous: the migrations created tenant tables, and the check covers them.
        Assert.Contains("platform.properties", tenantTables);
        Assert.Empty(violations);
    }

    [Fact]
    public async Task Migration_test_reports_tables_without_forced_rls()
    {
        // Rule verification: the catalog check must be able to fail. Uncommitted DDL is invisible to other tests.
        await using var connection = new NpgsqlConnection(database.MigratorConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync(
            """
            CREATE SCHEMA rls_probe;
            CREATE TABLE rls_probe.no_rls (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
            CREATE TABLE rls_probe.not_forced (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
            ALTER TABLE rls_probe.not_forced ENABLE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON rls_probe.not_forced USING (true);
            CREATE TABLE rls_probe.no_policy (id uuid PRIMARY KEY, tenant_id uuid NOT NULL);
            ALTER TABLE rls_probe.no_policy ENABLE ROW LEVEL SECURITY;
            ALTER TABLE rls_probe.no_policy FORCE ROW LEVEL SECURITY;
            """,
            transaction,
            Token);

        var violations = await RlsCatalog.FindViolationsAsync(connection, transaction, Token);

        Assert.Equal(
            [
                "rls_probe.no_policy: no policy for all commands",
                "rls_probe.no_rls: RLS not enabled, RLS not forced, no policy for all commands",
                "rls_probe.not_forced: RLS not forced",
            ],
            violations);
        await transaction.RollbackAsync(Token);
    }

    [Fact]
    public async Task T2_every_table_is_a_tenant_table_or_explicitly_tenantless()
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);

        Assert.Empty(await RlsCatalog.FindUnclassifiedTablesAsync(connection, null, Token));
        Assert.Empty(await RlsCatalog.FindMisclassifiedTenantlessTablesAsync(connection, Token));
    }

    [Fact]
    public async Task Classification_test_reports_a_new_table_without_tenant()
    {
        // Rule verification: a new global table must be added to the tenant-less list consciously.
        await using var connection = new NpgsqlConnection(database.MigratorConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync(
            """
            CREATE SCHEMA classification_probe;
            CREATE TABLE classification_probe.global_things (id uuid PRIMARY KEY);
            """,
            transaction,
            Token);

        Assert.Equal(["classification_probe.global_things"], await RlsCatalog.FindUnclassifiedTablesAsync(connection, transaction, Token));
        await transaction.RollbackAsync(Token);
    }

    [Fact]
    public async Task T2_app_role_without_tenant_setting_sees_no_row_in_any_tenant_table()
    {
        await database.CreateTenantAsync(Token);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        var all = (await RlsCatalog.TenantScopedTablesAsync(connection, null, Token)).Concat(RlsCatalog.TenantKeyedTables).ToList();

        // Tables the application role may not read at all see nothing either; pinned, so a new one is a reviewed change.
        // audit.security_events (task 2.9) is insert-only: its policy also admits rows without a tenant (failed logins).
        var unreadable = new List<string>();
        foreach (var table in all)
        {
            if (!await connection.ScalarAsync<bool>($"SELECT has_table_privilege(current_user, '{table}', 'SELECT')", null, Token))
            {
                unreadable.Add(table);
            }
        }

        Assert.Equal(["audit.security_events"], unreadable);
        var tables = all.Except(unreadable).ToList();

        // Never set on this connection (NULL), and after a transaction-local value has ended ('').
        foreach (var table in tables)
        {
            Assert.Equal(0L, await CountAsync(connection, table));
        }

        await using (var transaction = await connection.BeginTransactionAsync(Token))
        {
            await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{Guid.NewGuid()}', true)", transaction, Token);
            await transaction.CommitAsync(Token);
        }

        Assert.Equal(string.Empty, await connection.ScalarAsync<string>("SELECT current_setting('app.tenant_id', true)", null, Token));
        foreach (var table in tables)
        {
            Assert.Equal(0L, await CountAsync(connection, table));
        }
    }

    [Fact]
    public async Task T2_owner_role_is_subject_to_rls_because_it_is_forced()
    {
        await database.CreateTenantAsync(Token);

        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.MigratorConnectionString, "SELECT count(*) FROM platform.properties", Token));
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.MigratorConnectionString, "SELECT count(*) FROM platform.tenants", Token));
    }

    [Fact]
    public async Task T2_app_role_sees_only_the_rows_of_the_tenant_in_app_tenant_id()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{tenantA.TenantId}', true)", transaction, Token);

        var visibleTenants = await connection.ScalarAsync<Guid[]>("SELECT array_agg(id) FROM platform.tenants", transaction, Token);
        var visibleProperties = await connection.ScalarAsync<Guid[]>("SELECT array_agg(id) FROM platform.properties", transaction, Token);

        Assert.Equal([tenantA.TenantId.Value], visibleTenants);
        Assert.Equal([tenantA.PropertyId.Value], visibleProperties);
        Assert.DoesNotContain(tenantB.PropertyId.Value, visibleProperties);
    }

    [Fact]
    public async Task T2_app_role_cannot_insert_or_move_rows_into_another_tenant()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);

        await using (var transaction = await connection.BeginTransactionAsync(Token))
        {
            await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{tenantA.TenantId}', true)", transaction, Token);
            var insert = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(
                $"INSERT INTO platform.properties (id, tenant_id, name, status, created_at) VALUES ('{Guid.CreateVersion7()}', '{tenantB.TenantId}', 'Foreign', 'Active', @now)",
                transaction,
                Token));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, insert.SqlState);
        }

        await using (var transaction = await connection.BeginTransactionAsync(Token))
        {
            await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{tenantA.TenantId}', true)", transaction, Token);
            var move = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(
                $"UPDATE platform.properties SET tenant_id = '{tenantB.TenantId}' WHERE id = '{tenantA.PropertyId}'",
                transaction,
                Token));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, move.SqlState);
        }

        await using (var transaction = await connection.BeginTransactionAsync(Token))
        {
            await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{tenantA.TenantId}', true)", transaction, Token);
            var touched = await connection.ScalarAsync<long>(
                $"WITH changed AS (UPDATE platform.properties SET name = 'Hijacked' WHERE id = '{tenantB.PropertyId}' RETURNING 1) SELECT count(*) FROM changed",
                transaction,
                Token);
            Assert.Equal(0L, touched);
        }
    }

    private static Task<long> CountAsync(NpgsqlConnection connection, string table) =>
        connection.ScalarAsync<long>($"SELECT count(*) FROM {table}", null, Token);
}

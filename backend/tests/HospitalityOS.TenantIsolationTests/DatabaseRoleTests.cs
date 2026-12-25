using HospitalityOS.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.TenantIsolationTests;

/// <summary>Rule T2, second half: the application role is not the owner and cannot bypass RLS (ADR-0012).</summary>
public sealed class DatabaseRoleTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task T2_api_connects_as_the_application_role()
    {
        var dataSource = database.Api.Services.GetRequiredService<NpgsqlDataSource>();
        await using var connection = await dataSource.OpenConnectionAsync(Token);

        Assert.Equal(DatabaseRoles.App, await connection.ScalarAsync<string>("SELECT current_user", null, Token));
    }

    [Theory]
    [InlineData(DatabaseRoles.App)]
    [InlineData(DatabaseRoles.Migrator)]
    public async Task T2_roles_are_not_superuser_and_cannot_bypass_rls(string role)
    {
        const string Sql = """
            SELECT rolsuper OR rolbypassrls OR rolcreaterole OR rolcreatedb OR rolreplication
            FROM pg_roles WHERE rolname = @role
            """;

        var privileged = await SqlHelpers.ScalarAsync<bool?>(database.SuperuserConnectionString, Sql, Token, ("role", role));

        Assert.False(privileged ?? throw new InvalidOperationException($"Role {role} does not exist."));
    }

    [Fact]
    public async Task T2_app_role_owns_no_schema_and_no_relation()
    {
        const string Sql = """
            SELECT (SELECT count(*) FROM pg_class WHERE relowner = 'hos_app'::regrole)
                 + (SELECT count(*) FROM pg_namespace WHERE nspowner = 'hos_app'::regrole)
            """;

        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, Sql, Token));
    }

    [Fact]
    public async Task T2_migration_role_owns_the_module_tables()
    {
        const string Sql = "SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid = 'platform.properties'::regclass";

        Assert.Equal(DatabaseRoles.Migrator, await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, Sql, Token));
    }

    [Fact]
    public async Task T2_app_role_has_dml_but_no_truncate_or_ddl_rights()
    {
        const string Sql = """
            SELECT has_table_privilege('platform.properties', 'SELECT, INSERT, UPDATE, DELETE')
               AND NOT has_table_privilege('platform.properties', 'TRUNCATE')
               AND NOT has_table_privilege('platform.properties', 'REFERENCES')
               AND NOT has_table_privilege('platform.properties', 'TRIGGER')
               AND NOT has_schema_privilege('platform', 'CREATE')
               AND NOT has_database_privilege(current_database(), 'CREATE')
            """;

        Assert.True(await SqlHelpers.ScalarAsync<bool>(database.AppConnectionString, Sql, Token));
    }

    [Theory]
    [InlineData("ALTER TABLE platform.properties DISABLE ROW LEVEL SECURITY")]
    [InlineData("ALTER TABLE platform.properties NO FORCE ROW LEVEL SECURITY")]
    [InlineData("DROP POLICY tenant_isolation ON platform.properties")]
    [InlineData("SET ROLE hos_migrator")]
    public async Task T2_app_role_cannot_switch_off_rls(string sql)
    {
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(sql, null, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task T2_app_role_cannot_read_past_rls_with_row_security_off()
    {
        // row_security = off does not disable RLS for a role without BYPASSRLS: the query fails instead.
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await connection.ExecuteAsync("SET row_security = off", null, Token);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => connection.ScalarAsync<long>("SELECT count(*) FROM platform.properties", null, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task Platform_role_bypasses_rls_but_is_no_superuser_and_owns_nothing()
    {
        // ADR-0012: hos_platform reads outbox messages across tenants; it gets no other power.
        const string Sql = """
            SELECT rolbypassrls AND NOT (rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication)
                   AND (SELECT count(*) FROM pg_class WHERE relowner = r.oid) = 0
                   AND (SELECT count(*) FROM pg_namespace WHERE nspowner = r.oid) = 0
            FROM pg_roles r WHERE rolname = @role
            """;

        Assert.True(await SqlHelpers.ScalarAsync<bool>(database.SuperuserConnectionString, Sql, Token, ("role", DatabaseRoles.Platform)));
    }

    [Theory]
    [InlineData("SELECT count(*) FROM platform.properties")]
    [InlineData("SELECT count(*) FROM platform.tenants")]
    [InlineData("SELECT count(*) FROM identity.users")]
    [InlineData("SELECT count(*) FROM identity.memberships")]
    [InlineData("SELECT count(*) FROM audit.audit_logs")]
    [InlineData("UPDATE idempotency.idempotency_records SET key = key")]
    [InlineData("INSERT INTO idempotency.idempotency_records (id) VALUES (gen_random_uuid())")]
    [InlineData("CREATE TABLE audit.platform_role_probe (id int)")]
    [InlineData("SELECT audit.secure_partition('audit_logs_default')")]
    [InlineData("CREATE TABLE platform.platform_role_probe (id int)")]
    [InlineData("SELECT * FROM reservations.room_type_inventory")]
    [InlineData("SELECT sold FROM reservations.room_type_inventory")]
    [InlineData("UPDATE reservations.room_type_inventory SET sold = sold")]
    [InlineData("DELETE FROM reservations.room_type_inventory")]
    [InlineData("SELECT count(*) FROM reservations.daily_rates")]
    public async Task Platform_role_cannot_touch_business_tables_or_create_objects(string sql)
    {
        // BYPASSRLS without table rights reads nothing: the role sees only what migrations grant (outbox tables).
        await using var connection = new NpgsqlConnection(database.PlatformConnectionString);
        await connection.OpenAsync(Token);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(sql, null, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task Platform_role_maintenance_rights_are_exactly_partition_creation_and_idempotency_cleanup()
    {
        // ADR-0014: the maintenance service runs as hos_platform; DDL only through the SECURITY DEFINER function.
        await using var connection = new NpgsqlConnection(database.PlatformConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);

        await connection.ExecuteAsync("SELECT audit.create_monthly_partition(date '2035-05-01')", transaction, Token);
        var owner = await connection.ScalarAsync<string>("SELECT pg_get_userbyid(relowner) FROM pg_class WHERE oid = 'audit.audit_logs_2035_05'::regclass", transaction, Token);
        var forced = await connection.ScalarAsync<bool>("SELECT relforcerowsecurity FROM pg_class WHERE oid = 'audit.audit_logs_2035_05'::regclass", transaction, Token);
        var deleted = await connection.ScalarAsync<long>(
            "WITH gone AS (DELETE FROM idempotency.idempotency_records WHERE expires_at < '-infinity' RETURNING 1) SELECT count(*) FROM gone",
            transaction,
            Token);

        Assert.Equal(DatabaseRoles.Migrator, owner);
        Assert.True(forced);
        Assert.Equal(0L, deleted);
        await transaction.RollbackAsync(Token);
    }

    [Fact]
    public async Task Platform_role_reads_only_tenant_and_property_columns_of_the_inventory()
    {
        // Task 1.3 (owner decision): the daily inventory job lists (tenant, property) pairs as hos_platform. The grant is
        // column-level — those two columns, SELECT only — so BYPASSRLS exposes no inventory figures of any tenant.
        // (PostgreSQL still allows count(*) with any column privilege: it reveals the number of nights, nothing sold.)
        const string Sql = """
            SELECT string_agg(a.attname, ',' ORDER BY a.attname)
            FROM pg_attribute a
            WHERE a.attrelid = 'reservations.room_type_inventory'::regclass AND a.attnum > 0 AND NOT a.attisdropped
              AND has_column_privilege(@role, a.attrelid, a.attnum, 'SELECT')
            """;
        const string TablePrivileges = """
            SELECT count(*) FROM unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']) AS p(privilege)
            WHERE has_table_privilege(@role, 'reservations.room_type_inventory', p.privilege)
            """;

        var readable = await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, Sql, Token, ("role", DatabaseRoles.Platform));
        var tableWide = await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, TablePrivileges, Token, ("role", DatabaseRoles.Platform));
        await using var connection = new NpgsqlConnection(database.PlatformConnectionString);
        await connection.OpenAsync(Token);
        await connection.ExecuteAsync("SELECT DISTINCT tenant_id, property_id FROM reservations.room_type_inventory", null, Token);

        Assert.Equal("property_id,tenant_id", readable);
        Assert.Equal(0L, tableWide);
    }

    [Fact]
    public async Task Platform_role_reads_exactly_the_locator_columns_of_guest_secrets()
    {
        // ADR-0022 (owner decision): a scanned guest token or room code finds its tenant as hos_platform through a
        // column-level grant on (key hash, tenant_id, property_id) — no stay, no channel, no room number, nothing writable.
        var locators = database.Api.Services.GetServices<HospitalityOS.BuildingBlocks.Infrastructure.Tenancy.TenantLocatorTable>()
            .OrderBy(table => table.Name, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(["frontdesk.guest-access-token", "identity.invitation", "property.room-qr-code"], locators.Select(table => table.Name));

        foreach (var locator in locators)
        {
            var qualified = $"{locator.Schema}.{locator.Table}";
            var readable = await SqlHelpers.ScalarAsync<string>(
                database.SuperuserConnectionString,
                """
                SELECT string_agg(a.attname, ',' ORDER BY a.attname)
                FROM pg_attribute a
                WHERE a.attrelid = @table::regclass AND a.attnum > 0 AND NOT a.attisdropped
                  AND has_column_privilege(@role, a.attrelid, a.attnum, 'SELECT')
                """,
                Token,
                ("table", qualified),
                ("role", DatabaseRoles.Platform));
            var writable = await SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString,
                """
                SELECT count(*) FROM pg_attribute a
                WHERE a.attrelid = @table::regclass AND a.attnum > 0 AND NOT a.attisdropped
                  AND (has_column_privilege(@role, a.attrelid, a.attnum, 'UPDATE') OR has_column_privilege(@role, a.attrelid, a.attnum, 'INSERT'))
                """,
                Token,
                ("table", qualified),
                ("role", DatabaseRoles.Platform));

            Assert.Equal(string.Join(',', new[] { locator.KeyColumn, "property_id", "tenant_id" }.Order(StringComparer.Ordinal)), readable);
            Assert.Equal(0L, writable);
        }

        await using var connection = new NpgsqlConnection(database.PlatformConnectionString);
        await connection.OpenAsync(Token);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync("SELECT stay_id FROM frontdesk.guest_access_tokens", null, Token));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        refused = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync("SELECT number FROM property.rooms", null, Token));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        refused = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync("SELECT email FROM identity.invitations", null, Token));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }
}

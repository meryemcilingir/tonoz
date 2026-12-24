using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.TenantIsolationTests;

/// <summary>
/// ADR-0013 in the database: memberships and role assignments are tenant tables (T2) with an additional read-only
/// policy for their own user. Raw SQL as <c>hos_app</c>, so neither the application nor EF Core filters can help.
/// </summary>
public sealed class UserOwnedRowsTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task T7_user_A_cannot_see_the_memberships_of_user_B()
    {
        var (tenant1, _, userA, userB) = await SeedAsync();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await SetAsync(connection, transaction, "app.user_id", userA.UserId);

        var memberships = await UserIdsAsync(connection, transaction, "identity.memberships");
        var assignments = await UserIdsAsync(connection, transaction, "identity.role_assignments");

        // A sees exactly its own row — not B's, although B is a member of the same tenant.
        Assert.Equal([userA.UserId], memberships);
        Assert.Equal([userA.UserId], assignments);
        Assert.Equal(
            [tenant1.TenantId.Value],
            await connection.ScalarAsync<Guid[]>("SELECT array_agg(tenant_id) FROM identity.memberships", transaction, Token));
        Assert.DoesNotContain(userB.UserId, memberships);
    }

    [Fact]
    public async Task User_sees_own_memberships_in_every_tenant_without_a_tenant_setting()
    {
        var (tenant1, tenant2, _, userB) = await SeedAsync();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await SetAsync(connection, transaction, "app.user_id", userB.UserId);

        var tenants = await connection.ScalarAsync<Guid[]>("SELECT array_agg(tenant_id ORDER BY tenant_id) FROM identity.memberships", transaction, Token);

        Assert.Equal(new[] { tenant1.TenantId.Value, tenant2.TenantId.Value }.Order(), tenants);
    }

    [Theory]
    [InlineData("UPDATE identity.memberships SET status = 'Suspended'")]
    [InlineData("DELETE FROM identity.memberships")]
    [InlineData("UPDATE identity.role_assignments SET role_code = 'GM'")]
    [InlineData("DELETE FROM identity.role_assignments")]
    public async Task T7_own_rows_are_read_only_without_a_tenant(string sql)
    {
        var (_, _, userA, _) = await SeedAsync();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await SetAsync(connection, transaction, "app.user_id", userA.UserId);

        // The read policy does not apply to UPDATE/DELETE: the user's own rows are invisible to them, nothing changes.
        var changed = await connection.ScalarAsync<long>($"WITH changed AS ({sql} RETURNING 1) SELECT count(*) FROM changed", transaction, Token);

        Assert.Equal(0L, changed);
    }

    [Fact]
    public async Task T7_user_cannot_insert_a_membership_for_itself_without_a_tenant()
    {
        var (_, tenant2, userA, _) = await SeedAsync();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await SetAsync(connection, transaction, "app.user_id", userA.UserId);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(
            $"INSERT INTO identity.memberships (id, tenant_id, user_id, status, created_at) VALUES ('{Guid.CreateVersion7()}', '{tenant2.TenantId}', '{userA.UserId}', 'Active', @now)",
            transaction,
            Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task Tenant_context_alone_shows_the_tenants_rows_and_no_other_tenant()
    {
        var (tenant1, tenant2, userA, userB) = await SeedAsync();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await SetAsync(connection, transaction, "app.tenant_id", tenant1.TenantId.Value);

        var rows = await connection.ScalarAsync<Guid[]>(
            "SELECT array_agg(tenant_id) FROM identity.memberships WHERE user_id = ANY(@users)",
            transaction,
            Token,
            ("users", new[] { userA.UserId, userB.UserId }));

        // A and B in tenant 1, but not B's membership in tenant 2: app.user_id is never set in tenant units of work.
        Assert.Equal([tenant1.TenantId.Value, tenant1.TenantId.Value], rows);
        Assert.DoesNotContain(tenant2.TenantId.Value, rows);
    }

    [Fact]
    public async Task Own_rows_policy_trusts_app_user_id_so_only_verified_users_may_set_it()
    {
        // Rule verification: the policy is keyed on app.user_id alone. This is why only DbSession.ActAsUserAsync sets it,
        // inside tenant-less requests, after the handler verified the password, refresh token or access token.
        var (_, _, userA, userB) = await SeedAsync();
        await using var connection = await OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await SetAsync(connection, transaction, "app.user_id", userB.UserId);

        var memberships = await UserIdsAsync(connection, transaction, "identity.memberships");

        Assert.DoesNotContain(userA.UserId, memberships);
        Assert.Equal([userB.UserId, userB.UserId], memberships);
    }

    private async Task<(SeededTenant Tenant1, SeededTenant Tenant2, SeededUser UserA, SeededUser UserB)> SeedAsync()
    {
        var tenant1 = await database.CreateTenantAsync(Token);
        var tenant2 = await database.CreateTenantAsync(Token);
        var userA = await database.CreateStaffAsync(tenant1, "REC", Token);
        var userB = await database.CreateStaffAsync(tenant1, "GM", Token);
        await database.AddMembershipAsync(userB, tenant2.TenantId, Token);
        await database.AssignRoleAsync(userB, tenant2.TenantId, "OW", null, Token);
        return (tenant1, tenant2, userA, userB);
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        return connection;
    }

    private static Task SetAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string name, Guid value) =>
        connection.ExecuteAsync($"SELECT set_config('{name}', '{value}', true)", transaction, Token);

    // Only rows of the seeded users matter; other tests' rows are invisible anyway.
    private static async Task<Guid[]> UserIdsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string table) =>
        await connection.ScalarAsync<Guid[]?>($"SELECT array_agg(user_id) FROM {table}", transaction, Token) ?? [];
}

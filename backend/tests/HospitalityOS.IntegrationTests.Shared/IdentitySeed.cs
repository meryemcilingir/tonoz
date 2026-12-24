using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Identity;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>A seeded staff user and the password to sign in with.</summary>
public sealed record SeededUser(Guid UserId, string Email, string Password);

/// <summary>
/// Creates users, memberships and role assignments with raw SQL as <c>hos_app</c>, the way the application writes them:
/// users without tenant (global table), memberships and assignments inside a transaction with <c>app.tenant_id</c>, so
/// the RLS <c>WITH CHECK</c> clause is exercised. Passwords are hashed with ASP.NET Core Identity's hasher.
/// </summary>
public static class IdentitySeed
{
    public const string DefaultPassword = "Correct-Horse-Battery-9";

    private static readonly PasswordHasher<object> _hasher = new();

    public static async Task<SeededUser> CreateUserAsync(
        this PostgresFixture database,
        CancellationToken cancellationToken,
        bool isPlatformAdmin = false,
        bool active = true)
    {
        ArgumentNullException.ThrowIfNull(database);
        var id = Guid.CreateVersion7();
        var email = $"user-{id:N}@example.test";

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO identity.users (id, email, normalized_email, display_name, locale, status, password_hash,
                                        failed_login_count, lockout_ends_at, is_platform_admin, created_at, last_login_at)
            VALUES (@id, @email, upper(@email), 'Test User', 'en', @status, @hash, 0, NULL, @platform, @now, NULL)
            """,
            connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("status", active ? "Active" : "Disabled");
        command.Parameters.AddWithValue("hash", _hasher.HashPassword(new object(), DefaultPassword));
        command.Parameters.AddWithValue("platform", isPlatformAdmin);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(cancellationToken);

        return new SeededUser(id, email, DefaultPassword);
    }

    /// <summary>An active (or suspended) membership of <paramref name="user"/> in <paramref name="tenantId"/>.</summary>
    public static Task AddMembershipAsync(
        this PostgresFixture database,
        SeededUser user,
        TenantId tenantId,
        CancellationToken cancellationToken,
        bool active = true) =>
        ExecuteForTenantAsync(
            database,
            tenantId,
            "INSERT INTO identity.memberships (id, tenant_id, user_id, status, created_at) VALUES (@id, @tenant_id, @user_id, @status, @now)",
            cancellationToken,
            ("id", Guid.CreateVersion7()),
            ("user_id", user.UserId),
            ("status", active ? "Active" : "Suspended"));

    /// <summary>Assigns a system role at organisation scope (<paramref name="propertyId"/> null) or for one property.</summary>
    public static Task AssignRoleAsync(
        this PostgresFixture database,
        SeededUser user,
        TenantId tenantId,
        string roleCode,
        PropertyId? propertyId,
        CancellationToken cancellationToken) =>
        ExecuteForTenantAsync(
            database,
            tenantId,
            """
            INSERT INTO identity.role_assignments (id, tenant_id, user_id, role_code, scope_type, scope_id, created_at)
            VALUES (@id, @tenant_id, @user_id, @role, @scope_type, @scope_id, @now)
            """,
            cancellationToken,
            ("id", Guid.CreateVersion7()),
            ("user_id", user.UserId),
            ("role", roleCode),
            ("scope_type", propertyId is null ? "Organization" : "Property"),
            ("scope_id", propertyId?.Value ?? tenantId.Value));

    /// <summary>A user with an active membership and one role in the tenant (organisation or property scope).</summary>
    public static async Task<SeededUser> CreateStaffAsync(
        this PostgresFixture database,
        SeededTenant tenant,
        string roleCode,
        CancellationToken cancellationToken,
        bool propertyScoped = true)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var user = await database.CreateUserAsync(cancellationToken);
        await database.AddMembershipAsync(user, tenant.TenantId, cancellationToken);
        await database.AssignRoleAsync(user, tenant.TenantId, roleCode, propertyScoped ? tenant.PropertyId : null, cancellationToken);
        return user;
    }

    private static async Task ExecuteForTenantAsync(
        PostgresFixture database,
        TenantId tenantId,
        string sql,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(database);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var setTenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', @tenant_id::text, true)", connection, transaction))
        {
            setTenant.Parameters.AddWithValue("tenant_id", tenantId.Value);
            setTenant.BindRunClock();
            await setTenant.ExecuteNonQueryAsync(cancellationToken);
        }

#pragma warning disable CA2100 // Constant SQL from this class; values are parameters.
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
#pragma warning restore CA2100
        {
            command.Parameters.AddWithValue("tenant_id", tenantId.Value);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            command.BindRunClock();
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}

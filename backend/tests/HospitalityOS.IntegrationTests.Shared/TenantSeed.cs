using HospitalityOS.BuildingBlocks.Tenancy;
using Npgsql;

namespace HospitalityOS.IntegrationTests;

/// <summary>A seeded tenant with one property.</summary>
public sealed record SeededTenant(TenantId TenantId, PropertyId PropertyId);

/// <summary>
/// Creates tenants with raw SQL as <c>hos_app</c> inside a transaction with <c>app.tenant_id</c> set — the same path
/// the application uses, so the RLS <c>WITH CHECK</c> clause is exercised by every seed.
/// </summary>
public static class TenantSeed
{
    public static async Task<SeededTenant> CreateTenantAsync(this PostgresFixture database, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var seeded = new SeededTenant(new TenantId(Guid.CreateVersion7()), new PropertyId(Guid.CreateVersion7()));

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant_id::text, true);
            INSERT INTO platform.tenants (id, name, status, is_demo, created_at) VALUES (@tenant_id, 'Test tenant', 'Active', false, @now);
            INSERT INTO platform.properties (id, tenant_id, name, status, created_at) VALUES (@property_id, @tenant_id, 'Test hotel', 'Active', @now);
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant_id", seeded.TenantId.Value);
        command.Parameters.AddWithValue("property_id", seeded.PropertyId.Value);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return seeded;
    }

    /// <summary>A further active property of an existing tenant.</summary>
    public static async Task<PropertyId> CreatePropertyAsync(this PostgresFixture database, TenantId tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var propertyId = new PropertyId(Guid.CreateVersion7());

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT set_config('app.tenant_id', @tenant_id::text, true);
            INSERT INTO platform.properties (id, tenant_id, name, status, created_at) VALUES (@property_id, @tenant_id, 'Second hotel', 'Active', @now);
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("tenant_id", tenantId.Value);
        command.Parameters.AddWithValue("property_id", propertyId.Value);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return propertyId;
    }
}

using System.Text.RegularExpressions;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;

/// <summary>
/// A table whose secret key (a SHA-256 hash) tells which tenant and property a not-yet-authenticated caller belongs to
/// (ADR-0022): the guest access token, the static room code. The owning module registers it and grants
/// <c>hos_platform</c> a column-level <c>SELECT</c> on exactly <c>(KeyColumn, tenant_id, property_id)</c> in a migration.
/// </summary>
public sealed record TenantLocatorTable(string Name, string Schema, string Table, string KeyColumn);

/// <summary>
/// Finds the tenant of a scanned guest secret before any tenant is known (ADR-0022) and enters it: the lookup runs as
/// <c>hos_platform</c> and reads only the key, <c>tenant_id</c> and <c>property_id</c> columns; everything after it — the
/// row itself, the stay, the verification — runs as <c>hos_app</c> under forced RLS in the located tenant.
/// </summary>
public interface ITenantLocator
{
    /// <summary>
    /// Looks <paramref name="keyHash"/> up in the locator table <paramref name="name"/>. When found, sets the scope's tenant
    /// context to that tenant and property and returns <see langword="true"/>. A scope that already has a tenant (a guest
    /// exchanging its device token while its JWT is still valid) gets <see langword="true"/> only when the key belongs to
    /// exactly that tenant and property; a key of anyone else is <see langword="false"/>, never a tenant switch.
    /// </summary>
    Task<bool> EnterAsync(string name, byte[] keyHash, CancellationToken cancellationToken);
}

public static partial class TenantLocatorServiceCollectionExtensions
{
    /// <summary>Registers a locator table (see <see cref="TenantLocatorTable"/>); the name is unique.</summary>
    public static IServiceCollection AddTenantLocator(this IServiceCollection services, TenantLocatorTable table)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(table);
        if (!Identifier().IsMatch(table.Schema) || !Identifier().IsMatch(table.Table) || !Identifier().IsMatch(table.KeyColumn))
        {
            throw new ArgumentException("Locator tables are plain snake_case identifiers.", nameof(table));
        }

        services.AddSingleton(table);
        services.TryAddScoped<ITenantLocator, PlatformTenantLocator>();
        return services;
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex Identifier();
}

internal sealed class PlatformTenantLocator(PlatformDataSource platform, TenantContext tenantContext, IEnumerable<TenantLocatorTable> tables) : ITenantLocator
{
    public async Task<bool> EnterAsync(string name, byte[] keyHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keyHash);
        var table = tables.SingleOrDefault(candidate => candidate.Name == name)
            ?? throw new InvalidOperationException($"No tenant locator '{name}' is registered.");
        // Identifiers were validated at registration; the key is a parameter.
        await using var command = platform.DataSource.CreateCommand(
            $"SELECT tenant_id, property_id FROM {table.Schema}.{table.Table} WHERE {table.KeyColumn} = @key LIMIT 2");
        command.Parameters.AddWithValue("key", keyHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var (tenant, property) = (reader.GetGuid(0), reader.GetGuid(1));
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            // A unique index makes this impossible; never guess between two tenants (fail closed).
            return false;
        }

        if (tenantContext.TenantId is { } current)
        {
            return current.Value == tenant && tenantContext.PropertyId?.Value == property;
        }

        tenantContext.Set(new TenantId(tenant), new PropertyId(property));
        return true;
    }
}

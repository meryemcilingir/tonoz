using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Platform.Contracts;
using HospitalityOS.Modules.Platform.Domain.Properties;
using HospitalityOS.Modules.Platform.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Platform.Features.PropertyRegistry;

/// <summary>
/// <see cref="IPropertyRegistry"/> over <c>platform.properties</c>. The tenant query filter (T1) and RLS (T2) restrict it
/// to the current tenant, so a property of another tenant is reported as absent.
/// </summary>
internal sealed class PropertyRegistry(PlatformDbContext db) : IPropertyRegistry
{
    public Task<bool> IsActivePropertyAsync(PropertyId propertyId, CancellationToken cancellationToken) =>
        db.Properties.AnyAsync(property => property.Id == propertyId && property.Status == PropertyStatus.Active, cancellationToken);

    public async Task<PropertyProfile?> GetProfileAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        // The accent colours are columns of platform.tenants outside the EF model (task 2.9); RLS limits both tables to the tenant.
        var row = await db.Database
            .SqlQuery<ProfileRow>($"""
                SELECT p.name AS "Name", t.accent_light AS "AccentLight", t.accent_dark AS "AccentDark"
                FROM platform.properties p JOIN platform.tenants t ON t.id = p.tenant_id
                WHERE p.id = {propertyId.Value} AND p.status = 'Active'
                """)
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : new PropertyProfile(propertyId, row.Name, row.AccentLight, row.AccentDark);
    }

    private sealed record ProfileRow(string Name, string? AccentLight, string? AccentDark);
}

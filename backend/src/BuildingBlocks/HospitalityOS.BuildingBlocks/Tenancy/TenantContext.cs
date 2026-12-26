namespace HospitalityOS.BuildingBlocks.Tenancy;

/// <summary>
/// Scoped <see cref="ITenantContext"/>. Set once per scope by infrastructure (tenant middleware, message consumer)
/// before any handler runs; a second <see cref="Set"/> throws, so a tenant can never change in the middle of a request.
/// </summary>
public sealed class TenantContext : ITenantContext
{
    public TenantId? TenantId { get; private set; }

    public PropertyId? PropertyId { get; private set; }

    public void Set(TenantId tenantId, PropertyId? propertyId)
    {
        if (TenantId is not null)
        {
            throw new InvalidOperationException("The tenant context is already set for this scope and cannot change.");
        }

        if (tenantId.Value == Guid.Empty || propertyId?.Value == Guid.Empty)
        {
            throw new ArgumentException("Tenant and property ids must not be empty.", nameof(tenantId));
        }

        TenantId = tenantId;
        PropertyId = propertyId;
        AmbientTenant.Set(tenantId);
    }
}

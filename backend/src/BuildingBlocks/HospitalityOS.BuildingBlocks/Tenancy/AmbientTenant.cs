namespace HospitalityOS.BuildingBlocks.Tenancy;

/// <summary>
/// The tenant of the current asynchronous flow, set together with the scope's <see cref="TenantContext"/>. Only the
/// clock reads it (<see cref="Time.TenantAwareClock"/>, task 3.11): a singleton cannot see a scoped context. Set in a
/// synchronous method, the value flows into everything the setter's caller awaits afterwards and ends with that caller's
/// asynchronous method, so one request's or job's tenant never reaches another flow.
/// </summary>
public static class AmbientTenant
{
    private static readonly AsyncLocal<TenantId?> _current = new();

    /// <summary>The tenant of the running flow, or <see langword="null"/> outside a tenant context.</summary>
    public static TenantId? Current => _current.Value;

    internal static void Set(TenantId tenantId) => _current.Value = tenantId;
}

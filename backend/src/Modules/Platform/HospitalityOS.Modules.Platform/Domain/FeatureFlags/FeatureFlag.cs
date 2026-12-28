using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Platform.Contracts;

namespace HospitalityOS.Modules.Platform.Domain.FeatureFlags;

/// <summary>Where a flag's value applies: the whole tenant (every hotel of the group) or one property.</summary>
internal enum FlagScope
{
    Tenant,
    Property,
}

/// <summary>
/// A flag's value for a tenant or a property (entities.md: FeatureFlag; task 5.9). No row = inherited (property → tenant →
/// the catalog default). Audited: who switched what, when.
/// </summary>
[Audited]
internal sealed class FeatureFlag
{
    private FeatureFlag()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public FlagScope Scope { get; private set; }

    /// <summary>The tenant's id for <see cref="FlagScope.Tenant"/>, the property's for <see cref="FlagScope.Property"/>.</summary>
    public Guid ScopeId { get; private set; }

    public string Key { get; private set; } = string.Empty;

    public bool Value { get; private set; }

    public UserId? UpdatedBy { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static FeatureFlag Create(TenantId tenantId, FlagScope scope, Guid scopeId, string key, bool value, UserId? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        Scope = scope,
        ScopeId = scopeId,
        Key = key,
        Value = value,
        UpdatedBy = by,
        UpdatedAt = now,
    };

    public void Set(bool value, UserId? by, DateTimeOffset now)
    {
        Value = value;
        UpdatedBy = by;
        UpdatedAt = now;
    }
}

/// <summary>The flags that exist (a flag is code: its key, default and meaning).</summary>
internal static class FeatureFlagCatalog
{
    public static readonly IReadOnlyDictionary<string, bool> Defaults = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        [FeatureFlagKeys.Automations] = true,
        [FeatureFlagKeys.HousekeepingSmartOrder] = true,
    };
}

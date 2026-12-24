using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Platform.Contracts;

/// <summary>
/// Synchronous query of the property registry for other modules (modules.md §3: Identity, FrontDesk → Platform). Runs inside the
/// caller's unit of work and tenant context, so it only ever sees properties of the current tenant.
/// </summary>
public interface IPropertyRegistry
{
    /// <summary>The property exists in the current tenant and is active.</summary>
    Task<bool> IsActivePropertyAsync(PropertyId propertyId, CancellationToken cancellationToken);

    /// <summary>
    /// The active property's name and its tenant's accent colours (<c>#RRGGBB</c>, light and dark theme), or
    /// <see langword="null"/>: what a guest sees of the hotel (task 3.2).
    /// </summary>
    Task<PropertyProfile?> GetProfileAsync(PropertyId propertyId, CancellationToken cancellationToken);
}

/// <summary>A property as its guests see it: the name and the hotel's accent colours (null: the product default).</summary>
public sealed record PropertyProfile(PropertyId Id, string Name, string? AccentLight, string? AccentDark);

namespace HospitalityOS.Modules.Platform.Contracts;

/// <summary>The feature flags of v0.4 (task 5.9, entities.md: FeatureFlag): keys other modules ask for.</summary>
public static class FeatureFlagKeys
{
    /// <summary>Automation rules run (ADR-0035) — a switch to stop every rule of a hotel or a group at once. Default on.</summary>
    public const string Automations = "automations";

    /// <summary>Housekeeping orders tasks by the full H5 score (task 5.8: room type demand, age). Default on; off = the v0.3 order.</summary>
    public const string HousekeepingSmartOrder = "housekeeping.smart-order";
}

/// <summary>
/// Whether a feature is on for the current property (modules.md §3: Automation, Housekeeping → Platform, query): the
/// property's value, else the tenant's, else the flag's default. Runs in the caller's unit of work and tenant context.
/// </summary>
public interface IFeatureFlags
{
    Task<bool> IsEnabledAsync(string key, CancellationToken cancellationToken);
}

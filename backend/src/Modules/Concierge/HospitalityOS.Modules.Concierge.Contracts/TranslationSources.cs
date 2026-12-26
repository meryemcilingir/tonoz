namespace HospitalityOS.Modules.Concierge.Contracts;

/// <summary>Where a translated text comes from (task 3.6, ADR-0030). v0.2: guest requests only.</summary>
public static class TranslationSources
{
    /// <summary>The text of a guest request from the guest app (GuestServices).</summary>
    public const string ServiceRequest = "service-request";
}

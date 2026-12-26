namespace HospitalityOS.Modules.GuestServices.Contracts;

/// <summary>
/// GuestServices' synchronous surface for the Concierge, the orchestrator that translates guest texts (task 3.6,
/// ADR-0030; modules.md §3: Concierge → GuestServices). A query for the text and one idempotent command for the outcome.
/// </summary>
public interface IGuestServicesApi
{
    /// <summary>
    /// The guest's own words of a request from the guest app, the language they wrote in and the staff's language (the
    /// property's default language); <see langword="null"/> for a staff request, a request without text or an unknown id.
    /// </summary>
    Task<GuestRequestText?> GetGuestTextAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>Records how the request's text was translated — once: a second call for the same request changes nothing.</summary>
    Task RecordTranslationAsync(Guid requestId, RequestTranslation translation, CancellationToken cancellationToken);
}

/// <summary>A guest's text for translation. Personal data: never logged, never put on an event.</summary>
public sealed record GuestRequestText(Guid RequestId, Guid StayId, string Text, string Language, string StaffLanguage);

/// <summary>What became of a guest's text (ADR-0030).</summary>
public enum TranslationStatus
{
    /// <summary>Translated into the staff's language (<see cref="RequestTranslation.Text"/>).</summary>
    Translated,

    /// <summary>The guest has not allowed AI processing: the text was never sent to any provider (owner, 2026-12-24).</summary>
    NotAllowed,

    /// <summary>The provider failed or timed out every time: staff read the original.</summary>
    Unavailable,
}

/// <summary>The outcome of a translation; <paramref name="Simulated"/>: made by the simulated provider, not a model.</summary>
public sealed record RequestTranslation(TranslationStatus Status, string? Text, string? Language, bool Simulated);

using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.GuestServices.Contracts;

/// <summary>
/// What the Concierge may do for a guest after the guest confirmed it in the chat (task 4.2, ADR-0033; modules.md §2:
/// Concierge → GuestServices, orchestrator commands). The stay comes from the guest's session (A1). Each call is GuestServices'
/// own command — validation, the stay's request limit (S7), routing (S6) and SLA (S1) — in its own unit of work: call it
/// outside one, in a scope whose idempotency key the caller set (A4).
/// </summary>
public interface IGuestServicesConcierge
{
    /// <summary>
    /// A request for the stay's room on the channel <c>Concierge</c>. <paramref name="category"/>: a guest category
    /// (<c>Towels</c>, <c>Amenities</c>, <c>Cleaning</c>, <c>MaintenanceIssue</c>, <c>Other</c>) or <see cref="ConciergeCategories"/>.
    /// Fails with <c>guest-services.too_many_requests</c> when the stay's limit is reached.
    /// </summary>
    Task<Result<ConciergeRequestCreated>> CreateRequestAsync(Guid stayId, string category, string? description, string language, CancellationToken cancellationToken);

    /// <summary>The privacy of the stay's room: <c>DoNotDisturb</c>, <c>MakeUpRoom</c> or <c>None</c> (H4 reactions as from the guest app).</summary>
    Task<Result<string>> SetPrivacyAsync(Guid stayId, string state, CancellationToken cancellationToken);
}

/// <summary>Request categories only the concierge creates (task 4.2): both go to the front office.</summary>
public static class ConciergeCategories
{
    public const string Reception = "Reception";
    public const string LateCheckOut = "LateCheckOut";
}

/// <summary>The created request: id, category, when it is due (S1) and the department it went to (S6).</summary>
public sealed record ConciergeRequestCreated(Guid RequestId, string Category, DateTimeOffset DueAt, string Department);

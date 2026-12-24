using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Guests.Contracts;

/// <summary>
/// The booker of a new reservation, as Reservations hands it to Guests in the booking transaction (ADR-0025). Personal
/// data: never logged, never put on an event.
/// </summary>
public sealed record BookerDetails(Guid ReservationId, PropertyId PropertyId, string FirstName, string LastName, string? Email, string? Phone, string Language, int VipLevel)
{
    public override string ToString() => $"BookerDetails {{ ReservationId = {ReservationId} }}";
}

/// <summary>Guests' synchronous surface (modules.md §3: Reservations → Guests, ADR-0025).</summary>
public interface IGuestsApi
{
    /// <summary>
    /// Links the booker of a reservation to a guest profile <b>in the caller's transaction</b>: an existing profile when the
    /// normalised e-mail <b>and</b> last name match, otherwise a new one (flagged as a possible duplicate when only the
    /// e-mail matches). Returns the profile's id.
    /// </summary>
    Task<Guid> LinkBookerAsync(BookerDetails booker, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the guest of <paramref name="stayId"/> allowed AI processing (latest decision; none = no, opt-in). Translation
    /// (3.6) and the concierge must not send the guest's texts to an AI provider without it (owner, 2026-12-24).
    /// </summary>
    Task<bool> AllowsAiProcessingAsync(Guid stayId, CancellationToken cancellationToken);
}

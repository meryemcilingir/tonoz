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

    /// <summary>
    /// The personal data of the guest of <paramref name="stayId"/> that the Concierge must <b>remove</b> before an AI provider
    /// sees the guest's words (A6, task 4.3): first and last name, e-mail and phone. Never shown, logged or sent; an unknown
    /// or erased guest has none.
    /// </summary>
    Task<GuestRedactionTerms> GetRedactionTermsAsync(Guid stayId, CancellationToken cancellationToken);

    /// <summary>
    /// The food-tagged allergies and dietary needs of the booker of <paramref name="reservationId"/> — the guest of the stay
    /// (task 3.4: snapshotted onto a
    /// room-service order for the kitchen ticket, matched against menu allergens for the guest's warning). An unknown or erased
    /// guest has none. Modules.md §3: Dining → Guests.
    /// </summary>
    Task<FoodNeeds> GetFoodNeedsAsync(Guid reservationId, CancellationToken cancellationToken);
}

/// <summary>
/// A food allergy as the kitchen must see it (task 3.4, ADR-0027): the allergen code (one of the 14 EU codes or
/// <c>Other</c>; <see langword="null"/> for a record made before 3.4) and always the full text. <paramref name="HintCode"/>
/// is a code recognised from the text of an uncoded record — a hint, never a statement that anything is safe.
/// </summary>
public sealed record FoodAllergy(string? Allergen, string Text, string? HintCode);

/// <summary>Values to redact (A6): never logged — <see cref="ToString"/> shows only how many there are.</summary>
public sealed record GuestRedactionTerms(IReadOnlyList<string> Terms)
{
    public static readonly GuestRedactionTerms None = new([]);

    public override string ToString() => $"GuestRedactionTerms {{ Count = {Terms.Count} }}";
}

/// <summary>The food-related needs of a stay's guest: food-tagged allergies and dietary needs. Health data: never logged.</summary>
public sealed record FoodNeeds(IReadOnlyList<FoodAllergy> Allergies, IReadOnlyList<string> Dietary)
{
    public static readonly FoodNeeds None = new([], []);

    public override string ToString() => $"FoodNeeds {{ Allergies = {Allergies.Count}, Dietary = {Dietary.Count} }}";
}

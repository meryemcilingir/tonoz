using HospitalityOS.BuildingBlocks.Food;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Guests.Domain;

/// <summary>
/// A guest profile (entities.md, task 3.7): who stayed, how to reach them, what they prefer. Tenant-scoped (forced RLS).
/// Created from a booking's booker (ADR-0025): linked to an existing profile only when the normalised e-mail and last
/// name both match; a new profile whose e-mail belongs to another profile is flagged as a possible duplicate
/// (travel agents, assistants and OTA relay addresses book many guests with one e-mail).
/// </summary>
internal sealed class GuestProfile
{
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int PhoneMaxLength = 32;
    public const int LanguageMaxLength = 8;

    private GuestProfile()
    {
        FirstName = string.Empty;
        LastName = string.Empty;
        NormalizedLastName = string.Empty;
        Language = "en";
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public string FirstName { get; private set; }

    public string LastName { get; private set; }

    /// <summary>Accent- and case-insensitive last name, for matching only.</summary>
    public string NormalizedLastName { get; private set; }

    public string? Email { get; private set; }

    public string? NormalizedEmail { get; private set; }

    public string? Phone { get; private set; }

    public string Language { get; private set; }

    public int VipLevel { get; private set; }

    /// <summary>Another profile with the same e-mail but a different last name: a manual merge may follow (later).</summary>
    public Guid? PossibleDuplicateOf { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? ErasedAt { get; private set; }

    public bool IsErased => ErasedAt is not null;

    public static GuestProfile Create(TenantId tenantId, string firstName, string lastName, string? email, string? phone, string language, int vipLevel, Guid? possibleDuplicateOf, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        FirstName = firstName.Trim(),
        LastName = lastName.Trim(),
        NormalizedLastName = NormalizeName(lastName),
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
        NormalizedEmail = NormalizeEmail(email),
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
        Language = language,
        VipLevel = vipLevel,
        PossibleDuplicateOf = possibleDuplicateOf,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>A later booking of the same guest refreshes contact data and VIP level (never blanks them).</summary>
    public void Refresh(string? phone, string language, int vipLevel, DateTimeOffset now)
    {
        Phone = string.IsNullOrWhiteSpace(phone) ? Phone : phone.Trim();
        Language = language;
        VipLevel = Math.Max(VipLevel, vipLevel);
        UpdatedAt = now;
    }

    /// <summary>GDPR erasure: names and contact data are gone; the row stays so the history's ids keep their meaning.</summary>
    public void Erase(DateTimeOffset now)
    {
        FirstName = "Erased";
        LastName = "guest";
        NormalizedLastName = string.Empty;
        Email = null;
        NormalizedEmail = null;
        Phone = null;
        PossibleDuplicateOf = null;
        ErasedAt = now;
        UpdatedAt = now;
    }

    public static string? NormalizeEmail(string? email) => string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToUpperInvariant();

    /// <summary>Letters and digits without accents, upper case ("Çelik-Öztürk" = "celik ozturk"); "ı" is "i", "ß" is "ss".</summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var decomposed = name.Replace('ı', 'i').Replace("ß", "ss", StringComparison.Ordinal).Normalize(System.Text.NormalizationForm.FormD);
        var builder = new System.Text.StringBuilder(decomposed.Length);
        foreach (var character in decomposed.Where(char.IsLetterOrDigit))
        {
            builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }
}

/// <summary>Which reservation belongs to which guest (written when the booking links its booker, ADR-0025).</summary>
internal sealed class GuestReservation
{
    private GuestReservation()
    {
    }

    public TenantId TenantId { get; private set; }

    public Guid ReservationId { get; private set; }

    public Guid GuestId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public DateTimeOffset LinkedAt { get; private set; }

    public static GuestReservation Link(TenantId tenantId, Guid reservationId, Guid guestId, PropertyId propertyId, DateTimeOffset now) => new()
    {
        TenantId = tenantId,
        ReservationId = reservationId,
        GuestId = guestId,
        PropertyId = propertyId,
        LinkedAt = now,
    };
}

internal enum StayHistoryKind
{
    Booked,
    Cancelled,
    CheckedIn,
    CheckedOut,
}

/// <summary>One step of a guest's stay history, from the bookings and stays of their reservations (events).</summary>
internal sealed class StayHistoryEntry
{
    private StayHistoryEntry()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid GuestId { get; private set; }

    public Guid ReservationId { get; private set; }

    public Guid? StayId { get; private set; }

    public StayHistoryKind Kind { get; private set; }

    /// <summary>Arrival (booked), the business date (check-in, check-out) or null (cancelled).</summary>
    public DateOnly? Date { get; private set; }

    public DateOnly? Departure { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static StayHistoryEntry Record(TenantId tenantId, PropertyId propertyId, Guid guestId, Guid reservationId, Guid? stayId, StayHistoryKind kind, DateOnly? date, DateOnly? departure, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        GuestId = guestId,
        ReservationId = reservationId,
        StayId = stayId,
        Kind = kind,
        Date = date,
        Departure = departure,
        OccurredAt = now,
    };
}

internal enum PreferenceCategory
{
    Pillow,
    RoomLocation,

    /// <summary>Tagged <see cref="AllergyTag.Food"/> or <see cref="AllergyTag.Room"/> (owner, 2026-12-24).</summary>
    Allergy,
    Dietary,

    /// <summary>A free note for one department (<see cref="GuestPreference.Department"/>).</summary>
    Note,
}

/// <summary>Food allergies concern the kitchen and service; room allergies (feathers, fragrance, cleaning chemicals, latex) housekeeping.</summary>
internal enum AllergyTag
{
    Food,
    Room,
}

/// <summary>Who may see a piece of guest data (matrix note 7).</summary>
internal enum GuestDepartment
{
    FrontOffice,
    Housekeeping,
    FoodAndBeverage,
}

internal enum DataSource
{
    Staff,
    Guest,
}

/// <summary>A preference of a guest; the department that sees it follows from category and tag (<see cref="GuestDataAudience"/>).</summary>
internal sealed class GuestPreference
{
    public const int ValueMaxLength = 200;

    private GuestPreference()
    {
        Value = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid GuestId { get; private set; }

    public PreferenceCategory Category { get; private set; }

    public AllergyTag? AllergyTag { get; private set; }

    /// <summary>
    /// A food allergy's allergen (task 3.4, ADR-0027): one of the 14 EU codes or <c>Other</c> (kiwi), always with its text in
    /// <see cref="Value"/>. Null for room allergies and for food allergies recorded before 3.4.
    /// </summary>
    public string? Allergen { get; private set; }

    /// <summary>Only for <see cref="PreferenceCategory.Note"/>: the department the note is for.</summary>
    public GuestDepartment? Department { get; private set; }

    public string Value { get; private set; }

    public DataSource Source { get; private set; }

    public UserId? RecordedBy { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static GuestPreference Record(TenantId tenantId, Guid guestId, PreferenceCategory category, AllergyTag? allergyTag, GuestDepartment? department, string value, DataSource source, UserId? by, DateTimeOffset now, string? allergen = null) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        GuestId = guestId,
        Category = category,
        AllergyTag = category == PreferenceCategory.Allergy ? allergyTag : null,
        Allergen = category == PreferenceCategory.Allergy && allergyTag == Domain.AllergyTag.Food ? allergen ?? EuAllergens.Other : null,
        Department = category == PreferenceCategory.Note ? department : null,
        Value = value.Trim(),
        Source = source,
        RecordedBy = by,
        RecordedAt = now,
    };
}

internal enum ConsentType
{
    Marketing,
    ProfileStorage,

    /// <summary>Without it, the guest's texts never go to an AI provider (translation 3.6, concierge 4.x).</summary>
    AiProcessing,
}

/// <summary>
/// One consent decision, append-only: the latest entry per type wins; without any entry a consent is not given (opt-in,
/// owner 2026-12-24). The source (staff on the guest's word, or the guest in the app), who and when are kept.
/// </summary>
/// <remarks>
/// "Latest" is the highest <see cref="Sequence"/>, a monotonic database identity assigned on insert (owner, 2026-12-26,
/// rule GU4): two decisions recorded at the same instant still have a strict order, the history lists them in it, and
/// a decision committed later with a lower number never replaces the one already shown. <see cref="RecordedAt"/> is
/// what the guest or reception is told, never the order.
/// </remarks>
internal sealed class GuestConsent
{
    private GuestConsent()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public Guid GuestId { get; private set; }

    public ConsentType Type { get; private set; }

    public bool Granted { get; private set; }

    public DataSource Source { get; private set; }

    public UserId? RecordedBy { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>Order of the decisions (database identity, <c>GENERATED ALWAYS</c>); never set by the code.</summary>
    public long Sequence { get; private set; }

    public static GuestConsent Record(TenantId tenantId, Guid guestId, ConsentType type, bool granted, DataSource source, UserId? by, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        GuestId = guestId,
        Type = type,
        Granted = granted,
        Source = source,
        RecordedBy = by,
        RecordedAt = now,
    };
}

/// <summary>
/// Matrix note 7 in one place (owner, 2026-12-24): which department each role works for, and which department each
/// preference concerns. Front office (and management) see the whole profile; housekeeping only pillow, room location,
/// room allergies and housekeeping notes; food and beverage only food allergies, dietary needs and F&amp;B notes. Neither
/// sees contact data or consents. Tested (<c>GuestAudienceTests</c>, <c>GuestViewTests</c>).
/// </summary>
internal static class GuestDataAudience
{
    private static readonly Dictionary<string, GuestDepartment> _roles = new(StringComparer.Ordinal)
    {
        ["OW"] = GuestDepartment.FrontOffice,
        ["GM"] = GuestDepartment.FrontOffice,
        ["FDM"] = GuestDepartment.FrontOffice,
        ["REC"] = GuestDepartment.FrontOffice,
        ["HKS"] = GuestDepartment.Housekeeping,
        ["HK"] = GuestDepartment.Housekeeping,
        ["FBM"] = GuestDepartment.FoodAndBeverage,
        ["SRV"] = GuestDepartment.FoodAndBeverage,
    };

    /// <summary>The departments a caller with <paramref name="roleCodes"/> (at the property) sees guest data for.</summary>
    public static IReadOnlySet<GuestDepartment> DepartmentsOf(IEnumerable<string> roleCodes) =>
        roleCodes.Where(_roles.ContainsKey).Select(code => _roles[code]).ToHashSet();

    /// <summary>The department a preference concerns.</summary>
    public static GuestDepartment DepartmentOf(GuestPreference preference)
    {
        ArgumentNullException.ThrowIfNull(preference);
        return preference.Category switch
        {
            PreferenceCategory.Pillow or PreferenceCategory.RoomLocation => GuestDepartment.Housekeeping,
            PreferenceCategory.Allergy when preference.AllergyTag == AllergyTag.Room => GuestDepartment.Housekeeping,
            PreferenceCategory.Allergy or PreferenceCategory.Dietary => GuestDepartment.FoodAndBeverage,
            _ => preference.Department ?? GuestDepartment.FrontOffice,
        };
    }

    /// <summary>Whether <paramref name="departments"/> may see <paramref name="preference"/>; front office sees everything.</summary>
    public static bool MaySee(IReadOnlySet<GuestDepartment> departments, GuestPreference preference) =>
        departments.Contains(GuestDepartment.FrontOffice) || departments.Contains(DepartmentOf(preference));

    /// <summary>Contact data, consents and the full history: front office only.</summary>
    public static bool SeesFullProfile(IReadOnlySet<GuestDepartment> departments) => departments.Contains(GuestDepartment.FrontOffice);
}

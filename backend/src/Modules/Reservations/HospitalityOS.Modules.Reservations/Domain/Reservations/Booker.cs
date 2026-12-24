namespace HospitalityOS.Modules.Reservations.Domain.Reservations;

/// <summary>
/// The person who booked, stored on the reservation (owner decision 2026-12-13: v0.1 "basic profile on reservation";
/// no Guests module yet). <b>Personal data</b>: never logged, never in events, never audited; erasure and retention
/// (task 6.3) must anonymise it. When the Guests module exists it creates a profile from <c>reservation-created</c> and
/// <c>BookerGuestId</c> links it.
/// </summary>
internal sealed record Booker(string FirstName, string LastName, string? Email, string? Phone, string Language, int VipLevel)
{
    public const int NameMaxLength = 100;
    public const int EmailMaxLength = 254;
    public const int PhoneMaxLength = 32;
    public const int LanguageMaxLength = 8;
    public const int MaxVipLevel = 3;

    /// <summary>
    /// A name for comparison only (guest verification, ADR-0022): letters and digits of the name without accents, upper
    /// case — "Çelik-Öztürk" and "celik ozturk" compare equal; "ı" counts as "i" and "ß" as "ss".
    /// </summary>
    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > NameMaxLength * 2)
        {
            return string.Empty;
        }

        var decomposed = name.Replace('ı', 'i').Replace("ß", "ss", StringComparison.Ordinal).Normalize(System.Text.NormalizationForm.FormD);
        var builder = new System.Text.StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    public static Booker Create(string firstName, string lastName, string? email, string? phone, string language, int vipLevel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(firstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(lastName);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        if (vipLevel is < 0 or > MaxVipLevel || firstName.Trim().Length > NameMaxLength || lastName.Trim().Length > NameMaxLength)
        {
            throw new ArgumentException("Invalid booker.", nameof(firstName));
        }

        return new Booker(
            firstName.Trim(),
            lastName.Trim(),
            string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
            string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            language.Trim().ToLowerInvariant(),
            vipLevel);
    }
}

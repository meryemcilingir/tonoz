using System.ComponentModel.DataAnnotations;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Security;

/// <summary>
/// Access and refresh token settings (section <c>Auth:Jwt</c>). The signing key is a secret: environment variable
/// <c>Auth__Jwt__SigningKey</c> or user-secrets, never committed (.env.example: <c>HOS_JWT_SIGNING_KEY</c>).
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Auth:Jwt";

    /// <summary>The HMAC key must have at least 256 bits for HS256.</summary>
    public const int MinimumKeyBytes = 32;

    [Required]
    public string Issuer { get; set; } = "hospitality-os";

    [Required]
    public string Audience { get; set; } = "hospitality-os";

    /// <summary>
    /// Audience of guest JWTs (ADR-0022): derived from <see cref="Audience"/>, never equal to it, so the staff scheme
    /// rejects every guest token and the guest scheme every staff token.
    /// </summary>
    public string GuestAudience => Audience + "-guest";

    /// <summary>Base64 of at least <see cref="MinimumKeyBytes"/> random bytes.</summary>
    [Required]
    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Access token lifetime (security-and-authorization.md §1: 15 minutes).</summary>
    [Range(typeof(TimeSpan), "00:01:00", "01:00:00")]
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Refresh token lifetime; each rotation issues a token with a fresh lifetime (7 days).</summary>
    [Range(typeof(TimeSpan), "01:00:00", "30.00:00:00")]
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>The decoded signing key; throws when it is not valid base64 or too short.</summary>
    public byte[] SigningKeyBytes()
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(SigningKey);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"{SectionName}:SigningKey is not valid base64.", exception);
        }

        return key.Length >= MinimumKeyBytes
            ? key
            : throw new InvalidOperationException($"{SectionName}:SigningKey must decode to at least {MinimumKeyBytes} bytes.");
    }
}

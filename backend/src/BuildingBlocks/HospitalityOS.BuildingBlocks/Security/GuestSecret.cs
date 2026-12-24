using System.Security.Cryptography;
using System.Text;

namespace HospitalityOS.BuildingBlocks.Security;

/// <summary>
/// Guest secrets (ADR-0022): guest access tokens and static room codes. Random bytes as base64url, never derived from
/// anything; the database keeps only <see cref="Hash"/>, so a stored value can never be used to open anything.
/// </summary>
public static class GuestSecret
{
    /// <summary>Guest access tokens: 256 random bits.</summary>
    public const int AccessTokenBytes = 32;

    /// <summary>Longest secret text accepted from a client (base64url of 32 bytes is 43 characters).</summary>
    public const int MaxLength = 64;

    /// <summary>A new secret of <paramref name="bytes"/> random bytes as base64url without padding.</summary>
    public static string New(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bytes, 16);
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>SHA-256 of the secret's UTF-8 text: what is stored and looked up.</summary>
    public static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret ?? string.Empty));
}

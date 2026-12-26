using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Storage;

/// <summary>
/// T5: <c>/api/files?key=…&amp;exp=…&amp;sig=…</c> — HMAC-SHA256 over the key and the expiry (Unix seconds). The HMAC key is
/// derived from the access-token signing key with HKDF (its own purpose label), so there is no second secret to deploy and
/// a URL signature can never be used as a token signature or the other way round. Changing the key, the expiry or any
/// character of the path breaks the signature; an expired URL is refused even with a valid signature.
/// </summary>
public sealed class FileUrlSigner(IOptions<JwtOptions> jwt, IOptions<StorageOptions> storage, PlatformClock clock) : IFileUrlSigner
{
    private static readonly byte[] _purpose = Encoding.ASCII.GetBytes("hos.file-urls.v1");
    private readonly byte[] _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, jwt.Value.SigningKeyBytes(), 32, info: _purpose);

    public string SignedUrl(FileKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var expires = clock.UtcNow.Add(storage.Value.UrlLifetime).ToUnixTimeSeconds();
        return $"/api/files?key={Uri.EscapeDataString(key.Value)}&exp={expires.ToString(CultureInfo.InvariantCulture)}&sig={Signature(key.Value, expires)}";
    }

    /// <summary>The key when the signature matches and the URL has not expired; otherwise <see langword="null"/>.</summary>
    public FileKey? Verify(string? key, string? expires, string? signature)
    {
        if (FileKey.TryParse(key) is not { } parsed
            || !long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var expiry)
            || string.IsNullOrEmpty(signature))
        {
            return null;
        }

        var expected = Encoding.ASCII.GetBytes(Signature(parsed.Value, expiry));
        var given = Encoding.ASCII.GetBytes(signature);
        if (!CryptographicOperations.FixedTimeEquals(expected, given))
        {
            return null;
        }

        return clock.UtcNow.ToUnixTimeSeconds() <= expiry ? parsed : null;
    }

    private string Signature(string key, long expires) =>
        WebEncoders.Base64UrlEncode(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{key}\n{expires.ToString(CultureInfo.InvariantCulture)}")));
}

using System.Security.Claims;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Security;

/// <summary>
/// The guest surface (ADR-0022): which paths belong to it, the guest JWT's scheme and claims. Authentication is chosen by
/// path — <see cref="IsGuestPath"/> accepts only the guest scheme, every other path only the staff scheme — so a guest
/// token is worthless on a staff endpoint and a staff token on a guest endpoint.
/// </summary>
public static class GuestAuthentication
{
    /// <summary>Authentication scheme of guest JWTs.</summary>
    public const string Scheme = "Guest";

    /// <summary>REST endpoints of guests.</summary>
    public const string ApiPathPrefix = "/api/guest";

    /// <summary>The guest realtime hub (stay groups, later tasks).</summary>
    public const string HubPath = "/hubs/guest";

    /// <summary>Claim <c>typ</c> with value <see cref="GuestType"/>: a guest JWT. Staff tokens never carry it.</summary>
    public const string TypeClaim = "typ";

    public const string GuestType = "guest";

    /// <summary>The guest access token (row id) the JWT was exchanged for.</summary>
    public const string AccessTokenClaim = "gat";

    /// <summary>The stay of the guest.</summary>
    public const string StayClaim = "stay";

    /// <summary>Whether <paramref name="path"/> belongs to the guest surface.</summary>
    public static bool IsGuestPath(PathString path) =>
        path.StartsWithSegments(ApiPathPrefix, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(HubPath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A signed guest JWT and when it expires.</summary>
public sealed record IssuedGuestToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues guest JWTs (HS256, <see cref="JwtOptions.AccessTokenLifetime"/>, audience <see cref="JwtOptions.GuestAudience"/>)
/// with <c>typ</c>, <c>gat</c>, <c>stay</c>, <c>tid</c>, <c>pid</c> and <c>jti</c> — never a <c>sub</c>. Only the module that
/// owns guest access calls it, after it verified the guest's secret inside the tenant (ADR-0022).
/// </summary>
public sealed class GuestTokenIssuer(IOptions<JwtOptions> options, PlatformClock clock)
{
    private static readonly JsonWebTokenHandler _handler = new();

    public IssuedGuestToken Issue(TenantId tenantId, PropertyId propertyId, Guid stayId, Guid accessTokenId)
    {
        var jwt = options.Value;
        var now = clock.UtcNow;
        var expiresAt = now + jwt.AccessTokenLifetime;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.GuestAudience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [GuestAuthentication.TypeClaim] = GuestAuthentication.GuestType,
                [GuestAuthentication.AccessTokenClaim] = accessTokenId.ToString(),
                [GuestAuthentication.StayClaim] = stayId.ToString(),
                [TenantClaimTypes.TenantId] = tenantId.ToString(),
                [TenantClaimTypes.PropertyId] = propertyId.ToString(),
                [AuthClaimTypes.TokenId] = Guid.CreateVersion7(now).ToString(),
            },
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwt.SigningKeyBytes()), JwtAuthenticationSetup.SigningAlgorithm),
        };

        return new IssuedGuestToken(_handler.CreateToken(descriptor), expiresAt);
    }
}

/// <summary><see cref="ICurrentGuest"/> from the request's principal: only a principal with <c>typ=guest</c> is a guest.</summary>
internal sealed class HttpCurrentGuest(IHttpContextAccessor httpContextAccessor, ScopePrincipal scopePrincipal) : ICurrentGuest
{
    private ClaimsPrincipal? Guest =>
        (scopePrincipal.Principal ?? httpContextAccessor.HttpContext?.User) is { Identity.IsAuthenticated: true } user
        && user.FindAll(GuestAuthentication.TypeClaim).ToList() is [{ Value: GuestAuthentication.GuestType }]
            ? user
            : null;

    public Guid? AccessTokenId => ReadId(GuestAuthentication.AccessTokenClaim);

    public Guid? StayId => ReadId(GuestAuthentication.StayClaim);

    private Guid? ReadId(string claimType)
    {
        var claims = Guest?.FindAll(claimType).ToList();
        return claims is [var claim] && Guid.TryParse(claim.Value, out var id) && id != Guid.Empty ? id : null;
    }
}

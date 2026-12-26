using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Domain.Sessions;
using HospitalityOS.Modules.Identity.Domain.Users;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HospitalityOS.Modules.Identity.Infrastructure.Tokens;

/// <summary>A signed access token and when it expires.</summary>
internal sealed record IssuedAccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues staff access tokens (HS256, <see cref="JwtOptions.AccessTokenLifetime"/>) with <c>sub</c>, <c>sid</c>, and the
/// session's selected <c>tid</c>/<c>pid</c>; <c>platform</c> for platform administrators. Never permissions.
/// </summary>
internal sealed class AccessTokenIssuer(IOptions<JwtOptions> options, PlatformClock clock)
{
    private static readonly JsonWebTokenHandler _handler = new();

    public IssuedAccessToken Issue(User user, UserSession session)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(session);

        var jwt = options.Value;
        var now = clock.UtcNow;
        var expiresAt = now + jwt.AccessTokenLifetime;

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [AuthClaimTypes.Subject] = user.Id.ToString(),
            [AuthClaimTypes.Session] = session.Id.ToString(),
            [AuthClaimTypes.TokenId] = Guid.CreateVersion7(now).ToString(),
        };
        if (session.SelectedTenantId is { } tenantId)
        {
            claims[TenantClaimTypes.TenantId] = tenantId.ToString();
        }

        if (session.SelectedPropertyId is { } propertyId)
        {
            claims[TenantClaimTypes.PropertyId] = propertyId.ToString();
        }

        if (user.IsPlatformAdmin)
        {
            claims[AuthClaimTypes.PlatformAdmin] = "true";
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Claims = claims,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwt.SigningKeyBytes()), JwtAuthenticationSetup.SigningAlgorithm),
        };

        return new IssuedAccessToken(_handler.CreateToken(descriptor), expiresAt);
    }
}

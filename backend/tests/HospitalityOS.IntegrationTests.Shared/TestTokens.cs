using System.Net.Http.Headers;
using System.Security.Claims;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace HospitalityOS.IntegrationTests;

/// <summary>
/// Access tokens signed with the API's own key, for tests that need a caller with given claims without a database user
/// (tenant context, malformed claims). They pass the real JWT bearer validation; claim values are not checked, so
/// tests can send malformed or duplicated claims too. Sign-in flows use the real session endpoints instead.
/// </summary>
public static class TestTokens
{
    private static readonly JsonWebTokenHandler _handler = new();

    /// <summary>HTTPS base address: the refresh cookie is <c>Secure</c> and a cookie container only returns it over HTTPS.</summary>
    public static readonly Uri BaseAddress = new("https://localhost");

    /// <summary>A token for <paramref name="claims"/> plus a random <c>sub</c> unless one is given, issued at the API's now.</summary>
    public static string Issue(ApiFactory api, params (string Type, string Value)[] claims) => IssueAt(api, NowOf(api), claims);

    /// <summary>Like <see cref="Issue"/>, issued at <paramref name="issuedAt"/> (for an API on a virtual clock).</summary>
    public static string IssueAt(ApiFactory api, DateTimeOffset issuedAt, params (string Type, string Value)[] claims)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(claims);
        var jwt = api.Services.GetRequiredService<IOptions<JwtOptions>>().Value;

        var all = claims.Select(claim => new Claim(claim.Type, claim.Value)).ToList();
        if (all.All(claim => claim.Type != AuthClaimTypes.Subject))
        {
            all.Add(new Claim(AuthClaimTypes.Subject, Guid.CreateVersion7().ToString()));
        }

        var now = issuedAt.UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Subject = new ClaimsIdentity(all),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwt.SigningKeyBytes()), JwtAuthenticationSetup.SigningAlgorithm),
        });
    }

    /// <summary>
    /// A guest JWT (ADR-0022) for the given tenant, property, stay and guest access token id, signed with the API's key —
    /// for break attempts that pair claims no exchange would ever issue.
    /// </summary>
    public static string IssueGuest(ApiFactory api, Guid tenantId, Guid propertyId, Guid stayId, Guid accessTokenId)
    {
        ArgumentNullException.ThrowIfNull(api);
        var jwt = api.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var now = NowOf(api).UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.GuestAudience,
            Claims = new Dictionary<string, object>
            {
                [GuestAuthentication.TypeClaim] = GuestAuthentication.GuestType,
                [GuestAuthentication.AccessTokenClaim] = accessTokenId.ToString(),
                [GuestAuthentication.StayClaim] = stayId.ToString(),
                [TenantClaimTypes.TenantId] = tenantId.ToString(),
                [TenantClaimTypes.PropertyId] = propertyId.ToString(),
            },
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwt.SigningKeyBytes()), JwtAuthenticationSetup.SigningAlgorithm),
        });
    }

    /// <summary>A client over HTTPS with cookie handling, without credentials.</summary>
    public static HttpClient CreateHttpsClient(this ApiFactory api)
    {
        ArgumentNullException.ThrowIfNull(api);
        return api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = BaseAddress, HandleCookies = true });
    }

    /// <summary>A client authenticated as a staff user of the tenant (and property), with a random user id.</summary>
    public static HttpClient CreateClientAsTenant(this ApiFactory api, TenantId tenantId, PropertyId? propertyId = null)
    {
        var claims = new List<(string, string)> { (TenantClaimTypes.TenantId, tenantId.ToString()) };
        if (propertyId is { } property)
        {
            claims.Add((TenantClaimTypes.PropertyId, property.ToString()));
        }

        return api.CreateClientWithClaims([.. claims]);
    }

    /// <summary>A client whose every request carries a token with exactly these claims (plus <c>sub</c>).</summary>
    public static HttpClient CreateClientWithClaims(this ApiFactory api, params (string Type, string Value)[] claims) =>
        api.CreateHttpsClient().WithBearer(Issue(api, claims));

    public static HttpClient WithBearer(this HttpClient client, string accessToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    /// <summary>The API host's own clock (the run's <c>TestClock</c>, or the test's fake clock): its tokens validate there.</summary>
    private static DateTimeOffset NowOf(ApiFactory api)
    {
        ArgumentNullException.ThrowIfNull(api);
        return api.Services.GetRequiredService<IClock>().UtcNow;
    }
}

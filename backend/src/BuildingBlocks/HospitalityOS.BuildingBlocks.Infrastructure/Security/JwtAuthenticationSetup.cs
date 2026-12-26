using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Security;

public static class JwtAuthenticationSetup
{
    public const string SigningAlgorithm = SecurityAlgorithms.HmacSha256;

    /// <summary>Paths of the SignalR hubs, the only place where the token may arrive as a query parameter.</summary>
    public const string RealtimePathPrefix = "/hubs";

    /// <summary>The query parameter that carries a hub's access token; redacted from logs and traces.</summary>
    public const string AccessTokenQueryParameter = "access_token";

    /// <summary>The default scheme: forwards to the staff or the guest JWT scheme by path (ADR-0022).</summary>
    public const string SelectorScheme = "StaffOrGuest";

    /// <summary>
    /// JWT bearer authentication for staff access tokens (issued by the Identity module with the same
    /// <see cref="JwtOptions"/>) and the scoped <c>ICurrentUser</c>. Fails at startup when the signing key is missing or
    /// shorter than 256 bits (fail closed).
    /// </summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(HasValidKey, $"{JwtOptions.SectionName}:SigningKey must be base64 of at least {JwtOptions.MinimumKeyBytes} bytes.")
            .ValidateOnStart();

        // ADR-0022: the scheme follows the path — the guest surface accepts only guest JWTs, everything else only staff JWTs.
        services.AddAuthentication(SelectorScheme)
            .AddPolicyScheme(SelectorScheme, "Staff or guest by path", selector => selector.ForwardDefaultSelector = context =>
                GuestAuthentication.IsGuestPath(context.Request.Path) ? GuestAuthentication.Scheme : JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            .AddJwtBearer(GuestAuthentication.Scheme);
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) => Configure(bearer, jwtOptions.Value, jwtOptions.Value.Audience, RealtimePathPrefix));
        services.AddOptions<JwtBearerOptions>(GuestAuthentication.Scheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) => Configure(bearer, jwtOptions.Value, jwtOptions.Value.GuestAudience, GuestAuthentication.HubPath));

        services.AddHttpContextAccessor();
        services.TryAddScoped<ScopePrincipal>();
        services.TryAddScoped<BuildingBlocks.Security.ICurrentUser, HttpCurrentUser>();
        services.TryAddScoped<BuildingBlocks.Security.ICurrentGuest, HttpCurrentGuest>();
        services.TryAddPlatformClock();
        services.TryAddScoped<GuestTokenIssuer>();

        return services;
    }

    private static void Configure(JwtBearerOptions bearer, JwtOptions jwt, string audience, string hubPath)
    {
        // Keep the token's claim names (sub, tid, pid) instead of mapping them to long WS-* URIs.
        bearer.MapInboundClaims = false;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = audience,
            IssuerSigningKey = new SymmetricSecurityKey(jwt.SigningKeyBytes()),
            ValidAlgorithms = [SigningAlgorithm],
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = AuthClaimTypes.Subject,
        };

        // Browsers cannot send headers on WebSocket upgrades: realtime hubs accept the token as access_token in the query
        // string (realtime.md §2) — only on the scheme's hub path, never on the REST API. Logs and traces redact it.
        bearer.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.HttpContext.Request.Path.StartsWithSegments(hubPath)
                    && context.Request.Query.TryGetValue(AccessTokenQueryParameter, out var token)
                    && !string.IsNullOrEmpty(token))
                {
                    context.Token = token;
                }

                return Task.CompletedTask;
            },
        };
    }

    private static bool HasValidKey(JwtOptions options)
    {
        try
        {
            _ = options.SigningKeyBytes();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}

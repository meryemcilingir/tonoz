using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Http;

/// <summary>Named rate-limit policies (security-and-authorization.md §6). Endpoints opt in with <c>RequireRateLimiting</c>.</summary>
public static class RateLimitPolicies
{
    /// <summary>Login: per client IP, <see cref="RateLimitingOptions.SignInPerMinute"/>.</summary>
    public const string SignIn = "sign-in";

    /// <summary>Refresh: per client IP, <see cref="RateLimitingOptions.RefreshPerMinute"/>.</summary>
    public const string Refresh = "session-refresh";

    /// <summary>New demo sandboxes: per client IP, <see cref="RateLimitingOptions.DemoSandboxesPerHour"/> (ADR-0006).</summary>
    public const string DemoSandboxes = "demo-sandboxes";

    /// <summary>Guest token exchange: per client IP, <see cref="RateLimitingOptions.GuestSessionsPerMinute"/> (G4).</summary>
    public const string GuestSessions = "guest-sessions";

    /// <summary>Static room QR (lookup and last-name verification): per client IP, <see cref="RateLimitingOptions.GuestRoomEntriesPerMinute"/> (G4).</summary>
    public const string GuestRoomEntries = "guest-room-entries";

    /// <summary>Forgot password: reset requests and confirmations (task 3.8), per client IP.</summary>
    public const string PasswordResets = "password-resets";

    /// <summary>Invitation links: preview and acceptance (task 3.8), per client IP.</summary>
    public const string InvitationEntries = "invitation-entries";

    /// <summary>The code of the 429 ProblemDetails.</summary>
    public const string ExceededCode = "rate_limit.exceeded";
}

/// <summary>Limits of <see cref="RateLimitPolicies"/> (section <c>RateLimiting</c>). The compose stack raises them for E2E runs.</summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Off only in the seed-demo process mode, whose simulated staff sign in far more often than people.</summary>
    public bool Enabled { get; set; } = true;

    public int SignInPerMinute { get; set; } = 10;

    public int RefreshPerMinute { get; set; } = 30;

    public int DemoSandboxesPerHour { get; set; } = 3;

    public int GuestSessionsPerMinute { get; set; } = 30;

    public int GuestRoomEntriesPerMinute { get; set; } = 10;

    public int PasswordResetsPerMinute { get; set; } = 5;

    public int InvitationEntriesPerMinute { get; set; } = 10;
}

/// <summary>
/// ASP.NET Core's rate limiter with fixed windows per client IP, and the forwarded-headers middleware that makes the
/// client IP the real one behind the staff app's nginx (only from the proxies or networks configured in
/// <c>ForwardedHeaders:KnownProxies</c> / <c>ForwardedHeaders:KnownNetworks</c>; nothing else may set it).
/// </summary>
public static class RateLimitingSetup
{
    public static IServiceCollection AddHospitalityRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<RateLimitingOptions>().Bind(configuration.GetSection(RateLimitingOptions.SectionName));
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            foreach (var proxy in configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            }

            foreach (var network in configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails =
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Detail = "Too many requests. Please wait a moment and try again.",
                        Extensions = { [ErrorHttpMapping.CodeExtension] = RateLimitPolicies.ExceededCode },
                    },
                }).ConfigureAwait(false);
            };

            limiter.AddPolicy(RateLimitPolicies.SignIn, context => PerClientIp(context, RateLimitPolicies.SignIn, options => options.SignInPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.Refresh, context => PerClientIp(context, RateLimitPolicies.Refresh, options => options.RefreshPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.GuestSessions, context => PerClientIp(context, RateLimitPolicies.GuestSessions, options => options.GuestSessionsPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.GuestRoomEntries, context => PerClientIp(context, RateLimitPolicies.GuestRoomEntries, options => options.GuestRoomEntriesPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.PasswordResets, context => PerClientIp(context, RateLimitPolicies.PasswordResets, options => options.PasswordResetsPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.InvitationEntries, context => PerClientIp(context, RateLimitPolicies.InvitationEntries, options => options.InvitationEntriesPerMinute, TimeSpan.FromMinutes(1)));
            limiter.AddPolicy(RateLimitPolicies.DemoSandboxes, context => PerClientIp(context, RateLimitPolicies.DemoSandboxes, options => options.DemoSandboxesPerHour, TimeSpan.FromHours(1)));
        });

        return services;
    }

    /// <summary>Forwarded headers (outermost), so logs, limits and audit entries see the client's address.</summary>
    public static IApplicationBuilder UseHospitalityForwardedHeaders(this IApplicationBuilder app) => app.UseForwardedHeaders();

    private static RateLimitPartition<string> PerClientIp(HttpContext context, string policy, Func<RateLimitingOptions, int> limit, TimeSpan window)
    {
        var options = context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitingOptions>>().CurrentValue;
        if (!options.Enabled)
        {
            return RateLimitPartition.GetNoLimiter(policy);
        }

        var permits = limit(options);
        var client = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            $"{policy}:{permits}:{client}",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0, AutoReplenishment = true });
    }
}

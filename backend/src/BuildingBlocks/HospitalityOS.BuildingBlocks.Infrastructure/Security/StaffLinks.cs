using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Security;

/// <summary>Where the staff app is served (section <c>StaffApp</c>); invitation and password reset e-mails link there.</summary>
public sealed class StaffAppOptions
{
    public const string SectionName = "StaffApp";

    /// <summary>Absolute base URL of the staff app, e.g. <c>https://app.example.com</c>; no trailing slash needed.</summary>
    public string BaseUrl { get; set; } = "http://localhost:4200";
}

/// <summary>
/// Staff links that carry a secret (task 3.8, ADR-0024): like the guest links (ADR-0022) the secret travels only in the
/// URL <b>fragment</b>, which browsers send neither to a server nor in a <c>Referer</c>; the app posts it in a body.
/// </summary>
public sealed class StaffLinks(IOptions<StaffAppOptions> options)
{
    public string ForInvitation(string secret) => Link("accept-invitation", secret);

    public string ForPasswordReset(string secret) => Link("reset-password", secret);

    private string Link(string page, string secret) => $"{options.Value.BaseUrl.TrimEnd('/')}/{page}#t={Uri.EscapeDataString(secret)}";
}

public static class StaffLinksServiceCollectionExtensions
{
    public static IServiceCollection AddStaffLinks(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<StaffAppOptions>()
            .Bind(configuration.GetSection(StaffAppOptions.SectionName))
            .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http", "StaffApp:BaseUrl must be an absolute http(s) URL.")
            .ValidateOnStart();
        services.TryAddSingleton<StaffLinks>();
        return services;
    }
}

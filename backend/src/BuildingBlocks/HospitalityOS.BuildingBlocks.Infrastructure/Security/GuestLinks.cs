using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QRCoder;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Security;

/// <summary>Where the guest app is served (section <c>GuestApp</c>); its links are printed into QR codes.</summary>
public sealed class GuestAppOptions
{
    public const string SectionName = "GuestApp";

    /// <summary>Absolute base URL of the guest app, e.g. <c>https://guest.example.com</c>; no trailing slash needed.</summary>
    public string BaseUrl { get; set; } = "http://localhost:4300";
}

/// <summary>A guest link and its QR code (SVG), answered once when a secret is created (ADR-0022).</summary>
public sealed record GuestLink(string Url, string QrSvg);

/// <summary>
/// Guest secrets (ADR-0022) and the links that carry them. A secret is random, base64url, and travels only in the URL
/// <b>fragment</b> (<c>/enter#t=…</c>, <c>/room#c=…</c>), which browsers send neither to a server nor in a <c>Referer</c>;
/// the database keeps only its hash (<see cref="BuildingBlocks.Security.GuestSecret"/>). QR codes are SVG (QRCoder, Q18), for screens and printed cards alike.
/// </summary>
public sealed class GuestLinks(IOptions<GuestAppOptions> options)
{
    /// <summary>The check-in link: opens the guest app with the guest access token (G2 path a).</summary>
    public GuestLink ForAccessToken(string token) => Link("enter", "t", token);

    /// <summary>The static room link: opens the verification step for the room (G2 path b).</summary>
    public GuestLink ForRoomCode(string code) => Link("room", "c", code);

    private GuestLink Link(string page, string key, string secret)
    {
        var url = $"{options.Value.BaseUrl.TrimEnd('/')}/{page}#{key}={Uri.EscapeDataString(secret)}";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        using var svg = new SvgQRCode(data);
        return new GuestLink(url, svg.GetGraphic(8, "#000000", "#FFFFFF", drawQuietZones: true, sizingMode: SvgQRCode.SizingMode.ViewBoxAttribute));
    }
}

public static class GuestLinksServiceCollectionExtensions
{
    /// <summary>Registers <see cref="GuestLinks"/> with <see cref="GuestAppOptions"/> from configuration. Safe to call more than once.</summary>
    public static IServiceCollection AddGuestLinks(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<GuestAppOptions>()
            .Bind(configuration.GetSection(GuestAppOptions.SectionName))
            .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http", "GuestApp:BaseUrl must be an absolute http(s) URL.")
            .ValidateOnStart();
        services.TryAddSingleton<GuestLinks>();
        return services;
    }
}

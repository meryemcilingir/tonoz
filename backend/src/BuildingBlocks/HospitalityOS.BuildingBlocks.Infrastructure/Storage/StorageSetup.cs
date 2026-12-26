using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Storage;

/// <summary>File storage (Q13, T5): <see cref="IFileStorage"/> on a directory, signed URLs, the image sanitizer, <c>GET /api/files</c>.</summary>
public static class StorageSetup
{
    public static IServiceCollection AddFileStorage(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<StorageOptions>()
            .Bind(configuration.GetSection(StorageOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Root), $"{StorageOptions.SectionName}:Root is required.")
            .Validate(options => options.UrlLifetime > TimeSpan.Zero && options.UrlLifetime <= TimeSpan.FromHours(1), $"{StorageOptions.SectionName}:UrlLifetime must be short (at most an hour, T5).")
            .ValidateOnStart();
        services.AddScoped<IFileStorage, LocalFileStorage>();
        services.TryAddPlatformClock();
        services.AddSingleton<FileUrlSigner>();
        services.AddSingleton<IFileUrlSigner>(provider => provider.GetRequiredService<FileUrlSigner>());
        services.AddSingleton<IImageSanitizer, SkiaImageSanitizer>();
        return services;
    }

    /// <summary>
    /// Readiness: the native image library loads and encodes (an image without its native assets — e.g. a wrong
    /// architecture — would accept no photo), and the storage root is writable.
    /// </summary>
    public static IHealthChecksBuilder AddFileStorageHealthCheck(this IHealthChecksBuilder builder, params string[] tags) =>
        builder.AddCheck<FileStorageHealthCheck>("file-storage", HealthStatus.Unhealthy, tags);

    /// <summary>
    /// <c>GET /api/files?key&amp;exp&amp;sig</c>: a stored file through its signed URL only (T5). Anonymous, because an
    /// <c>&lt;img&gt;</c> sends no token; the signature is the authority. Anything else — another key, a changed expiry, an
    /// expired URL — is 403, and nothing tells a caller whether a key exists.
    /// </summary>
    public static IEndpointRouteBuilder MapFileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                "/api/files",
                async (string? key, string? exp, string? sig, FileUrlSigner signer, IFileStorage storage, HttpContext http, CancellationToken cancellationToken) =>
                {
                    http.Response.Headers.CacheControl = "private, max-age=300";
                    http.Response.Headers.XContentTypeOptions = "nosniff";
                    http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
                    if (signer.Verify(key, exp, sig) is not { } verified)
                    {
                        return (IResult)TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The link is not valid or has expired.", extensions: new Dictionary<string, object?> { ["code"] = "storage.link_invalid" });
                    }

                    var stream = await storage.OpenAsync(verified, cancellationToken);
                    return stream is null
                        ? TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The link is not valid or has expired.", extensions: new Dictionary<string, object?> { ["code"] = "storage.link_invalid" })
                        : (IResult)TypedResults.Stream(stream, verified.Value.EndsWith(".jpg", StringComparison.Ordinal) ? "image/jpeg" : "application/octet-stream");
                })
            .WithName("GetFile")
            .WithTags("Files")
            .ExcludeFromDescription()
            .AllowAnonymousWithoutPermission("Signed file URL (T5): the HMAC signature and its expiry are the authority; an <img> sends no token.");
        return endpoints;
    }
}

internal sealed class FileStorageHealthCheck(IImageSanitizer images, Microsoft.Extensions.Options.IOptions<StorageOptions> options) : IHealthCheck
{
    // A 1×1 PNG: decoding and encoding it proves the native library of this platform is there.
    private static readonly byte[] _pixel = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            if (images.Sanitize(_pixel).IsFailure)
            {
                return Task.FromResult(HealthCheckResult.Unhealthy("The image library cannot re-encode photos."));
            }

            Directory.CreateDirectory(options.Value.Root);
            var probe = Path.Combine(options.Value.Root, $".probe-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, [1]);
            File.Delete(probe);
            return Task.FromResult(HealthCheckResult.Healthy());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TypeInitializationException or DllNotFoundException)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("File storage or the image library is not available.", exception));
        }
    }
}

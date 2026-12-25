using System.Text;
using HospitalityOS.BuildingBlocks.Infrastructure.Storage;
using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace HospitalityOS.BuildingBlocks.Tests.Storage;

/// <summary>Task 3.10 (Q13, T5) without a database: keys, the image sanitizer and the URL signature.</summary>
public sealed class StorageTests
{
    private static readonly TenantId _tenant = new(Guid.Parse("0193a9b2-0000-7000-8000-000000000001"));
    private static readonly PropertyId _property = new(Guid.Parse("0193a9b2-0000-7000-8000-000000000002"));

    [Theory]
    [InlineData("tenants/0193a9b2-0000-7000-8000-000000000001/properties/0193a9b2-0000-7000-8000-000000000002/maintenance/a.jpg", true)]
    [InlineData("tenants/0193a9b2-0000-7000-8000-000000000001/properties/0193a9b2-0000-7000-8000-000000000002/../other/a.jpg", false)]
    [InlineData("tenants/0193a9b2-0000-7000-8000-000000000001/properties/0193a9b2-0000-7000-8000-000000000002/a.jpg/..", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("tenants/not-a-guid/properties/0193a9b2-0000-7000-8000-000000000002/a.jpg", false)]
    [InlineData("tenants/0193a9b2-0000-7000-8000-000000000001/properties/0193a9b2-0000-7000-8000-000000000002", false)]
    [InlineData("tenants/0193A9B2-0000-7000-8000-000000000001/properties/0193a9b2-0000-7000-8000-000000000002/a.jpg", false)]
    public void T5_a_storage_key_always_starts_with_a_tenant_and_a_property_and_cannot_escape_its_folder(string value, bool valid) =>
        Assert.Equal(valid, FileKey.TryParse(value) is not null);

    [Fact]
    public void Q13_an_image_is_reencoded_as_a_resized_jpeg_without_metadata_and_scripts_or_text_are_not_images()
    {
        using var provider = Provider(new FakeClock(TestClock.Now));
        var sanitizer = provider.GetRequiredService<IImageSanitizer>();
        using var bitmap = new SKBitmap(3200, 1200);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Teal);
        }

        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var result = sanitizer.Sanitize(png.ToArray());

        Assert.True(result.IsSuccess);
        Assert.Equal((1600, 600), (result.Value.Width, result.Value.Height));
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, result.Value.Jpeg[..3]);
        Assert.Equal(-1, result.Value.Jpeg.AsSpan().IndexOf("Exif"u8));
        Assert.Equal(StorageErrors.NotAnImage, sanitizer.Sanitize(Encoding.UTF8.GetBytes("<svg onload=\"alert(1)\"></svg>")).Error);
        Assert.Equal(StorageErrors.NotAnImage, sanitizer.Sanitize(Encoding.UTF8.GetBytes("plain text")).Error);
        Assert.Equal(StorageErrors.ImageTooLarge, sanitizer.Sanitize(new byte[sanitizer.MaxUploadBytes + 1]).Error);
    }

    [Fact]
    public void Q13_an_image_with_more_pixels_than_allowed_is_refused_before_it_is_decoded()
    {
        using var provider = Provider(new FakeClock(TestClock.Now), new() { ["Storage:MaxSourcePixels"] = "1000" });
        using var bitmap = new SKBitmap(50, 50);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        Assert.Equal(StorageErrors.ImageTooLarge, provider.GetRequiredService<IImageSanitizer>().Sanitize(png.ToArray()).Error);
    }

    [Fact]
    public void T5_a_signed_url_verifies_until_it_expires_and_not_for_any_other_key_expiry_or_signature()
    {
        var clock = new FakeClock(TestClock.Now);
        using var provider = Provider(clock);
        var signer = provider.GetRequiredService<FileUrlSigner>();
        var key = FileKey.For(_tenant, _property, "maintenance/work-orders/x", "a.jpg");
        var other = FileKey.For(_tenant, _property, "maintenance/work-orders/x", "b.jpg");
        var url = signer.SignedUrl(key);
        var (k, exp, sig) = (Part(url, "key"), Part(url, "exp"), Part(url, "sig"));

        Assert.Equal(key, signer.Verify(k, exp, sig));
        Assert.Null(signer.Verify(other.Value, exp, sig));
        Assert.Null(signer.Verify(k, (long.Parse(exp, System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), sig));
        Assert.Null(signer.Verify(k, exp, sig[..^2] + "AA"));
        Assert.Null(signer.Verify(k, exp, null));
        clock.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        Assert.Null(signer.Verify(k, exp, sig));
    }

    private static ServiceProvider Provider(IClock clock, Dictionary<string, string?>? settings = null)
    {
        var values = new Dictionary<string, string?>(settings ?? []) { ["Auth:Jwt:SigningKey"] = Convert.ToBase64String(new byte[32]) };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton(clock);
        services.AddSingleton<ITenantContext>(new TenantContext());
        services.AddOptions<Infrastructure.Security.JwtOptions>().Bind(configuration.GetSection("Auth:Jwt"));
        services.AddFileStorage(configuration);
        return services.BuildServiceProvider();
    }

    private static string Part(string url, string name) =>
        Uri.UnescapeDataString(url.Split('?')[1].Split('&').Single(part => part.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..]);
}

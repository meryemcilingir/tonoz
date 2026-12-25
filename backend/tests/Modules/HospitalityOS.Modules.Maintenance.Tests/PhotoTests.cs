using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Storage;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace HospitalityOS.Modules.Maintenance.Tests;

/// <summary>
/// Task 3.10 (Q13, T5): work order photos — stored under the tenant's prefix, re-encoded without EXIF, served only through
/// short-lived signed URLs — and the break attempts on them.
/// </summary>
public sealed class PhotoTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Photos_the_stored_file_is_a_resized_jpeg_under_the_tenant_prefix_and_its_exif_gps_is_gone()
    {
        var hotel = await database.StayHotelAsync(Token);
        var order = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[0]);
        var upload = JpegWithGps(2400, 1800);
        Assert.True(ContainsExifGps(upload), "the test photo must carry EXIF GPS, or the test proves nothing");

        var added = await UploadAsync(hotel.Desk, order, upload, "image/jpeg");
        Assert.True(added.Status == HttpStatusCode.Created, added.ToString());

        // The row points at a key under this tenant and property; the stored bytes are what the test reads.
        var key = await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT storage_key FROM maintenance.work_order_photos WHERE work_order_id = @o", Token, ("o", order));
        Assert.StartsWith($"tenants/{hotel.Hotel.Tenant.TenantId.Value:D}/properties/{hotel.Hotel.Tenant.PropertyId.Value:D}/maintenance/work-orders/{order:D}/", key, StringComparison.Ordinal);
        var stored = await File.ReadAllBytesAsync(StoredPath(database.Api, key), Token);
        Assert.False(ContainsExifGps(stored), "EXIF GPS survived in the stored file");
        Assert.Equal(-1, IndexOf(stored, "Exif\0\0"u8));
        Assert.Equal(-1, IndexOf(stored, [0xFF, 0xE1])); // no APP1 segment at all (EXIF, XMP)
        using var codec = SKCodec.Create(new MemoryStream(stored));
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        Assert.Equal(1600, Math.Max(codec.Info.Width, codec.Info.Height));
        Assert.Equal(1600, added.Body.GetProperty("width").GetInt32());

        // The list gives a signed URL that serves exactly those bytes, as an image.
        var photos = await hotel.Desk.GetJsonAsync($"/api/work-orders/{order}/photos", Token);
        var url = Assert.Single(photos.Body.EnumerateArray()).GetProperty("url").GetString()!;
        Assert.DoesNotContain("storage_key", photos.Body.GetRawText(), StringComparison.Ordinal);
        using var anonymous = database.Api.CreateClient();
        using var served = await anonymous.GetAsync(url, Token);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/jpeg", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal(stored, await served.Content.ReadAsByteArrayAsync(Token));
    }

    [Fact]
    public async Task T5_a_signed_url_for_another_tenants_photo_a_tampered_url_and_an_expired_url_are_refused()
    {
        var clock = new FakeClock(TestClock.Now);
        await using var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        var a = await database.StayHotelAsync(Token, api);
        var b = await database.StayHotelAsync(Token, api);
        var orderA = await ReportAsync(a.Desk, a.Hotel.Type("DBL").RoomIds[0]);
        var orderB = await ReportAsync(b.Desk, b.Hotel.Type("DBL").RoomIds[0]);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(a.Desk, orderA, JpegWithGps(800, 600), "image/jpeg")).Status);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(b.Desk, orderB, JpegWithGps(800, 600), "image/jpeg")).Status);
        var urlA = await PhotoUrlAsync(a.Desk, orderA);
        var urlB = await PhotoUrlAsync(b.Desk, orderB);
        using var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(urlA, Token)).StatusCode);

        // Tenant B's staff cannot get a URL for A's photo (the work order does not exist for them) nor upload to it.
        Assert.Equal(HttpStatusCode.NotFound, (await b.Desk.GetJsonAsync($"/api/work-orders/{orderA}/photos", Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(b.Desk, orderA, JpegWithGps(10, 10), "image/jpeg")).Status);

        // B's own valid URL with A's key, or with a later expiry, or with another signature: refused, nothing served.
        var keyA = Query(urlA, "key");
        foreach (var forged in new[]
        {
            urlB.Replace(Uri.EscapeDataString(Query(urlB, "key")), Uri.EscapeDataString(keyA), StringComparison.Ordinal),
            urlA.Replace($"exp={Query(urlA, "exp")}", $"exp={long.Parse(Query(urlA, "exp"), System.Globalization.CultureInfo.InvariantCulture) + 86_400}", StringComparison.Ordinal),
            urlA.Replace($"sig={Query(urlA, "sig")}", $"sig={Query(urlB, "sig")}", StringComparison.Ordinal),
            $"/api/files?key={Uri.EscapeDataString(keyA)}",
        })
        {
            using var response = await anonymous.GetAsync(forged, Token);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.NotEqual("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        }

        // Signed in as tenant B does not help either: the signature, not the caller, is the authority.
        Assert.Equal(HttpStatusCode.Forbidden, (await b.Desk.GetAsync(urlB.Replace(Uri.EscapeDataString(Query(urlB, "key")), Uri.EscapeDataString(keyA), StringComparison.Ordinal), Token)).StatusCode);

        // Short-lived: still valid at 9 minutes, refused after 10.
        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(urlA, Token)).StatusCode);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync(urlA, Token)).StatusCode);
        a.Desk.Dispose();
        b.Desk.Dispose();
    }

    public static TheoryData<string, string, string> NotImages => new()
    {
        { "text with a JPEG name and type", "image/jpeg", "storage.not_an_image" },
        { "PNG magic bytes, then garbage", "image/png", "storage.not_an_image" },
        { "SVG with a script", "image/svg+xml", "storage.not_an_image" },
        { "a real photo above the upload limit", "image/jpeg", "storage.image_too_large" },
        { "a tiny file that claims 20000 × 20000 pixels", "image/png", "storage.image_too_large" },
    };

    [Theory]
    [MemberData(nameof(NotImages))]
    public async Task Uploads_that_are_not_really_images_are_rejected_and_nothing_is_stored(string kind, string contentType, string code)
    {
        var hotel = await database.StayHotelAsync(Token);
        var order = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[0]);
        var body = kind switch
        {
            "text with a JPEG name and type" => Encoding.UTF8.GetBytes("this is not a photo, just text pretending to be photo.jpg"),
            "PNG magic bytes, then garbage" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Enumerable.Repeat((byte)0x42, 4096)],
            "SVG with a script" => Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>fetch('/api/me')</script><rect width=\"10\" height=\"10\"/></svg>"),
            "a real photo above the upload limit" => [.. JpegWithGps(64, 64), .. new byte[11 * 1024 * 1024]],
            _ => PngHeaderClaiming(20_000, 20_000),
        };

        var response = await UploadAsync(hotel.Desk, order, body, contentType);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.Status);
        Assert.Equal(code, response.Code);
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_order_photos WHERE work_order_id = @o", Token, ("o", order)));
        var directory = StoredPath(database.Api, $"tenants/{hotel.Hotel.Tenant.TenantId.Value:D}/properties/{hotel.Hotel.Tenant.PropertyId.Value:D}/maintenance/work-orders/{order:D}");
        Assert.False(Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any(), "a refused upload left a file behind");
    }

    [Fact]
    public async Task Photos_only_the_reporter_the_assignee_or_a_supervisor_adds_or_sees_them_and_a_work_order_takes_six()
    {
        var hotel = await database.StayHotelAsync(Token);
        var order = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);

        Assert.Equal("maintenance.not_your_work_order", (await UploadAsync(housekeeper, order, JpegWithGps(32, 32), "image/jpeg")).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.GetJsonAsync($"/api/work-orders/{order}/photos", Token)).Status);
        for (var photo = 0; photo < 6; photo++)
        {
            var client = photo % 2 == 0 ? hotel.Desk : supervisor;
            Assert.Equal(HttpStatusCode.Created, (await UploadAsync(client, order, JpegWithGps(32, 32), "image/png")).Status); // the type header is not trusted either way
        }

        Assert.Equal("maintenance.too_many_photos", (await UploadAsync(supervisor, order, JpegWithGps(32, 32), "image/jpeg")).Code);
        Assert.Equal(6, (await supervisor.GetJsonAsync($"/api/work-orders/{order}/photos", Token)).Body.GetArrayLength());
    }

    private static async Task<Guid> ReportAsync(HttpClient reporter, Guid room)
    {
        var reported = await reporter.PostJsonAsync("/api/work-orders", new { roomId = room, category = "Plumbing", priority = "Normal", description = "Leaking pipe" }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(reported.Status == HttpStatusCode.Created, reported.ToString());
        return reported.Body.GetProperty("id").GetGuid();
    }

    private static async Task<ApiResponse> UploadAsync(HttpClient client, Guid order, byte[] body, string contentType)
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        using var response = await client.PostAsync($"/api/work-orders/{order}/photos", content, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return new ApiResponse(response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), response.Headers);
    }

    private static async Task<string> PhotoUrlAsync(HttpClient client, Guid order) =>
        Assert.Single((await client.GetJsonAsync($"/api/work-orders/{order}/photos", Token)).Body.EnumerateArray()).GetProperty("url").GetString()!;

    private static string Query(string url, string name) =>
        Uri.UnescapeDataString(url.Split('?')[1].Split('&').Single(part => part.StartsWith(name + "=", StringComparison.Ordinal))[(name.Length + 1)..]);

    private static string StoredPath(ApiFactory api, string key) =>
        Path.Combine(Path.GetFullPath(api.Services.GetRequiredService<IOptions<StorageOptions>>().Value.Root), key.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>A JPEG from SkiaSharp with an EXIF APP1 segment inserted after SOI: IFD0 → GPS IFD with latitude 41° N.</summary>
    private static byte[] JpegWithGps(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(30, 120, 200));
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = encoded.ToArray();
        var tiff = new List<byte>();
        void U16(int value) => tiff.AddRange([(byte)value, (byte)(value >> 8)]);
        void U32(int value) => tiff.AddRange([(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)]);
        tiff.AddRange("II"u8.ToArray());
        U16(42);
        U32(8);
        U16(1); // IFD0: one entry
        U16(0x8825); U16(4); U32(1); U32(26); // GPSInfo → offset 26
        U32(0);
        U16(2); // GPS IFD at 26: two entries
        U16(0x0001); U16(2); U32(2); tiff.AddRange("N\0\0\0"u8.ToArray()); // GPSLatitudeRef
        U16(0x0002); U16(5); U32(3); U32(56); // GPSLatitude, 3 rationals at 56
        U32(0);
        foreach (var (numerator, denominator) in new[] { (41, 1), (0, 1), (0, 1) })
        {
            U32(numerator);
            U32(denominator);
        }

        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var length = payload.Length + 2;
        return [jpeg[0], jpeg[1], 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload, .. jpeg[2..]];
    }

    /// <summary>EXIF with a GPS IFD pointer (tag 0x8825 in little-endian TIFF) anywhere in the file.</summary>
    private static bool ContainsExifGps(byte[] bytes) => IndexOf(bytes, "Exif\0\0"u8) >= 0 && IndexOf(bytes, [0x25, 0x88, 0x04, 0x00]) >= 0;

    /// <summary>A PNG signature and an IHDR chunk claiming <paramref name="width"/> × <paramref name="height"/>, nothing else.</summary>
    private static byte[] PngHeaderClaiming(int width, int height)
    {
        byte[] ihdr = [0x49, 0x48, 0x44, 0x52, (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width, (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 6, 0, 0, 0];
        var crc = Crc32(ihdr);
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. ihdr, (byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc];
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle) => haystack.AsSpan().IndexOf(needle);
}

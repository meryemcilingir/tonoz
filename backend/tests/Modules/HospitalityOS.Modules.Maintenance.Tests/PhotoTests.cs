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

    /// <summary>The declared type is never trusted: an SVG declared as PNG reaches the byte check and fails there.</summary>
    public static TheoryData<string, string, string> NotImages => new()
    {
        { "text with a JPEG name and type", "image/jpeg", "storage.not_an_image" },
        { "PNG magic bytes, then garbage", "image/png", "storage.not_an_image" },
        { "SVG with a script", "image/png", "storage.not_an_image" },
        { "a real photo above the upload limit", "image/jpeg", "storage.image_too_large" },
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
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        var response = await UploadAsync(hotel.Desk, order, body, contentType);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.Status);
        Assert.Equal(code, response.Code);
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_order_photos WHERE work_order_id = @o", Token, ("o", order)));
        var directory = StoredPath(database.Api, $"tenants/{hotel.Hotel.Tenant.TenantId.Value:D}/properties/{hotel.Hotel.Tenant.PropertyId.Value:D}/maintenance/work-orders/{order:D}");
        Assert.False(Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any(), "a refused upload left a file behind");
    }

    [Fact]
    public async Task Uploads_declared_as_svg_or_text_are_refused_before_they_are_read()
    {
        var hotel = await database.StayHotelAsync(Token);
        var order = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[0]);
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"><script>alert(2)</script></svg>");

        foreach (var type in new[] { "image/svg+xml", "text/html", "application/octet-stream" })
        {
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await UploadAsync(hotel.Desk, order, svg, type)).Status);
        }

        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_order_photos WHERE work_order_id = @o", Token, ("o", order)));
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

    [Fact]
    public async Task Photo_deletion_technicians_and_reporters_cannot_a_manager_deletes_with_a_reason_audited_and_the_file_and_its_url_are_gone()
    {
        // Owner, 2026-12-26: photos can show guests or their belongings (GDPR erasure), so a manager can delete one.
        var hotel = await database.StayHotelAsync(Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        using var technician = await database.SignInAsync(hotel.Hotel.Tenant, "TEC", Token);
        var order = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[0]);
        Assert.Equal(HttpStatusCode.OK, (await supervisor.PutJsonAsync($"/api/work-orders/{order}/assignee", new { assigneeId = UserIdOf(technician) }, Token)).Status);
        var added = await UploadAsync(technician, order, JpegWithGps(64, 64), "image/jpeg");
        Assert.Equal(HttpStatusCode.Created, added.Status);
        var photo = added.Body.GetProperty("id").GetGuid();
        var url = await PhotoUrlAsync(hotel.Desk, order);
        var key = await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT storage_key FROM maintenance.work_order_photos WHERE id = @p", Token, ("p", photo));
        var path = StoredPath(database.Api, key);

        // The assignee who took it and the reception that reported the issue: refused, nothing removed.
        Assert.Equal(HttpStatusCode.Forbidden, (await DeletePhotoAsync(technician, order, photo, "Shows a guest")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await DeletePhotoAsync(hotel.Desk, order, photo, "Shows a guest")).Status);

        // A reason is required, and a photo of another work order is not found through this one.
        Assert.Equal(HttpStatusCode.BadRequest, (await DeletePhotoAsync(supervisor, order, photo, " ")).Status);
        var other = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[1]);
        Assert.Equal("maintenance.photo_not_found", (await DeletePhotoAsync(supervisor, other, photo, "Shows a guest")).Code);
        Assert.True(File.Exists(path));

        var deleted = await DeletePhotoAsync(supervisor, order, photo, "Guest asked for erasure: their suitcase is visible");
        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        Assert.False(File.Exists(path), "the stored file survived the deletion");
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_order_photos WHERE id = @p", Token, ("p", photo)));
        Assert.Equal(0, (await hotel.Desk.GetJsonAsync($"/api/work-orders/{order}/photos", Token)).Body.GetArrayLength());
        using (var anonymous = database.Api.CreateClient())
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await anonymous.GetAsync(url, Token)).StatusCode); // the URL handed out before is dead
        }

        // Who, when and why: one audited, insert-only record — no image and no key in it.
        var record = await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString,
            "SELECT after::text FROM audit.audit_logs WHERE tenant_id = @t AND entity_type = 'maintenance.work_order_photo_deletions' AND action = 'Created' AND user_id = @u",
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value),
            ("u", UserIdOf(supervisor)));
        Assert.Contains("Guest asked for erasure", record, StringComparison.Ordinal);
        Assert.Contains("\"Manual\"", record, StringComparison.Ordinal);
        Assert.DoesNotContain("tenants/", record, StringComparison.Ordinal);
        Assert.False(await SqlHelpers.ScalarAsync<bool>(
            database.SuperuserConnectionString,
            "SELECT has_table_privilege('hos_app', 'maintenance.work_order_photo_deletions', 'UPDATE') OR has_table_privilege('hos_app', 'maintenance.work_order_photo_deletions', 'DELETE')",
            Token));

        // Deleting it again: nothing left to delete.
        Assert.Equal("maintenance.photo_not_found", (await DeletePhotoAsync(supervisor, order, photo, "Again")).Code);
    }

    [Fact]
    public async Task Photo_retention_photos_go_twelve_months_after_the_work_order_was_completed_photos_of_open_orders_stay()
    {
        var clock = new FakeClock(TestClock.Now);
        await using var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        var hotel = await database.StayHotelAsync(Token, api);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token, api: api);
        using var technician = await database.SignInAsync(hotel.Hotel.Tenant, "TEC", Token, api: api);
        var completed = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[0]);
        var open = await ReportAsync(hotel.Desk, hotel.Hotel.Type("DBL").RoomIds[1]);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(hotel.Desk, completed, JpegWithGps(32, 32), "image/jpeg")).Status);
        Assert.Equal(HttpStatusCode.Created, (await UploadAsync(hotel.Desk, open, JpegWithGps(32, 32), "image/jpeg")).Status);
        Assert.Equal(HttpStatusCode.OK, (await supervisor.PutJsonAsync($"/api/work-orders/{completed}/assignee", new { assigneeId = UserIdOf(technician) }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await technician.PostJsonAsync($"/api/work-orders/{completed}/completion", new { }, Token)).Status);
        var completedPath = StoredPath(api, await KeyOfAsync(completed));
        var openPath = StoredPath(api, await KeyOfAsync(open));

        // Eleven months later: kept. (Calendar months, not days: 366 days after a day in March 2027 is exactly twelve
        // months because of 29 February 2028 — found on the DST change day run.)
        var completedAt = clock.UtcNow;
        clock.Advance(completedAt.AddMonths(11) - clock.UtcNow);
        Assert.True((await RunJobAsync(api, hotel, new HospitalityOS.Modules.Maintenance.Features.WorkOrders.PurgeExpiredWorkOrderPhotos())).IsSuccess);
        Assert.Equal(2L, await PhotoCountAsync());

        // Past twelve months: the completed work order's photo is gone (row and file), the open one's stays.
        clock.Advance(completedAt.AddMonths(12).AddMinutes(1) - clock.UtcNow);
        Assert.True((await RunJobAsync(api, hotel, new HospitalityOS.Modules.Maintenance.Features.WorkOrders.PurgeExpiredWorkOrderPhotos())).IsSuccess);
        Assert.Equal(1L, await PhotoCountAsync());
        Assert.False(File.Exists(completedPath), "the expired photo's file survived");
        Assert.True(File.Exists(openPath));
        Assert.Equal("Retention", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT kind FROM maintenance.work_order_photo_deletions WHERE work_order_id = @o", Token, ("o", completed)));

        // A second run changes nothing (idempotent).
        Assert.True((await RunJobAsync(api, hotel, new HospitalityOS.Modules.Maintenance.Features.WorkOrders.PurgeExpiredWorkOrderPhotos())).IsSuccess);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_order_photo_deletions WHERE work_order_id IN (@a, @b)", Token, ("a", completed), ("b", open)));
        hotel.Desk.Dispose();

        Task<long> PhotoCountAsync() => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_order_photos WHERE work_order_id IN (@a, @b)", Token, ("a", completed), ("b", open));
        Task<string> KeyOfAsync(Guid order) => SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT storage_key FROM maintenance.work_order_photos WHERE work_order_id = @o", Token, ("o", order));
    }

    private static async Task<HospitalityOS.BuildingBlocks.Results.Result> RunJobAsync(ApiFactory api, StayHotel hotel, HospitalityOS.BuildingBlocks.Dispatching.ICommand<HospitalityOS.BuildingBlocks.Results.Result> command)
    {
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<HospitalityOS.BuildingBlocks.Tenancy.TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
        return await scope.ServiceProvider.GetRequiredService<HospitalityOS.BuildingBlocks.Dispatching.IDispatcher>().SendAsync(command, Token);
    }

    private static Task<ApiResponse> DeletePhotoAsync(HttpClient client, Guid order, Guid photo, string reason) =>
        client.PostJsonAsync($"/api/work-orders/{order}/photos/{photo}/deletion", new { reason }, Token);

    private static Guid UserIdOf(HttpClient client)
    {
        var payload = client.DefaultRequestHeaders.Authorization!.Parameter!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return Guid.Parse(json.RootElement.GetProperty("sub").GetString()!);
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

    private static int IndexOf(byte[] haystack, ReadOnlySpan<byte> needle) => haystack.AsSpan().IndexOf(needle);
}

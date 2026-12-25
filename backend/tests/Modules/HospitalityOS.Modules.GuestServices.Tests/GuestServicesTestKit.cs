using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.GuestServices.Features;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>Shared steps of the GuestServices tests: in-house guests, the guest app, requests and the SLA sweep.</summary>
internal static class GuestServicesTestKit
{
    public static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A booking for today in <paramref name="room"/>, checked in; returns the stay id.</summary>
    public static async Task<Guid> InHouseAsync(StayHotel hotel, Guid room, int nights = 3, string type = "DBL")
    {
        var booking = await hotel.ArrivalAsync(room, nights: nights, type: type, cancellationToken: Token);
        var stay = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(stay.Status == HttpStatusCode.Created, stay.ToString());
        return stay.Body.GetProperty("id").GetGuid();
    }

    /// <summary>The guest app of the stay: a check-in QR token exchanged for a guest JWT (ADR-0022).</summary>
    public static async Task<HttpClient> GuestAppAsync(StayHotel hotel, Guid stay)
    {
        var qr = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/guest-access", new { }, Token);
        Assert.True(qr.Status == HttpStatusCode.OK, qr.ToString());
        var url = qr.Body.GetProperty("url").GetString()!;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        var client = hotel.Api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = TestTokens.BaseAddress, HandleCookies = false });
        var session = await client.PostJsonAsync("/api/guest/sessions", new { token }, Token);
        Assert.True(session.Status == HttpStatusCode.OK, session.ToString());
        return client.WithBearer(session.Body.GetProperty("accessToken").GetString()!);
    }

    public static Task<ApiResponse> GuestRequestAsync(HttpClient guest, string category, string? description = null) =>
        guest.PostJsonAsync("/api/guest/requests", new { category, description, language = "en" }, Token, Guid.NewGuid().ToString("N"));

    public static Task<ApiResponse> StaffRequestAsync(HttpClient staff, object body) =>
        staff.PostJsonAsync("/api/guest-services/requests", body, Token, Guid.NewGuid().ToString("N"));

    public static async Task<JsonElement> QueueAsync(HttpClient staff)
    {
        var response = await staff.GetJsonAsync("/api/guest-services/requests", Token);
        Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
        return response.Body;
    }

    public static JsonElement Find(JsonElement items, Guid id, string property = "id") =>
        items.EnumerateArray().Single(item => item.GetProperty(property).GetGuid() == id);

    public static Guid Id(JsonElement body) => body.GetProperty("id").GetGuid();

    /// <summary>
    /// A host on its own clock (SLA tests): the sweep and every timestamp of its commands follow <paramref name="clock"/>.
    /// It does not process the outbox: its clock may run days ahead, and the processor handles every tenant's events —
    /// another test's task completion would then be stamped days late. The shared host (the run's clock) consumes them.
    /// </summary>
    public static async Task<ApiFactory> ClockedApiAsync(PostgresFixture database, FakeClock clock)
    {
        var api = new ApiFactory(
            database,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)),
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false" });
        await api.StartAsync();
        return api;
    }

    /// <summary>
    /// One SLA sweep for one property, exactly as the scheduled job runs it (its own scope, tenant context and unit of
    /// work) but without touching other tests' properties.
    /// </summary>
    public static Task<BuildingBlocks.Results.Result> SweepAsync(ApiFactory api, SeededTenant tenant) =>
        RunAsync(api, tenant, new EscalateOverdueRequests());

    public static Task<BuildingBlocks.Results.Result> WelfareAsync(ApiFactory api, SeededTenant tenant) =>
        RunAsync(api, tenant, new SignalWelfareChecks());

    private static async Task<BuildingBlocks.Results.Result> RunAsync(ApiFactory api, SeededTenant tenant, BuildingBlocks.Dispatching.ICommand<BuildingBlocks.Results.Result> command)
    {
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(command, Token);
    }

    /// <summary>Outbox payloads of <paramref name="eventType"/> in <paramref name="schema"/> for one request.</summary>
    public static async Task<IReadOnlyList<JsonElement>> EventsForAsync(PostgresFixture database, SeededTenant tenant, string eventType, Guid requestId, string schema = "guestservices") =>
        [.. (await database.EventsAsync(schema, eventType, tenant.TenantId, Token)).Where(payload => payload.GetProperty("requestId").GetGuid() == requestId)];

    public static Task<string?> TaskStatusAsync(PostgresFixture database, Guid id) =>
        SqlHelpers.ScalarAsync<string?>(database.SuperuserConnectionString, "SELECT status FROM housekeeping.cleaning_tasks WHERE id = @id", Token, ("id", id));

    /// <summary>The housekeeping task created for a request (Request type, linked by source_request_id).</summary>
    public static async Task<Guid> RequestTaskAsync(PostgresFixture database, Guid requestId) =>
        (await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<Guid?>(database.SuperuserConnectionString, "SELECT id FROM housekeeping.cleaning_tasks WHERE source_request_id = @r ORDER BY created_at DESC LIMIT 1", Token, ("r", requestId)),
            id => id is not null,
            Token))!.Value;

    public static DateTimeOffset Instant(JsonElement element, string property) =>
        DateTimeOffset.Parse(element.GetProperty(property).GetString()!, System.Globalization.CultureInfo.InvariantCulture);

    public static FakeClock ClockAt(DateTimeOffset start) => new(start);

    public static FakeClock ClockAtRunTime() => new(TestClock.Now);
}

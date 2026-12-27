using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Features;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>
/// Task 3.6 (ADR-0030): guest request texts translated for staff — the consent gate (owner, 2026-12-24), the cache, its
/// tenant isolation and provider failures. Each test runs its own host with a scripted provider and a fake clock; the
/// shared host turns the request's event into a translation job (outbox), this host runs the job.
/// </summary>
public sealed class TranslationTests(PostgresFixture database)
{
    private const string German = "Bitte noch zwei Handtücher. Meine E-Mail: lena.k@example.com";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AI_consent_without_AiProcessing_a_guests_request_text_is_never_sent_to_any_provider()
    {
        // Starts three minutes early and never passes the run's time: the shared host turns this host's events into jobs
        // only once they are due by its own clock.
        var clock = new FakeClock(TestClock.Now.AddMinutes(-3));
        var provider = new ScriptedProvider();
        await using var host = await HostAsync(provider, clock);
        var (hotel, guest, stay) = await GuestInHouseAsync(host);

        // No decision yet (opt-in): the text stays with GuestServices.
        var request = await GuestRequestAsync(guest, German);
        await RunAsync(host, hotel, await JobAsync(request));
        Assert.Empty(provider.Calls);
        var translation = await TranslationAsync(hotel, request);
        Assert.Equal("NotAllowed", translation.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, translation.GetProperty("text").ValueKind);
        Assert.Equal(German, (await RowAsync(hotel, request)).GetProperty("description").GetString()); // staff read the original

        // The guest withdraws after allowing: the latest decision counts — still nothing sent.
        await ConsentAsync(guest, stay, granted: true);
        clock.Advance(TimeSpan.FromMinutes(1)); // decisions at the same instant would have no order
        await ConsentAsync(guest, stay, granted: false);
        clock.Advance(TimeSpan.FromMinutes(1));
        var second = await GuestRequestAsync(guest, "Noch ein Kissen bitte");
        await RunAsync(host, hotel, await JobAsync(second));
        Assert.Empty(provider.Calls);

        // Allowed: the text reaches the provider — redacted, the e-mail never leaves the system.
        await ConsentAsync(guest, stay, granted: true);
        var third = await GuestRequestAsync(guest, German);
        await RunAsync(host, hotel, await JobAsync(third));
        var call = Assert.Single(provider.Calls);
        Assert.DoesNotContain("example.com", call.Text, StringComparison.Ordinal);
        Assert.Contains("[EMAIL_1]", call.Text, StringComparison.Ordinal);
        Assert.Equal(("de", "en"), (call.Source, call.Target));
        var translated = await TranslationAsync(hotel, third);
        Assert.Equal("Translated", translated.GetProperty("status").GetString());
        Assert.Contains("lena.k@example.com", translated.GetProperty("text").GetString(), StringComparison.Ordinal); // restored for staff
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task Translation_a_provider_error_or_timeout_never_blocks_the_request_staff_see_the_original_then_unavailable()
    {
        var clock = new FakeClock(TestClock.Now);
        var provider = new ScriptedProvider { Behaviour = ProviderBehaviour.Throw };
        await using var host = await HostAsync(provider, clock, timeout: "00:00:00.200");
        var (hotel, guest, stay) = await GuestInHouseAsync(host);
        await ConsentAsync(guest, stay, granted: true);

        // The guest's request is accepted at once, whatever the provider does later.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var request = await GuestRequestAsync(guest, German);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5));
        var job = await JobAsync(request);

        // Attempt 1 fails (error), attempt 2 times out (the provider hangs past 200 ms), attempt 3 fails: then "unavailable".
        await RunAsync(host, hotel, job);
        Assert.Equal(JsonValueKind.Null, (await RowAsync(hotel, request)).GetProperty("translation").ValueKind); // still pending: original only
        clock.Advance(TimeSpan.FromSeconds(31));
        provider.Behaviour = ProviderBehaviour.Hang;
        await RunAsync(host, hotel, job);
        clock.Advance(TimeSpan.FromSeconds(61));
        provider.Behaviour = ProviderBehaviour.Throw;
        await RunAsync(host, hotel, job);

        Assert.Equal(3, provider.Calls.Count);
        var row = await RowAsync(hotel, request);
        Assert.Equal(German, row.GetProperty("description").GetString());
        Assert.Equal("Unavailable", row.GetProperty("translation").GetProperty("status").GetString());
        Assert.Equal("Done", await JobStatusAsync(job));

        // A further run touches nothing.
        await RunAsync(host, hotel, job);
        Assert.Equal(3, provider.Calls.Count);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task Translation_cache_the_same_text_and_language_returns_the_same_translation_and_asks_the_provider_once()
    {
        var provider = new ScriptedProvider();
        await using var host = await HostAsync(provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(host);
        await ConsentAsync(guest, stay, granted: true);

        var first = await GuestRequestAsync(guest, German);
        await RunAsync(host, hotel, await JobAsync(first));
        var second = await GuestRequestAsync(guest, German);
        await RunAsync(host, hotel, await JobAsync(second));

        Assert.Single(provider.Calls);
        Assert.Equal(
            (await TranslationAsync(hotel, first)).GetProperty("text").GetString(),
            (await TranslationAsync(hotel, second)).GetProperty("text").GetString());

        // The cache holds the redacted translation only: no guest's e-mail in it.
        var cached = await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT text FROM concierge.translation_cache WHERE tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value));
        Assert.DoesNotContain("example.com", cached, StringComparison.Ordinal);
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task T1_T2_a_translation_from_another_tenants_cache_is_never_served()
    {
        var provider = new ScriptedProvider();
        await using var host = await HostAsync(provider);
        var (hotelA, guestA, stayA) = await GuestInHouseAsync(host);
        var (hotelB, guestB, stayB) = await GuestInHouseAsync(host);
        await ConsentAsync(guestA, stayA, granted: true);
        await ConsentAsync(guestB, stayB, granted: true);

        var requestA = await GuestRequestAsync(guestA, German);
        await RunAsync(host, hotelA, await JobAsync(requestA));
        var textA = (await TranslationAsync(hotelA, requestA)).GetProperty("text").GetString();

        // Same text, same languages, same cache key — another tenant: the provider is asked again, A's answer never shown.
        var requestB = await GuestRequestAsync(guestB, German);
        await RunAsync(host, hotelB, await JobAsync(requestB));
        var textB = (await TranslationAsync(hotelB, requestB)).GetProperty("text").GetString();

        Assert.Equal(2, provider.Calls.Count);
        Assert.NotEqual(textA, textB);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM concierge.translation_cache WHERE tenant_id = @t", Token, ("t", hotelB.Hotel.Tenant.TenantId.Value)));
        hotelA.Desk.Dispose();
        hotelB.Desk.Dispose();
    }

    [Fact]
    public async Task Translation_simulated_by_default_staff_see_the_translation_marked_as_simulated_and_staff_requests_are_not_queued()
    {
        // The shared host runs the real composition: Ai:Provider unset → the simulated provider.
        var hotel = await database.StayHotelAsync(Token);
        var stay = await InHouseAsync(hotel);
        using var guest = await GuestAppAsync(hotel, stay);
        await ConsentAsync(guest, stay, granted: true);
        var staff = await hotel.Desk.PostJsonAsync("/api/guest-services/requests", new { category = "Towels", description = "Zwei Handtücher", roomId = hotel.Hotel.Type("DBL").RoomIds[0] }, Token, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, staff.Status);
        var request = await GuestRequestAsync(guest, "Bitte noch zwei Handtücher.");

        await RunAsync(database.Api, hotel, await JobAsync(request));

        var translation = await TranslationAsync(hotel, request);
        Assert.Equal("Two more towels, please.", translation.GetProperty("text").GetString());
        Assert.True(translation.GetProperty("simulated").GetBoolean());
        Assert.Equal("en", translation.GetProperty("language").GetString());
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM concierge.translation_jobs WHERE source_id = @r", Token, ("r", staff.Body.GetProperty("id").GetGuid())));
        hotel.Desk.Dispose();
    }

    // ---------- steps ----------

    [Fact]
    public async Task A8_a_work_order_from_a_guest_request_shows_the_technician_the_translation_and_without_consent_the_original_only()
    {
        // Task 4.10 (owner, 2026-12-26): Maintenance keeps its own copy from guestservices.request-translated.
        var provider = new ScriptedProvider();
        await using var host = await HostAsync(provider);
        var (hotel, guest, stay) = await GuestInHouseAsync(host);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token, api: hotel.Api);

        await ConsentAsync(guest, stay, granted: true);
        var allowed = await GuestRequestAsync(guest, "Die Klimaanlage funktioniert nicht", "MaintenanceIssue");
        await RunAsync(host, hotel, await JobAsync(allowed));
        var translated = await WorkOrderTranslationAsync(supervisor, allowed, "Translated");
        Assert.Equal("en", translated.GetProperty("language").GetString());
        Assert.StartsWith("Translation #", translated.GetProperty("text").GetString(), StringComparison.Ordinal);

        await ConsentAsync(guest, stay, granted: false);
        var refused = await GuestRequestAsync(guest, "Das Licht ist kaputt", "MaintenanceIssue");
        await RunAsync(host, hotel, await JobAsync(refused));
        var notAllowed = await WorkOrderTranslationAsync(supervisor, refused, "NotAllowed");
        Assert.Equal(JsonValueKind.Null, notAllowed.GetProperty("text").ValueKind);
        Assert.Single(provider.Calls); // the second text never reached the provider
        hotel.Desk.Dispose();
    }

    /// <summary>The translation on the work order of <paramref name="request"/> once Maintenance has it (consumers run on the shared host).</summary>
    private static async Task<JsonElement> WorkOrderTranslationAsync(HttpClient supervisor, Guid request, string status)
    {
        JsonElement? found = null;
        await Eventually.UntilAsync(
            async () =>
            {
                var orders = await supervisor.GetJsonAsync("/api/work-orders", Token);
                found = orders.Status == HttpStatusCode.OK
                    ? orders.Body.EnumerateArray().Select(order => (JsonElement?)order).FirstOrDefault(order => order!.Value.TryGetProperty("translation", out var t) && t.ValueKind == JsonValueKind.Object
                        && t.GetProperty("status").GetString() == status && order.Value.GetProperty("description").GetString()!.Length > 0)
                    : null;
                return found is not null;
            },
            ok => ok,
            Token);
        Assert.True(found is not null, $"No work order with a {status} translation for {request}.");
        return found!.Value.GetProperty("translation");
    }

    private async Task<ApiFactory> HostAsync(ScriptedProvider provider, FakeClock? clock = null, string timeout = "00:00:02")
    {
        var api = new ApiFactory(
            database,
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IClock>(clock ?? new FakeClock(TestClock.Now)));
                services.Replace(ServiceDescriptor.Scoped<IAiProvider>(_ => provider));
            },
            settings: new Dictionary<string, string> { ["Messaging:Outbox:Enabled"] = "false", ["Ai:Timeout"] = timeout });
        await api.StartAsync();
        return api;
    }

    private async Task<(StayHotel Hotel, HttpClient Guest, Guid Stay)> GuestInHouseAsync(ApiFactory host)
    {
        var hotel = await database.StayHotelAsync(Token, host);
        var stay = await InHouseAsync(hotel);
        return (hotel, await GuestAppAsync(hotel, stay), stay);
    }

    private async Task<Guid> InHouseAsync(StayHotel hotel)
    {
        var booking = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], cancellationToken: Token);
        var stay = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(stay.Status == HttpStatusCode.Created, stay.ToString());
        var id = stay.Body.GetProperty("id").GetGuid();

        // The consent belongs to the stay's guest profile, known to Guests once the check-in event arrived.
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guests.stay_history WHERE stay_id = @s", Token, ("s", id)),
            count => count > 0,
            Token);
        return id;
    }

    private static async Task<HttpClient> GuestAppAsync(StayHotel hotel, Guid stay)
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

    private static async Task ConsentAsync(HttpClient guest, Guid stay, bool granted)
    {
        var response = await guest.PutJsonAsync("/api/guest/consents", new { type = "AiProcessing", granted }, Token);
        Assert.True(response.Status == HttpStatusCode.OK, $"{stay}: {response}");
    }

    private static async Task<Guid> GuestRequestAsync(HttpClient guest, string description, string category = "Other")
    {
        var created = await guest.PostJsonAsync("/api/guest/requests", new { category, description, language = "de" }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        return created.Body.GetProperty("id").GetGuid();
    }

    /// <summary>The translation job the shared host created from the request's event (outbox).</summary>
    private async Task<Guid> JobAsync(Guid request) =>
        (await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<Guid?>(database.SuperuserConnectionString, "SELECT id FROM concierge.translation_jobs WHERE source_id = @r", Token, ("r", request)),
            id => id is not null,
            Token))!.Value;

    private Task<string> JobStatusAsync(Guid job) =>
        SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT status FROM concierge.translation_jobs WHERE id = @j", Token, ("j", job));

    /// <summary>One run of the translation job for the hotel's property, as the scheduler runs it.</summary>
    private static async Task RunAsync(ApiFactory api, StayHotel hotel, Guid job)
    {
        _ = job;
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new TranslatePendingTexts(), Token);
        Assert.True(result.IsSuccess);
    }

    private static async Task<JsonElement> RowAsync(StayHotel hotel, Guid request)
    {
        var queue = await hotel.Desk.GetJsonAsync("/api/guest-services/requests", Token);
        Assert.True(queue.Status == HttpStatusCode.OK, queue.ToString());
        return queue.Body.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == request);
    }

    private static async Task<JsonElement> TranslationAsync(StayHotel hotel, Guid request)
    {
        var translation = (await RowAsync(hotel, request)).GetProperty("translation");
        Assert.Equal(JsonValueKind.Object, translation.ValueKind);
        return translation;
    }

    private enum ProviderBehaviour
    {
        Answer,
        Throw,
        Hang,
    }

    private sealed record Call(string Text, string Source, string Target);

    /// <summary>Records every call; answers with a numbered text, throws, or hangs until cancelled.</summary>
    private sealed class ScriptedProvider : IAiProvider
    {
        private readonly ConcurrentQueue<Call> _calls = new();

        public ProviderBehaviour Behaviour { get; set; } = ProviderBehaviour.Answer;

        public IReadOnlyList<Call> Calls => [.. _calls];

        public string Name => "Scripted";

        public bool IsSimulated => false;

        public Task<AiTurnResult> CompleteAsync(AiTurnRequest request, CancellationToken cancellationToken) => throw new AiProviderException("Translation tests only.");

        public async Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken)
        {
            _calls.Enqueue(new Call(text, sourceLanguage, targetLanguage));
            switch (Behaviour)
            {
                case ProviderBehaviour.Throw:
                    throw new AiProviderException("Scripted failure.");
                case ProviderBehaviour.Hang:
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                    return string.Empty;
                default:
                    return $"Translation #{_calls.Count}: {text}";
            }
        }
    }
}

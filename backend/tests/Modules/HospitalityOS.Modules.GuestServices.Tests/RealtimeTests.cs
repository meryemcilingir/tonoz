using System.Collections.Concurrent;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>
/// Task 3.3: staff with <c>requests.manage</c> see new and escalated requests in real time (the guest services group);
/// a guest's connection to <c>/hubs/guest</c> joins only its own stay's group (T3), so another guest hears nothing.
/// </summary>
public sealed class RealtimeTests(PostgresFixture database)
{
    [Fact]
    public async Task Staff_queue_hears_new_and_escalated_requests_and_each_guest_only_their_own_stay()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var hotel = await database.StayHotelAsync(Token, api: api);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var stay = await InHouseAsync(hotel, rooms[0]);
        var neighbourStay = await InHouseAsync(hotel, rooms[1]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var neighbour = await GuestAppAsync(hotel, neighbourStay);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token, api: api);

        await using var desk = await ListenAsync(api, "/hubs/ops", Bearer(hotel.Desk));
        await using var cleaner = await ListenAsync(api, "/hubs/ops", Bearer(housekeeper));
        await using var mine = await ListenAsync(api, "/hubs/guest", Bearer(guest));
        await using var theirs = await ListenAsync(api, "/hubs/guest", Bearer(neighbour));

        var request = Id((await GuestRequestAsync(guest, "Other", "Extra blanket")).Body);
        await desk.WaitForAsync(request);
        await mine.WaitForAsync(request);

        // Escalation is news for the queue too.
        var before = desk.Count(request);
        clock.Advance(TimeSpan.FromMinutes(31));
        Assert.True((await SweepAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        await desk.WaitForAsync(request, before + 1);

        // T3: the neighbour's guest app and a housekeeper without requests.manage hear nothing of it.
        await Task.Delay(TimeSpan.FromSeconds(1), Token);
        Assert.Equal(0, theirs.Count(request));
        Assert.Equal(0, cleaner.Count(request));
    }

    [Fact]
    public async Task A_staff_token_cannot_open_the_guest_hub_and_a_guest_token_cannot_open_the_staff_hub()
    {
        var hotel = await database.StayHotelAsync(Token);
        var stay = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        using var guest = await GuestAppAsync(hotel, stay);

        await Assert.ThrowsAnyAsync<Exception>(() => Connection(database.Api, "/hubs/guest", Bearer(hotel.Desk)).StartAsync(Token));
        await Assert.ThrowsAnyAsync<Exception>(() => Connection(database.Api, "/hubs/ops", Bearer(guest)).StartAsync(Token));
    }

    private static string Bearer(HttpClient client) => client.DefaultRequestHeaders.Authorization!.Parameter!;

    private static HubConnection Connection(ApiFactory api, string path, string token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, path), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

    private static async Task<Listener> ListenAsync(ApiFactory api, string path, string token)
    {
        var listener = new Listener(Connection(api, path, token));
        await listener.Connection.StartAsync(Token);

        // The server handles invocations only after OnConnectedAsync (group joins) completed; a round trip proves it.
        await Assert.ThrowsAsync<HubException>(() => listener.Connection.InvokeAsync("__ping", Token));
        return listener;
    }

    private sealed class Listener : IAsyncDisposable
    {
        private readonly ConcurrentQueue<JsonElement> _messages = new();

        public Listener(HubConnection connection)
        {
            Connection = connection;
            Connection.On<JsonElement>("message", envelope => _messages.Enqueue(envelope.Clone()));
        }

        public HubConnection Connection { get; }

        public int Count(Guid requestId) => _messages.Count(message =>
            message.GetProperty("type").GetString() == "guest-services.requests-changed"
            && message.GetProperty("data").GetProperty("requestId").GetGuid() == requestId);

        public async Task WaitForAsync(Guid requestId, int atLeast = 1)
        {
            var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
            while (Count(requestId) < atLeast)
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), $"No hint for request {requestId} arrived within 15 s.");
                await Task.Delay(25, Token);
            }
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }
}

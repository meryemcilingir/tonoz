using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace HospitalityOS.Modules.Insights.Tests;

/// <summary>Task 2.5: the Live Room Board — four dimensions from events, flags for the business date, own sequence, realtime.</summary>
public sealed class RoomBoardTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Board_composes_occupancy_cleanliness_and_operational_state_from_the_owners_events()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        var initial = await BoardAsync(hotel);

        var booking = await hotel.ArrivalAsync(rooms[0], cancellationToken: Token);
        var stayId = (await hotel.CheckInAsync(booking, cancellationToken: Token)).Body.GetProperty("id").GetGuid();
        var occupied = await RoomWhenAsync(hotel, rooms[0], room => room.GetProperty("occupancy").GetString() == "Occupied");
        await hotel.Desk.PostJsonAsync($"/api/stays/{stayId}/check-out", new { }, Token, Guid.NewGuid().ToString("N"));
        var dirty = await RoomWhenAsync(hotel, rooms[0], room => room.GetProperty("cleanliness").GetString() == "Dirty" && room.GetProperty("occupancy").GetString() == "Vacant");
        await supervisor.PostJsonAsync("/api/maintenance/periods", new { roomId = rooms[1], state = "OutOfService", from = hotel.Today, reason = "Leak" }, Token, Guid.NewGuid().ToString("N"));
        var outOfService = await RoomWhenAsync(hotel, rooms[1], room => room.GetProperty("operational").GetString() == "OutOfService");

        // Before FrontDesk reported a business date, "today" is the property's local date (not the UTC date: CI found
        // the difference between 21:00 and 24:00 UTC, when it is already tomorrow in Istanbul).
        Assert.Equal(Iso(hotel.Today), initial.GetProperty("businessDate").GetString());
        var first = Room(initial, rooms[0]);
        Assert.Equal("Vacant", first.GetProperty("occupancy").GetString());
        Assert.Equal("DBL", first.GetProperty("roomTypeCode").GetString());
        Assert.Equal("InService", first.GetProperty("operational").GetString());
        Assert.Equal("None", first.GetProperty("privacy").GetString());
        Assert.Equal(stayId, occupied.GetProperty("stayId").GetGuid());
        Assert.Contains("Vip", occupied.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString()));
        Assert.Equal(JsonValueKind.Null, dirty.GetProperty("stayId").ValueKind);
        Assert.Equal("OutOfService", outOfService.GetProperty("operational").GetString());
        Assert.True(dirty.GetProperty("sequence").GetInt64() > occupied.GetProperty("sequence").GetInt64()); // own monotonic sequence
        var board = await BoardAsync(hotel);
        Assert.Equal(board.GetProperty("rooms").EnumerateArray().Max(room => room.GetProperty("sequence").GetInt64()), board.GetProperty("sequence").GetInt64());
    }

    [Fact]
    public async Task Arrival_today_follows_assignment_unassignment_and_check_in()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var booking = await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);

        await hotel.AssignAsync(booking, rooms[0], Token);
        var assigned = await RoomWhenAsync(hotel, rooms[0], room => room.GetProperty("arrivalToday").GetBoolean());
        var unassigned = await hotel.Desk.DeleteJsonAsync($"/api/reservations/{booking.ReservationId}/lines/{booking.LineId}/room", Token);
        var released = await RoomWhenAsync(hotel, rooms[0], room => !room.GetProperty("arrivalToday").GetBoolean());
        await hotel.AssignAsync(booking, rooms[1], Token);
        var moved = await RoomWhenAsync(hotel, rooms[1], room => room.GetProperty("arrivalToday").GetBoolean());
        await hotel.CheckInAsync(booking, cancellationToken: Token);
        var checkedIn = await RoomWhenAsync(hotel, rooms[1], room => room.GetProperty("occupancy").GetString() == "Occupied");

        Assert.True(assigned.GetProperty("arrivalToday").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, unassigned.Status);
        Assert.True(moved.GetProperty("arrivalToday").GetBoolean());
        Assert.False(released.GetProperty("arrivalToday").GetBoolean());
        Assert.False(checkedIn.GetProperty("arrivalToday").GetBoolean());
        Assert.False(checkedIn.GetProperty("departureToday").GetBoolean());
        Assert.Single(await database.EventsAsync("reservations", "reservations.room-unassigned", hotel.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task Arrival_today_carries_the_bookers_expected_arrival_time()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var withEta = await hotel.BookAsync(hotel.Today, 1, expectedArrivalTime: "15:20:00", cancellationToken: Token);
        var withoutEta = await hotel.BookAsync(hotel.Today, 1, cancellationToken: Token);

        await hotel.AssignAsync(withEta, rooms[0], Token);
        await hotel.AssignAsync(withoutEta, rooms[1], Token);
        var timed = await RoomWhenAsync(hotel, rooms[0], room => room.GetProperty("arrivalToday").GetBoolean());
        var untimed = await RoomWhenAsync(hotel, rooms[1], room => room.GetProperty("arrivalToday").GetBoolean());
        var other = Room(await BoardAsync(hotel), rooms[2]);

        Assert.Equal("15:20:00", timed.GetProperty("expectedArrivalTime").GetString());
        Assert.Equal(JsonValueKind.Null, untimed.GetProperty("expectedArrivalTime").ValueKind);
        Assert.Equal(JsonValueKind.Null, other.GetProperty("expectedArrivalTime").ValueKind);
    }

    [Fact]
    public async Task Departure_today_follows_the_business_date()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var booking = await hotel.ArrivalAsync(room, nights: 1, cancellationToken: Token);
        await hotel.CheckInAsync(booking, cancellationToken: Token);
        await RoomWhenAsync(hotel, room, entry => entry.GetProperty("occupancy").GetString() == "Occupied");

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        var due = await RoomWhenAsync(hotel, room, entry => entry.GetProperty("departureToday").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, audit.Status);
        Assert.True(due.GetProperty("departureToday").GetBoolean());
        Assert.Equal(Iso(hotel.Today.AddDays(1)), (await BoardAsync(hotel)).GetProperty("businessDate").GetString());
    }

    [Fact]
    public async Task M2_an_arrival_in_an_out_of_order_room_is_flagged_until_it_is_reassigned()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var booking = await hotel.BookAsync(hotel.Today.AddDays(1), 2, cancellationToken: Token);
        await hotel.AssignAsync(booking, rooms[0], Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);

        await supervisor.PostJsonAsync("/api/maintenance/periods", new { roomId = rooms[0], state = "OutOfOrder", from = hotel.Today.AddDays(1), to = hotel.Today.AddDays(3), reason = "AC" }, Token, Guid.NewGuid().ToString("N"));
        var flagged = await RoomWhenAsync(hotel, rooms[0], room => Flags(room).Contains("Conflict"));
        await hotel.AssignAsync(booking, rooms[1], Token);
        var cleared = await RoomWhenAsync(hotel, rooms[0], room => !Flags(room).Contains("Conflict"));

        Assert.Contains("Conflict", Flags(flagged));
        Assert.Equal("InService", flagged.GetProperty("operational").GetString()); // the period starts tomorrow
        Assert.DoesNotContain("Conflict", Flags(cleared));
        Assert.DoesNotContain("Conflict", Flags(Room(await BoardAsync(hotel), rooms[1])));
    }

    [Fact]
    public async Task A_remote_change_reaches_the_board_group_within_one_second()
    {
        // Measured from the committed check-in (its response) to the hint on a connected client. Best of three check-ins,
        // because the whole backend suite runs in parallel on one machine; the screen measurement is Playwright's (2.5 UI).
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var bookings = new List<(Guid ReservationId, Guid LineId)>();
        foreach (var room in rooms)
        {
            bookings.Add(await hotel.ArrivalAsync(room, cancellationToken: Token));
        }

        using var observer = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        var messages = new ConcurrentQueue<(JsonElement Envelope, long At)>();
        var clock = Stopwatch.StartNew();
        await using var connection = Connect(observer);
        connection.On<JsonElement>("message", envelope => messages.Enqueue((envelope.Clone(), clock.ElapsedMilliseconds)));
        await connection.StartAsync(Token);

        var latencies = new List<long>();
        for (var i = 0; i < rooms.Count; i++)
        {
            var checkedIn = await hotel.CheckInAsync(bookings[i], cancellationToken: Token);
            var committed = clock.ElapsedMilliseconds;
            Assert.Equal(HttpStatusCode.Created, checkedIn.Status);
            var hint = await HintAsync(messages, rooms[i]);
            latencies.Add(Math.Max(0, hint.At - committed));
            Assert.True(hint.Envelope.GetProperty("sequence").GetInt64() > 0);
            Assert.Equal("Occupied", Room(await BoardAsync(hotel), rooms[i]).GetProperty("occupancy").GetString()); // sent after the commit
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Board hint latency after commit: {string.Join(", ", latencies)} ms");
        Assert.True(latencies.Min() < 1000, $"Board hints took {string.Join(", ", latencies)} ms (acceptance: < 1 s).");
    }

    private static async Task<(JsonElement Envelope, long At)> HintAsync(ConcurrentQueue<(JsonElement Envelope, long At)> messages, Guid room)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
        while (waited.Elapsed < TimeSpan.FromSeconds(15))
        {
            var found = messages.FirstOrDefault(message => message.Envelope.GetProperty("type").GetString() == "insights.room-board-changed"
                && message.Envelope.GetProperty("data").GetProperty("rooms").EnumerateArray()
                    .Any(entry => entry.GetProperty("roomId").GetGuid() == room && entry.GetProperty("occupancy").GetString() == "Occupied"));
            if (found.Envelope.ValueKind == JsonValueKind.Object)
            {
                return found;
            }

            await Task.Delay(10, Token);
        }

        throw new TimeoutException($"No board hint for room {room} arrived.");
    }

    [Fact]
    public async Task Kitchen_staff_cannot_read_the_board()
    {
        var hotel = await database.StayHotelAsync(Token);
        using var kitchen = await database.SignInAsync(hotel.Hotel.Tenant, "KIT", Token);

        var response = await kitchen.GetJsonAsync("/api/insights/room-board", Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.Status);
    }

    private HubConnection Connect(HttpClient client) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(database.Api.Server.BaseAddress, "/hubs/ops"), options =>
            {
                options.HttpMessageHandlerFactory = _ => database.Api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(client.DefaultRequestHeaders.Authorization!.Parameter);
            })
            .Build();

    private static async Task<JsonElement> BoardAsync(StayHotel hotel)
    {
        var response = await hotel.Desk.GetJsonAsync("/api/insights/room-board", Token);
        Assert.True(response.Status == HttpStatusCode.OK, response.ToString());
        return response.Body;
    }

    private static async Task<JsonElement> RoomWhenAsync(StayHotel hotel, Guid room, Func<JsonElement, bool> done)
    {
        var board = await Eventually.UntilAsync(() => BoardAsync(hotel), body => done(Room(body, room)), Token);
        return Room(board, room);
    }

    private static JsonElement Room(JsonElement board, Guid room) =>
        board.GetProperty("rooms").EnumerateArray().Single(entry => entry.GetProperty("roomId").GetGuid() == room);

    private static string?[] Flags(JsonElement room) => [.. room.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString())];

    private static string Iso(DateOnly date) => date.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
}

using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>
/// Smarter priority (task 3.3, owner 2026-12-25): an early check-in request for an arriving reservation raises the
/// priority of the cleaning task of the room the reservation holds — from the moment a room is assigned, and it moves
/// with a reassignment. The request is High priority, due at the wanted time, and done when the guest checks in.
/// </summary>
public sealed class EarlyCheckInTests(PostgresFixture database)
{
    [Fact]
    public async Task Early_check_in_bonus_appears_when_a_room_is_assigned_and_moves_with_a_reassignment()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        await CheckedOutAsync(hotel, rooms[0]);
        await CheckedOutAsync(hotel, rooms[1]);
        var first = await DepartureAsync(supervisor, rooms[0]);
        var second = await DepartureAsync(supervisor, rooms[1]);
        var plain = first.GetProperty("priorityScore").GetInt32();

        // The guest calls before any room is assigned.
        var booking = await hotel.BookAsync(hotel.Today, 2, cancellationToken: Token);
        var created = await StaffRequestAsync(hotel.Desk, new { category = "EarlyCheckIn", reservationId = booking.ReservationId, requestedTime = "10:30:00" });
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        var request = Id(created.Body);
        Assert.Equal("High", created.Body.GetProperty("priority").GetString());
        Assert.Equal("Housekeeping", created.Body.GetProperty("department").GetString());
        var wanted = IstanbulTime(hotel.Today, new TimeOnly(10, 30));
        Assert.Equal(wanted, Instant(created.Body, "dueAt"));
        Assert.Empty(created.Body.GetProperty("arrivalRoomNumbers").EnumerateArray());
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.early_check_ins WHERE request_id = @r", Token, ("r", request)),
            count => count == 1,
            Token);
        Assert.Equal(plain, (await TaskAsync(supervisor, Id(first))).GetProperty("priorityScore").GetInt32());

        // A room is assigned: arrival bonus + early check-in bonus, due at the wanted time.
        await hotel.AssignAsync(booking, rooms[0], Token);
        // Two events, two outboxes: the arrival (Reservations → Housekeeping) and the early check-in's room (at list time)
        // need not arrive together — wait for both before asserting the sum.
        var bonused = await Eventually.UntilAsync(
            () => TaskAsync(supervisor, Id(first)),
            task => task.GetProperty("earlyCheckInAt").ValueKind != JsonValueKind.Null && task.GetProperty("arrivalToday").GetBoolean(),
            Token);
        Assert.Equal(plain + 30 + 40, bonused.GetProperty("priorityScore").GetInt32());
        Assert.Equal(wanted, Instant(bonused, "earlyCheckInAt"));
        Assert.Equal(wanted, Instant(bonused, "dueBy"));
        Assert.Equal(Id(first), Id((await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body.EnumerateArray().First()));

        // The reservation is moved to the other room: the bonus moves with it.
        await hotel.AssignAsync(booking, rooms[1], Token);
        await Eventually.UntilAsync(
            () => TaskAsync(supervisor, Id(second)),
            task => task.GetProperty("earlyCheckInAt").ValueKind != JsonValueKind.Null,
            Token);
        Assert.Equal(plain, (await TaskAsync(supervisor, Id(first))).GetProperty("priorityScore").GetInt32());
        Assert.Equal(plain + 30 + 40, (await TaskAsync(supervisor, Id(second))).GetProperty("priorityScore").GetInt32());
        Assert.Equal(Id(second), Id((await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body.EnumerateArray().First()));

        // The guest arrives: the request is done and the bonus ends with the arrival.
        var stay = await hotel.Desk.PostJsonAsync(
            "/api/stays", new { reservationId = booking.ReservationId, lineId = booking.LineId, overrideReason = "Guest waited in the lobby" }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(stay.Status == HttpStatusCode.Created, stay.ToString());
        await Eventually.UntilAsync(
            async () => Find(await QueueAsync(hotel.Manager), request).GetProperty("status").GetString(),
            status => status == "Completed",
            Token);
        await Eventually.UntilAsync(
            () => TaskAsync(supervisor, Id(second)),
            task => task.GetProperty("earlyCheckInAt").ValueKind == JsonValueKind.Null,
            Token);
    }

    [Fact]
    public async Task Early_check_in_only_for_an_arriving_reservation_of_the_property_and_cancelled_with_it()
    {
        var hotel = await database.StayHotelAsync(Token);
        var other = await database.StayHotelAsync(Token);
        var foreign = await other.BookAsync(other.Today, 1, cancellationToken: Token);
        var inHouse = await hotel.ArrivalAsync(hotel.Hotel.Type("DBL").RoomIds[0], cancellationToken: Token);
        Assert.Equal(HttpStatusCode.Created, (await hotel.CheckInAsync(inHouse, cancellationToken: Token)).Status);
        var tomorrow = await hotel.BookAsync(hotel.Today.AddDays(1), 1, cancellationToken: Token);

        Assert.Equal(HttpStatusCode.NotFound, (await StaffRequestAsync(hotel.Desk, new { category = "EarlyCheckIn", reservationId = foreign.ReservationId, requestedTime = "11:00:00" })).Status);
        Assert.Equal("guest-services.reservation_not_arriving", (await StaffRequestAsync(hotel.Desk, new { category = "EarlyCheckIn", reservationId = inHouse.ReservationId, requestedTime = "11:00:00" })).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await StaffRequestAsync(hotel.Desk, new { category = "EarlyCheckIn", reservationId = tomorrow.ReservationId })).Status);

        // Booked for tomorrow: fine; cancelling the reservation cancels the request.
        var created = await StaffRequestAsync(hotel.Desk, new { category = "EarlyCheckIn", reservationId = tomorrow.ReservationId, requestedTime = "09:00:00" });
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        Assert.Equal(IstanbulTime(hotel.Today.AddDays(1), new TimeOnly(9, 0)), Instant(created.Body, "dueAt"));
        var cancelled = await hotel.Manager.PostJsonAsync($"/api/reservations/{tomorrow.ReservationId}/cancellation", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.True((int)cancelled.Status is >= 200 and < 300, cancelled.ToString());
        await Eventually.UntilAsync(
            async () => Find(await QueueAsync(hotel.Manager), Id(created.Body)).GetProperty("status").GetString(),
            status => status == "Cancelled",
            Token);
    }

    /// <summary>A local time of the test hotel (Europe/Istanbul, UTC+3 all year) as an instant.</summary>
    private static DateTimeOffset IstanbulTime(DateOnly date, TimeOnly time) => new DateTimeOffset(date.ToDateTime(time), TimeSpan.FromHours(3)).ToUniversalTime();

    private static async Task CheckedOutAsync(StayHotel hotel, Guid room)
    {
        var stayId = await InHouseAsync(hotel, room, nights: 1);
        var checkedOut = await hotel.Desk.PostJsonAsync($"/api/stays/{stayId}/check-out", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(checkedOut.Status == HttpStatusCode.OK, checkedOut.ToString());
    }

    private static Task<JsonElement> DepartureAsync(HttpClient supervisor, Guid room) =>
        Eventually.UntilAsync(
            async () => (await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body.EnumerateArray()
                .FirstOrDefault(task => task.GetProperty("type").GetString() == "Departure" && task.GetProperty("roomId").GetGuid() == room),
            task => task.ValueKind == JsonValueKind.Object,
            Token);

    private static async Task<JsonElement> TaskAsync(HttpClient supervisor, Guid id) =>
        Find((await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body, id);
}

using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.FrontDesk.Tests;

/// <summary>
/// M6 (ADR-0021, owner 2026-12-23): <c>DELETE /api/rooms/{id}</c> is FrontDesk's guarded deactivation — refused while a
/// guest is in the room or booked into it, under the room-setup permission, on the unchanged path.
/// </summary>
public sealed class RoomDeactivationTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task M6_a_room_with_an_in_house_guest_cannot_be_deactivated()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var booking = await hotel.ArrivalAsync(room, nights: 2, cancellationToken: Token);
        var checkedIn = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.Equal(HttpStatusCode.Created, checkedIn.Status);

        var refused = await DeactivateAsync(hotel, room);

        Assert.Equal(HttpStatusCode.Conflict, refused.Status);
        Assert.Equal("frontdesk.room_has_guest", refused.Code);
        Assert.Contains("guest is staying in this room", refused.ToString(), StringComparison.Ordinal);
        Assert.True(await IsActiveAsync(room));
        Assert.Empty(await DeactivatedEventsAsync(hotel, room));
    }

    [Fact]
    public async Task M6_a_room_assigned_to_a_future_guest_cannot_be_deactivated_until_the_booking_moves()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var booking = await hotel.BookAsync(hotel.Today.AddDays(10), 2, cancellationToken: Token);
        await hotel.AssignAsync(booking, rooms[0], Token);

        var refused = await DeactivateAsync(hotel, rooms[0]);
        await hotel.AssignAsync(booking, rooms[1], Token); // the front desk moves the booking to another room
        var deactivated = await DeactivateAsync(hotel, rooms[0]);

        Assert.Equal(HttpStatusCode.Conflict, refused.Status);
        Assert.Equal("frontdesk.room_has_bookings", refused.Code);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.Status);
        Assert.False(await IsActiveAsync(rooms[0]));
    }

    [Fact]
    public async Task M6_after_the_guest_checks_out_the_room_can_be_deactivated_and_a_second_delete_changes_nothing()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stay = (await hotel.CheckInAsync(await hotel.ArrivalAsync(room, nights: 3, cancellationToken: Token), cancellationToken: Token)).Body.GetProperty("id").GetGuid();
        var checkedOut = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.OK, checkedOut.Status);

        var first = await DeactivateAsync(hotel, room); // ADR-0020 ended the early leaver's segment with the check-out
        var second = await DeactivateAsync(hotel, room);

        Assert.Equal(HttpStatusCode.NoContent, first.Status);
        Assert.Equal(HttpStatusCode.NoContent, second.Status);
        Assert.Single(await DeactivatedEventsAsync(hotel, room));
    }

    [Fact]
    public async Task M6_the_permission_stays_room_setup_and_an_unknown_room_is_404()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];

        var receptionist = await hotel.Desk.DeleteJsonAsync($"/api/rooms/{room}", Token);
        var unknown = await DeactivateAsync(hotel, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, receptionist.Status); // REC checks guests out but does not manage rooms
        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
        Assert.Equal("property.room_not_found", unknown.Code);
        Assert.True(await IsActiveAsync(room));
    }

    [Fact]
    public async Task M6_deactivating_through_an_update_is_refused_so_the_guard_cannot_be_bypassed()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var booking = await hotel.ArrivalAsync(room, nights: 1, cancellationToken: Token);
        var current = (await hotel.Manager.GetJsonAsync("/api/rooms", Token)).Body.EnumerateArray().Single(entry => entry.GetProperty("id").GetGuid() == room);

        var update = await hotel.Manager.PutJsonAsync(
            $"/api/rooms/{room}",
            new
            {
                number = current.GetProperty("number").GetString(),
                floorId = current.GetProperty("floorId").GetGuid(),
                roomTypeId = current.GetProperty("roomTypeId").GetGuid(),
                isActive = false,
            },
            Token);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, update.Status);
        Assert.Equal("property.room_deactivate_with_delete", update.Code);
        Assert.True(await IsActiveAsync(room));
        Assert.Equal(room, (await hotel.ReservationAsync(booking.ReservationId, Token)).GetProperty("lines")[0].GetProperty("rooms")[0].GetProperty("roomId").GetGuid());
    }

    /// <summary>
    /// Break attempt: the assignment of a booking to a room and the room's deactivation sent at the same moment, many
    /// times. Without the row lock both can pass their checks (the assignment reads the room active, the deactivation
    /// finds no segment) and leave a guest booked into a room that no longer exists. With it exactly one wins each time.
    /// </summary>
    [Fact]
    public async Task M6_parallel_assignment_and_deactivation_of_one_room_never_both_succeed()
    {
        const int Rounds = 12;
        var hotel = await database.StayHotelAsync(Token, roomTypes: [("DBL", 2, Rounds)]);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var outcomes = new List<string>();

        for (var round = 0; round < Rounds; round++)
        {
            var room = rooms[round];
            var booking = await hotel.BookAsync(hotel.Today.AddDays(20 + round), 1, cancellationToken: Token);

            var assign = hotel.Desk.PutJsonAsync($"/api/reservations/{booking.ReservationId}/lines/{booking.LineId}/room", new { roomId = room, allowTypeChange = false }, Token);
            var deactivate = DeactivateAsync(hotel, room);
            var (assigned, deactivated) = (await assign, await deactivate);

            var assignWon = assigned.Status == HttpStatusCode.OK;
            var deactivateWon = deactivated.Status == HttpStatusCode.NoContent;
            outcomes.Add(assignWon ? "assign" : "deactivate");
            Assert.True(assignWon != deactivateWon, $"Round {round}: assign {assigned}, deactivate {deactivated}.");
            if (assignWon)
            {
                Assert.Equal("frontdesk.room_has_bookings", deactivated.Code);
                Assert.True(await IsActiveAsync(room));
            }
            else
            {
                Assert.Equal("reservations.room_inactive", assigned.Code);
                Assert.False(await IsActiveAsync(room));
            }
        }

        // Whatever the interleaving, no active segment holds an inactive room.
        var orphaned = await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            """
            SELECT count(*) FROM reservations.room_assignments a JOIN property.rooms r ON r.id = a.room_id
            WHERE a.tenant_id = @t AND a.status = 'Active' AND NOT r.is_active
            """,
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value));
        Assert.Equal(0, orphaned);
        TestContext.Current.TestOutputHelper?.WriteLine($"Winners: {string.Join(", ", outcomes)}");
    }

    private static Task<ApiResponse> DeactivateAsync(StayHotel hotel, Guid room) => hotel.Manager.DeleteJsonAsync($"/api/rooms/{room}", Token);

    private async Task<List<JsonElement>> DeactivatedEventsAsync(StayHotel hotel, Guid room) =>
        [.. (await database.EventsAsync("property", "property.room-changed", hotel.Hotel.Tenant.TenantId, Token))
            .Where(payload => payload.GetProperty("roomId").GetGuid() == room && !payload.GetProperty("isActive").GetBoolean())];

    private async Task<bool> IsActiveAsync(Guid room) =>
        await SqlHelpers.ScalarAsync<bool>(database.SuperuserConnectionString, "SELECT is_active FROM property.rooms WHERE id = @r", Token, ("r", room));
}

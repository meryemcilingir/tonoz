using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Npgsql;

namespace HospitalityOS.Modules.Reservations.Tests;

/// <summary>Task 1.7: room assignment — R6 (no overlap, EXCLUDE constraint as final guard), R7, auto-suggest, modification.</summary>
public sealed class AssignmentTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Assigning_a_room_holds_it_for_the_stay_and_publishes_room_assigned()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var arrival = booking.Today.AddDays(5);
        var reservation = await booking.BookAsync(arrival, 2, cancellationToken: Token);
        var room = booking.Hotel.Type("DBL").RoomIds[0];

        var assigned = await AssignAsync(booking, reservation, room);

        var segment = assigned.Body.GetProperty("lines")[0].GetProperty("rooms")[0];
        Assert.Equal(room, segment.GetProperty("roomId").GetGuid());
        Assert.Equal(Bookings.Iso(arrival), segment.GetProperty("from").GetString());
        Assert.Equal(Bookings.Iso(arrival.AddDays(2)), segment.GetProperty("to").GetString());
        Assert.False(segment.GetProperty("isTypeChange").GetBoolean());
        Assert.Single(await database.EventsAsync("reservations", "reservations.room-assigned", booking.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task R6_overlapping_assignment_is_refused_but_back_to_back_stays_share_the_room()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var arrival = booking.Today.AddDays(5);
        var room = booking.Hotel.Type("DBL").RoomIds[0];
        var first = await booking.BookAsync(arrival, 2, cancellationToken: Token);
        var overlapping = await booking.BookAsync(arrival.AddDays(1), 2, cancellationToken: Token);
        var backToBack = await booking.BookAsync(arrival.AddDays(2), 1, cancellationToken: Token);
        await AssignAsync(booking, first, room);

        var refused = await AssignAsync(booking, overlapping, room);
        var accepted = await AssignAsync(booking, backToBack, room);

        Assert.Equal(HttpStatusCode.Conflict, refused.Status);
        Assert.Equal("reservations.room_already_assigned", refused.Code);
        Assert.Equal(HttpStatusCode.OK, accepted.Status);
    }

    [Fact]
    public async Task R6_overlapping_assignment_inserted_with_raw_sql_is_rejected_by_the_database()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var arrival = booking.Today.AddDays(5);
        var room = booking.Hotel.Type("DBL").RoomIds[0];
        var first = await booking.BookAsync(arrival, 3, cancellationToken: Token);
        var second = await booking.BookAsync(arrival, 1, cancellationToken: Token);
        await AssignAsync(booking, first, room);

        // Past the application: the exclusion constraint itself must refuse the overlap.
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await using (var tenant = new NpgsqlCommand("SELECT set_config('app.tenant_id', @t::text, true)", connection, transaction))
        {
            tenant.Parameters.AddWithValue("t", booking.Hotel.Tenant.TenantId.Value);
            tenant.BindRunClock();
            await tenant.ExecuteNonQueryAsync(Token);
        }

        await using var insert = new NpgsqlCommand(
            """
            INSERT INTO reservations.room_assignments (id, tenant_id, property_id, reservation_id, line_id, room_id, room_type_id,
                is_type_change, from_date, to_date, status, assigned_at, assigned_by)
            VALUES (gen_random_uuid(), @t, @p, @r, @l, @room, @type, false, @from, @to, 'Active', @now, NULL)
            """,
            connection,
            transaction);
        insert.Parameters.AddWithValue("t", booking.Hotel.Tenant.TenantId.Value);
        insert.Parameters.AddWithValue("p", booking.Hotel.Tenant.PropertyId.Value);
        insert.Parameters.AddWithValue("r", second.GetProperty("id").GetGuid());
        insert.Parameters.AddWithValue("l", second.GetProperty("lines")[0].GetProperty("id").GetGuid());
        insert.Parameters.AddWithValue("room", room);
        insert.Parameters.AddWithValue("type", booking.Type("DBL"));
        insert.Parameters.AddWithValue("from", arrival.AddDays(1));
        insert.Parameters.AddWithValue("to", arrival.AddDays(2));
        insert.BindRunClock();
        var exception = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Token));

        Assert.Equal(PostgresErrorCodes.ExclusionViolation, exception.SqlState); // 23P01
    }

    [Fact]
    public async Task R6_parallel_assignments_of_the_same_room_only_one_succeeds()
    {
        var booking = await Bookings.HotelAsync(database, Token, "REC", ("DBL", 2, 10));
        var arrival = booking.Today.AddDays(8);
        var room = booking.Hotel.Type("DBL").RoomIds[0];
        var reservations = new List<JsonElement>();
        for (var i = 0; i < 8; i++)
        {
            reservations.Add(await booking.BookAsync(arrival, 2, cancellationToken: Token));
        }

        var responses = await Task.WhenAll(reservations.Select(reservation => AssignAsync(booking, reservation, room)));

        Assert.Single(responses, response => response.Status == HttpStatusCode.OK);
        Assert.All(responses.Where(response => response.Status != HttpStatusCode.OK), response => Assert.Equal("reservations.room_already_assigned", response.Code));
    }

    [Fact]
    public async Task R7_another_room_type_needs_an_explicit_type_change_and_inventory_stays_on_the_booked_type()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var arrival = booking.Today.AddDays(5);
        var reservation = await booking.BookAsync(arrival, 1, cancellationToken: Token);
        var suite = booking.Hotel.Type("STE").RoomIds[0];

        var refused = await AssignAsync(booking, reservation, suite);
        var upgraded = await AssignAsync(booking, reservation, suite, allowTypeChange: true);

        Assert.Equal("reservations.room_type_mismatch", refused.Code);
        Assert.True(upgraded.Body.GetProperty("lines")[0].GetProperty("rooms")[0].GetProperty("isTypeChange").GetBoolean());
        Assert.Equal("1", await booking.SoldAsync("DBL", Token, arrival));
        Assert.Equal("0", await booking.SoldAsync("STE", Token, arrival));
    }

    [Fact]
    public async Task Suggestions_are_free_rooms_of_the_booked_type()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var arrival = booking.Today.AddDays(5);
        var dbl = booking.Hotel.Type("DBL").RoomIds;
        var first = await booking.BookAsync(arrival, 2, cancellationToken: Token);
        var second = await booking.BookAsync(arrival, 2, cancellationToken: Token);
        await AssignAsync(booking, first, dbl[0]);

        var suggestions = await booking.Client.GetJsonAsync($"/api/reservations/{Id(second)}/lines/{LineId(second)}/room-suggestions", Token);

        Assert.Equal(dbl.Skip(1), suggestions.Body.EnumerateArray().Select(room => room.GetProperty("roomId").GetGuid()));
    }

    [Fact]
    public async Task R5_a_modified_stay_keeps_its_room_when_free_and_loses_it_otherwise_cancellation_releases_it()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var arrival = booking.Today.AddDays(5);
        var room = booking.Hotel.Type("DBL").RoomIds[0];
        var reservation = await booking.BookAsync(arrival, 2, cancellationToken: Token);
        var other = await booking.BookAsync(arrival.AddDays(3), 1, cancellationToken: Token);
        var assigned = await AssignAsync(booking, reservation, room);
        await AssignAsync(booking, other, room);

        var longer = await ModifyAsync(booking, assigned.Body, arrival, arrival.AddDays(3));  // still free: nights 5, 6, 7
        var tooLong = await ModifyAsync(booking, longer.Body, arrival, arrival.AddDays(4));   // night 8 belongs to "other"
        var cancelled = await booking.Client.PostJsonAsync($"/api/reservations/{Id(other)}/cancellation", new { }, Token);

        Assert.Equal(Bookings.Iso(arrival.AddDays(3)), longer.Body.GetProperty("lines")[0].GetProperty("rooms")[0].GetProperty("to").GetString());
        Assert.Empty(tooLong.Body.GetProperty("lines")[0].GetProperty("rooms").EnumerateArray());
        Assert.Empty(cancelled.Body.GetProperty("lines")[0].GetProperty("rooms").EnumerateArray());
    }

    [Fact]
    public async Task Housekeeping_supervisor_may_not_assign_rooms()
    {
        var booking = await Bookings.HotelAsync(database, Token);
        var reservation = await booking.BookAsync(booking.Today.AddDays(5), 1, cancellationToken: Token);
        using var supervisor = await database.SignInAsync(booking.Hotel.Tenant, "HKS", Token);

        var response = await supervisor.PutJsonAsync(
            $"/api/reservations/{Id(reservation)}/lines/{LineId(reservation)}/room",
            new { roomId = booking.Hotel.Type("DBL").RoomIds[0], allowTypeChange = false },
            Token);

        Assert.Equal(HttpStatusCode.Forbidden, response.Status);
    }

    private static Guid Id(JsonElement reservation) => reservation.GetProperty("id").GetGuid();

    private static Guid LineId(JsonElement reservation) => reservation.GetProperty("lines")[0].GetProperty("id").GetGuid();

    private static Task<ApiResponse> AssignAsync(BookingHotel booking, JsonElement reservation, Guid room, bool allowTypeChange = false) =>
        booking.Client.PutJsonAsync($"/api/reservations/{Id(reservation)}/lines/{LineId(reservation)}/room", new { roomId = room, allowTypeChange }, Token);

    private static Task<ApiResponse> ModifyAsync(BookingHotel booking, JsonElement reservation, DateOnly arrival, DateOnly departure) =>
        booking.Client.PutJsonAsync(
            $"/api/reservations/{Id(reservation)}",
            new
            {
                version = reservation.GetProperty("version").GetUInt32(),
                arrival,
                departure,
                lines = new[] { new { lineId = LineId(reservation), roomTypeId = booking.Type("DBL"), ratePlanId = reservation.GetProperty("lines")[0].GetProperty("ratePlanId").GetGuid(), adults = 2, children = 0 } },
            },
            Token);
}

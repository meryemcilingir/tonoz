using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Npgsql;

namespace HospitalityOS.Modules.Housekeeping.Tests;

/// <summary>Task 2.1: cleanliness dimension, departure and stayover tasks, H1–H3 and FrontDesk's readiness query (F1).</summary>
public sealed class HousekeepingTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task H1_check_out_makes_the_room_dirty_with_exactly_one_departure_task()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stayId = await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);

        var task = await DepartureTaskAsync(supervisor, room);

        Assert.Equal("Open", task.GetProperty("status").GetString());
        Assert.Equal(stayId, task.GetProperty("stayId").GetGuid());
        Assert.Equal("Dirty", task.GetProperty("roomCleanliness").GetString());
        Assert.Equal(50 + 20, task.GetProperty("priorityScore").GetInt32()); // departure + VIP bonus (the booker has VIP level 1)
        Assert.Single(await database.EventsAsync("housekeeping", "housekeeping.cleaning-task-created", hotel.Hotel.Tenant.TenantId, Token));
        var changed = Assert.Single(await database.EventsAsync("housekeeping", "housekeeping.room-cleanliness-changed", hotel.Hotel.Tenant.TenantId, Token));
        Assert.Equal("Dirty", changed.GetProperty("state").GetString());
    }

    [Fact]
    public async Task H1_the_database_refuses_a_second_departure_task_for_the_same_stay()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stayId = await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        await DepartureTaskAsync(supervisor, room);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => InsertTaskAsync(hotel, room, "Departure", stayId, hotel.Today));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
        Assert.Equal("ux_cleaning_tasks_departure", exception.ConstraintName);
    }

    [Fact]
    public async Task H2_claim_start_complete_and_inspect_walk_the_room_from_dirty_to_inspected()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var id = Id(await DepartureTaskAsync(supervisor, room));

        var completeTooEarly = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/completion", new { }, Token);
        var claimed = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/claim", new { }, Token);
        var completeBeforeStart = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/completion", new { }, Token);
        var started = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        var inspectTooEarly = await supervisor.PostJsonAsync($"/api/housekeeping/tasks/{id}/inspection", new { result = "Passed" }, Token);
        var completed = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/completion", new { }, Token);
        var awaiting = await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token);
        var inspected = await supervisor.PostJsonAsync($"/api/housekeeping/tasks/{id}/inspection", new { result = "Passed" }, Token);
        var again = await supervisor.PostJsonAsync($"/api/housekeeping/tasks/{id}/inspection", new { result = "Passed" }, Token);

        Assert.Equal("housekeeping.not_your_task", completeTooEarly.Code);
        Assert.Equal("Assigned", claimed.Body.GetProperty("status").GetString());
        Assert.Equal("housekeeping.invalid_task_transition", completeBeforeStart.Code);
        Assert.Equal("Cleaning", started.Body.GetProperty("roomCleanliness").GetString());
        Assert.Equal("housekeeping.not_inspectable", inspectTooEarly.Code);
        Assert.Equal("Clean", completed.Body.GetProperty("roomCleanliness").GetString());
        Assert.True(Find(awaiting.Body, id).GetProperty("awaitingInspection").GetBoolean()); // the seeded property requires inspection
        Assert.Equal("Inspected", inspected.Body.GetProperty("roomCleanliness").GetString());
        Assert.Equal("housekeeping.already_inspected", again.Code);
        var states = await database.EventsAsync("housekeeping", "housekeeping.room-cleanliness-changed", hotel.Hotel.Tenant.TenantId, Token);
        Assert.Equal(["Dirty", "Cleaning", "Clean", "Inspected"], states.Select(item => item.GetProperty("state").GetString()));
        Assert.Single(await database.EventsAsync("housekeeping", "housekeeping.cleaning-task-completed", hotel.Hotel.Tenant.TenantId, Token));
    }

    [Fact]
    public async Task H2_a_failed_inspection_makes_the_room_dirty_and_gives_the_housekeeper_a_touch_up()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var id = Id(await DepartureTaskAsync(supervisor, room));
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/claim", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/completion", new { }, Token);

        var failed = await supervisor.PostJsonAsync($"/api/housekeeping/tasks/{id}/inspection", new { result = "Failed", notes = "Bathroom mirror" }, Token);
        var mine = await housekeeper.GetJsonAsync("/api/housekeeping/tasks/mine", Token);

        Assert.Equal("Dirty", failed.Body.GetProperty("roomCleanliness").GetString());
        var touchUp = Assert.Single(mine.Body.EnumerateArray(), task => task.GetProperty("type").GetString() == "TouchUp");
        Assert.Equal("Assigned", touchUp.GetProperty("status").GetString());
        Assert.Equal("Bathroom mirror", touchUp.GetProperty("notes").GetString());
        Assert.Equal(UserIdOf(housekeeper), touchUp.GetProperty("assigneeId").GetGuid());
    }

    [Fact]
    public async Task H3_parallel_claims_of_one_task_only_the_first_wins()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        var id = Id(await DepartureTaskAsync(supervisor, room));
        var housekeepers = new List<HttpClient>();
        for (var i = 0; i < 10; i++)
        {
            housekeepers.Add(await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token));
        }

        var results = await Task.WhenAll(housekeepers.Select(client => client.PostJsonAsync($"/api/housekeeping/tasks/{id}/claim", new { }, Token)));

        Assert.Single(results, result => result.Status == HttpStatusCode.OK);
        Assert.All(results.Where(result => result.Status != HttpStatusCode.OK), result => Assert.Equal("housekeeping.task_already_claimed", result.Code));
        Assert.Single(await database.EventsAsync("housekeeping", "housekeeping.cleaning-task-assigned", hotel.Hotel.Tenant.TenantId, Token));
        housekeepers.ForEach(client => client.Dispose());
    }

    [Fact]
    public async Task H3_only_the_assignee_starts_and_a_supervisor_reassigns()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var first = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        using var second = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var id = Id(await DepartureTaskAsync(supervisor, room));

        var assigned = await supervisor.PutJsonAsync($"/api/housekeeping/tasks/{id}/assignee", new { assigneeId = UserIdOf(first) }, Token);
        var claimTaken = await second.PostJsonAsync($"/api/housekeeping/tasks/{id}/claim", new { }, Token);
        var startByOther = await second.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        var reassigned = await supervisor.PutJsonAsync($"/api/housekeeping/tasks/{id}/assignee", new { assigneeId = UserIdOf(second) }, Token);
        var startByFormer = await first.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        var started = await second.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        var reassignStarted = await supervisor.PutJsonAsync($"/api/housekeeping/tasks/{id}/assignee", new { assigneeId = UserIdOf(first) }, Token);
        var housekeeperAssigns = await first.PutJsonAsync($"/api/housekeeping/tasks/{id}/assignee", new { assigneeId = UserIdOf(first) }, Token);
        var housekeeperListsAll = await first.GetJsonAsync("/api/housekeeping/tasks", Token);

        Assert.Equal(HttpStatusCode.OK, assigned.Status);
        Assert.Equal("housekeeping.task_already_claimed", claimTaken.Code);
        Assert.Equal("housekeeping.not_your_task", startByOther.Code);
        Assert.Equal(HttpStatusCode.OK, reassigned.Status);
        Assert.Equal("housekeeping.not_your_task", startByFormer.Code);
        Assert.Equal("InProgress", started.Body.GetProperty("status").GetString());
        Assert.Equal("housekeeping.task_not_assignable", reassignStarted.Code);
        Assert.Equal(HttpStatusCode.Forbidden, housekeeperAssigns.Status);
        Assert.Equal(HttpStatusCode.Forbidden, housekeeperListsAll.Status);
    }

    [Fact]
    public async Task H5_assigning_today_s_arrival_to_a_room_with_an_open_task_tells_the_housekeeping_lists()
    {
        // The housekeeper's list was loaded after the check-out; the next guest is assigned to the room afterwards. The
        // task's arrival priority changes with that assignment, so the lists must get a hint (not wait for an unrelated one).
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        Assert.False((await DepartureTaskAsync(supervisor, room)).GetProperty("arrivalToday").GetBoolean());
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var messages = new ConcurrentQueue<JsonElement>();
        await using var connection = Connect(housekeeper);
        connection.On<JsonElement>("message", envelope => messages.Enqueue(envelope.Clone()));
        await connection.StartAsync(Token);

        await hotel.ArrivalAsync(room, nights: 1, cancellationToken: Token);

        await ArrivalHintAsync(messages, room);
        var task = await DepartureTaskAsync(supervisor, room);
        Assert.True(task.GetProperty("arrivalToday").GetBoolean());
        Assert.Equal(50 + 20 + 30, task.GetProperty("priorityScore").GetInt32()); // departure + VIP + arrival today
    }

    [Fact]
    public async Task M7_deactivating_a_room_cancels_its_unfinished_tasks_with_an_audit_entry_and_tells_the_lists()
    {
        // ADR-0021 (owner, 2026-12-23): open and in-progress tasks of a deactivated room are cancelled, never deleted,
        // each with an audited reason; a finished task of another room is not touched.
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        await CheckedOutAsync(hotel, rooms[0]);
        await CheckedOutAsync(hotel, rooms[1]);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var open = Id(await DepartureTaskAsync(supervisor, rooms[0]));
        var started = Id(await DepartureTaskAsync(supervisor, rooms[1]));
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{started}/claim", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{started}/start", new { }, Token);
        var messages = new ConcurrentQueue<JsonElement>();
        await using var connection = Connect(housekeeper);
        connection.On<JsonElement>("message", envelope => messages.Enqueue(envelope.Clone()));
        await connection.StartAsync(Token);

        var first = await hotel.Manager.DeleteJsonAsync($"/api/rooms/{rooms[0]}", Token);
        var second = await hotel.Manager.DeleteJsonAsync($"/api/rooms/{rooms[1]}", Token);

        Assert.Equal(HttpStatusCode.NoContent, first.Status);
        Assert.Equal(HttpStatusCode.NoContent, second.Status);
        await Eventually.UntilAsync(() => TaskStatusAsync(open), status => status == "Cancelled", Token);
        await Eventually.UntilAsync(() => TaskStatusAsync(started), status => status == "Cancelled", Token);
        await ArrivalHintAsync(messages, rooms[0]); // the room-level hint (no task id) reloads the lists
        var audited = await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            """
            SELECT count(*) FROM audit.audit_logs
            WHERE tenant_id = @t AND entity_type = 'housekeeping.task_cancellations' AND action = 'Created'
              AND after::jsonb ->> 'reason' = 'room deactivated'
            """,
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value));
        Assert.Equal(2, audited);
        Assert.Equal(
            "InProgress",
            await SqlHelpers.ScalarAsync<string>(
                database.SuperuserConnectionString, "SELECT previous_status FROM housekeeping.task_cancellations WHERE cleaning_task_id = @id", Token, ("id", started)));
        var list = await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token);
        var listed = list.Body.EnumerateArray().Select(task => task.GetProperty("id").GetGuid()).ToList();
        Assert.DoesNotContain(open, listed);
        Assert.DoesNotContain(started, listed);
    }

    [Fact]
    public async Task M7_a_deactivated_room_keeps_its_finished_tasks()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var id = Id(await DepartureTaskAsync(supervisor, room));
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/claim", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/completion", new { }, Token);

        Assert.Equal(HttpStatusCode.NoContent, (await hotel.Manager.DeleteJsonAsync($"/api/rooms/{room}", Token)).Status);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.inbox_messages WHERE tenant_id = @t AND consumer LIKE '%RoomChangedConsumer%'", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count == 1,
            Token);

        Assert.Equal("Completed", await TaskStatusAsync(id));
        Assert.Equal(0, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.task_cancellations WHERE cleaning_task_id = @id", Token, ("id", id)));
    }

    [Fact]
    public async Task F1_check_in_reads_the_cleanliness_from_housekeeping()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        await CheckedOutAsync(hotel, room);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var id = Id(await DepartureTaskAsync(supervisor, room));
        var next = await hotel.ArrivalAsync(room, nights: 1, cancellationToken: Token);

        var dirty = await hotel.CheckInAsync(next, cancellationToken: Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/claim", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/start", new { }, Token);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{id}/completion", new { }, Token);
        var clean = await hotel.CheckInAsync(next, cancellationToken: Token);

        Assert.Equal("frontdesk.room_not_ready", dirty.Code);
        Assert.Equal(HttpStatusCode.Created, clean.Status);
    }

    [Fact]
    public async Task Stayover_tasks_are_generated_once_per_in_house_stay_when_the_business_date_advances()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var staying = await hotel.ArrivalAsync(rooms[0], nights: 3, cancellationToken: Token);
        var leaving = await hotel.ArrivalAsync(rooms[1], nights: 1, cancellationToken: Token);
        var stayingId = Id((await hotel.CheckInAsync(staying, cancellationToken: Token)).Body);
        await hotel.CheckInAsync(leaving, cancellationToken: Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.in_house_stays WHERE tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count == 2,
            Token);

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        var tasks = await Eventually.UntilAsync(
            () => supervisor.GetJsonAsync("/api/housekeeping/tasks", Token),
            response => response.Body.EnumerateArray().Any(task => task.GetProperty("type").GetString() == "Stayover"),
            Token);

        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        var stayover = Assert.Single(tasks.Body.EnumerateArray(), task => task.GetProperty("type").GetString() == "Stayover");
        Assert.Equal(stayingId, stayover.GetProperty("stayId").GetGuid());
        Assert.Equal(rooms[0], stayover.GetProperty("roomId").GetGuid());
        Assert.Equal(Iso(hotel.Today.AddDays(1)), stayover.GetProperty("businessDate").GetString());
        Assert.Equal("Dirty", stayover.GetProperty("roomCleanliness").GetString());
        var exception = await Assert.ThrowsAsync<PostgresException>(() => InsertTaskAsync(hotel, rooms[0], "Stayover", stayingId, hotel.Today.AddDays(1)));
        Assert.Equal("ux_cleaning_tasks_stayover", exception.ConstraintName);
    }

    [Fact]
    public async Task H6_new_business_date_expires_not_started_stayovers_keeps_the_one_in_progress_and_never_departures()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var suite = hotel.Hotel.Type("STE").RoomIds[0];
        var stays = new List<Guid>();
        foreach (var room in rooms.Take(3))
        {
            var booking = await hotel.ArrivalAsync(room, nights: 3, cancellationToken: Token);
            stays.Add(Id((await hotel.CheckInAsync(booking, cancellationToken: Token)).Body));
        }

        var departureStay = await CheckedOutAsync(hotel, suite, "STE");
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var departure = Id(await DepartureTaskAsync(supervisor, suite));
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.in_house_stays WHERE tenant_id = @t", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count == 3,
            Token);

        // Today's stayovers (as the previous night audit would have created them): one open, one assigned, one started.
        var open = await InsertTaskAsync(hotel, rooms[0], "Stayover", stays[0], hotel.Today);
        var assigned = await InsertTaskAsync(hotel, rooms[1], "Stayover", stays[1], hotel.Today);
        var started = await InsertTaskAsync(hotel, rooms[2], "Stayover", stays[2], hotel.Today);
        Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{assigned}/claim", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{started}/claim", new { }, Token)).Status);
        var cleaning = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{started}/start", new { }, Token);
        Assert.Equal("Cleaning", cleaning.Body.GetProperty("roomCleanliness").GetString());

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        var tomorrow = hotel.Today.AddDays(1);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString,
                "SELECT count(*) FROM housekeeping.cleaning_tasks WHERE tenant_id = @t AND type = 'Stayover' AND business_date = @d",
                Token,
                ("t", hotel.Hotel.Tenant.TenantId.Value),
                ("d", tomorrow)),
            count => count > 0,
            Token);

        // Not started → Expired; started → kept; the departure is untouched.
        Assert.Equal("Expired", await TaskStatusAsync(open));
        Assert.Equal("Expired", await TaskStatusAsync(assigned));
        Assert.Equal("InProgress", await TaskStatusAsync(started));
        Assert.Equal("Open", await TaskStatusAsync(departure));
        Assert.Equal(departureStay, Find((await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body, departure).GetProperty("stayId").GetGuid());

        // The new day: a stayover for the two rooms nobody is cleaning, none for the room being cleaned, which stays Cleaning.
        var tasks = await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token);
        var newStayovers = tasks.Body.EnumerateArray()
            .Where(task => task.GetProperty("type").GetString() == "Stayover" && task.GetProperty("businessDate").GetString() == Iso(tomorrow))
            .Select(task => task.GetProperty("roomId").GetGuid())
            .Order()
            .ToList();
        Assert.Equal(rooms.Take(2).Order(), newStayovers);
        var cleanliness = await hotel.Desk.GetJsonAsync("/api/housekeeping/rooms", Token);
        Assert.Equal("Dirty", Find(cleanliness.Body, rooms[0], "roomId").GetProperty("state").GetString());
        Assert.Equal("Dirty", Find(cleanliness.Body, rooms[1], "roomId").GetProperty("state").GetString());
        Assert.Equal("Cleaning", Find(cleanliness.Body, rooms[2], "roomId").GetProperty("state").GetString());
        Assert.Equal(
            0,
            await SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString,
                "SELECT count(*) FROM housekeeping.cleaning_tasks WHERE tenant_id = @t AND room_id = @r AND business_date = @d",
                Token,
                ("t", hotel.Hotel.Tenant.TenantId.Value),
                ("r", rooms[2]),
                ("d", tomorrow)));
    }

    [Fact]
    public async Task F5_room_move_makes_the_old_room_dirty_with_a_departure_clean()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var booking = await hotel.ArrivalAsync(rooms[0], cancellationToken: Token);
        var stayId = Id((await hotel.CheckInAsync(booking, cancellationToken: Token)).Body);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);

        var moved = await hotel.Desk.PostJsonAsync($"/api/stays/{stayId}/room-move", new { roomId = rooms[1], reason = "Noise", allowTypeChange = false }, Token);
        var task = await DepartureTaskAsync(supervisor, rooms[0]);

        Assert.True(moved.Status == HttpStatusCode.OK, moved.ToString());
        Assert.Equal(stayId, task.GetProperty("stayId").GetGuid());
        Assert.Equal("Dirty", task.GetProperty("roomCleanliness").GetString());
    }

    [Fact]
    public async Task A_new_room_starts_clean()
    {
        var hotel = await database.StayHotelAsync(Token);
        var created = await hotel.Manager.PostJsonAsync("/api/rooms", new { number = "999", floorId = hotel.Hotel.FloorId, roomTypeId = hotel.Type("DBL"), features = Array.Empty<string>() }, Token);
        var roomId = created.Body.GetProperty("id").GetGuid();

        var rooms = await Eventually.UntilAsync(
            () => hotel.Desk.GetJsonAsync("/api/housekeeping/rooms", Token),
            response => Find(response.Body, roomId, "roomId").GetProperty("state").ValueKind == JsonValueKind.String,
            Token);

        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal("Clean", Find(rooms.Body, roomId, "roomId").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, Find(rooms.Body, hotel.Hotel.Type("DBL").RoomIds[0], "roomId").GetProperty("state").ValueKind); // unknown to Housekeeping
    }

    private static async Task<Guid> CheckedOutAsync(StayHotel hotel, Guid room, string type = "DBL")
    {
        var booking = await hotel.ArrivalAsync(room, type: type, cancellationToken: Token);
        var stay = await hotel.CheckInAsync(booking, cancellationToken: Token);
        Assert.True(stay.Status == HttpStatusCode.Created, stay.ToString());
        var stayId = Id(stay.Body);
        var checkedOut = await hotel.Desk.PostJsonAsync($"/api/stays/{stayId}/check-out", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(checkedOut.Status == HttpStatusCode.OK, checkedOut.ToString());
        return stayId;
    }

    /// <summary>The arrival hint of the room: <c>housekeeping.tasks-changed</c> without a task id (a task's own hints carry one).</summary>
    private static async Task ArrivalHintAsync(ConcurrentQueue<JsonElement> messages, Guid room)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
        while (waited.Elapsed < TimeSpan.FromSeconds(15))
        {
            if (messages.Any(message => message.GetProperty("type").GetString() == "housekeeping.tasks-changed"
                    && message.GetProperty("data").GetProperty("roomId").GetGuid() == room
                    && !message.GetProperty("data").TryGetProperty("taskId", out _)))
            {
                return;
            }

            await Task.Delay(10, Token);
        }

        throw new TimeoutException($"No housekeeping hint for the arrival in room {room} arrived.");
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

    private static async Task<JsonElement> DepartureTaskAsync(HttpClient supervisor, Guid room)
    {
        var tasks = await Eventually.UntilAsync(
            () => supervisor.GetJsonAsync("/api/housekeeping/tasks", Token),
            response => response.Status == HttpStatusCode.OK && Departures(response.Body, room).Any(),
            Token);
        return Assert.Single(Departures(tasks.Body, room));
    }

    private static IEnumerable<JsonElement> Departures(JsonElement tasks, Guid room) =>
        tasks.ValueKind != JsonValueKind.Array
            ? []
            : tasks.EnumerateArray().Where(task => task.GetProperty("type").GetString() == "Departure" && task.GetProperty("roomId").GetGuid() == room);

    private async Task<string?> TaskStatusAsync(Guid id) =>
        await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT status FROM housekeeping.cleaning_tasks WHERE id = @id", Token, ("id", id));

    private async Task<Guid> InsertTaskAsync(StayHotel hotel, Guid room, string type, Guid stayId, DateOnly businessDate)
    {
        var id = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO housekeeping.cleaning_tasks (id, tenant_id, property_id, room_id, type, status, priority_score, stay_id, business_date, created_at)
            VALUES (@id, @t, @p, @r, @type, 'Open', 0, @s, @d, @now)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("r", room);
        command.Parameters.AddWithValue("type", type);
        command.Parameters.AddWithValue("s", stayId);
        command.Parameters.AddWithValue("d", businessDate);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(Token);
        await transaction.CommitAsync(Token);
        return id;
    }

    private static JsonElement Find(JsonElement items, Guid id, string property = "id") =>
        items.EnumerateArray().Single(item => item.GetProperty(property).GetGuid() == id);

    private static Guid Id(JsonElement body) => body.GetProperty("id").GetGuid();

    private static string Iso(DateOnly date) => date.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The <c>sub</c> of the client's access token.</summary>
    private static Guid UserIdOf(HttpClient client)
    {
        var payload = client.DefaultRequestHeaders.Authorization!.Parameter!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return Guid.Parse(json.RootElement.GetProperty("sub").GetString()!);
    }
}

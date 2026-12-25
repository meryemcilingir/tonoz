using System.Net;
using HospitalityOS.IntegrationTests;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>Task 3.3: requests from the guest app and staff, routing (S6), completion through the executing module (S2), the guest's boundaries.</summary>
public sealed class RequestTests(PostgresFixture database)
{
    [Fact]
    public async Task S6_requests_are_routed_by_category_and_unknown_routes_go_to_the_front_desk()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stay = await InHouseAsync(hotel, room);
        using var guest = await GuestAppAsync(hotel, stay);

        var towels = await GuestRequestAsync(guest, "Towels", "Two bath towels, please");
        var broken = await GuestRequestAsync(guest, "MaintenanceIssue", "The air conditioning is not cooling");
        var other = await GuestRequestAsync(guest, "Other", "Can you recommend a restaurant?");
        Assert.True(towels.Status == HttpStatusCode.Created, towels.ToString());
        Assert.Equal(HttpStatusCode.Created, broken.Status);
        Assert.Equal(HttpStatusCode.Created, other.Status);

        // Housekeeping gets a request task with the guest's text; Maintenance a work order; "Other" has no route → front desk.
        var task = await RequestTaskAsync(database, Id(towels.Body));
        Assert.Equal("Request", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT type FROM housekeeping.cleaning_tasks WHERE id = @id", Token, ("id", task)));
        Assert.Equal("Two bath towels, please", await SqlHelpers.ScalarAsync<string>(database.SuperuserConnectionString, "SELECT notes FROM housekeeping.cleaning_tasks WHERE id = @id", Token, ("id", task)));
        Assert.Equal(room, await SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT room_id FROM housekeeping.cleaning_tasks WHERE id = @id", Token, ("id", task)));
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM maintenance.work_orders WHERE source_request_id = @r", Token, ("r", Id(broken.Body))),
            count => count == 1,
            Token);

        var queue = await Eventually.UntilAsync(
            () => QueueAsync(hotel.Manager),
            body => Find(body, Id(towels.Body)).GetProperty("routedEntityCreated").GetBoolean() && Find(body, Id(broken.Body)).GetProperty("routedEntityCreated").GetBoolean(),
            Token);
        Assert.Equal("Housekeeping", Find(queue, Id(towels.Body)).GetProperty("department").GetString());
        Assert.Equal("Maintenance", Find(queue, Id(broken.Body)).GetProperty("department").GetString());
        Assert.Equal("FrontOffice", Find(queue, Id(other.Body)).GetProperty("department").GetString());
        Assert.Equal("Open", Find(queue, Id(other.Body)).GetProperty("status").GetString());
        Assert.Equal("Routed", Find(queue, Id(towels.Body)).GetProperty("status").GetString());
        Assert.Equal("GuestApp", Find(queue, Id(towels.Body)).GetProperty("channel").GetString());

        // A property route of its own wins over the default (S6: property-configurable); the new SLA applies to new requests.
        var routed = await hotel.Manager.PutJsonAsync(
            "/api/guest-services/category-policies", new { category = "Towels", department = "FrontOffice", targetMinutes = 15, level2AfterMinutes = 20 }, Token);
        Assert.True(routed.Status == HttpStatusCode.OK, routed.ToString());
        var policy = routed.Body.EnumerateArray().Single(item => item.GetProperty("category").GetString() == "Towels");
        Assert.True(policy.GetProperty("customised").GetBoolean());
        Assert.Equal("Housekeeping", policy.GetProperty("defaultDepartment").GetString());
        var again = await GuestRequestAsync(guest, "Towels");
        var rerouted = Find(await QueueAsync(hotel.Manager), Id(again.Body));
        Assert.Equal("FrontOffice", rerouted.GetProperty("department").GetString());
        Assert.Equal(TimeSpan.FromMinutes(15), Instant(rerouted, "dueAt") - Instant(rerouted, "createdAt"));
        Assert.Equal(TimeSpan.FromMinutes(20), Instant(Find(await QueueAsync(hotel.Manager), Id(towels.Body)), "dueAt") - Instant(Find(await QueueAsync(hotel.Manager), Id(towels.Body)), "createdAt"));
    }

    [Fact]
    public async Task S2_completing_the_task_completes_the_request_and_a_reopen_starts_a_new_clock_and_task()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stay = await InHouseAsync(hotel, room);
        using var guest = await GuestAppAsync(hotel, stay);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var request = Id((await GuestRequestAsync(guest, "Amenities", "A second pillow")).Body);
        var task = await RequestTaskAsync(database, request);

        Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{task}/claim", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{task}/start", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{task}/completion", new { }, Token)).Status);

        var mine = await Eventually.UntilAsync(
            () => guest.GetJsonAsync("/api/guest/requests", Token),
            response => Find(response.Body, request).GetProperty("status").GetString() == "Completed",
            Token);
        Assert.Equal("no-store", mine.Headers.CacheControl?.ToString());
        var completed = Assert.Single(await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.service-request-completed", request));
        Assert.True(completed.GetProperty("withinSla").GetBoolean());

        // S2: reopen → new due time from now, ReopenCount 1, routed again → a new housekeeping task.
        var reopened = await hotel.Manager.PostJsonAsync($"/api/guest-services/requests/{request}/reopening", new { }, Token);
        Assert.True(reopened.Status == HttpStatusCode.OK, reopened.ToString());
        Assert.Equal(1, reopened.Body.GetProperty("reopenCount").GetInt32());
        Assert.Equal("Routed", reopened.Body.GetProperty("status").GetString());
        await Eventually.UntilAsync(() => RequestTaskAsync(database, request), id => id != task, Token);
        Assert.Single(await EventsForAsync(database, hotel.Hotel.Tenant, "guestservices.service-request-reopened", request));

        // A second reopen of a request that is not completed is refused.
        Assert.Equal("guest-services.invalid_request_transition", (await hotel.Manager.PostJsonAsync($"/api/guest-services/requests/{request}/reopening", new { }, Token)).Code);
    }

    [Fact]
    public async Task H2_delivery_tasks_never_change_the_room_and_a_cleaning_request_cleans_a_clean_room_again()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stay = await InHouseAsync(hotel, room);
        using var guest = await GuestAppAsync(hotel, stay);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);

        async Task WorkAsync(Guid request)
        {
            var task = await RequestTaskAsync(database, request);
            Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{task}/claim", new { }, Token)).Status);
            var started = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{task}/start", new { }, Token);
            Assert.True(started.Status == HttpStatusCode.OK, started.ToString());
            Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{task}/completion", new { }, Token)).Status);
        }

        Task<string> CleanlinessAsync() => SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString, "SELECT state FROM housekeeping.room_cleanliness WHERE room_id = @room", Token, ("room", room));

        // A cleaning request cleans the room: Dirty → Cleaning → Clean.
        await WorkAsync(Id((await GuestRequestAsync(guest, "Cleaning")).Body));
        Assert.Equal("Clean", await CleanlinessAsync());

        // Asked again while the room is clean: it can be started (Clean → Dirty, allowed by H2, → Cleaning) and ends Clean.
        await WorkAsync(Id((await GuestRequestAsync(guest, "Cleaning", "Once more, please")).Body));
        Assert.Equal("Clean", await CleanlinessAsync());

        // The supervisor has inspected the room; bringing amenities and towels leaves it Inspected (owner, 2026-12-25).
        Assert.Equal("Inspected", await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString, "UPDATE housekeeping.room_cleanliness SET state = 'Inspected' WHERE room_id = @room RETURNING state", Token, ("room", room)));
        await WorkAsync(Id((await GuestRequestAsync(guest, "Amenities", "A second pillow")).Body));
        await WorkAsync(Id((await GuestRequestAsync(guest, "Towels")).Body));
        Assert.Equal("Inspected", await CleanlinessAsync());
    }

    [Fact]
    public async Task Front_desk_requests_are_worked_in_the_queue_and_a_cancelled_task_request_drops_its_task()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stay = await InHouseAsync(hotel, room);
        using var guest = await GuestAppAsync(hotel, stay);
        var question = Id((await GuestRequestAsync(guest, "Other", "Late checkout possible?")).Body);
        var towels = Id((await GuestRequestAsync(guest, "Towels")).Body);
        var task = await RequestTaskAsync(database, towels);

        Assert.Equal("InProgress", (await hotel.Desk.PostJsonAsync($"/api/guest-services/requests/{question}/start", new { }, Token)).Body.GetProperty("status").GetString());
        Assert.Equal("Completed", (await hotel.Desk.PostJsonAsync($"/api/guest-services/requests/{question}/completion", new { }, Token)).Body.GetProperty("status").GetString());
        Assert.Equal("Cancelled", (await hotel.Desk.PostJsonAsync($"/api/guest-services/requests/{towels}/cancellation", new { }, Token)).Body.GetProperty("status").GetString());

        await Eventually.UntilAsync(() => TaskStatusAsync(database, task), status => status == "Cancelled", Token);
        var mine = (await guest.GetJsonAsync("/api/guest/requests", Token)).Body;
        Assert.Equal("Completed", Find(mine, question).GetProperty("status").GetString());
        Assert.Equal("Cancelled", Find(mine, towels).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Staff_create_requests_for_a_guest_in_a_room_and_never_for_an_empty_room()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var stay = await InHouseAsync(hotel, rooms[0]);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);

        // requests.create: every operational role, e.g. a housekeeper who met the guest in the corridor.
        var created = await StaffRequestAsync(housekeeper, new { category = "Towels", roomId = rooms[0], priority = "Urgent" });
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        Assert.Equal(stay, created.Body.GetProperty("stayId").GetGuid());
        Assert.Equal("Staff", created.Body.GetProperty("channel").GetString());
        Assert.Equal("Urgent", created.Body.GetProperty("priority").GetString());

        // The housekeeper does not manage the queue (requests.manage).
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.GetJsonAsync("/api/guest-services/requests", Token)).Status);
        Assert.Equal("guest-services.no_stay_in_room", (await StaffRequestAsync(hotel.Desk, new { category = "Towels", roomId = rooms[1] })).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await StaffRequestAsync(hotel.Desk, new { category = "MaintenanceIssue", roomId = rooms[0] })).Status);
    }

    [Fact]
    public async Task Break_a_guest_cannot_create_or_read_requests_of_another_room_stay_or_tenant()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var mineStay = await InHouseAsync(hotel, rooms[0]);
        var neighbourStay = await InHouseAsync(hotel, rooms[1]);
        using var guest = await GuestAppAsync(hotel, mineStay);
        using var neighbour = await GuestAppAsync(hotel, neighbourStay);
        var neighbours = Id((await GuestRequestAsync(neighbour, "Towels", "Neighbour's towels")).Body);

        var other = await database.StayHotelAsync(Token);
        var otherStay = await InHouseAsync(other, other.Hotel.Type("DBL").RoomIds[0]);
        var foreign = Id((await StaffRequestAsync(other.Desk, new { category = "Towels", roomId = other.Hotel.Type("DBL").RoomIds[0] })).Body);

        // The body cannot name a room or stay: they come from the token. An attempt to smuggle them in is refused.
        var smuggled = await guest.PostJsonAsync(
            "/api/guest/requests", new { category = "Towels", roomId = rooms[1], stayId = neighbourStay }, Token, Guid.NewGuid().ToString("N"));
        if (smuggled.Status == HttpStatusCode.Created)
        {
            var row = Find(await QueueAsync(hotel.Manager), Id(smuggled.Body));
            Assert.Equal(rooms[0], row.GetProperty("roomId").GetGuid());
            Assert.Equal(mineStay, row.GetProperty("stayId").GetGuid());
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, smuggled.Status);
        }

        // Reads: only the guest's own stay — not the neighbour's, not another tenant's.
        var mine = (await guest.GetJsonAsync("/api/guest/requests", Token)).Body;
        Assert.DoesNotContain(mine.EnumerateArray(), item => item.GetProperty("id").GetGuid() == neighbours || item.GetProperty("id").GetGuid() == foreign);
        Assert.DoesNotContain("Neighbour's towels", mine.ToString(), StringComparison.Ordinal);

        // A guest token is no staff identity: the queue and staff actions refuse it.
        Assert.Contains((await guest.GetJsonAsync("/api/guest-services/requests", Token)).Status, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        Assert.Contains((await guest.PostJsonAsync($"/api/guest-services/requests/{neighbours}/completion", new { }, Token)).Status, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });

        // Staff of another tenant cannot reach this tenant's request (404, not 403: its existence is not revealed).
        Assert.Equal(HttpStatusCode.NotFound, (await other.Manager.PostJsonAsync($"/api/guest-services/requests/{neighbours}/completion", new { }, Token)).Status);
        Assert.DoesNotContain(neighbours.ToString(), (await QueueAsync(other.Manager)).ToString(), StringComparison.Ordinal);
        Assert.NotEqual(Guid.Empty, otherStay);
    }

    [Fact]
    public async Task Break_after_check_out_the_old_guest_token_can_neither_create_nor_read_and_open_requests_are_cancelled()
    {
        var hotel = await database.StayHotelAsync(Token);
        var room = hotel.Hotel.Type("DBL").RoomIds[0];
        var stay = await InHouseAsync(hotel, room);
        using var guest = await GuestAppAsync(hotel, stay);
        var open = Id((await GuestRequestAsync(guest, "Towels")).Body);
        var task = await RequestTaskAsync(database, open);

        var checkedOut = await hotel.Desk.PostJsonAsync($"/api/stays/{stay}/check-out", new { }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(checkedOut.Status == HttpStatusCode.OK, checkedOut.ToString());

        var create = await GuestRequestAsync(guest, "Towels");
        var read = await guest.GetJsonAsync("/api/guest/requests", Token);
        var privacy = await guest.PutJsonAsync("/api/guest/privacy", new { state = "DoNotDisturb" }, Token);
        Assert.Equal(HttpStatusCode.Unauthorized, create.Status);
        Assert.Equal("guest.access_ended", create.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, read.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, privacy.Status);

        await Eventually.UntilAsync(
            async () => Find(await QueueAsync(hotel.Manager), open).GetProperty("status").GetString(),
            status => status == "Cancelled",
            Token);
        await Eventually.UntilAsync(() => TaskStatusAsync(database, task), status => status == "Cancelled", Token);
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.service_requests WHERE stay_id = @s", Token, ("s", stay)));
    }
}

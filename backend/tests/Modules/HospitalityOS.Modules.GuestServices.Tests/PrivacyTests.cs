using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using Npgsql;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>
/// The privacy dimension (DND/MUR) and Housekeeping's reactions (H4, owner 2026-12-25): DND defers stayovers that have not
/// started, a started task continues and shows DND live, the housekeeper may leave it for later (audited), DND ending
/// resumes them, a stayover still deferred when the business date ends expires (H6); MUR raises the room's priority.
/// </summary>
public sealed class PrivacyTests(PostgresFixture database)
{
    [Fact]
    public async Task H4_do_not_disturb_defers_not_started_stayovers_and_ending_it_resumes_them_with_the_same_housekeeper()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var stay = await InHouseAsync(hotel, rooms[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        var stayover = await InsertStayoverAsync(hotel, rooms[0], stay);
        Assert.Equal(HttpStatusCode.OK, (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{stayover}/claim", new { }, Token)).Status);

        var set = await guest.PutJsonAsync("/api/guest/privacy", new { state = "DoNotDisturb" }, Token);
        Assert.True(set.Status == HttpStatusCode.OK, set.ToString());
        Assert.Equal("DoNotDisturb", set.Body.GetProperty("state").GetString());

        await Eventually.UntilAsync(() => TaskStatusAsync(database, stayover), status => status == "Deferred", Token);
        var deferred = Assert.Single(await database.EventsAsync("housekeeping", "housekeeping.cleaning-task-deferred", hotel.Hotel.Tenant.TenantId, Token));
        Assert.Equal("DND", deferred.GetProperty("reason").GetString());

        // The housekeeper still sees the task, marked DND; the board shows the privacy dimension.
        var mine = Find((await housekeeper.GetJsonAsync("/api/housekeeping/tasks/mine", Token)).Body, stayover);
        Assert.Equal("Deferred", mine.GetProperty("status").GetString());
        Assert.Equal("DoNotDisturb", mine.GetProperty("privacy").GetString());
        await Eventually.UntilAsync(
            async () => Find((await supervisor.GetJsonAsync("/api/insights/room-board", Token)).Body.GetProperty("rooms"), rooms[0], "roomId").GetProperty("privacy").GetString(),
            state => state == "DoNotDisturb",
            Token);

        // DND ends: the task is open again, assigned to the same housekeeper.
        Assert.Equal(HttpStatusCode.OK, (await guest.PutJsonAsync("/api/guest/privacy", new { state = "None" }, Token)).Status);
        await Eventually.UntilAsync(() => TaskStatusAsync(database, stayover), status => status == "Assigned", Token);
        Assert.Equal("None", (await guest.GetJsonAsync("/api/guest/privacy", Token)).Body.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Break_dnd_set_while_cleaning_keeps_the_task_running_and_the_housekeeper_may_leave_it_for_later_audited()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var stay = await InHouseAsync(hotel, rooms[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        using var housekeeper = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        using var colleague = await database.SignInAsync(hotel.Hotel.Tenant, "HK", Token);
        var stayover = await InsertStayoverAsync(hotel, rooms[0], stay);
        await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{stayover}/claim", new { }, Token);
        Assert.Equal("Cleaning", (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{stayover}/start", new { }, Token)).Body.GetProperty("roomCleanliness").GetString());

        // Leaving for later only makes sense on DND.
        Assert.Equal("housekeeping.room_not_dnd", (await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{stayover}/deferral", new { }, Token)).Code);

        Assert.Equal(HttpStatusCode.OK, (await guest.PutJsonAsync("/api/guest/privacy", new { state = "DoNotDisturb" }, Token)).Status);
        var live = await Eventually.UntilAsync(
            async () => Find((await housekeeper.GetJsonAsync("/api/housekeeping/tasks/mine", Token)).Body, stayover),
            task => task.GetProperty("privacy").GetString() == "DoNotDisturb",
            Token);
        Assert.Equal("InProgress", live.GetProperty("status").GetString()); // not interrupted

        // Only the assignee may leave it; then it is deferred, the room dirty, the deferral audited.
        Assert.Equal("housekeeping.not_your_task", (await colleague.PostJsonAsync($"/api/housekeeping/tasks/{stayover}/deferral", new { }, Token)).Code);
        var left = await housekeeper.PostJsonAsync($"/api/housekeeping/tasks/{stayover}/deferral", new { }, Token);
        Assert.True(left.Status == HttpStatusCode.OK, left.ToString());
        Assert.Equal("Deferred", left.Body.GetProperty("status").GetString());
        Assert.Equal("Dirty", left.Body.GetProperty("roomCleanliness").GetString());
        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM audit.audit_logs WHERE tenant_id = @t AND entity_type = 'housekeeping.task_deferrals' AND action = 'Created' AND user_id IS NOT NULL",
            Token,
            ("t", hotel.Hotel.Tenant.TenantId.Value)));

        // DND ends → back to the same housekeeper, to start again.
        Assert.Equal(HttpStatusCode.OK, (await guest.PutJsonAsync("/api/guest/privacy", new { state = "MakeUpRoom" }, Token)).Status);
        var resumed = await Eventually.UntilAsync(
            async () => Find((await housekeeper.GetJsonAsync("/api/housekeeping/tasks/mine", Token)).Body, stayover),
            task => task.GetProperty("status").GetString() == "Assigned",
            Token);
        Assert.Equal("MakeUpRoom", resumed.GetProperty("privacy").GetString());
        Assert.Equal(JsonValueKind.Null, resumed.GetProperty("startedAt").ValueKind);
    }

    [Fact]
    public async Task H4_H6_a_stayover_still_deferred_when_the_business_date_ends_expires_and_the_new_one_is_deferred()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var stay = await InHouseAsync(hotel, rooms[0]);
        using var guest = await GuestAppAsync(hotel, stay);
        var stayover = await InsertStayoverAsync(hotel, rooms[0], stay);
        Assert.Equal(HttpStatusCode.OK, (await guest.PutJsonAsync("/api/guest/privacy", new { state = "DoNotDisturb" }, Token)).Status);
        await Eventually.UntilAsync(() => TaskStatusAsync(database, stayover), status => status == "Deferred", Token);
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.in_house_stays WHERE stay_id = @s", Token, ("s", stay)),
            count => count == 1,
            Token);

        var audit = await hotel.Manager.PostJsonAsync("/api/night-audits", new { }, Token);
        Assert.True(audit.Status == HttpStatusCode.OK, audit.ToString());
        var tomorrow = hotel.Today.AddDays(1);
        var next = await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<Guid?>(
                database.SuperuserConnectionString,
                "SELECT id FROM housekeeping.cleaning_tasks WHERE stay_id = @s AND type = 'Stayover' AND business_date = @d",
                Token,
                ("s", stay),
                ("d", tomorrow)),
            id => id is not null,
            Token);

        Assert.Equal("Expired", await TaskStatusAsync(database, stayover));
        Assert.Equal("Deferred", await TaskStatusAsync(database, next!.Value));
    }

    [Fact]
    public async Task Make_up_room_raises_the_rooms_priority_or_creates_a_task_when_none_is_open()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        var withTask = await InHouseAsync(hotel, rooms[0]);
        var withoutTask = await InHouseAsync(hotel, rooms[1]);
        using var supervisor = await database.SignInAsync(hotel.Hotel.Tenant, "HKS", Token);
        var stayover = await InsertStayoverAsync(hotel, rooms[0], withTask);
        var before = Find((await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body, stayover).GetProperty("priorityScore").GetInt32();

        using var first = await GuestAppAsync(hotel, withTask);
        using var second = await GuestAppAsync(hotel, withoutTask);
        Assert.Equal(HttpStatusCode.OK, (await first.PutJsonAsync("/api/guest/privacy", new { state = "MakeUpRoom" }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await second.PutJsonAsync("/api/guest/privacy", new { state = "MakeUpRoom" }, Token)).Status);

        var tasks = await Eventually.UntilAsync(
            async () => (await supervisor.GetJsonAsync("/api/housekeeping/tasks", Token)).Body,
            body => Find(body, stayover).GetProperty("privacy").GetString() == "MakeUpRoom"
                && body.EnumerateArray().Any(task => task.GetProperty("roomId").GetGuid() == rooms[1]),
            Token);
        Assert.Equal(before + 15, Find(tasks, stayover).GetProperty("priorityScore").GetInt32());
        var created = Assert.Single(tasks.EnumerateArray(), task => task.GetProperty("roomId").GetGuid() == rooms[1]);
        Assert.Equal("Request", created.GetProperty("type").GetString());
    }

    [Fact]
    public async Task Staff_set_privacy_only_for_an_occupied_room_of_their_property()
    {
        var hotel = await database.StayHotelAsync(Token);
        var rooms = hotel.Hotel.Type("DBL").RoomIds;
        await InHouseAsync(hotel, rooms[0]);
        var other = await database.StayHotelAsync(Token);

        Assert.Equal(HttpStatusCode.OK, (await hotel.Desk.PutJsonAsync($"/api/guest-services/room-privacy/{rooms[0]}", new { state = "DoNotDisturb" }, Token)).Status);
        Assert.Equal("guest-services.no_stay_in_room", (await hotel.Desk.PutJsonAsync($"/api/guest-services/room-privacy/{rooms[1]}", new { state = "DoNotDisturb" }, Token)).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Desk.PutJsonAsync($"/api/guest-services/room-privacy/{rooms[0]}", new { state = "None" }, Token)).Status);
        var list = (await hotel.Desk.GetJsonAsync("/api/guest-services/room-privacy", Token)).Body;
        Assert.Equal("DoNotDisturb", Find(list, rooms[0], "roomId").GetProperty("state").GetString());
    }

    /// <summary>Today's stayover of the stay, as the previous night audit would have created it.</summary>
    private async Task<Guid> InsertStayoverAsync(StayHotel hotel, Guid room, Guid stayId)
    {
        await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM housekeeping.in_house_stays WHERE stay_id = @s", Token, ("s", stayId)),
            count => count == 1,
            Token);
        var id = Guid.CreateVersion7();
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{hotel.Hotel.Tenant.TenantId.Value}', true)", transaction, Token);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO housekeeping.cleaning_tasks (id, tenant_id, property_id, room_id, type, status, priority_score, stay_id, business_date, created_at)
            VALUES (@id, @t, @p, @r, 'Stayover', 'Open', 20, @s, @d, @now)
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("t", hotel.Hotel.Tenant.TenantId.Value);
        command.Parameters.AddWithValue("p", hotel.Hotel.Tenant.PropertyId.Value);
        command.Parameters.AddWithValue("r", room);
        command.Parameters.AddWithValue("s", stayId);
        command.Parameters.AddWithValue("d", hotel.Today);
        command.BindRunClock();
        await command.ExecuteNonQueryAsync(Token);
        await transaction.CommitAsync(Token);
        return id;
    }
}

using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Npgsql;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>
/// Task 5.2 (ADR-0035): the execution engine against a real PostgreSQL — the owner's brief and its break attempts: an
/// action the owner may not do, two rules that trigger each other, the same event delivered twice, a rule of another
/// tenant, a condition that cannot be evaluated; plus the limits and the depth stop.
/// </summary>
public sealed class EngineTests(PostgresFixture database)
{
    private const string NotifyFoodAndBeverage = """[{"type":"notify","params":{"audience":"FoodAndBeverage","message":"Stock is low"}}]""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AU1_a_VIP_check_in_runs_the_rule_the_request_is_created_through_the_staff_command_on_the_channel_Automation()
    {
        var stay = await database.StayHotelAsync(Token);
        var hotel = new AutomationHotel(database, stay.Hotel, stay.Manager);
        var rule = await hotel.RuleAsync(
            "VIP welcome", "frontdesk.stay-checked-in", """{"all":[{"field":"vip","op":"isTrue"}]}""",
            """[{"type":"create-service-request","params":{"category":"Amenities","note":"Welcome fruit"}}]""", cancellationToken: Token);

        var roomId = stay.Hotel.Type("DBL").RoomIds[0];
        var booking = await stay.ArrivalAsync(roomId, cancellationToken: Token);
        Assert.Equal(HttpStatusCode.Created, (await stay.CheckInAsync(booking, cancellationToken: Token)).Status);

        var execution = Assert.Single(await hotel.ExecutionsAsync(1, Token));
        Assert.Equal(rule.GetProperty("id").GetGuid(), execution.RuleId);
        Assert.Equal(("Succeeded", 1, 1), (execution.Status, execution.Depth, execution.RuleVersion));
        var result = Assert.Single(execution.Results.EnumerateArray());
        Assert.Equal("Succeeded", result.GetProperty("outcome").GetString());
        var requestId = result.GetProperty("entityId").GetGuid();

        var requests = await stay.Manager.GetJsonAsync("/api/guest-services/requests", Token);
        var request = Assert.Single(requests.Body.EnumerateArray(), item => item.GetProperty("id").GetGuid() == requestId);
        Assert.Equal(("Amenities", "Automation", "Welcome fruit"), (request.GetProperty("category").GetString(), request.GetProperty("channel").GetString(), request.GetProperty("description").GetString()));
        Assert.Equal(roomId, request.GetProperty("roomId").GetGuid());

        // Task 5.5: the request says which rule (and version) created it; the task it was routed to points to the same run.
        var origin = request.GetProperty("automation");
        Assert.Equal((execution.Id, "VIP welcome", 1), (origin.GetProperty("executionId").GetGuid(), origin.GetProperty("ruleName").GetString(), origin.GetProperty("ruleVersion").GetInt32()));
        var supervisor = await database.SignInAsync(stay.Hotel.Tenant, "HKS", Token);
        var tasks = await Eventually.UntilAsync(
            () => supervisor.GetJsonAsync("/api/housekeeping/tasks", Token),
            response => response.Body.ValueKind == JsonValueKind.Array && response.Body.EnumerateArray().Any(task => task.TryGetProperty("sourceRequestId", out var source) && source.ValueKind == JsonValueKind.String && source.GetGuid() == requestId),
            Token);
        var routed = tasks.Body.EnumerateArray().Single(task => task.GetProperty("sourceRequestId").ValueKind == JsonValueKind.String && task.GetProperty("sourceRequestId").GetGuid() == requestId);
        Assert.Equal(execution.Id, routed.GetProperty("automation").GetProperty("executionId").GetGuid());

        // AU4: the execution is on the outbox for the timeline; the request's event carries the automation as its actor (AU2).
        var executed = Assert.Single(await database.EventsAsync("automation", "automation.rule-executed", hotel.TenantId, Token));
        Assert.Equal("Succeeded", executed.GetProperty("status").GetString());
        var actor = await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString,
            "SELECT actor_type || ':' || actor_id FROM guestservices.outbox_messages WHERE tenant_id = @tenant AND type = 'guestservices.service-request-created' AND payload->>'requestId' = @request",
            Token, ("tenant", hotel.TenantId.Value), ("request", requestId.ToString()));
        Assert.Equal($"Automation:{execution.Id}", actor);

        // Task 5.4a: on the Ops Timeline the run shows the rule's name and status, and the request shows the automation as its actor.
        var run = await Eventually.UntilAsync(
            () => hotel.CountAsync("SELECT count(*) FROM insights.timeline_entries WHERE tenant_id = @tenant AND type = 'automation.rule-executed' AND summary_args->>'rule' = 'VIP welcome' AND summary_args->>'status' = 'Succeeded' AND payload->>'ruleName' IS NULL", Token),
            count => count == 1, Token);
        Assert.Equal(1, run);
        Assert.Equal(1, await Eventually.UntilAsync(
            () => hotel.CountAsync("SELECT count(*) FROM insights.timeline_entries WHERE tenant_id = @tenant AND type = 'guestservices.service-request-created' AND actor_type = 'Automation'", Token),
            count => count == 1, Token));
        stay.Desk.Dispose();
    }

    [Fact]
    public async Task AU6_break_a_rule_with_an_action_its_author_may_not_do_is_refused_at_save()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var owner = await database.SignInAsync(hotel.Hotel.Tenant, "OW", Token, propertyScoped: false); // automations.manage, but no requests.create
        var refused = await owner.PostJsonAsync(
            "/api/automations/rules",
            AutomationHotel.Body("VIP", "frontdesk.stay-checked-in", null, """[{"type":"create-service-request","params":{"category":"Amenities"}}]""", enabled: true), Token);
        Assert.Equal(HttpStatusCode.BadRequest, refused.Status);
        Assert.Equal("automation.action_not_permitted", refused.Code);
        Assert.True(refused.Body.GetProperty("errors").TryGetProperty("actions[0].type", out _), refused.ToString());

        // The catalog tells the builder in advance; the general manager may.
        var catalog = await owner.GetJsonAsync("/api/automations/catalog", Token);
        Assert.False(catalog.Body.GetProperty("actions").EnumerateArray().Single(action => action.GetProperty("type").GetString() == "create-service-request").GetProperty("permitted").GetBoolean());
        await hotel.RuleAsync("VIP", "frontdesk.stay-checked-in", null, """[{"type":"create-service-request","params":{"category":"Amenities"}}]""", cancellationToken: Token);

        // Nobody without automations.manage reaches the rules at all.
        var reception = await database.SignInAsync(hotel.Hotel.Tenant, "REC", Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.GetJsonAsync("/api/automations/rules", Token)).Status);
    }

    [Fact]
    public async Task AU9_break_a_rule_whose_owner_lost_the_permission_records_the_action_as_denied_and_does_nothing()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var formerManager = await database.SignInAsync(hotel.Hotel.Tenant, "GM", Token);
        var rule = await hotel.RuleAsync("Low stock", "dining.stock-low", null, NotifyFoodAndBeverage, client: formerManager, cancellationToken: Token);

        // The manager leaves: their role is taken away. The rule stays enabled, but may no longer act.
        await using (var connection = new NpgsqlConnection(database.SuperuserConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var revoke = new NpgsqlCommand(
                "DELETE FROM identity.role_assignments WHERE tenant_id = @tenant AND user_id = (SELECT owner_id FROM automation.rules WHERE id = @rule)", connection);
            revoke.Parameters.AddWithValue("tenant", hotel.TenantId.Value);
            revoke.Parameters.AddWithValue("rule", rule.GetProperty("id").GetGuid());
            Assert.Equal(1, await revoke.ExecuteNonQueryAsync(Token));
        }

        await hotel.StockLowAsync(Token);
        var execution = Assert.Single(await hotel.ExecutionsAsync(1, Token));
        Assert.Equal("Failed", execution.Status);
        var result = Assert.Single(execution.Results.EnumerateArray());
        Assert.Equal(("Denied", "automation.owner_lacks_permission"), (result.GetProperty("outcome").GetString(), result.GetProperty("code").GetString()));
        Assert.Equal(0, await hotel.CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @tenant AND kind = 'automation'", Token));
    }

    [Fact]
    public async Task AU8_break_a_rule_that_starts_itself_or_closes_a_cycle_cannot_be_saved_enabled()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var itself = await hotel.Manager.PostJsonAsync(
            "/api/automations/rules",
            AutomationHotel.Body("Echo", "maintenance.work-order-created", null, """[{"type":"create-work-order","params":{"category":"Hvac","priority":"High","note":"Again"}}]""", enabled: false), Token);
        Assert.Equal(("automation.rule_triggers_itself", HttpStatusCode.BadRequest), (itself.Code, itself.Status));

        await hotel.RuleAsync("A: task → work order", "housekeeping.cleaning-task-created", null, """[{"type":"create-work-order","params":{"category":"Other","priority":"Low","note":"Check"}}]""", cancellationToken: Token);
        var cycle = await hotel.Manager.PostJsonAsync(
            "/api/automations/rules",
            AutomationHotel.Body("B: work order → task", "maintenance.work-order-created", null, """[{"type":"create-hk-task","params":{"note":"Clean up"}}]""", enabled: true), Token);
        Assert.Equal("automation.rule_cycle", cycle.Code);
        Assert.Equal(["A: task → work order"], cycle.Body.GetProperty("errors").GetProperty("rules").EnumerateArray().Select(name => name.GetString()));

        // Saved switched off it is allowed — switching it on is refused the same way.
        var b = await hotel.RuleAsync("B: work order → task", "maintenance.work-order-created", null, """[{"type":"create-hk-task","params":{"note":"Clean up"}}]""", enabled: false, cancellationToken: Token);
        var enable = await hotel.Manager.PutJsonAsync($"/api/automations/rules/{b.GetProperty("id").GetGuid()}/enabled", new { isEnabled = true, rowVersion = b.GetProperty("rowVersion").GetUInt32() }, Token);
        Assert.Equal("automation.rule_cycle", enable.Code);
    }

    [Fact]
    public async Task AU2_break_two_rules_that_trigger_each_other_stop_at_depth_3_when_the_first_comes_round_again()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var a = await hotel.RuleAsync("A: task → work order", "housekeeping.cleaning-task-created", null, """[{"type":"create-work-order","params":{"category":"Other","priority":"Low","note":"Check"}}]""", cancellationToken: Token);
        var b = await hotel.RuleAsync("B: work order → task", "maintenance.work-order-created", null, """[{"type":"create-hk-task","params":{"note":"Clean up"}}]""", enabled: false, cancellationToken: Token);

        // Two managers enabling them at the same moment could pass the static check: simulate it by switching B on directly.
        await using (var connection = new NpgsqlConnection(database.SuperuserConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var enable = new NpgsqlCommand("UPDATE automation.rules SET is_enabled = true WHERE id = @id", connection);
            enable.Parameters.AddWithValue("id", b.GetProperty("id").GetGuid());
            await enable.ExecuteNonQueryAsync(Token);
        }

        // A person reports a work order: B → a task (depth 1) → A → a work order (depth 2) → B again: in its own chain, stopped (depth 3).
        var maintenance = await database.SignInAsync(hotel.Hotel.Tenant, "MTS", Token);
        var roomId = hotel.Hotel.RoomTypes[0].RoomIds[0];
        var reported = await maintenance.PostJsonAsync("/api/work-orders", new { roomId, category = "Plumbing", priority = "Normal", description = "Dripping tap" }, Token, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Created, reported.Status);

        var executions = await hotel.ExecutionsAsync(3, Token);
        Assert.Equal(3, executions.Count);
        var (bId, aId) = (b.GetProperty("id").GetGuid(), a.GetProperty("id").GetGuid());
        Assert.Equal([(bId, 1, "Succeeded"), (aId, 2, "Succeeded"), (bId, 3, "SkippedLoop")], executions.Select(row => (row.RuleId, row.Depth, row.Status)));
        Assert.Equal([bId, aId], executions[2].Chain);
        var prevented = Assert.Single(await database.EventsAsync("automation", "automation.loop-prevented", hotel.TenantId, Token));
        Assert.Equal(("Cycle", 3), (prevented.GetProperty("reason").GetString(), prevented.GetProperty("depth").GetInt32()));
        var warned = await Eventually.UntilAsync(
            () => hotel.CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @tenant AND kind = 'automation-loop-prevented'", Token), count => count > 0, Token);
        Assert.True(warned > 0, await OutboxDiagnostics.DescribeAsync(database.SuperuserConnectionString, executions[2].Id.ToString(), TestClock.Now, Token));

        // Exactly one extra work order and one task: the loop did not run on.
        Assert.Equal(2, await hotel.CountAsync("SELECT count(*) FROM maintenance.work_orders WHERE tenant_id = @tenant", Token));
        Assert.Equal(1, await hotel.CountAsync("SELECT count(*) FROM housekeeping.cleaning_tasks WHERE tenant_id = @tenant AND type = 'TouchUp'", Token));
    }

    [Fact]
    public async Task AU2_an_event_caused_at_depth_3_does_not_start_a_rule_at_depth_4()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        await hotel.RuleAsync("Low stock", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);

        // A parent execution at depth 3 of some other rule caused this event.
        var parent = Guid.CreateVersion7();
        await using (var connection = new NpgsqlConnection(database.SuperuserConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO automation.executions (id, tenant_id, property_id, rule_id, rule_version, rule_name, trigger_event_id, trigger_event_type, trigger_occurred_at,
                    correlation_id, depth, chain, status, code, results, room_id, stay_id, request_id, created_at, finished_at)
                VALUES (@id, @tenant, @property, @rule, 1, 'Other', @event, 'dining.stock-low', @now, NULL, 3, ARRAY[]::uuid[], 'Succeeded', NULL, '[]', NULL, NULL, NULL, @now, @now)
                """,
                connection);
            insert.Parameters.AddWithValue("id", parent);
            insert.Parameters.AddWithValue("tenant", hotel.TenantId.Value);
            insert.Parameters.AddWithValue("property", hotel.PropertyId.Value);
            insert.Parameters.AddWithValue("rule", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("event", Guid.CreateVersion7());
            insert.BindRunClock();
            await insert.ExecuteNonQueryAsync(Token);
        }

        await hotel.StockLowAsync(Token, actorType: "Automation", actorId: parent);
        var execution = (await hotel.ExecutionsAsync(2, Token))[1];
        Assert.Equal(("SkippedDepth", 4), (execution.Status, execution.Depth));
        Assert.Single(await database.EventsAsync("automation", "automation.loop-prevented", hotel.TenantId, Token));
        Assert.Equal(0, await hotel.CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @tenant AND kind = 'automation'", Token));
    }

    [Fact]
    public async Task AU10_break_the_same_event_delivered_twice_runs_the_rule_once_even_when_the_inbox_lost_its_row()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        await hotel.RuleAsync("Low stock", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);
        var eventId = await hotel.StockLowAsync(Token);
        Assert.Single(await hotel.ExecutionsAsync(1, Token));
        var notified = await Eventually.UntilAsync(
            () => hotel.CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @tenant AND kind = 'automation'", Token), count => count > 0, Token);
        Assert.Equal(2, notified); // the general manager and the F&B manager hold menu.manage

        // 1. A plain redelivery: the inbox skips it. 2. The inbox row is gone (a crash after the actions, before the commit):
        // the engine finds the execution and does nothing again.
        await RedeliverAsync(eventId, dropInbox: false);
        await RedeliverAsync(eventId, dropInbox: true);
        await Eventually.UntilAsync(
            () => hotel.CountAsync($"SELECT count(*) FROM dining.outbox_messages WHERE id = '{eventId}' AND status = 'Processed'", Token), count => count == 1, Token);
        await Task.Delay(TimeSpan.FromSeconds(1), Token);

        Assert.Single(await hotel.ExecutionsAsync(Token));
        Assert.Equal(2, await hotel.CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @tenant AND kind = 'automation'", Token));

        async Task RedeliverAsync(Guid id, bool dropInbox)
        {
            await Eventually.UntilAsync(
                () => hotel.CountAsync($"SELECT count(*) FROM dining.outbox_messages WHERE id = '{id}' AND status = 'Processed'", Token), count => count == 1, Token);
            await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
            await connection.OpenAsync(Token);
            var sql = (dropInbox ? "DELETE FROM automation.inbox_messages WHERE event_id = @id; " : string.Empty)
                + "UPDATE dining.outbox_messages SET status = 'Pending', next_attempt_at = @now - interval '1 minute' WHERE id = @id; SELECT pg_notify('hos_outbox', 'dining');";
#pragma warning disable CA2100 // Constant test SQL.
            await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
            command.Parameters.AddWithValue("id", id);
            command.BindRunClock();
            await command.ExecuteNonQueryAsync(Token);
        }
    }

    [Fact]
    public async Task AU3_AU7_the_rule_and_the_property_limits_skip_and_record_what_is_over_them()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var limits = await hotel.Manager.PutJsonAsync("/api/automations/settings", new { ruleHourlyLimit = 2, propertyHourlyLimit = 3 }, Token);
        Assert.Equal(HttpStatusCode.OK, limits.Status);
        var first = await hotel.RuleAsync("First", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);
        var second = await hotel.RuleAsync("Second", "dining.stock-low", """{"all":[{"field":"quantity","op":"lt","value":100}]}""", NotifyFoodAndBeverage, cancellationToken: Token);

        for (var i = 0; i < 3; i++)
        {
            await hotel.StockLowAsync(Token);
            await hotel.ExecutionsAsync((i + 1) * 2, Token);
        }

        var executions = await hotel.ExecutionsAsync(Token);
        var firstId = first.GetProperty("id").GetGuid();
        // Event 1: both run (2). Event 2: First runs (3 = property limit), Second is over the property limit. Event 3: First is over its own limit.
        Assert.Equal(
            ["Succeeded", "Succeeded", "Succeeded", "SkippedRateLimit:automation.property_limit_reached", "SkippedRateLimit:automation.rule_limit_reached", "SkippedRateLimit:automation.property_limit_reached"],
            executions.Select(row => row.Code is null ? row.Status : $"{row.Status}:{row.Code}"));
        Assert.Equal(firstId, executions[4].RuleId);
        Assert.Equal(second.GetProperty("id").GetGuid(), executions[3].RuleId);
    }

    [Fact]
    public async Task T1_break_a_rule_of_another_tenant_never_runs_for_this_tenant_and_cannot_be_read_or_changed()
    {
        var mine = await AutomationHotel.CreateAsync(database, Token);
        var theirs = await AutomationHotel.CreateAsync(database, Token);
        var foreign = await theirs.RuleAsync("Theirs", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);
        var foreignId = foreign.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await mine.Manager.GetJsonAsync($"/api/automations/rules/{foreignId}", Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await mine.Manager.PutJsonAsync($"/api/automations/rules/{foreignId}", AutomationHotel.Body("Mine now", "dining.stock-low", null, NotifyFoodAndBeverage, false, foreign.GetProperty("rowVersion").GetUInt32()), Token)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await mine.Manager.DeleteJsonAsync($"/api/automations/rules/{foreignId}", Token)).Status);
        Assert.Empty((await mine.Manager.GetJsonAsync("/api/automations/rules", Token)).Body.EnumerateArray());

        // An event of this tenant: their rule does not run (it would have recorded an execution in either tenant).
        await mine.RuleAsync("Mine", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);
        await mine.StockLowAsync(Token);
        Assert.Single(await mine.ExecutionsAsync(1, Token));
        Assert.Empty(await theirs.ExecutionsAsync(Token));
        Assert.Equal(0, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM automation.executions WHERE rule_id = @rule", Token, ("rule", foreignId)));
    }

    [Fact]
    public async Task AU10_break_a_rule_whose_condition_cannot_be_evaluated_is_recorded_and_does_not_stop_the_others_or_the_event()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var broken = await hotel.RuleAsync("Broken", "dining.stock-low", """{"all":[{"field":"quantity","op":"gt","value":1}]}""", NotifyFoodAndBeverage, cancellationToken: Token);
        var healthy = await hotel.RuleAsync("Healthy", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);

        // The stored condition no longer fits the catalog (a number field compared with a text).
        await using (var connection = new NpgsqlConnection(database.SuperuserConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var corrupt = new NpgsqlCommand("""UPDATE automation.rules SET conditions = '{"all":[{"field":"quantity","op":"gt","value":"ten"}]}' WHERE id = @id""", connection);
            corrupt.Parameters.AddWithValue("id", broken.GetProperty("id").GetGuid());
            await corrupt.ExecuteNonQueryAsync(Token);
        }

        var eventId = await hotel.StockLowAsync(Token);
        var executions = await hotel.ExecutionsAsync(2, Token);
        Assert.Equal(
            [(broken.GetProperty("id").GetGuid(), "ConditionFailed", "automation.rule_invalid"), (healthy.GetProperty("id").GetGuid(), "Succeeded", (string?)null)],
            executions.Select(row => (row.RuleId, row.Status, row.Code)));
        Assert.Equal(1, await Eventually.UntilAsync(
            () => hotel.CountAsync($"SELECT count(*) FROM dining.outbox_messages WHERE id = '{eventId}' AND status = 'Processed' AND attempts = 1", Token), count => count == 1, Token));
    }

    [Fact]
    public async Task AU4_every_save_is_a_new_version_and_an_execution_records_the_version_it_ran()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var rule = await hotel.RuleAsync("Low stock", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);
        var id = rule.GetProperty("id").GetGuid();
        var updated = await hotel.Manager.PutJsonAsync(
            $"/api/automations/rules/{id}",
            AutomationHotel.Body("Low stock (urgent)", "dining.stock-low", """{"all":[{"field":"quantity","op":"lte","value":5}]}""", NotifyFoodAndBeverage, true, rule.GetProperty("rowVersion").GetUInt32()), Token);
        Assert.Equal(HttpStatusCode.OK, updated.Status);
        Assert.Equal(2, updated.Body.GetProperty("version").GetInt32());

        // A save with the old row version is refused (someone else saved in between).
        var stale = await hotel.Manager.PutJsonAsync($"/api/automations/rules/{id}", AutomationHotel.Body("Old", "dining.stock-low", null, NotifyFoodAndBeverage, true, rule.GetProperty("rowVersion").GetUInt32()), Token);
        Assert.Equal(("automation.rule_changed", HttpStatusCode.Conflict), (stale.Code, stale.Status));

        await hotel.StockLowAsync(Token);
        Assert.Equal(2, Assert.Single(await hotel.ExecutionsAsync(1, Token)).RuleVersion);
        var detail = await hotel.Manager.GetJsonAsync($"/api/automations/rules/{id}", Token);
        Assert.Equal([2, 1], detail.Body.GetProperty("versions").EnumerateArray().Select(version => version.GetProperty("version").GetInt32()));
        Assert.True(detail.Body.GetProperty("ownedByMe").GetBoolean());
        Assert.Equal(1, (await hotel.Manager.GetJsonAsync("/api/automations/executions", Token)).Body.GetProperty("items").GetArrayLength());

        // Deleting keeps the history and stops the rule.
        Assert.Equal(HttpStatusCode.NoContent, (await hotel.Manager.DeleteJsonAsync($"/api/automations/rules/{id}", Token)).Status);
        await hotel.StockLowAsync(Token);
        await Task.Delay(TimeSpan.FromSeconds(2), Token);
        Assert.Single(await hotel.ExecutionsAsync(Token));
        Assert.Equal(3, await hotel.CountAsync($"SELECT count(*) FROM automation.rule_versions WHERE tenant_id = @tenant AND rule_id = '{id}'", Token));
    }

    [Fact]
    public async Task Templates_can_be_saved_by_a_general_manager_in_one_click()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        foreach (var key in new[] { "vip-arrival-amenities", "sla-breach-notify-supervisor", "long-stay-linen-change", "repeat-request-priority", "room-out-of-order-notify", "low-stock-notify" })
        {
            var created = await hotel.Manager.PostJsonAsync($"/api/automations/templates/{key}/rules", new { isEnabled = true }, Token);
            Assert.True(created.Status == HttpStatusCode.Created, $"{key}: {created}");
            Assert.Equal(key, created.Body.GetProperty("templateKey").GetString());
        }

        Assert.Equal(6, (await hotel.Manager.GetJsonAsync("/api/automations/rules", Token)).Body.GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await hotel.Manager.PostJsonAsync("/api/automations/templates/unknown/rules", new { isEnabled = true }, Token)).Status);
    }
}

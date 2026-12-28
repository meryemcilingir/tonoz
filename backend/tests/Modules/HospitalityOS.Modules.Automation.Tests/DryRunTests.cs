using System.Net;
using System.Text.Json;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>
/// Task 5.4 (AU5, ADR-0035 §9): the dry-run evaluates a rule's conditions on the Ops Timeline's stored events and never
/// acts; and an enrichment field (the stay's requests of a kind in 24 hours) at run time.
/// </summary>
public sealed class DryRunTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AU5_a_dry_run_counts_what_would_have_matched_on_the_timeline_per_day_with_samples_and_does_nothing()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        foreach (var quantity in new[] { 3, 8, 1 })
        {
            await hotel.StockLowAsync(Token, quantity);
        }

        await Eventually.UntilAsync(
            () => hotel.CountAsync("SELECT count(*) FROM insights.timeline_entries WHERE tenant_id = @tenant AND type = 'dining.stock-low'", Token), count => count == 3, Token);

        var run = await hotel.Manager.PostJsonAsync(
            "/api/automations/dry-run",
            new
            {
                trigger = "dining.stock-low",
                conditions = JsonDocument.Parse("""{"all":[{"field":"quantity","op":"lt","value":5}]}""").RootElement,
                actions = JsonDocument.Parse("""[{"type":"notify","params":{"audience":"FoodAndBeverage","message":"Low"}},{"type":"notify","params":{"audience":"Management","message":"Low"}}]""").RootElement,
            },
            Token);

        Assert.True(run.Status == HttpStatusCode.OK, run.ToString());
        var body = run.Body;
        Assert.Equal((30, 3, 2, 4), (body.GetProperty("days").GetInt32(), body.GetProperty("considered").GetInt32(), body.GetProperty("matches").GetInt32(), body.GetProperty("estimatedActions").GetInt32()));
        Assert.False(body.GetProperty("usesCurrentValues").GetBoolean());
        Assert.Equal(2, Assert.Single(body.GetProperty("perDay").EnumerateArray()).GetProperty("matches").GetInt32());
        var samples = body.GetProperty("samples").EnumerateArray().ToList();
        Assert.Equal(2, samples.Count);
        Assert.All(samples, sample => Assert.Equal("timeline.dining.stock-low", sample.GetProperty("summaryKey").GetString()));

        // AU5: nothing ran, nothing was sent.
        Assert.Empty(await hotel.ExecutionsAsync(Token));
        Assert.Equal(0, await hotel.CountAsync("SELECT count(*) FROM notifications.notifications WHERE tenant_id = @tenant AND kind = 'automation'", Token));

        // Without actions only the conditions are counted; an invalid rule is refused; only holders of automations.dry-run.
        var conditionsOnly = await hotel.Manager.PostJsonAsync("/api/automations/dry-run", new { trigger = "dining.stock-low" }, Token);
        Assert.Equal((3, 0), (conditionsOnly.Body.GetProperty("matches").GetInt32(), conditionsOnly.Body.GetProperty("estimatedActions").GetInt32()));
        Assert.Equal("automation.invalid_rule", (await hotel.Manager.PostJsonAsync("/api/automations/dry-run", new { trigger = "unknown.event" }, Token)).Code);
        var reception = await database.SignInAsync(hotel.Hotel.Tenant, "REC", Token);
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.PostJsonAsync("/api/automations/dry-run", new { trigger = "dining.stock-low" }, Token)).Status);
    }

    [Fact]
    public async Task Repeat_request_template_a_second_request_of_the_same_kind_raises_its_priority_through_the_enrichment_field()
    {
        var stay = await database.StayHotelAsync(Token);
        var hotel = new AutomationHotel(database, stay.Hotel, stay.Manager);
        var template = await stay.Manager.PostJsonAsync("/api/automations/templates/repeat-request-priority/rules", new { isEnabled = true }, Token);
        Assert.True(template.Status == HttpStatusCode.Created, template.ToString());

        var roomId = stay.Hotel.Type("DBL").RoomIds[0];
        Assert.Equal(HttpStatusCode.Created, (await stay.CheckInAsync(await stay.ArrivalAsync(roomId, cancellationToken: Token), cancellationToken: Token)).Status);
        var first = await stay.Desk.PostJsonAsync("/api/guest-services/requests", new { category = "Towels", roomId }, Token, Guid.NewGuid().ToString("N"));
        Assert.True(first.Status == HttpStatusCode.Created, first.ToString());

        // "The second request" is counted when the event is handled: wait until the first one's event was handled everywhere.
        var firstId = first.Body.GetProperty("id").GetGuid().ToString();
        Assert.Equal(1, await Eventually.UntilAsync(
            () => hotel.CountAsync($"SELECT count(*) FROM guestservices.outbox_messages WHERE tenant_id = @tenant AND type = 'guestservices.service-request-created' AND payload->>'requestId' = '{firstId}' AND status = 'Processed'", Token),
            count => count == 1, Token));
        var second = await stay.Desk.PostJsonAsync("/api/guest-services/requests", new { category = "Towels", roomId }, Token, Guid.NewGuid().ToString("N"));
        var secondId = second.Body.GetProperty("id").GetGuid();

        // Only the second matches (stay.requestsInCategory24h ≥ 2): one execution, the request is High, the front office is told.
        var execution = Assert.Single(await hotel.ExecutionsAsync(1, Token));
        Assert.Equal("Succeeded", execution.Status);
        Assert.Equal(secondId, execution.Results.EnumerateArray().First().GetProperty("entityId").GetGuid());
        var requests = await stay.Manager.GetJsonAsync("/api/guest-services/requests", Token);
        Assert.Equal("High", requests.Body.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == secondId).GetProperty("priority").GetString());
        stay.Desk.Dispose();
    }
}

using System.Net;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>Task 5.9: the feature flag "automations" stops every rule of a hotel; a group-wide value needs org.properties.manage.</summary>
public sealed class FeatureFlagTests(PostgresFixture database)
{
    private const string NotifyFoodAndBeverage = """[{"type":"notify","params":{"audience":"FoodAndBeverage","message":"Stock is low"}}]""";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_automations_flag_switched_off_for_the_hotel_stops_its_rules_and_inherits_back_when_cleared()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        await hotel.RuleAsync("Low stock", "dining.stock-low", null, NotifyFoodAndBeverage, cancellationToken: Token);

        var off = await hotel.Manager.PutJsonAsync("/api/feature-flags/automations", new { scope = "Property", value = false }, Token);
        Assert.True(off.Status == HttpStatusCode.OK, off.ToString());
        Assert.False(off.Body.GetProperty("enabled").GetBoolean());
        var stopped = await hotel.StockLowAsync(Token);
        await Eventually.UntilAsync(
            () => hotel.CountAsync($"SELECT count(*) FROM dining.outbox_messages WHERE id = '{stopped}' AND status = 'Processed'", Token), count => count == 1, Token);
        Assert.Empty(await hotel.ExecutionsAsync(Token));

        // Back to the default (on): the next event runs the rule.
        var cleared = await hotel.Manager.PutJsonAsync("/api/feature-flags/automations", new { scope = "Property", value = (bool?)null }, Token);
        Assert.True(cleared.Body.GetProperty("enabled").GetBoolean());
        await hotel.StockLowAsync(Token);
        Assert.Single(await hotel.ExecutionsAsync(1, Token));

        var flags = await hotel.Manager.GetJsonAsync("/api/feature-flags", Token);
        Assert.Equal(["automations", "housekeeping.smart-order"], flags.Body.EnumerateArray().Select(flag => flag.GetProperty("key").GetString()));
    }

    [Fact]
    public async Task A_group_wide_value_needs_whoever_manages_the_groups_hotels_and_a_hotel_value_overrides_it()
    {
        var hotel = await AutomationHotel.CreateAsync(database, Token);
        var refused = await hotel.Manager.PutJsonAsync("/api/feature-flags/automations", new { scope = "Tenant", value = false }, Token);
        Assert.Equal(("platform.flag_scope_not_allowed", HttpStatusCode.Forbidden), (refused.Code, refused.Status));

        var owner = await database.SignInAsync(hotel.Hotel.Tenant, "OW", Token, propertyScoped: false);
        var group = await owner.PutJsonAsync("/api/feature-flags/automations", new { scope = "Tenant", value = false }, Token);
        Assert.True(group.Status == HttpStatusCode.OK, group.ToString());
        Assert.False(group.Body.GetProperty("enabled").GetBoolean());

        var hotelOn = await hotel.Manager.PutJsonAsync("/api/feature-flags/automations", new { scope = "Property", value = true }, Token);
        Assert.Equal((false, true, true), (hotelOn.Body.GetProperty("tenantValue").GetBoolean(), hotelOn.Body.GetProperty("propertyValue").GetBoolean(), hotelOn.Body.GetProperty("enabled").GetBoolean()));
        Assert.Equal(HttpStatusCode.NotFound, (await hotel.Manager.PutJsonAsync("/api/feature-flags/unknown", new { scope = "Property", value = true }, Token)).Status);
    }
}

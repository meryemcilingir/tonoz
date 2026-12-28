using System.Net;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.GuestServices.Features;
using Microsoft.Extensions.DependencyInjection;
using static HospitalityOS.Modules.GuestServices.Tests.GuestServicesTestKit;

namespace HospitalityOS.Modules.GuestServices.Tests;

/// <summary>
/// Task 4.7 — the Guest Recovery Engine (S4, S5; owner 2026-12-27): signals from the stay's requests, a weighted score,
/// exactly one open case per stay, the GM workflow and compensation as a money operation (B6 limit, GM approval above it).
/// Time-driven signals run on a host with its own clock (from the run's time, no outbox); the credit test runs on the
/// shared host, whose outbox reaches Notifications and Billing.
/// </summary>
public sealed class RecoveryTests(PostgresFixture database)
{
    [Fact]
    public async Task S4_S5_a_repeat_complaint_and_an_sla_breach_open_one_case_with_its_signals_and_the_managers_are_told()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var (hotel, guest, stay) = await GuestAsync(api);

        // F-8: the air conditioning, twice within 24 hours; the first one runs past its 30 minutes.
        Assert.Equal(HttpStatusCode.Created, (await GuestRequestAsync(guest, "MaintenanceIssue", "The air conditioning is not working.")).Status);
        clock.Advance(TimeSpan.FromMinutes(31));
        Assert.True((await SweepAsync(api, hotel.Hotel.Tenant)).IsSuccess);
        Assert.Equal(HttpStatusCode.Created, (await GuestRequestAsync(guest, "MaintenanceIssue", "Still no cooling, this is terrible.")).Status);

        await ScanAsync(api, hotel);
        var cases = await CasesAsync(hotel.Manager);
        var opened = Assert.Single(cases);
        Assert.Equal(stay, opened.GetProperty("stayId").GetGuid());
        Assert.True(opened.GetProperty("score").GetInt32() >= 60, opened.ToString());
        var kinds = opened.GetProperty("signals").EnumerateArray().Select(signal => signal.GetProperty("kind").GetString()).ToHashSet();
        Assert.Contains("SlaBreach", kinds);
        Assert.Contains("Repeat", kinds);
        Assert.Contains("NegativeWords", kinds);
        Assert.Contains("Escalation", kinds);

        // S5: the scan again — no second case, the same signals (each once).
        var signals = await SignalCountAsync(stay);
        await ScanAsync(api, hotel);
        Assert.Single(await CasesAsync(hotel.Manager));
        Assert.Equal(signals, await SignalCountAsync(stay));

        // The managers are told through one event (Notifications: recovery.cases.manage), however often the scan runs.
        Assert.Single(await database.EventsAsync("guestservices", "guestservices.recovery-case-opened", hotel.Hotel.Tenant.TenantId, Token));

        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task S5_two_scans_at_the_same_moment_open_exactly_one_case()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var (hotel, guest, stay) = await GuestAsync(api);
        // A repeat with unhappy words twice: 30 + 25 + 25.
        Assert.Equal(HttpStatusCode.Created, (await GuestRequestAsync(guest, "MaintenanceIssue", "The kettle is broken, unacceptable.")).Status);
        Assert.Equal(HttpStatusCode.Created, (await GuestRequestAsync(guest, "MaintenanceIssue", "Still no kettle — terrible.")).Status);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ScanAsync(api, hotel)));

        Assert.Equal(1L, await SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.recovery_cases WHERE stay_id = @s AND status = 'Open'", Token, ("s", stay)));
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task S4_the_threshold_weights_and_unresolved_window_are_the_propertys_and_a_low_score_opens_nothing()
    {
        var clock = ClockAtRunTime();
        await using var api = await ClockedApiAsync(database, clock);
        var (hotel, guest, _) = await GuestAsync(api);
        var settings = await hotel.Manager.GetJsonAsync("/api/recovery/settings", Token);
        Assert.Equal(60, settings.Body.GetProperty("threshold").GetInt32());
        Assert.Equal(2, settings.Body.GetProperty("unresolvedHours").GetInt32());

        // Only the unresolved signal, worth 70 with a window of one hour: the case opens after the hour, not before.
        var saved = await hotel.Manager.PutJsonAsync(
            "/api/recovery/settings",
            new { unresolvedHours = 1, threshold = 70, weights = new Dictionary<string, int> { ["Unresolved"] = 70, ["SlaBreach"] = 0, ["Escalation"] = 0 }, version = (uint?)null },
            Token);
        Assert.True(saved.Status == HttpStatusCode.OK, saved.ToString());
        await GuestRequestAsync(guest, "Other", "Could someone bring an adapter for the plug?");
        clock.Advance(TimeSpan.FromMinutes(50));
        await SweepAsync(api, hotel.Hotel.Tenant);
        await ScanAsync(api, hotel);
        Assert.Empty(await CasesAsync(hotel.Manager));

        clock.Advance(TimeSpan.FromMinutes(15));
        await ScanAsync(api, hotel);
        var opened = Assert.Single(await CasesAsync(hotel.Manager));
        Assert.Equal(70, opened.GetProperty("score").GetInt32());
        hotel.Desk.Dispose();
    }

    [Fact]
    public async Task S5_B6_a_credit_within_the_limit_reaches_the_folio_above_it_waits_for_the_gm_and_the_case_is_resolved_once()
    {
        // The shared host: a repeat with unhappy words twice (30 + 25 + 25) opens the case without waiting for an SLA.
        var api = database.Api;
        var (hotel, guest, stay) = await GuestAsync(api);
        await GuestRequestAsync(guest, "MaintenanceIssue", "The shower is broken, horrible.");
        await GuestRequestAsync(guest, "MaintenanceIssue", "Shower still broken, unacceptable.");
        await ScanAsync(api, hotel);
        var caseId = Assert.Single(await CasesAsync(hotel.Manager)).GetProperty("id").GetGuid();

        // The GM and the front office manager are told (outbox → Notifications).
        var told = await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = 'recovery-case-opened'", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count > 0,
            Token);
        Assert.True(told > 0);
        using var frontOffice = await database.SignInAsync(hotel.Hotel.Tenant, "FDM", Token, api: hotel.Api);
        using var receptionist = await database.SignInAsync(hotel.Hotel.Tenant, "REC", Token, api: hotel.Api);

        // A gesture: no money, just the record (F-8: a complimentary dessert).
        var gesture = await frontOffice.PostJsonAsync($"/api/recovery/cases/{caseId}/actions", new { kind = "Gesture", text = "Complimentary dessert sent to the room." }, Token);
        Assert.True(gesture.Status == HttpStatusCode.OK, gesture.ToString());

        // A receptionist neither sees recovery cases nor may credit the folio (sensitive permission).
        Assert.Equal(HttpStatusCode.Forbidden, (await receptionist.GetJsonAsync("/api/recovery/cases", Token)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await receptionist.PostJsonAsync($"/api/recovery/cases/{caseId}/credits", new { amount = 20m, text = "Sorry" }, Token)).Status);

        // Within the property's limit (100): granted, Billing posts an allowance on the open folio.
        var within = await frontOffice.PostJsonAsync($"/api/recovery/cases/{caseId}/credits", new { amount = 25m, text = "Shower out of order" }, Token);
        Assert.True(within.Status == HttpStatusCode.OK, within.ToString());
        Assert.Equal("Granted", Action(within.Body, "Credit", 0).GetProperty("status").GetString());
        await AllowancesAsync(stay, 1);

        // Above it: waits for the GM; the front office manager cannot approve it, the GM can — once.
        var above = await frontOffice.PostJsonAsync($"/api/recovery/cases/{caseId}/credits", new { amount = 150m, text = "Two nights without a shower" }, Token);
        var pending = Action(above.Body, "Credit", 1);
        Assert.Equal("PendingApproval", pending.GetProperty("status").GetString());
        var pendingId = pending.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await frontOffice.PostJsonAsync($"/api/recovery/credits/{pendingId}/approval", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await hotel.Manager.PostJsonAsync($"/api/recovery/credits/{pendingId}/approval", new { }, Token)).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await hotel.Manager.PostJsonAsync($"/api/recovery/credits/{pendingId}/approval", new { }, Token)).Status);
        await AllowancesAsync(stay, 2);
        Assert.Equal(175m, await SqlHelpers.ScalarAsync<decimal>(
            database.SuperuserConnectionString, "SELECT sum(e.amount) FROM billing.folio_entries e JOIN billing.folios f ON f.id = e.folio_id WHERE f.stay_id = @s AND e.type = 'Allowance'", Token, ("s", stay)));

        // The GM's own credits above the limit are granted at once (owner, 2026-12-28) — each with a security event; above the
        // owner alert amount (default 500) the owner is notified too.
        using var owner = await database.SignInAsync(hotel.Hotel.Tenant, "OW", Token, api: hotel.Api);
        var ownCredit = await hotel.Manager.PostJsonAsync($"/api/recovery/cases/{caseId}/credits", new { amount = 120m, text = "Late breakfast" }, Token);
        Assert.Equal("Granted", Action(ownCredit.Body, "Credit", 2).GetProperty("status").GetString());
        var large = await hotel.Manager.PostJsonAsync($"/api/recovery/cases/{caseId}/credits", new { amount = 600m, text = "The anniversary dinner was spoiled" }, Token);
        Assert.Equal("Granted", Action(large.Body, "Credit", 3).GetProperty("status").GetString());
        await AllowancesAsync(stay, 4);
        foreach (var (outcome, expected) in new[] { ("above_limit", 1L), ("above_owner_alert", 1L) })
        {
            Assert.Equal(expected, await SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString,
                "SELECT count(*) FROM audit.security_events WHERE tenant_id = @t AND kind = 'recovery.credit_self_approved_above_limit' AND outcome = @o",
                Token,
                ("t", hotel.Hotel.Tenant.TenantId.Value),
                ("o", outcome)));
        }

        var ownerTold = await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM notifications.notifications WHERE tenant_id = @t AND kind = 'recovery-credit-owner-alert'", Token, ("t", hotel.Hotel.Tenant.TenantId.Value)),
            count => count > 0,
            Token);
        Assert.Equal(1L, ownerTold);

        // Resolved once; a second resolution is refused.
        var resolved = await frontOffice.PostJsonAsync($"/api/recovery/cases/{caseId}/resolution", new { resolution = "Guest thanked us for the dessert and the credit.", version = (uint?)null }, Token);
        Assert.True(resolved.Status == HttpStatusCode.OK, resolved.ToString());
        Assert.Equal("Resolved", resolved.Body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await frontOffice.PostJsonAsync($"/api/recovery/cases/{caseId}/resolution", new { resolution = "again", version = (uint?)null }, Token)).Status);
        Assert.Empty(await CasesAsync(hotel.Manager));
        hotel.Desk.Dispose();
    }

    private async Task<(StayHotel Hotel, HttpClient Guest, Guid Stay)> GuestAsync(ApiFactory api)
    {
        var hotel = await database.StayHotelAsync(Token, api);
        var stay = await InHouseAsync(hotel, hotel.Hotel.Type("DBL").RoomIds[0]);
        return (hotel, await GuestAppAsync(hotel, stay), stay);
    }

    /// <summary>One recovery scan for the hotel's property, as the scheduler runs it.</summary>
    private static async Task ScanAsync(ApiFactory api, StayHotel hotel)
    {
        await using var scope = api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(hotel.Hotel.Tenant.TenantId, hotel.Hotel.Tenant.PropertyId);
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().SendAsync(new ScanRecoverySignals(), Token);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
    }

    private static async Task<List<JsonElement>> CasesAsync(HttpClient manager)
    {
        var cases = await manager.GetJsonAsync("/api/recovery/cases", Token);
        Assert.True(cases.Status == HttpStatusCode.OK, cases.ToString());
        return [.. cases.Body.EnumerateArray()];
    }

    private static JsonElement Action(JsonElement recoveryCase, string kind, int index) =>
        recoveryCase.GetProperty("actions").EnumerateArray().Where(action => action.GetProperty("kind").GetString() == kind).ElementAt(index);

    private Task<long> SignalCountAsync(Guid stay) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, "SELECT count(*) FROM guestservices.recovery_signals WHERE stay_id = @s", Token, ("s", stay));

    private async Task AllowancesAsync(Guid stay, long expected)
    {
        var count = await Eventually.UntilAsync(
            () => SqlHelpers.ScalarAsync<long>(
                database.SuperuserConnectionString,
                "SELECT count(*) FROM billing.folio_entries e JOIN billing.folios f ON f.id = e.folio_id WHERE f.stay_id = @s AND e.type = 'Allowance'",
                Token,
                ("s", stay)),
            value => value >= expected,
            Token);
        Assert.Equal(expected, count);
    }
}

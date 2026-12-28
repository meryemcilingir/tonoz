using System.Net;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.Guests.Tests;

/// <summary>Task 5.9: the guest export — personal data for guests.export only, recorded as a security event.</summary>
public sealed class GuestCsvTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Guests_export_is_for_guests_export_only_and_is_recorded_as_a_security_event()
    {
        var hotel = await database.SeedHotelAsync(await database.CreateTenantAsync(Token), Token);
        await database.SeedGuestAsync(hotel, Token);
        var manager = await database.SignInAsync(hotel.Tenant, "GM", Token);

        var export = await manager.GetAsync("/api/guests/export", Token);
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var text = await export.Content.ReadAsStringAsync(Token);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("firstName,lastName,email,phone,language,vipLevel,createdAt", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains("seeded.guest@example.test", lines[1], StringComparison.Ordinal);
        Assert.Equal("1", await SqlHelpers.ScalarAsync<string>(
            database.SuperuserConnectionString, "SELECT outcome FROM audit.security_events WHERE tenant_id = @t AND kind = 'guests.exported'", Token, ("t", hotel.Tenant.TenantId.Value)));

        var reception = await database.SignInAsync(hotel.Tenant, "REC", Token); // guests.view, not guests.export
        Assert.Equal(HttpStatusCode.Forbidden, (await reception.GetAsync("/api/guests/export", Token)).StatusCode);
    }
}

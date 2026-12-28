using System.Globalization;
using System.Net;
using HospitalityOS.IntegrationTests;

namespace HospitalityOS.Modules.Reservations.Tests;

/// <summary>Task 5.9: nightly rates as CSV — export, a checked import (all or nothing), the grid shows the imported prices.</summary>
public sealed class RateCsvTests(PostgresFixture database)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rates_export_and_import_with_a_validation_report_all_or_nothing()
    {
        var hotel = await database.StayHotelAsync(Token);
        var day = hotel.Today.AddDays(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var yesterday = hotel.Today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var export = await hotel.Manager.GetAsync($"/api/rate-plans/daily-rates/export?from={day}&to={day}", Token);
        var text = await export.Content.ReadAsStringAsync(Token);
        Assert.StartsWith("ratePlan,roomType,date,amount,currency\r\n", text, StringComparison.Ordinal);
        Assert.Contains($"BAR,DBL,{day},100.00,EUR", text, StringComparison.Ordinal);

        var bad = $"ratePlan,roomType,date,amount,currency\nBAR,DBL,{day},135.50,EUR\nNRF,DBL,{day},90,EUR\nBAR,XYZ,{day},90,EUR\nBAR,STE,{yesterday},-5,USD\n";
        var refused = await hotel.Manager.PostJsonAsync("/api/rate-plans/daily-rates/import?dryRun=false", new { csv = bad }, Token);
        Assert.True(refused.Status == HttpStatusCode.OK, refused.ToString());
        Assert.Equal(0, refused.Body.GetProperty("written").GetInt32());
        Assert.Equal(
            [(3, "ratePlan"), (4, "roomType"), (5, "date"), (5, "amount"), (5, "currency")],
            refused.Body.GetProperty("errors").EnumerateArray().Select(error => (error.GetProperty("line").GetInt32(), error.GetProperty("column").GetString())));

        var good = $"ratePlan,roomType,date,amount\nBAR,DBL,{day},135.50\nBAR,STE,{day},210\n";
        var imported = await hotel.Manager.PostJsonAsync("/api/rate-plans/daily-rates/import?dryRun=false", new { csv = good }, Token);
        Assert.Equal(2, imported.Body.GetProperty("written").GetInt32());
        var after = await (await hotel.Manager.GetAsync($"/api/rate-plans/daily-rates/export?from={day}&to={day}", Token)).Content.ReadAsStringAsync(Token);
        Assert.Contains($"BAR,DBL,{day},135.50,EUR", after, StringComparison.Ordinal);
        Assert.Contains($"BAR,STE,{day},210.00,EUR", after, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await hotel.Desk.GetAsync("/api/rate-plans/daily-rates/export", Token)).StatusCode);
        hotel.Desk.Dispose();
    }
}

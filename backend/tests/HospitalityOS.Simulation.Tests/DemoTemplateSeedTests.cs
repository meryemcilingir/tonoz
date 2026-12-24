using System.Globalization;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Simulation.DemoTemplate;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HospitalityOS.Simulation.Tests;

/// <summary>
/// The demo template seed against a real PostgreSQL: played through the real endpoints on a virtual clock, it produces
/// the picture of the design brief (design-tokens.md §6, Command Center), changes nothing when run again the same day and
/// rolls forward when run on a later day. Results are read through the regular API (real clock), as a user would.
/// </summary>
public sealed class DemoTemplateSeedTests(SimulationDatabase database)
{
    /// <summary>Set to <c>1</c> by the nightly "Performance budgets" workflow: the sandbox clone is held to ADR-0006's 2 s.</summary>
    public const string PerformanceBudgetsVariable = "HOS_PERF_BUDGETS";

    private static readonly TimeSpan _performanceCloneBudget = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan _sanityCloneBudget = TimeSpan.FromSeconds(5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Seed_produces_the_design_brief_picture_is_idempotent_and_rolls_forward()
    {
        await database.LoadDevSeedAsync(Token);
        var realTime = new ShiftableTimeProvider();
        var clock = new VirtualClock(realTime);
        await using var api = new ApiFactory(database, configureServices: services => services.AddVirtualClock(clock));
        await api.StartAsync();
        using var http = api.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        var today = AuroraTemplate.LocalDate(realTime.GetUtcNow());

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var outcome = await SeedDemoMode.PlayAsync(api.Services, http, Token);
        TestContext.Current.TestOutputHelper?.WriteLine($"Demo template seeded in {watch.Elapsed.TotalSeconds:F1} s");

        Assert.Equal(DemoSeedOutcome.Created, outcome.Aurora);
        Assert.Equal(DemoSeedOutcome.Created, outcome.Harbor);
        Assert.Equal([AuroraTemplate.TemplateKey, HarborTemplate.TemplateKey], outcome.FrozenTemplates);

        // The hosted demo's snapshot (task 2.15) is exported from exactly this moment: both templates freshly frozen.
        // HOS_UPDATE_DEMO_TEMPLATES=1 rewrites deploy/demo/demo-templates.json.gz (manual workflow "Demo templates").
        if (Environment.GetEnvironmentVariable(DemoTemplateSnapshotTests.UpdateVariable) == "1")
        {
            await DemoTemplateSnapshotTests.ExportAsync(api.Services, Token);
        }
        using var reception = await database.SignInSeedUserAsync(DevSeed.ReceptionistEmail, DevSeed.BoutiqueHotel, Token);
        var board = await BoardAsync(reception);
        Assert.Equal(today, board.BusinessDate);
        var picture = Picture(board.Rooms);
        AssertDesignBriefPicture(picture);

        // Today's arrivals: 8, three of them still without a room; Amelia Foster in 208 due at 15:20.
        var arrivals = (await reception.GetJsonAsync($"/api/reservations?arrivalFrom={today:yyyy-MM-dd}&arrivalTo={today:yyyy-MM-dd}&status=Confirmed", Token)).Body.EnumerateArray().ToList();
        Assert.Equal(8, arrivals.Count);
        Assert.Equal(3, arrivals.Count(reservation => reservation.GetProperty("lines")[0].GetProperty("rooms").GetArrayLength() == 0));
        var amelia = Assert.Single(arrivals, reservation => reservation.GetProperty("booker").GetProperty("lastName").GetString() == "Foster");
        Assert.Equal("15:20:00", amelia.GetProperty("expectedArrivalTime").GetString());
        Assert.Equal("208", amelia.GetProperty("lines")[0].GetProperty("rooms")[0].GetProperty("roomNumber").GetString());

        // Tomorrow: Lucas Price was booked into 108 before it went out of order → conflict.
        var tomorrow = today.AddDays(1);
        var lucas = Assert.Single(
            (await reception.GetJsonAsync($"/api/reservations?arrivalFrom={tomorrow:yyyy-MM-dd}&arrivalTo={tomorrow:yyyy-MM-dd}", Token)).Body.EnumerateArray(),
            reservation => reservation.GetProperty("booker").GetProperty("lastName").GetString() == "Price");
        var segment = lucas.GetProperty("lines")[0].GetProperty("rooms")[0];
        Assert.Equal("108", segment.GetProperty("roomNumber").GetString());
        Assert.Equal("OutOfOrder", segment.GetProperty("blockedBy").GetString());
        Assert.Contains("Conflict", picture["108"].Flags);

        // About 120 reservations over ±30 days.
        var count = 0;
        foreach (var from in new[] { today.AddDays(-DemoTemplatePlan.HistoryDays), today.AddDays(1) })
        {
            var to = from == today.AddDays(1) ? today.AddDays(DemoTemplatePlan.HistoryDays) : today;
            count += (await reception.GetJsonAsync($"/api/reservations?arrivalFrom={from:yyyy-MM-dd}&arrivalTo={to:yyyy-MM-dd}", Token)).Body.GetArrayLength();
        }

        Assert.InRange(count, 100, 140);

        // Night audits ran: the guest in 204 (Daniel Moore, Deluxe, EUR 142) has room charges on the folio.
        var stay = Assert.Single((await reception.GetJsonAsync("/api/stays", Token)).Body.EnumerateArray(), candidate => candidate.GetProperty("roomNumber").GetString() == "204");
        var folio = (await reception.GetJsonAsync($"/api/folios?stayId={stay.GetProperty("id").GetGuid()}", Token)).Body;
        var charges = folio.GetProperty("entries").EnumerateArray().Where(entry => entry.GetProperty("category").GetString() == "Room").ToList();
        Assert.NotEmpty(charges);
        Assert.All(charges, charge => Assert.Equal(142m, decimal.Parse(charge.GetProperty("amount").GetProperty("amount").ToString(), CultureInfo.InvariantCulture)));

        // H6 over 30 days of history: no stayover of an earlier day is left open or assigned (those that were never
        // started expired); today's three started stayovers are in progress, their rooms Cleaning.
        Assert.Equal(0, await StayoversAsync("business_date < @d AND status IN ('Open', 'Assigned')", today));
        Assert.True(await StayoversAsync("business_date < @d AND status = 'Expired'", today) > 0);
        Assert.Equal(0, await StayoversAsync("business_date < @d AND status = 'Cancelled' AND stay_id IN (SELECT stay_id FROM housekeeping.in_house_stays)", today));
        Assert.Equal(["103", "207", "301"], await StayoverRoomsAsync("business_date = @d AND status = 'InProgress'", today));
        Assert.Equal(["102", "204", "206"], await StayoverRoomsAsync("business_date = @d AND status = 'Open'", today));

        // Sandboxes: both hotels cloned within the budget (median of five after a warm-up), Aurora shows the exact picture
        // on today's dates; the template is untouched.
        var templateRows = await TenantRowsAsync(await TemplateTenantAsync(AuroraTemplate.TemplateKey));
        await AssertSandboxCloneTimeAsync(api);
        await AssertSandboxAsync(api, clock, today);
        Assert.Equal(templateRows, await TenantRowsAsync(await TemplateTenantAsync(AuroraTemplate.TemplateKey)));

        // Same day again: nothing changes.
        var again0 = await SeedDemoMode.PlayAsync(api.Services, http, Token);
        Assert.Equal((DemoSeedOutcome.UpToDate, DemoSeedOutcome.UpToDate), (again0.Aurora, again0.Harbor));
        Assert.Empty(again0.FrozenTemplates);
        var again = await BoardAsync(reception);
        Assert.Equal(board.Sequence, again.Sequence);

        // A day later: the missing day is played and audited; the hotel is at the new business date.
        realTime.Shift(TimeSpan.FromDays(1));
        var rolled = await SeedDemoMode.PlayAsync(api.Services, http, Token);
        Assert.Equal((DemoSeedOutcome.RolledForward, DemoSeedOutcome.RolledForward), (rolled.Aurora, rolled.Harbor));
        Assert.Empty(rolled.FrozenTemplates);
        var business = (await reception.GetJsonAsync("/api/business-day", Token)).Body;
        Assert.Equal(tomorrow, DateOnly.Parse(business.GetProperty("date").GetString()!, CultureInfo.InvariantCulture));
        Assert.Empty((await reception.GetJsonAsync($"/api/stays?departure={today:yyyy-MM-dd}", Token)).Body.EnumerateArray());

        // H6 after the played day: no stayover of an earlier day is left open or assigned.
        Assert.Equal(0, await StayoversAsync("business_date < @d AND status IN ('Open', 'Assigned')", tomorrow));

        // The dev hotel has moved on, the template has not: a sandbox made a day later still shows the exact picture,
        // on that day's dates (task 2.9: the design brief's picture is guaranteed in every sandbox).
        await AssertSandboxAsync(api, clock, tomorrow);
    }

    /// <summary>
    /// ADR-0006's budget: a sandbox (both hotels) is cloned in under 2 s. One clone first as a warm-up (the first one
    /// after the seed pays for cold caches and plans), then the median of five must be within the budget; all five
    /// timings — round trip and the server's own (Server-Timing) — go to the test output and the run's summary, so a miss
    /// shows where the time went. The 2 s budget is a performance check on a quiet runner: the nightly workflow
    /// "Performance budgets" sets <c>HOS_PERF_BUDGETS=1</c>. Pull requests share busy runners (2.34 s seen) and check a
    /// loose 5 s only, which still catches a clone that went wrong (a lost index, a per-row loop).
    /// </summary>
    private static async Task AssertSandboxCloneTimeAsync(ApiFactory api)
    {
        const int Measured = 5;
        var performance = Environment.GetEnvironmentVariable(PerformanceBudgetsVariable) == "1";
        var budget = performance ? _performanceCloneBudget : _sanityCloneBudget;
        var kind = performance ? "performance budget (ADR-0006)" : "sanity check; the 2 s budget runs nightly";
        using var visitor = api.CreateHttpsClient();
        var warmUp = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        Assert.Equal(System.Net.HttpStatusCode.Created, warmUp.Status);
        TestContext.Current.TestOutputHelper?.WriteLine($"Sandbox warm-up: {warmUp.Headers.GetValues("Server-Timing").Single()}");

        var timings = new List<double>();
        for (var run = 1; run <= Measured; run++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
            watch.Stop();
            Assert.Equal(System.Net.HttpStatusCode.Created, created.Status);
            timings.Add(watch.Elapsed.TotalMilliseconds);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"Sandbox {run}/{Measured}: {watch.ElapsedMilliseconds} ms round trip ({created.Headers.GetValues("Server-Timing").Single()})");
        }

        var median = timings.Order().ElementAt(Measured / 2);
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Sandbox clone median {median:F0} ms over {Measured} (all: {string.Join(", ", timings.Select(timing => timing.ToString("F0", CultureInfo.InvariantCulture)))} ms)");

        // Also on the CI run's summary page (ci.yml), like the tenant isolation report: the numbers are visible on a pass too.
        await File.WriteAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "sandbox-clone-timings.md"),
            $"### Sandbox clone (budget {budget.TotalSeconds:F0} s, {kind})\n\nWarm-up: {warmUp.Headers.GetValues("Server-Timing").Single()}. "
            + $"Measured round trips: {string.Join(", ", timings.Select(timing => timing.ToString("F0", CultureInfo.InvariantCulture)))} ms; **median {median:F0} ms**.\n",
            Token);
        Assert.True(median < budget.TotalMilliseconds, $"Creating a sandbox took {median:F0} ms (median of {Measured}, budget {budget.TotalSeconds:F0} s, {kind}).");
    }

    /// <summary>
    /// Creates a sandbox through the API and checks it (the clone time is measured by <see cref="AssertSandboxCloneTimeAsync"/>): Aurora's business date is
    /// <paramref name="today"/> with the design brief's picture, today's arrivals and tomorrow's conflict; Harbor City
    /// Hotel is a different hotel in its own tenant, with its own accent colour, and neither sees the other's data.
    /// </summary>
    private async Task AssertSandboxAsync(ApiFactory api, VirtualClock clock, DateOnly today)
    {
        using var visitor = api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        Assert.Equal(System.Net.HttpStatusCode.Created, created.Status);

        var hotel = created.Body.GetProperty("hotel");
        var sibling = created.Body.GetProperty("sibling");
        Assert.Equal("Aurora Hotels", hotel.GetProperty("name").GetString());
        Assert.Equal("Harbor City Hotel", sibling.GetProperty("name").GetString());
        Assert.NotEqual(hotel.GetProperty("accentLight").GetString(), sibling.GetProperty("accentLight").GetString());

        var auroraTenant = hotel.GetProperty("tenantId").GetGuid();
        using var reception = await SandboxClientAsync(api, clock, auroraTenant, "reception", "Aurora Boutique Hotel");
        var board = await BoardAsync(reception);
        Assert.Equal(today, board.BusinessDate);
        AssertDesignBriefPicture(Picture(board.Rooms));
        var arrivals = (await reception.GetJsonAsync($"/api/reservations?arrivalFrom={today:yyyy-MM-dd}&arrivalTo={today:yyyy-MM-dd}&status=Confirmed", Token)).Body.EnumerateArray().ToList();
        Assert.Equal(8, arrivals.Count);
        Assert.Contains(arrivals, reservation => reservation.GetProperty("booker").GetProperty("lastName").GetString() == "Foster");
        var tomorrow = today.AddDays(1);
        var nextDay = (await reception.GetJsonAsync($"/api/reservations?arrivalFrom={tomorrow:yyyy-MM-dd}&arrivalTo={tomorrow:yyyy-MM-dd}", Token)).Body.EnumerateArray();
        Assert.Contains(nextDay, reservation => reservation.GetProperty("booker").GetProperty("lastName").GetString() == "Price"
                                                && reservation.GetProperty("lines")[0].GetProperty("rooms")[0].GetProperty("blockedBy").GetString() == "OutOfOrder");

        var harborTenant = sibling.GetProperty("tenantId").GetGuid();
        using var harbor = await SandboxClientAsync(api, clock, harborTenant, "reception", "Harbor City Hotel");
        var harborBoard = await BoardAsync(harbor);
        Assert.Equal(24, harborBoard.Rooms.Count);
        Assert.Contains(harborBoard.Rooms, room => room.Occupancy == "Occupied");

        // Isolation: Aurora's receptionist cannot read a Harbor reservation (404, as if it did not exist).
        var harborReservations = (await harbor.GetJsonAsync($"/api/reservations?arrivalFrom={today.AddDays(-10):yyyy-MM-dd}&arrivalTo={today.AddDays(14):yyyy-MM-dd}", Token)).Body.EnumerateArray().ToList();
        Assert.NotEmpty(harborReservations);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await reception.GetJsonAsync($"/api/reservations/{harborReservations[0].GetProperty("id").GetGuid()}", Token)).Status);
    }

    /// <summary>A client with a test token of the sandbox user whose e-mail starts with <paramref name="mailbox"/>.</summary>
    private async Task<HttpClient> SandboxClientAsync(ApiFactory api, VirtualClock clock, Guid tenant, string mailbox, string property)
    {
        var user = await SqlHelpers.ScalarAsync<Guid>(
            database.SuperuserConnectionString,
            "SELECT u.id FROM identity.users u JOIN identity.memberships m ON m.user_id = u.id WHERE m.tenant_id = @t AND u.email LIKE @mailbox",
            Token,
            ("t", tenant),
            ("mailbox", mailbox + "+%"));
        var propertyId = await SqlHelpers.ScalarAsync<Guid>(
            database.SuperuserConnectionString, "SELECT id FROM platform.properties WHERE tenant_id = @t AND name = @name", Token, ("t", tenant), ("name", property));
        // Signed at the API's (virtual) time: after the day shift a token of real time would look expired.
        return api.CreateHttpsClient().WithBearer(TestTokens.IssueAt(
            api,
            clock.UtcNow,
            (HospitalityOS.BuildingBlocks.Infrastructure.Security.AuthClaimTypes.Subject, user.ToString()),
            (HospitalityOS.BuildingBlocks.Infrastructure.Tenancy.TenantClaimTypes.TenantId, tenant.ToString()),
            (HospitalityOS.BuildingBlocks.Infrastructure.Tenancy.TenantClaimTypes.PropertyId, propertyId.ToString())));
    }

    private Task<Guid> TemplateTenantAsync(string key) =>
        SqlHelpers.ScalarAsync<Guid>(database.SuperuserConnectionString, "SELECT template_tenant_id FROM platform.demo_templates WHERE key = @k", Token, ("k", key));

    /// <summary>Rows of a tenant in a few of the largest tables (a template must not change when it is cloned).</summary>
    private Task<long> TenantRowsAsync(Guid tenant) =>
        SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            """
            SELECT (SELECT count(*) FROM insights.timeline_entries WHERE tenant_id = @t) + (SELECT count(*) FROM billing.folio_entries WHERE tenant_id = @t)
                 + (SELECT count(*) FROM reservations.reservations WHERE tenant_id = @t) + (SELECT count(*) FROM housekeeping.cleaning_tasks WHERE tenant_id = @t)
            """,
            Token,
            ("t", tenant));

    private const string Stayovers = "FROM housekeeping.cleaning_tasks t WHERE t.type = 'Stayover' AND t.property_id = @p AND ";

    private Task<long> StayoversAsync(string condition, DateOnly date) =>
        SqlHelpers.ScalarAsync<long>(database.SuperuserConnectionString, $"SELECT count(*) {Stayovers}{condition}", Token, ("p", DevSeed.BoutiqueHotel.Value), ("d", date));

    /// <summary>Room numbers of the matching stayovers, sorted.</summary>
    private async Task<string[]> StayoverRoomsAsync(string condition, DateOnly date)
    {
        var rooms = await SqlHelpers.ScalarAsync<string?>(
            database.SuperuserConnectionString,
            $"SELECT string_agg(r.number, ',' ORDER BY r.number) FROM property.rooms r WHERE r.id IN (SELECT t.room_id {Stayovers}{condition})",
            Token,
            ("p", DevSeed.BoutiqueHotel.Value),
            ("d", date));
        return rooms is null ? [] : rooms.Split(',');
    }

    /// <summary>design-tokens.md §6: 30 occupied / 12 vacant; Dirty 6, Cleaning 4, Clean 20, Inspected 12; 108 and 312
    /// out of order, 213 out of service; 6 departures, 5 assigned arrivals; 204, 207, 208 as described.</summary>
    internal static void AssertDesignBriefPicture(IReadOnlyDictionary<string, BoardRoom> rooms)
    {
        Assert.Equal(42, rooms.Count);
        Assert.Equal(30, rooms.Values.Count(room => room.Occupancy == "Occupied"));
        Assert.Equal(12, rooms.Values.Count(room => room.Occupancy == "Vacant"));
        string[] Rooms(string state) => [.. rooms.Values.Where(room => room.Cleanliness == state).Select(room => room.Number).Order(StringComparer.Ordinal)];
        Assert.Equal(["101", "102", "204", "206", "208", "210"], Rooms("Dirty"));
        Assert.Equal(["103", "112", "207", "301"], Rooms("Cleaning"));
        Assert.Equal(["105", "109", "110", "113", "202", "211", "303", "305", "308", "309", "312", "314"], Rooms("Inspected"));
        Assert.Equal(20, Rooms("Clean").Length);
        Assert.Equal(["108", "312"], rooms.Values.Where(room => room.Operational == "OutOfOrder").Select(room => room.Number).Order(StringComparer.Ordinal));
        Assert.Equal(["213"], rooms.Values.Where(room => room.Operational == "OutOfService").Select(room => room.Number));
        Assert.Equal(6, rooms.Values.Count(room => room.DepartureToday));
        Assert.Equal(["113", "208", "305", "308", "314"], rooms.Values.Where(room => room.ArrivalToday).Select(room => room.Number).Order(StringComparer.Ordinal));

        Assert.Equal(("Occupied", "Dirty"), (rooms["204"].Occupancy, rooms["204"].Cleanliness));
        Assert.Equal("Occupied", rooms["207"].Occupancy);
        Assert.Equal(("Vacant", "Dirty", true), (rooms["208"].Occupancy, rooms["208"].Cleanliness, rooms["208"].ArrivalToday));
        Assert.Equal(("Vacant", "Inspected"), (rooms["308"].Occupancy, rooms["308"].Cleanliness));
    }

    internal sealed record BoardRoom(string Number, string Occupancy, string? Cleanliness, string Operational, bool ArrivalToday, bool DepartureToday, IReadOnlyList<string> Flags);

    internal sealed record Board(DateOnly BusinessDate, long Sequence, IReadOnlyList<BoardRoom> Rooms);

    internal static async Task<Board> BoardAsync(HttpClient client)
    {
        var body = (await client.GetJsonAsync("/api/insights/room-board", Token)).Body;
        return new Board(
            DateOnly.Parse(body.GetProperty("businessDate").GetString()!, CultureInfo.InvariantCulture),
            body.GetProperty("sequence").GetInt64(),
            [
                .. body.GetProperty("rooms").EnumerateArray().Select(room => new BoardRoom(
                    room.GetProperty("number").GetString()!,
                    room.GetProperty("occupancy").GetString()!,
                    room.GetProperty("cleanliness").GetString(),
                    room.GetProperty("operational").GetString()!,
                    room.GetProperty("arrivalToday").GetBoolean(),
                    room.GetProperty("departureToday").GetBoolean(),
                    [.. room.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString()!)])),
            ]);
    }

    internal static Dictionary<string, BoardRoom> Picture(IEnumerable<BoardRoom> rooms) => rooms.ToDictionary(room => room.Number);

    /// <summary>Real time that the test can move forward ("the developer starts the stack a day later").</summary>
    /// <summary>The run's clock (<see cref="TestClock"/>), shiftable: the "real time" under the virtual clock.</summary>
    internal sealed class ShiftableTimeProvider : TimeProvider
    {
        private TimeSpan _shift;

        public void Shift(TimeSpan by) => _shift += by;

        public override DateTimeOffset GetUtcNow() => TestClock.Now + _shift;
    }
}

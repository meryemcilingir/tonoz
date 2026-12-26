using System.Net;
using System.Text;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Platform.Contracts;
using HospitalityOS.Simulation.DaySimulator;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Simulation.Tests;

/// <summary>
/// The Hotel Day Simulator (task 3.11, ADR-0032) on the hosted demo's templates (the committed snapshot) in a database of
/// its own: scenarios through the real endpoints in sandboxes, replayed with the same seed; tenants at different speeds;
/// and the boundary — a simulator action never reaches a tenant that is not a live sandbox's.
/// </summary>
public sealed class HotelDaySimulatorTests(SimulationDatabase database)
{
    private const string TokenHeader = "X-Demo-Token";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replaying_the_same_seed_twice_gives_identical_results_in_every_scenario()
    {
        await using var host = await DemoHostAsync();
        var first = await SandboxAsync(host);
        var second = await SandboxAsync(host);

        foreach (var scenario in ScenarioCatalog.All)
        {
            var one = await PlayToEndAsync(host, first, scenario.Key, seed: 7);
            var two = await PlayToEndAsync(host, second, scenario.Key, seed: 7);

            var report = Report(scenario.Key, one, two);
            Assert.True(one.Select(record => record.ToString()).SequenceEqual(two.Select(record => record.ToString())), report);
            Assert.Equal(scenario.Steps.Count, one.Count);

            // Not vacuous: most steps really changed the hotel (2xx), none failed with an exception.
            Assert.DoesNotContain(one, record => record.Outcome.StartsWith("failed", StringComparison.Ordinal));
            Assert.True(one.Count(record => record.Outcome.StartsWith('2')) * 4 >= one.Count * 3, report);
        }
    }

    /// <summary>
    /// Nightly (workflow "Simulation (nightly)", <c>HOS_SIMULATION_NIGHTLY=1</c>): every scenario in a sandbox of its own,
    /// played by the timed loop at 60× as a visitor sees it, then replayed with the same seed by "finish now" in another
    /// sandbox — the outcomes match step by step. The step logs go to <c>simulation-steps.md</c> for the run's summary.
    /// </summary>
    [Fact]
    public async Task Every_scenario_plays_through_at_60x_and_matches_its_jumped_replay()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("HOS_SIMULATION_NIGHTLY") == "1", "Nightly: set HOS_SIMULATION_NIGHTLY=1.");
        await using var host = await DemoHostAsync();
        var timed = new List<(Scenario Scenario, Sandbox Sandbox)>();
        using var visitor = host.Api.CreateHttpsClient();
        foreach (var scenario in ScenarioCatalog.All)
        {
            var sandbox = await SandboxAsync(host);
            var started = await StartAsync(visitor, sandbox, scenario.Key, 60, seed: 11);
            Assert.True(started.Status == HttpStatusCode.OK, started.ToString());
            timed.Add((scenario, sandbox));
        }

        var report = new StringBuilder().AppendLine("## Hotel Day Simulator — scenarios at 60×").AppendLine();
        var runs = host.Api.Services.GetRequiredService<ScenarioRuns>();
        foreach (var (scenario, sandbox) in timed)
        {
            var run = runs.Current(sandbox.Hotel)!;
            await run.Completion.WaitAsync(TimeSpan.FromMinutes(10), Token);
            var replay = await PlayToEndAsync(host, await SandboxAsync(host), scenario.Key, seed: 11);
            report.AppendLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"### {scenario.Key}")).AppendLine("```");
            foreach (var record in run.Log)
            {
                report.AppendLine(record.ToString());
            }

            report.AppendLine("```");
            Assert.Equal(ScenarioRunStatus.Finished, run.Status);
            Assert.True(run.Log.Select(record => record.ToString()).SequenceEqual(replay.Select(record => record.ToString())), Report(scenario.Key, run.Log, replay));
        }

        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, "simulation-steps.md"), report.ToString(), Token);
    }

    [Fact]
    public async Task Two_demo_tenants_with_different_speeds_never_affect_each_others_clocks()
    {
        await using var host = await DemoHostAsync();
        var fast = await SandboxAsync(host);
        var slow = await SandboxAsync(host);
        using var visitor = host.Api.CreateHttpsClient();

        Assert.Equal(HttpStatusCode.OK, (await StartAsync(visitor, fast, ScenarioCatalog.BrokenAc, 60)).Status);
        Assert.Equal(HttpStatusCode.OK, (await StartAsync(visitor, slow, ScenarioCatalog.BrokenAc, 10)).Status);
        var (fastStart, slowStart, real) = (await HotelTimeAsync(visitor, fast), await HotelTimeAsync(visitor, slow), TestClock.Now);
        await Task.Delay(TimeSpan.FromSeconds(3), Token);
        var elapsed = TestClock.Now - real;
        var fastRan = await HotelTimeAsync(visitor, fast) - fastStart;
        var slowRan = await HotelTimeAsync(visitor, slow) - slowStart;

        // Each at its own speed (generous bounds: requests take time too), never the other's.
        Assert.InRange(fastRan.TotalSeconds, elapsed.TotalSeconds * 40, elapsed.TotalSeconds * 80);
        Assert.InRange(slowRan.TotalSeconds, elapsed.TotalSeconds * 5, elapsed.TotalSeconds * 15);

        // Pausing the fast hotel stops its clock; the slow one keeps going at 10×.
        var paused = await DemoAsync(visitor, HttpMethod.Put, $"/api/demo/sandboxes/{fast.Id}/simulation/speed", new { speed = 0 }, fast);
        Assert.Equal(HttpStatusCode.OK, paused.Status);
        var (fastPaused, slowBefore) = (await HotelTimeAsync(visitor, fast), await HotelTimeAsync(visitor, slow));
        await Task.Delay(TimeSpan.FromSeconds(1), Token);
        Assert.Equal(fastPaused, await HotelTimeAsync(visitor, fast));
        Assert.True(await HotelTimeAsync(visitor, slow) - slowBefore >= TimeSpan.FromSeconds(5));

        // A third hotel nobody simulates runs on platform time; the sibling hotels too.
        var runs = host.Api.Services.GetRequiredService<ScenarioRuns>();
        var clocks = host.Api.Services.GetRequiredService<DemoClocks>();
        Assert.Equal(1, clocks.SpeedOf(fast.Sibling));
        Assert.InRange(clocks.NowOf(fast.Sibling) - TestClock.Now, TimeSpan.FromSeconds(-1), TimeSpan.FromSeconds(1));
        runs.Stop(fast.Hotel);
        runs.Stop(slow.Hotel);

        // Responses in a simulated hotel carry its time for the apps' countdowns; the header follows the hotel of the token.
        Assert.Contains(DaySimulatorServices.HotelTimeHeader, (await StatusResponseAsync(host, fast)).Headers.Select(header => header.Key));
    }

    [Fact]
    public async Task A_simulator_action_can_never_reach_a_non_demo_tenant()
    {
        // A hotel's tenant (the run's shared database and API) and a demo template (the demo host's database).
        var hotel = await database.StayHotelAsync(Token);
        await using var host = await DemoHostAsync();
        var sandbox = await SandboxAsync(host);
        var template = new TenantId(await SqlHelpers.ScalarAsync<Guid>(host.Empty.Superuser, "SELECT template_tenant_id FROM platform.demo_templates WHERE key = 'aurora'", Token));

        await RefusedAsync(database.Api.Services, hotel.Hotel.Tenant.TenantId, database.SuperuserConnectionString);
        await RefusedAsync(host.Api.Services, template, host.Empty.Superuser);

        // The sandbox's own hotel is accepted — the check is real, not a blanket refusal.
        await using (var scope = host.Api.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IDemoSandboxAccess>().IsLiveDemoTenantAsync(sandbox.Hotel, Token));
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IDemoActorSessions>().StartAsync(sandbox.Hotel, Actors.Reception, Token));
        }

        // The endpoints act only on the sandbox the demo token opens: another sandbox's id with this token is "not found".
        var other = await SandboxAsync(host);
        using var visitor = host.Api.CreateHttpsClient();
        var crossed = await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{other.Id}/simulation", new { scenario = ScenarioCatalog.BusyMorning, speed = 60 }, sandbox);
        Assert.Equal(HttpStatusCode.NotFound, crossed.Status);
        Assert.Null(host.Api.Services.GetRequiredService<ScenarioRuns>().Current(other.Hotel));
        hotel.Desk.Dispose();
    }

    /// <summary>Platform says no; Identity issues no actor session for any role; the run is refused and no clock is created.</summary>
    private static async Task RefusedAsync(IServiceProvider services, TenantId tenant, string superuser)
    {
        var before = await SessionsAsync(superuser, tenant);
        await using (var scope = services.CreateAsyncScope())
        {
            Assert.False(await scope.ServiceProvider.GetRequiredService<IDemoSandboxAccess>().IsLiveDemoTenantAsync(tenant, Token));
            foreach (var role in new[] { Actors.Reception, Actors.FrontOfficeManager, Actors.Kitchen, "GM", "OW" })
            {
                Assert.Null(await scope.ServiceProvider.GetRequiredService<IDemoActorSessions>().StartAsync(tenant, role, Token));
            }
        }

        var (run, refusal) = await services.GetRequiredService<ScenarioRuns>().StartAsync(tenant, ScenarioCatalog.BusyMorning, 60, ScenarioCatalog.DefaultSeed, Token);
        Assert.Null(run);
        Assert.Equal(SimulationRefusal.NotADemoTenant, refusal);
        Assert.False(services.GetRequiredService<DemoClocks>().TryGetNow(tenant, TestClock.Now, out _));
        Assert.Equal(before, await SessionsAsync(superuser, tenant));
    }

    [Fact]
    public async Task The_demo_guest_opens_the_guest_app_of_the_first_in_house_stay_and_only_with_the_sandboxs_token()
    {
        await using var host = await DemoHostAsync();
        var sandbox = await SandboxAsync(host);
        var other = await SandboxAsync(host);
        using var visitor = host.Api.CreateHttpsClient();

        var issued = await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/guest-access", new { }, sandbox);
        Assert.True(issued.Status == HttpStatusCode.OK, issued.ToString());
        Assert.StartsWith("<svg", issued.Body.GetProperty("qrSvg").GetString(), StringComparison.Ordinal);
        var url = issued.Body.GetProperty("url").GetString()!;
        var token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);

        // The guest app exchanges it like any check-in QR: the stay in the lowest room number, which the simulator leaves alone.
        using var guest = host.Api.CreateHttpsClient();
        var session = await guest.PostJsonAsync("/api/guest/sessions", new { token }, Token);
        Assert.True(session.Status == HttpStatusCode.OK, session.ToString());
        using var app = host.Api.CreateHttpsClient().WithBearer(session.Body.GetProperty("accessToken").GetString()!);
        var stay = await app.GetJsonAsync("/api/guest/stay", Token);
        Assert.Equal(issued.Body.GetProperty("roomNumber").GetString(), stay.Body.GetProperty("roomNumber").GetString());

        // Another sandbox's id with this token reveals nothing.
        Assert.Equal(HttpStatusCode.NotFound, (await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{other.Id}/guest-access", new { }, sandbox)).Status);
    }

    /// <summary>
    /// ADR-0032 §4: the simulator never checks out, moves or changes the demo guest's stay. On a day when that stay departs
    /// (the first one reception would otherwise check out), "Busy morning" plays to the end; the visitor's guest session
    /// still works, the stay is in house in the same room with the same departure and folio, and a new QR names it again.
    /// </summary>
    [Fact]
    public async Task Busy_morning_on_the_demo_guests_departure_day_leaves_the_demo_guests_stay_and_session_alone()
    {
        await using var host = await DemoHostAsync();
        var sandbox = await SandboxAsync(host);
        using var visitor = host.Api.CreateHttpsClient();
        var issued = await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/guest-access", new { }, sandbox);
        Assert.True(issued.Status == HttpStatusCode.OK, issued.ToString());
        var room = issued.Body.GetProperty("roomNumber").GetString()!;
        var url = issued.Body.GetProperty("url").GetString()!;
        using var guest = host.Api.CreateHttpsClient();
        var session = await guest.PostJsonAsync("/api/guest/sessions", new { token = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]) }, Token);
        Assert.True(session.Status == HttpStatusCode.OK, session.ToString());
        using var app = host.Api.CreateHttpsClient().WithBearer(session.Body.GetProperty("accessToken").GetString()!);

        // The demo guest's stay leaves today: it is now the first departure by room number, the one reception takes first.
        using var reception = await ReceptionAsync(host, sandbox);
        var today = (await reception.GetJsonAsync("/api/business-day", Token)).Body.GetProperty("date").GetString()!;
        var stay = (await reception.GetJsonAsync("/api/stays", Token)).Body.EnumerateArray().Single(candidate => candidate.GetProperty("roomNumber").GetString() == room);
        var stayId = stay.GetProperty("id").GetGuid();
        await SqlHelpers.ScalarAsync<Guid>(
            host.Empty.Superuser,
            "UPDATE frontdesk.stays SET expected_departure = @d::date WHERE id = @id RETURNING id",
            Token,
            ("d", today),
            ("id", stayId));
        var folioBefore = (await reception.GetJsonAsync($"/api/folios?stayId={stayId}", Token)).Body;

        var log = await PlayToEndAsync(host, sandbox, ScenarioCatalog.BusyMorning, ScenarioCatalog.DefaultSeed);

        // Not vacuous: reception did check out other departures of today.
        var report = string.Join(Environment.NewLine, log);
        Assert.Contains(log, record => record.Key.StartsWith("check-out", StringComparison.Ordinal) && record.Outcome.StartsWith("200 room", StringComparison.Ordinal));
        Assert.DoesNotContain(log, record => record.Outcome.EndsWith($"room {room}", StringComparison.Ordinal));

        var guestStay = await app.GetJsonAsync("/api/guest/stay", Token);
        Assert.True(guestStay.Status == HttpStatusCode.OK, $"{guestStay}{Environment.NewLine}{report}");
        Assert.Equal(room, guestStay.Body.GetProperty("roomNumber").GetString());
        var after = (await reception.GetJsonAsync("/api/stays", Token)).Body.EnumerateArray().Single(candidate => candidate.GetProperty("id").GetGuid() == stayId);
        Assert.Equal(room, after.GetProperty("roomNumber").GetString());
        Assert.Equal(today, after.GetProperty("expectedDeparture").GetString());
        var folioAfter = (await reception.GetJsonAsync($"/api/folios?stayId={stayId}", Token)).Body;
        Assert.Equal(folioBefore.GetProperty("entries").GetArrayLength(), folioAfter.GetProperty("entries").GetArrayLength());
        Assert.Equal(folioBefore.GetProperty("balance").ToString(), folioAfter.GetProperty("balance").ToString());

        // The pin holds after the run's check-ins and check-outs: the next QR is for the same stay.
        var again = await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/guest-access", new { }, sandbox);
        Assert.Equal(room, again.Body.GetProperty("roomNumber").GetString());
    }

    /// <summary>
    /// The pin is in the database (owner, 2026-12-26): after an API restart between two runs the same stay is still the
    /// demo guest's, although the "first in house by room" rule would now name another one. Arranged by pinning the second
    /// stay by room (as if the order had changed since) and letting it leave today; "Room service evening" runs before the
    /// restart, "Busy morning" after it.
    /// </summary>
    [Fact]
    public async Task The_demo_guests_pinned_stay_survives_an_api_restart_between_two_runs()
    {
        var first = await DemoHostAsync();
        var sandbox = await SandboxAsync(first);
        Guid pinned;
        string room;
        string today;
        await using (first)
        {
            using var reception = await ReceptionAsync(first, sandbox);
            today = (await reception.GetJsonAsync("/api/business-day", Token)).Body.GetProperty("date").GetString()!;
            var stays = (await reception.GetJsonAsync("/api/stays", Token)).Body.EnumerateArray().OrderBy(ScenarioContext.RoomNumber, StringComparer.Ordinal).ToList();
            Assert.True(stays.Count >= 2, "The template hotel has at least two stays in house.");
            (pinned, room) = (stays[1].GetProperty("id").GetGuid(), ScenarioContext.RoomNumber(stays[1]));
            await using (var scope = first.Api.Services.CreateAsyncScope())
            {
                Assert.Equal(pinned, await scope.ServiceProvider.GetRequiredService<IDemoSandboxAccess>().PinDemoGuestStayAsync(sandbox.Hotel, null, pinned, Token));
            }

            await SqlHelpers.ScalarAsync<Guid>(first.Empty.Superuser, "UPDATE frontdesk.stays SET expected_departure = @d::date WHERE id = @id RETURNING id", Token, ("d", today), ("id", pinned));
            var before = await PlayToEndAsync(first, sandbox, ScenarioCatalog.RoomServiceEvening, ScenarioCatalog.DefaultSeed);
            Assert.DoesNotContain(before, record => record.Outcome.EndsWith($"room {room}", StringComparison.Ordinal));
        }

        // The API restarts on the same database: nothing of the first process's memory is left.
        await using var second = await DemoHostAsync(first.Empty);
        using var visitor = second.Api.CreateHttpsClient();
        var issued = await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/guest-access", new { }, sandbox);
        Assert.True(issued.Status == HttpStatusCode.OK, issued.ToString());
        Assert.Equal(room, issued.Body.GetProperty("roomNumber").GetString());

        var after = await PlayToEndAsync(second, sandbox, ScenarioCatalog.BusyMorning, ScenarioCatalog.DefaultSeed);
        Assert.DoesNotContain(after, record => record.Outcome.EndsWith($"room {room}", StringComparison.Ordinal));
        using var desk = await ReceptionAsync(second, sandbox);
        Assert.Contains((await desk.GetJsonAsync("/api/stays", Token)).Body.EnumerateArray(), stay => stay.GetProperty("id").GetGuid() == pinned);
        Assert.Equal(pinned, await SqlHelpers.ScalarAsync<Guid>(first.Empty.Superuser, "SELECT stay_id FROM platform.demo_guest_stays WHERE demo_tenant_id = @t", Token, ("t", sandbox.Hotel.Value)));
    }

    // ---------- steps ----------

    /// <summary>The sandbox hotel's receptionist (actor session), for arranging and checking through the staff API.</summary>
    private static async Task<HttpClient> ReceptionAsync(DemoHost host, Sandbox sandbox)
    {
        await using var scope = host.Api.Services.CreateAsyncScope();
        var session = await scope.ServiceProvider.GetRequiredService<IDemoActorSessions>().StartAsync(sandbox.Hotel, Actors.Reception, Token);
        return host.Api.CreateHttpsClient().WithBearer(session!.AccessToken);
    }

    private sealed record Sandbox(Guid Id, string Token, TenantId Hotel, TenantId Sibling);

    private sealed record DemoHost(ApiFactory Api, EmptyDatabase Empty) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Api.DisposeAsync();
    }

    /// <summary>A host on a database of its own with both templates from the snapshot, its outbox on, the simulator on the test server.</summary>
    private async Task<DemoHost> DemoHostAsync(EmptyDatabase? restartOn = null)
    {
        var empty = restartOn ?? await database.CreateEmptyDatabaseAsync(Token);
        ApiFactory? self = null;
        var api = new ApiFactory(
            database,
            migrateOnStartup: true,
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<ISimulationTransport>(_ => new TestServerTransport(() => self!))),
            settings: new Dictionary<string, string>
            {
                ["ConnectionStrings:Database"] = empty.App,
                ["ConnectionStrings:Migrations"] = empty.Migrator,
                ["ConnectionStrings:Platform"] = empty.Platform,
                ["Messaging:Outbox:Enabled"] = "true",
            });
        self = api;
        await api.StartAsync();
        if (restartOn is not null)
        {
            return new DemoHost(api, empty); // a restart: the templates and sandboxes are in the database already
        }

        await using (var scope = api.Services.CreateAsyncScope())
        await using (var file = File.OpenRead(DemoTemplateSnapshotTests.SnapshotPath()))
        {
            await scope.ServiceProvider.GetRequiredService<IDemoTemplates>().ImportAsync(file, Token);
        }

        return new DemoHost(api, empty);
    }

    private static async Task<Sandbox> SandboxAsync(DemoHost host)
    {
        using var visitor = host.Api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        Assert.True(created.Status == HttpStatusCode.Created, created.ToString());
        return new Sandbox(
            created.Body.GetProperty("id").GetGuid(),
            created.Body.GetProperty("token").GetString()!,
            new TenantId(created.Body.GetProperty("hotel").GetProperty("tenantId").GetGuid()),
            new TenantId(created.Body.GetProperty("sibling").GetProperty("tenantId").GetGuid()));
    }

    private static Task<ApiResponse> StartAsync(HttpClient visitor, Sandbox sandbox, string scenario, int speed, int? seed = null) =>
        DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/simulation", new { scenario, speed, seed }, sandbox);

    /// <summary>Starts the scenario, then "finish now": every step at once, the hotel's clock jumping to each step's time.</summary>
    private static async Task<IReadOnlyList<StepRecord>> PlayToEndAsync(DemoHost host, Sandbox sandbox, string scenario, int seed)
    {
        using var visitor = host.Api.CreateHttpsClient();
        var started = await StartAsync(visitor, sandbox, scenario, 60, seed);
        Assert.True(started.Status == HttpStatusCode.OK, started.ToString());
        var finish = await DemoAsync(visitor, HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/simulation/finish", new { }, sandbox);
        Assert.True(finish.Status == HttpStatusCode.OK, finish.ToString());
        var run = host.Api.Services.GetRequiredService<ScenarioRuns>().Current(sandbox.Hotel)!;
        await run.Completion.WaitAsync(TimeSpan.FromMinutes(4), Token);
        Assert.Equal(ScenarioRunStatus.Finished, run.Status);
        return run.Log;
    }

    private static async Task<DateTimeOffset> HotelTimeAsync(HttpClient visitor, Sandbox sandbox)
    {
        var status = await DemoAsync(visitor, HttpMethod.Get, $"/api/demo/sandboxes/{sandbox.Id}/simulation", null, sandbox);
        Assert.True(status.Status == HttpStatusCode.OK, status.ToString());
        return status.Body.GetProperty("hotelTime").GetDateTimeOffset();
    }

    /// <summary>A staff request in the simulated hotel (reception's actor session), to read the response headers.</summary>
    private static async Task<HttpResponseMessage> StatusResponseAsync(DemoHost host, Sandbox sandbox)
    {
        await using var scope = host.Api.Services.CreateAsyncScope();
        var session = await scope.ServiceProvider.GetRequiredService<IDemoActorSessions>().StartAsync(sandbox.Hotel, Actors.Reception, Token);
        using var client = host.Api.CreateHttpsClient().WithBearer(session!.AccessToken);
        return await client.GetAsync(new Uri("/api/business-day", UriKind.Relative), Token);
    }

    /// <summary>A demo endpoint call with the sandbox's demo token (header, never in the URL).</summary>
    private static async Task<ApiResponse> DemoAsync(HttpClient visitor, HttpMethod method, string path, object? body, Sandbox sandbox)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(TokenHeader, sandbox.Token);
        if (body is not null)
        {
            request.Content = System.Net.Http.Json.JsonContent.Create(body, body.GetType());
        }

        using var response = await visitor.SendAsync(request, Token);
        var content = await response.Content.ReadAsStringAsync(Token);
        var json = content.Length == 0 ? default : System.Text.Json.JsonDocument.Parse(content).RootElement.Clone();
        return new ApiResponse(response.StatusCode, json, response.Headers);
    }

    private static Task<long> SessionsAsync(string superuser, TenantId tenant) =>
        SqlHelpers.ScalarAsync<long>(superuser, "SELECT count(*) FROM identity.sessions WHERE selected_tenant_id = @t", Token, ("t", tenant.Value));

    private static string Report(string scenario, IReadOnlyList<StepRecord> one, IReadOnlyList<StepRecord> two)
    {
        var text = new StringBuilder().AppendLine(scenario).AppendLine("first run:");
        foreach (var record in one)
        {
            text.AppendLine(record.ToString());
        }

        text.AppendLine("second run:");
        foreach (var record in two)
        {
            text.AppendLine(record.ToString());
        }

        return text.ToString();
    }

    /// <summary>The simulator's calls go to the in-memory test server (there is no socket in tests).</summary>
    private sealed class TestServerTransport(Func<ApiFactory> api) : ISimulationTransport
    {
        public HttpClient CreateClient() => new(api().Server.CreateHandler()) { BaseAddress = TestTokens.BaseAddress };
    }
}

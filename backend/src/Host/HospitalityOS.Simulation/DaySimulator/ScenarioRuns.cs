using System.Collections.Concurrent;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HospitalityOS.Simulation.DaySimulator;

public enum ScenarioRunStatus
{
    Running,
    Paused,
    Finished,
    Stopped,
}

/// <summary>A scenario playing in one demo tenant: its clock, its progress and what each step did.</summary>
public sealed class ScenarioRun(Guid id, TenantId tenant, Scenario scenario, int seed, int speed, DateTimeOffset startedAt) : IDisposable
{
    private readonly List<StepRecord> _log = [];
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _stop = new();

    public Guid Id { get; } = id;

    public TenantId Tenant { get; } = tenant;

    public Scenario Scenario { get; } = scenario;

    public int Seed { get; } = seed;

    /// <summary>The speed chosen (kept while paused).</summary>
    public int Speed { get; internal set; } = speed;

    public DateTimeOffset StartedAt { get; } = startedAt;

    public ScenarioRunStatus Status { get; internal set; } = ScenarioRunStatus.Running;

    /// <summary>Set by "finish now": every remaining step runs at once, the clock jumping to each step's time.</summary>
    public bool Jumping { get; internal set; }

    public int NextStep { get; internal set; }

    /// <summary>Completes when the run has finished or was stopped.</summary>
    public Task Completion => _done.Task;

    internal CancellationToken Stopping => _stop.Token;

    public IReadOnlyList<StepRecord> Log
    {
        get
        {
            lock (_log)
            {
                return [.. _log];
            }
        }
    }

    internal void Record(StepRecord record)
    {
        lock (_log)
        {
            _log.Add(record);
        }
    }

    public void Dispose() => _stop.Dispose();

    internal void Stop() => _stop.Cancel();

    internal void End(ScenarioRunStatus status)
    {
        Status = status;
        _done.TrySetResult();
    }
}

/// <summary>Why a run could not be started or changed (the endpoint's answer).</summary>
public enum SimulationRefusal
{
    None,
    UnknownScenario,
    UnknownSpeed,
    AlreadyRunning,
    NotRunning,
    NotADemoTenant,
}

/// <summary>
/// The Hotel Day Simulator's runs, one at most per demo tenant (task 3.11, ADR-0032). A run is started only for a tenant
/// Platform confirms as the hotel or sibling of a live sandbox (rule T6); its steps then act only through
/// <see cref="ActorClient"/>, whose staff sessions Identity again issues only in such a tenant. The tenant's virtual clock
/// (<see cref="DemoClocks"/>) runs at the chosen speed; each run plays in a loop of its own, so tenants never wait for
/// each other.
/// </summary>
public sealed partial class ScenarioRuns(
    DemoClocks clocks,
    IServiceScopeFactory scopes,
    ISimulationTransport transport,
    PlatformClock platformClock,
    DemoGuestStays guestStays,
    IHostApplicationLifetime lifetime,
    ILogger<ScenarioRuns> logger)
{
    private readonly ConcurrentDictionary<TenantId, ScenarioRun> _runs = new();

    public ScenarioRun? Current(TenantId tenant) => _runs.TryGetValue(tenant, out var run) ? run : null;

    /// <summary>Starts <paramref name="scenarioKey"/> in the demo tenant at <paramref name="speed"/> (1, 10, 60).</summary>
    public async Task<(ScenarioRun? Run, SimulationRefusal Refusal)> StartAsync(TenantId tenant, string scenarioKey, int speed, int seed, CancellationToken cancellationToken)
    {
        if (ScenarioCatalog.Find(scenarioKey) is not { } scenario)
        {
            return (null, SimulationRefusal.UnknownScenario);
        }

        if (!DemoClocks.Speeds.Contains(speed))
        {
            return (null, SimulationRefusal.UnknownSpeed);
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            if (!await scope.ServiceProvider.GetRequiredService<IDemoSandboxAccess>().IsLiveDemoTenantAsync(tenant, cancellationToken).ConfigureAwait(false))
            {
                return (null, SimulationRefusal.NotADemoTenant);
            }
        }

        var run = new ScenarioRun(Guid.CreateVersion7(), tenant, scenario, seed, speed, clocks.NowOf(tenant));
        if (_runs.TryGetValue(tenant, out var existing) && existing.Status is ScenarioRunStatus.Running or ScenarioRunStatus.Paused)
        {
            return (null, SimulationRefusal.AlreadyRunning);
        }

        _runs[tenant] = run;
        clocks.SetSpeed(tenant, speed);
        _ = Task.Run(() => PlayAsync(run), CancellationToken.None);
        return (run, SimulationRefusal.None);
    }

    /// <summary>Changes the speed (0 pauses the clock and the steps).</summary>
    public SimulationRefusal SetSpeed(TenantId tenant, int speed)
    {
        if (speed != 0 && !DemoClocks.Speeds.Contains(speed))
        {
            return SimulationRefusal.UnknownSpeed;
        }

        if (Current(tenant) is not { Status: ScenarioRunStatus.Running or ScenarioRunStatus.Paused } run)
        {
            return SimulationRefusal.NotRunning;
        }

        clocks.SetSpeed(tenant, speed);
        if (speed == 0)
        {
            run.Status = ScenarioRunStatus.Paused;
        }
        else
        {
            run.Speed = speed;
            run.Status = ScenarioRunStatus.Running;
        }

        return SimulationRefusal.None;
    }

    /// <summary>Plays every remaining step now, the clock jumping to each step's time (never backwards).</summary>
    public SimulationRefusal FinishNow(TenantId tenant)
    {
        if (Current(tenant) is not { Status: ScenarioRunStatus.Running or ScenarioRunStatus.Paused } run)
        {
            return SimulationRefusal.NotRunning;
        }

        run.Jumping = true;
        run.Status = ScenarioRunStatus.Running;
        return SimulationRefusal.None;
    }

    /// <summary>Stops the run; the clock keeps its time and runs on at normal speed.</summary>
    public SimulationRefusal Stop(TenantId tenant)
    {
        if (Current(tenant) is not { Status: ScenarioRunStatus.Running or ScenarioRunStatus.Paused } run)
        {
            return SimulationRefusal.NotRunning;
        }

        run.Stop();
        return SimulationRefusal.None;
    }

    /// <summary>The sandbox is gone: its runs stop and its tenants forget their clocks.</summary>
    public void Forget(TenantId tenant)
    {
        if (_runs.TryRemove(tenant, out var run))
        {
            run.Stop();
        }

        clocks.Forget(tenant);
    }

    private async Task PlayAsync(ScenarioRun run)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(run.Stopping, lifetime.ApplicationStopping);
        var cancellationToken = linked.Token;
        using var http = transport.CreateClient();
        var actors = new ActorClient(http, scopes, platformClock, run.Tenant, run.Id);
        using var logScope = logger.BeginScope(new Dictionary<string, object?> { ["TenantId"] = run.Tenant.ToString(), ["Scenario"] = run.Scenario.Key });
        try
        {
            // The demo guest's stay is pinned before the first step; without the hotel's stays the run does not play (fail closed).
            var stays = await actors.SendAsync(Actors.Reception, HttpMethod.Get, "/api/stays", null, null, cancellationToken).ConfigureAwait(false);
            if (!stays.IsSuccess)
            {
                LogNoStays(logger, (int)stays.Status);
                clocks.SetSpeed(run.Tenant, 1);
                run.End(ScenarioRunStatus.Stopped);
                return;
            }

            var inHouse = stays.Body.EnumerateArray().ToList();
            var demoGuestStay = await guestStays.ResolveAsync(run.Tenant, inHouse, cancellationToken).ConfigureAwait(false) is { } kept ? kept.GetProperty("id").GetGuid() : (Guid?)null;
            if (demoGuestStay is null && inHouse.Count > 0)
            {
                // Guests in house but no pinned stay: the run cannot know which stay to leave alone (fail closed).
                LogNoDemoGuestStay(logger);
                clocks.SetSpeed(run.Tenant, 1);
                run.End(ScenarioRunStatus.Stopped);
                return;
            }

            var context = new ScenarioContext(actors, run.Seed, run.StartedAt, demoGuestStay);
            actors.GuestStay = async (actor, token) => await context.GuestStayAsync(actor, token).ConfigureAwait(false) is { } stay ? stay.GetProperty("id").GetGuid() : null;
            while (run.NextStep < run.Scenario.Steps.Count)
            {
                var step = run.Scenario.Steps[run.NextStep];
                var due = run.StartedAt + step.At;
                if (run.Jumping)
                {
                    clocks.AdvanceTo(run.Tenant, due);
                }
                else if (run.Status == ScenarioRunStatus.Paused || clocks.NowOf(run.Tenant) < due)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                string outcome;
                try
                {
                    outcome = await step.Run(context, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    LogStepFailed(logger, exception, step.Key);
                    outcome = $"failed: {exception.GetType().Name}";
                }

                run.Record(new StepRecord(run.NextStep, step.Key, step.Actor, step.At, outcome));
                run.NextStep++;
            }

            clocks.SetSpeed(run.Tenant, 1);
            run.End(ScenarioRunStatus.Finished);
            LogFinished(logger, run.Scenario.Key);
        }
        catch (OperationCanceledException)
        {
            clocks.SetSpeed(run.Tenant, 1);
            run.End(ScenarioRunStatus.Stopped);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Simulator run not started: the hotel's stays answered {Status}")]
    private static partial void LogNoStays(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Simulator run not started: no stay could be pinned for the demo guest")]
    private static partial void LogNoDemoGuestStay(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Simulator step {Step} failed")]
    private static partial void LogStepFailed(ILogger logger, Exception exception, string step);

    [LoggerMessage(Level = LogLevel.Information, Message = "Simulator scenario {Scenario} finished")]
    private static partial void LogFinished(ILogger logger, string scenario);
}

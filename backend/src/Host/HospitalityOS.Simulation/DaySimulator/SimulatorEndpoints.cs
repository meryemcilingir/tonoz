using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Simulation.DaySimulator;

public sealed record SimulationScenarioInfo(string Key, int DurationMinutes, int Steps);

/// <summary>A step done: its key (the staff app translates it), actor, minute and whether it worked — never codes or ids.</summary>
public sealed record SimulationStepView(int Index, string Key, string Actor, int AtMinute, bool Succeeded);

public sealed record SimulationRunView(string Scenario, int Seed, int Speed, string Status, DateTimeOffset StartedAt, int StepsDone, int StepsTotal, IReadOnlyList<SimulationStepView> Steps);

/// <summary>The hotel's clock (virtual while simulated), the speeds and scenarios on offer, and the current run.</summary>
public sealed record SimulationStatusResponse(DateTimeOffset HotelTime, int ClockSpeed, IReadOnlyList<int> Speeds, IReadOnlyList<SimulationScenarioInfo> Scenarios, SimulationRunView? Run);

public sealed record StartSimulationBody(string Scenario, int Speed, int? Seed);

public sealed record SimulationSpeedBody(int Speed);

/// <summary>
/// <c>/api/demo/sandboxes/{sandboxId}/simulation</c> (task 3.11): the visitor's controls of the Hotel Day Simulator in
/// their sandbox's hotel, authorised by the sandbox's demo token like every demo endpoint (ADR-0007, T6) — mapped only
/// where demo sandboxes exist, so the routes do not exist in Production.
/// </summary>
internal static class SimulatorEndpoints
{
    private const string TokenHeader = "X-Demo-Token";
    private const string Exemption = "Public demo: the visitor's sandbox, authorised by its demo token (ADR-0007, T6).";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var simulation = endpoints.MapGroup("/api/demo/sandboxes/{sandboxId:guid}/simulation").WithTags("Demo");

        simulation.MapGet(
                string.Empty,
                async (Guid sandboxId, HttpContext http, IDemoSandboxAccess access, ScenarioRuns runs, DemoClocks clocks, CancellationToken cancellationToken) =>
                    await HotelAsync(sandboxId, http, access, cancellationToken) is { } tenant
                        ? Results.Ok(Describe(tenant, runs, clocks))
                        : NotFound())
            .WithName("GetDemoSimulation")
            .Produces<SimulationStatusResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .AllowAnonymousWithoutPermission(Exemption);

        simulation.MapPost(
                string.Empty,
                async (Guid sandboxId, StartSimulationBody body, HttpContext http, IDemoSandboxAccess access, ScenarioRuns runs, DemoClocks clocks, CancellationToken cancellationToken) =>
                {
                    if (await HotelAsync(sandboxId, http, access, cancellationToken) is not { } tenant)
                    {
                        return NotFound();
                    }

                    var (_, refusal) = await runs.StartAsync(tenant, body.Scenario, body.Speed, body.Seed ?? ScenarioCatalog.DefaultSeed, cancellationToken);
                    return refusal == SimulationRefusal.None ? Results.Ok(Describe(tenant, runs, clocks)) : Refused(refusal);
                })
            .WithName("StartDemoSimulation")
            .Produces<SimulationStatusResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AllowAnonymousWithoutPermission(Exemption);

        simulation.MapPut(
                "/speed",
                async (Guid sandboxId, SimulationSpeedBody body, HttpContext http, IDemoSandboxAccess access, ScenarioRuns runs, DemoClocks clocks, CancellationToken cancellationToken) =>
                    await HotelAsync(sandboxId, http, access, cancellationToken) is not { } tenant ? NotFound()
                    : runs.SetSpeed(tenant, body.Speed) is var refusal && refusal != SimulationRefusal.None ? Refused(refusal)
                    : Results.Ok(Describe(tenant, runs, clocks)))
            .WithName("SetDemoSimulationSpeed")
            .Produces<SimulationStatusResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AllowAnonymousWithoutPermission(Exemption);

        simulation.MapPost(
                "/finish",
                async (Guid sandboxId, HttpContext http, IDemoSandboxAccess access, ScenarioRuns runs, DemoClocks clocks, CancellationToken cancellationToken) =>
                    await HotelAsync(sandboxId, http, access, cancellationToken) is not { } tenant ? NotFound()
                    : runs.FinishNow(tenant) is var refusal && refusal != SimulationRefusal.None ? Refused(refusal)
                    : Results.Ok(Describe(tenant, runs, clocks)))
            .WithName("FinishDemoSimulation")
            .Produces<SimulationStatusResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AllowAnonymousWithoutPermission(Exemption);

        simulation.MapDelete(
                string.Empty,
                async (Guid sandboxId, HttpContext http, IDemoSandboxAccess access, ScenarioRuns runs, DemoClocks clocks, CancellationToken cancellationToken) =>
                    await HotelAsync(sandboxId, http, access, cancellationToken) is not { } tenant ? NotFound()
                    : runs.Stop(tenant) is var refusal && refusal != SimulationRefusal.None ? Refused(refusal)
                    : Results.Ok(Describe(tenant, runs, clocks)))
            .WithName("StopDemoSimulation")
            .Produces<SimulationStatusResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AllowAnonymousWithoutPermission(Exemption);
    }

    /// <summary>
    /// <c>POST /api/demo/sandboxes/{sandboxId}/guest-access</c> (task 3.12): the demo guest's check-in QR — link and SVG — for
    /// the visitor to open the guest app; demo token as every demo endpoint, the sandbox's hotel only.
    /// </summary>
    public static void MapGuestAccess(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost(
                "/api/demo/sandboxes/{sandboxId:guid}/guest-access",
                async (Guid sandboxId, HttpContext http, IDemoSandboxAccess access, DemoGuestAccess guests, CancellationToken cancellationToken) =>
                    await HotelAsync(sandboxId, http, access, cancellationToken) is not { } tenant ? NotFound()
                    : await guests.IssueAsync(tenant, cancellationToken) is { } issued ? Results.Ok(issued)
                    : Problem(StatusCodes.Status409Conflict, "demo.no_guest_in_house", "No guest is staying in this demo hotel right now."))
            .WithTags("Demo")
            .WithName("IssueDemoGuestAccess")
            .Produces<DemoGuestAccessResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .AllowAnonymousWithoutPermission(Exemption);

    /// <summary>The sandbox's hotel (Aurora) when the demo token opens the sandbox; otherwise nothing is revealed.</summary>
    private static async Task<TenantId?> HotelAsync(Guid sandboxId, HttpContext http, IDemoSandboxAccess access, CancellationToken cancellationToken) =>
        (await access.VerifyAsync(sandboxId, http.Request.Headers[TokenHeader], cancellationToken))?.Hotel;

    private static SimulationStatusResponse Describe(TenantId tenant, ScenarioRuns runs, DemoClocks clocks)
    {
        var run = runs.Current(tenant);
        return new SimulationStatusResponse(
            clocks.NowOf(tenant),
            clocks.SpeedOf(tenant),
            DemoClocks.Speeds,
            [.. ScenarioCatalog.All.Select(scenario => new SimulationScenarioInfo(scenario.Key, (int)scenario.Duration.TotalMinutes, scenario.Steps.Count))],
            run is null
                ? null
                : new SimulationRunView(
                    run.Scenario.Key,
                    run.Seed,
                    run.Speed,
                    run.Status.ToString(),
                    run.StartedAt,
                    run.NextStep,
                    run.Scenario.Steps.Count,
                    [.. run.Log.Select(record => new SimulationStepView(record.Index, record.Key, record.Actor, (int)record.At.TotalMinutes, StepSucceeded(record.Outcome)))]));
    }

    /// <summary>2xx outcomes and deliberate skips count as done; refusals and failures do not.</summary>
    private static bool StepSucceeded(string outcome) =>
        outcome.StartsWith('2') || outcome.StartsWith("skipped", StringComparison.Ordinal);

    private static IResult Refused(SimulationRefusal refusal) => refusal switch
    {
        SimulationRefusal.UnknownScenario => Problem(StatusCodes.Status400BadRequest, "simulation.unknown_scenario", "Choose one of the scenarios on offer."),
        SimulationRefusal.UnknownSpeed => Problem(StatusCodes.Status400BadRequest, "simulation.unknown_speed", "Choose 1×, 10× or 60×."),
        SimulationRefusal.AlreadyRunning => Problem(StatusCodes.Status409Conflict, "simulation.already_running", "A scenario is already playing in this hotel."),
        SimulationRefusal.NotRunning => Problem(StatusCodes.Status409Conflict, "simulation.not_running", "No scenario is playing in this hotel."),
        _ => NotFound(),
    };

    private static IResult NotFound() =>
        Problem(StatusCodes.Status404NotFound, "demo.sandbox_not_found", "This demo hotel no longer exists. Start a new one.");

    private static IResult Problem(int status, string code, string detail)
    {
        var problem = new ProblemDetails { Status = status, Detail = detail };
        problem.Extensions[ErrorHttpMapping.CodeExtension] = code;
        return Results.Problem(problem);
    }
}

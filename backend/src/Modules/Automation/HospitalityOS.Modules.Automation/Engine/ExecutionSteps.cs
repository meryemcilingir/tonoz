using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Automation.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Automation.Engine;

/// <summary>The execution step 1 found or created: its id and status (<c>Running</c> = run the actions).</summary>
internal sealed record StartedExecution(Guid Id, ExecutionStatus Status, bool Created);

/// <summary>
/// Step 1 (ADR-0035 §6), its own unit of work: find the rule's execution for this event, or record a new one — skipped
/// (<paramref name="Decided"/>: loop, depth, condition failure) or, under the property's hourly limits (AU3, AU7), Running.
/// The count and the insert are serialised per property by a transaction-scoped advisory lock.
/// </summary>
internal sealed record StartExecution(AutomationRuleSnapshot Rule, TriggerInfo Trigger, ExecutionStatus? Decided, string? Code) : ICommand<Result<StartedExecution>>;

internal sealed class StartExecutionHandler(AutomationDbContext db, ITenantContext tenant, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<StartExecution, Result<StartedExecution>>
{
    public const string RuleLimitCode = "automation.rule_limit_reached";
    public const string PropertyLimitCode = "automation.property_limit_reached";

    public async Task<Result<StartedExecution>> HandleAsync(StartExecution request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenantId = tenant.RequireTenantId();
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var key = $"automation:{tenantId.Value:N}:{propertyId.Value:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);

        var existing = await db.Executions.AsNoTracking()
            .Where(execution => execution.RuleId == request.Rule.Id && execution.TriggerEventId == request.Trigger.EventId)
            .Select(execution => new { execution.Id, execution.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return new StartedExecution(existing.Id, existing.Status, Created: false);
        }

        var now = clock.UtcNow;
        var status = request.Decided ?? ExecutionStatus.Running;
        var code = request.Code;
        if (status == ExecutionStatus.Running)
        {
            var settings = await db.Settings.AsNoTracking().FirstOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken)
                ?? AutomationSettings.Defaults(tenantId, propertyId);
            var since = now.AddHours(-1);
            var recent = db.Executions.AsNoTracking().Where(execution => execution.PropertyId == propertyId && execution.CreatedAt >= since
                && (execution.Status == ExecutionStatus.Running || execution.Status == ExecutionStatus.Succeeded
                    || execution.Status == ExecutionStatus.PartiallyFailed || execution.Status == ExecutionStatus.Failed));
            if (await recent.CountAsync(execution => execution.RuleId == request.Rule.Id, cancellationToken) >= settings.RuleHourlyLimit)
            {
                (status, code) = (ExecutionStatus.SkippedRateLimit, RuleLimitCode);
            }
            else if (await recent.CountAsync(cancellationToken) >= settings.PropertyHourlyLimit)
            {
                (status, code) = (ExecutionStatus.SkippedRateLimit, PropertyLimitCode);
            }
        }

        var execution = AutomationExecution.Start(tenantId, propertyId, request.Rule, request.Trigger, status, code, now);
        db.Executions.Add(execution);
        await db.SaveChangesAsync(cancellationToken);
        if (execution.IsFinished)
        {
            await ExecutionEvents.PublishAsync(publisher, execution, cancellationToken);
        }

        return new StartedExecution(execution.Id, execution.Status, Created: true);
    }
}

/// <summary>Step 3 (ADR-0035 §6), its own unit of work: the actions' results and the final status — once (a resumed run finds it final).</summary>
internal sealed record FinishExecution(Guid ExecutionId, IReadOnlyList<ActionResult> Results) : ICommand<Result<ExecutionStatus>>;

internal sealed class FinishExecutionHandler(AutomationDbContext db, IIntegrationEventPublisher publisher, IClock clock) : ICommandHandler<FinishExecution, Result<ExecutionStatus>>
{
    public static readonly Error NotFound = Error.NotFound("automation.execution_not_found", "The execution was not found.");

    public async Task<Result<ExecutionStatus>> HandleAsync(FinishExecution request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var execution = await db.Executions.SingleOrDefaultAsync(row => row.Id == request.ExecutionId, cancellationToken);
        if (execution is null)
        {
            return NotFound;
        }

        if (execution.Finish(request.Results, clock.UtcNow))
        {
            await db.SaveChangesAsync(cancellationToken);
            await ExecutionEvents.PublishAsync(publisher, execution, cancellationToken);
        }

        return execution.Status;
    }
}

internal static class ExecutionEvents
{
    /// <summary><c>automation.rule-executed</c> for every final execution; <c>automation.loop-prevented</c> too for a loop or depth stop.</summary>
    public static async Task PublishAsync(IIntegrationEventPublisher publisher, AutomationExecution execution, CancellationToken cancellationToken)
    {
        var results = execution.Results;
        await publisher.PublishAsync(
            new RuleExecuted(
                execution.Id, execution.RuleId, execution.RuleVersion, execution.TriggerEventType, execution.Status.ToString(), execution.Depth,
                results.Count(result => result.Outcome == ActionOutcome.Succeeded), results.Count(result => result.Outcome is ActionOutcome.Failed or ActionOutcome.Denied),
                execution.RoomId,
                execution.RuleName),
            cancellationToken);
        if (execution.Status is ExecutionStatus.SkippedLoop or ExecutionStatus.SkippedDepth)
        {
            await publisher.PublishAsync(
                new LoopPrevented(execution.Id, execution.RuleId, execution.Depth, execution.Status == ExecutionStatus.SkippedLoop ? "Cycle" : "Depth", execution.RoomId, execution.RuleName),
                cancellationToken);
        }
    }
}

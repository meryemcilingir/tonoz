using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Automation.Features;

/// <summary>An execution as the history shows it (AU4: with the rule's version; the room by its number).</summary>
internal sealed record ExecutionResponse(
    Guid Id,
    Guid RuleId,
    string RuleName,
    int RuleVersion,
    string TriggerEventType,
    DateTimeOffset TriggerOccurredAt,
    string Status,
    string? Code,
    int Depth,
    string? RoomNumber,
    Guid? RequestId,
    IReadOnlyList<ActionResultView> Actions,
    DateTimeOffset CreatedAt,
    DateTimeOffset? FinishedAt);

internal sealed record ActionResultView(int Index, string Type, string Outcome, string? Code, Guid? EntityId);

internal sealed record ExecutionPage(IReadOnlyList<ExecutionResponse> Items, bool HasMore);

internal static class ExecutionViews
{
    public static async Task<IReadOnlyList<ExecutionResponse>> DescribeAsync(IPropertySetupApi setup, PropertyId propertyId, IReadOnlyList<AutomationExecution> executions, CancellationToken cancellationToken)
    {
        var rooms = (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id.Value, room => room.Number);
        return [.. executions.Select(execution => new ExecutionResponse(
            execution.Id,
            execution.RuleId,
            execution.RuleName,
            execution.RuleVersion,
            execution.TriggerEventType,
            execution.TriggerOccurredAt,
            execution.Status.ToString(),
            execution.Code,
            execution.Depth,
            execution.RoomId is { } room ? rooms.GetValueOrDefault(room) : null,
            execution.RequestId,
            [.. execution.Results.Select(result => new ActionResultView(result.Index, result.Type, result.Outcome.ToString(), result.Code, result.EntityId))],
            execution.CreatedAt,
            execution.FinishedAt))];
    }
}

/// <summary>The property's executions, newest first, 50 a page; optionally of one rule.</summary>
internal sealed record ListExecutions(Guid? RuleId, int Page) : IQuery<Result<ExecutionPage>>
{
    public const int PageSize = 50;
}

internal sealed class ListExecutionsValidator : AbstractValidator<ListExecutions>
{
    public ListExecutionsValidator() => RuleFor(request => request.Page).InclusiveBetween(0, 1000);
}

internal sealed class ListExecutionsHandler(AutomationDbContext db, ITenantContext tenant, IPropertySetupApi setup) : IQueryHandler<ListExecutions, Result<ExecutionPage>>
{
    public async Task<Result<ExecutionPage>> HandleAsync(ListExecutions request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var query = db.Executions.AsNoTracking().Where(execution => execution.PropertyId == propertyId);
        if (request.RuleId is { } ruleId)
        {
            query = query.Where(execution => execution.RuleId == ruleId);
        }

        var rows = await query.OrderByDescending(execution => execution.CreatedAt).ThenByDescending(execution => execution.Id)
            .Skip(request.Page * ListExecutions.PageSize).Take(ListExecutions.PageSize + 1)
            .ToListAsync(cancellationToken);
        var items = await ExecutionViews.DescribeAsync(setup, propertyId, [.. rows.Take(ListExecutions.PageSize)], cancellationToken);
        return new ExecutionPage(items, rows.Count > ListExecutions.PageSize);
    }
}

internal sealed record GetExecution(Guid Id) : IQuery<Result<ExecutionResponse>>;

internal sealed class GetExecutionHandler(AutomationDbContext db, ITenantContext tenant, IPropertySetupApi setup) : IQueryHandler<GetExecution, Result<ExecutionResponse>>
{
    public async Task<Result<ExecutionResponse>> HandleAsync(GetExecution request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var execution = await db.Executions.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.Id && row.PropertyId == propertyId, cancellationToken);
        return execution is null ? AutomationErrors.ExecutionNotFound : (await ExecutionViews.DescribeAsync(setup, propertyId, [execution], cancellationToken))[0];
    }
}

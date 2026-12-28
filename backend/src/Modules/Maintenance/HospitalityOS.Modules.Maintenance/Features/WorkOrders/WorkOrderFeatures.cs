using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Maintenance.Contracts;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Features.Common;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Maintenance.Features.WorkOrders;

internal sealed record WorkOrderResponse(
    Guid Id,
    Guid? RoomId,
    string? RoomNumber,
    string? Location,
    WorkOrderCategory Category,
    WorkOrderPriority Priority,
    WorkOrderStatus Status,
    string Description,
    Guid? AssigneeId,
    Guid? ReportedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    bool RoomInactive,
    WorkOrderTranslationResponse? Translation = null,
    AutomationOrigin? Automation = null);

/// <summary>
/// The guest's words in the hotel's language for a work order opened from a guest request (task 4.10, A8): <c>Translated</c>
/// with the text, <c>NotAllowed</c> (the guest did not allow AI processing — the original is shown) or <c>Unavailable</c>;
/// <see langword="null"/> while it is on its way and for work orders staff reported.
/// </summary>
internal sealed record WorkOrderTranslationResponse(string Status, string? Text, string? Language, bool Simulated);

internal static class WorkOrderViews
{
    public static async Task<IReadOnlyList<WorkOrderResponse>> DescribeAsync(
        MaintenanceDbContext db, IPropertySetupApi setup, PropertyId propertyId, IEnumerable<WorkOrder> orders, CancellationToken cancellationToken)
    {
        var rooms = (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id);
        orders = [.. orders];
        var requests = orders.Where(order => order.SourceRequestId is not null).Select(order => order.SourceRequestId!.Value).Distinct().ToList();
        var translations = requests.Count == 0
            ? []
            : await db.RequestTranslations.AsNoTracking().Where(copy => requests.Contains(copy.RequestId)).ToDictionaryAsync(copy => copy.RequestId, cancellationToken);
        return
        [
            .. orders
                .OrderByDescending(order => order.Priority)
                .ThenBy(order => order.CreatedAt)
                .Select(order => new WorkOrderResponse(
                    order.Id, order.RoomId?.Value, order.RoomId is { } roomId ? rooms.GetValueOrDefault(roomId)?.Number : null, order.Location, order.Category, order.Priority,
                    order.Status, order.Description, order.AssigneeId?.Value, order.ReportedBy?.Value, order.CreatedAt, order.StartedAt, order.CompletedAt,
                    order.RoomId is { } room && rooms.TryGetValue(room, out var info) && !info.IsActive,
                    order.SourceRequestId is { } source && translations.TryGetValue(source, out var copy)
                        ? new WorkOrderTranslationResponse(copy.Status, copy.Text, copy.Language, copy.Simulated)
                        : null,
                    order.Automation)),
        ];
    }

    public static async Task<WorkOrderResponse> DescribeOneAsync(MaintenanceDbContext db, IPropertySetupApi setup, WorkOrder order, CancellationToken cancellationToken) =>
        (await DescribeAsync(db, setup, order.PropertyId, [order], cancellationToken))[0];

    public static Task<WorkOrder?> FindAsync(MaintenanceDbContext db, ITenantContext tenant, Guid id, CancellationToken cancellationToken) =>
        db.WorkOrders.SingleOrDefaultAsync(order => order.Id == id && order.PropertyId == tenant.PropertyId, cancellationToken);

    /// <summary>The assignee, or a supervisor (<c>workorders.assign</c>) acting for them (permission matrix: TEC ◐ own, MTS ●).</summary>
    public static async Task<bool> MayExecuteAsync(WorkOrder order, ICurrentUser user, IPermissionResolver permissions, CancellationToken cancellationToken) =>
        (order.AssigneeId is { } assignee && assignee == user.UserId)
        || (await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.WorkOrders.Assign);

    /// <summary>Tells the maintenance screens (my/all work orders) that the list changed (a hint, realtime.md §1).</summary>
    public static Task HintAsync(IRealtimeNotifier notifier, WorkOrder order, CancellationToken cancellationToken) =>
        notifier.NotifyDepartmentAsync(Department.Maintenance, new RealtimeMessage(MaintenanceMessageTypes.WorkOrdersChanged, new { workOrderId = order.Id }), cancellationToken);

    public static async Task<Result> SaveAsync(MaintenanceDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return MaintenanceErrors.ConcurrentChange;
        }
    }
}

// ---------- CreateWorkOrder ----------

/// <summary>Anyone with <c>workorders.create</c> reports a problem in a room or at a location. Idempotent (E5).</summary>
internal sealed record CreateWorkOrder(Guid? RoomId, string? Location, WorkOrderCategory Category, WorkOrderPriority Priority, string Description)
    : ICommand<Result<WorkOrderResponse>>, IIdempotentCommand;

internal sealed class CreateWorkOrderValidator : AbstractValidator<CreateWorkOrder>
{
    public CreateWorkOrderValidator()
    {
        RuleFor(request => request.Category).IsInEnum();
        RuleFor(request => request.Priority).IsInEnum();
        RuleFor(request => request.Description).NotEmpty().MaximumLength(WorkOrder.TextMaxLength);
        RuleFor(request => request.Location).MaximumLength(WorkOrder.LocationMaxLength);
        RuleFor(request => request.Location).NotEmpty().When(request => request.RoomId is null).WithMessage("A work order needs a room or a location.");
    }
}

internal sealed class CreateWorkOrderHandler(
    AutomationActor automation,
    MaintenanceDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<CreateWorkOrder, Result<WorkOrderResponse>>
{
    public async Task<Result<WorkOrderResponse>> HandleAsync(CreateWorkOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        RoomId? roomId = request.RoomId is { } id ? new RoomId(id) : null;
        if (roomId is { } room && !(await setup.GetRoomsAsync(propertyId, cancellationToken)).Any(candidate => candidate.Id == room))
        {
            return MaintenanceErrors.RoomNotFound;
        }

        var order = WorkOrder.Report(tenant.RequireTenantId(), propertyId, roomId, request.Location, request.Category, request.Priority, request.Description, user.UserId, clock.UtcNow);
        order.MarkCreatedBy(automation.Origin); // task 5.5: "created by automation"
        db.WorkOrders.Add(order);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(new WorkOrderCreated(order.Id, roomId?.Value, order.Category.ToString(), order.Priority.ToString(), null), cancellationToken);
        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        return await WorkOrderViews.DescribeOneAsync(db, setup, order, cancellationToken);
    }
}

// ---------- ListWorkOrders / ListMyWorkOrders ----------

/// <summary>Open work orders of the property (supervisor), or the caller's (<c>mine</c>).</summary>
internal sealed record ListWorkOrders(bool Mine) : IQuery<Result<IReadOnlyList<WorkOrderResponse>>>;

internal sealed class ListWorkOrdersHandler(MaintenanceDbContext db, ITenantContext tenant, IPropertySetupApi setup, ICurrentUser user)
    : IQueryHandler<ListWorkOrders, Result<IReadOnlyList<WorkOrderResponse>>>
{
    public async Task<Result<IReadOnlyList<WorkOrderResponse>>> HandleAsync(ListWorkOrders request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var me = user.UserId;
        var query = db.WorkOrders.AsNoTracking()
            .Where(order => order.PropertyId == propertyId && order.Status != WorkOrderStatus.Completed && order.Status != WorkOrderStatus.Cancelled);
        if (request.Mine)
        {
            query = query.Where(order => order.AssigneeId == me);
        }

        return Result.Success(await WorkOrderViews.DescribeAsync(db, setup, propertyId, await query.ToListAsync(cancellationToken), cancellationToken));
    }
}

// ---------- AssignWorkOrder ----------

internal sealed record AssignWorkOrder(Guid WorkOrderId, Guid AssigneeId) : ICommand<Result<WorkOrderResponse>>;

internal sealed record AssignWorkOrderBody(Guid AssigneeId);

internal sealed class AssignWorkOrderValidator : AbstractValidator<AssignWorkOrder>
{
    public AssignWorkOrderValidator() => RuleFor(request => request.AssigneeId).NotEmpty();
}

internal sealed class AssignWorkOrderHandler(
    MaintenanceDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IIdentityApi identity,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier)
    : ICommandHandler<AssignWorkOrder, Result<WorkOrderResponse>>
{
    public async Task<Result<WorkOrderResponse>> HandleAsync(AssignWorkOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await WorkOrderViews.FindAsync(db, tenant, request.WorkOrderId, cancellationToken);
        if (order is null)
        {
            return MaintenanceErrors.WorkOrderNotFound;
        }

        if (!order.CanBeAssigned)
        {
            return MaintenanceErrors.WorkOrderNotAssignable;
        }

        // Never trust the client's id: the assignee must be able to carry out work orders in this property (a user of
        // another tenant or property, or without workorders.execute, is refused).
        var assignee = new UserId(request.AssigneeId);
        if (!await identity.HasPermissionAsync(assignee, Permissions.WorkOrders.Execute, cancellationToken))
        {
            return MaintenanceErrors.AssigneeNotEligible;
        }

        order.AssignTo(assignee);
        var saved = await WorkOrderViews.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new WorkOrderAssigned(order.Id, order.RoomId?.Value, assignee.Value), cancellationToken);
        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        return await WorkOrderViews.DescribeOneAsync(db, setup, order, cancellationToken);
    }
}

// ---------- StartWorkOrder / CompleteWorkOrder ----------

internal sealed record StartWorkOrder(Guid WorkOrderId) : ICommand<Result<WorkOrderResponse>>;

internal sealed class StartWorkOrderHandler(
    MaintenanceDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IRealtimeNotifier notifier,
    ICurrentUser user,
    IPermissionResolver permissions,
    IClock clock)
    : ICommandHandler<StartWorkOrder, Result<WorkOrderResponse>>
{
    public async Task<Result<WorkOrderResponse>> HandleAsync(StartWorkOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await WorkOrderViews.FindAsync(db, tenant, request.WorkOrderId, cancellationToken);
        if (order is null)
        {
            return MaintenanceErrors.WorkOrderNotFound;
        }

        if (!await WorkOrderViews.MayExecuteAsync(order, user, permissions, cancellationToken))
        {
            return MaintenanceErrors.NotYourWorkOrder;
        }

        if (order.Status != WorkOrderStatus.Assigned)
        {
            return MaintenanceErrors.InvalidWorkOrderTransition;
        }

        order.Start(clock.UtcNow);
        var saved = await WorkOrderViews.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        return await WorkOrderViews.DescribeOneAsync(db, setup, order, cancellationToken);
    }
}

/// <summary>Completes the work order. The room stays out of order/service until a supervisor returns it (owner, 2026-12-13).</summary>
internal sealed record CompleteWorkOrder(Guid WorkOrderId) : ICommand<Result<WorkOrderResponse>>;

internal sealed class CompleteWorkOrderHandler(
    MaintenanceDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    MaintenanceDates dates,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier,
    ICurrentUser user,
    IPermissionResolver permissions,
    IClock clock)
    : ICommandHandler<CompleteWorkOrder, Result<WorkOrderResponse>>
{
    public async Task<Result<WorkOrderResponse>> HandleAsync(CompleteWorkOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await WorkOrderViews.FindAsync(db, tenant, request.WorkOrderId, cancellationToken);
        if (order is null)
        {
            return MaintenanceErrors.WorkOrderNotFound;
        }

        if (!await WorkOrderViews.MayExecuteAsync(order, user, permissions, cancellationToken))
        {
            return MaintenanceErrors.NotYourWorkOrder;
        }

        if (order.Status is not (WorkOrderStatus.Assigned or WorkOrderStatus.InProgress))
        {
            return MaintenanceErrors.InvalidWorkOrderTransition;
        }

        order.Complete(clock.UtcNow);
        var saved = await WorkOrderViews.SaveAsync(db, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        // The linked period stays open (owner, 2026-12-13): the event names it so the supervisor is asked (task 2.7).
        var today = await dates.TodayAsync(order.PropertyId, cancellationToken) ?? DateOnly.MinValue;
        var openPeriod = await db.Periods.AsNoTracking()
            .Where(period => period.WorkOrderId == order.Id && period.ReturnedAt == null && (period.To == null || period.To > today))
            .Select(period => (Guid?)period.Id)
            .FirstOrDefaultAsync(cancellationToken);
        await publisher.PublishAsync(new WorkOrderCompleted(order.Id, order.RoomId?.Value, order.SourceRequestId, openPeriod), cancellationToken);
        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        return await WorkOrderViews.DescribeOneAsync(db, setup, order, cancellationToken);
    }
}

// ---------- GetWorkOrder ----------

/// <summary>One work order (the technician's mobile detail): the assignee, or a supervisor acting for them.</summary>
internal sealed record GetWorkOrder(Guid WorkOrderId) : IQuery<Result<WorkOrderResponse>>;

internal sealed class GetWorkOrderHandler(MaintenanceDbContext db, ITenantContext tenant, IPropertySetupApi setup, ICurrentUser user, IPermissionResolver permissions)
    : IQueryHandler<GetWorkOrder, Result<WorkOrderResponse>>
{
    public async Task<Result<WorkOrderResponse>> HandleAsync(GetWorkOrder request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await WorkOrderViews.FindAsync(db, tenant, request.WorkOrderId, cancellationToken);
        if (order is null)
        {
            return MaintenanceErrors.WorkOrderNotFound;
        }

        return await WorkOrderViews.MayExecuteAsync(order, user, permissions, cancellationToken)
            ? await WorkOrderViews.DescribeOneAsync(db, setup, order, cancellationToken)
            : MaintenanceErrors.NotYourWorkOrder;
    }
}

// ---------- ListAssignees ----------

/// <summary>Who a supervisor can assign work orders to: staff of the property with <c>workorders.execute</c> (Identity).</summary>
internal sealed record ListWorkOrderAssignees : IQuery<Result<IReadOnlyList<WorkOrderAssigneeResponse>>>;

internal sealed record WorkOrderAssigneeResponse(Guid Id, string DisplayName);

internal sealed class ListWorkOrderAssigneesHandler(IIdentityApi identity) : IQueryHandler<ListWorkOrderAssignees, Result<IReadOnlyList<WorkOrderAssigneeResponse>>>
{
    public async Task<Result<IReadOnlyList<WorkOrderAssigneeResponse>>> HandleAsync(ListWorkOrderAssignees request, CancellationToken cancellationToken) =>
        Result.Success<IReadOnlyList<WorkOrderAssigneeResponse>>(
            [.. (await identity.ListWithPermissionAsync(Permissions.WorkOrders.Execute, cancellationToken)).Select(member => new WorkOrderAssigneeResponse(member.Id.Value, member.DisplayName))]);
}

internal static class WorkOrderEndpoints
{
    /// <summary>
    /// <c>/api/work-orders</c>: report (workorders.create), all open (workorders.assign), mine and start/complete
    /// (workorders.execute), assignee (workorders.assign).
    /// </summary>
    public static void Map(IEndpointRouteBuilder orders)
    {
        orders.MapPost(
                string.Empty,
                async (CreateWorkOrder request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(request, cancellationToken)).ToHttpResult(value => TypedResults.Created($"/api/work-orders/{value.Id}", value)))
            .WithName("CreateWorkOrder")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.WorkOrders.Create);

        orders.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListWorkOrders(Mine: false), cancellationToken)).ToHttpResult())
            .WithName("ListWorkOrders")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.WorkOrders.Assign);

        orders.MapGet(
                "/assignees",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListWorkOrderAssignees(), cancellationToken)).ToHttpResult())
            .WithName("ListWorkOrderAssignees")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.WorkOrders.Assign);

        orders.MapGet(
                "/{id:guid}",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new GetWorkOrder(id), cancellationToken)).ToHttpResult())
            .WithName("GetWorkOrder")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.WorkOrders.Execute);

        orders.MapGet(
                "/mine",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListWorkOrders(Mine: true), cancellationToken)).ToHttpResult())
            .WithName("ListMyWorkOrders")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.WorkOrders.Execute);

        orders.MapPut(
                "/{id:guid}/assignee",
                async (Guid id, AssignWorkOrderBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new AssignWorkOrder(id, body.AssigneeId), cancellationToken)).ToHttpResult())
            .WithName("AssignWorkOrder")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.WorkOrders.Assign);

        orders.MapPost(
                "/{id:guid}/start",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new StartWorkOrder(id), cancellationToken)).ToHttpResult())
            .WithName("StartWorkOrder")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.WorkOrders.Execute);

        orders.MapPost(
                "/{id:guid}/completion",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CompleteWorkOrder(id), cancellationToken)).ToHttpResult())
            .WithName("CompleteWorkOrder")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.WorkOrders.Execute);
    }
}

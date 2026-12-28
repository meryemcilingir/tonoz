using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Features.Common;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalityOS.Modules.Housekeeping.Features.Tasks;

/// <summary>
/// A cleaning task as the lists show it. <c>PriorityScore</c> is the effective score (stored type/VIP score plus
/// <see cref="Priority.ArrivalBonus"/> when the room expects a guest today, <see cref="Priority.EarlyCheckInBonus"/> when
/// that guest asked for an early check-in, <see cref="Priority.MakeUpRoomBonus"/> for Make Up Room); <c>ArrivalToday</c>,
/// <c>ExpectedArrivalTime</c> (the guest's ETA, property time) and <c>EarlyCheckInAt</c> explain it, and <c>DueBy</c> is
/// then the wanted time when earlier. <c>Privacy</c>: the room's DND/MUR state, live on the housekeeper's card (task 3.3).
/// </summary>
internal sealed record CleaningTaskResponse(
    Guid Id,
    Guid RoomId,
    string? RoomNumber,
    CleaningTaskType Type,
    CleaningTaskStatus Status,
    Guid? AssigneeId,
    int PriorityScore,
    bool ArrivalToday,
    TimeOnly? ExpectedArrivalTime,
    DateTimeOffset? DueBy,
    Guid? StayId,
    DateOnly BusinessDate,
    string? Notes,
    RoomCleanlinessState? RoomCleanliness,
    bool AwaitingInspection,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    RoomPrivacyState Privacy = RoomPrivacyState.None,
    DateTimeOffset? EarlyCheckInAt = null,
    Guid? SourceRequestId = null,
    AutomationOrigin? Automation = null,
    IReadOnlyList<PriorityReasonResponse>? PriorityReasons = null);

/// <summary>One part of a task's priority (H5, task 5.8): <c>type</c>, <c>vip</c>, <c>arrival</c>, <c>earlyCheckIn</c>, <c>makeUpRoom</c>, <c>demand</c>, <c>age</c>.</summary>
internal sealed record PriorityReasonResponse(string Code, int Points);

internal static class TaskViews
{
    /// <summary>
    /// Tasks as the lists show them (H5, task 5.8): the score of <see cref="PriorityScore"/> first, with its reasons; among
    /// equal scores the earliest ETA (unknown last), then the oldest task, then the id — the same inputs always give the
    /// same order. Room type demand counts today's arrivals in rooms of the type that are not clean or inspected yet.
    /// </summary>
    public static async Task<IReadOnlyList<CleaningTaskResponse>> DescribeAsync(
        HousekeepingDbContext db,
        IPropertySetupApi setup,
        HousekeepingDates dates,
        PropertyId propertyId,
        IReadOnlyList<CleaningTask> tasks,
        CancellationToken cancellationToken)
    {
        var rooms = await setup.GetRoomsAsync(propertyId, cancellationToken);
        var numbers = rooms.ToDictionary(room => room.Id, room => room.Number);
        var typeOf = rooms.ToDictionary(room => room.Id, room => room.RoomTypeId);
        var roomIds = tasks.Select(task => task.RoomId).Distinct().ToList();
        var states = await db.Rooms.AsNoTracking().Where(room => roomIds.Contains(room.RoomId)).ToDictionaryAsync(room => room.RoomId, room => room.State, cancellationToken);
        var taskIds = tasks.Select(task => task.Id).ToList();
        var inspected = (await db.Inspections.AsNoTracking().Where(inspection => taskIds.Contains(inspection.CleaningTaskId)).Select(inspection => inspection.CleaningTaskId).ToListAsync(cancellationToken)).ToHashSet();
        var inspectionRequired = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.InspectionRequired ?? false;
        var arrivals = await dates.ArrivalsTodayAsync(propertyId, roomIds, cancellationToken);
        var privacy = await db.Privacy.AsNoTracking().Where(row => roomIds.Contains(row.RoomId)).ToDictionaryAsync(row => row.RoomId, row => row.State, cancellationToken);
        var earlyCheckIns = await EarlyCheckInsAsync(db, roomIds, cancellationToken);
        var smart = await dates.SmartOrderAsync(cancellationToken);
        var demand = smart ? await DemandAsync(db, dates, propertyId, typeOf, cancellationToken) : [];
        var now = dates.UtcNow;

        return
        [
            .. tasks
                .Select(task =>
                {
                    RoomCleanlinessState? state = states.TryGetValue(task.RoomId, out var value) ? value : null;
                    var awaiting = inspectionRequired && task.Status == CleaningTaskStatus.Completed && state == RoomCleanlinessState.Clean && !inspected.Contains(task.Id);
                    var arrival = arrivals.GetValueOrDefault(task.RoomId);
                    var roomPrivacy = privacy.GetValueOrDefault(task.RoomId);
                    DateTimeOffset? early = earlyCheckIns.TryGetValue(task.RoomId, out var wanted) ? wanted : null;
                    var waiting = smart && task.Status is CleaningTaskStatus.Open or CleaningTaskStatus.Assigned ? now - task.CreatedAt : TimeSpan.Zero;
                    var priority = PriorityScore.Compute(new PriorityInputs(
                        task.Type,
                        task.PriorityScore > Priority.Of(task.Type, vip: false),
                        arrival is not null,
                        early is not null,
                        roomPrivacy == RoomPrivacyState.MakeUpRoom,
                        typeOf.TryGetValue(task.RoomId, out var type) ? demand.GetValueOrDefault(type) : 0,
                        waiting));
                    var score = priority.Score;
                    var dueBy = early is { } at && (task.DueBy is null || at < task.DueBy) ? at : task.DueBy;
                    return new CleaningTaskResponse(
                        task.Id, task.RoomId.Value, numbers.GetValueOrDefault(task.RoomId), task.Type, task.Status, task.AssigneeId?.Value,
                        score, arrival is not null, arrival?.ExpectedArrivalTime, dueBy,
                        task.StayId, task.BusinessDate, task.Notes, state, awaiting, task.CreatedAt, task.StartedAt, task.CompletedAt,
                        roomPrivacy, early, task.SourceRequestId, task.Automation,
                        [.. priority.Reasons.Select(reason => new PriorityReasonResponse(reason.Code, reason.Points))]);
                })
                .OrderByDescending(task => task.PriorityScore)
                .ThenBy(task => task.ExpectedArrivalTime ?? TimeOnly.MaxValue)
                .ThenBy(task => task.CreatedAt)
                .ThenBy(task => task.Id),
        ];
    }

    /// <summary>H5 room type demand: per room type, today's arrival rooms that are not clean or inspected yet (unknown counts as ready).</summary>
    private static async Task<Dictionary<RoomTypeId, int>> DemandAsync(
        HousekeepingDbContext db, HousekeepingDates dates, PropertyId propertyId, Dictionary<RoomId, RoomTypeId> typeOf, CancellationToken cancellationToken)
    {
        var arrivalRooms = (await dates.ArrivalsTodayAsync(propertyId, null, cancellationToken)).Keys.ToList();
        if (arrivalRooms.Count == 0)
        {
            return [];
        }

        var notReady = await db.Rooms.AsNoTracking()
            .Where(room => arrivalRooms.Contains(room.RoomId) && room.State != RoomCleanlinessState.Clean && room.State != RoomCleanlinessState.Inspected)
            .Select(room => room.RoomId)
            .ToListAsync(cancellationToken);
        return notReady.Where(typeOf.ContainsKey).GroupBy(room => typeOf[room]).ToDictionary(group => group.Key, group => group.Count());
    }

    /// <summary>
    /// The earliest wanted early check-in time per room (task 3.3): the room an early check-in's line holds now (its
    /// arrival segment, not yet checked in). Read at list time, so the bonus follows assignments and reassignments.
    /// </summary>
    private static async Task<Dictionary<RoomId, DateTimeOffset>> EarlyCheckInsAsync(HousekeepingDbContext db, IReadOnlyCollection<RoomId> roomIds, CancellationToken cancellationToken)
    {
        var rows = await (
                from early in db.EarlyCheckIns.AsNoTracking()
                join arrival in db.Arrivals.AsNoTracking() on early.LineId equals arrival.LineId
                where !arrival.CheckedIn && roomIds.Contains(arrival.RoomId)
                select new { arrival.RoomId, early.RequestedFor })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(row => row.RoomId).ToDictionary(group => group.Key, group => group.Min(row => row.RequestedFor));
    }

    public static async Task<Result<CleaningTaskResponse>> DescribeOneAsync(
        HousekeepingDbContext db,
        IPropertySetupApi setup,
        HousekeepingDates dates,
        CleaningTask task,
        CancellationToken cancellationToken) =>
        (await DescribeAsync(db, setup, dates, task.PropertyId, [task], cancellationToken))[0];

    /// <summary>Tells the department's screens (my tasks, supervisor board) that the task list changed (a hint, realtime.md §1).</summary>
    public static Task HintAsync(IRealtimeNotifier notifier, CleaningTask task, CancellationToken cancellationToken) =>
        notifier.NotifyDepartmentAsync(Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { taskId = task.Id, roomId = task.RoomId.Value }), cancellationToken);

    /// <summary>
    /// The room gained or lost today's arrival (assigned, unassigned, checked in): the arrival bonus and ETA of its
    /// unfinished tasks changed, so the lists reorder (H5 v0.1). Without this hint a list loaded between the check-out
    /// and the next guest's room assignment kept the old order until something else changed.
    /// </summary>
    public static async Task HintArrivalChangedAsync(HousekeepingDbContext db, IRealtimeNotifier notifier, RoomId roomId, CancellationToken cancellationToken)
    {
        if (await db.Tasks.AnyAsync(
                task => task.RoomId == roomId && (task.Status == CleaningTaskStatus.Open || task.Status == CleaningTaskStatus.Assigned || task.Status == CleaningTaskStatus.InProgress),
                cancellationToken))
        {
            await notifier.NotifyDepartmentAsync(Department.Housekeeping, new RealtimeMessage(HousekeepingMessageTypes.TasksChanged, new { roomId = roomId.Value }), cancellationToken);
        }
    }

    public static Task<CleaningTask?> FindAsync(HousekeepingDbContext db, ITenantContext tenant, Guid id, CancellationToken cancellationToken) =>
        db.Tasks.SingleOrDefaultAsync(task => task.Id == id && task.PropertyId == tenant.PropertyId, cancellationToken);

    /// <summary>Saves, translating a concurrent change of the task or room (<c>xmin</c>, deadlock) into 409.</summary>
    public static async Task<Result> SaveAsync(HousekeepingDbContext db, Error onConflict, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return onConflict;
        }
        catch (Exception exception) when (PostgresErrors.Is(exception, PostgresErrorCodes.DeadlockDetected))
        {
            return onConflict;
        }
    }
}

// ---------- ListTasks (supervisor) / ListMyTasks (housekeeper) ----------

/// <summary>
/// Active tasks of the selected property (open, assigned, in progress) and completed ones still awaiting inspection;
/// <c>mine</c>: only the caller's tasks and the unassigned ones they may claim (H3).
/// </summary>
internal sealed record ListCleaningTasks(bool Mine) : IQuery<Result<IReadOnlyList<CleaningTaskResponse>>>;

internal sealed class ListCleaningTasksHandler(HousekeepingDbContext db, ITenantContext tenant, IPropertySetupApi setup, HousekeepingDates dates, ICurrentUser user)
    : IQueryHandler<ListCleaningTasks, Result<IReadOnlyList<CleaningTaskResponse>>>
{
    public async Task<Result<IReadOnlyList<CleaningTaskResponse>>> HandleAsync(ListCleaningTasks request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var me = user.UserId;
        var query = db.Tasks.AsNoTracking().Where(task => task.PropertyId == propertyId);
        // Deferred tasks (DND, H4) stay visible — "waiting: Do Not Disturb" — until they resume or expire.
        query = request.Mine
            ? query.Where(task => (task.AssigneeId == me && (task.Status == CleaningTaskStatus.Assigned || task.Status == CleaningTaskStatus.InProgress || task.Status == CleaningTaskStatus.Deferred))
                || (task.AssigneeId == null && (task.Status == CleaningTaskStatus.Open || task.Status == CleaningTaskStatus.Deferred)))
            : query.Where(task => task.Status == CleaningTaskStatus.Open || task.Status == CleaningTaskStatus.Assigned || task.Status == CleaningTaskStatus.InProgress
                || task.Status == CleaningTaskStatus.Deferred
                || (task.Status == CleaningTaskStatus.Completed && !db.Inspections.Any(inspection => inspection.CleaningTaskId == task.Id)
                    && db.Rooms.Any(room => room.RoomId == task.RoomId && room.State == RoomCleanlinessState.Clean)));
        var tasks = await query.ToListAsync(cancellationToken);
        return Result.Success(await TaskViews.DescribeAsync(db, setup, dates, propertyId, tasks, cancellationToken));
    }
}

// ---------- ClaimTask ----------

/// <summary>H3: a housekeeper takes an unassigned open task; two concurrent claims — the first wins, the second gets 409.</summary>
internal sealed record ClaimCleaningTask(Guid TaskId) : ICommand<Result<CleaningTaskResponse>>;

internal sealed class ClaimCleaningTaskHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier,
    ICurrentUser user)
    : ICommandHandler<ClaimCleaningTask, Result<CleaningTaskResponse>>
{
    public async Task<Result<CleaningTaskResponse>> HandleAsync(ClaimCleaningTask request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await TaskViews.FindAsync(db, tenant, request.TaskId, cancellationToken);
        if (task is null)
        {
            return HousekeepingErrors.TaskNotFound;
        }

        if (task.Status != CleaningTaskStatus.Open || task.AssigneeId is not null)
        {
            return HousekeepingErrors.AlreadyClaimed;
        }

        var me = user.UserId!.Value;
        task.AssignTo(me);
        var saved = await TaskViews.SaveAsync(db, HousekeepingErrors.AlreadyClaimed, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new CleaningTaskAssigned(task.Id, task.RoomId.Value, me.Value), cancellationToken);
        await TaskViews.HintAsync(notifier, task, cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

// ---------- AssignTask ----------

/// <summary>H3: a supervisor assigns or reassigns a task that has not started.</summary>
internal sealed record AssignCleaningTask(Guid TaskId, Guid AssigneeId) : ICommand<Result<CleaningTaskResponse>>;

internal sealed record AssignCleaningTaskBody(Guid AssigneeId);

internal sealed class AssignCleaningTaskValidator : AbstractValidator<AssignCleaningTask>
{
    public AssignCleaningTaskValidator() => RuleFor(request => request.AssigneeId).NotEmpty();
}

internal sealed class AssignCleaningTaskHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    IIdentityApi identity,
    IIntegrationEventPublisher publisher,
    IRealtimeNotifier notifier)
    : ICommandHandler<AssignCleaningTask, Result<CleaningTaskResponse>>
{
    public async Task<Result<CleaningTaskResponse>> HandleAsync(AssignCleaningTask request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await TaskViews.FindAsync(db, tenant, request.TaskId, cancellationToken);
        if (task is null)
        {
            return HousekeepingErrors.TaskNotFound;
        }

        if (task.Status is not (CleaningTaskStatus.Open or CleaningTaskStatus.Assigned))
        {
            return HousekeepingErrors.TaskNotAssignable;
        }

        // Never trust the client's id: the assignee must be able to clean in this property (H3; a user of another
        // tenant or property, or without hk.tasks.execute, is refused).
        var assignee = new UserId(request.AssigneeId);
        if (!await identity.HasPermissionAsync(assignee, Permissions.Housekeeping.TasksExecute, cancellationToken))
        {
            return HousekeepingErrors.AssigneeNotEligible;
        }

        task.AssignTo(assignee);
        var saved = await TaskViews.SaveAsync(db, HousekeepingErrors.ConcurrentChange, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new CleaningTaskAssigned(task.Id, task.RoomId.Value, request.AssigneeId), cancellationToken);
        await TaskViews.HintAsync(notifier, task, cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

// ---------- StartTask / CompleteTask ----------

/// <summary>H3: the assignee starts the task; H2: the room goes Dirty → Cleaning.</summary>
internal sealed record StartCleaningTask(Guid TaskId) : ICommand<Result<CleaningTaskResponse>>;

internal sealed class StartCleaningTaskHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    Cleaning cleaning,
    IRealtimeNotifier notifier,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<StartCleaningTask, Result<CleaningTaskResponse>>
{
    public async Task<Result<CleaningTaskResponse>> HandleAsync(StartCleaningTask request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await TaskViews.FindAsync(db, tenant, request.TaskId, cancellationToken);
        if (task is null)
        {
            return HousekeepingErrors.TaskNotFound;
        }

        if (task.AssigneeId != user.UserId)
        {
            return HousekeepingErrors.NotYourTask;
        }

        if (task.Status != CleaningTaskStatus.Assigned)
        {
            return HousekeepingErrors.InvalidTaskTransition;
        }

        if (task.IsDelivery)
        {
            // Bringing towels or amenities is not cleaning: the room's cleanliness stays as it is (H2 note).
            task.Start(clock.UtcNow);
        }
        else
        {
            // A cleaning request in a room that is already clean makes it dirty first (H2: any state → Dirty).
            if (!await cleaning.CanSetAsync(task.RoomId, RoomCleanlinessState.Cleaning, cancellationToken))
            {
                if (task.Type != CleaningTaskType.Request)
                {
                    return HousekeepingErrors.InvalidCleanlinessTransition;
                }

                await cleaning.SetAsync(task.PropertyId, task.RoomId, RoomCleanlinessState.Dirty, user.UserId, cancellationToken);
            }

            task.Start(clock.UtcNow);
            await cleaning.SetAsync(task.PropertyId, task.RoomId, RoomCleanlinessState.Cleaning, user.UserId, cancellationToken);
        }
        var saved = await TaskViews.SaveAsync(db, HousekeepingErrors.ConcurrentChange, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await TaskViews.HintAsync(notifier, task, cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

/// <summary>H3: the assignee completes the started task; H2: the room goes Cleaning → Clean.</summary>
internal sealed record CompleteCleaningTask(Guid TaskId) : ICommand<Result<CleaningTaskResponse>>;

internal sealed class CompleteCleaningTaskHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    IRealtimeNotifier notifier,
    Cleaning cleaning,
    IIntegrationEventPublisher publisher,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<CompleteCleaningTask, Result<CleaningTaskResponse>>
{
    public async Task<Result<CleaningTaskResponse>> HandleAsync(CompleteCleaningTask request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await TaskViews.FindAsync(db, tenant, request.TaskId, cancellationToken);
        if (task is null)
        {
            return HousekeepingErrors.TaskNotFound;
        }

        if (task.AssigneeId != user.UserId)
        {
            return HousekeepingErrors.NotYourTask;
        }

        if (task.Status != CleaningTaskStatus.InProgress)
        {
            return HousekeepingErrors.InvalidTaskTransition;
        }

        if (!task.IsDelivery && !await cleaning.CanSetAsync(task.RoomId, RoomCleanlinessState.Clean, cancellationToken))
        {
            return HousekeepingErrors.InvalidCleanlinessTransition;
        }

        var minutes = task.Complete(clock.UtcNow);
        if (!task.IsDelivery)
        {
            await cleaning.SetAsync(task.PropertyId, task.RoomId, RoomCleanlinessState.Clean, user.UserId, cancellationToken);
        }
        var saved = await TaskViews.SaveAsync(db, HousekeepingErrors.ConcurrentChange, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new CleaningTaskCompleted(task.Id, task.RoomId.Value, minutes, task.SourceRequestId), cancellationToken);
        await TaskViews.HintAsync(notifier, task, cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

// ---------- LeaveTaskForLater ----------

/// <summary>
/// "Leave and come back later" (owner, 2026-12-25): the guest set Do Not Disturb while the housekeeper was cleaning. Only
/// the assignee, only a started task, only while the room is on DND. The task is deferred (it resumes, assigned to the
/// same housekeeper, when DND ends; a stayover still deferred when the business date ends expires under H6), the room is
/// <c>Dirty</c> again, and the deferral is audited.
/// </summary>
internal sealed record LeaveCleaningTaskForLater(Guid TaskId) : ICommand<Result<CleaningTaskResponse>>;

internal sealed class LeaveCleaningTaskForLaterHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    IRealtimeNotifier notifier,
    Cleaning cleaning,
    IIntegrationEventPublisher publisher,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<LeaveCleaningTaskForLater, Result<CleaningTaskResponse>>
{
    public async Task<Result<CleaningTaskResponse>> HandleAsync(LeaveCleaningTaskForLater request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await TaskViews.FindAsync(db, tenant, request.TaskId, cancellationToken);
        if (task is null)
        {
            return HousekeepingErrors.TaskNotFound;
        }

        if (task.AssigneeId != user.UserId)
        {
            return HousekeepingErrors.NotYourTask;
        }

        if (task.Status != CleaningTaskStatus.InProgress)
        {
            return HousekeepingErrors.InvalidTaskTransition;
        }

        if (!await db.Privacy.AnyAsync(row => row.RoomId == task.RoomId && row.State == RoomPrivacyState.DoNotDisturb, cancellationToken))
        {
            return HousekeepingErrors.RoomNotDoNotDisturb;
        }

        task.LeaveForLater();
        db.TaskDeferrals.Add(TaskDeferral.Record(tenant.RequireTenantId(), task.PropertyId, task.Id, task.RoomId, CleaningTaskDeferred.DoNotDisturb, user.UserId, clock.UtcNow));
        if (!task.IsDelivery)
        {
            await cleaning.SetAsync(task.PropertyId, task.RoomId, RoomCleanlinessState.Dirty, user.UserId, cancellationToken);
        }

        var saved = await TaskViews.SaveAsync(db, HousekeepingErrors.ConcurrentChange, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        await publisher.PublishAsync(new CleaningTaskDeferred(task.Id, task.RoomId.Value, CleaningTaskDeferred.DoNotDisturb), cancellationToken);
        await TaskViews.HintAsync(notifier, task, cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

// ---------- InspectTask ----------

/// <summary>
/// A supervisor inspects a completed task whose room is still clean (H2): passed → <c>Inspected</c>; failed → the room
/// is <c>Dirty</c> again and a touch-up task goes to the same housekeeper (owner, 2026-12-13). Once per task.
/// </summary>
internal sealed record InspectCleaningTask(Guid TaskId, InspectionResult Result, string? Notes) : ICommand<Result<CleaningTaskResponse>>;

internal sealed record InspectCleaningTaskBody(InspectionResult Result, string? Notes);

internal sealed class InspectCleaningTaskValidator : AbstractValidator<InspectCleaningTask>
{
    public InspectCleaningTaskValidator()
    {
        RuleFor(request => request.Result).IsInEnum();
        RuleFor(request => request.Notes).MaximumLength(Inspection.NotesMaxLength);
    }
}

internal sealed class InspectCleaningTaskHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    IRealtimeNotifier notifier,
    Cleaning cleaning,
    IIntegrationEventPublisher publisher,
    ICurrentUser user,
    IClock clock)
    : ICommandHandler<InspectCleaningTask, Result<CleaningTaskResponse>>
{
    public async Task<Result<CleaningTaskResponse>> HandleAsync(InspectCleaningTask request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await TaskViews.FindAsync(db, tenant, request.TaskId, cancellationToken);
        if (task is null)
        {
            return HousekeepingErrors.TaskNotFound;
        }

        if (await db.Inspections.AnyAsync(inspection => inspection.CleaningTaskId == task.Id, cancellationToken))
        {
            return HousekeepingErrors.AlreadyInspected;
        }

        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.RoomId == task.RoomId, cancellationToken);
        if (task.Status != CleaningTaskStatus.Completed || room?.State != RoomCleanlinessState.Clean)
        {
            return HousekeepingErrors.NotInspectable;
        }

        var inspector = user.UserId!.Value;
        db.Inspections.Add(Inspection.Record(task, inspector, request.Result, request.Notes, clock.UtcNow));
        CleaningTask? touchUp = null;
        if (request.Result == InspectionResult.Passed)
        {
            await cleaning.SetAsync(task.PropertyId, task.RoomId, RoomCleanlinessState.Inspected, inspector, cancellationToken);
        }
        else
        {
            await cleaning.SetAsync(task.PropertyId, task.RoomId, RoomCleanlinessState.Dirty, inspector, cancellationToken);
            touchUp = await cleaning.CreateTaskAsync(task.PropertyId, task.RoomId, CleaningTaskType.TouchUp, vip: false, task.StayId, task.BusinessDate, request.Notes, cancellationToken);
            if (task.AssigneeId is { } assignee)
            {
                touchUp.AssignTo(assignee);
            }
        }

        var saved = await TaskViews.SaveAsync(db, HousekeepingErrors.AlreadyInspected, cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        if (touchUp?.AssigneeId is { } touchUpAssignee)
        {
            await publisher.PublishAsync(new CleaningTaskAssigned(touchUp.Id, touchUp.RoomId.Value, touchUpAssignee.Value), cancellationToken);
        }

        await TaskViews.HintAsync(notifier, task, cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

// ---------- ListAssignees ----------

/// <summary>Who a supervisor can assign tasks to: staff of the property with <c>hk.tasks.execute</c> (Identity, sync query).</summary>
internal sealed record ListCleaningAssignees : IQuery<Result<IReadOnlyList<AssigneeResponse>>>;

internal sealed record AssigneeResponse(Guid Id, string DisplayName);

internal sealed class ListCleaningAssigneesHandler(IIdentityApi identity) : IQueryHandler<ListCleaningAssignees, Result<IReadOnlyList<AssigneeResponse>>>
{
    public async Task<Result<IReadOnlyList<AssigneeResponse>>> HandleAsync(ListCleaningAssignees request, CancellationToken cancellationToken) =>
        Result.Success<IReadOnlyList<AssigneeResponse>>(
            [.. (await identity.ListWithPermissionAsync(Permissions.Housekeeping.TasksExecute, cancellationToken)).Select(member => new AssigneeResponse(member.Id.Value, member.DisplayName))]);
}

internal static class CleaningTaskEndpoints
{
    /// <summary>
    /// <c>/api/housekeeping/tasks</c>: all (hk.tasks.assign), mine (hk.tasks.execute), claim/start/complete
    /// (hk.tasks.execute), assignee (hk.tasks.assign), inspection (hk.tasks.inspect).
    /// </summary>
    public static void Map(IEndpointRouteBuilder tasks)
    {
        tasks.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListCleaningTasks(Mine: false), cancellationToken)).ToHttpResult())
            .WithName("ListCleaningTasks")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Housekeeping.TasksAssign);

        tasks.MapGet(
                "/mine",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListCleaningTasks(Mine: true), cancellationToken)).ToHttpResult())
            .WithName("ListMyCleaningTasks")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Housekeeping.TasksExecute);

        tasks.MapGet(
                "/assignees",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListCleaningAssignees(), cancellationToken)).ToHttpResult())
            .WithName("ListCleaningAssignees")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Housekeeping.TasksAssign);

        tasks.MapPost(
                "/{id:guid}/claim",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new ClaimCleaningTask(id), cancellationToken)).ToHttpResult())
            .WithName("ClaimCleaningTask")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.Housekeeping.TasksExecute);

        tasks.MapPut(
                "/{id:guid}/assignee",
                async (Guid id, AssignCleaningTaskBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new AssignCleaningTask(id, body.AssigneeId), cancellationToken)).ToHttpResult())
            .WithName("AssignCleaningTask")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Housekeeping.TasksAssign);

        tasks.MapPost(
                "/{id:guid}/start",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new StartCleaningTask(id), cancellationToken)).ToHttpResult())
            .WithName("StartCleaningTask")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Housekeeping.TasksExecute);

        tasks.MapPost(
                "/{id:guid}/completion",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CompleteCleaningTask(id), cancellationToken)).ToHttpResult())
            .WithName("CompleteCleaningTask")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Housekeeping.TasksExecute);

        tasks.MapPost(
                "/{id:guid}/deferral",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new LeaveCleaningTaskForLater(id), cancellationToken)).ToHttpResult())
            .WithName("LeaveCleaningTaskForLater")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Housekeeping.TasksExecute);

        tasks.MapPost(
                "/{id:guid}/inspection",
                async (Guid id, InspectCleaningTaskBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new InspectCleaningTask(id, body.Result, body.Notes), cancellationToken)).ToHttpResult())
            .WithName("InspectCleaningTask")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Housekeeping.TasksInspect);
    }
}

using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Housekeeping.Contracts;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Features.Common;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Features.Tasks;

/// <summary>
/// A supervisor (<c>hk.tasks.assign</c>) — or an automation rule acting as one (ADR-0035) — adds a touch-up task with a
/// note for a room (a linen change, a turndown): open, for today's business date, the in-house stay's if there is one.
/// Idempotent (E5).
/// </summary>
internal sealed record CreateCleaningTask(Guid RoomId, string Notes) : ICommand<Result<CleaningTaskResponse>>, IIdempotentCommand;

internal sealed record CreateCleaningTaskBody(Guid RoomId, string Notes);

internal sealed class CreateCleaningTaskValidator : AbstractValidator<CreateCleaningTask>
{
    public CreateCleaningTaskValidator()
    {
        RuleFor(request => request.RoomId).NotEmpty();
        RuleFor(request => request.Notes).NotEmpty().MaximumLength(CleaningTask.NotesMaxLength);
    }
}

internal sealed class CreateCleaningTaskHandler(
    HousekeepingDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    HousekeepingDates dates,
    Cleaning cleaning) : ICommandHandler<CreateCleaningTask, Result<CleaningTaskResponse>>
{
    public static readonly Error RoomNotFound = Error.NotFound("housekeeping.room_not_found", "The room does not exist.");

    public async Task<Result<CleaningTaskResponse>> HandleAsync(CreateCleaningTask request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var roomId = new RoomId(request.RoomId);
        if (!(await setup.GetRoomsAsync(propertyId, cancellationToken)).Any(room => room.Id == roomId && room.IsActive))
        {
            return RoomNotFound;
        }

        var stay = await db.InHouseStays.AsNoTracking().FirstOrDefaultAsync(candidate => candidate.PropertyId == propertyId && candidate.RoomId == roomId, cancellationToken);
        var today = await dates.TodayAsync(propertyId, cancellationToken) ?? DateOnly.FromDateTime(DateTime.UnixEpoch);
        var task = await cleaning.CreateTaskAsync(propertyId, roomId, CleaningTaskType.TouchUp, stay?.Vip ?? false, stay?.StayId, today, request.Notes.Trim(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return await TaskViews.DescribeOneAsync(db, setup, dates, task, cancellationToken);
    }
}

/// <summary><see cref="IHousekeepingAutomation"/>: the supervisor's command through Housekeeping's dispatcher.</summary>
internal sealed class HousekeepingAutomation(IDispatcher dispatcher) : IHousekeepingAutomation
{
    public async Task<Result<Guid>> CreateTaskAsync(Guid roomId, string notes, CancellationToken cancellationToken)
    {
        var created = await dispatcher.SendAsync(new CreateCleaningTask(roomId, notes), cancellationToken);
        return created.IsSuccess ? created.Value.Id : created.Error;
    }
}

internal static class CreateCleaningTaskEndpoint
{
    public static void Map(IEndpointRouteBuilder tasks) =>
        tasks.MapPost(
                string.Empty,
                async (CreateCleaningTaskBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CreateCleaningTask(body.RoomId, body.Notes), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/housekeeping/tasks/{created.Id}", created)))
            .WithName("CreateCleaningTask")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Housekeeping.TasksAssign);
}

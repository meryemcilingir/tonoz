using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.PropertySetup.Domain.Floors;
using HospitalityOS.Modules.PropertySetup.Domain.Rooms;
using HospitalityOS.Modules.PropertySetup.Domain.RoomTypes;
using HospitalityOS.Modules.PropertySetup.Features.Common;
using HospitalityOS.Modules.PropertySetup.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.PropertySetup.Features.Rooms;

internal sealed record RoomResponse(
    Guid Id,
    string Number,
    Guid FloorId,
    int FloorNumber,
    Guid RoomTypeId,
    string RoomTypeCode,
    IReadOnlyList<string> Features,
    bool IsActive)
{
    public static RoomResponse From(Room room, Floor floor, RoomType type) =>
        new(room.Id.Value, room.Number, floor.Id.Value, floor.Number, type.Id.Value, type.Code, room.Features, room.IsActive);
}

/// <summary>Room fields, for create and update.</summary>
internal interface IRoomFields
{
    string Number { get; }

    Guid FloorId { get; }

    Guid RoomTypeId { get; }

    IReadOnlyList<string>? Features { get; }
}

/// <summary>Body of <c>PUT /api/rooms/{id}</c>; <c>isActive</c> reactivates or deactivates the room.</summary>
internal sealed record RoomBody(string Number, Guid FloorId, Guid RoomTypeId, IReadOnlyList<string>? Features, bool IsActive) : IRoomFields;

internal sealed class RoomFieldsValidator : AbstractValidator<IRoomFields>
{
    public RoomFieldsValidator()
    {
        RuleFor(fields => fields.Number).NotEmpty().Matches("^[A-Za-z0-9-]{1,10}$").WithMessage("1–10 letters, digits or '-'.");
        RuleFor(fields => fields.FloorId).NotEmpty();
        RuleFor(fields => fields.RoomTypeId).NotEmpty();
        RuleFor(fields => fields.Features).TextList(Room.MaxFeatures, Room.FeatureMaxLength);
    }
}

/// <summary>Loads the floor and room type a room refers to, within the current property.</summary>
internal static class RoomReferences
{
    public static async Task<Result<(Floor Floor, RoomType Type)>> LoadAsync(
        PropertySetupDbContext db,
        PropertyId propertyId,
        FloorId floorId,
        RoomTypeId roomTypeId,
        CancellationToken cancellationToken)
    {
        var floor = await db.Floors.SingleOrDefaultAsync(candidate => candidate.Id == floorId && candidate.PropertyId == propertyId, cancellationToken);
        if (floor is null)
        {
            return PropertySetupErrors.FloorNotFound;
        }

        var type = await db.RoomTypes.SingleOrDefaultAsync(candidate => candidate.Id == roomTypeId && candidate.PropertyId == propertyId, cancellationToken);
        return type is null ? PropertySetupErrors.RoomTypeNotFound : (floor, type);
    }
}

// ---------- ListRooms ----------

/// <summary>Rooms of the current property ordered by number, optionally filtered; inactive rooms only on request.</summary>
internal sealed record ListRooms(Guid? FloorId, Guid? RoomTypeId, bool IncludeInactive) : IQuery<Result<IReadOnlyList<RoomResponse>>>;

internal sealed class ListRoomsHandler(PropertySetupDbContext db, ITenantContext tenant) : IQueryHandler<ListRooms, Result<IReadOnlyList<RoomResponse>>>
{
    public async Task<Result<IReadOnlyList<RoomResponse>>> HandleAsync(ListRooms request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var query =
            from room in db.Rooms.AsNoTracking()
            join floor in db.Floors.AsNoTracking() on room.FloorId equals floor.Id
            join type in db.RoomTypes.AsNoTracking() on room.RoomTypeId equals type.Id
            where room.PropertyId == propertyId
            select new { Room = room, Floor = floor, Type = type };
        if (!request.IncludeInactive)
        {
            query = query.Where(item => item.Room.IsActive);
        }

        if (request.FloorId is { } floorId)
        {
            query = query.Where(item => item.Room.FloorId == new FloorId(floorId));
        }

        if (request.RoomTypeId is { } roomTypeId)
        {
            query = query.Where(item => item.Room.RoomTypeId == new RoomTypeId(roomTypeId));
        }

        var rooms = await query.ToListAsync(cancellationToken);
        return rooms
            .OrderBy(item => item.Floor.Number)
            .ThenBy(item => item.Room.Number.Length)
            .ThenBy(item => item.Room.Number, StringComparer.Ordinal)
            .Select(item => RoomResponse.From(item.Room, item.Floor, item.Type))
            .ToList();
    }
}

// ---------- CreateRoom ----------

internal sealed record CreateRoom(string Number, Guid FloorId, Guid RoomTypeId, IReadOnlyList<string>? Features)
    : ICommand<Result<RoomResponse>>, IRoomFields;

internal sealed class CreateRoomValidator : AbstractValidator<CreateRoom>
{
    public CreateRoomValidator() => Include(new RoomFieldsValidator());
}

/// <summary>Publishes <c>property.room-changed</c>; Reservations raises the type's physical inventory (task 1.3).</summary>
internal sealed class CreateRoomHandler(PropertySetupDbContext db, ITenantContext tenant, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<CreateRoom, Result<RoomResponse>>
{
    public async Task<Result<RoomResponse>> HandleAsync(CreateRoom request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var references = await RoomReferences.LoadAsync(db, propertyId, new FloorId(request.FloorId), new RoomTypeId(request.RoomTypeId), cancellationToken);
        if (references.IsFailure)
        {
            return references.Error;
        }

        var number = Room.NormalizeNumber(request.Number);
        if (await db.Rooms.AnyAsync(room => room.PropertyId == propertyId && room.Number == number, cancellationToken))
        {
            return PropertySetupErrors.RoomNumberTaken;
        }

        var (floor, type) = references.Value;
        var room = Room.Create(tenant.RequireTenantId(), propertyId, number, floor.Id, type.Id, request.Features, clock);
        db.Rooms.Add(room);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishRoomChangedAsync(room, floor, previousRoomType: null, cancellationToken);
        return RoomResponse.From(room, floor, type);
    }
}

// ---------- UpdateRoom ----------

internal sealed record UpdateRoom(RoomId Id, string Number, Guid FloorId, Guid RoomTypeId, IReadOnlyList<string>? Features, bool IsActive)
    : ICommand<Result<RoomResponse>>, IRoomFields;

internal sealed class UpdateRoomValidator : AbstractValidator<UpdateRoom>
{
    public UpdateRoomValidator() => Include(new RoomFieldsValidator());
}

internal sealed class UpdateRoomHandler(PropertySetupDbContext db, ITenantContext tenant, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<UpdateRoom, Result<RoomResponse>>
{
    public async Task<Result<RoomResponse>> HandleAsync(UpdateRoom request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var room = await db.Rooms.SingleOrDefaultAsync(candidate => candidate.Id == request.Id && candidate.PropertyId == propertyId, cancellationToken);
        if (room is null)
        {
            return PropertySetupErrors.RoomNotFound;
        }

        if (room.IsActive && !request.IsActive)
        {
            return PropertySetupErrors.DeactivateWithDelete;
        }

        var references = await RoomReferences.LoadAsync(db, propertyId, new FloorId(request.FloorId), new RoomTypeId(request.RoomTypeId), cancellationToken);
        if (references.IsFailure)
        {
            return references.Error;
        }

        var number = Room.NormalizeNumber(request.Number);
        if (await db.Rooms.AnyAsync(other => other.PropertyId == propertyId && other.Number == number && other.Id != room.Id, cancellationToken))
        {
            return PropertySetupErrors.RoomNumberTaken;
        }

        var (floor, type) = references.Value;
        var previousType = room.Update(number, floor.Id, type.Id, request.Features, request.IsActive, clock);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishRoomChangedAsync(room, floor, previousType, cancellationToken);
        return RoomResponse.From(room, floor, type);
    }
}

internal static class RoomEndpoints
{
    /// <summary>
    /// <c>/api/rooms</c>: list, create, update (property.setup.manage). <c>DELETE</c> (deactivate) is FrontDesk's guarded
    /// operation on the same path and permission (ADR-0021); <c>PUT</c> only brings an inactive room back.
    /// </summary>
    public static void Map(IEndpointRouteBuilder rooms)
    {
        rooms.MapGet(
                string.Empty,
                async (Guid? floorId, Guid? roomTypeId, bool? includeInactive, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListRooms(floorId, roomTypeId, includeInactive ?? false), cancellationToken)).ToHttpResult())
            .WithName("ListRooms")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.PropertySetup.Manage);

        rooms.MapPost(
                string.Empty,
                async (CreateRoom request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(request, cancellationToken)).ToCreated("/api/rooms", room => room.Id))
            .WithName("CreateRoom")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(Permissions.PropertySetup.Manage);

        rooms.MapPut(
                "/{id:guid}",
                async (Guid id, RoomBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(
                        new UpdateRoom(new RoomId(id), body.Number, body.FloorId, body.RoomTypeId, body.Features, body.IsActive),
                        cancellationToken)).ToHttpResult())
            .WithName("UpdateRoom")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.PropertySetup.Manage);

    }
}

using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

/// <summary>The privacy of a room: <c>None</c>, <c>DoNotDisturb</c> or <c>MakeUpRoom</c>, and since when.</summary>
internal sealed record RoomPrivacyResponse(Guid RoomId, string State, DateTimeOffset? Since);

/// <summary>Changes the privacy dimension (ADR-0005) and tells Housekeeping (H4) and the board through the event.</summary>
internal sealed class PrivacyChanges(
    GuestServicesDbContext db,
    ITenantContext tenant,
    IPropertySetupApi setup,
    IIntegrationEventPublisher publisher,
    RequestHints hints,
    IClock clock)
{
    public async Task<RoomPrivacy> SetAsync(PropertyId propertyId, Guid roomId, PrivacyState state, Guid? stayId, UserId? by, CancellationToken cancellationToken)
    {
        var row = await db.Privacy.SingleOrDefaultAsync(candidate => candidate.RoomId == roomId, cancellationToken);
        if (row is null)
        {
            row = RoomPrivacy.Create(tenant.RequireTenantId(), propertyId, roomId);
            db.Privacy.Add(row);
        }

        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        var now = clock.UtcNow;
        var localDate = settings?.LocalDate(now) ?? DateOnly.FromDateTime(now.UtcDateTime);
        if (row.Set(state, stayId, localDate, by, now))
        {
            await db.SaveChangesAsync(cancellationToken);
            await publisher.PublishAsync(new RoomPrivacyChanged(roomId, state.ToString(), row.StayId ?? stayId), cancellationToken);
            await hints.PrivacyChangedAsync(roomId, stayId, cancellationToken);
        }

        return row;
    }
}

// ---------- Guest: GetMyPrivacy / SetMyPrivacy ----------

internal sealed record GetMyPrivacy : IQuery<Result<RoomPrivacyResponse>>;

internal sealed class GetMyPrivacyHandler(GuestServicesDbContext db, ICurrentGuest guest, IFrontDeskApi frontDesk) : IQueryHandler<GetMyPrivacy, Result<RoomPrivacyResponse>>
{
    public async Task<Result<RoomPrivacyResponse>> HandleAsync(GetMyPrivacy request, CancellationToken cancellationToken)
    {
        if (guest.StayId is not { } stayId || await frontDesk.GetInHouseStayAsync(stayId, cancellationToken) is not { } stay)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        var row = await db.Privacy.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.RoomId == stay.RoomId, cancellationToken);
        return row is null || row.State == PrivacyState.None
            ? new RoomPrivacyResponse(stay.RoomId, nameof(PrivacyState.None), null)
            : new RoomPrivacyResponse(stay.RoomId, row.State.ToString(), row.Since);
    }
}

/// <summary>The guest sets their room's privacy (<c>guest.privacy.set</c>): the room comes from the stay, never from the body.</summary>
internal sealed record SetMyPrivacy(string State) : ICommand<Result<RoomPrivacyResponse>>;

internal sealed class SetMyPrivacyValidator : AbstractValidator<SetMyPrivacy>
{
    public SetMyPrivacyValidator() =>
        RuleFor(request => request.State).Must(value => EnumText.IsName<PrivacyState>(value)).WithMessage("Unknown privacy state.");
}

internal sealed class SetMyPrivacyHandler(ITenantContext tenant, ICurrentGuest guest, IFrontDeskApi frontDesk, PrivacyChanges changes) : ICommandHandler<SetMyPrivacy, Result<RoomPrivacyResponse>>
{
    public async Task<Result<RoomPrivacyResponse>> HandleAsync(SetMyPrivacy request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || guest.StayId is not { } stayId || await frontDesk.GetInHouseStayAsync(stayId, cancellationToken) is not { } stay)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        var row = await changes.SetAsync(propertyId, stay.RoomId, Enum.Parse<PrivacyState>(request.State), stayId, null, cancellationToken);
        return new RoomPrivacyResponse(row.RoomId, row.State.ToString(), row.State == PrivacyState.None ? null : row.Since);
    }
}

// ---------- Staff: ListRoomPrivacy / SetRoomPrivacy ----------

/// <summary>Rooms with DND or MUR now (<c>requests.manage</c>).</summary>
internal sealed record ListRoomPrivacy : IQuery<Result<IReadOnlyList<RoomPrivacyResponse>>>;

internal sealed class ListRoomPrivacyHandler(GuestServicesDbContext db, ITenantContext tenant) : IQueryHandler<ListRoomPrivacy, Result<IReadOnlyList<RoomPrivacyResponse>>>
{
    public async Task<Result<IReadOnlyList<RoomPrivacyResponse>>> HandleAsync(ListRoomPrivacy request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var rows = await db.Privacy.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.State != PrivacyState.None)
            .Select(row => new RoomPrivacyResponse(row.RoomId, row.State.ToString(), row.Since))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<RoomPrivacyResponse>>(rows);
    }
}

/// <summary>Staff set a room's privacy for its guest (<c>requests.manage</c>, e.g. the guest phoned). Only an occupied room.</summary>
internal sealed record SetRoomPrivacy(Guid RoomId, string State) : ICommand<Result<RoomPrivacyResponse>>;

// No validator: the room is checked first, so another tenant's room id answers 404 whatever the body (isolation suite);
// the state is checked in the handler.

internal sealed class SetRoomPrivacyHandler(ITenantContext tenant, ICurrentUser user, IFrontDeskApi frontDesk, IPropertySetupApi setup, PrivacyChanges changes)
    : ICommandHandler<SetRoomPrivacy, Result<RoomPrivacyResponse>>
{
    public async Task<Result<RoomPrivacyResponse>> HandleAsync(SetRoomPrivacy request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        if (!(await setup.GetRoomsAsync(propertyId, cancellationToken)).Any(room => room.Id.Value == request.RoomId))
        {
            return GuestServicesErrors.RoomNotFound;
        }

        if (!EnumText.TryParse<PrivacyState>(request.State, out var state))
        {
            return Error.Validation("guest-services.unknown_privacy_state", "Unknown privacy state.");
        }

        var stay = await frontDesk.FindInHouseStayInRoomAsync(request.RoomId, cancellationToken);
        if (stay is null && state != PrivacyState.None)
        {
            return GuestServicesErrors.NoStayInRoom;
        }

        var row = await changes.SetAsync(propertyId, request.RoomId, state, stay?.StayId, user.UserId, cancellationToken);
        return new RoomPrivacyResponse(row.RoomId, row.State.ToString(), row.State == PrivacyState.None ? null : row.Since);
    }
}

using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.FrontDesk.Domain.GuestAccess;
using HospitalityOS.Modules.FrontDesk.Features.Common;
using HospitalityOS.Modules.FrontDesk.Features.GuestAccess;
using HospitalityOS.Modules.FrontDesk.Features.Stays;
using HospitalityOS.Modules.FrontDesk.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace HospitalityOS.Modules.FrontDesk.Features.CheckOut;

/// <summary>
/// F6: checks the guest out — the folio closes with balance 0 (Billing), the reservation line departs with its room
/// segment ended and an early leaver's remaining nights released (Reservations, F7, ADR-0020), and the stay checks out,
/// atomically (ADR-0016): the room and its nights can be sold and assigned again the moment the response arrives.
/// The stay's guest access tokens are revoked in the same transaction (G1). A balance ≠ 0 answers 422
/// <c>billing.balance_not_zero</c> and nothing changes. Housekeeping follows from <c>frontdesk.stay-checked-out</c>. Idempotent (E5).
/// </summary>
internal sealed record CheckOutGuest(Guid StayId) : ICommand<Result<StayResponse>>, IIdempotentCommand;

internal sealed class CheckOutGuestHandler(
    FrontDeskDbContext db,
    StayOperations operations,
    IBillingApi billing,
    IReservationsApi reservations,
    IPropertySetupApi setup,
    IIntegrationEventPublisher publisher,
    IClock clock)
    : ICommandHandler<CheckOutGuest, Result<StayResponse>>
{
    public async Task<Result<StayResponse>> HandleAsync(CheckOutGuest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var day = await operations.OpenDayAsync(cancellationToken);
        if (day.IsFailure)
        {
            return day.Error;
        }

        var found = await operations.InHouseStayAsync(request.StayId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var stay = found.Value;

        // ADR-0016: the Billing part enlists in this unit of work.
        var closed = await billing.CloseFolioForCheckOutAsync(stay.PropertyId, stay.Id, cancellationToken);
        if (closed.IsFailure)
        {
            return closed.Error;
        }

        var businessDate = day.Value.Date;

        // ADR-0016/ADR-0020: the Reservations part enlists too — line departed, segment ended, nights released (F7).
        var departed = await reservations.CheckOutAsync(stay.ReservationId, stay.LineId, businessDate, cancellationToken);
        if (departed.IsFailure)
        {
            return departed.Error;
        }

        var early = stay.CheckOut(businessDate, clock.UtcNow);
        await operations.VacateAsync(stay.CurrentRoomId, cancellationToken);

        // G1 (ADR-0022): every guest access token of the stay ends in this transaction — no window after check-out.
        await GuestAccessTokens.RevokeAllAsync(db, stay.Id, GuestAccessRevocation.CheckedOut, clock.UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(
            new StayCheckedOut(stay.Id, stay.ReservationId.Value, stay.LineId, stay.CurrentRoomId.Value, businessDate, stay.ExpectedDeparture, early),
            cancellationToken);
        var number = (await setup.GetRoomsAsync(stay.PropertyId, cancellationToken)).SingleOrDefault(room => room.Id == stay.CurrentRoomId)?.Number;
        return StayResponse.From(stay, number);
    }
}

internal static class CheckOutGuestEndpoint
{
    /// <summary><c>POST /api/stays/{id}/check-out</c> with <c>Idempotency-Key</c> (stays.check-out): 200; 422 when the balance is not 0.</summary>
    public static void Map(IEndpointRouteBuilder stays) =>
        stays.MapPost(
                "/{id:guid}/check-out",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CheckOutGuest(id), cancellationToken)).ToHttpResult())
            .WithName("CheckOutGuest")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.Stays.CheckOut);
}

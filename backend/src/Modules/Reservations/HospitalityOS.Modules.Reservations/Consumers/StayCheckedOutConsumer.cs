using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts;
using HospitalityOS.Modules.Reservations.Features.CheckOut;
using HospitalityOS.Modules.Reservations.Features.Common;

namespace HospitalityOS.Modules.Reservations.Consumers;

/// <summary>
/// A line's stay checked out. Since ADR-0020 the check-out itself departs the line, ends its segment and releases an
/// early leaver's nights (F7) in its own transaction, so this consumer finds the line departed and does nothing. It
/// stays as the fallback for events written before that change (and for any check-out that did not run the Reservations
/// part): the same <see cref="LineCheckOut"/>, idempotent (inbox; a departed line is skipped).
/// </summary>
internal sealed class StayCheckedOutConsumer(LineCheckOut checkOut) : IIntegrationEventHandler<StayCheckedOut>
{
    public async Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var result = await checkOut.CheckOutAsync(
            propertyId, new ReservationId(integrationEvent.ReservationId), integrationEvent.ReservationLineId, integrationEvent.BusinessDate, cancellationToken);
        if (result.IsFailure && result.Error != ReservationsErrors.ReservationNotFound && result.Error != ReservationsErrors.LineNotFound)
        {
            throw new InvalidOperationException($"Checking the reservation line out failed: {result.Error}.");
        }
    }
}

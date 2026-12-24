using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Guests.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Reservations.Consumers;

/// <summary>
/// GDPR erasure of a guest (task 3.7): the booker snapshot of every reservation of the guest loses name, contact data and
/// notes. By the guest id the booking linked (ADR-0025) and by the reservation ids Guests knew. Idempotent.
/// </summary>
internal sealed class GuestDataErasedConsumer(ReservationsDbContext db, IClock clock) : IIntegrationEventHandler<GuestDataErased>
{
    public async Task HandleAsync(GuestDataErased integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var ids = integrationEvent.ReservationIds.Select(id => new ReservationId(id)).ToList();
        var reservations = await db.Reservations
            .Where(reservation => reservation.BookerGuestId == integrationEvent.GuestId || ids.Contains(reservation.Id))
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow;
        foreach (var reservation in reservations)
        {
            reservation.EraseBooker(now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

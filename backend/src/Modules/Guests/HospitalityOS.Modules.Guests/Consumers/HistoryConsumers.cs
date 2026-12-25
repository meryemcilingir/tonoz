using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Guests.Domain;
using HospitalityOS.Modules.Guests.Infrastructure;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Guests.Consumers;

// Task 3.7: a guest's stay history from the events of their reservations. The reservation was linked to the guest in
// the booking transaction (ADR-0025); a reservation without a link (booked before 3.7) adds nothing. Inbox: once each.

internal sealed class GuestHistory(GuestsDbContext db, ITenantContext tenant, IClock clock)
{
    public async Task RecordAsync(Guid reservationId, Guid? stayId, StayHistoryKind kind, DateOnly? date, DateOnly? departure, CancellationToken cancellationToken)
    {
        var link = await db.Reservations.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.ReservationId == reservationId, cancellationToken);
        if (link is null)
        {
            return;
        }

        db.History.Add(StayHistoryEntry.Record(tenant.RequireTenantId(), link.PropertyId, link.GuestId, reservationId, stayId, kind, date, departure, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
    }
}

internal sealed class ReservationCreatedHistoryConsumer(GuestHistory history) : IIntegrationEventHandler<ReservationCreated>
{
    public Task HandleAsync(ReservationCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return history.RecordAsync(integrationEvent.ReservationId, null, StayHistoryKind.Booked, integrationEvent.Arrival, integrationEvent.Departure, cancellationToken);
    }
}

internal sealed class ReservationCancelledHistoryConsumer(GuestHistory history) : IIntegrationEventHandler<ReservationCancelled>
{
    public Task HandleAsync(ReservationCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return history.RecordAsync(integrationEvent.ReservationId, null, StayHistoryKind.Cancelled, null, null, cancellationToken);
    }
}

internal sealed class StayCheckedInHistoryConsumer(GuestHistory history) : IIntegrationEventHandler<StayCheckedIn>
{
    public Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return history.RecordAsync(integrationEvent.ReservationId, integrationEvent.StayId, StayHistoryKind.CheckedIn, integrationEvent.BusinessDate, integrationEvent.ExpectedDeparture, cancellationToken);
    }
}

internal sealed class StayCheckedOutHistoryConsumer(GuestHistory history) : IIntegrationEventHandler<StayCheckedOut>
{
    public Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return history.RecordAsync(integrationEvent.ReservationId, integrationEvent.StayId, StayHistoryKind.CheckedOut, integrationEvent.BusinessDate, null, cancellationToken);
    }
}

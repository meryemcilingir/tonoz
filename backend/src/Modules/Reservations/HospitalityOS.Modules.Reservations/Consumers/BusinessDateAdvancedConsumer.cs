using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Domain.BusinessDates;
using HospitalityOS.Modules.Reservations.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Reservations.Consumers;

/// <summary>
/// Keeps the local copy of the business date (F8: only forward) from the first business day FrontDesk opened and every
/// night audit after it. Idempotent.
/// </summary>
internal sealed class BusinessDateAdvancedConsumer(ReservationsDbContext db)
    : IIntegrationEventHandler<BusinessDateAdvanced>, IIntegrationEventHandler<BusinessDayStarted>
{
    public Task HandleAsync(BusinessDateAdvanced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return KeepAsync(integrationEvent.NewBusinessDate, context, cancellationToken);
    }

    public Task HandleAsync(BusinessDayStarted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return KeepAsync(integrationEvent.BusinessDate, context, cancellationToken);
    }

    private async Task KeepAsync(DateOnly date, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var copy = await db.BusinessDates.SingleOrDefaultAsync(candidate => candidate.PropertyId == propertyId, cancellationToken);
        if (copy is null)
        {
            db.BusinessDates.Add(BusinessDateCopy.Create(context.TenantId, propertyId, date));
        }
        else
        {
            copy.MoveTo(date);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

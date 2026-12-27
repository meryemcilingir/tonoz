using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Features.WorkOrders;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Maintenance.Consumers;

/// <summary>
/// Task 4.10: a guest request's translation for its work order — stored once per request, whichever arrives first, the
/// work order or the translation; the work order's screens reload when the work order already exists.
/// </summary>
internal sealed class RequestTranslatedConsumer(MaintenanceDbContext db, IRealtimeNotifier notifier, IClock clock) : IIntegrationEventHandler<RequestTranslated>
{
    public async Task HandleAsync(RequestTranslated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId || await db.RequestTranslations.AnyAsync(row => row.RequestId == integrationEvent.RequestId, cancellationToken))
        {
            return;
        }

        db.RequestTranslations.Add(RequestTranslationCopy.From(
            context.TenantId, propertyId, integrationEvent.RequestId, integrationEvent.Status, integrationEvent.Text, integrationEvent.Language, integrationEvent.Simulated, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        foreach (var order in await db.WorkOrders.AsNoTracking().Where(row => row.SourceRequestId == integrationEvent.RequestId).ToListAsync(cancellationToken))
        {
            await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        }
    }
}

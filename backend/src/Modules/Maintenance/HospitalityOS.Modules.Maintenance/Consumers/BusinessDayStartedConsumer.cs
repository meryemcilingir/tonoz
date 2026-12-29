using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Maintenance.Consumers;

/// <summary>
/// The first business day FrontDesk opened → Maintenance's local copy (only forward), so the business date holds after
/// midnight before the first night audit. Prolonged out-of-service warnings still come with <c>business-date-advanced</c>.
/// </summary>
internal sealed class BusinessDayStartedConsumer(MaintenanceDbContext db) : IIntegrationEventHandler<BusinessDayStarted>
{
    public async Task HandleAsync(BusinessDayStarted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var copy = await db.BusinessDates.SingleOrDefaultAsync(candidate => candidate.PropertyId == propertyId, cancellationToken);
        if (copy is null)
        {
            db.BusinessDates.Add(MaintenanceBusinessDate.Create(context.TenantId, propertyId, integrationEvent.BusinessDate));
        }
        else
        {
            copy.MoveTo(integrationEvent.BusinessDate);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

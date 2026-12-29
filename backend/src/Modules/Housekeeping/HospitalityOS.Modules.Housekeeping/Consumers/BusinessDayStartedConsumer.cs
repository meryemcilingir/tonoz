using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.Housekeeping.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Housekeeping.Consumers;

/// <summary>
/// The first business day FrontDesk opened → Housekeeping's local copy (only forward), so "arriving today" follows the
/// business date after midnight before the first night audit. No stayovers: those come with <c>business-date-advanced</c>.
/// </summary>
internal sealed class BusinessDayStartedConsumer(HousekeepingDbContext db) : IIntegrationEventHandler<BusinessDayStarted>
{
    public async Task HandleAsync(BusinessDayStarted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        if (context.PropertyId is not { } propertyId)
        {
            return;
        }

        var copy = await db.BusinessDates.SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken);
        if (copy is null)
        {
            db.BusinessDates.Add(HousekeepingBusinessDate.Create(context.TenantId, propertyId, integrationEvent.BusinessDate));
        }
        else
        {
            copy.MoveTo(integrationEvent.BusinessDate);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

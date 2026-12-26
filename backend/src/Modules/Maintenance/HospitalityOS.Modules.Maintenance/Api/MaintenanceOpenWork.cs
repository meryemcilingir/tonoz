using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Maintenance.Contracts;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Maintenance.Api;

/// <summary><see cref="IMaintenanceOpenWork"/>: open = not completed and not cancelled.</summary>
internal sealed class MaintenanceOpenWork(MaintenanceDbContext db) : IMaintenanceOpenWork
{
    public async Task<IReadOnlyList<OpenWorkOrder>> ListOpenWorkOrdersAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var rows = await db.WorkOrders.AsNoTracking()
            .Where(order => order.PropertyId == propertyId && order.Status != WorkOrderStatus.Completed && order.Status != WorkOrderStatus.Cancelled)
            .OrderBy(order => order.CreatedAt)
            .Select(order => new { order.Id, order.RoomId, order.Priority, order.CreatedAt })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new OpenWorkOrder(row.Id, row.RoomId?.Value, row.Priority.ToString(), row.CreatedAt))];
    }
}

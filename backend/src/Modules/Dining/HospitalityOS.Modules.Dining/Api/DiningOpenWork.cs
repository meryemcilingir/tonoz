using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Dining.Contracts;
using HospitalityOS.Modules.Dining.Domain;
using HospitalityOS.Modules.Dining.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Dining.Api;

/// <summary><see cref="IDiningOpenWork"/>: open = not delivered, rejected or cancelled (the closing events of ADR-0031).</summary>
internal sealed class DiningOpenWork(DiningDbContext db) : IDiningOpenWork
{
    public async Task<IReadOnlyList<OpenRoomServiceOrder>> ListOpenOrdersAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var rows = await db.Orders.AsNoTracking()
            .Where(order => order.PropertyId == propertyId
                && order.Status != OrderStatus.Delivered && order.Status != OrderStatus.Rejected && order.Status != OrderStatus.Cancelled)
            .OrderBy(order => order.PlacedAt)
            .Select(order => new { order.Id, order.RoomId, order.RoomNumber, order.Total.Amount, order.Total.Currency, order.PlacedAt })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new OpenRoomServiceOrder(row.Id, row.RoomId, row.RoomNumber, row.Amount, row.Currency, row.PlacedAt))];
    }
}

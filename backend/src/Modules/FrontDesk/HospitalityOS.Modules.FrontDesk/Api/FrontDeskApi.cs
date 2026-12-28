using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.FrontDesk.Domain.Stays;
using HospitalityOS.Modules.FrontDesk.Features.Common;
using HospitalityOS.Modules.FrontDesk.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.FrontDesk.Api;

/// <summary><see cref="IFrontDeskApi"/>: read-only queries in the caller's unit of work (task 3.3).</summary>
internal sealed class FrontDeskApi(FrontDeskDbContext db, ITenantContext tenant, BusinessDates businessDates) : IFrontDeskApi
{
    public Task<InHouseStayInfo?> GetInHouseStayAsync(Guid stayId, CancellationToken cancellationToken) =>
        FindAsync(stay => stay.Id == stayId, cancellationToken);

    public Task<InHouseStayInfo?> FindInHouseStayInRoomAsync(Guid roomId, CancellationToken cancellationToken)
    {
        var room = new RoomId(roomId);
        return FindAsync(stay => stay.CurrentRoomId == room, cancellationToken);
    }

    public async Task<IReadOnlyList<InHouseStayInfo>> ListInHouseStaysAsync(CancellationToken cancellationToken) =>
        tenant.PropertyId is not { } propertyId
            ? []
            : await db.Stays.AsNoTracking()
                .Where(stay => stay.PropertyId == propertyId && stay.Status == StayStatus.InHouse)
                .Select(stay => new InHouseStayInfo(stay.Id, stay.CurrentRoomId.Value, stay.ReservationId.Value, stay.LineId, stay.Arrival, stay.ExpectedDeparture, stay.Vip))
                .ToListAsync(cancellationToken);

    public async Task<DateOnly?> GetBusinessDateAsync(CancellationToken cancellationToken) =>
        tenant.PropertyId is { } propertyId && await businessDates.PeekAsync(propertyId, cancellationToken) is { } day ? day.Date : null;

    private async Task<InHouseStayInfo?> FindAsync(System.Linq.Expressions.Expression<Func<Stay, bool>> match, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return null;
        }

        return await db.Stays.AsNoTracking()
            .Where(stay => stay.PropertyId == propertyId && stay.Status == StayStatus.InHouse)
            .Where(match)
            .Select(stay => new InHouseStayInfo(stay.Id, stay.CurrentRoomId.Value, stay.ReservationId.Value, stay.LineId, stay.Arrival, stay.ExpectedDeparture, stay.Vip))
            .FirstOrDefaultAsync(cancellationToken);
    }
}

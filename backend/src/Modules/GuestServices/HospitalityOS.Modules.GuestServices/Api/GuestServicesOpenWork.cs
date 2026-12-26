using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Api;

/// <summary><see cref="IGuestServicesOpenWork"/>: open = not completed and not cancelled (the closing events of ADR-0031).</summary>
internal sealed class GuestServicesOpenWork(GuestServicesDbContext db) : IGuestServicesOpenWork
{
    public async Task<IReadOnlyList<OpenServiceRequest>> ListOpenRequestsAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var rows = await db.Requests.AsNoTracking()
            .Where(request => request.PropertyId == propertyId && request.Status != RequestStatus.Completed && request.Status != RequestStatus.Cancelled)
            .OrderBy(request => request.CreatedAt)
            .Select(request => new { request.Id, request.RoomId, request.Category, request.CreatedAt })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new OpenServiceRequest(row.Id, row.RoomId, row.Category.ToString(), row.CreatedAt))];
    }
}

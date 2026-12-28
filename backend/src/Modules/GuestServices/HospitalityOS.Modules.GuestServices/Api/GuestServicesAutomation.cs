using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Features;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Api;

/// <summary>
/// <see cref="IGuestServicesAutomation"/>: the staff commands through GuestServices' dispatcher (validation, unit of work,
/// idempotency; called outside a unit of work); the count is a plain read in the caller's unit of work (an engine's
/// consumer or a dry-run — the dispatcher does not nest).
/// </summary>
internal sealed class GuestServicesAutomation(IDispatcher dispatcher, GuestServicesDbContext db) : IGuestServicesAutomation
{
    public async Task<Result<Guid>> CreateRequestAsync(Guid roomId, string category, string? description, CancellationToken cancellationToken)
    {
        var created = await dispatcher.SendAsync(new CreateServiceRequest(category, description, roomId, null, null, null), cancellationToken);
        return created.IsSuccess ? created.Value.Id : created.Error;
    }

    public async Task<Result> SetPriorityAsync(Guid requestId, string priority, CancellationToken cancellationToken)
    {
        var changed = await dispatcher.SendAsync(new SetServiceRequestPriority(requestId, priority), cancellationToken);
        return changed.IsSuccess ? Result.Success() : changed.Error;
    }

    public async Task<int> CountStayRequestsAsync(Guid stayId, string category, DateTimeOffset since, CancellationToken cancellationToken)
    {
        if (!EnumText.TryParse<RequestCategory>(category, out var parsed))
        {
            return 0;
        }

        return await db.Requests.AsNoTracking().CountAsync(
            row => row.StayId == stayId && row.Category == parsed && row.Channel != RequestChannel.Automation && row.CreatedAt >= since,
            cancellationToken);
    }
}

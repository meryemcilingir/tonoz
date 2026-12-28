using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Features;

namespace HospitalityOS.Modules.GuestServices.Api;

/// <summary><see cref="IGuestServicesAutomation"/>: the staff commands through GuestServices' dispatcher (validation, unit of work, idempotency).</summary>
internal sealed class GuestServicesAutomation(IDispatcher dispatcher) : IGuestServicesAutomation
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
        var count = await dispatcher.QueryAsync(new CountStayRequests(stayId, category, since), cancellationToken);
        return count.IsSuccess ? count.Value : 0;
    }
}

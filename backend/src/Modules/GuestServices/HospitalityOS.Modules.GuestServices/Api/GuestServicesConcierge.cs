using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Features;

namespace HospitalityOS.Modules.GuestServices.Api;

/// <summary><see cref="IGuestServicesConcierge"/>: GuestServices' own commands through its dispatcher (validation, unit of work, idempotency).</summary>
internal sealed class GuestServicesConcierge(IDispatcher dispatcher) : IGuestServicesConcierge
{
    public Task<Result<ConciergeRequestCreated>> CreateRequestAsync(Guid stayId, string category, string? description, string language, CancellationToken cancellationToken) =>
        dispatcher.SendAsync(new CreateStayRequest(stayId, category, description, language), cancellationToken);

    public Task<Result<string>> SetPrivacyAsync(Guid stayId, string state, CancellationToken cancellationToken) =>
        dispatcher.SendAsync(new SetStayPrivacy(stayId, state), cancellationToken);
}

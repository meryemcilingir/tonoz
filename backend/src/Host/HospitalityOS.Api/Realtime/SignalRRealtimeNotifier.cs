using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Observability;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.SignalR;

namespace HospitalityOS.Api.Realtime;

/// <summary>What a client receives (realtime.md §4).</summary>
internal sealed record RealtimeEnvelope(string Type, long? Sequence, DateTimeOffset OccurredAt, string? CorrelationId, object Data);

/// <summary>
/// <see cref="IRealtimeNotifier"/> over <see cref="OperationsHub"/>. The target group always comes from the scope's
/// tenant context (fails closed without one), so a caller can only reach its own tenant and property (T3).
/// </summary>
internal sealed class SignalRRealtimeNotifier(
    IHubContext<OperationsHub> hub,
    IHubContext<GuestHub> guestHub,
    ITenantContext tenantContext,
    ICorrelationContext correlation,
    DbSession session,
    IClock clock)
    : IRealtimeNotifier
{
    public Task NotifyPropertyAsync(RealtimeMessage message, CancellationToken cancellationToken)
    {
        var (tenant, property) = Scope();
        return SendAsync(RealtimeGroups.Property(tenant, property), message, cancellationToken);
    }

    public Task NotifyBoardAsync(RealtimeMessage message, CancellationToken cancellationToken)
    {
        var (tenant, property) = Scope();
        return SendAsync(RealtimeGroups.Board(tenant, property), message, cancellationToken);
    }

    public Task NotifyDepartmentAsync(Department department, RealtimeMessage message, CancellationToken cancellationToken)
    {
        var (tenant, property) = Scope();
        return SendAsync(RealtimeGroups.Department(tenant, property, department), message, cancellationToken);
    }

    public Task NotifyUserAsync(UserId userId, RealtimeMessage message, CancellationToken cancellationToken)
    {
        var (tenant, property) = Scope();
        return SendAsync(RealtimeGroups.User(tenant, property, userId), message, cancellationToken);
    }

    public Task NotifyStayAsync(Guid stayId, RealtimeMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var (tenant, property) = Scope();
        var envelope = new RealtimeEnvelope(message.Type, message.Sequence, clock.UtcNow, correlation.CorrelationId, message.Data);
        var group = RealtimeGroups.Stay(tenant, property, stayId);
        return session.AfterCommitAsync(() => guestHub.Clients.Group(group).SendAsync(GuestHub.MessageMethod, envelope, CancellationToken.None));
    }

    private (TenantId Tenant, PropertyId Property) Scope() =>
        (tenantContext.RequireTenantId(),
         tenantContext.PropertyId ?? throw new InvalidOperationException("Realtime messages are property-scoped; the tenant context has no property."));

    private Task SendAsync(string group, RealtimeMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var envelope = new RealtimeEnvelope(message.Type, message.Sequence, clock.UtcNow, correlation.CorrelationId, message.Data);

        // Inside a unit of work (e.g. an event consumer updating a read model) the hint waits for the commit, so a client
        // that refetches on receipt sees the new state; a rollback sends nothing (realtime.md §6).
        return session.AfterCommitAsync(() => hub.Clients.Group(group).SendAsync(OperationsHub.MessageMethod, envelope, CancellationToken.None));
    }
}

using System.Globalization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;

namespace HospitalityOS.Modules.Insights.Consumers;

/// <summary>
/// The v0.3 concierge events on the Ops Timeline (task 4.6, A7): actions carried out after the guest's confirmation,
/// refused tool calls, limits, emergencies and chat orders waiting for reception. Room numbers, tool names, codes and
/// amounts only — never a guest's words (<see cref="Features.Timeline.TimelinePayload"/>).
/// </summary>
internal sealed partial class TimelineConsumer :
    IIntegrationEventHandler<ToolExecuted>,
    IIntegrationEventHandler<ToolRejected>,
    IIntegrationEventHandler<LimitReached>,
    IIntegrationEventHandler<EmergencyReported>,
    IIntegrationEventHandler<OrderApprovalRequested>,
    IIntegrationEventHandler<RecoveryCaseOpened>,
    IIntegrationEventHandler<RecoveryCaseResolved>
{
    // Task 4.7 (S5): recovery cases opened and resolved, by room and score.
    public Task HandleAsync(RecoveryCaseOpened integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(
            integrationEvent, context, integrationEvent.RoomId, WithRoom(integrationEvent.RoomNumber, new() { ["score"] = integrationEvent.RiskScore.ToString(CultureInfo.InvariantCulture) }), cancellationToken);
    }

    public Task HandleAsync(RecoveryCaseResolved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(
            integrationEvent, context, null, WithRoom(integrationEvent.RoomNumber, new() { ["count"] = integrationEvent.Actions.ToString(CultureInfo.InvariantCulture) }), cancellationToken);
    }

    public Task HandleAsync(ToolExecuted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(integrationEvent, context, null, WithRoom(integrationEvent.RoomNumber, new() { ["tool"] = integrationEvent.Tool, ["outcome"] = integrationEvent.Outcome }), cancellationToken);
    }

    public Task HandleAsync(ToolRejected integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(integrationEvent, context, null, WithRoom(integrationEvent.RoomNumber, new() { ["tool"] = integrationEvent.Tool, ["code"] = integrationEvent.Code }), cancellationToken);
    }

    public Task HandleAsync(LimitReached integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(integrationEvent, context, null, WithRoom(integrationEvent.RoomNumber, new() { ["limit"] = integrationEvent.Limit }), cancellationToken);
    }

    public Task HandleAsync(EmergencyReported integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, WithRoom(integrationEvent.RoomNumber, new() { ["kind"] = integrationEvent.Kind }), cancellationToken);
    }

    public Task HandleAsync(OrderApprovalRequested integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var args = WithRoom(integrationEvent.RoomNumber, new()
        {
            ["amount"] = integrationEvent.Total.ToString("0.00", CultureInfo.InvariantCulture),
            ["currency"] = integrationEvent.Currency,
        });
        return Recorder.RecordAsync(integrationEvent, context, null, args, cancellationToken);
    }
}

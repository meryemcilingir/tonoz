using System.Globalization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Automation.Contracts.IntegrationEvents;

namespace HospitalityOS.Modules.Insights.Consumers;

/// <summary>
/// The v0.4 automation events on the Ops Timeline (task 5.4a, ADR-0035): every rule run with its status and a loop or depth
/// stop. The entries an automation's actions cause show the actor <c>Automation</c> from their envelope.
/// </summary>
internal sealed partial class TimelineConsumer :
    IIntegrationEventHandler<RuleExecuted>,
    IIntegrationEventHandler<LoopPrevented>
{
    public Task HandleAsync(RuleExecuted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(
            integrationEvent,
            context,
            integrationEvent.RoomId,
            new Dictionary<string, string>
            {
                ["rule"] = integrationEvent.RuleName ?? string.Empty,
                ["status"] = integrationEvent.Status,
                ["trigger"] = integrationEvent.TriggerEventType,
                ["actions"] = integrationEvent.ActionsSucceeded.ToString(CultureInfo.InvariantCulture),
                ["failed"] = integrationEvent.ActionsFailed.ToString(CultureInfo.InvariantCulture),
            },
            cancellationToken);
    }

    public Task HandleAsync(LoopPrevented integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(
            integrationEvent,
            context,
            integrationEvent.RoomId,
            new Dictionary<string, string> { ["rule"] = integrationEvent.RuleName ?? string.Empty, ["reason"] = integrationEvent.Reason, ["depth"] = integrationEvent.Depth.ToString(CultureInfo.InvariantCulture) },
            cancellationToken);
    }
}

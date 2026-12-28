using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Automation.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Features;

namespace HospitalityOS.Modules.Notifications.Consumers;

/// <summary>
/// Task 5.2 (AU2, ADR-0035): a rule was stopped because it would have run in a loop or too deep — whoever manages
/// automations (OW, GM) is told, with a link to the execution.
/// </summary>
internal sealed class LoopPreventedConsumer(Notifier notifier) : IIntegrationEventHandler<LoopPrevented>
{
    public Task HandleAsync(LoopPrevented integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Automations.Manage,
            NotificationKinds.AutomationLoopPrevented,
            "warning",
            new() { ["reason"] = integrationEvent.Reason },
            $"/automations/executions/{integrationEvent.ExecutionId}",
            cancellationToken);
    }
}

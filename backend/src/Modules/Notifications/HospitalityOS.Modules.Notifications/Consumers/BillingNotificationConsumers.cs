using System.Globalization;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Features;

namespace HospitalityOS.Modules.Notifications.Consumers;

/// <summary>
/// Task 3.5 (B7, ADR-0028): a charge (or a credit) reached a stay after its folio closed and sits in the late charges list —
/// whoever records payments at the property (front desk, GM) is told, with the room and the amount.
/// </summary>
internal sealed class LateChargeConsumer(Notifier notifier) : IIntegrationEventHandler<LateChargeRecorded>
{
    public Task HandleAsync(LateChargeRecorded integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Payments.Record,
            NotificationKinds.LateCharge,
            "warning",
            new()
            {
                ["room"] = integrationEvent.RoomNumber ?? string.Empty,
                ["amount"] = integrationEvent.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = integrationEvent.Currency,
                ["kind"] = integrationEvent.Kind,
            },
            "/late-charges",
            cancellationToken);
    }
}

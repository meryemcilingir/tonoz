using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Notifications.Domain;
using HospitalityOS.Modules.Notifications.Features;

namespace HospitalityOS.Modules.Notifications.Consumers;

/// <summary>
/// A11 (owner, 2026-12-27): emergency words in the concierge chat — the front desk (<c>stays.check-in</c>: GM, FDM, REC)
/// is alerted at once as <c>critical</c>, with the room and the kind (fire, medical, safety), never the guest's words.
/// </summary>
internal sealed class GuestEmergencyConsumer(Notifier notifier) : IIntegrationEventHandler<EmergencyReported>
{
    public async Task HandleAsync(EmergencyReported integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        var room = integrationEvent.RoomNumber ?? (context.PropertyId is { } propertyId ? await notifier.RoomNumberAsync(propertyId, integrationEvent.RoomId, cancellationToken) : string.Empty);
        await notifier.ToPermissionAsync(
            context,
            Permissions.Stays.CheckIn,
            NotificationKinds.GuestEmergency,
            "critical",
            new() { ["room"] = room, ["kind"] = integrationEvent.Kind },
            "/front-desk",
            cancellationToken);
    }
}

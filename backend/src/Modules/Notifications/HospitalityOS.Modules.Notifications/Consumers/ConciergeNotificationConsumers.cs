using System.Globalization;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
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

/// <summary>
/// Task 4.2 (ADR-0033 §5): the concierge's handover and late check-out requests — the front desk (<c>stays.check-in</c>) is
/// told at once; the request itself (with the guest's words) is in the Guest requests queue.
/// </summary>
internal sealed class ConciergeRequestConsumer(Notifier notifier) : IIntegrationEventHandler<ServiceRequestCreated>
{
    public async Task HandleAsync(ServiceRequestCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        var kind = integrationEvent.Category switch
        {
            ConciergeCategories.Reception => NotificationKinds.ConciergeHandover,
            ConciergeCategories.LateCheckOut => NotificationKinds.LateCheckOutRequest,
            _ => null,
        };
        if (kind is null || integrationEvent.Channel != "Concierge" || context.PropertyId is not { } propertyId)
        {
            return;
        }

        var room = await notifier.RoomNumberAsync(propertyId, integrationEvent.RoomId, cancellationToken);
        await notifier.ToPermissionAsync(
            context, Permissions.Stays.CheckIn, kind, kind == NotificationKinds.ConciergeHandover ? "warning" : "info", new() { ["room"] = room }, "/guest-requests", cancellationToken);
    }
}

/// <summary>
/// Task 4.3 (A5, owner 2026-12-27): a chat order above the stay's daily limit — whoever may charge a room
/// (<c>folio.post-charge</c>) approves or declines it on the concierge approvals page.
/// </summary>
internal sealed class ConciergeOrderApprovalConsumer(Notifier notifier) : IIntegrationEventHandler<OrderApprovalRequested>
{
    public Task HandleAsync(OrderApprovalRequested integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Folio.PostCharge,
            NotificationKinds.ConciergeOrderApproval,
            "warning",
            new()
            {
                ["room"] = integrationEvent.RoomNumber ?? string.Empty,
                ["amount"] = integrationEvent.Total.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = integrationEvent.Currency,
            },
            "/concierge/approvals",
            cancellationToken);
    }
}

/// <summary>Task 4.7 (S5): a recovery case opened — the GM and the front office manager (<c>recovery.cases.manage</c>), as a warning.</summary>
internal sealed class RecoveryCaseOpenedConsumer(Notifier notifier) : IIntegrationEventHandler<RecoveryCaseOpened>
{
    public Task HandleAsync(RecoveryCaseOpened integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Recovery.CasesManage,
            NotificationKinds.RecoveryCaseOpened,
            "warning",
            new() { ["room"] = integrationEvent.RoomNumber ?? string.Empty, ["score"] = integrationEvent.RiskScore.ToString(CultureInfo.InvariantCulture) },
            $"/recovery/{integrationEvent.CaseId}",
            cancellationToken);
    }
}

/// <summary>Task 4.7: a recovery credit above the limit — whoever may approve it (<c>recovery.compensation.approve</c>: the GM).</summary>
internal sealed class RecoveryCreditApprovalConsumer(Notifier notifier) : IIntegrationEventHandler<RecoveryCompensationRequested>
{
    public Task HandleAsync(RecoveryCompensationRequested integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Recovery.ApproveCompensation,
            NotificationKinds.RecoveryCreditApproval,
            "warning",
            new()
            {
                ["room"] = integrationEvent.RoomNumber ?? string.Empty,
                ["amount"] = integrationEvent.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = integrationEvent.Currency,
            },
            $"/recovery/{integrationEvent.CaseId}",
            cancellationToken);
    }
}

/// <summary>
/// Owner, 2026-12-28: a general manager credited a guest above the correction limit and above the property's owner alert
/// amount without a second approval — the owner (<c>org.properties.manage</c>, held only by the Owner role) is told.
/// </summary>
internal sealed class RecoveryCreditOwnerAlertConsumer(Notifier notifier) : IIntegrationEventHandler<RecoveryCreditOwnerAlert>
{
    public Task HandleAsync(RecoveryCreditOwnerAlert integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        return notifier.ToPermissionAsync(
            context,
            Permissions.Organization.PropertiesManage,
            NotificationKinds.RecoveryCreditOwnerAlert,
            "warning",
            new()
            {
                ["room"] = integrationEvent.RoomNumber ?? string.Empty,
                ["amount"] = integrationEvent.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                ["currency"] = integrationEvent.Currency,
            },
            null, // The owner does not work recovery cases (no recovery.cases.manage): the notification is the information.
            cancellationToken);
    }
}

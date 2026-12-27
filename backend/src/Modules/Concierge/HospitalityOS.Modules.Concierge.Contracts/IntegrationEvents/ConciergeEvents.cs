using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;

/// <summary>
/// <c>concierge.emergency-reported</c> v1 (A11, owner 2026-12-27): a guest wrote emergency words in the concierge chat; the
/// AI was bypassed. <c>Kind</c>: <c>Fire</c>, <c>Medical</c> or <c>Safety</c>. Consumers: Notifications (urgent, to the
/// front desk). Never the guest's words or name.
/// </summary>
public sealed record EmergencyReported(Guid StayId, Guid RoomId, string? RoomNumber, string Kind, string Language) : IIntegrationEvent
{
    public static string EventType => "concierge.emergency-reported";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>concierge.order-approval-requested</c> v1 (A5, owner 2026-12-27): a guest confirmed a room-service order in the chat
/// that takes the stay's chat orders today above the property's limit; reception approves or declines it. Consumers:
/// Notifications (<c>folio.post-charge</c>). No guest data.
/// </summary>
public sealed record OrderApprovalRequested(Guid InvocationId, Guid StayId, string? RoomNumber, decimal Total, string Currency) : IIntegrationEvent
{
    public static string EventType => "concierge.order-approval-requested";

    public static int SchemaVersion => 1;
}

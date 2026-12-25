using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;

/// <summary>
/// <c>dining.order-placed</c> v1: a room-service order was placed and its stock reserved (D2, ADR-0027). <c>Channel</c>:
/// <c>GuestApp</c>/<c>Concierge</c>/<c>Staff</c>. Consumers: Insights. No guest data.
/// </summary>
public sealed record OrderPlaced(Guid OrderId, Guid? StayId, Guid? RoomId, decimal Total, string Currency, string Channel, DateOnly BusinessDate) : IIntegrationEvent
{
    public static string EventType => "dining.order-placed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>dining.order-status-changed</c> v1 (D4): <c>Accepted</c>, <c>Rejected</c>, <c>Preparing</c>, <c>Ready</c>,
/// <c>PickedUp</c>. <c>Reason</c> for a rejection: <c>Kitchen</c> or <c>NotAccepted</c> (the outlet's accept timeout).
/// </summary>
public sealed record OrderStatusChanged(Guid OrderId, Guid? StayId, string Status, string? Reason) : IIntegrationEvent
{
    public static string EventType => "dining.order-status-changed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>dining.order-delivered</c> v1 (D3): Billing posts the charge to the stay's folio on its current business date;
/// <c>BusinessDate</c> is the date the order was placed on (shown in the charge's description, ADR-0027).
/// </summary>
public sealed record OrderDelivered(
    Guid OrderId,
    Guid StayId,
    decimal Total,
    string Currency,
    bool ChargeToRoom,
    DateOnly BusinessDate,
    string? RoomNumber,
    Guid? SourceRequestId) : IIntegrationEvent
{
    public static string EventType => "dining.order-delivered";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>dining.order-cancelled</c> v1. <c>Reason</c>: <c>Guest</c>, <c>Staff</c> or <c>GuestDeparted</c> (check-out). After
/// preparation had started the food is an <c>UnbilledLoss</c> (amount = the order's total), shown to the F&amp;B manager.
/// <c>AfterCharge</c> (task 3.5): the order was delivered and charged to the room, and the F&amp;B manager cancelled it with
/// <c>Note</c> (reason <c>AfterDelivery</c>) — Billing reverses the charge (D3) or, after check-out, records a late credit (B7).
/// </summary>
public sealed record OrderCancelled(
    Guid OrderId,
    Guid? StayId,
    string Reason,
    bool UnbilledLoss,
    decimal LossAmount,
    string Currency,
    string? RoomNumber,
    bool AfterCharge,
    string? Note = null) : IIntegrationEvent
{
    public static string EventType => "dining.order-cancelled";

    public static int SchemaVersion => 1;
}

/// <summary><c>dining.stock-low</c> v1: a stock item fell to or below its threshold (once per crossing). Notifications: <c>stock.manage</c>.</summary>
public sealed record StockLow(Guid StockItemId, string Name, int Quantity, int Threshold) : IIntegrationEvent
{
    public static string EventType => "dining.stock-low";

    public static int SchemaVersion => 1;
}

using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;

/// <summary>
/// <c>frontdesk.room-charge-due</c> v1 (domain-events.md, F9 step 3): the night of <c>BusinessDate</c> of an in-house stay,
/// at the reservation's snapshot price (R3). Consumer: Billing posts it once per (stay, business date) (B3).
/// </summary>
public sealed record RoomChargeDue(Guid StayId, DateOnly BusinessDate, decimal Amount, string Currency, string RatePlan) : IIntegrationEvent
{
    public static string EventType => "frontdesk.room-charge-due";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>frontdesk.business-date-advanced</c> v1 (F8, F9 step 5). Consumers: Reservations and Billing keep a local copy for
/// their own reads (owner decision 2026-12-13: FrontDesk-initiated operations still pass the date explicitly), Insights.
/// </summary>
public sealed record BusinessDateAdvanced(DateOnly PreviousBusinessDate, DateOnly NewBusinessDate) : IIntegrationEvent
{
    public static string EventType => "frontdesk.business-date-advanced";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>frontdesk.business-day-started</c> v1 (F8): the property's first business day was opened, at the property's local
/// calendar date, the first time FrontDesk needed it. Before the first night audit this is the only way the other
/// modules learn the business date, so a date that stays behind the calendar after midnight is still "today" for them.
/// Consumers: Reservations, Billing, Housekeeping and Maintenance (local copy, only forward).
/// </summary>
public sealed record BusinessDayStarted(DateOnly BusinessDate) : IIntegrationEvent
{
    public static string EventType => "frontdesk.business-day-started";

    public static int SchemaVersion => 1;
}

/// <summary><c>frontdesk.night-audit-completed</c> v1: the audited date and its daily figures. Consumers: Insights (KPIs), Notifications.</summary>
public sealed record NightAuditCompleted(
    Guid RunId,
    DateOnly BusinessDate,
    int RoomsOccupied,
    int NoShows,
    int RoomChargesPosted,
    decimal RoomRevenue,
    string Currency) : IIntegrationEvent
{
    public static string EventType => "frontdesk.night-audit-completed";

    public static int SchemaVersion => 1;
}

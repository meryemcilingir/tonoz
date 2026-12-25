using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;

/// <summary><c>billing.folio-opened</c> v1 (domain-events.md). Consumer: Insights.</summary>
public sealed record FolioOpened(Guid FolioId, Guid StayId) : IIntegrationEvent
{
    public static string EventType => "billing.folio-opened";

    public static int SchemaVersion => 1;
}

/// <summary><c>billing.charge-posted</c> v1: a charge on a folio, with its source (B3). Consumers: Insights (revenue), GuestHub.</summary>
public sealed record ChargePosted(Guid FolioId, Guid StayId, Guid EntryId, decimal Amount, string Currency, string Category, string? SourceType, string? SourceId)
    : IIntegrationEvent
{
    public static string EventType => "billing.charge-posted";

    public static int SchemaVersion => 1;
}

/// <summary><c>billing.payment-recorded</c> v1: a payment recorded (not processed). Consumer: Insights.</summary>
public sealed record PaymentRecorded(Guid FolioId, Guid StayId, Guid EntryId, decimal Amount, string Currency, string Method) : IIntegrationEvent
{
    public static string EventType => "billing.payment-recorded";

    public static int SchemaVersion => 1;
}

/// <summary><c>billing.entry-reversed</c> v1: a correction (B1). Consumers: Insights, Notifications (above the limit).</summary>
public sealed record EntryReversed(Guid FolioId, Guid StayId, Guid EntryId, Guid ReversalId, decimal Amount, string Currency, string Reason, bool AboveLimit)
    : IIntegrationEvent
{
    public static string EventType => "billing.entry-reversed";

    public static int SchemaVersion => 1;
}

/// <summary><c>billing.folio-closed</c> v1: closed at check-out with balance 0 (F6). Consumer: Insights.</summary>
public sealed record FolioClosed(Guid FolioId, Guid StayId, decimal TotalCharges, string Currency) : IIntegrationEvent
{
    public static string EventType => "billing.folio-closed";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>billing.late-charge-recorded</c> v1 (B7, ADR-0028): an amount for a stay whose folio was already closed went to the
/// stay's late charges account. <c>Kind</c>: <c>Charge</c> (the guest owes it) or <c>Credit</c> (the hotel owes it back).
/// Consumers: Notifications (front desk follow-up), Insights.
/// </summary>
public sealed record LateChargeRecorded(
    Guid LateChargeId,
    Guid StayId,
    Guid FolioId,
    string Kind,
    decimal Amount,
    string Currency,
    string Category,
    string SourceType,
    string SourceId,
    string? RoomNumber) : IIntegrationEvent
{
    public static string EventType => "billing.late-charge-recorded";

    public static int SchemaVersion => 1;
}

/// <summary>
/// <c>billing.late-charge-resolved</c> v1 (B7): a late charge was settled, written off (with <c>AboveLimit</c>, B6) or
/// cancelled with its source. Consumers: Insights, Notifications (write-offs above the limit).
/// </summary>
public sealed record LateChargeResolved(Guid LateChargeId, Guid StayId, string Kind, string Outcome, decimal Amount, string Currency, string Category, bool AboveLimit)
    : IIntegrationEvent
{
    public static string EventType => "billing.late-charge-resolved";

    public static int SchemaVersion => 1;
}

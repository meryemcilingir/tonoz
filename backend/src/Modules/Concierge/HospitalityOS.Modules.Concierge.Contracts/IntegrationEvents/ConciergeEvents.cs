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

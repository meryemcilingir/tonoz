using HospitalityOS.BuildingBlocks.Messaging;

namespace HospitalityOS.Modules.Guests.Contracts.IntegrationEvents;

/// <summary>
/// <c>guests.guest-data-erased</c> v1 (domain-events.md, task 3.7): a guest's personal data was erased (GDPR). Every module
/// holding a copy anonymises it — Reservations the booker snapshot of the guest's reservations.
/// </summary>
public sealed record GuestDataErased(Guid GuestId, IReadOnlyList<Guid> ReservationIds) : IIntegrationEvent
{
    public static string EventType => "guests.guest-data-erased";

    public static int SchemaVersion => 1;
}

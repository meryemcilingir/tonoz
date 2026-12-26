using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Dining.Contracts;

/// <summary>
/// The room-service orders still open for the open-items rebuild of the shift handover (owner, 2026-12-26; ADR-0031 amendment): a maintenance job an
/// administrator runs outside normal run time, an orchestrator of the same kind as the Insights rebuild (modules.md §2).
/// Only that job may call it; at run time Notifications learns about orders from events only. Runs in the caller's
/// tenant context (RLS); no personal data.
/// </summary>
public interface IDiningOpenWork
{
    /// <summary>Orders of the property neither delivered, rejected nor cancelled, oldest first.</summary>
    Task<IReadOnlyList<OpenRoomServiceOrder>> ListOpenOrdersAsync(PropertyId propertyId, CancellationToken cancellationToken);
}

/// <summary>An open order as <c>order-placed</c> describes it: room, total and currency.</summary>
public sealed record OpenRoomServiceOrder(Guid OrderId, Guid? RoomId, string? RoomNumber, decimal Total, string Currency, DateTimeOffset PlacedAt);

using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.GuestServices.Contracts;

/// <summary>
/// The guest requests still open for the open-items rebuild of the shift handover (owner, 2026-12-26; ADR-0031 amendment): a maintenance job an
/// administrator runs outside normal run time, an orchestrator of the same kind as the Insights rebuild (modules.md §2).
/// Only that job may call it; at run time Notifications learns about requests from events only. Runs in the caller's
/// tenant context (RLS); no personal data.
/// </summary>
public interface IGuestServicesOpenWork
{
    /// <summary>Requests of the property neither completed nor cancelled, oldest first.</summary>
    Task<IReadOnlyList<OpenServiceRequest>> ListOpenRequestsAsync(PropertyId propertyId, CancellationToken cancellationToken);
}

/// <summary>An open request as <c>service-request-created</c> describes it: room and category, never the guest's text.</summary>
public sealed record OpenServiceRequest(Guid RequestId, Guid? RoomId, string Category, DateTimeOffset CreatedAt);

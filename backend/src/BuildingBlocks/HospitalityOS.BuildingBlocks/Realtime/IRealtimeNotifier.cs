using HospitalityOS.BuildingBlocks.Security;

namespace HospitalityOS.BuildingBlocks.Realtime;

/// <summary>
/// A hint to connected clients that something changed (realtime.md §1, §4): the REST API stays the truth.
/// <paramref name="Sequence"/> is the outbox sequence of the triggering event, when there is one.
/// </summary>
public sealed record RealtimeMessage(string Type, object Data, long? Sequence = null);

/// <summary>
/// Sends realtime messages to staff connections of the <b>current</b> tenant and property (rule T3). There is no way to
/// name a tenant: groups are built from the scope's tenant context, so a consumer of tenant A cannot reach tenant B.
/// Called after read models are updated (realtime.md §6), typically by event consumers.
/// </summary>
public interface IRealtimeNotifier
{
    /// <summary>Everyone of the property allowed to see the Ops Timeline (<c>timeline.view</c>).</summary>
    Task NotifyPropertyAsync(RealtimeMessage message, CancellationToken cancellationToken);

    /// <summary>Everyone of the property allowed to see the room board (<c>hk.board.view</c>).</summary>
    Task NotifyBoardAsync(RealtimeMessage message, CancellationToken cancellationToken);

    /// <summary>The staff of a department in the property: task and work-order lists (tasks 2.2, 2.4).</summary>
    Task NotifyDepartmentAsync(Department department, RealtimeMessage message, CancellationToken cancellationToken);

    /// <summary>All connections of one user in the current property.</summary>
    Task NotifyUserAsync(UserId userId, RealtimeMessage message, CancellationToken cancellationToken);

    /// <summary>The guest app connections of one stay of the current property (guest hub, task 3.3).</summary>
    Task NotifyStayAsync(Guid stayId, RealtimeMessage message, CancellationToken cancellationToken);
}

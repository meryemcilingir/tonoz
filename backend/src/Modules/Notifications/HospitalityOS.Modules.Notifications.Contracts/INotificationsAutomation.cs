using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.Modules.Notifications.Contracts;

/// <summary>
/// What an automation rule may do in Notifications (ADR-0035; modules.md §2: Automation → Notifications, orchestrator
/// command): tell a group of colleagues — everyone holding <c>audiencePermission</c> in the current property (owner,
/// 2026-12-15: recipients by permission). Its own unit of work; once per <c>sourceId</c> and recipient.
/// </summary>
public interface INotificationsAutomation
{
    /// <summary>
    /// An <c>info</c> notification of kind <c>automation</c>: the rule's name and message, the room number when
    /// <paramref name="roomId"/> is known, a link to the execution. Returns how many colleagues it reached.
    /// </summary>
    Task<Result<int>> NotifyAsync(Guid sourceId, string audiencePermission, string ruleName, string message, Guid? roomId, string? link, CancellationToken cancellationToken);
}

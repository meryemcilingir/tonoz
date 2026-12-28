namespace HospitalityOS.Modules.Insights.Contracts;

/// <summary>
/// Names shared with clients: the realtime message types of the Insights read models (realtime.md §4). Insights is
/// event-fed and read-only (modules.md §1): it publishes no integration events; its only query is the timeline history of
/// the automation dry-run (<see cref="IInsightsTimelineHistory"/>, task 5.4).
/// </summary>
public static class InsightsMessageTypes
{
    /// <summary>One or more rooms of the Live Room Board changed; <c>data.rooms</c> holds their new entries.</summary>
    public const string RoomBoardChanged = "insights.room-board-changed";

    /// <summary>A new Ops Timeline entry (property group, <c>timeline.view</c>); <c>sequence</c> is the timeline's own.</summary>
    public const string TimelineEntryAdded = "insights.timeline-entry-added";
}

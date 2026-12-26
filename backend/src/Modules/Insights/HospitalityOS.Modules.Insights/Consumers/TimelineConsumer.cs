using System.Globalization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Insights.Features.Timeline;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;

namespace HospitalityOS.Modules.Insights.Consumers;

/// <summary>
/// Ops Timeline projection (task 2.6): one entry per integration event marked TL in domain-events.md that exists in v0.1.
/// Each handler only picks the room and the summary arguments; <see cref="TimelineRecorder"/> does the rest. Arguments
/// never contain personal data: no guest identifiers and no staff free text; the payload is filtered by
/// <see cref="TimelinePayload"/>.
/// </summary>
internal sealed partial class TimelineConsumer(TimelineRecorder timeline) :
    IIntegrationEventHandler<ReservationCreated>,
    IIntegrationEventHandler<ReservationModified>,
    IIntegrationEventHandler<ReservationCancelled>,
    IIntegrationEventHandler<ReservationNoShow>,
    IIntegrationEventHandler<RoomAssigned>,
    IIntegrationEventHandler<InventoryConflictDetected>,
    IIntegrationEventHandler<StayCheckedIn>,
    IIntegrationEventHandler<StayCheckedOut>,
    IIntegrationEventHandler<StayExtended>,
    IIntegrationEventHandler<StayRoomMoved>,
    IIntegrationEventHandler<NightAuditCompleted>,
    IIntegrationEventHandler<BusinessDateAdvanced>,
    IIntegrationEventHandler<ChargePosted>,
    IIntegrationEventHandler<PaymentRecorded>,
    IIntegrationEventHandler<EntryReversed>,
    IIntegrationEventHandler<CleaningTaskCreated>,
    IIntegrationEventHandler<CleaningTaskAssigned>,
    IIntegrationEventHandler<CleaningTaskCompleted>,
    IIntegrationEventHandler<RoomCleanlinessChanged>,
    IIntegrationEventHandler<WorkOrderCreated>,
    IIntegrationEventHandler<WorkOrderCompleted>,
    IIntegrationEventHandler<RoomOperationalStatusChanged>
{
    private static readonly Dictionary<string, string> _none = [];

    /// <summary>The recorder, for the handlers of the guest-experience events (the other part of this class).</summary>
    private TimelineRecorder Recorder => timeline;

    public Task HandleAsync(ReservationCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>
        {
            ["confirmationNo"] = integrationEvent.ConfirmationNo,
            ["arrival"] = TimelineRecorder.Date(integrationEvent.Arrival),
            ["departure"] = TimelineRecorder.Date(integrationEvent.Departure),
            ["rooms"] = integrationEvent.RoomTypes.Count.ToString(CultureInfo.InvariantCulture),
            ["source"] = integrationEvent.Source,
        }, cancellationToken);

    public Task HandleAsync(ReservationModified integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string> { ["changes"] = string.Join(',', integrationEvent.Changes) }, cancellationToken);

    public Task HandleAsync(ReservationCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, Money(integrationEvent.PenaltyAmount, integrationEvent.Currency), cancellationToken);

    public Task HandleAsync(ReservationNoShow integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, Money(integrationEvent.PenaltyAmount, integrationEvent.Currency), cancellationToken);

    public Task HandleAsync(RoomAssigned integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["from"] = TimelineRecorder.Date(integrationEvent.From),
            ["to"] = TimelineRecorder.Date(integrationEvent.To),
        }, cancellationToken);

    public Task HandleAsync(InventoryConflictDetected integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["reason"] = integrationEvent.Reason,
            ["nights"] = integrationEvent.Dates.Count.ToString(CultureInfo.InvariantCulture),
            ["reservations"] = integrationEvent.AffectedReservationIds.Count.ToString(CultureInfo.InvariantCulture),
        }, cancellationToken);

    public Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["departure"] = TimelineRecorder.Date(integrationEvent.ExpectedDeparture),
            ["walkIn"] = integrationEvent.IsWalkIn ? "true" : "false",
            ["vip"] = integrationEvent.Vip ? "true" : "false",
        }, cancellationToken);

    public Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["early"] = integrationEvent.Early ? "true" : "false" }, cancellationToken);

    public Task HandleAsync(StayExtended integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["departure"] = TimelineRecorder.Date(integrationEvent.NewDeparture) }, cancellationToken);

    public Task HandleAsync(StayRoomMoved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.ToRoomId, _none, cancellationToken); // the reason is staff free text (TimelinePayload)

    public Task HandleAsync(NightAuditCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>
        {
            ["businessDate"] = TimelineRecorder.Date(integrationEvent.BusinessDate),
            ["roomsOccupied"] = integrationEvent.RoomsOccupied.ToString(CultureInfo.InvariantCulture),
            ["noShows"] = integrationEvent.NoShows.ToString(CultureInfo.InvariantCulture),
            ["amount"] = TimelineRecorder.Amount(integrationEvent.RoomRevenue),
            ["currency"] = integrationEvent.Currency,
        }, cancellationToken);

    public Task HandleAsync(BusinessDateAdvanced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string> { ["businessDate"] = TimelineRecorder.Date(integrationEvent.NewBusinessDate) }, cancellationToken);

    public Task HandleAsync(ChargePosted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>(Money(integrationEvent.Amount, integrationEvent.Currency)) { ["category"] = integrationEvent.Category }, cancellationToken);

    public Task HandleAsync(PaymentRecorded integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>(Money(integrationEvent.Amount, integrationEvent.Currency)) { ["method"] = integrationEvent.Method }, cancellationToken);

    public Task HandleAsync(EntryReversed integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>(Money(integrationEvent.Amount, integrationEvent.Currency))
        {
            ["aboveLimit"] = integrationEvent.AboveLimit ? "true" : "false",
        }, cancellationToken);

    public Task HandleAsync(CleaningTaskCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["taskType"] = integrationEvent.Type }, cancellationToken);

    public Task HandleAsync(CleaningTaskAssigned integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, _none, cancellationToken);

    public Task HandleAsync(CleaningTaskCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["minutes"] = integrationEvent.DurationMinutes.ToString(CultureInfo.InvariantCulture) }, cancellationToken);

    public Task HandleAsync(RoomCleanlinessChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["state"] = integrationEvent.State }, cancellationToken);

    public Task HandleAsync(WorkOrderCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["category"] = integrationEvent.Category,
            ["priority"] = integrationEvent.Priority,
        }, cancellationToken);

    public Task HandleAsync(WorkOrderCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, _none, cancellationToken);

    public Task HandleAsync(RoomOperationalStatusChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var args = new Dictionary<string, string> { ["state"] = integrationEvent.State, ["from"] = TimelineRecorder.Date(integrationEvent.From) };
        if (integrationEvent.To is { } to)
        {
            args["to"] = TimelineRecorder.Date(to);
        }

        return timeline.RecordAsync(integrationEvent, context, integrationEvent.RoomId, args, cancellationToken);
    }

    private static Dictionary<string, string> Money(decimal amount, string currency) => new() { ["amount"] = TimelineRecorder.Amount(amount), ["currency"] = currency };
}

using System.Text.Json;
using System.Text.Json.Nodes;
using HospitalityOS.Modules.Automation.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Concierge.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;

namespace HospitalityOS.Modules.Insights.Features.Timeline;

/// <summary>
/// The fields of each TL event that a timeline entry's <c>payload</c> may carry (owner, 2026-12-14). The list fails closed:
/// a field that is not allowed — including one added to an event later — never reaches the timeline. Guest identifiers and
/// free text written by staff (a reason may name a guest) are excluded, so the timeline holds no personal data and stays
/// out of the GDPR erasure path except for what <see cref="Excluded"/> documents. Every property of every TL event must be
/// listed in exactly one of the two maps (tested), so a new event field forces a decision.
/// </summary>
internal static class TimelinePayload
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public static readonly IReadOnlyDictionary<Type, string[]> Allowed = new Dictionary<Type, string[]>
    {
        [typeof(ReservationCreated)] =
        [
            nameof(ReservationCreated.ReservationId), nameof(ReservationCreated.ConfirmationNo), nameof(ReservationCreated.Arrival),
            nameof(ReservationCreated.Departure), nameof(ReservationCreated.RoomTypes), nameof(ReservationCreated.Source), nameof(ReservationCreated.Vip),
        ],
        [typeof(ReservationModified)] = [nameof(ReservationModified.ReservationId), nameof(ReservationModified.Changes)],
        [typeof(ReservationCancelled)] = [nameof(ReservationCancelled.ReservationId), nameof(ReservationCancelled.PenaltyAmount), nameof(ReservationCancelled.Currency)],
        [typeof(ReservationNoShow)] =
        [
            nameof(ReservationNoShow.ReservationId), nameof(ReservationNoShow.BusinessDate), nameof(ReservationNoShow.PenaltyAmount), nameof(ReservationNoShow.Currency),
        ],
        [typeof(RoomAssigned)] =
        [
            nameof(RoomAssigned.ReservationId), nameof(RoomAssigned.LineId), nameof(RoomAssigned.RoomId), nameof(RoomAssigned.From),
            nameof(RoomAssigned.To), nameof(RoomAssigned.IsTypeChange), nameof(RoomAssigned.ExpectedArrivalTime),
        ],
        [typeof(InventoryConflictDetected)] =
        [
            nameof(InventoryConflictDetected.RoomTypeId), nameof(InventoryConflictDetected.Dates), nameof(InventoryConflictDetected.Reason),
            nameof(InventoryConflictDetected.AffectedReservationIds), nameof(InventoryConflictDetected.RoomId),
        ],
        [typeof(StayCheckedIn)] =
        [
            nameof(StayCheckedIn.StayId), nameof(StayCheckedIn.ReservationId), nameof(StayCheckedIn.ReservationLineId), nameof(StayCheckedIn.RoomId),
            nameof(StayCheckedIn.Vip), nameof(StayCheckedIn.BusinessDate), nameof(StayCheckedIn.ExpectedDeparture), nameof(StayCheckedIn.IsWalkIn),
        ],
        [typeof(StayCheckedOut)] =
        [
            nameof(StayCheckedOut.StayId), nameof(StayCheckedOut.ReservationId), nameof(StayCheckedOut.ReservationLineId), nameof(StayCheckedOut.RoomId),
            nameof(StayCheckedOut.BusinessDate), nameof(StayCheckedOut.ExpectedDeparture), nameof(StayCheckedOut.Early),
        ],
        [typeof(StayExtended)] = [nameof(StayExtended.StayId), nameof(StayExtended.RoomId), nameof(StayExtended.PreviousDeparture), nameof(StayExtended.NewDeparture)],
        [typeof(StayRoomMoved)] = [nameof(StayRoomMoved.StayId), nameof(StayRoomMoved.FromRoomId), nameof(StayRoomMoved.ToRoomId), nameof(StayRoomMoved.BusinessDate)],
        [typeof(NightAuditCompleted)] =
        [
            nameof(NightAuditCompleted.RunId), nameof(NightAuditCompleted.BusinessDate), nameof(NightAuditCompleted.RoomsOccupied), nameof(NightAuditCompleted.NoShows),
            nameof(NightAuditCompleted.RoomChargesPosted), nameof(NightAuditCompleted.RoomRevenue), nameof(NightAuditCompleted.Currency),
        ],
        [typeof(BusinessDateAdvanced)] = [nameof(BusinessDateAdvanced.PreviousBusinessDate), nameof(BusinessDateAdvanced.NewBusinessDate)],
        [typeof(ChargePosted)] =
        [
            nameof(ChargePosted.FolioId), nameof(ChargePosted.StayId), nameof(ChargePosted.EntryId), nameof(ChargePosted.Amount), nameof(ChargePosted.Currency),
            nameof(ChargePosted.Category), nameof(ChargePosted.SourceType), nameof(ChargePosted.SourceId),
        ],
        [typeof(PaymentRecorded)] =
        [
            nameof(PaymentRecorded.FolioId), nameof(PaymentRecorded.StayId), nameof(PaymentRecorded.EntryId), nameof(PaymentRecorded.Amount),
            nameof(PaymentRecorded.Currency), nameof(PaymentRecorded.Method),
        ],
        [typeof(EntryReversed)] =
        [
            nameof(EntryReversed.FolioId), nameof(EntryReversed.StayId), nameof(EntryReversed.EntryId), nameof(EntryReversed.ReversalId),
            nameof(EntryReversed.Amount), nameof(EntryReversed.Currency), nameof(EntryReversed.AboveLimit),
        ],
        [typeof(CleaningTaskCreated)] =
        [
            nameof(CleaningTaskCreated.TaskId), nameof(CleaningTaskCreated.RoomId), nameof(CleaningTaskCreated.Type), nameof(CleaningTaskCreated.Priority),
            nameof(CleaningTaskCreated.SourceRequestId),
        ],
        [typeof(CleaningTaskAssigned)] = [nameof(CleaningTaskAssigned.TaskId), nameof(CleaningTaskAssigned.RoomId), nameof(CleaningTaskAssigned.AssigneeId)],
        [typeof(CleaningTaskCompleted)] =
        [
            nameof(CleaningTaskCompleted.TaskId), nameof(CleaningTaskCompleted.RoomId), nameof(CleaningTaskCompleted.DurationMinutes),
            nameof(CleaningTaskCompleted.SourceRequestId),
        ],
        [typeof(RoomCleanlinessChanged)] = [nameof(RoomCleanlinessChanged.RoomId), nameof(RoomCleanlinessChanged.State), nameof(RoomCleanlinessChanged.ReadyForArrival)],
        [typeof(WorkOrderCreated)] =
        [
            nameof(WorkOrderCreated.WorkOrderId), nameof(WorkOrderCreated.RoomId), nameof(WorkOrderCreated.Category), nameof(WorkOrderCreated.Priority),
            nameof(WorkOrderCreated.SourceRequestId),
        ],
        [typeof(WorkOrderCompleted)] =
        [
            nameof(WorkOrderCompleted.WorkOrderId), nameof(WorkOrderCompleted.RoomId), nameof(WorkOrderCompleted.SourceRequestId),
            nameof(WorkOrderCompleted.OpenPeriodId),
        ],
        [typeof(RoomOperationalStatusChanged)] =
        [
            nameof(RoomOperationalStatusChanged.PeriodId), nameof(RoomOperationalStatusChanged.RoomId), nameof(RoomOperationalStatusChanged.State),
            nameof(RoomOperationalStatusChanged.From), nameof(RoomOperationalStatusChanged.To), nameof(RoomOperationalStatusChanged.WorkOrderId),
        ],
        [typeof(LateChargeRecorded)] =
        [
            nameof(LateChargeRecorded.LateChargeId), nameof(LateChargeRecorded.StayId), nameof(LateChargeRecorded.FolioId), nameof(LateChargeRecorded.Kind),
            nameof(LateChargeRecorded.Amount), nameof(LateChargeRecorded.Currency), nameof(LateChargeRecorded.Category), nameof(LateChargeRecorded.SourceType),
            nameof(LateChargeRecorded.SourceId), nameof(LateChargeRecorded.RoomNumber),
        ],
        [typeof(LateChargeResolved)] =
        [
            nameof(LateChargeResolved.LateChargeId), nameof(LateChargeResolved.StayId), nameof(LateChargeResolved.Kind), nameof(LateChargeResolved.Outcome),
            nameof(LateChargeResolved.Amount), nameof(LateChargeResolved.Currency), nameof(LateChargeResolved.Category), nameof(LateChargeResolved.AboveLimit),
        ],
        [typeof(CleaningTaskDeferred)] = [nameof(CleaningTaskDeferred.TaskId), nameof(CleaningTaskDeferred.RoomId)],
        [typeof(ServiceRequestCreated)] =
        [
            nameof(ServiceRequestCreated.RequestId), nameof(ServiceRequestCreated.StayId), nameof(ServiceRequestCreated.RoomId),
            nameof(ServiceRequestCreated.Category), nameof(ServiceRequestCreated.Channel), nameof(ServiceRequestCreated.Language),
        ],
        [typeof(ServiceRequestRouted)] =
        [
            nameof(ServiceRequestRouted.RequestId), nameof(ServiceRequestRouted.Department), nameof(ServiceRequestRouted.Category),
            nameof(ServiceRequestRouted.Priority), nameof(ServiceRequestRouted.RoomId), nameof(ServiceRequestRouted.StayId),
            nameof(ServiceRequestRouted.ReservationId), nameof(ServiceRequestRouted.ReservationLineIds), nameof(ServiceRequestRouted.RequestedFor),
        ],
        [typeof(ServiceRequestCompleted)] = [nameof(ServiceRequestCompleted.RequestId), nameof(ServiceRequestCompleted.DurationMinutes), nameof(ServiceRequestCompleted.WithinSla)],
        [typeof(ServiceRequestReopened)] = [nameof(ServiceRequestReopened.RequestId), nameof(ServiceRequestReopened.ReopenCount)],
        [typeof(ServiceRequestCancelled)] = [nameof(ServiceRequestCancelled.RequestId), nameof(ServiceRequestCancelled.Department), nameof(ServiceRequestCancelled.Category)],
        [typeof(SlaBreached)] = [nameof(SlaBreached.RequestId), nameof(SlaBreached.Category), nameof(SlaBreached.MinutesLate)],
        [typeof(RequestEscalated)] =
        [
            nameof(RequestEscalated.RequestId), nameof(RequestEscalated.Level), nameof(RequestEscalated.Department), nameof(RequestEscalated.Category),
            nameof(RequestEscalated.RoomId), nameof(RequestEscalated.NotifyPermission),
        ],
        [typeof(RoomPrivacyChanged)] = [nameof(RoomPrivacyChanged.RoomId), nameof(RoomPrivacyChanged.State), nameof(RoomPrivacyChanged.StayId)],
        [typeof(WelfareCheckDue)] = [nameof(WelfareCheckDue.RoomId), nameof(WelfareCheckDue.DoNotDisturbSince)],
        [typeof(OrderPlaced)] =
        [
            nameof(OrderPlaced.OrderId), nameof(OrderPlaced.StayId), nameof(OrderPlaced.RoomId), nameof(OrderPlaced.Total), nameof(OrderPlaced.Currency),
            nameof(OrderPlaced.Channel), nameof(OrderPlaced.BusinessDate),
        ],
        [typeof(OrderStatusChanged)] = [nameof(OrderStatusChanged.OrderId), nameof(OrderStatusChanged.StayId), nameof(OrderStatusChanged.Status)],
        [typeof(OrderDelivered)] =
        [
            nameof(OrderDelivered.OrderId), nameof(OrderDelivered.StayId), nameof(OrderDelivered.Total), nameof(OrderDelivered.Currency),
            nameof(OrderDelivered.ChargeToRoom), nameof(OrderDelivered.BusinessDate), nameof(OrderDelivered.RoomNumber), nameof(OrderDelivered.SourceRequestId),
        ],
        [typeof(OrderCancelled)] =
        [
            nameof(OrderCancelled.OrderId), nameof(OrderCancelled.StayId), nameof(OrderCancelled.UnbilledLoss), nameof(OrderCancelled.LossAmount),
            nameof(OrderCancelled.Currency), nameof(OrderCancelled.RoomNumber), nameof(OrderCancelled.AfterCharge),
        ],
        [typeof(StockLow)] = [nameof(StockLow.StockItemId), nameof(StockLow.Quantity), nameof(StockLow.Threshold)],

        // v0.4 (task 5.4a, ADR-0035): automation runs — ids, the trigger's type, status, depth, counts and the room; the rule's name
        // only in the summary.
        [typeof(RuleExecuted)] =
        [
            nameof(RuleExecuted.ExecutionId), nameof(RuleExecuted.RuleId), nameof(RuleExecuted.Version), nameof(RuleExecuted.TriggerEventType),
            nameof(RuleExecuted.Status), nameof(RuleExecuted.Depth), nameof(RuleExecuted.ActionsSucceeded), nameof(RuleExecuted.ActionsFailed), nameof(RuleExecuted.RoomId),
        ],
        [typeof(LoopPrevented)] =
        [
            nameof(LoopPrevented.ExecutionId), nameof(LoopPrevented.RuleId), nameof(LoopPrevented.Depth), nameof(LoopPrevented.Reason), nameof(LoopPrevented.RoomId),
        ],

        // v0.3 (task 4.6): the concierge — tool names, outcomes, codes, kinds and rooms; never a guest's words.
        [typeof(ToolExecuted)] = [nameof(ToolExecuted.InvocationId), nameof(ToolExecuted.StayId), nameof(ToolExecuted.RoomNumber), nameof(ToolExecuted.Tool), nameof(ToolExecuted.Outcome)],
        [typeof(ToolRejected)] = [nameof(ToolRejected.StayId), nameof(ToolRejected.RoomNumber), nameof(ToolRejected.Tool), nameof(ToolRejected.Code)],
        [typeof(LimitReached)] = [nameof(LimitReached.StayId), nameof(LimitReached.RoomNumber), nameof(LimitReached.Limit)],
        [typeof(EmergencyReported)] =
        [
            nameof(EmergencyReported.StayId), nameof(EmergencyReported.RoomId), nameof(EmergencyReported.RoomNumber), nameof(EmergencyReported.Kind), nameof(EmergencyReported.Language),
        ],
        [typeof(RecoveryCaseOpened)] =
        [
            nameof(RecoveryCaseOpened.CaseId), nameof(RecoveryCaseOpened.StayId), nameof(RecoveryCaseOpened.RoomId), nameof(RecoveryCaseOpened.RoomNumber),
            nameof(RecoveryCaseOpened.RiskScore), nameof(RecoveryCaseOpened.Signals),
        ],
        [typeof(RecoveryCaseResolved)] = [nameof(RecoveryCaseResolved.CaseId), nameof(RecoveryCaseResolved.StayId), nameof(RecoveryCaseResolved.RoomNumber), nameof(RecoveryCaseResolved.Actions)],
        [typeof(OrderApprovalRequested)] =
        [
            nameof(OrderApprovalRequested.InvocationId), nameof(OrderApprovalRequested.StayId), nameof(OrderApprovalRequested.RoomNumber), nameof(OrderApprovalRequested.Total),
            nameof(OrderApprovalRequested.Currency),
        ],
    };

    /// <summary>Fields deliberately left out of the timeline: guest identifiers and staff free text.</summary>
    public static readonly IReadOnlyDictionary<Type, string[]> Excluded = new Dictionary<Type, string[]>
    {
        [typeof(ReservationCreated)] = [nameof(ReservationCreated.GuestId)],
        [typeof(StayCheckedIn)] = [nameof(StayCheckedIn.GuestIds)],
        [typeof(StayRoomMoved)] = [nameof(StayRoomMoved.Reason)],
        [typeof(EntryReversed)] = [nameof(EntryReversed.Reason)],
        [typeof(RoomOperationalStatusChanged)] = [nameof(RoomOperationalStatusChanged.Reason)],

        // v0.2 (task 3.12): a guest's own words, a kitchen's or manager's reason, a housekeeper's note.
        [typeof(CleaningTaskDeferred)] = [nameof(CleaningTaskDeferred.Reason)],
        [typeof(ServiceRequestRouted)] = [nameof(ServiceRequestRouted.Description)],
        [typeof(OrderStatusChanged)] = [nameof(OrderStatusChanged.Reason)],
        [typeof(OrderCancelled)] = [nameof(OrderCancelled.Reason), nameof(OrderCancelled.Note)],

        // A stock item's name is text staff typed: kept out of the payload like every name; the summary shows it.
        [typeof(StockLow)] = [nameof(StockLow.Name)],

        // A rule's name is a manager's label: the summary shows it, the payload does not (like a stock item's name).
        [typeof(RuleExecuted)] = [nameof(RuleExecuted.RuleName)],
        [typeof(LoopPrevented)] = [nameof(LoopPrevented.RuleName)],
    };

    /// <summary>The event as JSON with only its allowed fields; an event without an entry yields <c>{}</c>.</summary>
    public static string Serialize<TEvent>(TEvent integrationEvent)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var filtered = new JsonObject();
        if (Allowed.TryGetValue(integrationEvent.GetType(), out var fields)
            && JsonSerializer.SerializeToNode(integrationEvent, integrationEvent.GetType(), _json) is JsonObject full)
        {
            foreach (var field in fields)
            {
                var name = JsonNamingPolicy.CamelCase.ConvertName(field);
                if (full.TryGetPropertyValue(name, out var value))
                {
                    filtered[name] = value?.DeepClone();
                }
            }
        }

        return filtered.ToJsonString(_json);
    }
}

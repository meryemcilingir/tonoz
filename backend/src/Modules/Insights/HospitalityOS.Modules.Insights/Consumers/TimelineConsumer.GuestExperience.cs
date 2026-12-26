using System.Globalization;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Insights.Features.Timeline;

namespace HospitalityOS.Modules.Insights.Consumers;

/// <summary>
/// The v0.2 TL events on the Ops Timeline (task 3.12, domain-events.md): guest requests, their SLA and escalations, room
/// privacy and welfare checks, room service, late charges and deferred cleaning. Arguments are room numbers, enum names,
/// counts and amounts — never a guest's text, a staff reason or a guest identifier (<see cref="TimelinePayload"/>).
/// </summary>
internal sealed partial class TimelineConsumer :
    IIntegrationEventHandler<LateChargeRecorded>,
    IIntegrationEventHandler<LateChargeResolved>,
    IIntegrationEventHandler<CleaningTaskDeferred>,
    IIntegrationEventHandler<ServiceRequestCreated>,
    IIntegrationEventHandler<ServiceRequestRouted>,
    IIntegrationEventHandler<ServiceRequestCompleted>,
    IIntegrationEventHandler<ServiceRequestReopened>,
    IIntegrationEventHandler<ServiceRequestCancelled>,
    IIntegrationEventHandler<SlaBreached>,
    IIntegrationEventHandler<RequestEscalated>,
    IIntegrationEventHandler<RoomPrivacyChanged>,
    IIntegrationEventHandler<WelfareCheckDue>,
    IIntegrationEventHandler<OrderPlaced>,
    IIntegrationEventHandler<OrderStatusChanged>,
    IIntegrationEventHandler<OrderDelivered>,
    IIntegrationEventHandler<OrderCancelled>,
    IIntegrationEventHandler<StockLow>
{
    public Task HandleAsync(LateChargeRecorded integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var args = WithRoom(integrationEvent.RoomNumber, Money(integrationEvent.Amount, integrationEvent.Currency));
        args["kind"] = integrationEvent.Kind;
        args["category"] = integrationEvent.Category;
        return Recorder.RecordAsync(integrationEvent, context, null, args, cancellationToken);
    }

    public Task HandleAsync(LateChargeResolved integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var args = Money(integrationEvent.Amount, integrationEvent.Currency);
        args["kind"] = integrationEvent.Kind;
        args["outcome"] = integrationEvent.Outcome;
        return Recorder.RecordAsync(integrationEvent, context, null, args, cancellationToken);
    }

    public Task HandleAsync(CleaningTaskDeferred integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, _none, cancellationToken);

    public Task HandleAsync(ServiceRequestCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["requestCategory"] = integrationEvent.Category,
            ["channel"] = integrationEvent.Channel,
        }, cancellationToken);

    public Task HandleAsync(ServiceRequestRouted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["requestCategory"] = integrationEvent.Category,
            ["department"] = integrationEvent.Department,
            ["priority"] = integrationEvent.Priority,
        }, cancellationToken);

    public Task HandleAsync(ServiceRequestCompleted integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>
        {
            ["minutes"] = integrationEvent.DurationMinutes.ToString(CultureInfo.InvariantCulture),
            ["withinSla"] = integrationEvent.WithinSla ? "true" : "false",
        }, cancellationToken);

    public Task HandleAsync(ServiceRequestReopened integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, null, new Dictionary<string, string> { ["count"] = integrationEvent.ReopenCount.ToString(CultureInfo.InvariantCulture) }, cancellationToken);

    public Task HandleAsync(ServiceRequestCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>
        {
            ["requestCategory"] = integrationEvent.Category,
            ["department"] = integrationEvent.Department,
        }, cancellationToken);

    public Task HandleAsync(SlaBreached integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>
        {
            ["requestCategory"] = integrationEvent.Category,
            ["minutes"] = integrationEvent.MinutesLate.ToString(CultureInfo.InvariantCulture),
        }, cancellationToken);

    public Task HandleAsync(RequestEscalated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string>
        {
            ["level"] = integrationEvent.Level.ToString(CultureInfo.InvariantCulture),
            ["department"] = integrationEvent.Department,
            ["requestCategory"] = integrationEvent.Category,
        }, cancellationToken);

    public Task HandleAsync(RoomPrivacyChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["privacy"] = integrationEvent.State }, cancellationToken);

    public Task HandleAsync(WelfareCheckDue integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, new Dictionary<string, string> { ["since"] = TimelineRecorder.Date(integrationEvent.DoNotDisturbSince) }, cancellationToken);

    public Task HandleAsync(OrderPlaced integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var args = Money(integrationEvent.Total, integrationEvent.Currency);
        args["channel"] = integrationEvent.Channel;
        return Recorder.RecordAsync(integrationEvent, context, integrationEvent.RoomId, args, cancellationToken);
    }

    public Task HandleAsync(OrderStatusChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, null, new Dictionary<string, string> { ["status"] = integrationEvent.Status }, cancellationToken);

    public Task HandleAsync(OrderDelivered integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return Recorder.RecordAsync(integrationEvent, context, null, WithRoom(integrationEvent.RoomNumber, Money(integrationEvent.Total, integrationEvent.Currency)), cancellationToken);
    }

    public Task HandleAsync(OrderCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        var args = WithRoom(integrationEvent.RoomNumber, Money(integrationEvent.LossAmount, integrationEvent.Currency));
        args["unbilledLoss"] = integrationEvent.UnbilledLoss ? "true" : "false";
        args["afterCharge"] = integrationEvent.AfterCharge ? "true" : "false";
        return Recorder.RecordAsync(integrationEvent, context, null, args, cancellationToken);
    }

    public Task HandleAsync(StockLow integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) =>
        Recorder.RecordAsync(integrationEvent, context, null, new Dictionary<string, string>
        {
            ["name"] = integrationEvent.Name,
            ["quantity"] = integrationEvent.Quantity.ToString(CultureInfo.InvariantCulture),
            ["threshold"] = integrationEvent.Threshold.ToString(CultureInfo.InvariantCulture),
        }, cancellationToken);

    /// <summary>Events that carry the room number itself (the room may be gone from the board, e.g. after check-out).</summary>
    private static Dictionary<string, string> WithRoom(string? roomNumber, Dictionary<string, string> args)
    {
        if (!string.IsNullOrEmpty(roomNumber))
        {
            args["room"] = roomNumber;
        }

        return args;
    }
}

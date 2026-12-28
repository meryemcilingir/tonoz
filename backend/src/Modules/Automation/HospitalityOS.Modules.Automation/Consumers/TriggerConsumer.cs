using System.Text.Json;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Engine;
using HospitalityOS.Modules.Dining.Contracts.IntegrationEvents;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Housekeeping.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Maintenance.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;

namespace HospitalityOS.Modules.Automation.Consumers;

/// <summary>
/// The triggers of the catalog (AU1): every automatable event, deduplicated by the inbox (E2), goes to the engine as the
/// JSON the outbox stored — the same shape the Ops Timeline keeps for the dry-run. A test checks this list against the catalog.
/// </summary>
internal sealed class TriggerConsumer(AutomationEngine engine)
    : IIntegrationEventHandler<StayCheckedIn>,
      IIntegrationEventHandler<StayCheckedOut>,
      IIntegrationEventHandler<StayExtended>,
      IIntegrationEventHandler<ReservationCreated>,
      IIntegrationEventHandler<InventoryConflictDetected>,
      IIntegrationEventHandler<CleaningTaskCreated>,
      IIntegrationEventHandler<WorkOrderCreated>,
      IIntegrationEventHandler<RoomOperationalStatusChanged>,
      IIntegrationEventHandler<ServiceRequestCreated>,
      IIntegrationEventHandler<SlaBreached>,
      IIntegrationEventHandler<RequestEscalated>,
      IIntegrationEventHandler<RoomPrivacyChanged>,
      IIntegrationEventHandler<RecoveryCaseOpened>,
      IIntegrationEventHandler<StockLow>,
      IIntegrationEventHandler<OrderCancelled>
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public Task HandleAsync(StayCheckedIn integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(StayCheckedOut integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(StayExtended integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(ReservationCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(InventoryConflictDetected integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(CleaningTaskCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(WorkOrderCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(RoomOperationalStatusChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(ServiceRequestCreated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(SlaBreached integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(RequestEscalated integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(RoomPrivacyChanged integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(RecoveryCaseOpened integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(StockLow integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    public Task HandleAsync(OrderCancelled integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken) => RunAsync(integrationEvent, context, cancellationToken);

    private Task RunAsync<TEvent>(TEvent integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
        where TEvent : class, IIntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(context);
        var trigger = TriggerCatalog.Find(TEvent.EventType) ?? throw new InvalidOperationException($"{TEvent.EventType} is consumed but not in the trigger catalog.");
        var payload = JsonSerializer.SerializeToElement(integrationEvent, _json);
        return engine.RunAsync(trigger, payload, context, cancellationToken);
    }
}

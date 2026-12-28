using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Consumers;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>Task 5.2: the trigger consumer handles exactly the catalog's triggers (AU1), and each is a real event type.</summary>
public sealed class ConsumerCatalogTests
{
    [Fact]
    public void AU1_the_consumer_subscribes_to_exactly_the_triggers_of_the_catalog()
    {
        var consumed = typeof(TriggerConsumer).GetInterfaces()
            .Where(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>))
            .Select(contract => (string)contract.GenericTypeArguments[0].GetProperty(nameof(IIntegrationEvent.EventType))!.GetValue(null)!)
            .Order(StringComparer.Ordinal);
        Assert.Equal(TriggerCatalog.All.Select(trigger => trigger.EventType).Order(StringComparer.Ordinal), consumed);
    }
}

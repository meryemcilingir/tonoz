using System.Text.Json;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Tests;

/// <summary>Task 5.1: the catalogs are consistent — typed fields, known permissions, payload readers.</summary>
public sealed class CatalogTests
{
    private static readonly string[] _automationEvents = ["automation.rule-executed", "automation.loop-prevented"];

    [Fact]
    public void Every_trigger_is_unique_and_its_fields_are_typed()
    {
        Assert.Equal(TriggerCatalog.All.Count, TriggerCatalog.All.Select(trigger => trigger.EventType).Distinct().Count());
        foreach (var trigger in TriggerCatalog.All)
        {
            Assert.DoesNotContain(trigger.EventType, _automationEvents); // AU2
            Assert.Equal(trigger.Fields.Count, trigger.Fields.Select(field => field.Name).Distinct().Count());
            foreach (var field in trigger.Fields)
            {
                Assert.Equal(field.Type == FieldType.Enum, field.Values is { Count: > 0 });
                Assert.Equal(field.Source == FieldSource.Enrichment, field.Read is null);
                Assert.True(field.Source != FieldSource.Enrichment || !field.InTimeline, $"{trigger.EventType}.{field.Name}: enrichment is never stored");
            }
        }
    }

    [Fact]
    public void Every_action_needs_a_real_permission_and_has_typed_parameters()
    {
        foreach (var action in ActionCatalog.All)
        {
            Assert.Contains(action.Permission, Permissions.All);
            Assert.All(action.Parameters, parameter => Assert.Equal(parameter.Type == FieldType.Enum, parameter.Values is { Count: > 0 }));
        }

        Assert.All(ActionCatalog.Audiences.Values, permission => Assert.Contains(permission, Permissions.All));
    }

    [Fact]
    public void Payload_and_derived_fields_are_read_from_the_events_json()
    {
        var checkIn = TriggerCatalog.Find("frontdesk.stay-checked-in")!;
        using var payload = JsonDocument.Parse("""{"stayId":"0194a1b2-0000-7000-8000-000000000001","roomId":"0194a1b2-0000-7000-8000-000000000002","vip":true,"isWalkIn":false,"businessDate":"2026-12-28","expectedDeparture":"2027-01-02"}""");
        var values = checkIn.ReadValues(payload.RootElement);
        Assert.Equal(true, values["vip"]);
        Assert.Equal(false, values["isWalkIn"]);
        Assert.Equal(5m, values["nights"]);
        Assert.Equal(Guid.Parse("0194a1b2-0000-7000-8000-000000000002"), TriggerDefinition.Id(payload.RootElement, checkIn.RoomPath));
        Assert.Equal(Subjects.Room | Subjects.Stay, checkIn.Provides);

        var oos = TriggerCatalog.Find("maintenance.room-operational-status-changed")!;
        using var open = JsonDocument.Parse("""{"state":"OutOfService","to":null}""");
        Assert.Equal(true, oos.ReadValues(open.RootElement)["openEnded"]);
        using var timeline = JsonDocument.Parse("""{"state":"OutOfOrder"}"""); // the timeline keeps only allowed fields
        Assert.Equal(true, oos.ReadValues(timeline.RootElement)["openEnded"]);
        Assert.Equal("OutOfOrder", oos.ReadValues(timeline.RootElement)["state"]);
    }
}

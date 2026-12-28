using System.Reflection;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.Modules.Automation.Contracts.IntegrationEvents;
using HospitalityOS.Modules.FrontDesk.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Insights.Consumers;
using HospitalityOS.Modules.Insights.Features.Timeline;
using HospitalityOS.Modules.Reservations.Contracts.IntegrationEvents;

namespace HospitalityOS.Modules.Insights.Tests;

/// <summary>
/// The timeline holds no personal data (insights.md §2, owner 2026-12-14): the payload is an allow-list per TL event, and
/// every event field must be classified as allowed or excluded, so a new field cannot slip in unreviewed.
/// </summary>
public sealed class TimelinePayloadTests
{
    private static readonly string[] _personalDataHints = ["guest", "name", "email", "phone", "address", "note", "comment"];

    // Fields called "reason" that are a fixed set of codes, not free text.
    // Reasons that are codes, not people's words: an inventory conflict's kind; an automation stop (Cycle/Depth, task 5.4a).
    private static readonly HashSet<(Type, string)> _reasonCodes =
        [(typeof(InventoryConflictDetected), nameof(InventoryConflictDetected.Reason)), (typeof(LoopPrevented), nameof(LoopPrevented.Reason))];

    public static TheoryData<string> TimelineEvents() => [.. HandledEvents().Select(type => type.Name)];

    [Fact]
    public void Every_TL_event_the_timeline_consumes_has_a_payload_allow_list()
    {
        Assert.Equal(HandledEvents().OrderBy(type => type.Name), TimelinePayload.Allowed.Keys.OrderBy(type => type.Name));
        Assert.All(TimelinePayload.Excluded.Keys, type => Assert.Contains(type, HandledEvents()));
    }

    [Theory]
    [MemberData(nameof(TimelineEvents))]
    public void Every_field_of_a_TL_event_is_either_allowed_or_excluded(string eventName)
    {
        var eventType = Event(eventName);
        var properties = eventType.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).Order().ToList();
        var allowed = TimelinePayload.Allowed[eventType];
        var excluded = TimelinePayload.Excluded.GetValueOrDefault(eventType, []);

        Assert.Empty(allowed.Intersect(excluded));
        Assert.Equal(properties, allowed.Concat(excluded).Order().ToList());
    }

    [Theory]
    [MemberData(nameof(TimelineEvents))]
    public void No_allowed_field_is_a_guest_identifier_or_free_text(string eventName)
    {
        var eventType = Event(eventName);
        foreach (var field in TimelinePayload.Allowed[eventType])
        {
            Assert.DoesNotContain(_personalDataHints, hint => field.Contains(hint, StringComparison.OrdinalIgnoreCase));
            if (field.Contains("reason", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Contains((eventType, field), _reasonCodes);
            }
        }
    }

    [Fact]
    public void Serialize_keeps_allowed_fields_and_drops_guest_ids_and_free_text()
    {
        var guest = Guid.NewGuid();
        var room = Guid.NewGuid();
        var checkedIn = Parse(TimelinePayload.Serialize(new StayCheckedIn(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), room, [guest], true, new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 16), false)));
        var moved = Parse(TimelinePayload.Serialize(new StayRoomMoved(Guid.NewGuid(), Guid.NewGuid(), room, new DateOnly(2026, 12, 14), "Mr Smith complained about noise")));

        Assert.Equal(room, checkedIn.GetProperty("roomId").GetGuid());
        Assert.True(checkedIn.GetProperty("vip").GetBoolean());
        Assert.False(checkedIn.TryGetProperty("guestIds", out _));
        Assert.DoesNotContain(guest.ToString(), checkedIn.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(room, moved.GetProperty("toRoomId").GetGuid());
        Assert.False(moved.TryGetProperty("reason", out _));
        Assert.DoesNotContain("Smith", moved.GetRawText(), StringComparison.Ordinal);
    }

    private static Type Event(string name) => HandledEvents().Single(type => type.Name == name);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static List<Type> HandledEvents() =>
        [.. typeof(TimelineConsumer).GetInterfaces()
            .Where(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IIntegrationEventHandler<>))
            .Select(type => type.GetGenericArguments()[0])];
}

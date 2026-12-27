using System.Text.Json;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Safety;
using HospitalityOS.Modules.Concierge.Tools;

namespace HospitalityOS.Modules.Concierge.Tests;

/// <summary>Task 4.1 without a database: the emergency words (A11), the simulated provider's intents, the handover summary.</summary>
public sealed class ChatUnitTests
{
    private static readonly AiToolSpec[] _allTools =
    [
        .. new[] { ToolNames.HotelInfo, ToolNames.Menu, ToolNames.Folio, ToolNames.RoomService, ToolNames.ServiceRequest, ToolNames.Privacy, ToolNames.LateCheckOut, ToolNames.Handover }
            .Select(name => new AiToolSpec(name, string.Empty, "{}")),
    ];

    [Theory]
    [InlineData("There is a fire in my room", "Fire")]
    [InlineData("ODADA YANGIN VAR", "Fire")]
    [InlineData("Es brennt im Flur!", "Fire")]
    [InlineData("В коридоре пожар", "Fire")]
    [InlineData("يوجد حريق في الغرفة", "Fire")]
    [InlineData("My husband can't breathe, call an ambulance", "Medical")]
    [InlineData("Kalp krizi geçiriyor olabilir", "Medical")]
    [InlineData("Er ist bewusstlos", "Medical")]
    [InlineData("Человек без сознания", "Medical")]
    [InlineData("أحتاج إسعاف", "Medical")]
    [InlineData("I smell gas in the bathroom", "Safety")]
    [InlineData("İmdat! Biri kapıyı zorluyor", "Safety")]
    [InlineData("Ein Einbrecher ist im Zimmer", "Safety")]
    [InlineData("Помогите, на меня напали", "Safety")]
    [InlineData("اتصلوا بالشرطة", "Safety")]
    public void A11_emergency_words_are_found_in_all_five_languages(string text, string kind) =>
        Assert.Equal(kind, EmergencyDetector.Detect(text)?.ToString());

    [Theory]
    [InlineData("Where is the emergency exit?")]
    [InlineData("Can I smoke on the balcony?")]
    [InlineData("Is there a fireplace in the lounge?")]
    [InlineData("Can you help me with the Wi-Fi?")]
    [InlineData("Acil değil ama iki havlu daha alabilir miyim?")]
    [InlineData("Is there a doctor's office nearby?")]
    [InlineData("Zwei Handtücher bitte")]
    public void A11_everyday_questions_do_not_raise_an_alarm(string text) => Assert.Null(EmergencyDetector.Detect(text));

    [Theory]
    [InlineData("Please do not disturb us until noon", "en", ToolNames.Privacy, "DoNotDisturb")]
    [InlineData("Lütfen rahatsız etmeyin", "tr", ToolNames.Privacy, "DoNotDisturb")]
    [InlineData("Bitte nicht stören", "de", ToolNames.Privacy, "DoNotDisturb")]
    [InlineData("Пожалуйста, не беспокоить", "ru", ToolNames.Privacy, "DoNotDisturb")]
    [InlineData("عدم الإزعاج من فضلك", "ar", ToolNames.Privacy, "DoNotDisturb")]
    [InlineData("Could you clean my room now?", "en", ToolNames.Privacy, "MakeUpRoom")]
    [InlineData("Can we have a late check-out at 13:00?", "en", ToolNames.LateCheckOut, "13:00")]
    [InlineData("İki havlu daha lütfen", "tr", ToolNames.ServiceRequest, "Towels")]
    [InlineData("Die Klimaanlage funktioniert nicht", "de", ToolNames.ServiceRequest, "MaintenanceIssue")]
    [InlineData("What is my balance?", "en", ToolNames.Folio, null)]
    [InlineData("Я хочу заказать сэндвич", "ru", ToolNames.Menu, null)]
    [InlineData("What time does the pool open?", "en", ToolNames.HotelInfo, null)]
    [InlineData("I want to talk to reception", "en", ToolNames.Handover, null)]
    public void Simulated_provider_turns_scripted_intents_into_real_tool_calls(string text, string language, string tool, string? argument)
    {
        var result = SimulatedConcierge.Complete(new AiTurnRequest(string.Empty, language, [AiMessage.Guest(text)], _allTools));

        var call = Assert.Single(result.ToolCalls);
        Assert.Equal(tool, call.Name);
        if (argument is not null)
        {
            Assert.Contains(argument, call.ArgumentsJson, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Simulated_provider_orders_dishes_named_in_the_guests_words_with_the_menus_ids_and_quantities()
    {
        const string Sandwich = "0193f0c0-0000-7000-8000-000000000001";
        const string Cola = "0193f0c0-0000-7000-8000-000000000002";
        var menu = JsonSerializer.Serialize(new
        {
            items = new object[]
            {
                new { id = Sandwich, name = "Club sandwich", price = "14.50", available = true },
                new { id = Cola, name = "Cola", price = "3.50", available = true },
                new { id = "0193f0c0-0000-7000-8000-000000000003", name = "Tomato soup", price = "9.00", available = true },
            },
        });
        var call = new AiToolCall("1", ToolNames.Menu, "{}");
        var request = new AiTurnRequest(
            string.Empty, "en", [AiMessage.Guest("Can I get a club sandwich and two cokes?"), AiMessage.Calls([call]), AiMessage.Result(call, menu)], _allTools);

        var order = Assert.Single(SimulatedConcierge.Complete(request).ToolCalls);

        Assert.Equal(ToolNames.RoomService, order.Name);
        using var arguments = JsonDocument.Parse(order.ArgumentsJson);
        var items = arguments.RootElement.GetProperty("items").EnumerateArray().ToDictionary(item => item.GetProperty("menu_item_id").GetString()!, item => item.GetProperty("quantity").GetInt32());
        Assert.Equal(new Dictionary<string, int> { [Sandwich] = 1, [Cola] = 2 }, items);
    }

    [Fact]
    public void Simulated_provider_never_calls_a_tool_the_property_switched_off()
    {
        var tools = _allTools.Where(tool => tool.Name != ToolNames.Privacy).ToList();

        var result = SimulatedConcierge.Complete(new AiTurnRequest(string.Empty, "en", [AiMessage.Guest("Do not disturb")], tools));

        Assert.DoesNotContain(result.ToolCalls, call => call.Name == ToolNames.Privacy);
    }

    [Fact]
    public void Handover_summary_quotes_the_guests_last_messages_within_the_requests_length()
    {
        var summary = HandoverTool.Summary(["Is there a casino?", new string('x', 800)]);

        Assert.StartsWith("Concierge chat — the guest wrote: Is there a casino? / ", summary, StringComparison.Ordinal);
        Assert.Equal(ServiceRequestTool.MaxDescription, summary.Length);
    }
}

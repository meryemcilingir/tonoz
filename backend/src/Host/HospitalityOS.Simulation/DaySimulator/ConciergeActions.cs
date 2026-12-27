using System.Text.Json;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// What a guest does in the concierge chat (task 4.8, ADR-0033), through the real guest endpoints: allow AI processing,
/// write a message, and tap Confirm on the concierge's last suggestion of a kind — the one way anything happens (A3).
/// </summary>
internal static class ConciergeActions
{
    /// <summary>The guest's AiProcessing decision on the Privacy page (opt-in; A13).</summary>
    public static async Task<string> GuestConsentAsync(ScenarioContext context, string guest, bool granted, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is null)
        {
            return "skipped: no guest";
        }

        var set = await context.PutAsync(guest, "/api/guest/consents", new { type = "AiProcessing", granted }, cancellationToken);
        return ScenarioContext.Outcome(set);
    }

    /// <summary>A chat message; the outcome is the reply's kind and the suggestion it made, if any.</summary>
    public static async Task<string> ChatAsync(ScenarioContext context, string guest, string text, string language, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is null)
        {
            return "skipped: no guest";
        }

        var sent = await context.PostAsync(guest, "/api/guest/concierge/messages", new { text, language }, null, cancellationToken);
        if (!sent.IsSuccess)
        {
            return ScenarioContext.Outcome(sent);
        }

        if (sent.Body.GetProperty("consentRequired").GetBoolean())
        {
            return $"{ScenarioContext.Outcome(sent)} consent card shown, nothing sent";
        }

        var reply = sent.Body.GetProperty("messages").EnumerateArray().Last(message => message.GetProperty("role").GetString() == "Assistant");
        var proposal = Pending(sent.Body).LastOrDefault();
        return proposal.ValueKind == JsonValueKind.Object
            ? $"{ScenarioContext.Outcome(sent)} {reply.GetProperty("kind").GetString()} + {proposal.GetProperty("tool").GetString()}"
            : $"{ScenarioContext.Outcome(sent)} {reply.GetProperty("kind").GetString()}";
    }

    /// <summary>
    /// The chat order of the step: "a {first available dish} and two colas" — the dish from the guest's menu, so every
    /// demo hotel's menu works; the concierge looks it up and proposes it with the menu's prices.
    /// </summary>
    public static async Task<string> ChatOrderAsync(ScenarioContext context, string guest, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is null)
        {
            return "skipped: no guest";
        }

        var menu = await context.GetAsync(guest, "/api/guest/dining/menu?language=en", cancellationToken);
        var dish = menu.IsSuccess
            ? menu.Body.GetProperty("outlets").EnumerateArray()
                .SelectMany(outlet => outlet.GetProperty("sections").EnumerateArray())
                .SelectMany(section => section.GetProperty("items").EnumerateArray())
                .Where(item => item.GetProperty("available").GetBoolean() && item.GetProperty("name").GetString() != "Cola")
                .Select(item => item.GetProperty("name").GetString()!)
                .Order(StringComparer.Ordinal)
                .FirstOrDefault()
            : null;
        return dish is null
            ? "skipped: no menu"
            : await ChatAsync(context, guest, $"Can I get a {dish.ToLowerInvariant()} and two colas, please?", "en", cancellationToken);
    }

    /// <summary>
    /// Taps Confirm on the guest's pending suggestion of <paramref name="tool"/>; an order's id is noted as
    /// <paramref name="note"/> for the kitchen's steps.
    /// </summary>
    public static async Task<string> ConfirmAsync(ScenarioContext context, string guest, string tool, string? note, string stepKey, CancellationToken cancellationToken)
    {
        if (await context.GuestStayAsync(guest, cancellationToken) is null)
        {
            return "skipped: no guest";
        }

        var chat = await context.GetAsync(guest, "/api/guest/concierge", cancellationToken);
        var proposal = chat.IsSuccess ? Pending(chat.Body).LastOrDefault(candidate => candidate.GetProperty("tool").GetString() == tool) : default;
        if (proposal.ValueKind != JsonValueKind.Object)
        {
            return "skipped: nothing to confirm";
        }

        var id = proposal.GetProperty("id").GetGuid();
        var confirmed = await context.PostAsync(guest, $"/api/guest/concierge/tool-invocations/{id}/confirmation", new { }, stepKey, cancellationToken);
        if (!confirmed.IsSuccess)
        {
            return ScenarioContext.Outcome(confirmed);
        }

        var done = confirmed.Body.GetProperty("proposals").EnumerateArray().Single(candidate => candidate.GetProperty("id").GetGuid() == id);
        if (note is not null && done.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object && result.TryGetProperty("orderId", out var order))
        {
            context.Note(note, order.GetGuid());
        }

        return $"{ScenarioContext.Outcome(confirmed)} {done.GetProperty("status").GetString()}";
    }

    private static IEnumerable<JsonElement> Pending(JsonElement conversation) =>
        conversation.GetProperty("proposals").EnumerateArray().Where(proposal => proposal.GetProperty("status").GetString() == "Proposed");
}

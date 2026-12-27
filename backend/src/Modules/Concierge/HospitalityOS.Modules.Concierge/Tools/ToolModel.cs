using System.Text.Json;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Domain;

namespace HospitalityOS.Modules.Concierge.Tools;

/// <summary>
/// Who the concierge acts for — always from the guest's session and the server (A1): tenant, property, stay and room never
/// come from a model's arguments. <paramref name="Currency"/> is the property's; <paramref name="StaffLanguage"/> its default language;
/// <paramref name="RecentGuestMessages"/> the guest's own last words (the handover's summary), oldest first.
/// </summary>
internal sealed record ToolSession(
    TenantId TenantId,
    PropertyId PropertyId,
    Guid StayId,
    Guid RoomId,
    string? RoomNumber,
    Guid ConversationId,
    string Language,
    string StaffLanguage,
    string Currency,
    string TimeZoneId,
    IReadOnlyList<string> RecentGuestMessages)
{
    /// <summary>The guest's own name, e-mail and phone (Guests): redacted from anything the provider sees (A6, task 4.3).</summary>
    public IReadOnlyList<string> RedactionTerms { get; init; } = [];

    /// <summary>The placeholders of this turn's guest message: a model's argument such as "[EMAIL_1]" is restored before it is stored.</summary>
    public RedactedText? Redaction { get; init; }

    /// <summary>A model's text argument with this turn's placeholders put back (staff read what the guest wrote).</summary>
    public string Restore(string text) => Redaction?.Restore(text) ?? text;
}

/// <summary>
/// A tool the provider may call (ai-concierge.md §3, A2): a name, what it is for, the JSON schema of its business arguments,
/// whether it has a side effect (then it is only ever proposed — A3) and the guest capability the same action needs in the
/// guest app (the same authorization as the UI).
/// </summary>
internal interface IConciergeTool
{
    AiToolSpec Spec { get; }

    string Capability { get; }

    bool HasSideEffect { get; }
}

/// <summary>A read-only tool: runs at once, its result goes back to the provider as quoted data.</summary>
internal interface IReadOnlyConciergeTool : IConciergeTool
{
    Task<Result<ToolOutput>> RunAsync(JsonElement arguments, ToolSession session, CancellationToken cancellationToken);
}

/// <summary>
/// A tool with a side effect (A3): <see cref="ProposeAsync"/> checks the arguments and computes what the guest is asked to
/// confirm (server prices, room); nothing changes until <see cref="ExecuteAsync"/> runs after the guest's confirmation, in
/// its own scope under the invocation's idempotency key (A4).
/// </summary>
internal interface IActionConciergeTool : IConciergeTool
{
    Task<Result<ToolProposal>> ProposeAsync(JsonElement arguments, ToolSession session, CancellationToken cancellationToken);

    Task<Result<ToolExecution>> ExecuteAsync(ToolInvocation invocation, ToolSession session, CancellationToken cancellationToken);
}

/// <summary>
/// A read-only tool's result: <paramref name="Json"/> for the provider (quoted data), <paramref name="Grounded"/> when it found
/// something to answer from (A10), and the checked arguments that are logged (A7).
/// </summary>
internal sealed record ToolOutput(string Json, bool Grounded, string Arguments);

/// <summary>A proposal: the checked arguments and the server-computed card (JSON) the guest confirms.</summary>
internal sealed record ToolProposal(string Arguments, string Details);

/// <summary>An execution's outcome (JSON for the log and the provider's reply), never personal data.</summary>
internal sealed record ToolExecution(string Result);

/// <summary>Why a tool call was refused before it ran or became a proposal (A7: logged with the call).</summary>
internal static class ToolErrors
{
    public static readonly Error UnknownTool = Error.BusinessRule("concierge.unknown_tool", "The assistant asked for something it cannot do.");

    public static readonly Error ToolNotAllowed = Error.BusinessRule("concierge.tool_not_allowed", "The hotel does not offer this in the chat.");

    public static readonly Error InvalidArguments = Error.Validation("concierge.invalid_arguments", "The assistant's request was not understood.");

    public static readonly Error NothingMatched = Error.BusinessRule("concierge.nothing_matched", "Nothing on the menu matched.");

    public static readonly Error GuestAccessEnded = Error.Unauthorized("guest.access_ended", "Your guest access has ended.");
}

/// <summary>Reading a provider's untrusted arguments (strict: unknown or wrongly typed values fail).</summary>
internal static class ToolArguments
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public static string? String(JsonElement arguments, string name, int maxLength)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString()!.Trim();
        return text.Length == 0 ? null : text.Length > maxLength ? text[..maxLength] : text;
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
}

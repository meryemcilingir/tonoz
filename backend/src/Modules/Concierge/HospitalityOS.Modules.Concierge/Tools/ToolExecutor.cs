using System.Text.Json;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Domain;

namespace HospitalityOS.Modules.Concierge.Tools;

/// <summary>
/// Every registered tool by name (A2). A property's allowlist is all of them minus the ones its settings switch off; the
/// provider is only ever told about allowed tools, and a call to any other name is rejected.
/// </summary>
internal sealed class ToolRegistry(IEnumerable<IConciergeTool> tools)
{
    private readonly IReadOnlyDictionary<string, IConciergeTool> _tools = tools.ToDictionary(tool => tool.Spec.Name, StringComparer.Ordinal);

    public IReadOnlyCollection<IConciergeTool> All => [.. _tools.Values];

    public IReadOnlyList<IConciergeTool> Allowed(ConciergeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return [.. _tools.Values.Where(tool => !settings.DisabledTools.Contains(tool.Spec.Name, StringComparer.Ordinal)).OrderBy(tool => tool.Spec.Name, StringComparer.Ordinal)];
    }

    public IConciergeTool? Find(string name) => _tools.GetValueOrDefault(name);
}

/// <summary>What became of one tool call of the provider: the invocation to store, and the JSON the provider sees as the result.</summary>
internal sealed record ToolCallOutcome(ToolInvocation Invocation, string ResultForProvider, bool Grounded);

/// <summary>
/// Runs a provider's tool call (ai-concierge.md §3–4) with the identifiers of the guest's session (A1): the name must be on
/// the property's allowlist (A2), the arguments are parsed strictly and checked by the tool, a read-only tool runs at once,
/// a tool with a side effect only becomes a <b>proposal</b> the guest has to confirm (A3). Nothing a model writes can set a
/// tenant, property, stay or room: those come from <see cref="ToolSession"/>. Every call is recorded (A7).
/// </summary>
internal sealed class ToolExecutor(ToolRegistry registry, IClock clock)
{
    public async Task<ToolCallOutcome> HandleAsync(AiToolCall call, Conversation conversation, ToolSession session, ConciergeSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(conversation);
        ArgumentNullException.ThrowIfNull(session);
        var tool = registry.Find(call.Name);
        if (tool is null)
        {
            return Rejected(conversation, call, ToolErrors.UnknownTool);
        }

        if (!registry.Allowed(settings).Contains(tool) || !GuestCapabilities.All.Contains(tool.Capability))
        {
            return Rejected(conversation, call, ToolErrors.ToolNotAllowed);
        }

        JsonElement arguments;
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(call.ArgumentsJson) ? "{}" : call.ArgumentsJson);
            arguments = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return Rejected(conversation, call, ToolErrors.InvalidArguments);
        }

        switch (tool)
        {
            case IReadOnlyConciergeTool reader:
                {
                    var output = await reader.RunAsync(arguments, session, cancellationToken);
                    if (output.IsFailure)
                    {
                        return Rejected(conversation, call, output.Error);
                    }

                    return new ToolCallOutcome(
                        ToolInvocation.ReadOnly(conversation, tool.Spec.Name, output.Value.Arguments, output.Value.Json, clock.UtcNow), output.Value.Json, output.Value.Grounded);
                }

            case IActionConciergeTool action:
                {
                    var proposal = await action.ProposeAsync(arguments, session, cancellationToken);
                    if (proposal.IsFailure)
                    {
                        return Rejected(conversation, call, proposal.Error);
                    }

                    var invocation = ToolInvocation.Propose(conversation, tool.Spec.Name, proposal.Value.Arguments, proposal.Value.Details, clock.UtcNow);
                    var result = ToolArguments.Serialize(new
                    {
                        status = "proposed",
                        note = "Nothing has been done yet. The guest sees a card with these details and must tap Confirm; do not say it is done.",
                        details = JsonDocument.Parse(proposal.Value.Details).RootElement,
                    });

                    // A6: the card holds the guest's own words (restored for staff); the provider sees them redacted again.
                    return new ToolCallOutcome(invocation, TextRedactor.Redact(result, session.RedactionTerms).Text, false);
                }

            default:
                return Rejected(conversation, call, ToolErrors.UnknownTool);
        }
    }

    private ToolCallOutcome Rejected(Conversation conversation, AiToolCall call, Error error)
    {
        var name = call.Name.Length <= 64 ? call.Name : call.Name[..64];
        var arguments = call.ArgumentsJson.Length <= 2000 ? call.ArgumentsJson : call.ArgumentsJson[..2000];
        var invocation = ToolInvocation.Reject(conversation, name, Safe(arguments), error.Code, clock.UtcNow);
        return new ToolCallOutcome(invocation, ToolArguments.Serialize(new { status = "rejected", code = error.Code, message = error.Message }), false);
    }

    /// <summary>The rejected call's arguments as stored JSON (raw text when the model sent something that is not JSON).</summary>
    private static string Safe(string arguments)
    {
        try
        {
            using var document = JsonDocument.Parse(arguments);
            return document.RootElement.GetRawText();
        }
        catch (JsonException)
        {
            return ToolArguments.Serialize(new { raw = arguments });
        }
    }
}

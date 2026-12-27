using System.ComponentModel.DataAnnotations;

namespace HospitalityOS.Modules.Concierge.Ai;

/// <summary>
/// The "brain" behind the concierge features (ai-concierge.md §2, ADR-0009): translation (v0.2) and the conversation turn
/// (v0.3, ADR-0033). Everything around a provider — consent, redaction, tools, confirmation, limits, timeouts — is the
/// same for every provider; a provider only proposes text and tool calls.
/// </summary>
internal interface IAiProvider
{
    /// <summary>The provider's name as stored with a cached translation (<c>Simulated</c>, <c>Gemini</c>).</summary>
    string Name { get; }

    /// <summary>A deterministic stand-in, not a model: screens say "simulated translation".</summary>
    bool IsSimulated { get; }

    /// <summary>
    /// Translates already redacted text (placeholders such as <c>[EMAIL_1]</c> must survive) from
    /// <paramref name="sourceLanguage"/> to <paramref name="targetLanguage"/> (ISO 639-1). Throws
    /// <see cref="AiProviderException"/> for a provider failure.
    /// </summary>
    Task<string> TranslateAsync(string text, string sourceLanguage, string targetLanguage, CancellationToken cancellationToken);

    /// <summary>
    /// One step of a conversation turn: the redacted conversation so far and the tools the property allows → a reply
    /// and/or tool calls. The caller runs the tools (never the provider) and asks again with their results. Throws
    /// <see cref="AiProviderException"/> for a provider failure.
    /// </summary>
    Task<AiTurnResult> CompleteAsync(AiTurnRequest request, CancellationToken cancellationToken);
}

internal enum AiRole
{
    Guest,
    Assistant,

    /// <summary>A tool's result, answering the assistant's call with the same <see cref="AiMessage.ToolCallId"/>.</summary>
    Tool,
}

/// <summary>
/// One message of the provider's view of a conversation — always redacted text (A6). An assistant message may carry tool
/// calls instead of (or with) text; a tool message carries the result as JSON.
/// </summary>
internal sealed record AiMessage(AiRole Role, string Text, IReadOnlyList<AiToolCall>? ToolCalls = null, string? ToolCallId = null, string? ToolName = null)
{
    public static AiMessage Guest(string text) => new(AiRole.Guest, text);

    public static AiMessage Assistant(string text) => new(AiRole.Assistant, text);

    public static AiMessage Calls(IReadOnlyList<AiToolCall> calls) => new(AiRole.Assistant, string.Empty, calls);

    public static AiMessage Result(AiToolCall call, string json) => new(AiRole.Tool, json, null, call.Id, call.Name);
}

/// <summary>A tool as the provider sees it: name, purpose and a JSON schema of its business arguments only (A1).</summary>
internal sealed record AiToolSpec(string Name, string Description, string ParametersSchema);

/// <summary>A tool call proposed by the provider. The arguments are untrusted input (ai-concierge.md §5).</summary>
internal sealed record AiToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>What a provider is asked: the instructions, the guest's language, the redacted conversation and the allowed tools.</summary>
internal sealed record AiTurnRequest(string SystemPrompt, string Language, IReadOnlyList<AiMessage> Messages, IReadOnlyList<AiToolSpec> Tools);

/// <summary>A provider's answer: text, tool calls, and the tokens it used (the simulated provider estimates them).</summary>
internal sealed record AiTurnResult(string? Text, IReadOnlyList<AiToolCall> ToolCalls, int InputTokens, int OutputTokens)
{
    public static AiTurnResult Reply(string text, int inputTokens, int outputTokens) => new(text, [], inputTokens, outputTokens);
}

/// <summary>A provider failed (HTTP error, blocked or empty answer). Callers fall back to the original text.</summary>
internal sealed class AiProviderException : Exception
{
    public AiProviderException()
    {
    }

    public AiProviderException(string message)
        : base(message)
    {
    }

    public AiProviderException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

internal enum AiProviderKind
{
    /// <summary>Default (Q21, owner 2026-12-24): no external call, no key, no cost.</summary>
    Simulated,

    /// <summary>Google Gemini over REST; needs <c>Ai:Gemini:ApiKey</c>. Synthetic data only on the free tier (ADR-0009).</summary>
    Gemini,
}

/// <summary>Configuration section <c>Ai</c> (ADR-0030).</summary>
internal sealed class AiOptions
{
    public const string SectionName = "Ai";

    public AiProviderKind Provider { get; set; } = AiProviderKind.Simulated;

    /// <summary>How long one translation may take before the original text is kept for now (retried later).</summary>
    [Range(typeof(TimeSpan), "00:00:00.050", "00:01:00")]
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>How long one step of a chat turn may take before the guest is told to try again or ask reception (v0.3).</summary>
    [Range(typeof(TimeSpan), "00:00:00.050", "00:02:00")]
    public TimeSpan ChatTimeout { get; set; } = TimeSpan.FromSeconds(20);

    public GeminiOptions Gemini { get; set; } = new();

    public AiLimitOptions Limits { get; set; } = new();
}

/// <summary>Tenant-wide limits (A5, owner 2026-12-27); the per-stay limits are the property's concierge settings.</summary>
internal sealed class AiLimitOptions
{
    /// <summary>Provider tokens (input + output) a tenant may use per UTC day before the chat answers "please contact reception".</summary>
    [Range(1, 100_000_000)]
    public long TenantDailyTokens { get; set; } = 200_000;
}

internal sealed class GeminiOptions
{
    public Uri BaseAddress { get; set; } = new("https://generativelanguage.googleapis.com/");

    public string Model { get; set; } = "gemini-2.5-flash";

    /// <summary>Secret (environment or user-secrets only); required when <see cref="AiOptions.Provider"/> is Gemini.</summary>
    public string? ApiKey { get; set; }
}

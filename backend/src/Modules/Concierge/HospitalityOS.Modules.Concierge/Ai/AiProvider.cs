using System.ComponentModel.DataAnnotations;

namespace HospitalityOS.Modules.Concierge.Ai;

/// <summary>
/// The "brain" behind the concierge features (ai-concierge.md §2, ADR-0009). v0.2 needs translation only; the
/// conversation turn (<c>CompleteAsync</c>) comes with the concierge in v0.3. Everything around a provider — consent,
/// redaction, cache, timeouts — is the same for every provider.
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

    public GeminiOptions Gemini { get; set; } = new();
}

internal sealed class GeminiOptions
{
    public Uri BaseAddress { get; set; } = new("https://generativelanguage.googleapis.com/");

    public string Model { get; set; } = "gemini-2.5-flash";

    /// <summary>Secret (environment or user-secrets only); required when <see cref="AiOptions.Provider"/> is Gemini.</summary>
    public string? ApiKey { get; set; }
}

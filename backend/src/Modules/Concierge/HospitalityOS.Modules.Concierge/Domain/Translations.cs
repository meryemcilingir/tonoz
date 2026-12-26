using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Concierge.Domain;

internal enum TranslationJobStatus
{
    Pending,

    /// <summary>The outcome was recorded (translated, not allowed, or unavailable after the last attempt).</summary>
    Done,

    /// <summary>Nothing to translate: no text, or the guest wrote in the staff's language.</summary>
    Skipped,
}

/// <summary>
/// One guest text waiting for translation (ADR-0030): created when the event arrives, worked by the translation job, so a
/// slow or failing provider never holds back GuestServices' events (one outbox loop per module). Unique per source.
/// </summary>
internal sealed class TranslationJob
{
    public const int MaxAttempts = 3;

    private TranslationJob()
    {
        SourceType = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string SourceType { get; private set; }

    public Guid SourceId { get; private set; }

    public TranslationJobStatus Status { get; private set; }

    /// <summary>What happened, in words for the logs and tests (<c>Translated</c>, <c>NotAllowed</c>, <c>SameLanguage</c>…).</summary>
    public string? Outcome { get; private set; }

    public int Attempts { get; private set; }

    public DateTimeOffset? NextAttemptAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public static TranslationJob For(TenantId tenantId, PropertyId propertyId, string sourceType, Guid sourceId, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = tenantId,
        PropertyId = propertyId,
        SourceType = sourceType,
        SourceId = sourceId,
        Status = TranslationJobStatus.Pending,
        CreatedAt = now,
    };

    public void Complete(string outcome, DateTimeOffset now)
    {
        Status = TranslationJobStatus.Done;
        Outcome = outcome;
        CompletedAt = now;
        NextAttemptAt = null;
    }

    public void Skip(string outcome, DateTimeOffset now)
    {
        Status = TranslationJobStatus.Skipped;
        Outcome = outcome;
        CompletedAt = now;
    }

    /// <summary>A failed attempt; <see langword="true"/> when it was the last one (the caller records "unavailable").</summary>
    public bool Fail(DateTimeOffset now)
    {
        Attempts++;
        if (Attempts >= MaxAttempts)
        {
            return true;
        }

        NextAttemptAt = now.AddSeconds(30 * Attempts);
        return false;
    }
}

/// <summary>
/// A cached translation (ADR-0030): per tenant and property, keyed by the SHA-256 of (source language, target language,
/// redacted text). It holds the <b>redacted</b> translation — no e-mail, phone or card number of any guest — and expires
/// after <see cref="Retention"/>. Forced RLS: a tenant's cache is never read for another.
/// </summary>
internal sealed class TranslationCacheEntry
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    private TranslationCacheEntry()
    {
        KeyHash = string.Empty;
        SourceLanguage = string.Empty;
        TargetLanguage = string.Empty;
        Text = string.Empty;
        Provider = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string KeyHash { get; private set; }

    public string SourceLanguage { get; private set; }

    public string TargetLanguage { get; private set; }

    public string Text { get; private set; }

    public string Provider { get; private set; }

    public bool Simulated { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static TranslationCacheEntry Create(
        TenantId tenantId, PropertyId propertyId, string keyHash, string source, string target, string text, string provider, bool simulated, DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            KeyHash = keyHash,
            SourceLanguage = source,
            TargetLanguage = target,
            Text = text,
            Provider = provider,
            Simulated = simulated,
            CreatedAt = now,
        };
}

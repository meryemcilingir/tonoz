using System.Security.Cryptography;
using System.Text;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Domain;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.Guests.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HospitalityOS.Modules.Concierge.Features;

/// <summary>
/// Translates queued guest texts (task 3.6, ADR-0030), every <see cref="Interval"/> per property, at most
/// <see cref="BatchSize"/> per run. Per job: the text from GuestServices; nothing to do when the guest wrote in the staff's
/// language; <b>without the guest's AiProcessing consent the text never reaches any provider</b> (owner, 2026-12-24) —
/// "not allowed" is recorded; otherwise the text is redacted, looked up in this property's cache, and only on a miss sent
/// to the provider under <see cref="AiOptions.Timeout"/>. A provider error or timeout is retried twice (30 s, 60 s), then
/// "unavailable" is recorded — the request itself was never waiting: staff see the original from the start.
/// </summary>
internal sealed record TranslatePendingTexts : ICommand<Result>
{
    public const string JobName = "concierge.translation";

    public const int BatchSize = 10;

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);
}

internal sealed partial class TranslatePendingTextsHandler(
    ConciergeDbContext db,
    ITenantContext tenant,
    IGuestServicesApi guestServices,
    IGuestsApi guests,
    IAiProvider provider,
    IOptions<AiOptions> options,
    IClock clock,
    ILogger<TranslatePendingTextsHandler> logger)
    : ICommandHandler<TranslatePendingTexts, Result>
{
    public async Task<Result> HandleAsync(TranslatePendingTexts request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var now = clock.UtcNow;
        var jobs = await db.Jobs
            .Where(job => job.PropertyId == propertyId && job.Status == TranslationJobStatus.Pending && (job.NextAttemptAt == null || job.NextAttemptAt <= now))
            .OrderBy(job => job.CreatedAt)
            .Take(TranslatePendingTexts.BatchSize)
            .ToListAsync(cancellationToken);
        foreach (var job in jobs)
        {
            await TranslateAsync(job, propertyId, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task TranslateAsync(TranslationJob job, PropertyId propertyId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var text = await guestServices.GetGuestTextAsync(job.SourceId, cancellationToken);
        if (text is null)
        {
            job.Skip("NoText", now);
            return;
        }

        if (text.Language == text.StaffLanguage)
        {
            job.Skip("SameLanguage", now);
            return;
        }

        // The consent comes first: nothing below this line runs for a guest who has not allowed AI processing.
        if (!await guests.AllowsAiProcessingAsync(text.StayId, cancellationToken))
        {
            await guestServices.RecordTranslationAsync(job.SourceId, new RequestTranslation(TranslationStatus.NotAllowed, null, null, false), cancellationToken);
            job.Complete(nameof(TranslationStatus.NotAllowed), now);
            return;
        }

        var redacted = TextRedactor.Redact(text.Text);
        var key = CacheKey(text.Language, text.StaffLanguage, redacted.Text);
        var cached = await db.Cache.AsNoTracking().SingleOrDefaultAsync(entry => entry.PropertyId == propertyId && entry.KeyHash == key, cancellationToken);
        string translated;
        bool simulated;
        if (cached is not null)
        {
            (translated, simulated) = (cached.Text, cached.Simulated);
        }
        else
        {
            var answer = await AskProviderAsync(redacted.Text, text.Language, text.StaffLanguage, cancellationToken);
            if (answer is null)
            {
                if (job.Fail(now))
                {
                    await guestServices.RecordTranslationAsync(job.SourceId, new RequestTranslation(TranslationStatus.Unavailable, null, null, false), cancellationToken);
                    job.Complete(nameof(TranslationStatus.Unavailable), now);
                }

                return;
            }

            (translated, simulated) = (answer, provider.IsSimulated);
            db.Cache.Add(TranslationCacheEntry.Create(tenant.RequireTenantId(), propertyId, key, text.Language, text.StaffLanguage, translated, provider.Name, simulated, now));
        }

        await guestServices.RecordTranslationAsync(
            job.SourceId, new RequestTranslation(TranslationStatus.Translated, redacted.Restore(translated), text.StaffLanguage, simulated), cancellationToken);
        job.Complete(nameof(TranslationStatus.Translated), now);
    }

    /// <summary>The provider's translation, or <see langword="null"/> after an error or the timeout (never thrown on).</summary>
    private async Task<string?> AskProviderAsync(string text, string source, string target, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Value.Timeout);
        try
        {
            var answer = await provider.TranslateAsync(text, source, target, timeout.Token);
            return string.IsNullOrWhiteSpace(answer) ? null : answer.Trim();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogProviderTimeout(logger, provider.Name, options.Value.Timeout.TotalMilliseconds);
            return null;
        }
#pragma warning disable CA1031 // A provider's failure of any kind must leave the original text; the job retries, then records "unavailable".
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogProviderFailed(logger, provider.Name, exception.GetType().Name);
            return null;
        }
    }

    /// <summary>SHA-256 over the languages and the redacted text, lower-case hex: the same text and languages, the same key.</summary>
    internal static string CacheKey(string source, string target, string redactedText) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{source}\n{target}\n{redactedText.Trim()}")));

    // The text is never logged (personal data); the provider and the kind of failure are.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Translation provider {Provider} did not answer within {TimeoutMs} ms; the original text stays.")]
    private static partial void LogProviderTimeout(ILogger logger, string provider, double timeoutMs);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Translation provider {Provider} failed ({Failure}); the original text stays.")]
    private static partial void LogProviderFailed(ILogger logger, string provider, string failure);
}

/// <summary>Retention (ADR-0030): cached translations and finished jobs older than 30 days are deleted, daily per property.</summary>
internal sealed record PruneTranslations : ICommand<Result>
{
    public const string JobName = "concierge.translation-retention";
}

internal sealed class PruneTranslationsHandler(ConciergeDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<PruneTranslations, Result>
{
    public async Task<Result> HandleAsync(PruneTranslations request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var before = clock.UtcNow - TranslationCacheEntry.Retention;
        await db.Cache.Where(entry => entry.PropertyId == propertyId && entry.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
        await db.Jobs.Where(job => job.PropertyId == propertyId && job.Status != TranslationJobStatus.Pending && job.CompletedAt < before).ExecuteDeleteAsync(cancellationToken);
        return Result.Success();
    }
}

using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Features;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Api;

/// <summary><see cref="IGuestServicesApi"/> for the Concierge's translation (task 3.6, ADR-0030).</summary>
internal sealed class GuestServicesApi(GuestServicesDbContext db, IPropertySetupApi setup, RequestHints hints, IIntegrationEventPublisher publisher, IClock clock) : IGuestServicesApi
{
    /// <summary>Staff screens exist in these languages; any other default language reads in English.</summary>
    private static readonly string[] _staffLanguages = ["en", "tr"];

    public async Task<GuestRequestText?> GetGuestTextAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var request = await db.Requests.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is not { Channel: RequestChannel.GuestApp or RequestChannel.Concierge, StayId: { } stayId, Language: { Length: > 0 } language } || string.IsNullOrWhiteSpace(request.Description))
        {
            return null;
        }

        var settings = await setup.GetSettingsAsync(request.PropertyId, cancellationToken);
        var staff = PrimaryTag(settings?.DefaultLanguage);
        return new GuestRequestText(request.Id, stayId, request.Description, PrimaryTag(language), _staffLanguages.Contains(staff, StringComparer.Ordinal) ? staff : "en");
    }

    public async Task RecordTranslationAsync(Guid requestId, RequestTranslation translation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(translation);
        var request = await db.Requests.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == requestId, cancellationToken);
        if (request is null || await db.Translations.AnyAsync(row => row.RequestId == requestId, cancellationToken))
        {
            return; // unknown, or recorded before (idempotent)
        }

        db.Translations.Add(RequestTranslationRecord.For(request, translation, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);

        // Task 4.10: Maintenance keeps its own copy for the request's work order (event-based, no synchronous edge).
        await publisher.PublishAsync(new RequestTranslated(requestId, translation.Status.ToString(), translation.Text, translation.Language, translation.Simulated), cancellationToken);
        await hints.ChangedAsync(request, cancellationToken);
    }

    /// <summary><c>de-AT</c> → <c>de</c>, lower case.</summary>
    private static string PrimaryTag(string? language) =>
        string.IsNullOrWhiteSpace(language) ? "en" : language.Split('-', '_')[0].Trim().ToLowerInvariant();
}

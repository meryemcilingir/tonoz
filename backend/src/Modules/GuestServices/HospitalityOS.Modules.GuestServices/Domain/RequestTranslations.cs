using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.GuestServices.Contracts;

namespace HospitalityOS.Modules.GuestServices.Domain;

/// <summary>
/// The translation of a guest's request text into the staff's language (task 3.6, ADR-0030), recorded once by the
/// Concierge. A row of its own, not columns of the request: the request's row version stays the staff's, so a translation
/// arriving while reception works on the request never makes their change fail.
/// </summary>
internal sealed class RequestTranslationRecord
{
    public const int TextMaxLength = 2000;

    private RequestTranslationRecord()
    {
    }

    public Guid RequestId { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public TranslationStatus Status { get; private set; }

    /// <summary>The translated text (only when <see cref="TranslationStatus.Translated"/>).</summary>
    public string? Text { get; private set; }

    public string? Language { get; private set; }

    public bool Simulated { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    public static RequestTranslationRecord For(ServiceRequest request, RequestTranslation translation, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(translation);
        var translated = translation.Status == TranslationStatus.Translated && !string.IsNullOrWhiteSpace(translation.Text);
        return new RequestTranslationRecord
        {
            RequestId = request.Id,
            TenantId = request.TenantId,
            PropertyId = request.PropertyId,
            Status = translated || translation.Status != TranslationStatus.Translated ? translation.Status : TranslationStatus.Unavailable,
            Text = translated ? translation.Text![..Math.Min(translation.Text!.Length, TextMaxLength)] : null,
            Language = translated ? translation.Language : null,
            Simulated = translated && translation.Simulated,
            RecordedAt = now,
        };
    }
}

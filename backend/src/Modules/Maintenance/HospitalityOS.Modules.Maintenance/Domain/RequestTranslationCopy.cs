using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Maintenance.Domain;

/// <summary>
/// Maintenance's copy of how a guest request's text was translated (task 4.10, owner 2026-12-26), from
/// <c>guestservices.request-translated</c> — no synchronous dependency on GuestServices. The work order of the request
/// shows it to the technician, the guest's original one tap away. Arrives before or after the work order: kept by request.
/// Status <c>NotAllowed</c> (no AiProcessing consent, A8) carries no text.
/// </summary>
internal sealed class RequestTranslationCopy
{
    private RequestTranslationCopy()
    {
        Status = string.Empty;
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RequestId { get; private set; }

    public string Status { get; private set; }

    public string? Text { get; private set; }

    public string? Language { get; private set; }

    public bool Simulated { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public static RequestTranslationCopy From(TenantId tenantId, PropertyId propertyId, Guid requestId, string status, string? text, string? language, bool simulated, DateTimeOffset now) => new()
    {
        TenantId = tenantId,
        PropertyId = propertyId,
        RequestId = requestId,
        Status = status,
        Text = text is null ? null : text[..Math.Min(text.Length, WorkOrder.TextMaxLength)],
        Language = language,
        Simulated = simulated,
        ReceivedAt = now,
    };
}

using System.Text.Json;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts;

namespace HospitalityOS.Modules.Automation.Engine;

/// <summary>An enrichment query failed: the rules that need the field record <c>ConditionFailed</c> (AU10).</summary>
internal sealed class EnrichmentException(string field, Exception inner) : Exception($"Enrichment field '{field}' could not be resolved.", inner);

/// <summary>
/// Resolves the trigger catalog's enrichment fields (ADR-0035 §2) through query contracts, in the caller's unit of work and
/// tenant context: <c>stay.night</c> (the night of the stay in the event's room on the business date, 1 = arrival night)
/// and <c>stay.requestsInCategory24h</c> (the stay's requests of the event's category in the last 24 hours).
/// </summary>
internal sealed class Enrichment(IFrontDeskApi frontDesk, IGuestServicesAutomation guestServices, IClock clock)
{
    public async Task<object?> ResolveAsync(string field, TriggerDefinition trigger, JsonElement payload, CancellationToken cancellationToken)
    {
        try
        {
            return field switch
            {
                TriggerCatalog.EnrichmentStayNight => await StayNightAsync(TriggerDefinition.Id(payload, trigger.RoomPath), cancellationToken),
                TriggerCatalog.EnrichmentRequestsInCategory24h => await RequestsInCategoryAsync(
                    TriggerDefinition.Id(payload, trigger.StayPath), payload.TryGetProperty("category", out var category) ? category.GetString() : null, cancellationToken),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new EnrichmentException(field, exception);
        }
    }

    private async Task<object?> StayNightAsync(Guid? roomId, CancellationToken cancellationToken)
    {
        if (roomId is not { } room || await frontDesk.FindInHouseStayInRoomAsync(room, cancellationToken) is not { } stay
            || await frontDesk.GetBusinessDateAsync(cancellationToken) is not { } today)
        {
            return null;
        }

        return (decimal)(today.DayNumber - stay.Arrival.DayNumber + 1);
    }

    private async Task<object?> RequestsInCategoryAsync(Guid? stayId, string? category, CancellationToken cancellationToken) =>
        stayId is { } stay && category is not null
            ? (decimal)await guestServices.CountStayRequestsAsync(stay, category, clock.UtcNow.AddHours(-24), cancellationToken)
            : null;
}

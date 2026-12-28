using System.Text.Json;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Dsl;
using HospitalityOS.Modules.Automation.Engine;
using HospitalityOS.Modules.Insights.Contracts;
using HospitalityOS.Modules.PropertySetup.Contracts;

namespace HospitalityOS.Modules.Automation.Features;

/// <summary>The body of a dry-run: a rule as the builder holds it (saved or not); actions only for the estimate.</summary>
internal sealed record DryRunBody(string Trigger, JsonElement? Conditions, JsonElement? Actions);

/// <summary>
/// What the rule would have done (AU5): events considered and matched, matches per day in the property's time zone, up
/// to <see cref="DryRun.SampleSize"/> samples (newest first) with the timeline's summary, the actions it would have run.
/// <c>UsesCurrentValues</c>: an enrichment field was used with today's value (documented limitation); <c>ConditionErrors</c>:
/// events its conditions could not be evaluated for; <c>Truncated</c>: more events existed than were considered.
/// </summary>
internal sealed record DryRunResponse(
    int Days,
    int Considered,
    int Matches,
    int EstimatedActions,
    bool UsesCurrentValues,
    int ConditionErrors,
    bool Truncated,
    IReadOnlyList<DryRunDay> PerDay,
    IReadOnlyList<DryRunSample> Samples);

internal sealed record DryRunDay(DateOnly Date, int Matches);

internal sealed record DryRunSample(Guid EventId, DateTimeOffset OccurredAt, string? RoomNumber, string SummaryKey, IReadOnlyDictionary<string, string> SummaryArgs);

/// <summary>
/// AU5 (task 5.4, ADR-0035 §9): the rule's conditions against the Ops Timeline's stored events of its trigger in the last
/// <see cref="Days"/> days — a query in a read-only unit of work: no action can run, nothing is written.
/// </summary>
internal sealed record DryRun(string Trigger, JsonElement? Conditions, JsonElement? Actions) : IQuery<Result<DryRunResponse>>
{
    public const int Days = 30;
    public const int MaxEvents = 2000;
    public const int SampleSize = 10;

    /// <summary>Stands in for the actions while a rule has none yet: only the conditions are evaluated.</summary>
    internal const string PlaceholderActions = """[{"type":"notify","params":{"audience":"Management","message":"dry-run"}}]""";
}

internal sealed class DryRunHandler(ITenantContext tenant, IInsightsTimelineHistory history, IPropertySetupApi setup, Enrichment enrichment, IClock clock)
    : IQueryHandler<DryRun, Result<DryRunResponse>>
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<Result<DryRunResponse>> HandleAsync(DryRun request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var hasActions = request.Actions is { ValueKind: JsonValueKind.Array } given && given.GetArrayLength() > 0;
        using var placeholder = hasActions ? null : JsonDocument.Parse(DryRun.PlaceholderActions);
        var read = RuleReader.Read(request.Trigger, request.Conditions, hasActions ? request.Actions : placeholder!.RootElement);
        if (read.IsFailure)
        {
            return read.Error;
        }

        var definition = read.Value;
        var trigger = definition.Trigger;
        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        var zone = settings is null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
        var now = clock.UtcNow;
        var events = await history.ListAsync(trigger.EventType, now.AddDays(-DryRun.Days), DryRun.MaxEvents + 1, cancellationToken);
        var considered = events.Take(DryRun.MaxEvents).ToList();

        var used = EventValues.Fields(definition.Conditions).ToHashSet(StringComparer.Ordinal);
        var enrichmentFields = trigger.Fields.Where(field => field.Source == FieldSource.Enrichment && used.Contains(field.Name)).ToList();
        var cache = new Dictionary<string, object?>(StringComparer.Ordinal);
        var perDay = new SortedDictionary<DateOnly, int>();
        var samples = new List<DryRunSample>();
        var (matches, errors) = (0, 0);
        foreach (var entry in considered)
        {
            using var document = JsonDocument.Parse(entry.Payload);
            var payload = document.RootElement;
            var values = trigger.ReadValues(payload);
            bool matched;
            try
            {
                foreach (var field in enrichmentFields)
                {
                    var key = $"{field.Name}|{TriggerDefinition.Id(payload, trigger.RoomPath)}|{TriggerDefinition.Id(payload, trigger.StayPath)}|{(payload.TryGetProperty("category", out var category) ? category.GetString() : null)}";
                    if (!cache.TryGetValue(key, out var value))
                    {
                        cache[key] = value = await enrichment.ResolveAsync(field.Name, trigger, payload, cancellationToken);
                    }

                    values[field.Name] = value;
                }

                matched = ConditionEvaluator.Evaluate(definition.Conditions, values);
            }
            catch (Exception exception) when (exception is ConditionEvaluationException or EnrichmentException)
            {
                errors++;
                continue;
            }

            if (!matched)
            {
                continue;
            }

            matches++;
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(entry.OccurredAt, zone).DateTime);
            perDay[day] = perDay.GetValueOrDefault(day) + 1;
            if (samples.Count < DryRun.SampleSize)
            {
                samples.Add(new DryRunSample(
                    entry.EventId, entry.OccurredAt, entry.RoomNumber, entry.SummaryKey,
                    JsonSerializer.Deserialize<Dictionary<string, string>>(entry.SummaryArgs, _json) ?? []));
            }
        }

        return new DryRunResponse(
            DryRun.Days,
            considered.Count,
            matches,
            hasActions ? matches * definition.Actions.Count : 0,
            enrichmentFields.Count > 0,
            errors,
            events.Count > DryRun.MaxEvents,
            [.. perDay.Select(pair => new DryRunDay(pair.Key, pair.Value))],
            samples);
    }
}

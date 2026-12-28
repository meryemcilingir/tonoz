using System.Text.Json;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Dsl;

namespace HospitalityOS.Modules.Automation.Features;

internal sealed record CatalogResponse(
    IReadOnlyList<TriggerView> Triggers,
    IReadOnlyList<ActionView> Actions,
    IReadOnlyList<TemplateView> Templates,
    IReadOnlyList<OperatorsView> Operators,
    CatalogLimits Limits);

/// <summary>A trigger and its fields: <c>Source</c> payload/derived/enrichment, <c>InTimeline</c> usable in a dry-run.</summary>
internal sealed record TriggerView(string EventType, string Module, IReadOnlyList<FieldView> Fields, IReadOnlyList<string> Subjects);

internal sealed record FieldView(string Name, string Type, string Source, bool InTimeline, IReadOnlyList<string>? Values);

/// <summary>An action; <c>Permitted</c>: the caller may add it (AU6).</summary>
internal sealed record ActionView(string Type, IReadOnlyList<string> Needs, IReadOnlyList<ParameterView> Parameters, bool Permitted);

internal sealed record ParameterView(string Name, string Type, bool Required, IReadOnlyList<string>? Values, int MaxLength);

internal sealed record TemplateView(string Key, string Name, string Trigger, JsonElement? Conditions, JsonElement Actions);

internal sealed record OperatorsView(string Type, IReadOnlyList<string> Operators);

internal sealed record CatalogLimits(int MaxGroupDepth, int MaxComparisons, int MaxActions, int MaxNameLength, int MaxDepth);

/// <summary>What the builder may offer (task 5.3): only valid fields, operators, actions and parameters.</summary>
internal sealed record GetCatalog : IQuery<Result<CatalogResponse>>;

internal sealed class GetCatalogHandler(IPermissionResolver permissions) : IQueryHandler<GetCatalog, Result<CatalogResponse>>
{
    public async Task<Result<CatalogResponse>> HandleAsync(GetCatalog request, CancellationToken cancellationToken)
    {
        var mine = await permissions.GetPermissionsAsync(cancellationToken);
        return new CatalogResponse(
            [.. TriggerCatalog.All.Select(trigger => new TriggerView(
                trigger.EventType,
                trigger.Module,
                [.. trigger.Fields.Select(field => new FieldView(field.Name, Camel(field.Type), Camel(field.Source), field.InTimeline, field.Values))],
                SubjectNames(trigger.Provides)))],
            [.. ActionCatalog.All.Select(action => new ActionView(
                action.Type,
                SubjectNames(action.Needs),
                [.. action.Parameters.Select(parameter => new ParameterView(parameter.Name, Camel(parameter.Type), parameter.Required, parameter.Values, parameter.MaxLength))],
                mine.Contains(action.Permission)))],
            [.. RuleTemplates.All.Select(template => new TemplateView(
                template.Key,
                template.Name,
                template.Trigger,
                template.Conditions is null ? null : JsonDocument.Parse(template.Conditions).RootElement.Clone(),
                JsonDocument.Parse(template.Actions).RootElement.Clone()))],
            [.. Enum.GetValues<FieldType>().Select(type => new OperatorsView(Camel(type), Operators.For(type)))],
            new CatalogLimits(Limits.MaxGroupDepth, Limits.MaxComparisons, Limits.MaxActions, Limits.MaxNameLength, Domain.AutomationExecution.MaxDepth));
    }

    private static string Camel<TEnum>(TEnum value)
        where TEnum : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static List<string> SubjectNames(Subjects subjects) =>
        [.. Enum.GetValues<Subjects>().Where(flag => flag != Subjects.None && subjects.HasFlag(flag)).Select(Camel)];
}

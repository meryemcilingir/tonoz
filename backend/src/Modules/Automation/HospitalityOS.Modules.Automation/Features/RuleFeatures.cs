using System.Text.Json;
using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Automation.Catalog;
using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Dsl;
using HospitalityOS.Modules.Automation.Infrastructure;
using HospitalityOS.Modules.Identity.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Automation.Features;

/// <summary>A rule as the screens show it. <c>OwnerName</c>: whose permissions it acts with (AU9); null when they no longer manage automations.</summary>
internal sealed record RuleResponse(
    Guid Id,
    string Name,
    string Trigger,
    JsonElement? Conditions,
    JsonElement Actions,
    bool IsEnabled,
    int Version,
    string? TemplateKey,
    string? OwnerName,
    bool OwnedByMe,
    DateTimeOffset UpdatedAt,
    uint RowVersion,
    IReadOnlyList<RuleVersionResponse>? Versions = null);

internal sealed record RuleVersionResponse(int Version, string Name, bool IsEnabled, bool IsDeleted, string? SavedByName, DateTimeOffset SavedAt);

/// <summary>The body of a save: the whole rule. <c>RowVersion</c> is required for an existing rule.</summary>
internal sealed record RuleBody(string Name, string Trigger, JsonElement? Conditions, JsonElement Actions, bool IsEnabled, uint? RowVersion);

internal sealed record RuleEnabledBody(bool IsEnabled, uint RowVersion);

internal sealed record TemplateRuleBody(string? Name, bool IsEnabled);

internal static class RuleViews
{
    public static async Task<Dictionary<UserId, string>> ManagersAsync(IIdentityApi identity, CancellationToken cancellationToken) =>
        (await identity.ListWithPermissionAsync(Permissions.Automations.Manage, cancellationToken)).ToDictionary(member => member.Id, member => member.DisplayName);

    public static RuleResponse From(AutomationRule rule, IReadOnlyDictionary<UserId, string> managers, UserId? me, IReadOnlyList<RuleVersionResponse>? versions = null) => new(
        rule.Id,
        rule.Name,
        rule.Trigger,
        rule.Conditions is null ? null : JsonDocument.Parse(rule.Conditions).RootElement.Clone(),
        JsonDocument.Parse(rule.Actions).RootElement.Clone(),
        rule.IsEnabled,
        rule.Version,
        rule.TemplateKey,
        managers.GetValueOrDefault(rule.OwnerId),
        me is { } user && user == rule.OwnerId,
        rule.UpdatedAt,
        rule.RowVersion,
        versions);
}

// ---------- ListRules / GetRule ----------

internal sealed record ListRules : IQuery<Result<IReadOnlyList<RuleResponse>>>;

internal sealed class ListRulesHandler(AutomationDbContext db, ITenantContext tenant, IIdentityApi identity, ICurrentUser user)
    : IQueryHandler<ListRules, Result<IReadOnlyList<RuleResponse>>>
{
    public async Task<Result<IReadOnlyList<RuleResponse>>> HandleAsync(ListRules request, CancellationToken cancellationToken)
    {
        var rules = await db.Rules.AsNoTracking()
            .Where(rule => rule.PropertyId == tenant.PropertyId && !rule.IsDeleted)
            .OrderBy(rule => rule.Name).ThenBy(rule => rule.Id)
            .ToListAsync(cancellationToken);
        var managers = await RuleViews.ManagersAsync(identity, cancellationToken);
        return Result.Success<IReadOnlyList<RuleResponse>>([.. rules.Select(rule => RuleViews.From(rule, managers, user.UserId))]);
    }
}

internal sealed record GetRule(Guid Id) : IQuery<Result<RuleResponse>>;

internal sealed class GetRuleHandler(AutomationDbContext db, ITenantContext tenant, IIdentityApi identity, ICurrentUser user) : IQueryHandler<GetRule, Result<RuleResponse>>
{
    public async Task<Result<RuleResponse>> HandleAsync(GetRule request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rule = await db.Rules.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.Id && row.PropertyId == tenant.PropertyId && !row.IsDeleted, cancellationToken);
        if (rule is null)
        {
            return AutomationErrors.RuleNotFound;
        }

        var managers = await RuleViews.ManagersAsync(identity, cancellationToken);
        var versions = await db.RuleVersions.AsNoTracking().Where(row => row.RuleId == rule.Id).OrderByDescending(row => row.Version).ToListAsync(cancellationToken);
        return RuleViews.From(
            rule, managers, user.UserId,
            [.. versions.Select(version => new RuleVersionResponse(version.Version, version.Name, version.IsEnabled, version.IsDeleted, managers.GetValueOrDefault(version.SavedBy), version.SavedAt))]);
    }
}

// ---------- SaveRule (create, update) ----------

/// <summary>
/// Creates (<c>Id</c> null) or replaces a rule — validated against the catalogs (AU1), AU6 (the saver holds every action's
/// permission) and, when enabled, AU8 (it starts neither itself nor a cycle with the property's other enabled rules). The
/// saver becomes the owner; a new version is recorded (AU4).
/// </summary>
internal sealed record SaveRule(Guid? Id, string Name, string Trigger, JsonElement? Conditions, JsonElement Actions, bool IsEnabled, uint? RowVersion, string? TemplateKey = null)
    : ICommand<Result<RuleResponse>>;

internal sealed class SaveRuleValidator : AbstractValidator<SaveRule>
{
    public SaveRuleValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(Limits.MaxNameLength);
        RuleFor(request => request.RowVersion).NotNull().When(request => request.Id is not null);
    }
}

internal sealed class SaveRuleHandler(
    AutomationDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IPermissionResolver permissions,
    IIdentityApi identity,
    IClock clock) : ICommandHandler<SaveRule, Result<RuleResponse>>
{
    public async Task<Result<RuleResponse>> HandleAsync(SaveRule request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        if (user.UserId is not { } me)
        {
            return AutomationErrors.NoUser;
        }

        var read = RuleReader.Read(request.Trigger, request.Conditions, request.Actions);
        if (read.IsFailure)
        {
            return read.Error;
        }

        var definition = read.Value;
        var existing = request.Id is { } id
            ? await db.Rules.SingleOrDefaultAsync(row => row.Id == id && row.PropertyId == propertyId && !row.IsDeleted, cancellationToken)
            : null;
        if (request.Id is not null && existing is null)
        {
            return AutomationErrors.RuleNotFound;
        }

        if (existing is not null && existing.RowVersion != request.RowVersion)
        {
            return AutomationErrors.RuleChanged;
        }

        if (await RuleChecks.CheckAsync(db, permissions, propertyId, existing?.Id, request.Name, definition, request.IsEnabled, cancellationToken) is { } refused)
        {
            return refused;
        }

        var now = clock.UtcNow;
        var conditions = definition.ConditionsJson()?.ToJsonString();
        var actions = definition.ActionsJson().ToJsonString();
        var rule = existing;
        if (rule is null)
        {
            rule = AutomationRule.Create(tenant.RequireTenantId(), propertyId, request.Name.Trim(), definition.Trigger.EventType, conditions, actions, request.IsEnabled, request.TemplateKey, me, now);
            db.Rules.Add(rule);
        }
        else
        {
            rule.Update(request.Name.Trim(), definition.Trigger.EventType, conditions, actions, request.IsEnabled, me, now);
        }

        db.RuleVersions.Add(rule.Snapshot(now));
        if (await RuleChecks.SaveAsync(db, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        return RuleViews.From(rule, await RuleViews.ManagersAsync(identity, cancellationToken), me);
    }
}

// ---------- SetRuleEnabled / DeleteRule ----------

/// <summary>Switches a rule on or off. Switching on re-checks AU6 and AU8 for the one who does it — they become the owner.</summary>
internal sealed record SetRuleEnabled(Guid Id, bool IsEnabled, uint RowVersion) : ICommand<Result<RuleResponse>>;

internal sealed class SetRuleEnabledHandler(
    AutomationDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IPermissionResolver permissions,
    IIdentityApi identity,
    IClock clock) : ICommandHandler<SetRuleEnabled, Result<RuleResponse>>
{
    public async Task<Result<RuleResponse>> HandleAsync(SetRuleEnabled request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (user.UserId is not { } me)
        {
            return AutomationErrors.NoUser;
        }

        var rule = await db.Rules.SingleOrDefaultAsync(row => row.Id == request.Id && row.PropertyId == tenant.PropertyId && !row.IsDeleted, cancellationToken);
        if (rule is null)
        {
            return AutomationErrors.RuleNotFound;
        }

        if (rule.RowVersion != request.RowVersion)
        {
            return AutomationErrors.RuleChanged;
        }

        if (request.IsEnabled)
        {
            var read = RuleChecks.Read(rule);
            if (read.IsFailure)
            {
                return read.Error;
            }

            if (await RuleChecks.CheckAsync(db, permissions, rule.PropertyId, rule.Id, rule.Name, read.Value, enabled: true, cancellationToken) is { } refused)
            {
                return refused;
            }
        }

        var now = clock.UtcNow;
        rule.SetEnabled(request.IsEnabled, me, now);
        db.RuleVersions.Add(rule.Snapshot(now));
        if (await RuleChecks.SaveAsync(db, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        return RuleViews.From(rule, await RuleViews.ManagersAsync(identity, cancellationToken), me);
    }
}

/// <summary>Deletes a rule: it stops at once; its versions and executions stay (history).</summary>
internal sealed record DeleteRule(Guid Id) : ICommand<Result>;

internal sealed class DeleteRuleHandler(AutomationDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock) : ICommandHandler<DeleteRule, Result>
{
    public async Task<Result> HandleAsync(DeleteRule request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (user.UserId is not { } me)
        {
            return AutomationErrors.NoUser;
        }

        var rule = await db.Rules.SingleOrDefaultAsync(row => row.Id == request.Id && row.PropertyId == tenant.PropertyId && !row.IsDeleted, cancellationToken);
        if (rule is null)
        {
            return AutomationErrors.RuleNotFound;
        }

        var now = clock.UtcNow;
        rule.Delete(me, now);
        db.RuleVersions.Add(rule.Snapshot(now));
        return await RuleChecks.SaveAsync(db, cancellationToken) is { } conflict ? conflict : Result.Success();
    }
}

// ---------- CreateRuleFromTemplate ----------

/// <summary>A template saved as an ordinary rule (ADR-0035 §10), under the same checks; the name defaults to the template's.</summary>
internal sealed record CreateRuleFromTemplate(string Key, string? Name, bool IsEnabled) : ICommand<Result<RuleResponse>>;

internal sealed class CreateRuleFromTemplateHandler(IDispatcher dispatcher) : ICommandHandler<CreateRuleFromTemplate, Result<RuleResponse>>
{
    public async Task<Result<RuleResponse>> HandleAsync(CreateRuleFromTemplate request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (RuleTemplates.Find(request.Key) is not { } template)
        {
            return AutomationErrors.TemplateNotFound;
        }

        using var conditions = template.Conditions is null ? null : JsonDocument.Parse(template.Conditions);
        using var actions = JsonDocument.Parse(template.Actions);
        var name = string.IsNullOrWhiteSpace(request.Name) ? template.Name : request.Name;
        return await dispatcher.SendAsync(
            new SaveRule(null, name, template.Trigger, conditions?.RootElement.Clone(), actions.RootElement.Clone(), request.IsEnabled, null, template.Key), cancellationToken);
    }
}

/// <summary>The checks every save shares: AU6 and AU8.</summary>
internal static class RuleChecks
{
    public static Result<RuleDefinition> Read(AutomationRule rule)
    {
        using var conditions = rule.Conditions is null ? null : JsonDocument.Parse(rule.Conditions);
        using var actions = JsonDocument.Parse(rule.Actions);
        return RuleReader.Read(rule.Trigger, conditions?.RootElement, actions.RootElement);
    }

    public static async Task<Error?> CheckAsync(
        AutomationDbContext db, IPermissionResolver permissions, BuildingBlocks.Tenancy.PropertyId propertyId, Guid? ruleId, string name, RuleDefinition definition, bool enabled, CancellationToken cancellationToken)
    {
        // AU6: the saver may do every action themselves.
        var mine = await permissions.GetPermissionsAsync(cancellationToken);
        var missing = definition.Actions
            .Select((action, index) => (index, permission: ActionCatalog.Find(action.Type)!.Permission))
            .Where(pair => !mine.Contains(pair.permission))
            .Select(pair => pair.index)
            .ToList();
        if (missing.Count > 0)
        {
            return AutomationErrors.ActionsNotPermitted(missing);
        }

        if (LoopAnalysis.TriggersItself(definition))
        {
            return AutomationErrors.TriggersItself;
        }

        if (!enabled)
        {
            return null;
        }

        // AU8: no cycle with the property's other enabled rules.
        var others = new List<RuleNode>();
        foreach (var other in await db.Rules.AsNoTracking().Where(row => row.PropertyId == propertyId && row.IsEnabled && !row.IsDeleted && row.Id != ruleId).ToListAsync(cancellationToken))
        {
            if (Read(other) is { IsSuccess: true } read)
            {
                others.Add(new RuleNode(other.Id, other.Name, read.Value));
            }
        }

        var cycle = LoopAnalysis.FindCycle(new RuleNode(ruleId ?? Guid.Empty, name, definition), others);
        return cycle.Count > 0 ? AutomationErrors.Cycle(cycle.Select(node => node.Name)) : null;
    }

    public static async Task<Error?> SaveAsync(AutomationDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return AutomationErrors.RuleChanged;
        }
    }
}

using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Automation.Domain;

/// <summary>
/// A property's rule (ADR-0035 §3): "when <see cref="Trigger"/> and <see cref="Conditions"/> then <see cref="Actions"/>",
/// stored in its normalised DSL form. <see cref="OwnerId"/> is the user who last saved it — the rule acts as them (AU9).
/// Every save is a new <see cref="Version"/> (AU4) with a <see cref="AutomationRuleVersion"/> row. Audited.
/// </summary>
[Audited]
internal sealed class AutomationRule
{
    private AutomationRule()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Trigger { get; private set; } = string.Empty;

    /// <summary>The conditions as JSON (<c>jsonb</c>); <see langword="null"/> without conditions.</summary>
    public string? Conditions { get; private set; }

    /// <summary>The actions as a JSON array (<c>jsonb</c>).</summary>
    public string Actions { get; private set; } = "[]";

    public bool IsEnabled { get; private set; }

    /// <summary>Deleted rules are kept (their executions refer to them) and never run again.</summary>
    public bool IsDeleted { get; private set; }

    public int Version { get; private set; }

    public string? TemplateKey { get; private set; }

    public UserId OwnerId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>PostgreSQL <c>xmin</c>: two managers saving the same rule — the second must reload.</summary>
    public uint RowVersion { get; private set; }

    public static AutomationRule Create(
        TenantId tenantId, PropertyId propertyId, string name, string trigger, string? conditions, string actions, bool enabled, string? templateKey, UserId owner, DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            TenantId = tenantId,
            PropertyId = propertyId,
            Name = name,
            Trigger = trigger,
            Conditions = conditions,
            Actions = actions,
            IsEnabled = enabled,
            TemplateKey = templateKey,
            Version = 1,
            OwnerId = owner,
            CreatedAt = now,
            UpdatedAt = now,
        };

    public void Update(string name, string trigger, string? conditions, string actions, bool enabled, UserId owner, DateTimeOffset now)
    {
        Name = name;
        Trigger = trigger;
        Conditions = conditions;
        Actions = actions;
        IsEnabled = enabled;
        Saved(owner, now);
    }

    public void SetEnabled(bool enabled, UserId owner, DateTimeOffset now)
    {
        IsEnabled = enabled;
        Saved(owner, now);
    }

    public void Delete(UserId by, DateTimeOffset now)
    {
        IsEnabled = false;
        IsDeleted = true;
        Saved(by, now);
    }

    public AutomationRuleVersion Snapshot(DateTimeOffset now) => AutomationRuleVersion.Of(this, now);

    private void Saved(UserId owner, DateTimeOffset now)
    {
        OwnerId = owner;
        UpdatedAt = now;
        Version++;
    }
}

/// <summary>One saved version of a rule (AU4): what an execution of that version ran. Insert-only.</summary>
internal sealed class AutomationRuleVersion
{
    private AutomationRuleVersion()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid RuleId { get; private set; }

    public int Version { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Trigger { get; private set; } = string.Empty;

    public string? Conditions { get; private set; }

    public string Actions { get; private set; } = "[]";

    public bool IsEnabled { get; private set; }

    public bool IsDeleted { get; private set; }

    public UserId SavedBy { get; private set; }

    public DateTimeOffset SavedAt { get; private set; }

    public static AutomationRuleVersion Of(AutomationRule rule, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        TenantId = rule.TenantId,
        PropertyId = rule.PropertyId,
        RuleId = rule.Id,
        Version = rule.Version,
        Name = rule.Name,
        Trigger = rule.Trigger,
        Conditions = rule.Conditions,
        Actions = rule.Actions,
        IsEnabled = rule.IsEnabled,
        IsDeleted = rule.IsDeleted,
        SavedBy = rule.OwnerId,
        SavedAt = now,
    };
}

/// <summary>A property's automation limits (AU3, AU7); defaults when the property has no row.</summary>
internal sealed class AutomationSettings
{
    public const int DefaultRuleHourlyLimit = 30;
    public const int DefaultPropertyHourlyLimit = 200;

    private AutomationSettings()
    {
    }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public int RuleHourlyLimit { get; private set; } = DefaultRuleHourlyLimit;

    public int PropertyHourlyLimit { get; private set; } = DefaultPropertyHourlyLimit;

    public uint RowVersion { get; private set; }

    public static AutomationSettings Defaults(TenantId tenantId, PropertyId propertyId) => new() { TenantId = tenantId, PropertyId = propertyId };

    public void Set(int ruleHourlyLimit, int propertyHourlyLimit)
    {
        RuleHourlyLimit = ruleHourlyLimit;
        PropertyHourlyLimit = propertyHourlyLimit;
    }
}

using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Dsl;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Automation.Infrastructure.Configurations;

internal sealed class AutomationRuleConfiguration : IEntityTypeConfiguration<AutomationRule>
{
    public void Configure(EntityTypeBuilder<AutomationRule> builder)
    {
        builder.ToTable("rules");
        builder.HasKey(rule => rule.Id);
        builder.Property(rule => rule.Name).HasMaxLength(Limits.MaxNameLength);
        builder.Property(rule => rule.Trigger).HasMaxLength(80);
        builder.Property(rule => rule.Conditions).HasColumnType("jsonb");
        builder.Property(rule => rule.Actions).HasColumnType("jsonb");
        builder.Property(rule => rule.TemplateKey).HasMaxLength(64);
        builder.Property(rule => rule.RowVersion).IsRowVersion();
        // The engine's read per event: the property's enabled rules for one trigger.
        builder.HasIndex(rule => new { rule.TenantId, rule.PropertyId, rule.Trigger });
    }
}

internal sealed class AutomationRuleVersionConfiguration : IEntityTypeConfiguration<AutomationRuleVersion>
{
    public void Configure(EntityTypeBuilder<AutomationRuleVersion> builder)
    {
        builder.ToTable("rule_versions");
        builder.HasKey(version => version.Id);
        builder.Property(version => version.Name).HasMaxLength(Limits.MaxNameLength);
        builder.Property(version => version.Trigger).HasMaxLength(80);
        builder.Property(version => version.Conditions).HasColumnType("jsonb");
        builder.Property(version => version.Actions).HasColumnType("jsonb");
        builder.HasIndex(version => new { version.TenantId, version.RuleId, version.Version }).IsUnique();
    }
}

internal sealed class AutomationExecutionConfiguration : IEntityTypeConfiguration<AutomationExecution>
{
    public void Configure(EntityTypeBuilder<AutomationExecution> builder)
    {
        builder.ToTable("executions");
        builder.HasKey(execution => execution.Id);
        builder.Property(execution => execution.RuleName).HasMaxLength(Limits.MaxNameLength);
        builder.Property(execution => execution.TriggerEventType).HasMaxLength(80);
        builder.Property(execution => execution.CorrelationId).HasMaxLength(128);
        builder.Property(execution => execution.Status).HasConversion<string>().HasMaxLength(24);
        builder.Property(execution => execution.Code).HasMaxLength(80);
        builder.Property(execution => execution.ResultsJson).HasColumnName("results").HasColumnType("jsonb");
        builder.Ignore(execution => execution.Results);
        builder.Ignore(execution => execution.IsFinished);
        builder.Property(execution => execution.RowVersion).IsRowVersion();

        // AU10: one execution per rule and triggering event — a duplicate delivery or a retry finds it.
        builder.HasIndex(execution => new { execution.TenantId, execution.RuleId, execution.TriggerEventId }).IsUnique();

        // AU3/AU7 counts and the history pages.
        builder.HasIndex(execution => new { execution.PropertyId, execution.CreatedAt });
        builder.HasIndex(execution => new { execution.RuleId, execution.CreatedAt });
    }
}

internal sealed class AutomationSettingsConfiguration : IEntityTypeConfiguration<AutomationSettings>
{
    public void Configure(EntityTypeBuilder<AutomationSettings> builder)
    {
        builder.ToTable("settings");
        builder.HasKey(settings => settings.PropertyId);
        builder.Property(settings => settings.RowVersion).IsRowVersion();
    }
}

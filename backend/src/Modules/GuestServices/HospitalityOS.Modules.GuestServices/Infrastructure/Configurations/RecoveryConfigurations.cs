using System.Text.Json;
using HospitalityOS.Modules.GuestServices.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.GuestServices.Infrastructure.Configurations;

internal sealed class RecoverySettingsConfiguration : IEntityTypeConfiguration<RecoverySettings>
{
    public void Configure(EntityTypeBuilder<RecoverySettings> builder)
    {
        builder.ToTable("recovery_settings");
        builder.HasKey(settings => settings.PropertyId);
        builder.Property(settings => settings.Weights)
            .HasColumnType("jsonb")
            .HasConversion(
                weights => JsonSerializer.Serialize(weights, JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<Dictionary<string, int>>(json, JsonSerializerOptions.Default) ?? new Dictionary<string, int>(),
                new ValueComparer<Dictionary<string, int>>(
                    (left, right) => left!.Count == right!.Count && !left.Except(right).Any(),
                    weights => weights.Aggregate(0, (hash, pair) => HashCode.Combine(hash, pair.Key, pair.Value)),
                    weights => new Dictionary<string, int>(weights)));
        builder.Property(settings => settings.OwnerAlertAmount).HasColumnType("numeric(19,4)").HasDefaultValue(RecoverySettings.DefaultOwnerAlertAmount);
        builder.Property(settings => settings.RowVersion).IsRowVersion();
    }
}

internal sealed class RecoverySignalConfiguration : IEntityTypeConfiguration<RecoverySignal>
{
    public void Configure(EntityTypeBuilder<RecoverySignal> builder)
    {
        builder.ToTable("recovery_signals");
        builder.HasKey(signal => signal.Id);
        builder.Property(signal => signal.Id).ValueGeneratedNever();
        builder.Property(signal => signal.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(signal => signal.Key).HasMaxLength(64);
        builder.HasIndex(signal => new { signal.TenantId, signal.Key }).IsUnique();
        builder.HasIndex(signal => new { signal.StayId, signal.OccurredAt });
    }
}

internal sealed class RecoveryCaseConfiguration : IEntityTypeConfiguration<RecoveryCase>
{
    public void Configure(EntityTypeBuilder<RecoveryCase> builder)
    {
        builder.ToTable("recovery_cases");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.Resolution).HasMaxLength(RecoveryCase.NoteMaxLength);
        builder.Property(row => row.RowVersion).IsRowVersion();

        // S5: exactly one open case per stay — also when two scans run at the same moment.
        builder.HasIndex(row => new { row.TenantId, row.StayId }).IsUnique().HasFilter("status = 'Open'");
        builder.HasIndex(row => new { row.PropertyId, row.Status, row.OpenedAt });
    }
}

internal sealed class RecoveryActionConfiguration : IEntityTypeConfiguration<RecoveryAction>
{
    public void Configure(EntityTypeBuilder<RecoveryAction> builder)
    {
        builder.ToTable("recovery_actions");
        builder.HasKey(action => action.Id);
        builder.Property(action => action.Id).ValueGeneratedNever();
        builder.Property(action => action.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(action => action.Status).HasConversion<string>().HasMaxLength(24);
        builder.Property(action => action.Text).HasMaxLength(RecoveryAction.TextMaxLength);
        builder.Property(action => action.Amount).HasColumnType("numeric(19,4)");
        builder.Property(action => action.Currency).HasColumnType("char(3)");
        builder.Property(action => action.RowVersion).IsRowVersion();
        builder.HasIndex(action => new { action.CaseId, action.CreatedAt });
        builder.HasIndex(action => new { action.PropertyId, action.Status });
    }
}

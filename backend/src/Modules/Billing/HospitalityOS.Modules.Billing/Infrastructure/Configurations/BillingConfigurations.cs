using HospitalityOS.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Billing.Infrastructure.Configurations;

internal sealed class FolioConfiguration : IEntityTypeConfiguration<Folio>
{
    public void Configure(EntityTypeBuilder<Folio> builder)
    {
        builder.ToTable("folios");
        builder.HasKey(folio => folio.Id);
        builder.Property(folio => folio.Id).ValueGeneratedNever();
        builder.Property(folio => folio.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(folio => folio.Currency).HasColumnType("char(3)");
        builder.Property(folio => folio.Balance).HasColumnType("numeric(19,4)");
        builder.Property(folio => folio.RowVersion).IsRowVersion();
        builder.Ignore(folio => folio.IsOpen);

        // One folio per stay (v1, entities.md).
        builder.HasIndex(folio => new { folio.TenantId, folio.StayId }).IsUnique();
    }
}

internal sealed class FolioEntryConfiguration : IEntityTypeConfiguration<FolioEntry>
{
    public void Configure(EntityTypeBuilder<FolioEntry> builder)
    {
        builder.ToTable("folio_entries", table =>
        {
            table.HasCheckConstraint("ck_folio_entries_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_folio_entries_reversal", "(type = 'Reversal') = (reverses_entry_id IS NOT NULL AND reversed_type IS NOT NULL)");
        });
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(entry => entry.ReversedType).HasConversion<string>().HasMaxLength(32);
        builder.Property(entry => entry.Category).HasConversion<string>().HasMaxLength(32);
        builder.Property(entry => entry.PaymentMethod).HasConversion<string>().HasMaxLength(32);
        builder.Property(entry => entry.Description).HasMaxLength(FolioEntry.DescriptionMaxLength);
        builder.Property(entry => entry.PaymentReference).HasMaxLength(FolioEntry.ReferenceMaxLength);
        builder.Property(entry => entry.SourceType).HasMaxLength(FolioEntry.SourceMaxLength);
        builder.Property(entry => entry.SourceId).HasMaxLength(FolioEntry.SourceMaxLength);
        builder.Ignore(entry => entry.SignedAmount);
        builder.ComplexProperty(entry => entry.Amount, money =>
        {
            money.Property(value => value.Amount).HasColumnName("amount").HasColumnType("numeric(19,4)");
            money.Property(value => value.Currency).HasColumnName("currency").HasColumnType("char(3)");
        });

        builder.HasOne<Folio>().WithMany().HasForeignKey(entry => entry.FolioId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(entry => new { entry.TenantId, entry.FolioId });

        // B3: each source posts at most once (room charge source = stay + business date).
        builder.HasIndex(entry => new { entry.TenantId, entry.SourceType, entry.SourceId })
            .IsUnique()
            .HasFilter("source_type IS NOT NULL")
            .HasDatabaseName("ux_folio_entries_source");

        // B1: an entry is reversed at most once.
        builder.HasIndex(entry => new { entry.TenantId, entry.ReversesEntryId })
            .IsUnique()
            .HasFilter("reverses_entry_id IS NOT NULL")
            .HasDatabaseName("ux_folio_entries_reversed_once");
    }
}

internal sealed class LateChargeConfiguration : IEntityTypeConfiguration<LateCharge>
{
    public void Configure(EntityTypeBuilder<LateCharge> builder)
    {
        builder.ToTable("late_charges", table => table.HasCheckConstraint("ck_late_charges_amount_positive", "amount > 0"));
        builder.HasKey(charge => charge.Id);
        builder.Property(charge => charge.Id).ValueGeneratedNever();
        builder.Property(charge => charge.Kind).HasConversion<string>().HasMaxLength(32);
        builder.Property(charge => charge.Category).HasConversion<string>().HasMaxLength(32);
        builder.Property(charge => charge.Description).HasMaxLength(FolioEntry.DescriptionMaxLength);
        builder.Property(charge => charge.SourceType).HasMaxLength(FolioEntry.SourceMaxLength);
        builder.Property(charge => charge.SourceId).HasMaxLength(FolioEntry.SourceMaxLength);
        builder.Property(charge => charge.RoomNumber).HasMaxLength(32);
        builder.ComplexProperty(charge => charge.Amount, money =>
        {
            money.Property(value => value.Amount).HasColumnName("amount").HasColumnType("numeric(19,4)");
            money.Property(value => value.Currency).HasColumnName("currency").HasColumnType("char(3)");
        });

        builder.HasOne<Folio>().WithMany().HasForeignKey(charge => charge.FolioId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(charge => new { charge.TenantId, charge.PropertyId, charge.RecordedAt });
        builder.HasIndex(charge => new { charge.TenantId, charge.StayId });

        // B7: one late charge (and one late credit) per source, never twice.
        builder.HasIndex(charge => new { charge.TenantId, charge.Kind, charge.SourceType, charge.SourceId })
            .IsUnique()
            .HasDatabaseName("ux_late_charges_source");
    }
}

internal sealed class LateChargeResolutionConfiguration : IEntityTypeConfiguration<LateChargeResolution>
{
    public void Configure(EntityTypeBuilder<LateChargeResolution> builder)
    {
        builder.ToTable("late_charge_resolutions", table =>
        {
            table.HasCheckConstraint("ck_late_charge_resolutions_settled", "(outcome = 'Settled') = (payment_method IS NOT NULL)");
            table.HasCheckConstraint("ck_late_charge_resolutions_reason", "outcome = 'Settled' OR reason IS NOT NULL");
        });
        builder.HasKey(resolution => resolution.Id);
        builder.Property(resolution => resolution.Id).ValueGeneratedNever();
        builder.Property(resolution => resolution.Outcome).HasConversion<string>().HasMaxLength(32);
        builder.Property(resolution => resolution.PaymentMethod).HasConversion<string>().HasMaxLength(32);
        builder.Property(resolution => resolution.PaymentReference).HasMaxLength(FolioEntry.ReferenceMaxLength);
        builder.Property(resolution => resolution.Reason).HasMaxLength(LateChargeResolution.ReasonMaxLength);

        builder.HasOne<LateCharge>().WithMany().HasForeignKey(resolution => resolution.LateChargeId).OnDelete(DeleteBehavior.Restrict);

        // B7: a late charge is resolved once — a settle racing a write-off or a cancellation lets exactly one win.
        builder.HasIndex(resolution => new { resolution.TenantId, resolution.LateChargeId })
            .IsUnique()
            .HasDatabaseName("ux_late_charge_resolutions_once");
    }
}

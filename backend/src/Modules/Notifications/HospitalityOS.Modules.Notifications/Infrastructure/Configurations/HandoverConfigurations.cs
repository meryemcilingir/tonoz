using HospitalityOS.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Notifications.Infrastructure.Configurations;

internal sealed class OpenItemConfiguration : IEntityTypeConfiguration<OpenItem>
{
    public void Configure(EntityTypeBuilder<OpenItem> builder)
    {
        builder.ToTable("open_items");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(item => item.RoomNumber).HasMaxLength(16);
        builder.Property(item => item.Detail).HasMaxLength(64);
        builder.Property(item => item.Amount).HasPrecision(19, 4);
        builder.Property(item => item.Currency).HasMaxLength(3);
        builder.HasIndex(item => new { item.TenantId, item.Kind, item.SourceId }).IsUnique();
        builder.HasIndex(item => new { item.PropertyId, item.ClosedAt });
    }
}

internal sealed class HandoverConfiguration : IEntityTypeConfiguration<Handover>
{
    public void Configure(EntityTypeBuilder<Handover> builder)
    {
        builder.ToTable("handovers");
        builder.HasKey(handover => handover.Id);
        builder.Property(handover => handover.Id).ValueGeneratedNever();
        builder.Property(handover => handover.Shift).HasConversion<string>().HasMaxLength(16);
        builder.Property(handover => handover.Note).HasMaxLength(Handover.NoteMaxLength);
        builder.Property(handover => handover.RowVersion).IsRowVersion();
        builder.Ignore(handover => handover.IsApproved);
        builder.HasIndex(handover => new { handover.TenantId, handover.PropertyId, handover.PreparedAt });
    }
}

internal sealed class HandoverItemConfiguration : IEntityTypeConfiguration<HandoverItem>
{
    public void Configure(EntityTypeBuilder<HandoverItem> builder)
    {
        builder.ToTable("handover_items");
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(item => item.RoomNumber).HasMaxLength(16);
        builder.Property(item => item.Detail).HasMaxLength(64);
        builder.Property(item => item.Amount).HasPrecision(19, 4);
        builder.Property(item => item.Currency).HasMaxLength(3);
        builder.HasOne<Handover>().WithMany().HasForeignKey(item => item.HandoverId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(item => new { item.TenantId, item.HandoverId });
    }
}

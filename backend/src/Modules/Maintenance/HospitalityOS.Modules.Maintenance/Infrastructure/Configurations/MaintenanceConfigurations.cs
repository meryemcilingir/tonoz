using HospitalityOS.Modules.Maintenance.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Maintenance.Infrastructure.Configurations;

internal sealed class WorkOrderConfiguration : IEntityTypeConfiguration<WorkOrder>
{
    public void Configure(EntityTypeBuilder<WorkOrder> builder)
    {
        builder.ToTable("work_orders");
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.Property(order => order.Category).HasConversion<string>().HasMaxLength(32);
        builder.Property(order => order.Priority).HasConversion<string>().HasMaxLength(32);
        builder.Property(order => order.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(order => order.Description).HasMaxLength(WorkOrder.TextMaxLength);
        builder.Property(order => order.Location).HasMaxLength(WorkOrder.LocationMaxLength);
        builder.Property(order => order.RowVersion).IsRowVersion();
        builder.Property(order => order.AutomationRuleName).HasMaxLength(120);
        builder.Ignore(order => order.Automation);
        builder.Ignore(order => order.CanBeAssigned);
        builder.HasIndex(order => new { order.TenantId, order.PropertyId, order.Status });
        builder.HasIndex(order => new { order.TenantId, order.AssigneeId });
    }
}

internal sealed class OperationalPeriodConfiguration : IEntityTypeConfiguration<OperationalPeriod>
{
    public void Configure(EntityTypeBuilder<OperationalPeriod> builder)
    {
        builder.ToTable("operational_periods", table =>
        {
            table.HasCheckConstraint("ck_operational_periods_state", "state IN ('OutOfOrder', 'OutOfService')");
            table.HasCheckConstraint("ck_operational_periods_range", "to_date IS NULL OR to_date >= from_date");
            table.HasCheckConstraint("ck_operational_periods_ooo_end", "state <> 'OutOfOrder' OR to_date IS NOT NULL");
        });
        builder.HasKey(period => period.Id);
        builder.Property(period => period.Id).ValueGeneratedNever();
        builder.Property(period => period.State).HasConversion<string>().HasMaxLength(32);
        builder.Property(period => period.From).HasColumnName("from_date");
        builder.Property(period => period.To).HasColumnName("to_date");
        builder.Property(period => period.Reason).HasMaxLength(OperationalPeriod.ReasonMaxLength);
        builder.Ignore(period => period.IsReturned);
        builder.HasIndex(period => new { period.TenantId, period.PropertyId, period.RoomId });

        // The EXCLUDE constraint (no overlapping periods per room) is created in the migration (btree_gist).
    }
}

internal sealed class MaintenanceBusinessDateConfiguration : IEntityTypeConfiguration<MaintenanceBusinessDate>
{
    public void Configure(EntityTypeBuilder<MaintenanceBusinessDate> builder)
    {
        builder.ToTable("business_dates");
        builder.HasKey(copy => copy.PropertyId);
        builder.Property(copy => copy.PropertyId).ValueGeneratedNever();
        builder.HasIndex(copy => new { copy.TenantId, copy.PropertyId }).IsUnique();
    }
}

internal sealed class WorkOrderPhotoConfiguration : IEntityTypeConfiguration<WorkOrderPhoto>
{
    public void Configure(EntityTypeBuilder<WorkOrderPhoto> builder)
    {
        builder.ToTable("work_order_photos");
        builder.HasKey(photo => photo.Id);
        builder.Property(photo => photo.Id).ValueGeneratedNever();
        builder.Property(photo => photo.StorageKey).HasMaxLength(300);
        builder.Ignore(photo => photo.Key);
        builder.HasOne<WorkOrder>().WithMany().HasForeignKey(photo => photo.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(photo => new { photo.TenantId, photo.WorkOrderId, photo.UploadedAt });
        builder.HasIndex(photo => photo.StorageKey).IsUnique();
    }
}

internal sealed class WorkOrderPhotoDeletionConfiguration : IEntityTypeConfiguration<WorkOrderPhotoDeletion>
{
    public void Configure(EntityTypeBuilder<WorkOrderPhotoDeletion> builder)
    {
        builder.ToTable("work_order_photo_deletions");
        builder.HasKey(deletion => deletion.Id);
        builder.Property(deletion => deletion.Id).ValueGeneratedNever();
        builder.Property(deletion => deletion.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(deletion => deletion.Reason).HasMaxLength(WorkOrderPhotoDeletion.ReasonMaxLength);
        builder.HasOne<WorkOrder>().WithMany().HasForeignKey(deletion => deletion.WorkOrderId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(deletion => deletion.PhotoId).IsUnique(); // a photo is deleted once
        builder.HasIndex(deletion => new { deletion.TenantId, deletion.WorkOrderId });
    }
}

internal sealed class RequestTranslationCopyConfiguration : IEntityTypeConfiguration<RequestTranslationCopy>
{
    public void Configure(EntityTypeBuilder<RequestTranslationCopy> builder)
    {
        builder.ToTable("request_translations");
        builder.HasKey(copy => new { copy.TenantId, copy.RequestId });
        builder.Property(copy => copy.Status).HasMaxLength(16);
        builder.Property(copy => copy.Text).HasMaxLength(WorkOrder.TextMaxLength);
        builder.Property(copy => copy.Language).HasMaxLength(8);
    }
}

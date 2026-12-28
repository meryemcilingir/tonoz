using HospitalityOS.Modules.Housekeeping.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.Housekeeping.Infrastructure.Configurations;

internal sealed class RoomCleanlinessConfiguration : IEntityTypeConfiguration<RoomCleanliness>
{
    public void Configure(EntityTypeBuilder<RoomCleanliness> builder)
    {
        builder.ToTable("room_cleanliness");
        builder.HasKey(room => new { room.TenantId, room.RoomId });
        builder.Property(room => room.State).HasConversion<string>().HasMaxLength(32);
        builder.Property(room => room.RowVersion).IsRowVersion();
        builder.HasIndex(room => new { room.TenantId, room.PropertyId });
    }
}

internal sealed class CleaningTaskConfiguration : IEntityTypeConfiguration<CleaningTask>
{
    public void Configure(EntityTypeBuilder<CleaningTask> builder)
    {
        builder.ToTable("cleaning_tasks");
        builder.HasKey(task => task.Id);
        builder.Property(task => task.Id).ValueGeneratedNever();
        builder.Property(task => task.Type).HasConversion<string>().HasMaxLength(32);
        builder.Property(task => task.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(task => task.Notes).HasMaxLength(CleaningTask.NotesMaxLength);
        builder.Property(task => task.RowVersion).IsRowVersion();
        builder.Property(task => task.AutomationRuleName).HasMaxLength(120);
        builder.Ignore(task => task.Automation);
        builder.Ignore(task => task.IsActive);

        builder.HasIndex(task => new { task.TenantId, task.PropertyId, task.Status });
        builder.HasIndex(task => new { task.TenantId, task.AssigneeId });
        builder.HasIndex(task => new { task.TenantId, task.SourceRequestId });

        // H1: one departure task per stay (per room it leaves: a room move cleans the old room, check-out the last one).
        builder.HasIndex(task => new { task.TenantId, task.StayId, task.RoomId })
            .IsUnique()
            .HasFilter("type = 'Departure'")
            .HasDatabaseName("ux_cleaning_tasks_departure");

        // One stayover task per stay and business date (generated when the business date advances).
        builder.HasIndex(task => new { task.TenantId, task.StayId, task.BusinessDate })
            .IsUnique()
            .HasFilter("type = 'Stayover'")
            .HasDatabaseName("ux_cleaning_tasks_stayover");
    }
}

internal sealed class InspectionConfiguration : IEntityTypeConfiguration<Inspection>
{
    public void Configure(EntityTypeBuilder<Inspection> builder)
    {
        builder.ToTable("inspections");
        builder.HasKey(inspection => inspection.Id);
        builder.Property(inspection => inspection.Id).ValueGeneratedNever();
        builder.Property(inspection => inspection.Result).HasConversion<string>().HasMaxLength(32);
        builder.Property(inspection => inspection.Notes).HasMaxLength(Inspection.NotesMaxLength);
        builder.HasOne<CleaningTask>().WithMany().HasForeignKey(inspection => inspection.CleaningTaskId).OnDelete(DeleteBehavior.Restrict);

        // One inspection per task.
        builder.HasIndex(inspection => new { inspection.TenantId, inspection.CleaningTaskId }).IsUnique();
    }
}

internal sealed class TaskCancellationConfiguration : IEntityTypeConfiguration<TaskCancellation>
{
    public void Configure(EntityTypeBuilder<TaskCancellation> builder)
    {
        builder.ToTable("task_cancellations");
        builder.HasKey(cancellation => cancellation.Id);
        builder.Property(cancellation => cancellation.Id).ValueGeneratedNever();
        builder.Property(cancellation => cancellation.PreviousStatus).HasMaxLength(32);
        builder.Property(cancellation => cancellation.Reason).HasMaxLength(TaskCancellation.ReasonMaxLength);
        builder.HasIndex(cancellation => new { cancellation.TenantId, cancellation.CleaningTaskId });
    }
}

internal sealed class InHouseStayConfiguration : IEntityTypeConfiguration<InHouseStay>
{
    public void Configure(EntityTypeBuilder<InHouseStay> builder)
    {
        builder.ToTable("in_house_stays");
        builder.HasKey(stay => new { stay.TenantId, stay.StayId });
        builder.HasIndex(stay => new { stay.TenantId, stay.PropertyId });
    }
}

internal sealed class ExpectedArrivalConfiguration : IEntityTypeConfiguration<ExpectedArrival>
{
    public void Configure(EntityTypeBuilder<ExpectedArrival> builder)
    {
        builder.ToTable("expected_arrivals");
        builder.HasKey(arrival => new { arrival.TenantId, arrival.LineId });
        builder.Property(arrival => arrival.From).HasColumnName("from_date");
        builder.Property(arrival => arrival.To).HasColumnName("to_date");
        builder.HasIndex(arrival => new { arrival.TenantId, arrival.PropertyId, arrival.RoomId });
    }
}

internal sealed class HousekeepingBusinessDateConfiguration : IEntityTypeConfiguration<HousekeepingBusinessDate>
{
    public void Configure(EntityTypeBuilder<HousekeepingBusinessDate> builder)
    {
        builder.ToTable("business_dates");
        builder.HasKey(date => new { date.TenantId, date.PropertyId });
    }
}

internal sealed class RoomPrivacyCopyConfiguration : IEntityTypeConfiguration<RoomPrivacyCopy>
{
    public void Configure(EntityTypeBuilder<RoomPrivacyCopy> builder)
    {
        builder.ToTable("room_privacy");
        builder.HasKey(privacy => new { privacy.TenantId, privacy.RoomId });
        builder.Property(privacy => privacy.State).HasConversion<string>().HasMaxLength(16);
    }
}

internal sealed class EarlyCheckInConfiguration : IEntityTypeConfiguration<EarlyCheckIn>
{
    public void Configure(EntityTypeBuilder<EarlyCheckIn> builder)
    {
        builder.ToTable("early_check_ins");
        builder.HasKey(early => new { early.TenantId, early.RequestId, early.LineId });
        builder.HasIndex(early => new { early.TenantId, early.LineId });
    }
}

internal sealed class TaskDeferralConfiguration : IEntityTypeConfiguration<TaskDeferral>
{
    public void Configure(EntityTypeBuilder<TaskDeferral> builder)
    {
        builder.ToTable("task_deferrals");
        builder.HasKey(deferral => deferral.Id);
        builder.Property(deferral => deferral.Id).ValueGeneratedNever();
        builder.Property(deferral => deferral.Reason).HasMaxLength(32);
        builder.HasOne<CleaningTask>().WithMany().HasForeignKey(deferral => deferral.CleaningTaskId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(deferral => new { deferral.TenantId, deferral.CleaningTaskId });
    }
}

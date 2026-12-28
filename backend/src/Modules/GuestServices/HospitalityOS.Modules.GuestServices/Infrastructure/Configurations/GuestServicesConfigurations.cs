using HospitalityOS.Modules.GuestServices.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.GuestServices.Infrastructure.Configurations;

internal sealed class ServiceRequestConfiguration : IEntityTypeConfiguration<ServiceRequest>
{
    public void Configure(EntityTypeBuilder<ServiceRequest> builder)
    {
        builder.ToTable("service_requests");
        builder.HasKey(request => request.Id);
        builder.Property(request => request.Id).ValueGeneratedNever();
        builder.Property(request => request.Category).HasConversion<string>().HasMaxLength(32);
        builder.Property(request => request.Department).HasConversion<string>().HasMaxLength(32);
        builder.Property(request => request.Channel).HasConversion<string>().HasMaxLength(16);
        builder.Property(request => request.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(request => request.Priority).HasConversion<string>().HasMaxLength(16);
        builder.Property(request => request.Description).HasMaxLength(ServiceRequest.DescriptionMaxLength);
        builder.Property(request => request.Language).HasMaxLength(8);
        builder.Property(request => request.ReservationLineIds).HasColumnType("uuid[]");
        builder.Property(request => request.Level2AfterMinutes).HasColumnName("level2_after_minutes");
        builder.Property(request => request.RowVersion).IsRowVersion();
        builder.Property(request => request.AutomationRuleName).HasMaxLength(120);
        builder.Ignore(request => request.Automation);
        builder.Ignore(request => request.IsActive);
        builder.Ignore(request => request.WithinSla);

        builder.HasIndex(request => new { request.TenantId, request.PropertyId, request.Status, request.DueAt });
        builder.HasIndex(request => new { request.TenantId, request.StayId, request.CreatedAt });
        builder.HasIndex(request => new { request.TenantId, request.ReservationId });
    }
}

internal sealed class RequestEscalationConfiguration : IEntityTypeConfiguration<RequestEscalation>
{
    public void Configure(EntityTypeBuilder<RequestEscalation> builder)
    {
        builder.ToTable("request_escalations");

        // S3: each level at most once per request — the key, not the code, guarantees it.
        builder.HasKey(escalation => new { escalation.TenantId, escalation.RequestId, escalation.Level });
        builder.HasOne<ServiceRequest>().WithMany().HasForeignKey(escalation => escalation.RequestId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SlaPolicyConfiguration : IEntityTypeConfiguration<SlaPolicy>
{
    public void Configure(EntityTypeBuilder<SlaPolicy> builder)
    {
        builder.ToTable("sla_policies", table => table.HasCheckConstraint("ck_sla_policies_minutes", $"target_minutes BETWEEN {SlaPolicy.MinMinutes} AND {SlaPolicy.MaxMinutes} AND level2_after_minutes BETWEEN {SlaPolicy.MinMinutes} AND {SlaPolicy.MaxMinutes}"));
        builder.HasKey(policy => new { policy.TenantId, policy.PropertyId, policy.Category });
        builder.Property(policy => policy.Level2AfterMinutes).HasColumnName("level2_after_minutes");
        builder.Property(policy => policy.Category).HasConversion<string>().HasMaxLength(32);
    }
}

internal sealed class CategoryRouteConfiguration : IEntityTypeConfiguration<CategoryRoute>
{
    public void Configure(EntityTypeBuilder<CategoryRoute> builder)
    {
        builder.ToTable("category_routes");
        builder.HasKey(route => new { route.TenantId, route.PropertyId, route.Category });
        builder.Property(route => route.Category).HasConversion<string>().HasMaxLength(32);
        builder.Property(route => route.Department).HasConversion<string>().HasMaxLength(32);
    }
}

internal sealed class StayRequestGateConfiguration : IEntityTypeConfiguration<StayRequestGate>
{
    public void Configure(EntityTypeBuilder<StayRequestGate> builder)
    {
        builder.ToTable("stay_request_gates");
        builder.HasKey(gate => new { gate.TenantId, gate.StayId });
    }
}

internal sealed class RoomPrivacyConfiguration : IEntityTypeConfiguration<RoomPrivacy>
{
    public void Configure(EntityTypeBuilder<RoomPrivacy> builder)
    {
        builder.ToTable("room_privacy");
        builder.HasKey(privacy => new { privacy.TenantId, privacy.RoomId });
        builder.Property(privacy => privacy.State).HasConversion<string>().HasMaxLength(16);
        builder.HasIndex(privacy => new { privacy.TenantId, privacy.PropertyId, privacy.State });
    }
}

internal sealed class RequestTranslationRecordConfiguration : IEntityTypeConfiguration<RequestTranslationRecord>
{
    public void Configure(EntityTypeBuilder<RequestTranslationRecord> builder)
    {
        builder.ToTable("request_translations");
        builder.HasKey(row => row.RequestId);
        builder.Property(row => row.RequestId).ValueGeneratedNever();
        builder.Property(row => row.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(row => row.Text).HasMaxLength(RequestTranslationRecord.TextMaxLength);
        builder.Property(row => row.Language).HasMaxLength(16);
        builder.HasOne<ServiceRequest>().WithOne().HasForeignKey<RequestTranslationRecord>(row => row.RequestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(row => new { row.TenantId, row.PropertyId });
    }
}

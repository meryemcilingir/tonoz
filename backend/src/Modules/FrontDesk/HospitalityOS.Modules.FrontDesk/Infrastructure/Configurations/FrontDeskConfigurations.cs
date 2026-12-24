using HospitalityOS.Modules.FrontDesk.Domain.BusinessDays;
using HospitalityOS.Modules.FrontDesk.Domain.GuestAccess;
using HospitalityOS.Modules.FrontDesk.Domain.Occupancy;
using HospitalityOS.Modules.FrontDesk.Domain.Stays;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HospitalityOS.Modules.FrontDesk.Infrastructure.Configurations;

internal sealed class BusinessDayConfiguration : IEntityTypeConfiguration<BusinessDay>
{
    public void Configure(EntityTypeBuilder<BusinessDay> builder)
    {
        builder.ToTable("business_days");
        builder.HasKey(day => day.PropertyId);
        builder.Property(day => day.PropertyId).ValueGeneratedNever();
        builder.Property(day => day.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(day => day.RowVersion).IsRowVersion();
        builder.Ignore(day => day.IsOpen);
        builder.HasIndex(day => new { day.TenantId, day.PropertyId }).IsUnique();
    }
}

internal sealed class StayConfiguration : IEntityTypeConfiguration<Stay>
{
    public void Configure(EntityTypeBuilder<Stay> builder)
    {
        builder.ToTable("stays", table => table.HasCheckConstraint("ck_stays_departure_after_arrival", "expected_departure > arrival"));
        builder.HasKey(stay => stay.Id);
        builder.Property(stay => stay.Id).ValueGeneratedNever();
        builder.Property(stay => stay.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(stay => stay.RowVersion).IsRowVersion();
        builder.Ignore(stay => stay.IsInHouse);

        // One stay per reservation line (v0.1): a second check-in of the line fails here even under a race.
        builder.HasIndex(stay => new { stay.TenantId, stay.LineId }).IsUnique();
        builder.HasIndex(stay => new { stay.TenantId, stay.PropertyId, stay.Status });
    }
}

internal sealed class RoomOccupancyConfiguration : IEntityTypeConfiguration<RoomOccupancy>
{
    public void Configure(EntityTypeBuilder<RoomOccupancy> builder)
    {
        builder.ToTable("room_occupancy");
        builder.HasKey(room => new { room.TenantId, room.RoomId });
        builder.Property(room => room.State).HasConversion<string>().HasMaxLength(32);

        // One in-house stay per room, guarded by the database too.
        builder.HasIndex(room => new { room.TenantId, room.StayId }).IsUnique().HasFilter("stay_id IS NOT NULL");
    }
}

internal sealed class CheckInOverrideConfiguration : IEntityTypeConfiguration<CheckInOverride>
{
    public void Configure(EntityTypeBuilder<CheckInOverride> builder)
    {
        builder.ToTable("check_in_overrides");
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.Cleanliness).HasMaxLength(32);
        builder.Property(entry => entry.Reason).HasMaxLength(CheckInOverride.ReasonMaxLength);
        builder.HasIndex(entry => new { entry.TenantId, entry.StayId });
    }
}

internal sealed class GuestAccessTokenConfiguration : IEntityTypeConfiguration<GuestAccessToken>
{
    public void Configure(EntityTypeBuilder<GuestAccessToken> builder)
    {
        builder.ToTable("guest_access_tokens");
        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).ValueGeneratedNever();
        builder.Property(token => token.TokenHash).HasMaxLength(32);
        builder.Property(token => token.Channel).HasConversion<string>().HasMaxLength(32);
        builder.Property(token => token.RevocationReason).HasConversion<string>().HasMaxLength(32);
        builder.HasOne<Stay>().WithMany().HasForeignKey(token => token.StayId).OnDelete(DeleteBehavior.Restrict);

        // Global: a scanned token is located before any tenant is known (ADR-0022, TenantLocator).
        builder.HasIndex(token => token.TokenHash).IsUnique();
        builder.HasIndex(token => new { token.TenantId, token.StayId });
    }
}

internal sealed class GuestVerificationFailureConfiguration : IEntityTypeConfiguration<GuestVerificationFailure>
{
    public void Configure(EntityTypeBuilder<GuestVerificationFailure> builder)
    {
        builder.ToTable("guest_verification_failures");
        builder.HasKey(failure => failure.Id);
        builder.Property(failure => failure.Id).ValueGeneratedNever();
        builder.HasIndex(failure => new { failure.TenantId, failure.RoomId, failure.FailedAt });
    }
}

internal sealed class GuestVerificationReleaseConfiguration : IEntityTypeConfiguration<GuestVerificationRelease>
{
    public void Configure(EntityTypeBuilder<GuestVerificationRelease> builder)
    {
        builder.ToTable("guest_verification_releases");
        builder.HasKey(release => release.Id);
        builder.Property(release => release.Id).ValueGeneratedNever();
        builder.HasIndex(release => new { release.TenantId, release.RoomId, release.ReleasedAt });
    }
}

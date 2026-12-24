using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.FrontDesk.Domain.BusinessDays;
using HospitalityOS.Modules.FrontDesk.Domain.GuestAccess;
using HospitalityOS.Modules.FrontDesk.Domain.NightAudit;
using HospitalityOS.Modules.FrontDesk.Domain.Occupancy;
using HospitalityOS.Modules.FrontDesk.Domain.Stays;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HospitalityOS.Modules.FrontDesk.Infrastructure;

/// <summary>FrontDesk module persistence, schema <c>frontdesk</c> (docs/03-modules/front-desk.md §7).</summary>
internal sealed class FrontDeskDbContext(DbContextOptions<FrontDeskDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "frontdesk";

    public DbSet<BusinessDay> BusinessDays => Set<BusinessDay>();

    public DbSet<Stay> Stays => Set<Stay>();

    public DbSet<RoomOccupancy> Occupancy => Set<RoomOccupancy>();

    public DbSet<CheckInOverride> CheckInOverrides => Set<CheckInOverride>();

    public DbSet<NightAuditRun> NightAuditRuns => Set<NightAuditRun>();

    public DbSet<RoomChargeMarker> RoomCharges => Set<RoomChargeMarker>();

    public DbSet<DailyFigures> DailyFigures => Set<DailyFigures>();

    public DbSet<GuestAccessToken> GuestAccessTokens => Set<GuestAccessToken>();

    public DbSet<GuestVerificationFailure> GuestVerificationFailures => Set<GuestVerificationFailure>();

    public DbSet<GuestVerificationRelease> GuestVerificationReleases => Set<GuestVerificationRelease>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<RoomId>().HaveConversion<RoomIdConverter>();
        configurationBuilder.Properties<ReservationId>().HaveConversion<ReservationIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FrontDeskDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<BusinessDay>().HasQueryFilter(day => day.TenantId == CurrentTenantId);
        modelBuilder.Entity<Stay>().HasQueryFilter(stay => stay.TenantId == CurrentTenantId);
        modelBuilder.Entity<RoomOccupancy>().HasQueryFilter(room => room.TenantId == CurrentTenantId);
        modelBuilder.Entity<CheckInOverride>().HasQueryFilter(entry => entry.TenantId == CurrentTenantId);
        modelBuilder.Entity<NightAuditRun>().HasQueryFilter(run => run.TenantId == CurrentTenantId);
        modelBuilder.Entity<NightAuditStep>().HasQueryFilter(step => step.TenantId == CurrentTenantId);
        modelBuilder.Entity<RoomChargeMarker>().HasQueryFilter(marker => marker.TenantId == CurrentTenantId);
        modelBuilder.Entity<DailyFigures>().HasQueryFilter(figures => figures.TenantId == CurrentTenantId);
        modelBuilder.Entity<GuestAccessToken>().HasQueryFilter(token => token.TenantId == CurrentTenantId);
        modelBuilder.Entity<GuestVerificationFailure>().HasQueryFilter(failure => failure.TenantId == CurrentTenantId);
        modelBuilder.Entity<GuestVerificationRelease>().HasQueryFilter(release => release.TenantId == CurrentTenantId);
    }

    private sealed class RoomIdConverter() : ValueConverter<RoomId, Guid>(id => id.Value, value => new RoomId(value));

    private sealed class ReservationIdConverter() : ValueConverter<ReservationId, Guid>(id => id.Value, value => new ReservationId(value));
}

using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Housekeeping.Domain;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HospitalityOS.Modules.Housekeeping.Infrastructure;

/// <summary>Housekeeping module persistence, schema <c>housekeeping</c> (docs/03-modules/housekeeping.md §7).</summary>
internal sealed class HousekeepingDbContext(DbContextOptions<HousekeepingDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "housekeeping";

    public DbSet<RoomCleanliness> Rooms => Set<RoomCleanliness>();

    public DbSet<CleaningTask> Tasks => Set<CleaningTask>();

    public DbSet<Inspection> Inspections => Set<Inspection>();

    public DbSet<TaskCancellation> TaskCancellations => Set<TaskCancellation>();

    public DbSet<InHouseStay> InHouseStays => Set<InHouseStay>();

    public DbSet<ExpectedArrival> Arrivals => Set<ExpectedArrival>();

    public DbSet<HousekeepingBusinessDate> BusinessDates => Set<HousekeepingBusinessDate>();

    public DbSet<RoomPrivacyCopy> Privacy => Set<RoomPrivacyCopy>();

    public DbSet<EarlyCheckIn> EarlyCheckIns => Set<EarlyCheckIn>();

    public DbSet<TaskDeferral> TaskDeferrals => Set<TaskDeferral>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<RoomId>().HaveConversion<RoomIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HousekeepingDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<RoomCleanliness>().HasQueryFilter(room => room.TenantId == CurrentTenantId);
        modelBuilder.Entity<CleaningTask>().HasQueryFilter(task => task.TenantId == CurrentTenantId);
        modelBuilder.Entity<Inspection>().HasQueryFilter(inspection => inspection.TenantId == CurrentTenantId);
        modelBuilder.Entity<TaskCancellation>().HasQueryFilter(cancellation => cancellation.TenantId == CurrentTenantId);
        modelBuilder.Entity<InHouseStay>().HasQueryFilter(stay => stay.TenantId == CurrentTenantId);
        modelBuilder.Entity<ExpectedArrival>().HasQueryFilter(arrival => arrival.TenantId == CurrentTenantId);
        modelBuilder.Entity<HousekeepingBusinessDate>().HasQueryFilter(date => date.TenantId == CurrentTenantId);
        modelBuilder.Entity<RoomPrivacyCopy>().HasQueryFilter(privacy => privacy.TenantId == CurrentTenantId);
        modelBuilder.Entity<EarlyCheckIn>().HasQueryFilter(early => early.TenantId == CurrentTenantId);
        modelBuilder.Entity<TaskDeferral>().HasQueryFilter(deferral => deferral.TenantId == CurrentTenantId);
    }

    private sealed class RoomIdConverter() : ValueConverter<RoomId, Guid>(id => id.Value, value => new RoomId(value));
}

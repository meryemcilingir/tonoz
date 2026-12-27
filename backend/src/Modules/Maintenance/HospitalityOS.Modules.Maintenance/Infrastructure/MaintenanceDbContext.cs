using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HospitalityOS.Modules.Maintenance.Infrastructure;

/// <summary>Maintenance module persistence, schema <c>maintenance</c> (docs/03-modules/maintenance.md §7).</summary>
internal sealed class MaintenanceDbContext(DbContextOptions<MaintenanceDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "maintenance";

    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();

    public DbSet<OperationalPeriod> Periods => Set<OperationalPeriod>();

    public DbSet<MaintenanceBusinessDate> BusinessDates => Set<MaintenanceBusinessDate>();

    public DbSet<WorkOrderPhoto> Photos => Set<WorkOrderPhoto>();

    public DbSet<WorkOrderPhotoDeletion> PhotoDeletions => Set<WorkOrderPhotoDeletion>();

    public DbSet<RequestTranslationCopy> RequestTranslations => Set<RequestTranslationCopy>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<RoomId>().HaveConversion<RoomIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MaintenanceDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<WorkOrder>().HasQueryFilter(order => order.TenantId == CurrentTenantId);
        modelBuilder.Entity<RequestTranslationCopy>().HasQueryFilter(copy => copy.TenantId == CurrentTenantId);
        modelBuilder.Entity<OperationalPeriod>().HasQueryFilter(period => period.TenantId == CurrentTenantId);
        modelBuilder.Entity<MaintenanceBusinessDate>().HasQueryFilter(copy => copy.TenantId == CurrentTenantId);
        modelBuilder.Entity<WorkOrderPhoto>().HasQueryFilter(photo => photo.TenantId == CurrentTenantId);
        modelBuilder.Entity<WorkOrderPhotoDeletion>().HasQueryFilter(deletion => deletion.TenantId == CurrentTenantId);
    }

    private sealed class RoomIdConverter() : ValueConverter<RoomId, Guid>(id => id.Value, value => new RoomId(value));
}

using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.GuestServices.Domain;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Infrastructure;

/// <summary>GuestServices module persistence, schema <c>guestservices</c> (docs/03-modules/guest-services.md): every table tenant-scoped, forced RLS.</summary>
internal sealed class GuestServicesDbContext(DbContextOptions<GuestServicesDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "guestservices";

    public DbSet<ServiceRequest> Requests => Set<ServiceRequest>();

    public DbSet<RequestEscalation> Escalations => Set<RequestEscalation>();

    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();

    public DbSet<CategoryRoute> Routes => Set<CategoryRoute>();

    public DbSet<StayRequestGate> StayGates => Set<StayRequestGate>();

    public DbSet<RoomPrivacy> Privacy => Set<RoomPrivacy>();

    public DbSet<RequestTranslationRecord> Translations => Set<RequestTranslationRecord>();

    public DbSet<RecoverySettings> RecoverySettings => Set<RecoverySettings>();

    public DbSet<RecoverySignal> RecoverySignals => Set<RecoverySignal>();

    public DbSet<RecoveryCase> RecoveryCases => Set<RecoveryCase>();

    public DbSet<RecoveryAction> RecoveryActions => Set<RecoveryAction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(GuestServicesDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<ServiceRequest>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RecoverySettings>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RecoverySignal>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RecoveryCase>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RecoveryAction>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RequestEscalation>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<SlaPolicy>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<CategoryRoute>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<StayRequestGate>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RoomPrivacy>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<RequestTranslationRecord>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
    }
}

using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Guests.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HospitalityOS.Modules.Guests.Infrastructure;

/// <summary>Guests module persistence, schema <c>guests</c> (docs/03-modules/guests.md §7): every table tenant-scoped, forced RLS.</summary>
internal sealed class GuestsDbContext(DbContextOptions<GuestsDbContext> options, ITenantContext tenantContext)
    : ModuleDbContext(options, tenantContext)
{
    public const string Schema = "guests";

    public DbSet<GuestProfile> Profiles => Set<GuestProfile>();

    public DbSet<GuestReservation> Reservations => Set<GuestReservation>();

    public DbSet<StayHistoryEntry> History => Set<StayHistoryEntry>();

    public DbSet<GuestPreference> Preferences => Set<GuestPreference>();

    public DbSet<GuestConsent> Consents => Set<GuestConsent>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(GuestsDbContext).Assembly);

        // T1, application layer: a caller only ever sees its own tenant. RLS repeats this in the database (T2).
        modelBuilder.Entity<GuestProfile>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<GuestReservation>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<StayHistoryEntry>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<GuestPreference>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
        modelBuilder.Entity<GuestConsent>().HasQueryFilter(row => row.TenantId == CurrentTenantId);
    }

    private sealed class UserIdConverter() : ValueConverter<UserId, Guid>(id => id.Value, value => new UserId(value));
}

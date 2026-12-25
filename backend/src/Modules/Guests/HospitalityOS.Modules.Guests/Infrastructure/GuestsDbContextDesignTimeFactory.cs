using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HospitalityOS.Modules.Guests.Infrastructure;

/// <summary>Used only by <c>dotnet ef migrations add</c>; the placeholder connection string is never opened.</summary>
internal sealed class GuestsDbContextDesignTimeFactory : IDesignTimeDbContextFactory<GuestsDbContext>
{
    public GuestsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<GuestsDbContext>();
        ModuleDbContextOptions.Configure(options, "Host=localhost;Database=design_time", GuestsDbContext.Schema);
        return new GuestsDbContext(options.Options, new TenantContext());
    }
}

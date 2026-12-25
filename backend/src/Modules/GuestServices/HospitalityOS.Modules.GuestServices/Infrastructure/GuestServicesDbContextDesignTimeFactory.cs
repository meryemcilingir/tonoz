using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HospitalityOS.Modules.GuestServices.Infrastructure;

/// <summary>Design-time factory for <c>dotnet ef migrations</c>; never used at run time.</summary>
internal sealed class GuestServicesDbContextDesignTimeFactory : IDesignTimeDbContextFactory<GuestServicesDbContext>
{
    public GuestServicesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<GuestServicesDbContext>();
        ModuleDbContextOptions.Configure(options, "Host=localhost;Database=design_time", GuestServicesDbContext.Schema);
        return new GuestServicesDbContext(options.Options, new TenantContext());
    }
}

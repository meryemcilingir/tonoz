using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HospitalityOS.Modules.Dining.Infrastructure;

/// <summary>Design-time factory for <c>dotnet ef migrations</c>; never used at run time.</summary>
internal sealed class DiningDbContextDesignTimeFactory : IDesignTimeDbContextFactory<DiningDbContext>
{
    public DiningDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DiningDbContext>();
        ModuleDbContextOptions.Configure(options, "Host=localhost;Database=design_time", DiningDbContext.Schema);
        return new DiningDbContext(options.Options, new TenantContext());
    }
}

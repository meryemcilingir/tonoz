using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.BuildingBlocks.Time;

public static class ClockServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="PlatformClock"/> over whatever <see cref="IClock"/> the host registers (ADR-0032). Called by
    /// every registration whose services need platform time; registering it twice is harmless.
    /// </summary>
    public static IServiceCollection TryAddPlatformClock(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(provider => new PlatformClock(provider.GetRequiredService<IClock>()));
        return services;
    }
}

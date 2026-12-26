using System.Globalization;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace HospitalityOS.Simulation.DaySimulator;

public static class DaySimulatorServices
{
    /// <summary>The response header that tells the staff and guest apps the hotel's time while it is simulated.</summary>
    public const string HotelTimeHeader = "X-Hotel-Time";

    /// <summary>The speed of that clock (0 paused, 1, 10, 60), so the apps can run their countdowns at it between responses.</summary>
    public const string HotelClockSpeedHeader = "X-Hotel-Clock-Speed";

    /// <summary>
    /// The Hotel Day Simulator (task 3.11, ADR-0032): per-tenant virtual clocks, scenario runs and their endpoints —
    /// registered only where demo sandboxes exist (<c>Demo:Enabled</c>: Development, Testing, Demo) and never in
    /// Production, nor in a one-shot process mode (<c>Host:Mode</c>). Call after every other registration of
    /// <see cref="IClock"/>: the application's clock becomes a <see cref="TenantAwareClock"/> over it.
    /// </summary>
    /// <returns><see langword="true"/> when the simulator is part of this host.</returns>
    public static bool AddHotelDaySimulator(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        if (environment.IsProduction() || !configuration.GetValue<bool>("Demo:Enabled") || !string.IsNullOrEmpty(configuration[SeedDemoMode.ModeKey]))
        {
            return false;
        }

        var platform = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(IClock))
            ?? throw new InvalidOperationException("Register the application's IClock before the simulator.");
        services.AddSingleton(provider => new DemoClocks(provider));
        services.AddSingleton<ITenantTimeShifts>(provider => provider.GetRequiredService<DemoClocks>());
        services.Replace(ServiceDescriptor.Singleton<IClock>(provider => new TenantAwareClock(Build(platform, provider), provider.GetRequiredService<DemoClocks>())));
        services.TryAddPlatformClock();
        services.TryAddSingleton<ISimulationTransport, LoopbackTransport>();
        services.AddSingleton<ScenarioRuns>();
        services.AddSingleton<DemoGuestStays>();
        services.AddSingleton<DemoGuestAccess>();
        return true;
    }

    /// <summary>Maps the simulator's demo endpoints when <see cref="AddHotelDaySimulator"/> registered it.</summary>
    public static void MapHotelDaySimulator(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        if (endpoints.ServiceProvider.GetService<ScenarioRuns>() is not null)
        {
            SimulatorEndpoints.Map(endpoints);
            SimulatorEndpoints.MapGuestAccess(endpoints);
        }
    }

    /// <summary>
    /// After the tenant context: a response in a simulated tenant carries <see cref="HotelTimeHeader"/>, the tenant's
    /// virtual "now", so countdowns in the apps follow the hotel's clock instead of the browser's.
    /// </summary>
    public static IApplicationBuilder UseHotelTimeHeader(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.ApplicationServices.GetService<DemoClocks>() is not { } clocks)
        {
            return app;
        }

        return app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                if (AmbientTenant.Current is { } tenant && clocks.TryGetNow(tenant, clocks.PlatformNow, out var now))
                {
                    context.Response.Headers[HotelTimeHeader] = now.ToString("O", CultureInfo.InvariantCulture);
                    context.Response.Headers[HotelClockSpeedHeader] = clocks.SpeedOf(tenant).ToString(CultureInfo.InvariantCulture);
                }

                return Task.CompletedTask;
            });
            await next(context).ConfigureAwait(false);
        });
    }

    private static IClock Build(ServiceDescriptor descriptor, IServiceProvider provider) =>
        descriptor.ImplementationInstance as IClock
        ?? descriptor.ImplementationFactory?.Invoke(provider) as IClock
        ?? (descriptor.ImplementationType == typeof(SystemClock) ? new SystemClock() : (IClock)ActivatorUtilities.CreateInstance(provider, descriptor.ImplementationType!));
}

using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.Modules.Guests.Consumers;
using HospitalityOS.Modules.Guests.Features;
using HospitalityOS.Modules.Guests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Guests;

/// <summary>
/// Composition entry point of the Guests module (schema `guests`, docs/03-modules/guests.md, task 3.7): guest profiles
/// linked at booking (ADR-0025), department-limited views (matrix note 7), preferences, opt-in consents, stay history
/// and GDPR erasure. The only public type of the module project.
/// </summary>
public static class GuestsModule
{
    /// <summary>Registers the module's handlers, <c>GuestsDbContext</c>, its outbox and inbox, and <c>IGuestsApi</c>.</summary>
    public static IServiceCollection AddGuestsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<GuestReader>();
        services.AddScoped<GuestHistory>();
        services.AddScoped<Contracts.IGuestsApi, Api.GuestsApi>();
        return services
            .AddModuleDbContext<GuestsDbContext>(GuestsDbContext.Schema)
            .AddModuleMessaging(GuestsDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(GuestsModule).Assembly)
            .AddRequestHandlers(typeof(GuestsModule).Assembly);
    }

    /// <summary>Maps <c>/api/guests</c> (staff) and <c>/api/guest/consents</c> (the guest app).</summary>
    public static IEndpointRouteBuilder MapGuestsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        GuestEndpoints.MapStaff(endpoints);
        Features.GuestCsvEndpoints.Map(endpoints);
        GuestEndpoints.MapGuest(endpoints);
        return endpoints;
    }
}

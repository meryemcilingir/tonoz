using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.Dining.Features;
using HospitalityOS.Modules.Dining.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Dining;

/// <summary>
/// Composition entry point of the Dining module (schema `dining`, docs/03-modules/dining.md, task 3.4, ADR-0027): outlets
/// and multilingual menus, room-service orders (D1–D5), kitchen tickets, the runner flow, stock. The only public type of
/// the module project.
/// </summary>
public static class DiningModule
{
    /// <summary>
    /// Registers the module's handlers, <c>DiningDbContext</c>, its outbox and inbox, the accept timeout (every minute) and
    /// the allergy retention (every hour) as property jobs. Requires <c>AddPropertyJobs()</c> and the FrontDesk,
    /// PropertySetup and Guests modules.
    /// </summary>
    public static IServiceCollection AddDiningModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<OrderHints>();
        services.AddScoped<StockLedger>();
        services.AddScoped<OrderEnding>();
        services.AddScoped<OrderViews>();
        services.AddScoped<OrderPlacement>();
        services.AddScoped<GuestMenus>();
        services.AddScoped<Contracts.IDiningGuestOrders, Api.DiningGuestOrders>();
        services.AddScoped<DiningDates>();
        services.AddScoped<Contracts.IDiningOpenWork, Api.DiningOpenWork>();
        return services
            .AddModuleDbContext<DiningDbContext>(DiningDbContext.Schema)
            .AddModuleMessaging(DiningDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(DiningModule).Assembly)
            .AddRequestHandlers(typeof(DiningModule).Assembly)
            .AddPropertyJob<RejectUnacceptedOrders>(RejectUnacceptedOrders.JobName, DiningDbContext.Schema, "orders", RejectUnacceptedOrders.Interval)
            .AddPropertyJob<ClearOldAllergySnapshots>(ClearOldAllergySnapshots.JobName, DiningDbContext.Schema, "orders", ClearOldAllergySnapshots.Interval);
    }

    /// <summary>Maps <c>/api/dining</c> (staff) and <c>/api/guest/dining</c> (the guest app).</summary>
    public static IEndpointRouteBuilder MapDiningEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        DiningEndpoints.MapStaff(endpoints);
        DiningEndpoints.MapGuest(endpoints);
        return endpoints;
    }
}

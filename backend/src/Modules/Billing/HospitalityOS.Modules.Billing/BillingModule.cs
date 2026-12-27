using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.Modules.Billing.Features.Common;
using HospitalityOS.Modules.Billing.Features.Folios;
using HospitalityOS.Modules.Billing.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Billing;

/// <summary>
/// Composition entry point of the Billing module (schema `billing`, docs/03-modules/billing.md). The only public type of
/// the module project; the host calls it, other modules never do (they use HospitalityOS.Modules.Billing.Contracts).
/// </summary>
public static class BillingModule
{
    /// <summary>
    /// Registers the module's handlers, validators, <c>BillingDbContext</c> (schema <c>billing</c>), its outbox and inbox
    /// with the consumers of FrontDesk's events. Requires <c>AddPersistence()</c>, <c>AddMessaging()</c> and PropertySetup.
    /// </summary>
    public static IServiceCollection AddBillingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<Folios>();
        services.AddScoped<Features.LateCharges.LateChargeLedger>();
        services.AddScoped<Contracts.IBillingApi, Api.BillingApi>();
        services.AddScoped<Contracts.IBillingOpenWork, Api.BillingOpenWork>();
        services.AddScoped<Contracts.IGuestFolioSummaries, Api.GuestFolioSummaries>();
        return services
            .AddModuleDbContext<BillingDbContext>(BillingDbContext.Schema)
            .AddModuleMessaging(BillingDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(BillingModule).Assembly)
            .AddRequestHandlers(typeof(BillingModule).Assembly);
    }

    /// <summary>Maps the module's endpoints: <c>/api/folios</c>, <c>/api/late-charges</c> (B7) and the guest's <c>/api/guest/folio</c>.</summary>
    public static IEndpointRouteBuilder MapBillingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        FolioEndpoints.Map(endpoints.MapGroup("/api/folios").WithTags("Folios"));
        Features.LateCharges.LateChargeEndpoints.Map(endpoints.MapGroup("/api/late-charges").WithTags("Late charges"));
        GuestFolioEndpoints.Map(endpoints);
        return endpoints;
    }
}

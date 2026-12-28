using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.GuestServices.Consumers;
using HospitalityOS.Modules.GuestServices.Features;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.GuestServices;

/// <summary>
/// Composition entry point of the GuestServices module (schema `guestservices`, docs/03-modules/guest-services.md, task
/// 3.3): service requests from the guest app and staff, routing (S6), SLA and escalations (S1–S3), the privacy dimension
/// (DND/MUR). The only public type of the module project.
/// </summary>
public static class GuestServicesModule
{
    /// <summary>
    /// Registers the module's handlers, <c>GuestServicesDbContext</c>, its outbox and inbox, and the SLA sweep (every 30 s)
    /// and welfare checks (every 5 min) as property jobs. Requires <c>AddPropertyJobs()</c> and the FrontDesk, Reservations and
    /// PropertySetup modules.
    /// </summary>
    public static IServiceCollection AddGuestServicesModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<RequestPolicies>();
        services.AddScoped<RequestHints>();
        services.AddScoped<RequestIntake>();
        services.AddScoped<GuestRequestGate>();
        services.AddScoped<Contracts.IGuestServicesConcierge, Api.GuestServicesConcierge>();
        services.AddScoped<Contracts.IGuestServicesAutomation, Api.GuestServicesAutomation>();
        services.AddScoped<RequestViews>();
        services.AddScoped<RequestCompletion>();
        services.AddScoped<RequestProgress>();
        services.AddScoped<PrivacyChanges>();
        services.AddScoped<RecoveryViews>();
        services.AddScoped<Contracts.IGuestServicesApi, Api.GuestServicesApi>();
        services.AddScoped<Contracts.IGuestServicesOpenWork, Api.GuestServicesOpenWork>();
        return services
            .AddModuleDbContext<GuestServicesDbContext>(GuestServicesDbContext.Schema)
            .AddModuleMessaging(GuestServicesDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(GuestServicesModule).Assembly)
            .AddRequestHandlers(typeof(GuestServicesModule).Assembly)
            .AddPropertyJob<EscalateOverdueRequests>(EscalateOverdueRequests.JobName, GuestServicesDbContext.Schema, "service_requests", EscalateOverdueRequests.Interval)
            .AddPropertyJob<SignalWelfareChecks>(SignalWelfareChecks.JobName, GuestServicesDbContext.Schema, "room_privacy", SignalWelfareChecks.Interval)
            .AddPropertyJob<ScanRecoverySignals>(ScanRecoverySignals.JobName, GuestServicesDbContext.Schema, "service_requests", ScanRecoverySignals.Interval);
    }

    /// <summary>Maps <c>/api/guest-services</c> (staff) and <c>/api/guest/requests</c>, <c>/api/guest/privacy</c> (the guest app).</summary>
    public static IEndpointRouteBuilder MapGuestServicesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        GuestServicesEndpoints.MapStaff(endpoints);
        RecoveryEndpoints.Map(endpoints);
        GuestServicesEndpoints.MapGuest(endpoints);
        return endpoints;
    }
}

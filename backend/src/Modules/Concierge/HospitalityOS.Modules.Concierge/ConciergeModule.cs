using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Messaging;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Infrastructure.Scheduling;
using HospitalityOS.Modules.Concierge.Ai;
using HospitalityOS.Modules.Concierge.Features;
using HospitalityOS.Modules.Concierge.Infrastructure;
using HospitalityOS.Modules.Concierge.Tools;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HospitalityOS.Modules.Concierge;

/// <summary>
/// Composition entry point of the Concierge module (schema `concierge`, docs/03-modules/concierge.md). v0.2 (task 3.6,
/// ADR-0030): translation of guest requests through the AI provider abstraction; v0.3 (ADR-0033): the guest's chat with
/// the concierge — knowledge base, tools, confirmations, limits. The only public type of the module project.
/// </summary>
public static class ConciergeModule
{
    /// <summary>
    /// Registers <c>ConciergeDbContext</c>, its inbox, the AI provider chosen by <c>Ai:Provider</c> (<c>Simulated</c> by
    /// default; <c>Gemini</c> needs <c>Ai:Gemini:ApiKey</c>, checked at start) and the translation (every 5 s) and retention
    /// (daily) property jobs. Requires <c>AddPropertyJobs()</c> and the GuestServices and Guests modules.
    /// </summary>
    public static IServiceCollection AddConciergeModule(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(options => options.Provider != AiProviderKind.Gemini || !string.IsNullOrWhiteSpace(options.Gemini.ApiKey), "Ai:Gemini:ApiKey is required when Ai:Provider is Gemini.")
            .ValidateOnStart();
        services.AddSingleton<SimulatedAiProvider>();
        services.AddHttpClient<GeminiAiProvider>((provider, client) => client.BaseAddress = provider.GetRequiredService<IOptions<AiOptions>>().Value.Gemini.BaseAddress);
        services.AddScoped<IAiProvider>(provider => provider.GetRequiredService<IOptions<AiOptions>>().Value.Provider == AiProviderKind.Gemini
            ? provider.GetRequiredService<GeminiAiProvider>()
            : provider.GetRequiredService<SimulatedAiProvider>());
        services.AddScoped<IConciergeTool, HotelInfoTool>();
        services.AddScoped<IConciergeTool, MenuTool>();
        services.AddScoped<IConciergeTool, FolioTool>();
        services.AddScoped<IConciergeTool, RoomServiceTool>();
        services.AddScoped<IConciergeTool, ServiceRequestTool>();
        services.AddScoped<IConciergeTool, PrivacyTool>();
        services.AddScoped<IConciergeTool, LateCheckOutTool>();
        services.AddScoped<IConciergeTool, HandoverTool>();
        services.AddScoped<ToolRegistry>();
        services.AddScoped<ToolExecutor>();
        services.AddScoped<ConciergeTurns>();
        services.AddScoped<ConciergeConfirmations>();
        return services
            .AddModuleDbContext<ConciergeDbContext>(ConciergeDbContext.Schema)
            .AddModuleMessaging(ConciergeDbContext.Schema, hasOutbox: true, consumerAssembly: typeof(ConciergeModule).Assembly)
            .AddRequestHandlers(typeof(ConciergeModule).Assembly)
            .AddPropertyJob<TranslatePendingTexts>(TranslatePendingTexts.JobName, ConciergeDbContext.Schema, "translation_jobs", TranslatePendingTexts.Interval)
            .AddPropertyJob<PruneTranslations>(PruneTranslations.JobName, ConciergeDbContext.Schema, "translation_cache")
            .AddPropertyJob<ExpireProposals>(ExpireProposals.JobName, ConciergeDbContext.Schema, "tool_invocations", ExpireProposals.Interval)
            .AddPropertyJob<PruneChats>(PruneChats.JobName, ConciergeDbContext.Schema, "messages");
    }

    /// <summary>Maps <c>/api/guest/concierge</c> (the guest's chat) and <c>/api/concierge</c> (knowledge base and settings).</summary>
    public static IEndpointRouteBuilder MapConciergeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ConciergeEndpoints.MapGuest(endpoints);
        ConciergeEndpoints.MapStaff(endpoints);
        return endpoints;
    }
}

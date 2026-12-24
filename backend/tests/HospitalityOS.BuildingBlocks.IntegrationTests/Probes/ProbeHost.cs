using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.BuildingBlocks.IntegrationTests.Probes;

/// <summary>
/// The real API plus the probe schema, the probe DbContext (registered like a module's), probe handlers, test-only
/// endpoints (full pipeline) and a <see cref="FakeClock"/> for expiry and partition tests.
/// </summary>
public sealed class ProbeHost(PostgresFixture database) : IAsyncLifetime
{
    public FakeClock Clock { get; } = new(TestClock.Now);

    public ProbeGate Gate { get; } = new();

    public ApiFactory Api { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await ProbeSchema.EnsureCreatedAsync(database, TestContext.Current.CancellationToken);
        Api = new ApiFactory(database, configureServices: services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(Clock));
            services.AddSingleton(Gate);
            services.AddModuleDbContext<ProbeDbContext>(ProbeDbContext.Schema);
            services.AddRequestHandlers(typeof(ProbeHost).Assembly);
            TestEndpoints.Add(services, endpoints =>
            {
                MapCharge<RegisterProbeCharge>(endpoints, "/_test/charges");
                MapCharge<RegisterSlowProbeCharge>(endpoints, "/_test/charges/slow");
                MapCharge<RegisterFailingProbeCharge>(endpoints, "/_test/charges/failing");
                MapRoom<CreateProbeRoom>(endpoints, "/_test/rooms/create");
                MapRoom<RenameProbeRoom>(endpoints, "/_test/rooms/rename");
                MapRoom<ChangeProbeRoomSecret>(endpoints, "/_test/rooms/secret");
                MapRoom<DeleteProbeRoom>(endpoints, "/_test/rooms/delete");
            });
        });
        await Api.StartAsync();
    }

    public ValueTask DisposeAsync() => Api.DisposeAsync();

    private static void MapCharge<TCommand>(IEndpointRouteBuilder endpoints, string route)
        where TCommand : ICommand<Result<ChargeRegistered>> =>
        endpoints.MapPost(route, async (TCommand command, IDispatcher dispatcher, CancellationToken cancellationToken) =>
            (await dispatcher.SendAsync(command, cancellationToken)).ToHttpResult());

    private static void MapRoom<TCommand>(IEndpointRouteBuilder endpoints, string route)
        where TCommand : ICommand<Result> =>
        endpoints.MapPost(route, async (TCommand command, IDispatcher dispatcher, CancellationToken cancellationToken) =>
            (await dispatcher.SendAsync(command, cancellationToken)).ToHttpResult());
}

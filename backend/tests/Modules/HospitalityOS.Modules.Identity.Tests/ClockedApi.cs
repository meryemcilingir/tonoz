using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HospitalityOS.Modules.Identity.Tests;

/// <summary>
/// The API with a <see cref="FakeClock"/> (starting at the run's <see cref="TestClock"/>) for lockout and refresh-token
/// expiry. Access-token lifetimes are validated against the same fake clock (ApiFactory).
/// </summary>
public sealed class ClockedApi(PostgresFixture database) : IAsyncLifetime
{
    public FakeClock Clock { get; } = new(TestClock.Now);

    public ApiFactory Api { get; private set; } = null!;

    public ValueTask InitializeAsync()
    {
        Api = new ApiFactory(database, configureServices: services => services.Replace(ServiceDescriptor.Singleton<IClock>(Clock)));
        return new(Api.StartAsync());
    }

    public ValueTask DisposeAsync() => Api.DisposeAsync();
}

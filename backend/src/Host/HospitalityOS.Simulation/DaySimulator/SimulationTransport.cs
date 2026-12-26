using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>How the simulator reaches the API's own endpoints (ADR-0032): over HTTP, like any client.</summary>
public interface ISimulationTransport
{
    HttpClient CreateClient();
}

/// <summary>
/// The server's own address on the loopback interface (<c>Simulation:ApiBaseAddress</c> overrides it): the steps go
/// through authentication, rate limits, validation and the outbox exactly as a visitor's requests. Tests replace this
/// with the in-memory test server.
/// </summary>
internal sealed class LoopbackTransport(IServer server, IConfiguration configuration) : ISimulationTransport
{
    public const string BaseAddressKey = "Simulation:ApiBaseAddress";

    public HttpClient CreateClient() => new() { BaseAddress = BaseAddress(), Timeout = TimeSpan.FromSeconds(30) };

    private Uri BaseAddress()
    {
        if (configuration[BaseAddressKey] is { Length: > 0 } configured)
        {
            return new Uri(configured);
        }

        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault(candidate => candidate.StartsWith("http://", StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"The simulator needs an http address of the API (set {BaseAddressKey}).");
        var uri = new Uri(address.Replace("://+", "://localhost", StringComparison.Ordinal).Replace("://*", "://localhost", StringComparison.Ordinal));
        return new UriBuilder(uri) { Host = "127.0.0.1" }.Uri;
    }
}

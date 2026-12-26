using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Identity.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Simulation.DaySimulator;

/// <summary>
/// Calls the API's real endpoints as a scenario's actors (ADR-0032): staff sign in through
/// <see cref="IDemoActorSessions"/> — the demo tenant's seeded user with the role, refused for any other tenant — and
/// guests through the check-in QR of their stay exchanged for a guest token, exactly as the guest app does. Tokens are
/// renewed a minute before they expire (platform time). Idempotency keys are the run's id plus the step key.
/// </summary>
public sealed class ActorClient(HttpClient http, IServiceScopeFactory scopes, PlatformClock clock, TenantId tenant, Guid runId)
{
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Guid> _users = new(StringComparer.Ordinal);

    /// <summary>The user a staff actor signs in as (e.g. the technician a work order is assigned to).</summary>
    public async Task<Guid?> UserIdAsync(string actor, CancellationToken cancellationToken)
    {
        if (!_users.ContainsKey(actor))
        {
            await TokenAsync(actor, renew: false, cancellationToken).ConfigureAwait(false);
        }

        return _users.TryGetValue(actor, out var user) ? user : null;
    }

    /// <summary>The stay of a guest actor (<c>G1</c>, <c>D1</c>, …); set by the run once its context exists.</summary>
    public Func<string, CancellationToken, Task<Guid?>>? GuestStay { get; set; }

    public async Task<SimulationResponse> SendAsync(string actor, HttpMethod method, string path, object? body, string? stepKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        for (var attempt = 0; ; attempt++)
        {
            var token = await TokenAsync(actor, renew: attempt > 0, cancellationToken).ConfigureAwait(false);
            if (token is null)
            {
                return new SimulationResponse(System.Net.HttpStatusCode.Forbidden, JsonDocument.Parse("""{"code":"simulator.no_actor"}""").RootElement.Clone());
            }

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (stepKey is not null)
            {
                request.Headers.Add("Idempotency-Key", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{runId:N}/{stepKey}")))[..32]);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: SimulationApi.Json);
            }

            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && attempt == 0)
            {
                continue;
            }

            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var json = string.IsNullOrWhiteSpace(text) ? default : JsonDocument.Parse(text).RootElement.Clone();
            return new SimulationResponse(response.StatusCode, json);
        }
    }

    private async Task<string?> TokenAsync(string actor, bool renew, CancellationToken cancellationToken)
    {
        if (!renew && _tokens.TryGetValue(actor, out var cached) && cached.ExpiresAt > clock.UtcNow.AddMinutes(1))
        {
            return cached.Token;
        }

        var issued = Actors.IsGuest(actor)
            ? await GuestTokenAsync(actor, cancellationToken).ConfigureAwait(false)
            : await StaffTokenAsync(actor, cancellationToken).ConfigureAwait(false);
        if (issued is { } fresh)
        {
            _tokens[actor] = fresh;
            return fresh.Token;
        }

        return null;
    }

    private async Task<(string Token, DateTimeOffset ExpiresAt)?> StaffTokenAsync(string roleCode, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var session = await scope.ServiceProvider.GetRequiredService<IDemoActorSessions>().StartAsync(tenant, roleCode, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return null;
        }

        _users[roleCode] = session.UserId;
        return (session.AccessToken, session.ExpiresAt);
    }

    /// <summary>Reception shows the stay's check-in QR; the guest app exchanges it (POST /api/guest/sessions).</summary>
    private async Task<(string Token, DateTimeOffset ExpiresAt)?> GuestTokenAsync(string actor, CancellationToken cancellationToken)
    {
        if (GuestStay is null || await GuestStay(actor, cancellationToken).ConfigureAwait(false) is not { } stay)
        {
            return null;
        }

        var qr = await SendAsync(Actors.Reception, HttpMethod.Post, $"/api/stays/{stay}/guest-access", new { }, null, cancellationToken).ConfigureAwait(false);
        if (!qr.IsSuccess)
        {
            return null;
        }

        var url = qr.Body.GetProperty("url").GetString()!;
        var secret = Uri.UnescapeDataString(url[(url.IndexOf("#t=", StringComparison.Ordinal) + 3)..]);
        using var exchange = new HttpRequestMessage(HttpMethod.Post, "/api/guest/sessions") { Content = JsonContent.Create(new { token = secret }) };
        using var response = await http.SendAsync(exchange, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var session = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
        return (session.GetProperty("accessToken").GetString()!, session.GetProperty("accessTokenExpiresAt").GetDateTimeOffset());
    }
}

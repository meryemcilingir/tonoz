using System.Collections.Concurrent;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.TenantIsolationTests;

/// <summary>
/// Rule T3 (task 0.11): SignalR group membership comes only from server-side claims. Real staff users, real JWTs,
/// real <c>HubConnection</c>s against the in-process API; messages are sent through <see cref="IRealtimeNotifier"/> in a
/// scope with the sender's tenant context, like an event consumer would.
/// </summary>
public sealed class RealtimeTests(PostgresFixture database)
{
    private static readonly TimeSpan _silence = TimeSpan.FromSeconds(1.5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task T3_tenant_B_never_receives_messages_of_tenant_A_and_vice_versa()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        await using var clientA = await ConnectAsync(tenantA, await database.CreateStaffAsync(tenantA, "REC", Token));
        await using var clientB = await ConnectAsync(tenantB, await database.CreateStaffAsync(tenantB, "REC", Token));

        await NotifyAsync(tenantA, notifier => notifier.NotifyPropertyAsync(Message("for-a"), Token));
        await NotifyAsync(tenantA, notifier => notifier.NotifyBoardAsync(Message("board-a"), Token));
        await NotifyAsync(tenantB, notifier => notifier.NotifyPropertyAsync(Message("for-b"), Token));

        await clientA.WaitForAsync("for-a");
        await clientA.WaitForAsync("board-a");
        await clientB.WaitForAsync("for-b");
        await Task.Delay(_silence, Token);

        Assert.Equal(["board-a", "for-a"], clientA.Markers.Order(StringComparer.Ordinal));
        Assert.Equal(["for-b"], clientB.Markers);
    }

    [Fact]
    public async Task T3_groups_follow_permissions_and_the_user()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var receptionist = await database.CreateStaffAsync(tenant, "REC", Token);
        var housekeeper = await database.CreateStaffAsync(tenant, "HK", Token);
        await using var reception = await ConnectAsync(tenant, receptionist);
        await using var housekeeping = await ConnectAsync(tenant, housekeeper);

        await NotifyAsync(tenant, notifier => notifier.NotifyPropertyAsync(Message("timeline"), Token));
        await NotifyAsync(tenant, notifier => notifier.NotifyBoardAsync(Message("board"), Token));
        await NotifyAsync(tenant, notifier => notifier.NotifyUserAsync(new UserId(housekeeper.UserId), Message("for-housekeeper"), Token));

        await reception.WaitForAsync("board");
        await housekeeping.WaitForAsync("for-housekeeper");
        await Task.Delay(_silence, Token);

        // timeline.view: REC yes, HK no; hk.board.view: both; the user group reaches only its user.
        Assert.Equal(["board", "timeline"], reception.Markers.Order(StringComparer.Ordinal));
        Assert.Equal(["board", "for-housekeeper"], housekeeping.Markers.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task T3_clients_cannot_join_groups_themselves()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        await using var client = await ConnectAsync(tenantA, await database.CreateStaffAsync(tenantA, "GM", Token));

        // The hub has no client-callable methods at all.
        await Assert.ThrowsAsync<HubException>(() => client.Connection.InvokeAsync(
            "AddToGroupAsync",
            RealtimeGroups.Property(tenantB.TenantId, tenantB.PropertyId),
            Token));
        await NotifyAsync(tenantB, notifier => notifier.NotifyPropertyAsync(Message("for-b"), Token));
        await Task.Delay(_silence, Token);

        Assert.Empty(client.Markers);
    }

    [Fact]
    public async Task T3_token_for_a_tenant_without_membership_gets_no_connection()
    {
        // A valid user with a token naming another tenant (e.g. membership removed after issuing).
        var tenant = await database.CreateTenantAsync(Token);
        var foreign = await database.CreateTenantAsync(Token);
        var user = await database.CreateStaffAsync(tenant, "GM", Token);
        await using var client = await ConnectAsync(foreign, user, expectConnected: false);

        await NotifyAsync(foreign, notifier => notifier.NotifyPropertyAsync(Message("for-foreign"), Token));
        await Task.Delay(_silence, Token);

        Assert.Equal(HubConnectionState.Disconnected, client.Connection.State);
        Assert.Empty(client.Markers);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Anonymous_and_tenant_less_callers_cannot_negotiate(bool authenticated)
    {
        var token = authenticated ? TestTokens.Issue(database.Api) : null;
        await using var connection = Build(token);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync(Token));

        Assert.Equal(authenticated ? System.Net.HttpStatusCode.Forbidden : System.Net.HttpStatusCode.Unauthorized, exception.StatusCode);
    }

    [Fact]
    public async Task Notifier_without_tenant_context_fails_closed()
    {
        await using var scope = database.Api.Services.CreateAsyncScope();
        var notifier = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();

        await Assert.ThrowsAsync<MissingTenantContextException>(() => notifier.NotifyPropertyAsync(Message("nowhere"), Token));
    }

    private static RealtimeMessage Message(string marker) => new("testing.ping", new { marker });

    private async Task NotifyAsync(SeededTenant tenant, Func<IRealtimeNotifier, Task> send)
    {
        await using var scope = database.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        await send(scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>());
    }

    private async Task<RealtimeClient> ConnectAsync(SeededTenant tenant, SeededUser user, bool expectConnected = true)
    {
        var token = TestTokens.Issue(
            database.Api,
            (AuthClaimTypes.Subject, user.UserId.ToString()),
            (TenantClaimTypes.TenantId, tenant.TenantId.ToString()),
            (TenantClaimTypes.PropertyId, tenant.PropertyId.ToString()));
        var client = new RealtimeClient(Build(token));
        await client.Connection.StartAsync(Token);

        if (expectConnected)
        {
            // The server handles invocations only after OnConnectedAsync (group joins) completed; a round trip proves it.
            await Assert.ThrowsAsync<HubException>(() => client.Connection.InvokeAsync("__ping", Token));
        }
        else
        {
            await client.WaitForCloseAsync();
        }

        return client;
    }

    private HubConnection Build(string? token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(database.Api.Server.BaseAddress, "/hubs/ops"), options =>
            {
                options.HttpMessageHandlerFactory = _ => database.Api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult(token);
            })
            .Build();

    private sealed class RealtimeClient : IAsyncDisposable
    {
        private readonly ConcurrentQueue<string> _markers = new();
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public RealtimeClient(HubConnection connection)
        {
            Connection = connection;
            Connection.On<JsonElement>("message", envelope =>
                _markers.Enqueue(envelope.GetProperty("data").GetProperty("marker").GetString()!));
            Connection.Closed += _ =>
            {
                _closed.TrySetResult();
                return Task.CompletedTask;
            };
        }

        public HubConnection Connection { get; }

        public IReadOnlyList<string> Markers => [.. _markers];

        public async Task WaitForAsync(string marker)
        {
            var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
            while (!_markers.Contains(marker))
            {
                Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15), $"Message '{marker}' did not arrive within 15 s.");
                await Task.Delay(50, Token);
            }
        }

        public Task WaitForCloseAsync() => _closed.Task.WaitAsync(TimeSpan.FromSeconds(15), Token);

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }
}

using System.Net.Http.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Maintenance;
using HospitalityOS.BuildingBlocks.IntegrationTests.Probes;
using HospitalityOS.IntegrationTests;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.BuildingBlocks.IntegrationTests;

/// <summary>
/// Scheduled maintenance (task 0.11b, ADR-0014) as <c>hos_platform</c>, with the probe host's fake clock: audit
/// partitions ahead of time (month boundaries keep working), expired idempotency records, the background schedule.
/// </summary>
// Maintenance deletes expired idempotency records of every tenant and its tests move the clock years ahead: it shares
// the collection of every class that runs maintenance or relies on idempotency records (Messaging/OutboxTests.cs).
[Collection(Messaging.MessagingTestGroup.Name)]
public sealed class MaintenanceTests(PostgresFixture database, ProbeHost host) : IClassFixture<ProbeHost>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private MaintenanceTasks Tasks => host.Api.Services.GetRequiredService<MaintenanceTasks>();

    [Fact]
    public async Task Audit_writes_across_a_month_boundary_land_in_partitions_created_ahead()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = host.Api.CreateClientAsTenant(tenant.TenantId, tenant.PropertyId);
        host.Clock.Set(new DateTimeOffset(2028, 1, 31, 23, 59, 58, TimeSpan.Zero));

        var report = await Tasks.RunAsync(Token);
        var lastSecond = await CreateRoomAsync(client);
        host.Clock.Advance(TimeSpan.FromSeconds(4));
        var firstSecond = await CreateRoomAsync(client);

        // Current month + 3 ahead, all created; neither write fell into the default partition.
        Assert.Equal([new DateOnly(2028, 1, 1), new DateOnly(2028, 2, 1), new DateOnly(2028, 3, 1), new DateOnly(2028, 4, 1)], report.EnsuredAuditMonths);
        Assert.Empty(report.FailedAuditMonths);
        Assert.Equal("audit.audit_logs_2028_01", await PartitionAsync(tenant, lastSecond));
        Assert.Equal("audit.audit_logs_2028_02", await PartitionAsync(tenant, firstSecond));
    }

    [Fact]
    public async Task Run_is_idempotent()
    {
        host.Clock.Set(new DateTimeOffset(2028, 6, 10, 8, 0, 0, TimeSpan.Zero));

        var first = await Tasks.RunAsync(Token);
        var second = await Tasks.RunAsync(Token);

        Assert.Equal(first.EnsuredAuditMonths, second.EnsuredAuditMonths);
        Assert.Empty(second.FailedAuditMonths);
    }

    [Fact]
    public async Task A_month_already_in_the_default_partition_is_reported_and_the_other_steps_still_run()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = host.Api.CreateClientAsTenant(tenant.TenantId, tenant.PropertyId);
        host.Clock.Set(new DateTimeOffset(2029, 6, 15, 12, 0, 0, TimeSpan.Zero));
        var early = await CreateRoomAsync(client); // no partition for 2029-06 yet → default partition
        var key = Guid.NewGuid().ToString();
        await PostChargeAsync(client, key);
        host.Clock.Advance(TimeSpan.FromHours(25));

        var report = await Tasks.RunAsync(Token);

        Assert.Equal("audit.audit_logs_default", await PartitionAsync(tenant, early));
        Assert.Equal([new DateOnly(2029, 6, 1)], report.FailedAuditMonths);
        Assert.Contains(new DateOnly(2029, 7, 1), report.EnsuredAuditMonths);
        Assert.Equal(0L, await RecordsAsync(tenant, key));
    }

    [Fact]
    public async Task Expired_idempotency_records_are_deleted_and_live_ones_kept()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = host.Api.CreateClientAsTenant(tenant.TenantId, tenant.PropertyId);
        host.Clock.Set(new DateTimeOffset(2028, 9, 1, 9, 0, 0, TimeSpan.Zero));
        var expiring = Guid.NewGuid().ToString();
        var live = Guid.NewGuid().ToString();
        await PostChargeAsync(client, expiring);
        host.Clock.Advance(TimeSpan.FromHours(23));
        await PostChargeAsync(client, live);
        host.Clock.Advance(TimeSpan.FromHours(1).Add(TimeSpan.FromSeconds(1)));

        var report = await Tasks.RunAsync(Token);

        Assert.True(report.ExpiredIdempotencyRecordsDeleted >= 1);
        Assert.Equal(0L, await RecordsAsync(tenant, expiring));
        Assert.Equal(1L, await RecordsAsync(tenant, live));
    }

    [Fact]
    public async Task Background_service_runs_on_its_periodic_timer()
    {
        // Real clock, one-second interval: an already expired record disappears without anyone calling the tasks.
        var tenant = await database.CreateTenantAsync(Token);
        var key = Guid.NewGuid().ToString();
        await using (var connection = new NpgsqlConnection(database.AppConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var transaction = await connection.BeginTransactionAsync(Token);
            await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{tenant.TenantId}', true)", transaction, Token);
            await connection.ExecuteAsync(
                $"""
                INSERT INTO idempotency.idempotency_records (id, tenant_id, key, request_type, request_hash, response, created_at, expires_at)
                VALUES (gen_random_uuid(), '{tenant.TenantId}', '{key}', 'probe', '\x00', 'null', @now - interval '2 days', @now - interval '1 day')
                """,
                transaction,
                Token);
            await transaction.CommitAsync(Token);
        }

        await using var api = new ApiFactory(database, settings: new Dictionary<string, string>
        {
            ["Maintenance:Enabled"] = "true",
            ["Maintenance:Interval"] = "00:00:01",
        });
        await api.StartAsync();

        var waited = System.Diagnostics.Stopwatch.StartNew(); // a timeout, not a date
        while (await RecordsAsync(tenant, key) > 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "The background maintenance did not delete the expired record within 20 s.");
            await Task.Delay(200, Token);
        }
    }

    private static async Task<Guid> CreateRoomAsync(HttpClient client)
    {
        var id = Guid.CreateVersion7();
        using var response = await client.PostAsJsonAsync("/_test/rooms/create", new { id, number = "1", secret = "s" }, Token);
        response.EnsureSuccessStatusCode();
        return id;
    }

    private static async Task PostChargeAsync(HttpClient client, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/_test/charges")
        {
            Content = JsonContent.Create(new { reference = Guid.CreateVersion7(), amount = 1m }),
        };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request, Token);
        response.EnsureSuccessStatusCode();
    }

    private Task<string> PartitionAsync(SeededTenant tenant, Guid entityId) =>
        TenantSql.ScalarAsync<string>(database, tenant.TenantId, "SELECT tableoid::regclass::text FROM audit.audit_logs WHERE entity_id = @id", Token, ("id", entityId.ToString()));

    private Task<long> RecordsAsync(SeededTenant tenant, string key) =>
        TenantSql.ScalarAsync<long>(database, tenant.TenantId, "SELECT count(*) FROM idempotency.idempotency_records WHERE key = @key", Token, ("key", key));
}

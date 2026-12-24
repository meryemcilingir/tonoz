using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.IntegrationTests.Probes;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Testing.Time;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.BuildingBlocks.IntegrationTests;

/// <summary>
/// The audit interceptor (task 0.9, security-and-authorization.md §7) on an <c>[Audited]</c> probe entity, through the
/// real pipeline: who, what, before/after, where — in the same transaction as the change.
/// </summary>
public sealed class AuditTests(PostgresFixture database, ProbeHost host) : IClassFixture<ProbeHost>
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Insert_is_audited_with_user_tenant_property_correlation_and_without_unaudited_properties()
    {
        var tenant = await database.CreateTenantAsync(Token);
        var userId = Guid.CreateVersion7();
        using var client = Client(tenant, userId);
        client.DefaultRequestHeaders.Add("X-Correlation-Id", "corr-audit-1");
        client.DefaultRequestHeaders.UserAgent.ParseAdd("audit-test/1.0");
        var roomId = Guid.CreateVersion7();

        await PostAsync(client, "/_test/rooms/create", new { id = roomId, number = "101", secret = "s3cr3t" });
        var entry = (await EntriesAsync(tenant, roomId)).Single();

        Assert.Equal("Created", entry.Action);
        Assert.Equal("audit_probe.rooms", entry.EntityType);
        Assert.Equal(userId, entry.UserId);
        Assert.Equal(tenant.PropertyId.Value, entry.PropertyId);
        Assert.Equal("corr-audit-1", entry.CorrelationId);
        Assert.Equal("audit-test/1.0", entry.UserAgent);
        Assert.Null(entry.Before);
        Assert.Equal("101", entry.After!.Value.GetProperty("number").GetString());
        Assert.Equal(tenant.TenantId.Value, entry.After.Value.GetProperty("tenantId").GetGuid());
        Assert.False(entry.After.Value.TryGetProperty("secret", out _));
    }

    [Fact]
    public async Task Update_records_only_the_changed_properties_before_and_after()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = Client(tenant);
        var roomId = Guid.CreateVersion7();
        await PostAsync(client, "/_test/rooms/create", new { id = roomId, number = "101", secret = "a" });

        await PostAsync(client, "/_test/rooms/rename", new { id = roomId, number = "102" });
        var update = (await EntriesAsync(tenant, roomId)).Single(entry => entry.Action == "Updated");

        Assert.Equal(["number"], update.Before!.Value.EnumerateObject().Select(property => property.Name));
        Assert.Equal("101", update.Before.Value.GetProperty("number").GetString());
        Assert.Equal(["number"], update.After!.Value.EnumerateObject().Select(property => property.Name));
        Assert.Equal("102", update.After.Value.GetProperty("number").GetString());
    }

    [Fact]
    public async Task Change_of_unaudited_properties_only_writes_no_entry()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = Client(tenant);
        var roomId = Guid.CreateVersion7();
        await PostAsync(client, "/_test/rooms/create", new { id = roomId, number = "101", secret = "a" });

        await PostAsync(client, "/_test/rooms/secret", new { id = roomId, secret = "b" });

        Assert.Equal(["Created"], (await EntriesAsync(tenant, roomId)).Select(entry => entry.Action));
    }

    [Fact]
    public async Task Delete_records_the_values_before()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = Client(tenant);
        var roomId = Guid.CreateVersion7();
        await PostAsync(client, "/_test/rooms/create", new { id = roomId, number = "101", secret = "a" });

        await PostAsync(client, "/_test/rooms/delete", new { id = roomId });
        var delete = (await EntriesAsync(tenant, roomId)).Single(entry => entry.Action == "Deleted");

        Assert.Equal("101", delete.Before!.Value.GetProperty("number").GetString());
        Assert.Null(delete.After);
    }

    [Fact]
    public async Task Entry_rolls_back_with_a_failed_command()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = Client(tenant);
        var roomId = Guid.CreateVersion7();

        var status = await PostAsync(client, "/_test/rooms/create", new { id = roomId, number = "101", secret = "a", failAfterSave = true });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Empty(await EntriesAsync(tenant, roomId));
    }

    [Fact]
    public async Task Audited_save_outside_a_unit_of_work_is_refused()
    {
        var tenant = await database.CreateTenantAsync(Token);
        await using var scope = host.Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(tenant.TenantId, tenant.PropertyId);
        var db = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        db.Rooms.Add(new ProbeRoom { Id = Guid.CreateVersion7(), TenantId = tenant.TenantId, Number = "1", Secret = "x" });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Token));

        Assert.Contains("unit of work", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("UPDATE audit.audit_logs SET action = 'Tampered'")]
    [InlineData("DELETE FROM audit.audit_logs")]
    [InlineData("TRUNCATE audit.audit_logs")]
    [InlineData("DELETE FROM audit.audit_logs_default")]
    public async Task Audit_log_is_append_only_for_the_application_role(string sql)
    {
        var tenant = await database.CreateTenantAsync(Token);
        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync(Token);
        await using var transaction = await connection.BeginTransactionAsync(Token);
        await connection.ExecuteAsync($"SELECT set_config('app.tenant_id', '{tenant.TenantId}', true)", transaction, Token);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => connection.ExecuteAsync(sql, transaction, Token));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    [Fact]
    public async Task Entries_of_another_tenant_are_invisible()
    {
        var tenantA = await database.CreateTenantAsync(Token);
        var tenantB = await database.CreateTenantAsync(Token);
        using var client = Client(tenantA);
        var roomId = Guid.CreateVersion7();
        await PostAsync(client, "/_test/rooms/create", new { id = roomId, number = "101", secret = "a" });

        Assert.Single(await EntriesAsync(tenantA, roomId));
        Assert.Empty(await EntriesAsync(tenantB, roomId));
    }

    [Fact]
    public async Task Entries_land_in_the_partition_of_their_month_or_in_the_default_partition()
    {
        var tenant = await database.CreateTenantAsync(Token);
        using var client = Client(tenant);
        var inMarch = Guid.CreateVersion7();
        var farFuture = Guid.CreateVersion7();

        host.Clock.Set(new DateTimeOffset(2027, 3, 15, 10, 0, 0, TimeSpan.Zero));
        await PostAsync(client, "/_test/rooms/create", new { id = inMarch, number = "1", secret = "a" });
        host.Clock.Set(new DateTimeOffset(2031, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await PostAsync(client, "/_test/rooms/create", new { id = farFuture, number = "2", secret = "a" });
        host.Clock.Set(TestClock.Now);

        Assert.Equal("audit.audit_logs_2027_03", await PartitionAsync(tenant, inMarch));
        Assert.Equal("audit.audit_logs_default", await PartitionAsync(tenant, farFuture));
    }

    private HttpClient Client(SeededTenant tenant, Guid? userId = null) =>
        host.Api.CreateClientWithClaims(
            (AuthClaimTypes.Subject, (userId ?? Guid.CreateVersion7()).ToString()),
            (BuildingBlocks.Infrastructure.Tenancy.TenantClaimTypes.TenantId, tenant.TenantId.ToString()),
            (BuildingBlocks.Infrastructure.Tenancy.TenantClaimTypes.PropertyId, tenant.PropertyId.ToString()));

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string route, object body)
    {
        using var response = await client.PostAsJsonAsync(route, body, Token);
        return response.StatusCode;
    }

    private Task<string> PartitionAsync(SeededTenant tenant, Guid entityId) =>
        TenantSql.ScalarAsync<string>(
            database,
            tenant.TenantId,
            "SELECT tableoid::regclass::text FROM audit.audit_logs WHERE entity_id = @id",
            Token,
            ("id", entityId.ToString()));

    private async Task<List<AuditRow>> EntriesAsync(SeededTenant tenant, Guid entityId)
    {
        var json = await TenantSql.ScalarAsync<string?>(
            database,
            tenant.TenantId,
            """
            SELECT json_agg(json_build_object(
                'action', action, 'entityType', entity_type, 'userId', user_id, 'propertyId', property_id,
                'correlationId', correlation_id, 'userAgent', user_agent, 'before', before, 'after', after) ORDER BY occurred_at, id)
            FROM audit.audit_logs WHERE entity_id = @id
            """,
            Token,
            ("id", entityId.ToString()));
        return json is null ? [] : JsonSerializer.Deserialize<List<AuditRow>>(json, _json)!;
    }

    private sealed record AuditRow(
        string Action,
        string EntityType,
        Guid? UserId,
        Guid? PropertyId,
        string? CorrelationId,
        string? UserAgent,
        JsonElement? Before,
        JsonElement? After);
}

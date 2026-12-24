using System.Net;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.Modules.Platform.Tests;

/// <summary>
/// Demo sandboxes (task 2.9, ADR-0006, ADR-0018, rule T6) against a real PostgreSQL, from templates frozen from the dev
/// seed's structure (the full operational template is covered by <c>DemoTemplateSeedTests</c>). One class, so the tests
/// that count active sandboxes run one after another.
/// </summary>
public sealed class DemoSandboxTests(PostgresFixture database)
{
    private static readonly TenantId _harbor = new(Guid.Parse("0193c000-0000-7000-8002-000000000001"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sandbox_clones_both_hotels_with_new_ids_moved_dates_and_leaves_the_template_untouched()
    {
        var template = await EnsureTemplatesAsync();
        // The template was frozen three days ago: every date of the sandbox moves three days forward. A notification with
        // an id and a date inside its text shows the remapping inside text and JSON.
        await Superuser("UPDATE platform.demo_templates SET template_day = template_day - 3 WHERE key = 'aurora'");
        var room = await Scalar<Guid>("SELECT id FROM property.rooms WHERE tenant_id = @t AND number = '108'", ("t", template));
        await Superuser(
            $$"""
            INSERT INTO notifications.notifications (id, tenant_id, property_id, recipient_id, kind, severity, parameters, link, source_event_id, created_at)
            SELECT '0193c000-0000-7000-8009-000000000001', @t, p.id, m.user_id, 'conflict', 'Critical',
                   '{"date": "2026-01-10", "at": "2026-01-10T09:30:00Z", "roomId": "{{room}}", "odd": "2026-02-30"}', '/rooms/{{room}}',
                   '0193c000-0000-7000-8009-000000000002', @now
            FROM platform.properties p JOIN identity.memberships m ON m.tenant_id = p.tenant_id
            WHERE p.tenant_id = @t LIMIT 1
            """,
            ("t", template));
        // The template changed after it was frozen, so its staged rows are outdated: the clone stages it again itself
        // (the fallback after a migration); the other tests clone from the staged rows.
        await Superuser("UPDATE platform.demo_templates SET staged_signature = NULL WHERE key = 'aurora'");
        var templateRows = await TenantRowsAsync(template);

        using var visitor = database.Api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);

        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.False(string.IsNullOrEmpty(created.Body.GetProperty("token").GetString()));
        var sandbox = created.Body.GetProperty("hotel").GetProperty("tenantId").GetGuid();
        Assert.Equal("Aurora Hotels", created.Body.GetProperty("hotel").GetProperty("name").GetString());
        Assert.Equal("#8A4B2A", created.Body.GetProperty("hotel").GetProperty("accentLight").GetString());
        Assert.Equal("Harbor City Hotel", created.Body.GetProperty("sibling").GetProperty("name").GetString());
        Assert.Equal("#24577F", created.Body.GetProperty("sibling").GetProperty("accentLight").GetString());

        // Same rows, new tenant and new ids (keys and references), a demo tenant that expires in 3 h.
        Assert.Equal(templateRows, await TenantRowsAsync(sandbox));
        Assert.Equal(templateRows, await TenantRowsAsync(template));
        Assert.True(await Scalar<bool>("SELECT is_demo AND demo_expires_at > @now + interval '2 hours 59 minutes' FROM platform.tenants WHERE id = @t", ("t", sandbox)));
        Assert.Equal(0L, await Scalar<long>("SELECT count(*) FROM property.rooms r WHERE r.tenant_id = @s AND r.id IN (SELECT id FROM property.rooms WHERE tenant_id = @t)", ("s", sandbox), ("t", template)));
        Assert.Equal(0L, await Scalar<long>(
            "SELECT count(*) FROM property.rooms r WHERE r.tenant_id = @s AND NOT EXISTS (SELECT 1 FROM property.room_types t WHERE t.id = r.room_type_id AND t.tenant_id = @s)",
            ("s", sandbox)));
        Assert.Equal(0L, await Scalar<long>(
            "SELECT count(*) FROM property.rooms r WHERE r.tenant_id = @s AND static_qr_code_hash IN (SELECT static_qr_code_hash FROM property.rooms WHERE tenant_id = @t)", ("s", sandbox), ("t", template)));

        // Dates move by three days, ids inside text follow their row, a non-date stays as it is.
        Assert.Equal(3, await Scalar<int>(
            "SELECT (SELECT min(date) FROM reservations.daily_rates WHERE tenant_id = @s) - (SELECT min(date) FROM reservations.daily_rates WHERE tenant_id = @t)",
            ("s", sandbox),
            ("t", template)));
        var sandboxRoom = await Scalar<Guid>("SELECT id FROM property.rooms WHERE tenant_id = @s AND number = '108'", ("s", sandbox));
        var notification = await Scalar<string>("SELECT parameters::text || ' ' || link FROM notifications.notifications WHERE tenant_id = @s", ("s", sandbox));
        Assert.Contains("\"date\": \"2026-01-13\"", notification, StringComparison.Ordinal);
        Assert.Contains("\"at\": \"2026-01-13T09:30:00Z\"", notification, StringComparison.Ordinal);
        Assert.Contains("\"odd\": \"2026-02-30\"", notification, StringComparison.Ordinal);
        Assert.Contains($"\"roomId\": \"{sandboxRoom}\"", notification, StringComparison.Ordinal);
        Assert.EndsWith($"/rooms/{sandboxRoom}", notification, StringComparison.Ordinal);

        // The template's users became new users of the sandbox, without a password.
        Assert.Equal(
            await Scalar<long>("SELECT count(*) FROM identity.memberships WHERE tenant_id = @t", ("t", template)),
            await Scalar<long>("SELECT count(*) FROM identity.users u JOIN identity.memberships m ON m.user_id = u.id WHERE m.tenant_id = @s AND u.password_hash IS NULL AND u.email LIKE '%+demo%'", ("s", sandbox)));

        await Superuser("UPDATE platform.demo_templates SET template_day = template_day + 3 WHERE key = 'aurora'");
    }

    [Fact]
    public async Task Outdated_staged_template_rows_are_staged_again_and_used()
    {
        var template = await EnsureTemplatesAsync();
        await Superuser("UPDATE platform.demo_templates SET staged_signature = 'outdated' WHERE key = 'harbor'");
        await using var api = new ApiFactory(database);
        await api.StartAsync();

        // The demo start-up (clean-up service) stages it again for the current catalog.
        var signature = await Eventually.UntilAsync(
            () => Scalar<string>("SELECT staged_signature FROM platform.demo_templates WHERE key = 'harbor'"), value => value != "outdated", Token);

        Assert.NotEqual("outdated", signature);
        Assert.Equal(
            await Scalar<long>("SELECT count(*) FROM property.rooms WHERE tenant_id = (SELECT template_tenant_id FROM platform.demo_templates WHERE key = 'harbor')"),
            await Scalar<long>("SELECT count(*) FROM platform.demo_template_rows WHERE template_key = 'harbor' AND table_name = 'property.rooms'"));
        Assert.NotEqual(Guid.Empty, template);
    }

    [Fact]
    public async Task Rls_diagnostic_sees_no_row_without_a_tenant_and_the_visitors_hotel_with_it()
    {
        await EnsureTemplatesAsync();
        using var visitor = database.Api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        var id = created.Body.GetProperty("id").GetGuid();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/demo/sandboxes/{id}/diagnostics/rls");
        request.Headers.Add("X-Demo-Token", created.Body.GetProperty("token").GetString());
        using var response = await visitor.SendAsync(request, Token);
        using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        using var forged = new HttpRequestMessage(HttpMethod.Get, $"/api/demo/sandboxes/{id}/diagnostics/rls");
        forged.Headers.Add("X-Demo-Token", "guessed");
        using var refused = await visitor.SendAsync(forged, Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var diagnostic = body.RootElement;
        Assert.Equal("hos_app", diagnostic.GetProperty("databaseRole").GetString());
        Assert.True(diagnostic.GetProperty("readOnly").GetBoolean());
        Assert.Equal(0, diagnostic.GetProperty("totalWithoutTenant").GetInt64());
        Assert.True(diagnostic.GetProperty("totalInYourHotel").GetInt64() > 0);
        var rooms = diagnostic.GetProperty("tables").EnumerateArray().Single(table => table.GetProperty("table").GetString() == "property.rooms");
        Assert.Equal((0L, 42L), (rooms.GetProperty("withoutTenant").GetInt64(), rooms.GetProperty("inYourHotel").GetInt64()));
        Assert.DoesNotContain(diagnostic.GetProperty("tables").EnumerateArray(), table => table.GetProperty("table").GetString() == "identity.users");
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    [Fact]
    public async Task T6_demo_endpoints_are_not_registered_when_demo_mode_is_off()
    {
        await EnsureTemplatesAsync();
        await using var production = new ApiFactory(database, settings: new Dictionary<string, string> { ["Demo:Enabled"] = "false" });
        await production.StartAsync();
        // With a staff token the fallback policy lets the request reach routing, which knows no such endpoint.
        using var staff = production.CreateClientAsTenant(DevSeed.Tenant, DevSeed.BoutiqueHotel);
        using var anonymous = production.CreateHttpsClient();

        var created = await staff.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        var anonymousAttempt = await anonymous.PostJsonAsync("/api/demo/sandboxes", new { }, Token);

        Assert.Equal(HttpStatusCode.NotFound, created.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAttempt.Status);
        var routes = production.Services.GetServices<Microsoft.AspNetCore.Routing.EndpointDataSource>()
            .SelectMany(source => source.Endpoints).OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty);
        Assert.DoesNotContain(routes, route => route.Contains("/api/demo", StringComparison.Ordinal));
    }

    [Fact]
    public async Task T6_only_demo_sandbox_tenants_can_be_deleted()
    {
        var template = await EnsureTemplatesAsync();

        var realHotel = await Assert.ThrowsAsync<PostgresException>(() => DeleteTenantAsync(DevSeed.Tenant.Value));
        var frozenTemplate = await Assert.ThrowsAsync<PostgresException>(() => DeleteTenantAsync(template));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, realHotel.SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, frozenTemplate.SqlState);
        Assert.Equal(0L, await DeleteTenantAsync(Guid.CreateVersion7()));
        Assert.True(await Scalar<long>("SELECT count(*) FROM property.rooms WHERE tenant_id = @t", ("t", DevSeed.Tenant.Value)) > 0);
    }

    [Fact]
    public async Task Expired_sandboxes_are_deleted_completely_with_their_users_by_the_clean_up()
    {
        await EnsureTemplatesAsync();
        await using var api = new ApiFactory(database, settings: new Dictionary<string, string> { ["Demo:CleanupInterval"] = "00:00:00.500" });
        await api.StartAsync();
        using var visitor = api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        var id = created.Body.GetProperty("id").GetGuid();
        var tenants = new[] { created.Body.GetProperty("hotel").GetProperty("tenantId").GetGuid(), created.Body.GetProperty("sibling").GetProperty("tenantId").GetGuid() };
        var users = await Scalar<long>("SELECT count(*) FROM identity.memberships WHERE tenant_id = ANY (@t)", ("t", tenants));
        Assert.True(users > 0);

        await Superuser("UPDATE platform.demo_sandboxes SET expires_at = @now - interval '1 minute' WHERE id = @id", ("id", id));

        Assert.Equal(0L, await Eventually.UntilAsync(() => Scalar<long>("SELECT count(*) FROM platform.demo_sandboxes WHERE id = @id", ("id", id)), count => count == 0, Token));
        foreach (var tenant in tenants)
        {
            Assert.Equal(0L, await TenantRowsAsync(tenant));
            Assert.False(await Scalar<bool>("SELECT EXISTS (SELECT 1 FROM platform.tenants WHERE id = @t)", ("t", tenant)));
        }

        Assert.Equal(0L, await Scalar<long>("SELECT count(*) FROM identity.users WHERE email LIKE '%+demo' || @p || '@%'", ("p", tenants[0].ToString()[..8])));
    }

    [Fact]
    public async Task At_most_the_configured_number_of_sandboxes_is_active_the_oldest_goes_first()
    {
        await EnsureTemplatesAsync();
        await Superuser("UPDATE platform.demo_sandboxes SET expires_at = @now - interval '1 minute'");
        await using var api = new ApiFactory(database, settings: new Dictionary<string, string> { ["Demo:MaxActiveSandboxes"] = "1" });
        await api.StartAsync();
        using var visitor = api.CreateHttpsClient();

        var first = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        var second = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);

        Assert.Equal(HttpStatusCode.Created, second.Status);
        var firstTenant = first.Body.GetProperty("hotel").GetProperty("tenantId").GetGuid();
        Assert.False(await Scalar<bool>("SELECT EXISTS (SELECT 1 FROM platform.tenants WHERE id = @t)", ("t", firstTenant)));
        Assert.Equal(1L, await Scalar<long>("SELECT count(*) FROM platform.demo_sandboxes WHERE expires_at > @now"));
    }

    [Fact]
    public async Task New_sandboxes_are_limited_per_client_ip()
    {
        await EnsureTemplatesAsync();
        await using var api = new ApiFactory(
            database, settings: new Dictionary<string, string> { ["RateLimiting:Enabled"] = "true", ["RateLimiting:DemoSandboxesPerHour"] = "2" });
        await api.StartAsync();
        using var visitor = api.CreateHttpsClient();

        var statuses = new List<HttpStatusCode>();
        ApiResponse? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            last = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
            statuses.Add(last.Status);
        }

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.TooManyRequests], statuses);
        Assert.Equal("rate_limit.exceeded", last!.Code);
        Assert.True(last.Headers.RetryAfter is not null || last.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task Sandbox_creation_is_a_security_event_the_application_role_cannot_read()
    {
        await EnsureTemplatesAsync();
        using var visitor = database.Api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        var tenant = created.Body.GetProperty("hotel").GetProperty("tenantId").GetGuid();

        Assert.Equal(1L, await Scalar<long>("SELECT count(*) FROM audit.security_events WHERE kind = 'demo.sandbox_created' AND tenant_id = @t", ("t", tenant)));
        await using var app = new NpgsqlConnection(database.AppConnectionString);
        await app.OpenAsync(Token);
        await using var read = new NpgsqlCommand("SELECT count(*) FROM audit.security_events", app);
        var denied = await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync(Token));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
    }

    /// <summary>Loads the dev seed and freezes its two hotels as the demo templates (once per database). Returns Aurora's template tenant.</summary>
    private async Task<Guid> EnsureTemplatesAsync()
    {
        await database.LoadDevSeedAsync(Token);
        await using var scope = database.Api.Services.CreateAsyncScope();
        var templates = scope.ServiceProvider.GetRequiredService<IDemoTemplates>();
        await templates.SnapshotAsync("aurora", DevSeed.Tenant, "Europe/Istanbul", Token);
        await templates.SnapshotAsync("harbor", _harbor, "Europe/London", Token);
        return await Scalar<Guid>("SELECT template_tenant_id FROM platform.demo_templates WHERE key = 'aurora'");
    }

    private async Task<long> DeleteTenantAsync(Guid tenant)
    {
        await using var app = new NpgsqlConnection(database.AppConnectionString);
        await app.OpenAsync(Token);
        await using var transaction = await app.BeginTransactionAsync(Token);
        await using var command = new NpgsqlCommand("SELECT platform.delete_demo_tenant(@t)", app, transaction);
        command.Parameters.AddWithValue("t", tenant);
        var deleted = (long)(await command.ExecuteScalarAsync(Token))!;
        await transaction.RollbackAsync(Token);
        return deleted;
    }

    /// <summary>Rows with this tenant id in every table of the database (and the tenant row itself).</summary>
    private async Task<long> TenantRowsAsync(Guid tenant)
    {
        var tables = await Scalar<string[]>(
            """
            SELECT array_agg(format('%I.%I', n.nspname, c.relname))
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped
            WHERE c.relkind IN ('r', 'p') AND NOT c.relispartition AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'audit')
              AND c.relname NOT IN ('outbox_messages', 'inbox_messages') AND n.nspname <> 'idempotency'
            """);
        var sql = string.Join(" + ", tables.Select(table => $"(SELECT count(*) FROM {table} WHERE tenant_id = @t)"));
        return await Scalar<long>($"SELECT {sql} + (SELECT count(*) FROM platform.tenants WHERE id = @t)", ("t", tenant));
    }

    private Task<T> Scalar<T>(string sql, params (string Name, object Value)[] parameters) =>
        SqlHelpers.ScalarAsync<T>(database.SuperuserConnectionString, sql, Token, parameters);

    private async Task Superuser(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
#pragma warning disable CA2100 // Test SQL.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.BindRunClock();
        await command.ExecuteNonQueryAsync(Token);
    }
}

using System.Net;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Security;
using HospitalityOS.BuildingBlocks.Infrastructure.Tenancy;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.IntegrationTests;
using HospitalityOS.Modules.Platform.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace HospitalityOS.Modules.Identity.Tests;

/// <summary>
/// Task 2.10, ADR-0007, rule T6: the demo role switch issues real access tokens for the sandbox's seeded users, so the
/// real permission system applies; it exists only in demo mode and only opens demo tenants.
/// </summary>
public sealed class DemoRoleSwitchTests(PostgresFixture database)
{
    private static readonly TenantId _harbor = new(Guid.Parse("0193c000-0000-7000-8002-000000000001"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_role_gets_a_real_token_of_its_seeded_user_and_the_real_permissions()
    {
        var sandbox = await CreateSandboxAsync();
        var codes = new Dictionary<string, string>
        {
            ["Receptionist"] = "REC",
            ["FrontOfficeManager"] = "FDM",
            ["Housekeeper"] = "HK",
            ["Technician"] = "TEC",
            ["Manager"] = "GM",

            // v0.2 presets (task 3.12).
            ["Kitchen"] = "KIT",
            ["Runner"] = "SRV",
            ["FoodAndBeverageManager"] = "FBM",
            ["HousekeepingSupervisor"] = "HKS",

            // F-7 (task 3.13).
            ["MaintenanceSupervisor"] = "MTS",
        };

        foreach (var (role, code) in codes)
        {
            using var visitor = database.Api.CreateHttpsClient();
            var switched = await SwitchAsync(visitor, sandbox, role);

            Assert.Equal(HttpStatusCode.OK, switched.Status);
            var jwt = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(switched.Body.GetProperty("accessToken").GetString());
            Assert.Equal(sandbox.Hotel.ToString(), jwt.Claims.Single(claim => claim.Type == TenantClaimTypes.TenantId).Value);
            Assert.Contains(jwt.Claims, claim => claim.Type == TenantClaimTypes.PropertyId);
            Assert.Contains(jwt.Claims, claim => claim.Type == AuthClaimTypes.Session);
            Assert.Equal(code, Assert.Single(switched.Body.GetProperty("roleAssignments").EnumerateArray()).GetProperty("roleCode").GetString());
            Assert.False(switched.Headers.Contains("Set-Cookie"), "The demo switch never sets a refresh cookie.");
        }

        // The real permission system: the receptionist reads folios, the housekeeper may not.
        using var reception = database.Api.CreateHttpsClient().WithBearer(await AccessTokenAsync(sandbox, "Receptionist"));
        using var housekeeper = database.Api.CreateHttpsClient().WithBearer(await AccessTokenAsync(sandbox, "Housekeeper"));
        var stayId = Guid.CreateVersion7();
        Assert.NotEqual(HttpStatusCode.Forbidden, (await reception.GetJsonAsync($"/api/folios?stayId={stayId}", Token)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await housekeeper.GetJsonAsync($"/api/folios?stayId={stayId}", Token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await housekeeper.GetJsonAsync("/api/me/permissions", Token)).Status);
    }

    [Fact]
    public async Task The_front_office_manager_of_both_hotels_runs_the_night_audit_and_the_receptionist_does_not()
    {
        var sandbox = await CreateSandboxAsync();

        foreach (var hotel in new[] { "Hotel", "Sibling" })
        {
            using var visitor = database.Api.CreateHttpsClient();
            var switched = await SwitchAsync(visitor, sandbox, "FrontOfficeManager", hotel);

            Assert.Equal(HttpStatusCode.OK, switched.Status);
            Assert.Equal(hotel == "Hotel" ? sandbox.Hotel : sandbox.Sibling, switched.Body.GetProperty("tenantId").GetGuid());
            Assert.Equal("FDM", Assert.Single(switched.Body.GetProperty("roleAssignments").EnumerateArray()).GetProperty("roleCode").GetString());

            // The role's real permissions (the system role template): the night audit, the folio reversal above the limit.
            using var manager = database.Api.CreateHttpsClient().WithBearer(switched.Body.GetProperty("accessToken").GetString()!);
            var permissions = (await manager.GetJsonAsync("/api/me/permissions", Token)).Body.GetProperty("permissions")
                .EnumerateArray().Select(permission => permission.GetString()).ToList();
            Assert.Contains(Permissions.NightAudit.Run, permissions);
            Assert.Contains("folio.reverse-above-limit", permissions);
        }

        using var reception = database.Api.CreateHttpsClient().WithBearer(await AccessTokenAsync(sandbox, "Receptionist"));
        var receptionPermissions = (await reception.GetJsonAsync("/api/me/permissions", Token)).Body.GetProperty("permissions")
            .EnumerateArray().Select(permission => permission.GetString()).ToList();
        Assert.DoesNotContain(Permissions.NightAudit.Run, receptionPermissions);
    }

    [Fact]
    public async Task The_sibling_hotel_signs_in_to_its_own_tenant()
    {
        var sandbox = await CreateSandboxAsync();
        using var visitor = database.Api.CreateHttpsClient();

        var switched = await SwitchAsync(visitor, sandbox, "Receptionist", "Sibling");

        Assert.Equal(HttpStatusCode.OK, switched.Status);
        Assert.Equal(sandbox.Sibling, switched.Body.GetProperty("tenantId").GetGuid());
        Assert.Equal("Harbor City Hotel", switched.Body.GetProperty("tenants")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_wrong_token_an_unknown_or_expired_sandbox_all_answer_404()
    {
        var sandbox = await CreateSandboxAsync();
        using var visitor = database.Api.CreateHttpsClient();

        var wrongToken = await SwitchAsync(visitor, sandbox with { Token = "not-the-token" }, "Receptionist");
        var unknown = await SwitchAsync(visitor, sandbox with { Id = Guid.CreateVersion7() }, "Receptionist");
        await SuperuserAsync("UPDATE platform.demo_sandboxes SET expires_at = @now - interval '1 second' WHERE id = @id", sandbox.Id);
        var expired = await SwitchAsync(visitor, sandbox, "Receptionist");

        Assert.All([wrongToken, unknown, expired], response => Assert.Equal(HttpStatusCode.NotFound, response.Status));
        Assert.All([wrongToken, unknown, expired], response => Assert.Equal("demo.sandbox_not_found", response.Code));
    }

    [Fact]
    public async Task Role_switches_racing_a_reset_answer_200_or_404_never_500()
    {
        var sandbox = await CreateSandboxAsync();
        using var visitor = database.Api.CreateHttpsClient();
        using var reset = new HttpRequestMessage(HttpMethod.Delete, $"/api/demo/sandboxes/{sandbox.Id}");
        reset.Headers.Add("X-Demo-Token", sandbox.Token);

        var switches = Enumerable.Range(0, 12).Select(index => SwitchAsync(visitor, sandbox, index % 2 == 0 ? "Receptionist" : "Housekeeper")).ToList();
        var deletion = visitor.SendAsync(reset, Token);
        var answers = await Task.WhenAll(switches);
        using var deleted = await deletion;

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.All(answers, answer => Assert.Contains(answer.Status, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }));
        // Whatever signed in before the reset was deleted with it: no session of the sandbox's users is left.
        Assert.Equal(0L, await SqlHelpers.ScalarAsync<long>(
            database.SuperuserConnectionString,
            "SELECT count(*) FROM identity.sessions WHERE selected_tenant_id = @t",
            Token,
            ("t", sandbox.Hotel)));
    }

    [Fact]
    public async Task Only_the_five_demo_roles_can_be_chosen()
    {
        var sandbox = await CreateSandboxAsync();
        using var visitor = database.Api.CreateHttpsClient();

        var owner = await SwitchAsync(visitor, sandbox, "Owner");
        var platformAdmin = await SwitchAsync(visitor, sandbox, "PlatformAdmin");

        Assert.Equal((HttpStatusCode.BadRequest, "demo.invalid_role"), (owner.Status, owner.Code));
        Assert.Equal(HttpStatusCode.BadRequest, platformAdmin.Status);
    }

    [Fact]
    public async Task T6_a_registry_entry_pointing_at_a_real_hotel_opens_nothing()
    {
        var real = await database.CreateTenantAsync(Token);
        await database.CreateStaffAsync(real, "REC", Token);
        var sandbox = await CreateSandboxAsync();
        // A forged registry row with a known token, whose "hotel" is a real (non-demo) tenant.
        await SuperuserAsync(
            "UPDATE platform.demo_sandboxes SET primary_tenant_id = @t, expires_at = @now + interval '1 hour' WHERE id = @id", sandbox.Id, ("t", real.TenantId.Value));
        using var visitor = database.Api.CreateHttpsClient();

        var switched = await SwitchAsync(visitor, sandbox, "Receptionist");

        Assert.Equal(HttpStatusCode.NotFound, switched.Status);
    }

    [Fact]
    public async Task T6_the_role_switch_does_not_exist_when_demo_mode_is_off()
    {
        await using var production = new ApiFactory(database, settings: new Dictionary<string, string> { ["Demo:Enabled"] = "false" });
        await production.StartAsync();
        using var staff = production.CreateClientAsTenant(DevSeed.Tenant, DevSeed.BoutiqueHotel);

        var response = await staff.PostJsonAsync($"/api/demo/sandboxes/{Guid.CreateVersion7()}/switch-role", new { role = "Receptionist" }, Token);

        Assert.Equal(HttpStatusCode.NotFound, response.Status);
        var routes = production.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText ?? string.Empty);
        Assert.DoesNotContain(routes, route => route.StartsWith("/api/demo", StringComparison.Ordinal));
    }

    private sealed record Sandbox(Guid Id, string Token, Guid Hotel, Guid Sibling);

    private async Task<Sandbox> CreateSandboxAsync()
    {
        await database.LoadDevSeedAsync(Token);
        await using (var scope = database.Api.Services.CreateAsyncScope())
        {
            var templates = scope.ServiceProvider.GetRequiredService<IDemoTemplates>();
            await templates.SnapshotAsync("aurora", DevSeed.Tenant, "Europe/Istanbul", Token);
            await templates.SnapshotAsync("harbor", _harbor, "Europe/London", Token);
        }

        using var visitor = database.Api.CreateHttpsClient();
        var created = await visitor.PostJsonAsync("/api/demo/sandboxes", new { }, Token);
        Assert.Equal(HttpStatusCode.Created, created.Status);
        return new Sandbox(
            created.Body.GetProperty("id").GetGuid(),
            created.Body.GetProperty("token").GetString()!,
            created.Body.GetProperty("hotel").GetProperty("tenantId").GetGuid(),
            created.Body.GetProperty("sibling").GetProperty("tenantId").GetGuid());
    }

    private static async Task<ApiResponse> SwitchAsync(HttpClient client, Sandbox sandbox, string role, string hotel = "Hotel")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/demo/sandboxes/{sandbox.Id}/switch-role")
        {
            Content = System.Net.Http.Json.JsonContent.Create(new { role, hotel }),
        };
        request.Headers.Add("X-Demo-Token", sandbox.Token);
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var body = string.IsNullOrEmpty(text) ? default : System.Text.Json.JsonDocument.Parse(text).RootElement.Clone();
        return new ApiResponse(response.StatusCode, body, response.Headers);
    }

    private async Task<string> AccessTokenAsync(Sandbox sandbox, string role)
    {
        using var client = database.Api.CreateHttpsClient();
        return (await SwitchAsync(client, sandbox, role)).Body.GetProperty("accessToken").GetString()!;
    }

    private async Task SuperuserAsync(string sql, Guid id, params (string Name, object Value)[] parameters)
    {
        await using var connection = new NpgsqlConnection(database.SuperuserConnectionString);
        await connection.OpenAsync(Token);
#pragma warning disable CA2100 // Test SQL.
        await using var command = new NpgsqlCommand(sql, connection);
#pragma warning restore CA2100
        command.Parameters.AddWithValue("id", id);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        command.BindRunClock();
        await command.ExecuteNonQueryAsync(Token);
    }
}

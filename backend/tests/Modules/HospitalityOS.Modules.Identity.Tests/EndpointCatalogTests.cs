using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.IntegrationTests;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace HospitalityOS.Modules.Identity.Tests;

/// <summary>
/// The startup check over the real API (task 0.7): the host started, so every endpoint declares a permission or an
/// exemption; the exemptions are pinned, so a new one is a reviewed change.
/// </summary>
public sealed class EndpointCatalogTests(PostgresFixture database)
{
    [Fact]
    public void Every_endpoint_of_the_api_declares_a_permission_or_an_exemption()
    {
        var endpoints = Endpoints();

        Assert.NotEmpty(endpoints);
        Assert.Empty(EndpointPermissionVerifier.FindViolations(endpoints));
    }

    [Fact]
    public void Guest_endpoints_live_under_the_guest_surface_and_declare_guest_capabilities_only()
    {
        // ADR-0022: every endpoint on /api/guest is a guest capability or anonymous guest entry; nothing else is. The guest
        // hub (task 3.3) is the guest surface's realtime channel.
        var endpoints = Endpoints();
        var guestSurface = endpoints
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api/guest/", StringComparison.Ordinal)
                || endpoint.RoutePattern.RawText!.StartsWith("/hubs/guest", StringComparison.Ordinal))
            .ToList();
        var capabilities = endpoints.Where(endpoint => endpoint.Metadata.GetMetadata<GuestCapabilityMetadata>() is not null).ToList();

        Assert.NotEmpty(capabilities);
        Assert.All(capabilities, endpoint => Assert.Contains(endpoint, guestSurface));
        Assert.All(guestSurface, endpoint => Assert.Null(endpoint.Metadata.GetMetadata<PermissionMetadata>()));
        Assert.Equal(
            [
                "ANY /hubs/guest", "ANY /hubs/guest/negotiate", "GET /api/guest/concierge/", "GET /api/guest/consents/", "GET /api/guest/dining/menu", "GET /api/guest/dining/orders",
                "GET /api/guest/folio", "GET /api/guest/hotel", "GET /api/guest/privacy", "GET /api/guest/requests", "GET /api/guest/stay", "POST /api/guest/concierge/messages", "POST /api/guest/concierge/tool-invocations/{id:guid}/cancellation",
                "POST /api/guest/concierge/tool-invocations/{id:guid}/confirmation", "POST /api/guest/dining/orders",
                "POST /api/guest/dining/orders/{id:guid}/cancellation", "POST /api/guest/requests", "PUT /api/guest/consents/", "PUT /api/guest/privacy",
            ],
            capabilities.Select(Describe).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Only_infrastructure_probes_the_sign_in_flow_own_permissions_the_realtime_hub_the_public_demo_the_deployment_kind_guest_entry_invitation_links_and_forgot_password_are_exempt()
    {
        var exempt = Endpoints()
            .Where(endpoint => endpoint.Metadata.GetMetadata<PermissionExemptionMetadata>() is not null)
            .Select(Describe)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                "ANY /health/live",
                "ANY /health/ready",
                "ANY /hubs/ops",
                "ANY /hubs/ops/negotiate",
                "DELETE /api/demo/sandboxes/{sandboxId:guid}",
                "DELETE /api/demo/sandboxes/{sandboxId:guid}/simulation/",
                "DELETE /api/sessions/current",
                "GET /api/demo/sandboxes/{sandboxId:guid}",
                "GET /api/demo/sandboxes/{sandboxId:guid}/diagnostics/rls",
                "GET /api/demo/sandboxes/{sandboxId:guid}/simulation/",
                "GET /api/deployment",
                "GET /api/files",
                "GET /api/me/permissions",
                "POST /api/demo/sandboxes/",
                "POST /api/demo/sandboxes/{sandboxId:guid}/guest-access",
                "POST /api/demo/sandboxes/{sandboxId:guid}/simulation/",
                "POST /api/demo/sandboxes/{sandboxId:guid}/simulation/finish",
                "POST /api/demo/sandboxes/{sandboxId:guid}/switch-role",
                "POST /api/guest/room-entry",
                "POST /api/guest/room-entry/verifications",
                "POST /api/guest/sessions",
                "POST /api/invitations/acceptances",
                "POST /api/invitations/acceptances/current-user",
                "POST /api/invitations/lookup",
                "POST /api/password-resets/",
                "POST /api/password-resets/confirmations",
                "POST /api/sessions/",
                "POST /api/sessions/current/refresh",
                "POST /api/sessions/current/select-property",
                "PUT /api/demo/sandboxes/{sandboxId:guid}/simulation/speed",
            ],
            exempt);
    }

    private List<RouteEndpoint> Endpoints() =>
        [.. database.Api.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()];

    private static string Describe(RouteEndpoint endpoint) =>
        $"{string.Join(',', endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"])} {endpoint.RoutePattern.RawText}";
}

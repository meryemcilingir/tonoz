using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace HospitalityOS.BuildingBlocks.Tests.Authorization;

/// <summary>The startup check of task 0.7 on hand-made endpoints, including deliberate violations.</summary>
public sealed class EndpointPermissionVerifierTests
{
    [Fact]
    public void Endpoint_with_one_permission_or_one_exemption_complies()
    {
        var endpoints = new[]
        {
            Endpoint("/api/reservations", new PermissionMetadata("reservations.view")),
            Endpoint("/health/live", new PermissionExemptionMetadata("probe")),
        };

        Assert.Empty(EndpointPermissionVerifier.FindViolations(endpoints));
    }

    [Fact]
    public void Endpoint_without_permission_is_reported_with_method_and_route()
    {
        var violations = EndpointPermissionVerifier.FindViolations([Endpoint("/api/rooms", new HttpMethodMetadata(["GET"]))]);

        Assert.Equal(["GET /api/rooms declares no permission"], violations);
    }

    [Fact]
    public void Endpoint_with_two_permissions_is_reported()
    {
        var violations = EndpointPermissionVerifier.FindViolations(
            [Endpoint("/api/folios", new PermissionMetadata("folio.view"), new PermissionMetadata("folio.reverse"))]);

        Assert.Equal(["/api/folios declares more than one permission"], violations);
    }

    [Fact]
    public void Endpoint_with_a_permission_and_an_exemption_is_reported()
    {
        var violations = EndpointPermissionVerifier.FindViolations(
            [Endpoint("/api/stays", new PermissionMetadata("stays.check-in"), new PermissionExemptionMetadata("why not"))]);

        Assert.Equal(["/api/stays declares a permission and an exemption"], violations);
    }

    [Fact]
    public void Guest_capability_counts_as_the_one_access_rule_on_the_guest_surface()
    {
        var endpoints = new[]
        {
            Endpoint("/api/guest/stay", new GuestCapabilityMetadata("guest.stay.view")),
            Endpoint("/api/guest/sessions", new PermissionExemptionMetadata("guest entry")),
        };

        Assert.Empty(EndpointPermissionVerifier.FindViolations(endpoints));
    }

    [Fact]
    public void Staff_permission_on_the_guest_surface_is_reported()
    {
        // ADR-0022: the guest surface authenticates guests only; a staff permission there could never be satisfied safely.
        var violations = EndpointPermissionVerifier.FindViolations([Endpoint("/api/guest/folio", new PermissionMetadata("folio.view"))]);

        Assert.Equal(["/api/guest/folio is on the guest surface but requires a staff permission"], violations);
    }

    [Fact]
    public void Guest_capability_outside_the_guest_surface_is_reported()
    {
        var violations = EndpointPermissionVerifier.FindViolations([Endpoint("/api/stays/{id}", new GuestCapabilityMetadata("guest.stay.view"))]);

        Assert.Equal(["/api/stays/{id} requires a guest capability outside the guest surface (/api/guest)"], violations);
    }

    [Fact]
    public void Guest_capability_and_permission_together_are_reported()
    {
        var violations = EndpointPermissionVerifier.FindViolations(
            [Endpoint("/api/guest/stay", new GuestCapabilityMetadata("guest.stay.view"), new PermissionMetadata("stays.check-in"))]);

        Assert.Equal(["/api/guest/stay declares more than one permission"], violations);
    }

    [Fact]
    public void Guest_capability_outside_the_fixed_set_is_rejected() =>
        Assert.Throws<ArgumentException>(() => new GuestAccessRequirement("guest.rooms.unlock"));

    [Fact]
    public void Require_permission_rejects_a_permission_outside_the_catalog() =>
        Assert.Throws<ArgumentException>(() => new PermissionRequirement("reservations.teleport"));

    private static RouteEndpoint Endpoint(string route, params object[] metadata) =>
        new(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0, new EndpointMetadataCollection(metadata), route);
}

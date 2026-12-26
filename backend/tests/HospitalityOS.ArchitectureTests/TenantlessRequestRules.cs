using System.Reflection;
using HospitalityOS.BuildingBlocks.Dispatching;

namespace HospitalityOS.ArchitectureTests;

/// <summary>
/// ADR-0013: only the sign-in flow may run without a tenant context. Every other request fails closed (T1); a new
/// tenant-less request needs a new decision, not just the marker interface.
/// </summary>
internal static class TenantlessRequestRules
{
    /// <summary>Full names of the requests allowed to implement <see cref="ITenantlessRequest"/>.</summary>
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        "HospitalityOS.Modules.Identity.Features.Login.Login",
        "HospitalityOS.Modules.Identity.Features.RefreshSession.RefreshSession",
        "HospitalityOS.Modules.Identity.Features.Logout.Logout",
        "HospitalityOS.Modules.Identity.Features.SelectProperty.SelectProperty",
        "HospitalityOS.Modules.Identity.Features.SwitchDemoRole.SwitchDemoRole",
        // Task 3.11 (ADR-0032): the simulator's actors sign in like the role switch, only in a live sandbox's tenant.
        "HospitalityOS.Modules.Identity.Features.DemoActors.StartDemoActorSession",
        // Task 3.8 (ADR-0024): forgot password works on the global user before any sign-in.
        "HospitalityOS.Modules.Identity.Features.PasswordReset.RequestPasswordReset",
        "HospitalityOS.Modules.Identity.Features.PasswordReset.ResetPassword",
    };

    /// <summary>Concrete types in <paramref name="assemblies"/> that implement the marker.</summary>
    public static IReadOnlyList<string> TenantlessRequests(IEnumerable<Assembly> assemblies) =>
        [.. assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false } && typeof(ITenantlessRequest).IsAssignableFrom(type))
            .Select(type => type.FullName!)
            .Order(StringComparer.Ordinal)];

    /// <summary>Implementations that are not on the allow list. Empty means compliant.</summary>
    public static IReadOnlyList<string> FindViolations(IEnumerable<Assembly> assemblies) =>
        [.. TenantlessRequests(assemblies).Where(name => !Allowed.Contains(name))];

    /// <summary>Every product assembly: building blocks, host, every module and its Contracts.</summary>
    public static IEnumerable<Assembly> ProductAssemblies() =>
        [Solution.BuildingBlocks, Solution.BuildingBlocksInfrastructure, Solution.Host,
            .. Solution.Modules.SelectMany(module => new[] { module.Internals, module.Contracts })];
}

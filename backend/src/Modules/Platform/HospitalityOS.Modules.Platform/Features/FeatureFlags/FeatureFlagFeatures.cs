using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Platform.Contracts;
using HospitalityOS.Modules.Platform.Domain.FeatureFlags;
using HospitalityOS.Modules.Platform.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Platform.Features.FeatureFlags;

/// <summary><see cref="IFeatureFlags"/>: property row, else tenant row, else the default — a plain read in the caller's unit of work.</summary>
internal sealed class FeatureFlags(PlatformDbContext db, ITenantContext tenant) : IFeatureFlags
{
    public async Task<bool> IsEnabledAsync(string key, CancellationToken cancellationToken)
    {
        var fallback = FeatureFlagCatalog.Defaults.GetValueOrDefault(key);
        if (tenant.TenantId is not { } tenantId)
        {
            return fallback;
        }

        var propertyId = tenant.PropertyId?.Value;
        var rows = await db.FeatureFlags.AsNoTracking()
            .Where(flag => flag.Key == key && ((flag.Scope == FlagScope.Tenant && flag.ScopeId == tenantId.Value) || (flag.Scope == FlagScope.Property && flag.ScopeId == propertyId)))
            .Select(flag => new { flag.Scope, flag.Value })
            .ToListAsync(cancellationToken);
        return rows.FirstOrDefault(row => row.Scope == FlagScope.Property)?.Value ?? rows.FirstOrDefault(row => row.Scope == FlagScope.Tenant)?.Value ?? fallback;
    }
}

/// <summary>A flag as the settings show it: default, the group's and this hotel's value (null = inherited), the result.</summary>
internal sealed record FeatureFlagResponse(string Key, bool Default, bool? TenantValue, bool? PropertyValue, bool Enabled, bool CanSetTenant);

internal sealed record FeatureFlagBody(string Scope, bool? Value);

/// <summary>Task 5.9: the flags for the selected property.</summary>
internal sealed record ListFeatureFlags : IQuery<Result<IReadOnlyList<FeatureFlagResponse>>>;

internal sealed class ListFeatureFlagsHandler(PlatformDbContext db, ITenantContext tenant, IPermissionResolver permissions)
    : IQueryHandler<ListFeatureFlags, Result<IReadOnlyList<FeatureFlagResponse>>>
{
    public async Task<Result<IReadOnlyList<FeatureFlagResponse>>> HandleAsync(ListFeatureFlags request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var tenantId = tenant.RequireTenantId();
        var rows = await db.FeatureFlags.AsNoTracking()
            .Where(flag => (flag.Scope == FlagScope.Tenant && flag.ScopeId == tenantId.Value) || (flag.Scope == FlagScope.Property && flag.ScopeId == propertyId.Value))
            .ToListAsync(cancellationToken);
        var canSetTenant = (await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.Organization.PropertiesManage);
        return Result.Success<IReadOnlyList<FeatureFlagResponse>>(
        [
            .. FeatureFlagCatalog.Defaults.Select(pair =>
            {
                var group = rows.FirstOrDefault(row => row.Key == pair.Key && row.Scope == FlagScope.Tenant)?.Value;
                var hotel = rows.FirstOrDefault(row => row.Key == pair.Key && row.Scope == FlagScope.Property)?.Value;
                return new FeatureFlagResponse(pair.Key, pair.Value, group, hotel, hotel ?? group ?? pair.Value, canSetTenant);
            }),
        ]);
    }
}

/// <summary>
/// Sets (or, with <c>Value</c> null, removes) a flag's value for this hotel (<c>property.setup.manage</c>) or for every
/// hotel of the group — only for whoever manages the group's properties (<c>org.properties.manage</c>, checked here).
/// </summary>
internal sealed record SetFeatureFlag(string Key, string Scope, bool? Value) : ICommand<Result<FeatureFlagResponse>>;

internal sealed class SetFeatureFlagValidator : AbstractValidator<SetFeatureFlag>
{
    public SetFeatureFlagValidator()
    {
        RuleFor(request => request.Scope).Must(scope => scope is nameof(FlagScope.Tenant) or nameof(FlagScope.Property)).WithMessage("Tenant or Property.");
    }
}

internal sealed class SetFeatureFlagHandler(PlatformDbContext db, ITenantContext tenant, ICurrentUser user, IPermissionResolver permissions, IClock clock)
    : ICommandHandler<SetFeatureFlag, Result<FeatureFlagResponse>>
{
    public static readonly Error UnknownFlag = Error.NotFound("platform.flag_not_found", "There is no such feature.");

    public static readonly Error GroupNotAllowed = Error.Forbidden("platform.flag_scope_not_allowed", "Only whoever manages the group's hotels may set a feature for all of them.");

    public async Task<Result<FeatureFlagResponse>> HandleAsync(SetFeatureFlag request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        if (!FeatureFlagCatalog.Defaults.ContainsKey(request.Key))
        {
            return UnknownFlag;
        }

        var tenantId = tenant.RequireTenantId();
        var scope = Enum.Parse<FlagScope>(request.Scope);
        if (scope == FlagScope.Tenant && !(await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.Organization.PropertiesManage))
        {
            return GroupNotAllowed;
        }

        var scopeId = scope == FlagScope.Tenant ? tenantId.Value : propertyId.Value;
        var row = await db.FeatureFlags.SingleOrDefaultAsync(flag => flag.Key == request.Key && flag.Scope == scope && flag.ScopeId == scopeId, cancellationToken);
        var now = clock.UtcNow;
        if (request.Value is not { } value)
        {
            if (row is not null)
            {
                db.FeatureFlags.Remove(row);
            }
        }
        else if (row is null)
        {
            db.FeatureFlags.Add(FeatureFlag.Create(tenantId, scope, scopeId, request.Key, value, user.UserId, now));
        }
        else
        {
            row.Set(value, user.UserId, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        var rows = await db.FeatureFlags
            .Where(flag => flag.Key == request.Key && ((flag.Scope == FlagScope.Tenant && flag.ScopeId == tenantId.Value) || (flag.Scope == FlagScope.Property && flag.ScopeId == propertyId.Value)))
            .ToListAsync(cancellationToken);
        var group = rows.FirstOrDefault(flag => flag.Scope == FlagScope.Tenant)?.Value;
        var hotel = rows.FirstOrDefault(flag => flag.Scope == FlagScope.Property)?.Value;
        var fallback = FeatureFlagCatalog.Defaults[request.Key];
        return new FeatureFlagResponse(request.Key, fallback, group, hotel, hotel ?? group ?? fallback, (await permissions.GetPermissionsAsync(cancellationToken)).Contains(Permissions.Organization.PropertiesManage));
    }
}

internal static class FeatureFlagEndpoints
{
    /// <summary><c>/api/feature-flags</c> (task 5.9): read and set for the selected hotel (<c>property.setup.manage</c>).</summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var flags = endpoints.MapGroup("/api/feature-flags").WithTags("Feature flags");
        flags.MapGet(
                string.Empty,
                async (IDispatcher dispatcher, CancellationToken cancellationToken) => (await dispatcher.QueryAsync(new ListFeatureFlags(), cancellationToken)).ToHttpResult())
            .WithName("ListFeatureFlags")
            .RequirePermission(Permissions.PropertySetup.Manage);

        flags.MapPut(
                "/{key}",
                async (string key, FeatureFlagBody body, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new SetFeatureFlag(key, body.Scope, body.Value), cancellationToken)).ToHttpResult())
            .WithName("SetFeatureFlag")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.PropertySetup.Manage);
    }
}

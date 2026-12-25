using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

/// <summary>
/// One category's effective routing (S6) and SLA (S1): the property's own values or the defaults (<c>Customised</c> false).
/// <c>DefaultDepartment</c> is where it goes without a route of the property.
/// </summary>
internal sealed record CategoryPolicyResponse(
    string Category,
    bool GuestCanRequest,
    string Department,
    string DefaultDepartment,
    int TargetMinutes,
    int Level2AfterMinutes,
    bool Customised);

// ---------- ListCategoryPolicies ----------

/// <summary>Every category with its route and SLA (<c>sla.view</c>).</summary>
internal sealed record ListCategoryPolicies : IQuery<Result<IReadOnlyList<CategoryPolicyResponse>>>;

internal sealed class ListCategoryPoliciesHandler(GuestServicesDbContext db, ITenantContext tenant) : IQueryHandler<ListCategoryPolicies, Result<IReadOnlyList<CategoryPolicyResponse>>>
{
    public async Task<Result<IReadOnlyList<CategoryPolicyResponse>>> HandleAsync(ListCategoryPolicies request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        return Result.Success(await CategoryPolicies.ReadAsync(db, propertyId, cancellationToken));
    }
}

internal static class CategoryPolicies
{
    public static async Task<IReadOnlyList<CategoryPolicyResponse>> ReadAsync(GuestServicesDbContext db, PropertyId propertyId, CancellationToken cancellationToken)
    {
        var routes = await db.Routes.AsNoTracking().Where(route => route.PropertyId == propertyId).ToDictionaryAsync(route => route.Category, cancellationToken);
        var slas = await db.SlaPolicies.AsNoTracking().Where(policy => policy.PropertyId == propertyId).ToDictionaryAsync(policy => policy.Category, cancellationToken);
        return [.. Enum.GetValues<RequestCategory>().Select(category =>
        {
            var defaultDepartment = RequestCatalog.DefaultRoute(category) ?? RequestDepartment.FrontOffice;
            var route = routes.GetValueOrDefault(category);
            var sla = slas.GetValueOrDefault(category);
            return new CategoryPolicyResponse(
                category.ToString(),
                RequestCatalog.GuestCategories.Contains(category),
                (route?.Department ?? defaultDepartment).ToString(),
                defaultDepartment.ToString(),
                sla?.TargetMinutes ?? RequestCatalog.DefaultTargetMinutes(category),
                sla?.Level2AfterMinutes ?? RequestCatalog.DefaultLevel2AfterMinutes,
                route is not null || sla is not null);
        })];
    }
}

// ---------- SetCategoryPolicy ----------

/// <summary>
/// Sets a category's route and SLA for the property (<c>sla.policies.manage</c>). New requests use it; existing ones keep
/// the SLA they were created with (S1).
/// </summary>
internal sealed record SetCategoryPolicy(string Category, string Department, int TargetMinutes, int Level2AfterMinutes) : ICommand<Result<IReadOnlyList<CategoryPolicyResponse>>>;

internal sealed record CategoryPolicyBody(string Category, string Department, int TargetMinutes, int Level2AfterMinutes);

internal sealed class SetCategoryPolicyValidator : AbstractValidator<SetCategoryPolicy>
{
    public SetCategoryPolicyValidator()
    {
        RuleFor(request => request.Category).Must(value => Enum.TryParse<RequestCategory>(value, out _)).WithMessage("Unknown category.");
        RuleFor(request => request.Department).Must(value => Enum.TryParse<RequestDepartment>(value, out _)).WithMessage("Unknown department.");
        RuleFor(request => request.TargetMinutes).InclusiveBetween(SlaPolicy.MinMinutes, SlaPolicy.MaxMinutes);
        RuleFor(request => request.Level2AfterMinutes).InclusiveBetween(SlaPolicy.MinMinutes, SlaPolicy.MaxMinutes);

        // An early check-in is a room-readiness promise: only Housekeeping can keep it.
        RuleFor(request => request.Department)
            .Equal(nameof(RequestDepartment.Housekeeping))
            .When(request => request.Category == nameof(RequestCategory.EarlyCheckIn))
            .WithMessage("Early check-in requests always go to housekeeping.");
    }
}

internal sealed class SetCategoryPolicyHandler(GuestServicesDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock)
    : ICommandHandler<SetCategoryPolicy, Result<IReadOnlyList<CategoryPolicyResponse>>>
{
    public async Task<Result<IReadOnlyList<CategoryPolicyResponse>>> HandleAsync(SetCategoryPolicy request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var category = Enum.Parse<RequestCategory>(request.Category);
        var now = clock.UtcNow;
        var route = await db.Routes.SingleOrDefaultAsync(row => row.PropertyId == propertyId && row.Category == category, cancellationToken);
        if (route is null)
        {
            route = CategoryRoute.Create(tenant.RequireTenantId(), propertyId, category);
            db.Routes.Add(route);
        }

        route.Set(Enum.Parse<RequestDepartment>(request.Department), user.UserId, now);
        var policy = await db.SlaPolicies.SingleOrDefaultAsync(row => row.PropertyId == propertyId && row.Category == category, cancellationToken);
        if (policy is null)
        {
            policy = SlaPolicy.Create(tenant.RequireTenantId(), propertyId, category);
            db.SlaPolicies.Add(policy);
        }

        policy.Set(request.TargetMinutes, request.Level2AfterMinutes, user.UserId, now);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(await CategoryPolicies.ReadAsync(db, propertyId, cancellationToken));
    }
}

using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Automation.Domain;
using HospitalityOS.Modules.Automation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Automation.Features;

/// <summary>The property's limits (AU3, AU7). <c>RowVersion</c> null until saved once.</summary>
internal sealed record AutomationSettingsResponse(int RuleHourlyLimit, int PropertyHourlyLimit, uint? RowVersion);

internal sealed record AutomationSettingsBody(int RuleHourlyLimit, int PropertyHourlyLimit, uint? RowVersion);

internal sealed record GetAutomationSettings : IQuery<Result<AutomationSettingsResponse>>;

internal sealed class GetAutomationSettingsHandler(AutomationDbContext db, ITenantContext tenant) : IQueryHandler<GetAutomationSettings, Result<AutomationSettingsResponse>>
{
    public async Task<Result<AutomationSettingsResponse>> HandleAsync(GetAutomationSettings request, CancellationToken cancellationToken)
    {
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(settings => settings.PropertyId == tenant.PropertyId, cancellationToken);
        return row is null
            ? new AutomationSettingsResponse(AutomationSettings.DefaultRuleHourlyLimit, AutomationSettings.DefaultPropertyHourlyLimit, null)
            : new AutomationSettingsResponse(row.RuleHourlyLimit, row.PropertyHourlyLimit, row.RowVersion);
    }
}

internal sealed record SetAutomationSettings(int RuleHourlyLimit, int PropertyHourlyLimit, uint? RowVersion) : ICommand<Result<AutomationSettingsResponse>>;

internal sealed class SetAutomationSettingsValidator : AbstractValidator<SetAutomationSettings>
{
    public SetAutomationSettingsValidator()
    {
        RuleFor(request => request.RuleHourlyLimit).InclusiveBetween(1, 120);
        RuleFor(request => request.PropertyHourlyLimit).InclusiveBetween(1, 1000).GreaterThanOrEqualTo(request => request.RuleHourlyLimit);
    }
}

internal sealed class SetAutomationSettingsHandler(AutomationDbContext db, ITenantContext tenant) : ICommandHandler<SetAutomationSettings, Result<AutomationSettingsResponse>>
{
    public async Task<Result<AutomationSettingsResponse>> HandleAsync(SetAutomationSettings request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var row = await db.Settings.FirstOrDefaultAsync(settings => settings.PropertyId == propertyId, cancellationToken);
        if (row is null)
        {
            row = AutomationSettings.Defaults(tenant.RequireTenantId(), propertyId);
            db.Settings.Add(row);
        }
        else if (row.RowVersion != request.RowVersion)
        {
            return AutomationErrors.SettingsChanged;
        }

        row.Set(request.RuleHourlyLimit, request.PropertyHourlyLimit);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is DbUpdateConcurrencyException or DbUpdateException)
        {
            return AutomationErrors.SettingsChanged;
        }

        return new AutomationSettingsResponse(row.RuleHourlyLimit, row.PropertyHourlyLimit, row.RowVersion);
    }
}

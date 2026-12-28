using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.Identity.Contracts;
using HospitalityOS.Modules.Notifications.Contracts;
using HospitalityOS.Modules.Notifications.Domain;

namespace HospitalityOS.Modules.Notifications.Features;

/// <summary>An automation's notification to the holders of a permission (ADR-0035). Idempotent per source and recipient.</summary>
internal sealed record NotifyFromAutomation(Guid SourceId, string AudiencePermission, string RuleName, string Message, Guid? RoomId, string? Link)
    : ICommand<Result<int>>, IIdempotentCommand;

internal sealed class NotifyFromAutomationValidator : AbstractValidator<NotifyFromAutomation>
{
    public NotifyFromAutomationValidator()
    {
        RuleFor(request => request.AudiencePermission).Must(permission => Permissions.All.Contains(permission) && !Permissions.IsPlatformPermission(permission));
        RuleFor(request => request.RuleName).NotEmpty().MaximumLength(120);
        RuleFor(request => request.Message).NotEmpty().MaximumLength(200);
        RuleFor(request => request.Link).MaximumLength(200);
    }
}

internal sealed class NotifyFromAutomationHandler(ITenantContext tenant, IIdentityApi identity, Notifier notifier) : ICommandHandler<NotifyFromAutomation, Result<int>>
{
    public async Task<Result<int>> HandleAsync(NotifyFromAutomation request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var recipients = await identity.ListWithPermissionAsync(request.AudiencePermission, cancellationToken);
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["rule"] = request.RuleName,
            ["message"] = request.Message,
            ["room"] = await notifier.RoomNumberAsync(propertyId, request.RoomId, cancellationToken),
        };
        await notifier.ToUsersAsync(
            tenant.RequireTenantId(), propertyId, request.SourceId, [.. recipients.Select(recipient => recipient.Id)], NotificationKinds.Automation, "info", parameters, request.Link, cancellationToken);
        return recipients.Count;
    }
}

/// <summary><see cref="INotificationsAutomation"/> through Notifications' dispatcher.</summary>
internal sealed class NotificationsAutomation(IDispatcher dispatcher) : INotificationsAutomation
{
    public Task<Result<int>> NotifyAsync(Guid sourceId, string audiencePermission, string ruleName, string message, Guid? roomId, string? link, CancellationToken cancellationToken) =>
        dispatcher.SendAsync(new NotifyFromAutomation(sourceId, audiencePermission, ruleName, message, roomId, link), cancellationToken);
}

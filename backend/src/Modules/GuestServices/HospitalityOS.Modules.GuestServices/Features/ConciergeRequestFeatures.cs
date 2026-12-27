using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts;
using HospitalityOS.Modules.GuestServices.Domain;

namespace HospitalityOS.Modules.GuestServices.Features;

// What the concierge does for a guest after the guest confirmed it (task 4.2, ADR-0033). Reached only through
// IGuestServicesConcierge; the stay comes from the orchestrator, which took it from the guest's session (A1).

/// <summary>A request for the stay's room on the channel <c>Concierge</c>, under the stay's limit (S7) and the step's idempotency key (A4).</summary>
internal sealed record CreateStayRequest(Guid StayId, string Category, string? Description, string Language) : ICommand<Result<ConciergeRequestCreated>>, IIdempotentCommand;

internal sealed class CreateStayRequestValidator : AbstractValidator<CreateStayRequest>
{
    public static readonly IReadOnlySet<RequestCategory> Allowed = new HashSet<RequestCategory>(RequestCatalog.GuestCategories) { RequestCategory.Reception, RequestCategory.LateCheckOut };

    public CreateStayRequestValidator()
    {
        RuleFor(request => request.Category)
            .Must(value => EnumText.TryParse<RequestCategory>(value, out var category) && Allowed.Contains(category))
            .WithMessage("Unknown category.");
        RuleFor(request => request.Description).MaximumLength(ServiceRequest.DescriptionMaxLength);
        RuleFor(request => request.Language).MaximumLength(8);
    }
}

internal sealed class CreateStayRequestHandler(ITenantContext tenant, IFrontDeskApi frontDesk, RequestIntake intake, GuestRequestGate gate)
    : ICommandHandler<CreateStayRequest, Result<ConciergeRequestCreated>>
{
    public async Task<Result<ConciergeRequestCreated>> HandleAsync(CreateStayRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || await frontDesk.GetInHouseStayAsync(request.StayId, cancellationToken) is not { } stay)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        if (await gate.LimitAsync(tenant.RequireTenantId(), propertyId, stay.StayId, cancellationToken) is not null)
        {
            return GuestServicesErrors.TooManyRequests;
        }

        var category = Enum.Parse<RequestCategory>(request.Category);
        var created = await intake.CreateAsync(
            propertyId, category, RequestChannel.Concierge, RequestPriority.Normal, request.Description, request.Language,
            stay.StayId, stay.RoomId, null, [], null, null, cancellationToken);
        return new ConciergeRequestCreated(created.Id, created.Category.ToString(), created.DueAt, created.Department.ToText());
    }
}

/// <summary>The privacy of the stay's room (DND/MUR/None), as the guest app sets it (H4 reactions follow from its event).</summary>
internal sealed record SetStayPrivacy(Guid StayId, string State) : ICommand<Result<string>>, IIdempotentCommand;

internal sealed class SetStayPrivacyValidator : AbstractValidator<SetStayPrivacy>
{
    public SetStayPrivacyValidator() =>
        RuleFor(request => request.State).Must(value => EnumText.IsName<PrivacyState>(value)).WithMessage("Unknown privacy state.");
}

internal sealed class SetStayPrivacyHandler(ITenantContext tenant, IFrontDeskApi frontDesk, PrivacyChanges changes) : ICommandHandler<SetStayPrivacy, Result<string>>
{
    public async Task<Result<string>> HandleAsync(SetStayPrivacy request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || await frontDesk.GetInHouseStayAsync(request.StayId, cancellationToken) is not { } stay)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        var row = await changes.SetAsync(propertyId, stay.RoomId, Enum.Parse<PrivacyState>(request.State), stay.StayId, null, cancellationToken);
        return row.State.ToString();
    }
}

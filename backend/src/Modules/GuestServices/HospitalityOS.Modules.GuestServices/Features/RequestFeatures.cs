using FluentValidation;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Idempotency;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.FrontDesk.Contracts;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using HospitalityOS.Modules.Reservations.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

/// <summary>A request as the staff queue shows it: SLA times in UTC (the client shows them in the property's time zone).</summary>
internal sealed record ServiceRequestResponse(
    Guid Id,
    string Category,
    string? Description,
    string? Language,
    string Channel,
    string Status,
    string Department,
    string Priority,
    Guid? RoomId,
    string? RoomNumber,
    Guid? StayId,
    Guid? ReservationId,
    IReadOnlyList<string> ArrivalRoomNumbers,
    DateTimeOffset? RequestedFor,
    DateTimeOffset CreatedAt,
    DateTimeOffset DueAt,
    DateTimeOffset? BreachedAt,
    int EscalationLevel,
    int ReopenCount,
    DateTimeOffset? CompletedAt,
    bool RoutedEntityCreated,
    RequestTranslationView? Translation = null,
    AutomationOrigin? Automation = null);

/// <summary>
/// The guest's text in the staff's language (task 3.6, ADR-0030): <c>Translated</c> with the text, <c>NotAllowed</c> (the
/// guest has not allowed AI processing), <c>Unavailable</c> (the provider failed); <see langword="null"/> while it is pending
/// or when there is nothing to translate. The original stays in <c>Description</c>.
/// </summary>
internal sealed record RequestTranslationView(string Status, string? Text, string? Language, bool Simulated);

/// <summary>
/// A request as its guest sees it: what they asked and where it stands — <c>Received</c>, <c>InProgress</c>,
/// <c>Completed</c> or <c>Cancelled</c>. No SLA, department or escalation internals.
/// </summary>
internal sealed record GuestRequestResponse(Guid Id, string Category, string? Description, string Status, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);

/// <summary>Writes a new request with its events, in the caller's unit of work.</summary>
internal sealed class RequestIntake(
    AutomationActor automation,
    GuestServicesDbContext db,
    ITenantContext tenant,
    RequestPolicies policies,
    IIntegrationEventPublisher publisher,
    RequestHints hints,
    IClock clock)
{
    public async Task<ServiceRequest> CreateAsync(
        PropertyId propertyId,
        RequestCategory category,
        RequestChannel channel,
        RequestPriority priority,
        string? description,
        string? language,
        Guid? stayId,
        Guid? roomId,
        Guid? reservationId,
        IReadOnlyList<Guid> lineIds,
        DateTimeOffset? requestedFor,
        UserId? createdBy,
        CancellationToken cancellationToken)
    {
        var department = await policies.RouteAsync(propertyId, category, cancellationToken);
        var (target, level2) = await policies.SlaAsync(propertyId, category, cancellationToken);
        var request = ServiceRequest.Create(
            tenant.RequireTenantId(), propertyId, category, department, channel, priority, description, language, stayId, roomId, reservationId, lineIds,
            requestedFor, target, level2, createdBy, clock.UtcNow);
        request.MarkCreatedBy(automation.Origin); // task 5.5: "created by automation"
        db.Requests.Add(request);
        await db.SaveChangesAsync(cancellationToken);
        await publisher.PublishAsync(new ServiceRequestCreated(request.Id, stayId, roomId, category.ToString(), channel.ToString(), language), cancellationToken);
        await PublishRoutedAsync(publisher, request, cancellationToken);
        await hints.ChangedAsync(request, cancellationToken);
        return request;
    }

    /// <summary>S6: Housekeeping and Maintenance create a task or work order from the event; the front desk works on the request itself.</summary>
    public static Task PublishRoutedAsync(IIntegrationEventPublisher publisher, ServiceRequest request, CancellationToken cancellationToken) =>
        request.Department == RequestDepartment.FrontOffice
            ? Task.CompletedTask
            : publisher.PublishAsync(
                new ServiceRequestRouted(
                    request.Id, request.Department.ToText(), request.Category.ToString(), request.Priority.ToString(), request.RoomId, request.StayId,
                    request.ReservationId, request.ReservationLineIds, request.RequestedFor, request.Description),
                cancellationToken);
}

/// <summary>Request rows → responses, with room numbers (and, for an early check-in, the arriving rooms).</summary>
internal sealed class RequestViews(IPropertySetupApi setup, IReservationsApi reservations, GuestServicesDbContext db)
{
    public async Task<IReadOnlyList<ServiceRequestResponse>> DescribeAsync(PropertyId propertyId, IReadOnlyList<ServiceRequest> requests, CancellationToken cancellationToken)
    {
        var rooms = (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id.Value, room => room.Number);
        var arrivals = new Dictionary<Guid, IReadOnlyList<string>>();
        foreach (var reservationId in requests.Where(request => request.ReservationId is not null && request.IsActive).Select(request => request.ReservationId!.Value).Distinct())
        {
            var arrival = await reservations.GetArrivalAsync(new ReservationId(reservationId), cancellationToken);
            arrivals[reservationId] = arrival is null
                ? []
                : [.. arrival.Lines.Where(line => line.RoomId is not null).Select(line => rooms.GetValueOrDefault(line.RoomId!.Value.Value)).OfType<string>()];
        }

        var ids = requests.Where(request => request.Channel is RequestChannel.GuestApp or RequestChannel.Concierge && request.Description != null).Select(request => request.Id).ToList();
        var translations = ids.Count == 0
            ? new Dictionary<Guid, RequestTranslationRecord>()
            : await db.Translations.AsNoTracking().Where(row => ids.Contains(row.RequestId)).ToDictionaryAsync(row => row.RequestId, cancellationToken);
        return [.. requests.Select(request => new ServiceRequestResponse(
            request.Id,
            request.Category.ToString(),
            request.Description,
            request.Language,
            request.Channel.ToString(),
            request.Status.ToString(),
            request.Department.ToString(),
            request.Priority.ToString(),
            request.RoomId,
            request.RoomId is { } room ? rooms.GetValueOrDefault(room) : null,
            request.StayId,
            request.ReservationId,
            request.ReservationId is { } reservation ? arrivals.GetValueOrDefault(reservation) ?? [] : [],
            request.RequestedFor,
            request.CreatedAt,
            request.DueAt,
            request.BreachedAt,
            request.EscalationLevel,
            request.ReopenCount,
            request.CompletedAt,
            request.RoutedEntityId is not null,
            translations.TryGetValue(request.Id, out var translation)
                ? new RequestTranslationView(translation.Status.ToString(), translation.Text, translation.Language, translation.Simulated)
                : null,
            request.Automation))];
    }

    public async Task<ServiceRequestResponse> DescribeOneAsync(ServiceRequest request, CancellationToken cancellationToken) =>
        (await DescribeAsync(request.PropertyId, [request], cancellationToken))[0];

    public static GuestRequestResponse ForGuest(ServiceRequest request) => new(
        request.Id,
        request.Category.ToString(),
        request.Description,
        request.Status switch
        {
            RequestStatus.Open or RequestStatus.Routed => "Received",
            RequestStatus.InProgress => "InProgress",
            _ => request.Status.ToString(),
        },
        request.CreatedAt,
        request.CompletedAt);
}

// ---------- CreateServiceRequest (staff) ----------

/// <summary>
/// A request entered by staff (<c>requests.create</c>, e.g. a guest phoned): for the in-house stay of <c>RoomId</c>, or an
/// early check-in for an arriving reservation, due at <c>RequestedTime</c> (property local time) on its arrival date.
/// Not limited per stay (owner, 2026-12-25): staff requests are not spam.
/// </summary>
internal sealed record CreateServiceRequest(
    string Category,
    string? Description,
    Guid? RoomId,
    Guid? ReservationId,
    TimeOnly? RequestedTime,
    string? Priority) : ICommand<Result<ServiceRequestResponse>>, IIdempotentCommand;

internal sealed class CreateServiceRequestValidator : AbstractValidator<CreateServiceRequest>
{
    public CreateServiceRequestValidator()
    {
        RuleFor(request => request.Category).Must(value => EnumText.IsName<RequestCategory>(value)).WithMessage("Unknown category.");
        RuleFor(request => request.Priority).Must(value => value is null || EnumText.IsName<RequestPriority>(value)).WithMessage("Unknown priority.");
        RuleFor(request => request.Description).MaximumLength(ServiceRequest.DescriptionMaxLength);
        RuleFor(request => request.Description)
            .NotEmpty()
            .When(request => request.Category is nameof(RequestCategory.Other) or nameof(RequestCategory.MaintenanceIssue))
            .WithMessage("Describe the request.");
        When(request => request.Category == nameof(RequestCategory.EarlyCheckIn), () =>
        {
            RuleFor(request => request.ReservationId).NotNull().WithMessage("Choose the arriving reservation.");
            RuleFor(request => request.RequestedTime).NotNull().WithMessage("Enter the wanted check-in time.");
            RuleFor(request => request.RoomId).Null().WithMessage("An early check-in follows the reservation's room.");
        }).Otherwise(() =>
        {
            RuleFor(request => request.RoomId).NotNull().WithMessage("Choose the room.");
            RuleFor(request => request.ReservationId).Null();
            RuleFor(request => request.RequestedTime).Null();
        });
    }
}

internal sealed class CreateServiceRequestHandler(
    ITenantContext tenant,
    ICurrentUser user,
    AutomationActor automation,
    IFrontDeskApi frontDesk,
    IReservationsApi reservations,
    IPropertySetupApi setup,
    RequestIntake intake,
    RequestViews views) : ICommandHandler<CreateServiceRequest, Result<ServiceRequestResponse>>
{
    public async Task<Result<ServiceRequestResponse>> HandleAsync(CreateServiceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var category = Enum.Parse<RequestCategory>(request.Category);
        var priority = request.Priority is null ? RequestPriority.Normal : Enum.Parse<RequestPriority>(request.Priority);
        ServiceRequest created;
        if (category == RequestCategory.EarlyCheckIn)
        {
            // Ids of another tenant or property read as "not found" (T1): the query only answers for the current property.
            var arrival = await reservations.GetArrivalAsync(new ReservationId(request.ReservationId!.Value), cancellationToken);
            if (arrival is null)
            {
                return GuestServicesErrors.ReservationNotFound;
            }

            var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
            var today = await frontDesk.GetBusinessDateAsync(cancellationToken);
            if (settings is null || arrival.Status != "Confirmed" || (today is { } date && arrival.Arrival < date))
            {
                return GuestServicesErrors.NotArriving;
            }

            // Smarter priority (task 3.3): an early check-in is High — the guest is waiting for the room to be ready.
            created = await intake.CreateAsync(
                propertyId, category, RequestChannel.Staff, priority == RequestPriority.Normal ? RequestPriority.High : priority, request.Description, null,
                null, null, arrival.ReservationId.Value, [.. arrival.Lines.Select(line => line.LineId)],
                PropertyTime.ToUtc(arrival.Arrival, request.RequestedTime!.Value, settings.TimeZoneId), user.UserId, cancellationToken);
        }
        else
        {
            var roomId = request.RoomId!.Value;
            if (!(await setup.GetRoomsAsync(propertyId, cancellationToken)).Any(room => room.Id.Value == roomId && room.IsActive))
            {
                return GuestServicesErrors.RoomNotFound;
            }

            if (await frontDesk.FindInHouseStayInRoomAsync(roomId, cancellationToken) is not { } stay)
            {
                return GuestServicesErrors.NoStayInRoom;
            }

            // ADR-0035: the same command for a rule acting as its owner, on the channel Automation.
            var channel = automation.ExecutionId is null ? RequestChannel.Staff : RequestChannel.Automation;
            created = await intake.CreateAsync(
                propertyId, category, channel, priority, request.Description, null, stay.StayId, roomId, null, [], null, user.UserId, cancellationToken);
        }

        return await views.DescribeOneAsync(created, cancellationToken);
    }
}

// ---------- CreateMyRequest (guest) ----------

/// <summary>What a guest request returns: the request, or the time to wait when the stay's limit is reached.</summary>
internal sealed record GuestRequestOutcome(GuestRequestResponse? Request, TimeSpan? RetryAfter);

/// <summary>
/// A request from the guest app (<c>guest.requests.create</c>) for the guest's own stay and room — both from the token,
/// never from the body. Limited per stay (owner, 2026-12-25): at most <see cref="PerWindow"/> new requests in
/// <see cref="Window"/> and <see cref="MaxOpen"/> open at a time, counted and inserted under a lock on the stay's gate
/// row, so concurrent requests cannot both pass.
/// </summary>
internal sealed record CreateMyRequest(string Category, string? Description, string? Language) : ICommand<Result<GuestRequestOutcome>>, IIdempotentCommand
{
    public const int PerWindow = 5;
    public const int MaxOpen = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
}

internal sealed class CreateMyRequestValidator : AbstractValidator<CreateMyRequest>
{
    public CreateMyRequestValidator()
    {
        RuleFor(request => request.Category)
            .Must(value => EnumText.TryParse<RequestCategory>(value, out var category) && RequestCatalog.GuestCategories.Contains(category))
            .WithMessage("Unknown category.");
        RuleFor(request => request.Description).MaximumLength(ServiceRequest.DescriptionMaxLength);
        RuleFor(request => request.Description)
            .NotEmpty()
            .When(request => request.Category is nameof(RequestCategory.Other) or nameof(RequestCategory.MaintenanceIssue))
            .WithMessage("Describe the request.");
        RuleFor(request => request.Language).MaximumLength(8);
    }
}

internal sealed class CreateMyRequestHandler(
    ITenantContext tenant,
    ICurrentGuest guest,
    IFrontDeskApi frontDesk,
    RequestIntake intake,
    GuestRequestGate gate) : ICommandHandler<CreateMyRequest, Result<GuestRequestOutcome>>
{
    public async Task<Result<GuestRequestOutcome>> HandleAsync(CreateMyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId || guest.StayId is not { } stayId)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        // The stay is in house (the capability check asked FrontDesk before this unit of work; asked again here for the room).
        if (await frontDesk.GetInHouseStayAsync(stayId, cancellationToken) is not { } stay)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        if (await gate.LimitAsync(tenant.RequireTenantId(), propertyId, stayId, cancellationToken) is { } wait)
        {
            return new GuestRequestOutcome(null, wait);
        }

        var created = await intake.CreateAsync(
            propertyId, Enum.Parse<RequestCategory>(request.Category), RequestChannel.GuestApp, RequestPriority.Normal, request.Description, request.Language,
            stayId, stay.RoomId, null, [], null, null, cancellationToken);
        return new GuestRequestOutcome(RequestViews.ForGuest(created), null);
    }
}

/// <summary>
/// S7 (owner, 2026-12-25): a stay's guest app and concierge together may create <see cref="CreateMyRequest.PerWindow"/>
/// requests in <see cref="CreateMyRequest.Window"/> and have <see cref="CreateMyRequest.MaxOpen"/> open; counted under a lock
/// on the stay's gate row for the rest of the caller's unit of work.
/// </summary>
internal sealed class GuestRequestGate(GuestServicesDbContext db, IClock clock)
{
    /// <summary>Locks the stay's gate row for the rest of the unit of work, then counts; <see langword="null"/> when within the limit.</summary>
    public async Task<TimeSpan?> LimitAsync(TenantId tenantId, PropertyId propertyId, Guid stayId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO guestservices.stay_request_gates (tenant_id, property_id, stay_id) VALUES ({tenantId.Value}, {propertyId.Value}, {stayId}) ON CONFLICT DO NOTHING",
            cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM guestservices.stay_request_gates WHERE tenant_id = {tenantId.Value} AND stay_id = {stayId} FOR UPDATE",
            cancellationToken);

        var now = clock.UtcNow;
        var since = now - CreateMyRequest.Window;
        var mine = db.Requests.AsNoTracking().Where(row => row.StayId == stayId && (row.Channel == RequestChannel.GuestApp || row.Channel == RequestChannel.Concierge));
        var open = await mine.CountAsync(row => row.Status == RequestStatus.Open || row.Status == RequestStatus.Routed || row.Status == RequestStatus.InProgress, cancellationToken);
        if (open >= CreateMyRequest.MaxOpen)
        {
            return CreateMyRequest.Window;
        }

        var recent = await mine.Where(row => row.CreatedAt > since).OrderBy(row => row.CreatedAt).Select(row => row.CreatedAt).ToListAsync(cancellationToken);
        if (recent.Count >= CreateMyRequest.PerWindow)
        {
            // The window frees a slot when the oldest request in it leaves the window.
            var wait = recent[recent.Count - CreateMyRequest.PerWindow] + CreateMyRequest.Window - now;
            return wait > TimeSpan.Zero ? wait : TimeSpan.FromSeconds(1);
        }

        return null;
    }
}

// ---------- ListMyRequests (guest) ----------

/// <summary>The guest's own requests of this stay, newest first.</summary>
internal sealed record ListMyRequests : IQuery<Result<IReadOnlyList<GuestRequestResponse>>>;

internal sealed class ListMyRequestsHandler(GuestServicesDbContext db, ICurrentGuest guest) : IQueryHandler<ListMyRequests, Result<IReadOnlyList<GuestRequestResponse>>>
{
    public async Task<Result<IReadOnlyList<GuestRequestResponse>>> HandleAsync(ListMyRequests request, CancellationToken cancellationToken)
    {
        if (guest.StayId is not { } stayId)
        {
            return GuestServicesErrors.StayNotInHouse;
        }

        // Only this stay's requests: staff requests for the stay included (the guest asked by phone), early check-ins not.
        var rows = await db.Requests.AsNoTracking()
            .Where(row => row.StayId == stayId)
            .OrderByDescending(row => row.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<GuestRequestResponse>>([.. rows.Select(RequestViews.ForGuest)]);
    }
}

// ---------- ListServiceRequests (staff queue) ----------

/// <summary>
/// The queue (<c>requests.manage</c>): every active request, most urgent first (escalated, breached, then due time), then
/// the ones finished in the last 24 hours.
/// </summary>
internal sealed record ListServiceRequests : IQuery<Result<IReadOnlyList<ServiceRequestResponse>>>;

internal sealed class ListServiceRequestsHandler(GuestServicesDbContext db, ITenantContext tenant, RequestViews views, IClock clock)
    : IQueryHandler<ListServiceRequests, Result<IReadOnlyList<ServiceRequestResponse>>>
{
    public async Task<Result<IReadOnlyList<ServiceRequestResponse>>> HandleAsync(ListServiceRequests request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var recent = clock.UtcNow.AddHours(-24);
        var rows = await db.Requests.AsNoTracking()
            .Where(row => row.PropertyId == propertyId
                && (row.Status == RequestStatus.Open || row.Status == RequestStatus.Routed || row.Status == RequestStatus.InProgress
                    || (row.CompletedAt != null && row.CompletedAt > recent) || (row.CancelledAt != null && row.CancelledAt > recent)))
            .ToListAsync(cancellationToken);
        var ordered = rows
            .OrderBy(row => row.IsActive ? 0 : 1)
            .ThenByDescending(row => row.IsActive ? row.EscalationLevel : 0)
            .ThenBy(row => row.IsActive ? row.DueAt : DateTimeOffset.MaxValue)
            .ThenByDescending(row => row.CompletedAt ?? row.CancelledAt)
            .ToList();
        return Result.Success(await views.DescribeAsync(propertyId, ordered, cancellationToken));
    }
}

// ---------- Start / Complete / Cancel / Reopen (staff) ----------

internal enum RequestAction
{
    Start,
    Complete,
    Cancel,
    Reopen,
}

/// <summary>A staff change of a request's state (<c>requests.manage</c>). Completion stops the SLA clock (S2); a reopen restarts it.</summary>
internal sealed record ChangeServiceRequest(Guid RequestId, RequestAction Action) : ICommand<Result<ServiceRequestResponse>>;

internal sealed class ChangeServiceRequestHandler(
    GuestServicesDbContext db,
    RequestCompletion completion,
    IIntegrationEventPublisher publisher,
    RequestHints hints,
    RequestViews views,
    IClock clock) : ICommandHandler<ChangeServiceRequest, Result<ServiceRequestResponse>>
{
    public async Task<Result<ServiceRequestResponse>> HandleAsync(ChangeServiceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var row = await db.Requests.SingleOrDefaultAsync(candidate => candidate.Id == request.RequestId, cancellationToken);
        if (row is null)
        {
            return GuestServicesErrors.RequestNotFound;
        }

        var now = clock.UtcNow;
        switch (request.Action)
        {
            case RequestAction.Start when row.Start():
                break;
            case RequestAction.Complete when row.IsActive:
                await completion.CompleteAsync(row, cancellationToken);
                break;
            case RequestAction.Cancel when row.Cancel(now):
                await publisher.PublishAsync(new ServiceRequestCancelled(row.Id, row.Department.ToText(), row.Category.ToString()), cancellationToken);
                break;
            case RequestAction.Reopen when row.Reopen(now):
                await publisher.PublishAsync(new ServiceRequestReopened(row.Id, row.ReopenCount), cancellationToken);
                await RequestIntake.PublishRoutedAsync(publisher, row, cancellationToken);
                break;
            default:
                return GuestServicesErrors.InvalidTransition;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return GuestServicesErrors.Concurrent;
        }

        await hints.ChangedAsync(row, cancellationToken);
        return await views.DescribeOneAsync(row, cancellationToken);
    }
}

/// <summary>Completes a request (S2) with its event; shared by the staff action and the consumers of task/work-order completion.</summary>
internal sealed class RequestCompletion(IIntegrationEventPublisher publisher, IClock clock)
{
    /// <returns>Whether the request was active and is now completed.</returns>
    public async Task<bool> CompleteAsync(ServiceRequest request, CancellationToken cancellationToken)
    {
        if (request.Complete(clock.UtcNow) is not { } minutes)
        {
            return false;
        }

        await publisher.PublishAsync(new ServiceRequestCompleted(request.Id, minutes, request.WithinSla), cancellationToken);
        return true;
    }
}

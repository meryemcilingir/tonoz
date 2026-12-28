using System.Globalization;
using FluentValidation;
using HospitalityOS.BuildingBlocks.Api;
using HospitalityOS.BuildingBlocks.Auditing;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Domain;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

// Task 4.7 — the Guest Recovery Engine (S4, S5; owner 2026-12-27). Signals come from GuestServices' own requests, found by
// a scan that may run any number of times (each signal once); a stay's score is the sum of its signals' weights of the
// last 24 hours; above the threshold exactly one case is open per stay. The GM and the front office manager log what was
// done and resolve it; a folio credit is a money operation (sensitive permission, B6 limit, above it the GM approves).

internal static class RecoveryErrors
{
    public static readonly Error CaseNotFound = Error.NotFound("recovery.case_not_found", "The recovery case was not found.");

    public static readonly Error CaseClosed = Error.BusinessRule("recovery.case_closed", "The case is already resolved.");

    public static readonly Error ActionNotFound = Error.NotFound("recovery.action_not_found", "The compensation was not found.");

    public static readonly Error NotPending = Error.BusinessRule("recovery.not_pending", "This compensation was already decided.");

    public static readonly Error Changed = Error.Conflict("recovery.changed", "The case was changed by someone else. Reload and try again.");

    public static readonly Error NoCurrency = Error.BusinessRule("recovery.no_currency", "The property has no currency set up.");
}

/// <summary>Words of an unhappy guest in the five guest languages (S4 "negative keywords"); whole words or word starts.</summary>
internal static class NegativeWords
{
    private static readonly string[] _words =
    [
        "terrible", "awful", "horrible", "disgusting", "unacceptable", "worst", "never again", "very disappointed", "furious", "ridiculous", "complaint",
        "rezalet", "berbat", "kabul edilemez", "iğrenç", "korkunç", "şikayet", "hayal kırıklığı",
        "schrecklich", "furchtbar", "unverschämt", "inakzeptabel", "katastrophe", "ekelhaft", "beschwerde",
        "ужасно", "ужасный", "отвратительно", "безобразие", "недопустимо", "жалоба",
        "سيء جدا", "سيئ جدا", "غير مقبول", "مقرف", "فظيع", "شكوى",
    ];

    public static bool In(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalized = $" {text.ToLower(CultureInfo.InvariantCulture).Replace('ı', 'i')} ";
        return _words.Any(word => normalized.Contains(word.Replace('ı', 'i'), StringComparison.Ordinal));
    }
}

// ---------- the scan (property job) ----------

/// <summary>
/// The recovery scan, every minute per property (S4, S5): signals from the stays' requests of the last two days — SLA
/// breaches, escalations (each level), a repeat of the same category within 24 hours, requests open past the window,
/// reopens, negative words — each inserted once; stays with a new signal are rescored, a case opened when the score
/// reaches the threshold (one open case per stay, also when two scans run at once) or its score updated.
/// </summary>
internal sealed record ScanRecoverySignals : ICommand<Result>
{
    public const string JobName = "guestservices.recovery";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>How far back requests are looked at.</summary>
    public static readonly TimeSpan Lookback = TimeSpan.FromHours(48);
}

internal sealed class ScanRecoverySignalsHandler(
    GuestServicesDbContext db, ITenantContext tenant, IPropertySetupApi setup, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<ScanRecoverySignals, Result>
{
    public async Task<Result> HandleAsync(ScanRecoverySignals request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var now = clock.UtcNow;
        var settings = await RecoverySettingsReader.ForAsync(db, tenant.RequireTenantId(), propertyId, cancellationToken);
        var since = now - ScanRecoverySignals.Lookback;

        // Escalations before requests: the escalation job sets a request's breached_at and writes its escalation in one
        // transaction, so every escalation read here comes with its breach in the requests read next. The other order could
        // see an escalation committed between the two reads without its breach (a case without "missed response time").
        var escalations = await db.Escalations.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.FiredAt >= since)
            .ToListAsync(cancellationToken);
        var requests = await db.Requests.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.StayId != null && row.CreatedAt >= since)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        if (requests.Count == 0)
        {
            return Result.Success();
        }
        var found = new List<RecoverySignal>();
        void Add(ServiceRequest source, RecoverySignalKind kind, DateTimeOffset at, string? suffix = null) =>
            found.Add(RecoverySignal.Of(source, kind, $"{source.Id:N}:{kind}{(suffix is null ? string.Empty : ":" + suffix)}", settings.WeightOf(kind), at, now));

        for (var index = 0; index < requests.Count; index++)
        {
            var row = requests[index];
            if (row.BreachedAt is { } breached)
            {
                Add(row, RecoverySignalKind.SlaBreach, breached);
            }

            foreach (var escalation in escalations.Where(item => item.RequestId == row.Id))
            {
                Add(row, RecoverySignalKind.Escalation, escalation.FiredAt, escalation.Level.ToString(CultureInfo.InvariantCulture));
            }

            // An earlier request (by time, then id: two may share an instant) of the same stay and category within 24 hours.
            // Requests an automation created are the hotel's, not the guest's asking again (ADR-0035).
            if (row.Channel != RequestChannel.Automation && requests.Take(index).Any(other => other.StayId == row.StayId && other.Category == row.Category
                && other.Channel != RequestChannel.Automation && row.CreatedAt - other.CreatedAt <= RecoverySettings.ScoreWindow))
            {
                Add(row, RecoverySignalKind.Repeat, row.CreatedAt);
            }

            if (row.IsActive && now - row.CreatedAt >= TimeSpan.FromHours(settings.UnresolvedHours))
            {
                Add(row, RecoverySignalKind.Unresolved, row.CreatedAt.AddHours(settings.UnresolvedHours));
            }

            if (row.ReopenCount > 0)
            {
                Add(row, RecoverySignalKind.Reopen, row.ClockStartedAt, row.ReopenCount.ToString(CultureInfo.InvariantCulture));
            }

            if (row.Channel is not (RequestChannel.Staff or RequestChannel.Automation) && NegativeWords.In(row.Description))
            {
                Add(row, RecoverySignalKind.NegativeWords, row.CreatedAt);
            }
        }

        // Each signal once. Signals already stored are skipped with one query (the scan runs every minute for every property, in
        // the same loop as the other one-minute jobs); the unique key decides between two scans at the same moment.
        var stays = requests.Select(row => row.StayId!.Value).Distinct().ToList();
        var known = (await db.RecoverySignals.AsNoTracking()
            .Where(row => stays.Contains(row.StayId))
            .Select(row => row.Key)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var fresh = new List<RecoverySignal>();
        foreach (var signal in found.Where(signal => !known.Contains(signal.Key)))
        {
            var inserted = await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO guestservices.recovery_signals (id, tenant_id, property_id, stay_id, room_id, request_id, kind, key, weight, occurred_at, found_at)
                VALUES ({signal.Id}, {signal.TenantId.Value}, {signal.PropertyId.Value}, {signal.StayId}, {signal.RoomId}, {signal.RequestId}, {signal.Kind.ToString()}, {signal.Key},
                        {signal.Weight}, {signal.OccurredAt}, {signal.FoundAt})
                ON CONFLICT (tenant_id, key) DO NOTHING
                """,
                cancellationToken);
            if (inserted > 0)
            {
                fresh.Add(signal);
            }
        }

        if (fresh.Count == 0)
        {
            return Result.Success();
        }

        var rooms = (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id.Value, room => room.Number);
        foreach (var stay in fresh.Select(signal => signal.StayId).Distinct())
        {
            await RescoreAsync(stay, settings, rooms, now, cancellationToken);
        }

        return Result.Success();
    }

    private async Task RescoreAsync(Guid stayId, RecoverySettings settings, IReadOnlyDictionary<Guid, string> rooms, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var window = now - RecoverySettings.ScoreWindow;
        var signals = await db.RecoverySignals.AsNoTracking().Where(row => row.StayId == stayId && row.OccurredAt >= window).ToListAsync(cancellationToken);
        var score = signals.Sum(row => row.Weight);
        var open = await db.RecoveryCases.SingleOrDefaultAsync(row => row.StayId == stayId && row.Status == RecoveryCaseStatus.Open, cancellationToken);
        if (open is not null)
        {
            open.Rescore(Math.Max(score, open.Score), now);
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (score < settings.Threshold)
        {
            return;
        }

        var room = signals.Select(row => row.RoomId).FirstOrDefault(id => id is not null);
        var created = RecoveryCase.Open(settings.TenantId, settings.PropertyId, stayId, room, score, now);
        // S5: the partial unique index (stay, open) — a second scan at the same moment finds the case and does nothing.
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO guestservices.recovery_cases (id, tenant_id, property_id, stay_id, room_id, status, score, opened_at, last_signal_at)
            VALUES ({created.Id}, {created.TenantId.Value}, {created.PropertyId.Value}, {stayId}, {room}, 'Open', {score}, {now}, {now})
            ON CONFLICT (tenant_id, stay_id) WHERE status = 'Open' DO NOTHING
            """,
            cancellationToken);
        if (inserted == 0)
        {
            return;
        }

        var kinds = signals.Select(row => row.Kind.ToString()).Distinct().Order(StringComparer.Ordinal).ToList();
        await publisher.PublishAsync(
            new RecoveryCaseOpened(created.Id, stayId, room, room is { } roomId ? rooms.GetValueOrDefault(roomId) : null, score, kinds), cancellationToken);
    }
}

internal static class RecoverySettingsReader
{
    public static async Task<RecoverySettings> ForAsync(GuestServicesDbContext db, TenantId tenantId, PropertyId propertyId, CancellationToken cancellationToken) =>
        await db.RecoverySettings.AsNoTracking().SingleOrDefaultAsync(row => row.PropertyId == propertyId, cancellationToken)
        ?? RecoverySettings.Defaults(tenantId, propertyId);
}

// ---------- views ----------

internal sealed record RecoverySignalResponse(string Kind, int Weight, DateTimeOffset OccurredAt, string RequestCategory);

internal sealed record RecoveryActionResponse(Guid Id, string Kind, string Text, MoneyDto? Amount, string Status, DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt);

internal sealed record RecoveryCaseResponse(
    Guid Id, Guid StayId, string? RoomNumber, string Status, int Score, DateTimeOffset OpenedAt, DateTimeOffset LastSignalAt, DateTimeOffset? ResolvedAt, string? Resolution,
    IReadOnlyList<RecoverySignalResponse> Signals, IReadOnlyList<RecoveryActionResponse> Actions, uint Version);

internal sealed class RecoveryViews(GuestServicesDbContext db, IPropertySetupApi setup)
{
    public async Task<IReadOnlyList<RecoveryCaseResponse>> DescribeAsync(PropertyId propertyId, IReadOnlyList<RecoveryCase> cases, CancellationToken cancellationToken)
    {
        var stays = cases.Select(row => row.StayId).Distinct().ToList();
        var caseIds = cases.Select(row => row.Id).ToList();
        var signals = await db.RecoverySignals.AsNoTracking().Where(row => stays.Contains(row.StayId)).OrderBy(row => row.OccurredAt).ToListAsync(cancellationToken);
        var requestIds = signals.Select(row => row.RequestId).Distinct().ToList();
        var categories = await db.Requests.AsNoTracking().Where(row => requestIds.Contains(row.Id)).ToDictionaryAsync(row => row.Id, row => row.Category.ToString(), cancellationToken);
        var actions = await db.RecoveryActions.AsNoTracking().Where(row => caseIds.Contains(row.CaseId)).OrderBy(row => row.CreatedAt).ToListAsync(cancellationToken);
        var rooms = (await setup.GetRoomsAsync(propertyId, cancellationToken)).ToDictionary(room => room.Id.Value, room => room.Number);
        return
        [
            .. cases.Select(row => new RecoveryCaseResponse(
                row.Id, row.StayId, row.RoomId is { } room ? rooms.GetValueOrDefault(room) : null, row.Status.ToString(), row.Score, row.OpenedAt, row.LastSignalAt, row.ResolvedAt,
                row.Resolution,
                [.. signals.Where(signal => signal.StayId == row.StayId && signal.FoundAt <= (row.ResolvedAt ?? DateTimeOffset.MaxValue))
                    .Select(signal => new RecoverySignalResponse(signal.Kind.ToString(), signal.Weight, signal.OccurredAt, categories.GetValueOrDefault(signal.RequestId) ?? "Other"))],
                [.. actions.Where(action => action.CaseId == row.Id)
                    .Select(action => new RecoveryActionResponse(
                        action.Id, action.Kind.ToString(), action.Text,
                        action.Amount is { } amount ? MoneyDto.From(Money.Of(amount, action.Currency!)) : null, action.Status.ToString(), action.CreatedAt, action.DecidedAt))],
                row.RowVersion)),
        ];
    }
}

internal sealed record ListRecoveryCases(string? Status) : IQuery<Result<IReadOnlyList<RecoveryCaseResponse>>>;

internal sealed class ListRecoveryCasesHandler(GuestServicesDbContext db, ITenantContext tenant, RecoveryViews views) : IQueryHandler<ListRecoveryCases, Result<IReadOnlyList<RecoveryCaseResponse>>>
{
    public async Task<Result<IReadOnlyList<RecoveryCaseResponse>>> HandleAsync(ListRecoveryCases request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var status = request.Status == nameof(RecoveryCaseStatus.Resolved) ? RecoveryCaseStatus.Resolved : RecoveryCaseStatus.Open;
        var cases = await db.RecoveryCases.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.Status == status)
            .OrderByDescending(row => row.Score).ThenBy(row => row.OpenedAt)
            .Take(100)
            .ToListAsync(cancellationToken);
        return Result.Success(await views.DescribeAsync(propertyId, cases, cancellationToken));
    }
}

internal sealed record GetRecoveryCase(Guid CaseId) : IQuery<Result<RecoveryCaseResponse>>;

internal sealed class GetRecoveryCaseHandler(GuestServicesDbContext db, ITenantContext tenant, RecoveryViews views) : IQueryHandler<GetRecoveryCase, Result<RecoveryCaseResponse>>
{
    public async Task<Result<RecoveryCaseResponse>> HandleAsync(GetRecoveryCase request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await db.RecoveryCases.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.CaseId && row.PropertyId == tenant.PropertyId, cancellationToken);
        return found is null ? RecoveryErrors.CaseNotFound : (await views.DescribeAsync(found.PropertyId, [found], cancellationToken))[0];
    }
}

// ---------- the GM workflow ----------

/// <summary>A note or a gesture (a complimentary dessert, flowers): what was done, for the record (<c>recovery.cases.manage</c>).</summary>
internal sealed record RecordRecoveryAction(Guid CaseId, string Kind, string Text) : ICommand<Result<RecoveryCaseResponse>>;

internal sealed class RecordRecoveryActionValidator : AbstractValidator<RecordRecoveryAction>
{
    public RecordRecoveryActionValidator()
    {
        RuleFor(request => request.Kind).Must(kind => kind is nameof(RecoveryActionKind.Note) or nameof(RecoveryActionKind.Gesture)).WithMessage("Note or Gesture.");
        RuleFor(request => request.Text).NotEmpty().MaximumLength(RecoveryAction.TextMaxLength);
    }
}

internal sealed class RecordRecoveryActionHandler(GuestServicesDbContext db, ITenantContext tenant, ICurrentUser user, RecoveryViews views, IClock clock)
    : ICommandHandler<RecordRecoveryAction, Result<RecoveryCaseResponse>>
{
    public async Task<Result<RecoveryCaseResponse>> HandleAsync(RecordRecoveryAction request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await db.RecoveryCases.SingleOrDefaultAsync(row => row.Id == request.CaseId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (found is null)
        {
            return RecoveryErrors.CaseNotFound;
        }

        if (found.Status != RecoveryCaseStatus.Open)
        {
            return RecoveryErrors.CaseClosed;
        }

        db.RecoveryActions.Add(RecoveryAction.Record(found, Enum.Parse<RecoveryActionKind>(request.Kind), request.Text, null, CompensationStatus.None, user.UserId!.Value.Value, clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        return (await views.DescribeAsync(found.PropertyId, [found], cancellationToken))[0];
    }
}

/// <summary>
/// A credit on the guest's folio (owner, 2026-12-27): <c>recovery.compensate</c> (sensitive); up to the property's
/// <c>ReversalLimit</c> (B6) it is granted and Billing posts it; above it, it waits for the GM — unless the caller holds
/// <c>recovery.compensation.approve</c>, then it is granted at once. Amounts in the property currency.
/// </summary>
internal sealed record GrantRecoveryCredit(Guid CaseId, decimal Amount, string Text) : ICommand<Result<RecoveryCaseResponse>>;

internal sealed class GrantRecoveryCreditValidator : AbstractValidator<GrantRecoveryCredit>
{
    public GrantRecoveryCreditValidator()
    {
        RuleFor(request => request.Amount).GreaterThan(0m).LessThanOrEqualTo(100_000m).PrecisionScale(19, 4, true);
        RuleFor(request => request.Text).NotEmpty().MaximumLength(RecoveryAction.TextMaxLength);
    }
}

internal sealed class GrantRecoveryCreditHandler(
    GuestServicesDbContext db, ITenantContext tenant, ICurrentUser user, IPermissionResolver permissions, IPropertySetupApi setup, IIntegrationEventPublisher publisher, RecoveryViews views,
    ISecurityEventLog securityEvents, IClock clock) : ICommandHandler<GrantRecoveryCredit, Result<RecoveryCaseResponse>>
{
    public async Task<Result<RecoveryCaseResponse>> HandleAsync(GrantRecoveryCredit request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await db.RecoveryCases.SingleOrDefaultAsync(row => row.Id == request.CaseId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (found is null)
        {
            return RecoveryErrors.CaseNotFound;
        }

        if (found.Status != RecoveryCaseStatus.Open)
        {
            return RecoveryErrors.CaseClosed;
        }

        if (await setup.GetSettingsAsync(found.PropertyId, cancellationToken) is not { } property)
        {
            return RecoveryErrors.NoCurrency;
        }

        var held = await permissions.GetPermissionsAsync(cancellationToken);
        var amount = Money.Of(decimal.Round(request.Amount, 2), property.Currency);
        // Above the limit only the GM's own credit is granted at once (owner, 2026-12-28: self-approved, but a security event
        // each time and, above the property's owner alert amount, a notification to the owner).
        var aboveLimit = amount.Amount > property.ReversalLimit;
        var selfApproved = aboveLimit && held.Contains(Permissions.Recovery.ApproveCompensation);
        var granted = !aboveLimit || selfApproved;
        var action = RecoveryAction.Record(found, RecoveryActionKind.Credit, request.Text, amount, granted ? CompensationStatus.Granted : CompensationStatus.PendingApproval, user.UserId!.Value.Value, clock.UtcNow);
        db.RecoveryActions.Add(action);
        await db.SaveChangesAsync(cancellationToken);
        var room = (await setup.GetRoomsAsync(found.PropertyId, cancellationToken)).FirstOrDefault(candidate => candidate.Id.Value == found.RoomId)?.Number;
        await (granted
            ? publisher.PublishAsync(new RecoveryCompensationGranted(action.Id, found.Id, found.StayId, amount.Amount, amount.Currency, action.Text), cancellationToken)
            : publisher.PublishAsync(new RecoveryCompensationRequested(action.Id, found.Id, room, amount.Amount, amount.Currency), cancellationToken));
        if (selfApproved)
        {
            var settings = await RecoverySettingsReader.ForAsync(db, found.TenantId, found.PropertyId, cancellationToken);
            var alertOwner = amount.Amount > settings.OwnerAlertAmount;
            if (alertOwner)
            {
                await publisher.PublishAsync(new RecoveryCreditOwnerAlert(action.Id, found.Id, room, amount.Amount, amount.Currency), cancellationToken);
            }

            await securityEvents.RecordAsync(
                new SecurityEvent(SecurityEventKinds.RecoveryCreditSelfApproved, user.UserId!.Value.Value, found.TenantId.Value, alertOwner ? "above_owner_alert" : "above_limit"),
                cancellationToken);
        }

        return (await views.DescribeAsync(found.PropertyId, [found], cancellationToken))[0];
    }
}

/// <summary>The GM's decision on a credit above the limit (<c>recovery.compensation.approve</c>); once.</summary>
internal sealed record DecideRecoveryCredit(Guid ActionId, bool Approve) : ICommand<Result<RecoveryCaseResponse>>;

internal sealed class DecideRecoveryCreditHandler(
    GuestServicesDbContext db, ITenantContext tenant, ICurrentUser user, IIntegrationEventPublisher publisher, RecoveryViews views, IClock clock)
    : ICommandHandler<DecideRecoveryCredit, Result<RecoveryCaseResponse>>
{
    public async Task<Result<RecoveryCaseResponse>> HandleAsync(DecideRecoveryCredit request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var action = await db.RecoveryActions.SingleOrDefaultAsync(row => row.Id == request.ActionId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (action is null)
        {
            return RecoveryErrors.ActionNotFound;
        }

        if (!action.Decide(request.Approve, user.UserId!.Value.Value, clock.UtcNow))
        {
            return RecoveryErrors.NotPending;
        }

        var found = await db.RecoveryCases.AsNoTracking().SingleAsync(row => row.Id == action.CaseId, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RecoveryErrors.NotPending;
        }

        if (request.Approve)
        {
            await publisher.PublishAsync(new RecoveryCompensationGranted(action.Id, found.Id, found.StayId, action.Amount!.Value, action.Currency!, action.Text), cancellationToken);
        }

        return (await views.DescribeAsync(found.PropertyId, [found], cancellationToken))[0];
    }
}

/// <summary>The case is resolved with a note (<c>recovery.cases.manage</c>); a new risk later opens a new case.</summary>
internal sealed record ResolveRecoveryCase(Guid CaseId, string Resolution, uint? Version) : ICommand<Result<RecoveryCaseResponse>>;

internal sealed class ResolveRecoveryCaseValidator : AbstractValidator<ResolveRecoveryCase>
{
    public ResolveRecoveryCaseValidator() => RuleFor(request => request.Resolution).NotEmpty().MaximumLength(RecoveryCase.NoteMaxLength);
}

internal sealed class ResolveRecoveryCaseHandler(
    GuestServicesDbContext db, ITenantContext tenant, ICurrentUser user, IPropertySetupApi setup, IIntegrationEventPublisher publisher, RecoveryViews views, IClock clock)
    : ICommandHandler<ResolveRecoveryCase, Result<RecoveryCaseResponse>>
{
    public async Task<Result<RecoveryCaseResponse>> HandleAsync(ResolveRecoveryCase request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await db.RecoveryCases.SingleOrDefaultAsync(row => row.Id == request.CaseId && row.PropertyId == tenant.PropertyId, cancellationToken);
        if (found is null)
        {
            return RecoveryErrors.CaseNotFound;
        }

        if (request.Version is { } version && found.RowVersion != version)
        {
            return RecoveryErrors.Changed;
        }

        if (!found.Resolve(request.Resolution, user.UserId!.Value.Value, clock.UtcNow))
        {
            return RecoveryErrors.CaseClosed;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return RecoveryErrors.Changed;
        }

        var actions = await db.RecoveryActions.CountAsync(row => row.CaseId == found.Id, cancellationToken);
        var room = (await setup.GetRoomsAsync(found.PropertyId, cancellationToken)).FirstOrDefault(candidate => candidate.Id.Value == found.RoomId)?.Number;
        await publisher.PublishAsync(new RecoveryCaseResolved(found.Id, found.StayId, room, actions), cancellationToken);
        return (await views.DescribeAsync(found.PropertyId, [found], cancellationToken))[0];
    }
}

// ---------- settings ----------

/// <summary>The settings; <paramref name="OwnerAlertAmount"/> is in the property's <paramref name="Currency"/>.</summary>
internal sealed record RecoverySettingsResponse(int UnresolvedHours, int Threshold, decimal OwnerAlertAmount, string Currency, IReadOnlyDictionary<string, int> Weights, uint? Version)
{
    public static RecoverySettingsResponse Of(RecoverySettings settings, string currency, uint? version) =>
        new(settings.UnresolvedHours, settings.Threshold, settings.OwnerAlertAmount, currency, Enum.GetValues<RecoverySignalKind>().ToDictionary(kind => kind.ToString(), settings.WeightOf), version);
}

internal sealed record GetRecoverySettings : IQuery<Result<RecoverySettingsResponse>>;

internal sealed class GetRecoverySettingsHandler(GuestServicesDbContext db, ITenantContext tenant, IPropertySetupApi setup) : IQueryHandler<GetRecoverySettings, Result<RecoverySettingsResponse>>
{
    public async Task<Result<RecoverySettingsResponse>> HandleAsync(GetRecoverySettings request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var row = await db.RecoverySettings.AsNoTracking().SingleOrDefaultAsync(settings => settings.PropertyId == propertyId, cancellationToken);
        var settings = row ?? RecoverySettings.Defaults(tenant.RequireTenantId(), propertyId);
        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency ?? "EUR";
        return RecoverySettingsResponse.Of(settings, currency, row?.RowVersion);
    }
}

internal sealed record SetRecoverySettings(int UnresolvedHours, int Threshold, decimal OwnerAlertAmount, IReadOnlyDictionary<string, int> Weights, uint? Version) : ICommand<Result<RecoverySettingsResponse>>;

internal sealed class SetRecoverySettingsValidator : AbstractValidator<SetRecoverySettings>
{
    public SetRecoverySettingsValidator()
    {
        RuleFor(request => request.UnresolvedHours).InclusiveBetween(1, 72);
        RuleFor(request => request.Threshold).InclusiveBetween(1, 1000);
        RuleFor(request => request.OwnerAlertAmount).GreaterThanOrEqualTo(0m).LessThanOrEqualTo(1_000_000m).PrecisionScale(19, 4, true);
        RuleFor(request => request.Weights).NotNull();
        RuleForEach(request => request.Weights).Must(pair => Enum.TryParse<RecoverySignalKind>(pair.Key, out _) && pair.Value is >= 0 and <= 100).WithMessage("A signal kind with a weight of 0–100.");
    }
}

internal sealed class SetRecoverySettingsHandler(GuestServicesDbContext db, ITenantContext tenant, IPropertySetupApi setup, IClock clock) : ICommandHandler<SetRecoverySettings, Result<RecoverySettingsResponse>>
{
    public async Task<Result<RecoverySettingsResponse>> HandleAsync(SetRecoverySettings request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var row = await db.RecoverySettings.SingleOrDefaultAsync(settings => settings.PropertyId == propertyId, cancellationToken);
        if (row is null)
        {
            row = RecoverySettings.Defaults(tenant.RequireTenantId(), propertyId);
            db.RecoverySettings.Add(row);
        }
        else if (row.RowVersion != request.Version)
        {
            return RecoveryErrors.Changed;
        }

        row.Change(request.UnresolvedHours, request.Threshold, request.OwnerAlertAmount, request.Weights, clock.UtcNow);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return RecoveryErrors.Changed;
        }

        var currency = (await setup.GetSettingsAsync(propertyId, cancellationToken))?.Currency ?? "EUR";
        return RecoverySettingsResponse.Of(row, currency, row.RowVersion);
    }
}

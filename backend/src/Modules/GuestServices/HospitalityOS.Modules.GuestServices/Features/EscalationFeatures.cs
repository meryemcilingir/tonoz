using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.GuestServices.Contracts.IntegrationEvents;
using HospitalityOS.Modules.GuestServices.Domain;
using HospitalityOS.Modules.GuestServices.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.GuestServices.Features;

/// <summary>
/// The SLA sweep of one property (scheduled every 30 s, task 3.3): an active request past its due time is marked breached
/// (<c>sla-breached</c>) and escalated to level 1; at due + the policy's level-2 minutes to level 2 (<c>request-escalated</c>).
/// Due times are UTC instants (real minutes, owner 2026-12-25), so the sweep needs no calendar: a business-date change,
/// the time zone and daylight saving do not affect it.
/// <para>
/// Idempotent under any number of concurrent or repeated sweeps (S3): the breach is a conditional update
/// (<c>breached_at IS NULL</c>), a level is an insert into a table whose key is (request, level) — only the sweep whose
/// statement changed a row publishes, and a second sweep waits on the first's row lock and then changes nothing.
/// </para>
/// </summary>
internal sealed record EscalateOverdueRequests : ICommand<Result>
{
    public const string JobName = "guestservices.sla-sweep";

    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);
}

internal sealed class EscalateOverdueRequestsHandler(
    GuestServicesDbContext db,
    ITenantContext tenant,
    IIntegrationEventPublisher publisher,
    RequestHints hints,
    IClock clock) : ICommandHandler<EscalateOverdueRequests, Result>
{
    public async Task<Result> HandleAsync(EscalateOverdueRequests request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var tenantId = tenant.RequireTenantId();
        var now = clock.UtcNow;
        var overdue = await db.Requests.AsNoTracking()
            .Where(row => row.PropertyId == propertyId
                && (row.Status == RequestStatus.Open || row.Status == RequestStatus.Routed || row.Status == RequestStatus.InProgress)
                && row.DueAt <= now)
            .OrderBy(row => row.DueAt)
            .Take(500)
            .ToListAsync(cancellationToken);

        foreach (var row in overdue)
        {
            var changed = false;
            if (row.BreachedAt is null && await db.Database.ExecuteSqlAsync(
                    $"UPDATE guestservices.service_requests SET breached_at = {now} WHERE id = {row.Id} AND breached_at IS NULL AND due_at = {row.DueAt}",
                    cancellationToken) == 1)
            {
                await publisher.PublishAsync(new SlaBreached(row.Id, row.Category.ToString(), (int)Math.Floor((now - row.DueAt).TotalMinutes)), cancellationToken);
                changed = true;
            }

            changed |= await EscalateAsync(tenantId, propertyId, row, 1, now, cancellationToken);
            if (now >= row.DueAt.AddMinutes(row.Level2AfterMinutes))
            {
                changed |= await EscalateAsync(tenantId, propertyId, row, 2, now, cancellationToken);
            }

            if (changed)
            {
                await hints.ChangedAsync(row, cancellationToken);
            }
        }

        return Result.Success();
    }

    private async Task<bool> EscalateAsync(TenantId tenantId, PropertyId propertyId, ServiceRequest row, int level, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // S3: the key (tenant, request, level) admits one row; ON CONFLICT makes a repeat a no-op.
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO guestservices.request_escalations (tenant_id, property_id, request_id, level, fired_at)
            SELECT {tenantId.Value}, {propertyId.Value}, {row.Id}, {level}, {now}
            WHERE EXISTS (SELECT 1 FROM guestservices.service_requests WHERE id = {row.Id} AND status IN ('Open', 'Routed', 'InProgress'))
            ON CONFLICT DO NOTHING
            """,
            cancellationToken);
        if (inserted != 1)
        {
            return false;
        }

        await db.Database.ExecuteSqlAsync(
            $"UPDATE guestservices.service_requests SET escalation_level = GREATEST(escalation_level, {level}) WHERE id = {row.Id}",
            cancellationToken);
        await publisher.PublishAsync(
            new RequestEscalated(row.Id, level, row.Department.ToText(), row.Category.ToString(), row.RoomId, RequestPolicies.NotifyPermission(level, row.Department)),
            cancellationToken);
        return true;
    }
}

/// <summary>
/// H4 (scheduled every 5 minutes over the rooms with a privacy state): a room on Do Not Disturb for <see cref="WelfareDays"/>
/// consecutive local days signals a welfare check, once per DND period (conditional update, like the SLA sweep).
/// </summary>
internal sealed record SignalWelfareChecks : ICommand<Result>
{
    public const string JobName = "guestservices.welfare-checks";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>H4 default threshold: consecutive days of DND before the supervisor is asked to check on the guest.</summary>
    public const int WelfareDays = 2;
}

internal sealed class SignalWelfareChecksHandler(GuestServicesDbContext db, ITenantContext tenant, IPropertySetupApi setup, IIntegrationEventPublisher publisher, IClock clock)
    : ICommandHandler<SignalWelfareChecks, Result>
{
    public async Task<Result> HandleAsync(SignalWelfareChecks request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        if (await setup.GetSettingsAsync(propertyId, cancellationToken) is not { } settings)
        {
            return Result.Success();
        }

        var now = clock.UtcNow;
        var today = settings.LocalDate(now);
        var rooms = await db.Privacy.AsNoTracking()
            .Where(row => row.PropertyId == propertyId && row.State == PrivacyState.DoNotDisturb && row.WelfareSignalledAt == null)
            .ToListAsync(cancellationToken);
        foreach (var room in rooms.Where(room => room.WelfareCheckDue(today, SignalWelfareChecks.WelfareDays)))
        {
            if (await db.Database.ExecuteSqlAsync(
                    $"""
                    UPDATE guestservices.room_privacy SET welfare_signalled_at = {now}
                    WHERE tenant_id = {room.TenantId.Value} AND room_id = {room.RoomId} AND state = 'DoNotDisturb'
                      AND welfare_signalled_at IS NULL AND do_not_disturb_since = {room.DoNotDisturbSince}
                    """,
                    cancellationToken) == 1)
            {
                await publisher.PublishAsync(new WelfareCheckDue(room.RoomId, room.DoNotDisturbSince!.Value), cancellationToken);
            }
        }

        return Result.Success();
    }
}

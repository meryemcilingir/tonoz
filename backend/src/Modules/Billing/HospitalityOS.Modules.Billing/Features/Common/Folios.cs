using HospitalityOS.BuildingBlocks.Infrastructure.Persistence;
using HospitalityOS.BuildingBlocks.Messaging;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Billing.Contracts;
using HospitalityOS.Modules.Billing.Contracts.IntegrationEvents;
using HospitalityOS.Modules.Billing.Domain;
using HospitalityOS.Modules.Billing.Infrastructure;
using HospitalityOS.Modules.PropertySetup.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HospitalityOS.Modules.Billing.Features.Common;

/// <summary>Folio access shared by the endpoints, consumers and the check-out contract.</summary>
internal sealed class Folios(BillingDbContext db, ITenantContext tenant, IPropertySetupApi setup, IIntegrationEventPublisher publisher, IRealtimeNotifier notifier, IClock clock)
{
    /// <summary>
    /// The stay's folio, opened now if it does not exist (F2: opened from <c>stay-checked-in</c>, idempotently; a room
    /// charge or check-out arriving first opens it too). <see langword="null"/> without property settings.
    /// </summary>
    public async Task<Folio?> EnsureForStayAsync(PropertyId propertyId, Guid stayId, CancellationToken cancellationToken)
    {
        var folio = await db.Folios.SingleOrDefaultAsync(candidate => candidate.StayId == stayId, cancellationToken);
        if (folio is not null)
        {
            return folio;
        }

        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        if (settings is null)
        {
            return null;
        }

        // The consumer of stay-checked-in and a check-out right after the check-in may open the folio at the same time:
        // the loser waits for the winner's row and takes it instead of failing on the unique index (one folio per stay).
        var opened = Folio.Open(tenant.RequireTenantId(), propertyId, stayId, settings.Currency, clock.UtcNow);
        var inserted = await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO billing.folios (id, tenant_id, property_id, stay_id, status, currency, balance, opened_at, closed_at)
            VALUES ({opened.Id}, {opened.TenantId.Value}, {propertyId.Value}, {stayId}, {opened.Status.ToString()}, {opened.Currency}, 0, {opened.OpenedAt}, NULL)
            ON CONFLICT (tenant_id, stay_id) DO NOTHING
            """,
            cancellationToken);
        folio = await db.Folios.SingleAsync(candidate => candidate.StayId == stayId, cancellationToken);
        if (inserted == 1)
        {
            await publisher.PublishAsync(new FolioOpened(folio.Id, stayId), cancellationToken);
        }

        return folio;
    }

    /// <summary>
    /// B7: the stay's folio under its row lock (<c>FOR UPDATE</c>) until the transaction ends, reloaded after the lock. The
    /// check-out's close and every automatic posting take it, so "post to the folio" and "close the folio" serialise: a
    /// posting either lands before the close (and the close sees the balance) or sees the folio closed (and goes to the
    /// late charges). Needs the caller's transaction (consumer, atomic check-out).
    /// </summary>
    public async Task<Folio?> LockForStayAsync(PropertyId propertyId, Guid stayId, CancellationToken cancellationToken)
    {
        var folio = await EnsureForStayAsync(propertyId, stayId, cancellationToken);
        if (folio is null)
        {
            return null;
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM billing.folios WHERE id = {folio.Id} FOR UPDATE", cancellationToken);
        await db.Entry(folio).ReloadAsync(cancellationToken);
        return folio;
    }

    /// <summary>Realtime hint after a posting: the guest's bill (stay group) and the stay page's folio (property group).</summary>
    public async Task ChangedAsync(Folio folio, CancellationToken cancellationToken)
    {
        var message = new RealtimeMessage(BillingMessageTypes.FolioChanged, new { folioId = folio.Id, stayId = folio.StayId });
        await notifier.NotifyStayAsync(folio.StayId, message, cancellationToken);
        await notifier.NotifyPropertyAsync(message, cancellationToken);
    }

    /// <summary>Realtime hint: the late charges list changed.</summary>
    public Task LateChargesChangedAsync(Guid stayId, CancellationToken cancellationToken) =>
        notifier.NotifyPropertyAsync(new RealtimeMessage(BillingMessageTypes.LateChargesChanged, new { stayId }), cancellationToken);

    /// <summary>The business date for manual postings: the local copy of FrontDesk's date (task 1.12), else the property's local date.</summary>
    public async Task<DateOnly> BusinessDateAsync(PropertyId propertyId, CancellationToken cancellationToken)
    {
        var copy = await db.BusinessDates.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.PropertyId == propertyId, cancellationToken);
        if (copy is not null)
        {
            return copy.Date;
        }

        var settings = await setup.GetSettingsAsync(propertyId, cancellationToken);
        return settings?.LocalDate(clock.UtcNow) ?? DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
    }

    /// <summary>Saves new entries, translating the B1/B3 unique indexes (a concurrent duplicate) and a concurrent posting into 409.</summary>
    public async Task<Result> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique)
        {
            return unique.ConstraintName == "ux_folio_entries_reversed_once" ? BillingErrors.AlreadyReversed : BillingErrors.AlreadyPosted;
        }
        catch (Exception exception) when (PostgresErrors.Is(exception, PostgresErrorCodes.DeadlockDetected))
        {
            return BillingErrors.FolioChanged; // two postings on one folio deadlocked: the loser retries
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another posting changed the folio's cached balance first; the client retries with a new read.
            return BillingErrors.FolioChanged;
        }
    }
}

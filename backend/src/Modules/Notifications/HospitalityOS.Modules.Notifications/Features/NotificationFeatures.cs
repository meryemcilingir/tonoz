using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Notifications.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Notifications.Features;

internal sealed record NotificationResponse(
    Guid Id,
    string Kind,
    string Severity,
    IReadOnlyDictionary<string, string> Parameters,
    string? Link,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

/// <summary>
/// The bell and the notification center: the number of unread notifications and a page of them, newest first;
/// <c>HasMore</c>: older ones exist (ask again with <c>before</c> = the last item's time).
/// </summary>
internal sealed record NotificationsResponse(int Unread, IReadOnlyList<NotificationResponse> Items, bool HasMore = false);

internal static class NotificationErrors
{
    public static readonly Error NotFound = Error.NotFound("notifications.not_found", "The notification does not exist.");
}

// ---------- ListMyNotifications ----------

/// <summary>
/// The caller's notifications in the selected property (own only: resource check in the query). Task 3.9: the notification
/// center pages back with <paramref name="Before"/> and can show only the unread ones.
/// </summary>
internal sealed record ListMyNotifications(DateTimeOffset? Before = null, bool UnreadOnly = false) : IQuery<Result<NotificationsResponse>>
{
    public const int Limit = 30;
}

internal sealed class ListMyNotificationsHandler(NotificationsDbContext db, ITenantContext tenant, ICurrentUser user)
    : IQueryHandler<ListMyNotifications, Result<NotificationsResponse>>
{
    public async Task<Result<NotificationsResponse>> HandleAsync(ListMyNotifications request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var me = user.UserId!.Value;
        var mine = db.Notifications.AsNoTracking().Where(row => row.PropertyId == propertyId && row.RecipientId == me);
        var unread = await mine.CountAsync(row => row.ReadAt == null, cancellationToken);
        var page = mine;
        if (request.UnreadOnly)
        {
            page = page.Where(row => row.ReadAt == null);
        }

        if (request.Before is { } before)
        {
            page = page.Where(row => row.CreatedAt < before);
        }

        var items = await page
            .OrderByDescending(row => row.CreatedAt)
            .Take(ListMyNotifications.Limit + 1)
            .Select(row => new NotificationResponse(row.Id, row.Kind, row.Severity, row.Parameters, row.Link, row.CreatedAt, row.ReadAt))
            .ToListAsync(cancellationToken);
        return new NotificationsResponse(unread, [.. items.Take(ListMyNotifications.Limit)], items.Count > ListMyNotifications.Limit);
    }
}

// ---------- MarkNotificationRead / MarkAllNotificationsRead ----------

internal sealed record MarkNotificationRead(Guid NotificationId) : ICommand<Result>;

internal sealed class MarkNotificationReadHandler(NotificationsDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock)
    : ICommandHandler<MarkNotificationRead, Result>
{
    public async Task<Result> HandleAsync(MarkNotificationRead request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var me = user.UserId!.Value;

        // Someone else's notification is "not found", not "forbidden": its existence is not revealed.
        var notification = await db.Notifications.SingleOrDefaultAsync(
            row => row.Id == request.NotificationId && row.PropertyId == tenant.PropertyId && row.RecipientId == me, cancellationToken);
        if (notification is null)
        {
            return NotificationErrors.NotFound;
        }

        notification.MarkRead(clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

internal sealed record MarkAllNotificationsRead : ICommand<Result>;

internal sealed class MarkAllNotificationsReadHandler(NotificationsDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock)
    : ICommandHandler<MarkAllNotificationsRead, Result>
{
    public async Task<Result> HandleAsync(MarkAllNotificationsRead request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var me = user.UserId!.Value;
        var now = clock.UtcNow;
        await db.Notifications
            .Where(row => row.PropertyId == propertyId && row.RecipientId == me && row.ReadAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ReadAt, now), cancellationToken);
        return Result.Success();
    }
}

// ---------- PruneNotifications ----------

/// <summary>Retention (task 3.9): notifications older than <see cref="Retention"/> are deleted, daily per property.</summary>
internal sealed record PruneNotifications : ICommand<Result>
{
    public const string JobName = "notifications.retention";

    public static readonly TimeSpan Retention = TimeSpan.FromDays(90);
}

internal sealed class PruneNotificationsHandler(NotificationsDbContext db, ITenantContext tenant, IClock clock) : ICommandHandler<PruneNotifications, Result>
{
    public async Task<Result> HandleAsync(PruneNotifications request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var before = clock.UtcNow - PruneNotifications.Retention;
        await db.Notifications.Where(row => row.PropertyId == propertyId && row.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
        await db.OpenItems.Where(item => item.PropertyId == propertyId && item.ClosedAt != null && item.ClosedAt < before).ExecuteDeleteAsync(cancellationToken);
        return Result.Success();
    }
}

internal static class NotificationEndpoints
{
    /// <summary><c>/api/notifications</c>: the caller's own notifications (notifications.view).</summary>
    public static void Map(IEndpointRouteBuilder notifications)
    {
        notifications.MapGet(
                string.Empty,
                async (DateTimeOffset? before, bool? unreadOnly, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListMyNotifications(before, unreadOnly ?? false), cancellationToken)).ToHttpResult())
            .WithName("ListMyNotifications")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Notifications.View);

        notifications.MapPost(
                "/{id:guid}/read",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new MarkNotificationRead(id), cancellationToken)).ToHttpResult())
            .WithName("MarkNotificationRead")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.Notifications.View);

        notifications.MapPost(
                "/read",
                async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new MarkAllNotificationsRead(), cancellationToken)).ToHttpResult())
            .WithName("MarkAllNotificationsRead")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequirePermission(Permissions.Notifications.View);
    }
}

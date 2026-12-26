using FluentValidation;
using HospitalityOS.BuildingBlocks.Authorization;
using HospitalityOS.BuildingBlocks.Dispatching;
using HospitalityOS.BuildingBlocks.Infrastructure.Authorization;
using HospitalityOS.BuildingBlocks.Infrastructure.Http;
using HospitalityOS.BuildingBlocks.Realtime;
using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Tenancy;
using HospitalityOS.BuildingBlocks.Time;
using HospitalityOS.Modules.Maintenance.Domain;
using HospitalityOS.Modules.Maintenance.Features.Common;
using HospitalityOS.Modules.Maintenance.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace HospitalityOS.Modules.Maintenance.Features.WorkOrders;

/// <summary>A photo as the screens show it: a signed URL that works for a few minutes (T5), never the storage key.</summary>
internal sealed record WorkOrderPhotoResponse(Guid Id, string Url, int Width, int Height, DateTimeOffset UploadedAt);

/// <summary>Who may see and add photos: the reporter, the assignee, or a supervisor (resource check, like the detail).</summary>
internal static class PhotoAccess
{
    public static async Task<Result<WorkOrder>> FindAsync(
        MaintenanceDbContext db, ITenantContext tenant, Guid workOrderId, ICurrentUser user, IPermissionResolver permissions, CancellationToken cancellationToken)
    {
        var order = await WorkOrderViews.FindAsync(db, tenant, workOrderId, cancellationToken);
        if (order is null)
        {
            return MaintenanceErrors.WorkOrderNotFound;
        }

        return (order.ReportedBy is { } reporter && reporter == user.UserId) || await WorkOrderViews.MayExecuteAsync(order, user, permissions, cancellationToken)
            ? order
            : MaintenanceErrors.NotYourWorkOrder;
    }

    public static WorkOrderPhotoResponse Describe(WorkOrderPhoto photo, IFileUrlSigner signer) =>
        new(photo.Id, signer.SignedUrl(photo.Key), photo.Width, photo.Height, photo.UploadedAt);
}

// ---------- AddWorkOrderPhoto ----------

/// <summary>
/// Task 3.10 (Q13): a photo of the issue, from the phone. The upload is checked and re-encoded (<see cref="IImageSanitizer"/>:
/// image types by magic bytes only, size and pixel limits, EXIF/GPS stripped, resized) before anything is stored; the file
/// goes under the tenant's prefix (T5). At most <see cref="WorkOrderPhoto.MaxPerWorkOrder"/> per work order (counted under
/// the work order's row lock). <c>Content</c> is null when the body was larger than the upload limit.
/// </summary>
internal sealed record AddWorkOrderPhoto(Guid WorkOrderId, byte[]? Content) : ICommand<Result<WorkOrderPhotoResponse>>;

internal sealed class AddWorkOrderPhotoHandler(
    MaintenanceDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IPermissionResolver permissions,
    IImageSanitizer images,
    IFileStorage storage,
    IFileUrlSigner signer,
    IRealtimeNotifier notifier,
    IClock clock)
    : ICommandHandler<AddWorkOrderPhoto, Result<WorkOrderPhotoResponse>>
{
    public async Task<Result<WorkOrderPhotoResponse>> HandleAsync(AddWorkOrderPhoto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await PhotoAccess.FindAsync(db, tenant, request.WorkOrderId, user, permissions, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        // Null: the body passed the upload limit while it was read.
        var image = request.Content is null ? StorageErrors.ImageTooLarge : images.Sanitize(request.Content);
        if (image.IsFailure)
        {
            return image.Error;
        }

        var order = found.Value;
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM maintenance.work_orders WHERE id = {order.Id} FOR UPDATE", cancellationToken);
        if (await db.Photos.CountAsync(photo => photo.WorkOrderId == order.Id, cancellationToken) >= WorkOrderPhoto.MaxPerWorkOrder)
        {
            return MaintenanceErrors.TooManyPhotos;
        }

        var photo = WorkOrderPhoto.Add(order, image.Value, user.UserId, clock.UtcNow);
        db.Photos.Add(photo);
        await storage.SaveAsync(photo.Key, image.Value.Jpeg, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        return PhotoAccess.Describe(photo, signer);
    }
}

// ---------- ListWorkOrderPhotos ----------

internal sealed record ListWorkOrderPhotos(Guid WorkOrderId) : IQuery<Result<IReadOnlyList<WorkOrderPhotoResponse>>>;

internal sealed class ListWorkOrderPhotosHandler(MaintenanceDbContext db, ITenantContext tenant, ICurrentUser user, IPermissionResolver permissions, IFileUrlSigner signer)
    : IQueryHandler<ListWorkOrderPhotos, Result<IReadOnlyList<WorkOrderPhotoResponse>>>
{
    public async Task<Result<IReadOnlyList<WorkOrderPhotoResponse>>> HandleAsync(ListWorkOrderPhotos request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await PhotoAccess.FindAsync(db, tenant, request.WorkOrderId, user, permissions, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        var photos = await db.Photos.AsNoTracking().Where(photo => photo.WorkOrderId == found.Value.Id).OrderBy(photo => photo.UploadedAt).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<WorkOrderPhotoResponse>>([.. photos.Select(photo => PhotoAccess.Describe(photo, signer))]);
    }
}

// ---------- DeleteWorkOrderPhoto ----------

/// <summary>
/// Owner, 2026-12-26: a photo can show a guest or their belongings, so a manager (<c>workorders.photos.delete</c>: GM, MTS)
/// can erase it with a reason — never a technician or the reporter. The file and the row go; an audited, insert-only
/// <see cref="WorkOrderPhotoDeletion"/> keeps who, when and why. A signed URL handed out before stops working at once (the
/// file is gone). Two managers deleting the same photo: the work order's row lock lets one win, the other gets 404.
/// </summary>
internal sealed record DeleteWorkOrderPhoto(Guid WorkOrderId, Guid PhotoId, string Reason) : ICommand<Result>;

/// <summary>The body of <c>POST /api/work-orders/{id}/photos/{photoId}/deletion</c>.</summary>
internal sealed record DeleteWorkOrderPhotoRequest(string Reason);

internal sealed class DeleteWorkOrderPhotoValidator : AbstractValidator<DeleteWorkOrderPhoto>
{
    public DeleteWorkOrderPhotoValidator() => RuleFor(request => request.Reason).NotEmpty().MaximumLength(WorkOrderPhotoDeletion.ReasonMaxLength);
}

internal sealed class DeleteWorkOrderPhotoHandler(
    MaintenanceDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IFileStorage storage,
    IRealtimeNotifier notifier,
    IClock clock)
    : ICommandHandler<DeleteWorkOrderPhoto, Result>
{
    public async Task<Result> HandleAsync(DeleteWorkOrderPhoto request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var order = await WorkOrderViews.FindAsync(db, tenant, request.WorkOrderId, cancellationToken);
        if (order is null)
        {
            return MaintenanceErrors.WorkOrderNotFound;
        }

        // The work order's row lock (as for adding) serialises two deletions of the same photo: the second finds nothing
        // once the first committed. (Photos themselves cannot be locked: the application role may not update them.)
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM maintenance.work_orders WHERE id = {order.Id} FOR UPDATE", cancellationToken);
        var photo = await db.Photos.SingleOrDefaultAsync(candidate => candidate.Id == request.PhotoId && candidate.WorkOrderId == order.Id, cancellationToken);
        if (photo is null)
        {
            return MaintenanceErrors.PhotoNotFound;
        }

        await PhotoRemoval.RemoveAsync(db, storage, [photo], candidate => WorkOrderPhotoDeletion.ByManager(candidate, request.Reason, user.UserId, clock.UtcNow), cancellationToken);
        await WorkOrderViews.HintAsync(notifier, order, cancellationToken);
        return Result.Success();
    }
}

// ---------- PurgeExpiredWorkOrderPhotos ----------

/// <summary>
/// Retention (owner, 2026-12-26): photos of a work order completed more than <see cref="WorkOrderPhotoDeletion.RetentionMonths"/>
/// months ago are deleted — file and row, each leaving a <see cref="WorkOrderPhotoDeletion"/> of kind <c>Retention</c>.
/// Photos of open work orders stay. Runs with the daily property jobs, at most <see cref="BatchSize"/> photos per run;
/// idempotent (a deleted photo is no longer found).
/// </summary>
internal sealed record PurgeExpiredWorkOrderPhotos : ICommand<Result>
{
    public const string JobName = "maintenance.photo-retention";

    public const int BatchSize = 200;
}

internal sealed class PurgeExpiredWorkOrderPhotosHandler(MaintenanceDbContext db, ITenantContext tenant, IFileStorage storage, IClock clock)
    : ICommandHandler<PurgeExpiredWorkOrderPhotos, Result>
{
    public async Task<Result> HandleAsync(PurgeExpiredWorkOrderPhotos request, CancellationToken cancellationToken)
    {
        if (tenant.PropertyId is not { } propertyId)
        {
            return TenancyErrors.PropertyContextMissing;
        }

        var now = clock.UtcNow;
        var cutoff = WorkOrderPhotoDeletion.Retention(now);
        var expired = await (
                from photo in db.Photos
                join order in db.WorkOrders on photo.WorkOrderId equals order.Id
                where photo.PropertyId == propertyId && order.Status == WorkOrderStatus.Completed && order.CompletedAt != null && order.CompletedAt < cutoff
                orderby photo.UploadedAt
                select photo)
            .Take(PurgeExpiredWorkOrderPhotos.BatchSize)
            .ToListAsync(cancellationToken);
        if (expired.Count > 0)
        {
            await PhotoRemoval.RemoveAsync(db, storage, expired, photo => WorkOrderPhotoDeletion.ByRetention(photo, now), cancellationToken);
        }

        return Result.Success();
    }
}

/// <summary>Removes photos: the deletion records and the row deletes are saved, then the files go (before the commit, see <see cref="IFileStorage.DeleteAsync"/>).</summary>
internal static class PhotoRemoval
{
    public static async Task RemoveAsync(
        MaintenanceDbContext db, IFileStorage storage, IReadOnlyList<WorkOrderPhoto> photos, Func<WorkOrderPhoto, WorkOrderPhotoDeletion> record, CancellationToken cancellationToken)
    {
        foreach (var photo in photos)
        {
            db.PhotoDeletions.Add(record(photo));
            db.Photos.Remove(photo);
        }

        await db.SaveChangesAsync(cancellationToken);
        foreach (var photo in photos)
        {
            await storage.DeleteAsync(photo.Key, cancellationToken);
        }
    }
}

internal static class WorkOrderPhotoEndpoints
{
    /// <summary>
    /// <c>POST /api/work-orders/{id}/photos</c> (the image as the request body: <c>image/jpeg</c>, <c>image/png</c> or
    /// <c>image/webp</c>) and <c>GET …/photos</c>; <c>workorders.create</c> plus the reporter/assignee/supervisor check.
    /// <c>POST …/photos/{photoId}/deletion</c> with a reason: <c>workorders.photos.delete</c> (owner, 2026-12-26).
    /// </summary>
    public static void Map(IEndpointRouteBuilder orders)
    {
        orders.MapPost(
                "/{id:guid}/photos",
                async (Guid id, HttpRequest http, IImageSanitizer images, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                {
                    var content = await ReadLimitedAsync(http, images.MaxUploadBytes, cancellationToken);
                    return (await dispatcher.SendAsync(new AddWorkOrderPhoto(id, content), cancellationToken))
                        .ToHttpResult(created => TypedResults.Created($"/api/work-orders/{id}/photos/{created.Id}", created));
                })
            .WithName("AddWorkOrderPhoto")
            .Accepts<byte[]>("image/jpeg", "image/png", "image/webp")
            .Produces<WorkOrderPhotoResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .RequirePermission(Permissions.WorkOrders.Create);

        orders.MapGet(
                "/{id:guid}/photos",
                async (Guid id, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListWorkOrderPhotos(id), cancellationToken)).ToHttpResult())
            .WithName("ListWorkOrderPhotos")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.WorkOrders.Create);

        orders.MapPost(
                "/{id:guid}/photos/{photoId:guid}/deletion",
                async (Guid id, Guid photoId, DeleteWorkOrderPhotoRequest request, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new DeleteWorkOrderPhoto(id, photoId, request.Reason), cancellationToken)).ToHttpResult())
            .WithName("DeleteWorkOrderPhoto")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.WorkOrders.DeletePhotos);
    }

    /// <summary>The body, or <see langword="null"/> once it passes <paramref name="limit"/> (nothing beyond it is buffered).</summary>
    private static async Task<byte[]?> ReadLimitedAsync(HttpRequest request, int limit, CancellationToken cancellationToken)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}

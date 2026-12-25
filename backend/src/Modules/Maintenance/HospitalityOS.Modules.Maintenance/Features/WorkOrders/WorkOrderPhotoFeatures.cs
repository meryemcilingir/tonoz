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

internal static class WorkOrderPhotoEndpoints
{
    /// <summary>
    /// <c>POST /api/work-orders/{id}/photos</c> (the image as the request body: <c>image/jpeg</c>, <c>image/png</c> or
    /// <c>image/webp</c>) and <c>GET …/photos</c>; <c>workorders.create</c> plus the reporter/assignee/supervisor check.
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

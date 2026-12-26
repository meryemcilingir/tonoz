using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Maintenance.Domain;

/// <summary>
/// A photo of a work order (task 3.10, Q13): the stored file is a re-encoded JPEG without metadata under the tenant's
/// prefix (T5); this row says which work order it shows, who took it and when. Photos are evidence: added, never edited;
/// removed only by a manager with a reason or by the retention job (owner, 2026-12-26), each leaving a
/// <see cref="WorkOrderPhotoDeletion"/>. At most <see cref="MaxPerWorkOrder"/> per work order.
/// </summary>
internal sealed class WorkOrderPhoto
{
    public const int MaxPerWorkOrder = 6;

    private WorkOrderPhoto()
    {
        StorageKey = string.Empty;
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid WorkOrderId { get; private set; }

    public string StorageKey { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public int SizeBytes { get; private set; }

    public UserId? UploadedBy { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public FileKey Key => FileKey.TryParse(StorageKey) ?? throw new InvalidOperationException("A stored photo has an invalid key.");

    public static WorkOrderPhoto Add(WorkOrder order, SanitizedImage image, UserId? by, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(image);
        var id = Guid.CreateVersion7(now);
        return new WorkOrderPhoto
        {
            Id = id,
            TenantId = order.TenantId,
            PropertyId = order.PropertyId,
            WorkOrderId = order.Id,
            StorageKey = FileKey.For(order.TenantId, order.PropertyId, $"maintenance/work-orders/{order.Id:D}", $"{id:D}.jpg").Value,
            Width = image.Width,
            Height = image.Height,
            SizeBytes = image.Jpeg.Length,
            UploadedBy = by,
            UploadedAt = now,
        };
    }
}

/// <summary>Why a photo was removed (owner, 2026-12-26).</summary>
internal enum PhotoDeletionKind
{
    /// <summary>A manager with <c>workorders.photos.delete</c>, with a reason (e.g. a guest's erasure request).</summary>
    Manual,

    /// <summary>The retention job: <see cref="WorkOrderPhotoDeletion.Retention"/> after the work order was completed.</summary>
    Retention,
}

/// <summary>
/// The record left when a work order photo is deleted (owner, 2026-12-26): the image and its row are gone, this says which
/// photo of which work order, who removed it, when and why. Insert-only and audited; it holds no image and no storage key.
/// </summary>
[HospitalityOS.BuildingBlocks.Auditing.Audited]
internal sealed class WorkOrderPhotoDeletion
{
    public const int ReasonMaxLength = 200;

    /// <summary>Photos are kept for twelve months after their work order was completed, then deleted by the retention job.</summary>
    public const int RetentionMonths = 12;

    private WorkOrderPhotoDeletion()
    {
    }

    public Guid Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PropertyId PropertyId { get; private set; }

    public Guid WorkOrderId { get; private set; }

    public Guid PhotoId { get; private set; }

    public DateTimeOffset UploadedAt { get; private set; }

    public PhotoDeletionKind Kind { get; private set; }

    public string? Reason { get; private set; }

    public UserId? DeletedBy { get; private set; }

    public DateTimeOffset DeletedAt { get; private set; }

    /// <summary>The cut-off: photos of work orders completed before it are deleted.</summary>
    public static DateTimeOffset Retention(DateTimeOffset now) => now.AddMonths(-RetentionMonths);

    public static WorkOrderPhotoDeletion ByManager(WorkOrderPhoto photo, string reason, UserId? by, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return New(photo, PhotoDeletionKind.Manual, reason.Trim(), by, now);
    }

    public static WorkOrderPhotoDeletion ByRetention(WorkOrderPhoto photo, DateTimeOffset now) => New(photo, PhotoDeletionKind.Retention, null, null, now);

    private static WorkOrderPhotoDeletion New(WorkOrderPhoto photo, PhotoDeletionKind kind, string? reason, UserId? by, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(photo);
        return new WorkOrderPhotoDeletion
        {
            Id = Guid.CreateVersion7(now),
            TenantId = photo.TenantId,
            PropertyId = photo.PropertyId,
            WorkOrderId = photo.WorkOrderId,
            PhotoId = photo.Id,
            UploadedAt = photo.UploadedAt,
            Kind = kind,
            Reason = reason,
            DeletedBy = by,
            DeletedAt = now,
        };
    }
}

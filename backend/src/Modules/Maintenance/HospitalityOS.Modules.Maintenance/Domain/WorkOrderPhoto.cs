using HospitalityOS.BuildingBlocks.Security;
using HospitalityOS.BuildingBlocks.Storage;
using HospitalityOS.BuildingBlocks.Tenancy;

namespace HospitalityOS.Modules.Maintenance.Domain;

/// <summary>
/// A photo of a work order (task 3.10, Q13): the stored file is a re-encoded JPEG without metadata under the tenant's
/// prefix (T5); this row says which work order it shows, who took it and when. Photos are evidence: added, never edited.
/// At most <see cref="MaxPerWorkOrder"/> per work order.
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

namespace HospitalityOS.BuildingBlocks.Infrastructure.Storage;

/// <summary>Settings of the file storage (Q13): section <c>Storage</c>.</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Directory of the files (the Docker volume, <c>/var/lib/hos/files</c> in the image).</summary>
    public string Root { get; set; } = Path.Combine(Path.GetTempPath(), "hos-files");

    /// <summary>How long a signed download URL works (T5: short-lived).</summary>
    public TimeSpan UrlLifetime { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>The largest upload accepted, before decoding.</summary>
    public int MaxUploadBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>The longest edge of a stored photo, in pixels.</summary>
    public int MaxImageEdge { get; set; } = 1600;

    /// <summary>Decoder guard: images with more pixels than this are refused before they are decoded (decompression bombs).</summary>
    public long MaxSourcePixels { get; set; } = 50_000_000;
}

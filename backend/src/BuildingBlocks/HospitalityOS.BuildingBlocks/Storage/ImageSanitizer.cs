using HospitalityOS.BuildingBlocks.Results;

namespace HospitalityOS.BuildingBlocks.Storage;

/// <summary>A re-encoded image: JPEG, no metadata (EXIF location and device gone), at most the configured edge.</summary>
public sealed record SanitizedImage(byte[] Jpeg, int Width, int Height);

/// <summary>
/// Q13: every uploaded image is checked and re-encoded before it is stored — the magic bytes must say JPEG, PNG or WebP
/// (SVG and anything with script is not an image here), the decoder must accept it within the size limits, and the
/// stored bytes are a fresh JPEG: EXIF, GPS, XMP and ICC metadata are dropped, the orientation is applied, the longest
/// edge is at most the limit. Results: <c>storage.not_an_image</c>, <c>storage.image_too_large</c>.
/// </summary>
public interface IImageSanitizer
{
    /// <summary>The largest upload accepted, in bytes (before decoding).</summary>
    int MaxUploadBytes { get; }

    Result<SanitizedImage> Sanitize(ReadOnlySpan<byte> upload);
}

/// <summary>Expected failures of uploads (codes <c>storage.*</c>).</summary>
public static class StorageErrors
{
    public static readonly Error NotAnImage = Error.BusinessRule(
        "storage.not_an_image",
        "The file is not a photo the system accepts (JPEG, PNG or WebP).");

    public static readonly Error ImageTooLarge = Error.BusinessRule("storage.image_too_large", "The photo is too large.");
}

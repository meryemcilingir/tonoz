using HospitalityOS.BuildingBlocks.Results;
using HospitalityOS.BuildingBlocks.Storage;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace HospitalityOS.BuildingBlocks.Infrastructure.Storage;

/// <summary>
/// Q13 with SkiaSharp (MIT): magic bytes first (JPEG, PNG, WebP only — an SVG, a script or a renamed text file never reaches
/// a decoder), then the codec's header (dimensions within <see cref="StorageOptions.MaxSourcePixels"/>, so a tiny file that
/// claims a gigapixel image is refused before decoding), then a full decode, the EXIF orientation applied, a resize to
/// <see cref="StorageOptions.MaxImageEdge"/> and a fresh JPEG. The encoder writes no metadata: EXIF (GPS, device), XMP and
/// comments of the upload are gone from the stored file.
/// </summary>
internal sealed class SkiaImageSanitizer(IOptions<StorageOptions> options) : IImageSanitizer
{
    private const int JpegQuality = 85;

    public int MaxUploadBytes => options.Value.MaxUploadBytes;

    public Result<SanitizedImage> Sanitize(ReadOnlySpan<byte> upload)
    {
        if (upload.Length > MaxUploadBytes)
        {
            return StorageErrors.ImageTooLarge;
        }

        if (!HasImageSignature(upload))
        {
            return StorageErrors.NotAnImage;
        }

        using var data = SKData.CreateCopy(upload);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.Info.Width <= 0 || codec.Info.Height <= 0)
        {
            return StorageErrors.NotAnImage;
        }

        if ((long)codec.Info.Width * codec.Info.Height > options.Value.MaxSourcePixels)
        {
            return StorageErrors.ImageTooLarge;
        }

        using var decoded = SKBitmap.Decode(codec, codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Premul));
        if (decoded is null)
        {
            return StorageErrors.NotAnImage;
        }

        using var oriented = Orient(decoded, codec.EncodedOrigin);
        using var resized = Resize(oriented ?? decoded, options.Value.MaxImageEdge);
        var image = resized ?? oriented ?? decoded;
        using var flattened = Flatten(image);
        using var encoded = flattened.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return encoded is null ? StorageErrors.NotAnImage : new SanitizedImage(encoded.ToArray(), flattened.Width, flattened.Height);
    }

    /// <summary>JPEG <c>FF D8 FF</c>, PNG <c>89 50 4E 47 0D 0A 1A 0A</c>, WebP <c>RIFF….WEBP</c>.</summary>
    internal static bool HasImageSignature(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])
        || bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
        || (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8));

    /// <summary>The EXIF orientation applied to the pixels (the tag itself is dropped with the rest of the metadata).</summary>
    private static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
        {
            return null;
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var target = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(target);
        var (w, h) = (source.Width, source.Height);
        canvas.SetMatrix(origin switch
        {
            SKEncodedOrigin.TopRight => SKMatrix.CreateScale(-1, 1, w / 2f, 0),
            SKEncodedOrigin.BottomRight => SKMatrix.CreateRotationDegrees(180, w / 2f, h / 2f),
            SKEncodedOrigin.BottomLeft => SKMatrix.CreateScale(1, -1, 0, h / 2f),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity,
        });
        using var sourceImage = SKImage.FromBitmap(source);
        canvas.DrawImage(sourceImage, 0, 0, SKSamplingOptions.Default);
        return target;
    }

    private static SKBitmap? Resize(SKBitmap source, int maxEdge)
    {
        var longest = Math.Max(source.Width, source.Height);
        if (longest <= maxEdge)
        {
            return null;
        }

        var scale = (double)maxEdge / longest;
        var info = new SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)), source.ColorType, source.AlphaType);
        return source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell));
    }

    /// <summary>JPEG has no alpha: transparent areas become white instead of black.</summary>
    private static SKImage Flatten(SKBitmap source)
    {
        using var surface = SKSurface.Create(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.White);
        using var sourceImage = SKImage.FromBitmap(source);
        surface.Canvas.DrawImage(sourceImage, 0, 0, SKSamplingOptions.Default);
        return surface.Snapshot();
    }
}

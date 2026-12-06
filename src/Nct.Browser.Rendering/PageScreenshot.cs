using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>Encodes a recorded full-page picture (see
/// BrowserPageView.RecordPicture) into a still image for the
/// headless capture. The raster is as tall as the page, and the
/// encoders have hard dimension limits a page can exceed:
/// libwebp refuses any dimension above 16383 (the WebP canvas
/// limit) and the JPEG encoder in this Skia build reports a
/// maximum supported image dimension of 65500 -- SKImage.Encode
/// returns null past the limit. That null is what killed the
/// nasa.gov front-info capture: the page lays out 33,551px tall
/// in this engine, so the headless screenshot threw "Could not
/// encode Webp image." and the whole capture failed with no
/// screenshot and no report (diagnosis, 2026-12-06). Encode
/// therefore caps the raster height at the format's limit and
/// reports the truncation, so the caller can record it and the
/// capture survives; PNG has no practical cap at page sizes.
/// The cap also bounds the raster allocation itself.</summary>
public static class PageScreenshot
{
    /// <summary>The largest height the format's encoder accepts
    /// (the limits are symmetric; the page-derived dimension is
    /// the height).</summary>
    public static int MaxDimension(SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Webp => 16383,
        SKEncodedImageFormat.Jpeg => 65500,
        _ => int.MaxValue,
    };

    /// <summary>Rasterizes the picture at width x contentHeight,
    /// capped at the format's dimension limit, and encodes it.
    /// EncodedHeight is the raster's height; Truncated says the
    /// page was taller than the limit, so the image holds only
    /// its first EncodedHeight pixels.</summary>
    public static (byte[] Data, int EncodedHeight, bool Truncated) EncodeFullPage(
        SKPicture picture, int width, int contentHeight, SKEncodedImageFormat format, int quality)
    {
        var limit = MaxDimension(format);
        var height = Math.Max(1, Math.Min(contentHeight, limit));
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.DrawPicture(picture);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"Could not encode {format} image.");
        return (data.ToArray(), height, contentHeight > limit);
    }
}

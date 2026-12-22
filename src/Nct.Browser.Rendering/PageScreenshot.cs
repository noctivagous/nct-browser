using Nct.Browser.Core.Debug;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>Which region of the page a headless screenshot
/// captures. FullDocument (the default, and the historical
/// behaviour of every caller) rasterizes the page at its full
/// content height through EncodeFullPage. Viewport rasterizes
/// exactly the layout viewport -- the window size the page was
/// laid out at -- through EncodeViewport, which is the region a
/// user looking at the freshly loaded page would see.</summary>
public enum ScreenshotMode
{
    FullDocument = 0,
    Viewport = 1,
}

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

    /// <summary>Parses the --screenshot-mode CLI value. Anything
    /// other than the two mode names is an ArgumentException, so
    /// a misspelled mode fails the launch loudly instead of
    /// silently capturing the wrong region.</summary>
    public static ScreenshotMode ParseMode(string value) => value.Trim().ToLowerInvariant() switch
    {
        "full-document" => ScreenshotMode.FullDocument,
        "viewport" => ScreenshotMode.Viewport,
        _ => throw new ArgumentException($"--screenshot-mode must be viewport or full-document, not '{value}'."),
    };

    /// <summary>Rasterizes the picture at width x viewportHeight
    /// -- exactly the layout viewport, the page region visible
    /// before any scrolling. The raster itself is viewport-sized:
    /// the picture is painted into a viewport-sized bitmap and
    /// the canvas clips the rest of the page away, so no
    /// full-document raster is ever allocated and nothing is
    /// cropped after the fact.</summary>
    public static byte[] EncodeViewport(
        SKPicture picture, int width, int viewportHeight, SKEncodedImageFormat format, int quality)
    {
        var rasterWatch = System.Diagnostics.Stopwatch.StartNew();
        using var bitmap = new SKBitmap(width, Math.Max(1, viewportHeight));
        using var canvas = new SKCanvas(bitmap);
        canvas.DrawPicture(picture);
        rasterWatch.Stop();
        BrowserDebugLog.Log("layout", $"[shot] stage raster elapsed={rasterWatch.ElapsedMilliseconds}ms {width}x{Math.Max(1, viewportHeight)}");
        var encodeWatch = System.Diagnostics.Stopwatch.StartNew();
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"Could not encode {format} image.");
        var bytes = data.ToArray();
        encodeWatch.Stop();
        BrowserDebugLog.Log("layout", $"[shot] stage encode elapsed={encodeWatch.ElapsedMilliseconds}ms bytes={bytes.Length}");
        return bytes;
    }

    /// <summary>Encodes a GPU-surface readback bitmap (G1): the bitmap
    /// already holds viewport pixels, so no picture replay is needed.
    /// The caller owns the bitmap; the bytes own their copy.</summary>
    public static byte[] EncodeReadback(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality)
            ?? throw new InvalidOperationException($"Could not encode {format} image.");
        return data.ToArray();
    }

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

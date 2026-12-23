using System.Globalization;
using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>Decodes a fetched image for the image pipeline: raster
/// formats through Skia's codecs; SVG — which Skia has no codec
/// for — by rasterizing it with the inline-SVG painter. A fetched
/// SVG is parsed as a standalone document (the HTML parser's
/// foreign-content rules build the same subtree inline SVG uses)
/// and painted by SvgPainter with the image document's OWN
/// styles: an SVG image document is a document of its own, so it
/// gets its own cascade -- the UA sheet, its &lt;style&gt; elements
/// and its elements' style attributes, resolved by the engine
/// cascade with the raster size as the media viewport -- never
/// the loading page's styles. Presentation attributes still
/// carry whatever the cascade leaves unset (the painter's
/// fallback). External references are never fetched: SVG-as-image
/// is self-contained by specification (an @import in an image
/// document's sheet is recorded unresolved, like any parse
/// without a resolver), and the painter resolves use only within
/// the document.</summary>
internal static class ImageDecoding
{
    public static SKImage? Decode(FetchedPage fetched)
    {
        var image = SKImage.FromEncodedData(fetched.Bytes);
        if (image is not null) return image;
        return SvgImageRasterizer.TryRasterize(fetched);
    }

    /// <summary>The decode-target bucket grid (G3): display sizes
    /// round up to a 64px multiple, capped at the natural size, so
    /// one variant serves a size class and the cache key space
    /// stays small. Unknown display (0) decodes full — today's
    /// behavior, never an upscale.</summary>
    internal static int Bucketize(int display, int natural)
    {
        if (display <= 0 || natural <= 0) return natural;
        if (display >= natural) return natural;
        return Math.Min(((display + 63) / 64) * 64, natural);
    }

    /// <summary>Decodes for a layout-intended size (G3): raster
    /// formats subsample in the codec when the supported size
    /// covers the bucket, else full-decode plus a high-quality
    /// downscale to the exact bucket; SVG rasterizes at the
    /// clamped size. The natural size is always reported
    /// (intrinsic sizing records it, never the decoded size),
    /// even when the image comes back smaller. A target never
    /// loses an image: every failure lands on the full decode.</summary>
    public static (SKImage? Image, (int W, int H)? Natural) DecodeSized(FetchedPage fetched, int targetWidth, int targetHeight)
    {
        if (SvgImageRasterizer.LooksLikeSvg(fetched))
            return SvgImageRasterizer.TryRasterizeSized(fetched, targetWidth, targetHeight);
        SKCodec? codec = null;
        try { codec = SKCodec.Create(SKData.CreateCopy(fetched.Bytes)); }
        catch { codec = null; }
        if (codec is null)
            return FullFallback(fetched);
        using (codec)
        {
            var natural = (codec.Info.Width, codec.Info.Height);
            if (natural.Item1 <= 0 || natural.Item2 <= 0)
                return FullFallback(fetched);
            var bucketW = Bucketize(targetWidth, natural.Item1);
            var bucketH = Bucketize(targetHeight, natural.Item2);
            if (bucketW >= natural.Item1 && bucketH >= natural.Item2)
                return FullFallback(fetched, natural);
            var scale = Math.Min(1.0f, Math.Min(bucketW / (float)natural.Item1, bucketH / (float)natural.Item2));
            SKSizeI scaled;
            try { scaled = codec.GetScaledDimensions(scale); }
            catch { return FullThenDownscale(fetched, natural, bucketW, bucketH); }
            if (scaled.Width <= 0 || scaled.Height <= 0 || (scaled.Width >= natural.Item1 && scaled.Height >= natural.Item2))
                return FullThenDownscale(fetched, natural, bucketW, bucketH);
            try
            {
                var info = new SKImageInfo(scaled.Width, scaled.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
                using var bitmap = new SKBitmap(info);
                var result = codec.GetPixels(info, bitmap.GetPixels());
                if (result == SKCodecResult.Success || result == SKCodecResult.IncompleteInput)
                {
                    var image = SKImage.FromBitmap(bitmap);
                    // The codec scales uniformly: an aspect-mismatched
                    // bucket can undershoot in one dimension. Below
                    // the bucket is a miss, not a variant — downscale
                    // from full to the exact bucket instead, so every
                    // stored variant satisfies its need.
                    if (image is not null && image.Width >= bucketW && image.Height >= bucketH)
                        return (image, natural);
                    image?.Dispose();
                }
            }
            catch { }
            return FullThenDownscale(fetched, natural, bucketW, bucketH);
        }
    }

    /// <summary>Full decode, then a high-quality downscale when
    /// the codec offered no subsample (PNG has none): the bucket
    /// is still honored, at the cost of transient full-size
    /// memory during this decode.</summary>
    private static (SKImage? Image, (int W, int H)? Natural) FullThenDownscale(FetchedPage fetched, (int W, int H) natural, int bucketW, int bucketH)
    {
        var (full, _) = FullFallback(fetched, natural);
        if (full is null) return (null, natural);
        if (full.Width <= bucketW && full.Height <= bucketH) return (full, natural);
        var smaller = Downsample(full, bucketW, bucketH);
        if (smaller is null) return (full, natural);
        full.Dispose();
        return (smaller, natural);
    }

    private static (SKImage? Image, (int W, int H)? Natural) FullFallback(FetchedPage fetched, (int W, int H)? natural = null)
    {
        try
        {
            var full = SKImage.FromEncodedData(fetched.Bytes);
            if (full is null) return (null, natural);
            natural ??= (full.Width, full.Height);
            return (full, natural);
        }
        catch { return (null, natural); }
    }

    /// <summary>High-quality CPU downscale that never upscales: a
    /// no-op (null) when the image already fits the target. The
    /// post-layout pass uses this when the accepted variant is
    /// larger than the layout needs; the fetched bytes are gone by
    /// then, so the best retained variant is the source.</summary>
    public static SKImage? Downsample(SKImage image, int targetWidth, int targetHeight)
    {
        ArgumentNullException.ThrowIfNull(image);
        var w = Math.Max(1, Math.Min(targetWidth, image.Width));
        var h = Math.Max(1, Math.Min(targetHeight, image.Height));
        if (w >= image.Width && h >= image.Height) return null;
        return ResampleExact(image, w, h);
    }

    /// <summary>High-quality CPU resample to an exact size, up or
    /// down. Null when the size already matches or the resample
    /// cannot be established.</summary>
    public static SKImage? ResampleExact(SKImage image, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(image);
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == image.Width && height == image.Height) return null;
        try
        {
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (surface is null) return null;
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High };
            surface.Canvas.DrawImage(image, new SKRect(0, 0, width, height), paint);
            surface.Canvas.Flush();
            return surface.Snapshot();
        }
        catch { return null; }
    }
}

internal static class SvgImageRasterizer
{
    private static readonly LexborHtmlParser Parser = new();
    private static readonly object Gate = new();
    private static readonly IReadOnlyDictionary<string, ComputedStyle> EmptyStyles =
        new Dictionary<string, ComputedStyle>();

    public static SKImage? TryRasterize(FetchedPage fetched) => TryRasterizeSized(fetched, 0, 0).Image;

    /// <summary>Rasterizes at the clamped size (G3): the bucket
    /// covering the layout-intended size, capped at the intrinsic
    /// size, keeping the aspect. The reported natural size is
    /// always the unclamped intrinsic size (the fitted default
    /// for ratio-only), so intrinsic sizing never sees the clamp.</summary>
    public static (SKImage? Image, (int W, int H)? Natural) TryRasterizeSized(FetchedPage fetched, int targetWidth, int targetHeight)
    {
        if (!LexborHtmlParser.IsAvailable) return (null, null);
        if (!LooksLikeSvg(fetched)) return (null, null);
        // The shared parser and the paint are serialized: SVG
        // decodes are rare next to raster decodes, and this keeps
        // the native parser's per-parse state uncontended.
        var svgEnabled = BrowserPageView.ImagePassTraceEnabled;
        var svgWatch = svgEnabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        var svgUrl = svgEnabled ? (fetched.FinalUri?.AbsoluteUri ?? "(unknown)") : "";
        if (svgEnabled) BrowserDebugLog.Log("image", $"svg rasterize start {svgUrl}");
        lock (Gate)
        {
            try
            {
                var result = new BrowserDocumentSlot().Load(Parser, fetched.Bytes, "utf-8");
                var document = result.Document;
                if (document is null) return (null, null);
                var svg = document.Descendants(document.DocumentNode)
                    .FirstOrDefault(n => string.Equals(n.Name, "svg", StringComparison.OrdinalIgnoreCase));
                if (svg is null) return (null, null);
                var (width, height) = IntrinsicSize(svg);
                if (width <= 0 || height <= 0) return (null, null);
                // Clamp the raster to the layout-intended bucket,
                // preserving the ratio: a vector source loses no
                // detail below its intrinsic size, and the natural
                // size below stays unclamped.
                var rasterW = width;
                var rasterH = height;
                var bucketW = ImageDecoding.Bucketize(targetWidth, width);
                var bucketH = ImageDecoding.Bucketize(targetHeight, height);
                if (bucketW < width || bucketH < height)
                {
                    // Max, not min: the raster must cover the bucket
                    // in both dimensions (uniform codec scales can
                    // undershoot one side the same way). Aspect is
                    // preserved; the painter scales to the box either
                    // way, and proportional displays land exact.
                    var scale = Math.Min(1.0, Math.Max(bucketW / (double)width, bucketH / (double)height));
                    rasterW = Math.Max(1, (int)Math.Round(width * scale));
                    rasterH = Math.Max(1, (int)Math.Round(height * scale));
                }
                using var surface = SKSurface.Create(new SKImageInfo(rasterW, rasterH));
                if (surface is null) return (null, null);
                surface.Canvas.Clear(SKColors.Transparent);
                SvgPainter.Paint(surface.Canvas, svg, document, ImageStyles(document, fetched, rasterW, rasterH), new SKRect(0, 0, rasterW, rasterH));
                return (surface.Snapshot(), (width, height));
            }
            catch { return (null, null); }
            finally { if (svgWatch is not null) { svgWatch.Stop(); BrowserDebugLog.Log("image", $"svg rasterize end {svgUrl} elapsedMs={svgWatch.ElapsedMilliseconds}"); } }
        }
    }

    /// <summary>The image document's own computed styles: the UA
    /// sheet plus the document's &lt;style&gt; elements (in document
    /// order, parsed against the image's URL), cascaded over the
    /// parsed document with the raster size as the media viewport
    /// -- the same treatment a child frame's document gets. An
    /// image whose paint lives in style attributes or style
    /// elements (the Inkscape export shape) depends on this: with
    /// no computed styles the painter sees only presentation
    /// attributes, and an element styled purely by attributes of
    /// the other kind falls back to the SVG initial values (fill
    /// black). Any failure here falls back to the empty map --
    /// presentation attributes still paint -- rather than losing
    /// the image.</summary>
    /// <summary>Whether the fetched image is an SVG document whose
    /// root carries a viewBox and neither an absolute width nor
    /// height -- an intrinsic aspect ratio with no intrinsic size.
    /// The raster size is then a fitted default (see IntrinsicSize),
    /// not a natural size, and the loading page's layout applies
    /// the ratio-only default sizing. Raster formats, and SVGs
    /// with an absolute dimension (one dimension plus the viewBox
    /// ratio fixes the other -- a real natural size), are
    /// natural-sized.</summary>
    public static bool IsRatioOnly(FetchedPage fetched)
    {
        if (!LexborHtmlParser.IsAvailable) return false;
        if (!LooksLikeSvg(fetched)) return false;
        lock (Gate)
        {
            try
            {
                var result = new BrowserDocumentSlot().Load(Parser, fetched.Bytes, "utf-8");
                var document = result.Document;
                if (document is null) return false;
                var svg = document.Descendants(document.DocumentNode)
                    .FirstOrDefault(n => string.Equals(n.Name, "svg", StringComparison.OrdinalIgnoreCase));
                if (svg is null) return false;
                if (ParseLength(svg.GetAttribute("width")) is not null || ParseLength(svg.GetAttribute("height")) is not null) return false;
                if (svg.GetAttribute("viewBox") is not { } vb) return false;
                var parts = vb.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
                return parts.Length == 4
                    && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var vbW) && vbW > 0
                    && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var vbH) && vbH > 0;
            }
            catch { return false; }
        }
    }

    private static IReadOnlyDictionary<string, ComputedStyle> ImageStyles(BrowserDocument document, FetchedPage fetched, int width, int height)
    {
        try
        {
            var sheets = new List<CssStylesheet> { CssStylesheet.CreateUserAgent() };
            foreach (var node in document.Descendants(document.DocumentNode))
            {
                if (node.Kind != BrowserNodeKind.Element) continue;
                if (string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase))
                    sheets.Add(CssStylesheetParser.Parse(TextOf(node), fetched.FinalUri));
            }
            return Cascade.Compute(document, sheets, new CssMediaContext(width, height));
        }
        catch { return EmptyStyles; }
    }

    private static string TextOf(BrowserDocument.Node element)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var child in element.Children)
            if (child.Kind == BrowserNodeKind.Text) builder.Append(child.Text);
        return builder.ToString();
    }

    internal static bool LooksLikeSvg(FetchedPage fetched)
    {
        if (fetched.ContentType is { } type && type.Contains("svg", StringComparison.OrdinalIgnoreCase)) return true;
        // Sniff: skip a BOM, whitespace, an xml declaration,
        // comments and a doctype; the first element must be <svg.
        var text = System.Text.Encoding.UTF8.GetString(fetched.Bytes, 0, Math.Min(fetched.Bytes.Length, 2048));
        var i = 0;
        while (i < text.Length)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i < text.Length && text[i] == '\uFEFF') { i++; continue; }
            if (text.AsSpan(i).StartsWith("<?"))
            {
                var end = text.IndexOf("?>", i, StringComparison.Ordinal);
                if (end < 0) return false;
                i = end + 2;
                continue;
            }
            if (text.AsSpan(i).StartsWith("<!--"))
            {
                var end = text.IndexOf("-->", i, StringComparison.Ordinal);
                if (end < 0) return false;
                i = end + 3;
                continue;
            }
            if (text.AsSpan(i).StartsWith("<!"))
            {
                var end = text.IndexOf('>', i);
                if (end < 0) return false;
                i = end + 1;
                continue;
            }
            break;
        }
        return text.AsSpan(i).StartsWith("<svg", StringComparison.Ordinal)
            && (i + 4 >= text.Length || text[i + 4] is ' ' or '\t' or '\r' or '\n' or '>' or '/');
    }

    /// <summary>The raster size: the root's width/height when both
    /// are absolute lengths; one length plus the viewBox ratio for
    /// the other; a viewBox alone fits within the default object
    /// size (300×150) preserving ratio; otherwise 300×150. Capped
    /// at 2048 per side so a hostile size cannot force an unbounded
    /// raster.</summary>
    private static (int Width, int Height) IntrinsicSize(BrowserDocument.Node svg)
    {
        var width = ParseLength(svg.GetAttribute("width"));
        var height = ParseLength(svg.GetAttribute("height"));
        (double W, double H)? viewBox = null;
        if (svg.GetAttribute("viewBox") is { } vb)
        {
            var parts = vb.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var vbW)
                && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var vbH)
                && vbW > 0 && vbH > 0)
                viewBox = (vbW, vbH);
        }
        double w, h;
        if (width is { } pw && height is { } ph) { w = pw; h = ph; }
        else if (width is { } pw2 && viewBox is { } vb2) { w = pw2; h = pw2 * vb2.H / vb2.W; }
        else if (height is { } ph2 && viewBox is { } vb3) { h = ph2; w = ph2 * vb3.W / vb3.H; }
        else if (viewBox is { } vb4)
        {
            var scale = Math.Min(300.0 / vb4.W, 150.0 / vb4.H);
            w = vb4.W * scale; h = vb4.H * scale;
        }
        else { w = 300; h = 150; }
        if (w > 2048 || h > 2048)
        {
            var scale = Math.Min(2048.0 / w, 2048.0 / h);
            w *= scale; h *= scale;
        }
        return (Math.Max(1, (int)Math.Round(w)), Math.Max(1, (int)Math.Round(h)));
    }

    private static double? ParseLength(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var value = text.Trim();
        if (value.EndsWith('%')) return null;
        var factor = 1.0;
        foreach (var (unit, f) in new[] { ("px", 1.0), ("pt", 96.0 / 72), ("in", 96.0), ("cm", 96.0 / 2.54), ("mm", 96.0 / 25.4), ("em", 16.0), ("rem", 16.0) })
        {
            if (value.EndsWith(unit, StringComparison.OrdinalIgnoreCase))
            {
                factor = f;
                value = value[..^unit.Length];
                break;
            }
        }
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.IsFinite(number) && number > 0
            ? number * factor
            : null;
    }
}

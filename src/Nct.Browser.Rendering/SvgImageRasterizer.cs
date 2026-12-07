using System.Globalization;
using Nct.Browser.Core;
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
}

internal static class SvgImageRasterizer
{
    private static readonly LexborHtmlParser Parser = new();
    private static readonly object Gate = new();
    private static readonly IReadOnlyDictionary<string, ComputedStyle> EmptyStyles =
        new Dictionary<string, ComputedStyle>();

    public static SKImage? TryRasterize(FetchedPage fetched)
    {
        if (!LexborHtmlParser.IsAvailable) return null;
        if (!LooksLikeSvg(fetched)) return null;
        // The shared parser and the paint are serialized: SVG
        // decodes are rare next to raster decodes, and this keeps
        // the native parser's per-parse state uncontended.
        lock (Gate)
        {
            try
            {
                var result = new BrowserDocumentSlot().Load(Parser, fetched.Bytes, "utf-8");
                var document = result.Document;
                if (document is null) return null;
                var svg = document.Descendants(document.DocumentNode)
                    .FirstOrDefault(n => string.Equals(n.Name, "svg", StringComparison.OrdinalIgnoreCase));
                if (svg is null) return null;
                var (width, height) = IntrinsicSize(svg);
                if (width <= 0 || height <= 0) return null;
                using var surface = SKSurface.Create(new SKImageInfo(width, height));
                if (surface is null) return null;
                surface.Canvas.Clear(SKColors.Transparent);
                SvgPainter.Paint(surface.Canvas, svg, document, ImageStyles(document, fetched, width, height), new SKRect(0, 0, width, height));
                return surface.Snapshot();
            }
            catch { return null; }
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

    private static bool LooksLikeSvg(FetchedPage fetched)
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

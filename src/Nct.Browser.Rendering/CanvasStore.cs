using Nct.Browser.Core.Debug;
using Nct.Browser.Core.JavaScript;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The page context's canvas backing stores (Canvas 2D): one
/// bitmap per canvas element, drawn by the bindings through
/// ICanvasBridge and painted by the view through the ordinary
/// replaced-element image lookup. A store's size is fixed at
/// creation (the element's width/height attributes at the first
/// getContext) and capped at 4096px per side — past the cap no
/// store exists and the context is null. Stores die with their
/// page context. This file is the single Skia surface for
/// canvas: nothing above the bridge names an SK type.
/// </summary>
public sealed class CanvasStore : ICanvasBridge, IDisposable
{
    private sealed class Entry
    {
        public required SKBitmap Bitmap;
        public required SKCanvas Canvas;
        public SKImage? Snapshot;
        // Per-canvas mutation epoch (G4): bumped with the global
        // epoch on every pixel-changing call, so a texture cache
        // can version one canvas without re-uploading the rest.
        public long Epoch;
        // The mirrored current transform (a, b, c, d, e, f), kept
        // alongside the SKCanvas matrix for hit-test inversion.
        public double[] Transform = [1, 0, 0, 1, 0, 0];
    }

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SKBitmap> pixels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SKImage> decodedImages = new(StringComparer.Ordinal);
    private int pixelSerial;
    private bool disposed;

    /// <summary>Lazy PNG bytes for an img node id, wired by the
    /// view from its collected images. Keeps image decoding off
    /// the canvas path until a draw actually needs it.</summary>
    public Func<string, byte[]?>? ImageBytesProvider;

    public bool EnsureStore(string nodeId, int width, int height)
    {
        if (entries.ContainsKey(nodeId)) return true;
        if (disposed) return false;
        if (width > 4096 || height > 4096)
        {
            BrowserDebugLog.Log("canvas", $"canvas {width}x{height} exceeds the 4096px-per-side backing-store limit; no store");
            return false;
        }
        var bitmap = new SKBitmap(width, height);
        var created = entries[nodeId] = new Entry { Bitmap = bitmap, Canvas = new SKCanvas(bitmap) };
        Touch(created);
        return true;
    }

    public void ResetCanvas(string nodeId)
    {
        if (Of(nodeId) is not { } entry) return;
        Touch(entry);
        entry.Bitmap.Erase(SKColor.Empty);
        entry.Canvas.RestoreToCount(1);
        entry.Canvas.ResetMatrix();
        entry.Transform = [1, 0, 0, 1, 0, 0];
    }

    public string RegisterPixels(byte[] rgba, int width, int height)
    {
        if (disposed || width <= 0 || height <= 0 || rgba.Length != 4 * width * height) return "";
        var bitmap = new SKBitmap(width, height);
        try
        {
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++)
                {
                    var at = 4 * (y * width + x);
                    bitmap.SetPixel(x, y, new SKColor(rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]));
                }
            var handle = "px" + (++pixelSerial);
            pixels[handle] = bitmap;
            return handle;
        }
        catch
        {
            bitmap.Dispose();
            return "";
        }
    }

    public bool TryGetImageSize(string sourceNodeId, out int width, out int height)
    {
        if (SourceBitmap(sourceNodeId, out var bitmap, out _))
        {
            width = bitmap.Width;
            height = bitmap.Height;
            return true;
        }
        width = 0;
        height = 0;
        return false;
    }

    public bool TryGetSourcePixels(string sourceNodeId, out byte[] rgba, out int width, out int height)
    {
        rgba = [];
        width = 0;
        height = 0;
        if (!SourceBitmap(sourceNodeId, out var bitmap, out var owned)) return false;
        using var _ = owned;
        width = bitmap.Width;
        height = bitmap.Height;
        rgba = new byte[4 * width * height];
        var colors = bitmap.Pixels;
        for (var i = 0; i < colors.Length && i < width * height; i++)
        {
            rgba[4 * i] = colors[i].Red;
            rgba[4 * i + 1] = colors[i].Green;
            rgba[4 * i + 2] = colors[i].Blue;
            rgba[4 * i + 3] = colors[i].Alpha;
        }
        return true;
    }

    // Resolves a draw/pattern source to bitmap pixels: a canvas
    // store, a pixel handle, or a lazily decoded img image.
    private bool SourceBitmap(string sourceNodeId, out SKBitmap bitmap, out SKBitmap? owned)
    {
        owned = null;
        bitmap = null!;
        if (entries.TryGetValue(sourceNodeId, out var entry)) { bitmap = entry.Bitmap; return true; }
        if (pixels.TryGetValue(sourceNodeId, out var registered)) { bitmap = registered; return true; }
        if (decodedImages.TryGetValue(sourceNodeId, out var cached))
        {
            owned = SKBitmap.FromImage(cached);
            bitmap = owned;
            return true;
        }
        if (ImageBytesProvider?.Invoke(sourceNodeId) is { } png && png.Length > 0)
        {
            try
            {
                using var data = SKData.CreateCopy(png);
                var image = SKImage.FromEncodedData(data);
                if (image is null) return false;
                decodedImages[sourceNodeId] = image;
                owned = SKBitmap.FromImage(image);
                bitmap = owned;
                return true;
            }
            catch { return false; }
        }
        return false;
    }

    /// <summary>Drops a lazily decoded image (called when the
    /// view replaces the underlying resource).</summary>
    internal void DropImageCache(string nodeId)
    {
        if (decodedImages.Remove(nodeId, out var image)) image.Dispose();
    }

    private Entry? Of(string nodeId) => entries.TryGetValue(nodeId, out var entry) ? entry : null;

    /// <summary>Bumped by every call that changes entry pixels
    /// (not by state-only calls: a transform or clip without a
    /// draw leaves every pixel untouched). The retained-layer
    /// compositor keys canvas layers on it, so a canvas repaint
    /// happens exactly when its bitmap changed.</summary>
    public long MutationEpoch { get; private set; }

    /// <summary>The mutation epoch of one canvas entry, for
    /// per-canvas texture versioning (G4). Zero when the entry
    /// does not exist.</summary>
    public long EpochFor(string nodeId) => Of(nodeId)?.Epoch ?? 0;

    private void Touch(Entry entry)
    {
        MutationEpoch++;
        entry.Epoch++;
        // The cached snapshot freezes the bitmap's pixels at
        // creation (G4 evidence: a post-snapshot draw never reaches
        // it, so paints and texture uploads go stale). Drop it so
        // the next lookup snapshots the current bitmap. Safe for
        // in-flight paints: the image is ref-counted, and a painter
        // holding it keeps its pixels alive past our release.
        try { entry.Snapshot?.Dispose(); } catch { }
        entry.Snapshot = null;
    }

    private static SKColor ColorOf(CanvasColor color, double alpha) =>
        new(color.R, color.G, color.B, (byte)Math.Clamp(Math.Round(color.A * alpha), 0, 255));

    public void Save(string nodeId)
    {
        if (Of(nodeId) is { } entry) entry.Canvas.Save();
    }

    public void Restore(string nodeId)
    {
        if (Of(nodeId) is not { } entry) return;
        if (entry.Canvas.SaveCount > 1) entry.Canvas.Restore();
    }

    // Canvas [a b c d e f] maps to Skia (scaleX, skewX, transX,
    // skewY, scaleY, transY) = (a, c, e, b, d, f).
    private static SKMatrix MatrixOf(double a, double b, double c, double d, double e, double f) =>
        new() { ScaleX = (float)a, SkewX = (float)c, TransX = (float)e, SkewY = (float)b, ScaleY = (float)d, TransY = (float)f, Persp0 = 0, Persp1 = 0, Persp2 = 1 };

    public void SetTransform(string nodeId, double a, double b, double c, double d, double e, double f)
    {
        if (Of(nodeId) is not { } entry) return;
        entry.Transform = [a, b, c, d, e, f];
        entry.Canvas.SetMatrix(MatrixOf(a, b, c, d, e, f));
    }

    public void ClipPath(string nodeId, IReadOnlyList<CanvasPathOp> path, string fillRule)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPath = PathOf(path, fillRule, out _);
        entry.Canvas.Save();
        entry.Canvas.ClipPath(skPath, SKClipOperation.Intersect, antialias: true);
    }

    public void FillRect(string nodeId, double x, double y, double width, double height, CanvasFillPaint paint)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPaint = FillBrush(paint);
        if (skPaint is null) return;
        Touch(entry);
        entry.Canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)width, (float)height), skPaint);
    }

    public void StrokeRect(string nodeId, double x, double y, double width, double height, CanvasStrokePaint paint)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPaint = StrokeBrush(paint);
        if (skPaint is null) return;
        Touch(entry);
        entry.Canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)width, (float)height), skPaint);
    }

    public void ClearRect(string nodeId, double x, double y, double width, double height)
    {
        if (Of(nodeId) is not { } entry) return;
        using var paint = new SKPaint { BlendMode = SKBlendMode.Clear };
        Touch(entry);
        entry.Canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)width, (float)height), paint);
    }

    private static SKPath PathOf(IReadOnlyList<CanvasPathOp> ops, string fillRule, out bool hasPoint)
    {
        var path = new SKPath
        {
            FillType = string.Equals(fillRule, "evenodd", StringComparison.Ordinal) ? SKPathFillType.EvenOdd : SKPathFillType.Winding,
        };
        hasPoint = false;
        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case 'M': path.MoveTo((float)op.X, (float)op.Y); hasPoint = true; break;
                case 'L': path.LineTo((float)op.X, (float)op.Y); hasPoint = true; break;
                case 'Q': path.QuadTo((float)op.X, (float)op.Y, (float)op.X2, (float)op.Y2); hasPoint = true; break;
                case 'C': path.CubicTo((float)op.X, (float)op.Y, (float)op.X2, (float)op.Y2, (float)op.X3, (float)op.Y3); hasPoint = true; break;
                case 'R': path.AddRect(SKRect.Create((float)op.X, (float)op.Y, (float)op.X2, (float)op.Y2)); hasPoint = true; break;
                case 'Z': path.Close(); break;
                case 'A':
                    AddArcSegment(path, ref hasPoint, (float)op.X, (float)op.Y, (float)op.X2, (float)op.X2, 0,
                        (float)op.X3, (float)op.X4, op.Flag);
                    break;
                case 'O':
                    path.ArcTo(new SKPoint((float)op.X, (float)op.Y), new SKPoint((float)op.X2, (float)op.Y2), (float)op.X3);
                    hasPoint = true;
                    break;
                case 'E':
                    AddArcSegment(path, ref hasPoint, (float)op.X, (float)op.Y, (float)op.X2, (float)op.Y2, (float)op.X3,
                        (float)op.X4, (float)op.Y4, op.Flag);
                    break;
            }
        }
        return path;
    }

    // Records an arc/ellipse sweep: lines from the current point
    // to the sweep start (matching the spec's implicit lineto), a
    // full oval for a closed sweep, else the arc. Arcs always land
    // in a temp path appended with Extend: SKPath.AddArc starts a
    // fresh contour instead of joining the current one, which left
    // every multi-arc path (roundRect, partial ellipse sweeps) as
    // disconnected fragments. Rotated ellipses additionally go
    // through the temp path so the axis-aligned oval never
    // constrains them.
    private static void AddArcSegment(SKPath path, ref bool hasPoint,
        float cx, float cy, float rx, float ry, float rot, double start, double end, bool ccw)
    {
        if (rx <= 0 || ry <= 0)
        {
            if (hasPoint) path.LineTo(cx, cy);
            else { path.MoveTo(cx, cy); hasPoint = true; }
            return;
        }
        const double twoPi = Math.PI * 2;
        var sweep = end - start;
        if (!ccw) { while (sweep < 0) sweep += twoPi; }
        else { while (sweep > 0) sweep -= twoPi; }
        var startPt = EllipsePoint(cx, cy, rx, ry, rot, start);
        if (hasPoint) path.LineTo(startPt.X, startPt.Y);
        else { path.MoveTo(startPt.X, startPt.Y); hasPoint = true; }
        if (Math.Abs(sweep) < 1e-9)
        {
            using var oval = new SKPath();
            oval.AddOval(SKRect.Create(cx - rx, cy - ry, rx * 2, ry * 2));
            if (rot != 0) oval.Transform(SKMatrix.CreateRotationDegrees(rot * 180f / (float)Math.PI, cx, cy));
            path.AddPath(oval, SKPathAddMode.Append);
            return;
        }
        using var arc = new SKPath();
        arc.AddArc(SKRect.Create(cx - rx, cy - ry, rx * 2, ry * 2),
            (float)(start * 180 / Math.PI), (float)(sweep * 180 / Math.PI));
        if (rot != 0) arc.Transform(SKMatrix.CreateRotationDegrees(rot * 180f / (float)Math.PI, cx, cy));
        path.AddPath(arc, SKPathAddMode.Extend);
    }

    private static SKPoint EllipsePoint(float cx, float cy, float rx, float ry, float rot, double t)
    {
        var ct = Math.Cos(t); var st = Math.Sin(t);
        var cr = Math.Cos(rot); var sr = Math.Sin(rot);
        return new SKPoint(
            (float)(cx + rx * cr * ct - ry * sr * st),
            (float)(cy + rx * sr * ct + ry * cr * st));
    }

    public void FillPath(string nodeId, IReadOnlyList<CanvasPathOp> path, string fillRule, CanvasFillPaint paint)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPath = PathOf(path, fillRule, out _);
        using var skPaint = FillBrush(paint);
        if (skPaint is null) return;
        Touch(entry);
        entry.Canvas.DrawPath(skPath, skPaint);
    }

    public void StrokePath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasStrokePaint paint)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPath = PathOf(path, "nonzero", out _);
        using var skPaint = StrokeBrush(paint);
        if (skPaint is null) return;
        Touch(entry);
        entry.Canvas.DrawPath(skPath, skPaint);
    }

    public bool HitPath(string nodeId, IReadOnlyList<CanvasPathOp> path, string fillRule, double x, double y, bool stroke, CanvasStrokePaint strokePaint)
    {
        if (Of(nodeId) is not { } entry || !double.IsFinite(x) || !double.IsFinite(y)) return false;
        var t = entry.Transform;
        var det = t[0] * t[3] - t[1] * t[2];
        if (Math.Abs(det) < 1e-12) return false;
        var ux = (t[3] * (x - t[4]) - t[2] * (y - t[5])) / det;
        var uy = (-t[1] * (x - t[4]) + t[0] * (y - t[5])) / det;
        using var skPath = PathOf(path, fillRule, out _);
        if (!stroke) return skPath.Contains((float)ux, (float)uy);
        using var stroked = new SKPath();
        using var brush = StrokeBrush(strokePaint);
        if (brush is null) return false;
        brush.GetFillPath(skPath, stroked);
        return stroked.Contains((float)ux, (float)uy);
    }

    public void DrawImage(string nodeId, string sourceNodeId, double sx, double sy, double sw, double sh,
        double dx, double dy, double dw, double dh, int form, CanvasFillPaint paint, bool smoothing, string smoothingQuality)
    {
        if (Of(nodeId) is not { } entry) return;
        if (!SourceBitmap(sourceNodeId, out var bitmap, out var owned)) return;
        using var _ = owned;
        var intrinsicW = (double)bitmap.Width;
        var intrinsicH = (double)bitmap.Height;
        SKRect source;
        SKRect dest;
        if (form == 9) { source = NormRect(sx, sy, sw, sh); dest = NormRect(dx, dy, dw, dh); }
        else if (form == 5) { source = new SKRect(0, 0, bitmap.Width, bitmap.Height); dest = NormRect(dx, dy, dw, dh); }
        else { source = new SKRect(0, 0, bitmap.Width, bitmap.Height); dest = NormRect(dx, dy, intrinsicW, intrinsicH); }
        if (source.Width <= 0 || source.Height <= 0 || dest.Width <= 0 || dest.Height <= 0) return;
        // A source rectangle hanging off the image clips to the
        // image, and the destination clips in the same proportion.
        var requested = source;
        source.Intersect(new SKRect(0, 0, bitmap.Width, bitmap.Height));
        if (source.Width <= 0 || source.Height <= 0) return;
        var fx0 = (source.Left - requested.Left) / requested.Width;
        var fx1 = (source.Right - requested.Left) / requested.Width;
        var fy0 = (source.Top - requested.Top) / requested.Height;
        var fy1 = (source.Bottom - requested.Top) / requested.Height;
        dest = SKRect.Create(
            dest.Left + fx0 * dest.Width, dest.Top + fy0 * dest.Height,
            (fx1 - fx0) * dest.Width, (fy1 - fy0) * dest.Height);
        using var skPaint = FillBrush(paint);
        if (skPaint is null) return;
        // SKPaint.FilterQuality is the only sampling route in
        // SkiaSharp 3.119 (no paint-level SKSamplingOptions yet).
        skPaint.FilterQuality = !smoothing ? SKFilterQuality.None
            : string.Equals(smoothingQuality, "high", StringComparison.Ordinal) ? SKFilterQuality.High
            : string.Equals(smoothingQuality, "medium", StringComparison.Ordinal) ? SKFilterQuality.Medium
            : SKFilterQuality.Low;
        Touch(entry);
        entry.Canvas.DrawBitmap(bitmap, source, dest, skPaint);
    }

    private static SKRect NormRect(double x, double y, double w, double h)
    {
        if (w < 0) { x += w; w = -w; }
        if (h < 0) { y += h; h = -h; }
        return SKRect.Create((float)x, (float)y, (float)w, (float)h);
    }

    public void FillText(string nodeId, string text, double x, double y, double maxWidth, CanvasFillPaint paint,
        CanvasFont font, string align, string baseline, string direction)
    {
        if (Of(nodeId) is not { } entry || text.Length == 0) return;
        using var skPaint = FillBrush(paint);
        if (skPaint is null) return;
        Touch(entry);
        PaintText(entry.Canvas, skPaint, text, x, y, maxWidth, font, align, baseline, direction);
    }

    public void StrokeText(string nodeId, string text, double x, double y, double maxWidth, CanvasStrokePaint paint,
        CanvasFont font, string align, string baseline, string direction)
    {
        if (Of(nodeId) is not { } entry || text.Length == 0) return;
        using var skPaint = StrokeBrush(paint);
        if (skPaint is null) return;
        Touch(entry);
        PaintText(entry.Canvas, skPaint, text, x, y, maxWidth, font, align, baseline, direction);
    }

    private static void PaintText(SKCanvas canvas, SKPaint paint, string text, double x, double y, double maxWidth,
        CanvasFont font, string align, string baseline, string direction)
    {
        using var skFont = new SKFont(ResolveFont(font), (float)font.SizePx);
        var width = MeasureGlyphs(skFont, text, paint, out _);
        var ltr = !string.Equals(direction, "rtl", StringComparison.Ordinal);
        var anchor = align switch
        {
            "center" => -width / 2,
            "right" => ltr ? -width : 0,
            "left" => ltr ? 0 : -width,
            "end" => ltr ? -width : 0,
            _ => ltr ? 0 : -width,
        };
        var metrics = skFont.Metrics;
        // Baseline shifts are pilot-grade approximations from the
        // font metrics (alphabetic is the DrawText origin).
        double shift = baseline switch
        {
            "top" => -metrics.Ascent,
            "hanging" => metrics.CapHeight != 0 ? -metrics.CapHeight : metrics.Ascent * 0.85,
            "middle" => -(metrics.Ascent + metrics.Descent) / 2,
            "ideographic" or "bottom" => -metrics.Descent,
            _ => 0,
        };
        if (double.IsFinite(maxWidth) && width > maxWidth && width > 0) skFont.ScaleX = (float)(maxWidth / width);
        canvas.DrawText(text, (float)(x + anchor), (float)(y + shift), skFont, paint);
    }

    private static float MeasureGlyphs(SKFont font, string text, SKPaint paint, out SKRect bounds)
    {
        bounds = SKRect.Empty;
        if (text.Length == 0) return 0;
        // The string overloads are obsolete in 3.119, so measure
        // through glyphs like the house measurer does. GetGlyphs
        // fills the span without a count, so astral planes resolve
        // per rune into exactly one slot each.
        ushort[] glyphs;
        if (!HasSurrogate(text))
        {
            glyphs = new ushort[text.Length];
            font.GetGlyphs(text.AsSpan(), glyphs);
        }
        else
        {
            var list = new List<ushort>(text.Length);
            foreach (var rune in text.EnumerateRunes())
            {
                var slot = new ushort[1];
                font.GetGlyphs(rune.ToString().AsSpan(), slot);
                list.Add(slot[0]);
            }
            glyphs = [.. list];
        }
        return font.MeasureText(glyphs, out bounds, paint);
    }

    private static bool HasSurrogate(string text)
    {
        foreach (var c in text) if (char.IsSurrogate(c)) return true;
        return false;
    }

    private static SKTypeface ResolveFont(CanvasFont font)
    {
        var weight = font.Weight switch
        {
            "bold" or "bolder" or "700" or "800" or "900" => 700,
            "600" => 600, "500" => 500,
            "300" or "lighter" or "200" or "100" => 300,
            _ => 400,
        };
        var italic = font.Style is "italic" or "oblique";
        var list = font.Families.Length > 0 ? string.Join(", ", font.Families) : "sans-serif";
        try { return FontResolver.Resolve(list, weight, italic); }
        catch { return SKTypeface.Default; }
    }

    public CanvasTextMetrics MeasureText(string text, CanvasFont font)
    {
        using var skFont = new SKFont(ResolveFont(font), (float)font.SizePx);
        using var paint = new SKPaint { IsAntialias = true };
        if (text.Length == 0)
            return new CanvasTextMetrics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var width = MeasureGlyphs(skFont, text, paint, out var bounds);
        var metrics = skFont.Metrics;
        var ascent = -metrics.Ascent;
        var hanging = metrics.CapHeight != 0 ? -metrics.CapHeight : metrics.Ascent * 0.85;
        return new CanvasTextMetrics(
            width,
            -bounds.Left, bounds.Right, -bounds.Top, bounds.Bottom,
            ascent, metrics.Descent,
            ascent, metrics.Descent,
            hanging, 0, metrics.Descent);
    }

    public byte[]? GetPixels(string nodeId, int x, int y, int width, int height)
    {
        if (Of(nodeId) is not { } entry || width <= 0 || height <= 0) return width == 0 || height == 0 ? [] : null;
        var rgba = new byte[4 * width * height];
        var colors = entry.Bitmap.Pixels;
        var bw = entry.Bitmap.Width;
        var bh = entry.Bitmap.Height;
        for (var row = 0; row < height; row++)
            for (var col = 0; col < width; col++)
            {
                var px = x + col; var py = y + row;
                if (px < 0 || py < 0 || px >= bw || py >= bh) continue;
                var color = colors[py * bw + px];
                var at = 4 * (row * width + col);
                rgba[at] = color.Red;
                rgba[at + 1] = color.Green;
                rgba[at + 2] = color.Blue;
                rgba[at + 3] = color.Alpha;
            }
        return rgba;
    }

    public void PutPixels(string nodeId, byte[] rgba, int width, int height,
        double dx, double dy, double dirtyX, double dirtyY, double dirtyW, double dirtyH)
    {
        if (Of(nodeId) is not { } entry) return;
        if (width <= 0 || height <= 0 || rgba.Length != 4 * width * height) return;
        var ox = (int)Math.Truncate(dx);
        var oy = (int)Math.Truncate(dy);
        var rx = double.IsNaN(dirtyX) ? 0 : (int)Math.Truncate(dirtyX);
        var ry = double.IsNaN(dirtyY) ? 0 : (int)Math.Truncate(dirtyY);
        var rw = double.IsNaN(dirtyW) ? width : (int)Math.Truncate(dirtyW);
        var rh = double.IsNaN(dirtyH) ? height : (int)Math.Truncate(dirtyH);
        rx = Math.Clamp(rx, 0, width);
        ry = Math.Clamp(ry, 0, height);
        rw = Math.Clamp(rw, 0, width - rx);
        rh = Math.Clamp(rh, 0, height - ry);
        for (var row = 0; row < rh; row++)
            for (var col = 0; col < rw; col++)
            {
                var px = ox + rx + col; var py = oy + ry + row;
                if (px < 0 || py < 0 || px >= entry.Bitmap.Width || py >= entry.Bitmap.Height) continue;
                var at = 4 * ((ry + row) * width + rx + col);
                if (row == 0 && col == 0) Touch(entry);
                entry.Bitmap.SetPixel(px, py, new SKColor(rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]));
            }
    }

    public byte[]? ToPng(string nodeId)
    {
        if (Of(nodeId) is not { } entry) return null;
        using var image = SKImage.FromBitmap(entry.Bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>An image over the element's current bitmap, for
    /// the painter's lookup. Cached between draws and dropped by
    /// every Touch, so a snapshot never outlives the pixels it
    /// was taken from (a cached image freezes them).</summary>
    public SKImage? Snapshot(string nodeId) =>
        Of(nodeId) is { } entry ? entry.Snapshot ??= SKImage.FromBitmap(entry.Bitmap) : null;

    private SKPaint? FillBrush(CanvasFillPaint paint)
    {
        var brush = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            Color = SKColors.White,
            BlendMode = BlendOf(paint.Composite),
        };
        try
        {
            if (paint.Gradient is { } gradient)
            {
                brush.Shader = GradientShader(gradient, paint.Alpha);
                brush.Color = new SKColor(255, 255, 255, 255);
            }
            else if (paint.Pattern is { } pattern)
            {
                brush.Shader = PatternShader(pattern);
                brush.Color = SKColors.White.WithAlpha((byte)Math.Clamp(Math.Round(255 * paint.Alpha), 0, 255));
            }
            else brush.Color = ColorOf(paint.Color, paint.Alpha);
            if (brush.Shader is null && (paint.Gradient is not null || paint.Pattern is not null)) { brush.Dispose(); return null; }
            brush.ImageFilter = CombineFilters(ShadowFilter(paint.Shadow, paint.Alpha), CanvasCssFilter(paint.Filter));
            return brush;
        }
        catch
        {
            brush.Dispose();
            return null;
        }
    }

    private SKPaint? StrokeBrush(CanvasStrokePaint paint)
    {
        var brush = FillBrush(paint.Fill);
        if (brush is null) return null;
        brush.Style = SKPaintStyle.Stroke;
        brush.StrokeWidth = (float)Math.Max(0, paint.Width);
        brush.StrokeCap = paint.Cap switch
        {
            "round" => SKStrokeCap.Round,
            "square" => SKStrokeCap.Square,
            _ => SKStrokeCap.Butt,
        };
        brush.StrokeJoin = paint.Join switch
        {
            "round" => SKStrokeJoin.Round,
            "bevel" => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Miter,
        };
        brush.StrokeMiter = (float)Math.Max(0, paint.Miter);
        if (paint.Dash.Length > 0 && paint.Dash.Any(v => v > 0))
            brush.PathEffect = SKPathEffect.CreateDash(paint.Dash.Select(v => (float)Math.Max(0, v)).ToArray(), (float)paint.DashOffset);
        return brush;
    }

    private static SKShader? GradientShader(CanvasGradientPaint gradient, double alpha)
    {
        var stops = gradient.Stops;
        if (stops.Count == 0) return null;
        var colors = stops.Select(stop => ColorOf(stop.Color, alpha)).ToArray();
        var positions = stops.Select(stop => (float)stop.Offset).ToArray();
        if (gradient.IsConic)
            return SKShader.CreateSweepGradient(
                new SKPoint((float)gradient.X0, (float)gradient.Y0),
                colors, positions, SKShaderTileMode.Clamp,
                (float)(gradient.R0 * 180 / Math.PI), (float)(gradient.R0 * 180 / Math.PI + 360));
        if (gradient.IsRadial)
        {
            if (gradient.R0 == gradient.R1 && gradient.X0 == gradient.X1 && gradient.Y0 == gradient.Y1) return null;
            return SKShader.CreateTwoPointConicalGradient(
                new SKPoint((float)gradient.X0, (float)gradient.Y0), (float)gradient.R0,
                new SKPoint((float)gradient.X1, (float)gradient.Y1), (float)gradient.R1,
                colors, positions, SKShaderTileMode.Clamp);
        }
        if (gradient.X0 == gradient.X1 && gradient.Y0 == gradient.Y1) return null;
        return SKShader.CreateLinearGradient(
            new SKPoint((float)gradient.X0, (float)gradient.Y0),
            new SKPoint((float)gradient.X1, (float)gradient.Y1),
            colors, positions, SKShaderTileMode.Clamp);
    }

    private SKShader? PatternShader(CanvasPatternPaint pattern)
    {
        if (!SourceBitmap(pattern.SourceNodeId, out var bitmap, out var owned)) return null;
        using var _ = owned;
        using var image = SKImage.FromBitmap(bitmap);
        var (tmx, tmy) = pattern.Repetition switch
        {
            "repeat-x" => (SKShaderTileMode.Repeat, SKShaderTileMode.Decal),
            "repeat-y" => (SKShaderTileMode.Decal, SKShaderTileMode.Repeat),
            "no-repeat" => (SKShaderTileMode.Decal, SKShaderTileMode.Decal),
            _ => (SKShaderTileMode.Repeat, SKShaderTileMode.Repeat),
        };
        var shader = SKShader.CreateImage(image, tmx, tmy);
        if (pattern.Transform is { } m && m.Length == 6
            && !(m[0] == 1 && m[1] == 0 && m[2] == 0 && m[3] == 1 && m[4] == 0 && m[5] == 0))
            return shader.WithLocalMatrix(MatrixOf(m[0], m[1], m[2], m[3], m[4], m[5]));
        return shader;
    }

    private static SKImageFilter? ShadowFilter(CanvasShadow shadow, double alpha)
    {
        var color = ColorOf(shadow.Color, alpha);
        if (color.Alpha == 0 || (shadow.Blur <= 0 && shadow.OffsetX == 0 && shadow.OffsetY == 0)) return null;
        var sigma = (float)Math.Max(0, shadow.Blur) / 2;
        return SKImageFilter.CreateDropShadow((float)shadow.OffsetX, (float)shadow.OffsetY, sigma, sigma, color);
    }

    /// <summary>The canvas 2D `filter` string through the shared
    /// CSS-filter mapping (G5: the parse and the compose live on
    /// CssVisualEffects, never forked here). "none" (and any
    /// invalid chain, per the invalid-declaration rule) parses to
    /// null, so the brush keeps its historic pixels exactly.</summary>
    private static SKImageFilter? CanvasCssFilter(string? raw)
    {
        if (CssVisualEffects.ParseFilter(raw) is not { } fns) return null;
        try { return CssVisualEffects.ComposeImageFilters(fns); }
        catch { return null; }
    }

    /// <summary>Combines the drop-shadow with the CSS filter: the
    /// filter wraps the shadow (the whole drawing operation,
    /// shadow included, is filtered). Either side may be absent;
    /// the survivor transfers ownership to the caller.</summary>
    private static SKImageFilter? CombineFilters(SKImageFilter? shadow, SKImageFilter? css)
    {
        if (shadow is null) return css;
        if (css is null) return shadow;
        var combined = SKImageFilter.CreateCompose(css, shadow);
        if (!ReferenceEquals(combined, css) && !ReferenceEquals(combined, shadow))
        {
            try { css.Dispose(); } catch { }
            try { shadow.Dispose(); } catch { }
        }
        return combined;
    }

    private static SKBlendMode BlendOf(string composite) => composite switch
    {
        "source-in" => SKBlendMode.SrcIn,
        "source-out" => SKBlendMode.SrcOut,
        "source-atop" => SKBlendMode.SrcATop,
        "destination-over" => SKBlendMode.DstOver,
        "destination-in" => SKBlendMode.DstIn,
        "destination-out" => SKBlendMode.DstOut,
        "destination-atop" => SKBlendMode.DstATop,
        "lighter" => SKBlendMode.Plus,
        "copy" => SKBlendMode.Src,
        "xor" => SKBlendMode.Xor,
        "multiply" => SKBlendMode.Multiply,
        "screen" => SKBlendMode.Screen,
        "overlay" => SKBlendMode.Overlay,
        "darken" => SKBlendMode.Darken,
        "lighten" => SKBlendMode.Lighten,
        "color-dodge" => SKBlendMode.ColorDodge,
        "color-burn" => SKBlendMode.ColorBurn,
        "hard-light" => SKBlendMode.HardLight,
        "soft-light" => SKBlendMode.SoftLight,
        "difference" => SKBlendMode.Difference,
        "exclusion" => SKBlendMode.Exclusion,
        "hue" => SKBlendMode.Hue,
        "saturation" => SKBlendMode.Saturation,
        "color" => SKBlendMode.Color,
        "luminosity" => SKBlendMode.Luminosity,
        _ => SKBlendMode.SrcOver,
    };

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var entry in entries.Values)
        {
            entry.Snapshot?.Dispose();
            entry.Canvas.Dispose();
            entry.Bitmap.Dispose();
        }
        entries.Clear();
        foreach (var bitmap in pixels.Values) bitmap.Dispose();
        pixels.Clear();
        foreach (var image in decodedImages.Values) image.Dispose();
        decodedImages.Clear();
    }
}

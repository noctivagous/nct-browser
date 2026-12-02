using Nct.Browser.Core.Debug;
using Nct.Browser.Core.JavaScript;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// The page context's canvas backing stores (Canvas 2D pilot):
/// one bitmap per canvas element, drawn by the bindings through
/// ICanvasBridge and painted by the view through the ordinary
/// replaced-element image lookup. A store's size is fixed at
/// creation (the element's width/height attributes at the first
/// getContext) and capped at 4096px per side — past the cap no
/// store exists and the context is null. Stores die with their
/// page context.
/// </summary>
public sealed class CanvasStore : IDisposable
{
    private sealed class Entry
    {
        public required SKBitmap Bitmap;
        public required SKCanvas Canvas;
        public SKImage? Snapshot;
    }

    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private bool disposed;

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
        entries[nodeId] = new Entry { Bitmap = bitmap, Canvas = new SKCanvas(bitmap) };
        return true;
    }

    private Entry? Of(string nodeId) => entries.TryGetValue(nodeId, out var entry) ? entry : null;

    private static SKColor ColorOf(CanvasColor color) => new(color.R, color.G, color.B, color.A);

    public void FillRect(string nodeId, double x, double y, double width, double height, CanvasColor color)
    {
        if (Of(nodeId) is not { } entry) return;
        using var paint = new SKPaint { Color = ColorOf(color), Style = SKPaintStyle.Fill };
        entry.Canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)width, (float)height), paint);
    }

    public void StrokeRect(string nodeId, double x, double y, double width, double height, CanvasColor color, double lineWidth)
    {
        if (Of(nodeId) is not { } entry) return;
        using var paint = new SKPaint { Color = ColorOf(color), Style = SKPaintStyle.Stroke, StrokeWidth = (float)lineWidth };
        entry.Canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)width, (float)height), paint);
    }

    public void ClearRect(string nodeId, double x, double y, double width, double height)
    {
        if (Of(nodeId) is not { } entry) return;
        using var paint = new SKPaint { BlendMode = SKBlendMode.Clear };
        entry.Canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)width, (float)height), paint);
    }

    private static SKPath PathOf(IReadOnlyList<CanvasPathOp> ops)
    {
        var path = new SKPath();
        foreach (var op in ops)
        {
            switch (op.Kind)
            {
                case 'M': path.MoveTo((float)op.X, (float)op.Y); break;
                case 'L': path.LineTo((float)op.X, (float)op.Y); break;
                case 'Z': path.Close(); break;
            }
        }
        return path;
    }

    public void FillPath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasColor color)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPath = PathOf(path);
        using var paint = new SKPaint { Color = ColorOf(color), Style = SKPaintStyle.Fill, IsAntialias = true };
        entry.Canvas.DrawPath(skPath, paint);
    }

    public void StrokePath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasColor color, double lineWidth)
    {
        if (Of(nodeId) is not { } entry) return;
        using var skPath = PathOf(path);
        using var paint = new SKPaint { Color = ColorOf(color), Style = SKPaintStyle.Stroke, StrokeWidth = (float)lineWidth, IsAntialias = true };
        entry.Canvas.DrawPath(skPath, paint);
    }

    public byte[]? ToPng(string nodeId)
    {
        if (Of(nodeId) is not { } entry) return null;
        using var image = SKImage.FromBitmap(entry.Bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>An image over the element's live bitmap, for the
    /// painter's lookup (draws after the snapshot still show,
    /// since the image reads the bitmap's pixels).</summary>
    public SKImage? Snapshot(string nodeId) =>
        Of(nodeId) is { } entry ? entry.Snapshot ??= SKImage.FromBitmap(entry.Bitmap) : null;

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
    }
}

/// <summary>The bindings' path to the context's canvas stores.</summary>
internal sealed class CanvasBridge(PageContext context) : ICanvasBridge
{
    public bool EnsureStore(string nodeId, int width, int height) => context.CanvasStore.EnsureStore(nodeId, width, height);
    public void FillRect(string nodeId, double x, double y, double width, double height, CanvasColor color) => context.CanvasStore.FillRect(nodeId, x, y, width, height, color);
    public void StrokeRect(string nodeId, double x, double y, double width, double height, CanvasColor color, double lineWidth) => context.CanvasStore.StrokeRect(nodeId, x, y, width, height, color, lineWidth);
    public void ClearRect(string nodeId, double x, double y, double width, double height) => context.CanvasStore.ClearRect(nodeId, x, y, width, height);
    public void FillPath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasColor color) => context.CanvasStore.FillPath(nodeId, path, color);
    public void StrokePath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasColor color, double lineWidth) => context.CanvasStore.StrokePath(nodeId, path, color, lineWidth);
    public byte[]? ToPng(string nodeId) => context.CanvasStore.ToPng(nodeId);
}

namespace Nct.Browser.Core.JavaScript;

/// <summary>One canvas path operation, in the context's user space.
/// Kinds: M (move), L (line), Q (quadratic: X,Y control, X2,Y2 end),
/// C (cubic: X,Y X2,Y2 controls, X3,Y3 end), R (rect: X,Y origin,
/// X2,Y2 size), Z (close), A (arc: X,Y center, X2 radius, X3 start
/// angle, X4 end angle, Flag counterclockwise), O (arcTo: X,Y first
/// control, X2,Y2 second control, X3 radius), E (ellipse: X,Y center,
/// X2,Y2 radii, X3 rotation, X4 start angle, Y4 end angle, Flag
/// counterclockwise). Angles are radians, like the spec.</summary>
public readonly record struct CanvasPathOp(
    char Kind,
    double X, double Y,
    double X2 = 0, double Y2 = 0,
    double X3 = 0, double Y3 = 0,
    double X4 = 0, double Y4 = 0,
    double X5 = 0, bool Flag = false)
{
    /// <summary>An arc op: center, radius, start/end angles.</summary>
    public static CanvasPathOp Arc(double x, double y, double r, double start, double end, bool ccw) =>
        new('A', x, y, X2: r, X3: start, X4: end, Flag: ccw);

    /// <summary>An ellipse op: center, radii, rotation, angles.</summary>
    public static CanvasPathOp Ellipse(double x, double y, double rx, double ry, double rot, double start, double end, bool ccw) =>
        new('E', x, y, X2: rx, Y2: ry, X3: rot, X4: start, Y4: end, Flag: ccw);
}

/// <summary>An RGBA color for canvas drawing, parsed by the
/// bindings from the CSS color text (or carried inside gradient
/// stops). Alpha is NOT premultiplied with globalAlpha here; the
/// adapter folds the paint's Alpha at draw time.</summary>
public readonly record struct CanvasColor(byte R, byte G, byte B, byte A);

/// <summary>A canvas shadow: offsets and blur in user-space units
/// with an unfolded color; the paint's Alpha folds in.</summary>
public readonly record struct CanvasShadow(double OffsetX, double OffsetY, double Blur, CanvasColor Color);

/// <summary>A resolved canvas gradient: linear (X0,Y0 to X1,Y1),
/// radial (plus R0,R1), or conic (X0,Y0 center, R0 start angle).
/// Owned and mutated by the bindings; passed by value per draw.</summary>
public sealed class CanvasGradientPaint
{
    public bool IsRadial;
    public bool IsConic;
    public double X0, Y0, X1, Y1, R0, R1;
    public List<(double Offset, CanvasColor Color)> Stops = new();
}

/// <summary>A resolved canvas pattern: the source node (a canvas
/// element's store or an image registered under its node id) plus
/// a validated repetition ("repeat", "repeat-x", "repeat-y" or
/// "no-repeat"). Owned by the bindings.</summary>
public sealed class CanvasPatternPaint
{
    public string SourceNodeId = "";
    public string Repetition = "repeat";
    /// <summary>Optional DOMMatrix2DInit [a b c d e f] from
    /// setTransform; null means identity.</summary>
    public double[]? Transform;
}

/// <summary>How a fill (or text fill, or image draw) resolves:
/// exactly one of Color, Gradient, Pattern is live. Composite is a
/// validated spec globalCompositeOperation string. Shadow.Blur 0
/// with a transparent color means no shadow. Filter is the canvas
/// 2D `filter` string ("none" for no filter), applied via the
/// shared CSS-filter mapping in the store (G5).</summary>
public readonly record struct CanvasFillPaint(
    CanvasColor Color,
    CanvasGradientPaint? Gradient,
    CanvasPatternPaint? Pattern,
    double Alpha,
    string Composite,
    CanvasShadow Shadow,
    string Filter);

/// <summary>A stroke: the shared fill resolution plus line shape.
/// Dash is empty for a solid line.</summary>
public readonly record struct CanvasStrokePaint(
    CanvasFillPaint Fill,
    double Width,
    string Cap,
    string Join,
    double Miter,
    double[] Dash,
    double DashOffset);

/// <summary>A parsed canvas font: size in CSS px plus the family
/// list in preference order. Weight/style affect typeface choice
/// in the adapter.</summary>
public readonly record struct CanvasFont(double SizePx, string[] Families, string Weight, string Style);

/// <summary>Neutral text metrics, CSS px, measured for the given
/// font by the adapter.</summary>
public readonly record struct CanvasTextMetrics(
    double Width,
    double ActualBoundingBoxLeft, double ActualBoundingBoxRight,
    double ActualBoundingBoxTop, double ActualBoundingBoxBottom,
    double FontBoundingBoxAscent, double FontBoundingBoxDescent,
    double EmHeightAscent, double EmHeightDescent,
    double HangingBaseline, double AlphabeticBaseline, double IdeographicBaseline);

/// <summary>
/// The host side of Canvas 2D: the page view owns each canvas
/// element's backing store in the rendering layer, and the
/// bindings forward drawing commands here, so the scripting core
/// never touches a raster type. Every member is renderer-neutral
/// (doubles, strings, the records above, PNG/RGBA bytes); all
/// Skia mapping lives in the single adapter. Coordinates are CSS
/// pixels in the canvas's own space unless a transform applies.
/// The adapter mirrors the bindings' save/restore stack and
/// current transform on its own canvas, driven by Save, Restore,
/// SetTransform and ClipPath. The store's size is fixed when the
/// context is created; the host enforces its backing-store limits
/// in EnsureStore.
/// </summary>
public interface ICanvasBridge
{
    /// <summary>Creates the element's backing store at the given
    /// size; false when it exceeds the host's limits (the caller
    /// then surfaces a null context).</summary>
    bool EnsureStore(string nodeId, int width, int height);
    /// <summary>Clears the bitmap and drops the adapter's mirrored
    /// state stack (backs reset()).</summary>
    void ResetCanvas(string nodeId);
    /// <summary>Registers RGBA pixels under a synthetic handle id
    /// (for ImageBitmap/ImageData sources); empty on failure.</summary>
    string RegisterPixels(byte[] rgba, int width, int height);
    /// <summary>Intrinsic size of a canvas store, a registered
    /// image, or a pixel handle; false when unknown.</summary>
    bool TryGetImageSize(string sourceNodeId, out int width, out int height);
    /// <summary>RGBA pixels of a source (store, registered image,
    /// or pixel handle); false when unknown.</summary>
    bool TryGetSourcePixels(string sourceNodeId, out byte[] rgba, out int width, out int height);
    void Save(string nodeId);
    void Restore(string nodeId);
    void SetTransform(string nodeId, double a, double b, double c, double d, double e, double f);
    void ClipPath(string nodeId, IReadOnlyList<CanvasPathOp> path, string fillRule);
    void FillRect(string nodeId, double x, double y, double width, double height, CanvasFillPaint paint);
    void StrokeRect(string nodeId, double x, double y, double width, double height, CanvasStrokePaint paint);
    void ClearRect(string nodeId, double x, double y, double width, double height);
    void FillPath(string nodeId, IReadOnlyList<CanvasPathOp> path, string fillRule, CanvasFillPaint paint);
    void StrokePath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasStrokePaint paint);
    /// <summary>Point hit test in user space against the path
    /// (fill rule or stroked outline).</summary>
    bool HitPath(string nodeId, IReadOnlyList<CanvasPathOp> path, string fillRule, double x, double y, bool stroke, CanvasStrokePaint strokePaint);
    /// <summary>Draws a canvas store or registered image. Form is
    /// 3 (dx,dy), 5 (plus dw,dh) or 9 (full source/dest rects).</summary>
    void DrawImage(string nodeId, string sourceNodeId, double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh, int form, CanvasFillPaint paint, bool smoothing, string smoothingQuality);
    void FillText(string nodeId, string text, double x, double y, double maxWidth, CanvasFillPaint paint, CanvasFont font, string align, string baseline, string direction);
    void StrokeText(string nodeId, string text, double x, double y, double maxWidth, CanvasStrokePaint paint, CanvasFont font, string align, string baseline, string direction);
    CanvasTextMetrics MeasureText(string text, CanvasFont font);
    /// <summary>Reads back RGBA bytes for getImageData, clipped to
    /// the store; null when the element has no store.</summary>
    byte[]? GetPixels(string nodeId, int x, int y, int width, int height);
    /// <summary>Writes RGBA bytes for putImageData (never scaled,
    /// never transformed); dirtyNaN means the whole image.</summary>
    void PutPixels(string nodeId, byte[] rgba, int width, int height, double dx, double dy, double dirtyX, double dirtyY, double dirtyW, double dirtyH);
    /// <summary>The backing store encoded as PNG bytes, or null
    /// when the element has no store.</summary>
    byte[]? ToPng(string nodeId);
}

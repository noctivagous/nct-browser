namespace Nct.Browser.Core.JavaScript;

/// <summary>One canvas path operation: M (move), L (line), Z (close).</summary>
public readonly record struct CanvasPathOp(char Kind, double X, double Y, double X2 = 0, double Y2 = 0, double X3 = 0, double Y3 = 0);

/// <summary>An RGBA color for canvas drawing, parsed by the
/// bindings from the CSS color text.</summary>
public readonly record struct CanvasColor(byte R, byte G, byte B, byte A);

/// <summary>
/// The host side of Canvas 2D (pilot): the page view owns each
/// canvas element's backing store in the rendering layer, and the
/// bindings forward drawing commands here, so the scripting core
/// never touches a raster type. Coordinates are CSS pixels in the
/// canvas's own space. The store's size is fixed when the context
/// is created; the host enforces its backing-store limits in
/// EnsureStore.
/// </summary>
public interface ICanvasBridge
{
    /// <summary>Creates the element's backing store at the given
    /// size; false when it exceeds the host's limits (the caller
    /// then surfaces a null context).</summary>
    bool EnsureStore(string nodeId, int width, int height);
    void FillRect(string nodeId, double x, double y, double width, double height, CanvasColor color);
    void StrokeRect(string nodeId, double x, double y, double width, double height, CanvasColor color, double lineWidth);
    void ClearRect(string nodeId, double x, double y, double width, double height);
    void FillPath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasColor color);
    void StrokePath(string nodeId, IReadOnlyList<CanvasPathOp> path, CanvasColor color, double lineWidth);
    /// <summary>The backing store encoded as PNG bytes, or null
    /// when the element has no store.</summary>
    byte[]? ToPng(string nodeId);
}

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nct.Layout.Browser;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{

    // ---- Canvas 2D (pilot slice, P7) --------------------------------

    private CanvasState? GetOrCreateCanvasState(BrowserDocument.Node node)
    {
        if (canvas is null) return null;
        if (canvasStates.TryGetValue(node.Id, out var existing)) return existing;
        var width = 300;
        var height = 150;
        if (node.GetAttribute("width") is { } w && int.TryParse(w, out var wv) && wv >= 0) width = wv;
        if (node.GetAttribute("height") is { } h && int.TryParse(h, out var hv) && hv >= 0) height = hv;
        if (!canvas.EnsureStore(node.Id, width, height)) return null;
        var state = new CanvasState { Node = node, StoreWidth = width, StoreHeight = height };
        canvasStates[node.Id] = state;
        return state;
    }

    private static IntPtr CallCanvasGetContext(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !string.Equals(target.Node.Name, "canvas", StringComparison.OrdinalIgnoreCase)) return JSValueMakeUndefined(ctx);
        var kind = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : null;
        if (string.Equals(kind, "webgl", StringComparison.Ordinal) || string.Equals(kind, "experimental-webgl", StringComparison.Ordinal))
            return target.Bindings.GetOrCreateWebGlContext(ctx, target.Node, count >= 2 ? ReadArg(arguments, 1) : IntPtr.Zero, ref exception);
        if (string.Equals(kind, "webgl2", StringComparison.Ordinal) || string.Equals(kind, "experimental-webgl2", StringComparison.Ordinal))
            return target.Bindings.GetOrCreateWebGlContext(ctx, target.Node, count >= 2 ? ReadArg(arguments, 1) : IntPtr.Zero, ref exception, 3);
        if (!string.Equals(kind, "2d", StringComparison.Ordinal)) return JSValueMakeNull(ctx);
        // A canvas that already holds a WebGL context cannot provide 2d.
        if (target.Bindings.webGlStates.ContainsKey(target.Node.Id)) return JSValueMakeNull(ctx);
        var state = target.Bindings.GetOrCreateCanvasState(target.Node);
        if (state is null) return JSValueMakeNull(ctx);
        return state.ContextObject != IntPtr.Zero ? state.ContextObject : state.ContextObject = target.Bindings.BuildCanvasContext(state);
    }

    private static IntPtr CallCanvasToDataUrl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !string.Equals(target.Node.Name, "canvas", StringComparison.OrdinalIgnoreCase)) return JSValueMakeUndefined(ctx);
        var state = target.Bindings.GetOrCreateCanvasState(target.Node);
        if (state is null || target.Bindings.canvas is not { } bridge) return JSValueMakeUndefined(ctx);
        return bridge.ToPng(target.Node.Id) is { } png
            ? MakeString(ctx, "data:image/png;base64," + Convert.ToBase64String(png))
            : JSValueMakeUndefined(ctx);
    }

    // toBlob (A9 port of the yt1 canvas remainder): the store encoded
    // as PNG — the bridge's only encoding — wrapped as a Blob and
    // delivered to the callback as a task, never synchronously. A
    // non-function callback throws TypeError. When the store cannot
    // be created at all this answers undefined (the toDataURL
    // contract); a created-but-unreadable store still calls back,
    // with an empty Blob. The type/quality arguments are accepted
    // and ignored (PNG is the only encoding).
    private static IntPtr CallCanvasToBlob(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !string.Equals(target.Node.Name, "canvas", StringComparison.OrdinalIgnoreCase)) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        var callback = count >= 1 ? ReadArg(arguments, 0) : IntPtr.Zero;
        if (!IsFunctionValue(ctx, callback))
        {
            exception = bindings.MakeNamedError("TypeError", "toBlob requires a function callback as its first argument.");
            return JSValueMakeUndefined(ctx);
        }
        var state = bindings.GetOrCreateCanvasState(target.Node);
        if (state is null || bindings.canvas is not { } bridge) return JSValueMakeUndefined(ctx);
        var blob = bindings.MakeBlobJsObject(bridge.ToPng(target.Node.Id) ?? [], "image/png");
        JSValueProtect(ctx, callback);
        bindings.scheduler.Post(() =>
        {
            try
            {
                if (bindings.disposed) return;
                var argv = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    Marshal.WriteIntPtr(argv, blob);
                    JSObjectCallAsFunction(bindings.context, callback, JSValueMakeUndefined(bindings.context), 1, argv, out var ex);
                    if (ex != IntPtr.Zero) bindings.scheduler.Errors.Add($"canvas toBlob: {ToManagedString(bindings.context, ex)}");
                }
                finally { Marshal.FreeHGlobal(argv); JSValueUnprotect(bindings.context, callback); }
            }
            catch { JSValueUnprotect(bindings.context, callback); }
        });
        return JSValueMakeUndefined(ctx);
    }

    // isContextLost (A9 port of the yt1 canvas remainder): the 2D
    // context is never lost — there is no GPU backing to lose — so
    // this always answers false.
    private IntPtr CanvasIsContextLost(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasState) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, false);
    }

    private IntPtr BuildCanvasContext(CanvasState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        SetProp(obj, "canvas", WrapNode(state.Node));
        SetProp(obj, "fillRect", MakeHostFunction("canvasFillRect", state));
        SetProp(obj, "strokeRect", MakeHostFunction("canvasStrokeRect", state));
        SetProp(obj, "clearRect", MakeHostFunction("canvasClearRect", state));
        SetProp(obj, "beginPath", MakeHostFunction("canvasBeginPath", state));
        SetProp(obj, "moveTo", MakeHostFunction("canvasMoveTo", state));
        SetProp(obj, "lineTo", MakeHostFunction("canvasLineTo", state));
        SetProp(obj, "quadraticCurveTo", MakeHostFunction("canvasQuadraticCurveTo", state));
        SetProp(obj, "bezierCurveTo", MakeHostFunction("canvasBezierCurveTo", state));
        SetProp(obj, "arc", MakeHostFunction("canvasArc", state));
        SetProp(obj, "arcTo", MakeHostFunction("canvasArcTo", state));
        SetProp(obj, "ellipse", MakeHostFunction("canvasEllipse", state));
        SetProp(obj, "rect", MakeHostFunction("canvasRect", state));
        SetProp(obj, "roundRect", MakeHostFunction("canvasRoundRect", state));
        SetProp(obj, "closePath", MakeHostFunction("canvasClosePath", state));
        SetProp(obj, "save", MakeHostFunction("canvasSave", state));
        SetProp(obj, "restore", MakeHostFunction("canvasRestore", state));
        SetProp(obj, "fill", MakeHostFunction("canvasFill", state));
        SetProp(obj, "stroke", MakeHostFunction("canvasStroke", state));
        SetProp(obj, "clip", MakeHostFunction("canvasClip", state));
        SetProp(obj, "reset", MakeHostFunction("canvasReset", state));
        SetProp(obj, "isPointInPath", MakeHostFunction("canvasIsPointInPath", state));
        SetProp(obj, "isPointInStroke", MakeHostFunction("canvasIsPointInStroke", state));
        SetProp(obj, "setTransform", MakeHostFunction("canvasSetTransform", state));
        SetProp(obj, "resetTransform", MakeHostFunction("canvasResetTransform", state));
        SetProp(obj, "getTransform", MakeHostFunction("canvasGetTransform", state));
        SetProp(obj, "translate", MakeHostFunction("canvasTranslate", state));
        SetProp(obj, "scale", MakeHostFunction("canvasScale", state));
        SetProp(obj, "rotate", MakeHostFunction("canvasRotate", state));
        SetProp(obj, "transform", MakeHostFunction("canvasTransform", state));
        SetProp(obj, "setLineDash", MakeHostFunction("canvasSetLineDash", state));
        SetProp(obj, "getLineDash", MakeHostFunction("canvasGetLineDash", state));
        SetProp(obj, "createLinearGradient", MakeHostFunction("canvasCreateLinearGradient", state));
        SetProp(obj, "createRadialGradient", MakeHostFunction("canvasCreateRadialGradient", state));
        SetProp(obj, "createConicGradient", MakeHostFunction("canvasCreateConicGradient", state));
        SetProp(obj, "createPattern", MakeHostFunction("canvasCreatePattern", state));
        SetProp(obj, "createImageData", MakeHostFunction("canvasCreateImageData", state));
        SetProp(obj, "getImageData", MakeHostFunction("canvasGetImageData", state));
        SetProp(obj, "putImageData", MakeHostFunction("canvasPutImageData", state));
        SetProp(obj, "getContextAttributes", MakeHostFunction("canvasGetContextAttributes", state));
        SetProp(obj, "isContextLost", MakeHostFunction("canvasIsContextLost", state));
        SetProp(obj, "drawImage", MakeHostFunction("canvasDrawImage", state));
        SetProp(obj, "fillText", MakeHostFunction("canvasFillText", state));
        SetProp(obj, "strokeText", MakeHostFunction("canvasStrokeText", state));
        SetProp(obj, "measureText", MakeHostFunction("canvasMeasureText", state));
        InstallCanvasStyleAccessor(obj, state, "fillStyle");
        InstallCanvasStyleAccessor(obj, state, "strokeStyle");
        InstallCanvasStyleAccessor(obj, state, "lineWidth");
        InstallCanvasStyleAccessor(obj, state, "lineCap");
        InstallCanvasStyleAccessor(obj, state, "lineJoin");
        InstallCanvasStyleAccessor(obj, state, "miterLimit");
        InstallCanvasStyleAccessor(obj, state, "lineDashOffset");
        InstallCanvasStyleAccessor(obj, state, "globalAlpha");
        InstallCanvasStyleAccessor(obj, state, "globalCompositeOperation");
        InstallCanvasStyleAccessor(obj, state, "shadowColor");
        InstallCanvasStyleAccessor(obj, state, "shadowBlur");
        InstallCanvasStyleAccessor(obj, state, "shadowOffsetX");
        InstallCanvasStyleAccessor(obj, state, "shadowOffsetY");
        InstallCanvasStyleAccessor(obj, state, "font");
        InstallCanvasStyleAccessor(obj, state, "textAlign");
        InstallCanvasStyleAccessor(obj, state, "textBaseline");
        InstallCanvasStyleAccessor(obj, state, "direction");
        InstallCanvasStyleAccessor(obj, state, "imageSmoothingEnabled");
        InstallCanvasStyleAccessor(obj, state, "imageSmoothingQuality");
        InstallCanvasStyleAccessor(obj, state, "filter");
        return obj;
    }

    // Path2D instances carry their own op list plus the full
    // CanvasPath method set; contexts accept them in fill, stroke,
    // clip and the hit-test methods.
    private IntPtr BuildPath2DObject(CanvasPath2DState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        state.Wrapper = obj;
        canvasPath2Ds[obj] = state;
        SetProp(obj, "moveTo", MakeHostFunction("canvasP2DMoveTo", state));
        SetProp(obj, "lineTo", MakeHostFunction("canvasP2DLineTo", state));
        SetProp(obj, "quadraticCurveTo", MakeHostFunction("canvasP2DQuadraticCurveTo", state));
        SetProp(obj, "bezierCurveTo", MakeHostFunction("canvasP2DBezierCurveTo", state));
        SetProp(obj, "arc", MakeHostFunction("canvasP2DArc", state));
        SetProp(obj, "arcTo", MakeHostFunction("canvasP2DArcTo", state));
        SetProp(obj, "ellipse", MakeHostFunction("canvasP2DEllipse", state));
        SetProp(obj, "rect", MakeHostFunction("canvasP2DRect", state));
        SetProp(obj, "roundRect", MakeHostFunction("canvasP2DRoundRect", state));
        SetProp(obj, "closePath", MakeHostFunction("canvasP2DClosePath", state));
        SetProp(obj, "addPath", MakeHostFunction("canvasP2DAddPath", state));
        return obj;
    }

    private CanvasPath2DState? Path2DOf(IntPtr value) =>
        value != IntPtr.Zero && canvasPath2Ds.TryGetValue(value, out var s) ? s : null;

    private CanvasGradientState? GradientOf(IntPtr value) =>
        value != IntPtr.Zero && canvasGradients.TryGetValue(value, out var s) ? s : null;

    private CanvasPatternState? PatternOf(IntPtr value) =>
        value != IntPtr.Zero && canvasPatterns.TryGetValue(value, out var s) ? s : null;

    private CanvasImageDataState? ImageDataOf(IntPtr value) =>
        value != IntPtr.Zero && canvasImageDatas.TryGetValue(value, out var s) ? s : null;

    private CanvasBitmapState? BitmapOf(IntPtr value) =>
        value != IntPtr.Zero && canvasBitmaps.TryGetValue(value, out var s) ? s : null;

    private void InstallCanvasStyleAccessor(IntPtr obj, CanvasState state, string property)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("canvasStyleGet", new CanvasStyleHook(state, property)));
        SetProp(descriptor, "set", MakeHostFunction("canvasStyleSet", new CanvasStyleHook(state, property)));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, obj);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, property));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private static double CanvasNum(IntPtr ctx, IntPtr[] args, int index) =>
        args.Length > index ? JSValueToNumber(ctx, args[index], out _) : 0;

    private static CanvasColor CanvasParseColorOr(CanvasPaintSlot slot, CanvasColor fallback)
    {
        if (slot.Gradient is not null || slot.Pattern is not null) return fallback;
        return slot.Color;
    }

    private static CanvasFillPaint CanvasFillOf(CanvasState s) => new(
        CanvasParseColorOr(s.Fill, new(0, 0, 0, 255)),
        s.Fill.Gradient?.Paint, s.Fill.Pattern?.Paint,
        s.GlobalAlpha, s.Composite,
        new(s.ShadowX, s.ShadowY, s.ShadowBlur, s.ShadowColor),
        s.Filter);

    private static CanvasStrokePaint CanvasStrokeOf(CanvasState s) => new(
        CanvasFillOf(s),
        s.LineWidth, s.LineCap, s.LineJoin, s.MiterLimit,
        s.LineDash.ToArray(), s.LineDashOffset);

    private IntPtr CanvasRect(IntPtr ctx, HostFunction host, IntPtr[] args, bool stroke)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        var w = CanvasNum(ctx, args, 2); var h = CanvasNum(ctx, args, 3);
        if (stroke) canvas.StrokeRect(s.Node.Id, x, y, w, h, CanvasStrokeOf(s));
        else canvas.FillRect(s.Node.Id, x, y, w, h, CanvasFillOf(s));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasClearRect(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        canvas.ClearRect(s.Node.Id, CanvasNum(ctx, args, 0), CanvasNum(ctx, args, 1), CanvasNum(ctx, args, 2), CanvasNum(ctx, args, 3));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasBeginPath(IntPtr ctx, HostFunction host)
    {
        if (host.State is CanvasState s) s.PathOps.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasPathTo(IntPtr ctx, HostFunction host, IntPtr[] args, bool move)
    {
        if (host.State is not CanvasState s || args.Length < 2) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return JSValueMakeUndefined(ctx);
        s.PathOps.Add(new(move ? 'M' : 'L', x, y));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasClosePath(IntPtr ctx, HostFunction host)
    {
        if (host.State is CanvasState s) s.PathOps.Add(new('Z', 0, 0));
        return JSValueMakeUndefined(ctx);
    }

    // An arc-like op on an empty op list first moves to the arc's
    // start point, matching the spec (an empty path gains the start
    // as its first subpath point).
    private static void CanvasEnsureArcStart(List<CanvasPathOp> ops, double sx, double sy)
    {
        if (ops.Count == 0) ops.Add(new('M', sx, sy));
    }

    private IntPtr CanvasArc(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 5) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        var r = CanvasNum(ctx, args, 2); var start = CanvasNum(ctx, args, 3); var end = CanvasNum(ctx, args, 4);
        var ccw = args.Length > 5 && JSValueToBoolean(ctx, args[5]);
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(r) || !double.IsFinite(start) || !double.IsFinite(end))
            return JSValueMakeUndefined(ctx);
        if (!CanvasRecordArc(s.PathOps, x, y, r, start, end, ccw, out var error))
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", error!);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasArcTo(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 5) return JSValueMakeUndefined(ctx);
        var x1 = CanvasNum(ctx, args, 0); var y1 = CanvasNum(ctx, args, 1);
        var x2 = CanvasNum(ctx, args, 2); var y2 = CanvasNum(ctx, args, 3);
        var r = CanvasNum(ctx, args, 4);
        if (!double.IsFinite(x1) || !double.IsFinite(y1) || !double.IsFinite(x2) || !double.IsFinite(y2) || !double.IsFinite(r))
            return JSValueMakeUndefined(ctx);
        if (r < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "arcTo: radius is negative.");
            return JSValueMakeUndefined(ctx);
        }
        CanvasEnsureArcStart(s.PathOps, x1, y1);
        s.PathOps.Add(new('O', x1, y1, x2, y2, r));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasEllipse(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 7) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        var rx = CanvasNum(ctx, args, 2); var ry = CanvasNum(ctx, args, 3);
        var rot = CanvasNum(ctx, args, 4); var start = CanvasNum(ctx, args, 5); var end = CanvasNum(ctx, args, 6);
        var ccw = args.Length > 7 && JSValueToBoolean(ctx, args[7]);
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(rx) || !double.IsFinite(ry)
            || !double.IsFinite(rot) || !double.IsFinite(start) || !double.IsFinite(end))
            return JSValueMakeUndefined(ctx);
        if (rx < 0 || ry < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "ellipse: radius is negative.");
            return JSValueMakeUndefined(ctx);
        }
        CanvasEnsureArcStart(s.PathOps,
            x + rx * Math.Cos(rot) * Math.Cos(start) - ry * Math.Sin(rot) * Math.Sin(start),
            y + rx * Math.Sin(rot) * Math.Cos(start) + ry * Math.Cos(rot) * Math.Sin(start));
        s.PathOps.Add(CanvasPathOp.Ellipse(x, y, rx, ry, rot, start, end, ccw));
        return JSValueMakeUndefined(ctx);
    }

    // roundRect records as move/line/arc ops. The radii resolve to
    // four (rx, ry) corner pairs; a negative radius or an empty or
    // overlong list throws RangeError, while a non-finite box arg
    // or radius ignores the call.
    private IntPtr CanvasRoundRect(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 4) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        var w = CanvasNum(ctx, args, 2); var h = CanvasNum(ctx, args, 3);
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h))
            return JSValueMakeUndefined(ctx);
        (double X, double Y)[]? radii;
        try { radii = CanvasRoundRadii(ctx, args.Length > 4 ? args[4] : IntPtr.Zero); }
        catch (ArgumentException ex)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("RangeError", "roundRect: " + ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        if (radii is null) return JSValueMakeUndefined(ctx);
        CanvasRecordRoundRect(s.PathOps, x, y, w, h, radii);
        return JSValueMakeUndefined(ctx);
    }

    // Records a clamped roundRect as move/line/arc ops. When shared
    // edges are shorter than their corner pairs, every corner
    // scales by the single smallest ratio that fits.
    private static void CanvasRecordRoundRect(List<CanvasPathOp> ops, double x, double y, double w, double h, (double X, double Y)[] radii)
    {
        var aw = Math.Abs(w); var ah = Math.Abs(h);
        double top = radii[0].X + radii[1].X, bottom = radii[3].X + radii[2].X;
        double left = radii[0].Y + radii[3].Y, right = radii[1].Y + radii[2].Y;
        var scale = 1.0;
        if (top > aw && top > 0) scale = Math.Min(scale, aw / top);
        if (bottom > aw && bottom > 0) scale = Math.Min(scale, aw / bottom);
        if (left > ah && left > 0) scale = Math.Min(scale, ah / left);
        if (right > ah && right > 0) scale = Math.Min(scale, ah / right);
        var corners = radii.Select(c => (X: c.X * scale, Y: c.Y * scale)).ToArray();
        var (tl, tr, br, bl) = (corners[0], corners[1], corners[2], corners[3]);
        ops.Add(new('M', x + tl.X, y));
        ops.Add(new('L', x + w - tr.X, y));
        if (tr.X > 0 && tr.Y > 0) ops.Add(CanvasPathOp.Ellipse(x + w - tr.X, y + tr.Y, tr.X, tr.Y, 0, -Math.PI / 2, 0, false));
        ops.Add(new('L', x + w, y + h - br.Y));
        if (br.X > 0 && br.Y > 0) ops.Add(CanvasPathOp.Ellipse(x + w - br.X, y + h - br.Y, br.X, br.Y, 0, 0, Math.PI / 2, false));
        ops.Add(new('L', x + bl.X, y + h));
        if (bl.X > 0 && bl.Y > 0) ops.Add(CanvasPathOp.Ellipse(x + bl.X, y + h - bl.Y, bl.X, bl.Y, 0, Math.PI / 2, Math.PI, false));
        ops.Add(new('L', x, y + tl.Y));
        if (tl.X > 0 && tl.Y > 0) ops.Add(CanvasPathOp.Ellipse(x + tl.X, y + tl.Y, tl.X, tl.Y, 0, Math.PI, Math.PI * 1.5, false));
        ops.Add(new('Z', 0, 0));
    }

    // Normalizes the roundRect radii argument to [tl, tr, br, bl]
    // corner (rx, ry) pairs. Each entry is a number (a uniform
    // radius) or an {x, y} DOMPointInit; a bare {x, y} object
    // applies to all four corners, and other primitives convert as
    // numbers. Returns null when a radius is non-finite (the call
    // is ignored); throws ArgumentException on a negative radius
    // or a list with zero or more than four entries (RangeError).
    private static (double X, double Y)[]? CanvasRoundRadii(IntPtr ctx, IntPtr value)
    {
        var none = new[] { (0.0, 0.0), (0.0, 0.0), (0.0, 0.0), (0.0, 0.0) };
        if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value)) return none;
        if (JSValueIsObject(ctx, value))
        {
            var radiiLength = GetNamedProp(ctx, value, "length");
            if (radiiLength != IntPtr.Zero && !JSValueIsUndefined(ctx, radiiLength))
            {
                var n = (int)JSValueToNumber(ctx, radiiLength, out _);
                if (n <= 0 || n > 4) throw new ArgumentException("radii list must have 1 to 4 entries.");
                var list = new (double, double)[n];
                for (var i = 0; i < n; i++)
                {
                    var item = JSObjectGetPropertyAtIndex(ctx, value, (uint)i, out _);
                    if (CanvasRoundRadiusItem(ctx, item) is not { } pair) return null;
                    list[i] = pair;
                }
                return ExpandPairs(list);
            }
            if (CanvasRoundRadiusPoint(ctx, value) is { } single) return [single, single, single, single];
            var fallback = JSValueToNumber(ctx, value, out _);
            if (!double.IsFinite(fallback)) return null;
            if (fallback < 0) throw new ArgumentException("radius is negative.");
            return [(fallback, fallback), (fallback, fallback), (fallback, fallback), (fallback, fallback)];
        }
        var uniform = JSValueToNumber(ctx, value, out _);
        if (!double.IsFinite(uniform)) return null;
        if (uniform < 0) throw new ArgumentException("radius is negative.");
        return [(uniform, uniform), (uniform, uniform), (uniform, uniform), (uniform, uniform)];
        static (double, double)[] ExpandPairs((double, double)[] list)
        {
            if (list.Any(c => c.Item1 < 0 || c.Item2 < 0)) throw new ArgumentException("radius is negative.");
            return list.Length switch
            {
                1 => [list[0], list[0], list[0], list[0]],
                2 => [list[0], list[1], list[0], list[1]],
                3 => [list[0], list[1], list[2], list[1]],
                _ => [list[0], list[1], list[2], list[3]],
            };
        }
    }

    // Reads one radii entry: a number is a uniform radius, an
    // object is an {x, y} DOMPointInit; null when non-finite.
    private static (double X, double Y)? CanvasRoundRadiusItem(IntPtr ctx, IntPtr item)
    {
        if (item == IntPtr.Zero || JSValueIsUndefined(ctx, item)) return (0, 0);
        if (JSValueIsObject(ctx, item)) return CanvasRoundRadiusPoint(ctx, item);
        var n = JSValueToNumber(ctx, item, out _);
        if (!double.IsFinite(n)) return null;
        return (n, n);
    }

    // Reads an {x, y} DOMPointInit (missing coordinates default to
    // 0); null when a present coordinate is non-finite, or when
    // neither coordinate is present.
    private static (double X, double Y)? CanvasRoundRadiusPoint(IntPtr ctx, IntPtr value)
    {
        var xProp = GetNamedProp(ctx, value, "x");
        var yProp = GetNamedProp(ctx, value, "y");
        var hasX = xProp != IntPtr.Zero && !JSValueIsUndefined(ctx, xProp);
        var hasY = yProp != IntPtr.Zero && !JSValueIsUndefined(ctx, yProp);
        if (!hasX && !hasY) return null;
        var x = hasX ? JSValueToNumber(ctx, xProp, out _) : 0;
        var y = hasY ? JSValueToNumber(ctx, yProp, out _) : 0;
        if (!double.IsFinite(x) || !double.IsFinite(y)) return null;
        return (x, y);
    }

    private IntPtr CanvasSaveRestore(IntPtr ctx, HostFunction host, bool save)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        if (save)
        {
            s.Saved.Push(new CanvasSavedState
            {
                Fill = s.Fill.Clone(), Stroke = s.Stroke.Clone(),
                LineWidth = s.LineWidth, LineCap = s.LineCap, LineJoin = s.LineJoin,
                MiterLimit = s.MiterLimit, LineDash = new(s.LineDash), LineDashOffset = s.LineDashOffset,
                GlobalAlpha = s.GlobalAlpha, Composite = s.Composite,
                ShadowColor = s.ShadowColor, ShadowColorText = s.ShadowColorText,
                ShadowBlur = s.ShadowBlur, ShadowX = s.ShadowX, ShadowY = s.ShadowY,
                FontText = s.FontText, Font = s.Font,
                TextAlign = s.TextAlign, TextBaseline = s.TextBaseline, Direction = s.Direction,
                Smoothing = s.Smoothing, SmoothingQuality = s.SmoothingQuality, Filter = s.Filter,
                A = s.A, B = s.B, C = s.C, D = s.D, E = s.E, F = s.F,
            });
            canvas?.Save(s.Node.Id);
        }
        else if (s.Saved.TryPop(out var prior))
        {
            s.Fill = prior.Fill; s.Stroke = prior.Stroke;
            s.LineWidth = prior.LineWidth; s.LineCap = prior.LineCap; s.LineJoin = prior.LineJoin;
            s.MiterLimit = prior.MiterLimit; s.LineDash = prior.LineDash; s.LineDashOffset = prior.LineDashOffset;
            s.GlobalAlpha = prior.GlobalAlpha; s.Composite = prior.Composite;
            s.ShadowColor = prior.ShadowColor; s.ShadowColorText = prior.ShadowColorText;
            s.ShadowBlur = prior.ShadowBlur; s.ShadowX = prior.ShadowX; s.ShadowY = prior.ShadowY;
            s.FontText = prior.FontText; s.Font = prior.Font;
            s.TextAlign = prior.TextAlign; s.TextBaseline = prior.TextBaseline; s.Direction = prior.Direction;
            s.Smoothing = prior.Smoothing; s.SmoothingQuality = prior.SmoothingQuality; s.Filter = prior.Filter;
            (s.A, s.B, s.C, s.D, s.E, s.F) = (prior.A, prior.B, prior.C, prior.D, prior.E, prior.F);
            if (canvas is not null)
            {
                canvas.Restore(s.Node.Id);
                canvas.SetTransform(s.Node.Id, s.A, s.B, s.C, s.D, s.E, s.F);
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasCurve(IntPtr ctx, HostFunction host, IntPtr[] args, char kind)
    {
        if (host.State is CanvasState s)
        {
            int count = kind == 'C' ? 6 : 4;
            if (args.Length >= count)
            {
                var values = Enumerable.Range(0, count).Select(i => CanvasNum(ctx, args, i)).ToArray();
                if (values.All(double.IsFinite))
                    s.PathOps.Add(new(kind, values[0], values[1], values[2], values[3], count == 6 ? values[4] : 0, count == 6 ? values[5] : 0));
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    // Resolves (ops, fillRule, nextArg) for fill/stroke/clip: an
    // optional leading Path2D selects its ops, an optional rule
    // string selects the fill rule. The rule is a WebIDL enum, so a
    // present-but-invalid value raises TypeError (Error is set).
    private (List<CanvasPathOp> Ops, string Rule, int Next, string? Error) CanvasResolvePath(IntPtr ctx, CanvasState s, IntPtr[] args)
    {
        var ops = s.PathOps;
        var at = 0;
        if (args.Length > 0 && Path2DOf(args[0]) is { } p2d) { ops = p2d.Ops; at = 1; }
        var rule = "nonzero";
        string? error = null;
        if (args.Length > at && !JSValueIsUndefined(ctx, args[at]))
        {
            var text = ToManagedString(ctx, args[at]);
            if (text is "nonzero" or "evenodd") rule = text;
            else error = "fill rule must be 'nonzero' or 'evenodd'.";
            at++;
        }
        return (ops, rule, at, error);
    }

    private IntPtr CanvasPathPaint(IntPtr ctx, HostFunction host, IntPtr[] args, bool stroke)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        var (ops, rule, _, error) = CanvasResolvePath(ctx, s, args);
        if (error is not null)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", error);
            return JSValueMakeUndefined(ctx);
        }
        if (stroke) canvas.StrokePath(s.Node.Id, ops, CanvasStrokeOf(s));
        else canvas.FillPath(s.Node.Id, ops, rule, CanvasFillOf(s));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasClip(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        var (ops, rule, _, error) = CanvasResolvePath(ctx, s, args);
        if (error is not null)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", error);
            return JSValueMakeUndefined(ctx);
        }
        canvas.ClipPath(s.Node.Id, ops, rule);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasReset(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        var node = s.Node; var contextObject = s.ContextObject;
        var fresh = new CanvasState { Node = node, ContextObject = contextObject };
        s.PathOps.Clear(); s.Saved.Clear();
        s.Fill = fresh.Fill; s.Stroke = fresh.Stroke;
        s.LineWidth = fresh.LineWidth; s.LineCap = fresh.LineCap; s.LineJoin = fresh.LineJoin;
        s.MiterLimit = fresh.MiterLimit; s.LineDash = fresh.LineDash; s.LineDashOffset = fresh.LineDashOffset;
        s.GlobalAlpha = fresh.GlobalAlpha; s.Composite = fresh.Composite;
        s.ShadowColor = fresh.ShadowColor; s.ShadowColorText = fresh.ShadowColorText;
        s.ShadowBlur = fresh.ShadowBlur; s.ShadowX = fresh.ShadowX; s.ShadowY = fresh.ShadowY;
        s.FontText = fresh.FontText; s.Font = fresh.Font;
        s.TextAlign = fresh.TextAlign; s.TextBaseline = fresh.TextBaseline; s.Direction = fresh.Direction;
        s.Smoothing = fresh.Smoothing; s.SmoothingQuality = fresh.SmoothingQuality; s.Filter = fresh.Filter;
        (s.A, s.B, s.C, s.D, s.E, s.F) = (1, 0, 0, 1, 0, 0);
        canvas?.ResetCanvas(node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasHitTest(IntPtr ctx, HostFunction host, IntPtr[] args, bool stroke)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeBoolean(ctx, false);
        var ops = s.PathOps;
        var at = 0;
        if (args.Length > 0 && Path2DOf(args[0]) is { } p2d) { ops = p2d.Ops; at = 1; }
        var x = CanvasNum(ctx, args, at); var y = CanvasNum(ctx, args, at + 1);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return JSValueMakeBoolean(ctx, false);
        var rule = "nonzero";
        if (args.Length > at + 2 && !JSValueIsUndefined(ctx, args[at + 2]))
        {
            var text = ToManagedString(ctx, args[at + 2]);
            if (text is "nonzero" or "evenodd") rule = text;
            else
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "fill rule must be 'nonzero' or 'evenodd'.");
                return JSValueMakeBoolean(ctx, false);
            }
        }
        return JSValueMakeBoolean(ctx, canvas.HitPath(s.Node.Id, ops, rule, x, y, stroke, CanvasStrokeOf(s)));
    }

    private IntPtr CanvasSetTransform(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        double a = 1, b = 0, c = 0, d = 1, e = 0, f = 0;
        if (args.Length == 0) { /* reset */ }
        else if (args.Length == 1) { if (!CanvasReadMatrix(ctx, args[0], out a, out b, out c, out d, out e, out f)) return JSValueMakeUndefined(ctx); }
        else if (args.Length >= 6)
        {
            a = CanvasNum(ctx, args, 0); b = CanvasNum(ctx, args, 1); c = CanvasNum(ctx, args, 2);
            d = CanvasNum(ctx, args, 3); e = CanvasNum(ctx, args, 4); f = CanvasNum(ctx, args, 5);
        }
        else return JSValueMakeUndefined(ctx);
        if (!double.IsFinite(a) || !double.IsFinite(b) || !double.IsFinite(c)
            || !double.IsFinite(d) || !double.IsFinite(e) || !double.IsFinite(f))
            return JSValueMakeUndefined(ctx);
        (s.A, s.B, s.C, s.D, s.E, s.F) = (a, b, c, d, e, f);
        canvas?.SetTransform(s.Node.Id, a, b, c, d, e, f);
        return JSValueMakeUndefined(ctx);
    }

    // Reads a DOMMatrix2DInit (an {a,b,c,d,e,f} object or a
    // 6-element sequence); false when it is not matrix-shaped.
    private static bool CanvasReadMatrix(IntPtr ctx, IntPtr value, out double a, out double b, out double c, out double d, out double e, out double f)
    {
        (a, b, c, d, e, f) = (1, 0, 0, 1, 0, 0);
        if (value == IntPtr.Zero || !JSValueIsObject(ctx, value)) return false;
        var matrixLength = GetNamedProp(ctx, value, "length");
        if (matrixLength != IntPtr.Zero && !JSValueIsUndefined(ctx, matrixLength)
            && double.IsFinite(JSValueToNumber(ctx, matrixLength, out _))
            && (int)JSValueToNumber(ctx, matrixLength, out _) >= 6)
        {
            var items = new double[6];
            for (var i = 0; i < 6; i++)
            {
                var item = JSObjectGetPropertyAtIndex(ctx, value, (uint)i, out _);
                if (item == IntPtr.Zero) return false;
                items[i] = JSValueToNumber(ctx, item, out _);
            }
            (a, b, c, d, e, f) = (items[0], items[1], items[2], items[3], items[4], items[5]);
            return true;
        }
        var names = new[] { "a", "b", "c", "d", "e", "f" };
        var got = new double[6];
        for (var i = 0; i < 6; i++)
        {
            var prop = GetNamedProp(ctx, value, names[i]);
            if (prop == IntPtr.Zero || JSValueIsUndefined(ctx, prop)) return false;
            got[i] = JSValueToNumber(ctx, prop, out _);
        }
        (a, b, c, d, e, f) = (got[0], got[1], got[2], got[3], got[4], got[5]);
        return true;
    }

    private IntPtr CanvasResetTransform(IntPtr ctx, HostFunction host) =>
        CanvasSetTransform(ctx, host, []);

    private IntPtr CanvasGetTransform(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "a", JSValueMakeNumber(ctx, s.A));
        SetProp(obj, "b", JSValueMakeNumber(ctx, s.B));
        SetProp(obj, "c", JSValueMakeNumber(ctx, s.C));
        SetProp(obj, "d", JSValueMakeNumber(ctx, s.D));
        SetProp(obj, "e", JSValueMakeNumber(ctx, s.E));
        SetProp(obj, "f", JSValueMakeNumber(ctx, s.F));
        return obj;
    }

    private void CanvasMultiply(CanvasState s, double a, double b, double c, double d, double e, double f)
    {
        (s.A, s.B, s.C, s.D, s.E, s.F) = (
            s.A * a + s.C * b, s.B * a + s.D * b,
            s.A * c + s.C * d, s.B * c + s.D * d,
            s.A * e + s.C * f + s.E, s.B * e + s.D * f + s.F);
        canvas?.SetTransform(s.Node.Id, s.A, s.B, s.C, s.D, s.E, s.F);
    }

    private IntPtr CanvasTranslate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return JSValueMakeUndefined(ctx);
        CanvasMultiply(s, 1, 0, 0, 1, x, y);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasScale(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return JSValueMakeUndefined(ctx);
        CanvasMultiply(s, x, 0, 0, y, 0, 0);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasRotate(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 1) return JSValueMakeUndefined(ctx);
        var angle = CanvasNum(ctx, args, 0);
        if (!double.IsFinite(angle)) return JSValueMakeUndefined(ctx);
        var cos = Math.Cos(angle); var sin = Math.Sin(angle);
        CanvasMultiply(s, cos, sin, -sin, cos, 0, 0);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasTransform(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 6) return JSValueMakeUndefined(ctx);
        var m = Enumerable.Range(0, 6).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (m.Any(v => !double.IsFinite(v))) return JSValueMakeUndefined(ctx);
        CanvasMultiply(s, m[0], m[1], m[2], m[3], m[4], m[5]);
        return JSValueMakeUndefined(ctx);
    }

    // setLineDash: non-finite or negative values ignore the call
    // (no state change, no exception); an odd list is concatenated
    // with itself. getLineDash returns a copy.
    private IntPtr CanvasSetLineDash(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 1) return JSValueMakeUndefined(ctx);
        var dash = CanvasReadDoubles(ctx, args[0]);
        if (dash is null || dash.Any(v => !double.IsFinite(v))) return JSValueMakeUndefined(ctx);
        if (dash.Any(v => v < 0)) return JSValueMakeUndefined(ctx);
        s.LineDash = new(dash.Length % 2 == 1 ? dash.Concat(dash) : dash);
        return JSValueMakeUndefined(ctx);
    }

    private static double[]? CanvasReadDoubles(IntPtr ctx, IntPtr value)
    {
        if (value == IntPtr.Zero || !JSValueIsObject(ctx, value)) return null;
        double length = -1;
        var lenProp = GetNamedProp(ctx, value, "length");
        if (lenProp != IntPtr.Zero) length = JSValueToNumber(ctx, lenProp, out _);
        if (!double.IsFinite(length) || length < 0 || length > 100000) return null;
        var n = (int)length;
        var items = new double[n];
        for (var i = 0; i < n; i++)
        {
            var item = JSObjectGetPropertyAtIndex(ctx, value, (uint)i, out _);
            if (item == IntPtr.Zero) return null;
            items[i] = JSValueToNumber(ctx, item, out _);
        }
        return items;
    }

    private IntPtr CanvasGetLineDash(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        return MakeArray([.. s.LineDash.Select(v => JSValueMakeNumber(ctx, v))]);
    }

    private IntPtr CanvasStyleGet(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasStyleHook hook) return JSValueMakeUndefined(ctx);
        var state = hook.State;
        return hook.Property switch
        {
            "lineWidth" => JSValueMakeNumber(ctx, state.LineWidth),
            "lineCap" => MakeString(ctx, state.LineCap),
            "lineJoin" => MakeString(ctx, state.LineJoin),
            "miterLimit" => JSValueMakeNumber(ctx, state.MiterLimit),
            "lineDashOffset" => JSValueMakeNumber(ctx, state.LineDashOffset),
            "globalAlpha" => JSValueMakeNumber(ctx, state.GlobalAlpha),
            "globalCompositeOperation" => MakeString(ctx, state.Composite),
            "shadowColor" => MakeString(ctx, state.ShadowColorText),
            "shadowBlur" => JSValueMakeNumber(ctx, state.ShadowBlur),
            "shadowOffsetX" => JSValueMakeNumber(ctx, state.ShadowX),
            "shadowOffsetY" => JSValueMakeNumber(ctx, state.ShadowY),
            "font" => MakeString(ctx, state.FontText),
            "textAlign" => MakeString(ctx, state.TextAlign),
            "textBaseline" => MakeString(ctx, state.TextBaseline),
            "direction" => MakeString(ctx, state.Direction),
            "imageSmoothingEnabled" => JSValueMakeBoolean(ctx, state.Smoothing),
            "imageSmoothingQuality" => MakeString(ctx, state.SmoothingQuality),
            "filter" => MakeString(ctx, state.Filter),
            "strokeStyle" => state.Stroke.LiveObject != IntPtr.Zero ? state.Stroke.LiveObject : MakeString(ctx, state.Stroke.Text),
            _ => state.Fill.LiveObject != IntPtr.Zero ? state.Fill.LiveObject : MakeString(ctx, state.Fill.Text),
        };
    }

    private void CanvasSetPaintSlot(IntPtr ctx, CanvasState s, CanvasPaintSlot slot, IntPtr value)
    {
        if (value == IntPtr.Zero) return;
        if (GradientOf(value) is { } g) { slot.Gradient = g; slot.Pattern = null; slot.LiveObject = value; return; }
        if (PatternOf(value) is { } p) { slot.Pattern = p; slot.Gradient = null; slot.LiveObject = value; return; }
        if (ToManagedString(ctx, value) is { } text && ParseCanvasColor(text) is { } color)
        {
            slot.Color = color; slot.Text = text;
            slot.Gradient = null; slot.Pattern = null; slot.LiveObject = IntPtr.Zero;
        }
    }

    private static void CanvasThrowType(HostFunction host, string message) =>
        host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", message);

    private IntPtr CanvasStyleSet(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasStyleHook hook || args.Length == 0) return JSValueMakeUndefined(ctx);
        var s = hook.State;
        switch (hook.Property)
        {
            case "lineCap":
                if (ToManagedString(ctx, args[0]) is { } capText && capText is "butt" or "round" or "square") s.LineCap = capText;
                else CanvasThrowType(host, "lineCap must be 'butt', 'round' or 'square'.");
                break;
            case "lineJoin":
                if (ToManagedString(ctx, args[0]) is { } joinText && joinText is "miter" or "round" or "bevel") s.LineJoin = joinText;
                else CanvasThrowType(host, "lineJoin must be 'miter', 'round' or 'bevel'.");
                break;
            case "miterLimit":
                var miter = JSValueToNumber(ctx, args[0], out _);
                if (double.IsFinite(miter) && miter > 0) s.MiterLimit = miter;
                break;
            case "lineDashOffset":
                var offset = JSValueToNumber(ctx, args[0], out _);
                if (double.IsFinite(offset)) s.LineDashOffset = offset;
                break;
            case "globalAlpha":
                var alpha = JSValueToNumber(ctx, args[0], out _);
                if (double.IsFinite(alpha) && alpha >= 0 && alpha <= 1) s.GlobalAlpha = alpha;
                break;
            case "globalCompositeOperation":
                if (ToManagedString(ctx, args[0]) is { } op && CanvasCompositeOps.Contains(op)) s.Composite = op;
                break;
            case "shadowColor":
                if (ToManagedString(ctx, args[0]) is { } shadowText && ParseCanvasColor(shadowText) is { } shadow)
                {
                    s.ShadowColor = shadow; s.ShadowColorText = shadowText;
                }
                break;
            case "shadowBlur":
                var blur = JSValueToNumber(ctx, args[0], out _);
                if (double.IsFinite(blur)) s.ShadowBlur = blur;
                break;
            case "shadowOffsetX":
                var shx = JSValueToNumber(ctx, args[0], out _);
                if (double.IsFinite(shx)) s.ShadowX = shx;
                break;
            case "shadowOffsetY":
                var shy = JSValueToNumber(ctx, args[0], out _);
                if (double.IsFinite(shy)) s.ShadowY = shy;
                break;
            case "font":
                if (ToManagedString(ctx, args[0]) is { } fontText && CanvasParseFont(fontText) is { } font)
                {
                    s.Font = font; s.FontText = fontText;
                }
                break;
            case "textAlign":
                if (ToManagedString(ctx, args[0]) is { } alignText && alignText is "start" or "end" or "left" or "right" or "center") s.TextAlign = alignText;
                else CanvasThrowType(host, "textAlign must be 'start', 'end', 'left', 'right' or 'center'.");
                break;
            case "textBaseline":
                if (ToManagedString(ctx, args[0]) is { } baselineText && baselineText is "top" or "hanging" or "middle" or "alphabetic" or "ideographic" or "bottom") s.TextBaseline = baselineText;
                else CanvasThrowType(host, "textBaseline must be a valid baseline keyword.");
                break;
            case "direction":
                if (ToManagedString(ctx, args[0]) is { } dirText && dirText is "ltr" or "rtl" or "inherit") s.Direction = dirText;
                else CanvasThrowType(host, "direction must be 'ltr', 'rtl' or 'inherit'.");
                break;
            case "imageSmoothingEnabled":
                s.Smoothing = JSValueToBoolean(ctx, args[0]);
                break;
            case "imageSmoothingQuality":
                if (ToManagedString(ctx, args[0]) is { } qualityText && qualityText is "low" or "medium" or "high") s.SmoothingQuality = qualityText;
                else CanvasThrowType(host, "imageSmoothingQuality must be 'low', 'medium' or 'high'.");
                break;
            case "filter":
                // Stored and serialized here, applied by the store's brush mapping (G5).
                if (ToManagedString(ctx, args[0]) is { } filter) s.Filter = filter;
                break;
            case "lineWidth":
                var w = JSValueToNumber(ctx, args[0], out _);
                if (w > 0 && double.IsFinite(w)) s.LineWidth = w;
                break;
            case "strokeStyle":
                CanvasSetPaintSlot(ctx, s, s.Stroke, args[0]);
                break;
            default:
                CanvasSetPaintSlot(ctx, s, s.Fill, args[0]);
                break;
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Canvas colors reuse the engine's CSS color parser
    /// (hex incl. #rgba, rgb()/rgba() with % support, hsl(), lab(),
    /// oklch(), color-mix() and the named set). Anything it rejects
    /// returns null and the assignment is ignored. Since section
    /// 285 the shared named set is the full CSS Color 4 table, so
    /// canvas agrees with the rest of the cascade on every keyword
    /// (lime, cyan, magenta, pink included).</summary>
    private static CanvasColor? ParseCanvasColor(string text)
    {
        if (!CssColor.TryParse(text, out var parsed)) return null;
        static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        return new CanvasColor(Byte(parsed.R), Byte(parsed.G), Byte(parsed.B), Byte(parsed.A));
    }

    // Parses the CSS font shorthand ([style|variant|weight] size
    // [/line-height] family[, family]*); units px/pt/pc/in/cm/mm/q,
    // em/rem (16px), and the absolute-size keywords. System fonts
    // and anything else return null and the assignment is ignored.
    private static CanvasFont? CanvasParseFont(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || t.Length > 500) return null;
        var parts = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        var style = "normal";
        var weight = "normal";
        var at = 0;
        while (at < parts.Length)
        {
            var tok = parts[at].ToLowerInvariant();
            if (tok is "italic" or "oblique") { style = tok; at++; }
            else if (tok is "normal" or "bold" or "bolder" or "lighter" or "small-caps") { if (tok != "normal" && tok != "small-caps") weight = tok; at++; }
            else if (tok is "100" or "200" or "300" or "400" or "500" or "600" or "700" or "800" or "900") { weight = tok; at++; }
            else break;
        }
        if (at >= parts.Length) return null;
        var sizeToken = parts[at].Split('/')[0];
        var size = CanvasParseFontSize(sizeToken);
        if (size is not { } px || px <= 0 || !double.IsFinite(px) || px > 10000) return null;
        at++;
        if (at >= parts.Length) return null;
        var families = string.Join(' ', parts[at..]).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(f => f.Trim('\'', '"', ' ', '\t')).Where(f => f.Length > 0).ToArray();
        if (families.Length == 0) return null;
        return new CanvasFont(px, families, weight, style);
    }

    private static double? CanvasParseFontSize(string token)
    {
        var lower = token.ToLowerInvariant();
        var absolute = lower switch
        {
            "xx-small" => 9.0, "x-small" => 10.0, "small" => 13.0, "medium" => 16.0,
            "large" => 18.0, "x-large" => 24.0, "xx-large" => 32.0,
            _ => (double?)null,
        };
        if (absolute is { } keyword) return keyword;
        var split = 0;
        while (split < lower.Length && (char.IsDigit(lower[split]) || lower[split] is '.' or '+' or '-' or 'e' or 'E')) split++;
        if (!double.TryParse(lower[..split], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return null;
        return lower[split..] switch
        {
            "" or "px" => value,
            "pt" => value * 96 / 72,
            "pc" => value * 16,
            "in" => value * 96,
            "cm" => value * 96 / 2.54,
            "mm" => value * 96 / 25.4,
            "q" => value * 96 / 25.4 / 4,
            "em" or "rem" => value * 16,
            _ => null,
        };
    }

    // Parses SVG path data (the Path2D string form) into neutral
    // ops: M L H V C S Q T Z and A (endpoint parameterization is
    // converted per the SVG algorithm; degenerate arcs become
    // lines). Returns null on malformed input, which the caller
    // treats as an empty path. Non-finite values are rejected.
    private static List<CanvasPathOp>? CanvasParsePathData(string data)
    {
        var ops = new List<CanvasPathOp>();
        var at = 0;
        var cx = 0.0; var cy = 0.0;
        var sx = 0.0; var sy = 0.0;
        var cpx = 0.0; var cpy = 0.0;
        var qpx = 0.0; var qpy = 0.0;
        var lastQuad = false; var lastCubic = false;
        char command = '\0';
        void SkipSeparators()
        {
            while (at < data.Length && (char.IsWhiteSpace(data[at]) || data[at] == ',')) at++;
        }
        bool TryNumber(out double value)
        {
            value = 0;
            SkipSeparators();
            var start = at;
            if (at < data.Length && (data[at] == '+' || data[at] == '-')) at++;
            var digits = false;
            while (at < data.Length && char.IsDigit(data[at])) { at++; digits = true; }
            if (at < data.Length && data[at] == '.') { at++; while (at < data.Length && char.IsDigit(data[at])) { at++; digits = true; } }
            if (!digits) return false;
            if (at < data.Length && (data[at] == 'e' || data[at] == 'E'))
            {
                var save = at++;
                if (at < data.Length && (data[at] == '+' || data[at] == '-')) at++;
                var expStart = at;
                while (at < data.Length && char.IsDigit(data[at])) at++;
                if (at == expStart) at = save;
            }
            if (!double.TryParse(data[start..at], NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            SkipSeparators();
            return true;
        }
        bool Need(int n, double[] buf)
        {
            for (var i = 0; i < n; i++) if (!TryNumber(out buf[i]) || !double.IsFinite(buf[i])) return false;
            return true;
        }
        var buf = new double[7];
        SkipSeparators();
        while (at < data.Length)
        {
            if (char.IsLetter(data[at])) { command = data[at++]; SkipSeparators(); }
            else if (command == '\0') return null;
            var relative = char.IsLower(command);
            var upper = char.ToUpperInvariant(command);
            switch (upper)
            {
                case 'M':
                    if (!Need(2, buf)) return null;
                    cx = relative ? cx + buf[0] : buf[0];
                    cy = relative ? cy + buf[1] : buf[1];
                    ops.Add(new('M', cx, cy));
                    sx = cx; sy = cy;
                    lastCubic = lastQuad = false;
                    // Further pairs after moveto are implicit linetos.
                    while (true)
                    {
                        var save = at;
                        SkipSeparators();
                        if (at >= data.Length || !(char.IsDigit(data[at]) || data[at] is '+' or '-' or '.')) { at = save; break; }
                        if (!Need(2, buf)) return null;
                        cx = relative ? cx + buf[0] : buf[0];
                        cy = relative ? cy + buf[1] : buf[1];
                        ops.Add(new('L', cx, cy));
                        lastCubic = lastQuad = false;
                    }
                    break;
                case 'L':
                    if (!Need(2, buf)) return null;
                    cx = relative ? cx + buf[0] : buf[0];
                    cy = relative ? cy + buf[1] : buf[1];
                    ops.Add(new('L', cx, cy));
                    lastCubic = lastQuad = false;
                    break;
                case 'H':
                    if (!TryNumber(out var hx) || !double.IsFinite(hx)) return null;
                    cx = relative ? cx + hx : hx;
                    ops.Add(new('L', cx, cy));
                    lastCubic = lastQuad = false;
                    break;
                case 'V':
                    if (!TryNumber(out var vy) || !double.IsFinite(vy)) return null;
                    cy = relative ? cy + vy : vy;
                    ops.Add(new('L', cx, cy));
                    lastCubic = lastQuad = false;
                    break;
                case 'C':
                    if (!Need(6, buf)) return null;
                    var c1x = relative ? cx + buf[0] : buf[0];
                    var c1y = relative ? cy + buf[1] : buf[1];
                    var c2x = relative ? cx + buf[2] : buf[2];
                    var c2y = relative ? cy + buf[3] : buf[3];
                    cx = relative ? cx + buf[4] : buf[4];
                    cy = relative ? cy + buf[5] : buf[5];
                    ops.Add(new('C', c1x, c1y, c2x, c2y, cx, cy));
                    cpx = c2x; cpy = c2y;
                    lastCubic = true; lastQuad = false;
                    break;
                case 'S':
                    if (!Need(4, buf)) return null;
                    var s1x = lastCubic ? 2 * cx - cpx : cx;
                    var s1y = lastCubic ? 2 * cy - cpy : cy;
                    var s2x = relative ? cx + buf[0] : buf[0];
                    var s2y = relative ? cy + buf[1] : buf[1];
                    cx = relative ? cx + buf[2] : buf[2];
                    cy = relative ? cy + buf[3] : buf[3];
                    ops.Add(new('C', s1x, s1y, s2x, s2y, cx, cy));
                    cpx = s2x; cpy = s2y;
                    lastCubic = true; lastQuad = false;
                    break;
                case 'Q':
                    if (!Need(4, buf)) return null;
                    var q1x = relative ? cx + buf[0] : buf[0];
                    var q1y = relative ? cy + buf[1] : buf[1];
                    cx = relative ? cx + buf[2] : buf[2];
                    cy = relative ? cy + buf[3] : buf[3];
                    ops.Add(new('Q', q1x, q1y, cx, cy));
                    qpx = q1x; qpy = q1y;
                    lastQuad = true; lastCubic = false;
                    break;
                case 'T':
                    if (!Need(2, buf)) return null;
                    var t1x = lastQuad ? 2 * cx - qpx : cx;
                    var t1y = lastQuad ? 2 * cy - qpy : cy;
                    cx = relative ? cx + buf[0] : buf[0];
                    cy = relative ? cy + buf[1] : buf[1];
                    ops.Add(new('Q', t1x, t1y, cx, cy));
                    qpx = t1x; qpy = t1y;
                    lastQuad = true; lastCubic = false;
                    break;
                case 'A':
                    if (!Need(7, buf)) return null;
                    var rx = Math.Abs(buf[0]); var ry = Math.Abs(buf[1]);
                    var phi = buf[2] * Math.PI / 180;
                    var large = buf[3] != 0; var sweep = buf[4] != 0;
                    var ex = relative ? cx + buf[5] : buf[5];
                    var ey = relative ? cy + buf[6] : buf[6];
                    foreach (var op in CanvasArcToOps(cx, cy, ex, ey, rx, ry, phi, large, sweep))
                        ops.Add(op);
                    cx = ex; cy = ey;
                    lastCubic = lastQuad = false;
                    break;
                case 'Z':
                    ops.Add(new('Z', 0, 0));
                    cx = sx; cy = sy;
                    lastCubic = lastQuad = false;
                    break;
                default:
                    return null;
            }
            SkipSeparators();
        }
        return ops;
    }

    // Converts SVG endpoint-parameterized arcs to neutral ops
    // (lines for degenerate cases, E for the general case).
    private static IEnumerable<CanvasPathOp> CanvasArcToOps(
        double x1, double y1, double x2, double y2,
        double rx, double ry, double phi, bool large, bool sweep)
    {
        if (rx < 1e-9 || ry < 1e-9 || (x1 == x2 && y1 == y2))
        {
            yield return new('L', x2, y2);
            yield break;
        }
        var cos = Math.Cos(phi); var sin = Math.Sin(phi);
        var dx = (x1 - x2) / 2; var dy = (y1 - y2) / 2;
        var x1p = cos * dx + sin * dy; var y1p = -sin * dx + cos * dy;
        var lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
        if (lambda > 1) { var s = Math.Sqrt(lambda); rx *= s; ry *= s; }
        var num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
        var den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
        var factor = den < 1e-12 ? 0 : Math.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
        var cxp = factor * rx * y1p / ry; var cyp = -factor * ry * x1p / rx;
        var cx = cos * cxp - sin * cyp + (x1 + x2) / 2;
        var cy = sin * cxp + cos * cyp + (y1 + y2) / 2;
        static double Angle(double ux, double uy, double vx, double vy)
        {
            var dot = ux * vx + uy * vy;
            var len = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
            var c = len < 1e-12 ? 1 : Math.Clamp(dot / len, -1, 1);
            var a = Math.Acos(c);
            return ux * vy - uy * vx < 0 ? -a : a;
        }
        var start = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        var delta = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && delta > 0) delta -= 2 * Math.PI;
        else if (sweep && delta < 0) delta += 2 * Math.PI;
        // Neutral E ops sweep counterclockwise for positive deltas
        // when Flag is set; normalize the sweep direction.
        var end = start + delta;
        yield return CanvasPathOp.Ellipse(cx, cy, rx, ry, phi, start, end, delta < 0);
    }

    private IntPtr MakeUint8ClampedArray(IntPtr ctx, byte[] bytes)
    {
        var array = JSObjectMakeTypedArray(ctx, 4, (nuint)bytes.Length, out _);
        if (array == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, array, out _);
        if (ptr != IntPtr.Zero && bytes.Length > 0) Marshal.Copy(bytes, 0, ptr, bytes.Length);
        JSValueProtect(ctx, array);
        return array;
    }

    private IntPtr BuildGradientObject(CanvasGradientState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        state.Wrapper = obj;
        canvasGradients[obj] = state;
        SetProp(obj, "addColorStop", MakeHostFunction("canvasGradientStop", state));
        return obj;
    }

    private IntPtr BuildPatternObject(CanvasPatternState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        state.Wrapper = obj;
        canvasPatterns[obj] = state;
        SetProp(obj, "setTransform", MakeHostFunction("canvasPatternTransform", state));
        return obj;
    }

    private IntPtr CanvasCreateLinearGradient(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState || args.Length < 4) return JSValueMakeNull(ctx);
        var m = Enumerable.Range(0, 4).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (m.Any(v => !double.IsFinite(v)))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "createLinearGradient: arguments must be finite.");
            return JSValueMakeNull(ctx);
        }
        var state = new CanvasGradientState();
        state.Paint.X0 = m[0]; state.Paint.Y0 = m[1]; state.Paint.X1 = m[2]; state.Paint.Y1 = m[3];
        return BuildGradientObject(state);
    }

    private IntPtr CanvasCreateRadialGradient(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState || args.Length < 6) return JSValueMakeNull(ctx);
        var m = Enumerable.Range(0, 6).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (m.Any(v => !double.IsFinite(v)))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "createRadialGradient: arguments must be finite.");
            return JSValueMakeNull(ctx);
        }
        if (m[2] < 0 || m[5] < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "createRadialGradient: radius is negative.");
            return JSValueMakeNull(ctx);
        }
        var state = new CanvasGradientState { Paint = { IsRadial = true } };
        state.Paint.X0 = m[0]; state.Paint.Y0 = m[1]; state.Paint.R0 = m[2];
        state.Paint.X1 = m[3]; state.Paint.Y1 = m[4]; state.Paint.R1 = m[5];
        return BuildGradientObject(state);
    }

    private IntPtr CanvasCreateConicGradient(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState || args.Length < 3) return JSValueMakeNull(ctx);
        var angle = CanvasNum(ctx, args, 0); var x = CanvasNum(ctx, args, 1); var y = CanvasNum(ctx, args, 2);
        if (!double.IsFinite(angle) || !double.IsFinite(x) || !double.IsFinite(y))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "createConicGradient: arguments must be finite.");
            return JSValueMakeNull(ctx);
        }
        var state = new CanvasGradientState { Paint = { IsConic = true } };
        state.Paint.X0 = x; state.Paint.Y0 = y; state.Paint.R0 = angle;
        return BuildGradientObject(state);
    }

    private IntPtr CanvasGradientStop(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasGradientState state || args.Length < 2) return JSValueMakeUndefined(ctx);
        var offset = CanvasNum(ctx, args, 0);
        if (!double.IsFinite(offset))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "addColorStop: offset must be finite.");
            return JSValueMakeUndefined(ctx);
        }
        if (offset < 0 || offset > 1)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "addColorStop: offset must be in [0, 1].");
            return JSValueMakeUndefined(ctx);
        }
        if (ToManagedString(ctx, args[1]) is not { } text || ParseCanvasColor(text) is not { } color)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("SyntaxError", "addColorStop: color is not parseable.");
            return JSValueMakeUndefined(ctx);
        }
        var stops = state.Paint.Stops;
        var insert = stops.FindIndex(stop => stop.Offset > offset);
        if (insert < 0) stops.Add((offset, color));
        else stops.Insert(insert, (offset, color));
        return JSValueMakeUndefined(ctx);
    }

    // Resolves a drawImage/createPattern image argument to a bridge
    // source node id: a canvas element's store, an img element's
    // registered image, or an ImageBitmap handle. Video sources are
    // a named, recorded no-op (null).
    private string? CanvasResolveImageSource(IntPtr ctx, IntPtr value)
    {
        if (value == IntPtr.Zero) return null;
        if (BitmapOf(value) is { } bitmap) return bitmap.Closed ? null : bitmap.HandleId;
        if (TargetOf(value) is { } target)
        {
            var name = target.Node.Name;
            if (string.Equals(name, "canvas", StringComparison.OrdinalIgnoreCase))
                return target.Node.Id;
            if (string.Equals(name, "img", StringComparison.OrdinalIgnoreCase))
                return target.Node.Id;
            if (string.Equals(name, "video", StringComparison.OrdinalIgnoreCase))
            {
                BrowserDebugLog.Log("canvas", "drawImage/pattern: video sources are a recorded no-op.");
                return null;
            }
        }
        return null;
    }

    private IntPtr CanvasCreatePattern(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || args.Length < 1) return JSValueMakeNull(ctx);
        var repetition = args.Length > 1 ? ToManagedString(ctx, args[1]) : null;
        if (string.IsNullOrEmpty(repetition)) repetition = "repeat";
        if (repetition is not ("repeat" or "repeat-x" or "repeat-y" or "no-repeat"))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("SyntaxError", "createPattern: invalid repetition.");
            return JSValueMakeNull(ctx);
        }
        string sourceId;
        if (ImageDataOf(args[0]) is { } imageData)
        {
            if (canvas is null) return JSValueMakeNull(ctx);
            var live = CanvasReadImageDataBytes(ctx, imageData);
            sourceId = canvas.RegisterPixels(live, imageData.Width, imageData.Height);
            if (sourceId.Length == 0) return JSValueMakeNull(ctx);
        }
        else if (CanvasResolveImageSource(ctx, args[0]) is { } resolved) sourceId = resolved;
        else return JSValueMakeNull(ctx);
        var state = new CanvasPatternState { Paint = { SourceNodeId = sourceId, Repetition = repetition } };
        return BuildPatternObject(state);
    }

    private IntPtr CanvasPatternTransform(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasPatternState state) return JSValueMakeUndefined(ctx);
        if (args.Length < 1 || !CanvasReadMatrix(ctx, args[0], out var a, out var b, out var c, out var d, out var e, out var f))
            state.Paint.Transform = null;
        else
            state.Paint.Transform = [a, b, c, d, e, f];
        return JSValueMakeUndefined(ctx);
    }

    // Reads the live bytes behind an ImageData's Uint8ClampedArray;
    // falls back to the creation snapshot when detached.
    private static byte[] CanvasReadImageDataBytes(IntPtr ctx, CanvasImageDataState state)
    {
        if (state.DataArray != IntPtr.Zero)
        {
            var ptr = JSObjectGetTypedArrayBytesPtr(ctx, state.DataArray, out _);
            var length = (long)JSObjectGetTypedArrayByteLength(ctx, state.DataArray);
            if (ptr != IntPtr.Zero && length == state.Rgba.Length)
            {
                var live = new byte[state.Rgba.Length];
                Marshal.Copy(ptr, live, 0, live.Length);
                return live;
            }
        }
        return (byte[])state.Rgba.Clone();
    }

    // Spec-shaped ImageData dimensions. The createImageData method
    // takes plain doubles: non-finite raises TypeError, zero raises
    // IndexSizeError, and negatives use the absolute magnitude
    // (capped at the embedding's 16384 limit). The ImageData
    // constructor takes unsigned longs instead (NaN becomes 0,
    // negatives wrap), so it reports through unsignedOk.
    private static bool CanvasImageSize(double value, bool unsignedOk, out int size, out string? errorName)
    {
        errorName = null;
        size = 0;
        var magnitude = unsignedOk ? CanvasToUint32(value) : Math.Abs(value);
        if (!unsignedOk && !double.IsFinite(value)) { errorName = "TypeError"; return false; }
        var floored = Math.Floor(magnitude);
        if (floored < 1 || floored > 16384) { errorName = "IndexSizeError"; return false; }
        size = (int)floored;
        return true;
    }

    private static double CanvasToUint32(double value)
    {
        if (!double.IsFinite(value) || value == 0) return 0;
        var truncated = Math.Truncate(value) % 4294967296.0;
        if (truncated < 0) truncated += 4294967296.0;
        return truncated;
    }

    private IntPtr BuildImageDataObject(CanvasImageDataState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        state.Wrapper = obj;
        state.DataArray = MakeUint8ClampedArray(context, state.Rgba);
        canvasImageDatas[obj] = state;
        SetProp(obj, "width", JSValueMakeNumber(context, state.Width));
        SetProp(obj, "height", JSValueMakeNumber(context, state.Height));
        SetProp(obj, "data", state.DataArray);
        return obj;
    }

    // createImageData(sw, sh): zeroed; createImageData(data, sw,
    // sh): copied (length must equal 4*sw*sh); createImageData(
    // imagedata): same size, zeroed. Bad dimensions or a short
    // buffer throw IndexSizeError.
    private IntPtr CanvasCreateImageData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState) return JSValueMakeUndefined(ctx);
        var state = CanvasParseImageDataArgs(ctx, args, dataForm: false, out var errorName, out var error);
        if (state is null)
        {
            if (error is not null) CanvasFail(host, errorName ?? "IndexSizeError", error);
            return JSValueMakeUndefined(ctx);
        }
        return BuildImageDataObject(state);
    }

    // Parses createImageData(sw, sh) / (imagedata) and the
    // ImageData constructor's (sw, sh) / (data, sw, sh) /
    // (imagedata) forms. dataForm allows the constructor's typed
    // data overload; the method has no such overload, so a first
    // argument there converts as a plain double (a typed array is
    // NaN, hence TypeError). Error names follow the spec: the
    // method's doubles throw TypeError when non-finite, while bad
    // sizes and short buffers throw IndexSizeError.
    private CanvasImageDataState? CanvasParseImageDataArgs(IntPtr ctx, IntPtr[] args, bool dataForm, out string? errorName, out string? error)
    {
        errorName = null;
        error = null;
        if (args.Length < 1) return null;
        if (ImageDataOf(args[0]) is { } source)
            return new CanvasImageDataState
            {
                Width = source.Width, Height = source.Height,
                Rgba = new byte[4 * source.Width * source.Height],
            };
        var typed = args.Length >= 3 && JSValueIsObject(ctx, args[0])
            && JSValueGetTypedArrayType(ctx, args[0]) is 3 or 4;
        if (typed && !dataForm)
        {
            errorName = "TypeError";
            error = "createImageData: dimensions must be finite numbers.";
            return null;
        }
        if (!CanvasImageSize(CanvasNum(ctx, args, typed ? 1 : 0), dataForm, out var width, out var widthError))
        {
            errorName = widthError;
            error = "createImageData: width is out of range.";
            return null;
        }
        if (!CanvasImageSize(CanvasNum(ctx, args, typed ? 2 : 1), dataForm, out var height, out var heightError))
        {
            errorName = heightError;
            error = "createImageData: height is out of range.";
            return null;
        }
        var rgba = typed ? CanvasReadTypedBytes(ctx, args[0], 4 * width * height) : new byte[4 * width * height];
        if (rgba is null)
        {
            errorName = "IndexSizeError";
            error = "createImageData: data length must equal 4*width*height.";
            return null;
        }
        return new CanvasImageDataState { Width = width, Height = height, Rgba = rgba };
    }

    // Path2D and ImageData install as real JS function wrappers
    // (the TextEncoder/FormData pattern), so typeof reports
    // 'function' like the browsers: the older
    // JSObjectMakeConstructor shape reports 'object' in this
    // engine. A constructor without new still returns the object
    // (the engine's accepted tradeoff, shared with FormData).
    private void InstallCanvasGlobals()
    {
        SetGlobal("__nctMakePath2D", MakeHostFunction("makePath2D"));
        SetGlobal("__nctMakeImageData", MakeHostFunction("makeImageData"));
        SetGlobal("Path2D", EvaluateFunction("(function Path2D(path) { return __nctMakePath2D(path); })"));
        SetGlobal("ImageData", EvaluateFunction("(function ImageData(a, b, c) { return __nctMakeImageData(a, b, c); })"));
        SetGlobal("createImageBitmap", MakeHostFunction("canvasCreateImageBitmapGlobal"));
    }

    private IntPtr CanvasMakePath2D(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        var state = new CanvasPath2DState();
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]))
        {
            var arg = args[0];
            if (Path2DOf(arg) is { } src) state.Ops.AddRange(src.Ops);
            else if (ToManagedString(ctx, arg) is { } text && CanvasParsePathData(text) is { } parsed) state.Ops.AddRange(parsed);
        }
        return BuildPath2DObject(state);
    }

    private IntPtr CanvasMakeImageData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        var state = CanvasParseImageDataArgs(ctx, args, dataForm: true, out var errorName, out var error);
        if (state is null)
        {
            if (error is not null) CanvasFail(host, errorName ?? "IndexSizeError", error);
            return JSValueMakeUndefined(ctx);
        }
        return BuildImageDataObject(state);
    }

    private static IntPtr CanvasFail(HostFunction host, string name, string message)
    {
        host.Bindings.pendingHostException = host.Bindings.MakeNamedError(name, message);
        return JSValueMakeUndefined(host.Bindings.context);
    }

    private static byte[]? CanvasReadTypedBytes(IntPtr ctx, IntPtr value, int expected)
    {
        if (value == IntPtr.Zero || !JSValueIsObject(ctx, value)) return null;
        var kind = JSValueGetTypedArrayType(ctx, value);
        if (kind != 3 && kind != 4) return null;
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, value, out _);
        var length = (long)JSObjectGetTypedArrayByteLength(ctx, value);
        if (ptr == IntPtr.Zero || length != expected) return null;
        var bytes = new byte[expected];
        Marshal.Copy(ptr, bytes, 0, expected);
        return bytes;
    }

    private IntPtr CanvasText(IntPtr ctx, HostFunction host, IntPtr[] args, bool stroke)
    {
        if (host.State is not CanvasState s || canvas is null || args.Length < 3) return JSValueMakeUndefined(ctx);
        var text = ToManagedString(ctx, args[0]) ?? "undefined";
        var x = CanvasNum(ctx, args, 1); var y = CanvasNum(ctx, args, 2);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return JSValueMakeUndefined(ctx);
        var maxWidth = double.PositiveInfinity;
        if (args.Length > 3 && !JSValueIsUndefined(ctx, args[3]))
        {
            maxWidth = CanvasNum(ctx, args, 3);
            if (double.IsNaN(maxWidth) || maxWidth <= 0) return JSValueMakeUndefined(ctx);
            if (!double.IsFinite(maxWidth)) maxWidth = double.PositiveInfinity;
        }
        if (stroke) canvas.StrokeText(s.Node.Id, text, x, y, maxWidth, CanvasStrokeOf(s), s.Font, s.TextAlign, s.TextBaseline, s.Direction);
        else canvas.FillText(s.Node.Id, text, x, y, maxWidth, CanvasFillOf(s), s.Font, s.TextAlign, s.TextBaseline, s.Direction);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasMeasureText(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        var text = args.Length > 0 ? ToManagedString(ctx, args[0]) ?? "undefined" : "";
        var metrics = canvas.MeasureText(text, s.Font);
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "width", JSValueMakeNumber(ctx, metrics.Width));
        SetProp(obj, "actualBoundingBoxLeft", JSValueMakeNumber(ctx, metrics.ActualBoundingBoxLeft));
        SetProp(obj, "actualBoundingBoxRight", JSValueMakeNumber(ctx, metrics.ActualBoundingBoxRight));
        SetProp(obj, "actualBoundingBoxTop", JSValueMakeNumber(ctx, metrics.ActualBoundingBoxTop));
        SetProp(obj, "actualBoundingBoxBottom", JSValueMakeNumber(ctx, metrics.ActualBoundingBoxBottom));
        SetProp(obj, "fontBoundingBoxAscent", JSValueMakeNumber(ctx, metrics.FontBoundingBoxAscent));
        SetProp(obj, "fontBoundingBoxDescent", JSValueMakeNumber(ctx, metrics.FontBoundingBoxDescent));
        SetProp(obj, "emHeightAscent", JSValueMakeNumber(ctx, metrics.EmHeightAscent));
        SetProp(obj, "emHeightDescent", JSValueMakeNumber(ctx, metrics.EmHeightDescent));
        SetProp(obj, "hangingBaseline", JSValueMakeNumber(ctx, metrics.HangingBaseline));
        SetProp(obj, "alphabeticBaseline", JSValueMakeNumber(ctx, metrics.AlphabeticBaseline));
        SetProp(obj, "ideographicBaseline", JSValueMakeNumber(ctx, metrics.IdeographicBaseline));
        return obj;
    }

    // drawImage(image, dx, dy), (image, dx, dy, dw, dh) and
    // (image, sx, sy, sw, sh, dx, dy, dw, dh). A canvas source
    // with no pixels raises InvalidStateError; unknown sources
    // and non-finite args are ignored, and a zero source or
    // destination size paints nothing.
    private IntPtr CanvasDrawImage(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null || args.Length < 3) return JSValueMakeUndefined(ctx);
        var source = CanvasResolveImageSource(ctx, args[0]);
        if (source is null) return JSValueMakeUndefined(ctx);
        if (TargetOf(args[0]) is { } target
            && string.Equals(target.Node.Name, "canvas", StringComparison.OrdinalIgnoreCase)
            && canvas.TryGetImageSize(source, out var sourceWidth, out var sourceHeight)
            && (sourceWidth == 0 || sourceHeight == 0))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("InvalidStateError", "drawImage: the source canvas has no image data.");
            return JSValueMakeUndefined(ctx);
        }
        double sx = 0, sy = 0, sw = 0, sh = 0, dx, dy, dw = 0, dh = 0;
        int form;
        if (args.Length >= 9)
        {
            form = 9;
            sx = CanvasNum(ctx, args, 1); sy = CanvasNum(ctx, args, 2);
            sw = CanvasNum(ctx, args, 3); sh = CanvasNum(ctx, args, 4);
            dx = CanvasNum(ctx, args, 5); dy = CanvasNum(ctx, args, 6);
            dw = CanvasNum(ctx, args, 7); dh = CanvasNum(ctx, args, 8);
            if (sw == 0 || sh == 0 || dw == 0 || dh == 0) return JSValueMakeUndefined(ctx);
        }
        else if (args.Length >= 5)
        {
            form = 5;
            dx = CanvasNum(ctx, args, 1); dy = CanvasNum(ctx, args, 2);
            dw = CanvasNum(ctx, args, 3); dh = CanvasNum(ctx, args, 4);
            if (dw == 0 || dh == 0) return JSValueMakeUndefined(ctx);
        }
        else
        {
            form = 3;
            dx = CanvasNum(ctx, args, 1); dy = CanvasNum(ctx, args, 2);
        }
        if (!double.IsFinite(sx) || !double.IsFinite(sy) || !double.IsFinite(sw) || !double.IsFinite(sh)
            || !double.IsFinite(dx) || !double.IsFinite(dy) || !double.IsFinite(dw) || !double.IsFinite(dh))
            return JSValueMakeUndefined(ctx);
        canvas.DrawImage(s.Node.Id, source, sx, sy, sw, sh, dx, dy, dw, dh, form, CanvasFillOf(s), s.Smoothing, s.SmoothingQuality);
        return JSValueMakeUndefined(ctx);
    }

    // getImageData(sx, sy, sw, sh): the coordinates are plain
    // doubles (non-finite raises TypeError); a zero width or
    // height raises IndexSizeError; negative sizes extend the
    // rectangle left/up; out-of-store pixels read as transparent
    // black.
    private IntPtr CanvasGetImageData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null || args.Length < 4) return JSValueMakeUndefined(ctx);
        var coords = Enumerable.Range(0, 4).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (coords.Any(v => !double.IsFinite(v)))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "getImageData: arguments must be finite.");
            return JSValueMakeUndefined(ctx);
        }
        var sx = (int)coords[0]; var sy = (int)coords[1];
        var sw = (int)coords[2]; var sh = (int)coords[3];
        if (sw == 0 || sh == 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "getImageData: width and height must not be zero.");
            return JSValueMakeUndefined(ctx);
        }
        if (sw < 0) { sx += sw; sw = -sw; }
        if (sh < 0) { sy += sh; sh = -sh; }
        var pixels = canvas.GetPixels(s.Node.Id, sx, sy, sw, sh);
        if (pixels is null) return JSValueMakeUndefined(ctx);
        return BuildImageDataObject(new CanvasImageDataState { Width = sw, Height = sh, Rgba = pixels });
    }

    // putImageData ignores the transform, clip, shadows, alpha
    // and compositing (pixels are replaced wholesale). The dirty
    // rectangle normalizes per the spec steps (negative sizes
    // shift inward, overhang shrinks, an empty result paints
    // nothing); non-finite arguments raise TypeError.
    private IntPtr CanvasPutImageData(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null || args.Length < 3) return JSValueMakeUndefined(ctx);
        if (ImageDataOf(args[0]) is not { } image) return JSValueMakeUndefined(ctx);
        var dx = CanvasNum(ctx, args, 1); var dy = CanvasNum(ctx, args, 2);
        if (!double.IsFinite(dx) || !double.IsFinite(dy))
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "putImageData: offsets must be finite.");
            return JSValueMakeUndefined(ctx);
        }
        double dirtyX = 0, dirtyY = 0, dirtyW = image.Width, dirtyH = image.Height;
        if (args.Length >= 7)
        {
            dirtyX = CanvasNum(ctx, args, 3); dirtyY = CanvasNum(ctx, args, 4);
            dirtyW = CanvasNum(ctx, args, 5); dirtyH = CanvasNum(ctx, args, 6);
            if (!double.IsFinite(dirtyX) || !double.IsFinite(dirtyY) || !double.IsFinite(dirtyW) || !double.IsFinite(dirtyH))
            {
                host.Bindings.pendingHostException = host.Bindings.MakeNamedError("TypeError", "putImageData: dirty rectangle must be finite.");
                return JSValueMakeUndefined(ctx);
            }
            if (dirtyW < 0) { dirtyX += dirtyW; dirtyW = -dirtyW; }
            if (dirtyH < 0) { dirtyY += dirtyH; dirtyH = -dirtyH; }
            if (dirtyX < 0) { dirtyW += dirtyX; dirtyX = 0; }
            if (dirtyY < 0) { dirtyH += dirtyY; dirtyY = 0; }
            if (dirtyX > image.Width) { dirtyX = image.Width; dirtyW = 0; }
            if (dirtyY > image.Height) { dirtyY = image.Height; dirtyH = 0; }
            dirtyW = Math.Min(dirtyW, image.Width - dirtyX);
            dirtyH = Math.Min(dirtyH, image.Height - dirtyY);
            if (dirtyW <= 0 || dirtyH <= 0) return JSValueMakeUndefined(ctx);
        }
        canvas.PutPixels(s.Node.Id, CanvasReadImageDataBytes(ctx, image), image.Width, image.Height, dx, dy, dirtyX, dirtyY, dirtyW, dirtyH);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasGetContextAttributes(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasState) return JSValueMakeUndefined(ctx);
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "alpha", JSValueMakeBoolean(ctx, true));
        SetProp(obj, "colorSpace", MakeString(ctx, "srgb"));
        SetProp(obj, "desynchronized", JSValueMakeBoolean(ctx, false));
        SetProp(obj, "willReadFrequently", JSValueMakeBoolean(ctx, false));
        return obj;
    }

    private IntPtr BuildBitmapObject(CanvasBitmapState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        state.Wrapper = obj;
        canvasBitmaps[obj] = state;
        SetProp(obj, "width", JSValueMakeNumber(context, state.Width));
        SetProp(obj, "height", JSValueMakeNumber(context, state.Height));
        SetProp(obj, "close", MakeHostFunction("canvasBitmapClose", state));
        return obj;
    }

    // createImageBitmap(canvas/img/bitmap): resolves pixels through
    // the bridge and hands back a settled promise. Resize options
    // are a named, recorded no-op; video sources return null. This
    // is a window global (spec-shaped), not a context method.
    private IntPtr CanvasCreateImageBitmapGlobal(IntPtr ctx, IntPtr[] args)
    {
        if (canvas is null || args.Length < 1)
            return SettledNativePromise(ctx, JSValueMakeNull(ctx), false);
        var source = CanvasResolveImageSource(ctx, args[0]);
        if (source is null || !canvas.TryGetSourcePixels(source, out var rgba, out var width, out var height) || rgba is null)
            return SettledNativePromise(ctx, JSValueMakeNull(ctx), false);
        var handle = canvas.RegisterPixels(rgba, width, height);
        if (handle.Length == 0) return SettledNativePromise(ctx, JSValueMakeNull(ctx), false);
        var bitmap = new CanvasBitmapState { HandleId = handle, Width = width, Height = height };
        return SettledNativePromise(ctx, BuildBitmapObject(bitmap), false);
    }

    private IntPtr CanvasBitmapClose(IntPtr ctx, HostFunction host)
    {
        if (host.State is CanvasBitmapState bitmap) bitmap.Closed = true;
        return JSValueMakeUndefined(ctx);
    }

    private static bool CanvasRecordArc(List<CanvasPathOp> ops, double x, double y, double r, double start, double end, bool ccw, out string? error)
    {
        error = null;
        if (r < 0) { error = "arc: radius is negative."; return false; }
        CanvasEnsureArcStart(ops, x + r * Math.Cos(start), y + r * Math.Sin(start));
        ops.Add(CanvasPathOp.Arc(x, y, r, start, end, ccw));
        return true;
    }

    private IntPtr CanvasP2DTo(IntPtr ctx, HostFunction host, IntPtr[] args, bool move)
    {
        if (host.State is not CanvasPath2DState state || args.Length < 2) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        if (!double.IsFinite(x) || !double.IsFinite(y)) return JSValueMakeUndefined(ctx);
        state.Ops.Add(new(move ? 'M' : 'L', x, y));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasP2DCurve(IntPtr ctx, HostFunction host, IntPtr[] args, char kind)
    {
        if (host.State is not CanvasPath2DState state) return JSValueMakeUndefined(ctx);
        int count = kind == 'C' ? 6 : 4;
        if (args.Length < count) return JSValueMakeUndefined(ctx);
        var values = Enumerable.Range(0, count).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (values.All(double.IsFinite))
            state.Ops.Add(new(kind, values[0], values[1], values[2], values[3], count == 6 ? values[4] : 0, count == 6 ? values[5] : 0));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasP2DArc(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasPath2DState state || args.Length < 5) return JSValueMakeUndefined(ctx);
        var values = Enumerable.Range(0, 5).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (values.Any(v => !double.IsFinite(v))) return JSValueMakeUndefined(ctx);
        if (!CanvasRecordArc(state.Ops, values[0], values[1], values[2], values[3], values[4],
            args.Length > 5 && JSValueToBoolean(ctx, args[5]), out var error))
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", error!);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasP2DArcTo(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasPath2DState state || args.Length < 5) return JSValueMakeUndefined(ctx);
        var values = Enumerable.Range(0, 5).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (values.Any(v => !double.IsFinite(v))) return JSValueMakeUndefined(ctx);
        if (values[4] < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "arcTo: radius is negative.");
            return JSValueMakeUndefined(ctx);
        }
        CanvasEnsureArcStart(state.Ops, values[0], values[1]);
        state.Ops.Add(new('O', values[0], values[1], values[2], values[3], values[4]));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasP2DEllipse(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasPath2DState state || args.Length < 7) return JSValueMakeUndefined(ctx);
        var values = Enumerable.Range(0, 7).Select(i => CanvasNum(ctx, args, i)).ToArray();
        if (values.Any(v => !double.IsFinite(v))) return JSValueMakeUndefined(ctx);
        if (values[2] < 0 || values[3] < 0)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("IndexSizeError", "ellipse: radius is negative.");
            return JSValueMakeUndefined(ctx);
        }
        CanvasEnsureArcStart(state.Ops,
            values[0] + values[2] * Math.Cos(values[4]) * Math.Cos(values[5]) - values[3] * Math.Sin(values[4]) * Math.Sin(values[5]),
            values[1] + values[2] * Math.Sin(values[4]) * Math.Cos(values[5]) + values[3] * Math.Cos(values[4]) * Math.Sin(values[5]));
        state.Ops.Add(CanvasPathOp.Ellipse(values[0], values[1], values[2], values[3], values[4], values[5], values[6],
            args.Length > 7 && JSValueToBoolean(ctx, args[7])));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasP2DRoundRect(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasPath2DState state || args.Length < 4) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        var w = CanvasNum(ctx, args, 2); var h = CanvasNum(ctx, args, 3);
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h))
            return JSValueMakeUndefined(ctx);
        (double X, double Y)[]? radii;
        try { radii = CanvasRoundRadii(ctx, args.Length > 4 ? args[4] : IntPtr.Zero); }
        catch (ArgumentException ex)
        {
            host.Bindings.pendingHostException = host.Bindings.MakeNamedError("RangeError", "roundRect: " + ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        if (radii is null) return JSValueMakeUndefined(ctx);
        CanvasRecordRoundRect(state.Ops, x, y, w, h, radii);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasP2DClosePath(IntPtr ctx, HostFunction host)
    {
        if (host.State is CanvasPath2DState state) state.Ops.Add(new('Z', 0, 0));
        return JSValueMakeUndefined(ctx);
    }

    // Maps an A/E op through the affine matrix (a..f) exactly via
    // conjugate diameters. False when the source is degenerate.
    private static bool CanvasTransformEllipse(CanvasPathOp op, double a, double b, double c, double d, double e, double f, out CanvasPathOp mapped)
    {
        mapped = default;
        var isArc = op.Kind == 'A';
        var erx = op.X2;
        var ery = isArc ? op.X2 : op.Y2;
        var rot = isArc ? 0 : op.X3;
        var start = isArc ? op.X3 : op.X4;
        var end = isArc ? op.X4 : op.Y4;
        if (erx <= 0 || ery <= 0 || !double.IsFinite(erx) || !double.IsFinite(ery)) return false;
        var cr = Math.Cos(rot); var sr = Math.Sin(rot);
        // N = M * R(rot) * diag(erx, ery), columns p1 and p2.
        var p1x = (a * cr + c * sr) * erx; var p1y = (b * cr + d * sr) * erx;
        var p2x = (a * -sr + c * cr) * ery; var p2y = (b * -sr + d * cr) * ery;
        var p1sq = p1x * p1x + p1y * p1y;
        var p2sq = p2x * p2x + p2y * p2y;
        var pq = p1x * p2x + p1y * p2y;
        var sum = p1sq + p2sq;
        var detN = (a * d - b * c) * erx * ery;
        var disc = Math.Sqrt(Math.Max(0, sum * sum - 4 * detN * detN));
        var nrx = Math.Sqrt(Math.Max(0, (sum + disc) / 2));
        var nry = Math.Sqrt(Math.Max(0, (sum - disc) / 2));
        if (nrx < 1e-12 || nry < 1e-12) return false;
        var theta = 0.5 * Math.Atan2(2 * pq, p1sq - p2sq);
        var tc = Math.Cos(theta); var ts = Math.Sin(theta);
        double Map(double t)
        {
            var wx = p1x * Math.Cos(t) + p2x * Math.Sin(t);
            var wy = p1y * Math.Cos(t) + p2y * Math.Sin(t);
            return Math.Atan2((-wx * ts + wy * tc) / nry, (wx * tc + wy * ts) / nrx);
        }
        var flip = a * d - b * c < 0;
        mapped = CanvasPathOp.Ellipse(a * op.X + c * op.Y + e, b * op.X + d * op.Y + f,
            nrx, nry, theta, Map(start), Map(end), flip != op.Flag);
        return true;
    }

    // addPath(path): exact append. addPath(path, matrix): exact for
    // translation/scale/rotation/reflection; skew with arc segments
    // is a pilot-grade approximation (centers/controls exact, radii
    // mean-scaled), noted here and pinned only for the exact cases.
    private IntPtr CanvasP2DAddPath(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasPath2DState state || args.Length < 1) return JSValueMakeUndefined(ctx);
        if (Path2DOf(args[0]) is not { } src) return JSValueMakeUndefined(ctx);
        if (args.Length < 2 || !CanvasReadMatrix(ctx, args[1], out var a, out var b, out var c, out var d, out var e, out var f)
            || (a == 1 && b == 0 && c == 0 && d == 1 && e == 0 && f == 0))
        {
            state.Ops.AddRange(src.Ops);
            return JSValueMakeUndefined(ctx);
        }
        var sa = Math.Sqrt(a * a + b * b);
        var sb = Math.Sqrt(c * c + d * d);
        double Tx(double x, double y) => a * x + c * y + e;
        double Ty(double x, double y) => b * x + d * y + f;
        foreach (var op in src.Ops)
        {
            switch (op.Kind)
            {
                case 'M':
                case 'L':
                    state.Ops.Add(op with { X = Tx(op.X, op.Y), Y = Ty(op.X, op.Y) });
                    break;
                case 'Q':
                    state.Ops.Add(op with { X = Tx(op.X, op.Y), Y = Ty(op.X, op.Y), X2 = Tx(op.X2, op.Y2), Y2 = Ty(op.X2, op.Y2) });
                    break;
                case 'C':
                    state.Ops.Add(op with
                    {
                        X = Tx(op.X, op.Y), Y = Ty(op.X, op.Y),
                        X2 = Tx(op.X2, op.Y2), Y2 = Ty(op.X2, op.Y2),
                        X3 = Tx(op.X3, op.Y3), Y3 = Ty(op.X3, op.Y3),
                    });
                    break;
                case 'R':
                    if (b == 0 && c == 0)
                    {
                        var nx = Tx(op.X, op.Y); var ny = Ty(op.X, op.Y);
                        var nw = op.X2 * a; var nh = op.Y2 * d;
                        if (nw < 0) { nx += nw; nw = -nw; }
                        if (nh < 0) { ny += nh; nh = -nh; }
                        state.Ops.Add(new('R', nx, ny, nw, nh));
                    }
                    else
                    {
                        var x = op.X; var y = op.Y; var w = op.X2; var h = op.Y2;
                        state.Ops.Add(new('M', Tx(x, y), Ty(x, y)));
                        state.Ops.Add(new('L', Tx(x + w, y), Ty(x + w, y)));
                        state.Ops.Add(new('L', Tx(x + w, y + h), Ty(x + w, y + h)));
                        state.Ops.Add(new('L', Tx(x, y + h), Ty(x, y + h)));
                        state.Ops.Add(new('Z', 0, 0));
                    }
                    break;
                case 'O':
                    // Control points transform exactly; the radius is
                    // exact under similarity and mean-scaled
                    // otherwise (pilot-grade approximation).
                    state.Ops.Add(op with
                    {
                        X = Tx(op.X, op.Y), Y = Ty(op.X, op.Y),
                        X2 = Tx(op.X2, op.Y2), Y2 = Ty(op.X2, op.Y2),
                        X3 = op.X3 * (sa + sb) / 2,
                    });
                    break;
                case 'A':
                case 'E':
                    // Exact under any affine map via conjugate
                    // diameters: the source ellipse (center, radii,
                    // rotation) maps to another ellipse whose axes
                    // come from N = M * R(rot) * diag(rx, ry).
                    if (CanvasTransformEllipse(op, a, b, c, d, e, f, out var ellipse))
                        state.Ops.Add(ellipse);
                    else
                        state.Ops.Add(new('L', Tx(op.X, op.Y), Ty(op.X, op.Y)));
                    break;
                default:
                    state.Ops.Add(op);
                    break;
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    // label.control: the label's labeled control (null on non-label
    // elements and when the association does not resolve).
    private static IntPtr GetLabelControl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !LabelAssociation.IsLabel(target.Node)) return JSValueMakeNull(ctx);
        var control = LabelAssociation.LabeledControl(target.Bindings.DocOf(target), target.Node);
        return control is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(control);
    }

    // control.labels: the labels whose labeled control is this
    // element, in tree order (empty on other elements).
    private static IntPtr GetLabels(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var labels = LabelAssociation.LabelsFor(target.Bindings.DocOf(target), target.Node).Select(n => target.Bindings.WrapNode(n)).ToArray();
        return target.Bindings.MakeArray(labels);
    }

    private static ClassListTarget? ClassListTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return (ClassListTarget)GCHandle.FromIntPtr(priv).Target!;
    }

    private static IntPtr GetClassList(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        // SameObject per element (iframes block-out): the control
        // key namespaces scoped nodes, so a child element's list
        // never collides with a page element's.
        var key = bindings.ControlKeyOf(target);
        if (bindings.classLists.TryGetValue(key, out var cached)) return cached;
        var handle = GCHandle.Alloc(new ClassListTarget(target));
        var list = JSObjectMake(ctx, bindings.classListClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(ctx, list);
        bindings.classLists[key] = list;
        return list;
    }

    /// <summary>The iframe sandbox token set as a live DOMTokenList
    /// (block-out): parsed tokens as data, on the shared token-list
    /// machinery. SameObject per element via the control key.</summary>
    private static IntPtr GetSandbox(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        var key = bindings.ControlKeyOf(target);
        if (bindings.sandboxLists.TryGetValue(key, out var cached)) return cached;
        var handle = GCHandle.Alloc(new ClassListTarget(target, "sandbox"));
        var list = JSObjectMake(ctx, bindings.classListClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(ctx, list);
        bindings.sandboxLists[key] = list;
        return list;
    }

    // The token set is the ordered-set parse of the class
    // attribute: duplicates collapse at parse (Chrome: class="x x
    // y" has classList.length 2), and every read re-parses the
    // live attribute, so the list is live by construction.
    private static List<string> ClassesOf(BrowserDocument.Node node) =>
        (node.GetAttribute("class") ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The sandbox token set (iframes block-out): the spec's
    /// ASCII-whitespace split of the sandbox attribute, deduplicated
    /// like an ordered set. The full token list (all thirteen
    /// keywords) parses here; enforcement beyond the de-facto
    /// script suppression is a named gap (checklist flags F1/F4).</summary>
    private static List<string> SandboxTokensOf(BrowserDocument.Node node) =>
        (node.GetAttribute("sandbox") ?? "").Split([' ', '\t', '\n', '\f', '\r'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The live tokens for a token-list target: class or
    /// sandbox, re-parsed from the attribute on every access.</summary>
    private static List<string> TokensOf(ClassListTarget target) =>
        target.Attribute == "sandbox" ? SandboxTokensOf(target.Element.Node) : ClassesOf(target.Element.Node);

    /// <summary>Writes a token list back to its attribute in the
    /// element's own document scope (iframes block-out): a scoped
    /// element's list writes the child store, never the page store.</summary>
    private static void SetTokenList(ClassListTarget target, List<string> tokens)
    {
        var doc = target.Element.Bindings.DocOf(target.Element);
        if (tokens.Count == 0) doc.RemoveAttribute(target.Element.Node, target.Attribute);
        else doc.SetAttribute(target.Element.Node, target.Attribute, string.Join(" ", tokens));
    }

    // DOMTokenList as a dedicated callback class (the
    // NamedNodeMap / LiveCollection shape): the class attribute
    // is the storage -- ClassesOf re-reads (and dedups) it on
    // every access, so length / indexed access / item / value are
    // live, and the realm Array iterator installed on
    // DOMTokenList.prototype reads them step by step, which is
    // Chrome's mutation-during-iteration semantics. replace /
    // supports are not implemented (recorded remainder); add /
    // remove keep their pre-existing single-token behaviour.
    private IntPtr CreateClassListClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            attributes = 1,
            className = AllocUtf8("DOMTokenList"),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasClassListProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getClassListProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(setClassListProperty),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private static bool ClassListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        var target = ClassListTargetOf(obj);
        if (target is null) return false;
        var prop = FromName(name);
        if (prop is "length" or "item" or "value" or "toString" or "add" or "remove" or "contains" or "toggle") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)TokensOf(target).Count;
    }

    private static IntPtr ClassListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(obj);
        if (target is null) return IntPtr.Zero;
        var bindings = target.Element.Bindings;
        var prop = FromName(name);
        var classes = TokensOf(target);
        switch (prop)
        {
            case "length": return JSValueMakeNumber(ctx, classes.Count);
            case "value": return MakeString(ctx, string.Join(" ", classes));
            case "item":
                return target.ItemFn = target.ItemFn != IntPtr.Zero ? target.ItemFn : bindings.MakeHostFunction("classListItem", target);
            case "toString":
                return target.ToStringFn = target.ToStringFn != IntPtr.Zero ? target.ToStringFn : bindings.MakeHostFunction("classListToString", target);
            case "add":
                return target.AddFn = target.AddFn != IntPtr.Zero ? target.AddFn : bindings.MakeHostFunction("classListAdd", target);
            case "remove":
                return target.RemoveFn = target.RemoveFn != IntPtr.Zero ? target.RemoveFn : bindings.MakeHostFunction("classListRemove", target);
            case "contains":
                return target.ContainsFn = target.ContainsFn != IntPtr.Zero ? target.ContainsFn : bindings.MakeHostFunction("classListContains", target);
            case "toggle":
                return target.ToggleFn = target.ToggleFn != IntPtr.Zero ? target.ToggleFn : bindings.MakeHostFunction("classListToggle", target);
        }
        if (IsCanonicalIndex(prop, out var index))
            return index < (uint)classes.Count ? MakeString(ctx, classes[(int)index]) : IntPtr.Zero;
        return IntPtr.Zero;
    }

    private static bool ClassListSetProperty(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(obj);
        if (target is null) return false;
        if (FromName(name) != "value") return false;
        var tokens = ToManagedString(ctx, value).Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
        SetTokenList(target, tokens);
        return true;
    }

    private IntPtr ClassListAddCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeUndefined(ctx);
        var exception = IntPtr.Zero;
        Guard(ctx, ref exception, () =>
        {
            var classes = TokensOf(target);
            var name = ToManagedString(ctx, args[0]);
            if (!classes.Contains(name)) { classes.Add(name); SetTokenList(target, classes); }
        });
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr ClassListRemoveCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeUndefined(ctx);
        var exception = IntPtr.Zero;
        Guard(ctx, ref exception, () =>
        {
            var classes = TokensOf(target);
            if (classes.Remove(ToManagedString(ctx, args[0]))) SetTokenList(target, classes);
        });
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr ClassListContainsCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, TokensOf(target).Contains(ToManagedString(ctx, args[0])));
    }

    private IntPtr ClassListToggleCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeBoolean(ctx, false);
        var token = ToManagedString(ctx, args[0]);
        // DOM's toggle steps begin with token validation, ahead of
        // any force handling: the empty token throws a SyntaxError
        // DOMException and a token containing ASCII whitespace an
        // InvalidCharacterError (Chrome 158 measured, section 280).
        // Before this section the force argument was ignored
        // entirely: toggle(name, false) on an absent class ADDED it
        // (and toggle(name, true) on a present class removed it).
        if (token.Length == 0)
        {
            pendingHostException = MakeCssomDOMException(ctx, "SyntaxError", "Failed to execute 'toggle' on 'DOMTokenList': The token provided must not be empty.");
            return JSValueMakeUndefined(ctx);
        }
        if (token.IndexOfAny([' ', '\t', '\n', '\f', '\r']) >= 0)
        {
            pendingHostException = MakeCssomDOMException(ctx, "InvalidCharacterError", $"Failed to execute 'toggle' on 'DOMTokenList': The token provided ('{token}') contains HTML space characters, which are not valid in tokens.");
            return JSValueMakeUndefined(ctx);
        }
        // An undefined force is "not given" (the toggle arm); any
        // other value converts to boolean (null, 0 and "" are
        // false; "yes", 1 and {} are true -- Chrome 158 measured).
        bool forceGiven = args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]);
        bool force = forceGiven && JSValueToBoolean(ctx, args[1]);
        bool present = false;
        var exception = IntPtr.Zero;
        Guard(ctx, ref exception, () =>
        {
            var classes = TokensOf(target);
            bool has = classes.Contains(token);
            if (has && (!forceGiven || !force))
            {
                classes.Remove(token);
                SetTokenList(target, classes);
                present = false;
            }
            else if (!has && (!forceGiven || force))
            {
                classes.Add(token);
                SetTokenList(target, classes);
                present = true;
            }
            else present = has;
        });
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return JSValueMakeBoolean(ctx, present);
    }

    private IntPtr ClassListItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var classes = TokensOf(target);
        var index = (int)JSValueToNumber(ctx, args[0], out _);
        return (uint)index < (uint)classes.Count ? MakeString(ctx, classes[index]) : JSValueMakeNull(ctx);
    }

    private IntPtr ClassListToStringCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target) return MakeString(ctx, "");
        return MakeString(ctx, string.Join(" ", TokensOf(target)));
    }
}

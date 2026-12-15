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

    // ---- geometry and layout observers (API programme, slice 5) ------

    //
    // getBoundingClientRect and the window metrics read the layout
    // bridge (the current snapshot plus the shell-reported scroll
    // offset). ResizeObserver and IntersectionObserver recompute
    // on layout notifications — the view queues one after every
    // new layout and every scroll change — and deliver only
    // changes, plus the initial observation. Roots are the
    // viewport or an element; rootMargin accepts px and %.

    /// <summary>Installs the CSS Geometry Interfaces surface
    /// (slice 111): DOMPoint(ReadOnly), DOMRect(ReadOnly), DOMQuad
    /// and DOMMatrix(ReadOnly) as real JS classes. The math-heavy
    /// parts (4x4 multiply, transform-list parsing, inversion) live
    /// in the evaluated setup class source below, so instances get
    /// the right prototype/constructor names and native instanceof
    /// for free; host-side rect construction goes through the
    /// captured originals.</summary>
    private void InstallGeometryTypes()
    {
        var source = JSStringCreateWithUTF8CString(GeometrySetupSource);
        IntPtr result;
        try
        {
            result = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out var exception);
            if (exception != IntPtr.Zero || result == IntPtr.Zero || !JSValueIsObject(context, result)) return;
        }
        finally { JSStringRelease(source); }
        domPointReadOnlyCtor = CaptureGeometryCtor(result, "DOMPointReadOnly");
        domPointCtor = CaptureGeometryCtor(result, "DOMPoint");
        domRectReadOnlyCtor = CaptureGeometryCtor(result, "DOMRectReadOnly");
        domRectCtor = CaptureGeometryCtor(result, "DOMRect");
        domQuadCtor = CaptureGeometryCtor(result, "DOMQuad");
        domMatrixReadOnlyCtor = CaptureGeometryCtor(result, "DOMMatrixReadOnly");
        domMatrixCtor = CaptureGeometryCtor(result, "DOMMatrix");
    }

    private IntPtr CaptureGeometryCtor(IntPtr holder, string name)
    {
        var ctor = GetNamedProp(context, holder, name);
        if (ctor == IntPtr.Zero || !IsFunctionValue(context, ctor)) return IntPtr.Zero;
        JSValueProtect(context, ctor);
        SetGlobal(name, ctor);
        return ctor;
    }

    private void InstallGeometryAndObservers()
    {
        InstallWindowMetrics();
        InstallGeometryTypes();
        intersectionObserverClass = CreateClass("NctIntersectionObserver", [],
        [
            ("observe", callIoObserve, 0),
            ("unobserve", callIoUnobserve, 0),
            ("disconnect", callIoDisconnect, 0),
            ("takeRecords", callIoTakeRecords, 0)
        ]);
        resizeObserverClass = CreateClass("NctResizeObserver", [],
        [
            ("observe", callRoObserve, 0),
            ("unobserve", callRoUnobserve, 0),
            ("disconnect", callRoDisconnect, 0),
            ("takeRecords", callRoTakeRecords, 0)
        ]);
        SetGlobal("__nctMakeIntersectionObserver", MakeHostFunction("makeIntersectionObserver"));
        SetGlobal("__nctMakeResizeObserver", MakeHostFunction("makeResizeObserver"));
        SetGlobal("IntersectionObserver", EvaluateFunction("(function IntersectionObserver(callback, options) { return __nctMakeIntersectionObserver(callback, options); })"));
        SetGlobal("ResizeObserver", EvaluateFunction("(function ResizeObserver(callback) { return __nctMakeResizeObserver(callback); })"));
    }

    /// <summary>innerWidth/innerHeight/scrollX/scrollY (and the
    /// pageXOffset/pageYOffset aliases) as accessor properties on
    /// the global object, defined natively like window.location:
    /// their values move with the viewport, so plain values would
    /// go stale.</summary>
    private void InstallWindowMetrics()
    {
        foreach (var name in new[] { "innerWidth", "innerHeight", "scrollX", "scrollY", "pageXOffset", "pageYOffset", "outerWidth", "outerHeight", "devicePixelRatio" })
        {
            var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(descriptor, "get", MakeHostFunction("metric." + name));
            SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
            SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
            var objectCtor = GetGlobalProp("Object");
            var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
            var global = JSContextGetGlobalObject(context);
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.WriteIntPtr(args, 0, global);
                Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
                Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
                JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
            }
            finally { Marshal.FreeHGlobal(args); }
        }
    }

    private double ViewportMetric(string name)
    {
        var viewport = layout?.GetViewportRect() ?? (0, 0, 1024, 768);
        return name switch
        {
            "innerWidth" => viewport.Item3,
            "innerHeight" => viewport.Item4,
            // Section 280: the window-geometry family. The
            // shell's window IS the viewport (no separate
            // chrome thickness is modelled), so the outer size
            // is the viewport size -- the equality headless
            // Chrome reports. devicePixelRatio is 1: layout,
            // paint and captures all run at scale 1.
            "outerWidth" => viewport.Item3,
            "outerHeight" => viewport.Item4,
            "devicePixelRatio" => 1,
            "scrollX" or "pageXOffset" => viewport.Item1,
            "scrollY" or "pageYOffset" => viewport.Item2,
            _ => 0,
        };
    }

    private RectD ViewportRectD() =>
        layout?.GetViewportRect() is { } v ? new RectD(v.X, v.Y, v.Width, v.Height) : new RectD(0, 0, 1024, 768);

    /// <summary>Rect-shaped layout answers (slice 111): genuine
    /// DOMRect instances built through the captured original
    /// constructor, so `instanceof DOMRect` holds. The plain-object
    /// shape below is only the fallback when geometry setup
    /// failed; it preserves the same numeric properties.</summary>
    private IntPtr MakeRectObject(RectD rect)
    {
        if (domRectCtor != IntPtr.Zero)
        {
            var args = new[]
            {
                JSValueMakeNumber(context, rect.X),
                JSValueMakeNumber(context, rect.Y),
                JSValueMakeNumber(context, rect.Width),
                JSValueMakeNumber(context, rect.Height),
            };
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * args.Length);
            try
            {
                Marshal.Copy(args, 0, buffer, args.Length);
                var obj = JSObjectCallAsConstructor(context, domRectCtor, (nuint)args.Length, buffer, out var exception);
                if (exception == IntPtr.Zero && obj != IntPtr.Zero) return obj;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return MakePlainRectObject(rect);
    }

    private IntPtr MakePlainRectObject(RectD rect)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "x", JSValueMakeNumber(context, rect.X));
        SetProp(obj, "y", JSValueMakeNumber(context, rect.Y));
        SetProp(obj, "width", JSValueMakeNumber(context, rect.Width));
        SetProp(obj, "height", JSValueMakeNumber(context, rect.Height));
        SetProp(obj, "top", JSValueMakeNumber(context, rect.Y));
        SetProp(obj, "left", JSValueMakeNumber(context, rect.X));
        SetProp(obj, "right", JSValueMakeNumber(context, rect.Right));
        SetProp(obj, "bottom", JSValueMakeNumber(context, rect.Bottom));
        return obj;
    }

    /// <summary>The element's client rect: its document-space
    /// border box shifted into viewport coordinates.</summary>
    private RectD ClientRectOf(BrowserDocument.Node node)
    {
        var viewport = ViewportRectD();
        // Script measurement reads the painted box: the union
        // mapped through the composed transform map (the lead
        // this item fixes: the map was stored but never applied
        // here). Hosts without a transform map answer the plain
        // border box through the bridge default.
        return layout?.GetTransformedBorderBoxRect(node.Id) is { } r
            ? new RectD(r.X - viewport.X, r.Y - viewport.Y, r.Width, r.Height)
            : new RectD(0, 0, 0, 0);
    }

    private static IntPtr CallGetBoundingClientRect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        return target is null ? JSValueMakeUndefined(ctx) : target.Bindings.MakeRectObject(target.Bindings.ClientRectOf(target.Node));
    }

    private static IntPtr CallGetClientRects(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        return bindings.layout?.GetBorderBoxRect(target.Node.Id) is null
            ? bindings.MakeArray([])
            : bindings.MakeArray([bindings.MakeRectObject(bindings.ClientRectOf(target.Node))]);
    }

    /// <summary>Document.elementFromPoint / elementsFromPoint
    /// (A3.3, new): hit-testing over the layout bridge's border
    /// boxes in viewport coordinates. Candidates are the
    /// document's light-tree elements with non-empty rects
    /// containing the point; the topmost is the LAST in document
    /// order (the paint-order approximation this subset keeps --
    /// no stacking-context resolution). Without a layout bridge
    /// every rect is zero and the answer is honestly empty: null
    /// and [] respectively. Shadow content is not a candidate;
    /// its host is, which is the retargeted answer.</summary>
    private List<BrowserDocument.Node> ElementsFromPoint(double x, double y)
    {
        var hits = new List<BrowserDocument.Node>();
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            var rect = ClientRectOf(node);
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            if (x >= rect.X && x < rect.X + rect.Width && y >= rect.Y && y < rect.Y + rect.Height) hits.Add(node);
        }
        hits.Reverse();
        return hits;
    }

    private IntPtr CallElementFromPoint(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var x = count >= 1 ? JSValueToNumber(ctx, ReadArg(arguments, 0), out _) : 0;
        var y = count >= 2 ? JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : 0;
        var hits = ElementsFromPoint(x, y);
        return hits.Count == 0 ? JSValueMakeNull(ctx) : WrapNode(hits[0]);
    }

    private IntPtr CallElementsFromPoint(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var x = count >= 1 ? JSValueToNumber(ctx, ReadArg(arguments, 0), out _) : 0;
        var y = count >= 2 ? JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : 0;
        return MakeArray(ElementsFromPoint(x, y).Select(n => WrapNode(n)).ToArray());
    }

    // ---- observers ----

    private IntPtr MakeIntersectionObserverObject(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1 || !IsFunctionValue(ctx, args[0]))
        {
            exception = MakeNamedError("TypeError", "IntersectionObserver requires a callback.");
            return JSValueMakeUndefined(ctx);
        }
        var state = new IntersectionObserverState { Bindings = this, Callback = args[0], Self = IntPtr.Zero };
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var options = args[1];
            var root = GetNamedProp(ctx, options, "root");
            if (root != IntPtr.Zero && !JSValueIsUndefined(ctx, root) && !JSValueIsNull(ctx, root))
                state.Root = TargetOf(root)?.Node;
            var threshold = GetNamedProp(ctx, options, "threshold");
            if (threshold != IntPtr.Zero && !JSValueIsUndefined(ctx, threshold))
            {
                var values = new List<double>();
                if (JSValueIsNumber(ctx, threshold)) values.Add(JSValueToNumber(ctx, threshold, out _));
                else if (JSValueIsObject(ctx, threshold))
                {
                    var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, threshold, "length"), out _);
                    for (int i = 0; i < length; i++) values.Add(JSValueToNumber(ctx, JSObjectGetPropertyAtIndex(ctx, threshold, (uint)i, out _), out _));
                }
                if (values.Count > 0)
                {
                    if (values.Any(v => v < 0 || v > 1))
                    {
                        exception = MakeNamedError("RangeError", "IntersectionObserver thresholds must be between 0 and 1.");
                        return JSValueMakeUndefined(ctx);
                    }
                    state.Thresholds = values.OrderBy(v => v).ToArray();
                }
            }
            var margin = GetNamedProp(ctx, options, "rootMargin");
            if (margin != IntPtr.Zero && JSValueIsString(ctx, margin))
                state.Margins = ParseRootMargin(ToManagedString(ctx, margin));
        }
        JSValueProtect(ctx, state.Callback);
        var obj = JSObjectMake(ctx, intersectionObserverClass, GCHandle.ToIntPtr(GCHandle.Alloc(new IntersectionObserverHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        intersectionObservers.Add(state);
        return obj;
    }

    private static (double Value, bool Percent)[] ParseRootMargin(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        (double, bool) One(string part) =>
            part.EndsWith('%') && double.TryParse(part[..^1], out var pct) ? (pct, true)
            : part.EndsWith("px", StringComparison.OrdinalIgnoreCase) && double.TryParse(part[..^2], out var px) ? (px, false)
            : (0, false);
        var values = parts.Select(One).ToArray();
        return values.Length switch
        {
            1 => [values[0], values[0], values[0], values[0]],
            2 => [values[0], values[1], values[0], values[1]],
            3 => [values[0], values[1], values[2], values[1]],
            >= 4 => values[..4],
            _ => [(0, false), (0, false), (0, false), (0, false)],
        };
    }

    private IntPtr MakeResizeObserverObject(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 1 || !IsFunctionValue(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var state = new ResizeObserverState { Bindings = this, Callback = args[0], Self = IntPtr.Zero };
        JSValueProtect(ctx, state.Callback);
        var obj = JSObjectMake(ctx, resizeObserverClass, GCHandle.ToIntPtr(GCHandle.Alloc(new ResizeObserverHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        resizeObservers.Add(state);
        return obj;
    }

    private static IntersectionObserverState? IoOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as IntersectionObserverHolder)?.State;
    }

    private static ResizeObserverState? RoOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as ResizeObserverHolder)?.State;
    }

    private static IntPtr CallIoObserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (IoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
        {
            state.Targets[target.Node.Id] = new ObservedTarget { Node = target.Node, Wrapper = ReadArg(arguments, 0) };
            state.Bindings.scheduler.Post(() => state.Bindings.NotifyLayoutChanged());
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIoUnobserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (IoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
            state.Targets.Remove(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIoDisconnect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        IoOf(thisObject)?.Targets.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIoTakeRecords(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return IoOf(thisObject) is { } state ? state.Bindings.MakeArray([]) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoObserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
        {
            state.Targets[target.Node.Id] = new ObservedTarget { Node = target.Node, Wrapper = ReadArg(arguments, 0) };
            state.Bindings.scheduler.Post(() => state.Bindings.NotifyLayoutChanged());
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoUnobserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
            state.Targets.Remove(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoDisconnect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        RoOf(thisObject)?.Targets.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoTakeRecords(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return RoOf(thisObject) is { } state ? state.Bindings.MakeArray([]) : JSValueMakeUndefined(ctx);
    }

    /// <summary>Recomputes every live observer against the current
    /// snapshot and delivers the changes. Runs on the engine's
    /// task queue (observe posts one; the view queues one after
    /// each new layout and each scroll change).</summary>
    internal void NotifyLayoutChanged()
    {
        if (disposed) return;
        // Provisional (prefix) publication is silent to observers (Step 2
        // contract: presentation is scriptless-settled only): drop the
        // notification before any geometry read — reads can commit through
        // EnsureComplete — and without arming the dedup state, so the
        // complete checkpoint still notifies.
        if (layout?.IsProvisionalEngaged == true) return;
        foreach (var state in intersectionObservers.ToArray()) DeliverIntersection(state);
        foreach (var state in resizeObservers.ToArray()) DeliverResize(state);
        DeliverMediaQueryChanges();
    }

    private void InvokeObserverCallback(IntPtr callback, IntPtr observerSelf, List<IntPtr> entries)
    {
        var args = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(args, MakeArray(entries.ToArray()));
            Marshal.WriteIntPtr(args, IntPtr.Size, observerSelf);
            JSObjectCallAsFunction(context, callback, JSContextGetGlobalObject(context), 2, args, out var ex);
            if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void DeliverIntersection(IntersectionObserverState state)
    {
        if (state.Targets.Count == 0) return;
        var root = state.Root is { } rootNode
            ? (layout?.GetTransformedBorderBoxRect(rootNode.Id) is { } rr ? new RectD(rr.X, rr.Y, rr.Width, rr.Height) : new RectD(0, 0, 0, 0))
            : ViewportRectD();
        double Margin((double Value, bool Percent) margin, double basis) => margin.Percent ? margin.Value * basis / 100.0 : margin.Value;
        var expanded = new RectD(
            root.X - Margin(state.Margins[3], root.Width),
            root.Y - Margin(state.Margins[0], root.Height),
            root.Width + Margin(state.Margins[3], root.Width) + Margin(state.Margins[1], root.Width),
            root.Height + Margin(state.Margins[0], root.Height) + Margin(state.Margins[2], root.Height));
        var viewport = ViewportRectD();
        var entries = new List<IntPtr>();
        foreach (var target in state.Targets.Values)
        {
            var doc = layout?.GetTransformedBorderBoxRect(target.Node.Id) is { } r ? new RectD(r.X, r.Y, r.Width, r.Height) : new RectD(0, 0, 0, 0);
            var ix = Math.Max(doc.X, expanded.X);
            var iy = Math.Max(doc.Y, expanded.Y);
            var iw = Math.Min(doc.Right, expanded.Right) - ix;
            var ih = Math.Min(doc.Bottom, expanded.Bottom) - iy;
            var isIntersecting = iw >= 0 && ih >= 0 && (iw > 0 && ih > 0 || doc.Width * doc.Height == 0);
            if (!isIntersecting) { iw = 0; ih = 0; }
            var area = doc.Width * doc.Height;
            var ratio = area > 0 ? Math.Clamp(iw * ih / area, 0, 1) : isIntersecting ? 1 : 0;
            var bucket = isIntersecting ? state.Thresholds.Count(t => ratio >= t) : -1;
            var signature = bucket.ToString();
            if (target.Delivered && target.Signature == signature) continue;
            target.Delivered = true;
            target.Signature = signature;
            var entry = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(entry, "target", target.Wrapper);
            SetProp(entry, "boundingClientRect", MakeRectObject(new RectD(doc.X - viewport.X, doc.Y - viewport.Y, doc.Width, doc.Height)));
            SetProp(entry, "rootBounds", MakeRectObject(new RectD(expanded.X - viewport.X, expanded.Y - viewport.Y, expanded.Width, expanded.Height)));
            SetProp(entry, "intersectionRect", MakeRectObject(isIntersecting ? new RectD(ix - viewport.X, iy - viewport.Y, iw, ih) : new RectD(0, 0, 0, 0)));
            SetProp(entry, "isIntersecting", JSValueMakeBoolean(context, isIntersecting));
            SetProp(entry, "intersectionRatio", JSValueMakeNumber(context, ratio));
            SetProp(entry, "time", JSValueMakeNumber(context, clock.Elapsed.TotalMilliseconds));
            entries.Add(entry);
        }
        if (entries.Count > 0) InvokeObserverCallback(state.Callback, state.Self, entries);
    }

    private void DeliverResize(ResizeObserverState state)
    {
        if (state.Targets.Count == 0) return;
        var entries = new List<IntPtr>();
        foreach (var target in state.Targets.Values)
        {
            var size = layout?.GetBorderBoxRect(target.Node.Id);
            var width = size?.Width ?? 0;
            var height = size?.Height ?? 0;
            if (target.Delivered && target.Width == width && target.Height == height) continue;
            target.Delivered = true;
            target.Width = width;
            target.Height = height;
            var entry = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(entry, "target", target.Wrapper);
            var contentRect = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(contentRect, "x", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "y", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "width", JSValueMakeNumber(context, width));
            SetProp(contentRect, "height", JSValueMakeNumber(context, height));
            SetProp(contentRect, "top", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "left", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "right", JSValueMakeNumber(context, width));
            SetProp(contentRect, "bottom", JSValueMakeNumber(context, height));
            SetProp(entry, "contentRect", contentRect);
            var boxSize = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(boxSize, "inlineSize", JSValueMakeNumber(context, width));
            SetProp(boxSize, "blockSize", JSValueMakeNumber(context, height));
            SetProp(entry, "borderBoxSize", MakeArray([boxSize]));
            SetProp(entry, "contentBoxSize", MakeArray([boxSize]));
            entries.Add(entry);
        }
        if (entries.Count > 0) InvokeObserverCallback(state.Callback, state.Self, entries);
    }
}

using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Security.Cryptography;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.IndexedDb;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Scheduling;
using Nct.Browser.Rendering;
using Nct.Browser.Rendering.Isolation;
using Nct.Layout.Browser;
using SkiaSharp;

/// <summary>Section 88's page: a visible box, a tall spacer, a
/// below-fold box and a display:none box, all with exact sizes.</summary>
sealed class GeometryFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><head><style>
        html, body { margin: 0; padding: 0; }
        #vis { width: 120px; height: 40px; }
        #spacer { height: 2000px; }
        #far { width: 100px; height: 100px; }
        #hidden { display: none; width: 50px; height: 50px; }
        </style></head><body>
        <div id="vis"></div><div id="spacer"></div><div id="far"></div><div id="hidden"></div>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 10. offsetWidth / offsetHeight through the layout bridge --------
    internal static Task Section010()
    {
// ---- 10. offsetWidth / offsetHeight through the layout bridge --------
        return Task.CompletedTask;
    }

    // ---- 27. SVG geometry service (GEOMETRY-CONTRACT class 2): script
    internal static async Task Section027()
    {
// ---- 27. SVG geometry service (GEOMETRY-CONTRACT class 2): script
// getBBox() is answered by the paint layer's geometry service, not
// by layout fragments (SVG children have none, permanently).
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<div id=\"plain\">x</div>" +
        "<svg width=\"200\" height=\"200\" viewBox=\"0 0 100 100\">" +
        "<rect id=\"r\" x=\"10\" y=\"20\" width=\"30\" height=\"40\"/>" +
        "<circle id=\"c\" cx=\"50\" cy=\"50\" r=\"10\"/>" +
        "<path id=\"p\" d=\"M0 0 Q 15 30 30 0\"/>" +
        "<g id=\"g\" transform=\"translate(100 0)\"><rect x=\"10\" y=\"20\" width=\"30\" height=\"40\"/></g>" +
        "<g id=\"outer\"><g transform=\"translate(100 0)\"><rect x=\"10\" y=\"20\" width=\"30\" height=\"40\"/></g></g>" +
        "<use id=\"u\" href=\"#r\" x=\"5\" y=\"5\"/>" +
        "<g id=\"wrap\"><svg width=\"100\" height=\"100\" viewBox=\"10 10 10 10\"><rect x=\"10\" y=\"10\" width=\"5\" height=\"5\"/></svg></g>" +
        "</svg>"));
    sView.Relayout(1024);
    double BBox(string id, string prop) => sView.Evaluate($"document.getElementById('{id}').getBBox().{prop}") as double? ?? double.NaN;
    bool Near(double a, double b) => Math.Abs(a - b) < 0.01;
    Check(Near(BBox("r", "x"), 10) && Near(BBox("r", "y"), 20) && Near(BBox("r", "width"), 30) && Near(BBox("r", "height"), 40), "svg geometry: a rect reports its geometry bounds");
    Check(Near(BBox("c", "x"), 40) && Near(BBox("c", "width"), 20), "svg geometry: a circle reports its bounding square");
    Check(Near(BBox("p", "width"), 30) && Near(BBox("p", "height"), 15), "svg geometry: a path reports tight curve bounds, not control-point bounds (h=" + BBox("p", "height") + ")");
    Check(Near(BBox("g", "x"), 10) && Near(BBox("g", "width"), 30), "svg geometry: a group's own transform is excluded from its local bounds");
    Check(Near(BBox("outer", "x"), 110), "svg geometry: a descendant's transform applies inside an ancestor's bounds");
    Check(Near(BBox("u", "x"), 15) && Near(BBox("u", "y"), 25), "svg geometry: a use reports the referenced bounds at its x/y");
    Check(Near(BBox("wrap", "x"), 0) && Near(BBox("wrap", "width"), 50), "svg geometry: a nested svg's contents map through its viewBox (x=" + BBox("wrap", "x") + ", w=" + BBox("wrap", "width") + ")");
    Check(Equals(sView.Evaluate("typeof document.getElementById('plain').getBBox"), "undefined"), "svg geometry: getBBox is absent on a non-SVG element since S5 (it homes on SVGGraphicsElement.prototype; section 170 pins the new shape)");
    Console.WriteLine("Browser SVG geometry checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - SVG geometry checks not run");
    }

    // ---- 28. Dynamic selector state: the view feeds pointer and focus
    internal static async Task Section028()
    {
// ---- 28. Dynamic selector state: the view feeds pointer and focus
// state into the cascade, so :hover/:focus rules restyle the page
// (asserted through the fragments' font sizes: the page default
// normally, 40px under the dynamic rule).
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var dView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await dView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>a:hover { font-size: 40px } input:focus { font-size: 40px }</style>" +
        "<p><a id=\"lnk\" href=\"https://example.test/\">linktext</a></p>" +
        "<p><input id=\"fld\" type=\"text\"></p>"));
    var dDoc = dView.Document!;
    var dLink = dDoc.GetElementById("lnk")!;
    var dInput = dDoc.GetElementById("fld")!;
    double HeightOf(LayoutResult? layout, string nodeId) => layout!.Fragments.Where(f => f.SourceNodeId == nodeId).Select(f => f.BorderBox.Height).DefaultIfEmpty(0).Max();
    var dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dLink.Id) < 24 && HeightOf(dLayout, dInput.Id) < 40, "dynamic state: no :hover/:focus styles before any interaction (link h=" + HeightOf(dLayout, dLink.Id) + ", input h=" + HeightOf(dLayout, dInput.Id) + ")");
    var dLinkFrag = dLayout!.Fragments.First(f => f.SourceNodeId == dLink.Id);
    Check(dView.PointerMoved(dLinkFrag.BorderBox.X + 2, dLinkFrag.BorderBox.Y + 2), "dynamic state: moving the pointer over the link reports a hover change");
    dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dLink.Id) > 35, "dynamic state: the :hover rule applies while the pointer is over the link (h=" + HeightOf(dLayout, dLink.Id) + ")");
    Check(dView.PointerExited(), "dynamic state: the pointer leaving reports a change");
    dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dLink.Id) < 24, "dynamic state: the :hover rule clears when the pointer leaves");
    var dInputFrag = dLayout!.Fragments.First(f => f.SourceNodeId == dInput.Id);
    var qBaseGd30 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(dInputFrag.BorderBox.X + 2, dInputFrag.BorderBox.Y + 2);
    await InputSettled(dView, qBaseGd30);
    dLayout = dView.Relayout(800);
    Check(HeightOf(dLayout, dInput.Id) > 45, "dynamic state: clicking the input focuses it and the :focus rule applies (h=" + HeightOf(dLayout, dInput.Id) + ")");
    Console.WriteLine("Browser dynamic-state checks passed");
}
else Console.WriteLine("skip: JavaScriptCore or lexbor unavailable - dynamic-state checks not run");
    }

    // 88: geometry and layout observers (web-platform API
    internal static async Task Section088()
    {
// 88: geometry and layout observers (web-platform API
// programme, slice 5): getBoundingClientRect and the window
// metrics from the layout bridge; IntersectionObserver and
// ResizeObserver delivered on layout/scroll notifications.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var geoFetcher = new GeometryFetcher();
    var geoView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), geoFetcher), geoFetcher, pageCapabilities: networkGrant);
    await geoView.NavigateAsync(new Uri("https://geo.test/"));
    geoView.Relayout(1024, 768);
    string GEv(string script) => geoView.Evaluate(script) as string ?? "";
    bool GB(string script) => GEv(script) == "yes";
    // Regime-aware (Gate D completion, Report 9): observer/message
    // delivery is a queued task - with the owner claimed it lands
    // on the owner asynchronously, not inside PumpScriptTasks.
    // Poll the asserted outcome (bounded); the pump calls remain
    // as the synchronous regime's executor / claimed signal.
    async Task<bool> GW(string script, string expected)
    {
        for (int i = 0; i < 300; i++) { if (GEv(script) == expected) return true; geoView.PumpScriptTasks(); await Task.Delay(10); }
        return GEv(script) == expected;
    }

    Check(GB("(function(){ var r = document.getElementById('vis').getBoundingClientRect(); return (r.x === 0 && r.y === 0 && r.width === 120 && r.height === 40 && r.right === 120 && r.bottom === 40) ? 'yes' : 'no'; })()"), "88: getBoundingClientRect reads the laid-out border box");
    Check(GB("document.getElementById('far').getBoundingClientRect().y === 2040 ? 'yes' : 'no'"), "88: a below-fold element reports its document position");
    Check(GB("(function(){ var h = document.getElementById('hidden'); var r = h.getBoundingClientRect(); return (r.width === 0 && r.height === 0 && h.getClientRects().length === 0 && document.getElementById('vis').getClientRects().length === 1) ? 'yes' : 'no'; })()"), "88: a display:none element has no client rects");
    Check(GB("innerWidth === 1024 && innerHeight === 768 && scrollX === 0 && scrollY === 0 && pageYOffset === 0 ? 'yes' : 'no'"), "88: the window metrics read the viewport");

    geoView.Evaluate("window.__io = {}; var io = new IntersectionObserver(es => { for (var e of es) window.__io[e.target.id] = e.isIntersecting + '/' + e.intersectionRatio; }, { threshold: [0, 0.5, 1] }); io.observe(document.getElementById('vis')); io.observe(document.getElementById('far'));");
    geoView.PumpScriptTasks();
    Check(await GW("window.__io.vis + '|' + window.__io.far", "true/1|false/0"), "88: initial IntersectionObserver delivery separates visible from below-fold");
    geoView.SetScrollOffset(0, 2000);
    geoView.PumpScriptTasks();
    Check(await GW("window.__io.vis + '|' + window.__io.far", "false/0|true/1"), "88: scrolling re-delivers with flipped intersections");
    Check(GB("scrollY === 2000 && document.getElementById('far').getBoundingClientRect().y === 40 ? 'yes' : 'no'"), "88: client rects and scrollY follow the shell-reported offset");
    geoView.SetScrollOffset(0, 2090);
    geoView.PumpScriptTasks();
    Check(await GW("window.__io.far", "true/0.5"), "88: a half-visible target reports ratio 0.5");

    geoView.Evaluate("window.__ro = []; var ro = new ResizeObserver(es => { for (var e of es) window.__ro.push(e.contentRect.width + 'x' + e.contentRect.height); }); ro.observe(document.getElementById('vis'));");
    geoView.PumpScriptTasks();
    Check(await GW("window.__ro.join(',')", "120x40"), "88: ResizeObserver delivers the initial size");
    geoView.Evaluate("document.getElementById('vis').style.width = '200px';");
    geoView.Relayout(1024, 768);
    geoView.PumpScriptTasks();
    Check(await GW("window.__ro.join(',')", "120x40,200x40"), "88: a relayout after a size change delivers the new size");
    geoView.Dispose();
}
else Console.WriteLine("88: skipped (no Lexbor/JSC)");
    }

    // ---- 120. CSS Geometry Interfaces: DOMPoint/DOMRect/DOMQuad/DOMMatrix.
    internal static async Task Section120()
    {
// ---- 120. CSS Geometry Interfaces: DOMPoint/DOMRect/DOMQuad/DOMMatrix.
// The script-visible geometry types (Geometry Interfaces spec): the
// constructors live as real JS classes installed by the bindings'
// evaluated setup code, so prototype/constructor names and instanceof
// work natively; getBoundingClientRect/getClientRects build their
// answers through the captured DOMRect original. Hand-computed
// values below pin the 2D composition order (post-multiply:
// translate-then-scale scales the translation) and the derived-edge
// rules; 3D paths are pinned through storage/multiplication and a
// rotate3d/round-trip pair.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var geo111Fetch = new GeometryFetcher();
    using var geo111View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), geo111Fetch), geo111Fetch, pageCapabilities: networkGrant);
    await geo111View.NavigateAsync(new Uri("https://geo111.test/"));
    geo111View.Relayout(1024, 768);
    string E111(string script) => geo111View.Evaluate(script) as string ?? "";
    bool B111(string script) => E111(script) == "yes";
    string Probe111(string expr) => E111("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()");
    Check(B111("(function(){ return ['DOMPoint','DOMPointReadOnly','DOMRect','DOMRectReadOnly','DOMQuad','DOMMatrix','DOMMatrixReadOnly'].every(function(n){ return typeof window[n] === 'function' && window[n] === globalThis[n]; }) ? 'yes' : 'no'; })()"),
        "120: window exposes all seven geometry constructors as globals");
    Check(Probe111("DOMPoint.name + '|' + DOMRect.name + '|' + DOMQuad.name + '|' + DOMMatrix.name") == "DOMPoint|DOMRect|DOMQuad|DOMMatrix",
        "120: the constructor functions carry the spec names");
    Check(B111("(function(){ return (new DOMPoint() instanceof DOMPoint) && (new DOMPoint() instanceof DOMPointReadOnly) && !(new DOMPointReadOnly() instanceof DOMPoint) && (new DOMRect() instanceof DOMRectReadOnly) && !(new DOMRectReadOnly() instanceof DOMRect) && (new DOMMatrix() instanceof DOMMatrixReadOnly) ? 'yes' : 'no'; })()"),
        "120: mutable/readonly pairs chain by prototype with no upcast");
    Check(Probe111("Object.prototype.toString.call(new DOMPoint()) + '|' + Object.prototype.toString.call(new DOMRect()) + '|' + Object.prototype.toString.call(new DOMQuad()) + '|' + Object.prototype.toString.call(new DOMMatrix())") == "[object DOMPoint]|[object DOMRect]|[object DOMQuad]|[object DOMMatrix]",
        "120: instances report the spec tag strings");
    Check(Probe111("[new DOMPoint().x, new DOMPoint().y, new DOMPoint().z, new DOMPoint().w].join(',')") == "0,0,0,1"
        && Probe111("[new DOMRect().x, new DOMRect().y, new DOMRect().width, new DOMRect().height, new DOMRect().top, new DOMRect().right, new DOMRect().bottom, new DOMRect().left].join(',')") == "0,0,0,0,0,0,0,0"
        && Probe111("new DOMMatrix().toString()") == "matrix(1, 0, 0, 1, 0, 0)",
        "120: constructor defaults are zero (w 1, identity matrix)");
    Check(Probe111("(function(){ var q = new DOMQuad(); return [q.p1.x, q.p1.y, q.p1.z, q.p1.w, q.p4.x, q.p4.y, q.p4.z, q.p4.w].join(','); })()") == "0,0,0,1,0,0,0,1",
        "120: a default DOMQuad carries four default points");
    Check(Probe111("JSON.stringify(new DOMPoint(1, 2, 3, 4).toJSON())") == "{\"x\":1,\"y\":2,\"z\":3,\"w\":4}",
        "120: DOMPoint keeps its four components and serialises them");
    Check(Probe111("JSON.stringify(new DOMPoint(1, 2).toJSON())") == "{\"x\":1,\"y\":2,\"z\":0,\"w\":1}",
        "120: DOMPoint fills missing z with 0 and w with 1");
    Check(B111("(function(){ var p = new DOMPoint(); p.x = 5; p.w = 6; return (p.x === 5 && p.w === 6) ? 'yes' : 'no'; })()"),
        "120: DOMPoint components are settable");
    Check(Probe111("(function(){ var d = Object.getOwnPropertyDescriptor(DOMPointReadOnly.prototype, 'x'); return (d.get && !d.set) ? 'getonly' : 'other'; })()") == "getonly"
        && Probe111("(function(){ var d = Object.getOwnPropertyDescriptor(DOMMatrixReadOnly.prototype, 'a'); return (d.get && !d.set) ? 'getonly' : 'other'; })()") == "getonly"
        && Probe111("(function(){ var d = Object.getOwnPropertyDescriptor(DOMRect.prototype, 'x'); return (d.get && d.set) ? 'both' : 'other'; })()") == "both",
        "120: readonly components expose getters only; mutable ones add setters");
    Check(Probe111("JSON.stringify(DOMPoint.fromPoint({ x: 1, y: 2 }).toJSON())") == "{\"x\":1,\"y\":2,\"z\":0,\"w\":1}"
        && Probe111("JSON.stringify(DOMPoint.fromPoint().toJSON())") == "{\"x\":0,\"y\":0,\"z\":0,\"w\":1}"
        && Probe111("(function(){ var p = DOMPoint.fromPoint(new DOMPoint(1, 2, 3, 4)); return (p instanceof DOMPoint) && p.w === 4 ? 'yes' : 'no'; })()") == "yes",
        "120: DOMPoint.fromPoint copies dicts and points with defaults");
    Check(Probe111("JSON.stringify(new DOMRect(10, 20, 30, 40).toJSON())") == "{\"x\":10,\"y\":20,\"width\":30,\"height\":40,\"top\":20,\"right\":40,\"bottom\":60,\"left\":10}",
        "120: DOMRect derives its edges from x/y/width/height");
    Check(Probe111("JSON.stringify(new DOMRect(10, 20, -30, -40).toJSON())") == "{\"x\":10,\"y\":20,\"width\":-30,\"height\":-40,\"top\":-20,\"right\":10,\"bottom\":20,\"left\":-20}",
        "120: negative sizes flip the derived edges by the min/max rules");
    Check(Probe111("(function(){ var r = new DOMRect(10, 20, 30, 40); r.x = 0; r.width = 100; return JSON.stringify(r.toJSON()); })()") == "{\"x\":0,\"y\":20,\"width\":100,\"height\":40,\"top\":20,\"right\":100,\"bottom\":60,\"left\":0}",
        "120: DOMRect setters move the box while the edges stay derived");
    Check(Probe111("(function(){ var r = DOMRect.fromRect({ x: 1, y: 2, width: 3, height: 4 }); return (r instanceof DOMRect) + '|' + JSON.stringify(r.toJSON()); })()") == "true|{\"x\":1,\"y\":2,\"width\":3,\"height\":4,\"top\":2,\"right\":4,\"bottom\":6,\"left\":1}"
        && Probe111("(function(){ var r = DOMRectReadOnly.fromRect(); return (r instanceof DOMRectReadOnly) + '|' + (r instanceof DOMRect) + '|' + r.x + ',' + r.width; })()") == "true|false|0,0",
        "120: fromRect builds each flavour with zero defaults");
    Check(B111("(function(){ var r = document.getElementById('vis').getBoundingClientRect(); return (r instanceof DOMRect) && (r instanceof DOMRectReadOnly) && r.constructor === DOMRect && r.x === 0 && r.y === 0 && r.width === 120 && r.height === 40 && r.top === 0 && r.left === 0 && r.right === 120 && r.bottom === 40 ? 'yes' : 'no'; })()"),
        "120: getBoundingClientRect returns a DOMRect with the laid-out border box");
    Check(Probe111("JSON.stringify(document.getElementById('vis').getBoundingClientRect().toJSON())") == "{\"x\":0,\"y\":0,\"width\":120,\"height\":40,\"top\":0,\"right\":120,\"bottom\":40,\"left\":0}",
        "120: the fixture rect serialises with all eight properties");
    Check(B111("(function(){ var rs = document.getElementById('vis').getClientRects(); return rs.length === 1 && (rs[0] instanceof DOMRect) && rs[0].width === 120 && document.getElementById('hidden').getClientRects().length === 0 ? 'yes' : 'no'; })()"),
        "120: getClientRects returns one DOMRect per box, none for display:none");
    Check(B111("document.getElementById('far').getBoundingClientRect().y === 2040 ? 'yes' : 'no'"),
        "120: rects keep reporting document-space positions below the fold");
    Check(Probe111("JSON.stringify(new DOMPoint(1, 2, 3).matrixTransform(new DOMMatrix().translate(10, 20)).toJSON())") == "{\"x\":11,\"y\":22,\"z\":3,\"w\":1}"
        && Probe111("JSON.stringify(new DOMPoint(1, 2, 3, 4).matrixTransform(new DOMMatrix().translate(10, 20)).toJSON())") == "{\"x\":10.25,\"y\":20.5,\"z\":0.75,\"w\":4}",
        "120: DOMPoint.matrixTransform applies the matrix (homogeneous w divides)");
    Check(Probe111("new DOMPoint().matrixTransform({})") == "ERR:TypeError"
        && Probe111("new DOMMatrix().multiply({})") == "ERR:TypeError"
        && Probe111("new DOMMatrix(5)") == "ERR:TypeError"
        && Probe111("new DOMMatrix('bogus')") == "ERR:TypeError"
        && Probe111("new DOMMatrix([1, 2, 3])") == "ERR:TypeError"
        && Probe111("new DOMQuad(5)") == "ERR:TypeError"
        && Probe111("DOMPoint.fromPoint(null)") == "ERR:TypeError"
        && Probe111("DOMMatrix.fromFloat32Array(new Float32Array(3))") == "ERR:TypeError",
        "120: invalid geometry arguments throw TypeErrors");
    Check(Probe111("new DOMMatrix().translate(10, 20).scale(2, 3).toString()") == "matrix(2, 0, 0, 3, 20, 60)"
        && Probe111("new DOMMatrix().scale(2).toString()") == "matrix(2, 0, 0, 2, 0, 0)",
        "120: translate-then-scale post-multiplies (the translation scales too)");
    Check(Probe111("(function(){ var a = new DOMMatrix().translate(1, 2); var b = new DOMMatrix().scale(2, 3); return a.multiply(b).toString() + '|' + b.multiply(a).toString(); })()") == "matrix(2, 0, 0, 3, 2, 6)|matrix(2, 0, 0, 3, 1, 2)",
        "120: multiply composes in order (the operands do not commute)");
    Check(B111("(function(){ var m = new DOMMatrix().rotate(90); return Math.abs(m.a) < 1e-9 && Math.abs(m.b - 1) < 1e-9 && Math.abs(m.c + 1) < 1e-9 && Math.abs(m.d) < 1e-9 && m.e === 0 && m.f === 0 ? 'yes' : 'no'; })()"),
        "120: rotate(90) matches the hand-computed quarter turn");
    Check(Probe111("new DOMMatrix().translate(5, 0).flipX().toString()") == "matrix(-1, 0, 0, 1, -5, 0)"
        && Probe111("new DOMMatrix().flipY().toString()") == "matrix(1, 0, 0, -1, 0, 0)",
        "120: flipX/flipY mirror the axes (a translated flip moves the translation)");
    Check(B111("(function(){ var m = new DOMMatrix().skewX(45); var n = new DOMMatrix().skewY(45); return Math.abs(m.c - 1) < 1e-12 && Math.abs(n.b - 1) < 1e-12 ? 'yes' : 'no'; })()"),
        "120: skewX/skewY shear by the tangent of the angle");
    Check(Probe111("new DOMMatrix().scale(2, 2, 1, 5, 5, 0).toString()") == "matrix(2, 0, 0, 2, 5, 5)",
        "120: scale about an origin keeps the origin fixed");
    Check(Probe111("JSON.stringify(new DOMMatrix([1, 0, 0, 1, 10, 20]).transformPoint({ x: 1, y: 2 }).toJSON())") == "{\"x\":11,\"y\":22,\"z\":0,\"w\":1}",
        "120: transformPoint maps a point through the matrix");
    Check(B111("(function(){ var m = new DOMMatrix().translate(5, -3).rotate(30).scale(2); var q = m.transformPoint(new DOMPoint(7, 11)); var r = m.inverse().transformPoint(q); return Math.abs(r.x - 7) < 1e-9 && Math.abs(r.y - 11) < 1e-9 && Math.abs(r.z) < 1e-9 && r.w === 1 ? 'yes' : 'no'; })()"),
        "120: transformPoint round-trips through the inverse");
    Check(B111("(function(){ var m = new DOMMatrix().translate(5, -3).rotate(30).scale(2); var p = m.multiply(m.inverse()); var d = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]; var a = Array.from(p.toFloat64Array()); for (var i = 0; i < 16; i++) if (Math.abs(a[i] - d[i]) > 1e-9) return 'no'; return 'yes'; })()"),
        "120: a matrix times its inverse is the identity (full 4x4 multiply)");
    Check(B111("(function(){ var m = new DOMMatrix().scale(0); var i = m.inverse(); return isNaN(i.a) && !i.isIdentity ? 'yes' : 'no'; })()"),
        "120: a singular matrix inverts to NaN components");
    Check(B111("(function(){ var m = new DOMMatrix(); var i = m.inverse(); return (i !== m && m.isIdentity && i.isIdentity) ? 'yes' : 'no'; })()")
        && B111("(function(){ var m = new DOMMatrix().translate(10, 20); var n = m.invertSelf(); return (n === m && m.e === -10 && m.f === -20) ? 'yes' : 'no'; })()"),
        "120: inverse returns a new matrix; invertSelf rewrites in place");
    Check(Probe111("(function(){ var m = new DOMMatrix(); return m.isIdentity + '|' + m.is2D; })()") == "true|true"
        && Probe111("(function(){ var m = new DOMMatrix().translate(0, 0, 5); return m.isIdentity + '|' + m.is2D + '|' + m.toString().slice(0, 9); })()") == "false|false|matrix3d("
        && Probe111("(function(){ var m = new DOMMatrix(); m.e = 5; m.m11 = 2; return m.e + ',' + m.a; })()") == "5,2",
        "120: isIdentity/is2D track the components; a..f and m11..m44 are settable");
    Check(B111("(function(){ var m = new DOMMatrix(); return (m.translateSelf(1, 2) === m && m.e === 1 && m.f === 2 && m.multiplySelf(new DOMMatrix().scale(2)) === m && m.a === 2 && m.e === 2) ? 'yes' : 'no'; })()")
        && B111("(function(){ var m = new DOMMatrix(); var n = m.skewXSelf(45); var o = new DOMMatrix().rotateSelf(90); return (n === m && Math.abs(m.c - 1) < 1e-12 && Math.abs(o.b - 1) < 1e-9) ? 'yes' : 'no'; })()"),
        "120: the Self variants mutate in place and return the same matrix");
    Check(Probe111("new DOMMatrix([1, 2, 3, 4, 5, 6]).toString()") == "matrix(1, 2, 3, 4, 5, 6)"
        && Probe111("new DOMMatrix([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 6, 7, 1]).toString()") == "matrix3d(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 5, 6, 7, 1)"
        && Probe111("new DOMMatrix('translate(10px, 20px)').toString()") == "matrix(1, 0, 0, 1, 10, 20)"
        && Probe111("new DOMMatrix('translateX(10px) scale(2)').toString()") == "matrix(2, 0, 0, 2, 20, 0)"
        && Probe111("new DOMMatrix('none').toString()") == "matrix(1, 0, 0, 1, 0, 0)",
        "120: the constructor reads 6/16-sequences and transform strings");
    Check(Probe111("(function(){ var c = new DOMMatrix().translate(1, 2); var d = new DOMMatrix(c); return (d instanceof DOMMatrix) + '|' + (d.toString() === c.toString()) + '|' + new DOMMatrix({ a: 2, e: 5 }).toString(); })()") == "true|true|matrix(2, 0, 0, 1, 5, 0)"
        && Probe111("DOMMatrix.fromMatrix({ a: 3 }).toString()") == "matrix(3, 0, 0, 1, 0, 0)",
        "120: the constructor and fromMatrix copy matrices and read dicts");
    Check(Probe111("Array.from(new DOMMatrix().translate(10, 20).toFloat64Array()).join(',')") == "1,0,0,0,0,1,0,0,0,0,1,0,10,20,0,1"
        && Probe111("(function(){ var t = new DOMMatrix().translate(10, 20); return (t.toFloat32Array() instanceof Float32Array) + '|' + t.toFloat32Array().length + '|' + DOMMatrix.fromFloat64Array(t.toFloat64Array()).toString(); })()") == "true|16|matrix(1, 0, 0, 1, 10, 20)",
        "120: float arrays serialise column-major and fromFloat*Array restores them");
    Check(Probe111("(function(){ var q = DOMQuad.fromRect({ x: 10, y: 20, width: 30, height: 40 }); return JSON.stringify(q.bounds.toJSON()) + '|' + (q.bounds instanceof DOMRectReadOnly) + '|' + (q.bounds instanceof DOMRect) + '|' + (typeof q.getBounds === 'function'); })()") == "{\"x\":10,\"y\":20,\"width\":30,\"height\":40,\"top\":20,\"right\":40,\"bottom\":60,\"left\":10}|true|false|true",
        "120: DOMQuad.fromRect spans the rect; bounds is a DOMRectReadOnly (getBounds alias kept)");
    Check(Probe111("(function(){ var q = DOMQuad.fromRect({ x: 10, y: 20, width: 30, height: 40 }); return [q.p1.x, q.p1.y, q.p3.x, q.p3.y].join(',') + '|' + (q.p1 instanceof DOMPoint) + '|' + (q.p1 !== q.p1); })()") == "10,20,40,60|true|true",
        "120: quad corners read as fresh DOMPoint instances");
    Check(Probe111("(function(){ var b = DOMQuad.fromQuad(DOMQuad.fromRect({ x: 1, y: 2, width: 3, height: 4 })).bounds; return JSON.stringify(b.toJSON()); })()") == "{\"x\":1,\"y\":2,\"width\":3,\"height\":4,\"top\":2,\"right\":4,\"bottom\":6,\"left\":1}"
        && Probe111("JSON.stringify(new DOMQuad().toJSON())") == "{\"p1\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"p2\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"p3\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"p4\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1}}",
        "120: fromQuad round-trips through bounds; quads serialise per point");
    Console.WriteLine("Browser geometry checks passed");
}
else Console.WriteLine("120: skipped (no Lexbor/JSC)");
    }

    // ---- 158. Geometry residuals: hidden reflection, the initial
    internal static Task Section158()
    {
// ---- 158. Geometry residuals: hidden reflection, the initial
// containing block and percentage heights, inline-level atomic
// boxes, empty custom properties (YouTube parity programme,
// geometry-residuals tranche, 2026-12-06). Four mechanisms,
// each isolated first on minimal pages through the headless
// layout-compare against Chrome for Testing 158 (the asserted
// values are Chrome's):
// (a) The mini-guide entries ran +14 tall and the rich grid
// +24 / feed nudge +8: Polymer sets the hidden PROPERTY on
// elements kevlar's own stylesheet hides via
// [hidden]{display:none!important}, but hidden had no IDL
// reflection -- the assignment landed as an expando, the
// attribute never existed, the selector never matched, and
// the "hidden" elements (with their margins) took layout
// space. The engine also lacked the UA [hidden] rule.
// (b) The app-shell cluster (guide drawer dh -800, ytd-app
// dh -528.8, NCT SHORTER): the initial containing block was
// sized by the root's laid-out content height instead of the
// viewport, and percentage height/min-height/max-height in
// block layout resolved against a null base (treated as
// auto). A fixed element with top/bottom -120px measured 240
// (0 + 240 of insets) against Chrome's 1040 (800 + 240).
// (c) ytd-logo +43: box generation maps inline-flex to the
// Flex kind and its blockification fixup treated that kind as
// block-level, so an inline element wrapping an inline-flex
// child (yt-icon in ytd-logo) became a block container -- its
// content stacked as blocks and its reported box was the
// block box (full width x content height) where Chrome keeps
// the inline in the line and reports its own font box.
// (d) An empty-valued custom property (--x:;) was dropped by
// declaration parsing, so var(--x, fallback) took the
// fallback where Chrome substitutes the empty value and the
// referencing declaration goes invalid at computed-value
// time (measured: a var()-driven margin-top came out 56
// against Chrome's 0).
        return Task.CompletedTask;
    }

    // 308c: transforms applied to script measurement (the lead:
    // the composed map was stored for paint and hit-test but
    // getBoundingClientRect read the untransformed union). The
    // bridge now maps each fragment through the measured node's
    // own matrix, the same mapping the compare's client boxes
    // use; offsetWidth is untouched (it stays the layout size).
    internal static async Task Section308c()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    var scan308Fetcher = new Scan308Fetcher();
    using var scan308View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), scan308Fetcher), scan308Fetcher, networkGrant);
    await scan308View.NavigateAsync(new Uri("http://scan308.test/"));
    scan308View.Relayout(1280, 800);
    double Rect308(string id, string dim) => double.Parse((string)scan308View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Rect308("tmoved", "left") - Rect308("tplain", "left") - 30) < 0.6
        && Math.Abs(Rect308("tmoved", "width") - Rect308("tplain", "width")) < 0.6
        && Math.Abs(Rect308("tmoved", "height") - Rect308("tplain", "height")) < 0.6,
        $"308c: a translated box measures at its painted position (moved left {Rect308("tmoved", "left")}, plain left {Rect308("tplain", "left")})");
    Check(Math.Abs(Rect308("tscaled", "width") - 2 * Rect308("tplain", "width")) < 0.6
        && Math.Abs(Rect308("tscaled", "height") - 2 * Rect308("tplain", "height")) < 0.6,
        $"308c: a scaled box measures its painted size (scaled {Rect308("tscaled", "width")}x{Rect308("tscaled", "height")})");
    Check(Math.Abs(Rect308("tplain", "width") - 100) < 0.6
        && Math.Abs((scan308View.Evaluate("document.getElementById('tplain').offsetWidth") as double? ?? double.NaN) - 100) < 0.6,
        "308c: the untransformed box and offsetWidth are unchanged by the mapping");
    Console.WriteLine("scanline 308c transform measurement checks passed");
    }
    else Console.WriteLine("308: skipped (no Lexbor/JSC)");
    }

    // ---- 314c. Animated transform measurement (G5): the
    // recomposite-only frame republishes the sampled transforms, so
    // script geometry follows the animation with no relayout.
    internal static async Task Section326c()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // Deterministic gated-path paint, as in sections 311-314:
    // the animation fast path lives on the gated path, while
    // the snapshot path would repaint unconditionally.
    var savedSnapshot314c = BrowserPageView.SnapshotPaintEnabled;
    BrowserPageView.SnapshotPaintEnabled = false;
    try
    {
    var gmFetch = new StorageFetcher();
    using var gmView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gmFetch), gmFetch, networkGrant);
    var gmClock = new ManualClock();
    gmView.SetAnimationClock(gmClock);
    await gmView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<html><head><style>@keyframes mv314 { from { transform: translateX(0px); } to { transform: translateX(120px); } } #gm { width: 50px; height: 20px; margin: 10px 0 0 10px; background-color: rgb(0,0,0); animation: mv314 10s linear; }</style></head><body><div id=\"gm\"></div></body></html>"));
    gmView.Relayout(800, 600);
    double GmLeft() => double.Parse((string)gmView.Evaluate("String(document.getElementById('gm').getBoundingClientRect().left)")!, CultureInfo.InvariantCulture);
    var gmBase = GmLeft();
    using var gmSurf = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 500));
    gmView.Paint(gmSurf.Canvas, 800);
    gmSurf.Canvas.Flush();
    gmClock.Advance(TimeSpan.FromSeconds(5));
    gmView.Paint(gmSurf.Canvas, 800);
    gmSurf.Canvas.Flush();
    Check(gmView.Layers.LastCompositeOnly, $"326: the measured animation frame re-composites with no repaint (repainted {gmView.Layers.LastRepaintedLayers})");
    Check(Math.Abs(GmLeft() - gmBase - 60) < 1.5, $"326: the client rect follows the sampled translation (base {gmBase}, now {GmLeft()})");
    Console.WriteLine("Browser animated transform measurement checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot314c; }
    }
    else Console.WriteLine("326: skipped (no Lexbor/JSC - animated transform measurement checks not run)");
    }
}

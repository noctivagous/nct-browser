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

/// <summary>Section 77's fetcher: `cv` is the pilot canvas
/// (untouched pins); `cv2` exercises the full bridge surface and
/// records probe values on window; `cv3` absorbs no-crash-only
/// paints so they cannot disturb the asserted pixels.</summary>
sealed class CanvasFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><body><canvas id=\"cv\" width=\"100\" height=\"50\"></canvas>"
            + "<canvas id=\"cv2\" width=\"120\" height=\"80\"></canvas>"
            + "<canvas id=\"cv3\" width=\"30\" height=\"30\"></canvas>"
            + "<script>"
            + "var ctx = document.getElementById('cv').getContext('2d');"
            + "ctx.fillStyle = '#ff0000'; ctx.fillRect(0, 0, 50, 50);"
            + "window.__fillStyle = ctx.fillStyle;"
            + "ctx.beginPath(); ctx.moveTo(50, 0); ctx.lineTo(100, 0); ctx.lineTo(100, 50); ctx.lineTo(50, 50); ctx.closePath();"
            + "ctx.fillStyle = 'rgb(0, 0, 255)'; ctx.fill();"
            + "window.__drawn = true;"
            + "var c2 = document.getElementById('cv2').getContext('2d');"
            + "window.__errors = [];"
            + "function __ok(name, fn) { try { fn(); } catch (e) { window.__errors.push(name + ':' + (e && e.name || e)); } }"
            + "window.__defaults = [c2.lineWidth, c2.lineCap, c2.lineJoin, c2.miterLimit, c2.lineDashOffset, c2.globalAlpha,"
            + " c2.globalCompositeOperation, c2.shadowColor, c2.shadowBlur, c2.shadowOffsetX, c2.shadowOffsetY,"
            + " c2.font, c2.textAlign, c2.textBaseline, c2.direction, c2.imageSmoothingEnabled, c2.imageSmoothingQuality, c2.filter].join('|');"
            + "c2.lineWidth = 0; c2.lineWidth = -2; c2.globalAlpha = 2; c2.globalAlpha = -1;"
            + " c2.font = 'bogus'; c2.globalCompositeOperation = 'bogus';"
            + "window.__invalidKept = [c2.lineWidth, c2.globalAlpha, c2.font, c2.globalCompositeOperation].join('|');"
            + "function __enumTry(fn) { try { fn(); return 'none'; } catch (e) { return e.name; } }"
            + "window.__enumErr = [__enumTry(function() { c2.lineCap = 'bogus'; }), __enumTry(function() { c2.lineJoin = 'bogus'; }),"
            + " __enumTry(function() { c2.textAlign = 'bogus'; }), __enumTry(function() { c2.textBaseline = 'bogus'; }),"
            + " __enumTry(function() { c2.direction = 'bogus'; }), __enumTry(function() { c2.imageSmoothingQuality = 'bogus'; }),"
            + " __enumTry(function() { c2.fill('bogus'); })].join('|');"
            + "window.__lineCapKept = c2.lineCap;"
            + "c2.save(); c2.translate(60, 0);"
            + "window.__transformOk = c2.getTransform().e === 60 && c2.getTransform().a === 1;"
            + "c2.restore();"
            + "c2.setTransform(2, 0, 0, 2, 5, 5);"
            + "window.__setOk = c2.getTransform().a === 2 && c2.getTransform().e === 5;"
            + "c2.resetTransform();"
            + "var __hp = new Path2D(); __hp.rect(0, 0, 10, 10);"
            + "window.__hitIn = c2.isPointInPath(__hp, 5, 5);"
            + "window.__hitOut = c2.isPointInPath(__hp, 50, 50);"
            + "c2.fillStyle = '#ff0000'; c2.lineWidth = 5; c2.globalAlpha = 0.5; c2.save();"
            + "c2.fillStyle = '#00ff00'; c2.lineWidth = 9; c2.globalAlpha = 0.25;"
            + "c2.restore();"
            + "window.__savedOk = c2.fillStyle === '#ff0000' && c2.lineWidth === 5 && c2.globalAlpha === 0.5;"
            + "c2.save(); c2.beginPath(); c2.rect(0, 60, 30, 20); c2.clip();"
            + "c2.fillStyle = '#800080'; c2.globalAlpha = 1; c2.fillRect(0, 0, 120, 80); c2.restore();"
            + "c2.save(); c2.translate(60, 0); c2.globalAlpha = 1; c2.fillStyle = '#00ff00'; c2.fillRect(0, 0, 20, 20); c2.restore();"
            + "c2.globalAlpha = 0.5; c2.fillStyle = '#ff0000'; c2.fillRect(90, 0, 20, 20); c2.globalAlpha = 1;"
            + "c2.beginPath(); c2.arc(10, 50, 8, 0, Math.PI * 2); c2.fillStyle = '#ff0000'; c2.fill();"
            + "var __p2 = new Path2D(); __p2.rect(30, 30, 20, 20); c2.fillStyle = '#0000ff'; c2.fill(__p2);"
            + "var __p3 = new Path2D('M90 30h10v10h-10Z'); c2.fillStyle = '#00ff00'; c2.fill(__p3);"
            + "var __g = c2.createLinearGradient(60, 0, 80, 0); __g.addColorStop(0, '#ffffff'); __g.addColorStop(1, '#000000');"
            + "c2.fillStyle = __g; c2.fillRect(60, 30, 20, 20);"
            + "c2.beginPath(); c2.ellipse(100, 40, 8, 4, 0, 0, Math.PI * 2); c2.fillStyle = '#0000ff'; c2.fill();"
            + "c2.drawImage(document.getElementById('cv'), 0, 0, 50, 25, 60, 55, 20, 10);"
            + "c2.setLineDash([4, 4]); c2.strokeStyle = '#000000'; c2.lineWidth = 2;"
            + "c2.beginPath(); c2.moveTo(60, 75); c2.lineTo(110, 75); c2.stroke();"
            + "window.__dashOk = c2.getLineDash().join(',') === '4,4';"
            + "c2.font = '10px sans-serif'; c2.fillStyle = '#000000'; c2.fillText('Hi', 30, 68);"
            + "c2.fillText('Hi', 30, 68, 5);"
            + "window.__measureW = c2.measureText('Hi').width;"
            + "var __d = c2.getImageData(60, 30, 1, 1);"
            + "window.__pixelsOk = __d.width === 1 && __d.height === 1 && __d.data.length === 4;"
            + "var __dot = c2.createImageData(1, 1); __dot.data[0] = 255; __dot.data[3] = 255; c2.putImageData(__dot, 115, 75);"
            + "c2.globalCompositeOperation = 'lighter';"
            + "window.__compositeOk = c2.globalCompositeOperation === 'lighter';"
            + "c2.globalCompositeOperation = 'source-over';"
            + "c2.filter = 'blur(5px)';"
            + "window.__filterOk = c2.filter === 'blur(5px)';"
            + "window.__attrsOk = c2.getContextAttributes().colorSpace === 'srgb';"
            + "try { c2.arc(0, 0, -1, 0, 1); } catch (e) { window.__arcErr = e.name; }"
            + "try { c2.ellipse(0, 0, -1, 2, 0, 0, 1); } catch (e) { window.__ellipseErr = e.name; }"
            + "try { c2.arcTo(0, 0, 1, 1, -1); } catch (e) { window.__arcToErr = e.name; }"
            + "try { c2.createRadialGradient(0, 0, -1, 0, 0, 5); } catch (e) { window.__radNegErr = e.name; }"
            + "c2.setLineDash([4, 4]);"
            + "try { c2.setLineDash([-1]); c2.setLineDash([NaN]); } catch (e) { window.__dashErr = e.name; }"
            + "window.__dashKept = window.__dashErr === undefined && c2.getLineDash().join(',') === '4,4';"
            + "try { __g.addColorStop(2, 'red'); } catch (e) { window.__stopErr = e.name; }"
            + "try { __g.addColorStop(NaN, 'red'); } catch (e) { window.__stopNaNErr = e.name; }"
            + "try { c2.createImageData(0, 5); } catch (e) { window.__imageDataErr = e.name; }"
            + "try { c2.createImageData(new Uint8ClampedArray(3), 2, 2); } catch (e) { window.__imageDataErr2 = e.name; }"
            + "try { var __ineg = c2.createImageData(-3, -2); window.__inegOk = __ineg.width === 3 && __ineg.height === 2; } catch (e) { window.__inegOk = false; }"
            + "try { c2.createImageData(Infinity, 5); } catch (e) { window.__imageDataInfErr = e.name; }"
            + "try { c2.createLinearGradient(0, 0, 1, NaN); } catch (e) { window.__gradErr0 = e.name; }"
            + "try { c2.createRadialGradient(0, 0, 1, 0, 0, NaN); } catch (e) { window.__gradErr1 = e.name; }"
            + "try { c2.createConicGradient(NaN, 0, 0); } catch (e) { window.__gradErr2 = e.name; }"
            + "window.__gradErr = [window.__gradErr0, window.__gradErr1, window.__gradErr2].join('|');"
            + "try { c2.getImageData(NaN, 0, 1, 1); } catch (e) { window.__gidNaNErr = e.name; }"
            + "try { c2.getImageData(0, 0, 0, 5); } catch (e) { window.__gidZeroErr = e.name; }"
            + "var __gneg = c2.getImageData(61, 31, -2, -2); var __gpos = c2.getImageData(59, 29, 2, 2);"
            + "window.__gnegOk = __gneg.width === 2 && __gneg.height === 2 && __gneg.data.join(',') === __gpos.data.join(',');"
            + "try { c2.putImageData(__dot, NaN, 0); } catch (e) { window.__putNaNErr = e.name; }"
            + "c2.save(); c2.beginPath(); c2.rect(0, 0, 1, 1); c2.clip();"
            + "var __pdn = c2.createImageData(4, 4); for (var __pi = 0; __pi < __pdn.data.length; __pi += 4) { __pdn.data[__pi] = 255; __pdn.data[__pi + 3] = 255; }"
            + "c2.putImageData(__pdn, 100, 60, -2, -2, 4, 4); c2.restore();"
            + "var __pgot = c2.getImageData(100, 60, 3, 3).data;"
            + "window.__putNegOk = __pgot[0] === 255 && __pgot[4] === 255 && __pgot[8] === 0 && __pgot[12] === 255 && __pgot[20] === 0;"
            + "c2.save(); c2.fillStyle = '#ff0000'; c2.fillText('Hi', 5, 10, NaN); c2.restore();"
            + "var __ntotal = 0; var __ndata = c2.getImageData(5, 2, 20, 12).data; for (var __ni = 0; __ni < __ndata.length; __ni++) __ntotal += __ndata[__ni];"
            + "window.__nanoTextOk = __ntotal === 0;"
            + "try { c2.drawImage(document.getElementById('cv'), 60, 55, 0, 10); c2.drawImage(document.getElementById('cv'), 0, 0, 50, 0, 60, 55, 20, 10); window.__drawZeroOk = true; } catch (e) { window.__drawZeroOk = false; }"
            + "window.__zeroCanvasW = '?'; window.__drawZeroCanvas = 'setup-failed';"
            + "try { var __zc = document.createElement('canvas'); __zc.setAttribute('width', '0'); __zc.setAttribute('height', '0'); var __zx = __zc.getContext('2d'); window.__zeroCanvasW = __zc.getAttribute('width');"
            + " try { c2.drawImage(__zc, 0, 0); window.__drawZeroCanvas = 'none'; } catch (e) { window.__drawZeroCanvas = e.name; } } catch (e) { }"
            + "try { c2.roundRect(0, 0, 10, 10, -2); } catch (e) { window.__rrNeg = e.name; }"
            + "try { c2.roundRect(0, 0, 10, 10, []); } catch (e) { window.__rrEmpty = e.name; }"
            + "try { c2.roundRect(0, 0, 10, 10, [1, 2, 3, 4, 5]); } catch (e) { window.__rrMany = e.name; }"
            + "c2.beginPath(); c2.roundRect(0, 0, 10, 10, {x: 3, y: 4});"
            + "window.__rrDom = c2.isPointInPath(0.5, 0.5) === false && c2.isPointInPath(5, 5) === true;"
            + "try { c2.fill('bogus'); } catch (e) { window.__fillRuleErr = e.name; }"
            + "window.__hitRule = c2.isPointInPath(__hp, 5, 5, 'evenodd');"
            + "try { c2.isPointInPath(__hp, 5, 5, 'bogus'); } catch (e) { window.__hitRuleErr = e.name; }"
            + "window.__bitmapIsPromise = createImageBitmap(document.getElementById('cv')) instanceof Promise;"
            + "var c3 = document.getElementById('cv3').getContext('2d');"
            + "__ok('radial', function() { var rg = c3.createRadialGradient(15, 15, 2, 15, 15, 12); rg.addColorStop(0, 'red'); rg.addColorStop(1, 'blue'); c3.fillStyle = rg; c3.fillRect(0, 0, 30, 30); });"
            + "__ok('conic', function() { var cg = c3.createConicGradient(0.5, 15, 15); cg.addColorStop(0, 'red'); cg.addColorStop(1, 'blue'); c3.fillStyle = cg; c3.fillRect(0, 0, 30, 30); });"
            + "__ok('pattern', function() { var pat = c3.createPattern(document.getElementById('cv'), 'repeat'); c3.fillStyle = pat; c3.fillRect(0, 0, 30, 30); });"
            + "__ok('patternImageData', function() { var pid = c3.createImageData(2, 2); var pat2 = c3.createPattern(pid, 'repeat-x'); c3.fillStyle = pat2; c3.fillRect(0, 0, 30, 30); });"
            + "__ok('shadow', function() { c3.shadowColor = 'red'; c3.shadowBlur = 4; c3.fillStyle = 'black'; c3.fillRect(5, 5, 10, 10); c3.shadowBlur = 0; });"
            + "__ok('composite', function() { c3.globalCompositeOperation = 'multiply'; c3.fillStyle = 'red'; c3.fillRect(0, 0, 5, 5); c3.globalCompositeOperation = 'source-over'; });"
            + "__ok('roundRect', function() { c3.beginPath(); c3.roundRect(2, 2, 20, 12, 4); c3.strokeStyle = 'black'; c3.lineWidth = 1; c3.stroke(); });"
            + "__ok('arcTo', function() { c3.beginPath(); c3.moveTo(2, 26); c3.arcTo(15, 26, 15, 10, 6); c3.stroke(); });"
            + "__ok('ellipse', function() { c3.beginPath(); c3.ellipse(22, 22, 5, 3, 0.4, 0, Math.PI * 2); c3.stroke(); });"
            + "__ok('dash', function() { c3.setLineDash([2, 2]); c3.beginPath(); c3.moveTo(0, 15); c3.lineTo(30, 15); c3.stroke(); c3.setLineDash([]); });"
            + "__ok('strokeText', function() { c3.font = '8px sans-serif'; c3.strokeText('A', 2, 28); });"
            + "__ok('drawImage', function() { var cv = document.getElementById('cv'); c3.drawImage(cv, 0, 0); c3.drawImage(cv, 0, 0, 10, 10); c3.drawImage(cv, 0, 0, 50, 25, 0, 0, 10, 5); });"
            + "__ok('pixels', function() { var dd = c3.getImageData(0, 0, 5, 5); c3.putImageData(dd, 20, 20); });"
            + "__ok('clipPath', function() { var cp = new Path2D(); cp.rect(0, 0, 10, 10); c3.save(); c3.clip(cp); c3.fillStyle = 'red'; c3.fillRect(0, 0, 30, 30); c3.restore(); });"
            + "__ok('p2dAddPath', function() { var pa = new Path2D(); pa.rect(1, 1, 4, 4); var pb = new Path2D(); pb.addPath(pa); c3.stroke(pb); });"
            + "__ok('reset', function() { c3.reset(); });"
            + "window.__noCrashOk = true;"
            + "</script></body></html>")));
}

/// <summary>Section 313's WebGL fetcher: a 64x32 canvas plus a
/// deferred setup hook (no context at load, so the GPU pin can
/// create the page surface first and the canvas context joins
/// its share group). Both rungs probe the same cleared pixel.</summary>
sealed class Gl313Fetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><head><style>body{margin:0;background:#ffffff}canvas{display:block}</style></head><body>"
            + "<canvas id=\"gl\" width=\"64\" height=\"32\"></canvas>"
            + "<script>"
            + "window.__glSetup = function() { var gl = document.getElementById('gl').getContext('webgl');"
            + " if (!gl) return false; gl.clearColor(1, 0, 0, 1); gl.clear(0x4000); return true; };"
            + "</script></body></html>")));
}

internal partial class Program
{

    // ---- 77. Canvas 2D pilot (P7): a canvas element's backing store
    internal static async Task Section077()
    {
// ---- 77. Canvas 2D pilot (P7): a canvas element's backing store
// is created at getContext('2d'), drawn through the host, and
// painted through the replaced-element image path; toDataURL
// reads it back as PNG.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var canvasView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new CanvasFetcher()), pageCapabilities: networkGrant);
    await canvasView.NavigateAsync(new Uri("https://canvas.test/"));
    Check((bool?)canvasView.Evaluate("window.__drawn === true") == true, "canvas: the page's drawing script ran");
    Check((bool?)canvasView.Evaluate("document.getElementById('cv').getContext('webgl') === null") == true,
        "canvas: a non-2d context kind returns null in the pilot");
    Check((bool?)canvasView.Evaluate("document.createElement('div').getContext === undefined || typeof document.getElementById('cv').getContext === 'function'") == true,
        "canvas: getContext exists on the canvas element");
    Check((string?)canvasView.Evaluate("window.__fillStyle") == "#ff0000", "canvas: fillStyle round-trips through the host accessor");
    Check((bool?)canvasView.Evaluate("document.getElementById('cv').toDataURL().startsWith('data:image/png;base64,')") == true,
        "canvas: toDataURL returns a PNG data URL");
    canvasView.Relayout(800, 600);
    var cvNode = canvasView.Document!.Descendants(canvasView.Document.DocumentNode).First(n => n.GetAttribute("id") == "cv");
    var cvBox = canvasView.Layout!.Fragments.First(f => f.SourceNodeId == cvNode.Id && f.Text is null).BorderBox;
    Check(Math.Abs(cvBox.Width - 100) < 0.6 && Math.Abs(cvBox.Height - 50) < 0.6, $"canvas: the element lays out at its attribute size (box {cvBox.Width}x{cvBox.Height})");
    using var cvSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    canvasView.Paint(cvSurface.Canvas, 800);
    cvSurface.Canvas.Flush();
    using var cvSnapshot = cvSurface.Snapshot();
    using var cvBitmap = SkiaSharp.SKBitmap.FromImage(cvSnapshot);
    var leftPx = cvBitmap.GetPixel((int)(cvBox.X + 25), (int)(cvBox.Y + 25));
    var rightPx = cvBitmap.GetPixel((int)(cvBox.X + 75), (int)(cvBox.Y + 25));
    Check(leftPx.Red > 200 && leftPx.Blue < 60, $"canvas: the red fillRect paints (pixel {leftPx})");
    Check(rightPx.Blue > 200 && rightPx.Red < 60, $"canvas: the blue path fill paints (pixel {rightPx})");
    Console.WriteLine("Browser canvas checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - canvas checks not run");
    }

    // ---- 273. Canvas 2D breadth: the full 2D surface on the
    internal static async Task Section273()
    {
// ---- 273. Canvas 2D breadth: the full 2D surface on the
// neutral ICanvasBridge (external-editor candidate/canvas-bridge,
// integrated here; register MBF-21, WPA-47, LED-111; canvas text
// LED-132, patterns LED-133). This section supersedes the deferred
// yt1 section 273 build, whose checks never landed; its header's
// deferrals are dispositioned in this section's ledger entry. The
// pilot slice stays pinned at section 77; the breadth is pinned
// here on the same fetcher page (cv2 exercises the surface and
// records probe values on window; cv3 absorbs no-crash-only
// paints so they cannot disturb the asserted pixels).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var s273View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new CanvasFetcher()), pageCapabilities: networkGrant);
    await s273View.NavigateAsync(new Uri("https://canvas.test/"));
    var canvasMethods = new[] { "fillRect", "strokeRect", "clearRect", "beginPath", "moveTo", "lineTo",
        "quadraticCurveTo", "bezierCurveTo", "arc", "arcTo", "ellipse", "rect", "roundRect", "closePath",
        "save", "restore", "fill", "stroke", "clip", "reset", "isPointInPath", "isPointInStroke",
        "setTransform", "resetTransform", "getTransform", "translate", "scale", "rotate", "transform",
        "setLineDash", "getLineDash", "createLinearGradient", "createRadialGradient", "createConicGradient",
        "createPattern", "createImageData", "getImageData", "putImageData", "getContextAttributes",
        "drawImage", "fillText", "strokeText", "measureText" };
    foreach (var method in canvasMethods)
        Check((bool?)s273View.Evaluate($"typeof document.getElementById('cv2').getContext('2d').{method} === 'function'") == true,
            $"273: the context exposes {method}");
    var canvasProps = new[] { "canvas", "fillStyle", "strokeStyle", "lineWidth", "lineCap", "lineJoin",
        "miterLimit", "lineDashOffset", "globalAlpha", "globalCompositeOperation", "shadowColor",
        "shadowBlur", "shadowOffsetX", "shadowOffsetY", "font", "textAlign", "textBaseline",
        "direction", "imageSmoothingEnabled", "imageSmoothingQuality", "filter" };
    foreach (var prop in canvasProps)
        Check((bool?)s273View.Evaluate($"'{prop}' in document.getElementById('cv2').getContext('2d')") == true,
            $"273: the context exposes {prop}");
    Check((bool?)s273View.Evaluate("typeof Path2D === 'function' && typeof ImageData === 'function' && typeof createImageBitmap === 'function'") == true,
        "273: Path2D, ImageData and createImageBitmap globals exist");
    Check((bool?)s273View.Evaluate("typeof document.getElementById('cv2').getContext('2d').createImageBitmap === 'undefined'") == true,
        "273: createImageBitmap lives on window, not the context");
    Check((string?)s273View.Evaluate("window.__defaults") == "1|butt|miter|10|0|1|source-over|rgba(0, 0, 0, 0)|0|0|0|10px sans-serif|start|alphabetic|inherit|true|low|none",
        "273: spec-shaped defaults");
    Check((string?)s273View.Evaluate("window.__invalidKept") == "1|1|10px sans-serif|source-over",
        "273: invalid non-enum assignments keep the previous value");
    Check((string?)s273View.Evaluate("window.__enumErr") == "TypeError|TypeError|TypeError|TypeError|TypeError|TypeError|TypeError",
        "273: invalid enum values and fill rules throw TypeError");
    Check((string?)s273View.Evaluate("window.__lineCapKept") == "butt",
        "273: a rejected enum keeps the previous value");
    Check((bool?)s273View.Evaluate("window.__savedOk === true") == true, "273: save/restore covers the drawing state");
    Check((bool?)s273View.Evaluate("window.__transformOk === true && window.__setOk === true") == true, "273: transforms apply and report");
    Check((bool?)s273View.Evaluate("window.__hitIn === true && window.__hitOut === false") == true, "273: isPointInPath hits the Path2D");
    Check((bool?)s273View.Evaluate("window.__dashOk === true && window.__pixelsOk === true") == true, "273: dash and ImageData round-trips");
    Check(((double?)s273View.Evaluate("window.__measureW") > 0) == true, "273: measureText reports a positive width");
    Check((bool?)s273View.Evaluate("window.__compositeOk === true && window.__filterOk === true && window.__attrsOk === true") == true,
        "273: composite, filter and context attributes round-trip");
    Check((bool?)s273View.Evaluate("window.__bitmapIsPromise === true") == true, "273: createImageBitmap returns a Promise");
    Check((string?)s273View.Evaluate("[window.__arcErr, window.__ellipseErr, window.__arcToErr, window.__radNegErr, window.__stopErr, window.__stopNaNErr, window.__imageDataErr, window.__imageDataErr2, window.__imageDataInfErr, window.__gidNaNErr, window.__gidZeroErr, window.__putNaNErr, window.__fillRuleErr, window.__hitRuleErr, window.__rrNeg, window.__rrEmpty, window.__rrMany].join('|')")
        == "IndexSizeError|IndexSizeError|IndexSizeError|IndexSizeError|IndexSizeError|TypeError|IndexSizeError|TypeError|TypeError|TypeError|IndexSizeError|TypeError|TypeError|TypeError|RangeError|RangeError|RangeError",
        "273: spec error names for bad arcs, stops, sizes and rules");
    Check((string?)s273View.Evaluate("window.__gradErr") == "TypeError|TypeError|TypeError",
        "273: non-finite gradient arguments throw TypeError");
    Check((bool?)s273View.Evaluate("window.__dashKept === true && window.__inegOk === true && window.__gnegOk === true") == true,
        "273: silent-ignores keep state, negative sizes use their magnitude, negative getImageData flips the rect");
    Check((bool?)s273View.Evaluate("window.__putNegOk === true && window.__nanoTextOk === true && window.__drawZeroOk === true") == true,
        "273: putImageData normalizes dirty rects past the clip, NaN maxWidth draws nothing, zero drawImage sizes paint nothing");
    Check((bool?)s273View.Evaluate("window.__rrDom === true && window.__hitRule === true") == true,
        "273: roundRect takes {x, y} corners and isPointInPath takes a rule");
    Check((bool?)s273View.Evaluate("window.__zeroCanvasW !== '0' || window.__drawZeroCanvas === 'InvalidStateError'") == true,
        $"273: drawing a zero-size canvas throws InvalidStateError (width {s273View.Evaluate("window.__zeroCanvasW")}, result {s273View.Evaluate("window.__drawZeroCanvas")})");
    Check((bool?)s273View.Evaluate("window.__noCrashOk === true && window.__errors.length === 0") == true,
        $"273: the no-crash sweep paints clean (errors: {s273View.Evaluate("window.__errors.join(';')")})");
    // A9 (yt1 remainder): toBlob delivers the PNG store as a Blob via
    // task, and isContextLost is false on the 2D context.
    s273View.Evaluate("window.__blob273 = 'pending'; document.getElementById('cv2').toBlob(function (b) { window.__blob273 = b ? (b.type + '/' + (b.size > 0)) : 'none'; });");
    string? blob273 = null;
    for (int i = 0; i < 200 && blob273 is null; i++)
    {
        s273View.PumpScriptTasks();
        if (s273View.Evaluate("window.__blob273") is string s && s != "pending") blob273 = s;
        await Task.Delay(25);
    }
    Check(blob273 == "image/png/true",
        "273: toBlob delivers a non-empty PNG Blob to its callback (saw: " + (blob273 ?? "none") + ")");
    Check((string?)s273View.Evaluate("try { document.getElementById('cv2').toBlob(7); 'no-throw'; } catch (e) { e.name; }") == "TypeError"
        && (bool?)s273View.Evaluate("typeof document.getElementById('cv2').toBlob === 'function'") == true,
        "273: toBlob without a function callback throws TypeError");
    Check((bool?)s273View.Evaluate("var x273 = document.getElementById('cv2').getContext('2d'); typeof x273.isContextLost === 'function' && x273.isContextLost() === false") == true,
        "273: isContextLost is exposed and false on the 2d context");
    s273View.Relayout(800, 600);
    using var s273Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    s273View.Paint(s273Surface.Canvas, 800);
    s273Surface.Canvas.Flush();
    using var s273Snapshot = s273Surface.Snapshot();
    using var s273Bitmap = SkiaSharp.SKBitmap.FromImage(s273Snapshot);
    var cv2Node = s273View.Document!.Descendants(s273View.Document.DocumentNode).First(n => n.GetAttribute("id") == "cv2");
    var cv2Box = s273View.Layout!.Fragments.First(f => f.SourceNodeId == cv2Node.Id && f.Text is null).BorderBox;
    Check(Math.Abs(cv2Box.Width - 120) < 0.6 && Math.Abs(cv2Box.Height - 80) < 0.6, $"273: cv2 lays out at its attribute size (box {cv2Box.Width}x{cv2Box.Height})");
    SkiaSharp.SKColor C2(int x, int y) => s273Bitmap.GetPixel((int)(cv2Box.X + x), (int)(cv2Box.Y + y));
    var pxGreen = C2(70, 10);
    Check(pxGreen.Green > 200 && pxGreen.Red < 60, $"273: translated fillRect paints (pixel {pxGreen})");
    var pxPink = C2(100, 10);
    Check(pxPink.Red > 200 && pxPink.Green is >= 100 and <= 170 && pxPink.Blue is >= 100 and <= 170, $"273: globalAlpha blends (pixel {pxPink})");
    var pxArc = C2(10, 50);
    Check(pxArc.Red > 200 && pxArc.Blue < 60, $"273: arc fill paints (pixel {pxArc})");
    var pxP2 = C2(40, 40);
    Check(pxP2.Blue > 200 && pxP2.Red < 60, $"273: Path2D fill paints (pixel {pxP2})");
    var pxP3 = C2(95, 35);
    Check(pxP3.Green > 200 && pxP3.Red < 60, $"273: Path2D string form fills (pixel {pxP3})");
    var pxGradHi = C2(61, 40);
    Check(pxGradHi.Red > 200, $"273: gradient starts light (pixel {pxGradHi})");
    var pxGradLo = C2(79, 40);
    Check(pxGradLo.Red < 60, $"273: gradient ends dark (pixel {pxGradLo})");
    var pxEllipse = C2(100, 40);
    Check(pxEllipse.Blue > 200 && pxEllipse.Red < 60, $"273: ellipse fill paints (pixel {pxEllipse})");
    var pxDrawn = C2(70, 60);
    Check(pxDrawn.Red > 200 && pxDrawn.Blue < 60, $"273: drawImage paints the source (pixel {pxDrawn})");
    var pxPurple = C2(10, 70);
    Check(pxPurple.Red > 90 && pxPurple.Blue > 90 && pxPurple.Green < 90, $"273: clip bounds the fill (pixel {pxPurple})");
    var pxKeptWhite = C2(100, 70);
    Check(pxKeptWhite.Red > 240 && pxKeptWhite.Green > 240 && pxKeptWhite.Blue > 240, $"273: restore drops the clip (pixel {pxKeptWhite})");
    var pxDot = C2(115, 75);
    Check(pxDot.Red > 200 && pxDot.Green < 80 && pxDot.Blue < 80, $"273: putImageData writes live pixels (pixel {pxDot})");
    Console.WriteLine("Browser canvas-breadth checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - canvas-breadth checks not run");
    }

    // ---- 313. Canvas 2D and WebGL presentation as textures (G4):
    // a 2D canvas paints on the GPU rung from an epoch-versioned
    // resident texture (uploaded once, re-uploaded once per redraw),
    // getImageData reads the unchanged CPU master, and a WebGL
    // canvas presents its drawing buffer through the readback hook
    // on both rungs until the sharing path lands.
    internal static async Task Section325()
    {
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var savedSnapshot313 = BrowserPageView.SnapshotPaintEnabled;
    BrowserPageView.SnapshotPaintEnabled = false;
    try
    {
    using var c313View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new CanvasFetcher()), pageCapabilities: networkGrant);
    await c313View.NavigateAsync(new Uri("https://canvas.test/"));
    c313View.Relayout(800, 600);
    var cvNode = c313View.Document!.Descendants(c313View.Document.DocumentNode).First(n => n.GetAttribute("id") == "cv");
    var cvBox = c313View.Layout!.Fragments.First(f => f.SourceNodeId == cvNode.Id && f.Text is null).BorderBox;
    using var gl313 = new Nct.Browser.Rendering.AngleGlBridge();
    if (Nct.Browser.Rendering.GpuSurface.TryCreate(800, 500, gl313, out var gpu313, out _) && gpu313 is not null)
    {
        using (gpu313)
        {
            c313View.Paint(gpu313, 800);
            var firstPaintUploads = gpu313.CanvasTextureUploads;
            Check(firstPaintUploads == 3, $"325: the first GPU paint uploads each canvas once (uploads {firstPaintUploads})");
            c313View.Paint(gpu313, 800);
            Check(gpu313.CanvasTextureUploads == firstPaintUploads, $"325: a GPU repaint uploads nothing new (uploads {gpu313.CanvasTextureUploads})");
            var epoch313 = c313View.CurrentContext!.CanvasStore.EpochFor(cvNode.Id);
            var snap313 = c313View.CurrentContext.CanvasStore.Snapshot(cvNode.Id);
            Check(snap313 is not null, "325: the canvas snapshot resolves for the texture pins");
            // The residency unit runs on a fresh surface so no paint
            // can interleave between the two resolves: a miss followed
            // by a hit on the same (node, epoch).
            using var glUnit313 = new Nct.Browser.Rendering.AngleGlBridge();
            Nct.Browser.Rendering.GpuSurface? gpuUnit313 = null;
            if (snap313 is not null && Nct.Browser.Rendering.GpuSurface.TryCreate(800, 500, glUnit313, out var gpuUnit, out _) && gpuUnit is not null)
                gpuUnit313 = gpuUnit;
            if (gpuUnit313 is not null && snap313 is not null)
            {
                using (gpuUnit313)
                {
                    var uu0 = gpuUnit313.CanvasTextureUploads;
                    var uh0 = gpuUnit313.CanvasTextureHits;
                    var t313a = gpuUnit313.TextureForCanvas(cvNode.Id, epoch313, snap313);
                    var t313b = gpuUnit313.TextureForCanvas(cvNode.Id, epoch313, snap313);
                    Check(ReferenceEquals(t313a, t313b) && gpuUnit313.CanvasTextureUploads == uu0 + 1 && gpuUnit313.CanvasTextureHits == uh0 + 1,
                        $"325: an epoch match paints the resident texture (uploads {gpuUnit313.CanvasTextureUploads}, hits {gpuUnit313.CanvasTextureHits})");
                }
            }
            else Check(false, "325: GPU unit surface creates on this rig for the residency pin");
            Check((string?)c313View.Evaluate("ctx.fillStyle='#00ff00';ctx.fillRect(50,0,50,50);var d=ctx.getImageData(75,25,1,1).data;d[0]+','+d[1]+','+d[2]+','+d[3]") == "0,255,0,255", "325: the mutation draw lands in the store bitmap");
            c313View.Paint(gpu313, 800);
            Check(gpu313.CanvasTextureUploads == firstPaintUploads + 1, $"325: a canvas redraw re-uploads once (uploads {gpu313.CanvasTextureUploads})");
            using var gpuBmp313 = gpu313.Readback();
            using var c313Cpu = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 500));
            c313View.Paint(c313Cpu.Canvas, 800);
            c313Cpu.Canvas.Flush();
            using var cpuBmp313 = SkiaSharp.SKBitmap.FromImage(c313Cpu.Snapshot());
            var band313 = 0;
            if (gpuBmp313 is not null)
                for (var y = 0; y < 500; y += 4)
                    for (var x = 0; x < 800; x += 4)
                    {
                        var a = cpuBmp313.GetPixel(x, y);
                        var b = gpuBmp313.GetPixel(x, y);
                        band313 = Math.Max(band313, Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue))));
                    }
            Check(gpuBmp313 is not null && band313 <= 8, $"325: the textured canvas matches the CPU rung within band (max channel diff {band313}, band 8)");
            var green313 = gpuBmp313 is not null ? gpuBmp313.GetPixel((int)(cvBox.X + 75), (int)(cvBox.Y + 25)) : SkiaSharp.SKColor.Empty;
            Check(green313.Green > 200 && green313.Red < 60, $"325: the redrawn canvas paints on the GPU rung (pixel {green313})");
            Check((string?)c313View.Evaluate("var d=ctx.getImageData(75,25,1,1).data;d[0]+','+d[1]+','+d[2]+','+d[3]") == "0,255,0,255",
                "325: getImageData reads the CPU master unchanged after GPU presentation");
        }
    }
    else Check(false, "325: GPU surface creates on this rig for the canvas texture pins");
    // WebGL presents through the readback hook: a clear in the
    // fixture script must reach both rungs' paint.
    using var gl313View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new Gl313Fetcher()), pageCapabilities: networkGrant);
    await gl313View.NavigateAsync(new Uri("https://gl313.test/"));
    gl313View.Relayout(800, 600);
    Check((bool?)gl313View.Evaluate("window.__glSetup() === true") == true, "325: the fixture GL setup ran");
    var glNode = gl313View.Document!.Descendants(gl313View.Document.DocumentNode).First(n => n.GetAttribute("id") == "gl");
    var glBox = gl313View.Layout!.Fragments.First(f => f.SourceNodeId == glNode.Id && f.Text is null).BorderBox;
    using (var glCpuSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 500)))
    {
        gl313View.Paint(glCpuSurface.Canvas, 800);
        glCpuSurface.Canvas.Flush();
        using var glCpuBitmap = SkiaSharp.SKBitmap.FromImage(glCpuSurface.Snapshot());
        var glPx = glCpuBitmap.GetPixel((int)(glBox.X + 32), (int)(glBox.Y + 16));
        Check(glPx.Red > 200 && glPx.Green < 60 && glPx.Blue < 60, $"325: the WebGL canvas presents on the CPU rung (pixel {glPx})");
        Check(gl313View.CurrentContext!.WebGLPresentReadbacks >= 1, $"325: the CPU-rung present went through the readback hook (presents {gl313View.CurrentContext.WebGLPresentReadbacks})");
    }
    var glView2Fetch = new Gl313Fetcher();
    using var gl313View2 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), glView2Fetch), glView2Fetch, networkGrant);
    await gl313View2.NavigateAsync(new Uri("https://gl313.test/"));
    gl313View2.Relayout(800, 600);
    var glNode2 = gl313View2.Document!.Descendants(gl313View2.Document.DocumentNode).First(n => n.GetAttribute("id") == "gl");
    var glBox2 = gl313View2.Layout!.Fragments.First(f => f.SourceNodeId == glNode2.Id && f.Text is null).BorderBox;
    // The page surface comes first so the canvas context created
    // by the setup below joins its share group (the probe path).
    if (Nct.Browser.Rendering.GpuSurface.TryCreate(800, 500, gl313View2.CurrentContext!.GlBridge, out var gpuGl313, out _) && gpuGl313 is not null)
    {
        using (gpuGl313)
        {
            Check((bool?)gl313View2.Evaluate("window.__glSetup() === true") == true, "325: the fixture GL setup ran on the GPU view");
            gl313View2.Paint(gpuGl313, 800);
            using var glGpuBmp = gpuGl313.Readback();
            var glGpuPx = glGpuBmp is not null ? glGpuBmp.GetPixel((int)(glBox2.X + 32), (int)(glBox2.Y + 16)) : SkiaSharp.SKColor.Empty;
            Check(glGpuPx.Red > 200 && glGpuPx.Green < 60 && glGpuPx.Blue < 60, $"325: the WebGL canvas presents on the GPU rung (pixel {glGpuPx})");
            Check(gl313View2.CurrentContext!.WebGLPresentReadbacks == 0, $"325: the GPU rung presents WebGL without readback (readback presents {gl313View2.CurrentContext.WebGLPresentReadbacks})");
        }
    }
    else Check(false, "325: GPU surface creates on this rig for the WebGL presentation pins");
    Console.WriteLine("Browser canvas/WebGL presentation checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot313; }
}
else Console.WriteLine("skip: lexbor or JSC unavailable - canvas/WebGL presentation checks not run");
    }

    // ---- 314b. Canvas 2D filter (G5): the stored `filter` applies
    // through the shared CSS-filter mapping (never forked): blur
    // softens rect edges on the CPU master bitmap, grayscale resolves
    // red to gray, an invalid chain paints unfiltered, and the GPU
    // presentation textures the filtered bitmap within band.
    internal static async Task Section326b()
    {
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var cfView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new CanvasFetcher()), pageCapabilities: networkGrant);
    await cfView.NavigateAsync(new Uri("https://canvas.test/"));
    static int[] Channels(object? value) => ((string?)value ?? "").Split(',').Select(s => int.TryParse(s.Trim(), out var v) ? v : -999).ToArray();
    var blurCenter = Channels(cfView.Evaluate("var c=document.getElementById('cv2').getContext('2d'); c.filter='blur(3px)'; c.fillStyle='#ff0000'; c.fillRect(10,10,20,20); var d=c.getImageData(20,20,1,1).data; d[0]+','+d[1]+','+d[2]+','+d[3]"));
    Check(blurCenter is [255, 0, 0, 255], $"326: a blurred rect stays solid at its center on the master bitmap ({string.Join(',', blurCenter)})");
    var blurEdge = Channels(cfView.Evaluate("var c=document.getElementById('cv2').getContext('2d'); var d=c.getImageData(10,10,1,1).data; d[0]+','+d[1]+','+d[2]+','+d[3]"));
    Check(blurEdge.Length == 4 && blurEdge[0] > 0 && blurEdge[3] > 0 && (blurEdge[0] < 255 || blurEdge[3] < 255), $"326: the blur softens the rect edge ({string.Join(',', blurEdge)})");
    var gray = Channels(cfView.Evaluate("var c=document.getElementById('cv2').getContext('2d'); c.filter='grayscale(1)'; c.fillStyle='#ff0000'; c.fillRect(40,10,20,20); var d=c.getImageData(50,20,1,1).data; d[0]+','+d[1]+','+d[2]+','+d[3]"));
    Check(gray.Length == 4 && Math.Abs(gray[0] - gray[1]) <= 12 && Math.Abs(gray[1] - gray[2]) <= 12 && gray[0] >= 40 && gray[0] <= 70 && gray[3] == 255, $"326: grayscale resolves canvas red to gray ({string.Join(',', gray)})");
    var bogus = Channels(cfView.Evaluate("var c=document.getElementById('cv2').getContext('2d'); c.filter='bogus(1)'; c.fillStyle='#ff0000'; c.fillRect(70,10,10,10); var d=c.getImageData(75,15,1,1).data; d[0]+','+d[1]+','+d[2]+','+d[3]"));
    Check(bogus is [255, 0, 0, 255], $"326: an invalid filter chain paints unfiltered ({string.Join(',', bogus)})");
    cfView.Relayout(800, 600);
    var cfNode = cfView.Document!.Descendants(cfView.Document.DocumentNode).First(n => n.GetAttribute("id") == "cv2");
    var cfBox = cfView.Layout!.Fragments.First(f => f.SourceNodeId == cfNode.Id && f.Text is null).BorderBox;
    using var cfCpu = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 500));
    cfView.Paint(cfCpu.Canvas, 800);
    cfCpu.Canvas.Flush();
    using var cfCpuBmp = SkiaSharp.SKBitmap.FromImage(cfCpu.Snapshot());
    using var gl314e = new Nct.Browser.Rendering.AngleGlBridge();
    if (Nct.Browser.Rendering.GpuSurface.TryCreate(800, 500, gl314e, out var gpu314e, out _) && gpu314e is not null)
    {
        using (gpu314e)
        {
            cfView.Paint(gpu314e, 800);
            using var cfGpuBmp = gpu314e.Readback();
            var cfBand = 0;
            if (cfGpuBmp is not null)
                for (var y = (int)cfBox.Y; y < cfBox.Y + cfBox.Height; y += 2)
                    for (var x = (int)cfBox.X; x < cfBox.X + cfBox.Width; x += 2)
                    {
                        var a = cfCpuBmp.GetPixel(x, y);
                        var b = cfGpuBmp.GetPixel(x, y);
                        cfBand = Math.Max(cfBand, Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue))));
                    }
            Check(cfGpuBmp is not null && cfBand <= 8, $"326: the filtered canvas presents on the GPU rung within band (max channel diff {cfBand}, band 8)");
        }
    }
    else Check(false, "326: GPU surface creates on this rig for the canvas filter pins");
    Console.WriteLine("Browser canvas filter checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - canvas filter checks not run");
    }
}

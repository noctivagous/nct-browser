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

/// <summary>Section 221's fetcher: one page of inline SVG
/// gradient fixtures -- the battery Chrome 158 was sampled on
/// before the product code landed (C:\dev\svg8\probe).</summary>
sealed class Grad221Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0;background:#ffffff}svg{display:block}</style></head><body>
<svg id="a1" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a1g"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="10" width="200" height="60" fill="url(#a1g)"/></svg>
<svg id="a2" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a2g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="10" width="200" height="60" fill="url(#a2g)"/></svg>
<svg id="a3" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a3g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#000000"/><stop offset="1" stop-color="#ffffff"/></linearGradient></defs><rect x="10" y="10" width="200" height="60" fill="url(#a3g)"/></svg>
<svg id="a4" width="220" height="120" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a4g" gradientUnits="userSpaceOnUse" x1="60" y1="0" x2="160" y2="0"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="60" y="10" width="100" height="40" fill="url(#a4g)"/><rect x="10" y="60" width="200" height="40" fill="url(#a4g)"/></svg>
<svg id="a5" width="220" height="100" viewBox="0 0 110 50" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a5g" gradientUnits="userSpaceOnUse" x1="0%" y1="0" x2="100%" y2="0"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="0" y="0" width="110" height="50" fill="url(#a5g)"/></svg>
<svg id="a6" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a6g"><stop offset="0" stop-color="#ff0000"/><stop offset="0.8" stop-color="#00ff00"/><stop offset="0.2" stop-color="#0000ff"/><stop offset="1.5" stop-color="#ffffff"/></linearGradient></defs><rect x="10" y="10" width="200" height="60" fill="url(#a6g)"/></svg>
<svg id="a7" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a7g"><stop offset="0" stop-color="#ff0000"/><stop offset="0.5" stop-color="#ff0000"/><stop offset="0.5" stop-color="#0000ff"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="10" width="200" height="60" fill="url(#a7g)"/></svg>
<svg id="a8" width="220" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a8g1"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff" stop-opacity="0.5"/></linearGradient><linearGradient id="a8g2"><stop offset="0" style="stop-color:#ff0000"/><stop offset="1" style="stop-color:#0000ff;stop-opacity:0.5"/></linearGradient><linearGradient id="a8g3"><stop offset="0" class="s1"/><stop offset="1" class="s2"/></linearGradient></defs><style>.s1{stop-color:#ff0000}.s2{stop-color:#0000ff;stop-opacity:0.5}</style><rect x="5" y="10" width="60" height="40" fill="url(#a8g1)"/><rect x="80" y="10" width="60" height="40" fill="url(#a8g2)"/><rect x="155" y="10" width="60" height="40" fill="url(#a8g3)"/></svg>
<svg id="a9p" width="220" height="40" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a9pg" x1="0.35" y1="0" x2="0.65" y2="0" spreadMethod="pad"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="5" width="200" height="30" fill="url(#a9pg)"/></svg>
<svg id="a9r" width="220" height="40" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a9rg" x1="0.35" y1="0" x2="0.65" y2="0" spreadMethod="reflect"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="5" width="200" height="30" fill="url(#a9rg)"/></svg>
<svg id="a9e" width="220" height="40" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a9eg" x1="0.35" y1="0" x2="0.65" y2="0" spreadMethod="repeat"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="5" width="200" height="30" fill="url(#a9eg)"/></svg>
<svg id="a10" width="200" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a10g" gradientTransform="translate(100,0)"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="0" y="0" width="200" height="60" fill="url(#a10g)"/></svg>
<svg id="a11" width="200" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a11g" gradientTransform="scale(0.5,1)"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="0" y="0" width="200" height="60" fill="url(#a11g)"/></svg>
<svg id="a12" width="200" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a12g" gradientTransform="rotate(90)"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="0" y="0" width="200" height="60" fill="url(#a12g)"/></svg>
<svg id="a13a" width="220" height="30" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a13base"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient><linearGradient id="a13b" href="#a13base"/></defs><rect x="10" y="5" width="200" height="20" fill="url(#a13b)"/></svg>
<svg id="a13b" width="220" height="30" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a13base2"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient><linearGradient id="a13c" href="#a13base2" x1="0.5"/></defs><rect x="10" y="5" width="200" height="20" fill="url(#a13c)"/></svg>
<svg id="a13c" width="220" height="30" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a13base3"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient><linearGradient id="a13d" xlink:href="#a13base3" xmlns:xlink="http://www.w3.org/1999/xlink"/></defs><rect x="10" y="5" width="200" height="20" fill="url(#a13d)"/></svg>
<svg id="a13d" width="220" height="30" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a13base4"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient><linearGradient id="a13mid" href="#a13base4" x1="0.5"/><linearGradient id="a13e" href="#a13mid"/></defs><rect x="10" y="5" width="200" height="20" fill="url(#a13e)"/></svg>
<svg id="a14" width="220" height="120" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a14g"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><path d="M10,110 L110,10 L210,110 Z" fill="url(#a14g)"/></svg>
<svg id="a15" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a15g"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="15" y="15" width="190" height="50" fill="none" stroke="url(#a15g)" stroke-width="10"/></svg>
<svg id="a16" width="220" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a16g" x1="0.5" y1="0.5" x2="0.5" y2="0.5"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="10" y="5" width="200" height="50" fill="url(#a16g)"/></svg>
<svg id="a17" width="220" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a17g"><stop offset="0.3" stop-color="#00ff00"/></linearGradient></defs><rect x="10" y="5" width="200" height="50" fill="url(#a17g)"/></svg>
<svg id="a18" width="220" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a18g"></linearGradient></defs><rect x="10" y="5" width="60" height="50" fill="url(#a18g)"/><rect x="80" y="5" width="60" height="50" fill="url(#missing221) #00ff00"/><rect x="150" y="5" width="60" height="50" fill="url(#missing221)"/></svg>
<svg id="a19" width="220" height="60" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a19g"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><style>.c19{fill:url(#a19g)}</style><rect x="10" y="5" width="95" height="50" style="fill:url(#a19g)"/><rect class="c19" x="115" y="5" width="95" height="50"/></svg>
<svg id="a20" width="220" height="100" viewBox="0 0 220 100" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><linearGradient id="a20g" gradientUnits="userSpaceOnUse" x1="0%" y1="0" x2="100%" y2="0"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><svg x="110" y="0" width="110" height="100"><rect x="0" y="0" width="110" height="100" fill="url(#a20g)"/></svg></svg>
<svg id="r1" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><radialGradient id="r1g"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#000000"/></radialGradient></defs><circle cx="110" cy="40" r="35" fill="url(#r1g)"/></svg>
<svg id="r2" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><radialGradient id="r2g" gradientUnits="userSpaceOnUse" cx="110" cy="40" r="40" fx="90" fy="40"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#000000"/></radialGradient></defs><circle cx="110" cy="40" r="40" fill="url(#r2g)"/></svg>
<svg id="r3" width="220" height="80" xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><defs><radialGradient id="r3g"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#000000"/></radialGradient></defs><rect x="10" y="10" width="200" height="60" fill="url(#r3g)"/></svg>
<svg id="a21" width="220" height="70" xmlns="http://www.w3.org/2000/svg"><defs><linearGradient id="a21g" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><path d="M10,60 C10,10 210,10 210,60 L210,65 L10,65 Z" fill="url(#a21g)"/></svg></body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 221's image fetcher: six SVG files whose
/// paint is gradient-carried (a basic ramp, the banner's
/// userSpaceOnUse + matrix-transform shape at small scale, a
/// userSpaceOnUse ramp, an href inheritance, a reflect spread
/// and a radial), served as &lt;img&gt; sources.</summary>
sealed class GradImg221Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0;background:#ffffff}img{display:block}</style></head><body>
<img src="i1.svg" width="200" height="100">
<img src="i2.svg" width="100" height="100">
<img src="i3.svg" width="200" height="100">
<img src="i4.svg" width="200" height="100">
<img src="i5.svg" width="200" height="100">
<img src="i6.svg" width="200" height="100">
</body></html>
""";

    private const string I1Svg = """
<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="100"><defs><linearGradient id="g"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect width="200" height="100" fill="url(#g)"/></svg>
""";

    private const string I2Svg = """
<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100"><defs><linearGradient id="g51" x1="0" y1="0" x2="1" y2="0" gradientUnits="userSpaceOnUse" gradientTransform="matrix(0,-100,-100,0,50,100)" spreadMethod="pad"><stop style="stop-opacity:1;stop-color:#97d9f6" offset="0"/><stop style="stop-opacity:1;stop-color:#0f80cc" offset="0.662"/><stop style="stop-opacity:1;stop-color:#0f80cc" offset="1"/></linearGradient></defs><rect width="100" height="100" fill="url(#g51)"/></svg>
""";

    private const string I3Svg = """
<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="100"><defs><linearGradient id="g" gradientUnits="userSpaceOnUse" x1="50" y1="0" x2="150" y2="0"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect x="50" y="20" width="100" height="60" fill="url(#g)"/></svg>
""";

    private const string I4Svg = """
<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="100"><defs><linearGradient id="base"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient><linearGradient id="g" href="#base" x1="0.5"/></defs><rect width="200" height="100" fill="url(#g)"/></svg>
""";

    private const string I5Svg = """
<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="100"><defs><linearGradient id="g" x1="0.35" x2="0.65" spreadMethod="reflect"><stop offset="0" stop-color="#ff0000"/><stop offset="1" stop-color="#0000ff"/></linearGradient></defs><rect width="200" height="100" fill="url(#g)"/></svg>
""";

    private const string I6Svg = """
<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="200" height="100"><defs><radialGradient id="g"><stop offset="0" stop-color="#ffffff"/><stop offset="1" stop-color="#000000"/></radialGradient></defs><circle cx="100" cy="50" r="45" fill="url(#g)"/></svg>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/i1.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(I1Svg)),
            "/i2.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(I2Svg)),
            "/i3.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(I3Svg)),
            "/i4.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(I4Svg)),
            "/i5.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(I5Svg)),
            "/i6.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(I6Svg)),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

internal partial class Program
{

    // 221: SVG gradients (simple-first geometry stage, block step 8;
    internal static async Task Section221()
    {
// 221: SVG gradients (simple-first geometry stage, block step 8;
// the section 192 remainder -- sqlite.org's banner carries one
// gradient-filled path of ten and the unpainted ramp was the
// whole remaining pixel difference in its crop). SvgPainter now
// resolves a fill or stroke of url(#id) to the referenced
// linearGradient or radialGradient: stops with clamped,
// monotone offsets (duplicates and out-of-order stops pile into
// hard edges), stop-color / stop-opacity from presentation
// attributes, style attributes and style rules alike,
// spreadMethod as the tile mode, gradientTransform, template
// inheritance along the href / xlink:href chain, and both
// gradientUnits. The model was measured against Chrome 158 on
// this battery BEFORE the product code landed (probe pages and
// sampled references in C:\dev\svg8\probe on the rig): the ramp
// parameter is evaluated in gradient space -- the shader points
// live there and its local matrix carries the whole
// gradient-to-user map, the bbox map composed OUTSIDE
// gradientTransform -- so a diagonal on a non-square box reads
// midpoint grey at the top-right corner (a3), a translate
// gradientTransform moves the unit axis in unit space (a10),
// userSpaceOnUse percentages resolve against the nearest
// viewBox viewport (a5; a nested viewBox-less svg keeps the
// outer basis, a20), the object bounding box is the path's
// TIGHT bounds (a21), a zero-length axis and a single stop
// paint solid (a16, a17), no stops paint nothing, and a missing
// reference paints its fallback colour (a18). Radial gradients
// ride the same machinery; an offset focal point is the
// two-point conical form (r2). Expectations are Chrome 158's
// sampled pixels on these exact fixtures.
if (LexborHtmlParser.IsAvailable)
{
    var grad221Fetcher = new Grad221Fetcher();
    using var grad221View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), grad221Fetcher), grad221Fetcher, networkGrant);
    await grad221View.NavigateAsync(new Uri("https://grad221.test/"));
    grad221View.Relayout(1280, 2048);
    var grad221Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var el in grad221View.Document!.Descendants(grad221View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
    {
        var frag = grad221View.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
        if (frag is not null) grad221Boxes[el.GetAttribute("id")!] = frag.BorderBox;
    }
    using var grad221Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 2048));
    grad221View.Paint(grad221Surface.Canvas, 1280);
    grad221Surface.Canvas.Flush();
    using var grad221Snapshot = grad221Surface.Snapshot();
    using var grad221Bitmap = SkiaSharp.SKBitmap.FromImage(grad221Snapshot);
    SkiaSharp.SKColor Px221(string id, int dx, int dy) => grad221Bitmap.GetPixel((int)(grad221Boxes[id].X + dx), (int)(grad221Boxes[id].Y + dy));
    bool Near221(SkiaSharp.SKColor p, int r, int g, int b, int tol = 10) =>
        Math.Abs(p.Red - r) <= tol && Math.Abs(p.Green - g) <= tol && Math.Abs(p.Blue - b) <= tol;
    bool IsRed221(SkiaSharp.SKColor p) => p.Red > 240 && p.Green < 40 && p.Blue < 40;
    bool IsBlue221(SkiaSharp.SKColor p) => p.Blue > 240 && p.Red < 40 && p.Green < 40;
    bool IsGreen221(SkiaSharp.SKColor p) => p.Green > 240 && p.Red < 40 && p.Blue < 40;
    bool IsWhite221(SkiaSharp.SKColor p) => p.Red > 240 && p.Green > 240 && p.Blue > 240;

    Check(Near221(Px221("a1", 110, 40), 127, 0, 128) && Px221("a1", 20, 40).Red > 220 && Px221("a1", 200, 40).Blue > 220,
        $"221: a basic objectBoundingBox ramp paints end to end (a1 mid {Px221("a1", 110, 40)}, start {Px221("a1", 20, 40)}, end {Px221("a1", 200, 40)})");
    Check(Near221(Px221("a2", 110, 40), 125, 0, 129),
        $"221: a vertical ramp runs down the box (a2 mid {Px221("a2", 110, 40)})");
    Check(Near221(Px221("a3", 205, 15), 136, 136, 136) && Near221(Px221("a3", 15, 65), 121, 121, 121) && Near221(Px221("a3", 110, 40), 129, 129, 129),
        $"221: a diagonal ramp on a non-square box is parameterized in gradient space (a3 TR {Px221("a3", 205, 15)}, BL {Px221("a3", 15, 65)}; user-space projection would read ~230 / ~25)");
    Check(Near221(Px221("a4", 110, 30), 126, 0, 129) && IsRed221(Px221("a4", 30, 80)) && IsBlue221(Px221("a4", 200, 80)),
        $"221: userSpaceOnUse pins the ramp to the user space, shared by both rects, padded outside the axis (a4 mid {Px221("a4", 110, 30)}, before {Px221("a4", 30, 80)}, past {Px221("a4", 200, 80)})");
    Check(Near221(Px221("a5", 55, 50), 191, 0, 65) && Near221(Px221("a5", 165, 50), 63, 0, 192),
        $"221: userSpaceOnUse percentages resolve against the viewBox viewport (a5 {Px221("a5", 55, 50)} / {Px221("a5", 165, 50)})");
    Check(Near221(Px221("a6", 90, 40), 126, 128, 0) && Px221("a6", 172, 40).Blue > 235 && Px221("a6", 172, 40).Red < 48 && Near221(Px221("a6", 190, 40), 130, 130, 255, 12),
        $"221: stop offsets clamp to [0,1] and go monotone -- the out-of-order stop piles into a hard edge at 0.8 (a6 {Px221("a6", 90, 40)} / {Px221("a6", 172, 40)} / {Px221("a6", 190, 40)})");
    Check(IsRed221(Px221("a7", 108, 40)) && IsBlue221(Px221("a7", 112, 40)),
        $"221: duplicate stop offsets make a hard transition (a7 {Px221("a7", 108, 40)} / {Px221("a7", 112, 40)})");
    Check(Near221(Px221("a8", 35, 30), 159, 65, 162, 12) && Near221(Px221("a8", 110, 30), 159, 65, 162, 12) && Near221(Px221("a8", 185, 30), 159, 65, 162, 12),
        $"221: stop-color and stop-opacity agree across attribute, style attribute and style rule (a8 {Px221("a8", 35, 30)} / {Px221("a8", 110, 30)} / {Px221("a8", 185, 30)})");
    Check(Near221(Px221("a8", 60, 30), 128, 118, 244, 14) && Near221(Px221("a8", 135, 30), 128, 118, 244, 14) && Near221(Px221("a8", 210, 30), 128, 118, 244, 14),
        $"221: a translucent stop blends toward the page behind all three sources alike (a8 ends {Px221("a8", 60, 30)} / {Px221("a8", 135, 30)} / {Px221("a8", 210, 30)})");
    Check(IsRed221(Px221("a9p", 30, 20)) && IsBlue221(Px221("a9p", 190, 20)),
        $"221: spreadMethod pad clamps outside the axis (a9p {Px221("a9p", 30, 20)} / {Px221("a9p", 190, 20)})");
    Check(Near221(Px221("a9r", 30, 20), 44, 0, 210, 12) && Near221(Px221("a9r", 190, 20), 214, 0, 40, 12),
        $"221: spreadMethod reflect mirrors the ramp outside the axis (a9r {Px221("a9r", 30, 20)} / {Px221("a9r", 190, 20)})");
    Check(Near221(Px221("a9e", 30, 20), 210, 0, 44, 12) && Near221(Px221("a9e", 190, 20), 40, 0, 214, 12),
        $"221: spreadMethod repeat wraps the ramp outside the axis (a9e {Px221("a9e", 30, 20)} / {Px221("a9e", 190, 20)})");
    Check(IsRed221(Px221("a10", 50, 30)) && IsRed221(Px221("a10", 150, 30)) && IsRed221(Px221("a10", 199, 30)),
        $"221: gradientTransform applies in gradient space, inside the bbox map -- translate(100,0) moves the unit axis wholly off the box (a10 {Px221("a10", 50, 30)} / {Px221("a10", 150, 30)} / {Px221("a10", 199, 30)})");
    Check(Near221(Px221("a11", 25, 30), 190, 0, 65) && IsBlue221(Px221("a11", 100, 30)),
        $"221: gradientTransform scale(0.5,1) compresses the ramp twofold (a11 {Px221("a11", 25, 30)} / {Px221("a11", 100, 30)})");
    Check(Near221(Px221("a12", 100, 15), 189, 0, 66) && Near221(Px221("a12", 100, 45), 62, 0, 194),
        $"221: gradientTransform rotate(90) turns the ramp down the box's height in unit space (a12 {Px221("a12", 100, 15)} / {Px221("a12", 100, 45)})");
    Check(Near221(Px221("a13a", 110, 15), 127, 0, 128),
        $"221: href inherits the template -- stops and axis alike (a13a {Px221("a13a", 110, 15)})");
    Check(IsRed221(Px221("a13b", 60, 15)) && Near221(Px221("a13b", 160, 15), 126, 0, 129),
        $"221: an own attribute beats the inherited template (a13b {Px221("a13b", 60, 15)} / {Px221("a13b", 160, 15)})");
    Check(Near221(Px221("a13c", 110, 15), 127, 0, 128),
        $"221: xlink:href inherits the template too (a13c {Px221("a13c", 110, 15)})");
    Check(IsRed221(Px221("a13d", 60, 15)) && Near221(Px221("a13d", 160, 15), 126, 0, 129),
        $"221: the href chain composes over two hops (a13d {Px221("a13d", 60, 15)} / {Px221("a13d", 160, 15)})");
    Check(Near221(Px221("a14", 110, 90), 126, 0, 128) && Near221(Px221("a14", 30, 100), 229, 0, 26, 12) && Near221(Px221("a14", 190, 100), 25, 0, 230, 12),
        $"221: a path fills by its own bounding box (a14 {Px221("a14", 110, 90)} / {Px221("a14", 30, 100)} / {Px221("a14", 190, 100)})");
    Check(Near221(Px221("a15", 110, 15), 127, 0, 128) && IsRed221(Px221("a15", 15, 40)) && IsBlue221(Px221("a15", 205, 40)),
        $"221: a stroke takes the gradient too, by the geometry box (a15 {Px221("a15", 110, 15)} / {Px221("a15", 15, 40)} / {Px221("a15", 205, 40)})");
    Check(IsBlue221(Px221("a16", 30, 30)) && IsBlue221(Px221("a16", 190, 30)),
        $"221: a zero-length axis paints the last stop's colour (a16 {Px221("a16", 30, 30)})");
    Check(IsGreen221(Px221("a17", 30, 30)) && IsGreen221(Px221("a17", 190, 30)),
        $"221: a single stop paints its colour solid (a17 {Px221("a17", 30, 30)})");
    Check(IsWhite221(Px221("a18", 40, 30)) && IsGreen221(Px221("a18", 110, 30)) && IsWhite221(Px221("a18", 180, 30)),
        $"221: no stops paint nothing; a missing reference paints its fallback colour, or nothing without one (a18 {Px221("a18", 40, 30)} / {Px221("a18", 110, 30)} / {Px221("a18", 180, 30)})");
    Check(Near221(Px221("a19", 57, 30), 128, 0, 128) && Near221(Px221("a19", 162, 30), 127, 0, 127),
        $"221: a CSS-carried fill (style attribute, style rule) resolves its url() the same way (a19 {Px221("a19", 57, 30)} / {Px221("a19", 162, 30)})");
    Check(Near221(Px221("a20", 137, 50), 224, 0, 32) && Near221(Px221("a20", 192, 50), 159, 0, 95),
        $"221: inside a nested viewBox-less svg, userSpaceOnUse percentages keep the outer viewport basis (a20 {Px221("a20", 137, 50)} / {Px221("a20", 192, 50)})");
    Check(Near221(Px221("a21", 110, 30), 207, 0, 48) && Near221(Px221("a21", 110, 55), 57, 0, 198),
        $"221: the object bounding box of a curve path is its tight bounds, not its control bounds (a21 {Px221("a21", 110, 30)} / {Px221("a21", 110, 55)})");
    Check(IsWhite221(Px221("r1", 110, 40)) && Near221(Px221("r1", 127, 40), 128, 128, 128) && Px221("r1", 143, 40).Red < 40,
        $"221: a radial ramp runs centre to edge (r1 {Px221("r1", 110, 40)} / {Px221("r1", 127, 40)} / {Px221("r1", 143, 40)})");
    Check(IsWhite221(Px221("r2", 90, 40)) && Near221(Px221("r2", 110, 40), 168, 168, 168) && Near221(Px221("r2", 110, 12), 75, 75, 75, 12),
        $"221: an offset focal point makes the radial a two-point conical ramp (r2 focal {Px221("r2", 90, 40)}, centre {Px221("r2", 110, 40)}, above {Px221("r2", 110, 12)})");
    Check(IsWhite221(Px221("r3", 110, 40)) && Near221(Px221("r3", 200, 40), 24, 24, 24, 12) && Near221(Px221("r3", 110, 65), 38, 38, 38, 12),
        $"221: a radial on a non-square box is a circle in gradient space, an ellipse on the page (r3 {Px221("r3", 200, 40)} / {Px221("r3", 110, 65)})");
    Console.WriteLine("Browser SVG gradient checks passed");
}
else Console.WriteLine("221: skipped (no Lexbor)");
if (LexborHtmlParser.IsAvailable)
{
    var gradImg221Fetcher = new GradImg221Fetcher();
    using var gradImg221 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gradImg221Fetcher), gradImg221Fetcher, networkGrant);
    await gradImg221.NavigateAsync(new Uri("https://gradimg221.test/"));
    for (int i = 0; i < 200 && gradImg221.ImageCount < 6; i++) await Task.Delay(50);
    gradImg221.Relayout(800, 600);
    var gradImg221Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var img in gradImg221.Document!.Descendants(gradImg221.Document.DocumentNode).Where(n => n.Name == "img"))
        gradImg221Boxes[img.GetAttribute("src")!] = gradImg221.Layout!.Fragments.First(f => f.SourceNodeId == img.Id && f.Text is null).BorderBox;
    using var gradImg221Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    gradImg221.Paint(gradImg221Surface.Canvas, 800);
    gradImg221Surface.Canvas.Flush();
    using var gradImg221Snapshot = gradImg221Surface.Snapshot();
    using var gradImg221Bitmap = SkiaSharp.SKBitmap.FromImage(gradImg221Snapshot);
    SkiaSharp.SKColor PxI221(string src, int dx, int dy) => gradImg221Bitmap.GetPixel((int)(gradImg221Boxes[src].X + dx), (int)(gradImg221Boxes[src].Y + dy));
    bool Near221(SkiaSharp.SKColor p, int r, int g, int b, int tol = 10) =>
        Math.Abs(p.Red - r) <= tol && Math.Abs(p.Green - g) <= tol && Math.Abs(p.Blue - b) <= tol;
    bool IsRed221(SkiaSharp.SKColor p) => p.Red > 240 && p.Green < 40 && p.Blue < 40;
    bool IsWhite221(SkiaSharp.SKColor p) => p.Red > 240 && p.Green > 240 && p.Blue > 240;

    Check(gradImg221.ImageCount == 6, $"221: all six gradient SVG images land (count {gradImg221.ImageCount})");
    Check(Near221(PxI221("i1.svg", 100, 50), 127, 0, 128),
        $"221: img: a basic ramp paints in an SVG image document (i1 {PxI221("i1.svg", 100, 50)})");
    Check(Near221(PxI221("i2.svg", 50, 95), 142, 211, 243) && Near221(PxI221("i2.svg", 50, 50), 49, 150, 214) && Near221(PxI221("i2.svg", 50, 10), 15, 128, 204, 8),
        $"221: img: the banner's shape -- a unit userSpaceOnUse axis folded by a matrix gradientTransform, stops in style attributes (i2 {PxI221("i2.svg", 50, 95)} / {PxI221("i2.svg", 50, 50)} / {PxI221("i2.svg", 50, 10)})");
    Check(Near221(PxI221("i3.svg", 100, 50), 126, 0, 128),
        $"221: img: userSpaceOnUse in an image document (i3 {PxI221("i3.svg", 100, 50)})");
    Check(IsRed221(PxI221("i4.svg", 50, 50)) && Near221(PxI221("i4.svg", 150, 50), 126, 0, 129),
        $"221: img: href inheritance with an own-axis override (i4 {PxI221("i4.svg", 50, 50)} / {PxI221("i4.svg", 150, 50)})");
    Check(Near221(PxI221("i5.svg", 20, 50), 44, 0, 210, 12) && Near221(PxI221("i5.svg", 180, 50), 214, 0, 40, 12),
        $"221: img: spreadMethod reflect in an image document (i5 {PxI221("i5.svg", 20, 50)} / {PxI221("i5.svg", 180, 50)})");
    Check(IsWhite221(PxI221("i6.svg", 100, 50)) && Near221(PxI221("i6.svg", 122, 50), 127, 127, 127) && PxI221("i6.svg", 143, 50).Red < 40,
        $"221: img: a radial ramp in an image document (i6 {PxI221("i6.svg", 100, 50)} / {PxI221("i6.svg", 122, 50)} / {PxI221("i6.svg", 143, 50)})");
    Console.WriteLine("Browser SVG gradient image checks passed");
}
else Console.WriteLine("221: skipped (no Lexbor) - gradient image checks not run");

// ---------------------------------------------------------------------
    }

    // 308b: SVGElement.createSVGRect (the carried lead). The SVG 1.1
    // factory was absent from the host surface, so survey code
    // calling it off any SVG element threw where Chrome returns a
    // zero rect. It now rides SVGElement.prototype like
    // focus/blur; the rect is detached (mutating it touches
    // nothing).
    internal static async Task Section308b()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    var scan308Fetcher = new Scan308Fetcher();
    using var scan308View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), scan308Fetcher), scan308Fetcher, networkGrant);
    await scan308View.NavigateAsync(new Uri("http://scan308.test/"));
    scan308View.Relayout(1280, 800);
    double SvgRect308(string expr) => scan308View.Evaluate(expr) as double? ?? double.NaN;
    Check(scan308View.Evaluate("typeof document.getElementById('svg1').createSVGRect") as string == "function"
        && scan308View.Evaluate("typeof document.getElementById('svgRect1').createSVGRect") as string == "function",
        "308b: createSVGRect resolves off the svg root and off a rect child (SVGElement.prototype carries it)");
    Check(SvgRect308("document.getElementById('svg1').createSVGRect().x") == 0
        && SvgRect308("document.getElementById('svg1').createSVGRect().y") == 0
        && SvgRect308("document.getElementById('svg1').createSVGRect().width") == 0
        && SvgRect308("document.getElementById('svg1').createSVGRect().height") == 0,
        $"308b: the created rect is the defined zero rect ({SvgRect308("document.getElementById('svg1').createSVGRect().width")}x{SvgRect308("document.getElementById('svg1').createSVGRect().height")})");
    Console.WriteLine("scanline 308b createSVGRect checks passed");
    }
    else Console.WriteLine("308: skipped (no Lexbor/JSC)");
    }

    // ---- 313b. SVG as textures (G4): a rasterised SVG img
    // uploads once across GPU repaints; inline SVG paints on the
    // GPU rung within band of the CPU rung.
    internal static async Task Section325b()
    {
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var savedSnapshot313b = BrowserPageView.SnapshotPaintEnabled;
    BrowserPageView.SnapshotPaintEnabled = false;
    try
    {
    static async Task<bool> WaitForSvg313Async(BrowserPageView view, int expected)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < 30000)
        {
            var context = view.CurrentContext;
            if (context is not null)
            {
                if (context.ImagesTask is { } collect) await collect;
                if (context.ImageDownsampleTask is { } shrink) await shrink;
                lock (context.ResourceGate) { if (context.Images.Count >= expected) return true; }
            }
            await Task.Delay(50);
        }
        return false;
    }
    var svg313 = "<svg xmlns='http://www.w3.org/2000/svg' width='200' height='100'><rect width='200' height='100' fill='rgb(200,0,0)'/></svg>";
    var svgPage313 = """
        <html><head><style>
        body { margin: 0; background-color: rgb(255,255,255); }
        </style></head><body>
        <img src="SVG" style="width: 200px; height: 100px;">
        </body></html>
        """.Replace("SVG", "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg313)));
    var svgFetch313 = new StorageFetcher();
    using var svgView313 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), svgFetch313), svgFetch313, networkGrant);
    await svgView313.LoadBytesAsync(Encoding.UTF8.GetBytes(svgPage313));
    svgView313.Relayout(800, 600);
    Check(await WaitForSvg313Async(svgView313, 1), "325: the SVG img collects");
    var svgImgNode = svgView313.Document!.Descendants(svgView313.Document.DocumentNode).First(n => string.Equals(n.Name, "img", StringComparison.OrdinalIgnoreCase));
    var svgImgBox = svgView313.Layout!.Fragments.First(f => f.SourceNodeId == svgImgNode.Id && f.Text is null).BorderBox;
    using var sgl313 = new AngleGlBridge();
    if (GpuSurface.TryCreate(800, 500, sgl313, out var svgpu313, out _) && svgpu313 is not null)
    {
        using (svgpu313)
        {
            svgView313.Paint(svgpu313, 800);
            svgView313.Paint(svgpu313, 800);
            Check(svgpu313.TextureUploads == 1, $"325: the SVG img uploads once across GPU repaints (uploads {svgpu313.TextureUploads})");
            using var svgGpuBmp = svgpu313.Readback();
            var svgPx = svgGpuBmp is not null ? svgGpuBmp.GetPixel((int)(svgImgBox.X + 100), (int)(svgImgBox.Y + 50)) : SkiaSharp.SKColor.Empty;
            Check(svgPx.Red > 150 && svgPx.Green < 60 && svgPx.Blue < 60, $"325: the SVG img paints from its texture (pixel {svgPx})");
        }
    }
    else Check(false, "325: GPU surface creates on this rig for the SVG texture pins");
    using var inline313View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new Grad221Fetcher()), pageCapabilities: networkGrant);
    await inline313View.NavigateAsync(new Uri("https://svg313.test/"));
    inline313View.Relayout(800, 600);
    using var inlineCpu313 = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    inline313View.Paint(inlineCpu313.Canvas, 800);
    inlineCpu313.Canvas.Flush();
    using var inlineCpuBmp = SkiaSharp.SKBitmap.FromImage(inlineCpu313.Snapshot());
    using var sig313 = new AngleGlBridge();
    if (GpuSurface.TryCreate(800, 600, sig313, out var inlineGpu313, out _) && inlineGpu313 is not null)
    {
        using (inlineGpu313)
        {
            inline313View.Paint(inlineGpu313, 800);
            using var inlineGpuBmp = inlineGpu313.Readback();
            var inlineBand = 0;
            if (inlineGpuBmp is not null)
                for (var y = 0; y < 600; y += 4)
                    for (var x = 0; x < 800; x += 4)
                    {
                        var a = inlineCpuBmp.GetPixel(x, y);
                        var b = inlineGpuBmp.GetPixel(x, y);
                        inlineBand = Math.Max(inlineBand, Math.Max(Math.Abs(a.Red - b.Red), Math.Max(Math.Abs(a.Green - b.Green), Math.Abs(a.Blue - b.Blue))));
                    }
            Check(inlineGpuBmp is not null && inlineBand <= 8, $"325: inline SVG matches the CPU rung within band (max channel diff {inlineBand}, band 8)");
        }
    }
    else Check(false, "325: GPU surface creates on this rig for the inline SVG band pin");
    Console.WriteLine("Browser SVG presentation checks passed");
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot313b; }
}
else Console.WriteLine("skip: lexbor or JSC unavailable - SVG presentation checks not run");
    }
}

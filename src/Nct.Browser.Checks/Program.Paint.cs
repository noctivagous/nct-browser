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

sealed class StressFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><body><div id="root"></div>
        <script>
        window.__mutations = 0;
        setInterval(() => {
            const d = document.createElement('div');
            d.textContent = 'node ' + window.__mutations;
            document.body.appendChild(d);
            if (document.body.children.length > 40) document.body.removeChild(document.body.children[0]);
            window.__mutations++;
        }, 0);
        </script></body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

sealed class CullFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><head><style>
        body { margin: 0; }
        .a { height: 100px; background: rgb(255,0,0); }
        .spacer { height: 800px; }
        .caster { height: 100px; background: rgb(0,0,0); box-shadow: 0 400px 0 0 rgb(0,0,255); }
        .moved { height: 100px; background: rgb(0,200,0); transform: translateY(1500px); }
        .spacer2 { height: 1300px; }
        .tail { height: 100px; background: rgb(255,200,0); }
        p { font-size: 20px; margin: 0; }
        </style></head><body>
        <div class="a"></div><div class="spacer"></div><div class="caster"></div>
        <p>band text sample for glyph overhang</p>
        <div class="moved"></div><div class="spacer2"></div><div class="tail"></div>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves the section 220 page: one 100x100 source
/// (red left half, blue right half, a white dot at (25, 25))
/// shown under each object-fit value and one object-position,
/// on a dark grey page.</summary>
sealed class Fit220Fetcher : PageFetcher
{
    private static byte[] Quad()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(100, 100));
        var canvas = surface.Canvas;
        using var red = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(220, 30, 30) };
        using var blue = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(30, 30, 220) };
        using var white = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White };
        canvas.DrawRect(new SkiaSharp.SKRect(0, 0, 50, 100), red);
        canvas.DrawRect(new SkiaSharp.SKRect(50, 0, 100, 100), blue);
        canvas.DrawCircle(25, 25, 5, white);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = "<html><head><style>body { margin: 0; background: #333333; } div { line-height: 0; }</style></head><body>"
        + "<div><img id=\"f1\" src=\"/quad.png\" style=\"width:200px;height:100px;object-fit:contain\"></div>"
        + "<div><img id=\"f2\" src=\"/quad.png\" style=\"width:200px;height:100px;object-fit:cover\"></div>"
        + "<div><img id=\"f3\" src=\"/quad.png\" style=\"width:200px;height:100px\"></div>"
        + "<div><img id=\"f4\" src=\"/quad.png\" style=\"width:200px;height:100px;object-fit:none\"></div>"
        + "<div><img id=\"f5\" src=\"/quad.png\" style=\"width:200px;height:100px;object-fit:scale-down\"></div>"
        + "<div><img id=\"f6\" src=\"/quad.png\" style=\"width:50px;height:50px;object-fit:scale-down\"></div>"
        + "<div><img id=\"f7\" src=\"/quad.png\" style=\"width:200px;height:100px;object-fit:contain;object-position:left top\"></div>"
        + "</body></html>";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        "/quad.png" => new FetchedPage(uri, 200, "image/png", null, Quad()),
        _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

sealed class List241Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff;font-family:Arial;font-size:16px}
</style></head><body>
<ul id="u1"><li id="i1">one</li><li id="i2">two</li></ul>
<ol id="o1"><li id="n1">first</li><li id="n2">second</li></ol>
<ol id="o2" start="7"><li id="s7">seven</li></ol>
<ol id="o3" reversed><li id="r1">rfirst</li><li id="r2">rsecond</li><li id="r3">rthird</li></ol>
<ul id="u2"><li>outer<ul><li id="nest1">nested</li></ul></li></ul>
<ol id="o4"><li value="9" id="v9">nine</li><li id="v10">ten</li></ol>
<ul id="u3" style="list-style-type:square"><li id="sq1">square item</li></ul>
<ul id="u4" style="list-style-position:inside"><li id="in1">inside item</li></ul>
<ol id="o5" type="a"><li id="ta1">alpha</li><li id="ta2">beta</li></ol>
<ul id="u5" style="list-style:none"><li id="no1">no marker</li></ul>
</body></html>
""";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

/// <summary>Section 238's fetcher: one page of mask fixtures and
/// the bars mask image (three opaque black bars on a transparent
/// 20x20 field, the Commons menu-glyph shape). Requested paths
/// are recorded so the section can pin that the collection pass
/// fetches mask images.</summary>
sealed class Mask238Fetcher : PageFetcher
{
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Requested = new();

    private static byte[] Bars()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(20, 20));
        var canvas = surface.Canvas;
        canvas.Clear(SkiaSharp.SKColors.Transparent);
        using var black = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black };
        canvas.DrawRect(new SkiaSharp.SKRect(2, 4, 18, 6), black);
        canvas.DrawRect(new SkiaSharp.SKRect(2, 9, 18, 11), black);
        canvas.DrawRect(new SkiaSharp.SKRect(2, 14, 18, 16), black);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
div{width:100px;height:100px;background:rgb(32,33,34)}
#m1{-webkit-mask-image:url(/bars.png);mask-image:url(/bars.png);mask-size:100% 100%}
#m2{-webkit-mask-image:url(/bars.png);-webkit-mask-size:100% 100%}
#m3{mask-image:url(/bars.png);mask-repeat:no-repeat;mask-position:center}
#m4{background:rgb(255,0,0);mask-image:linear-gradient(to right, rgba(0,0,0,1), rgba(0,0,0,0))}
#m5{mask-image:url(/bars.png)}
</style></head><body>
<div id="m1"></div><div id="m2"></div><div id="m3"></div><div id="m4"></div><div id="m5"></div>
</body></html>
""";

    private static FetchedPage Serve(Uri uri)
    {
        Requested[uri.AbsolutePath] = 0;
        return uri.AbsolutePath switch
        {
            "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
            "/bars.png" => new FetchedPage(uri, 200, "image/png", null, Bars()),
            _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
        };
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

/// <summary>Section 237's fetcher: one page of border and
/// outline fixtures (no subresources).</summary>
sealed class Borders237Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
div{width:100px;height:40px}
#b1{border-bottom:2px solid rgb(255,0,0)}
#b2{border-top:4px solid rgb(0,0,255)}
#b3{border-left-width:6px;border-left-style:solid;border-left-color:rgb(0,200,0)}
#b4{border:2px solid rgb(51,51,51);border-bottom-color:rgb(204,0,0)}
#b5{border-width:1px 2px 3px 4px;border-style:solid;border-color:rgb(0,0,0)}
#b6{margin:20px;outline:3px solid rgb(204,0,0)}
#b7{margin:20px;outline:3px solid rgb(204,0,0);outline-offset:5px}
#b8{border-top:4px dashed rgb(0,0,0)}
#b9{border:6px double rgb(0,0,0)}
#b10{border:6px groove rgb(192,192,192)}
#b11{border:4px hidden rgb(255,0,0)}
#b12{border:2px none rgb(255,0,0)}
#b13{border:2px solid rgb(51,51,51);border-radius:3px}
</style></head><body>
<div id="b1"></div><div id="b2"></div><div id="b3"></div><div id="b4"></div>
<div id="b5"></div><div id="b6"></div><div id="b7"></div><div id="b8"></div>
<div id="b9"></div><div id="b10"></div><div id="b11"></div><div id="b12"></div>
<div id="b13"></div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 236's fetcher: one page of visibility and
/// opacity fixtures (no subresources).</summary>
sealed class Vis236Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
#v1{width:200px;height:60px;background:rgb(255,0,0)}
#v1c{width:100px;height:60px;visibility:hidden;background:rgb(0,0,255)}
#v2{width:200px;height:60px;visibility:hidden;background:rgb(255,0,0)}
#v2c{width:100px;height:60px;visibility:visible;background:rgb(0,0,255)}
#v3{width:200px;height:60px;opacity:0;background:rgb(255,0,0)}
#v4{width:200px;height:60px;opacity:0.5;background:rgb(0,0,0)}
#v5{position:relative;width:200px;height:60px;opacity:0.5}
#v5a{height:60px;background:rgb(255,0,0)}
#v5b{position:absolute;left:0;top:0;width:100px;height:60px;background:rgb(0,0,255)}
#v6{width:200px;height:60px;opacity:0}
#v6c{width:100px;height:60px;background:rgb(0,0,255)}
#v7{width:200px;height:60px;color:rgb(0,0,255);font-size:40px;visibility:hidden}
#v8{width:200px;height:60px;color:rgb(0,0,255);font-size:40px}
#v9{width:200px;height:60px;visibility:hidden}
#v9p{visibility:visible}
#v9c{width:100px;height:60px;background:rgb(0,200,0)}
</style></head><body>
<div id="v1"><div id="v1c"></div></div>
<div id="v2"><div id="v2c"></div></div>
<div id="v3"></div>
<div id="v4"></div>
<div id="v5"><div id="v5a"></div><div id="v5b"></div></div>
<div id="v6"><div id="v6c"></div></div>
<div id="v7">HH</div>
<div id="v8">HH</div>
<div id="v9"><div id="v9p"><div id="v9c"></div></div></div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 235's fetcher: one page of background-image
/// fixtures over two generated PNGs -- a 40x40 tile (red left
/// half, blue right half, white dot at the origin corner) and a
/// 90x30 three-stripe image. Requested paths are recorded so the
/// section can pin that the collection pass FETCHES background
/// layer images (the pre-fix pass enumerated only img/input
/// elements).</summary>
sealed class Bg235Fetcher : PageFetcher
{
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Requested = new();

    private static byte[] Tile()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(40, 40));
        var canvas = surface.Canvas;
        using var red = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(255, 0, 0) };
        using var blue = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0, 0, 255) };
        using var white = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White };
        canvas.DrawRect(new SkiaSharp.SKRect(0, 0, 20, 40), red);
        canvas.DrawRect(new SkiaSharp.SKRect(20, 0, 40, 40), blue);
        canvas.DrawRect(new SkiaSharp.SKRect(0, 0, 4, 4), white);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] Stripes()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(90, 30));
        var canvas = surface.Canvas;
        using var red = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(255, 0, 0) };
        using var green = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0, 200, 0) };
        using var blue = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0, 0, 255) };
        canvas.DrawRect(new SkiaSharp.SKRect(0, 0, 30, 30), red);
        canvas.DrawRect(new SkiaSharp.SKRect(30, 0, 60, 30), green);
        canvas.DrawRect(new SkiaSharp.SKRect(60, 0, 90, 30), blue);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#101010}
div{width:200px;height:100px}
#g1{background-image:url(/tile.png);background-repeat:no-repeat}
#g2{background-image:url(/tile.png)}
#g3{background-image:url(/tile.png);background-repeat:repeat-x}
#g4{background-image:url(/tile.png);background-repeat:repeat-y}
#g5{width:100px;height:100px;background-image:url(/stripes.png);background-size:cover;background-position:50% 50%;background-repeat:no-repeat}
#g6{width:100px;height:100px;background-image:url(/stripes.png);background-size:contain;background-position:50% 50%;background-repeat:no-repeat}
#g7{background-image:url(/tile.png);background-size:50% 100%;background-repeat:no-repeat}
#g8{background-image:url(/tile.png);background-repeat:no-repeat;background-position:right bottom}
#g9{background-image:url(/tile.png);background-repeat:no-repeat;background-position:50% 50%}
#g11{background-image:linear-gradient(rgb(255,255,255), rgb(255,255,255)), url(/tile.png);background-repeat:no-repeat}
#g11b{background-image:url(/tile.png), linear-gradient(rgb(255,255,255), rgb(255,255,255));background-repeat:no-repeat}
#g12{padding:20px;border:10px solid #000000;background-image:url(/tile.png);background-clip:content-box}
#g13{padding:20px;border:10px solid #000000;background-image:url(/tile.png);background-repeat:no-repeat;background-origin:content-box}
#g14{width:210px;height:40px;background-image:url(/tile.png);background-repeat:space}
#g15{width:210px;height:40px;background-image:url(/tile.png);background-repeat:round}
#g16{background:linear-gradient(to right, rgb(255,0,0), rgb(0,0,255))}
</style></head><body>
<div id="g1"></div><div id="g2"></div><div id="g3"></div><div id="g4"></div>
<div id="g5"></div><div id="g6"></div><div id="g7"></div><div id="g8"></div>
<div id="g9"></div>
<div id="g10" style="width:200px;height:100px;background:#202124 url(/tile.png) repeat-y center"></div>
<div id="g11"></div><div id="g11b"></div><div id="g12"></div><div id="g13"></div>
<div id="g14"></div><div id="g15"></div><div id="g16"></div>
</body></html>
""";

    private static FetchedPage Serve(Uri uri)
    {
        Requested[uri.AbsolutePath] = 0;
        return uri.AbsolutePath switch
        {
            "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
            "/tile.png" => new FetchedPage(uri, 200, "image/png", null, Tile()),
            "/stripes.png" => new FetchedPage(uri, 200, "image/png", null, Stripes()),
            _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
        };
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

internal partial class Program
{

    // ---- 60. linear-gradient backgrounds (Slashdot task): the painter
    internal static async Task Section060()
    {
// ---- 60. linear-gradient backgrounds (Slashdot task): the painter
// renders the computed background-image's gradient layer over the
// background color. Verified by sampling painted pixels: direction
// keywords and angles, explicit stop positions, the shorthand
// carrying the gradient, and a translucent gradient blending over
// the background color beneath it.
if (LexborHtmlParser.IsAvailable)
{
    var gradientPage = """
        <html><head><style>
        div { width: 200px; height: 100px; }
        #g1 { background-image: linear-gradient(to bottom, rgb(255,0,0), rgb(0,0,255)); }
        #g2 { background: linear-gradient(to right, rgb(0,0,0) 25%, rgb(255,255,255) 75%); }
        #g3 { background-color: rgb(0,255,0); background-image: linear-gradient(to bottom, rgba(255,0,0,0.5), rgba(255,0,0,0.5)); }
        #g4 { background-image: linear-gradient(90deg, rgb(255,0,0), rgb(0,0,255)); }
        </style></head><body>
        <div id="g1"></div><div id="g2"></div><div id="g3"></div><div id="g4"></div>
        </body></html>
        """;
    var gradientFetch = new StorageFetcher();
    using var gView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gradientFetch), gradientFetch, networkGrant);
    await gView.LoadBytesAsync(Encoding.UTF8.GetBytes(gradientPage));
    gView.Relayout(800, 600);
    using var gSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 500));
    gView.Paint(gSurface.Canvas, 800);
    gSurface.Canvas.Flush();
    using var gSnapshot = gSurface.Snapshot();
    using var gBitmap = SkiaSharp.SKBitmap.FromImage(gSnapshot);
    SkiaSharp.SKColor Px(string id, double dx, double dy)
    {
        var node = gView.Document!.Descendants(gView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = gView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return gBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy));
    }
    bool Near(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    Check(Near(Px("g1", 100, 3), 255, 0, 0) && Near(Px("g1", 100, 96), 0, 0, 255), "gradient: to bottom runs red at the top to blue at the bottom");
    Check(Near(Px("g1", 100, 50), 128, 0, 128), "gradient: the midpoint blends the stops");
    Check(Near(Px("g2", 10, 50), 0, 0, 0) && Near(Px("g2", 100, 50), 128, 128, 128) && Near(Px("g2", 190, 50), 255, 255, 255), "gradient: explicit percentage stops hold, blend and hold (shorthand-carried)");
    Check(Near(Px("g3", 100, 50), 128, 128, 0), "gradient: a translucent gradient blends over the background color");
    Check(Near(Px("g4", 3, 50), 255, 0, 0) && Near(Px("g4", 196, 50), 0, 0, 255), "gradient: 90deg runs left to right like 'to right'");
    Console.WriteLine("Browser gradient checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - gradient checks not run");
    }

    // ---- 61. box-shadow painting (Slashdot task): outer shadows below
    internal static async Task Section061()
    {
// ---- 61. box-shadow painting (Slashdot task): outer shadows below
// the background and masked out of the border box, spread, blur,
// inset shadows above the background, and `none`. Verified by
// sampling painted pixels around known boxes.
if (LexborHtmlParser.IsAvailable)
{
    var shadowPage = """
        <html><head><style>
        div { width: 100px; height: 100px; margin-bottom: 40px; background-color: rgb(255,255,255); }
        #s1 { box-shadow: 10px 10px 0 0 rgb(0,0,0); }
        #s2 { box-shadow: 0 0 0 10px rgb(0,0,255); }
        #s3 { box-shadow: inset 0 0 0 10px rgb(255,0,0); }
        #s4 { box-shadow: 0 0 12px 0 rgb(0,0,0); }
        #s5 { box-shadow: none; }
        </style></head><body>
        <div id="s1"></div><div id="s2"></div><div id="s3"></div><div id="s4"></div><div id="s5"></div>
        </body></html>
        """;
    var shadowFetch = new StorageFetcher();
    using var shView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), shadowFetch), shadowFetch, networkGrant);
    await shView.LoadBytesAsync(Encoding.UTF8.GetBytes(shadowPage));
    shView.Relayout(800, 800);
    using var shSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 800));
    shView.Paint(shSurface.Canvas, 800);
    shSurface.Canvas.Flush();
    using var shSnapshot = shSurface.Snapshot();
    using var shBitmap = SkiaSharp.SKBitmap.FromImage(shSnapshot);
    SkiaSharp.SKColor SPx(string id, double dx, double dy)
    {
        var node = shView.Document!.Descendants(shView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = shView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return shBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy));
    }
    bool SNear(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    Check(SNear(SPx("s1", 105, 105), 0, 0, 0) && SNear(SPx("s1", 50, 50), 255, 255, 255) && SNear(SPx("s1", 116, 116), 255, 255, 255), "shadow: an offset outer shadow paints outside the box, is masked inside it, and ends at its shape");
    Check(SNear(SPx("s2", -5, 50), 0, 0, 255) && SNear(SPx("s2", 105, 50), 0, 0, 255), "shadow: spread expands the shadow shape on every side");
    Check(SNear(SPx("s3", 5, 50), 255, 0, 0) && SNear(SPx("s3", 50, 50), 255, 255, 255), "shadow: an inset shadow bands the inside edge and leaves the center");
    var blurred = SPx("s4", -6, 50);
    Check(Math.Abs(blurred.Red - blurred.Green) <= 12 && Math.Abs(blurred.Green - blurred.Blue) <= 12 && blurred.Red is > 40 and < 215 && SNear(SPx("s4", 50, 50), 255, 255, 255), "shadow: blur softens the shadow's edge (gray outside, masked inside)");
    Check(SNear(SPx("s5", 105, 50), 255, 255, 255) && SNear(SPx("s5", 50, 105), 255, 255, 255), "shadow: box-shadow none paints nothing");
    Console.WriteLine("Browser box-shadow checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - box-shadow checks not run");
    }

    // 81: viewport-culled painting must be pixel-identical to a full
    internal static async Task Section081()
    {
// 81: viewport-culled painting must be pixel-identical to a full
// paint inside the painted band — including a box-shadow cast into
// the band from a box outside it (shadow casters are never culled)
// and a transformed fragment whose layout box sits in another band
// (culled by its mapped bounds). Bands are compared exhaustively.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable)
{
    var cullFetcher = new CullFetcher();
    var cullView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), cullFetcher), cullFetcher, pageCapabilities: networkGrant);
    await cullView.NavigateAsync(new Uri("https://cull.test/"));
    const int cullWidth = 400, cullHeight = 2800, bandHeight = 700;
    using var fullSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(cullWidth, cullHeight));
    cullView.Paint(fullSurface.Canvas, cullWidth);
    fullSurface.Canvas.Flush();
    using var fullSnap = fullSurface.Snapshot();
    using var fullBitmap = SkiaSharp.SKBitmap.FromImage(fullSnap);
    int bandsChecked = 0;
    for (int bandTop = 0; bandTop < cullHeight; bandTop += bandHeight)
    {
        using var bandSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(cullWidth, bandHeight));
        bandSurface.Canvas.Translate(0, -bandTop);
        cullView.Paint(bandSurface.Canvas, cullWidth, new SkiaSharp.SKRect(0, bandTop, cullWidth, bandTop + bandHeight));
        bandSurface.Canvas.Flush();
        using var bandSnap = bandSurface.Snapshot();
        using var bandBitmap = SkiaSharp.SKBitmap.FromImage(bandSnap);
        int diffs = 0;
        for (int y = 0; y < bandHeight; y++)
            for (int x = 0; x < cullWidth; x++)
                if (bandBitmap.GetPixel(x, y) != fullBitmap.GetPixel(x, bandTop + y)) diffs++;
        Check(diffs == 0, $"81: band {bandTop}-{bandTop + bandHeight} of the culled paint matches the full paint pixel for pixel ({diffs} differ)");
        bandsChecked++;
    }
    Check(bandsChecked == 4, "81: all four bands compared");
    // Spot-check the three effects the culling rules protect.
    Check(fullBitmap.GetPixel(10, 1350) == new SkiaSharp.SKColor(0, 0, 255), "81: the shadow lands in its band in the full paint");
    Check(fullBitmap.GetPixel(10, 2580) == new SkiaSharp.SKColor(0, 200, 0), "81: the transformed block paints at its mapped position");
    cullView.Dispose();
}
else Console.WriteLine("81: skipped (no Lexbor)");
    }

    // 82: painting and relayout are serialized against script
    internal static async Task Section082()
    {
// 82: painting and relayout are serialized against script
// execution through the engine gate. A timer mutates the DOM
// continuously (pumped here) while a second thread paints in a
// loop; before the gate, this pairing corrupted a child list on
// slashdot.org and latched the surface (the paint threw, the page
// never settled). The guard asserts the pairing stays clean and
// the document keeps growing/shrinking under the painter.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var stressFetcher = new StressFetcher();
    var stressView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), stressFetcher), stressFetcher, pageCapabilities: networkGrant);
    await stressView.NavigateAsync(new Uri("https://stress.test/"));
    using var stressSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(400, 300));
    Exception? paintError = null;
    bool stopPainting = false;
    var painter = Task.Run(() =>
    {
        while (!Volatile.Read(ref stopPainting))
        {
            try { stressView.Paint(stressSurface.Canvas, 400); }
            catch (Exception ex) { paintError = ex; break; }
        }
    });
    for (int i = 0; i < 400 && paintError is null; i++)
    {
        stressView.PumpScriptTasks();
        stressView.Relayout(400);
    }
    Volatile.Write(ref stopPainting, true);
    await painter;
    Check(paintError is null, $"82: concurrent paint + relayout against a mutating document stays clean ({paintError?.GetType().Name}: {paintError?.Message})");
    Check((stressView.Evaluate("window.__mutations") as double?) is > 50, "82: the mutation timer ran throughout the painting");
    stressView.Dispose();
}
else Console.WriteLine("82: skipped (no Lexbor/JSC)");
    }

    // 220: object-fit and object-position in the replaced paint
    internal static async Task Section220()
    {
// 220: object-fit and object-position in the replaced paint
// (simple-first geometry stage, block step 7 item 5; the leads
// item 5b, DebConf). The img BOX was exact and the paint inside
// it stretched the raster to the content box whatever the style
// said -- FragmentPainter drew fill unconditionally. The paint
// now computes the concrete object size per CSS Images (fill,
// contain, cover, none, scale-down), places it per
// object-position and clips to the content box, in both the img
// path and the image-button control path. Pixel-pinned at the
// paint level, in the section 65 manner: the source is 100x100,
// red on the left half and blue on the right, with a white dot
// at (25, 25) -- the dot's landing place separates the fits
// (under fill it stretches to (50, 25) of a 200x100 box; under
// contain it sits at (75, 25), the object letterboxed; under
// cover at (50, 0), the object overflowing vertically; under
// none and a fitting scale-down at (75, 25) with the page
// background beside it). The page background is dark grey so
// unpainted box area is distinguishable from the dot.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fit220Fetcher = new Fit220Fetcher();
    using var fit220View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fit220Fetcher), fit220Fetcher, networkGrant);
    await fit220View.NavigateAsync(new Uri("http://fit220.test/"));
    for (var i = 0; i < 300 && fit220View.ImageCount < 7; i++) { fit220View.PumpScriptTasks(); await Task.Delay(10); }
    fit220View.Relayout(1280, 800);
    double RX220(string id) => double.Parse((string)fit220View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().left)"), CultureInfo.InvariantCulture);
    double RY220(string id) => double.Parse((string)fit220View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().top)"), CultureInfo.InvariantCulture);
    using var fit220Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    fit220View.Paint(fit220Surface.Canvas, 1280);
    fit220Surface.Canvas.Flush();
    using var fit220Snapshot = fit220Surface.Snapshot();
    using var fit220Bitmap = SkiaSharp.SKBitmap.FromImage(fit220Snapshot);
    SkiaSharp.SKColor Px220(string id, int dx, int dy) => fit220Bitmap.GetPixel((int)RX220(id) + dx, (int)RY220(id) + dy);
    bool IsWhite220(SkiaSharp.SKColor p) => p.Red > 200 && p.Green > 200 && p.Blue > 200;
    bool IsRed220(SkiaSharp.SKColor p) => p.Red > 150 && p.Green < 100 && p.Blue < 100;
    bool IsBlue220(SkiaSharp.SKColor p) => p.Blue > 150 && p.Red < 100 && p.Green < 100;
    bool IsGrey220(SkiaSharp.SKColor p) => p.Red is > 30 and < 90 && Math.Abs(p.Red - p.Green) < 12 && Math.Abs(p.Green - p.Blue) < 12;
    Check(IsWhite220(Px220("f1", 75, 25)) && IsGrey220(Px220("f1", 25, 25)) && IsBlue220(Px220("f1", 125, 20)) && IsRed220(Px220("f1", 60, 80)),
        $"220: paint: contain letterboxes the whole image inside the box (f1 dot {Px220("f1", 75, 25)}, beside {Px220("f1", 25, 25)})");
    Check(IsWhite220(Px220("f2", 50, 1)) && IsRed220(Px220("f2", 50, 25)) && IsBlue220(Px220("f2", 150, 25)),
        $"220: paint: cover fills the box and crops the overflow (f2 dot {Px220("f2", 50, 1)}, below {Px220("f2", 50, 25)})");
    Check(IsWhite220(Px220("f3", 50, 25)) && IsRed220(Px220("f3", 25, 60)) && IsBlue220(Px220("f3", 175, 60)),
        $"220: paint: fill (the default) still stretches to the box (f3 dot {Px220("f3", 50, 25)})");
    Check(IsWhite220(Px220("f4", 75, 25)) && IsGrey220(Px220("f4", 25, 25)),
        $"220: paint: none paints at natural size, centered by default (f4 dot {Px220("f4", 75, 25)})");
    Check(IsWhite220(Px220("f5", 75, 25)) && IsGrey220(Px220("f5", 25, 25)),
        $"220: paint: scale-down with room to spare behaves as none (f5 dot {Px220("f5", 75, 25)})");
    Check(IsWhite220(Px220("f6", 12, 12)) && IsBlue220(Px220("f6", 40, 40)),
        $"220: paint: scale-down without room behaves as contain (f6 dot {Px220("f6", 12, 12)})");
    Check(IsWhite220(Px220("f7", 25, 25)) && IsGrey220(Px220("f7", 175, 50)) && IsBlue220(Px220("f7", 75, 80)),
        $"220: paint: object-position moves the concrete object (f7 dot {Px220("f7", 25, 25)}, past the object {Px220("f7", 175, 50)})");
}
else Console.WriteLine("220: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 235: background-image painting (leads backlog block A item 1 --
    internal static async Task Section235()
    {
// 235: background-image painting (leads backlog block A item 1 --
// the user-leads investigation found background-image paints
// NOTHING in NCT: cppreference's fade strip, weather.gov's tiling
// strip, the NPS hero and Commons' sprites all rendered flat).
// Two drops compounded: the images were never FETCHED (the
// collection pass enumerated only img and image-input elements),
// and the painter handed the computed value to the gradient
// painter, which paints only linear gradients. Background layer
// images are now collection targets keyed by node and layer; the
// background shorthand expands to all eight longhands in the
// cascade (its per-layer position/size/repeat/origin/clip were
// previously dropped); and BackgroundPaint paints each layer --
// url() tiles at their concrete size and position offset, tiled
// per the repeat mode over the layer's origin box and clipped to
// its clip box, gradients through the existing seam -- in reverse
// order over the background color (itself clipped by the bottom
// layer's clip). The tile is a 40x40 red/blue split with a white
// dot at its origin corner; the stripes image is 90x30 in three
// vertical bands. Expectations are the CSS Backgrounds contract
// on these fixtures; the live pages are before/after sampled in
// the tranche record.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var bg235Fetcher = new Bg235Fetcher();
    using var bg235View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), bg235Fetcher), bg235Fetcher, networkGrant);
    await bg235View.NavigateAsync(new Uri("http://bg235.test/"));
    for (var i = 0; i < 300 && bg235View.ImageCount < 16; i++) { bg235View.PumpScriptTasks(); await Task.Delay(10); }
    bg235View.Relayout(1280, 2048);
    var bg235Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var el in bg235View.Document!.Descendants(bg235View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
    {
        var frag = bg235View.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
        if (frag is not null) bg235Boxes[el.GetAttribute("id")!] = frag.BorderBox;
    }
    using var bg235Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 2048));
    bg235View.Paint(bg235Surface.Canvas, 1280);
    bg235Surface.Canvas.Flush();
    using var bg235Snapshot = bg235Surface.Snapshot();
    using var bg235Bitmap = SkiaSharp.SKBitmap.FromImage(bg235Snapshot);
    SkiaSharp.SKColor Px235(string id, int dx, int dy) => bg235Bitmap.GetPixel((int)(bg235Boxes[id].X + dx), (int)(bg235Boxes[id].Y + dy));
    bool Is235(SkiaSharp.SKColor p, int r, int g, int b) =>
        Math.Abs(p.Red - r) <= 6 && Math.Abs(p.Green - g) <= 6 && Math.Abs(p.Blue - b) <= 6;
    bool Red235(SkiaSharp.SKColor p) => Is235(p, 255, 0, 0);
    bool Blue235(SkiaSharp.SKColor p) => Is235(p, 0, 0, 255);
    bool Body235(SkiaSharp.SKColor p) => Is235(p, 16, 16, 16);
    bool White235(SkiaSharp.SKColor p) => Is235(p, 255, 255, 255);

    Check(Bg235Fetcher.Requested.ContainsKey("/tile.png") && Bg235Fetcher.Requested.ContainsKey("/stripes.png"),
        "235: the collection pass fetches background layer images (the pre-fix pass enumerated only img/input elements)");
    Check(White235(Px235("g1", 1, 1)) && Red235(Px235("g1", 10, 20)) && Blue235(Px235("g1", 30, 20)) && Body235(Px235("g1", 45, 20)) && Body235(Px235("g1", 10, 50)),
        $"235: a no-repeat background paints one tile at the origin (g1 dot {Px235("g1", 1, 1)}, left {Px235("g1", 10, 20)}, right {Px235("g1", 30, 20)}, past-x {Px235("g1", 45, 20)}, past-y {Px235("g1", 10, 50)})");
    Check(Red235(Px235("g2", 45, 20)) && Red235(Px235("g2", 10, 50)) && Blue235(Px235("g2", 190, 90)),
        $"235: the default repeat tiles both axes (g2 x {Px235("g2", 45, 20)}, y {Px235("g2", 10, 50)}, far {Px235("g2", 190, 90)})");
    Check(Red235(Px235("g3", 45, 20)) && Body235(Px235("g3", 10, 50)),
        $"235: repeat-x tiles only horizontally (g3 x {Px235("g3", 45, 20)}, y {Px235("g3", 10, 50)})");
    Check(Red235(Px235("g4", 10, 50)) && Body235(Px235("g4", 45, 20)),
        $"235: repeat-y tiles only vertically (g4 y {Px235("g4", 10, 50)}, x {Px235("g4", 45, 20)})");
    Check(Is235(Px235("g5", 50, 50), 0, 200, 0) && Is235(Px235("g5", 50, 5), 0, 200, 0) && Is235(Px235("g5", 5, 50), 0, 200, 0),
        $"235: background-size cover crops to the middle stripe at position 50% (g5 mid {Px235("g5", 50, 50)}, top {Px235("g5", 50, 5)}, left {Px235("g5", 5, 50)})");
    Check(Is235(Px235("g6", 50, 50), 0, 200, 0) && Red235(Px235("g6", 10, 50)) && Blue235(Px235("g6", 90, 50)) && Body235(Px235("g6", 50, 5)) && Body235(Px235("g6", 50, 95)),
        $"235: background-size contain letterboxes the whole image (g6 mid {Px235("g6", 50, 50)}, left {Px235("g6", 10, 50)}, right {Px235("g6", 90, 50)}, above {Px235("g6", 50, 5)}, below {Px235("g6", 50, 95)})");
    Check(Red235(Px235("g7", 25, 50)) && Blue235(Px235("g7", 75, 50)) && Body235(Px235("g7", 150, 50)),
        $"235: background-size 50% 100% stretches the tile to the percentage box (g7 left {Px235("g7", 25, 50)}, right {Px235("g7", 75, 50)}, past {Px235("g7", 150, 50)})");
    Check(Blue235(Px235("g8", 195, 95)) && Red235(Px235("g8", 165, 65)) && Body235(Px235("g8", 100, 50)),
        $"235: position right bottom anchors the tile to the far corner (g8 far {Px235("g8", 195, 95)}, near {Px235("g8", 165, 65)}, mid {Px235("g8", 100, 50)})");
    Check(Red235(Px235("g9", 90, 50)) && Blue235(Px235("g9", 110, 50)) && Body235(Px235("g9", 50, 50)),
        $"235: position 50% 50% centers by the free-space formula (g9 left {Px235("g9", 90, 50)}, right {Px235("g9", 110, 50)}, off {Px235("g9", 50, 50)})");
    Check(Red235(Px235("g10", 90, 10)) && Red235(Px235("g10", 90, 50)) && Is235(Px235("g10", 10, 50), 32, 33, 36) && Is235(Px235("g10", 150, 50), 32, 33, 36),
        $"235: the inline shorthand carries color, image, repeat-y and center (the weather.gov shape) (g10 col-a {Px235("g10", 90, 10)}, col-b {Px235("g10", 90, 50)}, side-a {Px235("g10", 10, 50)}, side-b {Px235("g10", 150, 50)})");
    Check(White235(Px235("g11", 10, 20)),
        $"235: the first layer paints on top (an opaque gradient hides the image below it) (g11 {Px235("g11", 10, 20)})");
    Check(Red235(Px235("g11b", 10, 20)) && White235(Px235("g11b", 100, 20)),
        $"235: with the order swapped the image paints and the gradient shows past it (g11b tile {Px235("g11b", 10, 20)}, past {Px235("g11b", 100, 20)})");
    Check(Body235(Px235("g12", 15, 15)) && Blue235(Px235("g12", 35, 35)),
        $"235: background-clip content-box keeps the image out of the padding ring (g12 ring {Px235("g12", 15, 15)}, content {Px235("g12", 35, 35)})");
    Check(White235(Px235("g13", 31, 31)) && Body235(Px235("g13", 15, 15)) && Body235(Px235("g13", 35, 75)),
        $"235: background-origin content-box starts the tile at the content corner (g13 dot {Px235("g13", 31, 31)}, ring {Px235("g13", 15, 15)}, below {Px235("g13", 35, 75)})");
    Check(Body235(Px235("g14", 41, 20)) && Red235(Px235("g14", 45, 20)),
        $"235: repeat space distributes the slack as gaps (g14 gap {Px235("g14", 41, 20)}, tile {Px235("g14", 45, 20)})");
    Check(Blue235(Px235("g15", 41, 20)) && Red235(Px235("g15", 43, 20)),
        $"235: repeat round rescales the tile to a whole count (g15 first {Px235("g15", 41, 20)}, second {Px235("g15", 43, 20)})");
    Check(Px235("g16", 10, 50).Red > 200 && Px235("g16", 10, 50).Blue < 70 && Px235("g16", 190, 50).Blue > 200 && Px235("g16", 190, 50).Red < 70,
        $"235: a shorthand-carried linear gradient still paints (g16 start {Px235("g16", 10, 50)}, end {Px235("g16", 190, 50)})");
}
else Console.WriteLine("235: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 236: visibility and opacity at paint (leads backlog block A
    internal static async Task Section236()
    {
// 236: visibility and opacity at paint (leads backlog block A
// item 2 -- the leads found visibility:hidden subtrees computed
// but PAINTED: Commons' hidden menu items rendered as stray text
// and Apple's visibility:hidden flyouts drew over the page;
// opacity:0 likewise painted at full strength). visibility is
// inherited with per-element override, so the painter now skips
// any fragment whose computed visibility is hidden or collapse --
// the element's own background, border, text and content -- while
// a descendant whose own computed value is visible still paints.
// opacity becomes a group op in CssVisualEffects: the element
// renders with its mask, clip and filters into a layer that
// blends as a whole (an opacity:0 ancestor therefore suppresses
// its whole subtree; a child cannot override it back). v5 pins
// the group semantics against the per-element reading: the
// overlap of two opaque children reads as the top child blended
// once, not two blends deep.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var vis236Fetcher = new Vis236Fetcher();
    using var vis236View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), vis236Fetcher), vis236Fetcher, networkGrant);
    await vis236View.NavigateAsync(new Uri("http://vis236.test/"));
    vis236View.Relayout(1280, 800);
    var vis236Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var el in vis236View.Document!.Descendants(vis236View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
    {
        var frag = vis236View.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
        if (frag is not null) vis236Boxes[el.GetAttribute("id")!] = frag.BorderBox;
    }
    using var vis236Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    vis236View.Paint(vis236Surface.Canvas, 1280);
    vis236Surface.Canvas.Flush();
    using var vis236Snapshot = vis236Surface.Snapshot();
    using var vis236Bitmap = SkiaSharp.SKBitmap.FromImage(vis236Snapshot);
    SkiaSharp.SKColor Px236(string id, int dx, int dy) => vis236Bitmap.GetPixel((int)(vis236Boxes[id].X + dx), (int)(vis236Boxes[id].Y + dy));
    bool Is236(SkiaSharp.SKColor p, int r, int g, int b, int tol = 8) =>
        Math.Abs(p.Red - r) <= tol && Math.Abs(p.Green - g) <= tol && Math.Abs(p.Blue - b) <= tol;
    int BlueInk236(string id)
    {
        var box = vis236Boxes[id]; int count = 0;
        for (int y = (int)box.Y; y < box.Y + box.Height; y += 2)
            for (int x = (int)box.X; x < box.X + box.Width; x += 2)
            { var p = vis236Bitmap.GetPixel(x, y); if (p.Blue > 150 && p.Red < 100 && p.Green < 100) count++; }
        return count;
    }

    Check(Is236(Px236("v1", 50, 30), 255, 0, 0) && Is236(Px236("v1", 150, 30), 255, 0, 0),
        $"236: a visibility:hidden child's background does not paint (v1 child {Px236("v1", 50, 30)}, parent {Px236("v1", 150, 30)}, want red/red)");
    Check(Is236(Px236("v2", 50, 30), 0, 0, 255) && Is236(Px236("v2", 150, 30), 255, 255, 255),
        $"236: a visibility:visible descendant of a hidden parent paints, the parent does not (v2 child {Px236("v2", 50, 30)}, parent-only {Px236("v2", 150, 30)}, want blue/white)");
    Check(Is236(Px236("v3", 100, 30), 255, 255, 255),
        $"236: opacity:0 paints nothing (v3 {Px236("v3", 100, 30)}, want white)");
    Check(Is236(Px236("v4", 100, 30), 128, 128, 128),
        $"236: opacity:0.5 blends the element halfway over the page (v4 {Px236("v4", 100, 30)}, want ~128 grey)");
    Check(Is236(Px236("v5", 50, 30), 128, 128, 255) && Is236(Px236("v5", 150, 30), 255, 128, 128),
        $"236: group opacity blends the rendered subtree once (v5 overlap {Px236("v5", 50, 30)} want ~128,128,255; single {Px236("v5", 150, 30)} want ~255,128,128)");
    Check(Is236(Px236("v6", 50, 30), 255, 255, 255),
        $"236: an opacity:0 group suppresses its children too (v6 {Px236("v6", 50, 30)}, want white)");
    Check(BlueInk236("v7") == 0,
        $"236: hidden text leaves no glyph pixels (v7 ink {BlueInk236("v7")}, want 0)");
    Check(BlueInk236("v8") > 0,
        $"236: the visible control text does paint (v8 ink {BlueInk236("v8")}, want > 0)");
    Check(Is236(Px236("v9c", 50, 30), 0, 200, 0),
        $"236: visibility re-overridden visible two levels down paints (v9c {Px236("v9c", 50, 30)}, want green)");
}
else Console.WriteLine("236: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 237: per-side borders and outline (leads backlog block A item 3
    internal static async Task Section237()
    {
// 237: per-side borders and outline (leads backlog block A item 3
// -- lead 6b, refined by the leads investigation: NCT painted a
// border only when all four sides were set the same way, because
// the painter stroked one rect from the shorthand's top width and
// color; a single-side border painted 0, a single-side color
// override was lost, and outline did not paint at all).
// BorderPaint resolves each side's own width, style and color
// (per-side longhand over the shorthand's edge; currentColor the
// default) and paints solid sides as mitered trapezoids inside
// the border box, double as two third-width bands, groove/ridge
// as two tone bands, inset/outset as one tone per side, dashed
// and dotted as centerline strokes; the fieldset legend gap is
// cut out of the top side. Outline resolves from its longhands
// or the shorthand's tokens (the cascade has no outline
// expansion) and paints as a ring at outline-offset. Border
// radius is not applied to per-side borders (the old stroke
// ignored it too) -- recorded as this item's remainder.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var b237Fetcher = new Borders237Fetcher();
    using var b237View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), b237Fetcher), b237Fetcher, networkGrant);
    await b237View.NavigateAsync(new Uri("http://b237.test/"));
    b237View.Relayout(1280, 800);
    var b237Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var el in b237View.Document!.Descendants(b237View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
    {
        var frag = b237View.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
        if (frag is not null) b237Boxes[el.GetAttribute("id")!] = frag.BorderBox;
    }
    using var b237Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    b237View.Paint(b237Surface.Canvas, 1280);
    b237Surface.Canvas.Flush();
    using var b237Snapshot = b237Surface.Snapshot();
    using var b237Bitmap = SkiaSharp.SKBitmap.FromImage(b237Snapshot);
    SkiaSharp.SKColor Px237(string id, int dx, int dy) => b237Bitmap.GetPixel((int)(b237Boxes[id].X + dx), (int)(b237Boxes[id].Y + dy));
    bool Is237(SkiaSharp.SKColor p, int r, int g, int b) =>
        Math.Abs(p.Red - r) <= 6 && Math.Abs(p.Green - g) <= 6 && Math.Abs(p.Blue - b) <= 6;
    bool White237(SkiaSharp.SKColor p) => Is237(p, 255, 255, 255);
    int Lum237(SkiaSharp.SKColor p) => (p.Red + p.Green + p.Blue) / 3;

    Check(Is237(Px237("b1", 50, 41), 255, 0, 0) && White237(Px237("b1", 50, 1)) && White237(Px237("b1", 1, 20)),
        $"237: a border-bottom alone paints (b1 bottom {Px237("b1", 50, 41)}, top {Px237("b1", 50, 1)}, left {Px237("b1", 1, 20)})");
    Check(Is237(Px237("b2", 50, 1), 0, 0, 255) && White237(Px237("b2", 50, 38)),
        $"237: a border-top alone paints at its own width (b2 top {Px237("b2", 50, 1)}, bottom {Px237("b2", 50, 38)})");
    Check(Is237(Px237("b3", 2, 20), 0, 200, 0) && White237(Px237("b3", 50, 1)) && White237(Px237("b3", 97, 20)),
        $"237: longhand-only sides resolve width, style and color (b3 left {Px237("b3", 2, 20)}, top {Px237("b3", 50, 1)}, right {Px237("b3", 97, 20)})");
    Check(Is237(Px237("b4", 50, 43), 204, 0, 0) && Is237(Px237("b4", 50, 1), 51, 51, 51),
        $"237: a single-side color override wins over the shorthand color (b4 bottom {Px237("b4", 50, 43)}, top {Px237("b4", 50, 1)})");
    Check(Is237(Px237("b5", 50, 0), 0, 0, 0) && Is237(Px237("b5", 105, 20), 0, 0, 0) && Is237(Px237("b5", 50, 42), 0, 0, 0) && Is237(Px237("b5", 1, 20), 0, 0, 0) && White237(Px237("b5", 50, 2)),
        $"237: the four-value width list gives each side its own width (b5 top {Px237("b5", 50, 0)}, right {Px237("b5", 105, 20)}, bottom {Px237("b5", 50, 42)}, left {Px237("b5", 1, 20)}, below-top {Px237("b5", 50, 2)})");
    Check(Is237(Px237("b6", 50, -2), 204, 0, 0) && White237(Px237("b6", 50, 2)),
        $"237: an outline paints as a ring around the border box (b6 ring {Px237("b6", 50, -2)}, inside {Px237("b6", 50, 2)})");
    Check(Is237(Px237("b7", 50, -6), 204, 0, 0) && White237(Px237("b7", 50, -2)),
        $"237: outline-offset moves the ring out (b7 ring {Px237("b7", 50, -6)}, gap {Px237("b7", 50, -2)})");
    bool b8Gap = false;
    for (int x = 0; x < 100; x++) if (White237(Px237("b8", x, 1))) { b8Gap = true; break; }
    Check(Is237(Px237("b8", 2, 1), 0, 0, 0) && b8Gap,
        $"237: a dashed side paints dashes with gaps (b8 first-dash {Px237("b8", 2, 1)}, gap-found {b8Gap})");
    Check(Is237(Px237("b9", 50, 1), 0, 0, 0) && White237(Px237("b9", 50, 3)) && Is237(Px237("b9", 50, 5), 0, 0, 0),
        $"237: a double border paints two bands and a gap (b9 outer {Px237("b9", 50, 1)}, gap {Px237("b9", 50, 3)}, inner {Px237("b9", 50, 5)})");
    Check(Lum237(Px237("b10", 50, 1)) < Lum237(Px237("b10", 50, 4)) - 10 && Lum237(Px237("b10", 50, 50)) > Lum237(Px237("b10", 50, 47)) + 10,
        $"237: a groove border splits each side into dark and light bands (b10 top-outer {Px237("b10", 50, 1)}, top-inner {Px237("b10", 50, 4)}, bottom-outer {Px237("b10", 50, 50)}, bottom-inner {Px237("b10", 50, 47)})");
    Check(White237(Px237("b11", 50, 1)) && White237(Px237("b11", 1, 20)),
        $"237: border-style hidden paints nothing (b11 top {Px237("b11", 50, 1)}, left {Px237("b11", 1, 20)})");
    Check(White237(Px237("b12", 50, 1)),
        $"237: a none style in the shorthand paints nothing (b12 top {Px237("b12", 50, 1)})");
    Check(Is237(Px237("b13", 50, 1), 51, 51, 51) && Is237(Px237("b13", 1, 20), 51, 51, 51),
        $"237: the uniform case still paints all sides (b13 top {Px237("b13", 50, 1)}, left {Px237("b13", 1, 20)})");
}
else Console.WriteLine("237: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 238: mask-image with a url() source (leads backlog block A
    internal static async Task Section238()
    {
// 238: mask-image with a url() source (leads backlog block A
// item 4 -- the leads found mask-image not applied: Commons'
// menu icon painted as a solid block where Chrome shows the
// masked glyph). The effect plan already carried linear-gradient
// masks; it now also carries an image mask: ParseImageMask reads
// mask-image (or -webkit-mask-image) whose first layer is a
// url(), the collection pass fetches it under the node's mask
// key like any other image, and at push time the plane is
// pre-rendered in local box coordinates -- the image tiled per
// mask-size/position/repeat with the background layer math --
// and applied with DstIn at pop, in alpha mode (the Commons
// case: black bars on transparency; match-source resolves to
// alpha for it) or luminance mode. An image that has not arrived
// leaves an empty mask (the element stays hidden until its mask
// lands). The bars image mirrors the Commons glyph: three opaque
// bars on a transparent 20x20 field. Boundaries recorded: hit
// testing still resolves gradient masks only (an image-masked
// element hit-tests as unmasked), the mask shorthand's url()
// form is not read, and the plane renders at 1x user units.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var mask238Fetcher = new Mask238Fetcher();
    using var mask238View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), mask238Fetcher), mask238Fetcher, networkGrant);
    await mask238View.NavigateAsync(new Uri("http://mask238.test/"));
    for (var i = 0; i < 300 && mask238View.ImageCount < 4; i++) { mask238View.PumpScriptTasks(); await Task.Delay(10); }
    mask238View.Relayout(1280, 800);
    var mask238Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var el in mask238View.Document!.Descendants(mask238View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
    {
        var frag = mask238View.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
        if (frag is not null) mask238Boxes[el.GetAttribute("id")!] = frag.BorderBox;
    }
    using var mask238Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    mask238View.Paint(mask238Surface.Canvas, 1280);
    mask238Surface.Canvas.Flush();
    using var mask238Snapshot = mask238Surface.Snapshot();
    using var mask238Bitmap = SkiaSharp.SKBitmap.FromImage(mask238Snapshot);
    SkiaSharp.SKColor Px238(string id, int dx, int dy) => mask238Bitmap.GetPixel((int)(mask238Boxes[id].X + dx), (int)(mask238Boxes[id].Y + dy));
    bool Is238(SkiaSharp.SKColor p, int r, int g, int b) =>
        Math.Abs(p.Red - r) <= 6 && Math.Abs(p.Green - g) <= 6 && Math.Abs(p.Blue - b) <= 6;
    bool Ink238(SkiaSharp.SKColor p) => Is238(p, 32, 33, 34);
    bool White238(SkiaSharp.SKColor p) => Is238(p, 255, 255, 255);

    Check(Mask238Fetcher.Requested.ContainsKey("/bars.png"),
        "238: the collection pass fetches the mask image");
    Check(Ink238(Px238("m1", 50, 25)) && White238(Px238("m1", 50, 10)) && Ink238(Px238("m1", 50, 50)) && White238(Px238("m1", 50, 90)),
        $"238: a url mask at mask-size 100% 100% shows the element only through the bars (m1 bar-a {Px238("m1", 50, 25)}, gap-a {Px238("m1", 50, 10)}, bar-b {Px238("m1", 50, 50)}, gap-b {Px238("m1", 50, 90)})");
    Check(Ink238(Px238("m2", 50, 25)) && White238(Px238("m2", 50, 10)),
        $"238: a -webkit-mask-image alone applies the same way (m2 bar {Px238("m2", 50, 25)}, gap {Px238("m2", 50, 10)})");
    Check(Ink238(Px238("m3", 50, 50)) && White238(Px238("m3", 50, 42)) && White238(Px238("m3", 10, 10)),
        $"238: a natural-size mask at position center tiles once in the middle (m3 bar {Px238("m3", 50, 50)}, above-bar {Px238("m3", 50, 42)}, corner {Px238("m3", 10, 10)})");
    Check(Px238("m4", 10, 50).Red > 200 && Px238("m4", 95, 50).Red > 240,
        $"238: the gradient mask control still fades (m4 start {Px238("m4", 10, 50)}, end {Px238("m4", 95, 50)})");
    Check(Ink238(Px238("m5", 50, 50)) && White238(Px238("m5", 50, 42)) && Ink238(Px238("m5", 30, 25)),
        $"238: the default mask-repeat tiles the bars across the box (m5 a {Px238("m5", 50, 50)}, gap {Px238("m5", 50, 42)}, b {Px238("m5", 30, 25)})");
}
else Console.WriteLine("238: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 241: list markers (leads backlog block B item 2 -- the UA
    internal static async Task Section241()
    {
// 241: list markers (leads backlog block B item 2 -- the UA
// sheet carried no list-style-type and li was display:block,
// so no marker concept existed anywhere: Hacker News,
// Wikipedia and Slashdot lists all rendered without bullets
// or numbers). The UA sheet now gives li display:list-item
// and the list types (disc / decimal, nested ul circle then
// square by ancestor depth), the type attribute is a
// presentational hint, box generation computes each item's
// marker (bullet glyph, or its counter text from the DOM
// ordinal -- start / reversed / value included), layout
// places the marker fragment against the item's first line
// (outside markers hang off the border box's start edge by
// Chrome's measured geometry; inside markers lead the line),
// and the painter draws glyph shapes and counter text.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var list241Fetcher = new List241Fetcher();
    using var list241View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), list241Fetcher), list241Fetcher, networkGrant);
    await list241View.NavigateAsync(new Uri("http://list241.test/"));
    list241View.Relayout(1280, 800);
    string CS241(string expr, string property) => (string)list241View.Evaluate($"getComputedStyle({expr}).getPropertyValue('{property}')");
    Check(CS241("document.getElementById('i1')", "display") == "list-item",
        $"241: li computes to display:list-item (got {CS241("document.getElementById('i1')", "display")})");
    Check(CS241("document.getElementById('u1')", "list-style-type") == "disc",
        $"241: ul computes list-style-type disc (got {CS241("document.getElementById('u1')", "list-style-type")})");
    Check(CS241("document.querySelector('#u2 ul')", "list-style-type") == "circle",
        $"241: a nested ul computes circle (got {CS241("document.querySelector('#u2 ul')", "list-style-type")})");
    Check(CS241("document.getElementById('o1')", "list-style-type") == "decimal",
        $"241: ol computes list-style-type decimal (got {CS241("document.getElementById('o1')", "list-style-type")})");
    Check(CS241("document.getElementById('o5')", "list-style-type") == "lower-alpha",
        $"241: the type=a attribute is a presentational hint for lower-alpha (got {CS241("document.getElementById('o5')", "list-style-type")})");
    string IdOf241(string htmlId) => list241View.Document!.GetElementById(htmlId)!.Id;
    var boxes241 = new Dictionary<string, Fragment>();
    foreach (var f in list241View.Layout!.Fragments)
        if (f.Text is null && f.SourceNodeId is { } sid241 && !boxes241.ContainsKey(sid241)) boxes241[sid241] = f;
    List<Fragment> MarkersOf241(string htmlId) => list241View.Layout!.Fragments.Where(f => f.SourceNodeId == IdOf241(htmlId) && (f.MarkerText is not null || f.MarkerGlyph is not ListMarkerGlyph.None)).ToList();
    Check(Math.Abs(boxes241[IdOf241("i1")].BorderBox.X - 40) < 1.5,
        $"241: the item box itself does not move (i1 x {boxes241[IdOf241("i1")].BorderBox.X}, want 40)");
    var i1Markers = MarkersOf241("i1");
    Check(i1Markers.Count == 1 && i1Markers[0].MarkerGlyph == ListMarkerGlyph.Disc
        && Math.Abs(i1Markers[0].BorderBox.X - 23.9) < 1.5 && Math.Abs(i1Markers[0].BorderBox.Width - 4.8) < 0.9,
        $"241: the disc marker sits at Chrome's measured offset (count {i1Markers.Count}, x {(i1Markers.Count > 0 ? i1Markers[0].BorderBox.X : -1)}, w {(i1Markers.Count > 0 ? i1Markers[0].BorderBox.Width : -1)})");
    Check(MarkersOf241("n1") is [{ MarkerText: "1." }] n1m && Math.Abs(n1m[0].BorderBox.X + n1m[0].BorderBox.Width - 40) < 1.5,
        $"241: the first ol item's counter is '1.' ending at the border edge (got {(MarkersOf241("n1").FirstOrDefault()?.MarkerText ?? "none")})");
    Check(MarkersOf241("n2").FirstOrDefault()?.MarkerText == "2.", "241: the second ol item counts 2.");
    Check(MarkersOf241("s7").FirstOrDefault()?.MarkerText == "7.", "241: ol start=7 begins at 7.");
    Check(MarkersOf241("r1").FirstOrDefault()?.MarkerText == "3." && MarkersOf241("r2").FirstOrDefault()?.MarkerText == "2." && MarkersOf241("r3").FirstOrDefault()?.MarkerText == "1.",
        "241: a reversed ol counts down from its item count (3. 2. 1.)");
    Check(MarkersOf241("v9").FirstOrDefault()?.MarkerText == "9." && MarkersOf241("v10").FirstOrDefault()?.MarkerText == "10.",
        "241: li value=9 sets its own ordinal and the next item follows (9. 10.)");
    Check(MarkersOf241("nest1").FirstOrDefault()?.MarkerGlyph == ListMarkerGlyph.Circle, "241: the nested item's marker is a circle");
    Check(MarkersOf241("sq1").FirstOrDefault()?.MarkerGlyph == ListMarkerGlyph.Square, "241: list-style-type:square gives a square marker");
    Check(MarkersOf241("ta1").FirstOrDefault()?.MarkerText == "a." && MarkersOf241("ta2").FirstOrDefault()?.MarkerText == "b.",
        "241: type=a counts a. b.");
    Check(MarkersOf241("no1").Count == 0, "241: list-style:none suppresses the marker");
    var in1Markers = MarkersOf241("in1");
    var in1Text = list241View.Layout!.Fragments.First(f => f.Text == "inside");
    Check(in1Markers.Count == 1 && Math.Abs(in1Markers[0].BorderBox.X - 40) < 1.5 && Math.Abs(in1Text.BorderBox.X - 60.9) < 2.5,
        $"241: an inside marker leads the line at the content edge and the text shifts by its box (marker x {(in1Markers.Count > 0 ? in1Markers[0].BorderBox.X : -1)}, text x {in1Text.BorderBox.X})");
    using var list241Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    list241View.Paint(list241Surface.Canvas, 1280);
    list241Surface.Canvas.Flush();
    using var list241Snapshot = list241Surface.Snapshot();
    using var list241Bitmap = SkiaSharp.SKBitmap.FromImage(list241Snapshot);
    int DarkIn241(Fragment f)
    {
        int count = 0;
        for (int y = Math.Max(0, (int)f.BorderBox.Y - 1); y < Math.Min(800, f.BorderBox.Y + f.BorderBox.Height + 1); y++)
            for (int x = Math.Max(0, (int)f.BorderBox.X - 1); x < Math.Min(1280, f.BorderBox.X + f.BorderBox.Width + 1); x++)
            { var p = list241Bitmap.GetPixel(x, y); if (p.Red < 100 && p.Green < 100 && p.Blue < 100) count++; }
        return count;
    }
    Check(i1Markers.Count == 1 && DarkIn241(i1Markers[0]) >= 8,
        $"241: the disc paints ink (dark pixels {(i1Markers.Count > 0 ? DarkIn241(i1Markers[0]) : 0)})");
    Check(MarkersOf241("n1") is [{ } n1Marker] && DarkIn241(n1Marker) >= 8,
        "241: the counter text paints ink");
}
else Console.WriteLine("241: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // ---- 274. border-radius resolution and paint, overflow paint
    internal static async Task Section274()
    {
// ---- 274. border-radius resolution and paint, overflow paint
// clipping (LED-72), and the th UA weight (investigation (l)
// arms K3 and G2). Before this section the cascade carried only
// the four logical-to-physical radius NAME mappings and nothing
// read a radius value, so paint drew square corners everywhere:
// the fx-radius fixture measured NCT corner fill 0.00 against
// Chrome's design values on all seven arms, with identical
// boxes. The cascade now expands border-radius (CssShorthand.
// ExpandBorderRadius, wired into the offer pass, the pending
// var() pass and the wide-keyword pass), BorderRadius resolves
// the used radii (percentages per axis, the corner-overlap
// scaling), and the paint consumers draw the curve: BorderPaint
// as per-side rounded rings, the background color and layers
// clipped to their boxes' curves, box-shadows following the
// rounded shape, replaced content clipped to the content-edge
// curve. Overflow clipping -- layout knew the scrollable
// overflow but the painter never enforced a clip (arm G2's rail
// painting past its card) -- is OverflowClip: per-fragment clip
// paths from clip-container ancestors, to the padding box with
// its radius curve, with the containing-block escape for
// positioned descendants. The screenshot proof (fx-radius and
// fx-overflow against Chrome 158, corner fractions and extents
// equal) is in the ledger entry; these pins hold the geometry
// in the gate. The th pin is arm K3: Chrome's UA sheet bolds
// header cells and NCT's had no such rule (fx-bold2: the th
// text measured at exactly its td width).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var radiusPage = """
        <html><head><style>
        body { margin: 0; }
        div { width: 120px; height: 56px; }
        #r1 { border-radius: 12px; background-color: rgb(241,196,15); }
        #r2 { border-radius: 12px; border: 3px solid rgb(51,51,51); background-color: rgb(241,196,15); }
        #r3 { border-bottom-left-radius: 12px; border-bottom-right-radius: 12px; border: 3px solid rgb(51,51,51); background-color: rgb(241,196,15); }
        #r4 { border-radius: 50%; background-color: rgb(241,196,15); }
        #r5 { border-radius: 12px; box-shadow: inset -2px -6px 10px rgba(0,0,0,0.45); background-color: rgb(241,196,15); }
        #r6 { border-radius: 24px / 8px; background-color: rgb(241,196,15); }
        #r7 { border-radius: 40px; background-color: rgb(241,196,15); }
        #r8 { border-radius: 10px; background-image: linear-gradient(to bottom, rgb(255,0,0), rgb(0,0,255)); }
        #r9 { --r: 14px; border-radius: var(--r); background-color: rgb(241,196,15); }
        </style></head><body>
        <div id="r1"></div><div id="r2"></div><div id="r3"></div><div id="r4"></div><div id="r5"></div>
        <div id="r6"></div><div id="r7"></div><div id="r8"></div><div id="r9"></div>
        </body></html>
        """;
    var radiusFetch = new StorageFetcher();
    using var rView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), radiusFetch), radiusFetch, networkGrant);
    await rView.LoadBytesAsync(Encoding.UTF8.GetBytes(radiusPage));
    rView.Relayout(800, 600);
    using var rSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 560));
    rView.Paint(rSurface.Canvas, 800);
    rSurface.Canvas.Flush();
    using var rSnapshot = rSurface.Snapshot();
    using var rBitmap = SkiaSharp.SKBitmap.FromImage(rSnapshot);
    SkiaSharp.SKColor RPx(string id, double dx, double dy)
    {
        var node = rView.Document!.Descendants(rView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = rView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return rBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy));
    }
    bool RNear(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    bool RDark(SkiaSharp.SKColor px) => px.Red < 110 && px.Green < 110 && px.Blue < 110;
    Check(RNear(RPx("r1", 2, 2), 255, 255, 255) && RNear(RPx("r1", 60, 28), 241, 196, 15) && RNear(RPx("r1", 1, 28), 241, 196, 15),
        "274: a 12px radius vacates the corner and keeps the edge midpoint and center (fx-radius arm a)");
    Check(RNear(RPx("r2", 2, 2), 255, 255, 255) && RDark(RPx("r2", 5, 5)) && RNear(RPx("r2", 20, 20), 241, 196, 15),
        "274: a border follows the radius curve -- white outside it, border tone on the diagonal band, background inside the padding edge (arm b)");
    Check(RDark(RPx("r3", 1, 1)) && RNear(RPx("r3", 2, 59), 255, 255, 255),
        "274: per-corner longhands round only their own corners -- the top-left stays square under its border, the bottom-left vacates (arm c)");
    Check(RNear(RPx("r4", 2, 2), 255, 255, 255) && RNear(RPx("r4", 60, 2), 241, 196, 15) && RNear(RPx("r4", 2, 28), 241, 196, 15),
        "274: 50% resolves per axis against the box (half the width horizontally, half the height vertically) (arm f)");
    Check(RNear(RPx("r5", 2, 2), 255, 255, 255) && RNear(RPx("r5", 60, 28), 241, 196, 15) && RPx("r5", 60, 50).Green < 185,
        "274: an inset box-shadow follows the rounded box -- the corner stays vacated and the shadow shades the bottom inside (arm e)");
    Check(RNear(RPx("r6", 1, 1), 255, 255, 255) && RNear(RPx("r6", 12, 2), 241, 196, 15),
        "274: slash radii are elliptical (24px / 8px): a point a circular 24px corner would vacate stays filled");
    Check(RNear(RPx("r7", 2, 2), 255, 255, 255) && RNear(RPx("r7", 28, 1), 241, 196, 15),
        "274: corner-overlap scaling shrinks 40px radii on a 56px-tall box by f = 56/80 (the top curve's apex sits at x=28, not x=40)");
    Check(RNear(RPx("r8", 2, 2), 255, 255, 255) && RNear(RPx("r8", 60, 1), 255, 0, 0) && RNear(RPx("r8", 60, 55), 0, 0, 255),
        "274: a gradient layer clips to the radius curve, not the square clip rect");
    Check(RNear(RPx("r9", 2, 2), 255, 255, 255) && RNear(RPx("r9", 60, 28), 241, 196, 15),
        "274: border-radius through var() expands in the pending pass and paints rounded");

    var overflowPage = """
        <html><head><style>
        body { margin: 0; }
        </style></head><body>
        <div id="ov1" style="width:300px;height:60px;overflow-x:auto"><div style="width:640px;height:60px;background-color:rgb(192,57,43)"></div></div>
        <div id="ov2" style="width:300px;height:60px;overflow:hidden"><div style="width:100px;height:200px;background-color:rgb(40,116,166)"></div></div>
        <div id="ov4" style="width:200px;height:60px;overflow:hidden;border-radius:20px"><div style="width:200px;height:60px;background-color:rgb(30,132,73)"></div></div>
        <div id="ov5" style="width:300px;height:60px;overflow:hidden;position:relative"><div style="position:absolute;left:340px;top:0;width:60px;height:40px;background-color:rgb(125,60,152)"></div></div>
        <div id="ov6" style="width:300px;height:60px;overflow:hidden"><div style="position:absolute;left:340px;top:0;width:60px;height:40px;background-color:rgb(125,60,152)"></div></div>
        <div id="ov3" style="width:300px;height:60px;overflow:visible"><div style="width:100px;height:200px;background-color:rgb(40,116,166)"></div></div>
        </body></html>
        """;
    var overflowFetch = new StorageFetcher();
    using var oView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), overflowFetch), overflowFetch, networkGrant);
    await oView.LoadBytesAsync(Encoding.UTF8.GetBytes(overflowPage));
    oView.Relayout(800, 600);
    using var oSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    // This fixture asserts live clipping. Snapshot paint intentionally
    // omits the live-document overflow plan while the engine is busy.
    var overflowSavedSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
    try
    {
        BrowserPageView.SnapshotPaintEnabled = false;
        oView.Paint(oSurface.Canvas, 800);
    }
    finally { BrowserPageView.SnapshotPaintEnabled = overflowSavedSnapshotPaint; }
    oSurface.Canvas.Flush();
    using var oSnapshot = oSurface.Snapshot();
    using var oBitmap = SkiaSharp.SKBitmap.FromImage(oSnapshot);
    SkiaSharp.SKColor OPx(string id, double dx, double dy)
    {
        var node = oView.Document!.Descendants(oView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = oView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return oBitmap.GetPixel((int)(box.X + dx), (int)(box.Y + dy));
    }
    bool ONear(SkiaSharp.SKColor px, int r, int g, int b) => Math.Abs(px.Red - r) <= 10 && Math.Abs(px.Green - g) <= 10 && Math.Abs(px.Blue - b) <= 10;
    var railInside = OPx("ov1", 150, 30);
    var railOutside = OPx("ov1", 350, 50);
    Check(ONear(railInside, 192, 57, 43) && ONear(railOutside, 255, 255, 255),
        $"274: an overflow-x:auto rail paints inside its card and clips at the right padding edge (investigation (l) arm G2; inside={railInside}, outside={railOutside})");
    Check(ONear(OPx("ov2", 50, 30), 40, 116, 166) && ONear(OPx("ov2", 250, 100), 255, 255, 255),
        "274: overflow:hidden clips a tall child at the padding box's bottom edge");
    Check(ONear(OPx("ov4", 2, 2), 255, 255, 255) && ONear(OPx("ov4", 30, 30), 30, 132, 73),
        "274: the overflow clip follows the padding box's radius curve -- the child fill vacates the rounded corner");
    Check(ONear(OPx("ov5", 350, 20), 255, 255, 255),
        "274: an absolutely positioned child of a positioned overflow container is clipped by it (its containing block is the container)");
    Check(ONear(OPx("ov6", 350, -220), 125, 60, 152),
        "274: an absolutely positioned child escapes a static overflow ancestor's clip (its containing block is above it)");
    Check(ONear(OPx("ov3", 50, 150), 40, 116, 166),
        "274: overflow:visible content still paints past its box (the control arm)");

    var thPage = """
        <html><head></head><body>
        <table><tr><th>Protocol</th><td>Protocol</td></tr></table>
        <div id="cs1" style="border-radius: 12px 24px"></div>
        </body></html>
        """;
    var thFetch = new StorageFetcher();
    using var tView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), thFetch), thFetch, networkGrant);
    await tView.LoadBytesAsync(Encoding.UTF8.GetBytes(thPage));
    tView.Relayout(800, 600);
    Check((bool?)tView.Evaluate("(function(){ var th = getComputedStyle(document.querySelector('th')).fontWeight; var td = getComputedStyle(document.querySelector('td')).fontWeight; return th !== td && (th === 'bold' || th === '700'); })()") == true,
        "274: the UA sheet bolds th (investigation (l) arm K3: the th text measured at exactly its td width before the rule)");
    Check((bool?)tView.Evaluate("(function(){ var s = getComputedStyle(document.getElementById('cs1')); return s.getPropertyValue('border-top-left-radius').indexOf('12px') >= 0 && s.getPropertyValue('border-top-right-radius').indexOf('24px') >= 0; })()") == true,
        "274: the two-value shorthand reaches the corner longhands in corner order (TL 12px, TR 24px)");
    Console.WriteLine("Browser radius/overflow checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - radius/overflow checks not run");

// ---------------------------------------------------------------------
    }
}

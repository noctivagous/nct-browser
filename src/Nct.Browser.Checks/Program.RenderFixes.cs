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

sealed class RenderFixes310Fetcher : PageFetcher
{
    private const string BHtml = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
#ig{position:relative;width:177px}
#pad{height:50px}
form{display:table;margin:0}
#lb{position:absolute;font-weight:700}
#qt{position:relative;z-index:2;background:#fafafa;height:21px;width:177px}
</style></head><body>
<div id="ig"><div id="pad"></div><form><label id="lb" for="qt">Search</label><div id="qt"></div></form></div>
</body></html>
""";

    private const string CHtml = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
.cover{position:relative;display:block;width:200px;height:260px;background:#cfe8ff;margin:20px}
.cover::after{content:"Read free";position:absolute;left:20px;bottom:20px;padding:6px 12px;background:rgba(33,37,41,0.9);color:#ffffff;border-radius:14px}
#cover1::after{opacity:0}
#cover2::after{opacity:1}
</style></head><body>
<a class="cover" id="cover1"></a><a class="cover" id="cover2"></a>
</body></html>
""";

    private const string DHtml = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
nav{display:block}
.vector-user-links-main{display:flex}
.vector-menu-content{display:flex}
ul.vector-menu-content-list{display:flex;margin:0;padding:0;list-style:none}
li.mw-list-item{margin:0 4px}
li.mw-list-item a{padding:0 4px;white-space:nowrap;text-decoration:none;color:#000}
</style></head><body>
<nav class="vector-user-links"><div class="vector-user-links-main"><div class="vector-menu-content"><ul class="vector-menu-content-list" id="menulist">
<li class="mw-list-item" id="li1"><a id="a1" href="#">Donate</a></li>
<li class="mw-list-item" id="li2"><a id="a2" href="#">Create account</a></li>
<li class="mw-list-item" id="li3"><a id="a3" href="#">Log in</a></li>
</ul></div></div></nav>
</body></html>
""";

    private const string F1Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
.ctrl label{display:none}
#g2:checked ~ .ctrl #l1{display:block}
</style></head><body>
<div><input type="radio" name="grp" id="g1"><input type="radio" name="grp" id="g2">
<div class="ctrl"><label id="l1">One</label><label id="l2">Two</label></div></div>
<script>document.getElementById('g2').checked = true;</script>
</body></html>
""";

    private const string F2Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
.column h1{text-transform:uppercase}
</style></head><body>
<div class="column"><h1 id="comm">The Community</h1></div>
<p id="plain">The Community</p>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(uri.AbsolutePath switch
        {
            "/b" => BHtml,
            "/c" => CHtml,
            "/d" => DHtml,
            "/f1" => F1Html,
            "/f2" => F2Html,
            _ => BHtml,
        })));
}

sealed class RenderFixes311Fetcher : PageFetcher
{
    private const string H2Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
a{display:inline-block;color:#000000;font-size:20px}
#u{text-decoration:underline}
</style></head><body>
<a id="u">Continue</a><br><a id="n">Continue</a>
</body></html>
""";

    private const string H3Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#000000}
#hd{color:#ffffff;width:200px;height:200px}
</style></head><body>
<div id="hd"><svg width="100" height="100" viewBox="0 0 100 100"><path d="M10 10 H90 V90 H10 Z" fill="currentcolor"/></svg></div>
</body></html>
""";

    private const string J1Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
#g{width:200px;height:100px;background-image:linear-gradient(90deg,#ff0000 50%,#0000ff 50%);background-size:50% 100%;background-repeat:repeat-x}
</style></head><body>
<div id="g"></div>
</body></html>
""";

    private const string L2Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#f5f5f7}
#wrap{position:relative;width:1280px;height:580px;overflow:hidden}
#hero{position:absolute;left:50%;width:2521px;height:100%;transform:translate(-50%);background:#ff0000}
</style></head><body>
<div id="wrap"><div id="hero"></div></div>
</body></html>
""";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(uri.AbsolutePath switch
        {
            "/h2" => H2Html,
            "/h3" => H3Html,
            "/j1" => J1Html,
            "/l2" => L2Html,
            _ => H2Html,
        })));
}

internal partial class Program
{
    // 310: render-fixes tranche 2026-12-13 -- the view/paint-level
    // arms of the six site clusters (Wikipedia menu + dot,
    // kernel.org weights, Gutenberg pill, archives.gov label,
    // Debian carousel + caps, python.org hero). Phase 0 diagnosis
    // (C:\dev\render-fixes-2026-12-13\phase0-report.md) found the
    // engine arms of A/E/G already correct -- those regression pins
    // live in engine ParityChecks as the RF block -- and five real
    // defects: intrinsic sizing dropped an inline box's own padding
    // (D), paint ignored z-index stacking (B), the effect plan
    // dropped a pseudo-element's own opacity (C), :checked read
    // only the attribute (F1), and text-transform had no consumer
    // (F2). The engine arms of D/B/F1/F2 are pinned in ParityChecks
    // (RF-D/RF-B/RF-F1/RF-F2); this section pins the same shapes
    // through the real view, plus the two paint-only arms (B pixel,
    // C pixel) the engine cannot see.
    internal static async Task Section310()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var rfFetcher = new RenderFixes310Fetcher();

    async Task<(BrowserPageView View, Dictionary<string, Nct.Layout.Rect> Boxes)> Load310(string path)
    {
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), rfFetcher), rfFetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://rf310.test" + path));
        view.Relayout(1280, 800);
        var boxes = new Dictionary<string, Nct.Layout.Rect>();
        foreach (var el in view.Document!.Descendants(view.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
        {
            var frag = view.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
            if (frag is not null) boxes[el.GetAttribute("id")!] = frag.BorderBox;
        }
        return (view, boxes);
    }

    static (SKBitmap Bitmap, Dictionary<string, Nct.Layout.Rect> Boxes) Paint310(BrowserPageView view, Dictionary<string, Nct.Layout.Rect> boxes)
    {
        var surface = SKSurface.Create(new SKImageInfo(1280, 800));
        view.Paint(surface.Canvas, 1280);
        surface.Canvas.Flush();
        var bitmap = SKBitmap.FromImage(surface.Snapshot());
        surface.Dispose();
        return (bitmap, boxes);
    }

    // ---- B: the abspos label takes its static position (the form's
    // start, below the pad) and paints UNDER the opaque z-index:2
    // box that follows it: no dark glyph pixels inside the box.
    {
        var (viewB, boxesB) = await Load310("/b");
        using var _b = viewB;
        Check(Math.Abs(boxesB["lb"].Y - boxesB["qt"].Y) < 0.6, $"310: label static position aligns with the input row (label y {boxesB["lb"].Y}, input y {boxesB["qt"].Y})");
        var (bitmapB, _) = Paint310(viewB, boxesB);
        using var __b = bitmapB;
        var qt = boxesB["qt"];
        int dark = 0;
        for (int y = (int)qt.Y + 1; y < qt.Y + qt.Height - 1; y++)
            for (int x = (int)qt.X + 1; x < qt.X + qt.Width - 1; x++)
            { var p = bitmapB.GetPixel(x, y); if (p.Red < 100 && p.Green < 100 && p.Blue < 100) dark++; }
        Check(dark == 0, $"310: the z-index:2 box paints over the abspos label (dark pixels inside: {dark}, want 0)");
    }

    // ---- C: an opacity:0 ::after paints nothing; the opacity:1
    // control's ::after paints its dark pill.
    {
        var (viewC, _) = await Load310("/c");
        using var _c = viewC;
        var pill1 = viewC.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == viewC.Document!.GetElementById("cover1")!.Id + "::after" && f.Text is null);
        var pill2 = viewC.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == viewC.Document!.GetElementById("cover2")!.Id + "::after" && f.Text is null);
        Check(pill1 is not null && pill2 is not null, "310: both ::after pills generate boxes");
        var (bitmapC, _) = Paint310(viewC, []);
        using var __c = bitmapC;
        var c1 = bitmapC.GetPixel((int)(pill1!.BorderBox.X + pill1.BorderBox.Width / 2), (int)(pill1.BorderBox.Y + pill1.BorderBox.Height / 2));
        Check(Math.Abs(c1.Red - 207) <= 8 && Math.Abs(c1.Green - 232) <= 8 && Math.Abs(c1.Blue - 255) <= 8,
            $"310: opacity:0 ::after paints nothing (pill centre {c1}, want the cover #cfe8ff)");
        // Sample inside the pill's horizontal padding, NOT its centre:
        // the pill's white "Read free" text correctly paints OVER the
        // pill background (word fragments sort after their element's
        // box), so the centre pixel is a glyph pixel. Gate 2 passed
        // the centre sample only because the pre-fix stacking pass
        // sorted word fragments first and the pill background painted
        // over its own text; gate 3's correct order exposed the pin.
        var pillMidY = (int)(pill2!.BorderBox.Y + pill2.BorderBox.Height / 2);
        var c2 = bitmapC.GetPixel((int)(pill2.BorderBox.X + 6), pillMidY);
        var c2r = bitmapC.GetPixel((int)(pill2.BorderBox.X + pill2.BorderBox.Width - 6), pillMidY);
        Check(c2.Red < 90 && c2.Green < 90 && c2.Blue < 90 && c2r.Red < 90 && c2r.Green < 90 && c2r.Blue < 90,
            $"310: opacity:1 ::after paints its pill (pill padding pixels {c2} / {c2r}, want the dark rgba(33,37,41,0.9) over the cover)");
    }

    // ---- D: each flex item is exactly its anchor's width (padding
    // included), and the list is the sum of items + margins.
    {
        var (viewD, boxesD) = await Load310("/d");
        using var _d = viewD;
        double WidthOf(string id) => viewD.Layout!.Fragments.First(f => f.SourceNodeId == viewD.Document!.GetElementById(id)!.Id).BorderBox.Width;
        foreach (var (li, a) in new[] { ("li1", "a1"), ("li2", "a2"), ("li3", "a3") })
            Check(Math.Abs(WidthOf(li) - WidthOf(a)) < 0.6, $"310: flex item {li} wraps its padded anchor exactly (li {WidthOf(li)}, a {WidthOf(a)})");
        var sum = WidthOf("li1") + WidthOf("li2") + WidthOf("li3") + 3 * 8;
        Check(Math.Abs(WidthOf("menulist") - sum) < 2.0, $"310: the menu list width is items + margins (ul {WidthOf("menulist")}, want ~{sum})");
    }

    // ---- F1: script-set checkedness (no attribute) flips the
    // :checked-gated label into layout; the ungated label stays out.
    {
        var (viewF1, _) = await Load310("/f1");
        using var _f1 = viewF1;
        var l1Id = viewF1.Document!.GetElementById("l1")!.Id;
        var l2Id = viewF1.Document!.GetElementById("l2")!.Id;
        Check(viewF1.Layout!.Fragments.Any(f => f.SourceNodeId == l1Id), "310: script-set checked matches :checked -- the gated label lays out");
        Check(!viewF1.Layout!.Fragments.Any(f => f.SourceNodeId == l2Id), "310: the ungated label stays display:none");
        Check(viewF1.Styles![l1Id].Get("display") == "block", "310: the gated label's computed display is block after the script set");
    }

    // ---- F2: the transformed heading's fragments carry the
    // uppercased text; the untransformed control keeps its case.
    // (Fragment scopes are per text node: the page as a whole
    // legitimately contains both "THE" and "The".)
    {
        var (viewF2, _) = await Load310("/f2");
        using var _f2 = viewF2;
        string TextNodeIdOf(string elementId) =>
            viewF2.Document!.Descendants(viewF2.Document.GetElementById(elementId)!)
                .First(n => n.Kind == BrowserNodeKind.Text).Id;
        var headTexts = viewF2.Layout!.Fragments
            .Where(f => f.SourceNodeId == TextNodeIdOf("comm") && f.Text is not null).Select(f => f.Text!).ToList();
        var plainTexts = viewF2.Layout!.Fragments
            .Where(f => f.SourceNodeId == TextNodeIdOf("plain") && f.Text is not null).Select(f => f.Text!).ToList();
        Check(headTexts.Contains("THE") && headTexts.Contains("COMMUNITY"), "310: text-transform:uppercase reaches the laid-out text (THE COMMUNITY)");
        Check(!headTexts.Contains("The") && !headTexts.Contains("Community"), "310: no verbatim-case fragment survives inside the transformed heading");
        Check(plainTexts.Contains("The") && plainTexts.Contains("Community"), "310: the untransformed control keeps its authored case");
    }
}
else Console.WriteLine("310: skipped (native engines unavailable)");
    }

    // 311: render-fixes batch 2, 2026-12-13 -- the paint-level arms
    // of the second tranche (GOV.UK underline + crown, MDN gradient
    // tiles, Apple hero clip/transform). The engine arms (H1 color
    // seed, I1 light-dark(), named grid lines + justify-self, K2
    // flex-item z-index) are pinned in engine ParityChecks as the
    // RF2 block. K1 (NPS overlay) was closed by section 310's
    // stacking pass on re-verification; K2's engine arm is RF2-K2.
    internal static async Task Section311()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var rfFetcher = new RenderFixes311Fetcher();

    async Task<BrowserPageView> Load311(string path)
    {
        var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), rfFetcher), rfFetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://rf311.test" + path));
        view.Relayout(1280, 800);
        return view;
    }

    static SKBitmap Paint311(BrowserPageView view)
    {
        var surface = SKSurface.Create(new SKImageInfo(1280, 800));
        view.Paint(surface.Canvas, 1280);
        surface.Canvas.Flush();
        var bitmap = SKBitmap.FromImage(surface.Snapshot());
        surface.Dispose();
        return bitmap;
    }

    static int DarkIn(SKBitmap bmp, Nct.Layout.Rect r)
    {
        int dark = 0;
        for (int y = Math.Max(0, (int)r.Y); y < Math.Min(bmp.Height, r.Y + r.Height); y++)
            for (int x = Math.Max(0, (int)r.X); x < Math.Min(bmp.Width, r.X + r.Width); x++)
            { var p = bmp.GetPixel(x, y); if (p.Red < 100 && p.Green < 100 && p.Blue < 100) dark++; }
        return dark;
    }

    // ---- H2: an inline-block link's own text-decoration applies to
    // its text (the decoration walk reads the element's own line
    // before the atomic-boundary break). Differential: the
    // underlined link's box holds more dark pixels than the
    // identical plain link's -- the underline run itself.
    {
        var viewH2 = await Load311("/h2");
        using var _h2 = viewH2;
        var uBox = viewH2.Layout!.Fragments.First(f => f.SourceNodeId == viewH2.Document!.GetElementById("u")!.Id && f.Text is null).BorderBox;
        var nBox = viewH2.Layout!.Fragments.First(f => f.SourceNodeId == viewH2.Document!.GetElementById("n")!.Id && f.Text is null).BorderBox;
        using var bmpH2 = Paint311(viewH2);
        int darkU = DarkIn(bmpH2, uBox), darkN = DarkIn(bmpH2, nBox);
        Check(darkU > darkN + 20, $"311: the inline-block link's underline paints (dark pixels {darkU} underlined vs {darkN} plain, want the underline run > 20)");
        using var h2SnapshotSurface = SKSurface.Create(new SKImageInfo(1280, 800));
        viewH2.PaintSnapshotForChecks(h2SnapshotSurface.Canvas, 1280);
        using var h2SnapshotImage = h2SnapshotSurface.Snapshot();
        using var h2SnapshotBitmap = SKBitmap.FromImage(h2SnapshotImage);
        int snapshotU = DarkIn(h2SnapshotBitmap, uBox), snapshotN = DarkIn(h2SnapshotBitmap, nBox);
        Check(snapshotU > snapshotN + 20,
            $"311: committed snapshot preserves the inline-block underline (dark pixels {snapshotU} underlined vs {snapshotN} plain)");
    }

    // ---- H3: an SVG fill="currentcolor" presentation attribute
    // (authored lowercase, as GOV.UK ships it) resolves against the
    // inherited color: the crown path paints white on the black
    // header, not the default black. The diag dump self-isolates the
    // stage on a red: svgColor names the style stage (want #ffffff),
    // fill the attribute, frags the svg fragment box (want one
    // 100x100 fragment at the div origin).
    {
        var viewH3 = await Load311("/h3");
        using var _h3 = viewH3;
        using var bmpH3 = Paint311(viewH3);
        var c = bmpH3.GetPixel(50, 50);
        string svgColor = "<no-doc>", fillAttr = "<no-doc>", fragInfo = "<no-doc>";
        try
        {
            var docH3 = viewH3.Document!;
            var hd = docH3.GetElementById("hd");
            var svg = hd is null ? null : docH3.Descendants(hd).FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "svg", StringComparison.OrdinalIgnoreCase));
            var path = svg is null ? null : docH3.Descendants(svg).FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
            fillAttr = path?.GetAttribute("fill") ?? "<none>";
            var stylesH3 = viewH3.Styles!;
            svgColor = svg is not null && stylesH3.TryGetValue(svg.Id, out var svgStyle) ? (svgStyle.Get("color") ?? "<null>") : "<no-style>";
            var svgFrags = (svg is null ? [] : viewH3.Layout!.Fragments.Where(f => f.SourceNodeId == svg.Id).ToList());
            fragInfo = svgFrags.Count == 0 ? "nofrag" : string.Join("|", svgFrags.Select(f => $"{f.BorderBox.X:F0},{f.BorderBox.Y:F0},{f.BorderBox.Width:F0}x{f.BorderBox.Height:F0}"));
        }
        catch (Exception diagEx) { fragInfo = "diag-threw:" + diagEx.GetType().Name; }
        Check(c.Red > 200 && c.Green > 200 && c.Blue > 200, $"311: fill=currentcolor (lowercase) paints the inherited color (centre pixel {c}, want near-white; svgColor={svgColor} fill={fillAttr} frags={fragInfo})");
        using var snapshotSurface = SKSurface.Create(new SKImageInfo(1280, 800));
        viewH3.PaintSnapshotForChecks(snapshotSurface.Canvas, 1280);
        using var snapshotImage = snapshotSurface.Snapshot();
        using var snapshotBitmap = SKBitmap.FromImage(snapshotImage);
        var snapshotPixel = snapshotBitmap.GetPixel(50, 50);
        Check(snapshotPixel.Red > 200 && snapshotPixel.Green > 200 && snapshotPixel.Blue > 200,
            $"311: committed snapshot paints inline SVG with inherited currentcolor (centre pixel {snapshotPixel})");
        Check(snapshotBitmap.Bytes.SequenceEqual(bmpH3.Bytes),
            "311: snapshot and gated paints match across the H3 SVG fixture");
        // Hold the actual script gate on another thread to force Paint's
        // production snapshot fallback rather than relying on a timing race.
        var savedSnapshot = BrowserPageView.SnapshotPaintEnabled;
        using var gateHeld = new ManualResetEventSlim();
        using var releaseGate = new ManualResetEventSlim();
        var sync = viewH3.CurrentContext!.JsEngine!.SyncRoot;
        var holding = Task.Run(() => { lock (sync) { gateHeld.Set(); releaseGate.Wait(); } });
        try
        {
            if (!gateHeld.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("H3 gate holder did not start");
            BrowserPageView.SnapshotPaintEnabled = true;
            using var fallbackSurface = SKSurface.Create(new SKImageInfo(1280, 800));
            viewH3.Paint(fallbackSurface.Canvas, 1280);
            using var fallbackImage = fallbackSurface.Snapshot();
            using var fallbackBitmap = SKBitmap.FromImage(fallbackImage);
            var fallbackPixel = fallbackBitmap.GetPixel(50, 50);
            Check(fallbackPixel.Red > 200 && fallbackPixel.Green > 200 && fallbackPixel.Blue > 200,
                $"311: gate-busy production paint preserves committed inline SVG (centre pixel {fallbackPixel})");
        }
        finally { releaseGate.Set(); await holding; BrowserPageView.SnapshotPaintEnabled = savedSnapshot; }
        viewH3.Evaluate("document.querySelector('path').setAttribute('fill','red')");
        using var oldSurface = SKSurface.Create(new SKImageInfo(1280, 800));
        viewH3.PaintSnapshotForChecks(oldSurface.Canvas, 1280);
        using var oldImage = oldSurface.Snapshot();
        using var oldBitmap = SKBitmap.FromImage(oldImage);
        var oldPixel = oldBitmap.GetPixel(50, 50);
        Check(oldPixel.Red > 200 && oldPixel.Green > 200 && oldPixel.Blue > 200,
            $"311: snapshot SVG stays on the committed generation after a live mutation (centre pixel {oldPixel})");
        viewH3.Relayout(1280, 800);
        using var newSurface = SKSurface.Create(new SKImageInfo(1280, 800));
        viewH3.PaintSnapshotForChecks(newSurface.Canvas, 1280);
        using var newImage = newSurface.Snapshot();
        using var newBitmap = SKBitmap.FromImage(newImage);
        var newPixel = newBitmap.GetPixel(50, 50);
        Check(newPixel.Red > 200 && newPixel.Green < 60 && newPixel.Blue < 60,
            $"311: snapshot SVG advances with a new committed generation (centre pixel {newPixel})");
        viewH3.Evaluate("document.querySelector('svg').style.transform='translateX(25px)'");
        viewH3.Relayout(1280, 800);
        using var transformedSnapshotSurface = SKSurface.Create(new SKImageInfo(1280, 800));
        viewH3.PaintSnapshotForChecks(transformedSnapshotSurface.Canvas, 1280);
        using var transformedSnapshotImage = transformedSnapshotSurface.Snapshot();
        using var transformedSnapshotBitmap = SKBitmap.FromImage(transformedSnapshotImage);
        var snapshotFlag = BrowserPageView.SnapshotPaintEnabled;
        try
        {
            BrowserPageView.SnapshotPaintEnabled = false;
            using var transformedGated = Paint311(viewH3);
            Check(transformedSnapshotBitmap.Bytes.SequenceEqual(transformedGated.Bytes)
                && transformedSnapshotBitmap.GetPixel(30, 50).Red < 60
                && transformedSnapshotBitmap.GetPixel(50, 50).Red > 200,
                "311: transformed SVG snapshot matches gated paint at translated positions");
        }
        finally { BrowserPageView.SnapshotPaintEnabled = snapshotFlag; }
    }

    // ---- J1: a gradient layer tiles by background-size/-repeat
    // instead of stretching one gradient across the whole area.
    {
        var viewJ1 = await Load311("/j1");
        using var _j1 = viewJ1;
        using var bmpJ1 = Paint311(viewJ1);
        bool IsRed(int x) { var p = bmpJ1.GetPixel(x, 50); return p.Red > 200 && p.Green < 60 && p.Blue < 60; }
        bool IsBlue(int x) { var p = bmpJ1.GetPixel(x, 50); return p.Blue > 200 && p.Red < 60 && p.Green < 60; }
        Check(IsRed(25) && IsBlue(75) && IsRed(125) && IsBlue(175), "311: the 50%-sized gradient repeats as tiles (want red blue red blue at x=25/75/125/175)");
    }

    // ---- L2: an overflow clip lives in the clip owner's space: the
    // translated hero inside an overflow:hidden wrapper paints
    // across the full wrapper width instead of being clipped to
    // the sliver where its own matrix leaves the wrapper's box.
    {
        var viewL2 = await Load311("/l2");
        using var _l2 = viewL2;
        using var bmpL2 = Paint311(viewL2);
        bool IsRedAt(int x) { var p = bmpL2.GetPixel(x, 300); return p.Red > 200 && p.Green < 60 && p.Blue < 60; }
        Check(IsRedAt(100) && IsRedAt(640) && IsRedAt(1200), "311: the translate(-50%) hero paints across the overflow:hidden wrapper (red at x=100/640/1200)");
    }
}
else Console.WriteLine("311: skipped (native engines unavailable)");
    }
}

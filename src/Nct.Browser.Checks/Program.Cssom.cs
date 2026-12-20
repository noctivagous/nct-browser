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

sealed class VisualEffects121Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "html, body { margin: 0; padding: 0; background: #ffffff; }"
        + "div { width: 100px; height: 40px; }"
        + "a { display: block; width: 100px; height: 40px; }"
        + "#bright { filter: brightness(0); background-color: #ff0000; }"
        + "#invert { filter: invert(100%); background-color: #336699; }"
        + "#gray { filter: grayscale(100%); background-color: #ff0000; }"
        + "#fop { filter: opacity(50%); background-color: #ff0000; }"
        + "#hue { filter: hue-rotate(180deg); background-color: #ff0000; }"
        + "#sepia { filter: sepia(100%); background-color: #ff0000; }"
        + "#contrast { filter: contrast(0); background-color: #ff0000; }"
        + "#drop { filter: drop-shadow(10px 0px 0px #00ff00); background-color: #ff0000; }"
        + "#blur { filter: blur(2px); background-color: #ff0000; }"
        + "#clip25 { clip-path: inset(25%); background-color: #00aa00; }"
        + "#clip50 { clip-path: inset(50%); background-color: #00aa00; }"
        + "#poly { clip-path: polygon(0 0, 100px 0, 0 40px); background-color: #0000ff; }"
        + "#cvhidden { content-visibility: hidden; background-color: #ff00ff; }"
        + "#cvauto { content-visibility: auto; background-color: #123456; }"
        + "#cliphit { clip-path: inset(0 50% 0 0); background-color: #00aa00; margin-top: -40px; }"
        + "#cvhithide { content-visibility: hidden; background-color: #ff00ff; margin-top: -40px; }"
        + "#flink { filter: brightness(1.5); }"
        + "#maskbox { mask-image: linear-gradient(to right, black, transparent); background-color: #ff0000; }"
        + "#masklum { mask-mode: luminance; mask-image: linear-gradient(to right, white, black); background-color: #ff0000; }"
        + "#vishide { visibility: hidden; background-color: #ff0000; }"
        + "</style></head><body>"
        + "<div id=\"bright\"></div><div id=\"invert\"></div><div id=\"gray\"></div>"
        + "<div id=\"fop\"></div><div id=\"hue\"></div><div id=\"sepia\"></div>"
        + "<div id=\"contrast\"></div><div id=\"drop\"></div><div id=\"blur\"></div>"
        + "<div id=\"clip25\"></div><div id=\"clip50\"></div><div id=\"poly\"></div>"
        + "<div id=\"cvhidden\"></div><div id=\"cvauto\"></div>"
        + "<a id=\"under\" href=\"/under\"></a><div id=\"cliphit\"></div>"
        + "<a id=\"under2\" href=\"/under2\"></a><div id=\"cvhithide\"></div>"
        + "<a id=\"flink\" href=\"/flink\"></a>"
        + "<div id=\"maskbox\"></div><div id=\"masklum\"></div><div id=\"vishide\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 121. Visual effects: css-masking, css-filter-effects,
    internal static async Task Section121()
    {
// ---- 121. Visual effects: css-masking, css-filter-effects,
// content-visibility (Tier-3 slice E). Filters execute on the
// compositor's retained layer surfaces (G5; band-equal to the old
// per-element saveLayer grouping, never per-fragment);
// backdrop-filter composites the filtered beneath-content under
// its element at composite time; clip-path clips at paint and
// excludes hit-testing; content-visibility:hidden paints and
// hit-tests nothing while keeping its layout box; auto renders
// normally. Recorded NOT BUILT: clip-path:url(), non-gradient
// masks (see the slice record).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fxFetch = new VisualEffects121Fetcher();
    using var fxView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fxFetch), fxFetch, networkGrant);
    await fxView.NavigateAsync(new Uri("https://fx121.test/"));
    fxView.Relayout(800, 600);
    var fxLayout = fxView.Layout!;
    Nct.Layout.Rect BoxOf(string id)
    {
        var nodeId = fxView.Document!.Descendants(fxView.Document.DocumentNode).First(n => n.GetAttribute("id") == id).Id;
        return fxLayout.Fragments.First(f => f.SourceNodeId == nodeId && f.Text is null).BorderBox;
    }
    int fxHeight = Math.Max(600, (int)Math.Ceiling(fxLayout.ContentHeight) + 20);
    SkiaSharp.SKColor PixelAt(double x, double y)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, fxHeight));
        fxView.Paint(surface.Canvas, 800);
        surface.Canvas.Flush();
        using var snapshot = surface.Snapshot();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
        return bitmap.GetPixel((int)x, (int)y);
    }
    SkiaSharp.SKColor Centre(string id)
    {
        var b = BoxOf(id);
        return PixelAt(b.X + b.Width / 2, b.Y + b.Height / 2);
    }
    var brightPx = Centre("bright");
    Check(brightPx.Red < 30 && brightPx.Green < 30 && brightPx.Blue < 30, $"121: filter brightness(0) paints black (pixel {brightPx})");
    var invertPx = Centre("invert");
    Check(Math.Abs(invertPx.Red - 204) <= 6 && Math.Abs(invertPx.Green - 153) <= 6 && Math.Abs(invertPx.Blue - 102) <= 6, $"121: filter invert() complements #336699 (pixel {invertPx})");
    var grayPx = Centre("gray");
    Check(grayPx.Red is >= 40 and <= 70 && grayPx.Green is >= 40 and <= 70 && grayPx.Blue is >= 40 and <= 70
        && Math.Max(grayPx.Red, Math.Max(grayPx.Green, grayPx.Blue)) - Math.Min(grayPx.Red, Math.Min(grayPx.Green, grayPx.Blue)) <= 8, $"121: filter grayscale() desaturates red (pixel {grayPx})");
    var fopPx = Centre("fop");
    Check(fopPx.Red > 240 && fopPx.Green is >= 100 and <= 160 && fopPx.Blue is >= 100 and <= 160, $"121: filter opacity() blends red over the page (pixel {fopPx})");
    var huePx = Centre("hue");
    Check(huePx.Red < 30 && huePx.Green is >= 95 and <= 125 && huePx.Blue is >= 95 and <= 125, $"121: filter hue-rotate(180deg) turns red toward teal (pixel {huePx})");
    var sepiaPx = Centre("sepia");
    Check(Math.Abs(sepiaPx.Red - 100) <= 12 && Math.Abs(sepiaPx.Green - 89) <= 12 && Math.Abs(sepiaPx.Blue - 69) <= 12, $"121: filter sepia() warms red (pixel {sepiaPx})");
    var contrastPx = Centre("contrast");
    Check(contrastPx.Red is >= 110 and <= 146 && contrastPx.Green is >= 110 and <= 146 && contrastPx.Blue is >= 110 and <= 146, $"121: filter contrast(0) paints mid grey (pixel {contrastPx})");
    var dropBox = BoxOf("drop");
    var dropPx = Centre("drop");
    var dropShadowPx = PixelAt(dropBox.X + dropBox.Width + 5, dropBox.Y + dropBox.Height / 2);
    Check(dropPx.Red > 200 && dropPx.Green < 80 && dropPx.Blue < 80, $"121: the drop-shadow source keeps its colour (pixel {dropPx})");
    Check(dropShadowPx.Green > 200 && dropShadowPx.Red < 80 && dropShadowPx.Blue < 80, $"121: filter drop-shadow() paints the offset silhouette (pixel {dropShadowPx})");
    var blurPx = Centre("blur");
    Check(blurPx.Red > 200, $"121: filter blur() keeps the group's content (pixel {blurPx})");
    var clipBox = BoxOf("clip25");
    var clipInPx = Centre("clip25");
    var clipOutPx = PixelAt(clipBox.X + 5, clipBox.Y + clipBox.Height / 2);
    Check(clipOutPx.Red > 200 && clipOutPx.Green > 200 && clipOutPx.Blue > 200, $"121: clip-path inset(25%) leaves the outer ring unpainted (pixel {clipOutPx})");
    Check(clipInPx.Green > 140 && clipInPx.Red < 60 && clipInPx.Blue < 60, $"121: clip-path inset(25%) keeps the middle (pixel {clipInPx})");
    var clip50Px = Centre("clip50");
    Check(clip50Px.Red > 200 && clip50Px.Green > 200 && clip50Px.Blue > 200, $"121: clip-path inset(50%) clips the whole box (pixel {clip50Px})");
    var polyBox = BoxOf("poly");
    var polyInPx = PixelAt(polyBox.X + 10, polyBox.Y + 30);
    var polyOutPx = PixelAt(polyBox.X + 90, polyBox.Y + 35);
    Check(polyInPx.Blue > 200 && polyInPx.Red < 60 && polyInPx.Green < 60, $"121: clip-path polygon() keeps the triangle (pixel {polyInPx})");
    Check(polyOutPx.Red > 200 && polyOutPx.Green > 200 && polyOutPx.Blue > 200, $"121: clip-path polygon() cuts outside the triangle (pixel {polyOutPx})");
    var cvHiddenBox = BoxOf("cvhidden");
    var cvHiddenPx = PixelAt(cvHiddenBox.X + cvHiddenBox.Width / 2, cvHiddenBox.Y + cvHiddenBox.Height / 2);
    Check(cvHiddenPx.Red > 200 && cvHiddenPx.Green > 200 && cvHiddenPx.Blue > 200, $"121: content-visibility:hidden paints nothing (pixel {cvHiddenPx})");
    var hiddenNodeId = fxView.Document!.Descendants(fxView.Document.DocumentNode).First(n => n.GetAttribute("id") == "cvhidden").Id;
    Check(fxLayout.Fragments.Any(f => f.SourceNodeId == hiddenNodeId && f.Text is null), "121: content-visibility:hidden keeps its layout box (layout cost unchanged)");
    var cvAutoPx = Centre("cvauto");
    Check(Math.Abs(cvAutoPx.Red - 0x12) <= 6 && Math.Abs(cvAutoPx.Green - 0x34) <= 6 && Math.Abs(cvAutoPx.Blue - 0x56) <= 6, $"121: content-visibility:auto paints normally (pixel {cvAutoPx})");
    var underBox = BoxOf("under");
    var clipHitBox = BoxOf("cliphit");
    Check(Math.Abs(clipHitBox.X - underBox.X) < 1 && Math.Abs(clipHitBox.Y - underBox.Y) < 1, "121: the clip hit-test overlay overlaps its link");
    Check(fxView.HitTestLink(underBox.X + 25, underBox.Y + 20) is null, "121: hit testing the kept half of a clipped box finds no link");
    Check(fxView.HitTestLink(underBox.X + 75, underBox.Y + 20) == "https://fx121.test/under", "121: hit testing the clipped-away half falls through to the link below");
    var under2Box = BoxOf("under2");
    var cvHitBox = BoxOf("cvhithide");
    Check(Math.Abs(cvHitBox.X - under2Box.X) < 1 && Math.Abs(cvHitBox.Y - under2Box.Y) < 1, "121: the hidden hit-test overlay overlaps its link");
    Check(fxView.HitTestLink(under2Box.X + 50, under2Box.Y + 20) == "https://fx121.test/under2", "121: hit testing a content-visibility:hidden box falls through to the link below");
    var flinkBox = BoxOf("flink");
    Check(fxView.HitTestLink(flinkBox.X + 50, flinkBox.Y + 20) == "https://fx121.test/flink", "121: a filtered link still resolves its target");
    var maskBox = BoxOf("maskbox");
    var maskLeftPx = PixelAt(maskBox.X + 10, maskBox.Y + 20);
    var maskRightPx = PixelAt(maskBox.X + 90, maskBox.Y + 20);
    Check(maskLeftPx.Red > 200 && maskLeftPx.Green < 80 && maskLeftPx.Blue < 80, $"121: mask-image gradient keeps the opaque end (pixel {maskLeftPx})");
    Check(maskRightPx.Red > 200 && maskRightPx.Green > 200 && maskRightPx.Blue > 200, $"121: mask-image gradient clears the transparent end (pixel {maskRightPx})");
    var maskLumBox = BoxOf("masklum");
    var maskLumLeftPx = PixelAt(maskLumBox.X + 10, maskLumBox.Y + 20);
    var maskLumRightPx = PixelAt(maskLumBox.X + 90, maskLumBox.Y + 20);
    Check(maskLumLeftPx.Red > 200 && maskLumLeftPx.Green < 80 && maskLumLeftPx.Blue < 80, $"121: luminance masking keeps the white end (pixel {maskLumLeftPx})");
    Check(maskLumRightPx.Red > 200 && maskLumRightPx.Green > 200 && maskLumRightPx.Blue > 200, $"121: luminance masking clears the black end (pixel {maskLumRightPx})");
    var visNodeId = fxView.Document!.Descendants(fxView.Document.DocumentNode).First(n => n.GetAttribute("id") == "vishide").Id;
    Check(fxLayout.Fragments.Any(f => f.SourceNodeId == visNodeId && f.Text is null), "121: visibility:hidden keeps its layout fragment (behaviour unchanged)");
    // Painter equivalence (Tier-3 reconciliation): the same
    // effect-bearing page rendered by the gated paint, the gate-free
    // snapshot paint (which reads the committed generation's plan)
    // and the culled paint must agree pixel for pixel. The page is
    // generated to clear the band-index fragment threshold, with a
    // filtered, a clipped, a masked and a content-visibility:hidden
    // row inside the compared cull region.
    //
    // Tranche-2 correction (Part A diagnosis, 2026-12-04): the
    // presence check used to demand BOTH a committed effects plan
    // AND a band index, so it failed by construction with
    // NCT_FRAG_INDEX=0 - even though the effects plan is built
    // independently of the index (BrowserPageView publishes
    // committedEffects from UsesEffects(styles) alone; verified on
    // the landed binary: with the index off the plan is present,
    // the snapshot path is entered under a proven gate hold, and
    // every pixel assertion passes). The checks below assert what
    // each regime actually means: the effects plan is present
    // whenever effects exist, in every regime; the index is
    // present exactly when enabled and the threshold is met. The
    // snapshot renders are also no longer selected by a fixed
    // delay behind a helper argument nothing used: the gate is
    // held by a busy evaluation and PROVEN held (a gated paint
    // blocks) before the snapshot renders run, so Paint can only
    // take the snapshot path.
    {
        var savedSnapshot121 = BrowserPageView.SnapshotPaintEnabled;
        try
        {
        var eqHtml = new System.Text.StringBuilder();
        eqHtml.Append("<style>body{background:#ffffff} .row{height:25px} .inv{filter:invert(1)} .blur{filter:blur(2px)} .clip{clip-path:inset(50% 0 0 0)} .hid{content-visibility:hidden} .mask{mask-image:linear-gradient(rgba(0,0,0,0) 0%, rgba(0,0,0,1) 100%)}</style>");
        // T4 sizing (named change, with the threshold above):
        // hidden rows contribute only their own box now, so 200
        // rows no longer clear the 1000-fragment product
        // threshold; 250 rows restores ~1150 fragments with the
        // same row shapes above the cull region.
        for (var i = 0; i < 250; i++)
        {
            var cls = i == 100 ? "row blur" : i == 105 ? "row mask"
                : i % 10 == 3 ? "row inv" : i % 10 == 5 ? "row clip" : i % 10 == 7 ? "row hid" : "row";
            eqHtml.Append($"<div class=\"{cls}\" style=\"background:#336699\"><span>a</span><span>b</span><span>c{i}</span></div>");
        }
        using var eqView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await eqView.LoadBytesAsync(Encoding.UTF8.GetBytes(eqHtml.ToString()));
        await eqView.RunScriptsAsync();
        var eqLayout = eqView.Relayout(800, 600)!;
        var eqCapture = eqView.LayoutCaptureSnapshot;
        // T4 recalibration (named change): content-visibility:hidden
        // rows now contribute only their own (empty) box instead of
        // a full subtree, so the 200-row page carried ~130 fewer
        // fragments than the old shape (922 measured); the effects
        // plan intent is unchanged, and the page below is sized
        // back over the product threshold so the index intent is
        // unchanged too.
        Check(eqLayout.Fragments.Count >= 900 && eqCapture is { } eqCapFx && eqCapFx.Committed.Effects is not null,
            $"121: the equivalence page commits an effects plan ({eqLayout.Fragments.Count} fragments)");
        if (BrowserPageView.FragmentIndexEnabled)
            Check(eqCapture is { } eqCapIx && eqCapIx.Committed.FragmentIndex is not null,
                "121: the equivalence page commits a band index when the index is enabled");
        else
            Check(eqCapture is { } eqCapNoIx && eqCapNoIx.Committed.FragmentIndex is null,
                "121: the equivalence page commits no band index when the index is opted out (the effects plan above is unaffected)");
        var eqHeight = (int)Math.Ceiling(eqLayout.ContentHeight) + 20;
        SkiaSharp.SKBitmap RenderEq(SkiaSharp.SKRect? cull)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, eqHeight));
            eqView.Paint(surface.Canvas, 800, cull);
            using var img = surface.Snapshot();
            return SkiaSharp.SKBitmap.FromImage(img);
        }
        bool SameBitmap(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b) =>
            a.Width == b.Width && a.Height == b.Height && a.Bytes.SequenceEqual(b.Bytes);
        bool SameRegion(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b, int y0, int y1)
        {
            for (var y = y0; y < y1; y++)
                for (var x = 0; x < a.Width; x++)
                    if (a.GetPixel(x, y) != b.GetPixel(x, y)) return false;
            return true;
        }
        using var eqOrdinary = RenderEq(null);
        BrowserPageView.SnapshotPaintEnabled = false;
        var eqHold = Task.Run(() => eqView.Evaluate("var __e = Date.now() + 5000; var __x = 0; while (Date.now() < __e) { __x += Math.sqrt(__x + 1); } __x"));
        var eqViewHoldEstablished = false;
        for (var attempt = 0; attempt < 40 && !eqViewHoldEstablished; attempt++)
        {
            var probe = Task.Run(() => eqView.Evaluate("1"));
            eqViewHoldEstablished = !probe.Wait(TimeSpan.FromMilliseconds(150));
        }
        Check(eqViewHoldEstablished, "121: the busy evaluation takes the engine gate (a trivial evaluation stops returning)");
        var eqProofPaint = Task.Run(() => RenderEq(null));
        Check(!eqProofPaint.Wait(TimeSpan.FromMilliseconds(600)),
            "121: the gate is verifiably held before the snapshot renders (a gated paint blocks behind the busy evaluation)");
        BrowserPageView.SnapshotPaintEnabled = true;
        var eqSnapWatch = System.Diagnostics.Stopwatch.StartNew();
        using var eqSnapshot = RenderEq(null);
        var eqCull = new SkiaSharp.SKRect(0, 2400, 800, 2700);
        using var eqSnapshotCulled = RenderEq(eqCull);
        eqSnapWatch.Stop();
        Check(eqSnapWatch.ElapsedMilliseconds < 4000,
            $"121: the snapshot renders complete while the gate is still held ({eqSnapWatch.ElapsedMilliseconds}ms), so they cannot have waited for the gate");
        Check(SameBitmap(eqOrdinary, eqSnapshot),
            "121: the snapshot paint renders the committed effects plan identically to the gated paint");
        await eqHold;
        using var eqProofBitmap = await eqProofPaint;
        Check(SameBitmap(eqOrdinary, eqProofBitmap),
            "121: the gated paint blocked by the hold recovers with identical pixels once the gate releases");
        using var eqIndexed = RenderEq(eqCull);
        Check(SameRegion(eqOrdinary, eqIndexed, 2400, 2700),
            "121: the culled paint (band index when enabled) renders effects identically inside the cull region");
        Check(SameRegion(eqOrdinary, eqSnapshotCulled, 2400, 2700),
            "121: the snapshot + culled paint renders effects identically inside the cull region");
        }
        finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot121; }
    }
    // Below-threshold equivalence (tranche 2, Part A): a page far
    // under the band-index fragment threshold commits an effects
    // plan but no index in EVERY regime, and its snapshot paint
    // must still match the gated paint - including a drop-shadow
    // that lands outside its fragment's border box, which the
    // culled paint must conservatively retain.
    {
        var savedSnapshot121b = BrowserPageView.SnapshotPaintEnabled;
        try
        {
        using var smView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await smView.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<style>body{background:#ffffff} .b{filter:blur(3px)} .d{filter:drop-shadow(30px 10px 0 #00cc00)}</style>" +
            "<div style=\"background:#336699;width:200px;height:60px\"></div>" +
            "<div class=\"b\" style=\"background:#cc0000;width:200px;height:60px\"></div>" +
            "<div class=\"d\" style=\"background:#0000cc;width:100px;height:60px\"></div><p>small effects page</p>"));
        await smView.RunScriptsAsync();
        var smLayout = smView.Relayout(800, 600)!;
        var smCapture = smView.LayoutCaptureSnapshot;
        Check(smLayout.Fragments.Count < 1000 && smCapture is { } smCapFx && smCapFx.Committed.Effects is not null,
            $"121: the below-threshold page commits an effects plan ({smLayout.Fragments.Count} fragments)");
        Check(smCapture is { } smCapIx && smCapIx.Committed.FragmentIndex is null,
            "121: the below-threshold page commits no band index (threshold not met, in either regime)");
        var smHeight = (int)Math.Ceiling(smLayout.ContentHeight) + 20;
        SkiaSharp.SKBitmap RenderSm(SkiaSharp.SKRect? cull)
        {
            using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, smHeight));
            smView.Paint(surface.Canvas, 800, cull);
            using var img = surface.Snapshot();
            return SkiaSharp.SKBitmap.FromImage(img);
        }
        bool SameSm(SkiaSharp.SKBitmap a, SkiaSharp.SKBitmap b) =>
            a.Width == b.Width && a.Height == b.Height && a.Bytes.SequenceEqual(b.Bytes);
        using var smOrdinary = RenderSm(null);
        BrowserPageView.SnapshotPaintEnabled = false;
        var smHold = Task.Run(() => smView.Evaluate("var __e = Date.now() + 4000; var __x = 0; while (Date.now() < __e) { __x += Math.sqrt(__x + 1); } __x"));
        var smViewHoldEstablished = false;
        for (var attempt = 0; attempt < 40 && !smViewHoldEstablished; attempt++)
        {
            var probe = Task.Run(() => smView.Evaluate("1"));
            smViewHoldEstablished = !probe.Wait(TimeSpan.FromMilliseconds(150));
        }
        Check(smViewHoldEstablished, "121: the busy evaluation takes the engine gate (a trivial evaluation stops returning)");
        var smProof = Task.Run(() => RenderSm(null));
        Check(!smProof.Wait(TimeSpan.FromMilliseconds(600)),
            "121: the gate is verifiably held before the below-threshold snapshot render (a gated paint blocks)");
        BrowserPageView.SnapshotPaintEnabled = true;
        using var smSnapshot = RenderSm(null);
        var smCull = new SkiaSharp.SKRect(0, 125, 800, 195);
        using var smSnapshotCulled = RenderSm(smCull);
        Check(SameSm(smOrdinary, smSnapshot),
            "121: the below-threshold snapshot paint renders the effects plan identically to the gated paint");
        await smHold;
        using var smProofBitmap = await smProof;
        Check(SameSm(smOrdinary, smProofBitmap),
            "121: the below-threshold gated paint blocked by the hold recovers with identical pixels");
        var smShadowOrd = smOrdinary.GetPixel(120, 150);
        var smShadowSnap = smSnapshotCulled.GetPixel(120, 150);
        Check(smShadowOrd.Green > 180 && smShadowOrd.Red < 80 && smShadowOrd.Blue < 80,
            $"121: the drop-shadow paints beyond the border box in the gated paint (pixel {smShadowOrd})");
        Check(smShadowSnap.Green > 180 && smShadowSnap.Red < 80 && smShadowSnap.Blue < 80,
            $"121: the drop-shadow beyond the border box survives the culled snapshot paint (pixel {smShadowSnap})");
        }
        finally { BrowserPageView.SnapshotPaintEnabled = savedSnapshot121b; }
    }
    Console.WriteLine("Browser visual-effects checks passed");
}
else Console.WriteLine("121: skipped (no Lexbor/JSC)");
    }

    // 266: Constructable stylesheets (Stage 3 CSSOM lane, queue 8.1, first
    internal static async Task Section266()
    {
// 266: Constructable stylesheets (Stage 3 CSSOM lane, queue 8.1, first
// verifiable section). ED CSSOM-1 sections 6.1 (the constructor and the
// create-a-constructed-CSSStyleSheet steps), 6.1.1 (the StyleSheet base)
// and 6.1.2 (replace/replaceSync and the constructed sheet's cssRules
// visibility). Expected values come from the ED text; where the ED
// leaves serialization to measurement, from Chrome for Testing 158 on
// this rig (the block record names the probes). Out of scope here:
// insertRule/deleteRule (8.6), the deprecated rules/addRule/removeRule
// members, adoptedStyleSheets (8.2) and cascade application (fenced, so
// no layout or paint is touched by this section).
if (JavaScriptCoreEngine.IsAvailable)
{
    using var view266 = new BrowserPageView(new BrowserSession(new FakeParser(), fetcher), fetcher);
    await view266.LoadBytesAsync(Encoding.UTF8.GetBytes("text:constructable"));
    await view266.RunScriptsAsync();
    string S266(string s) => view266.Evaluate(s) as string ?? "";
    bool B266(string s) => S266(s) == "yes";
    async Task<bool> WaitFor266(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return true;
            await Task.Delay(10);
        }
        return condition();
    }
    Check(B266("(function(){ return (typeof CSSStyleSheet === 'function' && typeof StyleSheet === 'function' && typeof CSSRule === 'function' && typeof CSSRuleList === 'function' && typeof MediaList === 'function') ? 'yes' : 'no'; })()"),
        "266: the constructable-stylesheet interfaces exist as globals (ED 6.1/6.1.1/6.1.2/6.4.1/4.4)");
    Check(B266("CSSStyleSheet.length === 0 ? 'yes' : 'no'"),
        "266: the CSSStyleSheet constructor takes no required arguments");
    Check(B266("(function(){ var names = ['StyleSheet','CSSRule','CSSRuleList','MediaList','CSSStyleRule','CSSMediaRule','CSSSupportsRule','CSSFontFaceRule','CSSPageRule','CSSKeyframesRule','CSSKeyframeRule','CSSNamespaceRule']; for (var k = 0; k < names.length; k++) { try { new window[names[k]](); return 'no'; } catch (e) { if (!(e instanceof TypeError)) return 'no'; } } return 'yes'; })()"),
        "266: the non-constructible stylesheet interfaces throw TypeError when constructed");
    Check(B266("(function(){ var s = new CSSStyleSheet(); return (Object.getPrototypeOf(CSSStyleSheet.prototype) === StyleSheet.prototype && Object.getPrototypeOf(s) === CSSStyleSheet.prototype && Object.getPrototypeOf(s.cssRules) === CSSRuleList.prototype && Object.getPrototypeOf(s.media) === MediaList.prototype && CSSStyleSheet.prototype.constructor === CSSStyleSheet) ? 'yes' : 'no'; })()"),
        "266: the prototype chain is StyleSheet -> CSSStyleSheet with identical list and media prototypes");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('div{color:red}'); var r = s.cssRules[0]; return ((s instanceof CSSStyleSheet) && (s instanceof StyleSheet) && (r instanceof CSSRule) && (r instanceof CSSStyleRule) && !(r instanceof CSSMediaRule) && (s.cssRules instanceof CSSRuleList) && (s.media instanceof MediaList)) ? 'yes' : 'no'; })()"),
        "266: sheets, rules, lists and media resolve through their interfaces");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('div{color:red}'); return (Object.prototype.toString.call(s) === '[object CSSStyleSheet]' && Object.prototype.toString.call(s.cssRules[0]) === '[object CSSStyleRule]' && Object.prototype.toString.call(s.cssRules) === '[object CSSRuleList]' && Object.prototype.toString.call(s.media) === '[object MediaList]') ? 'yes' : 'no'; })()"),
        "266: the wrappers carry their interface tags");
    Check(B266("(function(){ return (CSSRule.STYLE_RULE === 1 && CSSRule.CHARSET_RULE === 2 && CSSRule.IMPORT_RULE === 3 && CSSRule.MEDIA_RULE === 4 && CSSRule.FONT_FACE_RULE === 5 && CSSRule.PAGE_RULE === 6 && CSSRule.MARGIN_RULE === 9 && CSSRule.NAMESPACE_RULE === 10 && CSSRule.prototype.STYLE_RULE === 1 && CSSRule.prototype.NAMESPACE_RULE === 10) ? 'yes' : 'no'; })()"),
        "266: the historical CSSRule type constants sit on the constructor and the prototype (ED 6.4.2)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); return (s.type === 'text/css' && s.href === document.URL && s.title === null && s.ownerNode === null && s.parentStyleSheet === null && s.ownerRule === null && (s.media instanceof MediaList) && s.media.mediaText === '' && s.media.length === 0 && s.disabled === false && s.cssRules.length === 0) ? 'yes' : 'no'; })()"),
        "266: a fresh sheet carries the constructed defaults (ED 6.1/6.1.1: text/css, document-URL href, null title/owner/parent, empty media, unset disabled)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); return (s.cssRules === s.cssRules && s.media === s.media) ? 'yes' : 'no'; })()"),
        "266: cssRules and media are SameObject across reads (ED 6.1.1/6.1.2)");
    Check(B266("(function(){ var s = new CSSStyleSheet(null); return (s.type === 'text/css' && s.media.mediaText === '' && s.disabled === false && s.cssRules.length === 0) ? 'yes' : 'no'; })()"),
        "266: a null init dictionary builds the defaults");
    Check(B266("(function(){ var vals = [5, 'x', true]; for (var k = 0; k < vals.length; k++) { try { new CSSStyleSheet(vals[k]); return 'no'; } catch (e) { if (!(e instanceof TypeError)) return 'no'; } } return 'yes'; })()"),
        "266: a non-dictionary init value throws TypeError");
    Check(B266("(function(){ try { CSSStyleSheet(); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "266: calling the constructor without new throws TypeError");
    Check(B266("(function(){ var s = new CSSStyleSheet({ disabled: true }); var was = s.disabled === true; s.disabled = false; return (was && s.disabled === false) ? 'yes' : 'no'; })()"),
        "266: the disabled init flag sets the flag and the attribute writes through (ED 6.1/6.1.1)");
    Check(B266("(function(){ var s = new CSSStyleSheet({ media: 'screen and (min-width: 1px)' }); return (s.media.mediaText === 'screen and (min-width: 1px)' && s.media.length === 1 && s.media.item(0) === 'screen and (min-width: 1px)' && s.media[0] === 'screen and (min-width: 1px)') ? 'yes' : 'no'; })()"),
        "266: a string media init builds the MediaList query (ED 6.1: create a MediaList object)");
    Check(B266("(function(){ var s = new CSSStyleSheet({ media: 'screen, print' }); return (s.media.length === 2 && s.media.item(0) === 'screen' && s.media.item(1) === 'print' && s.media[1] === 'print') ? 'yes' : 'no'; })()"),
        "266: a comma media init parses to two queries");
    Check(B266("(function(){ var a = new CSSStyleSheet({ media: 'screen' }); var b = new CSSStyleSheet({ media: a.media }); return (b.media.mediaText === 'screen' && b.media !== a.media) ? 'yes' : 'no'; })()"),
        "266: a MediaList media init copies the queries onto a new list (ED 6.1: serialize, then create)");
    Check(B266("(function(){ var s = new CSSStyleSheet({ media: '!!!' }); return (s.media.mediaText === 'not all' && s.media.length === 1) ? 'yes' : 'no'; })()"),
        "266: an unparseable media query normalizes to not all");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.media = 'print'; var a = (s.media.mediaText === 'print' && s.media.length === 1); s.media.mediaText = 'screen'; return (a && s.media.mediaText === 'screen') ? 'yes' : 'no'; })()"),
        "266: sheet.media assignment forwards to mediaText and mediaText writes reparse (ED 6.1.1 PutForwards, 4.4)");
    Check(B266("(function(){ var s = new CSSStyleSheet({ baseURL: 'https://example.com/a/' }); var t = new CSSStyleSheet({ baseURL: '::::' }); var n = new CSSStyleSheet({ baseURL: null }); return (s.type === 'text/css' && t.cssRules.length === 0 && n.href === document.URL) ? 'yes' : 'no'; })()"),
        "266: the baseURL init stores without throwing and leaves the rest of the state alone");
    view266.Evaluate("window.__r266 = 'pending'; window.__s266 = new CSSStyleSheet(); var __p266 = window.__s266.replace('div{color:red}'); window.__isp266 = (__p266 instanceof Promise) ? 'yes' : 'no'; __p266.then(function (v) { window.__r266 = (v === window.__s266) ? 'resolved-self' : 'resolved-other'; }, function (e) { window.__r266 = 'rejected:' + e.name; });");
    Check(S266("window.__isp266") == "yes",
        "266: replace() returns a promise (ED 6.1.2)");
    Check(await WaitFor266(() => S266("window.__r266") == "resolved-self"),
        "266: the replace() promise resolves with the sheet itself (ED 6.1.2)");
    view266.Evaluate("window.__o266 = []; var __s266b = new CSSStyleSheet(); __s266b.replace('div{color:red}').then(function () { window.__o266.push('then'); }); window.__o266.push('sync');");
    Check(await WaitFor266(() => S266("window.__o266.join(',')") == "sync,then"),
        "266: the replace() continuation runs after the synchronous tail (a real promise)");
    view266.Evaluate("window.__e266 = new CSSStyleSheet(); window.__e266.replaceSync('div{color:red}');");
    Check((double?)view266.Evaluate("window.__e266.cssRules.length") == 1 && S266("window.__e266.cssRules[0].cssText") == "div { color: red; }"
        && (double?)view266.Evaluate("window.__e266.cssRules[0].type") == 1,
        "266: replaceSync() installs one style rule, typed 1 with its serialization");
    Check(B266("(function(){ var r = window.__e266.cssRules[0]; return ((r.parentStyleSheet === window.__e266) && r.parentRule === null && window.__e266.cssRules.item(0) === r && window.__e266.cssRules.item(99) === null && window.__e266.cssRules[99] === undefined) ? 'yes' : 'no'; })()"),
        "266: the rule links its sheet, item() pins identity, and misses read null/undefined (ED 6.4.1/6.4.2)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@import url(x.css); div{color:red}'); return (s.cssRules.length === 1 && s.cssRules[0].cssText === 'div { color: red; }') ? 'yes' : 'no'; })()"),
        "266: replaceSync() strips @import rules from the installed list (ED 6.1.2)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('div{color:red}span{background:blue}'); return (s.cssRules.length === 2 && s.cssRules[0].cssText === 'div { color: red; }' && s.cssRules[1].cssText === 'span { background: blue; }') ? 'yes' : 'no'; })()"),
        "266: replaceSync() installs every top-level rule in order");
    Check(B266("(function(){ var s = new CSSStyleSheet(); var ret = s.replaceSync('p{margin:0}'); return (String(ret) === 'undefined' && s.cssRules.length === 1 && s.cssRules[0].cssText === 'p { margin: 0; }') ? 'yes' : 'no'; })()"),
        "266: replaceSync() returns undefined with its effect visible before it returns");
    view266.Evaluate("window.__d266a = 'pending'; window.__d266b = 'pending'; window.__d266 = new CSSStyleSheet(); window.__d266.replace('div{color:red}').then(function () { window.__d266a = 'resolved'; }, function (e) { window.__d266a = 'rejected:' + e.name; }); window.__d266.replace('span{color:blue}').then(function () { window.__d266b = 'resolved'; }, function (e) { window.__d266b = 'rejected:' + e.name; });");
    Check(await WaitFor266(() => S266("window.__d266a") == "resolved" && S266("window.__d266b") == "resolved"),
        "266: back-to-back replace() calls both resolve (the measured order)");
    Check(B266("(function(){ return (window.__d266.cssRules.length === 1 && window.__d266.cssRules[0].cssText === 'span { color: blue; }') ? 'yes' : 'no'; })()"),
        "266: the last back-to-back replace() wins");
    view266.Evaluate("window.__z266 = 'pending'; new CSSStyleSheet().replace().then(function () { window.__z266 = 'resolved'; }, function (e) { window.__z266 = 'rejected:' + e.name; });");
    Check(await WaitFor266(() => S266("window.__z266") == "resolved"),
        "266: replace() with no text resolves (the undefined-text rule parses to nothing)");
    Check(B266("(function(){ try { new CSSStyleSheet().replaceSync(); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "266: replaceSync() with no text throws TypeError");
    view266.Evaluate("window.__u266 = 'pending'; CSSStyleSheet.prototype.replace.call({}).then(function () { window.__u266 = 'resolved'; }, function (e) { window.__u266 = 'rejected:' + e.name; });");
    Check(await WaitFor266(() => S266("window.__u266") == "rejected:NotAllowedError"),
        "266: replace() on a non-sheet rejects with NotAllowedError (ED 6.1.2: the constructed flag is unset)");
    Check(B266("(function(){ try { CSSStyleSheet.prototype.replaceSync.call({}, 'div{color:red}'); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "266: replaceSync() on a non-sheet throws TypeError (the brand, before the ED steps)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('div{color:red}'); s.cssRules[0].cssText = 'zzz'; s.cssRules[0] = null; return (s.cssRules[0].cssText === 'div { color: red; }' && s.cssRules.length === 1) ? 'yes' : 'no'; })()"),
        "266: cssText assignment is a no-op and the read-only list keeps its rule (ED 6.4.1/6.4.2)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@foo { bar: baz }'); var t = new CSSStyleSheet(); t.replaceSync('!!! div{color:red}'); return (s.cssRules.length === 0 && t.cssRules.length === 0) ? 'yes' : 'no'; })()"),
        "266: unknown at-rules and invalid selector text install nothing");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('div{color:red} } span{color:blue}'); var u = new CSSStyleSheet(); u.replaceSync('div{color:red'); var v = new CSSStyleSheet(); v.replaceSync('@charset \"utf-8\"; div{color:red}'); var w = new CSSStyleSheet(); w.replaceSync('/* c */ div{color:red} /* d */'); return (s.cssRules.length === 1 && s.cssRules[0].cssText === 'div { color: red; }' && u.cssRules.length === 1 && v.cssRules.length === 1 && w.cssRules.length === 1 && w.cssRules[0].cssText === 'div { color: red; }') ? 'yes' : 'no'; })()"),
        "266: stray braces, unclosed blocks, charset rules and comments recover per the measured grammar");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@media screen { div{color:red} }'); var m = s.cssRules[0]; return (s.cssRules.length === 1 && m.type === 4 && (m instanceof CSSMediaRule) && m.cssText === '@media screen {\\n  div { color: red; }\\n}' && m.parentRule === null && m.parentStyleSheet === s) ? 'yes' : 'no'; })()"),
        "266: @media installs a typed grouping rule with its nested text (ED 6.1.2 parse, 6.4.2 serialization)");
    Check(S266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@supports (display: grid) { div{color:red} }'); return s.cssRules[0].cssText; })()") == "@supports (display: grid) {\n  div { color: red; }\n}",
        "266: @supports serializes with its nested rule");
    Check(S266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@font-face { font-family: x; src: url(a.woff) }'); return s.cssRules[0].type + '|' + s.cssRules[0].cssText + '|' + s.cssRules[0].constructor.name; })()") == "5|@font-face { font-family: x; src: url(\"a.woff\"); }|CSSFontFaceRule",
        "266: @font-face installs a typed rule with its interface name");
    Check(S266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@keyframes spin { from { opacity: 0 } to { opacity: 1 } }'); return s.cssRules[0].type + '|' + s.cssRules[0].constructor.name + '|' + s.cssRules[0].cssText; })()") == "7|CSSKeyframesRule|@keyframes spin {\n  0% { opacity: 0; }\n  100% { opacity: 1; }\n}",
        "266: @keyframes installs a typed rule with normalized keyframe selectors");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@keyframes spin { from { opacity: 0 } to { opacity: 1 } }'); var k = s.cssRules[0]; return ((k.cssRules instanceof CSSRuleList) && k.cssRules.length === 2 && k.length === 2 && k[0].keyText === '0%' && k[1] === k.cssRules[1]) ? 'yes' : 'no'; })()"),
        "266: keyframe grouping carries the nested list (G2: the slice surface now nests; the lane needs keyframes cssRules)");
    Check(B266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@page { color: red }'); var p = s.cssRules[0]; return (p.type === 6 && (p instanceof CSSPageRule) && p.cssText.indexOf('@page') === 0) ? 'yes' : 'no'; })()"),
        "266: @page installs a typed rule");
    Check(S266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@media !!! { div{color:red} }'); return s.cssRules[0].cssText; })()") == "@media not all {\n  div { color: red; }\n}",
        "266: an unparseable @media prelude normalizes to not all");
    Check(S266("(function(){ var s = new CSSStyleSheet(); s.replaceSync('@namespace url(http://www.w3.org/1999/xhtml); div{color:red}'); return s.cssRules.length + '|' + s.cssRules[0].type + '|' + s.cssRules[0].cssText; })()") == "2|10|@namespace url(\"http://www.w3.org/1999/xhtml\");",
        "266: @namespace survives as a typed rule ahead of the style rule (G2: the URL serializes quoted, per the lane)");
    view266.Evaluate("window.__l266 = new CSSStyleSheet(); window.__list266 = window.__l266.cssRules; window.__l266.replaceSync('div{color:red}');");
    Check(B266("(function(){ return (window.__list266.length === 1 && window.__list266 === window.__l266.cssRules && window.__list266[0].cssText === 'div { color: red; }') ? 'yes' : 'no'; })()"),
        "266: the cssRules list is live: a pre-replace reference sees the installed rules (ED 6.1.2 note)");
    Console.WriteLine("constructable stylesheet checks passed");
}
else Console.WriteLine("266: skipped (no JSC)");

// ---------------------------------------------------------------------
    }

    // 275: adoptedStyleSheets (Stage 3 CSSOM lane, queue 8.2, second
    internal static async Task Section275()
    {
// 275: adoptedStyleSheets (Stage 3 CSSOM lane, queue 8.2, second
// block). The DocumentOrShadowRoot mixin member, ED CSSOM-1 6.2.3
// (the mixin itself is defined by the WHATWG DOM Standard): the
// getter/setter pair as a live ObservableArray (same identity,
// array-shaped, in-place mutation through the per-index checks,
// whole-array replacement atomic), the ED type and error cases
// (TypeError for non-sequences and non-sheets, NotAllowedError for
// non-constructed and cross-document sheets -- the latter two are
// implemented but have no fixture: NCT exposes no non-constructed
// sheet and the harness runs one document per realm, proven in the
// block record with Chrome 158 probes), and cascade application of
// adopted sheets for the document and its shadow roots in array
// order after the document's own sheets (ED CSSOM-1 6.2), with
// setting, replacing, clearing, re-ordering, replace()/replaceSync()
// on adopted sheets, disabled and sheet-level media all restyling
// the document accordingly. Expected values come from the ED text
// and, where the ED leaves observable behaviour to measurement,
// from Chrome for Testing 158 on this rig (probes in the block
// record). Out of scope: native slots (8.3), shadow breadth beyond
// this boundary (8.4), link.sheet (8.5) and the mutation surface
// beyond replace/replaceSync (8.6).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var view275 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view275.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style>#t{color:rgb(1, 1, 1);}#s{color:rgb(2, 2, 2);}</style>" +
        "<div id=\"t\">t</div><span id=\"s\">s</span><div id=\"host\"></div>"));
    await view275.RunScriptsAsync();
    string S275(string s) => view275.Evaluate(s) as string ?? "";
    bool B275(string s) => S275(s) == "yes";
    async Task<bool> WaitFor275(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return true;
            await Task.Delay(10);
        }
        return condition();
    }
    string Col275(string id) => S275("getComputedStyle(document.getElementById('" + id + "')).color");
    view275.Relayout(1280, 1600);
    Check(B275("(function(){ var a = document.adoptedStyleSheets; return (Array.isArray(a) && a.length === 0) ? 'yes' : 'no'; })()"),
        "275: document.adoptedStyleSheets starts as an empty array (ED 6.2.3)");
    Check(B275("(function(){ var a = document.adoptedStyleSheets; return ((a === document.adoptedStyleSheets) && !Object.isFrozen(a)) ? 'yes' : 'no'; })()"),
        "275: the getter returns the same live object on every read (ED ObservableArray; Chrome: identical, not frozen)");
    Check(B275("(function(){ var d = Object.getOwnPropertyDescriptor(Document.prototype, 'adoptedStyleSheets'); return (d && typeof d.get === 'function' && typeof d.set === 'function' && d.enumerable === true && d.configurable === true && ('adoptedStyleSheets' in document) && !document.hasOwnProperty('adoptedStyleSheets')) ? 'yes' : 'no'; })()"),
        "275: the member lives on Document.prototype as an enumerable configurable accessor (ED 6.2.3)");
    Check(B275("(function(){ var s = new CSSStyleSheet(); s.replaceSync('#t{color:rgb(10, 0, 0);}'); var a = document.adoptedStyleSheets; a[0] = s; return (document.adoptedStyleSheets.length === 1 && document.adoptedStyleSheets[0] === s) ? 'yes' : 'no'; })()"),
        "275: indexed set adopts through the live list (ED set-an-indexed-value)");
    view275.Evaluate("document.adoptedStyleSheets = [];");
    Check(B275("(function(){ var s1 = new CSSStyleSheet(); s1.replaceSync('#t{color:rgb(10, 0, 0);}'); var s2 = new CSSStyleSheet(); s2.replaceSync('#t{color:rgb(0, 20, 0);}'); var src = [s1, s2]; document.adoptedStyleSheets = src; src.push(new CSSStyleSheet()); var p = document.adoptedStyleSheets; return (p.length === 2 && p[0] === s1 && p[1] === s2) ? 'yes' : 'no'; })()"),
        "275: whole-array assignment replaces the list with a copy (ED; Chrome: the caller's later push does not adopt)");
    Check(B275("(function(){ var p = document.adoptedStyleSheets; var s = new CSSStyleSheet(); s.replaceSync('#t{color:rgb(10, 0, 0);}'); document.adoptedStyleSheets = [s]; return ((p === document.adoptedStyleSheets) && p.length === 1 && p[0] === s) ? 'yes' : 'no'; })()"),
        "275: the list object stays identical across whole-array sets (Chrome proxy-stable)");
    view275.Evaluate("document.adoptedStyleSheets = [];");
    Check(B275("(function(){ var errs = []; [5, 'x', null, undefined].forEach(function (v) { try { document.adoptedStyleSheets = v; errs.push('no'); } catch (e) { errs.push(e instanceof TypeError ? 'yes' : 'no:' + e.name); } }); return (errs.join(',') === 'yes,yes,yes,yes' && document.adoptedStyleSheets.length === 0) ? 'yes' : 'no'; })()"),
        "275: assigning a non-sequence throws TypeError and adopts nothing (Chrome: 5, 'x', null, undefined)");
    Check(B275("(function(){ try { document.adoptedStyleSheets = [{}]; return 'no'; } catch (e) { return (e instanceof TypeError && String(e.message).indexOf(\"Failed to convert value to 'CSSStyleSheet'\") >= 0 && document.adoptedStyleSheets.length === 0) ? 'yes' : 'no'; } })()"),
        "275: a non-sheet element throws TypeError with the conversion message (Chrome)");
    Check(B275("(function(){ var s = new CSSStyleSheet(); s.replaceSync('#t{color:rgb(10, 0, 0);}'); document.adoptedStyleSheets = [s]; try { document.adoptedStyleSheets = [s, {}]; return 'no'; } catch (e) { var a = document.adoptedStyleSheets; return ((e instanceof TypeError) && a.length === 1 && a[0] === s) ? 'yes' : 'no'; } })()"),
        "275: a failed whole-array set is atomic: the previous list survives (WebIDL replace)");
    Check(B275("(function(){ document.adoptedStyleSheets = []; var s = new CSSStyleSheet(); s.replaceSync('#t{color:rgb(10, 0, 0);}'); var a = document.adoptedStyleSheets; var outOfRange = (function(){ a[5] = s; return a.length === 0; })(); var ext = (function(){ a.length = 3; return a.length === 0; })(); var idx = (function(){ a[0] = s; return a.length === 1 && a[0] === s; })(); try { a[0] = {}; return 'no'; } catch (e) { if (!(e instanceof TypeError)) return 'no'; } try { a.push({}); return 'no'; } catch (e) { if (!(e instanceof TypeError)) return 'no'; } document.adoptedStyleSheets = []; return (outOfRange && ext && idx) ? 'yes' : 'no'; })()"),
        "275: out-of-range index writes and length extension are ignored, indexed and method writes validate (Chrome)");
    Check(B275("(function(){ document.adoptedStyleSheets = []; var s = new CSSStyleSheet(); s.replaceSync('#t{color:rgb(10, 0, 0);}'); document.adoptedStyleSheets = [s, s]; return (document.adoptedStyleSheets.length === 2) ? 'yes' : 'no'; })()"),
        "275: the same sheet twice is allowed (Chrome duplicates)");
    Check(B275("(function(){ document.adoptedStyleSheets = []; var s = new CSSStyleSheet(); s.replaceSync('#t{color:rgb(10, 0, 0);}'); document.adoptedStyleSheets = Object.freeze([s]); var a = document.adoptedStyleSheets; document.adoptedStyleSheets = document.adoptedStyleSheets; return (a.length === 1 && a[0] === s) ? 'yes' : 'no'; })()"),
        "275: a frozen array assigns and self-assignment preserves (Chrome reads convert)");
    Check(B275("(function(){ try { Object.getOwnPropertyDescriptor(Document.prototype, 'adoptedStyleSheets').get.call({}); return 'no'; } catch (e) { return ((e instanceof TypeError) && e.message === 'Illegal invocation') ? 'yes' : 'no'; } })()"),
        "275: the getter rejects foreign receivers with Illegal invocation TypeError");
    Check(B275("(function(){ return (document.createElement('template').content.adoptedStyleSheets === undefined) ? 'yes' : 'no'; })()"),
        "275: plain fragments carry no adoptedStyleSheets (the mixin is DocumentOrShadowRoot only)");
    view275.Evaluate("document.adoptedStyleSheets = [];");
    Check(B275("(function(){ var h = document.getElementById('host'); var sh = h.attachShadow({ mode: 'open' }); sh.innerHTML = '<span id=\"ss\">x</span><style>span{color:rgb(5, 5, 5);}</style>'; var d = Object.getOwnPropertyDescriptor(ShadowRoot.prototype, 'adoptedStyleSheets'); var ss = new CSSStyleSheet(); ss.replaceSync('span{color:rgb(0, 60, 0);}'); sh.adoptedStyleSheets = [ss]; return ((sh.adoptedStyleSheets.length === 1) && (document.adoptedStyleSheets.length === 0) && d && (typeof d.get === 'function') && (typeof d.set === 'function')) ? 'yes' : 'no'; })()"),
        "275: shadow roots carry their own adopted list, independent of the document's (ED 6.2/6.2.3)");
    view275.Evaluate("document.adoptedStyleSheets = []; document.getElementById('host').shadowRoot.adoptedStyleSheets = [];");
    view275.Evaluate("window.__a275 = new CSSStyleSheet(); window.__a275.replaceSync('#t{color:rgb(10, 0, 0);}'); document.adoptedStyleSheets = [window.__a275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(10, 0, 0)",
        "275: an adopted sheet joins the document cascade after the document's sheets (ED 6.2; want rgb(10, 0, 0), saw " + Col275("t") + ")");
    view275.Evaluate("window.__b275 = new CSSStyleSheet(); window.__b275.replaceSync('#t{color:rgb(0, 20, 0);}'); document.adoptedStyleSheets = [window.__a275, window.__b275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(0, 20, 0)",
        "275: adopted sheets apply in array order with the later sheet winning (ED 6.2; saw " + Col275("t") + ")");
    view275.Evaluate("document.adoptedStyleSheets = [window.__b275, window.__a275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(10, 0, 0)",
        "275: re-ordering the adopted list re-resolves the cascade (saw " + Col275("t") + ")");
    view275.Evaluate("document.adoptedStyleSheets = [];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(1, 1, 1)",
        "275: clearing restores the document value (saw " + Col275("t") + ")");
    view275.Evaluate("window.__c275 = new CSSStyleSheet(); window.__c275.replaceSync('#t{color:rgb(0, 0, 30);}'); document.adoptedStyleSheets = [window.__c275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(0, 0, 30)",
        "275: adoption before the first join still applies (saw " + Col275("t") + ")");
    view275.Evaluate("window.__c275.replaceSync('#t{color:rgb(9, 9, 9);}');");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(9, 9, 9)",
        "275: replaceSync() on an adopted sheet takes effect in the rendered cascade (saw " + Col275("t") + ")");
    view275.Evaluate("window.__r275 = 'pending'; window.__c275.replace('#t{color:rgb(0, 0, 40);}').then(function (v) { window.__r275 = (v === window.__c275) ? 'resolved-self' : 'resolved-other'; }, function (e) { window.__r275 = 'rejected:' + e.name; });");
    Check(await WaitFor275(() => S275("window.__r275") == "resolved-self"),
        "275: replace() on an adopted sheet resolves with the sheet itself (ED 6.1.2)");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(0, 0, 40)",
        "275: replace() on an adopted sheet takes effect in the rendered cascade (saw " + Col275("t") + ")");
    view275.Evaluate("window.__c275.disabled = true;");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(1, 1, 1)",
        "275: disabling an adopted sheet removes it from the cascade (saw " + Col275("t") + ")");
    view275.Evaluate("window.__c275.disabled = false;");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(0, 0, 40)",
        "275: re-enabling restores the adopted value (saw " + Col275("t") + ")");
    view275.Evaluate("document.adoptedStyleSheets = []; window.__m275 = new CSSStyleSheet({ media: '(min-width: 99999px)' }); window.__m275.replaceSync('#t{color:rgb(30, 0, 0);}'); document.adoptedStyleSheets = [window.__m275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(1, 1, 1)",
        "275: a media-mismatched adopted sheet stays out of the cascade (saw " + Col275("t") + ")");
    view275.Evaluate("window.__m275.media.mediaText = 'all';");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(30, 0, 0)",
        "275: a media change on an adopted sheet re-enters the cascade (saw " + Col275("t") + ")");
    view275.Evaluate("document.adoptedStyleSheets = []; window.__g275 = new CSSStyleSheet(); window.__g275.replaceSync('@media (min-width: 99999px) { #t { color: rgb(40, 0, 0); } }'); document.adoptedStyleSheets = [window.__g275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(1, 1, 1)",
        "275: a gated @media rule inside an adopted sheet stays out (conversion preserves grouping; saw " + Col275("t") + ")");
    view275.Evaluate("window.__g275.replaceSync('@media screen { #t { color: rgb(0, 0, 50); } }');");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(0, 0, 50)",
        "275: a matching @media rule inside an adopted sheet applies (saw " + Col275("t") + ")");
    view275.Evaluate("document.adoptedStyleSheets = []; window.__d275 = new CSSStyleSheet(); window.__d275.replaceSync('#t{color:rgb(10, 0, 0);}'); document.adoptedStyleSheets = [window.__d275];");
    view275.Relayout(1280, 1600);
    Check(Col275("t") == "rgb(10, 0, 0)" && Col275("s") == "rgb(2, 2, 2)" && S275("getComputedStyle(document.getElementById('host').shadowRoot.querySelector('#ss')).color") == "rgb(5, 5, 5)",
        "275: adopted document sheets restyle only the document tree: the shadow span keeps its style-element value (t=" + Col275("t") + " s=" + Col275("s") + ")");
    view275.Evaluate("window.__s275 = new CSSStyleSheet(); window.__s275.replaceSync('span{color:rgb(0, 60, 0);}'); document.getElementById('host').shadowRoot.adoptedStyleSheets = [window.__s275];");
    view275.Relayout(1280, 1600);
    Check(S275("getComputedStyle(document.getElementById('host').shadowRoot.querySelector('#ss')).color") == "rgb(0, 60, 0)" && Col275("t") == "rgb(10, 0, 0)",
        "275: a shadow adopted sheet beats the shadow style elements while the document value stands (ED 6.2 ordering)");
    Console.WriteLine("adopted stylesheet checks passed");
}
else Console.WriteLine("275: skipped (no Lexbor/JSC)");
    }

    // Section 293 (CSS property long tail, browser side): parse via stylesheet
    internal static async Task Section293()
    {
// Section 293 (CSS property long tail, browser side): parse via stylesheet
// into computed style and back through getComputedStyle. The generated loop
// round-trips every property whose storage form is the carried string; the
// hand pins cover the representative subset (canonical spec examples,
// shorthands, inheritance, initials and invalid values).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var tailRows284 = new (string Id, string Prop, string Initial)[]
    {
        ("s0", "anchor-name", "none"),
        ("s1", "anchor-scope", "none"),
        ("s2", "anchor-default", ""),
        ("s3", "inset-area", "none"),
        ("s4", "position-area", "none"),
        ("s5", "position-try", ""),
        ("s6", "position-try-fallbacks", "none"),
        ("s7", "position-try-order", ""),
        ("s8", "position-fallback", "none"),
        ("s9", "position-fallback-bounds", ""),
        ("s10", "position-try-options", ""),
        ("s11", "display-box", ""),
        ("s12", "display-visibility", ""),
        ("s13", "display-extras", ""),
        ("s14", "display-inside", ""),
        ("s15", "display-list", ""),
        ("s16", "display-outside", ""),
        ("s17", "contain-intrinsic-size", ""),
        ("s18", "frame-sizing", ""),
        ("s19", "min-size", ""),
        ("s20", "max-size", ""),
        ("s21", "color-scheme", "normal"),
        ("s22", "dynamic-range-limit", ""),
        ("s23", "container", "none"),
        ("s24", "container-name", "none"),
        ("s25", "zoom", "normal"),
        ("s26", "font-feature-settings", "normal"),
        ("s27", "font-size-adjust", "none"),
        ("s28", "vertical-position", ""),
        ("s29", "font-max-size", ""),
        ("s30", "font-min-size", ""),
        ("s31", "font-presentation", ""),
        ("s32", "font-variant-alternates", "normal"),
        ("s33", "font-variation-settings", "normal"),
        ("s34", "counter-increment", "none"),
        ("s35", "counter-reset", "none"),
        ("s36", "counter-set", "none"),
        ("s37", "clip", "auto"),
        ("s38", "quotes", ""),
        ("s39", "column-rule-break", ""),
        ("s40", "column-rule-inset", ""),
        ("s41", "column-rule-inset-cap", ""),
        ("s42", "column-rule-inset-cap-end", ""),
        ("s43", "column-rule-inset-cap-start", ""),
        ("s44", "column-rule-inset-end", ""),
        ("s45", "column-rule-inset-junction", ""),
        ("s46", "column-rule-inset-junction-end", ""),
        ("s47", "column-rule-inset-junction-start", ""),
        ("s48", "column-rule-inset-start", ""),
        ("s49", "column-rule-visibility-items", ""),
        ("s50", "row-rule", ""),
        ("s51", "row-rule-break", ""),
        ("s52", "row-rule-inset", ""),
        ("s53", "row-rule-inset-cap", ""),
        ("s54", "row-rule-inset-cap-end", ""),
        ("s55", "row-rule-inset-cap-start", ""),
        ("s56", "row-rule-inset-end", ""),
        ("s57", "row-rule-inset-junction", ""),
        ("s58", "row-rule-inset-junction-end", ""),
        ("s59", "row-rule-inset-junction-start", ""),
        ("s60", "row-rule-inset-start", ""),
        ("s61", "row-rule-visibility-items", ""),
        ("s62", "rule", ""),
        ("s63", "rule-break", ""),
        ("s64", "rule-inset", ""),
        ("s65", "rule-inset-cap", ""),
        ("s66", "rule-inset-end", ""),
        ("s67", "rule-inset-junction", ""),
        ("s68", "rule-inset-start", ""),
        ("s69", "rule-overlap", ""),
        ("s70", "rule-visibility-items", ""),
        ("s71", "rule-edge-inset", ""),
        ("s72", "rule-interior-inset", ""),
        ("s73", "rule-outset", ""),
        ("s74", "rule-paint-order", ""),
        ("s75", "column-rule-edge-inset", ""),
        ("s76", "column-rule-edge-inset-end", ""),
        ("s77", "column-rule-edge-inset-start", ""),
        ("s78", "column-rule-interior-inset", ""),
        ("s79", "column-rule-interior-inset-end", ""),
        ("s80", "column-rule-interior-inset-start", ""),
        ("s81", "column-rule-outset", ""),
        ("s82", "row-rule-edge-inset", ""),
        ("s83", "row-rule-edge-inset-end", ""),
        ("s84", "row-rule-edge-inset-start", ""),
        ("s85", "row-rule-interior-inset", ""),
        ("s86", "row-rule-interior-inset-end", ""),
        ("s87", "row-rule-interior-inset-start", ""),
        ("s88", "row-rule-outset", ""),
        ("s89", "column-rule", ""),
        ("s90", "bookmark-label", "content"),
        ("s91", "string-set", "none"),
        ("s92", "footnote-display", ""),
        ("s93", "footnote-policy", ""),
        ("s94", "running", "none"),
        ("s95", "grid", ""),
        ("s96", "grid-auto-columns", "auto"),
        ("s97", "grid-auto-position", ""),
        ("s98", "grid-auto-rows", "auto"),
        ("s99", "grid-column-end", "auto"),
        ("s100", "grid-column-start", "auto"),
        ("s101", "grid-gap", ""),
        ("s102", "grid-row-end", "auto"),
        ("s103", "grid-row-start", "auto"),
        ("s104", "grid-template-areas", "none"),
        ("s105", "fit-tolerance", ""),
        ("s106", "flow-tolerance", ""),
        ("s107", "item-cross", ""),
        ("s108", "item-direction", ""),
        ("s109", "item-flow", ""),
        ("s110", "item-pack", ""),
        ("s111", "item-slack", ""),
        ("s112", "item-tolerance", ""),
        ("s113", "item-track", ""),
        ("s114", "item-wrap", ""),
        ("s115", "masonry", ""),
        ("s116", "masonry-auto-tracks", ""),
        ("s117", "masonry-direction", ""),
        ("s118", "masonry-fill", ""),
        ("s119", "masonry-flow", ""),
        ("s120", "masonry-slack", ""),
        ("s121", "masonry-template-areas", ""),
        ("s122", "masonry-template-tracks", ""),
        ("s123", "image-orientation", "from-image"),
        ("s124", "object-position", "50% 50%"),
        ("s125", "image-resolution", "from-image"),
        ("s126", "initial-letter-wrap", "none"),
        ("s127", "initial-letters", ""),
        ("s128", "initial-letters-align", ""),
        ("s129", "initial-letters-wrap", ""),
        ("s130", "inline-sizing", ""),
        ("s131", "leading-trim", ""),
        ("s132", "leading-trim-over", ""),
        ("s133", "leading-trim-under", ""),
        ("s134", "line-fit-edge", ""),
        ("s135", "line-sizing", ""),
        ("s136", "text-box", "normal"),
        ("s137", "text-box-edge", ""),
        ("s138", "text-edge", ""),
        ("s139", "box-snap", ""),
        ("s140", "line-grid", ""),
        ("s141", "line-snap", ""),
        ("s142", "link-parameters", ""),
        ("s143", "background-image-transform", ""),
        ("s144", "border-image-transform", ""),
        ("s145", "mask", ""),
        ("s146", "mask-border", ""),
        ("s147", "mask-border-outset", "0"),
        ("s148", "mask-border-slice", ""),
        ("s149", "mask-border-source", "none"),
        ("s150", "mask-border-width", "auto"),
        ("s151", "mask-box", ""),
        ("s152", "mask-box-image", ""),
        ("s153", "mask-box-image-outset", ""),
        ("s154", "mask-box-image-repeat", ""),
        ("s155", "mask-box-image-slice", ""),
        ("s156", "mask-box-image-source", ""),
        ("s157", "mask-box-image-width", ""),
        ("s158", "mask-box-outset", ""),
        ("s159", "mask-box-repeat", ""),
        ("s160", "mask-box-slice", ""),
        ("s161", "mask-box-source", ""),
        ("s162", "mask-box-width", ""),
        ("s163", "mask-source-type", "auto"),
        ("s164", "column-wrap", ""),
        ("s165", "block-overflow", "clip"),
        ("s166", "text-overflow", "clip"),
        ("s167", "block-ellipsis", "clip"),
        ("s168", "continue", "auto"),
        ("s169", "line-clamp", ""),
        ("s170", "overscroll-behavior", ""),
        ("s171", "float-defer", ""),
        ("s172", "float-offset", ""),
        ("s173", "float-reference", ""),
        ("s174", "page", "auto"),
        ("s175", "flow-from", "none"),
        ("s176", "flow-into", "none"),
        ("s177", "block-step", ""),
        ("s178", "block-step-align", ""),
        ("s179", "block-step-insert", ""),
        ("s180", "block-step-round", ""),
        ("s181", "block-step-size", ""),
        ("s182", "border-boundary", ""),
        ("s183", "polar-anchor", ""),
        ("s184", "polar-angle", ""),
        ("s185", "polar-distance", ""),
        ("s186", "polar-origin", ""),
        ("s187", "shape-inside", "auto"),
        ("s188", "scrollbar-color", "auto"),
        ("s189", "spatial-navigation-action", ""),
        ("s190", "spatial-navigation-contain", ""),
        ("s191", "spatial-navigation-function", ""),
        ("s192", "text-emphasis", ""),
        ("s193", "text-shadow", "none"),
        ("s194", "hanging-punctuation", "none"),
        ("s195", "tab-size", "8"),
        ("s196", "line-padding", ""),
        ("s197", "text-autospace", ""),
        ("s198", "text-autospace-size", ""),
        ("s199", "text-spacing", ""),
        ("s200", "text-spacing-trim", ""),
        ("s201", "word-boundary-detection", ""),
        ("s202", "word-boundary-expansion", ""),
        ("s203", "word-space-transform", ""),
        ("s204", "clear-after", ""),
        ("s205", "float-displace", ""),
        ("s206", "indent-edge-reset", ""),
        ("s207", "perspective-origin", "50% 50%"),
        ("s208", "offset", ""),
        ("s209", "offset-anchor", "auto"),
        ("s210", "offset-path", "none"),
        ("s211", "offset-position", "auto"),
        ("s212", "motion", ""),
        ("s213", "motion-offset", ""),
        ("s214", "motion-path", ""),
        ("s215", "motion-rotation", ""),
        ("s216", "transition", ""),
        ("s217", "transition-delay", "0s"),
        ("s218", "transition-duration", "0s"),
        ("s219", "transition-property", "all"),
        ("s220", "transition-timing-function", "ease"),
        ("s221", "appearance", "none"),
        ("s222", "caret", "auto"),
        ("s223", "interest-delay", ""),
        ("s224", "interest-delay-end", ""),
        ("s225", "interest-delay-start", ""),
        ("s226", "nav-down", "auto"),
        ("s227", "nav-left", "auto"),
        ("s228", "nav-right", "auto"),
        ("s229", "nav-up", "auto"),
        ("s230", "page-transition-tag", "none"),
        ("s231", "view-transition-name", "none"),
        ("s232", "view-transition-class", "none"),
        ("s233", "view-transition-group", "none"),
        ("s234", "view-transition-scope", ""),
        ("s235", "will-change", "auto"),
        ("s236", "animation", ""),
        ("s237", "animation-delay", ""),
        ("s238", "animation-delay-end", "0s"),
        ("s239", "animation-delay-start", "0s"),
        ("s240", "animation-duration", "0s"),
        ("s241", "animation-name", "none"),
        ("s242", "animation-range", ""),
        ("s243", "animation-range-end", "normal"),
        ("s244", "animation-range-start", "normal"),
        ("s245", "animation-timeline", "auto"),
        ("s246", "animation-timing-function", "ease"),
        ("s247", "background-position-block", "0%"),
        ("s248", "background-position-inline", "0%"),
        ("s249", "background-position-x", "0%"),
        ("s250", "background-position-y", "0%"),
        ("s251", "background-repeat-block", "repeat"),
        ("s252", "background-repeat-inline", "repeat"),
        ("s253", "border-image", ""),
        ("s254", "border-image-outset", "0"),
        ("s255", "border-image-slice", "100%"),
        ("s256", "border-image-source", "none"),
        ("s257", "border-image-width", "1"),
        ("s258", "border-block-clip", ""),
        ("s259", "border-block-end-clip", ""),
        ("s260", "border-block-end-radius", ""),
        ("s261", "border-block-start-clip", ""),
        ("s262", "border-block-start-radius", ""),
        ("s263", "border-bottom-clip", ""),
        ("s264", "border-bottom-radius", ""),
        ("s265", "border-clip", ""),
        ("s266", "border-clip-bottom", ""),
        ("s267", "border-clip-left", ""),
        ("s268", "border-clip-right", ""),
        ("s269", "border-clip-top", ""),
        ("s270", "border-inline-clip", ""),
        ("s271", "border-inline-end-clip", ""),
        ("s272", "border-inline-end-radius", ""),
        ("s273", "border-inline-start-clip", ""),
        ("s274", "border-inline-start-radius", ""),
        ("s275", "border-left-clip", ""),
        ("s276", "border-left-radius", ""),
        ("s277", "border-limit", ""),
        ("s278", "border-right-clip", ""),
        ("s279", "border-right-radius", ""),
        ("s280", "border-shape", ""),
        ("s281", "border-top-clip", ""),
        ("s282", "border-top-radius", ""),
        ("s283", "box-shadow-blur", ""),
        ("s284", "box-shadow-offset", ""),
        ("s285", "box-shadow-spread", ""),
        ("s286", "corner", ""),
        ("s287", "corner-block-end", ""),
        ("s288", "corner-block-end-shape", ""),
        ("s289", "corner-block-start", ""),
        ("s290", "corner-block-start-shape", ""),
        ("s291", "corner-bottom", ""),
        ("s292", "corner-bottom-left", ""),
        ("s293", "corner-bottom-left-shape", ""),
        ("s294", "corner-bottom-right", ""),
        ("s295", "corner-bottom-right-shape", ""),
        ("s296", "corner-bottom-shape", ""),
        ("s297", "corner-end-end", ""),
        ("s298", "corner-end-end-shape", ""),
        ("s299", "corner-end-start", ""),
        ("s300", "corner-end-start-shape", ""),
        ("s301", "corner-inline-end", ""),
        ("s302", "corner-inline-end-shape", ""),
        ("s303", "corner-inline-start", ""),
        ("s304", "corner-inline-start-shape", ""),
        ("s305", "corner-left", ""),
        ("s306", "corner-left-shape", ""),
        ("s307", "corner-right", ""),
        ("s308", "corner-right-shape", ""),
        ("s309", "corner-shape", ""),
        ("s310", "corner-start-end", ""),
        ("s311", "corner-start-end-shape", ""),
        ("s312", "corner-start-start", ""),
        ("s313", "corner-start-start-shape", ""),
        ("s314", "corner-top", ""),
        ("s315", "corner-top-left", ""),
        ("s316", "corner-top-left-shape", ""),
        ("s317", "corner-top-right", ""),
        ("s318", "corner-top-right-shape", ""),
        ("s319", "corner-top-shape", ""),
        ("s320", "backdrop-filter", "none"),
        ("s321", "scroll-margin", ""),
        ("s322", "scroll-margin-block", "0px"),
        ("s323", "scroll-margin-inline", "0px"),
        ("s324", "scroll-padding", ""),
        ("s325", "scroll-padding-block", "auto"),
        ("s326", "scroll-padding-inline", "auto"),
        ("s327", "scroll-snap-margin", "0px"),
        ("s328", "scroll-snap-margin-block", "0px"),
        ("s329", "scroll-snap-margin-block-end", "0px"),
        ("s330", "scroll-snap-margin-block-start", "0px"),
        ("s331", "scroll-snap-margin-bottom", "0px"),
        ("s332", "scroll-snap-margin-inline", "0px"),
        ("s333", "scroll-snap-margin-inline-end", "0px"),
        ("s334", "scroll-snap-margin-inline-start", "0px"),
        ("s335", "scroll-snap-margin-left", "0px"),
        ("s336", "scroll-snap-margin-right", "0px"),
        ("s337", "scroll-snap-margin-top", "0px"),
        ("s338", "scroll-snap-padding", "auto"),
        ("s339", "scroll-snap-padding-block", "auto"),
        ("s340", "scroll-snap-padding-block-end", "auto"),
        ("s341", "scroll-snap-padding-block-start", "auto"),
        ("s342", "scroll-snap-padding-bottom", "auto"),
        ("s343", "scroll-snap-padding-inline", "auto"),
        ("s344", "scroll-snap-padding-inline-end", "auto"),
        ("s345", "scroll-snap-padding-inline-start", "auto"),
        ("s346", "scroll-snap-padding-left", "auto"),
        ("s347", "scroll-snap-padding-right", "auto"),
        ("s348", "scroll-snap-padding-top", "auto"),
        ("s349", "scroll-snap-type", "none"),
        ("s350", "scroll-initial-target", "none"),
        ("s351", "scroll-snap-coordinate", "none"),
        ("s352", "scroll-snap-destination", "0px 0px"),
        ("s353", "scroll-snap-points-x", "none"),
        ("s354", "scroll-snap-points-y", "none"),
        ("s355", "animation-range-center", ""),
        ("s356", "pointer-timeline", "none"),
        ("s357", "pointer-timeline-name", "none"),
        ("s358", "scroll-timeline", ""),
        ("s359", "scroll-timeline-attachment", ""),
        ("s360", "scroll-timeline-name", "none"),
        ("s361", "timeline-scope", "none"),
        ("s362", "view-timeline", ""),
        ("s363", "view-timeline-attachment", "auto"),
        ("s364", "view-timeline-name", "none"),
        ("s365", "animation-trigger", ""),
        ("s366", "event-trigger", ""),
        ("s367", "event-trigger-name", ""),
        ("s368", "event-trigger-source", ""),
        ("s369", "timeline-trigger", ""),
        ("s370", "timeline-trigger-activation-range", ""),
        ("s371", "timeline-trigger-activation-range-end", ""),
        ("s372", "timeline-trigger-activation-range-start", ""),
        ("s373", "timeline-trigger-active-range", ""),
        ("s374", "timeline-trigger-active-range-end", ""),
        ("s375", "timeline-trigger-active-range-start", ""),
        ("s376", "timeline-trigger-name", ""),
        ("s377", "timeline-trigger-range", ""),
        ("s378", "timeline-trigger-source", ""),
        ("s379", "trigger-scope", ""),
    };
    var tailHandCss284 = "#h-inset { inset: 10px 20px } #h-over { overflow: hidden visible } "
        + "#h-gap { gap: 10px 20px } #h-z { z-index: 5 } #h-zbad { z-index: red } "
        + "#h-os { overscroll-behavior: contain } #h-ar { aspect-ratio: 16 / 9 } "
        + "#h-pc { place-content: space-between center } #h-snap { scroll-snap-type: y mandatory } "
        + "#h-tw { text-wrap: balance } #h-fs { font-synthesis: weight style } "
        + "#h-te { text-emphasis: filled red } #h-cont { container: myapp size } "
        + "#h-anim { animation: spin 2s } #h-trans { transition: opacity 1s } "
        + "#h-wc { will-change: transform } #h-thick { text-decoration-thickness: 2px } "
        + "#h-thickbad { text-decoration-thickness: banana } #h-osb { overscroll-behavior-block: contain } "
        + "#h-sm { scroll-margin: 1px 2px } #h-mt { mask-type: alpha } "
        + "#h-pv { position-visibility: anchor-visible } #h-vtn { view-transition-name: foo } "
        + "#par284 { ruby-align: space-between; z-index: 5 }"
        + "#h-ciw { contain-intrinsic-width: none } #h-mis { min-intrinsic-sizing: zero-if-scroll } "
        + "#h-pav { position-visibility: anchor-valid } #h-pan { position-anchor: match-parent } "
        + "#h-sor { slider-orientation: top-to-bottom } #h-fsc { field-sizing: content } "
        + "#h-mbw { mask-border-width: 2px } #h-sit { scroll-initial-target: nearest } "
        + "#par2 { orphans: 5; tab-size: 4; text-decoration-skip-ink: none; accent-color: red; caret-shape: bar; interpolate-size: allow-keywords }";
    var tailPage284 = "<html><head><style>"
        + string.Join("", tailRows284.Select(r => $"#{r.Id} {{{r.Prop}: tail-probe}}"))
        + tailHandCss284 + "</style></head><body>"
        + string.Join("", tailRows284.Select(r => $"<div id=\"{r.Id}\"></div>"))
        + "<div id=\"plain284\"></div><div id=\"par284\"><div id=\"kid284\"></div></div>"
        + "<div id=\"h-inset\"></div><div id=\"h-over\"></div><div id=\"h-gap\"></div>"
        + "<div id=\"h-z\"></div><div id=\"h-zbad\"></div><div id=\"h-os\"></div>"
        + "<div id=\"h-ar\"></div><div id=\"h-pc\"></div><div id=\"h-snap\"></div>"
        + "<div id=\"h-tw\"></div><div id=\"h-fs\"></div><div id=\"h-te\"></div>"
        + "<div id=\"h-cont\"></div><div id=\"h-anim\"></div><div id=\"h-trans\"></div>"
        + "<div id=\"h-wc\"></div><div id=\"h-thick\"></div><div id=\"h-thickbad\"></div>"
        + "<div id=\"h-osb\"></div><div id=\"h-sm\"></div><div id=\"h-mt\"></div>"
        + "<div id=\"h-pv\"></div><div id=\"h-vtn\"></div>"
        + "<div id=\"h-ciw\"></div><div id=\"h-mis\"></div><div id=\"h-pav\"></div>"
        + "<div id=\"h-pan\"></div><div id=\"h-sor\"></div><div id=\"h-fsc\"></div>"
        + "<div id=\"h-mbw\"></div><div id=\"h-sit\"></div>"
        + "<div id=\"par2\"><div id=\"kid2\"></div></div>"
        + "</body></html>";
    var tailFetch284 = new StorageFetcher();
    using var tailView284 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), tailFetch284), tailFetch284, networkGrant);
    await tailView284.LoadBytesAsync(Encoding.UTF8.GetBytes(tailPage284));
    tailView284.Relayout(800, 600);
    string G284(string expr) => tailView284.Evaluate(expr)?.ToString() ?? "";
    string C284(string id, string prop) => G284($"getComputedStyle(document.getElementById('{id}')).getPropertyValue('{prop}')");
    foreach (var (id, prop, initial) in tailRows284)
    {
        Check(C284(id, prop) == "tail-probe", $"293: {prop} round-trips through getComputedStyle");
        Check(C284("plain284", prop) == initial, $"293: {prop} reads its initial when unset");
    }
    Check(C284("h-inset", "top") == "10px" && C284("h-inset", "right") == "20px", "293: inset fans out (top/right read back)");
    Check(C284("h-over", "overflow-x") == "hidden" && C284("h-over", "overflow-y") == "visible", "293: overflow splits into x and y");
    Check(C284("h-gap", "row-gap") == "10px" && C284("h-gap", "column-gap") == "20px", "293: gap splits into row-gap and column-gap");
    Check(C284("h-z", "z-index") == "5" && C284("h-zbad", "z-index") == "auto", "293: z-index stores the integer and drops the keyword-less invalid value to auto");
    Check(C284("h-os", "overscroll-behavior-x") == "contain", "293: overscroll-behavior splits into x and y");
    Check(C284("h-ar", "aspect-ratio") == "16 / 9", "293: aspect-ratio carries the ratio");
    Check(C284("h-pc", "align-content") == "space-between" && C284("h-pc", "justify-content") == "center", "293: place-content classifies block then inline axis");
    Check(C284("kid284", "ruby-align") == "space-between" && C284("kid284", "z-index") == "auto", "293: ruby-align inherits, z-index does not");
    Check(C284("h-snap", "scroll-snap-type") == "y mandatory", "293: scroll-snap-type carries the two-value form");
    Check(C284("h-tw", "text-wrap-mode") == "wrap" && C284("h-tw", "text-wrap-style") == "balance", "293: text-wrap splits mode and style");
    Check(C284("h-fs", "font-synthesis-weight") == "auto" && C284("h-fs", "font-synthesis-small-caps") == "none", "293: font-synthesis turns named longhands on and the rest off");
    Check(C284("h-te", "text-emphasis-style") == "filled" && C284("h-te", "text-emphasis-color") == "red", "293: text-emphasis splits style and color");
    Check(C284("h-cont", "container-name") == "myapp" && C284("h-cont", "container-type") == "size", "293: container splits name and type");
    Check(C284("h-anim", "animation") == "spin 2s" && C284("h-trans", "transition") == "opacity 1s", "293: animation and transition store the shorthand with no expansion");
    Check(C284("h-wc", "will-change") == "transform", "293: will-change carries the value");
    Check(C284("plain284", "z-index") == "auto" && C284("plain284", "ruby-align") == "space-around", "293: unset z-index and ruby-align read their initials");
    Check(C284("h-thick", "text-decoration-thickness") == "2px" && C284("h-thickbad", "text-decoration-thickness") == "auto", "293: text-decoration-thickness validates lengths");
    Check(C284("h-osb", "overscroll-behavior-y") == "contain", "293: overscroll-behavior-block maps to y");
    Check(C284("h-sm", "scroll-margin-top") == "1px" && C284("h-sm", "scroll-margin-right") == "2px", "293: scroll-margin fans out");
    Check(C284("h-mt", "mask-type") == "alpha" && C284("h-pv", "position-visibility") == "anchor-visible" && C284("h-vtn", "view-transition-name") == "foo", "293: tail keywords and names read back");
    Check(C284("plain284", "contain-intrinsic-width") == "none" && C284("plain284", "contain-intrinsic-height") == "none" && C284("plain284", "contain-intrinsic-block-size") == "none" && C284("plain284", "contain-intrinsic-inline-size") == "none", "293: unset contain-intrinsic-* read none (css-sizing-4; Chrome 158)");
    Check(C284("plain284", "min-intrinsic-sizing") == "legacy" && C284("plain284", "field-sizing") == "fixed" && C284("plain284", "mask-border-width") == "auto", "293: unset sizing tail reads spec initials (css-sizing-4, css-forms-1, webref css-masking-1; Chrome 158 for field-sizing)");
    Check(C284("plain284", "position-visibility") == "anchor-visible" && C284("plain284", "scroll-initial-target") == "none" && C284("plain284", "position-anchor") == "normal" && C284("plain284", "slider-orientation") == "auto", "293: unset anchor and snap tail reads spec initials (webref; Chrome 158 where exposed)");
    Check(C284("h-ciw", "contain-intrinsic-width") == "none" && C284("h-mis", "min-intrinsic-sizing") == "zero-if-scroll" && C284("h-fsc", "field-sizing") == "content" && C284("h-mbw", "mask-border-width") == "2px" && C284("h-sit", "scroll-initial-target") == "nearest", "293: corrected tail values validate and read back");
    Check(C284("h-pav", "position-visibility") == "anchor-valid" && C284("h-pan", "position-anchor") == "match-parent" && C284("h-sor", "slider-orientation") == "top-to-bottom", "293: current-spec keyword forms validate and read back");
    Check(C284("kid2", "orphans") == "5" && C284("kid2", "tab-size") == "4" && C284("kid2", "text-decoration-skip-ink") == "none", "293: orphans, tab-size and skip-ink inherit to the child (spec; Chrome 158)");
    Check(C284("kid2", "accent-color") == "red" && C284("kid2", "caret-shape") == "bar" && C284("kid2", "interpolate-size") == "allow-keywords", "293: accent-color, caret-shape and interpolate-size inherit to the child (spec; Chrome 158)");
    Console.WriteLine("Browser property-tail checks passed");
}
else Console.WriteLine("293: skipped (no Lexbor/JSC)");
    }

    // 373: document sheets (G2, the sheet-model tranche). The
    // <style> sheet surface the CSSOM lane measures: a live
    // document-ordered document.styleSheets (StyleSheetList,
    // same object every read), element.sheet identity (same
    // object as the list entry, stable across text edits that
    // reparse underneath), and the nested rule list with its
    // mutation pair on grouping rules. New rule kinds (import,
    // container, layer block/statement, scope, counter-style,
    // font-feature-values with its value maps) serialize in the
    // measured shape; insertRule takes an optional index
    // (a one-argument insert prepends), parses a single rule
    // with EOF tolerance for the missing ';', and rejects the
    // @import-after-style window; appendRule appends exactly
    // one clean keyframe rule and ignores the rest; keyText
    // validates and normalizes numerically; selectorText sets
    // validate and ignore the invalid silently; a dynamic
    // <style> with @import settles load through the host once
    // its imports resolve. Expected values come from the lane
    // files and the rig probes (see the G2 report); the two
    // remaining lane gaps stay out: CSS.supports is absent by
    // contract, and namespace selectors apply in no cascade
    // (the engine parser has no namespace syntax; its gitlink
    // stays pinned this round).
    internal static async Task Section373()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var view373 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view373.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<style id=\"a\">@namespace svg url(http://s);"
        + "@import url(\"data:text/css,\") layer(foo) screen;"
        + "div { color: green; }"
        + "@media screen { p { x: y; } }"
        + "@supports (display: grid) { span { z: w; } }"
        + "@keyframes kf { from { opacity: 0; } }"
        + "@font-face { font-family: f; }"
        + "@page { color: red; }"
        + "@container side (min-width: 1px) { b { q: v; } }"
        + "@layer a, b;"
        + "@layer l1 { i { j: k; } }"
        + "@scope (div) { u { v: w; } }"
        + "@counter-style cs { system: cyclic; }"
        + "@font-feature-values ff { @annotation { x: 1 2; } }</style>"
        + "<div id=\"t\">t</div>"));
    await view373.RunScriptsAsync();
    string S373(string s) => view373.Evaluate(s) as string ?? "";
    bool B373(string s) => S373(s) == "yes";
    async Task<bool> WaitFor373(Func<bool> condition)
    {
        // The 155 shape: drain queued host tasks (the import
        // expansion completion) every poll, so the wait holds
        // in every regime, owner pump or not.
        for (var i = 0; i < 200; i++)
        {
            view373.PumpScriptTasks();
            if (condition()) return true;
            await Task.Delay(10);
        }
        view373.PumpScriptTasks();
        return condition();
    }
    view373.Relayout(1280, 1600);
    Check(S373("document.styleSheets.length + \"\"") == "1",
        "373: document.styleSheets lists the document's style element");
    Check(B373("(function(){ var s = document.styleSheets; return (s instanceof StyleSheetList) && (s === document.styleSheets) && (typeof s.item === 'function') && (s.item(0) === s[0]) ? 'yes' : 'no'; })()"),
        "373: the list is a live StyleSheetList, same object every read, item() matches indexing");
    Check(B373("(function(){ var el = document.getElementById('a'); return (document.styleSheets[0] === el.sheet && el.sheet === el.sheet) ? 'yes' : 'no'; })()"),
        "373: element.sheet is the list entry, stable across reads");
    Check(B373("(function(){ var s = document.createElement('style'); s.textContent = 'div{color:green}'; document.head.appendChild(s); var a = s.sheet; s.textContent = 'p{color:red}'; var r = (a === s.sheet && s.sheet.cssRules.length === 1); s.remove(); return r ? 'yes' : 'no'; })()"),
        "373: the sheet object survives a text edit that reparses underneath");
    Check(S373("(function(){ var s = document.getElementById('a').sheet; var t = []; for (var i = 0; i < s.cssRules.length; i++) t.push(s.cssRules[i].type); return t.join(','); })()") == "10,3,1,4,12,7,5,6,0,0,0,0,11,14",
        "373: every rule kind carries its type (namespace 10, import 3, supports 12, keyframes 7, keyframe 8, counter-style 11, font-feature-values 14, layer/scope/container 0)");
    Check(B373("(function(){ var r = document.getElementById('a').sheet.cssRules; return (r[0] instanceof CSSNamespaceRule) && (r[1] instanceof CSSImportRule) && (r[2] instanceof CSSStyleRule) && (r[3] instanceof CSSMediaRule) && (r[4] instanceof CSSSupportsRule) && (r[5] instanceof CSSKeyframesRule) && (r[6] instanceof CSSFontFaceRule) && (r[7] instanceof CSSPageRule) && (r[8] instanceof CSSContainerRule) && (r[9] instanceof CSSLayerStatementRule) && (r[10] instanceof CSSLayerBlockRule) && (r[11] instanceof CSSScopeRule) && (r[12] instanceof CSSCounterStyleRule) && (r[13] instanceof CSSFontFeatureValuesRule) ? 'yes' : 'no'; })()"),
        "373: every rule answers its interface, each an instanceof CSSRule");
    Check(B373("(function(){ var r = document.getElementById('a').sheet.cssRules; return (r[3] instanceof CSSConditionRule) && (r[4] instanceof CSSConditionRule) && (r[8] instanceof CSSConditionRule) && (r[3] instanceof CSSRule) ? 'yes' : 'no'; })()"),
        "373: media, supports and container answer the abstract CSSConditionRule");
    Check(S373("(function(){ return document.getElementById('a').sheet.cssRules[1].cssText; })()") == "@import url(\"data:text/css,\") layer(foo) screen;",
        "373: @import serializes url-quoted with its layer and media");
    Check(S373("(function(){ var r = document.getElementById('a').sheet.cssRules[1]; return r.layerName + '|' + (r.media === r.styleSheet.media) + ':' + r.media.mediaText; })()") == "foo|true:screen",
        "373: layerName reads, and rule.media is the imported sheet's media object");
    Check(B373("(function(){ return document.getElementById('a').sheet.ownerNode === document.getElementById('a') ? 'yes' : 'no'; })()"),
        "373: a document sheet's ownerNode is its style element");
    Check(S373("(function(){ var m = document.getElementById('a').sheet.cssRules[3]; return m.conditionText + '|' + m.cssRules.length + '|' + m.cssRules[0].cssText; })()") == "screen|1|p { x: y; }",
        "373: grouping rules carry a nested CSSRuleList with the children");
    Check(B373("(function(){ var m = document.getElementById('a').sheet.cssRules[3]; return (m.cssRules instanceof CSSRuleList) && (m.cssRules.item(0) === m.cssRules[0]) ? 'yes' : 'no'; })()"),
        "373: the nested list is a CSSRuleList with a working item()");
    Check(S373("(function(){ var k = document.getElementById('a').sheet.cssRules[5]; return k.name + '|' + k.cssRules.length + '|' + k.cssRules[0].keyText + '|' + k.cssRules[0].style.opacity; })()") == "kf|1|0%|0",
        "373: keyframes name, children, keyText and the keyframe style declaration read");
    Check(S373("(function(){ var c = document.getElementById('a').sheet.cssRules[8]; return c.containerName + '|' + c.containerQuery + '|' + c.conditionText; })()") == "side|(min-width: 1px)|side (min-width: 1px)",
        "373: container name, query and condition read");
    Check(S373("(function(){ var f = document.getElementById('a').sheet.cssRules[13]; return f.type + '|' + f.fontFamily + '|' + f.annotation.size + '|' + f.annotation.get('x'); })()") == "14|ff|1|1,2",
        "373: font-feature-values type, family and value maps read");
    Check(S373("(function(){ var f = document.getElementById('a').sheet.cssRules[13]; f.annotation.set('y', [3, 4]); var a = '' + f.annotation.get('y'); var h = f.annotation.has('y'); f.annotation.delete('y'); var h2 = f.annotation.has('y'); f.annotation.clear(); return a + '|' + h + '|' + h2 + '|' + f.annotation.size; })()") == "3,4|true|false|0",
        "373: value maps set, get, has, delete and clear live");
    Check(S373("(function(){ var s = document.getElementById('a').sheet; return s.cssRules[9].cssText + '|' + s.cssRules[12].cssText; })()") == "@layer a, b;|@counter-style cs { system: cyclic; }",
        "373: layer statements and counter-style rules serialize");
    Check(S373("(function(){ var r = document.getElementById('a').sheet.cssRules; return (r[0].prefix + '|' + r[0].namespaceURI + '|' + r[0].cssText); })()") == "svg|http://s|@namespace svg url(\"http://s\");",
        "373: namespace prefix, URI and quoted-URL serialization read");
    Check(S373("'' + [CSSRule.SUPPORTS_RULE, CSSRule.KEYFRAMES_RULE, CSSRule.KEYFRAME_RULE, CSSRule.COUNTER_STYLE_RULE, CSSRule.FONT_FEATURE_VALUES_RULE].join(',')") == "12,7,8,11,14",
        "373: the CSSRule constants cover the new kinds");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = 'div{}'; document.head.appendChild(s); var i = s.sheet.insertRule('p { color: red; }'); var n = s.sheet.cssRules.length; var kill = (function(){ s.remove(); return 'x'; })(); return i + ':' + n; })()") == "0:2",
        "373: insertRule with no index prepends");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = ''; document.head.appendChild(s); try { s.sheet.insertRule('@import \"data:text/css,\"', 0); var c = s.sheet.cssRules[0].cssText; var p = (s.sheet.cssRules[0].styleSheet.parentStyleSheet === s.sheet); s.remove(); return c + '|' + p; } catch (e) { s.remove(); return 'THROW ' + e.name; } })()") == "@import url(\"data:text/css,\");|true",
        "373: insertRule tolerates the missing semicolon; the imported sheet links parentStyleSheet");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = 'div{}'; document.head.appendChild(s); var o = ''; try { s.sheet.insertRule('@import \"u\"', 1); } catch (e) { o += e.name + ';'; } try { s.sheet.insertRule('!!!'); } catch (e) { o += e.name + ';'; } try { s.sheet.deleteRule(9); } catch (e) { o += e.name; } s.remove(); return o; })()") == "HierarchyRequestError;SyntaxError;IndexSizeError",
        "373: insertRule/deleteRule reject the import window, garbage and range");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = '@media screen{div{color:green}}'; document.head.appendChild(s); var m = s.sheet.cssRules[0]; m.insertRule('p{color:red}'); m.deleteRule(0); var r = m.cssRules.length + ':' + m.cssRules[0].cssText; s.remove(); return r; })()") == "1:div { color: green; }",
        "373: grouping insertRule/deleteRule mutate the nested list");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = '@keyframes t{from{opacity:0}}'; document.head.appendChild(s); var k = s.sheet.cssRules[0]; k.appendRule('50%{opacity:.5}'); var f = k.findRule('50%').cssText; var l = k.length + ':' + k[0].keyText + ':' + k[1].keyText; k.deleteRule('50%'); var d = k.length; s.remove(); return f + '|' + l + '|' + d; })()") == "50% { opacity: .5; }|2:0%:50%|1",
        "373: keyframes appendRule, indexed access, last-match findRule and keyed deleteRule");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = '@keyframes t{from{opacity:0}}'; document.head.appendChild(s); var k = s.sheet.cssRules[0]; k.appendRule('from { opacity: 0 } garbage'); k.appendRule('from{x:y}to{a:b}'); var r = k.length; s.remove(); return '' + r; })()") == "1",
        "373: appendRule silently ignores trailing garbage and multi-rule input");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = 'div{color:green}'; document.head.appendChild(s); var r = s.sheet.cssRules[0]; var a = r.selectorText; r.selectorText = 'p.q  '; var b = r.selectorText; r.selectorText = '!!!'; var c = r.selectorText; s.remove(); return a + '|' + b + '|' + c; })()") == "div|p.q|p.q",
        "373: selectorText reads, sets normalized, and ignores the invalid silently");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = 'p{color:rgb(7, 7, 7)}'; document.head.appendChild(s); window.__r373 = s.sheet.cssRules[0]; window.__s373 = s; return getComputedStyle(document.getElementById('t')).color; })()") == "green",
        "373: the paragraph-only rule leaves the div #t on the fixture green");
    view373.Evaluate("window.__r373.selectorText = '#t'; 'ok';");
    view373.Relayout(1280, 1600);
    Check(S373("(function(){ var c = getComputedStyle(document.getElementById('t')).color; window.__s373.remove(); window.__r373 = null; window.__s373 = null; return c; })()") == "rgb(7, 7, 7)",
        "373: a selectorText write reaches the cascade at the next style pass (relayout between, as in 275)");
    view373.Evaluate("(function(){ var st = document.createElement('style'); st.textContent = '@media all{#t{color:rgb(1,2,3)}}'; document.head.appendChild(st); var m = st.sheet.cssRules[0]; m.insertRule('#t{color:rgb(9, 9, 9)}', 1); window.__st373 = st; return 'ok'; })();");
    view373.Relayout(1280, 1600);
    Check(S373("(function(){ var c = getComputedStyle(document.getElementById('t')).color; window.__st373.remove(); window.__st373 = null; return c; })()") == "rgb(9, 9, 9)",
        "373: a grouping insertRule reaches the cascade at the next style pass (relayout between, as in 275)");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = '@keyframes t{from{opacity:0}to{opacity:1}}'; document.head.appendChild(s); var k0 = s.sheet.cssRules[0].cssRules[0]; var k1 = s.sheet.cssRules[0].cssRules[1]; var r = (typeof k0.style) + ':' + (k0.style instanceof CSSStyleDeclaration) + ':' + k0.style.opacity; k0.style.opacity = '0.5'; k1.style = 'opacity: 0.9'; var o = k0.style.opacity + ':' + k1.style.opacity; s.remove(); return r + '|' + o; })()") == "object:true:0|0.5:0.9",
        "373: keyframe style reads, writes and putforward-forwards cssText");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = '@keyframes q{from{a:b}}'; document.head.appendChild(s); var k = s.sheet.cssRules[0].cssRules[0]; var o = ''; try { k.keyText = '10%'; o += k.keyText + ';'; } catch (e) { o += 'THROW;'; } try { k.keyText = 'invalid'; o += 'nothrow;'; } catch (e) { o += e.name + ';'; } o += k.keyText; try { k.keyText = '.5%, To'; o += '|' + k.keyText; } catch (e) { o += '|THROW'; } s.remove(); return o; })()") == "10%;SyntaxError;10%|0.5%, 100%",
        "373: keyText sets validate and normalize, invalid sets throw and keep");
    Check(S373("(function(){ var s = document.createElement('style'); s.textContent = '@keyframes q{from{a:b}}'; document.head.appendChild(s); var k = s.sheet.cssRules[0]; var nb = (k.name = 'nb'); var ib = (k.name = 'initial'); s.remove(); return nb + '|' + ib + '|' + k.cssText; })()") == "nb|initial|@keyframes \"initial\" {\n  0% { a: b; }\n}",
        "373: keyframes names serialize bare, reserved names quoted");
    Check(B373("(function(){ var s = document.createElement('style'); s.textContent = '@import \"data:text/css,\" layer;'; window.__imp373 = 'no'; s.onload = function(){ window.__imp373 = 'load'; }; s.onerror = function(){ window.__imp373 = 'err'; }; document.head.appendChild(s); return 'yes'; })()")
        && await WaitFor373(() => S373("window.__imp373") == "load"),
        "373: a dynamic style with @import settles load once its imports resolve");
    Check(B373("(function(){ var s = document.createElement('style'); s.textContent = 'div{}'; document.head.appendChild(s); try { s.sheet.insertRule('@import \"u\"', 1); } catch (e) { } s.remove(); var t = document.createElement('style'); t.textContent = '@keyframes t{from{opacity:0}to{opacity:1}}'; document.head.appendChild(t); var k = t.sheet.cssRules[0]; var f1 = k.findRule('0%'); var f2 = k.findRule('0%'); t.remove(); return (f1 === f2 && f1.cssText === '0% { opacity: 0; }') ? 'yes' : 'no'; })()"),
        "373: findRule returns the last match with a stable wrapper");
    Console.WriteLine("document sheet checks passed");
}
else Console.WriteLine("373: skipped (no Lexbor/JSC)");
    }
}

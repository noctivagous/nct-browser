using System.Globalization;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

internal partial class Program
{

    // ---- 370. Height-growth cascade (T4 usa-gov exemplar):
    sealed class T4FrontInfoFetcher : PageFetcher
    {
        private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0}.t{height:50px}</style></head><body>
<div id="wrapA">
<div id="a" style="height:30px">a</div>
<div id="h" style="content-visibility:hidden"><div style="height:500px">hidden tall</div></div>
<div id="b" style="height:20px">b</div>
<div id="s"><div style="height:40px">script-hidden</div></div>
<div id="c" style="height:10px">c</div>
<div id="d" style="display:none"><div style="height:500px">d</div></div>
<div id="e" style="height:12px">e</div>
<div id="p" hidden><div style="height:500px">p</div></div>
<div id="f" style="height:14px">f</div>
<div id="q" hidden="until-found"><div style="height:500px">static until-found</div></div>
<div id="v" style="content-visibility:visible"><div style="height:60px">v</div></div>
<div id="w" style="content-visibility:auto"><div style="height:70px">w</div></div>
</div>
<script>document.getElementById('s').setAttribute('hidden', 'until-found');</script>
<div id="g1" style="display:grid;width:1000px;grid-template-columns:repeat(auto-fit,minmax(275px,1fr))"><div class="t" id="g1a"></div><div class="t" id="g1b"></div><div class="t" id="g1c"></div><div class="t" id="g1d"></div><div class="t" id="g1e"></div><div class="t" id="g1f"></div></div>
<div id="g2" style="display:grid;width:1000px;grid-template-columns:repeat(auto-fill,minmax(275px,1fr))"><div class="t" id="g2a"></div><div class="t" id="g2b"></div></div>
<div id="g5" style="display:grid;width:1000px;grid-template-columns:repeat(auto-fit,minmax(275px,1fr))"><div class="t" id="g5a"></div><div class="t" id="g5b"></div></div>
<div id="g3" style="display:grid;width:1000px;column-gap:20px;grid-template-columns:repeat(auto-fit,minmax(275px,1fr))"><div class="t" id="g3a"></div><div class="t" id="g3b"></div></div>
<div id="g4" style="display:grid;height:200px;grid-template-columns:100px;grid-template-rows:repeat(auto-fit,30px)"><div id="g4a" style="height:10px"></div><div id="g4b" style="grid-row:5;height:10px"></div></div>
</body></html>
""";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
    }

    // ---- 370. Height-growth cascade (T4 usa-gov exemplar):
    // Two general mechanisms stacked the exemplar's page
    // vertically. First, content-visibility:hidden generated
    // boxes: the banner script-set to hidden=until-found (the UA
    // rule maps it to content-visibility:hidden) rendered +96px
    // because box generation only pruned display:none. Second,
    // repeat(auto-fit,minmax(275px,1fr)) threw in the track
    // parser (the repetition count was unparseable), so the
    // whole card grid fell back to one full-width column and
    // every card stacked (+2126px). The parser now resolves an
    // auto repetition count from the axis's available size and
    // gap (largest fitting count of track minima, at least one;
    // indefinite axes resolve to one; indefinite or zero minima
    // still throw so the old fallback is preserved for those
    // shapes), and auto-fit collapses the tracks no item
    // occupies (auto-fill keeps them). These pins lock both
    // shapes: suppression of hidden subtrees however hidden
    // (stylesheet, plain attribute, script-set until-found),
    // the non-hidden controls, the count arithmetic including
    // gaps and percentages, the preserved fallbacks, and the
    // fit/fill collapse distinction with gap collapsing.
    internal static async Task Section370()
    {
        var autoCtx = new CssLengthContext(16, 16, null, 0, 0);
        var autoBaseCtx = new CssLengthContext(16, 16, 1000, 1024, 768);
        Check(GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(100px, 1fr))", autoCtx, 1024, 0).Tracks.Count == 10
            && !GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(100px, 1fr))", autoCtx, 1024, 0).HasAutoFit,
            "370: auto-fill resolves its count from the available size (10 tracks in 1024px at a 100px minimum)");
        Check(GridFormatting.ParseTemplateLines("repeat(auto-fit, minmax(100px, 1fr))", autoCtx, 1024, 0).Tracks.Count == 10
            && GridFormatting.ParseTemplateLines("repeat(auto-fit, minmax(100px, 1fr))", autoCtx, 1024, 0).HasAutoFit,
            "370: auto-fit resolves the same count and reports the fit flag for collapse");
        Check(GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(100px, 1fr))", autoCtx, 1024, 10).Tracks.Count == 9,
            "370: the gap joins the minimum when sizing the count (9 tracks: floor(1034/110))");
        Check(GridFormatting.ParseTemplateLines("repeat(auto-fit, minmax(100px, 1fr))", autoCtx).Tracks.Count == 1,
            "370: an indefinite axis resolves an auto repetition to one track");
        Check(Throws<FormatException>(() => GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(auto, 1fr))", autoCtx, 1024, 0)),
            "370: an auto minimum is indefinite, so the template still falls back");
        Check(Throws<FormatException>(() => GridFormatting.ParseTemplateLines("repeat(auto-fit, minmax(min-content, 1fr))", autoCtx, 1024, 0)),
            "370: a content-sized minimum is indefinite, so the template still falls back");
        Check(Throws<FormatException>(() => GridFormatting.ParseTemplateLines("repeat(auto-fill, 1fr)", autoCtx, 1024, 0)),
            "370: a bare fraction minimum is indefinite, so the template still falls back");
        Check(Throws<FormatException>(() => GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(0, 1fr))", autoCtx, 1024, 0)),
            "370: a zero minimum would admit infinitely many tracks, so the template still falls back");
        Check(GridFormatting.ParseTemplateLines("repeat(auto-fill, 100px 200px)", autoCtx, 1024, 0).Tracks.Count == 6,
            "370: a multi-track auto body sums its minima (3 repetitions of 100+200 in 1024px)");
        Check(Throws<FormatException>(() => GridFormatting.ParseTemplateLines("repeat(2, repeat(auto-fill, 10px))", autoCtx, 1024, 0)),
            "370: a repeat inside a repeat body is still invalid grammar, auto or not");
        Check(GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(10%, 1fr))", autoBaseCtx, 1024, 0).Tracks.Count == 10,
            "370: a percentage minimum resolves against the length base (10% of 1000px)");
        Check(Throws<FormatException>(() => GridFormatting.ParseTemplateLines("repeat(auto-fill, minmax(10%, 1fr))", autoCtx, 1024, 0)),
            "370: a percentage minimum without a base still falls back");
        Console.WriteLine("auto-fill/auto-fit repetition checks passed");
        if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
        {
            var fetcher370 = new T4FrontInfoFetcher();
            using var view370 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher370), fetcher370, networkGrant);
            await view370.NavigateAsync(new Uri("https://t4-370.test/"));
            view370.Relayout(1280, 800);
            double Rect370(string id, string dim) => double.Parse((string)view370.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
            Check((string)view370.Evaluate("String(document.getElementById('s').getAttribute('hidden'))") == "until-found",
                "370: the probe script sets hidden=until-found on the banner (the usa-gov shape)");
            Check((string)view370.Evaluate("String(getComputedStyle(document.getElementById('q')).contentVisibility)") == "hidden",
                "370: the static until-found banner computes content-visibility:hidden (the UA mapping lands)");
            Check((string)view370.Evaluate("String(getComputedStyle(document.getElementById('s')).contentVisibility)") == "hidden",
                "370: the script-set until-found banner computes content-visibility:hidden too");
            Check(Math.Abs(Rect370("wrapA", "height") - 216) < 0.6,
                $"370: hidden subtrees contribute no height (wrap {Rect370("wrapA", "height")}, want 216: 30+20+0+10+12+14+60+70)");
            Check(Math.Abs(Rect370("b", "top") - Rect370("a", "top") - 30) < 0.6,
                $"370: a content-visibility:hidden subtree displaces nothing below it (b offset {Rect370("b", "top") - Rect370("a", "top")}, want 30)");
            Check(Math.Abs(Rect370("c", "top") - Rect370("a", "top") - 50) < 0.6,
                $"370: the script-set until-found banner contributes no height (c offset {Rect370("c", "top") - Rect370("a", "top")}, want 50)");
            Check(Math.Abs(Rect370("e", "top") - Rect370("a", "top") - 60) < 0.6,
                $"370: the display:none control still contributes nothing (e offset {Rect370("e", "top") - Rect370("a", "top")}, want 60)");
            Check(Math.Abs(Rect370("f", "top") - Rect370("a", "top") - 72) < 0.6,
                $"370: a plain hidden attribute still contributes nothing (f offset {Rect370("f", "top") - Rect370("a", "top")}, want 72)");
            Check(Math.Abs(Rect370("v", "top") - Rect370("a", "top") - 86) < 0.6,
                $"370: a static hidden=until-found attribute contributes nothing (v offset {Rect370("v", "top") - Rect370("a", "top")}, want 86)");
            Check(Math.Abs(Rect370("v", "height") - 60) < 0.6 && Math.Abs(Rect370("w", "height") - 70) < 0.6,
                $"370: visible and auto keep their boxes (v {Rect370("v", "height")}, w {Rect370("w", "height")}, want 60/70)");
            Check(Math.Abs(Rect370("g1a", "width") - 1000.0 / 3) < 0.6,
                $"370: auto-fit minmax(275px,1fr) in 1000px makes 3 columns (item width {Rect370("g1a", "width")}, want {1000.0 / 3})");
            Check(Math.Abs(Rect370("g1d", "top") - Rect370("g1", "top") - 50) < 0.6 && Math.Abs(Rect370("g1", "height") - 100) < 0.6,
                $"370: six cards flow 3 over 3 in two 50px rows (fourth-card offset {Rect370("g1d", "top") - Rect370("g1", "top")}, grid height {Rect370("g1", "height")}, want 50/100)");
            Check(Math.Abs(Rect370("g2a", "width") - 1000.0 / 3) < 0.6
                && Math.Abs(Rect370("g2b", "left") - Rect370("g2", "left") + Rect370("g2b", "width") - 2000.0 / 3) < 0.6,
                $"370: auto-fill keeps its empty third track (two items share 2 of 3 columns, second right edge {Rect370("g2b", "left") - Rect370("g2", "left") + Rect370("g2b", "width")}, want {2000.0 / 3})");
            Check(Math.Abs(Rect370("g5a", "width") - 500) < 0.6,
                $"370: auto-fit collapses its empty third track and stretches the live two (item width {Rect370("g5a", "width")}, want 500)");
            Check(Math.Abs(Rect370("g3a", "width") - 490) < 0.6,
                $"370: the gap adjoining a collapsed track collapses with it (item width {Rect370("g3a", "width")}, want 490 = (1000-20)/2)");
            Check(Math.Abs(Rect370("g4b", "top") - Rect370("g4", "top") - 30) < 0.6,
                $"370: an explicitly placed item keeps its line past collapsed rows (row-5 item at {Rect370("g4b", "top") - Rect370("g4", "top")}, want 30)");
            Console.WriteLine("height-growth cascade page checks passed");
        }
        else Console.WriteLine("370: skipped page checks (no Lexbor/JSC)");
    }
}

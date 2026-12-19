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

    // ---- 371. @supports evaluator gaps (T5 shrink cascade):
    sealed class T5SupportsFetcher : PageFetcher
    {
        private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0}
.ar{width:200px}
@supports (aspect-ratio: 1/1) { .ar{aspect-ratio:2/1} }
.rd{width:round(150.5px,100px)}
.rg{width:10px}
@supports (width:round(1px,1px)) { .rg{width:77px} }
</style></head><body>
<div class="ar" id="ar"></div>
<div class="rd" id="rd" style="height:10px"></div>
<div class="rg" id="rg" style="height:10px"></div>
</body></html>
""";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
    }

    // ---- 371. @supports evaluator gaps (T5 shrink cascade):
    // The commons galleries shrank because @supports-gated rules
    // dropped: aspect-ratio IS layout-implemented (sections 176,
    // 177 read it) but was missing from the evaluator's known
    // properties, so every (aspect-ratio: ...) gate answered
    // false. The same audit adds text-decoration (the cascade
    // expands the shorthand into longhands the painter reads)
    // and implements round() in CssCalc (calc/min/max/clamp
    // only), which the width-gated rules need. Deliberately NOT
    // added: overflow-wrap (no consumer reads it, so false
    // stays truthful -- the missing line-breaking behaviour is
    // its own feature) and the not-selector(:focus-visible) /
    // not(-webkit-mask-image) shapes (Chrome drops those gated
    // blocks too, so the drops agree).
    internal static async Task Section371()
    {
        var lenCtx = new CssLengthContext(16, 16, 1000, 1024, 768);
        Check(CssSupports.Evaluate("(aspect-ratio: 1 / 1)").Satisfied,
            "371: aspect-ratio is implemented, so the gate answers true (was false: the T5 commons drop)");
        Check(CssSupports.Evaluate("(aspect-ratio: 2/3)").Satisfied,
            "371: the ratio value form needs no length check (any ratio is valid)");
        Check(CssSupports.Evaluate("(text-decoration: underline dotted)").Satisfied,
            "371: text-decoration is implemented via shorthand expansion, so the gate answers true (was false)");
        Check(CssSupports.Evaluate("(width: round(1.5px, 1px))").Satisfied,
            "371: round() parses, so the width gate answers true (was false: the T5 en-wikipedia drop)");
        Check(!CssSupports.Evaluate("(overflow-wrap: anywhere)").Satisfied,
            "371: overflow-wrap stays false: no consumer reads it, so the evaluator must not claim it (parked feature)");
        Check(CssCalc.TryParse("round(1.5px, 1px)", out var r1) && r1.ResolveLength(lenCtx) == 2,
            $"371: round(1.5px, 1px) resolves to 2px (got {(CssCalc.TryParse("round(1.5px, 1px)", out var rr) ? rr.ResolveLength(lenCtx)?.ToString() : "unparsed")})");
        Check(CssCalc.TryParse("round(up, 1.5px, 1px)", out var r2) && r2.ResolveLength(lenCtx) == 2
            && CssCalc.TryParse("round(down, 1.5px, 1px)", out var r3) && r3.ResolveLength(lenCtx) == 1
            && CssCalc.TryParse("round(to-zero, 1.5px, 1px)", out var r4) && r4.ResolveLength(lenCtx) == 1,
            "371: up/down/to-zero strategies resolve 1.5px against 1px to 2/1/1");
        Check(CssCalc.TryParse("round(nearest, -1.5px, 1px)", out var r5) && r5.ResolveLength(lenCtx) == -1,
            "371: nearest breaks ties towards positive infinity (round(-1.5px, 1px) is -1px)");
        Check(CssCalc.TryParse("round(150.5px, 100px)", out var r6) && r6.ResolveLength(lenCtx) == 200,
            "371: round(150.5px, 100px) resolves to 200px");
        Check(CssCalc.TryParse("calc(round(1.5px, 1px) + 0px)", out var r7) && r7.ResolveLength(lenCtx) == 2,
            "371: round() nests inside calc()");
        Check(CssCalc.TryParse("round(1.5, 1)", out var r8) && r8.IsNumber && r8.Number == 2,
            "371: all-number round() folds at parse time (round(1.5, 1) is 2)");
        Check(!CssCalc.TryParse("round(1.5px, 2)", out _),
            "371: mixed length/number arguments still throw (typing mirrors min()/max())");
        Check(!CssCalc.TryParse("round(bogus, 1px, 1px)", out _),
            "371: an unknown strategy still throws (the identifier token is only valid in position)");
        Check(!CssCalc.TryParse("round(1.5px, 1px, 2px)", out _),
            "371: round() takes exactly two values (a third still throws)");
        Check(!CssCalc.TryParse("calc(foo(1px))", out _),
            "371: unknown functions still throw (the identifier token rejects everywhere but the strategy slot)");
        Check(CssCalc.TryParse("round(1px, 0px)", out var r9) && r9.ResolveLength(lenCtx) is null,
            "371: a zero interval parses but cannot resolve (the declaration falls back, as with division by zero)");
        Check(CssSupports.Evaluate("(width: round(1px, 0px))").Satisfied,
            "371: @supports sees only grammar validity, so the zero-interval gate still answers true");
        Console.WriteLine("supports round() evaluator checks passed");
        if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
        {
            var fetcher371 = new T5SupportsFetcher();
            using var view371 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher371), fetcher371, networkGrant);
            await view371.NavigateAsync(new Uri("https://t5-371.test/"));
            view371.Relayout(1280, 800);
            double Rect371(string id, string dim) => double.Parse((string)view371.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
            Check(Math.Abs(Rect371("ar", "height") - 100) < 0.6,
                $"371: the aspect-ratio-gated rule applies end to end (gated 200px box is 100px tall, got {Rect371("ar", "height")})");
            Check(Math.Abs(Rect371("rd", "width") - 200) < 0.6,
                $"371: round() resolves in the cascade (width round(150.5px,100px) is 200px, got {Rect371("rd", "width")})");
            Check(Math.Abs(Rect371("rg", "width") - 77) < 0.6,
                $"371: the round()-gated rule applies end to end (gated box is 77px wide, got {Rect371("rg", "width")})");
            Console.WriteLine("supports gating page checks passed");
        }
        else Console.WriteLine("371: skipped page checks (no Lexbor/JSC)");
    }
}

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

    // ---- 372. Flex automatic-minimum specified-size cap (T6 debian expansion):
    sealed class T6FlexMinFetcher : PageFetcher
    {
        private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0}
.row{display:flex;flex-direction:row;width:1000px}
.cap{flex:1;width:50%;flex-basis:100%}
.cap div.fill{width:1024px;height:10px}
.pad{flex:1;width:50%;flex-basis:100%;padding:20px;border:1px solid #fff}
.pad50{flex:1;width:50%;flex-basis:100%;padding:50px;border:1px solid #fff}
.pad div.fill{width:1024px;height:10px}
.pad50 div.fill{width:1024px;height:10px}
.nocap{flex:0 1 1000px}
.nocap div.fill{width:1024px;height:10px}
.grow{flex:1 1 0%;width:50%;padding:20px;border:1px solid #fff}
.grow div.fill{width:1024px;height:10px}
.col{display:flex;flex-direction:column;height:100px;width:400px}
.col .ci{flex:0 1 900px;height:100px}
.col .ci div.fill{height:500px}
</style></head><body>
<div class="row"><div class="cap" id="a1"><div class="fill"></div></div><div class="cap" id="a2">t</div></div>
<div class="row"><div class="pad" id="b1"><div class="fill"></div></div><div class="pad" id="b2">t</div></div>
<div class="row"><div class="pad50" id="c1"><div class="fill"></div></div><div class="pad50" id="c2">t</div></div>
<div class="row"><div class="nocap" id="d1"><div class="fill"></div></div><div class="nocap" id="d2">t</div></div>
<div class="row"><div class="grow" id="e1"><div class="fill"></div></div><div class="grow" id="e2">t</div></div>
<div class="col"><div class="ci" id="f1"><div class="fill"></div></div><div class="ci" id="f2">t</div></div>
</body></html>
""";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
    }

    // ---- 372. Flex automatic-minimum specified-size cap (T6 debian expansion):
    // The debian columns (flex:1 with width:50% and image content)
    // overflowed to 942/1066 against Chrome's 640/640: the engine
    // floored every item at its uncapped min-content. Flexbox
    // section 4.5 caps the content-based minimum by the specified
    // size suggestion -- the preferred main size when definite
    // and not automatic (width for row items, height for column
    // items; flex-basis is NOT the preferred size). The cap is in
    // content terms with the item's own edges added after, exactly
    // as the probes verified against Chrome (500/682/742/542).
    // Without width there is no cap (the 1024-intrinsic item still
    // floors at 1024). The debian residual (682 vs 640) is parked
    // in report-t6: Chrome's floors there predate image decode
    // (probe17/19), while this engine floors with decoded/attr
    // intrinsics -- matching that would mean racing decode.
    internal static async Task Section372()
    {
        Check(true, "372: section placeholder (page checks below carry the pins)");
        if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
        {
            var fetcher372 = new T6FlexMinFetcher();
            using var view372 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher372), fetcher372, networkGrant);
            await view372.NavigateAsync(new Uri("https://t6-372.test/"));
            view372.Relayout(1280, 800);
            double Rect372(string id, string dim) => double.Parse((string)view372.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
            Check(Math.Abs(Rect372("a1", "width") - 500) < 0.6,
                $"372: the cap floors a width:50% item at 500 against 1024 min-content (got {Rect372("a1", "width")})");
            Check(Math.Abs(Rect372("b1", "width") - 542) < 0.6,
                $"372: the cap is content terms with edges after (500 + 40 + 2 = 542, got {Rect372("b1", "width")})");
            Check(Math.Abs(Rect372("c1", "width") - 602) < 0.6,
                $"372: wider padding rides the same cap (500 + 102 = 602, got {Rect372("c1", "width")})");
            Check(Math.Abs(Rect372("d1", "width") - 1024) < 0.6,
                $"372: with no preferred width there is no cap (1000-basis item floors at 1024, got {Rect372("d1", "width")})");
            Check(Math.Abs(Rect372("e1", "width") - 542) < 0.6,
                $"372: the cap binds the zero-basis item at 500 + 42 (got {Rect372("e1", "width")})");
            Check(Math.Abs(Rect372("f1", "height") - 100) < 0.6,
                $"372: the column direction caps at the preferred height (got {Rect372("f1", "height")})");
            Console.WriteLine("flex automatic-minimum cap page checks passed");
        }
        else Console.WriteLine("372: skipped page checks (no Lexbor/JSC)");
    }
}

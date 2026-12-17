using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Network;
using Nct.Browser.Rendering;

internal partial class Program
{
    // ---- 339. B9a peer-less prototype instanceof (A4 browser side) ----
    // B9a bisected `Attr.prototype instanceof Node` to a process kill:
    // MediaStateOf dereferenced the prototype's unowned non-zero
    // private slot as a GCHandle; the NRE escaped InterfaceHasInstance
    // and failed the process. Fixed by validating the T2 allocation
    // record (IsLivePrivateData) in every Of() helper on the
    // hasInstance path before dereferencing. WPT origin (shapes
    // transcribed, never vendored): the B9a bisect pages
    // (probe-pages/b9a-bisect*.html) - s3b `Attr.prototype instanceof
    // Node` hung then killed the process while s1/s2/s3a survived.
    // F4 contract change (round 3, deliberate): the WPT
    // attributes-are-nodes file asserts `Attr.prototype instanceof
    // Node` TRUE, so the behaviour the first pin below recorded
    // (false, no crash) is superseded -- the pin now asserts true
    // (still no crash). Only the Attr prototype's answer moves;
    // every other peer-less prototype keeps its recorded value.
    internal static async Task Section339()
    {
        var fetch = new A4Fetcher();
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.NavigateAsync(new Uri("https://a4.test/"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);
        Check(view.Evaluate("(function(){try{return (Attr.prototype instanceof Node)?'true':'false';}catch(e){return 'threw';}})()") as string == "true", "339: Attr.prototype instanceof Node is true (F4), no crash");
        Check(view.Evaluate("(function(){try{return (Attr.prototype instanceof Attr)?'true':'false';}catch(e){return 'threw';}})()") as string == "false", "339: Attr.prototype instanceof Attr is false, no crash");
        Check(view.Evaluate("(function(){try{return (Attr.prototype instanceof EventTarget)?'true':'false';}catch(e){return 'threw';}})()") as string == "true", "339: Attr.prototype instanceof EventTarget is true (chain), no crash");
        Check(view.Evaluate("(function(){try{return (Node.prototype instanceof EventTarget)?'true':'false';}catch(e){return 'threw';}})()") as string == "true", "339: Node.prototype instanceof EventTarget is true (chain), no crash");
        Check(view.Evaluate("(function(){try{return (Event.prototype instanceof EventTarget)?'true':'false';}catch(e){return 'threw';}})()") as string == "false", "339: Event.prototype instanceof EventTarget is false (NCT chain gap, pre-existing), no crash");
        Check(view.Evaluate("(function(){try{return (Document.prototype instanceof Node)?'true':'false';}catch(e){return 'threw';}})()") as string == "false", "339: Document.prototype instanceof Node is false (custom arm: no state), no crash");
        Check(view.Evaluate("(function(){try{var a=document.createAttribute('x');return ((a instanceof Attr)&&(a instanceof Node)&&(a instanceof EventTarget))?'1':'';}catch(e){return 'threw';}})()") as string == "1", "339: live Attr instance still answers its trio");
        Check(view.Evaluate("(function(){try{var el=document.createElement('div');return ((el instanceof Node)&&(el instanceof EventTarget)&&!(el instanceof Attr))?'1':'';}catch(e){return 'threw';}})()") as string == "1", "339: live element still answers Node/EventTarget, not Attr");
        Console.WriteLine("Peer-less prototype instanceof checks passed");
    }

    // ---- 340. revert / revert-layer rollback (A4 engine side, T2e) ----
    // Section 3 stop-note 06b: revert/revert-layer took the unset path
    // because ResolveStyle received only the collapsed winners dict.
    // T2e retains the top-16 losers per property (Cascade.KeepRunner)
    // and rolls a normal-weight revert back to the previous origin and
    // a normal-weight revert-layer back to the previous layer of the
    // same origin (falling back to the previous origin when its origin
    // has no earlier layer). An important winner keeps the unset path
    // (the important-layer reversal is the stop-note's deferred hard
    // part). WPT origin (shapes transcribed, never vendored):
    // css-cascade-5 revert/revert-layer cases -- a winning revert
    // resolves to the earlier origin's declaration, not to unset.
    internal static async Task Section340()
    {
        var fetch = new A340Fetcher();
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.NavigateAsync(new Uri("https://a4.test/revert"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);
        string S340(string script) { try { return view.Evaluate(script)?.ToString() ?? ""; } catch { return ""; } }
        // revert rolls to the previous origin: the author runners lose
        // to the UA sheet's div{display:block}; the unset path would
        // read the initial value inline.
        Check(S340("getComputedStyle(document.getElementById('rv340')).display") == "block",
            "340: display:revert resolves to the UA origin's block, not the unset-path inline");
        // revert-layer rolls to the previous layer of the same origin.
        Check(S340("getComputedStyle(document.getElementById('rl340')).color.replace(/\\s/g, '')") == "rgb(255,0,0)",
            "340: color:revert-layer resolves to the earlier layer's red, not the inherited blue");
        // revert-layer with no earlier layer in its origin falls back
        // to the previous origin (CSS Cascading 5): the unlayered
        // inline runner sorts in the winner's own layer, so the UA
        // block wins; the unset path would read inline.
        Check(S340("getComputedStyle(document.getElementById('fl340')).display") == "block",
            "340: an unlayered display:revert-layer falls back to the UA origin's block");
        // A chained revert steps the walk on: the layer-b revert-layer
        // lands on the layer-a revert, which rolls to the UA origin.
        Check(S340("getComputedStyle(document.getElementById('ch340')).display") == "block",
            "340: revert-layer onto a revert chains to the UA origin's block, not the unset-path inline");
        // A runner carrying var() substitutes against the resolved
        // custom properties before resolving.
        Check(S340("getComputedStyle(document.getElementById('vr340')).color.replace(/\\s/g, '')") == "rgb(255,0,0)",
            "340: a var()-carrying runner substitutes to red through revert-layer");
        // No retained stack (nothing else declares the property):
        // revert with nothing to roll back to behaves as unset.
        Check(S340("getComputedStyle(document.getElementById('fb340')).color.replace(/\\s/g, '')") == "rgb(0,0,255)",
            "340: color:revert with no other declaration inherits blue (the unset fallback)");
        // EXCLUDED with reason (not a T2e rollback case): a font
        // shorthand carrying a wide keyword never reaches the
        // rollback -- CssShorthand.ExpandFont finds no size token
        // in "revert" and expands to nothing, so the declaration
        // is dropped at offer time (edge shorthands distribute
        // the keyword, font does not: pre-existing offer gap, out
        // of the stop-note's bounded fix, named for a later
        // tranche; no pin locks the dropped value).
        // The shorthand loop feeds each longhand through the same
        // rollback: body's margin-top winner is the revert the
        // later margin shorthand expanded to, and the UA sheet's
        // body{margin:8px} is the earlier-origin runner the unset
        // path would skip (it would read the initial 0px).
        Check(S340("getComputedStyle(document.body).marginTop") == "8px",
            "340: margin:revert on body rolls margin-top to the UA sheet's 8px, not the unset-path 0px");
        // Important winners keep the unset path (T2e stop-note 06b:
        // the important-layer reversal is deferred): display is not
        // inherited and carries no tail initial, so the unset path
        // removes the value and the style API reads "" (the
        // standing undeclared-display behavior, section 160) --
        // while a rolled-back revert would have read the UA block,
        // so "" also proves the rollback did not run here.
        Check(S340("getComputedStyle(document.getElementById('im340')).display") == "",
            "340: display:revert!important keeps the unset path, reading \"\" (deferred, not rolled back)");
        Console.WriteLine("revert/revert-layer rollback checks passed");
    }

    sealed class A340Fetcher : PageFetcher
    {
        const string PageHtml =
            "<html><head><title>r</title><style>"
            + "@layer a340, b340;"
            + "@layer a340 { #rl340 { color: rgb(255, 0, 0); } #vr340 { color: var(--x340); } #ch340 { display: revert; } }"
            + "@layer b340 { #rl340 { color: revert-layer; } #vr340 { --x340: rgb(255, 0, 0); color: revert-layer; } #ch340 { display: revert-layer; } #im340 { display: revert !important; } }"
            + "body { color: rgb(0, 0, 255); margin-top: 30px; }"
            + "body { margin: revert; }"
            + "#rv340 { display: inline; } #rv340 { display: revert; }"
            + "#fl340 { display: inline; } #fl340 { display: revert-layer; }"
            + "#fb340 { color: revert; }"
            + "#im340 { display: inline; }"
            + "</style></head><body>"
            + "<div id=\"rv340\"></div><div id=\"rl340\"></div><div id=\"fl340\"></div><div id=\"ch340\"></div>"
            + "<div id=\"vr340\"></div><div id=\"fb340\"></div><div id=\"im340\"></div>"
            + "</body></html>";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(PageHtml)));

        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }

    sealed class A4Fetcher : PageFetcher
    {
        const string PageHtml =
            "<html><head><title>t</title></head><body>x</body></html>";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(PageHtml)));

        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }
}

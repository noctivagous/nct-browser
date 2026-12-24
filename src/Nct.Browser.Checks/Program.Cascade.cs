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

/// <summary>Section 191's fetcher: one page pulling a dozen
/// small sheets -- imports basic, ordered, media-qualified,
/// nested, cyclic, late, layer-preceded, supports-qualified,
/// an inline-style import, a 404 import, and an imported
/// sheet whose @font-face source exists only at the imported
/// sheet's own relative path. The late sheets are served but
/// must never be requested. Every checked fetch path is
/// recorded for the never-fetched and resolution
/// assertions.</summary>
sealed class Import191Fetcher : PageFetcher
{
    private static readonly string FontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
    private const string Html = "<html><head>"
        + "<link rel=\"stylesheet\" href=\"css/main.css\">"
        + "<link rel=\"stylesheet\" href=\"css/order.css\">"
        + "<link rel=\"stylesheet\" href=\"css/media.css\">"
        + "<link rel=\"stylesheet\" href=\"css/nested.css\">"
        + "<link rel=\"stylesheet\" href=\"css/cycle.css\">"
        + "<link rel=\"stylesheet\" href=\"css/late.css\">"
        + "<link rel=\"stylesheet\" href=\"css/layerstmt.css\">"
        + "<link rel=\"stylesheet\" href=\"css/layerblock.css\">"
        + "<link rel=\"stylesheet\" href=\"css/supports.css\">"
        + "<link rel=\"stylesheet\" href=\"css/layerimp.css\">"
        + "<link rel=\"stylesheet\" href=\"css/font.css\">"
        + "<link rel=\"stylesheet\" href=\"css/missing.css\">"
        + "<style>@import \"inline-imp.css\"; #y { width: 99px; }</style>"
        + "</head><body>"
        + "<div id=\"b\"></div><div id=\"a\"></div><div id=\"x\"></div><div id=\"y\"></div>"
        + "<div id=\"m\"></div><div id=\"n\"></div><div id=\"n2\"></div>"
        + "<div id=\"ca\"></div><div id=\"cb\"></div><div id=\"l\"></div>"
        + "<div id=\"q\"></div><div id=\"r\"></div><div id=\"s\"></div><div id=\"z\"></div>"
        + "<div id=\"inl\"></div><div id=\"gone\"></div>"
        + "<span id=\"fp\">XX</span>"
        + "</body></html>";
    private static readonly Dictionary<string, string> Sheets = new()
    {
        ["/css/main.css"] = "@import \"norm.css\"; #a { height: 10px; }",
        ["/css/norm.css"] = "body { margin: 0; } #b { height: 30px; }",
        ["/css/order.css"] = "@import \"imp.css\"; #x { width: 200px; }",
        ["/css/imp.css"] = "#x { width: 100px; height: 40px; } #y { width: 111px; height: 20px; }",
        ["/css/media.css"] = "@import \"wide.css\" screen and (min-width: 2000px); @import \"narrow.css\" screen and (max-width: 2000px);",
        ["/css/wide.css"] = "#m { height: 70px; width: 70px; }",
        ["/css/narrow.css"] = "#m { height: 22px; }",
        ["/css/nested.css"] = "@import \"mid.css\";",
        ["/css/mid.css"] = "@import \"base.css\"; #n2 { height: 15px; }",
        ["/css/base.css"] = "#n { height: 44px; }",
        ["/css/cycle.css"] = "@import \"ca.css\";",
        ["/css/ca.css"] = "@import \"cb.css\"; #ca { height: 11px; }",
        ["/css/cb.css"] = "@import \"ca.css\"; #cb { height: 13px; }",
        ["/css/late.css"] = "#l { height: 10px; } @import \"late-imp.css\";",
        ["/css/late-imp.css"] = "#l { height: 99px; width: 99px; }",
        ["/css/layerstmt.css"] = "@layer base; @import \"lay.css\";",
        ["/css/lay.css"] = "#q { width: 66px; height: 12px; }",
        ["/css/layerblock.css"] = "@layer base { #r { height: 5px; } } @import \"late2.css\";",
        ["/css/late2.css"] = "#r { width: 77px; }",
        ["/css/supports.css"] = "@import \"sup.css\" supports(display: block); @import \"nosup.css\" supports(display: k191-nonexistent);",
        ["/css/sup.css"] = "#s { height: 21px; }",
        ["/css/nosup.css"] = "#s { width: 88px; }",
        ["/css/layerimp.css"] = "@import \"layimp.css\" layer(imp); #z { height: 33px; }",
        ["/css/layimp.css"] = "#z { height: 55px; width: 44px; }",
        ["/css/font.css"] = "@import \"deep/impf.css\";",
        ["/css/deep/impf.css"] = "@font-face { font-family: 'K191Face'; src: url('../fonts/ahem.woff2') format('woff2'); } #fp { font-family: 'K191Face'; font-size: 16px; }",
        ["/css/missing.css"] = "@import \"gone.css\"; #gone { height: 14px; }",
        ["/inline-imp.css"] = "#inl { height: 17px; }",
    };
    public readonly List<string> RequestedPaths = new();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(uri.AbsolutePath == "/"
            ? new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html))
            : Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    private static FetchedPage Serve(Uri uri)
    {
        if (uri.AbsolutePath == "/css/fonts/ahem.woff2")
            return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff2")));
        if (Sheets.TryGetValue(uri.AbsolutePath, out var css))
            return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(css));
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
    }
}

/// <summary>Section 74's fetcher: the Tom's-shaped layer fixture —
/// a nav carrying a utility class whose display:none lives inside
/// @layer, plus an unlayered height rule that must not resurrect
/// it.</summary>
sealed class LayerFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
            "<html><head><style>"
            + "@layer reset, tw-utilities;"
            + "@layer tw-utilities { .hidden { display: none } }"
            + ".meganav-mobile { height: 500px }"
            + "</style></head><body>"
            + "<div class=\"meganav-mobile hidden\" id=\"nav\"><p>menu</p></div>"
            + "<div id=\"after\">after</div>"
            + "</body></html>")));
}

/// <summary>Section 192's fetcher: a page of six SVG-file images
/// whose paint is carried by each of the SVG styling sources --
/// a presentation attribute, a style attribute, a &lt;style&gt;
/// element, a style attribute on a &lt;g&gt;, a style attribute
/// competing with a presentation attribute, and a style-carried
/// stroke with fill:none.</summary>
sealed class SvgStyleImgFetcher : PageFetcher
{
    private const string Html = "<html><body>"
        + "<img src=\"attr.svg\">"
        + "<img src=\"styled.svg\">"
        + "<img src=\"sheet.svg\">"
        + "<img src=\"inherit.svg\">"
        + "<img src=\"order.svg\">"
        + "<img src=\"stroke.svg\">"
        + "</body></html>";
    private const string Head = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"60\">";
    private const string AttrSvg = Head + "<rect width=\"100\" height=\"60\" fill=\"#ff0000\"/></svg>";
    private const string StyledSvg = Head + "<rect width=\"100\" height=\"60\" style=\"fill:#00ff00\"/></svg>";
    private const string SheetSvg = Head + "<style>.c{fill:#0000ff}</style><rect class=\"c\" width=\"100\" height=\"60\"/></svg>";
    private const string InheritSvg = Head + "<g style=\"fill:#ff00ff\"><rect width=\"100\" height=\"60\"/></g></svg>";
    private const string OrderSvg = Head + "<rect width=\"100\" height=\"60\" fill=\"#0000ff\" style=\"fill:#00ffff\"/></svg>";
    private const string StrokeSvg = Head + "<rect x=\"5\" y=\"5\" width=\"90\" height=\"50\" style=\"fill:none;stroke:#ff0000;stroke-width:10\"/></svg>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/attr.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(AttrSvg)),
            "/styled.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(StyledSvg)),
            "/sheet.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(SheetSvg)),
            "/inherit.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(InheritSvg)),
            "/order.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(OrderSvg)),
            "/stroke.svg" => new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(StrokeSvg)),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

/// <summary>Serves the section 201 page: five elements whose
/// display declarations exercise the grammar at the cascade --
/// two invalid list-item combinations over an earlier block
/// declaration, one valid order-free pair, one valid inline
/// list-item form, and one var() resolving to an invalid
/// combination.</summary>
sealed class Display201Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>" +
        "#a { display: block; display: flex list-item; }" +
        "#b { display: block; display: none list-item; }" +
        "#c { display: inline flow-root list-item; }" +
        "#d { display: flex block; }" +
        "#e { --d: flex list-item; display: var(--d); }" +
        "</style></head><body>" +
        "<div id=\"a\">a</div><div id=\"b\">b</div><div id=\"c\">c</div><div id=\"d\">d</div><div id=\"e\">e</div>" +
        "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

sealed class Redirect199Fetcher : PageFetcher
{
    private static readonly string FontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
    public readonly List<string> RequestedPaths = new();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    private static FetchedPage Serve(Uri uri)
    {
        switch (uri.AbsolutePath)
        {
            case "/":
                return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(
                    "<!DOCTYPE html><html><head>" +
                    "<link rel=\"stylesheet\" href=\"/redir/main.css\">" +
                    "<link rel=\"stylesheet\" href=\"/a/fonts.css\">" +
                    "<link rel=\"stylesheet\" href=\"/b/fonts.css\">" +
                    "</head><body><div id=\"t\">x</div></body></html>"));
            case "/redir/main.css":
                // The redirect, as the real transport reports it:
                // the request was /redir/main.css, the response's
                // final URI is /real/main.css.
                return new FetchedPage(new Uri(uri, "/real/main.css"), 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(
                    "@import \"inner.css\"; @font-face { font-family: 'Redir199'; src: url('r.woff2') format('woff2'); } #t { height: 12px; }"));
            case "/real/inner.css":
                return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#t { width: 222px; }"));
            case "/redir/inner.css":
                return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#t { width: 111px; }"));
            case "/a/fonts.css":
                return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(
                    "@font-face { font-family: 'Dup199'; src: url('dup.woff2') format('woff2'); }"));
            case "/b/fonts.css":
                return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(
                    "@font-face { font-family: 'Dup199'; src: url('dup.woff2') format('woff2'); }"));
            case "/a/dup.woff2":
            case "/b/dup.woff2":
            case "/real/r.woff2":
                return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff2")));
            case "/redir/r.woff2":
                return new FetchedPage(uri, 200, "font/woff2", null, Encoding.UTF8.GetBytes("not a font"));
            default:
                return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
        }
    }
}

sealed class Import197Fetcher : PageFetcher
{
    private static readonly string FontsDir = Path.Combine(AppContext.BaseDirectory, "Fonts");
    private const string Html = "<html><head>"
        + "<link rel=\"stylesheet\" href=\"css/main.css\">"
        + "</head><body>"
        + "<div id=\"t\">target</div><div id=\"t2\">target2</div><div id=\"t3\">target3</div>"
        + "</body></html>";
    private const string FontHtml = "<html><head>"
        + "<link rel=\"stylesheet\" href=\"css/fontmain.css\">"
        + "</head><body><span id=\"fp\">XX</span></body></html>";
    private const string AnimHtml = "<html><head>"
        + "<link rel=\"stylesheet\" href=\"css/animm.css\">"
        + "</head><body><div id=\"b\"></div><div id=\"c2\"></div></body></html>";
    private static readonly Dictionary<string, string> Sheets = new()
    {
        ["/css/main.css"] = "@import \"mid.css\" (max-width: 100px); @import \"mid2.css\" (min-width: 100px); @import \"mids.css\" supports(not (display: block)); #c { height: 10px; }",
        ["/css/mid.css"] = "@import \"inner.css\"; #t { height: 21px; }",
        ["/css/inner.css"] = "#t { width: 333px; height: 33px; }",
        ["/css/mid2.css"] = "@import \"inner2.css\";",
        ["/css/inner2.css"] = "#t2 { width: 222px; height: 22px; }",
        ["/css/mids.css"] = "@import \"inners.css\";",
        ["/css/inners.css"] = "#t3 { width: 111px; height: 11px; }",
        ["/css/fontmain.css"] = "@import \"fontmid.css\" (max-width: 100px); @import \"fontctl.css\";",
        ["/css/fontmid.css"] = "@font-face { font-family: 'Cond197'; src: url('../fonts/cond.woff2') format('woff2'); } #fp { font-family: 'Cond197'; }",
        ["/css/fontctl.css"] = "@font-face { font-family: 'Ctl197'; src: url('../fonts/ctl.woff2') format('woff2'); }",
        ["/css/animm.css"] = "@import \"anim-mid.css\" (max-width: 100px); @import \"anim-ctl.css\" (min-width: 100px); #b { animation: grow 10s linear; width: 50px; height: 10px; } #c2 { animation: growc 10s linear; width: 50px; height: 10px; }",
        ["/css/anim-mid.css"] = "@import \"anim-inner.css\";",
        ["/css/anim-inner.css"] = "@keyframes grow { from { width: 100px; } to { width: 200px; } }",
        ["/css/anim-ctl.css"] = "@keyframes growc { from { width: 100px; } to { width: 200px; } }",
    };
    public readonly List<string> RequestedPaths = new();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(uri.AbsolutePath switch
        {
            "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
            "/font.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(FontHtml)),
            "/anim.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(AnimHtml)),
            _ => Serve(uri),
        });

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        lock (RequestedPaths) RequestedPaths.Add(uri.AbsolutePath);
        return Task.FromResult(Serve(uri));
    }

    private static FetchedPage Serve(Uri uri)
    {
        if (uri.AbsolutePath is "/fonts/cond.woff2" or "/fonts/ctl.woff2")
            return new FetchedPage(uri, 200, "font/woff2", null, File.ReadAllBytes(Path.Combine(FontsDir, "ahem.woff2")));
        if (Sheets.TryGetValue(uri.AbsolutePath, out var css))
            return new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(css));
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
    }
}

/// <summary>Serves the section-155 fixture: four pages and a
/// stylesheet/script table with deterministic delays. Every
/// checked (subresource) request is recorded in Requests --
/// stylesheet fetches, the collection's and the dynamic path's
/// alike, travel FetchCheckedAsync, as do dynamic classic
/// scripts in no-CORS mode.</summary>
sealed class DS155Fetcher : PageFetcher
{
    public readonly List<string> Requests = new();

    private const string MainHtml = """
        <!DOCTYPE html><html><head><title>155</title></head><body>
        <div id="t">x</div>
        <script>
        window.__s = { loads: [], errors: [] };
        window.__mk = function(href) {
          var l = document.createElement('link');
          l.rel = 'stylesheet'; l.href = href;
          l.addEventListener('load', function(){ window.__s.loads.push(l.getAttribute('href')); });
          l.addEventListener('error', function(){ window.__s.errors.push(l.getAttribute('href')); });
          return l;
        };
        </script>
        </body></html>
        """;

    private const string PosHtml = """
        <!DOCTYPE html><html><head><title>155pos</title>
        <style id="s1">#t{margin-top:11px}</style>
        <style id="s2">#t{margin-top:22px}</style>
        </head><body>
        <div id="t">x</div>
        <script>
        window.__s = { loads: [], errors: [] };
        window.__mk = function(href) {
          var l = document.createElement('link');
          l.rel = 'stylesheet'; l.href = href;
          l.addEventListener('load', function(){ window.__s.loads.push(l.getAttribute('href')); });
          l.addEventListener('error', function(){ window.__s.errors.push(l.getAttribute('href')); });
          return l;
        };
        </script>
        </body></html>
        """;

    private const string PlayerHtml = """
        <!DOCTYPE html><html><head><title>155player</title></head><body>
        <div id="t">x</div>
        <script>
        window.__player = 'pending'; window.__playerJs = false;
        window.addEventListener('load', function() {
          var s = document.createElement('script'); s.src = '/ds155/player.js';
          var l = document.createElement('link'); l.rel = 'stylesheet'; l.href = '/ds155/player.css';
          var ps = new Promise(function(res, rej){ s.addEventListener('load', res); s.addEventListener('error', rej); });
          var pl = new Promise(function(res, rej){ l.addEventListener('load', res); l.addEventListener('error', rej); });
          document.head.appendChild(l); document.head.appendChild(s);
          Promise.all([ps, pl]).then(function(){ window.__player = 'ready'; }, function(){ window.__player = 'failed'; });
        });
        </script>
        </body></html>
        """;

    private const string DelayHtml = """
        <!DOCTYPE html><html><head><title>155delay</title></head><body>
        <div id="t">x</div>
        <script>
        window.__s = { loads: [], errors: [] };
        window.__mk = function(href) {
          var l = document.createElement('link');
          l.rel = 'stylesheet'; l.href = href;
          l.addEventListener('load', function(){ window.__s.loads.push(l.getAttribute('href')); });
          l.addEventListener('error', function(){ window.__s.errors.push(l.getAttribute('href')); });
          return l;
        };
        window.__stamps = {}; window.__counts = { winload: 0 };
        document.addEventListener('DOMContentLoaded', function(){
          var l = document.createElement('link'); l.rel = 'stylesheet'; l.href = '/ds155/delay.css';
          l.addEventListener('load', function(){ window.__stamps.sheet = Date.now(); });
          document.head.appendChild(l);
        });
        window.addEventListener('load', function(){ window.__counts.winload++; window.__stamps.winload = Date.now(); });
        </script>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var html = uri.AbsolutePath switch
        {
            "/ds155/main" => MainHtml,
            "/ds155/pos" => PosHtml,
            "/ds155/player" => PlayerHtml,
            "/ds155/delay" => DelayHtml,
            _ => null,
        };
        return Task.FromResult(html is null
            ? new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes(""))
            : new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html)));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        lock (Requests) Requests.Add(uri.AbsolutePath);
        FetchedPage Css(int status, string body) => new(uri, status, "text/css", "utf-8", Encoding.UTF8.GetBytes(body));
        switch (uri.AbsolutePath)
        {
            case "/ds155/a.css": return Css(200, "#t{margin-top:11px}");
            case "/ds155/d.css": return Css(200, "#t{margin-top:14px}");
            case "/ds155/h1.css": return Css(200, "#t{margin-top:15px}");
            case "/ds155/h2.css": await Task.Delay(350, cancellationToken); return Css(200, "#t{margin-top:16px}");
            case "/ds155/r.css": return Css(200, "#t{margin-top:17px}");
            case "/ds155/t.css": return Css(200, "#t{margin-top:19px}");
            case "/ds155/green.css": return Css(200, "#t{margin-top:33px}");
            case "/ds155/orange.css": return Css(200, "#t{margin-top:44px}");
            case "/ds155/player.css": return Css(200, "#t{margin-top:23px}");
            case "/ds155/slowred.css": await Task.Delay(600, cancellationToken); return Css(200, "#t{margin-top:12px}");
            case "/ds155/rslow.css": await Task.Delay(600, cancellationToken); return Css(200, "#t{margin-top:18px}");
            case "/ds155/delay.css": await Task.Delay(600, cancellationToken); return Css(200, "#t{margin-top:13px}");
            case "/ds155/player.js": return new FetchedPage(uri, 200, "text/javascript", "utf-8", Encoding.UTF8.GetBytes("window.__playerJs = true;"));
            default: return Css(404, "");
        }
    }
}

sealed class Css152Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + ".example{position:relative;top:12px;top:;left:20px;width:100px;}"
        + ".control{position:relative;top:12px;left:20px;width:100px;}"
        + ".after{height:33px;}"
        + "</style></head><body>"
        + "<div id=\"ctl\" class=\"control\">x</div>"
        + "<div id=\"a\" class=\"example\">x</div>"
        + "<div id=\"b\" style=\"top: ; right: 16px; bottom: 16px; left: ; width: NaNpx; height: NaNpx; transform: \">y</div>"
        + "<div id=\"d\" class=\"after\">w</div>"
        + "<div id=\"host\"></div>"
        + "<script>"
        + "var st = document.createElement('style');"
        + "st.textContent = '.dyn{position:relative;top:12px;top:;left:21px;width:90px;}';"
        + "document.head.appendChild(st);"
        + "var dv = document.createElement('div');"
        + "dv.id = 'dyn'; dv.className = 'dyn'; dv.textContent = 'z';"
        + "document.getElementById('host').appendChild(dv);"
        + "</" + "script></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Section 239's fetcher: a page in /dir/ whose linked
/// stylesheet lives in /css/ and references its tile relative to
/// the sheet, a style element referencing its tile relative to
/// the document, and the same generated 40x40 tile served at each
/// base's resolution (and deliberately NOT at the wrong one).
/// Requested paths are recorded.</summary>
sealed class Media243Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff}
#fold{height:50px;background:#336699}
@media (width > 1044px){#fold{width:500px}}
@media (width <= 1044px){#fold{width:200px}}
</style></head><body>
<div id="fold"></div>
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

sealed class Dyn245Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>body{margin:0}</style>
<script>
var s0 = document.createElement('style');
s0.appendChild(document.createTextNode('#ctl{width:222px}'));
document.head.appendChild(s0);
</script>
</head><body>
<div id="ctl" style="height:30px"></div>
<div id="t" style="height:30px"></div>
<label class="cdx-radio"><input id="cdxi" class="cdx-radio__input" type="radio"><span class="cdx-radio__icon"></span></label>
<script>
window.__flushed245 = false;
var buf245 = '#t{width:333px}.cdx-radio__input{opacity:0;position:absolute;left:0;min-width:20px;min-height:20px;width:calc(var(--font-size-medium,1rem) + 4px);height:calc(var(--font-size-medium,1rem) + 4px)}';
requestAnimationFrame(function () {
  var s = document.createElement('style');
  s.appendChild(document.createTextNode(buf245));
  document.head.appendChild(s);
  window.__flushed245 = true;
});
</script>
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

sealed class Logical244Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0;background:#ffffff;font-family:Arial}
#hero{position:absolute;inset-inline-start:50%;inset-block-start:10px;width:100px;height:40px;background:#336699}
#heroR{position:absolute;inset-inline-start:50%;top:60px;width:100px;height:40px;direction:rtl;background:#336699}
#m{margin-inline-start:30px;width:50px;height:20px;background:#993366}
#mi{margin-inline:12px 20px;width:50px;height:20px;background:#993366}
#b{border-inline-start:6px solid rgb(1, 2, 3);width:50px;height:20px;background:#eeeeee}
#sz{inline-size:120px;block-size:33px;background:#eeeeee}
#winA{position:absolute;left:10px;inset-inline-start:50%;top:120px;width:50px;height:20px;background:#336699}
#winB{position:absolute;inset-inline-start:50%;left:10px;top:160px;width:50px;height:20px;background:#336699}
#pd{padding-inline-start:25px;width:50px;height:20px;background:#eeeeee}
</style></head><body>
<div id="hero"></div>
<div id="heroR"></div>
<div id="m"></div>
<div id="mi"></div>
<div id="b"></div>
<div id="sz"></div>
<div id="winA"></div>
<div id="winB"></div>
<div id="pd">x</div>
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

sealed class Bg239Fetcher : PageFetcher
{
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Requested = new();

    private static byte[] Tile()
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(40, 40));
        var canvas = surface.Canvas;
        using var red = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(255, 0, 0) };
        using var blue = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0, 0, 255) };
        canvas.DrawRect(new SkiaSharp.SKRect(0, 0, 20, 40), red);
        canvas.DrawRect(new SkiaSharp.SKRect(20, 0, 40, 40), blue);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8">
<link rel="stylesheet" href="/css/s.css">
<style>
body{margin:0;background:#101010}
#b{width:200px;height:100px;background-image:url(images2/tile.png);background-repeat:no-repeat}
</style></head><body>
<div id="a"></div>
<div id="b"></div>
<div id="c" style="width:200px;height:100px;background-image:url(/abs/tile.png);background-repeat:no-repeat"></div>
</body></html>
""";

    private const string Sheet = """
#a{width:200px;height:100px;background-image:url(images/tile.png);background-repeat:no-repeat}
""";

    private static FetchedPage Serve(Uri uri)
    {
        Requested[uri.AbsolutePath] = 0;
        return uri.AbsolutePath switch
        {
            "/dir/page.html" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
            "/css/s.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes(Sheet)),
            "/css/images/tile.png" => new FetchedPage(uri, 200, "image/png", null, Tile()),
            "/dir/images2/tile.png" => new FetchedPage(uri, 200, "image/png", null, Tile()),
            "/abs/tile.png" => new FetchedPage(uri, 200, "image/png", null, Tile()),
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

sealed class PrintMediaFetcher : PageFetcher
{
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Counts = new(StringComparer.Ordinal);

    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8">
<link rel="stylesheet" href="/screen.css">
<link rel="stylesheet" media="print" href="/print.css">
<style>#inline{color:rgb(1, 2, 3)}</style>
<style media="print">#inline{color:rgb(9, 9, 9)}</style>
<style media="screen">#screenonly{color:rgb(4, 5, 6)}</style>
</head><body>
<div id="t">x</div><div id="inline">y</div><div id="screenonly">z</div>
</body></html>
""";

    private FetchedPage Serve(Uri uri)
    {
        Counts.AddOrUpdate(uri.AbsolutePath, 1, (_, n) => n + 1);
        return uri.AbsolutePath switch
        {
            "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
            "/screen.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#t{color:rgb(7, 8, 9)}")),
            "/print.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#t{color:rgb(9, 9, 9)}")),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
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

sealed class Sheet248Fetcher : PageFetcher
{
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Counts = new(StringComparer.Ordinal);

    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8">
<link rel="stylesheet" href="/a.css">
<link rel="stylesheet" href="/b.css">
<style>#styled{width:111px}</style>
</head><body>
<div id="ta">x</div><div id="tb">y</div><div id="tc">z</div><div id="styled">w</div>
<script>
if (!document.querySelector("link[href='/c.css']")) {
    var l = document.createElement('link');
    l.setAttribute('rel', 'stylesheet');
    l.setAttribute('href', '/c.css');
    document.head.appendChild(l);
}
</script>
</body></html>
""";

    private FetchedPage Serve(Uri uri)
    {
        Counts.AddOrUpdate(uri.AbsolutePath, 1, (_, n) => n + 1);
        return uri.AbsolutePath switch
        {
            "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
            "/a.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#ta{width:101px}")),
            "/b.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#tb{width:102px}")),
            "/c.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#tc{width:103px}")),
            "/d.css" => new FetchedPage(uri, 200, "text/css", "utf-8", Encoding.UTF8.GetBytes("#tb{width:104px}")),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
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

    // ---- 74. Cascade layers (P4 — the Tom's Hardware mechanism):
    internal static async Task Section074()
    {
// ---- 74. Cascade layers (P4 — the Tom's Hardware mechanism):
// the page's Tailwind stylesheet puts .hidden{display:none} in
// @layer tw-utilities; with @layer skipped wholesale, the mobile
// nav's hiding rule never applied and the subtree sat in flow
// ~30K tall. Layers now parse and cascade (unlayered beats
// layered; later layers beat earlier; !important reverses), so
// the layered display:none removes the box.
if (LexborHtmlParser.IsAvailable)
{
    using var layerView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new LayerFetcher()), pageCapabilities: networkGrant);
    await layerView.NavigateAsync(new Uri("https://layer.test/"));
    layerView.Relayout(800, 600);
    var navNode = layerView.Document!.Descendants(layerView.Document.DocumentNode).First(n => n.GetAttribute("id") == "nav");
    var afterNode = layerView.Document!.Descendants(layerView.Document.DocumentNode).First(n => n.GetAttribute("id") == "after");
    Check(!layerView.Layout!.Fragments.Any(f => f.SourceNodeId == navNode.Id),
        "layers: the @layer-hidden element generates no fragment");
    var afterBox = layerView.Layout!.Fragments.First(f => f.SourceNodeId == afterNode.Id && f.Text is null).BorderBox;
    Check(afterBox.Y < 50, $"layers: content after the hidden nav sits at the top (y {afterBox.Y:0}, not below a 500px nav)");
    Console.WriteLine("Browser cascade-layer checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - cascade-layer checks not run");
    }

    // ---- 128. @supports evaluation (YouTube parity programme,
    internal static Task Section128()
    {
// ---- 128. @supports evaluation (YouTube parity programme,
// phase 8, item 7; blocker 8, supports half). @supports blocks
// used to fall into the skipped at-rule path, so their rules never
// entered the cascade at all. Now the condition is evaluated once
// at parse time against the engine's own implementation registry
// (CssSupports: the census of properties and value forms the
// consumers actually implement) and recorded on each rule
// (CssRule.Supports); the cascade applies a supports-conditioned
// rule only when the recorded verdict is satisfied, composing with
// @media exactly the way @media nesting composes. @container stays
// OUT of scope and degrades exactly as before (skipped with its
// diagnostic), pinned below.
{
    static (BrowserDocument Doc, string DivId) SupportsDoc()
    {
        var doc = new BrowserDocument();
        var body = doc.CreateElement("body");
        doc.Insert(doc.DocumentNode, body);
        var div = doc.CreateElement("div");
        doc.Insert(body, div);
        return (doc, div.Id);
    }
    static string? SupportsWidth(string css)
    {
        var (doc, divId) = SupportsDoc();
        var sheet = CssStylesheetParser.Parse(css);
        var styles = Cascade.Compute(doc, sheet);
        return styles[divId].Get("width");
    }
    Check(SupportsWidth("@supports (display: flex) { div { width: 111px } }") == "111px",
        "128: @supports with a supported property+value applies its rules");
    Check(SupportsWidth("@supports (display: run-in) { div { width: 111px } }") is null,
        "128: a display value the engine does not implement (run-in) does not apply - the value form decides, not just the property");
    Check(SupportsWidth("@supports (position: sticky) { div { width: 111px } }") is null
        && SupportsWidth("@supports (position: fixed) { div { width: 111px } }") == "111px",
        "128: position: sticky (parsed but never positioned) is unsupported while position: fixed applies");
    Check(SupportsWidth("@supports (unknown-prop-xyz: 1) { div { width: 111px } }") is null,
        "128: an unknown property does not apply");
    Check(SupportsWidth("@supports (-webkit-line-clamp: 2) { div { width: 111px } }") == "111px",
        "128: -webkit-line-clamp (queried by YouTube's CSS) is implemented since section 203 and applies (this check pinned its absence before 203)");
    Check(SupportsWidth("@supports (width: NaNpx) { div { width: 111px } }") is null
        && SupportsWidth("@supports (width: calc(100% - 10px)) { div { width: 111px } }") == "111px",
        "128: a length value form the parser rejects (NaNpx) is unsupported; a calc() length is supported");
    Check(SupportsWidth("@supports not (display: flex) { div { width: 111px } }") is null
        && SupportsWidth("@supports not (unknown-prop-xyz: 1) { div { width: 111px } }") == "111px",
        "128: not negates the term");
    Check(SupportsWidth("@supports (display: flex) and (width: 10px) { div { width: 111px } }") == "111px"
        && SupportsWidth("@supports (display: flex) and (unknown-prop-xyz: 1) { div { width: 111px } }") is null,
        "128: and requires every term");
    Check(SupportsWidth("@supports (unknown-prop-xyz: 1) or (display: flex) { div { width: 111px } }") == "111px",
        "128: or requires only one term");
    Check(SupportsWidth("@supports selector(.a > .b) { div { width: 111px } }") == "111px"
        && SupportsWidth("@supports selector(div >> p) { div { width: 111px } }") is null,
        "128: selector(...) is answered by the selector parser's actual support");
    Check(SupportsWidth("@supports (display: flex) { @supports (position: fixed) { div { width: 111px } } }") == "111px"
        && SupportsWidth("@supports (display: flex) { @supports (position: sticky) { div { width: 111px } } }") is null,
        "128: nested @supports AND-composes");
    Check(SupportsWidth("@media screen { @supports (display: flex) { div { width: 111px } } }") == "111px"
        && SupportsWidth("@media (max-width: 10px) { @supports (display: flex) { div { width: 111px } } }") is null
        && SupportsWidth("@supports (display: flex) { @media (max-width: 10px) { div { width: 111px } } }") is null
        && SupportsWidth("@supports (display: flex) { @media screen { div { width: 111px } } }") == "111px",
        "128: @supports inside @media and @media inside @supports compose (both conditions must hold)");
    var recorded = CssStylesheetParser.Parse("@supports (display: flex) { div { width: 1px } } @supports (unknown-x: 1) { div { width: 2px } }");
    Check(recorded.Rules.Count == 2 && recorded.Rules[0].Supports is { Satisfied: true } && recorded.Rules[1].Supports is { Satisfied: false }
        && recorded.Rules[0].Supports!.Text.Contains("display"),
        "128: the condition text and verdict are recorded on each rule for inspection");
    Check(recorded.Diagnostics.Any(d => d.Contains("@supports condition not satisfied")),
        "128: an unsatisfied @supports leaves a diagnostic on the sheet");
    var containerSheet = CssStylesheetParser.Parse("@container (min-width: 100px) { div { width: 55px } } div { width: 66px }");
    var (cDoc, cDivId) = SupportsDoc();
    Check(containerSheet.Rules.Count == 1 && Cascade.Compute(cDoc, containerSheet)[cDivId].Get("width") == "66px"
        && containerSheet.Diagnostics.Any(d => d.Contains("@container") && d.Contains("not evaluated")),
        "128: @container still degrades exactly as before - block skipped with its diagnostic, no rules, no misparsing of what follows");
}
        return Task.CompletedTask;
    }

    // ---- 152. CSS declaration error recovery (YouTube parity
    internal static async Task Section152()
    {
// ---- 152. CSS declaration error recovery (YouTube parity
// programme; the layout-compare capture died on the live kevlar
// page with FormatException: Invalid declaration 'top:'). The
// strict declaration parser threw on any malformed declaration,
// and its only page-reachable caller was the cascade's
// inline-style path: the live page carries app-generated inline
// styles with empty-valued declarations (the ytd-miniplayer host
// element: "top: ; right: 16px; ... width: NaNpx; ...
// transform: ", and a searchbox container ending "max-width: ").
// CSS recovery is per-declaration: drop the malformed one, keep
// the neighbours, never throw. The stylesheet path already
// recovered this way (the tolerant parse); the shared parser now
// IS that recovery on every path, with drops reported to a
// diagnostics sink. Chrome for Testing 158, measured on the same
// inputs: the reduced fixture keeps top: 12px, the miniplayer
// string keeps only right/bottom in its CSSOM, a rule after a bad
// rule still applies, and the cssText and insertRule paths
// recover identically.
{
    // -- engine level: the shared parser and the stylesheet path --
    static (BrowserDocument Doc, string DivId, string SectionId) DeclDoc152()
    {
        var doc = new BrowserDocument();
        var body = doc.CreateElement("body");
        doc.Insert(doc.DocumentNode, body);
        var div = doc.CreateElement("div");
        doc.Insert(body, div);
        var section = doc.CreateElement("section");
        doc.Insert(body, section);
        return (doc, div.Id, section.Id);
    }
    var (declDoc, declDiv, declSection) = DeclDoc152();
    var reducedSheet = CssStylesheetParser.Parse("div{position:relative;top:12px;top:;left:20px;width:100px;}");
    var reducedStyles = Cascade.Compute(declDoc, reducedSheet);
    Check(reducedStyles[declDiv].Get("top") == "12px" && reducedStyles[declDiv].Get("left") == "20px"
        && reducedStyles[declDiv].Get("width") == "100px" && reducedStyles[declDiv].Get("position") == "relative",
        "152: stylesheet recovery - the reduced fixture: top: (empty) drops, the earlier top: 12px stands, the following left/width apply");
    var survivalSheet = CssStylesheetParser.Parse("div{top:;width:100px;} section{height:33px;}");
    var survivalStyles = Cascade.Compute(declDoc, survivalSheet);
    Check(survivalStyles[declDiv].Get("width") == "100px" && survivalStyles[declSection].Get("height") == "33px"
        && survivalSheet.Diagnostics.Any(d => d.Contains("declaration dropped") && d.Contains("top:")),
        "152: an invalid declaration discards neither its own rule's valid declarations nor unrelated rules, and the drop is a sheet diagnostic");
    var miniDecls = CssStylesheet.ParseDeclarations("top: ; right: 16px; bottom: 16px; left: ; width: NaNpx; height: NaNpx; transform: ");
    Check(miniDecls.Length == 4 && miniDecls[0].Property == "right" && miniDecls[0].Value == "16px"
        && miniDecls[1].Property == "bottom" && miniDecls[2].Property == "width" && miniDecls[2].Value == "NaNpx"
        && miniDecls[3].Property == "height",
        "152: the live miniplayer inline style parses - empty top/left/transform drop, right/bottom keep, NaNpx keeps at declaration level (it drops at value resolution, section 127)");
    var sink152 = new List<string>();
    var searchDecls = CssStylesheet.ParseDeclarations("margin-left: 0; min-width: 0px; max-width: ", sink152.Add);
    Check(searchDecls.Length == 2 && sink152.Count == 1 && sink152[0].Contains("max-width"),
        "152: the live searchbox inline style parses - the trailing empty max-width drops with one diagnostic naming it");
    var uriDecls = CssStylesheet.ParseDeclarations("background-image: url(data:image/png;base64,AAA;BBB); width: 10px");
    Check(uriDecls.Length == 2 && uriDecls[0].Value == "url(data:image/png;base64,AAA;BBB)" && uriDecls[1].Property == "width",
        "152: the split is top-level - a ';' inside parentheses (a data URI) does not end the declaration");
    var colonDecls = CssStylesheet.ParseDeclarations("color: red; nonsense; width: 5px");
    Check(colonDecls.Length == 2 && colonDecls[0].Property == "color" && colonDecls[1].Property == "width",
        "152: a declaration with no colon drops; its neighbours survive");
    var importantDecls = CssStylesheet.ParseDeclarations("top: !important; left: 3px !important");
    Check(importantDecls.Length == 1 && importantDecls[0].Property == "left" && importantDecls[0].Important,
        "152: a value that is only !important is empty once stripped and drops; a real !important declaration keeps its flag");
    var earlierDecls = CssStylesheet.ParseDeclarations("top: 12px; top:; left: 20px");
    Check(earlierDecls.Length == 2 && earlierDecls[0].Property == "top" && earlierDecls[0].Value == "12px" && earlierDecls[1].Property == "left",
        "152: an invalid later declaration of a property never reaches the cascade - the earlier valid one is the only candidate");
    bool nullThrew152 = false;
    try { CssStylesheet.ParseDeclarations(null!); } catch (ArgumentNullException) { nullThrew152 = true; }
    Check(nullThrew152,
        "152: recovery is not indiscriminate suppression - a null source (an internal defect, not page input) still throws");
    Console.WriteLine("Declaration recovery (engine) checks passed");
}

// ---- 152 (continued). The same recovery through the page
// paths: parsed stylesheet, inline style attribute, CSSOM
// cssText, dynamic stylesheet insertion, and the full layout
// pass the capture path runs.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher152 = new Css152Fetcher();
    using var view152 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher152), fetcher152, networkGrant);
    string S152(string expr) => view152.Evaluate(expr)?.ToString() ?? "";
    await view152.NavigateAsync(new Uri("https://css152.test/"));
    await view152.RunScriptsAsync();
    Nct.Layout.Browser.LayoutResult? layout152 = null;
    Exception? error152 = null;
    try { layout152 = view152.Relayout(1280, 800); } catch (Exception ex) { error152 = ex; }
    Check(error152 is null && layout152 is not null,
        "152: a document carrying the live page's malformed inline styles lays out end to end (the capture path: cascade, boxes, geometry - was the FormatException)");
    Check(Cascade.LastInlineDiagnostics.Any(d => d.Contains("top:")),
        "152: the inline drops are recorded on the cascade's diagnostics surface (the miniplayer top: drop is named)");
    var doc152 = view152.Document!;
    (double X, double Y, double W, double H) Box152(string id)
    {
        var node = doc152.Descendants(doc152.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = layout152!.Fragments.First(f => f.SourceNodeId == node.Id).BorderBox;
        return (box.X, box.Y, box.Width, box.Height);
    }
    var ctl152 = Box152("ctl");
    var a152 = Box152("a");
    Check(Math.Abs(a152.W - 100) < 0.01 && Math.Abs(a152.X - ctl152.X) < 0.01 && Math.Abs(a152.Y - (ctl152.Y + ctl152.H)) < 0.01,
        "152: stylesheet recovery composes in layout - #a (empty top: in its rule) matches the all-valid control box-for-box: earlier top stands, left/width apply");
    Check(Math.Abs(Box152("b").W - 1264) < 0.01,
        "152: the miniplayer element lays out - NaNpx width drops at value resolution, so the box takes its auto width (1280px viewport minus body margins)");
    Check(Math.Abs(Box152("d").H - 33) < 0.01,
        "152: the rule after the bad-declaration rule applies in the live document (height 33px)");
    Check(S152("getComputedStyle(document.getElementById('a')).top") == "12px"
        && S152("getComputedStyle(document.getElementById('a')).left") == "20px"
        && S152("getComputedStyle(document.getElementById('b')).right") == "16px"
        && S152("getComputedStyle(document.getElementById('b')).top") == "",
        "152: computed style reads the recovered cascade - kept declarations read back, dropped ones read as unset");
    Check(Math.Abs(Box152("dyn").W - 90) < 0.01 && Math.Abs(Box152("dyn").X - Box152("host").X - 21) < 0.01,
        "152: a dynamically inserted stylesheet recovers the same way - its empty declaration drops, width/left apply (script-inserted sheet, collected after scripts)");
    // CSSOM cssText path: the same shape assigned through el.style.
    view152.Evaluate("var e = document.createElement('div'); e.id = 'e'; e.style.cssText = 'top:; left: 20px; width: 100px'; e.style.position = 'relative'; document.getElementById('host').appendChild(e); 'ok'");
    Nct.Layout.Browser.LayoutResult? layout152b = null;
    Exception? error152b = null;
    try { layout152b = view152.Relayout(1280, 800); } catch (Exception ex) { error152b = ex; }
    Check(error152b is null && layout152b is not null && S152("document.getElementById('e').style.left") == "20px" && S152("document.getElementById('e').style.top") == "",
        "152: the CSSOM cssText path - a cssText carrying an empty declaration is stored, reads back per-declaration, and lays out without throwing");
    var eNode152 = doc152.Descendants(doc152.DocumentNode).First(n => n.GetAttribute("id") == "e");
    var eBox152 = layout152b!.Fragments.First(f => f.SourceNodeId == eNode152.Id).BorderBox;
    var hostNode152 = doc152.Descendants(doc152.DocumentNode).First(n => n.GetAttribute("id") == "host");
    var hostBox152 = layout152b.Fragments.First(f => f.SourceNodeId == hostNode152.Id).BorderBox;
    Check(Math.Abs(eBox152.Width - 100) < 0.01 && Math.Abs(eBox152.X - hostBox152.X - 20) < 0.01,
        "152: the cssText element's box uses the surviving declarations (width 100px, left offset 20px)");
    Console.WriteLine("Declaration recovery (page paths) checks passed");
}
else Console.WriteLine("152: skipped (no Lexbor/JSC)");
    }

    // ==== 155: post-pass dynamic stylesheets ====
    internal static async Task Section155()
    {
// ==== 155: post-pass dynamic stylesheets ====
// The recorded follow-on to 154C: the pass's collections settle
// the links they fetch, but a link or <style> inserted AFTER the
// pass was never collected at all -- no fetch, no cascade entry,
// no event (kevlar's player-css link, inserted seconds after the
// pass, gates the player bootstrap's Promise.all). The dynamic
// path: the bindings forward mutation candidates at the
// post-operation boundary; the host reconciles each element
// against the document's current state, fetches through the
// checked transport, applies at document position, retracts on
// removal, and settles through the engine. Lifecycle semantics
// are Chrome-measured (CfT 158): removal mid-flight lands the
// completion inert; an href change opens a new cycle at once
// (the old sheet stays during the flight; success replaces,
// failure retracts); a rel toggle off retracts an idle sheet
// and back on refetches and refires; a dynamic sheet inserted
// before window load delays it.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher155 = new DS155Fetcher();
    using var view155 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher155), fetcher155, networkGrant);
    string S155(string expr) => view155.Evaluate(expr)?.ToString() ?? "";
    bool B155(string expr) => S155(expr) == "yes";
    async Task<bool> Wait155(string expr, int timeoutMs = 15000)
    {
        var sw155 = System.Diagnostics.Stopwatch.StartNew();
        while (sw155.ElapsedMilliseconds < timeoutMs)
        {
            view155.PumpScriptTasks();
            if (B155(expr)) return true;
            await Task.Delay(15);
        }
        return B155(expr);
    }
    async Task PumpFor155(int ms)
    {
        var sw155 = System.Diagnostics.Stopwatch.StartNew();
        while (sw155.ElapsedMilliseconds < ms) { view155.PumpScriptTasks(); await Task.Delay(15); }
    }
    int Count155(string path)
    {
        lock (fetcher155.Requests)
        {
            var n = 0;
            foreach (var r in fetcher155.Requests) if (r == path) n++;
            return n;
        }
    }
    async Task Load155(string url)
    {
        await view155.NavigateAsync(new Uri(url));
        await view155.RunScriptsAsync();
    }
    string Margin155() { view155.Relayout(1024); return S155("getComputedStyle(document.getElementById('t')).marginTop"); }

    // -- Post-pass link insertion: fetch, load, application.
    await Load155("https://example.com/ds155/main");
    view155.Evaluate("window.__base = getComputedStyle(document.getElementById('t')).marginTop;");
    view155.Evaluate("window.__l1 = window.__mk('/ds155/a.css'); document.head.appendChild(window.__l1);");
    Check(await Wait155("window.__s.loads.join(',') === '/ds155/a.css' ? 'yes' : 'no'"),
        "155: a post-pass stylesheet link fires load (the player-css shape, after the pass)");
    Check(Margin155() == "11px",
        "155: the post-pass sheet is applied to the cascade (margin-top 11px)");
    Check(Count155("/ds155/a.css") == 1,
        "155: the post-pass sheet was fetched exactly once");

    // -- Cascade position is the element's document position.
    await Load155("https://example.com/ds155/pos");
    Check(Margin155() == "22px",
        "155: position page baseline: the second static sheet wins (22px)");
    view155.Evaluate("var lg = window.__mk('/ds155/green.css'); document.head.insertBefore(lg, document.getElementById('s2'));");
    Check(await Wait155("window.__s.loads.indexOf('/ds155/green.css') >= 0 ? 'yes' : 'no'"),
        "155: a link inserted before a static sheet loads");
    Check(Margin155() == "22px",
        "155: a dynamic sheet inserted BEFORE a static sheet loses to it (document position, not arrival)");
    view155.Evaluate("var lo = window.__mk('/ds155/orange.css'); document.head.appendChild(lo);");
    Check(await Wait155("window.__s.loads.indexOf('/ds155/orange.css') >= 0 ? 'yes' : 'no'"),
        "155: a link appended after the static sheets loads");
    Check(Margin155() == "44px",
        "155: a dynamic sheet after the static sheets wins (44px)");

    // -- Inserted and removed before the fetch lands: Chrome
    // starts the fetch at insertion but the completion is inert
    // (no load, no application).
    await Load155("https://example.com/ds155/main");
    view155.Evaluate("window.__base = getComputedStyle(document.getElementById('t')).marginTop;");
    view155.Evaluate("var l3 = window.__mk('/ds155/slowred.css'); document.head.appendChild(l3); l3.remove();");
    await PumpFor155(1100);
    Check(B155("window.__s.loads.length === 0 && window.__s.errors.length === 0 ? 'yes' : 'no'"),
        "155: a link removed before its fetch lands fires neither load nor error");
    Check(Margin155() == S155("window.__base"),
        "155: a link removed before its fetch lands applies nothing");
    Check(Count155("/ds155/slowred.css") == 1,
        "155: the fetch still started at insertion (Chrome starts it too; the completion is what lands inert)");

    // -- Disconnected insertion: nothing until connected.
    view155.Evaluate("window.__holder = document.createElement('div'); window.__l4 = window.__mk('/ds155/d.css'); window.__holder.appendChild(window.__l4);");
    await PumpFor155(400);
    Check(Count155("/ds155/d.css") == 0 && B155("window.__s.loads.length === 0 ? 'yes' : 'no'"),
        "155: a link in a detached subtree is not fetched");
    view155.Evaluate("document.body.appendChild(window.__holder);");
    Check(await Wait155("window.__s.loads.join(',') === '/ds155/d.css' ? 'yes' : 'no'"),
        "155: connecting the subtree starts the fetch and fires load");
    Check(Margin155() == "14px",
        "155: the connected link's sheet applies (14px)");

    // -- href change: new cycle at once; the old sheet stays
    // during the flight; success replaces; failure retracts.
    await Load155("https://example.com/ds155/main");
    view155.Evaluate("window.__base = getComputedStyle(document.getElementById('t')).marginTop;");
    view155.Evaluate("window.__l5 = window.__mk('/ds155/h1.css'); document.head.appendChild(window.__l5);");
    Check(await Wait155("window.__s.loads.join(',') === '/ds155/h1.css' ? 'yes' : 'no'") && Margin155() == "15px",
        "155: the first href cycle loads and applies (15px)");
    view155.Evaluate("window.__l5.href = '/ds155/h2.css';");
    await PumpFor155(120);
    Check(Margin155() == "15px",
        "155: during the new href's flight the OLD sheet stays applied");
    Check(await Wait155("window.__s.loads.join(',') === '/ds155/h1.css,/ds155/h2.css' ? 'yes' : 'no'") && Margin155() == "16px",
        "155: the href change fires a second load and the new sheet replaces the old (16px)");
    view155.Evaluate("window.__l5.href = 'http://127.0.0.1:1/dead.css';");
    Check(await Wait155("window.__s.errors.join(',') === 'http://127.0.0.1:1/dead.css' ? 'yes' : 'no'"),
        "155: an href change to a failing URL fires error");
    Check(Margin155() == S155("window.__base"),
        "155: a failed href cycle retracts the old sheet (the element is left with none)");

    // -- Removal: after application retracts; before completion
    // lands inert (covered above for the same-task case; here
    // the removal is a separate operation mid-flight).
    await Load155("https://example.com/ds155/main");
    view155.Evaluate("window.__base = getComputedStyle(document.getElementById('t')).marginTop;");
    view155.Evaluate("window.__l6 = window.__mk('/ds155/r.css'); document.head.appendChild(window.__l6);");
    Check(await Wait155("window.__s.loads.join(',') === '/ds155/r.css' ? 'yes' : 'no'") && Margin155() == "17px",
        "155: the removal-case sheet loads and applies (17px)");
    view155.Evaluate("window.__l6.remove();");
    await PumpFor155(60);
    Check(Margin155() == S155("window.__base"),
        "155: removing an applied link retracts its sheet from the cascade");
    view155.Evaluate("var l6b = window.__mk('/ds155/rslow.css'); document.head.appendChild(l6b); l6b.remove();");
    await PumpFor155(1000);
    Check(B155("window.__s.loads.length === 1 && window.__s.errors.length === 0 ? 'yes' : 'no'"),
        "155: a link removed mid-flight (separate operation) never fires load");

    // -- The player-shaped gate: a load handler inserts a script
    // and a stylesheet link together and Promise.all()s them.
    await Load155("https://example.com/ds155/player");
    Check(await Wait155("window.__player === 'ready' ? 'yes' : 'no'"),
        "155: the player-shaped Promise.all(script load, link load) resolves READY");
    Check(Margin155() == "23px" && B155("window.__playerJs === true ? 'yes' : 'no'"),
        "155: the player sheet applied (23px) and the player script executed");

    // -- A dynamic <style>: its sheet joins the cascade at the
    // insertion drain; a text change replaces it; removal
    // retracts it. (Chrome applies a dynamic <style>
    // synchronously enough that a same-task computed read sees
    // it; here the cascade inputs update at the drain and the
    // computed reflection follows the product's standing
    // layout-snapshot model, as for every style mutation.)
    await Load155("https://example.com/ds155/main");
    view155.Evaluate("window.__base = getComputedStyle(document.getElementById('t')).marginTop;");
    view155.Evaluate("window.__st = document.createElement('style'); window.__st.textContent = '#t{margin-top:31px}'; document.head.appendChild(window.__st);");
    Check(Margin155() == "31px",
        "155: a dynamic <style> element's sheet joins the cascade (31px)");
    view155.Evaluate("window.__st.textContent = '#t{margin-top:32px}';");
    Check(Margin155() == "32px",
        "155: a <style> text change re-applies (32px)");
    view155.Evaluate("window.__st.remove();");
    Check(Margin155() == S155("window.__base"),
        "155: removing a dynamic <style> retracts its sheet");

    // -- Load delay: a sheet inserted by a DOMContentLoaded
    // handler holds window load until it lands; an insertion
    // after load restarts nothing.
    await Load155("https://example.com/ds155/delay");
    Check(B155("window.__counts.winload === 1 ? 'yes' : 'no'"),
        "155: the delay page's window load fires exactly once");
    Check(B155("window.__stamps.sheet > 0 && window.__stamps.winload >= window.__stamps.sheet ? 'yes' : 'no'"),
        "155: window load WAITED for the DOMContentLoaded-inserted sheet (its stamp precedes load's)");
    view155.Evaluate("var l9 = window.__mk('/ds155/a.css'); document.head.appendChild(l9);");
    Check(await Wait155("window.__s.loads.indexOf('/ds155/a.css') >= 0 ? 'yes' : 'no'"),
        "155: a post-load insertion still loads");
    await PumpFor155(300);
    Check(B155("window.__counts.winload === 1 ? 'yes' : 'no'"),
        "155: a post-load insertion does not re-fire window load");

    // -- rel toggle: off retracts an idle sheet; back on
    // refetches and fires load again (a new cycle).
    await Load155("https://example.com/ds155/main");
    view155.Evaluate("window.__base = getComputedStyle(document.getElementById('t')).marginTop;");
    view155.Evaluate("window.__l7 = window.__mk('/ds155/t.css'); document.head.appendChild(window.__l7);");
    Check(await Wait155("window.__s.loads.join(',') === '/ds155/t.css' ? 'yes' : 'no'") && Margin155() == "19px",
        "155: the rel-case sheet loads and applies (19px)");
    view155.Evaluate("window.__l7.rel = 'alternate';");
    await PumpFor155(60);
    Check(Margin155() == S155("window.__base"),
        "155: rel leaving 'stylesheet' retracts an applied, idle sheet");
    view155.Evaluate("window.__l7.rel = 'stylesheet';");
    Check(await Wait155("window.__s.loads.length === 2 ? 'yes' : 'no'") && Margin155() == "19px" && Count155("/ds155/t.css") == 2,
        "155: rel returning to 'stylesheet' refetches, re-applies and fires load again");
    Console.WriteLine("Post-pass dynamic stylesheet checks passed");
}
else Console.WriteLine("155: skipped (no Lexbor/JSC)");
    }

    // 158f: an empty-valued custom property is DEFINED.
    internal static async Task Section158f()
    {
    if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
    // 158f: an empty-valued custom property is DEFINED.
    using var server158f = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok158"));
    server158f.SetRoot("""
        <html><head><title>158f</title><style>
        body { margin: 0; }
        .pm { margin-top: var(--eh, 56px); height: 10px; }
        #anc1, #anc2, #anc3 { overflow: hidden; }
        .after { height: 5px; }
        #anc1 { --eh:; }
        #anc2 { --eh: 40px; }
        </style></head><body>
        <div id="anc1"><div class="pm" id="pm1"></div><div class="after" id="af1"></div></div>
        <div id="anc2"><div class="pm" id="pm2"></div><div class="after" id="af2"></div></div>
        <div id="anc3"><div class="pm" id="pm3"></div><div class="after" id="af3"></div></div>
        </body></html>
        """);
    var fetcher158f = new PageFetcher();
    using var view158f = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher158f), fetcher158f, networkGrant);
    await view158f.NavigateAsync(new Uri($"http://127.0.0.1:{server158f.Port}/"));
    await view158f.RunScriptsAsync();
    view158f.Relayout(1024, 800);
    double Gap158f(string pm, string anc) =>
        (view158f.Evaluate($"document.getElementById('{pm}').getBoundingClientRect().top") is double a ? a : -999)
        - (view158f.Evaluate($"document.getElementById('{anc}').getBoundingClientRect().top") is double b ? b : -999);
    Check(Gap158f("pm1", "anc1") == 0,
        "158f: var(--eh, 56px) with --eh defined EMPTY substitutes the empty value - the margin is invalid at computed-value time (gap 0, Chrome-measured; pre-fix the fallback made it 56)");
    Check(Gap158f("pm2", "anc2") == 40,
        "158f: var(--eh, 56px) with --eh:40px uses the value (gap 40)");
    Check(Gap158f("pm3", "anc3") == 56,
        "158f: var(--eh, 56px) with --eh undefined takes the fallback (gap 56)");
    }
    }

    // 160: CSS-wide keywords (inherit / initial / unset) resolve at
    internal static async Task Section160()
    {
// 160: CSS-wide keywords (inherit / initial / unset) resolve at
// computed-value time in the cascade, for every property. The
// kevlar symptom: the stamped icon svg's component CSS sets
// display:inherit; unresolved, the keyword reached box
// generation, whose display table has no keyword entry, and the
// svg silently lost its box while its wrapper span and div boxed
// normally (live: 14 stamped svgs in the DOM, zero in layout).
// Chrome resolves the keyword to the parent's computed display.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server160 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok160"));
    server160.SetRoot("""
        <html><head><title>160</title><style>
        #p160 { display: block; width: 120px; color: rgb(1, 2, 3); margin-top: 7px; }
        #k160 { display: inherit; width: 24px; height: 24px; }
        #s160 { width: 100%; height: 100%; }
        #w160 { width: inherit; }
        #u160a { color: unset; }
        #u160b { display: unset; }
        #i160 { display: initial; }
        #f160 { display: var(--missing160, inherit); }
        #m160 { margin: inherit; }
        #flex160 { display: inline-flex; }
        #fk160 { display: inherit; }
        </style></head><body>
        <div id="p160">
          <div id="k160"><svg id="s160" viewBox="0 0 24 24" width="24" height="24"><path d="M0 0h4v4H0z"/></svg></div>
          <div id="w160"></div>
          <div id="u160a"></div>
          <svg id="u160b" viewBox="0 0 24 24" width="24" height="24"></svg>
          <span id="i160"></span>
          <div id="f160"></div>
          <div id="m160"></div>
          <div id="flex160"><span id="fk160"></span></div>
        </div>
        </body></html>
        """);
    var fetcher160 = new PageFetcher();
    using var view160 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher160), fetcher160, networkGrant);
    await view160.NavigateAsync(new Uri($"http://127.0.0.1:{server160.Port}/"));
    await view160.RunScriptsAsync();
    string S160(string script) { try { return view160.Evaluate(script)?.ToString() ?? ""; } catch { return ""; } }
    bool B160(string s) => S160(s) == "yes";
    Check(B160("getComputedStyle(document.getElementById('k160')).display === 'block' ? 'yes' : 'no'"),
        "160: display:inherit computes to the parent's display (pre-fix: the literal keyword 'inherit')");
    Check(B160("(function(){ var s = document.getElementById('s160'); return (s.clientWidth === 24 && s.clientHeight === 24) ? 'yes' : 'no'; })()"),
        "160: the svg under a display:inherit parent has a layout box (the kevlar stamped-icon shape)");
    Check(B160("getComputedStyle(document.getElementById('w160')).width === '120px' ? 'yes' : 'no'"),
        "160: width:inherit takes the parent's computed width on a non-inherited property");
    Check(B160("getComputedStyle(document.getElementById('u160a')).color.replace(/\\s/g, '') === 'rgb(1,2,3)' ? 'yes' : 'no'"),
        "160: color:unset inherits (color is an inherited property)");
    Check(B160("(function(){ var cs = getComputedStyle(document.getElementById('u160b')); return (cs.display !== 'unset' && cs.display !== 'inherit' && document.getElementById('u160b').clientWidth === 24) ? 'yes' : 'no'; })()"),
        "160: display:unset resolves off the keyword to the initial value; the replaced element boxes at its attribute size (the style API returns '' for an undeclared display -- its standing initial-value coverage, not the keyword)");
    Check(B160("getComputedStyle(document.getElementById('i160')).display !== 'initial' ? 'yes' : 'no'"),
        "160: display:initial resolves off the keyword to the initial value");
    Check(B160("getComputedStyle(document.getElementById('f160')).display === 'block' ? 'yes' : 'no'"),
        "160: a keyword arriving through var() fallback substitution resolves the same way");
    Check(B160("getComputedStyle(document.getElementById('m160')).marginTop === '7px' ? 'yes' : 'no'"),
        "160: the margin:inherit shorthand applies the keyword to its longhands");
    Check(B160("getComputedStyle(document.getElementById('fk160')).display === 'inline-flex' ? 'yes' : 'no'"),
        "160: display:inherit under an inline-flex parent resolves to inline-flex");

    Console.WriteLine("CSS-wide keyword checks passed");
}
else Console.WriteLine("160: skipped (no Lexbor/JSC)");
    }

    // ---- 174. Unimplemented display values are dropped by the
    internal static async Task Section174()
    {
// ---- 174. Unimplemented display values are dropped by the
// cascade; flow-root is implemented (simple-first geometry
// stage, step 2, cluster K2 tranche 2: the Wikipedia mass).
// Box generation's kind table defaulted every display value it
// did not recognize to an inline box, so an h2 with
// display:flow-root (valid CSS; MediaWiki sets it on every
// heading) laid out as an inline box: its height came from font
// metrics alone and the block's line-height never applied
// (fixture-pinned: 30.68px against Chrome's 36.05px on the
// reduced heading). The cascade now drops a display declaration
// whose value the engine does not implement -- the CSS
// error-handling rule, and what a browser does with an
// unsupported value -- so the next declaration (typically the
// UA sheet's) stands; flow-root itself is implemented as the
// block box it is, and the two-value display syntax normalizes
// to its legacy single-keyword form.
{
    var doc174 = new BrowserDocument();
    var body174 = doc174.CreateElement("body");
    doc174.Insert(doc174.DocumentNode, body174);
    var div174 = doc174.CreateElement("div");
    doc174.Insert(body174, div174);
    var span174 = doc174.CreateElement("span");
    doc174.Insert(body174, span174);
    string? DisplayOf174(string css, bool span)
    {
        var sheets = new[] { CssStylesheet.CreateUserAgent(), CssStylesheetParser.Parse(css) };
        var styles = Cascade.Compute(doc174, sheets);
        return styles[(span ? span174 : div174).Id].Get("display");
    }
    Check(DisplayOf174("div { display: flow-root }", false) == "flow-root",
        "174: display:flow-root computes to flow-root (implemented as a block box)");
    Check(DisplayOf174("div { display: run-in }", false) == "block",
        "174: display:run-in is dropped by the cascade and the UA block stands");
    Check(DisplayOf174("div { display: banana }", false) == "block",
        "174: an unknown display value is dropped and the UA block stands");
    Check(DisplayOf174("span { display: banana }", true) is null,
        "174: an unknown display value on a span is dropped (no UA display: inline stands)");
    Check(DisplayOf174("div { display: block flow-root }", false) == "flow-root",
        "174: the two-value form block flow-root normalizes to flow-root");
    Check(DisplayOf174("span { display: inline flow-root }", true) == "inline-block",
        "174: the two-value form inline flow-root normalizes to inline-block");
    var sheet174 = CssStylesheetParser.Parse("@supports (display: flow-root) { div { width: 111px } }");
    Check(Cascade.Compute(doc174, sheet174)[div174.Id].Get("width") == "111px",
        "174: @supports (display: flow-root) applies now that the value is implemented");
    Console.WriteLine("display value checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server174 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok174"));
    server174.SetRoot("""
        <html><head><title>174</title><style>
        body { margin: 0; font-family: Arial, sans-serif; }
        #fr { display: flow-root; font-size: 20px; line-height: 2; }
        #ri { display: run-in; font-size: 20px; line-height: 2; }
        #bn { display: banana; font-size: 20px; line-height: 2; }
        </style></head>
        <body><h2 id="fr">Flow root heading</h2><div id="ri">Run in div</div><div id="bn">Banana div</div></body></html>
        """);
    var fetcher174 = new PageFetcher();
    using var view174 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher174), fetcher174, networkGrant);
    await view174.NavigateAsync(new Uri($"http://127.0.0.1:{server174.Port}/"));
    double Height174(string id) => double.Parse((string)view174.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), System.Globalization.CultureInfo.InvariantCulture);
    Check(Math.Abs(Height174("fr") - 40) < 0.6, $"174: a flow-root heading lays out as a block box (line-height applies; height {Height174("fr")}, want 40)");
    Check(Math.Abs(Height174("ri") - 40) < 0.6, $"174: a run-in div keeps its UA block layout (height {Height174("ri")}, want 40)");
    Check(Math.Abs(Height174("bn") - 40) < 0.6, $"174: a div with an unknown display value keeps its UA block layout (height {Height174("bn")}, want 40)");
    Console.WriteLine("display layout checks passed");
}
else Console.WriteLine("174: layout part skipped (no Lexbor/JSC)");
    }

    // ---- 191. @import: imported stylesheets are fetched and
    internal static async Task Section191()
    {
// ---- 191. @import: imported stylesheets are fetched and
// spliced in at the import position (simple-first geometry
// stage, step 2, cluster K5: kernel.org's styling arrives
// through main.css's @import of normalize.css, which the
// parser skipped with a diagnostic, so the imported rules
// never applied -- the census signature was the surviving UA
// body margin, every kernel box displaced). The rule (CSS
// Cascading 5): an @import in its valid position -- ahead of
// every other rule except @charset rules and @layer
// statements -- pulls its sheet in at that position; the
// imported sheet resolves against the importing sheet's URL
// (the document's, for an inline <style>), is parsed under
// the import's layer / supports / media conditions, and its
// @font-face rules keep their declaring sheet's URL for
// source resolution (the section-173 rule, one level down).
// Imports after other rules, or inside blocks, are ignored
// and never fetched; nested imports recurse; a URL already
// on the import chain is cut. The geometry expectations
// below were measured against Chrome 158 on these fixture
// shapes through the controlled comparison instrument.
{
    // The parser contract, without a page: recording, the
    // valid-position window, condition stamping, splicing.
    var probe191 = CssStylesheetParser.Parse("@import \"a191.css\" layer(imp) supports(display: block) screen and (min-width: 100px); div { width: 1px }");
    Check(probe191.Imports.Count == 1 && probe191.Imports[0].Url == "a191.css" && probe191.Imports[0].Layer == "imp"
        && probe191.Imports[0].Supports is { Satisfied: true } && probe191.Imports[0].Media is not null,
        "191: a valid @import is recorded with its layer, supports and media conditions");
    Check(probe191.Rules.Count == 1 && probe191.Diagnostics.Any(d => d.Contains("@import not resolved")),
        "191: a parse without an import resolver records the import and diagnoses it unresolved");
    var late191 = CssStylesheetParser.Parse("div { width: 1px } @import \"a191.css\";");
    Check(late191.Imports.Count == 0 && late191.Diagnostics.Any(d => d.Contains("must precede")),
        "191: an @import after a style rule is ignored and diagnosed");
    var block191 = CssStylesheetParser.Parse("@media screen { @import \"a191.css\"; }");
    Check(block191.Imports.Count == 0 && block191.Diagnostics.Any(d => d.Contains("top level")),
        "191: an @import inside a block is ignored and diagnosed");
    var layerImport191 = new CssImportRule("l191.css", "imp", null, null);
    var layered191 = CssStylesheetParser.ParseImported("#lz { width: 44px }", new Uri("https://p191.test/css/l191.css"), layerImport191, null);
    Check(layered191.Rules.Count == 1 && layered191.Rules[0].Layer == "imp" && layered191.LayerOrder.Contains("imp"),
        "191: ParseImported stamps the import's layer on its rules and registers it first in the layer order");
    var mediaImport191 = new CssImportRule("m191.css", null, null, CssStylesheetParser.TryParseMediaCondition("print"));
    var medial191 = CssStylesheetParser.ParseImported("#mm { width: 1px }", new Uri("https://p191.test/css/m191.css"), mediaImport191, null);
    Check(medial191.Rules.Count == 1 && medial191.Rules[0].Media is { } media191 && !new CssMediaContext(1280, 800).Matches(media191),
        "191: ParseImported stamps the import's media condition (print does not match a screen context)");
    var spliced191 = CssStylesheetParser.Parse("@import \"a191.css\"; div { width: 20px }", new Uri("https://p191.test/css/host.css"),
        import => import.Url == "a191.css" ? CssStylesheetParser.Parse("div { width: 10px; height: 7px }") : null);
    var doc191 = new BrowserDocument();
    var body191 = doc191.CreateElement("body");
    doc191.Insert(doc191.DocumentNode, body191);
    var div191 = doc191.CreateElement("div");
    doc191.Insert(body191, div191);
    var styles191 = Cascade.Compute(doc191, new[] { spliced191 });
    Check(styles191[div191.Id].Get("width") == "20px" && styles191[div191.Id].Get("height") == "7px",
        "191: a resolved import splices at its position -- the importing sheet's later rule wins the tie, the imported rule's other property stands");
    var faceSheet191 = CssStylesheetParser.Parse("@font-face { font-family: 'F191'; src: url('f.woff2'); }", new Uri("https://p191.test/css/deep/s.css"));
    Check(faceSheet191.FontFaces.Count == 1 && faceSheet191.FontFaces[0].BaseUri == new Uri("https://p191.test/css/deep/s.css"),
        "191: a parsed @font-face rule carries its declaring sheet's URL");
    Console.WriteLine("import parser checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher191 = new Import191Fetcher();
    using var view191 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher191), fetcher191, networkGrant);
    double Rect191(string id, string dim) => double.Parse((string)view191.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    int Count191(string path) { lock (fetcher191.RequestedPaths) return fetcher191.RequestedPaths.Count(p => p == path); }
    await view191.NavigateAsync(new Uri("https://import191.test/"));
    await view191.RunScriptsAsync();
    async Task<bool> F191Until(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)view191.Evaluate(expr) == true) return true; } catch { }
            view191.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    var fonts191 = await F191Until("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family] = f.status; }); return m['K191Face'] === 'loaded'; })()");
    view191.Relayout(1280, 800);
    Check(Math.Abs(Rect191("b", "top")) < 0.6 && Math.Abs(Rect191("b", "height") - 30) < 0.6,
        $"191: the imported sheet applies -- body margin gone, #b at top {Rect191("b", "top")} height {Rect191("b", "height")} (want 0/30; the kernel.org signature)");
    Check(Math.Abs(Rect191("a", "top") - 30) < 0.6 && Math.Abs(Rect191("a", "height") - 10) < 0.6,
        $"191: the importing sheet's own rule still applies after the import (#a top {Rect191("a", "top")}, want 30)");
    Check(Math.Abs(Rect191("x", "width") - 200) < 0.6 && Math.Abs(Rect191("x", "height") - 40) < 0.6,
        $"191: import order -- the importing sheet's later rule wins the tie, the imported height stands (#x {Rect191("x", "width")}x{Rect191("x", "height")}, want 200x40)");
    Check(Math.Abs(Rect191("y", "width") - 99) < 0.6 && Math.Abs(Rect191("y", "height") - 20) < 0.6,
        $"191: a later document sheet beats the imported rules (#y width {Rect191("y", "width")}, want 99)");
    Check(Math.Abs(Rect191("m", "height") - 22) < 0.6,
        $"191: a media-qualified import applies only when its condition matches (#m height {Rect191("m", "height")} at 1280 wide, want 22)");
    Check(Math.Abs(Rect191("n", "height") - 44) < 0.6 && Math.Abs(Rect191("n2", "height") - 15) < 0.6,
        $"191: nested imports are followed (#n {Rect191("n", "height")}, #n2 {Rect191("n2", "height")}, want 44/15)");
    Check(Math.Abs(Rect191("ca", "height") - 11) < 0.6 && Math.Abs(Rect191("cb", "height") - 13) < 0.6
        && Count191("/css/ca.css") >= 1 && Count191("/css/ca.css") == Count191("/css/cb.css"),
        $"191: a cyclic import is cut and both sheets' own rules apply (#ca {Rect191("ca", "height")}, #cb {Rect191("cb", "height")}; ca fetched {Count191("/css/ca.css")}x, cb {Count191("/css/cb.css")}x)");
    Check(Math.Abs(Rect191("l", "height") - 10) < 0.6 && Count191("/css/late-imp.css") == 0,
        $"191: a late @import is ignored and never fetched (#l height {Rect191("l", "height")}, want 10)");
    Check(Math.Abs(Rect191("q", "width") - 66) < 0.6 && Math.Abs(Rect191("q", "height") - 12) < 0.6,
        $"191: an @layer statement may precede an import (#q {Rect191("q", "width")}x{Rect191("q", "height")}, want 66x12)");
    Check(Math.Abs(Rect191("r", "height") - 5) < 0.6 && Count191("/css/late2.css") == 0,
        $"191: an @layer block closes the import window (#r height {Rect191("r", "height")}, want 5; the import was never fetched)");
    Check(Math.Abs(Rect191("s", "height") - 21) < 0.6 && Math.Abs(Rect191("s", "width") - 88) > 1,
        $"191: a supports-qualified import applies only when its condition holds (#s {Rect191("s", "width")}x{Rect191("s", "height")}, want height 21 and no 88px width)");
    Check(Math.Abs(Rect191("z", "height") - 33) < 0.6 && Math.Abs(Rect191("z", "width") - 44) < 0.6,
        $"191: a layered import loses to the importing sheet's unlayered rule but keeps its other property (#z {Rect191("z", "width")}x{Rect191("z", "height")}, want 44x33)");
    Check(Math.Abs(Rect191("inl", "height") - 17) < 0.6,
        $"191: an inline <style> import resolves against the document and applies (#inl height {Rect191("inl", "height")}, want 17)");
    Check(Math.Abs(Rect191("gone", "height") - 14) < 0.6 && view191.StyleDiagnostics.Any(d => d.Contains("@import not loaded") && d.Contains("gone.css")),
        $"191: a 404 import splices nothing, diagnoses, and the importing sheet's own rules stand (#gone height {Rect191("gone", "height")}, want 14)");
    Check(fonts191 && Count191("/css/fonts/ahem.woff2") >= 1 && Count191("/fonts/ahem.woff2") == 0,
        "191: an imported sheet's @font-face loads, its source resolved against the imported sheet (K191Face loaded; /css/fonts/ahem.woff2 requested, /fonts/ahem.woff2 never)");
    var layout191 = view191.Relayout(1280, 800)!;
    var fp191 = view191.Document!.Descendants(view191.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == "fp");
    var fpText191 = fp191.Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
    var fpWidth191 = layout191.Fragments.First(f => f.SourceNodeId == fpText191).BorderBox.Width;
    Check(Math.Abs(fpWidth191 - 32) < 0.01, $"191: text in the imported sheet's face measures with the face's own metric ('XX' at 16px = 32; got {fpWidth191})");
    view191.Relayout(2400, 900);
    Check(Math.Abs(Rect191("m", "height") - 70) < 0.6 && Math.Abs(Rect191("m", "width") - 70) < 0.6,
        $"191: at 2400 wide the wide media import takes over (#m {Rect191("m", "width")}x{Rect191("m", "height")}, want 70x70)");
    Console.WriteLine("import expansion checks passed");
}
else Console.WriteLine("191: skipped (no Lexbor/JSC)");
    }

    // ---- 192. SVG-as-image carries its own cascade (simple-first
    internal static async Task Section192()
    {
// ---- 192. SVG-as-image carries its own cascade (simple-first
// geometry stage, step 2, cluster K6: sqlite.org's header logo,
// an Inkscape-exported banner whose paint lives entirely in
// style attributes, painted solid black under a correct box).
// Section 65's rasterizer handed SvgPainter an empty style map,
// so an SVG image document got no cascade at all: style
// attributes and <style> elements were dropped and every shape
// fell back to the SVG initial values (fill black, stroke
// none). The rasterizer now cascades the image document itself
// -- UA sheet, its <style> elements, its elements' style
// attributes -- with the raster size as the media viewport, the
// treatment a child frame's document gets; presentation
// attributes still carry whatever the cascade leaves unset.
// Expectations measured against Chrome 158 on these shapes
// through the controlled instrument (pixel samples).
if (LexborHtmlParser.IsAvailable)
{
    var svgStyleFetch = new SvgStyleImgFetcher();
    using var svgStyleView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), svgStyleFetch), svgStyleFetch, networkGrant);
    await svgStyleView.NavigateAsync(new Uri("https://svgstyle.test/"));
    for (int i = 0; i < 200 && svgStyleView.ImageCount < 6; i++) await Task.Delay(50);
    Check(svgStyleView.ImageCount == 6, $"192: all six SVG images land (count {svgStyleView.ImageCount})");
    svgStyleView.Relayout(800, 600);
    var svgStyleBoxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var img in svgStyleView.Document!.Descendants(svgStyleView.Document.DocumentNode).Where(n => n.Name == "img"))
        svgStyleBoxes[img.GetAttribute("src")!] = svgStyleView.Layout!.Fragments.First(f => f.SourceNodeId == img.Id && f.Text is null).BorderBox;
    Check(Math.Abs(svgStyleBoxes["styled.svg"].Width - 100) < 0.6 && Math.Abs(svgStyleBoxes["styled.svg"].Height - 60) < 0.6,
        $"192: the styled SVG's box is its attribute size (box {svgStyleBoxes["styled.svg"].Width}x{svgStyleBoxes["styled.svg"].Height})");
    using var svgStyleSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    svgStyleView.Paint(svgStyleSurface.Canvas, 800);
    svgStyleSurface.Canvas.Flush();
    using var svgStyleSnapshot = svgStyleSurface.Snapshot();
    using var svgStyleBitmap = SkiaSharp.SKBitmap.FromImage(svgStyleSnapshot);
    SkiaSharp.SKColor Px192(string src, double dx, double dy) => svgStyleBitmap.GetPixel((int)(svgStyleBoxes[src].X + dx), (int)(svgStyleBoxes[src].Y + dy));
    var attrPx192 = Px192("attr.svg", 50, 30);
    Check(attrPx192.Red > 200 && attrPx192.Green < 60 && attrPx192.Blue < 60, $"192: a presentation-attribute fill still paints (pixel {attrPx192})");
    var styledPx192 = Px192("styled.svg", 50, 30);
    Check(styledPx192.Green > 200 && styledPx192.Red < 60 && styledPx192.Blue < 60, $"192: a style-attribute fill paints, not the black initial value (pixel {styledPx192})");
    var sheetPx192 = Px192("sheet.svg", 50, 30);
    Check(sheetPx192.Blue > 200 && sheetPx192.Red < 60 && sheetPx192.Green < 60, $"192: a <style> element rule in the image document paints (pixel {sheetPx192})");
    var inheritPx192 = Px192("inherit.svg", 50, 30);
    Check(inheritPx192.Red > 200 && inheritPx192.Blue > 200 && inheritPx192.Green < 60, $"192: a style-attribute fill on a <g> reaches its children (pixel {inheritPx192})");
    var orderPx192 = Px192("order.svg", 50, 30);
    Check(orderPx192.Green > 200 && orderPx192.Blue > 200 && orderPx192.Red < 60, $"192: the style attribute beats the presentation attribute (pixel {orderPx192})");
    var strokeEdgePx192 = Px192("stroke.svg", 5, 30);
    Check(strokeEdgePx192.Red > 200 && strokeEdgePx192.Green < 60 && strokeEdgePx192.Blue < 60, $"192: a style-attribute stroke paints (pixel {strokeEdgePx192})");
    var strokeInPx192 = Px192("stroke.svg", 50, 30);
    Check(strokeInPx192.Red > 240 && strokeInPx192.Green > 240 && strokeInPx192.Blue > 240, $"192: fill:none in a style attribute leaves the interior unpainted (pixel {strokeInPx192})");
    Console.WriteLine("Browser SVG-image style checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - SVG-image style checks not run");
    }

    // ---- 197. Nested @import conditions propagate (simple-first
    internal static async Task Section197()
    {
// ---- 197. Nested @import conditions propagate (simple-first
// geometry stage, bounded correctness block, item 3; the
// generalisation gate's Q2). An import nested inside a
// conditioned import lost the enclosing condition at the
// second level: the inner import was recorded bare, so the
// inner sheet was parsed under its own (empty) context and
// its rules applied unconditionally -- the gate's fixtures
// read 333x33 and 111x11 where Chrome applies nothing
// (1264 wide). The parser now composes every import it
// records or hands to a resolver with the conditional
// context the import's own sheet was parsed under
// (CssImportRule.ComposeInside: media and supports
// AND-combine, layers nest as dotted paths), so the record a
// resolver receives IS the complete provenance + condition
// context at any depth, and ParseImported under it carries
// the conditions onto every rule, font face and keyframes
// segment the expansion produces. Font faces gained the
// context fields they never had (a face under a failing
// condition was collected and fetched unconditionally); the
// host now skips fetching/registering such faces, leaving
// their FontFaceSet entries unloaded. Keyframes segments
// carry their composed import context through collection,
// and the keyframes parser gates on it (and on @media /
// @supports wrappers inside a text).
{
    var innerText197 = "#t { width: 333px; }";
    var midText197 = "@import \"inner.css\"; #m { height: 21px; }";
    CssStylesheet? Resolve197(CssImportRule import) => import.Url switch
    {
        "mid.css" => CssStylesheetParser.ParseImported(midText197, new Uri("https://imp197.test/mid.css"), import, Resolve197),
        "inner.css" => CssStylesheetParser.ParseImported(innerText197, new Uri("https://imp197.test/inner.css"), import, null),
        _ => null,
    };
    var mediaSheet197 = CssStylesheetParser.Parse("@import \"mid.css\" (max-width: 100px);", new Uri("https://imp197.test/main.css"), Resolve197);
    var tRule197 = mediaSheet197.Rules.Single(r => r.Declarations.Any(d => d.Property == "width"));
    Check(tRule197.Media is { } tMedia197 && !new CssMediaContext(1280, 800).Matches(tMedia197) && new CssMediaContext(50, 800).Matches(tMedia197),
        "197: a nested import's rules carry the enclosing import's media condition, composed at the second level");
    var mRule197 = mediaSheet197.Rules.Single(r => r.Declarations.Any(d => d.Property == "height"));
    Check(mRule197.Media is { } mMedia197 && !new CssMediaContext(1280, 800).Matches(mMedia197),
        "197: the mid sheet's own rules keep the same condition (the composition is uniform at every level)");
    var supSheet197 = CssStylesheetParser.Parse("@import \"mid.css\" supports(not (display: block));", new Uri("https://imp197.test/main.css"), Resolve197);
    var tSup197 = supSheet197.Rules.Single(r => r.Declarations.Any(d => d.Property == "width"));
    Check(tSup197.Supports is { Satisfied: false },
        "197: a nested import's rules carry the enclosing import's supports condition (unsatisfied here)");
    var layerSheet197 = CssStylesheetParser.Parse("@import \"mid.css\" layer(outer);", new Uri("https://imp197.test/main.css"),
        import => import.Url == "mid.css"
            ? CssStylesheetParser.ParseImported("@import \"inner.css\" layer(inner); #m { height: 21px; }", new Uri("https://imp197.test/mid.css"), import,
                inner => CssStylesheetParser.ParseImported(innerText197, new Uri("https://imp197.test/inner.css"), inner, null))
            : null);
    var tLayer197 = layerSheet197.Rules.Single(r => r.Declarations.Any(d => d.Property == "width"));
    var mLayer197 = layerSheet197.Rules.Single(r => r.Declarations.Any(d => d.Property == "height"));
    Check(tLayer197.Layer == "outer.inner" && mLayer197.Layer == "outer",
        $"197: layers compose as nested paths across imports (inner rules read {tLayer197.Layer}, mid's own {mLayer197.Layer})");
    var probe197 = CssStylesheetParser.ParseImported(midText197, new Uri("https://imp197.test/mid.css"),
        new CssImportRule("mid.css", null, null, CssStylesheetParser.TryParseMediaCondition("(max-width: 100px)")), null);
    Check(probe197.Imports.Count == 1 && probe197.Imports[0].Media is { } recMedia197 && !new CssMediaContext(1280, 800).Matches(recMedia197),
        "197: an imported sheet records its own imports composed with the context it was parsed under");
    var faceSheet197 = CssStylesheetParser.Parse("@media (max-width: 100px) { @font-face { font-family: 'F197'; src: url('f.woff2'); } }", new Uri("https://imp197.test/s.css"));
    Check(faceSheet197.FontFaces.Count == 1 && faceSheet197.FontFaces[0].Media is { } faceMedia197 && !new CssMediaContext(1280, 800).Matches(faceMedia197),
        "197: a @font-face inside @media carries the condition on the rule");
    var faceImport197 = CssStylesheetParser.Parse("@import \"fmid.css\" (max-width: 100px);", new Uri("https://imp197.test/main.css"),
        import => CssStylesheetParser.ParseImported("@font-face { font-family: 'F197B'; src: url('f.woff2'); }", new Uri("https://imp197.test/fmid.css"), import, null));
    Check(faceImport197.FontFaces.Count == 1 && faceImport197.FontFaces[0].Media is { } fiMedia197 && !new CssMediaContext(1280, 800).Matches(fiMedia197),
        "197: a @font-face in an imported sheet carries the import's condition");
    Console.WriteLine("nested import condition checks passed");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher197 = new Import197Fetcher();
    using var view197 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher197), fetcher197, networkGrant);
    double Rect197(string id, string dim) => double.Parse((string)view197.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().{dim})"), CultureInfo.InvariantCulture);
    await view197.NavigateAsync(new Uri("https://imp197.test/"));
    view197.Relayout(1280, 800);
    Check(Rect197("t", "width") > 1000 && Math.Abs(Rect197("t", "height") - 18) < 1.6,
        $"197: the false-media chain applies nothing at the second level (#t {Rect197("t", "width")}x{Rect197("t", "height")}, Chrome 1264x18; the inner rules used to apply at 333x33)");
    Check(Rect197("t3", "width") > 1000,
        $"197: the false-supports chain applies nothing at the second level (#t3 width {Rect197("t3", "width")}, Chrome 1264; the inner rules used to apply at 111)");
    Check(Math.Abs(Rect197("t2", "width") - 222) < 0.6 && Math.Abs(Rect197("t2", "height") - 22) < 0.6,
        $"197: the true-condition control chain still applies (#t2 {Rect197("t2", "width")}x{Rect197("t2", "height")}, want 222x22)");
    await view197.NavigateAsync(new Uri("https://imp197.test/font.html"));
    await view197.RunScriptsAsync();
    async Task<bool> F197Until(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)view197.Evaluate(expr) == true) return true; } catch { }
            view197.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    var ctlLoaded197 = await F197Until("(function(){ var m = {}; document.fonts.forEach(function(f){ m[f.family] = f.status; }); return m['Ctl197'] === 'loaded'; })()");
    Check(ctlLoaded197, "197: the unconditional face loads (the font collection ran)");
    int CondFetches197() { lock (fetcher197.RequestedPaths) return fetcher197.RequestedPaths.Count(p => p == "/fonts/cond.woff2"); }
    Check(CondFetches197() == 0, $"197: the face under the false nested media is never fetched (fetched {CondFetches197()}x)");
    var condStatus197 = (string)view197.Evaluate("(function(){ var s = 'absent'; document.fonts.forEach(function(f){ if (f.family === 'Cond197') s = f.status; }); return s; })()");
    Check(condStatus197 == "unloaded", $"197: the conditioned face stays in the set, unloaded (read {condStatus197})");
    var clock197 = new ManualClock();
    using var animView197 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher197), fetcher197, networkGrant);
    animView197.SetAnimationClock(clock197);
    await animView197.NavigateAsync(new Uri("https://imp197.test/anim.html"));
    animView197.Relayout(1280, 800);
    var bNode197 = animView197.Document!.GetElementById("b")!;
    var cNode197 = animView197.Document!.GetElementById("c2")!;
    Check(animView197.GetPageAnimations(bNode197.Id, false).Count == 0 && (animView197.GetAnimatedProperty(bNode197.Id, "width") ?? "") == "50px",
        $"197: keyframes defined through the false-media import chain do not resolve (animations listed: {animView197.GetPageAnimations(bNode197.Id, false).Count}, width {animView197.GetAnimatedProperty(bNode197.Id, "width") ?? "<null>"}, want none/50px)");
    Check(animView197.GetPageAnimations(cNode197.Id, false).Count == 1 && (animView197.GetAnimatedProperty(cNode197.Id, "width") ?? "") == "100px",
        $"197: keyframes through the true-condition chain resolve and run (animations listed: {animView197.GetPageAnimations(cNode197.Id, false).Count}, width {animView197.GetAnimatedProperty(cNode197.Id, "width") ?? "<null>"}, want 1/100px)");
    Console.WriteLine("nested import page checks passed");
}
else Console.WriteLine("197: skipped (no Lexbor/JSC)");
// ---------------------------------------------------------------------
    }

    // 199: Final-response-URI stylesheet base + font dedup key
    internal static async Task Section199()
    {
// 199: Final-response-URI stylesheet base + font dedup key
// (simple-first geometry stage, bounded correctness block
// item 5). A stylesheet's base is its FINAL response URI
// after redirects (CSSOM / Fetch): the probe (a sheet at
// /redir/main.css answering 302 to /real/main.css, whose
// relative @import names different files in the two
// directories) read 222 in Chrome -- the import resolved
// against /real/ -- and 111 in NCT, which parsed the sheet
// under the REQUEST uri. Every fetched-sheet parse now takes
// FetchedPage.FinalUri as the sheet uri (collection, import
// expansion, dynamic links, child frames). And the section
// 173 font dedup key gains the stylesheet base: the same
// family declared with the same relative source under two
// different bases is two faces (the FontFacesFetched key and
// the FontFaceSet entry identity both carry the rule's
// stamped BaseUri now).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var fetcher199 = new Redirect199Fetcher();
    using var view199 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher199), fetcher199, networkGrant);
    await view199.NavigateAsync(new Uri("http://base199.test/"));
    await view199.RunScriptsAsync();
    var tWidth199 = double.Parse((string)view199.Evaluate("String(document.getElementById('t').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    Check(tWidth199 == 222, $"199: the redirected sheet's relative import resolves against the FINAL response URI (#t width {tWidth199}, want 222; the request base reads 111)");
    int Req199(string path) { lock (fetcher199.RequestedPaths) return fetcher199.RequestedPaths.Count(p => p == path); }
    Check(Req199("/redir/inner.css") == 0, $"199: the request-directory import is never fetched (fetched {Req199("/redir/inner.css")}x)");
    async Task<bool> F199Until(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)view199.Evaluate(expr) == true) return true; } catch { }
            view199.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }
    var dupSettled199 = await F199Until("(function(){ var n = 0, loaded = 0; document.fonts.forEach(function(f){ if (f.family === 'Dup199') { n++; if (f.status === 'loaded') loaded++; } }); return n === 2 && loaded === 2; })()");
    Check(dupSettled199, "199: the same family + relative source under two stylesheet bases is TWO faces, both loaded (not deduped into one)");
    Check(Req199("/a/dup.woff2") == 1 && Req199("/b/dup.woff2") == 1,
        $"199: both bases' font sources are fetched (a {Req199("/a/dup.woff2")}x, b {Req199("/b/dup.woff2")}x; a base-less dedup fetches only the first)");
    var redirFont199 = await F199Until("(function(){ var s = ''; document.fonts.forEach(function(f){ if (f.family === 'Redir199') s = f.status; }); return s === 'loaded'; })()");
    Check(redirFont199, "199: a face declared in the redirected sheet resolves its source against the final URI (loaded; the request base serves undecodable bytes)");
    Check(Req199("/redir/r.woff2") == 0, $"199: the request-base font source is never fetched (fetched {Req199("/redir/r.woff2")}x)");
}
else Console.WriteLine("199: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 201: Display grammar validation (simple-first geometry
    internal static async Task Section201()
    {
// 201: Display grammar validation (simple-first geometry
// stage, bounded correctness block item 7). NormalizeDisplayValue
// used to DROP the parts it did not recognize: any trailing
// list-item was stripped and the rest mapped on its own, so
// "flex list-item" and "none list-item" silently became a
// plain list-item. Chrome's acceptance, probed value by value
// over CDP, follows the CSS Display grammar exactly: a
// list-item form is a set (one list-item, at most one outside
// block/inline, at most one inside flow/flow-root, any order)
// and a two-keyword form is one outside + one inside in
// either order; combinations outside the grammar (flex
// list-item, none list-item, inline block, block table-cell,
// inline-grid block, block flow flow) are dropped by Chrome
// as invalid values. The normalizer now validates: a valid
// form maps to its legacy keyword, an invalid one is returned
// unchanged so IsImplementedDisplayValue rejects it and the
// cascade drops the declaration (the section 174 rule).
{
    Check(CssSupports.NormalizeDisplayValue("flex block") == "flex",
        "201: an order-free outside/inside pair is preserved (flex block reads flex)");
    Check(CssSupports.NormalizeDisplayValue("flow block") == "block",
        "201: flow block reads block (the pair is order-free)");
    Check(CssSupports.NormalizeDisplayValue("block flow-root") == "flow-root"
        && CssSupports.NormalizeDisplayValue("inline flow-root") == "inline-block",
        "201: the flow-root pairs map to their legacy keywords");
    Check(CssSupports.NormalizeDisplayValue("inline table") == "inline-table",
        "201: inline table normalizes to inline-table (valid grammar; the kind is then the implemented-set test's business)");
    Check(CssSupports.NormalizeDisplayValue("block list-item") == "list-item"
        && CssSupports.NormalizeDisplayValue("inline list-item") == "list-item"
        && CssSupports.NormalizeDisplayValue("flow-root list-item") == "list-item"
        && CssSupports.NormalizeDisplayValue("list-item inline flow-root") == "list-item",
        "201: every valid list-item form (any order, block/inline, flow/flow-root) maps to the list-item kind");
    Check(!CssSupports.IsImplementedDisplayValue("flex list-item"),
        "201: flex list-item is invalid grammar (a list-item's inside is flow or flow-root), not a list-item");
    Check(!CssSupports.IsImplementedDisplayValue("none list-item") && !CssSupports.IsImplementedDisplayValue("contents list-item"),
        "201: a display-box keyword never combines (none list-item is invalid, not a list-item)");
    Check(!CssSupports.IsImplementedDisplayValue("inline block") && !CssSupports.IsImplementedDisplayValue("block flow flow")
        && !CssSupports.IsImplementedDisplayValue("block table-cell") && !CssSupports.IsImplementedDisplayValue("inline-grid block")
        && !CssSupports.IsImplementedDisplayValue("grid list-item") && !CssSupports.IsImplementedDisplayValue("table list-item"),
        "201: two outsides, two insides, an internal keyword or a legacy keyword in a combination are all invalid");
    Check(CssSupports.IsImplementedDisplayValue("flex") && CssSupports.IsImplementedDisplayValue("block list-item")
        && !CssSupports.IsImplementedDisplayValue("run-in"),
        "201: single keywords are judged as before (flex in, run-in out)");
}

if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var dispFetcher = new Display201Fetcher();
    using var dispView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), dispFetcher), dispFetcher, networkGrant);
    await dispView.NavigateAsync(new Uri("http://display201.test/"));
    string CD(string id) => (string)dispView.Evaluate($"getComputedStyle(document.getElementById('{id}')).display");
    Check(CD("a") == "block", $"201: display:flex list-item drops as invalid and the earlier block declaration stands (computed {CD("a")}; the parts-dropping normalizer read list-item)");
    Check(CD("b") == "block", $"201: display:none list-item drops as invalid and the earlier block declaration stands (computed {CD("b")})");
    Check(CD("d") == "flex", $"201: display:flex block is a valid order-free pair and computes to flex (computed {CD("d")}; the old normalizer dropped it as unrecognized)");
    Check(CD("c") == "list-item", $"201: display:inline flow-root list-item is valid and takes the list-item kind (computed {CD("c")}; Chrome computes the two-value form, the engine has one list-item kind)");
    Check(CD("e") == "", $"201: a var() resolving to flex list-item is invalid at computed-value time and the property is unset (computed '{CD("e")}' -- the var path's standing landing is an unset property, where Chrome computes the initial inline; it must not read list-item)");
}
else Console.WriteLine("201: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 239: stylesheet-relative url() resolution (the completion of
    internal static async Task Section239()
    {
// 239: stylesheet-relative url() resolution (the completion of
// section 235's live evidence: weather.gov's body strip --
// url(images/bg.png) in /css/weatherstyle.css -- was fetched
// against the document base, 404'd, and never painted, while the
// fixture urls were all absolute or document-relative). url()
// targets in a stylesheet now resolve against the stylesheet's
// own base URI at parse time (an imported sheet's rules against
// the imported sheet, a style element's against the document);
// inline style attributes keep resolving against the document at
// use. The page sits in /dir/, its linked sheet in /css/ with a
// sheet-relative image, its style element with a
// document-relative image, and an inline style with an absolute
// path: the fetch log and the pixels pin all three bases.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var bg239Fetcher = new Bg239Fetcher();
    using var bg239View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), bg239Fetcher), bg239Fetcher, networkGrant);
    await bg239View.NavigateAsync(new Uri("http://bg239.test/dir/page.html"));
    for (var i = 0; i < 300 && bg239View.ImageCount < 3; i++) { bg239View.PumpScriptTasks(); await Task.Delay(10); }
    bg239View.Relayout(1280, 800);
    var bg239Boxes = new Dictionary<string, Nct.Layout.Rect>();
    foreach (var el in bg239View.Document!.Descendants(bg239View.Document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") is not null))
    {
        var frag = bg239View.Layout!.Fragments.FirstOrDefault(f => f.SourceNodeId == el.Id && f.Text is null);
        if (frag is not null) bg239Boxes[el.GetAttribute("id")!] = frag.BorderBox;
    }
    using var bg239Surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1280, 800));
    bg239View.Paint(bg239Surface.Canvas, 1280);
    bg239Surface.Canvas.Flush();
    using var bg239Snapshot = bg239Surface.Snapshot();
    using var bg239Bitmap = SkiaSharp.SKBitmap.FromImage(bg239Snapshot);
    SkiaSharp.SKColor Px239(string id, int dx, int dy) => bg239Bitmap.GetPixel((int)(bg239Boxes[id].X + dx), (int)(bg239Boxes[id].Y + dy));
    bool Is239(SkiaSharp.SKColor p, int r, int g, int b) =>
        Math.Abs(p.Red - r) <= 6 && Math.Abs(p.Green - g) <= 6 && Math.Abs(p.Blue - b) <= 6;

    Check(Bg239Fetcher.Requested.ContainsKey("/css/images/tile.png") && !Bg239Fetcher.Requested.ContainsKey("/dir/images/tile.png"),
        "239: a stylesheet-relative background url fetches against the stylesheet's base, not the document's");
    Check(Is239(Px239("a", 10, 20), 255, 0, 0) && Is239(Px239("a", 30, 20), 0, 0, 255),
        $"239: the sheet-relative background paints (a left {Px239("a", 10, 20)}, right {Px239("a", 30, 20)})");
    Check(Bg239Fetcher.Requested.ContainsKey("/dir/images2/tile.png") && Is239(Px239("b", 10, 20), 255, 0, 0),
        $"239: a style element's url resolves against the document (b {Px239("b", 10, 20)})");
    Check(Bg239Fetcher.Requested.ContainsKey("/abs/tile.png") && Is239(Px239("c", 10, 20), 255, 0, 0),
        $"239: an inline style's absolute-path url paints (c {Px239("c", 10, 20)})");
}
else Console.WriteLine("239: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 243: range-syntax media queries (leads backlog block B
    internal static async Task Section243()
    {
// 243: range-syntax media queries (leads backlog block B
// item 3 -- Media Queries 4 comparison forms were never
// evaluated: the media parser required a colon in every
// parenthesized term, so (width > 1044px) made the whole
// condition unparseable and the block dropped at every width;
// MDN's wide layout, keyed on exactly that form, never
// applied). The parser now reads comparison forms (feature
// first or value first, single or chained) into range terms
// on the query, the shared evaluation path (this context
// backs @media in the cascade and matchMedia in the DOM
// bindings alike) compares them, and a bare feature reads as
// the boolean context.
{
    var sheet243 = CssStylesheetParser.Parse("""
        @media (width > 1044px) { div { width: 500px } }
        @media (400px <= width <= 1200px) { div { height: 60px } }
        @media (width <= 600px) { div { min-height: 30px } }
        @media screen and (height >= 700px) { div { max-height: 90px } }
        """);
    bool M243(int rule, double w, double h = 800) => sheet243.Rules[rule].Media is { } m && new CssMediaContext(w, h).Matches(m);
    Check(sheet243.Rules.Count == 4, $"243: all four range-form blocks parse (rules {sheet243.Rules.Count})");
    Check(!M243(0, 1044) && M243(0, 1045) && M243(0, 1280),
        "243: (width > 1044px) is strict at the boundary");
    Check(M243(1, 400) && M243(1, 1200) && !M243(1, 399) && !M243(1, 1201),
        "243: the chained form (400px <= width <= 1200px) is inclusive at both ends");
    Check(M243(2, 600) && !M243(2, 601), "243: (width <= 600px) includes its boundary");
    Check(M243(3, 300, 700) && !M243(3, 300, 699), "243: (height >= 700px) composes with a media type");
    var classic243 = CssStylesheetParser.Parse("@media (min-width: 700px) { div { width: 1px } }");
    Check(classic243.Rules.Count == 1 && classic243.Rules[0].Media is { } cm243
        && new CssMediaContext(700, 800).Matches(cm243) && !new CssMediaContext(699, 800).Matches(cm243),
        "243: the classic min-width form still evaluates as before");
    var mm243 = CssStylesheetParser.TryParseMediaCondition("(width > 1044px)");
    Check(mm243 is not null && !new CssMediaContext(1000, 800).Matches(mm243) && new CssMediaContext(1280, 800).Matches(mm243),
        "243: the standalone parse (matchMedia's path) evaluates range forms");
    var bool243 = CssStylesheetParser.TryParseMediaCondition("(width)");
    Check(bool243 is not null && new CssMediaContext(1280, 800).Matches(bool243) && !new CssMediaContext(0, 800).Matches(bool243),
        "243: a bare (width) reads as the boolean context");
}
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var media243Fetcher = new Media243Fetcher();
    using var media243View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), media243Fetcher), media243Fetcher, networkGrant);
    await media243View.NavigateAsync(new Uri("http://media243.test/"));
    media243View.Relayout(1280, 800);
    Fragment Fold243() => media243View.Layout!.Fragments.First(f => f.Text is null && f.SourceNodeId == media243View.Document!.GetElementById("fold")!.Id);
    Check(Math.Abs(Fold243().BorderBox.Width - 500) < 1.5,
        $"243: at 1280 the (width > 1044px) rule sizes the fold (w {Fold243().BorderBox.Width}, want 500)");
    Check((string)media243View.Evaluate("String(matchMedia('(width > 1044px)').matches)") == "true",
        "243: matchMedia agrees at 1280");
    media243View.Relayout(800, 800);
    Check(Math.Abs(Fold243().BorderBox.Width - 200) < 1.5,
        $"243: at 800 the (width <= 1044px) rule sizes the fold (w {Fold243().BorderBox.Width}, want 200)");
    Check((string)media243View.Evaluate("String(matchMedia('(width > 1044px)').matches)") == "false",
        "243: matchMedia agrees at 800");
}
else Console.WriteLine("243: view part skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 244: logical properties (leads backlog block B item 4 --
    internal static async Task Section244()
    {
// 244: logical properties (leads backlog block B item 4 --
// inset-inline-start:50% on Apple's hero resolved to nothing:
// the cascade carried no logical properties at all, so the
// declaration sat in the computed style unread while left:50%
// on the same element worked). The logical shorthands expand
// at offer time (and in the var() pending pass) into logical
// longhands, and ResolveStyle translates each logical
// longhand onto its physical counterpart under the element's
// direction -- horizontal-tb only: inline-start is left in
// ltr and right in rtl, block-start is top -- competing by
// cascade position, so a stronger physical declaration still
// wins and a weaker one yields. Vertical writing modes are
// out of scope (recorded with the section).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var logical244Fetcher = new Logical244Fetcher();
    using var logical244View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), logical244Fetcher), logical244Fetcher, networkGrant);
    await logical244View.NavigateAsync(new Uri("http://logical244.test/"));
    logical244View.Relayout(1280, 800);
    string IdOf244(string htmlId) => logical244View.Document!.GetElementById(htmlId)!.Id;
    var boxes244 = new Dictionary<string, Fragment>();
    foreach (var f in logical244View.Layout!.Fragments)
        if (f.Text is null && f.SourceNodeId is { } sid244 && !boxes244.ContainsKey(sid244)) boxes244[sid244] = f;
    string CS244(string id, string property) => (string)logical244View.Evaluate($"getComputedStyle(document.getElementById('{id}')).getPropertyValue('{property}')");
    Check(Math.Abs(boxes244[IdOf244("hero")].BorderBox.X - 640) < 1.5 && Math.Abs(boxes244[IdOf244("hero")].BorderBox.Y - 10) < 1.5,
        $"244: the Apple shape -- inset-inline-start:50% places the hero (x {boxes244[IdOf244("hero")].BorderBox.X}, y {boxes244[IdOf244("hero")].BorderBox.Y}, want 640/10)");
    Check(CS244("hero", "left") == "50%",
        $"244: the hero's computed left carries the translated value (got {CS244("hero", "left")})");
    Check(Math.Abs(boxes244[IdOf244("heroR")].BorderBox.X - 540) < 1.5,
        $"244: in rtl, inset-inline-start is the right edge (x {boxes244[IdOf244("heroR")].BorderBox.X}, want 540)");
    Check(Math.Abs(boxes244[IdOf244("m")].BorderBox.X - 30) < 1.5,
        $"244: margin-inline-start offsets the box (x {boxes244[IdOf244("m")].BorderBox.X}, want 30)");
    Check(Math.Abs(boxes244[IdOf244("mi")].BorderBox.X - 12) < 1.5,
        $"244: the two-value margin-inline shorthand takes start first (x {boxes244[IdOf244("mi")].BorderBox.X}, want 12)");
    Check(Math.Abs(boxes244[IdOf244("b")].BorderBox.Width - 56) < 1.5 && CS244("b", "border-left-width") == "6px",
        $"244: border-inline-start lands on the left border in ltr (w {boxes244[IdOf244("b")].BorderBox.Width}, border-left-width {CS244("b", "border-left-width")})");
    Check(Math.Abs(boxes244[IdOf244("sz")].BorderBox.Width - 120) < 1.5 && Math.Abs(boxes244[IdOf244("sz")].BorderBox.Height - 33) < 1.5,
        $"244: inline-size / block-size size the box (w {boxes244[IdOf244("sz")].BorderBox.Width}, h {boxes244[IdOf244("sz")].BorderBox.Height}, want 120/33)");
    Check(Math.Abs(boxes244[IdOf244("winA")].BorderBox.X - 640) < 1.5,
        $"244: at equal strength the later declaration wins -- left then inset-inline-start takes the logical (x {boxes244[IdOf244("winA")].BorderBox.X}, want 640)");
    Check(Math.Abs(boxes244[IdOf244("winB")].BorderBox.X - 10) < 1.5,
        $"244: at equal strength the later declaration wins -- inset-inline-start then left takes the physical (x {boxes244[IdOf244("winB")].BorderBox.X}, want 10)");
    Check(Math.Abs(boxes244[IdOf244("pd")].ContentBox.X - (boxes244[IdOf244("pd")].BorderBox.X + 25)) < 1.5,
        $"244: padding-inline-start insets the content (content x {boxes244[IdOf244("pd")].ContentBox.X}, border x {boxes244[IdOf244("pd")].BorderBox.X})");
}
else Console.WriteLine("244: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 245: JS-delivered stylesheets -- the ResourceLoader shape
    internal static async Task Section245()
    {
// 245: JS-delivered stylesheets -- the ResourceLoader shape
// (leads backlog block B item 5, the Codex stylesheet-
// application gap on Wikimedia Commons). MediaWiki's loader
// buffers each module's CSS and flushes it into a <style>
// element on the next animation frame (addEmbeddedCSS ->
// requestAnimationFrame -> newStyleTag: createElement +
// createTextNode + appendChild to head); modules with styles
// are not "ready" -- and the Codex appearance menu does not
// finish building -- until the flush's callbacks fire. The
// fixture reproduces that delivery shape exactly, with the
// Codex radio rule itself as the payload's second half: if
// the flushed sheet lands, the input takes its Codex box.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var dyn245Fetcher = new Dyn245Fetcher();
    using var dyn245View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), dyn245Fetcher), dyn245Fetcher, networkGrant);
    var clock245 = new ManualClock();
    dyn245View.SetAnimationClock(clock245);
    await dyn245View.NavigateAsync(new Uri("http://dyn245.test/"));
    await dyn245View.RunScriptsAsync();
    Fragment BoxOf245(string id) => dyn245View.Layout!.Fragments.First(f => f.Text is null && f.SourceNodeId == dyn245View.Document!.GetElementById(id)!.Id);
    dyn245View.Relayout(1280, 800);
    Check(Math.Abs(BoxOf245("ctl").BorderBox.Width - 222) < 1.5,
        $"245: a style element inserted directly by script applies (control; ctl width {BoxOf245("ctl").BorderBox.Width}, want 222)");
    Check(BoxOf245("t").BorderBox.Width > 1000,
        $"245: before the frame, the buffered sheet has not applied (t width {BoxOf245("t").BorderBox.Width})");
    clock245.Advance(TimeSpan.FromMilliseconds(50));
    dyn245View.PulseAnimationFrame();
    for (int i = 0; i < 50; i++) { dyn245View.PumpScriptTasks(); await Task.Delay(10); }
    Check((string)dyn245View.Evaluate("String(window.__flushed245)") == "true",
        "245: the animation-frame flush ran");
    dyn245View.Relayout(1280, 800);
    Check(Math.Abs(BoxOf245("t").BorderBox.Width - 333) < 1.5,
        $"245: the rAF-flushed sheet applies (t width {BoxOf245("t").BorderBox.Width}, want 333)");
    Check(Math.Abs(BoxOf245("cdxi").BorderBox.Width - 20) < 1.5,
        $"245: the Codex radio input takes its sheet width through the same path (width {BoxOf245("cdxi").BorderBox.Width}, want 20)");
}
else Console.WriteLine("245: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 248: stylesheet collection fetches each sheet once (the Tom's
    internal static async Task Section248()
    {
// 248: stylesheet collection fetches each sheet once (the Tom's
// Hardware diagnosis remainders; investigation (k) item 6). The
// post-script recollection re-ran the whole collection over the
// mutated document, and the collection had no memory: every
// linked sheet was fetched and re-parsed on every pass -- on
// Tom's, both external sheets were fetched exactly 2x (23 sheets
// / 5682 rules, then 28 / 5940) -- and a sheet a script added was
// fetched by the dynamic-stylesheet path at mutation time and
// AGAIN by the recollection. The collection and the dynamic
// path now share one per-navigation resource cache (section
// 248): keyed by the element occurrence, the resolved target
// and the collection base, holding the fetch task itself, so
// the pre-publish collection, the post-script recollection and
// the dynamic path all draw on the one fetch and the one parse.
// A new element, a changed href or a changed style text is a
// different key and fetches afresh -- which is what keeps
// script-added sheets working. The key carries the element id,
// so two elements pointing at one URL never merge: their sheets
// keep distinct cascade origins and distinct section 197/198
// parse contexts (a sheet's effective base is its own final
// response URI, section 199, and is part of the cached parse).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var sheet248Fetcher = new Sheet248Fetcher();
    using var sheet248View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), sheet248Fetcher), sheet248Fetcher, networkGrant);
    await sheet248View.NavigateAsync(new Uri("http://sheet248.test/"));
    async Task Settle248() { for (int i = 0; i < 60; i++) { sheet248View.PumpScriptTasks(); await Task.Delay(10); } }
    await Settle248();
    sheet248View.Relayout(1280, 800);
    double W248(string id) => double.Parse((string)sheet248View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    int C248(string path) => sheet248Fetcher.Counts.TryGetValue(path, out var n) ? n : 0;
    Check(C248("/a.css") == 1 && C248("/b.css") == 1,
        $"248: pre-existing sheets are fetched once across both collections (a {C248("/a.css")}, b {C248("/b.css")}, want 1/1)");
    Check(C248("/c.css") == 1,
        $"248: the script-added sheet is fetched once, not once per path (c {C248("/c.css")}, want 1)");
    Check(Math.Abs(W248("ta") - 101) < 0.6 && Math.Abs(W248("tb") - 102) < 0.6 && Math.Abs(W248("tc") - 103) < 0.6 && Math.Abs(W248("styled") - 111) < 0.6,
        $"248: every sheet applies, the script-added one included (ta {W248("ta")}, tb {W248("tb")}, tc {W248("tc")}, styled {W248("styled")}, want 101/102/103/111)");
    sheet248View.Evaluate("document.querySelector(\"link[href='/b.css']\").setAttribute('href','/d.css')");
    await Settle248();
    sheet248View.Relayout(1280, 800);
    Check(C248("/d.css") == 1 && C248("/b.css") == 1 && Math.Abs(W248("tb") - 104) < 0.6,
        $"248: an href change is a new key and fetches the new sheet once (d {C248("/d.css")}, b {C248("/b.css")}, tb {W248("tb")}, want 1/1/104)");
    await sheet248View.RunScriptsAsync();
    await Settle248();
    sheet248View.Relayout(1280, 800);
    Check(C248("/a.css") == 1 && C248("/b.css") == 1 && C248("/c.css") == 1 && C248("/d.css") == 1
        && Math.Abs(W248("ta") - 101) < 0.6 && Math.Abs(W248("tb") - 104) < 0.6 && Math.Abs(W248("tc") - 103) < 0.6,
        $"248: a further recollection over the mutated document fetches nothing (a {C248("/a.css")}, b {C248("/b.css")}, c {C248("/c.css")}, d {C248("/d.css")}; ta {W248("ta")}, tb {W248("tb")}, tc {W248("tc")}, want 1/1/1/1 and 101/104/103)");
    Console.WriteLine("stylesheet fetch-once checks passed");
}
else Console.WriteLine("248: skipped (no Lexbor/JSC)");
    }

    // ---- 248b. Link/style media filtering (Tranche O — the OSM
    // sidebar diagnosis). A stylesheet whose media list does not
    // match the screen never applies: the print sheet's
    // `#sidebar{display:none}` hid OSM's sidebar on screen. The
    // non-matching link is not fetched (its load settles so pages
    // gating work on it do not stall); media="screen" still
    // applies.
    internal static async Task Section248b()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var pmFetcher = new PrintMediaFetcher();
    using var pmView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pmFetcher), pmFetcher, networkGrant);
    await pmView.NavigateAsync(new Uri("http://printmedia.test/"));
    await pmView.RunScriptsAsync();
    pmView.Relayout(1280, 800);
    string PM(string id) => (string)pmView.Evaluate($"String(getComputedStyle(document.getElementById('{id}')).color)") ?? "";
    int PMCount(string path) => pmFetcher.Counts.TryGetValue(path, out var n) ? n : 0;
    Check(PM("t") == "rgb(7, 8, 9)",
        $"248b: a media=print link sheet does not apply on screen (t {PM("t")}, want rgb(7, 8, 9) from the screen sheet)");
    Check(PM("inline") == "rgb(1, 2, 3)",
        $"248b: a media=print style element does not apply on screen (inline {PM("inline")}, want rgb(1, 2, 3))");
    Check(PM("screenonly") == "rgb(4, 5, 6)",
        $"248b: a media=screen style element still applies (screenonly {PM("screenonly")}, want rgb(4, 5, 6))");
    Check(PMCount("/print.css") == 0 && PMCount("/screen.css") == 1,
        $"248b: the non-matching link is never fetched (print {PMCount("/print.css")}, screen {PMCount("/screen.css")}, want 0/1)");
    Console.WriteLine("print-media filtering checks passed");
}
else Console.WriteLine("248b: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }
}

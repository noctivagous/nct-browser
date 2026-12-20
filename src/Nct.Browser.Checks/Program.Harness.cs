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

sealed class MiniHttpServer : IDisposable
{
    public static readonly (int Status, string Headers, string Body) Gated = (-1, "", "");
    private readonly TcpListener listener;
    private readonly Func<string, (int Status, string Headers, string Body)> responder;
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(string Path, string? Cookie, string? Origin, string? ContentType, byte[]? Body, string Method, IReadOnlyDictionary<string, string> Headers)> requests = new();
    private string? rootHtml;

    public MiniHttpServer(Func<string, (int Status, string Headers, string Body)> responder)
    {
        this.responder = responder;
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }

    /// <summary>An optional method-aware responder (path, method),
    /// consulted before the path responder; return null to fall
    /// through. Preflight fixtures answer OPTIONS here.</summary>
    public Func<string, string, (int Status, string Headers, string Body)?>? MethodResponder { get; set; }

    public int Port { get; }
    public List<(string Path, string? Cookie, string? Origin, string? ContentType, byte[]? Body, string Method, IReadOnlyDictionary<string, string> Headers)> Requests { get { lock (requests) return new(requests); } }
    public void SetRoot(string html) => rootHtml = html;
    public void ReleaseGate() => gate.TrySetResult();

    private async Task AcceptLoop()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(stop.Token); }
            catch { return; }
            _ = Serve(client);
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                // A peer that opens with something that is not HTTP
                // (a TLS ClientHello) sends a few hundred bytes then
                // waits for a reply that is not HTTP either: bound
                // the header read so the fixture closes instead of
                // deadlocking both sides.
                using var headerTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                headerTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                var headerBytes = new List<byte>();
                var one = new byte[1];
                while (headerBytes.Count < 16384)
                {
                    if (await stream.ReadAsync(one, headerTimeout.Token) == 0) return;
                    headerBytes.Add(one[0]);
                    int n = headerBytes.Count;
                    if (n >= 4 && headerBytes[n - 4] == '\r' && headerBytes[n - 3] == '\n' && headerBytes[n - 2] == '\r' && headerBytes[n - 1] == '\n') break;
                }
                var text = Encoding.ASCII.GetString(headerBytes.ToArray());
                var lines = text.Split("\r\n");
                // Not an HTTP request line (a TLS ClientHello from
                // an https-to-http probe looks like this): close, so
                // the peer's handshake fails fast instead of both
                // sides waiting on each other forever.
                if (!lines[0].StartsWith("GET ") && !lines[0].StartsWith("POST ") && !lines[0].StartsWith("HEAD ")
                    && !lines[0].StartsWith("OPTIONS ") && !lines[0].StartsWith("PUT ") && !lines[0].StartsWith("DELETE ")) return;
                var method = lines[0].Split(' ')[0];
                var path = lines[0].Split(' ')[1].Split('?')[0];
                string? cookie = null;
                string? origin = null;
                string? contentType = null;
                int contentLength = 0;
                var allHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines)
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0) allHeaders[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                    if (line.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase)) cookie = line[7..].Trim();
                    if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) origin = line[7..].Trim();
                    if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)) contentType = line[13..].Trim();
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) int.TryParse(line[15..].Trim(), out contentLength);
                }
                byte[]? requestBody = null;
                if (contentLength > 0)
                {
                    requestBody = new byte[contentLength];
                    int read = 0;
                    while (read < contentLength)
                    {
                        int n = await stream.ReadAsync(requestBody.AsMemory(read), headerTimeout.Token);
                        if (n == 0) break;
                        read += n;
                    }
                    if (read < contentLength) requestBody = requestBody[..read];
                }
                lock (requests) requests.Add((path, cookie, origin, contentType, requestBody, method, allHeaders));
                var (status, headers, body) = MethodResponder?.Invoke(path, method) is { } byMethod ? byMethod
                    : path == "/" && rootHtml is not null ? (200, "Content-Type: text/html", rootHtml) : responder(path);
                if (status == Gated.Status) { await gate.Task.WaitAsync(stop.Token); (status, headers, body) = (200, "Content-Type: text/plain", "late"); }
                var bodyBytes = Encoding.UTF8.GetBytes(body);
                var head = $"HTTP/1.1 {status} X\r\n{headers}\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(bodyBytes);
            }
            catch { /* the client went away (cancellation looks like this) */ }
        }
    }

    public void Dispose() { stop.Cancel(); listener.Stop(); stop.Dispose(); }
}

/// <summary>Serves the section-121 fixture: one box per visual
/// effect — nine filters, three clip-path shapes, hidden/auto
/// content-visibility, link-under-overlay hit-test pairs, two
/// gradient masks, and a visibility:hidden no-regress box.</summary>
/// <summary>Serves the phase-8 (sections 122-125) fixture: a
/// small known tree - a root div holding a paragraph with mixed
/// inline content, a comment, a second paragraph and an empty
/// span - used by the rAF, traversal, timing and channel
/// checks.</summary>
sealed class Dom8Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"root\"><p id=\"a\">one<b id=\"b\">bold</b>two</p><!--note--><p id=\"c\">three</p><span id=\"d\"></span></div>"
        + "<div id=\"second\">x</div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

/// <summary>The G4 section's fetcher (375): serves one script
/// fixture page plus per-path script bodies under the response
/// MIME the block-mime-as-script lane varies (blocked essences,
/// the two allowed legacy types, and a JavaScript control).
/// Blocked bodies plant a ran-flag they must never execute.</summary>
sealed class G4ScriptMimeFetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"g4\">scripts</div>"
        + "</body></html>";

    private static FetchedPage Script(string mime, string body, Uri uri) =>
        new(uri, 200, mime, "utf-8", Encoding.UTF8.GetBytes(body));

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(uri.AbsolutePath switch
        {
            "/g4/blocked-csv.js" => Script("text/csv", "window.__g4ran_csv = true;", uri),
            "/g4/blocked-audio.js" => Script("audio/midi", "window.__g4ran_audio = true;", uri),
            "/g4/blocked-video.js" => Script("video/avi", "window.__g4ran_video = true;", uri),
            "/g4/blocked-image.js" => Script("image/jpeg", "window.__g4ran_image = true;", uri),
            "/g4/blocked-empty.js" => Script("text/csv", "", uri),
            "/g4/allowed-html.js" => Script("text/html", "window.__g4ran_html = true;", uri),
            "/g4/allowed-plain.js" => Script("text/plain", "window.__g4ran_plain = true;", uri),
            "/g4/allowed-js.js" => Script("text/javascript", "window.__g4ran_js = true;", uri),
            _ => new FetchedPage(uri, 404, "text/plain", "utf-8", Encoding.UTF8.GetBytes("")),
        });
    }
}

/// <summary>The K3 sections' fetcher (180 onward): serves one
/// fixture page per k3-NNN.test host, plus a viewBox-only SVG
/// logo (200x90) for the replaced-element sections. Every
/// unlisted path is a 404.</summary>
sealed class K3PageFetcher : PageFetcher
{
    private const string Html180 = "<html><head><style>body{margin:0}"
        + ".row{display:flex}"
        + ".c1{flex-basis:0;flex-grow:1;flex-shrink:1;padding:12px}"
        + "@media screen and (min-width:1024px){ .c1.half{flex:none;width:50%} }"
        + ".c2{flex-basis:0;flex-grow:1;flex-shrink:1;padding:12px;flex:none;width:50%}"
        + ".in{height:50px}"
        + "</style></head><body>"
        + "<div class=\"row\"><div class=\"c1 half\" id=\"m1\"><div class=\"in\"></div></div></div>"
        + "<div class=\"row\"><div class=\"c2\" id=\"m2\"><div class=\"in\"></div></div></div>"
        + "</body></html>";

    private const string Html181 = "<html><head><style>body{margin:0}"
        + ".col{display:flex;flex-direction:column;min-height:100vh}"
        + ".main{flex:1}.mainl{flex-grow:1;flex-shrink:1;flex-basis:0%}.mainh{flex:1;overflow:hidden}"
        + ".tall{height:3000px}.small{height:100px}.foot{height:83px}"
        + "</style></head><body>"
        + "<div class=\"col\" id=\"c1\"><div class=\"main\" id=\"m1\"><div class=\"tall\"></div></div><div class=\"foot\" id=\"f1\"></div></div>"
        + "<div class=\"col\" id=\"c2\"><div class=\"main\" id=\"m2\"><div class=\"small\"></div></div><div class=\"foot\" id=\"f2\"></div></div>"
        + "<div class=\"col\" id=\"c3\"><div class=\"mainh\" id=\"m3\"><div class=\"tall\"></div></div><div class=\"foot\" id=\"f3\"></div></div>"
        + "<div class=\"col\" id=\"c4\"><div class=\"mainl\" id=\"m4\"><div class=\"tall\"></div></div><div class=\"foot\" id=\"f4\"></div></div>"
        + "</body></html>";

    private const string Html182 = "<html><head><style>body{margin:0}"
        + "#bar{display:flex}"
        + "#dd{position:relative}"
        + "#btn{width:32px;height:32px}"
        + "#content{position:absolute;top:100%;left:0}"
        + "#contentinner{width:186px;height:40px}"
        + "#next{width:100px;height:20px}"
        + "</style></head><body>"
        + "<div id=\"bar\"><div id=\"dd\"><div id=\"btn\"></div><div id=\"content\"><div id=\"contentinner\"></div></div></div><div id=\"next\"></div></div>"
        + "</body></html>";

    private const string Html183 = "<html><head><style>body{margin:0}"
        + ".btn{display:inline-flex;align-items:center;justify-content:center;gap:6px;min-width:32px;min-height:32px;padding:0;border:1px solid #000}"
        + ".icon{width:20px;height:20px}"
        + ".txt{position:absolute;width:1px;height:1px;margin:-1px;overflow:hidden}"
        + "</style></head><body>"
        + "<div><label class=\"btn\" id=\"b1\"><span class=\"icon\" id=\"i1\"></span><span class=\"txt\">Main menu</span></label></div>"
        + "<div><label class=\"btn\" id=\"b2\"><span class=\"icon\"></span><span>Main menu</span></label></div>"
        + "</body></html>";

    private const string Html184 = "<html><head><style>body{margin:0}"
        + "#c1{width:800px}"
        + "#fl{float:left;width:200px;height:101px}"
        + "#bfc{overflow:hidden}"
        + "#c2{width:800px}"
        + "#fr{float:right;width:300px;height:50px}"
        + "#c3{width:800px;margin-left:100px;margin-top:150px}"
        + "#fl3{float:left;width:200px;height:50px}"
        + "#fr3{float:right;width:300px;height:50px}"
        + "#c4{overflow:hidden;width:400px}"
        + "#fl4{float:left;width:50px;height:101px}"
        + "</style></head><body>"
        + "<div id=\"c1\"><div id=\"fl\"></div><div id=\"bfc\"><p>x</p></div></div>"
        + "<div id=\"c2\"><div id=\"fr\"></div></div>"
        + "<div id=\"c3\"><div id=\"fl3\"></div><div id=\"fr3\"></div></div>"
        + "<div id=\"c4\"><div id=\"fl4\"></div></div>"
        + "</body></html>";

    private const string Html185 = "<html><head><style>body{margin:8px}"
        + "#logo{float:left;width:200px;height:101px}"
        + "#below{height:10px}"
        + "#c2{margin-top:150px}"
        + "#logo2{float:left;width:200px;height:101px}"
        + "</style></head><body>"
        + "<a id=\"awrap\" href=\"#\"><img id=\"logo\" src=\"/logo.svg\" alt=\"\"></a>"
        + "<div id=\"below\"></div>"
        + "<div id=\"c2\"><a id=\"awrap2\" href=\"#\"><img id=\"logo2\" src=\"/logo.svg\" alt=\"\">hello</a></div>"
        + "</body></html>";

    private const string Html186 = "<html><head><style>body{margin:0}"
        + "#hdr{display:flex;align-items:center}"
        + "#logo{display:flex;flex-shrink:0}"
        + "#logo img{height:39px}"
        + "#next{width:100px;height:20px}"
        + "</style></head><body>"
        + "<div id=\"hdr\"><a id=\"logo\" href=\"#\"><img id=\"logoimg\" src=\"/logo.svg\" alt=\"\"></a><div id=\"next\"></div></div>"
        + "</body></html>";

    private const string Html187 = "<html><head><style>body{margin:0}"
        + "#grid{display:grid;width:1192px;column-gap:24px;grid-template:min-content min-content min-content 1fr / minmax(0,59.25rem) min-content;grid-template-areas:'titlebar-cx .' 'titlebar columnEnd' 'toolbar columnEnd' 'content columnEnd'}"
        + "#tb{grid-area:titlebar;height:33px}"
        + "#tools{grid-area:toolbar;height:20px}"
        + "#ce{grid-area:columnEnd;width:196px}"
        + "#cein{height:400px}"
        + "#content{grid-area:content}"
        + "#contentin{height:1000px}"
        + "#g2{display:grid;grid-template-rows:50px 70px;grid-template-columns:100px 100px;width:200px}"
        + ".cellin{height:10px}"
        + "#g3{display:grid;width:800px;column-gap:24px;grid-template:'sn sn' min-content 'cs pc' 1fr 'ft ft' min-content / 12.25rem minmax(0,1fr)}"
        + "#sn{grid-area:sn;height:20px}"
        + "#cs{grid-area:cs;height:300px}"
        + "#pc{grid-area:pc;height:500px}"
        + "#ft{grid-area:ft;height:30px}"
        + "#g4{display:grid;grid-template-columns:repeat(3,100px);width:300px}"
        + ".g4cell{height:10px}"
        + "</style></head><body>"
        + "<div id=\"grid\"><div id=\"tb\"></div><div id=\"tools\"></div><div id=\"ce\"><div id=\"cein\"></div></div><div id=\"content\"><div id=\"contentin\"></div></div></div>"
        + "<div id=\"g2\"><div><div class=\"cellin\"></div></div><div><div class=\"cellin\"></div></div><div id=\"g2c\"><div class=\"cellin\"></div></div><div><div class=\"cellin\"></div></div></div>"
        + "<div id=\"g3\"><div id=\"sn\"></div><div id=\"cs\"></div><div id=\"pc\"></div><div id=\"ft\"></div></div>"
        + "<div id=\"g4\"><div class=\"g4cell\"></div><div class=\"g4cell\"></div><div class=\"g4cell\" id=\"g4c\"></div></div>"
        + "</body></html>";

    private const string Html188 = "<html><head><style>body{margin:0}"
        + "#bar{display:flex;justify-content:center;align-items:center;width:400px;height:60px;position:relative}"
        + "#hid{position:absolute;width:1px;height:1px;overflow:hidden}"
        + "#bar2{display:flex;justify-content:flex-end;align-items:flex-end;width:400px;height:60px;position:relative}"
        + "#hid2{position:absolute;width:10px;height:10px}"
        + "</style></head><body>"
        + "<div id=\"bar\"><span id=\"hid\"></span></div>"
        + "<div id=\"bar2\"><span id=\"hid2\"></span></div>"
        + "</body></html>";

    private const string Html189A = "<html><head><style>body{margin:0}</style></head><body><center id=\"ce1\"><table id=\"ta\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"300\"><tr><td>Cell</td></tr></table></center><div style=\"text-align:center\"><table id=\"tb\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"300\"><tr><td>Cell</td></tr></table></div><center><table id=\"tcout\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"1000\"><tr><td id=\"tccell\"><table id=\"tc\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"300\"><tr><td>Cell</td></tr></table></td></tr></table></center><center><table id=\"td\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\"><tr><td id=\"tdc\"><span id=\"tds\">Hello</span></td></tr><tr><td id=\"tdc2\"><center><div id=\"tdd\" style=\"width:40px;height:10px\"></div></center></td></tr></table></center><div style=\"text-align:center\"><table id=\"tg\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\"><tr><td id=\"tgc\"><span id=\"tgs\">Hello</span></td></tr></table></div><table id=\"te\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\"><tr><td id=\"tec\" style=\"text-align:center\"><span id=\"tes\">Hello</span></td></tr></table></body></html>";
    private const string Html189B = "<!DOCTYPE html><html><head><style>body{margin:0}</style></head><body><center id=\"ce1\"><table id=\"ta\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"300\"><tr><td>Cell</td></tr></table></center><div style=\"text-align:center\"><table id=\"tb\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"300\"><tr><td>Cell</td></tr></table></div><center><table id=\"tcout\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"1000\"><tr><td id=\"tccell\"><table id=\"tc\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"300\"><tr><td>Cell</td></tr></table></td></tr></table></center><center><table id=\"td\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\"><tr><td id=\"tdc\"><span id=\"tds\">Hello</span></td></tr><tr><td id=\"tdc2\"><center><div id=\"tdd\" style=\"width:40px;height:10px\"></div></center></td></tr></table></center><div style=\"text-align:center\"><table id=\"tg\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\"><tr><td id=\"tgc\"><span id=\"tgs\">Hello</span></td></tr></table></div><table id=\"te\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"600\"><tr><td id=\"tec\" style=\"text-align:center\"><span id=\"tes\">Hello</span></td></tr></table></body></html>";

    private const string Html190A = "<html><head><style>body{margin:0}</style></head><body><table id=\"t\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"400\"><tr id=\"r0\"><td>Alpha</td></tr><tr id=\"r1\" style=\"height:5px\"></tr><tr id=\"r2\" style=\"height:7px\"><td id=\"c2\"></td></tr><tr id=\"r3\"><td id=\"c3\" style=\"height:9px\"></td></tr><tr id=\"r4\"><td>Beta</td></tr></table><table id=\"t2\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"400\"><tr id=\"m1\" style=\"height:5px\"><td>Tall</td></tr></table></body></html>";
    private const string Html190B = "<!DOCTYPE html><html><head><style>body{margin:0}</style></head><body><table id=\"t\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"400\"><tr id=\"r0\"><td>Alpha</td></tr><tr id=\"r1\" style=\"height:5px\"></tr><tr id=\"r2\" style=\"height:7px\"><td id=\"c2\"></td></tr><tr id=\"r3\"><td id=\"c3\" style=\"height:9px\"></td></tr><tr id=\"r4\"><td>Beta</td></tr></table><table id=\"t2\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" width=\"400\"><tr id=\"m1\" style=\"height:5px\"><td>Tall</td></tr></table></body></html>";

    private static readonly System.Collections.Generic.Dictionary<string, string> Pages = new()
    {
        ["k3-180.test"] = Html180,
        ["k3-181.test"] = Html181,
        ["k3-182.test"] = Html182,
        ["k3-183.test"] = Html183,
        ["k3-184.test"] = Html184,
        ["k3-185.test"] = Html185,
        ["k3-186.test"] = Html186,
        ["k3-187.test"] = Html187,
        ["k3-188.test"] = Html188,
        ["k4-189a.test"] = Html189A,
        ["k4-189b.test"] = Html189B,
        ["k4-190a.test"] = Html190A,
        ["k4-190b.test"] = Html190B,
    };

    private const string SvgLogo = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 90\"><rect width=\"200\" height=\"90\" fill=\"#888\"/></svg>";

    private static FetchedPage Serve(Uri uri)
    {
        if (Pages.TryGetValue(uri.Host, out var html) && uri.AbsolutePath == "/")
            return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(html));
        if (uri.AbsolutePath == "/logo.svg")
            return new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(SvgLogo));
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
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

/// <summary>Section 175's fetcher (reused by 176-178): serves
/// small generated pages plus PNG images of exact pixel sizes
/// (encoded with Skia at construction) and one viewBox-only SVG,
/// keyed by host. Every unlisted path is a 404.</summary>
sealed class K1ImageFetcher : PageFetcher
{
    private static byte[] Png(int w, int h)
    {
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(w, h));
        surface.Canvas.Clear(SkiaSharp.SKColors.Red);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private const string Html175 = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<img id=\"h1\" src=\"/big.png\" width=\"400\" height=\"267\">"
        + "<img id=\"h2\" src=\"/big.png\" width=\"400\" height=\"267\" style=\"width:200px\">"
        + "</body></html>";

    private const string Html176 = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<img id=\"w1\" src=\"/wide.png\" style=\"height:120px\">"
        + "<img id=\"w2\" src=\"/logo.png\" style=\"height:39px\">"
        + "<img id=\"w3\" src=\"/sq.png\" style=\"width:86px; aspect-ratio: 2 / 3\">"
        + "<img id=\"w4\" src=\"/sq.png\" style=\"height:60px; aspect-ratio: 2 / 3\">"
        + "<img id=\"w5\" src=\"/sq.png\" style=\"aspect-ratio: 2 / 3\">"
        + "<img id=\"w6\" src=\"/logo.svg\" style=\"height:39px\">"
        + "</body></html>";

    private const string Html177 = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<div id=\"v1\" style=\"width:86px; aspect-ratio: 2 / 3\"></div>"
        + "<div id=\"v2\" style=\"width:86px; aspect-ratio: 2 / 3\"><img id=\"v2img\" src=\"/sq.png\" style=\"width:100%; height:100%\"></div>"
        + "<div id=\"v3\" style=\"height:90px; aspect-ratio: 2 / 3\"></div>"
        + "<div id=\"v4\" style=\"width:120px; aspect-ratio: 16 / 9\"><div style=\"height:150px\"></div></div>"
        + "<div id=\"v5\" style=\"width:120px; aspect-ratio: 16 / 9\"><div style=\"height:40px\"></div></div>"
        + "</body></html>";

    private const string Html179 = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<picture><source media=\"(min-width: 500px)\" srcset=\"/wide.png\" width=\"88\" height=\"31\"><img id=\"q1\" src=\"/compact.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source media=\"(max-width: 500px)\" srcset=\"/wide.png\" width=\"88\" height=\"31\"><img id=\"q2\" src=\"/compact.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source media=\"(min-width: 500px)\" srcset=\"/wide.png\" width=\"88\" height=\"31\"><img id=\"q3\" src=\"/compact.png\"></picture>"
        + "<picture><source media=\"(min-width: 500px)\" srcset=\"/wide.png\" width=\"88\"><img id=\"q4\" src=\"/compact.png\" width=\"25\" height=\"25\"></picture>"
        + "<picture><source media=\"(min-width: 500px)\" srcset=\"/wide.png\"><img id=\"q5\" src=\"/compact.png\" width=\"25\" height=\"25\"></picture>"
        + "</body></html>";

    private const string Html178 = "<html><head><style>body { margin: 0; }</style></head><body>"
        + "<img id=\"x1\" src=\"/sq.png\" style=\"width:200px; padding:1ex\">"
        + "<div id=\"x2\" style=\"width:10ex; height:10px\"></div>"
        + "</body></html>";

    private const string SvgViewBoxOnly = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 246.98 111.12\"><rect width=\"246.98\" height=\"111.12\" fill=\"#c00\"/></svg>";

    private static FetchedPage Serve(Uri uri)
    {
        if (uri.Host == "k1-175.test")
        {
            if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html175));
            if (uri.AbsolutePath == "/big.png") return new FetchedPage(uri, 200, "image/png", null, Png(960, 640));
        }
        if (uri.Host == "k1-179.test")
        {
            if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html179));
            if (uri.AbsolutePath == "/wide.png") return new FetchedPage(uri, 200, "image/png", null, Png(176, 62));
            if (uri.AbsolutePath == "/compact.png") return new FetchedPage(uri, 200, "image/png", null, Png(50, 50));
        }
        if (uri.Host == "k1-178.test")
        {
            if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html178));
            if (uri.AbsolutePath == "/sq.png") return new FetchedPage(uri, 200, "image/png", null, Png(200, 100));
        }
        if (uri.Host == "k1-177.test")
        {
            if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html177));
            if (uri.AbsolutePath == "/sq.png") return new FetchedPage(uri, 200, "image/png", null, Png(200, 100));
        }
        if (uri.Host == "k1-176.test")
        {
            if (uri.AbsolutePath == "/") return new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html176));
            if (uri.AbsolutePath == "/wide.png") return new FetchedPage(uri, 200, "image/png", null, Png(576, 360));
            if (uri.AbsolutePath == "/logo.png") return new FetchedPage(uri, 200, "image/png", null, Png(300, 134));
            if (uri.AbsolutePath == "/sq.png") return new FetchedPage(uri, 200, "image/png", null, Png(200, 100));
            if (uri.AbsolutePath == "/logo.svg") return new FetchedPage(uri, 200, "image/svg+xml", "utf-8", Encoding.UTF8.GetBytes(SvgViewBoxOnly));
        }
        return new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>());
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

/// <summary>Serves a minimal page for any URL (including
/// about:blank, whose returned page keeps the opaque URL as its
/// final address) for the section-59 storage checks.</summary>
sealed class StorageFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<html><body>storage</body></html>")));
}

sealed class XhrFetcher : PageFetcher
{
    public List<(string Url, string Method, string BodyText, string? ContentType)> Requests { get; } = [];

    private const string Html = "<!DOCTYPE html><html><body><h1>xhr</h1></body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));

    // Script requests take the full-request transport entry point:
    // the base PageFetcher implementation is the real HTTP loop
    // and never delegates to FetchAsync.
    public override async Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest request, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        var uri = request.Uri;
        var method = request.Method;
        var body = request.Body;
        var contentType = request.ContentType;
        check(uri);
        Requests.Add((uri.ToString(), method, body is null ? "" : System.Text.Encoding.UTF8.GetString(body), contentType));
        switch (uri.AbsolutePath)
        {
            case "/data":
                return new FetchedPage(uri, 200, "application/json", "utf-8", System.Text.Encoding.UTF8.GetBytes("{\"a\":1}"))
                { Headers = [new KeyValuePair<string, string>("X-Mark", "yes"), new KeyValuePair<string, string>("Content-Length", "7")] };
            case "/boom":
                throw new HttpRequestException("boom");
            case "/slow":
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new OperationCanceledException();
            default:
                return new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html));
        }
    }
}

sealed class ApiFetcher : PageFetcher
{
    private const string Html = """
        <!DOCTYPE html><html><body>
        <div id="x"><span id="y">text</span></div>
        <svg><circle id="c" r="5"></circle></svg>
        <p id="z">para</p>
        </body></html>
        """;

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes(Html)));
}

/// <summary>Serves a minimal real-HTML page for any URL, so the
/// URL checks navigate (the document URL is the implicit base).</summary>
sealed class UrlTestFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<html><body>url</body></html>")));
}

sealed class ManualClock : TimeProvider
{
    private long ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public void Advance(TimeSpan amount) => ticks += amount.Ticks;
}

sealed class ResourceHandler : HttpMessageHandler
{
    public string? Method;
    public string? ContentType;
    public byte[] Body = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Method = request.Method.Method;
        ContentType = request.Content?.Headers.ContentType?.MediaType;
        Body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(token);
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.Created)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://final.test/"),
            Content = new ByteArrayContent([1, 2, 3])
        };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain") { CharSet = "utf-8" };
        return response;
    }
}

sealed class RedirectHandler : HttpMessageHandler
{
    public int Requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Requests++;
        var response = new HttpResponseMessage(System.Net.HttpStatusCode.Redirect);
        response.Headers.Location = new Uri("http://insecure.test/");
        return Task.FromResult(response);
    }
}

sealed class PostRedirectHandler(int status) : HttpMessageHandler
{
    public List<(string Method, string Body)> Seen { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Seen.Add((request.Method.Method, request.Content is null ? "" : await request.Content.ReadAsStringAsync(token)));
        if (Seen.Count != 1) return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("ok") };
        var response = new HttpResponseMessage((System.Net.HttpStatusCode)status);
        response.Headers.Location = new Uri("/next", UriKind.Relative);
        return response;
    }
}

sealed class FakeFetcher : PageFetcher
{
    public TaskCompletionSource ImageCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource> gates = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource> arrivals = new(StringComparer.Ordinal);

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    private TaskCompletionSource Gate(string url) =>
        gates.GetOrAdd(url, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

    public Task Arrived(string url) =>
        arrivals.GetOrAdd(url, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public void Release(string url) => Gate(url).TrySetResult();

    private async Task<FetchedPage> Gated(string url, string body, CancellationToken cancellationToken)
    {
        arrivals.GetOrAdd(url, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        await Gate(url).Task.WaitAsync(cancellationToken);
        return new(new Uri(url), 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes(body));
    }

    public override async Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var url = uri.ToString();
        arrivals.GetOrAdd(url, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        switch (url)
        {
            case "https://a.test/": return await Gated(url, "text:page A", cancellationToken);
            case "https://b.test/": return Page(url, "text:page B");
            case "https://lifecycle.test/": return Page(url, "script:document.addEventListener('DOMContentLoaded', function() { var img = document.createElement('img'); img.setAttribute('src', 'https://e.test/e.png'); document.body.appendChild(img); });\ntext:lifecycle");
            case "https://mixed.test/": return Page(url, "link:http://insecure.test/style.css\ntext:mixed");
            case "https://c.test/": return Page(url, "link:c.css\ntext:page C");
            case "https://c.test/c.css": return await Gated(url, "p { color: rgb(1, 2, 3) }", cancellationToken);
            case "https://d.test/": return Page(url, "text:page D");
            case "https://e.test/": return Page(url, "img:e.png\ntext:page E");
            case "https://e.test/e.png":
                try { await Gate(url).Task.WaitAsync(cancellationToken); }
                catch (OperationCanceledException) { ImageCancelled.TrySetResult(); throw; }
                return new(new Uri(url), 200, "image/png", null, Png);
            case "https://f.test/": return Page(url, "text:page F");
            case "https://g.test/": throw new HttpRequestException("boom");
            default: throw new HttpRequestException($"no fake handler for {url}");
        }
    }

    private static FetchedPage Page(string url, string body) =>
        new(new Uri(url), 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(body));
}

/// <summary>A parser for the fake line format: text:X, link:href, img:src —
/// enough tree to exercise the document, stylesheet and image stages.</summary>
/// <summary>Records every request and answers with a one-line page,
/// so submission checks can assert the exact URL, method and body.
/// Unsealed for script-fetching subclasses (F3).</summary>
class RecordingFetcher : PageFetcher
{
    public List<(string Url, string Method, string? Body, string? ContentType)> Requests { get; } = [];

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, method, body, contentType, cancellationToken);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        Requests.Add((uri.OriginalString, "GET", null, null));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, string method, byte[]? body, string? contentType, CancellationToken cancellationToken = default)
    {
        Requests.Add((uri.OriginalString, method, body is null ? null : Encoding.UTF8.GetString(body), contentType));
        return Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
    }
}

/// <summary>RecordingFetcher that also answers script-initiated
/// requests (fetch()/XHR with bodies ride
/// FetchForScriptRequestAsync; the base stub only serves the
/// legacy GET entry point, so a FormData POST would fall
/// through to real DNS). Records into the same Requests list
/// and answers the same canned page.</summary>
sealed class RecordingScriptFetcher : RecordingFetcher
{
    public override Task<FetchedPage> FetchForScriptRequestAsync(ScriptFetchRequest scriptRequest, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(scriptRequest.Uri);
        Requests.Add((scriptRequest.Uri.OriginalString, scriptRequest.Method,
            scriptRequest.Body is null ? null : Encoding.UTF8.GetString(scriptRequest.Body), scriptRequest.ContentType));
        return Task.FromResult(new FetchedPage(scriptRequest.Uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed")));
    }
}

sealed class FakeParser : IHtmlByteParser
{
    public ParsedHtml Parse(ReadOnlyMemory<byte> bytes, string? encodingOverride)
    {
        var bodyChildren = new List<ImportedHtmlNode>();
        List<ImportedHtmlNode>? formChildren = null;
        ImportedHtmlAttribute[] formAttrs = [];
        void Add(ImportedHtmlNode node) => (formChildren ?? bodyChildren).Add(node);
        foreach (var line in Encoding.UTF8.GetString(bytes.Span).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("form:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[5..])];
                continue;
            }
            if (line.StartsWith("formpost:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[9..]), new("method", "post")];
                continue;
            }
            if (line.StartsWith("formid:", StringComparison.Ordinal))
            {
                var rest = line[7..];
                int cut = rest.LastIndexOf(':');
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", rest[..cut]), new("id", rest[(cut + 1)..])];
                continue;
            }
            if (line.StartsWith("formmulti:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[10..]), new("method", "post"), new("enctype", "multipart/form-data")];
                continue;
            }
            if (line.StartsWith("formplain:", StringComparison.Ordinal))
            {
                formChildren = new List<ImportedHtmlNode>();
                formAttrs = [new("action", line[10..]), new("method", "post"), new("enctype", "text/plain")];
                continue;
            }
            if (line.StartsWith("xinput:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 3);
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("form", parts[0]), new("name", parts.Length > 1 ? parts[1] : ""), new("value", parts.Length > 2 ? parts[2] : "")]));
                continue;
            }
            if (line.StartsWith("week:", StringComparison.Ordinal))
            {
                var parts = line[5..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "week"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("month:", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "month"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("time:", StringComparison.Ordinal))
            {
                var parts = line[5..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "time"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("dtl:", StringComparison.Ordinal))
            {
                var parts = line[4..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "datetime-local"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line == "endform")
            {
                bodyChildren.Add(new(ImportedHtmlKind.Element, "form", Attributes: formAttrs, Children: (formChildren ?? []).ToArray()));
                formChildren = null;
                continue;
            }
            if (line.StartsWith("range:", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':');
                var attrs = new List<ImportedHtmlAttribute> { new("type", "range"), new("name", parts[0]), new("min", parts[1]), new("max", parts[2]) };
                if (parts.Length > 3 && parts[3].Length > 0) attrs.Add(new("value", parts[3]));
                Add(new(ImportedHtmlKind.Element, "input", Attributes: attrs.ToArray()));
                continue;
            }
            if (line.StartsWith("color:", StringComparison.Ordinal))
            {
                var parts = line[6..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "color"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("file:", StringComparison.Ordinal))
            {
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "file"), new("name", line[5..])]));
                continue;
            }
            if (line.StartsWith("hidden:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "hidden"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("date:", StringComparison.Ordinal))
            {
                var parts = line[5..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "date"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("ninput:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("nreq:", StringComparison.Ordinal))
            {
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("name", line[5..]), new("required", "")]));
                continue;
            }
            if (line.StartsWith("nemail:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("name", parts[0]), new("type", "email"), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("ncheck:", StringComparison.Ordinal))
            {
                var parts = line[7..].Split(':');
                var attrs = new List<ImportedHtmlAttribute> { new("type", "checkbox"), new("name", parts[0]) };
                if (parts.Length > 1 && parts[1] == "1") attrs.Add(new("checked", ""));
                Add(new(ImportedHtmlKind.Element, "input", Attributes: attrs.ToArray()));
                continue;
            }
            if (line.StartsWith("nsubmit:", StringComparison.Ordinal))
            {
                var parts = line[8..].Split(':', 2);
                Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("type", "submit"), new("name", parts[0]), new("value", parts.Length > 1 ? parts[1] : "")]));
                continue;
            }
            if (line.StartsWith("nreset:", StringComparison.Ordinal))
            {
                Add(new(ImportedHtmlKind.Element, "button", Attributes: [new("type", "reset")], Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
                continue;
            }
            if (line.StartsWith("text:", StringComparison.Ordinal))
                Add(new(ImportedHtmlKind.Element, "p", Children: [new(ImportedHtmlKind.Text, Text: line[5..])]));
            else if (line.StartsWith("link:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "link", Attributes: [new("rel", "stylesheet"), new("href", line[5..])]));
            else if (line.StartsWith("script:", StringComparison.Ordinal))
                Add(new(ImportedHtmlKind.Element, "script", Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
            else if (line.StartsWith("img:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "img", Attributes: [new("src", line[4..])]));
            else if (line.StartsWith("video:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "video", Attributes: [new("src", line[6..])]));
            else if (line.StartsWith("audio:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "audio", Attributes: [new("src", line[6..])]));
            else if (line.StartsWith("css:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "style", Children: [new(ImportedHtmlKind.Text, Text: line[4..])]));
            else if (line.StartsWith("box:", StringComparison.Ordinal))
            {
                var boxParts = line[4..].Split(':', 2);
                var boxAttrs = boxParts.Length > 1 && boxParts[0].Length > 0 ? [new ImportedHtmlAttribute("id", boxParts[0])] : Array.Empty<ImportedHtmlAttribute>();
                bodyChildren.Add(new(ImportedHtmlKind.Element, "div", Attributes: boxAttrs, Children: [new(ImportedHtmlKind.Text, Text: boxParts.Length > 1 ? boxParts[1] : "")]));
            }
            else if (line.StartsWith("input:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: [new("value", line[6..])]));
            else if (line.StartsWith("button:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "button", Children: [new(ImportedHtmlKind.Text, Text: line[7..])]));
            else if (line.StartsWith("checkbox:", StringComparison.Ordinal))
                bodyChildren.Add(new(ImportedHtmlKind.Element, "input", Attributes: line[9..] == "1"
                    ? [new("type", "checkbox"), new("checked", "")]
                    : [new("type", "checkbox")]));
            else if (line.StartsWith("radio:", StringComparison.Ordinal))
            {
                var radioParts = line[6..].Split(':');
                var radioAttrs = new List<ImportedHtmlAttribute> { new("type", "radio"), new("name", radioParts[0]) };
                if (radioParts.Length > 1 && radioParts[1] == "1") radioAttrs.Add(new("checked", ""));
                Add(new(ImportedHtmlKind.Element, "input", Attributes: radioAttrs.ToArray()));
            }
            else if (line.StartsWith("textarea:", StringComparison.Ordinal))
                Add(new(ImportedHtmlKind.Element, "textarea", Children: [new(ImportedHtmlKind.Text, Text: line[9..])]));
            else if (line.StartsWith("select:", StringComparison.Ordinal))
            {
                var selectParts = line[7..].Split(':');
                int selectedIndex = int.Parse(selectParts[0]);
                var optionNodes = selectParts[1].Split(',').Select((label, i) => new ImportedHtmlNode(ImportedHtmlKind.Element, "option",
                    Attributes: i == selectedIndex ? [new("selected", "")] : [],
                    Children: [new(ImportedHtmlKind.Text, Text: label)])).ToArray();
                Add(new(ImportedHtmlKind.Element, "select", Children: optionNodes));
            }
        }
        var html = new ImportedHtmlNode(ImportedHtmlKind.Element, "html", Children:
        [
            new(ImportedHtmlKind.Element, "body", Children: bodyChildren.ToArray()),
        ]);
        return new([html], []);
    }
}

/// <summary>A fetcher whose image responses wait at a gate: the
/// document answers immediately, the checked image fetch completes
/// only when released, with a real 40x20 PNG.</summary>
sealed class GatedImageFetcher : PageFetcher
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void Release() => gate.TrySetResult();

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
        => Task.FromResult(new FetchedPage(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("img:pic.png\ntext:after image")));

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        await gate.Task;
        // A real 40x20 PNG (solid red), inlined: the Checks project
        // has no SkiaSharp reference of its own to generate one.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAACgAAAAUCAIAAABwJOjsAAAAJElEQVR4nO3NMQ0AAAwEofdvupVxCwk7uy3RrGKxWCwWi8WJB336HQ594lo5AAAAAElFTkSuQmCC");
        return new FetchedPage(uri, 200, "image/png", null, png);
    }
}

/// <summary>Answers every navigation with a one-line FakeParser page.</summary>
internal sealed class NavStubFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("text:landed")));

    // Script-initiated navigation rides the checked transport
    // (section 66): the stub serves it from the same canned web.
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>Serves the scanline section-308a fixture (intrinsic
/// min-content under nowrap with a forced break): the Wikipedia
/// sister-projects list shape reduced to one flex item plus three
/// width:min-content probes (break, space, longest-only).</summary>
sealed class Scan308Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body{margin:0}
#spl{display:flex;flex-wrap:wrap;width:1200px;margin:0;padding:0;list-style:none}
#spl li{display:inline-block;white-space:nowrap;flex:1 0 25%;min-width:20em}
#spl li>div{display:inline-block;vertical-align:middle;padding:6px 4px}
.logo{width:50px}
.probe{white-space:nowrap;width:min-content}
.probe>div{display:inline-block;vertical-align:middle;padding:6px 4px}
</style></head><body>
<ul id="spl">
<li id="sli"><div class="logo">L</div><div><span>Commons</span><br>Free media repository</div></li>
</ul>
<svg id="svg1" width="100" height="50"><rect id="svgRect1" x="10" y="10" width="20" height="20"></rect></svg>
<div id="tplain" style="width:100px;height:40px"></div>
<div id="tmoved" style="width:100px;height:40px;transform:translate(30px,20px)"></div>
<div id="tscaled" style="width:100px;height:40px;transform:scale(2)"></div>
<div class="probe" id="sliMin"><div class="logo">L</div><div><span>Commons</span><br>Free media repository</div></div>
<div class="probe" id="sliConcat"><div class="logo">L</div><div><span>Commons Free media repository</span></div></div>
<div class="probe" id="sliLongest"><div class="logo">L</div><div><span>Free media repository</span></div></div>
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

internal partial class Program
{

internal static void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"CHECK FAILED: {name}");
    Console.WriteLine($"ok: {name}");
}

internal static void CheckSwitchIsolation(string at) => Check(
    BrowserPageView.OwnerPumpEnabled == suiteStartOwnerPump
    && BrowserPageView.SnapshotPaintEnabled == suiteStartSnapshotPaint
    && BrowserPageView.OwnerInputEnabled == suiteStartOwnerInput
    && BrowserPageView.FragmentIndexEnabled == suiteStartFragmentIndex,
    $"isolation: feature switches hold their suite-start values {at} " +
    $"(owner={BrowserPageView.OwnerPumpEnabled}/{suiteStartOwnerPump}, snapshot={BrowserPageView.SnapshotPaintEnabled}/{suiteStartSnapshotPaint}, " +
    $"input={BrowserPageView.OwnerInputEnabled}/{suiteStartOwnerInput}, index={BrowserPageView.FragmentIndexEnabled}/{suiteStartFragmentIndex})");

internal static async Task<bool> ThrowsAsync<TException>(Task task) where TException : Exception
{
    try { await task; return false; }
    catch (TException) { return true; }
}

internal static string PageText(BrowserPageView view) =>
    view.Document is { } document
        ? string.Concat(document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Text).Select(n => n.Text))
        : "";

// Regime-aware input settle (Gate D completion, Report 9): in
// owner-input mode a dispatched click is QUEUED - its effects land
// when the document's owner processes it, and the product publishes
// the click's full outcome before the processed counter moves, so
// waiting on that counter observes settled state. Outside that mode
// the dispatch was synchronous and this returns at once. Bounded:
// on timeout the caller's own assertion on the click's effect fails
// on its own terms.
internal static async Task<bool> InputSettled(BrowserPageView view, long baseline)
{
    if (!view.DispatchClickWasQueued) return true;
    for (var i = 0; i < 300; i++)
    {
        if (view.QueuedInputsProcessed + view.QueuedInputsDiscarded > baseline) return true;
        await Task.Delay(10);
    }
    return view.QueuedInputsProcessed + view.QueuedInputsDiscarded > baseline;
}

internal static bool Throws<T>(Action action) where T : Exception
{
    try { action(); return false; }
    catch (T) { return true; }
    catch { return false; }
}

    internal static bool suiteStartOwnerPump = BrowserPageView.OwnerPumpEnabled;
    internal static bool suiteStartSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
    internal static bool suiteStartOwnerInput = BrowserPageView.OwnerInputEnabled;
    internal static bool suiteStartFragmentIndex = BrowserPageView.FragmentIndexEnabled;
}

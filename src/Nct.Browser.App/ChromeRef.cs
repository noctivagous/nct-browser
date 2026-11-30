using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App;

/// <summary>
/// The Chrome for Testing reference, queried live over the Chrome DevTools
/// Protocol (the side-by-side launcher starts it with
/// --remote-debugging-port=9223). The collectors return text in the same
/// shapes as DebugInfo's NCT collectors, so the debug window can split a
/// tab vertically — NCT on top, Chrome below — and the debug server can
/// serve /chrome/* beside /*. Chrome is the reference: where the two
/// texts disagree, Chrome is right and the NCT side has the bug.
///
/// When Chrome is not running, every collector returns an
/// "(unavailable: ...)" line instead of throwing, so a pane explains
/// itself. One page target (the first) is read; whichever URL Chrome is
/// showing is what gets collected — the state text says which.
/// </summary>
public static class ChromeRef
{
    public const string CdpHttp = "http://127.0.0.1:9223";

    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(3) };
    private static readonly SemaphoreSlim gate = new(1, 1);
    private static ClientWebSocket? socket;
    private static int nextId;
    private static string? lastError;

    public static async Task<string> ForTabAsync(string tab) => tab switch
    {
        "State" => await StateTextAsync(),
        "DOM" => await DomDumpAsync(),
        "Fragments" => await FragmentsTextAsync(),
        "Styles" => await StylesDumpAsync(),
        _ => "",
    };

    public static async Task<string> StateTextAsync()
    {
        try
        {
            var value = await EvaluateAsync(
                "({ url: location.href, title: document.title, " +
                "viewport: innerWidth + ' x ' + innerHeight, " +
                "elements: document.querySelectorAll('*').length, " +
                "readyState: document.readyState })");
            var b = new StringBuilder();
            b.AppendLine($"url: {value.GetProperty("url").GetString()}");
            b.AppendLine($"title: {value.GetProperty("title").GetString()}");
            b.AppendLine($"viewport: {value.GetProperty("viewport").GetString()}");
            b.AppendLine($"elements: {value.GetProperty("elements").GetInt32()}");
            b.AppendLine($"readyState: {value.GetProperty("readyState").GetString()}");
            b.AppendLine($"source: Chrome for Testing over CDP ({CdpHttp})");
            return b.ToString();
        }
        catch (Exception ex) { return Unavailable(ex); }
    }

    public static async Task<string> DomDumpAsync()
    {
        try { return (await EvaluateAsync(DomDumpJs)).GetString() ?? ""; }
        catch (Exception ex) { return Unavailable(ex); }
    }

    public static async Task<string> FragmentsTextAsync()
    {
        try { return (await EvaluateAsync(FragmentsJs)).GetString() ?? ""; }
        catch (Exception ex) { return Unavailable(ex); }
    }

    public static async Task<string> StylesDumpAsync()
    {
        try { return (await EvaluateAsync(StylesJs)).GetString() ?? ""; }
        catch (Exception ex) { return Unavailable(ex); }
    }

    private static string Unavailable(Exception ex)
    {
        var message = $"{ex.GetType().Name}: {ex.Message}";
        if (message != lastError)
        {
            lastError = message;
            BrowserDebugLog.Log("chrome-ref", $"unavailable: {message}");
        }
        return $"(chrome reference unavailable: {message} — start it with tools/compare/launch-side-by-side.ps1)";
    }

    // ------------------------------------------------------------ CDP plumbing

    private static async Task<JsonElement> EvaluateAsync(string expression)
    {
        var result = await CallAsync("Runtime.evaluate",
            new { expression, returnByValue = true });
        if (result.TryGetProperty("exceptionDetails", out var details))
            throw new InvalidOperationException(
                details.TryGetProperty("text", out var text) ? text.GetString() : "evaluation failed");
        return result.GetProperty("result").GetProperty("value").Clone();
    }

    private static async Task<JsonElement> CallAsync(string method, object parameters)
    {
        await gate.WaitAsync();
        try
        {
            var ws = await ResolveSocketAsync();
            var id = ++nextId;
            var payload = JsonSerializer.Serialize(new { id, method, @params = parameters });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(payload)),
                WebSocketMessageType.Text, true, timeout.Token);
            while (true)
            {
                var text = await ReceiveTextAsync(ws, timeout.Token);
                using var doc = JsonDocument.Parse(text);
                if (!doc.RootElement.TryGetProperty("id", out var idEl) || idEl.GetInt32() != id)
                    continue; // an event, not our response
                if (doc.RootElement.TryGetProperty("error", out var error))
                    throw new InvalidOperationException($"CDP {method}: {error}");
                return doc.RootElement.GetProperty("result").Clone();
            }
        }
        catch
        {
            // A dead socket must not poison the next call.
            try { socket?.Dispose(); } catch { }
            socket = null;
            throw;
        }
        finally { gate.Release(); }
    }

    private static async Task<ClientWebSocket> ResolveSocketAsync()
    {
        if (socket is { State: WebSocketState.Open }) return socket;
        try { socket?.Dispose(); } catch { }
        socket = null;

        var json = await http.GetStringAsync($"{CdpHttp}/json/list");
        using var doc = JsonDocument.Parse(json);
        string? wsUrl = null;
        foreach (var target in doc.RootElement.EnumerateArray())
        {
            if (target.TryGetProperty("type", out var type) && type.GetString() == "page" &&
                target.TryGetProperty("webSocketDebuggerUrl", out var url))
            {
                wsUrl = url.GetString();
                break;
            }
        }
        if (wsUrl is null) throw new InvalidOperationException("no page target in Chrome for Testing");

        var ws = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await ws.ConnectAsync(new Uri(wsUrl), timeout.Token);
        socket = ws;
        lastError = null;
        BrowserDebugLog.Log("chrome-ref", $"connected to {wsUrl}");
        return ws;
    }

    private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var stream = new MemoryStream();
        while (true)
        {
            var received = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (received.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("CDP socket closed");
            stream.Write(buffer, 0, received.Count);
            if (received.EndOfMessage) break;
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    // ------------------------------------------------------------ page walkers
    // Same shapes as the NCT collectors: the DOM dump indents like
    // DebugInfo.DumpNode (minus node ids, which Chrome does not have),
    // fragments carry the DOM path compare.py joins on, styles are capped
    // at 60 elements like DebugInfo.StylesDump. Chrome's computed styles
    // are RESOLVED values (px), where NCT's are the cascaded values as
    // declared (em, %) — the panes are read with that in mind.

    private const string PathOfJs = """
        function pathOf(el) {
          const parts = [];
          let n = el;
          while (n && n.nodeType === 1) {
            let i = 0, s = n.previousElementSibling;
            while (s) { if (s.tagName === n.tagName) i++; s = s.previousElementSibling; }
            parts.unshift(n.tagName.toLowerCase() + '[' + i + ']');
            n = n.parentElement;
          }
          return '/' + parts.join('/');
        }
        """;

    private const string DomDumpJs = """
        (() => {
          const ATTRS = ["id","class","href","src","rel","style","lang","dir"];
          const lines = [];
          function walk(node, depth) {
            const pad = "  ".repeat(depth);
            if (node.nodeType === 9) { lines.push(pad + "#document"); }
            else if (node.nodeType === 1) {
              let s = pad + "<" + node.tagName.toLowerCase();
              for (const a of ATTRS) {
                const v = node.getAttribute(a);
                if (v !== null) s += " " + a + "=\"" + v + "\"";
              }
              lines.push(s + ">");
            } else if (node.nodeType === 3) {
              let t = node.data.replace(/\n/g, "\\n");
              if (t.length > 80) t = t.slice(0, 80) + "…";
              lines.push(pad + "\"" + t + "\"");
              return;
            } else if (node.nodeType === 8) {
              lines.push(pad + "<!-- " + node.data + " -->");
              return;
            } else { return; }
            for (const c of node.childNodes) walk(c, depth + 1);
          }
          walk(document, 0);
          return lines.join("\n");
        })()
        """;

    private static readonly string FragmentsJs = FragmentsTemplate.Replace("PATHOF", PathOfJs);
    private static readonly string StylesJs = StylesTemplate.Replace("PATHOF", PathOfJs);

    private const string FragmentsTemplate = """
        (() => {
          PATHOF
          const els = document.querySelectorAll('*');
          const lines = [els.length + " elements (border boxes, page coordinates)"];
          for (const el of els) {
            const r = el.getBoundingClientRect();
            lines.push(pathOf(el) + " border=(" +
              (r.x + window.scrollX).toFixed(0) + "," +
              (r.y + window.scrollY).toFixed(0) + "," +
              r.width.toFixed(0) + "x" + r.height.toFixed(0) + ")");
          }
          return lines.join("\n");
        })()
        """;

    private const string StylesTemplate = """
        (() => {
          PATHOF
          const PROPS = ["display","position","float","clear","width","height",
            "max-width","margin","padding","font-size","font-family",
            "font-weight","font-style","line-height","color",
            "background-color","text-align","visibility"];
          const lines = [];
          let shown = 0;
          for (const el of document.querySelectorAll('*')) {
            const cs = getComputedStyle(el);
            const parts = [];
            for (const p of PROPS) {
              const v = cs.getPropertyValue(p);
              if (v) parts.push(p + "=" + v);
            }
            if (!parts.length) continue;
            lines.push("<" + el.tagName.toLowerCase() + "> [" + pathOf(el) + "]: " +
              parts.sort().join("; "));
            if (++shown >= 60) { lines.push("… (truncated at 60 elements)"); break; }
          }
          return lines.length ? lines.join("\n") : "(no element has computed values)";
        })()
        """;
}

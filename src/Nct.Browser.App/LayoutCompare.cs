using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

namespace Nct.Browser.App;

/// <summary>
/// Headless layout comparison (--layout, --chrome-layout,
/// --layout-compare). Both browsers report layout in the AI Live
/// Editor's schemaVersion-2 snapshot format: Chrome by evaluating
/// the editor's own in-page capture (LayoutCapture.js, extracted
/// from ALE's page bridge) in a headless Chrome for Testing at the
/// same viewport, this browser by projecting its fragment snapshot
/// into the same shape — same stableId rule (element id, else a
/// cssPath of tag / tag:nth-of-type segments capped at 8), same
/// document coordinates, same positive-area filter, same 2,000
/// element cap. The comparison joins boxes by stableId and reports,
/// per box, the binary intersection result (do the two browsers'
/// boxes for the same element overlap at all) alongside the
/// geometric deltas, so a page whose boxes are merely imprecise
/// reads differently from one whose boxes are somewhere else
/// entirely.
/// </summary>
public static class LayoutCompare
{
    private const int MaxElements = 2000;

    // ------------------------------------------------------------------
    // This browser's dump, in the ALE capture shape.
    // ------------------------------------------------------------------

    public static string BuildNctDump(BrowserPageView view, Uri url, int width, int height)
    {
        var document = view.Document ?? throw new InvalidOperationException("No page was loaded.");
        var layout = view.Layout ?? throw new InvalidOperationException("No page was laid out.");

        var boxes = new Dictionary<string, (double Left, double Top, double Right, double Bottom)>(StringComparer.Ordinal);
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.SourceNodeId is not { } nodeId) continue;
            var r = fragment.BorderBox;
            if (boxes.TryGetValue(nodeId, out var u))
                boxes[nodeId] = (Math.Min(u.Left, r.X), Math.Min(u.Top, r.Y),
                    Math.Max(u.Right, r.X + r.Width), Math.Max(u.Bottom, r.Y + r.Height));
            else boxes[nodeId] = (r.X, r.Y, r.X + r.Width, r.Y + r.Height);
        }

        // ALE's capture scopes at documentElement and enumerates
        // its descendants, so the root element itself is not in
        // Chrome's list; mirror that here.
        var rootElement = document.DocumentNode.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
        var elements = new List<object>();
        int positiveArea = 0;
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element || ReferenceEquals(node, rootElement)) continue;
            if (!boxes.TryGetValue(node.Id, out var b)) continue;
            double w = b.Right - b.Left, h = b.Bottom - b.Top;
            if (w <= 0 || h <= 0) continue;
            positiveArea++;
            if (elements.Count >= MaxElements) continue;
            string? id = NullIfEmpty(node.GetAttribute("id"));
            var classes = (node.GetAttribute("class") ?? "")
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray();
            elements.Add(new
            {
                tagName = node.Name.ToUpperInvariant(),
                id,
                classList = classes.Length > 0 ? classes : null,
                rect = RectJson(b.Left, b.Top, w, h),
                stableId = StableId(node),
                parentStableId = ParentStableId(node),
            });
        }

        var payload = new
        {
            ok = true,
            schemaVersion = 2,
            coordinateSpace = "document",
            page = new
            {
                url = url.AbsoluteUri,
                viewport = new { width, height, devicePixelRatio = 1 },
                scroll = new { x = 0, y = 0 },
            },
            computedStyleWhitelist = Array.Empty<string>(),
            elements,
            truncated = positiveArea > MaxElements,
            via = "nct-headless",
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    private static object RectJson(double x, double y, double w, double h) => new
    {
        x, y, width = w, height = h, left = x, top = y, right = x + w, bottom = y + h,
    };

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string StableId(BrowserDocument.Node node)
    {
        if (NullIfEmpty(node.GetAttribute("id")) is { } id) return "id:" + id;
        return "path:" + CssPath(node);
    }

    private static string? ParentStableId(BrowserDocument.Node node)
    {
        var parent = ParentElement(node);
        return parent is null ? null : StableId(parent);
    }

    private static BrowserDocument.Node? ParentElement(BrowserDocument.Node node) =>
        node.Parent is { Kind: BrowserNodeKind.Element } parent ? parent : null;

    /// <summary>The page bridge's cssPath, mirrored: walk up at
    /// most 8 segments; an id ancestor becomes "#id" and stops the
    /// walk; a segment gains :nth-of-type(k) when the parent has
    /// more than one element child with the same tag.</summary>
    private static string CssPath(BrowserDocument.Node node)
    {
        var parts = new List<string>();
        BrowserDocument.Node? current = node;
        while (current is { Kind: BrowserNodeKind.Element } && parts.Count < 8)
        {
            if (NullIfEmpty(current.GetAttribute("id")) is { } id)
            {
                parts.Insert(0, "#" + id);
                break;
            }
            string tag = current.Name.ToLowerInvariant();
            var parent = ParentElement(current);
            if (parent is null)
            {
                parts.Insert(0, tag);
                break;
            }
            var sameTag = parent.Children
                .Where(c => c.Kind == BrowserNodeKind.Element && string.Equals(c.Name, current.Name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            parts.Insert(0, sameTag.Count > 1 ? $"{tag}:nth-of-type({sameTag.IndexOf(current) + 1})" : tag);
            current = parent;
        }
        return string.Join(">", parts);
    }

    // ------------------------------------------------------------------
    // Chrome's dump: headless Chrome for Testing + the ALE capture.
    // ------------------------------------------------------------------

    public static string? ResolveChromePath(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath)) return overridePath;
        var env = Environment.GetEnvironmentVariable("NCT_CHROME_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        const string root = @"C:\dev\chrome-for-testing";
        if (Directory.Exists(root))
        {
            foreach (var versionDir in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.Ordinal))
            {
                var candidate = Path.Combine(versionDir, "chrome-win64", "chrome.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        foreach (var candidate in new[]
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        })
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    public static async Task<string> CaptureChromeDumpAsync(Uri pageUri, int width, int height, string? chromePathOverride)
    {
        var exe = ResolveChromePath(chromePathOverride)
            ?? throw new FileNotFoundException(
                "No Chrome executable found for --chrome-layout/--layout-compare. " +
                "Pass --chrome-path <chrome.exe> or set NCT_CHROME_PATH.");
        int port = FreePort();
        var profile = Path.Combine(Path.GetTempPath(), "nct-chrome-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[]
        {
            "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
            "--force-device-scale-factor=1", $"--remote-debugging-port={port}",
            $"--user-data-dir={profile}", $"--window-size={width},{height}", "about:blank",
        })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Chrome.");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
            var wsUrl = await PollVersionAsync(port, timeout.Token);
            await using var cdp = new CdpConnection();
            await cdp.ConnectAsync(new Uri(wsUrl), timeout.Token);

            var target = await cdp.CallAsync("Target.createTarget", new { url = "about:blank" }, null, timeout.Token);
            string targetId = target.GetProperty("targetId").GetString()!;
            var attach = await cdp.CallAsync("Target.attachToTarget", new { targetId, flatten = true }, null, timeout.Token);
            string session = attach.GetProperty("sessionId").GetString()!;

            // Equal viewports are the comparison's precondition:
            // pin Chrome's layout viewport to the same W x H at
            // scale factor 1 rather than trusting the window size.
            await cdp.CallAsync("Emulation.setDeviceMetricsOverride",
                new { width, height, deviceScaleFactor = 1, mobile = false }, session, timeout.Token);
            await cdp.CallAsync("Page.enable", null, session, timeout.Token);
            await cdp.CallAsync("Page.navigate", new { url = pageUri.AbsoluteUri }, session, timeout.Token);
            await cdp.WaitEventAsync("Page.loadEventFired", session, TimeSpan.FromSeconds(90), timeout.Token);
            for (int i = 0; i < 100; i++)
            {
                var state = await EvaluateAsync(cdp, session, "document.readyState", timeout.Token);
                if (state.ValueKind == JsonValueKind.String && state.GetString() == "complete") break;
                await Task.Delay(200, timeout.Token);
            }
            await Task.Delay(500, timeout.Token);

            var script = LoadCaptureScript();
            var payload = JsonSerializer.Serialize(new
            {
                maxTotal = MaxElements,
                coordinateSpace = "document",
                includeComputedStyles = false,
                includeTextSnippets = false,
            });
            var value = await EvaluateAsync(cdp, session, $"({script})({payload})", timeout.Token);
            if (value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Chrome layout capture returned {value.ValueKind}, not an object.");
            return value.GetRawText();
        }
        finally
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            try { Directory.Delete(profile, recursive: true); } catch { /* temp litter is acceptable */ }
        }
    }

    private static string LoadCaptureScript()
    {
        var assembly = typeof(LayoutCompare).Assembly;
        using var stream = assembly.GetManifestResourceStream("Nct.Browser.App.LayoutCapture.js")
            ?? throw new InvalidOperationException("The embedded LayoutCapture.js resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<string> PollVersionAsync(int port, CancellationToken token)
    {
        using var http = new HttpClient();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/version", token);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("webSocketDebuggerUrl", out var ws))
                    return ws.GetString()!;
            }
            catch (HttpRequestException) { /* not up yet */ }
            await Task.Delay(200, token);
        }
        throw new TimeoutException("Chrome's remote debugging endpoint did not come up within 20 seconds.");
    }

    private static async Task<JsonElement> EvaluateAsync(CdpConnection cdp, string session, string expression, CancellationToken token)
    {
        var result = await cdp.CallAsync("Runtime.evaluate",
            new { expression, returnByValue = true, awaitPromise = true }, session, token);
        if (result.TryGetProperty("exceptionDetails", out var exception))
        {
            string text = exception.TryGetProperty("text", out var t) ? t.GetString() ?? "evaluation failed" : "evaluation failed";
            string description = "";
            if (exception.TryGetProperty("exception", out var inner) && inner.TryGetProperty("description", out var d))
                description = d.GetString() ?? "";
            throw new InvalidOperationException($"Chrome evaluation failed: {text} {description}".Trim());
        }
        return result.GetProperty("result").GetProperty("value").Clone();
    }

    // ------------------------------------------------------------------
    // The comparison.
    // ------------------------------------------------------------------

    public sealed record CompareOutcome(string Json, int Compared, int Intersecting, int Disjoint, int Missing, int BeyondTolerance)
    {
        public bool Clean => Disjoint == 0 && Missing == 0 && BeyondTolerance == 0;
    }

    private sealed record Box(string StableId, string? TagName, double X, double Y, double Width, double Height)
    {
        public double Right => X + Width;
        public double Bottom => Y + Height;
    }

    public static CompareOutcome Compare(string nctJson, string chromeJson, double tolerance)
    {
        var nct = ParseDump(nctJson);
        var chrome = ParseDump(chromeJson);

        var chromeQueues = new Dictionary<string, Queue<Box>>(StringComparer.Ordinal);
        foreach (var box in chrome.Elements)
        {
            if (!chromeQueues.TryGetValue(box.StableId, out var queue)) chromeQueues[box.StableId] = queue = new Queue<Box>();
            queue.Enqueue(box);
        }

        var rows = new List<object>();
        var onlyInNct = new List<string>();
        int compared = 0, intersecting = 0, beyond = 0;
        foreach (var ours in nct.Elements)
        {
            if (!chromeQueues.TryGetValue(ours.StableId, out var queue) || queue.Count == 0)
            {
                onlyInNct.Add(ours.StableId);
                continue;
            }
            var theirs = queue.Dequeue();
            compared++;
            double overlapW = Math.Min(ours.Right, theirs.Right) - Math.Max(ours.X, theirs.X);
            double overlapH = Math.Min(ours.Bottom, theirs.Bottom) - Math.Max(ours.Y, theirs.Y);
            bool hits = overlapW > 0 && overlapH > 0;
            double area = hits ? overlapW * overlapH : 0;
            if (hits) intersecting++;
            double dx = ours.X - theirs.X, dy = ours.Y - theirs.Y;
            double dw = ours.Width - theirs.Width, dh = ours.Height - theirs.Height;
            bool within = Math.Abs(dx) <= tolerance && Math.Abs(dy) <= tolerance &&
                          Math.Abs(dw) <= tolerance && Math.Abs(dh) <= tolerance;
            if (!within) beyond++;
            rows.Add(new
            {
                stableId = ours.StableId,
                tagName = ours.TagName,
                intersects = hits,
                intersectionArea = Math.Round(area, 2),
                withinTolerance = within,
                delta = new { dx = Round(dx), dy = Round(dy), dw = Round(dw), dh = Round(dh) },
                nct = RectJson(ours.X, ours.Y, ours.Width, ours.Height),
                chrome = RectJson(theirs.X, theirs.Y, theirs.Width, theirs.Height),
            });
        }
        var onlyInChrome = chromeQueues
            .SelectMany(pair => Enumerable.Repeat(pair.Key, pair.Value.Count))
            .ToList();
        int missing = onlyInNct.Count + onlyInChrome.Count;
        int disjoint = compared - intersecting;

        var report = new
        {
            schemaVersion = 1,
            kind = "layout-compare",
            url = nct.Url,
            viewport = new { width = nct.ViewportWidth, height = nct.ViewportHeight },
            chromeViewport = new { width = chrome.ViewportWidth, height = chrome.ViewportHeight },
            viewportMatch = nct.ViewportWidth == chrome.ViewportWidth && nct.ViewportHeight == chrome.ViewportHeight,
            tolerance,
            summary = new
            {
                compared, intersecting, disjoint,
                withinTolerance = compared - beyond,
                beyondTolerance = beyond,
                onlyInNct = onlyInNct.Count,
                onlyInChrome = onlyInChrome.Count,
                nctElements = nct.Elements.Count,
                chromeElements = chrome.Elements.Count,
                nctTruncated = nct.Truncated,
                chromeTruncated = chrome.Truncated,
            },
            elements = rows,
            onlyInNct,
            onlyInChrome,
        };
        return new CompareOutcome(
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }),
            compared, intersecting, disjoint, missing, beyond);
    }

    private static double Round(double value) => Math.Round(value, 2);

    private static (List<Box> Elements, string Url, int ViewportWidth, int ViewportHeight, bool Truncated) ParseDump(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var elements = new List<Box>();
        if (root.TryGetProperty("elements", out var list))
        {
            foreach (var element in list.EnumerateArray())
            {
                if (!element.TryGetProperty("stableId", out var sid) || sid.ValueKind != JsonValueKind.String) continue;
                if (!element.TryGetProperty("rect", out var rect)) continue;
                elements.Add(new Box(
                    sid.GetString()!,
                    element.TryGetProperty("tagName", out var tag) ? tag.GetString() : null,
                    Num(rect, "x"), Num(rect, "y"), Num(rect, "width"), Num(rect, "height")));
            }
        }
        string url = "";
        int vw = 0, vh = 0;
        if (root.TryGetProperty("page", out var page))
        {
            if (page.TryGetProperty("url", out var u)) url = u.GetString() ?? "";
            if (page.TryGetProperty("viewport", out var viewport))
            {
                vw = (int)Num(viewport, "width");
                vh = (int)Num(viewport, "height");
            }
        }
        bool truncated = root.TryGetProperty("truncated", out var t) && t.ValueKind == JsonValueKind.True;
        return (elements, url, vw, vh, truncated);
    }

    private static double Num(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;

    // ------------------------------------------------------------------
    // Minimal CDP client (browser-level websocket, flattened sessions).
    // ------------------------------------------------------------------

    private sealed class CdpConnection : IAsyncDisposable
    {
        private readonly ClientWebSocket socket = new();
        private readonly Dictionary<int, TaskCompletionSource<JsonElement>> pending = new();
        private readonly List<JsonElement> events = new();
        private readonly SemaphoreSlim eventSignal = new(0);
        private int nextId;
        private Task? reader;

        public async Task ConnectAsync(Uri wsUri, CancellationToken token)
        {
            await socket.ConnectAsync(wsUri, token);
            reader = Task.Run(() => ReadLoopAsync(token), token);
        }

        private async Task ReadLoopAsync(CancellationToken token)
        {
            var buffer = new byte[64 * 1024];
            var message = new MemoryStream();
            try
            {
                while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
                {
                    var result = await socket.ReceiveAsync(buffer, token);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    var text = Encoding.UTF8.GetString(message.ToArray());
                    message.SetLength(0);
                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("id", out var idElement))
                    {
                        int id = idElement.GetInt32();
                        TaskCompletionSource<JsonElement>? waiter;
                        lock (pending) { pending.Remove(id, out waiter); }
                        if (waiter is not null)
                        {
                            if (root.TryGetProperty("error", out var error))
                                waiter.TrySetException(new InvalidOperationException($"CDP error: {error.GetRawText()}"));
                            else if (root.TryGetProperty("result", out var value))
                                waiter.TrySetResult(value.Clone());
                            else
                                waiter.TrySetResult(default);
                        }
                    }
                    else if (root.TryGetProperty("method", out _))
                    {
                        lock (events) events.Add(root.Clone());
                        eventSignal.Release();
                    }
                }
            }
            catch (OperationCanceledException) { /* shutting down */ }
            catch (WebSocketException) { /* shutting down */ }
        }

        public async Task<JsonElement> CallAsync(string method, object? parameters, string? sessionId, CancellationToken token)
        {
            int id = Interlocked.Increment(ref nextId);
            var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (pending) pending[id] = waiter;
            var envelope = new Dictionary<string, object?> { ["id"] = id, ["method"] = method };
            if (sessionId is not null) envelope["sessionId"] = sessionId;
            if (parameters is not null) envelope["params"] = parameters;
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope));
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, token);
            using var registration = token.Register(() => waiter.TrySetCanceled(token));
            return await waiter.Task;
        }

        public async Task WaitEventAsync(string method, string sessionId, TimeSpan timeout, CancellationToken token)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                lock (events)
                {
                    foreach (var e in events)
                    {
                        if (e.TryGetProperty("method", out var m) && m.GetString() == method &&
                            e.TryGetProperty("sessionId", out var s) && s.GetString() == sessionId)
                            return;
                    }
                }
                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException($"Chrome did not raise {method} within {timeout.TotalSeconds:0} seconds.");
                await eventSignal.WaitAsync(TimeSpan.FromMilliseconds(250), token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (socket.State == WebSocketState.Open)
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
            }
            catch { /* best effort */ }
            socket.Dispose();
            if (reader is not null)
            {
                try { await reader; } catch { /* reader faults are teardown noise */ }
            }
        }
    }
}

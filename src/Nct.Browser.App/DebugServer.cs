using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App;

/// <summary>
/// The agent-facing debug server inside the browser: an HTTP listener on
/// 127.0.0.1:8797 that answers questions about the ACTUAL OPEN APP — its live
/// document, layout, paint surface and log — and can drive it (navigate,
/// click, evaluate script, render its own screenshot). Everything reads the
/// shell's live BrowserPageView through DebugBridge, marshalled onto the UI
/// thread. Endpoints:
///   GET  /health            liveness + pid
///   GET  /state             state summary as JSON
///   GET  /dom               the live DOM tree, indented text
///   GET  /fragments         the live fragment list
///   GET  /styles            computed styles per element
///   GET  /diagnostics       every diagnostic list
///   GET  /log               the debug log tail
///   GET  /chrome/state      the Chrome for Testing reference, same shapes
///   GET  /chrome/dom        as the NCT endpoints above, read live over CDP
///   GET  /chrome/fragments  (127.0.0.1:9223); an "(unavailable: ...)" text
///   GET  /chrome/styles     when Chrome is not running
///   GET  /screenshot.png    the page as the pipeline renders it (?w=width)
///   POST /navigate?url=     navigate the shell
///   POST /back              traverse session history back (shell traversal)
///   POST /forward           traverse session history forward (shell traversal)
///   POST /reload            reload the current page (shell reload, in place)
///   POST /eval              body = script; runs in the page, returns result
///   POST /click?x=&y=       dispatch a click at layout coordinates
///   POST /log/clear         clear the debug log
/// </summary>
public static class DebugServer
{
    public const string Prefix = "http://127.0.0.1:8797/";
    private static bool started;

    /// <summary>
    /// This launch's debug token, or null when the server is off. The
    /// server is opt-in (NCT_BROWSER_DEBUG_SERVER=1) and the token is
    /// generated fresh at every launch — it is never configured, never
    /// stored, and dies with the process. It is shown only where the
    /// user already looks: the debug window's state text and the debug
    /// log (the harness read path). See docs/PRIVILEGE-BOUNDARY.md.
    /// </summary>
    public static string? CurrentToken { get; private set; }

    public static void Start()
    {
        if (started) return;
        if (Environment.GetEnvironmentVariable("NCT_BROWSER_DEBUG_SERVER") != "1") return;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var policy = new DebugAccessPolicy(token);
        CurrentToken = token;
        started = true;
        BrowserDebugLog.Log("debug-server", $"debug token (this launch): {token}");
        _ = Task.Run(() => RunAsync(policy));
    }

    private static async Task RunAsync(DebugAccessPolicy policy)
    {
        HttpListener listener;
        try
        {
            listener = new HttpListener();
            listener.Prefixes.Add(Prefix);
            listener.Start();
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("debug-server", ex);
            return;
        }
        BrowserDebugLog.Log("debug-server", $"listening on {Prefix}");
        while (true)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(context, policy));
        }
    }

    private static async Task HandleAsync(HttpListenerContext context, DebugAccessPolicy policy)
    {
        var request = context.Request;
        if (!policy.Allows(request.Headers["Host"], request.Headers["Origin"], request.Headers["X-Nct-Debug-Token"]))
        {
            context.Response.StatusCode = 403;
            context.Response.Close();
            return;
        }
        var path = request.Url?.AbsolutePath ?? "/";
        var method = request.HttpMethod;
        try
        {
            switch (path)
            {
                case "/health":
                    await WriteJsonAsync(context, new { ok = true, app = "Nct.Browser", pid = Environment.ProcessId });
                    break;
                case "/state":
                    var state = await OnUiAsync(() => DebugInfo.StateText(DebugBridge.Current.View));
                    await WriteTextAsync(context, state);
                    break;
                case "/dom":
                    await WriteTextAsync(context, await OnUiAsync(() => DebugInfo.DomDump(DebugBridge.Current.View)));
                    break;
                case "/fragments":
                    await WriteTextAsync(context, await OnUiAsync(() => DebugInfo.FragmentDump(DebugBridge.Current.View)));
                    break;
                case "/lines":
                    var linesJson = await OnUiAsync(() => DebugInfo.LinesJson(DebugBridge.Current.View));
                    await WriteBytesAsync(context, Encoding.UTF8.GetBytes(linesJson), "application/json");
                    break;
                case "/styles":
                    await WriteTextAsync(context, await OnUiAsync(() => DebugInfo.StylesDump(DebugBridge.Current.View)));
                    break;
                case "/diagnostics":
                    await WriteTextAsync(context, await OnUiAsync(() => DebugInfo.DiagnosticsText(DebugBridge.Current.View)));
                    break;
                case "/log":
                    await WriteTextAsync(context, DebugInfo.LogText());
                    break;
                case "/chrome/state":
                    await WriteTextAsync(context, await ChromeRef.StateTextAsync());
                    break;
                case "/chrome/dom":
                    await WriteTextAsync(context, await ChromeRef.DomDumpAsync());
                    break;
                case "/chrome/fragments":
                    await WriteTextAsync(context, await ChromeRef.FragmentsTextAsync());
                    break;
                case "/chrome/styles":
                    await WriteTextAsync(context, await ChromeRef.StylesDumpAsync());
                    break;
                case "/screenshot.png":
                    var width = double.TryParse(request.QueryString["w"], out var w) && w > 0 ? w : 0;
                    var png = await OnUiAsync(() =>
                    {
                        var view = DebugBridge.Current.View ?? throw new InvalidOperationException("no page view");
                        return view.RenderPng(width > 0 ? width : Math.Max(320, view.LastViewportWidth));
                    });
                    await WriteBytesAsync(context, png, "image/png");
                    break;
                case "/navigate":
                    var url = request.QueryString["url"] ?? throw new ArgumentException("url query parameter required");
                    if (DebugBridge.Current.Navigate is not { } navigate) throw new InvalidOperationException("shell not registered");
                    // Start the navigation on the UI thread without awaiting its
                    // completion here: awaiting the shell's async navigation
                    // through InvokeOnMainThreadAsync(Func<Task>) never returns
                    // (observed live: the handler parked, the navigation never
                    // started). Callers poll /state for the settled page.
                    await OnUiAsync(() => { _ = navigate(new Uri(url)); return true; });
                    await WriteJsonAsync(context, new { ok = true, url, started = true });
                    break;
                case "/back":
                    // Shell history traversal, like the shell's Back
                    // button: started on the UI thread without awaiting
                    // (a cross-document traversal runs the pipeline);
                    // callers poll /state for the settled page.
                    await OnUiAsync(() => { if (DebugBridge.Current.View is { } backView) _ = backView.TraverseHistoryAsync(-1); return true; });
                    await WriteJsonAsync(context, new { ok = true, started = true });
                    break;
                case "/forward":
                    await OnUiAsync(() => { if (DebugBridge.Current.View is { } forwardView) _ = forwardView.TraverseHistoryAsync(1); return true; });
                    await WriteJsonAsync(context, new { ok = true, started = true });
                    break;
                case "/reload":
                    // Shell reload, like the shell's Reload button: the
                    // pipeline re-runs and replaces the current entry
                    // in place. Callers poll /state for the settled page.
                    await OnUiAsync(() => { if (DebugBridge.Current.View is { } reloadView) _ = reloadView.ReloadAsync(); return true; });
                    await WriteJsonAsync(context, new { ok = true, started = true });
                    break;
                case "/eval":
                    string script;
                    using (var reader = new StreamReader(request.InputStream, Encoding.UTF8)) script = await reader.ReadToEndAsync();
                    var result = await OnUiAsync(() => DebugBridge.Current.View?.Evaluate(script));
                    await WriteJsonAsync(context, new { ok = true, result = result?.ToString(), type = result?.GetType().Name });
                    break;
                case "/click":
                    var x = double.Parse(request.QueryString["x"] ?? "0");
                    var y = double.Parse(request.QueryString["y"] ?? "0");
                    var prevented = await OnUiAsync(() => DebugBridge.Current.View?.DispatchClick(x, y) ?? false);
                    // Owner-queue input (Report 7, WS2): the click
                    // was posted to the document's owner; the
                    // response acknowledges the POST, not the
                    // processing. The link follow-up, if the page
                    // does not prevent it, arrives through the
                    // view's LinkNavigationRequested event (the
                    // shell's subscription navigates), so the
                    // endpoint must not hit-test anything itself.
                    if (DebugBridge.Current.View is { DispatchClickWasQueued: true })
                    {
                        await WriteJsonAsync(context, new { ok = true, queued = true });
                        break;
                    }
                    // Mirror the shell's tap: an unprevented click on a
                    // link navigates (through the shell's delegate, so
                    // history and status stay consistent).
                    string? followedLink = null;
                    if (!prevented && DebugBridge.Current.View is { } clickView && DebugBridge.Current.Navigate is { } clickNavigate)
                    {
                        followedLink = await OnUiAsync(() => clickView.HitTestLink(x, y));
                        if (followedLink is not null && Uri.TryCreate(followedLink, UriKind.Absolute, out var linkUri))
                            await OnUiAsync(() => { _ = clickNavigate(linkUri); return true; });
                        else followedLink = null;
                    }
                    await WriteJsonAsync(context, new { ok = true, defaultPrevented = prevented, followedLink });
                    break;
                case "/controls":
                    var controlsJson = await OnUiAsync(() => DebugInfo.ControlsJson(DebugBridge.Current.View));
                    await WriteBytesAsync(context, Encoding.UTF8.GetBytes(controlsJson), "application/json");
                    break;
                case "/key":
                    var key = request.QueryString["key"] ?? throw new ArgumentException("key query parameter required");
                    var keyHandled = await OnUiAsync(() => DebugBridge.Current.View?.SendKey(key) ?? false);
                    await WriteJsonAsync(context, new { ok = true, handled = keyHandled });
                    break;
                case "/text":
                    string text;
                    using (var reader = new StreamReader(request.InputStream, Encoding.UTF8)) text = await reader.ReadToEndAsync();
                    var textHandled = await OnUiAsync(() => DebugBridge.Current.View?.InsertText(text) ?? false);
                    await WriteJsonAsync(context, new { ok = true, handled = textHandled });
                    break;
                case "/imehost":
                    // Shows the shell's native edit host over the
                    // focused text control (the platform IME surface).
                    var hostShown = await OnUiAsync(() =>
                    {
                        if (MainPage.Current is not { } page) return false;
                        page.ShowImeHostForFocused();
                        return DebugBridge.Current.View?.FocusedControlId is not null;
                    });
                    await WriteJsonAsync(context, new { ok = true, shown = hostShown });
                    break;
                case "/ime":
                    string imeText;
                    using (var reader = new StreamReader(request.InputStream, Encoding.UTF8)) imeText = await reader.ReadToEndAsync();
                    string op = request.QueryString["op"] ?? "update";
                    var imeHandled = await OnUiAsync(() => op switch
                    {
                        "start" => DebugBridge.Current.View?.BeginComposition() ?? false,
                        "update" => DebugBridge.Current.View?.UpdateComposition(imeText) ?? false,
                        "end" => DebugBridge.Current.View?.EndComposition(commit: true) ?? false,
                        "cancel" => DebugBridge.Current.View?.EndComposition(commit: false) ?? false,
                        _ => false,
                    });
                    await WriteJsonAsync(context, new { ok = true, handled = imeHandled });
                    break;
                case "/log/clear":
                    BrowserDebugLog.Clear();
                    await WriteJsonAsync(context, new { ok = true });
                    break;
                default:
                    context.Response.StatusCode = 404;
                    await WriteTextAsync(context, "unknown endpoint");
                    break;
            }
            BrowserDebugLog.Log("debug-server", $"{method} {path} ok");
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("debug-server", ex);
            try
            {
                context.Response.StatusCode = 500;
                await WriteJsonAsync(context, new { ok = false, error = $"{ex.GetType().Name}: {ex.Message}" });
            }
            catch { }
        }
    }

    private static Task<T> OnUiAsync<T>(Func<T> action)
    {
        // Headless serve mode has no MAUI dispatcher, so the main-
        // thread marshal throws; the view is thread-agnostic (the
        // one-shot headless path already runs it on arbitrary pool
        // threads), so run directly. Shelled runs keep the marshal.
        try { return MainThread.InvokeOnMainThreadAsync(action); }
        catch (InvalidOperationException)
        {
            try { return Task.FromResult(action()); }
            catch (Exception ex) { return Task.FromException<T>(ex); }
        }
    }

    private static async Task WriteTextAsync(HttpListenerContext context, string text) =>
        await WriteBytesAsync(context, Encoding.UTF8.GetBytes(text), "text/plain; charset=utf-8");

    private static async Task WriteJsonAsync(HttpListenerContext context, object value) =>
        await WriteBytesAsync(context, JsonSerializer.SerializeToUtf8Bytes(value), "application/json");

    private static async Task WriteBytesAsync(HttpListenerContext context, byte[] bytes, string contentType)
    {
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes);
        context.Response.Close();
    }
}

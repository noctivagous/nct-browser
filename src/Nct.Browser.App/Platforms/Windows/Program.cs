using System.Runtime.InteropServices;
using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using SkiaSharp;
using System.Text.RegularExpressions;

namespace Nct.Browser.App.WinUI;

internal static class Program
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [STAThread]
    private static int Main(string[] args)
    {
        // A Windows app has no console of its own. Attach to the invoking
        // console when present, while preserving redirected output handles.
        if (args.Length > 0) AttachConsole(unchecked((uint)-1));
        try
        {
            var options = LaunchOptions.Parse(args);
            LaunchOptions.Current = options;
            if (options.Help) { Console.WriteLine(LaunchOptions.Usage); return 0; }
            if (options.Headless) return RenderAsync(options).GetAwaiter().GetResult();
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Microsoft.UI.Xaml.Application.Start(_ =>
            {
                var context = new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
            return 0;
        }
        catch (Exception ex)
        {
            // A requested comparison that could not run is an
            // INCOMPLETE result (exit 2) with a failure report at
            // the requested path - never a bare error and never a
            // parity verdict. All other failures keep exit 1.
            var options = LaunchOptions.Current;
            if (options.LayoutCompare is { } comparePath && options.Headless)
            {
                try { File.WriteAllText(comparePath, LayoutCompare.FailureReport(options.Url?.AbsoluteUri, ex)); } catch { /* the stderr line below still reports it */ }
                Console.Error.WriteLine($"NCT Browser: layout compare incomplete: {ex.Message}");
                return 2;
            }
            Console.Error.WriteLine($"NCT Browser: {ex.Message}");
            if (ex is ArgumentException) Console.Error.WriteLine(LaunchOptions.Usage);
            return 1;
        }
    }

    private static async Task<int> RenderAsync(LaunchOptions options)
    {
        // Offline comparison of two existing dumps: no page load,
        // no browser. The verdict machinery is identical to the
        // live path's.
        if (options.NctDumpInput is not null && options.ChromeDumpInput is not null && options.LayoutCompare is { } offlinePath)
        {
            var offlineOutcome = LayoutCompare.Compare(
                await File.ReadAllTextAsync(options.NctDumpInput),
                await File.ReadAllTextAsync(options.ChromeDumpInput),
                options.LayoutTolerance);
            await File.WriteAllTextAsync(offlinePath, offlineOutcome.Json);
            Console.WriteLine($"Layout compare (offline dumps): verdict {offlineOutcome.Verdict} - {offlineOutcome.Compared} boxes compared, " +
                $"{offlineOutcome.Intersecting} intersecting, {offlineOutcome.Disjoint} disjoint, {offlineOutcome.Missing} missing on one side, " +
                $"{offlineOutcome.BeyondTolerance} beyond {options.LayoutTolerance}px tolerance.");
            return offlineOutcome.ExitCode;
        }

        // Pin the presented identity before any fetcher exists:
        // both engines then fetch the same served variant, and the
        // comparison measures rendering rather than serving.
        if (options.UserAgent is not null) PageFetcher.UserAgentOverride = options.UserAgent;

        var capabilities = Environment.GetEnvironmentVariable("NCT_ALLOW_PAGE_NETWORK") == "0"
            ? PageCapabilities.None : new PageCapabilities(new[] { PageCapability.Network });
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()), pageCapabilities: capabilities);
        view.SetViewport(options.Width, options.Height);
        if (options.Serve)
        {
            // Journey serve mode (Step 0 harness): a headless
            // debug-server session with no page loaded. The runner
            // drives everything (navigate/eval/click/key/text/
            // screenshot) through HTTP; the process lives until
            // killed. Entered only with --serve, so default
            // one-shot runs are untouched. The debug server itself
            // stays opt-in (NCT_BROWSER_DEBUG_SERVER=1); without it
            // this mode has no driver and exits non-zero.
            DebugBridge.Current.View = view;
            DebugBridge.Current.Navigate = uri => view.NavigateAsync(uri);
            DebugServer.Start();
            if (DebugServer.CurrentToken is null)
                throw new InvalidOperationException("--serve needs NCT_BROWSER_DEBUG_SERVER=1 (the debug server is opt-in).");
            Console.WriteLine("NCT Browser serve mode: debug server at http://127.0.0.1:8797/ (per-launch token in NCT_BROWSER_LOG).");
            if (options.Url is { } initialUrl) await view.NavigateAsync(initialUrl);
            await Task.Delay(Timeout.Infinite);
            return 0;
        }
        var diagnostics = options.Url!.IsFile
            ? await view.LoadBytesAsync(await File.ReadAllBytesAsync(options.Url.LocalPath))
            : await view.NavigateAsync(options.Url);
        var layout = view.Relayout(options.Width, options.Height) ?? throw new InvalidOperationException("No page was loaded.");
        int height = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, view.LastViewportHeight)));
        var extraDiagnostics = new List<string>();
        if (options.Screenshot is not null || options.Picture is not null || options.Pdf is not null)
        {
            // Section 280: a capture records the SETTLED page.
            // Discovery of script-inserted resources is
            // pump-driven (the version-gated tail checks run from
            // the task pump) and image passes land on background
            // tasks; recording the picture straight after
            // navigation raced both, so script-inserted images
            // laid out but never painted in captures (the S1
            // lead, investigation (l)). The layout-dump path
            // below has always settled before measuring; the
            // picture now settles on the same contract first,
            // then relayouts so the arrivals are in the layout
            // the picture paints.
            var captureSettle = LayoutCompare.SettleOptions.From(options.SettleMode, options.SettleTimeoutSeconds, options.SettleMarker);
            await LayoutCompare.SettleNctAsync(view, captureSettle, options.Width, options.Height);
            view.LogCaptureStage("settled");
            layout = view.Relayout(options.Width, options.Height) ?? layout;
            height = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, view.LastViewportHeight)));
            // Viewport screenshots rasterize only the visible region
            // (EncodeViewport replays the picture into a viewport-sized
            // bitmap): when the picture serves nothing else (no --picture
            // export, no PDF), record only the viewport's fragments. The
            // cull is exact — clipped-away fragments contribute no
            // pixels, shadows/filters are never culled, order unchanged.
            var cull = options.ScreenshotMode == ScreenshotMode.Viewport && options.Picture is null && options.Pdf is null
                ? new SkiaSharp.SKRect(0, 0, options.Width, options.Height) : (SkiaSharp.SKRect?)null;
            using var picture = view.RecordPicture(options.Width, cull);
            if (options.Picture is { } skp)
            {
                using var data = picture.Serialize() ?? throw new InvalidOperationException("Could not serialize the Skia picture.");
                await File.WriteAllBytesAsync(skp, data.ToArray());
            }
            if (options.Pdf is { } pdf)
            {
                using var stream = File.Create(pdf);
                using var document = SKDocument.CreatePdf(stream) ?? throw new InvalidOperationException("Could not create PDF.");
                var canvas = document.BeginPage(options.Width, height);
                canvas.DrawPicture(picture);
                document.EndPage();
                document.Close();
            }
            if (options.Screenshot is { } screenshot)
            {
                var format = Path.GetExtension(screenshot).ToLowerInvariant() switch
                {
                    ".png" => SKEncodedImageFormat.Png,
                    ".webp" => SKEncodedImageFormat.Webp,
                    _ => SKEncodedImageFormat.Jpeg
                };
                int quality = format == SKEncodedImageFormat.Png ? 100 : 90;
                byte[] shotData;
                if (options.ScreenshotMode == ScreenshotMode.Viewport)
                {
                    // Viewport mode: the raster is exactly the
                    // layout viewport (options.Width x
                    // options.Height, the size the page was laid
                    // out at) -- the region visible before any
                    // scrolling. EncodeViewport paints the picture
                    // into a viewport-sized bitmap; no
                    // full-document raster is allocated.
                    shotData = PageScreenshot.EncodeViewport(picture, options.Width, options.Height, format, quality);
                }
                else
                {
                    // A page taller than the format's dimension limit
                    // still captures: the encode caps the raster and
                    // the truncation is recorded (stderr + the report's
                    // diagnostics) instead of failing the capture.
                    var (fullData, encodedHeight, truncated) = PageScreenshot.EncodeFullPage(
                        picture, options.Width, height, format, quality);
                    if (truncated)
                    {
                        var note = $"Screenshot: the page is {height}px tall, above the {format} encoder limit of {PageScreenshot.MaxDimension(format)}px; the image holds the first {encodedHeight}px (truncated).";
                        Console.Error.WriteLine(note);
                        extraDiagnostics.Add(note);
                    }
                    shotData = fullData;
                }
                await File.WriteAllBytesAsync(screenshot, shotData);
                view.LogCaptureStage("shot");
            }
        }
        if (options.Report is { } report) await File.WriteAllTextAsync(report, DebugInfo.CaptureJson(view, options.Url, extraDiagnostics.Count == 0 ? diagnostics : diagnostics.Concat(extraDiagnostics).ToArray()));
        if (options.Dom is { } dom) await File.WriteAllTextAsync(dom, DebugInfo.DomJson(view));
        if (options.Diagnostics is { } diagnosticsPath) await File.WriteAllTextAsync(diagnosticsPath, string.Join(Environment.NewLine, diagnostics) + Environment.NewLine + DebugInfo.DiagnosticsText(view));
        if (options.Log is { } log) await File.WriteAllTextAsync(log, Regex.Replace(DebugInfo.LogText(), @"(?i)(debug token \(this launch\):\s*)[0-9a-f]{64}", "$1[redacted]"));
        int exitCode = 0;
        if (options.Layout is not null || options.ChromeLayout is not null || options.LayoutCompare is not null)
        {
            var settleOptions = LayoutCompare.SettleOptions.From(options.SettleMode, options.SettleTimeoutSeconds, options.SettleMarker);
            string? nctDump = null, chromeDump = null;
            if (options.Layout is not null || options.LayoutCompare is not null)
            {
                // Settle first (post-load activity belongs to the
                // page state being measured), then a final relayout
                // at the requested size, then the coherent capture
                // - retried a bounded number of times when the
                // document will not hold still for one generation.
                var nctSettle = await LayoutCompare.SettleNctAsync(view, settleOptions, options.Width, options.Height);
                for (int attempt = 0; ; attempt++)
                {
                    view.Relayout(options.Width, options.Height);
                    try
                    {
                        nctDump = LayoutCompare.BuildNctDump(view, options.Url, options.Width, options.Height, nctSettle, options.LayoutMaxElements);
                        break;
                    }
                    catch (LayoutCompare.IncoherentCaptureException) when (attempt < 2)
                    {
                        await Task.Delay(150);
                    }
                    catch (Exception ex) when (attempt < 2 && BrowserPageView.IsDocumentWalkRace(ex))
                    {
                        // The same bounded retry for the raw
                        // mid-walk mutation signatures (LC-69):
                        // the gate makes them a rarity, but a
                        // mutation that still lands in flight
                        // tears the capture rather than deciding
                        // it -- retry it like the bracket's own
                        // failure above.
                        await Task.Delay(150);
                    }
                }
                if (options.Layout is { } layoutPath) await File.WriteAllTextAsync(layoutPath, nctDump);
                if (options.StyleDump is { } styleDumpPath) LayoutCompare.BuildStyleDumpFile(view, styleDumpPath);
            }
            if (options.ChromeLayout is not null || options.LayoutCompare is not null)
            {
                var (dump, _) = await LayoutCompare.CaptureChromeDumpAsync(options.Url,
                    new LayoutCompare.CaptureRequest(options.Width, options.Height, options.ChromePath,
                        options.UserAgent, settleOptions, options.LayoutMaxElements));
                chromeDump = dump;
                if (options.ChromeLayout is { } chromePath) await File.WriteAllTextAsync(chromePath, chromeDump);
            }
            if (options.LayoutCompare is { } comparePath && nctDump is not null && chromeDump is not null)
            {
                var outcome = LayoutCompare.Compare(nctDump, chromeDump, options.LayoutTolerance);
                await File.WriteAllTextAsync(comparePath, outcome.Json);
                Console.WriteLine($"Layout compare: verdict {outcome.Verdict} - {outcome.Compared} boxes compared, {outcome.Intersecting} intersecting, " +
                    $"{outcome.Disjoint} disjoint, {outcome.Missing} missing on one side, {outcome.BeyondTolerance} beyond {options.LayoutTolerance}px tolerance.");
                exitCode = outcome.ExitCode;
            }
        }
        Console.WriteLine($"Captured {options.Url} at {options.Width}x{height}.");
        foreach (var diagnostic in diagnostics) Console.Error.WriteLine($"Navigation: {diagnostic}");
        foreach (var diagnostic in view.StyleDiagnostics) Console.Error.WriteLine($"Style: {diagnostic}");
        foreach (var diagnostic in view.ImageDiagnostics) Console.Error.WriteLine($"Image: {diagnostic}");
        foreach (var diagnostic in view.ScriptDiagnostics) Console.Error.WriteLine($"Script: {diagnostic}");
        return exitCode;
    }
}

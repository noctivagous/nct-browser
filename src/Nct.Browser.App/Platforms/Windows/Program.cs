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
            Console.Error.WriteLine($"NCT Browser: {ex.Message}");
            if (ex is ArgumentException) Console.Error.WriteLine(LaunchOptions.Usage);
            return 1;
        }
    }

    private static async Task<int> RenderAsync(LaunchOptions options)
    {
        var capabilities = Environment.GetEnvironmentVariable("NCT_ALLOW_PAGE_NETWORK") == "0"
            ? PageCapabilities.None : new PageCapabilities(new[] { PageCapability.Network });
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser()), pageCapabilities: capabilities);
        var diagnostics = options.Url!.IsFile
            ? await view.LoadBytesAsync(await File.ReadAllBytesAsync(options.Url.LocalPath))
            : await view.NavigateAsync(options.Url);
        var layout = view.Relayout(options.Width, options.Height) ?? throw new InvalidOperationException("No page was loaded.");
        int height = Math.Max(1, (int)Math.Ceiling(Math.Max(layout.ContentHeight, view.LastViewportHeight)));
        if (options.Screenshot is not null || options.Picture is not null || options.Pdf is not null)
        {
            using var picture = view.RecordPicture(options.Width);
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
                using var bitmap = new SKBitmap(options.Width, height);
                using var canvas = new SKCanvas(bitmap);
                canvas.DrawPicture(picture);
                using var image = SKImage.FromBitmap(bitmap);
                var format = Path.GetExtension(screenshot).ToLowerInvariant() switch
                {
                    ".png" => SKEncodedImageFormat.Png,
                    ".webp" => SKEncodedImageFormat.Webp,
                    _ => SKEncodedImageFormat.Jpeg
                };
                using var data = image.Encode(format, format == SKEncodedImageFormat.Png ? 100 : 90)
                    ?? throw new InvalidOperationException($"Could not encode {format} image.");
                await File.WriteAllBytesAsync(screenshot, data.ToArray());
            }
        }
        if (options.Report is { } report) await File.WriteAllTextAsync(report, DebugInfo.CaptureJson(view, options.Url, diagnostics));
        if (options.Dom is { } dom) await File.WriteAllTextAsync(dom, DebugInfo.DomJson(view));
        if (options.Diagnostics is { } diagnosticsPath) await File.WriteAllTextAsync(diagnosticsPath, string.Join(Environment.NewLine, diagnostics) + Environment.NewLine + DebugInfo.DiagnosticsText(view));
        if (options.Log is { } log) await File.WriteAllTextAsync(log, Regex.Replace(DebugInfo.LogText(), @"(?i)(debug token \(this launch\):\s*)[0-9a-f]{64}", "$1[redacted]"));
        int exitCode = 0;
        if (options.Layout is not null || options.ChromeLayout is not null || options.LayoutCompare is not null)
        {
            string? nctDump = null, chromeDump = null;
            if (options.Layout is not null || options.LayoutCompare is not null)
            {
                nctDump = LayoutCompare.BuildNctDump(view, options.Url, options.Width, options.Height);
                if (options.Layout is { } layoutPath) await File.WriteAllTextAsync(layoutPath, nctDump);
            }
            if (options.ChromeLayout is not null || options.LayoutCompare is not null)
            {
                chromeDump = await LayoutCompare.CaptureChromeDumpAsync(options.Url, options.Width, options.Height, options.ChromePath);
                if (options.ChromeLayout is { } chromePath) await File.WriteAllTextAsync(chromePath, chromeDump);
            }
            if (options.LayoutCompare is { } comparePath && nctDump is not null && chromeDump is not null)
            {
                var outcome = LayoutCompare.Compare(nctDump, chromeDump, options.LayoutTolerance);
                await File.WriteAllTextAsync(comparePath, outcome.Json);
                Console.WriteLine($"Layout compare: {outcome.Compared} boxes compared, {outcome.Intersecting} intersecting, " +
                    $"{outcome.Disjoint} disjoint, {outcome.Missing} missing on one side, {outcome.BeyondTolerance} beyond {options.LayoutTolerance}px tolerance.");
                if (!outcome.Clean) exitCode = 1;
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

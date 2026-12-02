using System.Runtime.InteropServices;
using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;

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
        var diagnostics = await view.NavigateAsync(options.Url!);
        var png = view.RenderPng(options.Width);
        await File.WriteAllBytesAsync(options.Screenshot!, png);
        Console.WriteLine($"Rendered {options.Url} to {options.Screenshot} ({options.Width}px wide, {png.Length} bytes).");
        foreach (var diagnostic in diagnostics) Console.Error.WriteLine($"Navigation: {diagnostic}");
        foreach (var diagnostic in view.StyleDiagnostics) Console.Error.WriteLine($"Style: {diagnostic}");
        foreach (var diagnostic in view.ImageDiagnostics) Console.Error.WriteLine($"Image: {diagnostic}");
        return 0;
    }
}

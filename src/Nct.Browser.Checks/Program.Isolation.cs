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

internal partial class Program
{

    // ---- 292. Renderer process slice (opt-in: NCT_RENDERER_PROCESS=1).
    internal static async Task Section292()
    {
// ---- 292. Renderer process slice (opt-in: NCT_RENDERER_PROCESS=1).
// One page out of process behind an explicit flag. The default
// in-process path above is untouched; this section runs only with
// the flag on and covers the slice's own round trip (navigate via
// the checked transport, script in the renderer, paint reaching
// the shell, input reaching the renderer) plus containment:
// killing the renderer leaves the shell alive and reloadable,
// and an infinite script loop is terminable from the shell.
if (Environment.GetEnvironmentVariable("NCT_RENDERER_PROCESS") == "1")
{
    var hostConfig = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Release";
    var hostExe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
        "Nct.Browser.RendererHost", "bin", hostConfig, "net10.0", "Nct.Browser.RendererHost.exe"));
    Check(File.Exists(hostExe), "292: renderer host built at " + hostExe);

    string StubB64(string html) => Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
    var sliceHtml = "<html><head><title>cold</title><style>#hit{width:240px;height:60px;background:#369}</style><script>\n" +
        "document.title='sliced';\n" +
        "document.addEventListener('DOMContentLoaded',function(){\n" +
        " var m=document.createElement('div');m.id='obs';m.textContent='dcl';document.body.appendChild(m);\n" +
        " document.getElementById('hit').addEventListener('click',function(e){e.preventDefault();document.getElementById('obs').textContent='clicked';});\n" +
        "});\n" +
        "</script></head><body><p id=\"hit\">target</p></body></html>";
    var stubs = new Dictionary<string, StubRoute>
    {
        ["https://slice.test/"] = new StubRoute { ContentType = "text/html", Charset = "utf-8", BodyB64 = StubB64(sliceHtml) },
    };

    // Round trip: navigate, script, state, input, paint.
    using (var iso = new IsolatedPageView(hostExe))
    {
        await iso.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Check(iso.IsRunning, "292: renderer process spawned and hello-exchanged");
        Check(await iso.PingAsync(TimeSpan.FromSeconds(10)), "292: renderer answers ping");
        var nav = await iso.NavigateAsync("https://slice.test/", "user", 1024, 600, ["network"], stubs).WaitAsync(TimeSpan.FromSeconds(30));
        Check(nav.Error is null && nav.Diags.Length == 0, "292: renderer navigated cleanly, error=" + nav.Error);
        var title = await iso.EvalAsync("document.title").WaitAsync(TimeSpan.FromSeconds(15));
        Check(title == "sliced", "292: script ran in the renderer (title=" + title + ")");
        var obs = await iso.EvalAsync("document.getElementById('obs').textContent").WaitAsync(TimeSpan.FromSeconds(15));
        Check(obs == "dcl", "292: DOMContentLoaded handler ran in the renderer (obs=" + obs + ")");
        var sdiags = await iso.RunScriptsAsync().WaitAsync(TimeSpan.FromSeconds(15));
        Check(sdiags.Length == 0, "292: script task queue drained cleanly");
        var (cw, ch) = await iso.RelayoutAsync(1024, 600).WaitAsync(TimeSpan.FromSeconds(30));
        Check(ch > 0, "292: renderer laid out (contentH=" + ch + ")");
        // Input reaches the renderer: click the paragraph's centre.
        double cx = 60, cy = 60;
        var rx = await iso.EvalAsync("document.getElementById('hit').getBoundingClientRect().x").WaitAsync(TimeSpan.FromSeconds(15));
        var ry = await iso.EvalAsync("document.getElementById('hit').getBoundingClientRect().y").WaitAsync(TimeSpan.FromSeconds(15));
        var rw = await iso.EvalAsync("document.getElementById('hit').getBoundingClientRect().width").WaitAsync(TimeSpan.FromSeconds(15));
        var rh = await iso.EvalAsync("document.getElementById('hit').getBoundingClientRect().height").WaitAsync(TimeSpan.FromSeconds(15));
        if (double.TryParse(rx, NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
            && double.TryParse(ry, NumberStyles.Float, CultureInfo.InvariantCulture, out var py)
            && double.TryParse(rw, NumberStyles.Float, CultureInfo.InvariantCulture, out var pw)
            && double.TryParse(rh, NumberStyles.Float, CultureInfo.InvariantCulture, out var ph) && pw > 0 && ph > 0)
        { cx = px + pw / 2; cy = py + ph / 2; }
        var prevented = await iso.ClickAsync(cx, cy).WaitAsync(TimeSpan.FromSeconds(15));
        Check(prevented || await iso.EvalAsync("document.getElementById('obs').textContent").WaitAsync(TimeSpan.FromSeconds(15)) == "clicked",
            "292: renderer dispatched or queued the click");
        var clicked = await iso.EvalAsync("document.getElementById('obs').textContent").WaitAsync(TimeSpan.FromSeconds(15));
        Check(clicked == "clicked", "292: renderer's listener observed the shell's click (obs=" + clicked + ")");
        // Paint reaches the shell through the shared surface.
        var frame = await iso.GetFrameAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Check(frame.Width == 1024 && frame.Height == 600, $"292: frame size matches viewport ({frame.Width}x{frame.Height})");
        using (var mmf = MemoryMappedFile.OpenExisting(frame.Mmf, MemoryMappedFileRights.Read))
        using (var acc = mmf.CreateViewAccessor(0, (long)frame.Stride * frame.Height, MemoryMappedFileAccess.Read))
        {
            var pixels = new byte[(long)frame.Stride * frame.Height];
            acc.ReadArray(0, pixels, 0, pixels.Length);
            Check(pixels.Length == frame.Stride * frame.Height, "292: shared surface readable at full size");
            Check(pixels.Distinct().Count() > 8, "292: shared surface carries painted content, not blank");
        }
        var png = await iso.GetFramePngAsync(1024).WaitAsync(TimeSpan.FromSeconds(30));
        using (var bitmap = SKBitmap.Decode(png))
        {
            Check(bitmap is not null && bitmap.Width == 1024, "292: PNG fallback path renders at viewport width");
            var nonWhite = 0;
            for (var y = 0; y < bitmap!.Height && nonWhite < 100; y += 7)
                for (var x = 0; x < bitmap.Width && nonWhite < 100; x += 7)
                    if (bitmap.GetPixel(x, y) != SKColors.White) nonWhite++;
            Check(nonWhite >= 100, "292: rendered pixels carry content");
        }
        await iso.ShutdownAsync();
        Check(!iso.IsRunning, "292: renderer shut down cleanly");
    }

    // Containment: killing the renderer leaves the shell alive and
    // the page reloadable.
    using (var iso = new IsolatedPageView(hostExe))
    {
        await iso.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        await iso.NavigateAsync("https://slice.test/", "user", 1024, 600, ["network"], stubs).WaitAsync(TimeSpan.FromSeconds(30));
        iso.Kill();
        Check(!iso.IsRunning, "292: killed renderer stays down (shell unaffected)");
        Check(iso.LastUrl == "https://slice.test/", "292: shell kept the last published URL for reload");
    }
    using (var iso = new IsolatedPageView(hostExe))
    {
        await iso.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        var nav = await iso.NavigateAsync("https://slice.test/", "user", 1024, 600, ["network"], stubs).WaitAsync(TimeSpan.FromSeconds(30));
        Check(nav.Error is null, "292: respawned renderer reloads the page");
        var title = await iso.EvalAsync("document.title").WaitAsync(TimeSpan.FromSeconds(15));
        Check(title == "sliced", "292: reloaded page runs scripts");
        await iso.ShutdownAsync();
    }

    // RSP-18 minimal escape: an infinite script loop is terminable
    // from the shell without killing it.
    var loopHtml = "<html><head><script>while(true){}</script></head><body><p>spin</p></body></html>";
    var loopStubs = new Dictionary<string, StubRoute>
    {
        ["https://loop.test/"] = new StubRoute { ContentType = "text/html", Charset = "utf-8", BodyB64 = StubB64(loopHtml) },
    };
    using (var iso = new IsolatedPageView(hostExe))
    {
        await iso.StartAsync().WaitAsync(TimeSpan.FromSeconds(30));
        var navTask = iso.NavigateAsync("https://loop.test/", "user", 1024, 600, ["network"], loopStubs);
        var timedOut = false;
        try { await navTask.WaitAsync(TimeSpan.FromSeconds(15)); }
        catch (TimeoutException) { timedOut = true; }
        Check(timedOut, "292: looping renderer holds its command loop (navigate never completes)");
        Check(!await iso.PingAsync(TimeSpan.FromSeconds(5)), "292: looping renderer answers no ping");
        iso.Kill();
        try { await navTask; } catch { }
        Check(!iso.IsRunning, "292: looping renderer terminated from the shell");
    }
    Console.WriteLine("Renderer process slice checks passed");
}
else Console.WriteLine("skip: renderer process slice off (NCT_RENDERER_PROCESS=1 to run)");
    }
}

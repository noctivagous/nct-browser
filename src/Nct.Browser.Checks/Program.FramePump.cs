using System.Globalization;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;

internal partial class Program
{
    // ---- 383. Live animation-frame pump contract (frame-pump tranche 1).
    // The pump is mode-gated: off by default (serve/headless/capture
    // keep explicit driving so captures stay deterministic), on in
    // the interactive shell. A pump turn fires a pending rAF,
    // resamples the animation state at the animation clock (clock
    // advance only, no reconcile), and drains newly finished
    // transitions/animations into posted DOM completion events.
    // Completion dispatches are posted, never run inline, so a turn
    // cannot reenter script. §122 (rAF semantics) is unchanged.
    internal static async Task Section383()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var fpView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var fpClock = new ManualClock();
    fpView.SetAnimationClock(fpClock);
    await fpView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<html><head><style>#b { opacity: 0; transition: opacity 200ms linear; }</style></head><body><div id=\"b\">t</div></body></html>"));
    await fpView.RunScriptsAsync();
    string FEv(string s) => fpView.Evaluate(s) as string ?? "";
    string FB(string s) => FEv("String(" + s + ")");
    double FNum(string s) => (double?)fpView.Evaluate(s) ?? double.NaN;
    async Task<bool> FUntil(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)fpView.Evaluate(expr) == true) return true; } catch { }
            fpView.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }

    // TransitionEvent constructor reads back its init dict.
    Check(FB("typeof TransitionEvent") == "function", "383: TransitionEvent exists");
    Check(FEv("var fpt = new TransitionEvent('transitionend', {propertyName: 'opacity', elapsedTime: 1.5}); fpt.type") == "transitionend"
        && FEv("fpt.propertyName") == "opacity" && FNum("fpt.elapsedTime") == 1.5,
        "383: TransitionEvent constructs and reads back its init dict");

    // Mode gate: off by default; a pump turn does nothing.
    Check(!fpView.LiveFramePumpEnabled, "383: the live pump is off by default");
    fpView.Evaluate("window.__fpRaf = []; requestAnimationFrame(function () { __fpRaf.push('x'); }); 'ok'");
    Check(FB("__fpRaf.length") == "0", "383: a queued rAF has not run before the first pump turn (no synchronous delivery)");
    Check(fpView.PumpAnimationFrame() == 0, "383: a gated-off pump turn does no work");
    Check(FB("__fpRaf.length") == "0", "383: the gated-off turn delivered nothing");

    // Enabled: pending rAF is reported and delivered by pump turns.
    fpView.LiveFramePumpEnabled = true;
    Check(fpView.HasPendingFrameWork, "383: a queued rAF is pending frame work");
    fpClock.Advance(TimeSpan.FromMilliseconds(16));
    Check(fpView.PumpAnimationFrame() > 0, "383: a pump turn fires the pending frame");
    Check(await FUntil("__fpRaf.length === 1"), "383: the rAF callback runs after the pump turn");
    Check(!fpView.HasPendingFrameWork, "383: nothing pending after delivery on an idle page");
    Check(fpView.PumpAnimationFrame() == 0, "383: a quiet turn returns 0");

    // Transition completion: the end event carries its property.
    fpView.Evaluate("window.__fpEnds = []; document.getElementById('b').addEventListener('transitionend', function (e) { __fpEnds.push(e.propertyName + '@' + e.elapsedTime); }); document.getElementById('b').style.opacity = '1'; 'ok'");
    fpView.Relayout(400, 300);
    Check(fpView.HasPendingFrameWork, "383: a running transition is pending frame work");
    for (var i = 0; i < 10 && FB("__fpEnds.length") != "1"; i++)
    {
        fpClock.Advance(TimeSpan.FromMilliseconds(50));
        fpView.PumpAnimationFrame();
        fpView.PumpScriptTasks();
        await Task.Delay(10);
    }
    Check(FB("__fpEnds.length") == "1", "383: transitionend fires when the transition completes");
    var fpElapsed = FB("__fpEnds[0]").Split('@');
    Check(fpElapsed[0] == "opacity" && Math.Abs(double.Parse(fpElapsed[1], CultureInfo.InvariantCulture) - 0.2) < 0.05,
        "383: transitionend carries the property and elapsed duration");

    // CSS animation completion: animationend carries its name.
    // A fresh page (the first animation starts at load under the
    // frozen manual clock, so it is still running when listened).
    await fpView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<html><head><style>#c { animation: fpCss 100ms linear; } @keyframes fpCss { from { opacity: 0; } to { opacity: 1; } }</style></head><body><div id=\"c\">a</div></body></html>"));
    await fpView.RunScriptsAsync();
    fpView.Evaluate("window.__fpAnimEnds = []; document.getElementById('c').addEventListener('animationend', function (e) { __fpAnimEnds.push(e.animationName + '@' + e.elapsedTime); }); 'ok'");
    fpView.Relayout(400, 300);
    Check(fpView.HasPendingFrameWork, "383: the CSS animation is pending frame work after relayout");
    Check(FB("document.getAnimations().length") == "1", "383: the CSS animation is listed while running");
    for (var i = 0; i < 10 && FB("__fpAnimEnds.length") != "1"; i++)
    {
        fpClock.Advance(TimeSpan.FromMilliseconds(50));
        fpView.PumpAnimationFrame();
        fpView.PumpScriptTasks();
        await Task.Delay(10);
    }
    Check(FB("__fpAnimEnds.length") == "1", "383: animationend fires when the CSS animation completes");
    var fpAnimElapsed = FB("__fpAnimEnds[0]").Split('@');
    Check(fpAnimElapsed[0] == "fpCss" && Math.Abs(double.Parse(fpAnimElapsed[1], CultureInfo.InvariantCulture) - 0.1) < 0.05,
        "383: animationend carries the animation name and elapsed duration");

    // Drained completions leave nothing pending.
    Check(!fpView.HasPendingFrameWork, "383: nothing pending after completions drain");
    Check(fpView.PumpAnimationFrame() == 0, "383: the turn after drain is quiet");
    Console.WriteLine("Live frame-pump checks passed");
}
else Console.WriteLine("383: skipped (no Lexbor/JSC - live frame-pump checks not run)");
    }
}

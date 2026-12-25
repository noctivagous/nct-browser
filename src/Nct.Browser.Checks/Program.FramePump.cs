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

    // ---- 384. Live pump transition lifecycle (frame-pump tranche 2).
    // The shell's own composition drives a frame-delivered style
    // change to transitionend with no explicit pulses, no explicit
    // relayouts, and no style reads: the cadence gate
    // (HasPendingFrameWork) plus the live turn (PumpAnimationFrame)
    // plus the script-task pump only. Mirrors transtest.html: an
    // rAF callback sets inline opacity on a transitioned element,
    // and the 200 ms transition must complete under that cadence
    // alone. Before the reconcile composition (§384 pins against
    // the pre-fix pump) the record is never born and the end event
    // never arrives.
    internal static async Task Section384()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var fp2View = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    var fp2Clock = new ManualClock();
    fp2View.SetAnimationClock(fp2Clock);
    await fp2View.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "<html><head><style>#b { opacity: 0; transition: opacity 200ms linear; }</style></head><body><div id=\"b\">t</div></body></html>"));
    await fp2View.RunScriptsAsync();
    // One setup layout seeds the pre-change baseline (a live page's
    // first paint); everything after the arming below is shell
    // composition only.
    fp2View.Relayout(400, 300);
    fp2View.LiveFramePumpEnabled = true;
    string F2B(string s) => fp2View.Evaluate("String(" + s + ")") as string ?? "";
    async Task<bool> F2Until(string expr)
    {
        for (var i = 0; i < 200; i++)
        {
            try { if ((bool?)fp2View.Evaluate(expr) == true) return true; } catch { }
            fp2View.PumpScriptTasks();
            await Task.Delay(10);
        }
        return false;
    }

    fp2View.Evaluate("window.__fp2Fired = false; window.__fp2Ends = []; document.getElementById('b').addEventListener('transitionend', function (e) { __fp2Ends.push(e.propertyName + '@' + e.elapsedTime); }); requestAnimationFrame(function () { __fp2Fired = true; document.getElementById('b').style.opacity = '1'; }); 'ok'");
    Check(fp2View.HasPendingFrameWork, "384: a queued rAF is pending frame work");
    // The first turn fires the frame (posts its delivery); the
    // callback has not run yet, so nothing is reconciled.
    fp2Clock.Advance(TimeSpan.FromMilliseconds(16));
    Check(fp2View.PumpAnimationFrame() > 0, "384: a pump turn fires the pending frame");
    Check(!fp2View.HasPendingFrameWork, "384: nothing pending after the turn that only posted delivery");
    // The script-task pump runs the posted delivery; its style
    // change lands with no layout step after it.
    Check(await F2Until("__fp2Fired === true"), "384: the rAF callback runs under the shell composition");
    // The gap pin: no queued rAF, no records, no owed events — yet
    // pending, on the unreconciled style change alone. Without this
    // the shell stops the cadence between delivery and record
    // creation and the transition is never born.
    Check(fp2View.HasPendingFrameWork, "384: a delivered-but-unreconciled style change is pending frame work");
    // The live turn alone births the record: frozen clock, no task
    // pump, no explicit relayout, no style read.
    Check(fp2View.PumpAnimationFrame() > 0, "384: the live turn reconciles the delivered style change");
    Check(F2B("document.getAnimations().length") == "1", "384: the transition record exists after the live turn alone");
    // Shell composition to the end: advance the clock, pump the
    // turn, pump the tasks. No pulses, no relayouts, no reads.
    for (var i = 0; i < 40 && F2B("__fp2Ends.length") != "1"; i++)
    {
        fp2Clock.Advance(TimeSpan.FromMilliseconds(16));
        fp2View.PumpAnimationFrame();
        fp2View.PumpScriptTasks();
        await Task.Delay(10);
    }
    Check(F2B("__fp2Ends.length") == "1", "384: transitionend fires for the frame-delivered style change");
    var fp2Elapsed = F2B("__fp2Ends[0]").Split('@');
    Check(fp2Elapsed[0] == "opacity" && Math.Abs(double.Parse(fp2Elapsed[1], CultureInfo.InvariantCulture) - 0.2) < 0.05,
        "384: transitionend carries the property and elapsed duration");
    Check(!fp2View.HasPendingFrameWork, "384: nothing pending after the transition drains");
    Check(fp2View.PumpAnimationFrame() == 0, "384: the turn after drain is quiet");
    Console.WriteLine("Live frame-pump lifecycle checks passed");
}
else Console.WriteLine("384: skipped (no Lexbor/JSC - live frame-pump lifecycle checks not run)");
    }
}

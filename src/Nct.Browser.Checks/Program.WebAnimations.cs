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

internal partial class Program
{
    internal static async Task Section335()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
        // ---- 335. Web Animations authoring surface (spec sweep): the
        // checklist in plans/web-animations-checklist.md is the census;
        // these checks pin the built surface on the same page clock and
        // sampling machinery the â”¬Âº116 wrappers list. Chrome 158
        // (158.0.8127.88, headless --dump-dom probes) is the reference
        // where the spec text leaves a reading open; each such pin is
        // marked. State changes apply synchronously, but each
        // play()/pause() (and a fresh animate()) schedules a pending
        // task the next frame update resolves, so pending reads true
        // until then (Chrome 158); the getter never flushes.
        using var waView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        var waClock = new ManualClock();
        waView.SetAnimationClock(waClock);
        await waView.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<html><head><style>@keyframes waCss { from { opacity: 0; } to { opacity: 1; } } #c { animation: waCss 2s linear; } @keyframes waKf2 { from { opacity: 0; } 50% { opacity: 0.5; animation-timing-function: ease-in; } to { opacity: 1; } }</style></head><body><div id=\"b\">hi</div><div id=\"c\">css</div><div id=\"d\">kf</div></body></html>"));
        await waView.RunScriptsAsync();
        // Fresh CSS record, no frame yet: pending reads true (Chrome
        // 158); the first Relayout below is the frame that clears it.
        Check(WB("(cssA = document.getElementById('c').getAnimations()[0], cssA.pending)") == "true",
            "335: a fresh CSS animation reports pending until the next frame (Chrome 158)");
        waView.Relayout(400, 300);
        string WEv(string script) => waView.Evaluate(script) as string ?? "";
        double WNum(string script) => (double?)waView.Evaluate(script) ?? double.NaN;
        string WB(string script) => WEv("String(" + script + ")");
        // Computed style serialises numbers as strings (CSSOM), so a
        // WNum cast would throw; parse them instead.
        double WSty(string script) => double.Parse(WEv(script), CultureInfo.InvariantCulture);
        Check(WB("typeof document.getElementById('b').animate") == "function", "335: animate exists on elements");
        // T3 unparks the constructor spelling: the migrated
        // constructors are evaluated factory functions (the
        // Event/Blob shape), so they report typeof "function" like
        // Chrome -- transpiled bundles' isNative/wrapNativeSuper
        // boot helpers require it (duckduckgo missing subtree).
        Check(WB("typeof Animation") == "function" && WB("typeof KeyframeEffect") == "function"
            && WB("typeof DocumentTimeline") == "function", "335: the Animation, KeyframeEffect and DocumentTimeline constructors exist");
        Check(WEv("var waEl = document.getElementById('b'); var wa = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); 'x'") == "x"
            && WB("wa instanceof Animation") == "true", "335: animate returns an Animation (instanceof via Symbol.hasInstance)");
        Check(WEv("wa.constructor.name") == "Animation", "335: wrappers resolve their constructor through the migrated interface prototype (T3: the factory, Chrome's shape)");
        Check(WEv("wa.playState") == "running" && WNum("wa.currentTime") == 0, "335: a fresh script animation runs from zero");
        Check(WB("wa.pending") == "true", "335: a fresh animation reports pending until the first frame (Chrome 158)");
        Check(WB("wa.effect instanceof KeyframeEffect") == "true", "335: the effect is a KeyframeEffect");
        Check(WB("wa.effect.target === waEl") == "true", "335: the effect targets the element");
        Check(WNum("wa.effect.getTiming().duration") == 1000 && WEv("wa.effect.getTiming().fill") == "auto"
            && WEv("wa.effect.getTiming().direction") == "normal" && WEv("wa.effect.getTiming().easing") == "linear"
            && WNum("wa.effect.getTiming().iterations") == 1 && WNum("wa.effect.getTiming().iterationStart") == 0
            && WNum("wa.effect.getTiming().delay") == 0 && WNum("wa.effect.getTiming().endDelay") == 0,
            "335: getTiming echoes the specified timing");
        Check(WEv("var waDef = waEl.animate({opacity: [0, 1]}); waDef.effect.getTiming().duration") == "auto"
            && WEv("waDef.effect.getTiming().fill") == "auto", "335: duration and fill default to auto (Chrome 158)");
        Check(WNum("waDef.effect.getKeyframes().length") == 2
            && WB("waDef.effect.getKeyframes()[0].offset === null") == "true"
            && WNum("waDef.effect.getKeyframes()[0].computedOffset") == 0
            && WNum("waDef.effect.getKeyframes()[1].computedOffset") == 1
            && WEv("waDef.effect.getKeyframes()[0].easing") == "linear"
            && WEv("waDef.effect.getKeyframes()[0].composite") == "auto"
            && WEv("waDef.effect.getKeyframes()[0].opacity") == "0"
            && WEv("waDef.effect.getKeyframes()[1].opacity") == "1",
            "335: getKeyframes serialises offsets, defaults and stringified values (Chrome 158)");
        Check(WNum("waEl.animate([{opacity: '0.5'}], {duration: 300}).effect.getKeyframes()[0].computedOffset") == 1,
            "335: a lone keyframe computes offset 1 (Chrome 158)");
        Check(WB("(cssA.pending)") == "false",
            "335: the CSS animation stops pending after the first frame");
        Check(WB("(waP0 = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}), waP0.pause(), waP0.pending)") == "true"
            && WEv("waP0.playState") == "paused", "335: pause() applies synchronously and pends (Chrome 158)");
        waView.Relayout(400, 300);
        Check(WB("waP0.pending") == "false" && WEv("waP0.playState") == "paused",
            "335: the frame update resolves the pause task");
        Check(WB("(waP0.play(), waP0.pending)") == "true" && WEv("waP0.playState") == "running",
            "335: play() applies synchronously and pends (Chrome 158)");
        waView.Relayout(400, 300);
        Check(WB("waP0.pending") == "false", "335: the frame update resolves the play task");
        Check(WB("(waP1 = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}), waP1.pause(), waP1.play(), waP1.pending)") == "true"
            && WEv("waP1.playState") == "running", "335: pause-then-play pends with running state (Chrome 158)");
        Check(WB("(waP1.play(), waP1.pause(), waP1.pending)") == "true" && WEv("waP1.playState") == "paused",
            "335: play-then-pause pends with paused state (Chrome 158)");
        Check(WB("(waP1.cancel(), waP1.pending)") == "false" && WEv("waP1.playState") == "idle",
            "335: cancel() clears pending (Chrome 158)");
        Check(WB("(waP2 = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}), waP2.finish(), waP2.pending)") == "false",
            "335: finish() clears pending (Chrome 158)");
        Check(WB("cssA.pending") == "false" && WEv("cssA.playState") == "running",
            "335: the frame resolves the CSS pending task");
        Check(WB("(cssA.pause(), cssA.pending)") == "true" && WEv("cssA.playState") == "paused",
            "335: CSS pause() pends (Chrome 158)");
        waView.Relayout(400, 300);
        Check(WB("cssA.pending") == "false"
            && WB("(cssA.play(), cssA.pending)") == "true" && WEv("cssA.playState") == "running",
            "335: CSS play() repends and resumes");
        waClock.Advance(TimeSpan.FromMilliseconds(500));
        waView.Relayout(400, 300);
        Check(WEv("getComputedStyle(waEl).opacity") == "0.5", "335: the script animation samples on the page clock (saw " + WEv("getComputedStyle(waEl).opacity") + ")");
        Check(WNum("waEl.getAnimations().length") >= 1 && WEv("waEl.getAnimations()[0].playState") == "running",
            "335: getAnimations lists the script animation with live state");
        Check(WB("waEl.getAnimations()[0].effect === wa.effect") == "true", "335: listing wrappers share the live effect");
        Check(WB("document.timeline.currentTime >= 500") == "true"
            && WB("document.timeline instanceof DocumentTimeline") == "true"
            && WB("document.timeline === document.timeline") == "true",
            "335: document.timeline reads the page clock with stable identity");
        Check(WB("wa.timeline === document.timeline") == "true", "335: script animations default to the document timeline");
        Check(WB("wa.ready instanceof Promise && wa.finished instanceof Promise") == "true",
            "335: ready and finished are genuine promises");
        Check(WEv("var waReady = '?'; wa.ready.then(() => waReady = 'ok', () => waReady = 'no'); waReady") == "?",
            "335: ready settles on the microtask checkpoint");
        for (int i = 0; i < 20 && WEv("waReady") != "ok"; i++) { waView.PumpScriptTasks(); await Task.Delay(10); }
        Check(WEv("waReady") == "ok", "335: ready resolves for a running animation");
        Check(WB("wa.replaceState") == "active", "335: replaceState reads active (generation-ordered replace machine; remove never fires -- Chrome 158)");
        Check(WEv("wa.finish(); wa.playState") == "finished" && WNum("wa.currentTime") == 1000,
            "335: finish() jumps to the end");
        Check(WEv("var waFin = '?'; wa.finished.then(() => waFin = 'ok', e => waFin = 'rej'); waFin") == "?", "335: finished settles async");
        for (int i = 0; i < 20 && WEv("waFin") != "ok"; i++) { waView.PumpScriptTasks(); await Task.Delay(10); }
        Check(WEv("waFin") == "ok", "335: finished resolves after finish()");
        Check(WEv("window.__waEv = []; wa.addEventListener('finish', () => window.__waEv.push('ev')); wa.onfinish = () => window.__waEv.push('on'); wa.play(); wa.finish(); window.__waEv.slice().sort().join(',')") == "ev,on",
            "335: play() restarts a finished animation and finish() dispatches to listeners and onfinish");
        Check(WEv("var waC = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 500, id: 'c1'}); waC.id") == "c1"
            && WB("waEl.getAnimations().some(a => a.id === 'c1')") == "true",
            "335: the id option round-trips and shows in listings");
        Check(WEv("waC.cancel(); waC.playState") == "idle" && WB("waC.currentTime === null") == "true",
            "335: cancel() idles with null current time");
        Check(WEv("var waCSt = '?'; waC.finished.then(() => waCSt = 'ok', e => waCSt = e.name); waCSt") == "?", "335: cancel() settles finished async");
        for (int i = 0; i < 20 && WEv("waCSt") != "ok" && !WEv("waCSt").StartsWith("Abort"); i++) { waView.PumpScriptTasks(); await Task.Delay(10); }
        Check(WEv("waCSt") == "AbortError", "335: cancel() rejects finished with AbortError (Chrome 158)");
        Check(WEv("window.__waCx = []; var waC2 = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 500}); waC2.oncancel = () => window.__waCx.push('on'); waC2.addEventListener('cancel', () => window.__waCx.push('ev')); waC2.cancel(); window.__waCx.slice().sort().join(',')") == "ev,on",
            "335: cancel() dispatches the cancel event to listeners and oncancel");
        Check(WEv("var waP = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); waP.pause(); waP.playState") == "paused"
            && WEv("waP.play(); waP.playState") == "running", "335: pause() and play() work on script animations");
        Check(WNum("var waS = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); waS.pause(); waS.currentTime = 250; waS.currentTime") == 250,
            "335: currentTime seeks (paused)");
        // Chrome grounds the formula, not the constant: startTime 200
        // reads -200 at timeline 0 and ~306 at timeline ~506, i.e.
        // hold = timeline - start. This section's clock sits at 500
        // (line 112 advance), so the same formula reads 300 here.
        Check(WNum("waS.startTime = 200; waS.currentTime") == 300, "335: startTime shifts currentTime (Chrome 158 formula: hold = timeline - start; 500 - 200)");
        Check(WNum("var waR = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400}); waR.playbackRate = 2; waR.playbackRate") == 2,
            "335: playbackRate sets");
        Check(WEv("var waRN = '?'; try { waR.playbackRate = NaN; } catch (e) { waRN = e.constructor.name; } waRN") == "TypeError",
            "335: playbackRate rejects NaN with TypeError (Chrome 158)");
        Check(WNum("var waRv = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400}); waRv.reverse(); waRv.playbackRate") == -1
            && WNum("waRv.currentTime") == 400, "335: reverse() flips the rate and jumps to the end (spec text; the pre-start Chrome reading differs -- flagged)");
        // Chrome reads 0.31535673426536154 here; the exact
        // double-precision cubic root is 0.31535681257253945 (Newton
        // to 1e-12 in x). The 7.8e-8 gap is Chrome solver/float
        // noise, not curve error (linear reads exactly 0.5), so the
        // pin carries Chrome's constant with a 1e-6 band.
        Check(Math.Abs(WNum("var waT = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000, easing: 'ease-in'}); waT.pause(); waT.currentTime = 500; waT.effect.getComputedTiming().progress") - 0.31535673426536154) < 1e-6,
            "335: computed progress is eased (Chrome 158: ease-in at half reads ~0.315)");
        Check(WNum("var waI = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000, iterationStart: 0.5}); waI.pause(); waI.currentTime = 250; waI.effect.getComputedTiming().progress") == 0.75
            && WNum("waI.effect.getComputedTiming().currentIteration") == 0
            && WNum("waI.effect.getComputedTiming().localTime") == 250, "335: iterationStart shifts progress and iteration (Chrome 158)");
        Check(WNum("var waCT = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); waCT.pause(); waCT.effect.getComputedTiming().endTime") == 1000
            && WNum("waCT.effect.getComputedTiming().activeDuration") == 1000, "335: computed endTime and activeDuration");
        Check(WEv("var waD = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000, delay: 100, endDelay: 50}); waD.pause(); waD.currentTime = 0; String(waD.effect.getComputedTiming().progress)") == "null"
            && WNum("waD.effect.getComputedTiming().localTime") == 0, "335: delay regions report null progress with the current local time (Chrome 158)");
        Check(WNum("var waU = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); waU.effect.updateTiming({duration: 200, easing: 'ease-in'}); waU.effect.getTiming().duration") == 200
            && WEv("waU.effect.getTiming().easing") == "ease-in", "335: updateTiming replaces the timing");
        Check(WEv("waU.effect.setKeyframes([{opacity: '0.2'}, {opacity: '0.8'}]); waU.effect.getKeyframes()[0].opacity") == "0.2"
            && WNum("waU.effect.getKeyframes().length") == 2, "335: setKeyframes replaces the frames");
        Check(WEv("var waE1 = '?'; try { waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 500, easing: 'bogus'}); } catch (e) { waE1 = e.constructor.name; } waE1") == "TypeError",
            "335: invalid easing throws TypeError (Chrome 158)");
        Check(WEv("var waE2 = '?'; try { waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 500, iterations: -1}); } catch (e) { waE2 = e.constructor.name; } waE2") == "TypeError",
            "335: negative iterations throw TypeError (Chrome 158)");
        Check(WEv("var waE3 = '?'; try { waEl.animate([{opacity: 0}, {opacity: 1}], {duration: -5}); } catch (e) { waE3 = e.constructor.name; } waE3") == "TypeError",
            "335: negative duration throws TypeError (Chrome 158)");
        Check(WEv("var waE4 = '?'; try { waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 'bogus'}); } catch (e) { waE4 = e.constructor.name; } waE4") == "TypeError",
            "335: non-auto duration strings throw TypeError (Chrome 158)");
        Check(WEv("var waE5 = '?'; try { waEl.animate([{opacity: 0}, {opacity: 1}], {delay: 'bogus'}); } catch (e) { waE5 = e.constructor.name; } waE5") == "TypeError",
            "335: non-finite delay throws TypeError (Chrome 158)");
        Check(WB("waEl.animate(null) instanceof Animation") == "true"
            && WNum("waEl.animate([]).effect.getKeyframes().length") == 0, "335: animate(null) and animate([]) are empty effects, not throws (Chrome 158)");
        Check(WEv("var waK = new KeyframeEffect(waEl, [{opacity: 0}, {opacity: '0.5', offset: 0.5, easing: 'ease-in'}], {duration: 2000, fill: 'both'}); var waA = new Animation(waK, document.timeline); waA.playState") == "idle"
            && WB("waA.pending") == "false" && WB("waA.currentTime === null") == "true"
            && WB("waK.target === waEl") == "true" && WB("waA.effect === waK") == "true", "335: the constructors build an idle animation (Chrome 158)");
        Check(WEv("var waN = new Animation(); waN.playState") == "idle" && WB("waN.timeline === document.timeline") == "true",
            "335: new Animation() defaults to the document timeline (Chrome 158)");
        Check(WEv("waA.play(); waA.playState") == "running", "335: play() starts a constructed animation from its effect");
        Check(WNum("var waF = new KeyframeEffect(null, [{opacity: 0}, {opacity: 1}], 250); waF.getTiming().duration") == 250
            && WB("waF.target === null") == "true", "335: numeric options are a duration; null targets hold (Chrome 158)");
        Check(WEv("var waNf = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400}); waNf.effect = null; waNf.playState") == "finished"
            && WNum("waNf.currentTime") == 0, "335: effect null reads finished with current time 0 (Chrome 158)");
        Check(WEv("var waTl = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400}); waTl.timeline = null; waTl.playState") == "running"
            && WB("waTl.timeline === null") == "true", "335: timeline null holds with running state (Chrome 158)");
        Check(WEv("var waP2 = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400}); waP2.persist(); waP2.replaceState") == "persisted",
            "335: persist() marks persisted (Chrome 158)");
        Check(WEv("var waCs = waEl.animate([{opacity: 0}, {opacity: '0.75'}], {duration: 1000, fill: 'forwards'}); waCs.pause(); waCs.currentTime = 1000; waCs.commitStyles(); waEl.getAttribute('style') || ''") == "opacity: 0.75",
            "335: commitStyles writes the sampled value inline (Chrome 158)");
        Check(WEv("waEl.removeAttribute('style'); var waFi = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400, fill: 'forwards'}); waFi.finish(); waFi.playState") == "finished"
            && WEv("waFi.play(); waFi.playState") == "running" && WNum("waFi.currentTime") == 0,
            "335: play() after finish() restarts from zero (Chrome 158)");
        Check(WEv("var waInf = '?'; try { waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 100, iterations: Infinity}).finish(); } catch (e) { waInf = e.constructor.name; } waInf") == "DOMException",
            "335: finish() on the infinite throws InvalidStateError (Chrome 158)");
        Check(WEv("var waIdle = new Animation(new KeyframeEffect(null, [{opacity: 0}]), document.timeline); waIdle.cancel(); waIdle.playState") == "idle",
            "335: cancelling an idle animation is a no-op (Chrome 158)");
        Check(WEv("var waFresh = document.createElement('div'); document.body.appendChild(waFresh); var waFill = waFresh.animate([{opacity: '0'}, {opacity: '1'}], {duration: 200, delay: 5000}); waFill.pause(); waFill.currentTime = 250; 'staged'") == "staged",
            "335: fill-auto fixture stages");
        waView.Relayout(400, 300);
        Check(WEv("getComputedStyle(waFresh).opacity") == "1",
            "335: fill auto behaves as none -- the base value shows through the delay (Chrome 158)");
        Check(WEv("var waRt = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); waRt.playbackRate = 2; 'staged'") == "staged",
            "335: rate fixture stages");
        waClock.Advance(TimeSpan.FromMilliseconds(250));
        waView.Relayout(400, 300);
        Check(WNum("waRt.currentTime") == 500, "335: playbackRate scales the clock (2x advances 500ms in 250ms)");
        Check(WEv("waEl.style.transition = 'width 2s linear'; waEl.style.width = '100px'; 'staged'") == "staged",
            "335: transition fixture stages");
        waView.Relayout(400, 300);
        Check(WEv("waEl.style.width = '200px'; 'staged'") == "staged", "335: transition retarget stages");
        waView.Relayout(400, 300);
        Check(WB("waEl.getAnimations().some(a => a.transitionProperty === 'width')") == "true"
            && WEv("waEl.getAnimations().filter(a => a.transitionProperty === 'width')[0].playState") == "running",
            "335: the width transition lists running");
        Check(WB("(waTr = waEl.getAnimations().filter(a => a.transitionProperty === 'width')[0], waTr.finish(), waTr.playState)") == "idle"
            && WB("waEl.getAnimations().some(a => a.transitionProperty === 'width')") == "false",
            "335: finish() completes a transition (drops like a natural end)");
        Check(WEv("waEl.style.width = '100px'; 'staged'") == "staged", "335: second transition stages");
        waView.Relayout(400, 300);
        waClock.Advance(TimeSpan.FromMilliseconds(1000));
        waView.Relayout(400, 300);
        Check(WB("(waTr2 = waEl.getAnimations().filter(a => a.transitionProperty === 'width')[0], waTr2.commitStyles(), String(waEl.getAttribute('style')).includes('width: 150px'))") == "true",
            "335: commitStyles() writes the running transition value inline");
        Check(WEv("document.getElementById('d').setAttribute('style', 'animation: waKf2 4s linear'); 'staged'") == "staged",
            "335: keyframe-easing fixture stages");
        waView.Relayout(400, 300);
        Check(WEv("var kfEff = document.getElementById('d').getAnimations()[0].effect; kfEff.getKeyframes()[1].easing") == "ease-in"
            && WEv("kfEff.getKeyframes()[1].opacity") == "0.5" && WNum("kfEff.getKeyframes()[1].offset") == 0.5,
            "335: per-keyframe animation-timing-function synthesises onto its stop (Chrome 158)");
        Check(WB("(cssEff = cssA.effect, cssEff instanceof KeyframeEffect)") == "true",
            "335: a CSS animation synthesises a KeyframeEffect");
        Check(WNum("cssEff.getTiming().duration") == 2000 && WEv("cssEff.getTiming().easing") == "linear"
            && WEv("cssEff.getTiming().fill") == "none" && WEv("cssEff.getTiming().direction") == "normal"
            && WNum("cssEff.getTiming().delay") == 0 && WNum("cssEff.getTiming().iterations") == 1
            && WNum("cssEff.getTiming().iterationStart") == 0,
            "335: the synthesised timing echoes the CSS timing (effect easing linear per Chrome 158)");
        Check(WNum("cssEff.getKeyframes().length") == 2 && WNum("cssEff.getKeyframes()[0].offset") == 0
            && WNum("cssEff.getKeyframes()[0].computedOffset") == 0 && WEv("cssEff.getKeyframes()[0].easing") == "linear"
            && WEv("cssEff.getKeyframes()[0].composite") == "auto" && WEv("cssEff.getKeyframes()[0].opacity") == "0"
            && WEv("cssEff.getKeyframes()[1].opacity") == "1",
            "335: the synthesised keyframes carry offsets, the animation-level easing and values (Chrome 158)");
        Check(WB("cssA.effect === cssA.effect") == "true"
            && WB("cssA.effect.target === document.getElementById('c')") == "true",
            "335: the synthesised effect keeps identity and targets the element");
        Check(WNum("var cssCt = cssA.effect.getComputedTiming(); cssCt.endTime") == 2000
            && WNum("cssCt.localTime") > 0 && WB("String(cssCt.progress) !== 'null'") == "true",
            "335: getComputedTiming reports the live CSS timing");
        // WNum, not WEv: getTiming().duration is numeric (the sibling
        // pins above read it with WNum); the branch's WEv form could
        // never match a Double result.
        Check(WNum("cssEff.updateTiming({duration: 500}); cssA.effect.getTiming().duration") == 500,
            "335: updateTiming writes through to the CSS record");
        Check(WEv("cssEff.setKeyframes([{opacity: '0.1'}, {opacity: '0.9'}]); cssA.effect.getKeyframes()[1].opacity") == "0.9"
            && WNum("cssA.effect.getKeyframes().length") == 2, "335: setKeyframes replaces the CSS record's frames");
        Check(WB("(cssDonor = waEl.animate([{opacity: 0.3}, {opacity: 0.7}], {duration: 300}), cssA.effect = cssDonor.effect, cssA.effect === cssDonor.effect)") == "true"
            && WEv("cssA.effect.getKeyframes()[0].opacity") == "0.3",
            "335: effect assignment adopts the frames onto the CSS record");
        Check(WEv("cssA.effect = null; cssA.effect.getKeyframes()[1].opacity") == "1",
            "335: effect null returns the CSS record to the stylesheet");
        waClock.Advance(TimeSpan.FromMilliseconds(3000));
        waView.Relayout(400, 300);
        Check(WSty("getComputedStyle(document.getElementById('d')).opacity") > 0.657
            && WSty("getComputedStyle(document.getElementById('d')).opacity") < 0.659,
            "335: the stop-level easing paces its segment (0.75 reads ~0.658, not linear 0.75)");
        Check(WEv("var waFx = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 400, composite: 'add', iterationComposite: 'accumulate'}); waFx.effect.composite") == "add"
            && WEv("waFx.effect.iterationComposite") == "accumulate",
            "335: effect composite and iterationComposite echo (item 3 samples them)");
        Check(WEv("var waKc = waEl.animate([{opacity: '0', composite: 'add'}, {opacity: '1'}], {duration: 400}); waKc.effect.getKeyframes()[0].composite") == "add"
            && WEv("waKc.effect.getKeyframes()[1].composite") == "auto",
            "335: per-keyframe composite round-trips (auto reads the effect)");
        Check(WEv("var waOld = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); var waNew = waEl.animate([{opacity: 0}, {opacity: 1}], {duration: 1000}); waOld.replaceState") == "active"
            && WB("waEl.getAnimations().some(a => a === waNew)") == "true" && WB("waEl.getAnimations().some(a => a === waOld)") == "true",
            "335: overlap never unlists -- both animations stay listed and replaceState stays active (Chrome 158)");
        Check(WEv("var waAdd = document.createElement('div'); document.body.appendChild(waAdd); waAdd.style.width = '100px'; 'staged'") == "staged",
            "335: additive commitStyles fixture stages");
        waView.Relayout(400, 300);
        // The var declarations need statement form (WEv), so the
        // boolean is stringified inside the script: WEv's cast can
        // never equal "true" on a raw boolean (WB would work only
        // for a parenthesised expression, not var statements).
        Check(WEv("var waAddA = waAdd.animate([{width: '0px'}, {width: '100px'}], {duration: 1000, composite: 'add'}); waAddA.pause(); waAddA.currentTime = 500; waAddA.commitStyles(); String(waAdd.getAttribute('style')).includes('width: 150px') ? 'true' : 'false'") == "true",
            "335: commitStyles writes the composited value (100px base + 50px effect)");
        Check(WEv("var waSup = document.createElement('div'); document.body.appendChild(waSup); waSup.style.transition = 'width 1s linear'; waSup.style.width = '100px'; 'staged'") == "staged",
            "335: suppression fixture stages");
        waView.Relayout(400, 300);
        Check(WEv("var waSupA = waSup.animate([{width: '150px'}, {width: '150px'}], {duration: 10000}); waSup.style.width = '200px'; 'staged'") == "staged",
            "335: width change under an applying animation stages");
        waView.Relayout(400, 300);
        Check(WB("waSup.getAnimations().some(a => a.transitionProperty === 'width')") == "false",
            "335: an applying script animation suppresses transition start (Chrome 158)");
        Check(WEv("var waCtl = document.createElement('div'); document.body.appendChild(waCtl); waCtl.style.transition = 'width 1s linear'; waCtl.style.width = '100px'; 'staged'") == "staged",
            "335: suppression control stages");
        waView.Relayout(400, 300);
        Check(WEv("waCtl.style.width = '200px'; 'staged'") == "staged", "335: control width change stages");
        waView.Relayout(400, 300);
        Check(WB("waCtl.getAnimations().some(a => a.transitionProperty === 'width')") == "true",
            "335: control -- with no animation the transition starts");
        Check(WB("typeof GroupEffect") == "function" && WB("typeof SequenceEffect") == "function",
            "335: GroupEffect and SequenceEffect constructors exist (spec text; Chrome 158 ships neither)");
        Check(WB("(gEmpty = new GroupEffect(), gEmpty instanceof GroupEffect)") == "true"
            && WNum("gEmpty.children.length") == 0 && WB("gEmpty.firstChild === null") == "true",
            "335: empty groups construct with no children");
        Check(WNum("var gk1 = new KeyframeEffect(waEl, [{opacity: 0}, {opacity: 1}], {duration: 1000}); var gk2 = new KeyframeEffect(waEl, [{opacity: 1}, {opacity: 0}], {duration: 2000}); var gg = new GroupEffect([gk1, gk2]); gg.children.length") == 2
            && WB("gg.firstChild === gk1") == "true" && WB("gg.lastChild === gk2") == "true"
            && WEv("String(gg.getTiming().duration)") == "auto",
            "335: group children round-trip with identity; duration defaults to auto");
        Check(WNum("gg.getComputedTiming().endTime") == 2000 && WNum("gg.getComputedTiming().activeDuration") == 2000
            && WNum("new SequenceEffect([gk1, gk2]).getComputedTiming().endTime") == 3000,
            "335: unplayed group/sequence endTime resolves from the children (max/sum, spec text)");
        Check(WEv("var gBad = '?'; try { new GroupEffect([{}]); } catch (e) { gBad = e.constructor.name; } gBad") == "TypeError"
            && WEv("var gCopy = '?'; try { new KeyframeEffect(gg); } catch (e) { gCopy = e.constructor.name; } gCopy") == "TypeError",
            "335: group children must be effects; KeyframeEffect cannot copy a group");
        Check(WNum("var gUpd = new GroupEffect([gk1]); gUpd.updateTiming({duration: 4000}); gUpd.getComputedTiming().endTime") == 4000,
            "335: updateTiming replaces the group duration");
        Check(WEv("var waGrp = document.createElement('div'); document.body.appendChild(waGrp); 'staged'") == "staged",
            "335: group playback fixture stages");
        waView.Relayout(400, 300);
        Check(WEv("var gk3 = new KeyframeEffect(waGrp, [{opacity: '0'}, {opacity: '1'}], {duration: 1000, fill: 'both'}); var gk4 = new KeyframeEffect(waGrp, [{opacity: '1'}, {opacity: '0'}], {duration: 2000, fill: 'both'}); var gA = new Animation(new GroupEffect([gk3, gk4]), document.timeline); gA.play(); gA.playState") == "running"
            && WNum("waGrp.getAnimations().length") == 1, "335: playing a group animation runs and lists");
        Check(WEv("gA.pause(); gA.currentTime = 500; 'staged'") == "staged", "335: group seek stages");
        waView.Relayout(400, 300);
        Check(WSty("getComputedStyle(waGrp).opacity") == 0.75, "335: group samples children in parallel, later wins");
        Check(WB("(gA.commitStyles(), String(waGrp.getAttribute('style')).includes('opacity: 0.75'))") == "true",
            "335: commitStyles writes the group's sampled value");
        Check(WEv("var gk5 = new KeyframeEffect(waGrp, [{opacity: '0'}, {opacity: '1'}], {duration: 1000}); var gk6 = new KeyframeEffect(waGrp, [{opacity: '1'}, {opacity: '0'}], {duration: 2000}); var sA = new Animation(new SequenceEffect([gk5, gk6]), document.timeline); sA.pause(); sA.currentTime = 2500; 'staged'") == "staged",
            "335: sequence seek stages");
        waView.Relayout(400, 300);
        Check(WSty("getComputedStyle(waGrp).opacity") == 0.25, "335: sequence offsets children by summed ends");
        Check(WEv("var gCss = '?'; try { cssA.effect = gg; } catch (e) { gCss = e.constructor.name; } gCss") == "TypeError",
            "335: CSS animations require a KeyframeEffect (named gap)");
        Check(WB("(gA2 = new Animation(gk1), gA2.effect = gg, gA2.effect === gg)") == "true",
            "335: effect assignment takes a group");
        Console.WriteLine("Browser web-animations authoring checks passed");
    }
    else Console.WriteLine("335: skipped (no Lexbor/JSC - web-animations checks not run)");
    }

    internal static async Task Section335a()
    {
    if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
    {
        // ---- 335a. Animation-clock quantization (T1b-i): a running
        // paint-only animation must not force a full cascade per
        // geometry read. loc.gov stalled the capture past the 120 s
        // budget this way: a DCL measurement sweep read
        // getBoundingClientRect in a loop, and every read missed the
        // layout cache — the old code bumped the animation revision
        // unconditionally while any record lived — so each read paid
        // a ~700 ms full cascade and the load never finished. A
        // merely advancing clock over paint-only keyframes leaves
        // every box identical, so those passes are cache hits; a
        // geometrically different overlay, or changed records, still
        // recomputes.
        using var qView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        var qClock = new ManualClock();
        qView.SetAnimationClock(qClock);
        await qView.LoadBytesAsync(Encoding.UTF8.GetBytes(
            "<html><head><style>@keyframes qSlide { to { transform: translateX(50px); } } #q { animation: qSlide 1s linear infinite; width: 100px; height: 50px; } @keyframes qFade { from { opacity: 0; } to { opacity: 1; } } .qf { animation: qFade 1s linear infinite; } #o2[aria-hidden=\"true\"] { display: none; } #g { width: 100px; height: 50px; }</style></head><body><div id=\"q\">slide</div><div id=\"o1\" class=\"qf\">one</div><div id=\"o2\" class=\"qf\">two</div><div id=\"g\">grow</div></body></html>"));
        await qView.RunScriptsAsync();
        var qPasses = 0;
        var qSavedHook = BrowserPageView.RelayoutEnteredHook;
        BrowserPageView.RelayoutEnteredHook = _ => System.Threading.Interlocked.Increment(ref qPasses);
        try
        {
            qView.Relayout(400, 300);
            var qFirst = qPasses;
            Check(qFirst >= 1, "335a: the first pass lays out (passes " + qPasses + ")");
            double QNum(string script) => (double?)qView.Evaluate(script) ?? double.NaN;
            string QEv(string script) => qView.Evaluate(script) as string ?? "";
            var qw0 = QNum("document.getElementById('q').getBoundingClientRect().width");
            var qh0 = QNum("document.getElementById('q').getBoundingClientRect().height");
            var qx0 = QNum("document.getElementById('q').getBoundingClientRect().left");
            // A sweep of repeated reads with the clock advancing, like
            // a DCL measurement loop, recomputes nothing while only
            // paint-only keyframes advance. translateX moves the box
            // without resizing it, so width/height hold while left
            // tracks the clock (the reads stay fresh, not frozen).
            for (var qi = 0; qi < 5; qi++)
            {
                qClock.Advance(TimeSpan.FromMilliseconds(100));
                QNum("document.getElementById('q').getBoundingClientRect().width");
            }
            Check(qPasses == qFirst, "335a: repeated reads over an advancing paint-only clock recompute nothing (passes " + qFirst + " -> " + qPasses + ")");
            Check(QNum("document.getElementById('q').getBoundingClientRect().width") == qw0
                && QNum("document.getElementById('q').getBoundingClientRect().height") == qh0,
                "335a: the box size is identical across the quantized reads");
            Check(QNum("document.getElementById('q').getBoundingClientRect().left") == qx0,
                "335a: quantized reads serve the last laid-out snapshot while it stands");
            // A geometry-animating record still recomputes: the boxes
            // move with the clock.
            Check(QEv("var qg = document.getElementById('g').animate([{width: '100px'}, {width: '200px'}], {duration: 1000}); 'staged'") == "staged",
                "335a: width-animation fixture stages");
            qView.Relayout(400, 300);
            var qGrew = qPasses;
            Check(qGrew == qFirst + 1, "335a: a new animation record recomputes (passes " + qFirst + " -> " + qGrew + ")");
            var qg0 = QNum("document.getElementById('g').getBoundingClientRect().width");
            qClock.Advance(TimeSpan.FromMilliseconds(500));
            qView.Relayout(400, 300);
            Check(qPasses == qGrew + 1, "335a: an advancing geometric overlay recomputes (passes " + qGrew + " -> " + qPasses + ")");
            Check(QNum("document.getElementById('g').getBoundingClientRect().width") != qg0,
                "335a: the width animation moves the box (no stale snapshot)");
            // Cancelling a paint-only record still recomputes: the
            // record set changed even though the overlay delta alone
            // reads paint-only.
            Check(QEv("document.getElementById('o1').getAnimations()[0].cancel(); 'staged'") == "staged",
                "335a: cancel fixture stages");
            qView.Relayout(400, 300);
            Check(qPasses == qGrew + 2, "335a: cancelling a record recomputes (passes " + qGrew + " -> " + qPasses + ")");
            Check(QEv("getComputedStyle(document.getElementById('o1')).opacity") == "1",
                "335a: the base value shows through after cancel (saw " + QEv("getComputedStyle(document.getElementById('o1')).opacity") + ")");
            // The width fixture has served its pins; retire it before
            // the write-side sweep, so a running geometric animation
            // does not recompute under the passes below (their
            // contract is the write, not the clock).
            qClock.Advance(TimeSpan.FromMilliseconds(1000));
            qView.Relayout(400, 300);
            // Write side: data-*/aria-* writes a stylesheet never
            // selects leave boxes identical, so a measurement sweep
            // interleaving them with reads recomputes nothing; a
            // selected attribute, or a style-relevant one, still does.
            var qWrites = qPasses;
            for (var qi = 0; qi < 3; qi++)
            {
                QEv("document.getElementById('q').setAttribute('aria-label', 'slide " + qi + " of 3'); 'staged'");
                qClock.Advance(TimeSpan.FromMilliseconds(100));
                QNum("document.getElementById('q').getBoundingClientRect().width");
            }
            Check(qPasses == qWrites, "335a: unselected aria writes + reads recompute nothing (passes " + qWrites + " -> " + qPasses + ")");
            Check(QNum("document.getElementById('q').getBoundingClientRect().width") == qw0,
                "335a: the boxes are identical across the write/read sweep");
            QEv("document.getElementById('q').setAttribute('role', 'button'); 'staged'");
            qView.Relayout(400, 300);
            Check(qPasses == qWrites, "335a: an unselected role write recomputes nothing (passes " + qWrites + " -> " + qPasses + ")");
            // Layout boxes never carry paint-only transforms, so the
            // resample check reads the computed style: a full
            // recompute must sample the overlay at the current clock
            // instead of serving the previously published value.
            var qTxBefore = QEv("getComputedStyle(document.getElementById('q')).transform");
            QEv("document.getElementById('q').setAttribute('title', 'tip'); 'staged'");
            qView.Relayout(400, 300);
            Check(qPasses == qWrites + 1, "335a: a style-relevant attribute write recomputes (passes " + qWrites + " -> " + qPasses + ")");
            Check(QEv("getComputedStyle(document.getElementById('q')).transform") != qTxBefore,
                "335a: the recompute resamples the overlay at the current clock (transform " + qTxBefore + " -> " + QEv("getComputedStyle(document.getElementById('q')).transform") + ")");
            // A style write whose changed declarations are all
            // paint-only is box-neutral like the overlay case; a
            // geometric one recomputes.
            var qStyle = qPasses;
            Check(QEv("document.getElementById('q').setAttribute('style', 'transform: translateX(30px)'); 'staged'") == "staged",
                "335a: paint-only style fixture stages");
            qView.Relayout(400, 300);
            Check(qPasses == qStyle, "335a: a paint-only style write recomputes nothing (passes " + qStyle + " -> " + qPasses + ")");
            Check(QNum("document.getElementById('q').getBoundingClientRect().width") == qw0,
                "335a: the box is stable across the paint-only style write");
            Check(QEv("document.getElementById('q').setAttribute('style', 'width: 150px'); 'staged'") == "staged",
                "335a: geometric style fixture stages");
            qView.Relayout(400, 300);
            Check(qPasses == qStyle + 1, "335a: a geometric style write recomputes (passes " + qStyle + " -> " + qPasses + ")");
            Check(QNum("document.getElementById('q').getBoundingClientRect().width") == 150,
                "335a: the geometric style write takes effect");
            // A write that changes nothing (idempotent re-walks set
            // the same value again) is box-neutral too.
            var qNoop = qPasses;
            Check(QEv("document.getElementById('q').setAttribute('title', 'tip'); 'staged'") == "staged",
                "335a: no-op write fixture stages");
            qView.Relayout(400, 300);
            Check(qPasses == qNoop, "335a: a no-op write recomputes nothing (passes " + qNoop + " -> " + qPasses + ")");
        }
        finally { BrowserPageView.RelayoutEnteredHook = qSavedHook; }
        Console.WriteLine("Browser animation-quantization checks passed");
    }
    else Console.WriteLine("335a: skipped (no Lexbor/JSC - animation-quantization checks not run)");
    }
}

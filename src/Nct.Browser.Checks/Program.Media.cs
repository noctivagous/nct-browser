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

/// <summary>Fixture transport for the media-surface checks: the media
/// element never fetches (the null backend has no transport), so every
/// URL answers an empty page; the checks drive everything from script.</summary>
sealed class MediaFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body></body></html>")));
}

internal partial class Program
{

    // ---- 287. HTML media surface + MSE bridge behind the null backend
    internal static async Task Section287()
    {
// ---- 287. HTML media surface + MSE bridge behind the null backend
// (media-surface slice). WHATWG HTML 4.8.8-4.8.11 and MSE 3/5/6/10
// against the null IMediaPipelineBackend: every capability answer is
// negative and derived from the backend, every resource selection
// takes the dedicated failure steps, and MSE attach/append tracks
// buffered ranges at the surface level without decoding.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // Bridge rule 2 at the backend level: honest answers, no DOM involved.
    var nullBackend287 = new NullMediaBackend();
    Check(nullBackend287.CanPlayType("video/mp4") == ""
        && nullBackend287.CanPlayType("video/mp4; codecs=\"avc1.4d401f\"") == ""
        && nullBackend287.CanPlayType("audio/mpeg") == ""
        && nullBackend287.CanPlayType("application/octet-stream") == ""
        && nullBackend287.CanPlayType("") == ""
        && !nullBackend287.IsTypeSupported("video/mp4")
        && !nullBackend287.IsTypeSupported("video/mp4; codecs=\"avc1.4d401f\""),
        "287: the null backend answers \"\"/false for every container/codec string");
    var scripted287 = new ScriptedMediaBackend("video/mp4");
    Check(scripted287.CanPlayType("video/mp4") == "maybe"
        && scripted287.IsTypeSupported("video/mp4")
        && !scripted287.IsTypeSupported("video/webm")
        && scripted287.CanPlayType("video/webm") == "",
        "287: the scripted test backend reports its one capability");

    // DOM-level derivation: the same surface flips its answers when
    // the backend reports support (injected through BindDocument).
    var flipDoc287 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:flip"), null).Document;
    using (var flipEngine = new JavaScriptCoreEngine())
    {
        flipEngine.BindDocument(flipDoc287, mediaBackend: new ScriptedMediaBackend("video/mp4"));
        Check((string?)flipEngine.Evaluate("document.createElement('video').canPlayType('video/mp4')") == "maybe",
            "287: canPlayType is derived from the backend (flips to maybe)");
        Check((bool?)flipEngine.Evaluate("MediaSource.isTypeSupported('video/mp4')") == true
            && (bool?)flipEngine.Evaluate("MediaSource.isTypeSupported('video/webm')") == false,
            "287: isTypeSupported is derived from the backend (flips per type)");
    }
    var nullDoc287 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:null"), null).Document;
    using (var nullEngine = new JavaScriptCoreEngine())
    {
        nullEngine.BindDocument(nullDoc287);
        Check((string?)nullEngine.Evaluate("document.createElement('video').canPlayType('video/mp4')") == ""
            && (bool?)nullEngine.Evaluate("MediaSource.isTypeSupported('video/mp4; codecs=\"avc1.4d401f\"')") == false,
            "287: default bindings answer \"\"/false with the null backend");
    }

    var mediaFetcher287 = new MediaFetcher();
    using var mediaView = new BrowserPageView(new BrowserSession(new FakeParser(), mediaFetcher287), mediaFetcher287, pageCapabilities: networkGrant);
    await mediaView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "video:https://media.test/movie.mp4\n" +
        "script:globalThis.__smoke = []; var __pv = document.querySelector('video'); __pv.addEventListener('loadstart', function () { __smoke.push('loadstart:' + __pv.networkState); }); __pv.addEventListener('error', function () { __smoke.push('error:' + __pv.networkState + ':' + (__pv.error && __pv.error.code)); });\n" +
        "text:media"));
    await mediaView.RunScriptsAsync();
    mediaView.Relayout(1024, 768);
    await PumpAll287();
    var smoke287 = (string?)mediaView.Evaluate("__smoke.join('|')");
    Console.WriteLine("287: media smoke sequence: " + smoke287);
    Check(smoke287 == "loadstart:2|error:3:4",
        "287: parser-inserted <video> takes loadstart then the SRC_NOT_SUPPORTED error path");

    string E287(string script) => mediaView.Evaluate(script) as string ?? "";
    bool B287(string script) => E287(script) == "yes";
    string Probe287(string expr) => E287("(function(){ try { return String(" + expr + "); } catch (e) { return 'ERR:' + e.name; } })()");

    // Integrator adaptation at the section 287 landing: the suite
    // runs in owner-pump mode by default (BrowserPageView
    // .OwnerPumpEnabled: NCT_OWNER_PUMP unset means enabled), in
    // which PumpScriptTasks only signals the execution owner and
    // returns -- a single pump does not complete a posted task
    // chain before the next Evaluate. The candidate's pins assumed
    // the synchronous pump; the block instead waits out a bounded
    // window at each pump site, pumping as it goes. Assertions
    // unchanged.
    async Task PumpAll287()
    {
        for (var i = 0; i < 100; i++) { mediaView.PumpScriptTasks(); await Task.Delay(10); }
    }

    Check(B287("(function(){ return (typeof HTMLMediaElement === 'function' && typeof HTMLVideoElement === 'function' && typeof HTMLAudioElement === 'function' && typeof Audio === 'function' && typeof MediaSource === 'function' && typeof SourceBuffer === 'function' && typeof SourceBufferList === 'function' && typeof TextTrackList === 'function' && typeof TextTrack === 'function' && typeof TextTrackCueList === 'function' && typeof TimeRanges === 'function' && typeof MediaError === 'function' && typeof TrackEvent === 'function' && typeof AudioTrackList === 'function' && typeof VideoTrackList === 'function') ? 'yes' : 'no'; })()"),
        "287: the media/MSE/track constructors are installed as globals");
    Check(B287("(function(){ var v = new HTMLVideoElement(); var a = new Audio(); var m = new MediaSource(); var t = new TrackEvent('addtrack'); return (v instanceof HTMLVideoElement) && (v instanceof HTMLMediaElement) && (v instanceof HTMLElement) && (v instanceof Element) && (document.createElement('video') instanceof HTMLVideoElement) && !(document.createElement('div') instanceof HTMLVideoElement) && (a instanceof HTMLAudioElement) && (a instanceof HTMLMediaElement) && (m instanceof MediaSource) && (t instanceof TrackEvent) && (t.track === null) ? 'yes' : 'no'; })()"),
        "287: constructors build the right wrappers and instanceof answers per interface");
    Check(Probe287("(function(){ var v = document.createElement('video'); return [v.networkState, v.readyState, v.paused, v.seeking, v.ended, v.currentTime, String(v.duration), v.volume, v.muted, v.playbackRate, v.defaultPlaybackRate, v.preservesPitch, v.videoWidth, v.videoHeight, v.preload, v.textTracks.length, v.audioTracks.length, v.videoTracks.length, v.buffered.length, v.played.length, v.seekable.length, v.poster, v.NETWORK_NO_SOURCE, v.HAVE_ENOUGH_DATA].join(','); })()") == "0,0,true,false,false,0,NaN,1,false,1,1,true,0,0,metadata,0,0,0,0,0,0,,3,4"
        && B287("(function(){ var v = document.createElement('video'); return (v.error === null && v.srcObject === null) ? 'yes' : 'no'; })()"),
        "287: a fresh <video> reports the null-backend defaults");
    Check(Probe287("(function(){ var v = document.createElement('video'); return [v.canPlayType(''), v.canPlayType('video/mp4'), v.canPlayType('video/mp4; codecs=\"avc1.4d401f\"'), v.canPlayType('audio/mpeg'), v.canPlayType('application/octet-stream'), MediaSource.isTypeSupported('video/mp4'), MediaSource.isTypeSupported('')].join(','); })()") == ",,,,,false,false",
        "287: canPlayType is \"\" and isTypeSupported false with the null backend");
    Check(B287("(function(){ var v = document.createElement('video'); v.src = 'https://media.test/movie.mp4'; globalThis.__cs287 = v; return (v.currentSrc === '' && v.networkState === 0) ? 'yes' : 'no'; })()"),
        "287: setting src schedules selection without resolving currentSrc yet");
    await PumpAll287();
    Check(B287("__cs287.currentSrc !== '' && __cs287.currentSrc.indexOf('https://media.test/movie.mp4') === 0 && __cs287.networkState === 3 ? 'yes' : 'no'"),
        "287: the scheduled selection resolves currentSrc then takes the error path");
    Check(B287("(function(){ var v = document.createElement('video'); var seen = []; v.addEventListener('loadstart', function(){ seen.push('loadstart'); }); v.addEventListener('error', function(){ seen.push('error'); }); v.src = 'https://media.test/movie.mp4'; globalThis.__v287 = v; globalThis.__seen287 = seen; return 'yes'; })()"),
        "287: error-path probe installed");
    await PumpAll287();
    Check(E287("__seen287.join(',')") == "loadstart,error"
        && E287("String([__v287.networkState, __v287.readyState, __v287.error && __v287.error.code, __v287.paused].join(','))") == "3,0,4,true",
        "287: an undecodable source fires loadstart then error with NETWORK_NO_SOURCE and code 4");
    Check(B287("(function(){ var v = document.createElement('video'); v.src = 'https://media.test/movie.mp4'; var r; v.play().then(function(){ r = 'resolved'; }, function(e){ r = e.name; }); globalThis.__r287 = function(){ return r; }; globalThis.__p287 = v; return 'yes'; })()"),
        "287: play() probe installed");
    await PumpAll287();
    Check(E287("__r287()") == "NotSupportedError" && B287("__p287.networkState === 3 && __p287.paused === false ? 'yes' : 'no'"),
        "287: play() against the null backend rejects NotSupportedError after the error path");
    Check(B287("(function(){ var v = document.createElement('video'); v.play(); v.pause(); return (v.paused === true) ? 'yes' : 'no'; })()"),
        "287: pause() re-pauses without throwing");
    Check(B287("(function(){ var v = document.createElement('video'); var s = document.createElement('source'); s.src = 'https://media.test/a.mp4'; var errs = []; s.addEventListener('error', function(){ errs.push('s'); }); v.appendChild(s); var vel = []; v.addEventListener('error', function(){ vel.push('v'); }); v.load(); globalThis.__c287 = function(){ return errs.join(',') + '/' + vel.join(',') + '/' + v.networkState + '/' + v.error; }; return 'yes'; })()"),
        "287: children-mode probe installed");
    await PumpAll287();
    Check(E287("__c287()") == "s//3/null",
        "287: children mode fires error at the failed candidate and parks the element at NO_SOURCE with no element error");
    Check(B287("(function(){ var ms = new MediaSource(); return (ms.readyState === 'closed' && isNaN(ms.duration) && ms.sourceBuffers.length === 0 && ms.activeSourceBuffers.length === 0 && MediaSource.canConstructInDedicatedWorker === false) ? 'yes' : 'no'; })()"),
        "287: a fresh MediaSource is closed with NaN duration and empty lists");
    Check(Probe287("MediaError.MEDIA_ERR_ABORTED + ',' + MediaError.MEDIA_ERR_NETWORK + ',' + MediaError.MEDIA_ERR_DECODE + ',' + MediaError.MEDIA_ERR_SRC_NOT_SUPPORTED") == "1,2,3,4",
        "287: MediaError carries the four spec codes on the constructor");
    Check(B287("(function(){ var ms = new MediaSource(); var url = URL.createObjectURL(ms); var v = document.createElement('video'); var seen = []; ms.addEventListener('sourceopen', function(){ seen.push('sourceopen'); }); ms.sourceBuffers.addEventListener('addsourcebuffer', function(){ seen.push('addsourcebuffer'); }); v.src = url; globalThis.__ms287 = ms; globalThis.__mv287 = v; globalThis.__seenMSE287 = seen; globalThis.__url287 = url; return (typeof url === 'string' && url.indexOf('blob:') === 0) ? 'yes' : 'no'; })()"),
        "287: MSE attach probe installed (object URL + listeners)");
    await PumpAll287();
    Check(E287("__seenMSE287.join(',')") == "sourceopen"
        && B287("__ms287.readyState === 'open' && __mv287.networkState === 2 && __mv287.readyState === 0 && __mv287.currentSrc === '' ? 'yes' : 'no'"),
        "287: attaching a MediaSource opens it, fires sourceopen, and parks the element at LOADING/HAVE_NOTHING");
    Check(B287("(function(){ try { __ms287.addSourceBuffer(''); return 'no'; } catch (e) { return e.name === 'TypeError' ? 'yes' : 'no'; } })()")
        && B287("(function(){ var closed = new MediaSource(); try { closed.addSourceBuffer('video/mp4'); return 'no'; } catch (e) { return e.name === 'InvalidStateError' ? 'yes' : 'no'; } })()"),
        "287: addSourceBuffer validates the type string and the open state");
    Check(B287("(function(){ var sb = __ms287.addSourceBuffer('video/mp4'); globalThis.__sb287 = sb; return (sb.mode === 'segments' && sb.updating === false && sb.buffered.length === 0 && sb.timestampOffset === 0 && __ms287.sourceBuffers.length === 1 && __ms287.sourceBuffers[0] === sb && sb.audioTracks.length === 0 && sb.videoTracks.length === 0 && sb.textTracks.length === 0) ? 'yes' : 'no'; })()"),
        "287: addSourceBuffer stores the segment with surface-level buffered ranges and live lists");
    Check(E287("__seenMSE287.join(',')") == "sourceopen,addsourcebuffer",
        "287: addSourceBuffer queues addsourcebuffer on the list");
    Check(B287("(function(){ var sb = __sb287; var seen = []; sb.addEventListener('updatestart', function(){ seen.push('updatestart'); }); sb.addEventListener('update', function(){ seen.push('update'); }); sb.addEventListener('updateend', function(){ seen.push('updateend'); }); globalThis.__sbSeen287 = seen; sb.appendBuffer(new Uint8Array([1, 2, 3, 4])); globalThis.__updating287 = sb.updating; return 'yes'; })()")
        && E287("String(__updating287)") == "true",
        "287: appendBuffer queues data and reports updating synchronously");
    await PumpAll287();
    Check(E287("__sbSeen287.join(',')") == "updatestart,update,updateend"
        && B287("(function(){ var b = __sb287.buffered; return (__sb287.updating === false && b.length === 1 && b.start(0) === 0 && b.end(0) === 4) ? 'yes' : 'no'; })()"),
        "287: the queued append lands, updating clears, and buffered tracks the byte extent");
    Check(Probe287("(function(){ try { __sb287.buffered.start(7); return 'no'; } catch (e) { return e.name; } })()") == "IndexSizeError",
        "287: TimeRanges bounds throw IndexSizeError");
    Check(B287("(function(){ __sb287.appendBuffer(new Uint8Array([9])); try { __sb287.appendBuffer(new Uint8Array([9])); return 'no'; } catch (e) { return e.name === 'InvalidStateError' ? 'yes' : 'no'; } })()"),
        "287: a second append while updating throws InvalidStateError");
    await PumpAll287();
    Check(B287("(function(){ return (__sb287.buffered.length === 1 && __sb287.buffered.end(0) === 5) ? 'yes' : 'no'; })()"),
        "287: the surviving append extends the extent");
    Check(B287("(function(){ __sb287.timestampOffset = 1.5; __sb287.mode = 'sequence'; __sb287.appendWindowStart = 1; __sb287.appendWindowEnd = 9; try { __sb287.mode = 'bogus'; return 'no'; } catch (e) { return (__sb287.timestampOffset === 1.5 && __sb287.mode === 'sequence' && e.name === 'TypeError') ? 'yes' : 'no'; } })()"),
        "287: timestampOffset/mode/windows store; invalid mode throws TypeError");
    Check(B287("(function(){ var seen = []; __mv287.addEventListener('durationchange', function(){ seen.push('d'); }); globalThis.__durSeen287 = seen; __ms287.duration = 10; return (__ms287.duration === 10 && __mv287.duration === 10) ? 'yes' : 'no'; })()"),
        "287: MediaSource duration mirrors to the attached element");
    await PumpAll287();
    Check(E287("__durSeen287.join(',')") == "d",
        "287: the duration change fires durationchange on the element");
    Check(B287("(function(){ var seen = []; __sb287.addEventListener('updateend', function(){ seen.push('x'); }); globalThis.__rmSeen287 = seen; __sb287.remove(0, 2); return 'yes'; })()"),
        "287: remove probe installed (finite duration set above)");
    await PumpAll287();
    Check(B287("(function(){ var b = __sb287.buffered; return (b.length === 1 && b.start(0) === 2 && b.end(0) === 5 && __sb287.updating === false) ? 'yes' : 'no'; })()"),
        "287: remove trims the byte extent with the update event series");
    Check(B287("(function(){ var seen = []; __ms287.addEventListener('sourceended', function(){ seen.push('sourceended'); }); globalThis.__eosSeen287 = seen; __ms287.endOfStream(); return 'yes'; })()"),
        "287: endOfStream probe installed");
    await PumpAll287();
    Check(E287("__eosSeen287.join(',')") == "sourceended" && B287("__ms287.readyState === 'ended' ? 'yes' : 'no'"),
        "287: endOfStream ends the source and fires sourceended");
    Check(B287("(function(){ __ms287.removeSourceBuffer(__sb287); return (__ms287.sourceBuffers.length === 0) ? 'yes' : 'no'; })()"),
        "287: removeSourceBuffer empties the list");
    await PumpAll287();
    Check(Probe287("(function(){ try { __sb287.appendBuffer(new Uint8Array([1])); return 'no'; } catch (e) { return e.name; } })()") == "InvalidStateError"
        && Probe287("(function(){ try { __sb287.buffered; return 'no'; } catch (e) { return e.name; } })()") == "InvalidStateError",
        "287: a removed SourceBuffer rejects appendBuffer and buffered");
    Check(B287("(function(){ URL.revokeObjectURL(__url287); return (__ms287.readyState === 'ended') ? 'yes' : 'no'; })()"),
        "287: revokeObjectURL clears the mapping without detaching");
    Check(B287("(function(){ var ms = new MediaSource(); var url = URL.createObjectURL(ms); var v = document.createElement('video'); var errs = []; v.addEventListener('error', function(){ errs.push(v.error && v.error.code); }); v.src = url; globalThis.__eosMs287 = ms; globalThis.__eosV287 = v; globalThis.__eosErrs287 = errs; return (ms.readyState === 'closed') ? 'yes' : 'no'; })()"),
        "287: second attach probe installed (still closed before tasks run)");
    await PumpAll287();
    Check(B287("(function(){ var opened = __eosMs287.readyState === 'open'; __eosMs287.endOfStream('decode'); globalThis.__eosErr287 = function(){ return __eosErrs287.join(',') + '/' + __eosV287.networkState; }; return opened ? 'yes' : 'no'; })()"),
        "287: attach opens, then endOfStream(decode) runs");
    await PumpAll287();
    Check(E287("__eosErr287()") == "3/3",
        "287: endOfStream(decode) maps to MEDIA_ERR_DECODE at NO_SOURCE");
    Check(B287("(function(){ var t = __mv287.addTextTrack('subtitles', 'English', 'en'); globalThis.__tt287 = t; return (t.kind === 'subtitles' && t.label === 'English' && t.language === 'en' && t.mode === 'hidden' && t.id === '' && t.cues.length === 0) ? 'yes' : 'no'; })()"),
        "287: addTextTrack creates a hidden track with kind/label/language");
    await PumpAll287();
    Check(B287("(function(){ return (__mv287.textTracks.length === 1 && __mv287.textTracks[0] === __tt287) ? 'yes' : 'no'; })()"),
        "287: the track lands in the element's live textTracks list");
    Check(B287("(function(){ var t = __tt287; var seen = []; __mv287.textTracks.addEventListener('addtrack', function(e){ seen.push(e.type + ':' + (e.track === t)); }); globalThis.__taSeen287 = seen; var t2 = __mv287.addTextTrack('captions', 'C', 'en'); return (t2.kind === 'captions' && __mv287.textTracks.length === 2) ? 'yes' : 'no'; })()"),
        "287: a second track joins the same live list");
    await PumpAll287();
    Check(E287("__taSeen287.join(',')") == "addtrack:false",
        "287: addtrack fires a TrackEvent carrying the new track, not the old one");
    await PumpAll287();
    Check(B287("(function(){ var t = __tt287; t.mode = 'showing'; var cue = { id: 'c1' }; t.addCue(cue); globalThis.__cue287 = cue; return (t.cues.length === 1 && t.cues.getCueById('c1') === cue && t.activeCues.length === 0) ? 'yes' : 'no'; })()"),
        "287: mode switching stores; cues are data-shaped with getCueById");
    Check(Probe287("(function(){ var t = __tt287; t.mode = 'disabled'; var n = t.cues; t.mode = 'showing'; t.removeCue(__cue287); try { t.removeCue(__cue287); return 'no'; } catch (e) { return (n === null && t.cues.length === 0 && e.name) ; } })()") == "NotFoundError",
        "287: cues are null while disabled; double remove throws NotFoundError");
    Check(Probe287("(function(){ try { __mv287.addTextTrack('bogus'); return 'no'; } catch (e) { return e.name; } })()") == "TypeError",
        "287: addTextTrack validates the kind enum");
    Check(B287("(function(){ var v = document.createElement('video'); var props = ['error','currentSrc','src','networkState','preload','buffered','readyState','seeking','currentTime','duration','paused','playbackRate','preservesPitch','played','seekable','ended','volume','muted','loading','audioTracks','videoTracks','textTracks','poster','width','height']; var fns = ['load','play','pause','canPlayType','fastSeek','getStartDate','addTextTrack']; return (props.every(function(p){ return v[p] !== undefined; }) && fns.every(function(f){ return typeof v[f] === 'function'; })) ? 'yes' : 'no'; })()"),
        "287: the IDL surface sweep reads without throwing");
    Check(B287("(function(){ var v = document.createElement('video'); var seen = []; v.addEventListener('volumechange', function(){ seen.push('v'); }); v.addEventListener('ratechange', function(){ seen.push('r'); }); v.volume = 0.5; v.muted = true; v.playbackRate = 2; v.currentTime = 7; try { v.volume = 2; return 'no'; } catch (e) { if (e.name !== 'IndexSizeError') return 'no'; } return (v.volume === 0.5 && v.muted === true && v.playbackRate === 2 && v.currentTime === 7 && seen.join(',') === 'v,v,r') ? 'yes' : 'no'; })()"),
        "287: volume/muted fire volumechange, ratechange fires on rate set, currentTime stores silently, out-of-range volume throws");
    Console.WriteLine("Browser media-surface checks passed");
}
else Console.WriteLine("287: skipped (no Lexbor/JSC)");
    }

    // ---- 312. Media adapter selection (Tranche 1, slice 1)
    internal static async Task Section312()
    {
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    // Adapter selection behind the IMediaPipelineBackend seam: the
    // null backend stays default; NCT_MEDIA_BACKEND=gstreamer opts
    // in when the runtime loads, and falls back otherwise. No
    // capability flips in this slice (proven set is empty).
    var saved312 = Environment.GetEnvironmentVariable("NCT_MEDIA_BACKEND");
    try
    {
        Environment.SetEnvironmentVariable("NCT_MEDIA_BACKEND", null);
        Check(MediaBackendFactory.Create() is NullMediaBackend,
            "312: the default media backend is the null backend");
        Environment.SetEnvironmentVariable("NCT_MEDIA_BACKEND", "gstreamer");
        var sel312 = MediaBackendFactory.Create();
        var avail312 = GStreamerMediaBackend.IsAvailable;
        Check((avail312 && sel312.Name == "gstreamer") || (!avail312 && sel312 is NullMediaBackend),
            "312: opt-in selects GStreamer when loadable, else falls back to null");
        var ver312 = GStreamerMediaBackend.Version.Split('.');
        Check(!avail312 || (ver312.Length >= 2 && ver312.All(p => p.All(char.IsAsciiDigit))),
            "312: a loaded GStreamer reports a numeric version (saw: " + GStreamerMediaBackend.Version + ")");
        Check(sel312.OpenPipeline("video/mp4").Tracks.Count == 0,
            "312: sessions open with no tracks until slice 2 proves a format");
        Environment.SetEnvironmentVariable("NCT_MEDIA_BACKEND", null);
        using var eng312 = new JavaScriptCoreEngine();
        var doc312 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:sel"), null).Document;
        eng312.BindDocument(doc312);
        Check((string?)eng312.Evaluate("document.createElement('video').canPlayType('video/mp4')") == "",
            "312: the DOM default still answers \"\" with no backend requested");
        // Slice 2: MP4/H.264 shipping-path proof. Slice 3: same for
        // WebM (VP9+Opus, incl. single-stream files). The backend
        // reports "maybe"/true exactly for the proven container+codecs.
        // Fixtures: bear.mp4 (avc1+mp4a), bear-vp9.webm (vp9-only),
        // opus-test.webm (opus-only), dual-vp9-opus.webm (vp9+opus).
        var gst312 = new GStreamerMediaBackend();
        var expMaybe312 = GStreamerMediaBackend.IsAvailable ? "maybe" : "";
        Check(gst312.CanPlayType("video/mp4") == expMaybe312,
            "312: MP4 container answers track the live stack (saw: \"" + gst312.CanPlayType("video/mp4") + "\")");
        Check(gst312.CanPlayType("video/mp4; codecs=\"avc1.64001F\"") == expMaybe312
            && gst312.CanPlayType("video/mp4; codecs=\"avc1.64001F, mp4a.40.2\"") == expMaybe312,
            "312: the proven H.264/AAC combos answer \"maybe\" where the stack exists");
        Check(gst312.CanPlayType("video/mp4; codecs=\"hev1.1.6.L93.B0\"") == ""
            && gst312.CanPlayType("video/webm; codecs=\"vp8\"") == ""
            && gst312.CanPlayType("video/webm; codecs=\"vp9, vorbis\"") == "",
            "312: unproven HEVC, VP8 and Vorbis stay negative");
        Check(gst312.CanPlayType("video/webm") == expMaybe312
            && gst312.CanPlayType("video/webm; codecs=\"vp9\"") == expMaybe312
            && gst312.CanPlayType("video/webm; codecs=\"vp9, opus\"") == expMaybe312,
            "312: the proven VP9/Opus combos answer \"maybe\" where the stack exists");
        Check(gst312.IsTypeSupported("video/webm; codecs=\"vp9, opus\"") == GStreamerMediaBackend.IsAvailable
            && !gst312.IsTypeSupported("video/webm; codecs=\"vp8\"")
            && !gst312.IsTypeSupported("video/webm; codecs=\"vp9, vorbis\""),
            "312: isTypeSupported flips only for the proven WebM combo");
        Check(gst312.IsTypeSupported("video/mp4; codecs=\"avc1.64001F, mp4a.40.2\"") == GStreamerMediaBackend.IsAvailable
            && !gst312.IsTypeSupported("video/mp4; codecs=\"hev1.1.6.L93.B0\"")
            && !gst312.IsTypeSupported("") && !gst312.IsTypeSupported("not-a-mime"),
            "312: isTypeSupported flips only for the proven combo");
        var fx312 = FindFixture312("bear.mp4");
        Check(fx312 is not null, "312: the MP4 decode fixture resolves in-tree");
        if (GStreamerMediaBackend.IsAvailable && fx312 is not null)
        {
            var proof312 = gst312.ProbeContainer(File.ReadAllBytes(fx312));
            Check(proof312 is not null && proof312.VideoFound && proof312.Width > 0 && proof312.Height > 0 && proof312.VideoFrames > 0,
                "312: the stack demuxes+decodes fixture H.264 (saw: " + (proof312 is null ? "null" : $"{proof312.Width}x{proof312.Height}x{proof312.VideoFrames}") + ")");
            Check(proof312 is not null && proof312.AudioFound && proof312.AudioRate > 0 && proof312.AudioSamples > 0 && proof312.DurationSeconds > 0,
                "312: fixture AAC decodes with a positive duration (saw: " + (proof312 is null ? "null" : $"{proof312.AudioRate}Hzx{proof312.AudioSamples}/{proof312.DurationSeconds:F2}s") + ")");
        }
        else Check(true, "312: decode proof needs the runtime (absent here)");
        var fxV312 = FindFixture312("bear-vp9.webm");
        var fxA312 = FindFixture312("opus-test.webm");
        var fxD312 = FindFixture312("dual-vp9-opus.webm");
        Check(fxV312 is not null && fxA312 is not null && fxD312 is not null,
            "312: the WebM decode fixtures resolve in-tree");
        if (GStreamerMediaBackend.IsAvailable && fxV312 is not null && fxA312 is not null && fxD312 is not null)
        {
            var proofV312 = gst312.ProbeContainer(File.ReadAllBytes(fxV312));
            Check(proofV312 is not null && proofV312.VideoFound && proofV312.Width == 320 && proofV312.Height == 240 && proofV312.VideoFrames == 82 && !proofV312.AudioFound,
                "312: fixture VP9-only decodes 82 frames with no audio branch (saw: " + (proofV312 is null ? "null" : $"{proofV312.Width}x{proofV312.Height}x{proofV312.VideoFrames}/a={proofV312.AudioFound}") + ")");
            var proofA312 = gst312.ProbeContainer(File.ReadAllBytes(fxA312));
            Check(proofA312 is not null && proofA312.AudioFound && proofA312.AudioRate == 48000 && proofA312.AudioSamples > 0 && proofA312.DurationSeconds > 0 && !proofA312.VideoFound,
                "312: fixture Opus-only decodes with no video branch (saw: " + (proofA312 is null ? "null" : $"{proofA312.AudioRate}Hzx{proofA312.AudioSamples}/{proofA312.DurationSeconds:F2}s") + ")");
            var proofD312 = gst312.ProbeContainer(File.ReadAllBytes(fxD312));
            Check(proofD312 is not null && proofD312.VideoFound && proofD312.VideoFrames > 0 && proofD312.AudioFound && proofD312.AudioSamples > 0 && proofD312.DurationSeconds > 0,
                "312: fixture VP9+Opus decodes both branches with a positive duration (saw: " + (proofD312 is null ? "null" : $"{proofD312.VideoFrames}v/{proofD312.AudioSamples}a/{proofD312.DurationSeconds:F2}s") + ")");
        }
        else Check(true, "312: WebM decode proof needs the runtime (absent here)");
        Environment.SetEnvironmentVariable("NCT_MEDIA_BACKEND", "gstreamer");
        using var engGst312 = new JavaScriptCoreEngine();
        var docGst312 = new BrowserDocumentSlot().Load(new FakeParser(), Encoding.UTF8.GetBytes("text:gst"), null).Document;
        engGst312.BindDocument(docGst312, mediaBackend: gst312);
        Check((string?)engGst312.Evaluate("document.createElement('video').canPlayType('video/mp4')") == expMaybe312
            && (bool?)engGst312.Evaluate("MediaSource.isTypeSupported('video/mp4; codecs=\"avc1.64001F, mp4a.40.2\"')") == GStreamerMediaBackend.IsAvailable
            && (bool?)engGst312.Evaluate("MediaSource.isTypeSupported('video/webm; codecs=\"vp9, opus\"')") == GStreamerMediaBackend.IsAvailable,
            "312: the DOM derivation carries the backend flip");
        // Slice 3b: element-level time answers from real parse data.
        // The view binds through the factory, so NCT_MEDIA_BACKEND
        // (gstreamer here) selects the proving backend; the null
        // backend keeps every time answer empty as §287 pins.
        if (GStreamerMediaBackend.IsAvailable && fx312 is not null && fxD312 is not null)
        {
            var fetch312 = new MediaFetcher();
            using var domView312 = new BrowserPageView(new BrowserSession(new FakeParser(), fetch312), fetch312, pageCapabilities: networkGrant);
            await domView312.LoadBytesAsync(Encoding.UTF8.GetBytes("text:dom312b"));
            string E312(string script) => domView312.Evaluate(script) as string ?? "";
            bool B312(string script) => E312(script) == "yes";
            async Task PumpAll312()
            {
                for (var i = 0; i < 100; i++) { domView312.PumpScriptTasks(); await Task.Delay(10); }
            }
            var webmBytes312 = Convert.ToBase64String(File.ReadAllBytes(fxD312));
            Check(B312("(function(){ var v = document.createElement('video'); var ms = new MediaSource(); var url = URL.createObjectURL(ms); v.src = url; globalThis.__v312b = v; globalThis.__ms312b = ms; globalThis.__seen312b = []; v.addEventListener('loadedmetadata', function(){ __seen312b.push('loadedmetadata'); }); v.addEventListener('durationchange', function(){ __seen312b.push('durationchange'); }); v.addEventListener('seeking', function(){ __seen312b.push('seeking'); }); v.addEventListener('seeked', function(){ __seen312b.push('seeked'); }); return (typeof url === 'string' && url.indexOf('blob:') === 0) ? 'yes' : 'no'; })()"),
                "312: MSE attach probe installed on the proving backend");
            await PumpAll312();
            Check(B312("(__ms312b.readyState === 'open' && __v312b.readyState === 0 && __v312b.buffered.length === 0 && __v312b.seekable.length === 0) ? 'yes' : 'no'"),
                "312: before any append the element still reports empty time answers");
            Check(B312("(function(){ globalThis.__sb312b = __ms312b.addSourceBuffer('video/webm; codecs=\"vp9, opus\"'); globalThis.__data312b = Uint8Array.from(atob(\"" + webmBytes312 + "\"), function(c){ return c.charCodeAt(0); }); __sb312b.appendBuffer(__data312b); return (__sb312b.updating === true) ? 'yes' : 'no'; })()"),
                "312: the WebM append queues under the proving backend");
            await PumpAll312();
            Check(B312("(function(){ var b = __v312b.buffered; return (__sb312b.updating === false && __sb312b.buffered.length === 1 && __sb312b.buffered.end(0) === __data312b.length && b.length === 1 && b.start(0) === 0 && Math.abs(b.end(0) - __v312b.duration) < 1e-9 && __v312b.duration > 2.5 && __v312b.duration < 3.0 && __v312b.readyState === 1 && __v312b.videoWidth === 320 && __v312b.videoHeight === 240) ? 'yes' : 'no'; })()")
                && E312("__seen312b.join(',')") == "durationchange,loadedmetadata",
                "312: the proven append yields element time ranges, duration, metadata and dims (saw: " + E312("String([__v312b.buffered.length, __v312b.buffered.end(0), __v312b.duration, __v312b.readyState, __v312b.videoWidth])") + ")");
            Check(B312("(function(){ var s = __v312b.seekable; return (s.length === 1 && s.start(0) === 0 && s.end(0) === __v312b.duration) ? 'yes' : 'no'; })()"),
                "312: the proven duration is seekable end to end");
            Check(B312("(function(){ __v312b.currentTime = 1.5; return (__v312b.currentTime === 1.5 && __v312b.seeking === true) ? 'yes' : 'no'; })()"),
                "312: seeking inside the duration sets position and the seeking flag");
            await PumpAll312();
            Check(B312("(__v312b.seeking === false) ? 'yes' : 'no'")
                && E312("__seen312b.join(',')") == "durationchange,loadedmetadata,seeking,seeked",
                "312: the seek completes with seeking/seeked around the task");
            Check(B312("(function(){ __v312b.currentTime = 99; return (__v312b.currentTime === __v312b.duration) ? 'yes' : 'no'; })()"),
                "312: seeking past the end clamps to the proven duration");
            var mp4Bytes312 = Convert.ToBase64String(File.ReadAllBytes(fx312));
            Check(B312("(function(){ var sb2 = __ms312b.addSourceBuffer('video/mp4; codecs=\"avc1.64001F, mp4a.40.2\"'); globalThis.__sb312m = sb2; var d2 = Uint8Array.from(atob(\"" + mp4Bytes312 + "\"), function(c){ return c.charCodeAt(0); }); sb2.appendBuffer(d2); return 'yes'; })()"),
                "312: the MP4 append queues on a second SourceBuffer");
            await PumpAll312();
            Check(B312("(function(){ return (__sb312m.buffered.end(0) === 41358 && Math.abs(__v312b.duration - 2.736366666) < 0.05 && __v312b.buffered.end(0) === __v312b.duration) ? 'yes' : 'no'; })()"),
                "312: the second proof keeps byte extents per buffer and the first duration wins");
        }
        else Check(true, "312: element time answers need the runtime (absent here)");
    }
    finally { Environment.SetEnvironmentVariable("NCT_MEDIA_BACKEND", saved312); }
    await Task.CompletedTask;
    Console.WriteLine("Browser media-adapter checks passed");
}
else Console.WriteLine("312: skipped (no Lexbor/JSC)");
    }

    static string? FindFixture312(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Nct.Browser.Checks", "Fixtures", name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}

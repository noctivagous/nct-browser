using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Network;
using Nct.Browser.Rendering;

internal partial class Program
{
    // ---- 338. wider on* name registration (A3) ----
    // The remaining spec handler names from the pinned WPT IDL
    // snapshot (wpt-master.zip, interfaces/html.idl):
    // GlobalEventHandlers x76 (Element, Document and Window),
    // WindowEventHandlers x14 new on Window (message/messageerror
    // keep T6; the rejection pair keeps its own install), plus
    // Document onreadystatechange. Transcribed here from the IDL,
    // never from the implementation tables: the pin set is the
    // diff list itself. WPT origin (shapes transcribed, never
    // vendored): html/webappapis/scripting/events/ (event handler
    // processing model, handler content attributes).
    private static readonly string[] A3ElementTypes =
    [
        "abort", "auxclick", "beforeinput", "beforematch", "beforetoggle",
        "blur", "cancel", "canplay", "canplaythrough", "change", "close",
        "command", "contextlost", "contextmenu", "contextrestored", "copy",
        "cuechange", "cut", "dblclick", "drag", "dragend", "dragenter",
        "dragleave", "dragover", "dragstart", "drop", "durationchange",
        "emptied", "ended", "error", "focus", "formdata", "input",
        "invalid", "keydown", "keypress", "keyup", "load", "loadeddata",
        "loadedmetadata", "loadstart", "mousedown", "mouseenter",
        "mouseleave", "mousemove", "mouseout", "mouseover", "mouseup",
        "paste", "pause", "play", "playing", "progress", "ratechange",
        "reset", "resize", "scroll", "scrollend", "securitypolicyviolation",
        "seeked", "seeking", "select", "slotchange", "stalled", "submit",
        "suspend", "timeupdate", "toggle", "volumechange", "waiting",
        "webkitanimationend", "webkitanimationiteration",
        "webkitanimationstart", "webkittransitionend", "wheel",
    ];

    private static readonly string[] A3WindowProps =
    [
        "onabort", "onauxclick", "onbeforeinput", "onbeforematch",
        "onbeforetoggle", "onblur", "oncancel", "oncanplay",
        "oncanplaythrough", "onchange", "onclick", "onclose", "oncommand",
        "oncontextlost", "oncontextmenu", "oncontextrestored", "oncopy",
        "oncuechange", "oncut", "ondblclick", "ondrag", "ondragend",
        "ondragenter", "ondragleave", "ondragover", "ondragstart",
        "ondrop", "ondurationchange", "onemptied", "onended", "onerror",
        "onfocus", "onformdata", "oninput", "oninvalid", "onkeydown",
        "onkeypress", "onkeyup", "onload", "onloadeddata",
        "onloadedmetadata", "onloadstart", "onmousedown", "onmouseenter",
        "onmouseleave", "onmousemove", "onmouseout", "onmouseover",
        "onmouseup", "onpaste", "onpause", "onplay", "onplaying",
        "onprogress", "onratechange", "onreset", "onresize", "onscroll",
        "onscrollend", "onsecuritypolicyviolation", "onseeked",
        "onseeking", "onselect", "onslotchange", "onstalled", "onsubmit",
        "onsuspend", "ontimeupdate", "ontoggle", "onvolumechange",
        "onwaiting", "onwebkitanimationend", "onwebkitanimationiteration",
        "onwebkitanimationstart", "onwebkittransitionend", "onwheel",
        "onafterprint", "onbeforeprint", "onbeforeunload", "onhashchange",
        "onlanguagechange", "onoffline", "ononline", "onpagehide",
        "onpagereveal", "onpageshow", "onpageswap", "onpopstate",
        "onstorage", "onunload",
    ];

    private static readonly string[] A3DocumentProps =
    [
        "onabort", "onauxclick", "onbeforeinput", "onbeforematch",
        "onbeforetoggle", "onblur", "oncancel", "oncanplay",
        "oncanplaythrough", "onchange", "onclick", "onclose", "oncommand",
        "oncontextlost", "oncontextmenu", "oncontextrestored", "oncopy",
        "oncuechange", "oncut", "ondblclick", "ondrag", "ondragend",
        "ondragenter", "ondragleave", "ondragover", "ondragstart",
        "ondrop", "ondurationchange", "onemptied", "onended", "onerror",
        "onfocus", "onformdata", "oninput", "oninvalid", "onkeydown",
        "onkeypress", "onkeyup", "onload", "onloadeddata",
        "onloadedmetadata", "onloadstart", "onmousedown", "onmouseenter",
        "onmouseleave", "onmousemove", "onmouseout", "onmouseover",
        "onmouseup", "onpaste", "onpause", "onplay", "onplaying",
        "onprogress", "onratechange", "onreset", "onresize", "onscroll",
        "onscrollend", "onsecuritypolicyviolation", "onseeked",
        "onseeking", "onselect", "onslotchange", "onstalled", "onsubmit",
        "onsuspend", "ontimeupdate", "ontoggle", "onvolumechange",
        "onwaiting", "onwebkitanimationend", "onwebkitanimationiteration",
        "onwebkitanimationstart", "onwebkittransitionend", "onwheel",
        "onreadystatechange",
    ];

    internal static async Task Section338()
    {
        var fetch = new A3Fetcher();
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.NavigateAsync(new Uri("https://a3.test/"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);
        foreach (var type in A3ElementTypes)
        {
            var prop = "on" + type;
            var got = view.Evaluate("(function(){var el=document.createElement('div');var f=function(){};var ok=(el['" + prop + "']===null);el['" + prop + "']=f;ok=ok&&(el['" + prop + "']===f);el['" + prop + "']=0;ok=ok&&(el['" + prop + "']===null);return ok?'1':'';})()") as string ?? "";
            Check(got == "1", "338: element " + prop + " round-trips (null, set, non-object drop)");
        }
        foreach (var prop in A3WindowProps)
        {
            var got = view.Evaluate("(function(){var f=function(){};var ok=(window['" + prop + "']===null);window['" + prop + "']=f;ok=ok&&(window['" + prop + "']===f);window['" + prop + "']=0;ok=ok&&(window['" + prop + "']===null);return ok?'1':'';})()") as string ?? "";
            Check(got == "1", "338: window " + prop + " round-trips (null, set, non-object drop)");
        }
        foreach (var prop in A3DocumentProps)
        {
            var got = view.Evaluate("(function(){var f=function(){};var ok=(document['" + prop + "']===null);document['" + prop + "']=f;ok=ok&&(document['" + prop + "']===f);document['" + prop + "']=0;ok=ok&&(document['" + prop + "']===null);return ok?'1':'';})()") as string ?? "";
            Check(got == "1", "338: document " + prop + " round-trips (null, set, non-object drop)");
        }
        Check(view.Evaluate("(function(){window.__a3e=null;var el=document.createElement('div');document.body.appendChild(el);el.oninput=function(e){window.__a3e=e.type;};el.dispatchEvent(new Event('input',{bubbles:true}));return window.__a3e===null?'':window.__a3e;})()") as string == "input", "338: element handler fires on dispatch");
        Check(view.Evaluate("(function(){window.__a3d=null;document.onclick=function(e){window.__a3d=e.type;};var el=document.createElement('div');document.body.appendChild(el);el.dispatchEvent(new Event('click',{bubbles:true}));return window.__a3d===null?'':window.__a3d;})()") as string == "click", "338: document handler fires on bubble");
        Check(view.Evaluate("(function(){window.__a3w=null;window.onload=function(e){window.__a3w=e.type;};window.dispatchEvent(new Event('load'));return window.__a3w===null?'':window.__a3w;})()") as string == "load", "338: window handler fires on dispatch");
        Check(view.Evaluate("(function(){window.__a3c=null;var el=document.createElement('div');document.body.appendChild(el);el.setAttribute('oncopy','window.__a3c=1;');el.dispatchEvent(new Event('copy',{bubbles:true}));return window.__a3c===1?'1':'';})()") as string == "1", "338: content attribute compiles for a new name");
        Console.WriteLine("Wider on* name checks passed");
    }

    sealed class A3Fetcher : PageFetcher
    {
        const string PageHtml =
            "<html><head><title>t</title></head><body>x</body></html>";

        public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(PageHtml)));

        public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
    }
}

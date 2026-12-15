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

/// <summary>Section 276: serves one page declaring a single family
/// as two @font-face rules with disjoint unicode-ranges -- Arial
/// bytes for the Latin range (declared first), Times bytes for the
/// Cyrillic range -- plus the measurement paragraphs (test text in
/// the family, and system Arial / Times New Roman controls).
/// </summary>
sealed class Subset276Fetcher(string arialFile, string timesFile) : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "@font-face { font-family: 'Range276'; src: url('https://subset276.test/lat276.ttf') format('truetype'); unicode-range: U+0000-00FF; }"
        + "@font-face { font-family: 'Range276'; src: url('https://subset276.test/cyr276.ttf') format('truetype'); unicode-range: U+0400-04FF; }"
        + "p { font-size: 20px; margin: 0; } .ib { display: inline-block; }"
        + ".lat { font-family: 'Range276'; } .cyr { font-family: 'Range276'; }"
        + ".ari { font-family: Arial; } .tnr { font-family: 'Times New Roman'; }"
        + "</style></head><body>"
        + "<p><span class=\"ib lat\" id=\"lat\">Range check</span></p>"
        + "<p><span class=\"ib cyr\" id=\"cyr\">\u041F\u0440\u0438\u0432\u0435\u0442 \u043C\u0438\u0440</span></p>"
        + "<p><span class=\"ib ari\" id=\"ari\">Range check</span></p>"
        + "<p><span class=\"ib tnr\" id=\"tnrL\">Range check</span></p>"
        + "<p><span class=\"ib tnr\" id=\"tnrC\">\u041F\u0440\u0438\u0432\u0435\u0442 \u043C\u0438\u0440</span></p>"
        + "<script>window.__readyFired = false; document.fonts.ready.then(function(){ window.__readyFired = true; });</script>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Serve(uri);
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Serve(uri);
    }

    private Task<FetchedPage> Serve(Uri uri)
    {
        if (uri.AbsolutePath == "/lat276.ttf")
            return Task.FromResult(new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(arialFile)));
        if (uri.AbsolutePath == "/cyr276.ttf")
            return Task.FromResult(new FetchedPage(uri, 200, "font/ttf", null, File.ReadAllBytes(timesFile)));
        return Task.FromResult(new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()));
    }
}

/// <summary>Serves the section 205 page: a parser-delivered pre, a
/// script-set pre, an author pre control div, pre-line collapsing and
/// wrapping divs, and a pre-wrap div.</summary>
sealed class Pre205Fetcher : PageFetcher
{
    private const string Html = "<!DOCTYPE html><html><head><style>body { margin: 0; }</style></head><body>" +
        "<pre id=\"pa\">alpha beta\ngamma delta\nepsilon zeta</pre>" +
        "<pre id=\"pb\"></pre>" +
        "<div id=\"pc\" style=\"white-space:pre-line; font-family:Arial; font-size:20px; line-height:25px; width:400px\">alpha    beta\ngamma delta   epsilon\nzeta eta</div>" +
        "<div id=\"pd\" style=\"white-space:pre-line; font-family:Arial; font-size:20px; line-height:25px; width:120px\">alpha beta gamma delta\nepsilon zeta eta theta iota</div>" +
        "<div id=\"pe\" style=\"white-space:pre; font-family:monospace\">alpha beta\ngamma delta\nepsilon zeta</div>" +
        "<div id=\"pf\" style=\"white-space:pre-wrap; font-family:Arial; font-size:20px; line-height:25px; width:60px\">aa   bb cc</div>" +
        "<script>document.getElementById('pb').textContent = 'one two\\nthree four\\nfive six';</script>" +
        "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return FetchAsync(uri, cancellationToken);
    }
}

/// <summary>Serves the section 230 page: the Wikipedia
/// language panel's count row (two width:100% bars around a
/// nowrap count), a plain nowrap block narrower than its
/// text with its wrapping control, and a nowrap block whose
/// forced break must still break.</summary>
sealed class NoWrap230Fetcher : PageFetcher
{
    private const string Html = "<html><head><style>"
        + "body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }"
        + ".cont { width: 858.59px; display: flex; justify-content: center; padding-top: 16px; margin: 0 auto; }"
        + ".bar { width: 100%; height: 1px; margin: 8px 0; flex-shrink: 1; align-self: center; }"
        + ".count { padding: 0 16px; white-space: nowrap; }"
        + ".a { width: 112px; white-space: nowrap; }"
        + ".b { width: 112px; }"
        + ".nbr { width: 112px; white-space: nowrap; }"
        + "</style></head><body>"
        + "<div class=\"cont\" id=\"c1\"><div class=\"bar\" id=\"b1\"></div><div class=\"count\" id=\"n1\">1,000,000+ articles</div><div class=\"bar\" id=\"b2\"></div></div>"
        + "<div class=\"a\" id=\"a\">1,000,000+ articles</div>"
        + "<div class=\"b\" id=\"b\">1,000,000+ articles</div>"
        + "<div class=\"nbr\" id=\"nbr\">alpha beta<br><span id=\"nb2\">gamma delta</span></div>"
        + "</body></html>";

    private static FetchedPage Serve(Uri uri) => uri.AbsolutePath switch
    {
        "/" => new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)),
        _ => new FetchedPage(uri, 404, "text/plain", null, Array.Empty<byte>()),
    };

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(Serve(uri));

    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }

    public override Task<FetchedPage> FetchForScriptAsync(Uri uri, Func<Uri, bool> isCrossOrigin, string? originHeader, Action<Uri> check, CancellationToken cancellationToken = default)
    {
        check(uri);
        return Task.FromResult(Serve(uri));
    }
}

/// <summary>Serves the section 257 page: the three W9-2 rider
/// constructions -- the centred horizontal list with nowrap items
/// and ::after separators, the float-narrowed link with its
/// trailing full stop, and the flex/grid float-containment cases
/// with their block and BFC controls.</summary>
sealed class Riders257Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; }
#bwrap { width: 954px; font-size: 16px; line-height: 26px; }
ul.hlist { text-align: center; margin: 0; padding: 0; }
.hlist li { display: inline; }
.hlist li::after { content: "\a0 \B7\ "; }
.hlist a { white-space: nowrap; }
#acol { width: 503px; font-size: 16px; line-height: 26px; margin-top: 40px; }
.aimg { float: right; width: 121px; height: 208px; margin-left: 8px; background: #ccc; }
#acol ul { margin: 4.8px 0 0 25.6px; padding: 0; }
.csec { font-family: sans-serif; font-size: 14px; line-height: 1.6; margin-top: 60px; }
.csec .fl { float: left; width: 100px; height: 100px; background: #ccc; }
#cflex { display: flex; width: 400px; }
#cgrid { display: grid; grid-template-columns: 400px; width: 400px; }
#cblk { width: 400px; }
#cbfc { width: 400px; overflow: hidden; }
#cauto { display: flex; width: 400px; }
.w300 { width: 300px; }
</style></head><body>
<div id="bwrap">
<ul class="hlist" id="bhlist"><li id="bli1"><a href="#">English</a></li><li><a href="#">Deutsch</a></li><li><a href="#">Fran&ccedil;ais</a></li><li><a href="#">Espa&ntilde;ol</a></li><li><a href="#">Italiano</a></li><li><a href="#">Portugu&ecirc;s</a></li><li><a href="#">Nederlands</a></li><li><a href="#">Polski</a></li><li><a href="#">Svenska</a></li><li><a href="#">Dansk</a></li><li><a href="#">Suomi</a></li><li><a href="#">Magyar</a></li><li id="bli13"><a href="#">Catal&agrave;</a></li><li id="bli14"><a href="#">Rom&acirc;n&#259;</a></li><li><a href="#">T&uuml;rk&ccedil;e</a></li><li><a href="#">Bahasa</a></li></ul>
</div>
<div id="acol">
<div class="aimg"></div>
<ul><li>First item with enough text to fill a line beside the float and wrap onto a second line of text here now.</li><li id="ali">The <a href="#">parliament of Papua New Guinea</a> rejects the <b><a href="#">2019 independence referendum</a></b> of <a href="#" id="alink">Bougainville</a>.</li></ul>
</div>
<div class="csec">
<div id="cflex"><div class="w300" id="cfi"><div class="fl"></div>short</div></div>
<div id="cgrid"><div id="cgi"><div class="fl"></div>short</div></div>
<div id="cblk"><div id="cbi"><div class="fl"></div>short</div></div>
<div id="cbfc"><div id="cci"><div class="fl"></div>short</div></div>
<div id="cauto"><div id="cai"><div class="fl"></div>alpha beta gamma delta epsilon zeta</div></div>
</div>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 8. Bidi: ICU levels, and the engine's visual order cross-checked
    internal static async Task Section008()
    {
// ---- 8. Bidi: ICU levels, and the engine's visual order cross-checked
// against ICU's own visual runs (not against the engine's own logic).
if (IcuBidiResolver.IsAvailable)
{
    var bResolver = new IcuBidiResolver();
    var bLtr = bResolver.Resolve("hello world", BidiParagraphDirection.Auto);
    Check(!bLtr.IsRightToLeft && bLtr.Levels.All(l => l == 0), "ICU: Latin paragraph resolves LTR, all levels 0");
    var bRtl = bResolver.Resolve("مرحبا بالعالم", BidiParagraphDirection.Auto);
    Check(bRtl.IsRightToLeft && bRtl.Levels.All(l => l == 1), "ICU: Arabic paragraph auto-resolves RTL, all levels 1");
    var bMixed = bResolver.Resolve("مرحبا hello 123", BidiParagraphDirection.RightToLeft);
    Check(bMixed.Levels[0] == 1 && bMixed.Levels[6] == 2 && bMixed.Levels[12] == 2, "ICU: in an RTL paragraph, Latin and digits embed at level 2");

    // View level: the same mixed paragraph through the whole pipebLine.
    // ICU's visual runs give the reference word order; the engine's line
    // fragments (listed in visual order, carrying logical offsets) must
    // agree with it.
    const string bMixedText = "مرحبا بالعالم hello";
    using var bView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await bView.LoadBytesAsync(Encoding.UTF8.GetBytes("text:" + bMixedText));
    bView.Relayout(400, 300);
    var bLine = bView.Layout!.Lines.Single(l => l.Fragments.Count == 3);
    Check(string.Join(",", bLine.Fragments.Select(f => f.Text)) == "hello,بالعالم,مرحبا", "view: mixed paragraph displays in visual order");
    Check(string.Join(",", bLine.Fragments.Select(f => f.SourceOffset)) == "14,6,0", "view: visual fragments carry their logical source offsets");
    var bCharOrder = IcuBidiResolver.ReorderVisual(bResolver.Resolve(bMixedText, BidiParagraphDirection.Auto).Levels);
    var bWordOrder = new[] { 0, 6, 14 }.OrderBy(offset => Array.IndexOf(bCharOrder, offset)).ToArray();
    Check(bLine.Fragments.Select(f => f.SourceOffset).SequenceEqual(bWordOrder), "view: engine order matches ICU's own visual runs");

    // The number case: in "…بالعالم 123 test…", ICU gives the space after
    // 123 level 1, so 123 and test are separate level-2 runs and the
    // visual order places test left of 123 — as Chrome renders it.
    using var bView2 = new BrowserPageView(new BrowserSession(new FakeParser()));
    await bView2.LoadBytesAsync(Encoding.UTF8.GetBytes("text:مرحبا hello بالعالم 123 test نهاية الجملة"));
    bView2.Relayout(800, 300);
    var bLine2 = bView2.Layout!.Lines.Single(l => l.Fragments.Count == 7);
    Check(string.Join(",", bLine2.Fragments.Select(f => f.Text)) == "الجملة,نهاية,test,123,بالعالم,hello,مرحبا", "view: a number between Arabic and Latin orders as ICU and Chrome place it");
    Console.WriteLine("Browser bidi checks passed");
}
else Console.WriteLine("skip: ICU unavailable - bidi checks not run");
    }

    // ---- 14. Text selection ----------------------------------------------
    internal static async Task Section014()
    {
// ---- 14. Text selection ----------------------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var sView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes("input:hello\ntextarea:abcd\ntext:x"));
    sView.Relayout(400, 300);
    double SelStart(string selector) => (double)(sView.Evaluate($"document.querySelector('{selector}').selectionStart") ?? -1.0);
    double SelEnd(string selector) => (double)(sView.Evaluate($"document.querySelector('{selector}').selectionEnd") ?? -1.0);
    var sInput = sView.GetControls().Single(c => c.Kind == "TextInput");
    var sBox = sInput.Box!.Value;
    var qBaseGd13 = sView.QueuedInputsProcessed + sView.QueuedInputsDiscarded;
    sView.DispatchClick(sBox.X + sBox.Width / 2, sBox.Y + sBox.Height / 2);
    await InputSettled(sView, qBaseGd13);
    Check(SelStart("input") == 5 && SelEnd("input") == 5, "selection: focus puts the caret at the end");
    sView.Evaluate("document.querySelector('input').setSelectionRange(1, 4);");
    Check(SelStart("input") == 1 && SelEnd("input") == 4, "selection: setSelectionRange lands");
    Check(sView.InsertText("a"), "selection: typing over a selection works");
    Check(sView.GetControls().Single(c => c.Kind == "TextInput").Value == "hao", "selection: typing replaced the selected range");
    Check(SelStart("input") == 2 && SelEnd("input") == 2, "selection: the caret collapsed after the inserted text");
    sView.Evaluate("document.querySelector('input').select();");
    Check(SelStart("input") == 0 && SelEnd("input") == 3, "selection: select() selects the whole value");
    Check(sView.SendKey("Backspace"), "selection: Backspace deletes a selection");
    Check(sView.GetControls().Single(c => c.Kind == "TextInput").Value == "", "selection: the selection was deleted");
    sView.InsertText("xy");
    sView.Evaluate("document.querySelector('input').setSelectionRange(0, 2);");
    Check(sView.SendKey("ArrowLeft") && SelStart("input") == 0 && SelEnd("input") == 0, "selection: a plain arrow collapses to the near edge");
    Check(sView.SendKey("Shift+ArrowRight") && SelStart("input") == 0 && SelEnd("input") == 1, "selection: Shift+Arrow extends the selection");
    sView.Evaluate("document.querySelector('input').selectionStart = 2;");
    Check(SelStart("input") == 2 && SelEnd("input") == 2, "selection: setting selectionStart moves the range");
    var sArea = sView.GetControls().Single(c => c.Kind == "TextArea");
    var sAreaBox = sArea.Box!.Value;
    var qBaseGd14 = sView.QueuedInputsProcessed + sView.QueuedInputsDiscarded;
    sView.DispatchClick(sAreaBox.X + sAreaBox.Width / 2, sAreaBox.Y + sAreaBox.Height / 2);
    await InputSettled(sView, qBaseGd14);
    sView.Evaluate("document.querySelector('textarea').setSelectionRange(1, 3);");
    sView.InsertText("Z");
    Check(sView.GetControls().Single(c => c.Kind == "TextArea").Value == "aZd", "selection: a textarea selection is replaced the same way");
    Console.WriteLine("Browser selection checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - selection checks not run");
    }

    // ---- 15. IME composition (page side) ----------------------------------
    internal static async Task Section015()
    {
// ---- 15. IME composition (page side) ----------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var mView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await mView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "input:hello\nscript:const log = (t) => { document.querySelector('p').textContent += t; }; document.querySelector('input').addEventListener('compositionstart', () => log('S')); document.querySelector('input').addEventListener('compositionupdate', () => log('U')); document.querySelector('input').addEventListener('compositionend', () => log('E'));\ntext:"));
    await mView.RunScriptsAsync();
    mView.Relayout(400, 300);
    var mInput = mView.GetControls().Single(c => c.Kind == "TextInput");
    var mBox = mInput.Box!.Value;
    var qBaseGd15 = mView.QueuedInputsProcessed + mView.QueuedInputsDiscarded;
    mView.DispatchClick(mBox.X + mBox.Width / 2, mBox.Y + mBox.Height / 2);
    await InputSettled(mView, qBaseGd15);
    mView.Evaluate("document.querySelector('input').setSelectionRange(1, 4);");
    Check(mView.BeginComposition(), "ime: a composition begins on the focused input");
    Check(mView.UpdateComposition("XY"), "ime: the composition updates");
    Check(mView.GetControls().Single(c => c.Kind == "TextInput").Value == "hello", "ime: the value is untouched while composing");
    Check(!mView.InsertText("!"), "ime: direct text entry is refused during a composition");
    Check(mView.EndComposition(), "ime: the composition commits");
    Check(mView.GetControls().Single(c => c.Kind == "TextInput").Value == "hXYo", "ime: the commit replaced the selected range");
    Check(mView.Evaluate("document.querySelector('p').textContent") as string == "SUE", "ime: compositionstart/update/end fired in order");
    Check(mView.BeginComposition() && mView.UpdateComposition("zz"), "ime: a second composition begins");
    Check(mView.SendKey("Escape"), "ime: Escape cancels the composition");
    Check(mView.GetControls().Single(c => c.Kind == "TextInput").Value == "hXYo", "ime: the cancelled composition changed nothing");
    Console.WriteLine("Browser IME checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - IME checks not run");
    }

    // ---- 41. Details/summary, dialog, datalist: disclosure state and
    internal static async Task Section041()
    {
// ---- 41. Details/summary, dialog, datalist: disclosure state and
// activation, the scoped dialog, and the suggestion popup.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string ddPage = """
        <details id="d1"><summary id="s1">More</summary><p id="d1body">Hidden text</p></details>
        <details id="d2" open><summary id="s2">Shown</summary><p id="d2body">Visible text</p></details>
        <dialog id="dlg"><p>Dialog body</p></dialog>
        <input id="inp" list="dl">
        <datalist id="dl"><option value="apple"></option><option value="apricot"></option><option value="banana"></option></datalist>
        """;
    using var dView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await dView.LoadBytesAsync(Encoding.UTF8.GetBytes(ddPage));
    await dView.RunScriptsAsync();
    dView.Relayout(800, 600);
    BrowserDocument.Node DNode(string id) => dView.Document!.Descendants(dView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
    bool HasFragment(string id) => dView.Layout!.Fragments.Any(f => f.SourceNodeId == DNode(id).Id);
    Check(!HasFragment("d1body") && HasFragment("s1"), "disclosure: a closed details renders only its summary");
    Check(HasFragment("d2body"), "disclosure: an open details renders its content");
    Check(!HasFragment("dlg"), "dialog: a closed dialog renders nothing");
    Check(!HasFragment("dl"), "datalist: the datalist itself renders nothing");
    // Pointer activation: click the summary, the details opens, a
    // toggle event fires, and the summary holds the focus.
    dView.Evaluate("window.__toggles = 0; document.getElementById('d1').addEventListener('toggle', () => window.__toggles++)");
    var s1Box = dView.Layout!.Fragments.First(f => f.SourceNodeId == DNode("s1").Id).BorderBox;
    var qBaseGd36 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(s1Box.X + s1Box.Width / 2, s1Box.Y + s1Box.Height / 2);
    await InputSettled(dView, qBaseGd36);
    Check(dView.Evaluate("document.getElementById('d1').hasAttribute('open')") as bool? == true
        && Convert.ToInt32(dView.Evaluate("window.__toggles")) == 1,
        "disclosure: clicking the summary opens the details and fires toggle");
    Check(dView.Evaluate("document.activeElement.id") as string == "s1", "disclosure: the summary takes focus on activation");
    dView.Relayout(800, 600);
    Check(HasFragment("d1body"), "disclosure: the opened content lays out");
    // Keyboard activation closes it again.
    Check(dView.SendKey("Enter"), "disclosure: Enter activates the focused summary");
    Check(dView.Evaluate("document.getElementById('d1').hasAttribute('open')") as bool? == false
        && Convert.ToInt32(dView.Evaluate("window.__toggles")) == 2,
        "disclosure: the keyboard toggle closed the details and fired toggle again");
    // A prevented click does not toggle.
    dView.Evaluate("document.getElementById('s2').addEventListener('click', e => e.preventDefault())");
    var s2Box = dView.Layout!.Fragments.First(f => f.SourceNodeId == DNode("s2").Id).BorderBox;
    var qBaseGd37 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(s2Box.X + s2Box.Width / 2, s2Box.Y + s2Box.Height / 2);
    await InputSettled(dView, qBaseGd37);
    Check(dView.Evaluate("document.getElementById('d2').hasAttribute('open')") as bool? == true,
        "disclosure: a prevented summary click leaves the state alone");
    // The open IDL property reflects the attribute both ways.
    dView.Evaluate("document.getElementById('d1').open = true");
    Check(dView.Evaluate("document.getElementById('d1').hasAttribute('open')") as bool? == true
        && dView.Evaluate("document.getElementById('d1').open") as bool? == true,
        "disclosure: the open property sets and reads the state");
    // Dialog: show renders, close fires close and keeps returnValue.
    dView.Evaluate("window.__closed = 0; document.getElementById('dlg').addEventListener('close', () => window.__closed++)");
    dView.Evaluate("document.getElementById('dlg').show()");
    dView.Relayout(800, 600);
    Check(HasFragment("dlg"), "dialog: show() renders the dialog");
    dView.Evaluate("document.getElementById('dlg').close('yes')");
    Check(Convert.ToInt32(dView.Evaluate("window.__closed")) == 1
        && dView.Evaluate("document.getElementById('dlg').returnValue") as string == "yes"
        && dView.Evaluate("document.getElementById('dlg').open") as bool? == false,
        "dialog: close(result) fires close and stores the return value");
    dView.Relayout(800, 600);
    Check(!HasFragment("dlg"), "dialog: a closed dialog vanishes again");
    dView.Evaluate("document.getElementById('dlg').showModal()");
    Check(dView.Evaluate("document.getElementById('dlg').open") as bool? == true,
        "dialog: showModal opens the dialog (modality itself is not implemented in this slice)");
    dView.Evaluate("document.getElementById('dlg').close()");
    // Datalist: click opens the suggestions, keys choose, typing
    // filters.
    var inpBox = dView.GetControls().First(c => c.NodeId == DNode("inp").Id).Box!.Value;
    var qBaseGd38 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(inpBox.X + inpBox.Width / 2, inpBox.Y + inpBox.Height / 2);
    await InputSettled(dView, qBaseGd38);
    var popup = dView.GetPopup();
    Check(popup is not null && popup.Form == "suggestions" && string.Join(",", popup.Options) == "apple,apricot,banana",
        $"datalist: clicking the input opens all suggestions (got: {(popup is null ? "none" : string.Join(",", popup.Options))})");
    dView.Evaluate("window.__changes = 0; document.getElementById('inp').addEventListener('change', () => window.__changes++)");
    dView.SendKey("ArrowDown");
    dView.SendKey("Enter");
    Check(dView.Evaluate("document.getElementById('inp').value") as string == "apricot"
        && Convert.ToInt32(dView.Evaluate("window.__changes")) == 1,
        "datalist: choosing a suggestion sets the value and fires change");
    dView.Evaluate("document.getElementById('inp').value = ''");
    dView.InsertText("ban");
    var filtered = dView.GetPopup();
    Check(filtered is not null && string.Join(",", filtered.Options) == "banana",
        $"datalist: typing filters the suggestions (got: {(filtered is null ? "none" : string.Join(",", filtered.Options))})");
    Console.WriteLine("Browser disclosure/dialog/datalist checks passed");
}
else Console.WriteLine("Browser disclosure/dialog/datalist checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // ---- 42. Page-level text selection: pointer drag, extraction,
    internal static async Task Section042()
    {
// ---- 42. Page-level text selection: pointer drag, extraction,
// keyboard extension, painting, mutation invalidation, and
// isolation from control selection.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string selPage = """
        <p id="p1">Alpha bravo charlie delta echo</p>
        <p id="p2">Second paragraph here</p>
        <p id="p3" dir="rtl">אבג דהו</p>
        <input id="inp" value="control text">
        """;
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes(selPage));
    await sView.RunScriptsAsync();
    sView.Relayout(800, 600);
    var p1Text = sView.Document!.Descendants(sView.Document.DocumentNode).First(n => n.GetAttribute("id") == "p1").Children[0];
    Nct.Layout.Browser.Fragment Word(string text) => sView.Layout!.Fragments.First(f => f.SourceNodeId == p1Text.Id && f.Text == text);
    var bravo = Word("bravo");
    var delta = Word("delta");
    sView.Evaluate("window.__selChanges = 0; document.addEventListener('selectionchange', () => window.__selChanges++)");
    // Drag from the start of "bravo" to the end of "delta".
    sView.PointerPressed(bravo.BorderBox.X + 0.5, bravo.BorderBox.Y + 2);
    Check(sView.GetSelectedText() == "", "selection: a press alone selects nothing (collapsed)");
    sView.PointerMoved(delta.BorderBox.X + delta.BorderBox.Width - 0.5, delta.BorderBox.Y + 2);
    sView.PointerReleased();
    Check(sView.GetSelectedText() == "bravo charlie delta", $"selection: the drag extracts the words between (got: '{sView.GetSelectedText()}')");
    Check(Convert.ToInt32(sView.Evaluate("window.__selChanges")) == 1, "selection: selectionchange fired once at the drag's end");
    Check(sView.Evaluate("getSelection().rangeCount") is double rc && rc == 1
        && sView.Evaluate("getSelection().anchorOffset") is double ao && ao == 6
        && sView.Evaluate("getSelection().focusOffset") is double fo && fo == 25
        && sView.Evaluate("getSelection().toString()") as string == "bravo charlie delta",
        "selection: getSelection reports the anchor, focus and text");
    // Keyboard: one step consumes the space, the next enters "echo".
    sView.SendKey("Shift+ArrowRight");
    Check(sView.Evaluate("getSelection().focusOffset") is double f1 && f1 == 26, "selection: Shift+Right steps over the space");
    sView.SendKey("Shift+ArrowRight");
    Check(sView.GetSelectedText() == "bravo charlie delta e", $"selection: extension enters the next word (got: '{sView.GetSelectedText()}')");
    // Shift+Home takes the focus to the line's start; the range
    // flips and now covers the first word.
    sView.SendKey("Shift+Home");
    Check(sView.GetSelectedText() == "Alpha", $"selection: Shift+Home flips the range to the line start (got: '{sView.GetSelectedText()}')");
    // Relayout at another width keeps the same selected text.
    sView.Relayout(300, 600);
    Check(sView.GetSelectedText() == "Alpha", "selection: the endpoints are document-anchored across relayout");
    sView.Relayout(800, 600);
    // Painting: the highlight color covers the selected word.
    // Gated paint: the snapshot fallback skips the highlight by design,
    // so the pixel assertion needs the gated path.
    int highlighted = 0;
    var savedSelectionSnapshotPaint = BrowserPageView.SnapshotPaintEnabled;
    try
    {
        BrowserPageView.SnapshotPaintEnabled = false;
        using (var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200)))
        {
            sView.Paint(surface.Canvas, 800);
            surface.Canvas.Flush();
            using var snapshot = surface.Snapshot();
            using var bitmap = SkiaSharp.SKBitmap.FromImage(snapshot);
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                {
                    var px = bitmap.GetPixel(x, y);
                    if (px.Red == 172 && px.Green == 206 && px.Blue == 247) highlighted++;
                }
        }
    }
    finally { BrowserPageView.SnapshotPaintEnabled = savedSelectionSnapshotPaint; }
    Check(highlighted > 200, $"selection: the highlight paints under the selected text ({highlighted}px)");
    // Bidi: in the RTL paragraph the first logical word sits at
    // the right; dragging from its right edge to the second word's
    // left edge selects the logical string.
    var p3Text = sView.Document!.Descendants(sView.Document.DocumentNode).First(n => n.GetAttribute("id") == "p3").Children[0];
    var rtlWords = sView.Layout!.Fragments.Where(f => f.SourceNodeId == p3Text.Id && f.Text is not null).OrderBy(f => f.SourceOffset).ToList();
    Check(rtlWords.Count == 2, $"selection: the RTL paragraph lays out as two words (got {rtlWords.Count})");
    var rtlFirst = rtlWords[0];
    var rtlSecond = rtlWords[1];
    sView.PointerPressed(rtlFirst.BorderBox.X + rtlFirst.BorderBox.Width - 0.5, rtlFirst.BorderBox.Y + 2);
    sView.PointerMoved(rtlSecond.BorderBox.X + 0.5, rtlSecond.BorderBox.Y + 2);
    sView.PointerReleased();
    Check(sView.GetSelectedText() == "אבג דהו", $"selection: the RTL drag extracts the logical text (got: '{sView.GetSelectedText()}')");
    // Mutation: replacing the text removes the endpoint's node and
    // collapses the selection.
    sView.Evaluate("document.getElementById('p3').textContent = 'Changed entirely'");
    Check(sView.GetSelectedText() == "" && sView.Evaluate("getSelection().rangeCount") is double rc2 && rc2 == 0,
        "selection: losing an endpoint's node collapses the selection");
    // Control isolation: clicking the input and shift-selecting in
    // it uses the control's own selection, never the page's.
    var inpBox = sView.GetControls().First(c => c.NodeId == sView.Document.Descendants(sView.Document.DocumentNode).First(n => n.GetAttribute("id") == "inp").Id).Box!.Value;
    var qBaseGd39 = sView.QueuedInputsProcessed + sView.QueuedInputsDiscarded;
    sView.DispatchClick(inpBox.X + inpBox.Width / 2, inpBox.Y + inpBox.Height / 2);
    await InputSettled(sView, qBaseGd39);
    sView.SendKey("Shift+ArrowLeft");
    Check(sView.GetSelectedText() == ""
        && sView.Evaluate("document.getElementById('inp').selectionStart") is double ss && ss == "control text".Length - 1,
        "selection: a control's shift-selection stays the control's own");
    Console.WriteLine("Browser page-selection checks passed");
}
else Console.WriteLine("Browser page-selection checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // 205: <pre> white-space and pre-line (simple-first geometry stage,
    internal static async Task Section205()
    {
// 205: <pre> white-space and pre-line (simple-first geometry stage,
// block step 5; family D; the gate's D1/D2). D1: a <pre>'s newlines
// collapsed to one line in NCT while an author's white-space: pre on
// a div worked -- the UA sheet carried pre's display and margin but
// not its white-space: pre (or its monospace family), so line
// construction only ever saw the collapsed default. The UA rule now
// matches Chrome's (pre, and xmp/listing with it). D2: white-space:
// pre-line was not honoured at all; Collect now splits a pre-line
// text node at its newlines and runs each segment through the
// collapsing scan (extracted as ScanCollapsed, the same code path
// normal flow uses) with a forced break between segments.
// Fixture-pinned (fx205): parser and script-set <pre> both lay out
// at three lines in the app (the script-set shape is asserted there;
// in this harness a post-navigation textContent set on an initially
// empty <pre> does not rebuild its text boxes, so the Checks assert
// the parser-delivered shape) and a <pre> is now geometrically identical to an
// author-styled pre div in NCT; pre-line breaks at newlines while
// collapsing spaces; pre-wrap was already correct and is pinned
// as-is. Correction (made at section 206's gate): the pf pin
// originally used a 90px box, where the preserved sequence
// measures 87px in Chrome -- within 3px of the wrap threshold,
// so the pin flipped with font state (50 at step 5's gate, 25
// on re-measurement, both engines then agreeing). The fixture
// now uses a 60px box, where both engines wrap decisively to
// the pinned two lines. (The same re-measurement found NCT's
// pre-wrap INTRINSIC measure under-counting preserved spaces
// -- 75.6 against Chrome's 87.0 max-content -- recorded as an
// open item in section 206's ledger entry.)
// as-is. The remaining cross-engine delta on <pre> is the standing
// UA-monospace class (Chrome: Consolas at its 13px fixed size; NCT:
// Courier New at the inherited size), recorded in tools/compare and
// not this section's scope.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var pre205Fetcher = new Pre205Fetcher();
    using var pre205View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), pre205Fetcher), pre205Fetcher, networkGrant);
    await pre205View.NavigateAsync(new Uri("http://pre205.test/"));
    double H205(string id) => double.Parse((string)pre205View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    string[] Lines205(string id)
    {
        var node = pre205View.Document.Descendants(pre205View.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        return pre205View.Layout.Lines.Where(l => l.BlockSourceNodeId == node.Id).OrderBy(l => l.Bounds.Y).Select(l => l.Text).ToArray();
    }
    Check(string.Join("|", Lines205("pa")) == "alpha beta|gamma delta|epsilon zeta",
        $"205: page: a parser-delivered <pre> keeps its newlines as three lines (got {string.Join("|", Lines205("pa"))})");
    Check(Math.Abs(H205("pa") - H205("pe")) < 0.01,
        $"205: page: a <pre> is geometrically identical to an author white-space: pre + monospace div with the same text (pre {H205("pa")}, div {H205("pe")})");
    Check(string.Join("|", Lines205("pc")) == "alpha beta|gamma delta epsilon|zeta eta",
        $"205: page: pre-line collapses runs of spaces but breaks at newlines (got {string.Join("|", Lines205("pc"))})");
    Check(string.Join("|", Lines205("pd")) == "alpha beta|gamma delta|epsilon zeta|eta theta iota",
        $"205: page: pre-line still soft-wraps long segments, and the forced break lands where the newline is (got {string.Join("|", Lines205("pd"))})");
    Check(Math.Abs(H205("pf") - 50) < 0.01,
        $"205: page: pre-wrap state pinned as found -- preserved spaces wrap to two lines at 50 (got {H205("pf")})");
    Check((string)pre205View.Evaluate("getComputedStyle(document.getElementById('pa')).whiteSpace") == "pre",
        "205: page: the UA white-space: pre reaches the computed style of a <pre>");
    Check(((string)pre205View.Evaluate("getComputedStyle(document.getElementById('pa')).fontFamily")).Contains("monospace"),
        "205: page: the UA monospace family reaches the computed style of a <pre>");
}
else Console.WriteLine("205: skipped (native engines unavailable)");

// ---------------------------------------------------------------------
    }

    // 230: white-space: nowrap reaches line construction and
    internal static async Task Section230()
    {
// 230: white-space: nowrap reaches line construction and
// min-content measurement (simple-first geometry stage,
// step 9 residue W9-2 -- the Wikipedia language panel).
// Collect stamped no break suppression for nowrap text, so
// line construction wrapped it wherever the box was narrower
// than the text; and InlineMinWidth read the longest word
// regardless of white-space, so a flex item's automatic
// minimum let the Wikipedia count (.wikipedia-languages-
// count, nowrap, between two width:100% bars) shrink to
// 112.52 and wrap, where Chrome freezes it at its unwrapped
// 167.66 and the bars split what remains. Fragments emitted
// under nowrap now carry NoBreakBefore (words, merged
// segments, atomic items, element edges, gap items, the
// <br> item itself); a forced break still ends the line in
// every grouping path; min-content of nowrap/pre text is
// its max-content. Fixture-pinned against Chrome 158
// through the controlled instrument: the count and bars
// read exactly, the plain-block pair isolates the wrap, and
// the <br> case pins the forced break under nowrap.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nw230Fetcher = new NoWrap230Fetcher();
    using var nw230View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nw230Fetcher), nw230Fetcher, networkGrant);
    await nw230View.NavigateAsync(new Uri("http://nw230.test/"));
    nw230View.Relayout(1280, 800);
    double W230(string id) => double.Parse((string)nw230View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H230(string id) => double.Parse((string)nw230View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    double Y230(string id) => double.Parse((string)nw230View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(W230("n1") - 167.66) < 0.6 && Math.Abs(H230("n1") - 20) < 0.6,
        $"230: page: the nowrap flex item keeps its unwrapped width and one line (n1 {W230("n1")} / {H230("n1")}, want 167.66 / 20)");
    Check(Math.Abs(W230("b1") - 345.47) < 0.6 && Math.Abs(W230("b2") - 345.47) < 0.6,
        $"230: page: the width:100% bars split the remaining space (b1 {W230("b1")}, b2 {W230("b2")}, want 345.47)");
    Check(Math.Abs(H230("a") - 20) < 0.6,
        $"230: page: a nowrap block narrower than its text stays one line (a {H230("a")}, want 20)");
    Check(Math.Abs(H230("b") - 40) < 0.6,
        $"230: page: the same block without nowrap wraps to two lines (b {H230("b")}, want 40)");
    Check(Math.Abs(H230("nbr") - 40) < 0.6 && Math.Abs(Y230("nb2") - Y230("nbr") - 21) < 0.6,
        $"230: page: a forced break still breaks under nowrap (nbr {H230("nbr")}, nb2 dy {Y230("nb2") - Y230("nbr")}, want 40 / 21)");
}
else Console.WriteLine("230: skipped (native engines unavailable)");
// ---------------------------------------------------------------------
    }

    // 257: the W9-2 riders (Group A closure item 1.2) -- three
    internal static async Task Section257()
    {
// 257: the W9-2 riders (Group A closure item 1.2) -- three
// remainders from the step-9 residue work, each reduced to its
// mechanism. (a) A link followed by a full stop at a float-narrowed
// line end: the shaped segment stream offered a break between the
// link and the stop, where UAX #14 forbids one before closing
// punctuation, so the link stayed on the line while Chrome wrapped
// the unit whole. A fragment's NoBreakBefore now describes the
// boundary BEFORE it (the character rules across the boundary, and
// nowrap suppression scoped to the nowrap element's own span), and
// the line builder backtracks to the last permitted opportunity
// when a glued unit straddles the line end instead of overflowing
// the line with the unit's head. (b) The .hlist distribution and
// centring: the same span scoping restores the break at a nowrap
// item's start boundary (the per-line item count now matches), the
// union hang trim takes the line's direction from the run's base
// level rather than its first visual word, and text-align centres
// and right-anchors on the hang-excluded content extent. (c) Flex
// and grid items establish an independent formatting context:
// their auto heights contain floated descendants (a plain block's
// do not; a BFC's do), and an auto-width item's max-content adds
// inline content beside a float run instead of taking the wider of
// the two. Fixture-pinned against Chrome 158 through the
// controlled instrument.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var rd257Fetcher = new Riders257Fetcher();
    using var rd257View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), rd257Fetcher), rd257Fetcher, networkGrant);
    await rd257View.NavigateAsync(new Uri("http://riders257.test/"));
    rd257View.Relayout(1280, 800);
    double X257(string id) => double.Parse((string)rd257View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().x)"), CultureInfo.InvariantCulture);
    double Y257(string id) => double.Parse((string)rd257View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().y)"), CultureInfo.InvariantCulture);
    double W257(string id) => double.Parse((string)rd257View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double H257(string id) => double.Parse((string)rd257View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(Y257("alink") - Y257("ali") - 56) < 0.6 && Math.Abs(X257("alink") - 25.59) < 0.6 && Math.Abs(W257("alink") - 86.28) < 0.6 && Math.Abs(H257("ali") - 78) < 0.6,
        $"257a: the link and its full stop wrap together to the third line beside the float (alink x {X257("alink")} dy {Y257("alink") - Y257("ali")} w {W257("alink")}, ali h {H257("ali")}, want 25.59 / 56 / 86.28 / 78)");
    Check(Math.Abs(X257("bli1") - 21.23) < 0.6 && Math.Abs(Y257("bli13") - Y257("bli1")) < 0.6 && Math.Abs(Y257("bli14") - Y257("bli1") - 26) < 0.6 && Math.Abs(W257("bli13") - 56.03) < 0.6 && Math.Abs(H257("bhlist") - 52) < 0.6,
        $"257b: the centred hlist breaks after the thirteenth item and centres on the hang-excluded extent (bli1 x {X257("bli1")}, bli13 dy {Y257("bli13") - Y257("bli1")} w {W257("bli13")}, bli14 dy {Y257("bli14") - Y257("bli1")}, ul h {H257("bhlist")}, want 21.23 / 0 / 56.03 / 26 / 52)");
    Check(Math.Abs(W257("cfi") - 300) < 0.6 && Math.Abs(H257("cfi") - 100) < 0.6 && Math.Abs(W257("cgi") - 400) < 0.6 && Math.Abs(H257("cgi") - 100) < 0.6,
        $"257c: flex and grid items contain their floats (cfi {W257("cfi")}x{H257("cfi")}, cgi {W257("cgi")}x{H257("cgi")}, want 300x100 / 400x100)");
    Check(Math.Abs(H257("cbi") - 22.4) < 0.6 && Math.Abs(H257("cbfc") - 100) < 0.6 && Math.Abs(H257("cci") - 22.4) < 0.6,
        $"257c: the plain block does not contain its float; the BFC wrapper's height does (cbi h {H257("cbi")}, cbfc h {H257("cbfc")}, cci h {H257("cci")}, want 22.4 / 100 / 22.4)");
    Check(Math.Abs(H257("cai") - 100) < 0.6,
        $"257c: an auto-width flex item contains its float too (cai h {H257("cai")}, want 100)");
}
else Console.WriteLine("257: skipped (no Lexbor/JSC)");
    }

    // Section 276: letter-spacing / word-spacing (LED-122). Before this
    internal static async Task Section276()
    {
// Section 276: letter-spacing / word-spacing (LED-122). Before this
// section neither property existed anywhere in the text pipeline --
// the cascade did not inherit them, FaceOf never read them, and the
// measurer seam had no spacing parameter -- so spaced text measured
// at its unspaced width (the Gutenberg shelf titles' +5.17 was
// exactly -0.02em x 21.6px x 12 chars unapplied, section 267; the
// rust-lang section headings carry letter-spacing: 1px at 36px
// and measured 7-11% narrow). The semantics are Chrome 158's, measured on the
// fx-spacing fixture trio before the fix: letter-spacing is added
// after EVERY shaped cluster, the last one included, spaces
// included; word-spacing is added to each word separator's advance
// (U+0020 and, in Chrome, U+00A0); percentages of both resolve
// against the FONT SIZE (word-spacing:100% added exactly 1.00 x
// font-size per separator, not the space advance); ligatures are
// not formed under letter-spacing; a combining sequence takes one
// spacing per grapheme cluster. The cascade now inherits both
// properties; FaceOf parses them into the face's fixed and
// font-size-relative parts (FontFace.ParseSpacing, calc()s
// decomposed by probing); the host measurer applies them inside
// the HarfBuzz shaping (ligatures off when letter-spacing is set),
// and fragments carry the used values so the painter and the
// selection geometry shape the same spaced runs.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var spacingPage = """
        <html><head><style>
        body { margin: 0; font-family: Arial; }
        .ib { display: inline-block; white-space: nowrap; }
        .row { display: block; }
        </style></head><body>
        <div class="row"><span class="ib" id="a1" style="font-size:20px">ABCDEFGH</span></div>
        <div class="row"><span class="ib" id="a2" style="font-size:20px; letter-spacing:10px">ABCDEFGH</span></div>
        <div class="row"><span class="ib" id="a3" style="font-size:20px; letter-spacing:-2px">ABCDEFGH</span></div>
        <div class="row"><span class="ib" id="a4" style="font-size:20px; letter-spacing:0.5em">ABCDEFGH</span></div>
        <div class="row"><span class="ib" id="b1" style="font-size:20px; word-spacing:10px">one two three</span></div>
        <div class="row"><span class="ib" id="b2" style="font-size:20px; letter-spacing:10px">one two three</span></div>
        <div class="row"><span class="ib" id="b3" style="font-size:20px; word-spacing:10px">one&nbsp;two three</span></div>
        <div class="row"><span class="ib" id="c1" style="font-family:'Times New Roman'; font-size:40px; letter-spacing:10px">fi</span></div>
        <div class="row"><span class="ib" id="c0" style="font-family:'Times New Roman'; font-size:40px">fi</span></div>
        <div id="d1" style="width:120px; font-size:20px; letter-spacing:6px">AAAA BBBB CCCC</div>
        <div id="d0" style="width:120px; font-size:20px">AAAA BBBB CCCC</div>
        <div id="e1" style="width:400px; text-align:center"><span class="ib" id="e1s" style="font-size:20px; letter-spacing:10px">ABCD</span></div>
        <div class="row"><span class="ib" id="f1" style="font-size:20px; word-spacing:0.5em">one two three</span></div>
        <div class="row"><span class="ib" id="g1" style="font-size:20px; word-spacing:100%">one two three</span></div>
        <div class="row"><span class="ib" id="g2" style="font-size:20px; letter-spacing:10%">ABCDEFGH</span></div>
        <div class="row"><span class="ib" id="g4" style="font-size:20px; letter-spacing:10px">e&#x301;xy</span></div>
        <div class="row" style="letter-spacing:10px"><span class="ib" id="inh" style="font-size:20px">ABCD</span></div>
        <div class="row" style="letter-spacing:10px"><span class="ib" id="rst" style="font-size:20px; letter-spacing:normal">ABCD</span></div>
        <div class="row"><span class="ib" id="clc" style="font-size:20px; letter-spacing:calc(2px + 0.1em)">ABCD</span></div>
        <div class="row"><span class="ib" id="wrd" style="font-size:20px; word-spacing:calc(4px + 0.1em)">one two three</span></div>
        <div class="row" style="word-spacing:9px"><span class="ib" id="winh" style="font-size:20px">one two three</span></div>
        </body></html>
        """;
    var spacingFetch = new StorageFetcher();
    using var spacingView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), spacingFetch), spacingFetch, networkGrant);
    await spacingView.LoadBytesAsync(Encoding.UTF8.GetBytes(spacingPage));
    spacingView.Relayout(800, 600);
    (double W, double H, double X) SpBox(string id)
    {
        var node = spacingView.Document!.Descendants(spacingView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = spacingView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        return (box.Width, box.Height, box.X);
    }
    bool SpNear(double actual, double expected) => Math.Abs(actual - expected) <= 0.75;
    Check(SpNear(SpBox("a1").W, 111.12), "276: the unspaced control measures at Chrome's 111.12 (the font environment both engines share)");
    Check(SpNear(SpBox("a2").W, 191.12), "276: letter-spacing adds after every character including the last (8 x 10px over the control)");
    Check(SpNear(SpBox("a3").W, 95.12), "276: negative letter-spacing subtracts per character");
    Check(SpNear(SpBox("a4").W, 191.12), "276: letter-spacing in em resolves against the element's font size");
    Check(SpNear(SpBox("g2").W, 127.12), "276: letter-spacing percentages resolve against the font size (10% of 20px per character)");
    Check(SpNear(SpBox("b2").W, 251.20), "276: letter-spacing applies after spaces too (13 characters incl. 2 spaces)");
    Check(SpNear(SpBox("b1").W, 141.20), "276: word-spacing adds to each U+0020 separator's advance");
    Check(SpNear(SpBox("b3").W, 141.20), "276: word-spacing also applies at U+00A0 (Chrome's separator set)");
    Check(SpNear(SpBox("f1").W, 141.20), "276: word-spacing in em resolves against the font size");
    Check(SpNear(SpBox("g1").W, 161.20), "276: word-spacing percentages resolve against the font size, not the space advance (100% = 20px per separator)");
    Check(SpNear(SpBox("c1").W, 44.44) && SpNear(SpBox("c0").W, 24.44), "276: letter-spacing breaks the fi ligature (unligatured sum + 2 spacings, against the ligature's own 24.44)");
    Check(SpNear(SpBox("g4").W, 61.12), "276: a combining sequence takes one spacing per grapheme cluster (3 clusters, not 4 code units)");
    Check(SpNear(SpBox("d1").H, 69) && SpNear(SpBox("d0").H, 46), "276: spaced words wrap by their spaced widths (3 lines against the control's 2)");
    Check(SpNear(SpBox("e1s").W, 95.58) && SpNear(SpBox("e1s").X, 152.20), "276: the trailing spacing counts in the box and in centering ((400 - 95.58) / 2)");
    Check(SpNear(SpBox("inh").W, 95.58), "276: letter-spacing inherits into descendants");
    Check(SpNear(SpBox("rst").W, 55.58), "276: letter-spacing: normal resets an inherited value");
    Check(SpNear(SpBox("clc").W, 71.58), "276: a calc() letter-spacing decomposes into its fixed and font-relative parts (2px + 0.1em = 4px per character)");
    Check(SpNear(SpBox("wrd").W, 133.20), "276: a calc() word-spacing likewise (4px + 0.1em = 6px per separator)");
    Check(SpNear(SpBox("winh").W, 139.20), "276: word-spacing inherits into descendants");
    using var spacingSurface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 600));
    spacingView.Paint(spacingSurface.Canvas, 800);
    spacingSurface.Canvas.Flush();
    using var spacingSnapshot = spacingSurface.Snapshot();
    using var spacingBitmap = SkiaSharp.SKBitmap.FromImage(spacingSnapshot);
    (int Min, int Max) SpInk(string id)
    {
        var node = spacingView.Document!.Descendants(spacingView.Document.DocumentNode).First(n => n.GetAttribute("id") == id);
        var box = spacingView.Layout!.Fragments.First(f => f.SourceNodeId == node.Id && f.Text is null).BorderBox;
        int min = int.MaxValue, max = int.MinValue;
        for (int y = (int)box.Y + 2; y < (int)(box.Y + box.Height) - 2; y++)
            for (int x = 0; x < 500; x++)
            {
                var px = spacingBitmap.GetPixel(x, y);
                if (px.Red < 110 && px.Green < 110 && px.Blue < 110) { if (x < min) min = x; if (x > max) max = x; }
            }
        return (min, max);
    }
    var inkA1 = SpInk("a1");
    var inkA2 = SpInk("a2");
    Check(inkA1.Max - inkA1.Min <= 115 && inkA2.Max - inkA2.Min >= 170,
        "276: spaced text paints spread to its measured width (ink spans: control <= 115, letter-spaced >= 170), not bunched at the run start");
    // Unicode-range subset selection (same section, second
    // mechanism): a family registered as several @font-face rules
    // with disjoint unicode-ranges must serve each text from the
    // face whose range covers it. Before this fix the resolver
    // registry keyed a registration by family/weight/style alone,
    // so the CYRILLIC-range registration below REPLACED the Latin
    // one and Latin text shaped through the Times face -- on
    // rust-lang, whose seven Fira subsets are separate files with
    // disjoint glyph coverage, Latin headings shaped through the
    // last-registered (vietnamese) subset and its missing-glyph
    // platform fallback, measuring 2-6% narrow at exact heights.
    // The registry now keys registrations by range as well, and
    // resolution prefers the covering face for the text's first
    // strong character.
    if (File.Exists(@"C:\Windows\Fonts\times.ttf"))
    {
        var subsetFetch = new Subset276Fetcher(@"C:\Windows\Fonts\arial.ttf", @"C:\Windows\Fonts\times.ttf");
        using var subsetView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), subsetFetch), subsetFetch, networkGrant);
        await subsetView.NavigateAsync(new Uri("https://subset276.test/"));
        for (int i = 0; i < 200; i++)
        {
            subsetView.PumpScriptTasks();
            if (subsetView.Evaluate("window.__readyFired") is bool ready276 && ready276) break;
            await Task.Delay(25);
        }
        subsetView.Relayout(800, 600);
        double SubW(string id)
        {
            var el = subsetView.Document!.Descendants(subsetView.Document.DocumentNode).First(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == id);
            var textId = el.Children.First(c => c.Kind == BrowserNodeKind.Text).Id;
            return subsetView.Layout!.Fragments.First(f => f.SourceNodeId == textId).BorderBox.Width;
        }
        Check(Math.Abs(SubW("lat") - SubW("ari")) <= 0.75,
            $"276: Latin text selects the Latin-range face (subset {SubW("lat"):F2} vs Arial {SubW("ari"):F2})");
        Check(Math.Abs(SubW("cyr") - SubW("tnrC")) <= 0.75,
            $"276: Cyrillic text selects the Cyrillic-range face (subset {SubW("cyr"):F2} vs Times {SubW("tnrC"):F2})");
        Check(Math.Abs(SubW("lat") - SubW("tnrL")) > 2,
            $"276: the Latin paragraph is not shaped by the Cyrillic-range face (subset {SubW("lat"):F2} vs Times Latin {SubW("tnrL"):F2})");
        var ranges276 = FontResolver.ParseUnicodeRanges("U+0000-00FF, U+0131");
        var wild276 = FontResolver.ParseUnicodeRanges("U+4??");
        Check(ranges276.Any(r => 0x131 >= r.Lo && 0x131 <= r.Hi) && !ranges276.Any(r => 0x400 >= r.Lo && 0x400 <= r.Hi)
            && wild276.Any(r => 0x4FF >= r.Lo && 0x4FF <= r.Hi) && !wild276.Any(r => 0x500 >= r.Lo && 0x500 <= r.Hi)
            && FontResolver.ParseUnicodeRanges(null).Any(r => 0x10FFFF >= r.Lo && 0x10FFFF <= r.Hi),
            "276: unicode-range parsing (list, single, wildcard U+4??, null = full range)");
    }
    Console.WriteLine("Browser letter/word spacing checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - spacing checks not run");
    }

    // Section 284: headerless on main (text-cache block from the entry preamble).
    internal static Task Section284()
    {
    static bool SameBits(TextMeasure a, TextMeasure b) =>
        BitConverter.DoubleToInt64Bits(a.Size.Width) == BitConverter.DoubleToInt64Bits(b.Size.Width)
        && BitConverter.DoubleToInt64Bits(a.Size.Height) == BitConverter.DoubleToInt64Bits(b.Size.Height)
        && BitConverter.DoubleToInt64Bits(a.Baseline) == BitConverter.DoubleToInt64Bits(b.Baseline)
        && BitConverter.DoubleToInt64Bits(a.ContentHeight) == BitConverter.DoubleToInt64Bits(b.ContentHeight);
    using var memo = new HarfBuzzTextMeasurer(true, 16);
    using var plain = new HarfBuzzTextMeasurer(false);
    var face = new FontFace("Arial");
    var first = memo.Measure("repeat text", 16, face);
    var second = memo.Measure("repeat text", 16, face);
    Check(SameBits(first, second) && SameBits(first, plain.Measure("repeat text", 16, face))
        && memo.CacheStatistics.Computations == 1 && memo.CacheStatistics.Hits == 1,
        "284: text cache: repeat is bit-identical and shapes only once");
    var before = memo.CacheStatistics.Computations;
    memo.Measure("repeat text", 17, face);
    memo.Measure("repeat text", 16, face with { LetterSpacingPx = 1 });
    memo.Measure("repeat text", 16, face with { WordSpacingPx = 1 });
    memo.Measure("repeat text", 16, new FontFace("Times New Roman"));
    Check(memo.CacheStatistics.Computations == before + 4,
        "284: text cache: size, letter spacing, word spacing and face cause misses");
    Check(SameBits(memo.Measure("repeat text", 16, face with { LetterSpacingPx = 1 }), plain.Measure("repeat text", 16, face with { LetterSpacingPx = 1 }))
        && SameBits(memo.Measure("repeat text", 16, face with { WordSpacingPx = 1 }), plain.Measure("repeat text", 16, face with { WordSpacingPx = 1 })),
        "284: text cache: spaced measurements match uncached bits");
    var ordA = memo.Measure("width width order", 16, face);
    var ordB = memo.Measure("width width order", 16, face with { LetterSpacingPx = 2 });
    var ordComputations = memo.CacheStatistics.Computations;
    var ordA2 = memo.Measure("width width order", 16, face);
    Check(SameBits(ordA2, ordA) && SameBits(ordA2, plain.Measure("width width order", 16, face)) && !SameBits(ordA2, ordB)
        && memo.CacheStatistics.Computations == ordComputations,
        "284: text cache: letter-spacing A/B/A reversal serves the cached A bit-identically");
    var ordB2 = memo.Measure("width width order", 16, face with { LetterSpacingPx = 2 });
    Check(SameBits(ordB2, ordB) && SameBits(ordB2, plain.Measure("width width order", 16, face with { LetterSpacingPx = 2 })),
        "284: text cache: letter-spacing B/A/B reversal serves the cached B bit-identically");
    var ordBig = memo.Measure("width width order", 22, face);
    var ordSmall2 = memo.Measure("width width order", 16, face);
    Check(SameBits(ordSmall2, ordA) && !SameBits(ordSmall2, ordBig) && SameBits(ordBig, plain.Measure("width width order", 22, face)),
        "284: text cache: size A/B/A reversal cannot serve a stale width");
    var ordTimes = memo.Measure("width width order", 16, new FontFace("Times New Roman"));
    var ordArial2 = memo.Measure("width width order", 16, face);
    Check(SameBits(ordArial2, ordA) && !SameBits(ordArial2, ordTimes) && SameBits(ordTimes, plain.Measure("width width order", 16, new FontFace("Times New Roman"))),
        "284: text cache: face A/B/A reversal cannot serve a stale width");
    var ordW = memo.Measure("width width order", 16, face with { WordSpacingPx = 3 });
    var ordA3 = memo.Measure("width width order", 16, face);
    Check(SameBits(ordA3, ordA) && !SameBits(ordA3, ordW) && SameBits(ordW, plain.Measure("width width order", 16, face with { WordSpacingPx = 3 })),
        "284: text cache: word-spacing A/B/A reversal cannot serve a stale width");
    var owner = new object();
    var arial = SkiaSharp.SKTypeface.FromFamilyName("Arial")!;
    var times = SkiaSharp.SKTypeface.FromFamilyName("Times New Roman")!;
    var webFace = new FontFace("NctCacheFixtureFont");
    try
    {
        FontResolver.RegisterWebFont(owner, webFace.Family!, 400, 400, "normal", arial);
        var old = memo.Measure("width width", 24, webFace);
        memo.Measure("width width", 24, webFace);
        var count = memo.CacheStatistics.Computations;
        FontResolver.RegisterWebFont(owner, webFace.Family!, 400, 400, "normal", times);
        var changed = memo.Measure("width width", 24, webFace);
        Check(memo.CacheStatistics.Computations == count + 1 && SameBits(changed, plain.Measure("width width", 24, webFace))
            && BitConverter.DoubleToInt64Bits(old.Size.Width) != BitConverter.DoubleToInt64Bits(changed.Size.Width),
            "284: text cache: font registration invalidates and uses newly resolved typeface");
    }
    finally { FontResolver.UnregisterWebFonts(owner); arial.Dispose(); }
    using var small = new HarfBuzzTextMeasurer(true, 2);
    small.Measure("one", 16, face); small.Measure("two", 16, face); small.Measure("three", 16, face);
    var stats = small.CacheStatistics;
    Check(stats.Count == 2 && stats.Evictions == 1, "284: text cache: forced overflow evicts at the fixed bound");
    small.Measure("one", 16, face);
    Check(small.CacheStatistics.Computations == 4, "284: text cache: least recently used entry is recomputed");
    var nonAscii = memo.Measure("hello ??", 16, face);
    Check(SameBits(nonAscii, plain.Measure("hello ??", 16, face)),
        "284: text cache: mixed-script excluded path remains bit-identical");

    var doc = new BrowserDocument();
    var html = doc.CreateElement("html"); doc.Insert(doc.DocumentNode, html);
    var body = doc.CreateElement("body"); doc.Insert(html, body);
    for (int i = 0; i < 120; i++)
    {
        var div = doc.CreateElement("div"); doc.Insert(body, div);
        doc.Insert(div, doc.CreateText("repeat words repeat words with spaced text"));
    }
    var (styles, pseudos) = Cascade.ComputeWithPseudos(doc, [CssStylesheet.CreateUserAgent()], new CssMediaContext(600, 768));
    var boxes = BoxGeneration.Generate(doc, styles, null, null, pseudos);
    using var on = new HarfBuzzTextMeasurer(true);
    using var off = new HarfBuzzTextMeasurer(false);
    var cachedLayout = DocumentLayout.Layout(boxes, styles, 600, 768, on);
    var originalLayout = DocumentLayout.Layout(boxes, styles, 600, 768, off);
    Check(cachedLayout.Fragments.SequenceEqual(originalLayout.Fragments)
        && BitConverter.DoubleToInt64Bits(cachedLayout.ContentHeight) == BitConverter.DoubleToInt64Bits(originalLayout.ContentHeight)
        && on.CacheStatistics.Hits > 0,
        "284: text cache: measurement-heavy layout matches uncached fragments and height");
        return Task.CompletedTask;
    }

    internal static async Task Section322c()
    {
// ---- 310. Line-box text through the GPU surface (G1 text requirement):
// a text-only fixture paints through Ganesh with identical advances:
// the GPU readback matches the CPU rung within the recorded band and
// the line boxes land on the same rows.
if (LexborHtmlParser.IsAvailable)
{
    var textPage = """
        <html><head><style>
        body { margin: 0; background-color: rgb(255,255,255); }
        div { font-size: 16px; color: rgb(30,30,30); line-height: 24px; }
        </style></head><body>
        <div>The quick brown fox jumps over the lazy dog 0123456789</div>
        <div>Pack my box with five dozen liquor jugs</div>
        </body></html>
        """;
    var textFetch = new StorageFetcher();
    using var textView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), textFetch), textFetch, networkGrant);
    await textView.LoadBytesAsync(Encoding.UTF8.GetBytes(textPage));
    textView.Relayout(800, 600);
    using var textCpu = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 200));
    textView.Paint(textCpu.Canvas, 800);
    textCpu.Canvas.Flush();
    using var textCpuBmp = SkiaSharp.SKBitmap.FromImage(textCpu.Snapshot());
    using var textGl = new Nct.Browser.Rendering.AngleGlBridge();
    if (!Nct.Browser.Rendering.GpuSurface.TryCreate(800, 200, textGl, out var textGpu, out var textGpuError) || textGpu is null)
    {
        Check(false, "322: GPU surface creates for the text pin (" + textGpuError + ")");
        return;
    }
    using (textGpu)
    {
        textView.Paint(textGpu, 800);
        using var textGpuBmp = textGpu.Readback();
        Check(textGpuBmp is not null && textGpuBmp.Width == 800 && textGpuBmp.Height == 200,
            "322: text fixture reads back from the GPU rung at full size");
        if (textGpuBmp is null) return;
        int FirstInkRow(SkiaSharp.SKBitmap bmp)
        {
            for (var y = 0; y < 200; y++)
                for (var x = 0; x < 800; x += 4)
                {
                    var px = bmp.GetPixel(x, y);
                    if (px.Red < 128 || px.Green < 128 || px.Blue < 128) return y;
                }
            return -1;
        }
        var cpuRow = FirstInkRow(textCpuBmp);
        var gpuRow = FirstInkRow(textGpuBmp);
        Check(cpuRow >= 0 && gpuRow >= 0 && Math.Abs(cpuRow - gpuRow) <= 2,
            $"322: first text row lands identically on both rungs (form {textGpu.Kind}, cpu {cpuRow}, gpu {gpuRow})");
    }
    Console.WriteLine("Browser GPU text checks passed");
}
else Console.WriteLine("skip: lexbor unavailable - GPU text checks not run");
    }
}

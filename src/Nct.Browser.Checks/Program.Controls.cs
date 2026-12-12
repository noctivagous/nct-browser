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

/// <summary>A checked fetcher held at a gate: records request URLs
/// and answers a one-line landing page once released.</summary>
sealed class GatedSubmitFetcher : PageFetcher
{
    private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public List<string> Requests { get; } = [];
    public void Release() => gate.TrySetResult();

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        Requests.Add(uri.OriginalString);
        await gate.Task;
        return new(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed"));
    }

    public override async Task<FetchedPage> FetchCheckedAsync(Uri uri, string method, byte[]? body, string? contentType, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        check(uri);
        Requests.Add(uri.OriginalString);
        await gate.Task;
        return new(uri, 200, "text/plain", "utf-8", Encoding.UTF8.GetBytes("text:landed"));
    }
}

sealed class Btn255Fetcher : PageFetcher
{
    private const string Html = """
<!DOCTYPE html><html><head><meta charset="utf-8"><style>
body { margin: 0; font-family: Arial; }
.gov { font-family: Arial; font-size: 19px; line-height: 1; padding: 8px 10px 7px; border: 2px solid transparent; box-sizing: border-box; }
.fix { font-size: 16px; width: 100px; height: 50px; }
</style></head><body>
<div><button id="u1">Save</button></div>
<div><input type="submit" id="u2" value="Submit"></div>
<div><button id="g1" class="gov">Accept additional cookies</button></div>
<div><button id="e1"></button></div>
<div><button id="e2" class="gov"></button></div>
<div><button id="e3" style="padding: 0; border: 0;"></button></div>
<div><button id="h1" class="fix" style="box-sizing: content-box;">S</button></div>
<div><button id="h2" class="fix">S</button></div>
</body></html>
""";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

sealed class ControlMetrics261Fetcher : PageFetcher
{
    private const string Std = "<!doctype html><html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; } textarea { font-family: monospace; } .sd * { box-sizing: border-box; } .sd input { font-size: 14px; line-height: 1.5; padding: 5px; border-width: 1px; border-style: solid; width: 120px; }</style></head><body><div><input type=\"text\" id=\"ca\"></div><div><input type=\"text\" id=\"cb\" style=\"font-size:13px\"></div><div><input type=\"text\" id=\"cc\" style=\"font-size:13px\" size=\"40\"></div><div><input type=\"text\" id=\"cd\" style=\"font-size:13px; font-family:monospace\"></div><div><input type=\"text\" id=\"ce\" style=\"height:30px\"></div><div><input type=\"text\" id=\"cf\" style=\"width:100px\"></div><div><input type=\"text\" id=\"cg\" style=\"height:24px; padding:9px\"></div><div><input type=\"text\" id=\"ch\" style=\"line-height:30px\"></div><div style=\"line-height:2\"><input type=\"text\" id=\"ci\"></div><div style=\"line-height:2\"><button id=\"cj\">Go</button></div><div><button id=\"ck\" style=\"line-height:1.5\">Go</button></div><div><textarea id=\"cl\" rows=\"2\" style=\"line-height:2\"></textarea></div><div><input type=\"file\" id=\"cm\" style=\"line-height:2\"></div><div><input type=\"date\" id=\"cn\" style=\"line-height:2\"></div><div><button id=\"co\"></button></div><div><input type=\"submit\" id=\"cp\" style=\"line-height:2\" value=\"Send\"></div><div><select id=\"cq\"><option>One</option></select></div><div><select id=\"cr\" style=\"line-height:2\"><option>One</option></select></div><div><textarea id=\"cs\" style=\"font-size:12px\"></textarea></div><div><textarea id=\"ct\" style=\"font-size:14px\"></textarea></div><div><textarea id=\"cu\" style=\"font-size:18px\"></textarea></div><div><textarea id=\"cv\" style=\"font-size:14px\" cols=\"10\"></textarea></div><div><textarea id=\"cw\" style=\"font-size:14px\" cols=\"40\"></textarea></div><div><button id=\"cx\" style=\"padding:0\">Go</button></div><div><button id=\"cy\" style=\"border-width:0px\">Go</button></div><div class=\"sd\"><form><input type=\"text\" id=\"cz\"></form></div></body></html>";
    private const string Quirks = "<html><head><style>body { margin: 0; font-family: Arial; font-size: 16px; line-height: 20px; }</style></head><body><div><input type=\"text\" id=\"qa\" style=\"width:150px\"></div><div><input type=\"text\" id=\"qb\" style=\"height:30px\"></div><div><textarea id=\"qc\" style=\"height:60px\"></textarea></div><div><input type=\"text\" id=\"qd\" style=\"width:150px; box-sizing:content-box\"></div><div><input type=\"text\" id=\"qe\" style=\"width:150px; box-sizing:border-box\"></div><div><input type=\"text\" id=\"qf\"></div></body></html>";
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8",
            Encoding.UTF8.GetBytes(uri.AbsolutePath == "/quirks" ? Quirks : Std)));
}

internal partial class Program
{

    // ---- 9. Form controls: the host contract end to end. A text input and
    internal static async Task Section009()
    {
// ---- 9. Form controls: the host contract end to end. A text input and
// a button: initial state from the document, focus by click and by
// script, editing through the host key path, values visible to script
// through element.value, activation as the button's click event.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var cView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await cView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "input:hello\nbutton:Save\nscript:document.querySelector('button').addEventListener('click', () => { document.querySelector('p').textContent = 'saved ' + document.querySelector('input').value; });\ntext:waiting"));
    await cView.RunScriptsAsync();
    cView.Relayout(400, 300);
    var cControls = cView.GetControls();
    Check(cControls.Count == 2, "controls: the page reports its two controls (n=" + cControls.Count + ")");
    var cInput = cControls.Single(c => c.Kind == "TextInput");
    var cButton = cControls.Single(c => c.Kind == "Button");
    Check(cInput.Value == "hello" && cButton.Name == "Save", "controls: initial value and button label come from the document");
    Check(cInput.Box is { Width: > 50 } && cButton.Box is { Width: > 24 }, "controls: both controls have measured boxes");
    var cInBox = cInput.Box!.Value;
    var qBaseGd1 = cView.QueuedInputsProcessed + cView.QueuedInputsDiscarded;
    cView.DispatchClick(cInBox.X + cInBox.Width / 2, cInBox.Y + cInBox.Height / 2);
    await InputSettled(cView, qBaseGd1);
    Check(cView.FocusedControlId == cInput.NodeId, "controls: clicking the input focuses it");
    Check(cView.Evaluate("document.activeElement === document.querySelector('input')") as bool? == true, "controls: document.activeElement follows the host focus");
    Check(cView.InsertText("!"), "controls: insert text at the caret");
    Check(cView.Evaluate("document.querySelector('input').value") as string == "hello!", "controls: script reads the edited value through element.value");
    Check(cView.SendKey("Backspace"), "controls: backspace edits");
    Check(cView.GetControls().Single(c => c.Kind == "TextInput").Value == "hello", "controls: the edit landed in the control state");
    cView.Evaluate("document.querySelector('input').value = 'abc'; document.querySelector('button').focus();");
    Check(cView.GetControls().Single(c => c.Kind == "TextInput").Value == "abc", "controls: script writes element.value into the state");
    Check(cView.FocusedControlId == cButton.NodeId, "controls: element.focus() moves the host focus");
    var cBtnBox = cButton.Box!.Value;
    var qBaseGd2 = cView.QueuedInputsProcessed + cView.QueuedInputsDiscarded;
    cView.DispatchClick(cBtnBox.X + cBtnBox.Width / 2, cBtnBox.Y + cBtnBox.Height / 2);
    await InputSettled(cView, qBaseGd2);
    Check(cView.Evaluate("document.querySelector('p').textContent") as string == "saved abc", "controls: button activation dispatches the click with the live value");
    Console.WriteLine("Browser control checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - control checks not run");
    }

    // ---- 11. More control families on the same host: checkbox, radio
    internal static async Task Section011()
    {
// ---- 11. More control families on the same host: checkbox, radio
// (with group semantics), textarea, select. Same contract as section
// 9: classification and metrics through the provider, state in the
// page context, painting from the state, script facets through the
// bridge, activation as events.
if (JavaScriptCoreEngine.IsAvailable)
{
    using var fView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await fView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "checkbox:0\nradio:grp:1\nradio:grp:0\ntextarea:note\nselect:1:Red,Green,Blue\n" +
        "script:document.querySelector('select').addEventListener('change', () => { document.querySelector('p').textContent = 'changed ' + document.querySelector('select').value; });\ntext:waiting"));
    await fView.RunScriptsAsync();
    fView.Relayout(400, 300);
    var fControls = fView.GetControls();
    Check(fControls.Count == 5, "families: the page reports five controls (n=" + fControls.Count + ")");
    var fCheck = fControls.Single(c => c.Kind == "Checkbox");
    var fRadios = fControls.Where(c => c.Kind == "Radio").ToArray();
    var fArea = fControls.Single(c => c.Kind == "TextArea");
    var fSelect = fControls.Single(c => c.Kind == "Select");
    Check(fCheck.Role == "checkbox" && fRadios[0].Role == "radio" && fArea.Role == "textbox" && fSelect.Role == "combobox", "families: roles map per kind");
    Check(fCheck.Checked == false && fRadios[0].Checked == true && fRadios[1].Checked == false, "families: initial checked states come from the document");
    Check(fArea.Value == "note", "families: a textarea's initial value is its text content");
    Check(fSelect.SelectedIndex == 1 && fSelect.Value == "Green", "families: a select starts on its selected option");
    Check(fCheck.Box is { Width: 13 } && fArea.Box is { Width: > 50 } && fSelect.Box is { Width: > 24 }, "families: host metrics size every family's box");
    async Task Click(ControlInfo c) { var b = c.Box!.Value; var qBase11 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded; fView.DispatchClick(b.X + b.Width / 2, b.Y + b.Height / 2); await InputSettled(fView, qBase11); }
    await Click(fCheck);
    Check(fView.GetControls().Single(c => c.Kind == "Checkbox").Checked == true, "families: clicking a checkbox toggles it");
    Check(fView.Evaluate("document.querySelectorAll('input')[0].checked") as bool? == true, "families: script reads the toggled state through .checked");
    await Click(fRadios[1]);
    var fRadiosAfter = fView.GetControls().Where(c => c.Kind == "Radio").ToArray();
    Check(fRadiosAfter[1].Checked == true && fRadiosAfter[0].Checked == false, "families: checking a radio unchecks its group");
    fView.Evaluate("document.querySelectorAll('input')[0].checked = false;");
    Check(fView.GetControls().Single(c => c.Kind == "Checkbox").Checked == false, "families: script writes .checked into the state");
    await Click(fArea);
    Check(fView.InsertText("!"), "families: the textarea takes inserted text");
    Check(fView.SendKey("Enter"), "families: Enter inserts a newline in a textarea");
    Check(fView.Evaluate("document.querySelector('textarea').value") as string == "note!\n", "families: the textarea value carries the edit and the newline");
    await Click(fSelect);
    Check(fView.GetPopup() is { Kind: "Select", Highlight: 1 }, "families: clicking a select opens its drop-down on the current option");
    Check(fView.SendKey("ArrowDown") && fView.GetPopup()?.Highlight == 2, "families: ArrowDown moves the popup highlight");
    Check(fView.SendKey("Enter"), "families: Enter chooses the highlighted option");
    var fSelectAfter = fView.GetControls().Single(c => c.Kind == "Select");
    Check(fSelectAfter.SelectedIndex == 2 && fSelectAfter.Value == "Blue", "families: choosing in the popup sets the selection");
    Check(fView.GetPopup() is null, "families: choosing closed the popup");
    Check(fView.Evaluate("document.querySelector('p').textContent") as string == "changed Blue", "families: the change event fires with the new value");
    Check(fView.SendKey("ArrowUp"), "families: ArrowUp moves the selection");
    Check(fView.GetControls().Single(c => c.Kind == "Select").SelectedIndex == 1, "families: the arrow-key selection landed");
    fView.Evaluate("document.querySelector('select').value = 'Red';");
    Check(fView.GetControls().Single(c => c.Kind == "Select").SelectedIndex == 0, "families: setting .value selects the matching option");
    fView.Evaluate("document.querySelector('select').selectedIndex = 2;");
    Check(fView.Evaluate("document.querySelector('select').value") as string == "Blue", "families: setting .selectedIndex moves the value");
    Console.WriteLine("Browser control-family checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - control-family checks not run");
    }

    // ---- 12. Form submission and constraint validation ------------------
    internal static async Task Section012()
    {
// ---- 12. Form submission and constraint validation ------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    // GET submission: the successful-control data set, in order.
    var gFetch = new RecordingFetcher();
    using var gView = new BrowserPageView(new BrowserSession(new FakeParser(), gFetch), gFetch, networkGrant);
    await gView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/search\nninput:q:hello world\nncheck:flag:1\nnsubmit:go:Search\nendform\ntext:idle"));
    gView.Relayout(400, 300);
    var gSubmit = gView.GetControls().Single(c => c.Kind == "Button");
    var gBox = gSubmit.Box!.Value;
    var qBaseGd3 = gView.QueuedInputsProcessed + gView.QueuedInputsDiscarded;
    gView.DispatchClick(gBox.X + gBox.Width / 2, gBox.Y + gBox.Height / 2);
    await InputSettled(gView, qBaseGd3);
    Check(gView.LastSubmissionTask is not null, "submit: clicking a submit button starts a submission");
    await gView.LastSubmissionTask!;
    Check(gFetch.Requests.Count == 1 && gFetch.Requests[0].Url == "https://example.test:443/search?q=hello+world&flag=on&go=Search",
        "submit: the GET data set is the successful controls in order (" + (gFetch.Requests.Count > 0 ? gFetch.Requests[0].Url : "no request") + ")");
    Check(gView.CurrentUri?.OriginalString == "https://example.test:443/search?q=hello+world&flag=on&go=Search", "submit: the view navigated to the mutated action URL");

    // Validation gates submission.
    var vFetch = new RecordingFetcher();
    using var vView = new BrowserPageView(new BrowserSession(new FakeParser(), vFetch), vFetch, networkGrant);
    await vView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/join\nnreq:email\nnsubmit:go:Join\nscript:document.querySelector('input').addEventListener('invalid', () => { document.querySelector('p').textContent = 'invalid fired'; });\nendform\ntext:waiting"));
    await vView.RunScriptsAsync();
    vView.Relayout(400, 300);
    Check(vView.Evaluate("document.querySelector('form').checkValidity()") as bool? == false, "validation: an empty required field fails the form check");
    Check(vView.Evaluate("document.querySelector('input').validity.valueMissing") as bool? == true, "validation: validity.valueMissing is set");
    Check((vView.Evaluate("document.querySelector('input').validationMessage") as string)?.Length > 0, "validation: a message is provided");
    var vSubmit = vView.GetControls().Single(c => c.Kind == "Button");
    var vBox = vSubmit.Box!.Value;
    var qBaseGd4 = vView.QueuedInputsProcessed + vView.QueuedInputsDiscarded;
    vView.DispatchClick(vBox.X + vBox.Width / 2, vBox.Y + vBox.Height / 2);
    await InputSettled(vView, qBaseGd4);
    Check(vView.LastSubmissionTask is null && vFetch.Requests.Count == 0, "validation: an invalid form does not submit");
    Check(vView.Evaluate("document.querySelector('p').textContent") as string == "invalid fired", "validation: the invalid event fired");
    Check(vView.FocusedControlId == vView.GetControls().Single(c => c.Kind == "TextInput").NodeId, "validation: focus moved to the first invalid control");
    vView.Evaluate("document.querySelector('input').value = 'ada';");
    Check(vView.Evaluate("document.querySelector('form').checkValidity()") as bool? == true, "validation: filling the field passes");
    vView.Evaluate("document.querySelector('input').setCustomValidity('no good');");
    Check(vView.Evaluate("document.querySelector('input').validity.customError") as bool? == true, "validation: setCustomValidity sets customError");
    vView.Evaluate("document.querySelector('input').setCustomValidity('');");
    Check(vView.Evaluate("document.querySelector('input').validity.valid") as bool? == true, "validation: clearing the custom message restores validity");

    // Type mismatch for a typed input.
    using var eView = new BrowserPageView(new BrowserSession(new FakeParser(), new RecordingFetcher()), pageCapabilities: networkGrant);
    await eView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/x\nnemail:addr:not-an-email\nnsubmit:go:Go\nendform\ntext:x"));
    eView.Relayout(400, 300);
    Check(eView.Evaluate("document.querySelector('input').validity.typeMismatch") as bool? == true, "validation: a malformed email is a type mismatch");
    eView.Evaluate("document.querySelector('input').value = 'a@b.co';");
    Check(eView.Evaluate("document.querySelector('input').validity.typeMismatch") as bool? == false, "validation: a well-formed email passes");

    // POST submission, with a cancelable submit event.
    var pFetch = new RecordingFetcher();
    using var pView = new BrowserPageView(new BrowserSession(new FakeParser(), pFetch), pFetch, networkGrant);
    await pView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formpost:https://example.test/save\nninput:a:1\nninput:b:two words\nnsubmit:s:Save\nscript:var armed = true; document.querySelector('form').addEventListener('submit', (e) => { if (armed) e.preventDefault(); });\nendform\ntext:x"));
    await pView.RunScriptsAsync();
    pView.Relayout(400, 300);
    var pSubmit = pView.GetControls().Single(c => c.Kind == "Button");
    var pBox = pSubmit.Box!.Value;
    var qBaseGd5 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    await InputSettled(pView, qBaseGd5);
    Check(pView.LastSubmissionTask is null && pFetch.Requests.Count == 0, "submit: a prevented submit event stops the submission");
    pView.Evaluate("armed = false;");
    var qBaseGd6 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    await InputSettled(pView, qBaseGd6);
    Check(pView.LastSubmissionTask is not null, "submit: an unprevented submit runs");
    await pView.LastSubmissionTask!;
    Check(pFetch.Requests.Count == 1 && pFetch.Requests[0].Method == "POST" && pFetch.Requests[0].Body == "a=1&b=two+words&s=Save",
        "submit: the POST body is the encoded data set (" + (pFetch.Requests.Count > 0 ? pFetch.Requests[0].Body : "no request") + ")");

    // Implicit submission: Enter in the form's only text control.
    var iFetch = new RecordingFetcher();
    using var iView = new BrowserPageView(new BrowserSession(new FakeParser(), iFetch), iFetch, networkGrant);
    await iView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/one\nninput:only:solo\nendform\ntext:x"));
    iView.Relayout(400, 300);
    var iInput = iView.GetControls().Single(c => c.Kind == "TextInput");
    var iBox = iInput.Box!.Value;
    var qBaseGd7 = iView.QueuedInputsProcessed + iView.QueuedInputsDiscarded;
    iView.DispatchClick(iBox.X + iBox.Width / 2, iBox.Y + iBox.Height / 2);
    await InputSettled(iView, qBaseGd7);
    Check(iView.SendKey("Enter"), "submit: Enter in a lone text control submits implicitly");
    await iView.LastSubmissionTask!;
    Check(iFetch.Requests.Count == 1 && iFetch.Requests[0].Url == "https://example.test:443/one?only=solo", "submit: the implicit submission carried the field");

    // Reset restores the document defaults.
    using var rView = new BrowserPageView(new BrowserSession(new FakeParser(), new RecordingFetcher()), pageCapabilities: networkGrant);
    await rView.LoadBytesAsync(Encoding.UTF8.GetBytes("form:https://example.test/r\nninput:name:default\nnreset:Reset\nendform\ntext:x"));
    rView.Relayout(400, 300);
    var rInput = rView.GetControls().Single(c => c.Kind == "TextInput");
    var rBox = rInput.Box!.Value;
    var qBaseGd8 = rView.QueuedInputsProcessed + rView.QueuedInputsDiscarded;
    rView.DispatchClick(rBox.X + rBox.Width / 2, rBox.Y + rBox.Height / 2);
    await InputSettled(rView, qBaseGd8);
    rView.InsertText("!");
    Check(rView.GetControls().Single(c => c.Kind == "TextInput").Value == "default!", "reset: the field was edited");
    var rReset = rView.GetControls().Single(c => c.Kind == "Button");
    var rResetBox = rReset.Box!.Value;
    var qBaseGd9 = rView.QueuedInputsProcessed + rView.QueuedInputsDiscarded;
    rView.DispatchClick(rResetBox.X + rResetBox.Width / 2, rResetBox.Y + rResetBox.Height / 2);
    await InputSettled(rView, qBaseGd9);
    Check(rView.GetControls().Single(c => c.Kind == "TextInput").Value == "default", "reset: the reset button restored the default value");
    Console.WriteLine("Browser form checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - form checks not run");
    }

    // ---- 13. The remaining input types and the popups --------------------
    internal static async Task Section013()
    {
// ---- 13. The remaining input types and the popups --------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var tView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await tView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "range:vol:0:10:3\ncolor:tint:#FF0000\nfile:upload\ndate:when:2026-12-01\ntext:x"));
    tView.Relayout(500, 300);
    var tControls = tView.GetControls();
    var tRange = tControls.Single(c => c.Kind == "Range");
    var tColor = tControls.Single(c => c.Kind == "Color");
    var tFile = tControls.Single(c => c.Kind == "File");
    var tDate = tControls.Single(c => c.Kind == "TextInput");
    Check(tRange.Role == "slider" && tRange.Value == "3", "types: a range starts at its value attribute");
    Check(tColor.Value == "#ff0000", "types: a color value is normalized to lowercase #rrggbb");
    Check(tDate.Value == "2026-12-01", "types: a date input is a text-editable control carrying its value");
    var tRangeBox = tRange.Box!.Value;
    var qBaseGd10 = tView.QueuedInputsProcessed + tView.QueuedInputsDiscarded;
    tView.DispatchClick(tRangeBox.X + tRangeBox.Width - 1, tRangeBox.Y + tRangeBox.Height / 2);
    await InputSettled(tView, qBaseGd10);
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "10", "types: clicking a range's right end sets it to max");
    Check(tView.SendKey("ArrowLeft"), "types: ArrowLeft steps a focused range down");
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "9", "types: the step landed");
    tView.Evaluate("document.querySelectorAll('input')[0].value = '999';");
    Check(tView.GetControls().Single(c => c.Kind == "Range").Value == "10", "types: a script-set range value is clamped");
    var tColorBox = tColor.Box!.Value;
    var qBaseGd11 = tView.QueuedInputsProcessed + tView.QueuedInputsDiscarded;
    tView.DispatchClick(tColorBox.X + tColorBox.Width / 2, tColorBox.Y + tColorBox.Height / 2);
    await InputSettled(tView, qBaseGd11);
    Check(tView.GetPopup() is { Kind: "Color", Highlight: 5 }, "types: clicking a color opens its palette on the current color");
    Check(tView.SendKey("ArrowDown") && tView.GetPopup()?.Highlight == 9, "types: the palette highlight moves by a row");
    Check(tView.SendKey("Enter"), "types: Enter chooses the palette color");
    Check(tView.GetControls().Single(c => c.Kind == "Color").Value == "#00ff00", "types: the chosen color landed");
    Check(tView.SetControlFile(tFile.NodeId, "notes.txt"), "types: a file can be chosen through the host");
    Check(tView.GetControls().Single(c => c.Kind == "File").Value == "C:\\fakepath\\notes.txt", "types: a file control reports the fakepath form");
    Check(tView.Evaluate("document.querySelectorAll('input')[2].value") as string == "C:\\fakepath\\notes.txt", "types: script reads the same fakepath value");

    // Hidden, range and file controls submit their values.
    var hFetch = new RecordingFetcher();
    using var hView = new BrowserPageView(new BrowserSession(new FakeParser(), hFetch), hFetch, networkGrant);
    await hView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/up\nhidden:token:s3cret\nrange:vol:0:10:4\nfile:upload\nnsubmit:go:Send\nendform\ntext:x"));
    hView.Relayout(500, 300);
    var hFile = hView.GetControls().Single(c => c.Kind == "File");
    hView.SetControlFile(hFile.NodeId, "notes.txt");
    var hSubmit = hView.GetControls().Single(c => c.Kind == "Button");
    var hBox = hSubmit.Box!.Value;
    var qBaseGd12 = hView.QueuedInputsProcessed + hView.QueuedInputsDiscarded;
    hView.DispatchClick(hBox.X + hBox.Width / 2, hBox.Y + hBox.Height / 2);
    await InputSettled(hView, qBaseGd12);
    await hView.LastSubmissionTask!;
    Check(hFetch.Requests.Count == 1 && hFetch.Requests[0].Url == "https://example.test:443/up?token=s3cret&vol=4&upload=notes.txt&go=Send",
        "types: hidden, range and file values submit (" + (hFetch.Requests.Count > 0 ? hFetch.Requests[0].Url : "no request") + ")");
    Console.WriteLine("Browser input-type checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - input-type checks not run");
    }

    // ---- 16. Submission refinements: bypass, form=, enctypes, direction, flip --
    internal static async Task Section016()
    {
// ---- 16. Submission refinements: bypass, form=, enctypes, direction, flip --
if (JavaScriptCoreEngine.IsAvailable)
{
    // selectionDirection
    using var dView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await dView.LoadBytesAsync(Encoding.UTF8.GetBytes("input:hello"));
    dView.Relayout(400, 300);
    var dInput = dView.GetControls().Single(c => c.Kind == "TextInput");
    var dBox = dInput.Box!.Value;
    var qBaseGd16 = dView.QueuedInputsProcessed + dView.QueuedInputsDiscarded;
    dView.DispatchClick(dBox.X + dBox.Width / 2, dBox.Y + dBox.Height / 2);
    await InputSettled(dView, qBaseGd16);
    Check(dView.Evaluate("document.querySelector('input').selectionDirection") as string == "none", "direction: a collapsed caret reads none");
    dView.Evaluate("document.querySelector('input').setSelectionRange(1, 4);");
    Check(dView.Evaluate("document.querySelector('input').selectionDirection") as string == "forward", "direction: anchor before caret reads forward");
    dView.Evaluate("document.querySelector('input').setSelectionRange(1, 4, 'backward');");
    Check(dView.Evaluate("document.querySelector('input').selectionDirection") as string == "backward", "direction: setSelectionRange's backward leaves the caret at the start");
    Check((double)dView.Evaluate("document.querySelector('input').selectionStart")! == 1 && (double)dView.Evaluate("document.querySelector('input').selectionEnd")! == 4, "direction: the range itself is unchanged by direction");

    // form.submit() bypasses validation and the submit event. The
    // fetch is gated so the event assertion reads the submitting
    // page itself, before the landing page replaces it.
    var bFetch = new GatedSubmitFetcher();
    using var bView = new BrowserPageView(new BrowserSession(new FakeParser(), bFetch), bFetch, networkGrant);
    await bView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "form:https://example.test/bypass\nnreq:email\nnsubmit:go:Go\nscript:document.querySelector('form').addEventListener('submit', () => { document.querySelector('p').textContent = 'event fired'; });\nendform\ntext:idle"));
    await bView.RunScriptsAsync();
    bView.Relayout(400, 300);
    bView.Evaluate("document.querySelector('form').submit();");
    Check(bView.LastSubmissionTask is not null, "submit(): form.submit() submits despite the invalid field");
    Check(bView.Evaluate("document.querySelector('p').textContent") as string == "idle", "submit(): the submit event did not fire");
    bFetch.Release();
    await bView.LastSubmissionTask!;
    Check(bFetch.Requests.Count == 1 && bFetch.Requests[0].Contains("email="), "submit(): the data set went out (" + (bFetch.Requests.Count > 0 ? bFetch.Requests[0] : "none") + ")");

    // the form attribute associates an out-of-tree control
    var xFetch = new RecordingFetcher();
    using var xView = new BrowserPageView(new BrowserSession(new FakeParser(), xFetch), xFetch, networkGrant);
    await xView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formid:https://example.test/ext:f1\nnsubmit:go:Go\nendform\nxinput:f1:ext:outer"));
    xView.Relayout(400, 300);
    var xSubmit = xView.GetControls().Single(c => c.Kind == "Button");
    var xBox = xSubmit.Box!.Value;
    var qBaseGd17 = xView.QueuedInputsProcessed + xView.QueuedInputsDiscarded;
    xView.DispatchClick(xBox.X + xBox.Width / 2, xBox.Y + xBox.Height / 2);
    await InputSettled(xView, qBaseGd17);
    Check(xView.LastSubmissionTask is not null, "form=: clicking the in-form submit submits");
    await xView.LastSubmissionTask!;
    Check(xFetch.Requests.Count == 1 && xFetch.Requests[0].Url == "https://example.test:443/ext?go=Go&ext=outer",
        "form=: the out-of-tree control joined the data set in document order (" + (xFetch.Requests.Count > 0 ? xFetch.Requests[0].Url : "none") + ")");

    // multipart and text/plain encodings
    var mFetch = new RecordingFetcher();
    using var mView2 = new BrowserPageView(new BrowserSession(new FakeParser(), mFetch), mFetch, networkGrant);
    await mView2.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formmulti:https://example.test/up\nninput:a:1\nfile:doc\nnsubmit:go:Send\nendform"));
    mView2.Relayout(400, 300);
    var mFile = mView2.GetControls().Single(c => c.Kind == "File");
    mView2.SetControlFile(mFile.NodeId, "notes.txt");
    var mSubmit = mView2.GetControls().Single(c => c.Kind == "Button");
    var mBox2 = mSubmit.Box!.Value;
    var qBaseGd18 = mView2.QueuedInputsProcessed + mView2.QueuedInputsDiscarded;
    mView2.DispatchClick(mBox2.X + mBox2.Width / 2, mBox2.Y + mBox2.Height / 2);
    await InputSettled(mView2, qBaseGd18);
    await mView2.LastSubmissionTask!;
    var mReq = mFetch.Requests.Single();
    Check(mReq.ContentType is not null && mReq.ContentType.StartsWith("multipart/form-data; boundary=", StringComparison.Ordinal), "multipart: the content type carries a boundary");
    Check(mReq.Body is not null && mReq.Body.Contains("name=\"a\"\r\n\r\n1\r\n"), "multipart: the text part is well-formed");
    Check(mReq.Body is not null && mReq.Body.Contains("name=\"doc\"; filename=\"notes.txt\""), "multipart: the file part carries the chosen name");
    Check(mReq.Body is not null && mReq.Body.TrimEnd().EndsWith("--", StringComparison.Ordinal), "multipart: the body closes with the final boundary");

    var tFetch = new RecordingFetcher();
    using var tView2 = new BrowserPageView(new BrowserSession(new FakeParser(), tFetch), tFetch, networkGrant);
    await tView2.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "formplain:https://example.test/plain\nninput:a:1\nninput:b:two words\nnsubmit:go:Send\nendform"));
    tView2.Relayout(400, 300);
    var tSubmit = tView2.GetControls().Single(c => c.Kind == "Button");
    var tBox2 = tSubmit.Box!.Value;
    var qBaseGd19 = tView2.QueuedInputsProcessed + tView2.QueuedInputsDiscarded;
    tView2.DispatchClick(tBox2.X + tBox2.Width / 2, tBox2.Y + tBox2.Height / 2);
    await InputSettled(tView2, qBaseGd19);
    await tView2.LastSubmissionTask!;
    var tReq = tFetch.Requests.Single();
    Check(tReq.ContentType == "text/plain" && tReq.Body == "a=1\r\nb=two words\r\ngo=Send\r\n", "text/plain: name=value lines, unencoded (" + (tReq.Body ?? "null").Replace("\r", "R").Replace("\n", "N") + ")");

    // popup flip geometry
    var anchor = new Nct.Layout.Rect(0, 700, 100, 30);
    var flipped = FragmentPainter.PopupGeometry(new PopupPaintInfo("n", ControlKind.Select, anchor, ["a", "b", "c", "d", "e"], 0, 0, 16, new FontFace("Arial"), 0, "list", 768));
    Check(Math.Abs(flipped.Rect.Y - 571) < 0.01, "flip: a list that would overflow flips above its anchor (y=" + flipped.Rect.Y + ")");
    var below = FragmentPainter.PopupGeometry(new PopupPaintInfo("n", ControlKind.Select, anchor, ["a", "b", "c", "d", "e"], 0, 0, 16, new FontFace("Arial"), 0, "list", 0));
    Check(Math.Abs(below.Rect.Y - 731) < 0.01, "flip: without a viewport height the list hangs below (y=" + below.Rect.Y + ")");
    Console.WriteLine("Browser submission-refinement checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - submission-refinement checks not run");
    }

    // ---- 17. Date/time popups ---------------------------------------------
    internal static async Task Section017()
    {
// ---- 17. Date/time popups ---------------------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var pView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await pView.LoadBytesAsync(Encoding.UTF8.GetBytes(
        "date:when:2026-12-15\nmonth:ym:2026-06\ntime:at:09:00\ndtl:stamp:2026-12-15T08:30"));
    pView.Relayout(500, 400);
    var pIds = pView.GetControls().Select(c => c.NodeId).ToArray(); // document order: date, month, time, datetime-local
    ControlInfo PC(int i) => pView.GetControls().First(c => c.NodeId == pIds[i]);
    var pDate = PC(0);
    var pBox = pDate.Box!.Value;
    var qBaseGd20 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox.X + pBox.Width / 2, pBox.Y + pBox.Height / 2);
    await InputSettled(pView, qBaseGd20);
    Check(pView.GetPopup() is { Form: "calendar", Cursor: "2026-12-15" }, "calendar: clicking a date input opens the calendar on its value");
    Check(pView.SendKey("ArrowRight"), "calendar: ArrowRight moves the day");
    Check(pView.GetPopup()?.Cursor == "2026-12-16", "calendar: the cursor is the 16th");
    pView.SendKey("Enter");
    Check(PC(0).Value == "2026-12-16", "calendar: Enter applies the cursor day");
    Check(pView.GetPopup() is null, "calendar: choosing closes the popup");

    var pMonth = PC(1);
    var pmBox = pMonth.Box!.Value;
    var qBaseGd21 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pmBox.X + pmBox.Width / 2, pmBox.Y + pmBox.Height / 2);
    await InputSettled(pView, qBaseGd21);
    Check(pView.GetPopup() is { Form: "month", Cursor: "2026-06" }, "month: clicking a month input opens the grid");
    pView.SendKey("ArrowDown");
    Check(pView.GetPopup()?.Cursor == "2026-10", "month: ArrowDown moves four months");
    pView.SendKey("Enter");
    Check(PC(1).Value == "2026-10", "month: Enter applies");

    var pTime = PC(2);
    var ptBox = pTime.Box!.Value;
    var qBaseGd22 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(ptBox.X + ptBox.Width / 2, ptBox.Y + ptBox.Height / 2);
    await InputSettled(pView, qBaseGd22);
    Check(pView.GetPopup() is { Form: "time", Highlight: 18 }, "time: the list opens on the current half hour");
    pView.SendKey("ArrowDown");
    pView.SendKey("Enter");
    Check(PC(2).Value == "09:30", "time: choosing the next half hour applies");

    var pDtl = PC(3);
    var pdBox = pDtl.Box!.Value;
    var qBaseGd23 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pdBox.X + pdBox.Width / 2, pdBox.Y + pdBox.Height / 2);
    await InputSettled(pView, qBaseGd23);
    Check(pView.GetPopup() is { Form: "calendar" }, "datetime-local: the calendar opens");
    pView.SendKey("ArrowRight");
    pView.SendKey("Enter");
    Check(PC(3).Value == "2026-12-16T08:30", "datetime-local: the date changes, the time is preserved");

    // a calendar CELL CLICK chooses that day (geometry shared with painting)
    var pDate2 = PC(0);
    var pBox2 = pDate2.Box!.Value;
    var qBaseGd24 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pBox2.X + pBox2.Width / 2, pBox2.Y + pBox2.Height / 2);
    await InputSettled(pView, qBaseGd24);
    var pPopup = pView.GetPopup()!;
    var pCursor = DateOnly.ParseExact(pPopup.Cursor!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    var pPaint = new PopupPaintInfo(pPopup.NodeId, ControlKind.TextInput, pBox2, [], 0, 0, 16, new FontFace("Arial"), 0, "calendar", 400, pPopup.Cursor);
    var (pRect, _) = FragmentPainter.PopupGeometry(pPaint);
    var m = FragmentPainter.CalendarMetrics();
    var pTarget = pCursor.AddDays(3);
    int pIndex = (pTarget.DayNumber - FragmentPainter.CalendarFirstCell(pCursor).DayNumber);
    double pClickX = pRect.X + m.Pad + m.Cell * (pIndex % 7) + m.Cell / 2;
    double pClickY = pRect.Y + m.Pad + m.Header + m.Weekday + m.Row * (pIndex / 7) + m.Row / 2;
    var qBaseGd25 = pView.QueuedInputsProcessed + pView.QueuedInputsDiscarded;
    pView.DispatchClick(pClickX, pClickY);
    await InputSettled(pView, qBaseGd25);
    Check(PC(0).Value == "2026-12-19", "calendar: clicking a cell chooses that day (got " + PC(0).Value + ")");
    Console.WriteLine("Browser date/time popup checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - date/time popup checks not run");
    }

    // ---- 18. Week picker + file contents ----------------------------------
    internal static async Task Section018()
    {
// ---- 18. Week picker + file contents ----------------------------------
if (JavaScriptCoreEngine.IsAvailable)
{
    using var wView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await wView.LoadBytesAsync(Encoding.UTF8.GetBytes("week:wk:2026-W51\nweek:ny:2027-W01"));
    wView.Relayout(500, 400);
    var wIds = wView.GetControls().Select(c => c.NodeId).ToArray();
    ControlInfo WC(int i) => wView.GetControls().First(c => c.NodeId == wIds[i]);
    var wBox = WC(0).Box!.Value;
    var qBaseGd26 = wView.QueuedInputsProcessed + wView.QueuedInputsDiscarded;
    wView.DispatchClick(wBox.X + wBox.Width / 2, wBox.Y + wBox.Height / 2);
    await InputSettled(wView, qBaseGd26);
    Check(wView.GetPopup() is { Form: "week", Cursor: "2026-12-16" }, "week: the calendar opens on the Wednesday of the value's week (cursor " + (wView.GetPopup()?.Cursor ?? "none") + ")");
    wView.SendKey("Enter");
    Check(WC(0).Value == "2026-W51", "week: choosing the cursor week round-trips the value");
    var wBox2 = WC(0).Box!.Value;
    var qBaseGd27 = wView.QueuedInputsProcessed + wView.QueuedInputsDiscarded;
    wView.DispatchClick(wBox2.X + wBox2.Width / 2, wBox2.Y + wBox2.Height / 2);
    await InputSettled(wView, qBaseGd27);
    wView.SendKey("ArrowDown"); // +7 days -> the next ISO week
    wView.SendKey("Enter");
    Check(WC(0).Value == "2026-W52", "week: a week later applies W52 (got " + WC(0).Value + ")");
    var nBox = WC(1).Box!.Value;
    var qBaseGd28 = wView.QueuedInputsProcessed + wView.QueuedInputsDiscarded;
    wView.DispatchClick(nBox.X + nBox.Width / 2, nBox.Y + nBox.Height / 2);
    await InputSettled(wView, qBaseGd28);
    Check(wView.GetPopup() is { Form: "week", Cursor: "2027-01-06" }, "week: 2027-W01's Wednesday is 2027-01-06, the week of Jan 4 (cursor " + (wView.GetPopup()?.Cursor ?? "none") + ")");
    wView.SendKey("Enter");
    Check(WC(1).Value == "2027-W01", "week: the ISO week-year survives the round trip");

    // file contents ride a multipart submission
    var fFetch = new RecordingFetcher();
    using var fView = new BrowserPageView(new BrowserSession(new FakeParser(), fFetch), fFetch, networkGrant);
    await fView.LoadBytesAsync(Encoding.UTF8.GetBytes("formmulti:https://example.test/up2\nfile:doc\nnsubmit:go:Send\nendform"));
    fView.Relayout(400, 300);
    var fFile = fView.GetControls().Single(c => c.Kind == "File");
    fView.SetControlFile(fFile.NodeId, "notes.txt", Encoding.UTF8.GetBytes("hello file contents"), "text/plain");
    var fSubmit = fView.GetControls().Single(c => c.Kind == "Button");
    var fBox = fSubmit.Box!.Value;
    var qBaseGd29 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded;
    fView.DispatchClick(fBox.X + fBox.Width / 2, fBox.Y + fBox.Height / 2);
    await InputSettled(fView, qBaseGd29);
    await fView.LastSubmissionTask!;
    var fReq = fFetch.Requests.Single();
    Check(fReq.Body is not null && fReq.Body.Contains("filename=\"notes.txt\"\r\nContent-Type: text/plain\r\n\r\nhello file contents\r\n"),
        "file contents: the multipart part carries the media type and the bytes");
    Console.WriteLine("Browser week/file-content checks passed");
}
else Console.WriteLine("skip: JavaScriptCore unavailable - week/file checks not run");
    }

    // ---- 36. Labels: association (explicit for / implicit nesting),
    internal static async Task Section036()
    {
// ---- 36. Labels: association (explicit for / implicit nesting),
// activation forwarding through the click path, and the accessible
// name. Association reads the live document, so dynamic for/id
// changes resolve on demand. Event order follows the HTML
// activation behaviour: the label's click, then the control's
// click, then input/change.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var lView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await lView.LoadBytesAsync(Encoding.UTF8.GetBytes("""
        <label id="lab1" for="cb1">Agree</label><input type="checkbox" id="cb1">
        <label>Subscribe <input type="checkbox" id="cb2"></label>
        <label for="missing">Missing</label><input type="checkbox" id="cb3">
        <label for="dv">Not labelable</label><div id="dv">x</div>
        <label for="cb5">First</label><label for="cb5">Second</label><input type="checkbox" id="cb5">
        <label>Name <input type="text" id="tx1" value="v"></label>
        <input type="checkbox" id="dcb" disabled><label for="dcb">Disabled</label>
        <label for="dup">Dup</label><input type="checkbox" id="dup" data-x="first"><input type="checkbox" id="dup" data-x="second">
        <input type="text" id="al" aria-label="Aria Name"><label for="al">Label Name</label>
        <span id="ref1">Ref</span> <span id="ref2">Name</span><input type="text" id="lb" aria-labelledby="ref1 ref2"><label for="lb">Other</label>
        <label id="pdl" for="cb6">Prevent</label><input type="checkbox" id="cb6">
        <script>
          window.__log = [];
          document.getElementById('lab1').addEventListener('click', () => window.__log.push('click@lab1'));
          for (const t of ['click', 'input', 'change']) document.getElementById('cb1').addEventListener(t, () => window.__log.push(t + '@cb1'));
          document.getElementById('pdl').addEventListener('click', e => e.preventDefault());
        </script>
        """));
    await lView.RunScriptsAsync();
    var lDoc = lView.Document!;
    BrowserDocument.Node ById(string id) => lDoc.Descendants(lDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
    BrowserDocument.Node LabelAt(int i) => lDoc.Descendants(lDoc.DocumentNode).Where(n => n.Name == "label").ElementAt(i);
    async Task ClickInside(BrowserDocument.Node node)
    {
        var lay = lView.Relayout(800, 600)!;
        var ids = new HashSet<string>(lDoc.Descendants(node).Select(d => d.Id)) { node.Id };
        var f = lay.Fragments.First(fr => fr.SourceNodeId is not null && ids.Contains(fr.SourceNodeId));
        var qBaseGd31 = lView.QueuedInputsProcessed + lView.QueuedInputsDiscarded;
        lView.DispatchClick(f.BorderBox.X + f.BorderBox.Width / 2, f.BorderBox.Y + f.BorderBox.Height / 2);
        await InputSettled(lView, qBaseGd31);
    }
    async Task ClickNode(BrowserDocument.Node node)
    {
        var lay = lView.Relayout(800, 600)!;
        var f = lay.Fragments.First(fr => fr.SourceNodeId == node.Id);
        var qBaseGd32 = lView.QueuedInputsProcessed + lView.QueuedInputsDiscarded;
        lView.DispatchClick(f.BorderBox.X + f.BorderBox.Width / 2, f.BorderBox.Y + f.BorderBox.Height / 2);
        await InputSettled(lView, qBaseGd32);
    }
    string NameOf(string id) => lView.GetControls().Single(c => c.NodeId == ById(id).Id).Name;
    bool CheckedOf(string id) => lView.Evaluate($"document.getElementById('{id}').checked") as bool? == true;

    // Association through the script surface.
    Check(lView.Evaluate("document.getElementById('lab1').control === document.getElementById('cb1')") as bool? == true,
        "labels: an explicit for resolves to its control");
    Check(lView.Evaluate("document.querySelectorAll('label')[1].control === document.getElementById('cb2')") as bool? == true,
        "labels: implicit association takes the nested control");
    Check(lView.Evaluate("document.querySelectorAll('label')[2].control === null") as bool? == true,
        "labels: an unresolvable for has no labeled control (no implicit fallback)");
    Check(lView.Evaluate("document.querySelectorAll('label')[3].control === null") as bool? == true,
        "labels: a for pointing at a non-labelable element resolves to null");
    Check(lView.Evaluate("document.querySelectorAll('label')[8].control.getAttribute('data-x')") as string == "first",
        "labels: duplicate ids resolve to the first in tree order");
    Check(lView.Evaluate("document.getElementById('cb5').labels.length") as double? == 2,
        "labels: a control with two labels reports both");
    Check(lView.Evaluate("document.getElementById('cb3').labels.length") as double? == 0,
        "labels: an unlabeled control reports none");

    // Accessible names (the internal snapshot behind /controls).
    Check(NameOf("cb1") == "Agree", "labels: the label text names its control");
    Check(NameOf("cb5") == "First Second", "labels: multiple labels concatenate in tree order");
    Check(NameOf("tx1") == "Name", "labels: an implicit label names its control, its own subtree excluded");
    Check(NameOf("al") == "Aria Name", "labels: aria-label beats the label element");
    Check(NameOf("lb") == "Ref Name", "labels: aria-labelledby beats the label element");

    // Activation forwarding: click the label, the control activates.
    await ClickInside(ById("lab1"));
    Check(CheckedOf("cb1"), "labels: clicking the label toggles the checkbox");
    Check(lView.FocusedControlId == ById("cb1").Id, "labels: clicking the label focuses the control");
    Check(lView.Evaluate("window.__log.join(',')") as string == "click@lab1,click@cb1,input@cb1,change@cb1",
        "labels: event order is the label's click, the control's click, then input/change");
    await ClickInside(ById("lab1"));
    Check(!CheckedOf("cb1"), "labels: a second label click toggles back");

    // Implicit forwarding, and no duplication on a direct click.
    await ClickInside(LabelAt(1));
    Check(CheckedOf("cb2"), "labels: clicking an implicit label's text toggles its checkbox");
    await ClickNode(ById("cb2"));
    Check(!CheckedOf("cb2"), "labels: clicking the control itself activates exactly once");

    // Implicit label focuses a text control.
    await ClickInside(LabelAt(6));
    Check(lView.FocusedControlId == ById("tx1").Id, "labels: clicking a text control's label focuses it");

    // preventDefault on the label's click stops the forwarding.
    await ClickInside(ById("pdl"));
    Check(!CheckedOf("cb6"), "labels: a prevented label click does not forward");

    // A disabled control takes no forwarding and no focus (the
    // click itself still lands on the label and clears control
    // focus, as a click on non-focusable content does).
    await ClickInside(LabelAt(7));
    Check(lView.FocusedControlId != ById("dcb").Id && !CheckedOf("dcb"),
        "labels: a disabled control's label click activates and focuses nothing");

    // Dynamic association: retarget for, then break it.
    lView.Evaluate("document.getElementById('lab1').setAttribute('for', 'cb3')");
    Check(lView.Evaluate("document.getElementById('lab1').control === document.getElementById('cb3')") as bool? == true,
        "labels: a changed for retargets the association");
    await ClickInside(ById("lab1"));
    Check(CheckedOf("cb3"), "labels: activation follows the retargeted for");
    lView.Evaluate("document.getElementById('cb3').setAttribute('id', 'cb3x')");
    Check(lView.Evaluate("document.getElementById('lab1').control === null") as bool? == true,
        "labels: renaming the target's id dissolves the association");
    Console.WriteLine("Browser label checks passed");
}
else Console.WriteLine("Browser label checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // ---- 37. Control metrics calibration: the host's intrinsic sizes
    internal static async Task Section037()
    {
// ---- 37. Control metrics calibration: the host's intrinsic sizes
// compose with the UA sheet's control defaults (13.3333px control
// font, per-kind padding/border/box-sizing) to land on Chrome's
// measured boxes. Sizes asserted here are Chrome for Testing's at
// the default control font; the geometry suite (metrics-reduced,
// forms, controls) holds the full comparison.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var mView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await mView.LoadBytesAsync(Encoding.UTF8.GetBytes("""
        <div><input type="text" id="t1"></div>
        <div><button id="btn">Save</button></div>
        <div><select id="sel"><option>Alpha</option><option>Beta longer</option></select></div>
        <div><textarea id="ta" rows="2" cols="20">x</textarea></div>
        <div id="after">after</div>
        <div><input type="date" id="dt"></div>
        <div><input type="range" id="rg"></div>
        """));
    await mView.RunScriptsAsync();
    mView.Relayout(800, 600);
    var mDoc = mView.Document!;
    BrowserDocument.Node MById(string id) => mDoc.Descendants(mDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
    (double W, double H) MBox(string id)
    {
        var c = mView.GetControls().Single(c => c.NodeId == MById(id).Id);
        return c.Box is { } b ? (b.Width, b.Height) : (0, 0);
    }
    bool Near(double a, double b) => Math.Abs(a - b) <= 1.0;
    var (t1w, t1h) = MBox("t1");
    Check(Near(t1w, 177) && Near(t1h, 21), $"metrics: a default text input is Chrome's 177x21 (got {t1w}x{t1h})");
    var (bw, bh) = MBox("btn");
    Check(Near(bw, 46.4) && Near(bh, 21), $"metrics: a button is its label + 16, one line tall (got {bw}x{bh})");
    var (sw, sh) = MBox("sel");
    Check(Near(sw, 91) && Near(sh, 19), $"metrics: a select is its widest option + 23, 19 tall (got {sw}x{sh})");
    var (taw, tah) = MBox("ta");
    Check(Near(taw, 168) && Near(tah, 36), $"metrics: a 20x2 textarea is 168x36 (got {taw}x{tah})");
    var mLayout = mView.Relayout(800, 600)!;
    double FragY(string id) => mLayout.Fragments.First(f => f.SourceNodeId == MById(id).Id).BorderBox.Y;
    Check(Near(FragY("after") - FragY("ta"), 36),
        "metrics: a textarea's line takes the textarea's own height in this quirks-mode document (corrected at section 270: Chrome 158 measures 36 for this exact construction in quirks mode; the strut-descent growth to 40 the pin previously expected is Chrome's standards-mode value for it)");
    var (dw, dh) = MBox("dt");
    Check(Math.Abs(dw - 116.3) <= 1.5 && Near(dh, 21), $"metrics: a date input takes Chrome's field width (got {dw}x{dh})");
    var (rw, rh) = MBox("rg");
    Check(Near(rw, 129) && Near(rh, 16), $"metrics: a range is Chrome's fixed 129x16 (got {rw}x{rh})");
    Console.WriteLine("Browser control-metrics checks passed");
}
else Console.WriteLine("Browser control-metrics checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // ---- 38. Fieldset and legend: the legend straddles the fieldset's
    internal static async Task Section038()
    {
// ---- 38. Fieldset and legend: the legend straddles the fieldset's
// top border (geometry lives in the engine; ParityChecks pins the
// numbers, the geometry suite compares against Chrome), and a
// disabled fieldset disables its descendant controls except those
// inside its first legend element child — for focus, activation,
// validation and submission alike, dynamically.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string fsPage = """
        <form id="f" action="https://fs.test/submit" method="get">
        <fieldset id="fs" disabled>
          <legend><input type="text" id="inLegend" name="inLegend" value="L"></legend>
          <input type="text" id="plain" name="plain" value="P">
          <input type="text" id="req" name="req" required>
          <fieldset id="inner"><legend><input type="text" id="innerLegendIn" name="innerLegendIn" value="X"></legend><input type="text" id="innerIn" name="innerIn" value="I"></fieldset>
        </fieldset>
        <input type="text" id="outside" name="outside" value="O">
        </form>
        """;
    using var fView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await fView.LoadBytesAsync(Encoding.UTF8.GetBytes(fsPage));
    await fView.RunScriptsAsync();
    fView.Relayout(800, 600);
    var fDoc = fView.Document!;
    BrowserDocument.Node FById(string id) => fDoc.Descendants(fDoc.DocumentNode).First(n => n.GetAttribute("id") == id);
    bool FDisabled(string id) => fView.GetControls().Single(c => c.NodeId == FById(id).Id).Disabled;
    Check(FDisabled("plain"), "fieldset: a control inside a disabled fieldset is disabled");
    Check(!FDisabled("inLegend"), "fieldset: a control inside the first legend stays enabled");
    Check(FDisabled("innerIn"), "fieldset: a nested fieldset's control is disabled by the outer fieldset");
    Check(FDisabled("innerLegendIn"), "fieldset: the inner fieldset's legend exception does not exempt it from the outer fieldset");
    Check(!FDisabled("outside"), "fieldset: a control outside the fieldset is unaffected");
    // Focus follows the same rule.
    (double X, double Y) FCenter(string id)
    {
        var lay = fView.Relayout(800, 600)!;
        var box = lay.Fragments.First(fr => fr.SourceNodeId == FById(id).Id).BorderBox;
        return (box.X + box.Width / 2, box.Y + box.Height / 2);
    }
    var (px, py) = FCenter("plain");
    var qBaseGd33 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded;
    fView.DispatchClick(px, py);
    await InputSettled(fView, qBaseGd33);
    Check(fView.Evaluate("document.activeElement.id") as string != "plain", "fieldset: clicking a fieldset-disabled control does not focus it");
    var (lx, ly) = FCenter("inLegend");
    var qBaseGd34 = fView.QueuedInputsProcessed + fView.QueuedInputsDiscarded;
    fView.DispatchClick(lx, ly);
    await InputSettled(fView, qBaseGd34);
    Check(fView.Evaluate("document.activeElement.id") as string == "inLegend", "fieldset: clicking the legend's control focuses it");
    // Validation: the required empty control inside is barred (valid).
    Check(fView.Evaluate("document.getElementById('req').validity.valid") as bool? == true,
        "fieldset: a fieldset-disabled control is barred from constraint validation");
    // Submission: the data set carries the legend's and the outside
    // control, none of the disabled ones. A separate view, because a
    // submission navigates.
    var fsFetcher = new RecordingFetcher();
    using var sView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fsFetcher), fsFetcher, networkGrant);
    await sView.LoadBytesAsync(Encoding.UTF8.GetBytes(fsPage));
    await sView.RunScriptsAsync();
    sView.Relayout(800, 600);
    sView.Evaluate("document.querySelector('form').requestSubmit()");
    if (sView.LastSubmissionTask is { } fSub) await fSub;
    var fUrl = fsFetcher.Requests.LastOrDefault().Url ?? "";
    Check(fUrl.Contains("inLegend=L") && fUrl.Contains("outside=O") && !fUrl.Contains("plain=") && !fUrl.Contains("innerIn=") && !fUrl.Contains("req="),
        $"fieldset: submission skips fieldset-disabled controls (url: {fUrl})");
    // Dynamic: removing the attribute enables the whole subtree.
    fView.Evaluate("document.getElementById('fs').removeAttribute('disabled')");
    fView.Relayout(800, 600);
    Check(!FDisabled("plain") && !FDisabled("innerIn"), "fieldset: removing disabled re-enables the subtree");
    Check(fView.Evaluate("document.getElementById('req').validity.valid") as bool? == false,
        "fieldset: the required control validates again once enabled");
    // Dynamic: moving a control into the first legend exempts it.
    fView.Evaluate("document.getElementById('fs').setAttribute('disabled',''); document.querySelector('legend').appendChild(document.getElementById('plain'))");
    fView.Relayout(800, 600);
    Check(!FDisabled("plain") && FDisabled("innerIn"), "fieldset: moving a control into the first legend exempts it; siblings stay disabled");
    Console.WriteLine("Browser fieldset checks passed");
}
else Console.WriteLine("Browser fieldset checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // ---- 39. Multipart submission through the REAL fetcher: a file
    internal static async Task Section039()
    {
// ---- 39. Multipart submission through the REAL fetcher: a file
// control's name and bytes travel in a multipart/form-data body
// whose Content-Type the HTTP layer accepts. (The fake-fetcher
// sections cannot see this layer: the header is only constructed
// inside PageFetcher. Found by slice 4's manual OS-picker proof —
// every multipart submission failed there with a header-format
// error while urlencoded forms worked.)
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    using var upServer = new MiniHttpServer(_ => (200, "Content-Type: text/html", "<p>ok</p>"));
    using var uView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()), pageCapabilities: networkGrant);
    upServer.SetRoot($"""
        <form action="http://127.0.0.1:{upServer.Port}/upload" method="post" enctype="multipart/form-data">
        <input type="text" name="note" value="hello">
        <input type="file" id="up" name="upload">
        </form>
        """);
    await uView.NavigateAsync(new Uri($"http://127.0.0.1:{upServer.Port}/"));
    await uView.RunScriptsAsync();
    uView.Relayout(800, 600);
    var uDoc = uView.Document!;
    var upNode = uDoc.Descendants(uDoc.DocumentNode).First(n => n.GetAttribute("id") == "up");
    var fileBytes = new byte[] { 0x4E, 0x43, 0x54, 0x00, 0xFF, 0x42 };
    Check(uView.SetControlFile(upNode.Id, "proof.bin", fileBytes, "application/octet-stream"),
        "multipart: the host accepts a chosen file for the control");
    uView.Evaluate("document.querySelector('form').requestSubmit()");
    if (uView.LastSubmissionTask is { } uSub) await uSub;
    var upReq = upServer.Requests.LastOrDefault(r => r.Path == "/upload");
    Check(upReq.Path is not null, "multipart: the submission reached the server");
    Check(upReq.ContentType is not null && upReq.ContentType.StartsWith("multipart/form-data; boundary=", StringComparison.Ordinal),
        $"multipart: the Content-Type carries the boundary (got: {upReq.ContentType})");
    var upBody = upReq.Body is not null ? Encoding.Latin1.GetString(upReq.Body) : "";
    Check(upBody.Contains("name=\"note\"") && upBody.Contains("hello")
        && upBody.Contains("filename=\"proof.bin\"")
        && upBody.Contains(Encoding.Latin1.GetString(fileBytes)),
        "multipart: the body carries the text field, the file name and the exact file bytes");
    Console.WriteLine("Browser multipart checks passed");
}
else Console.WriteLine("Browser multipart checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // ---- 40. Progress and meter: the gauge elements' value rules,
    internal static async Task Section040()
    {
// ---- 40. Progress and meter: the gauge elements' value rules,
// IDL numbers, boxes, snapshot roles, label behaviour and
// submission exclusion.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    const string gaugePage = """
        <label id="plab" for="pg1">Upload</label>
        <progress id="pg1" value="30" max="100"></progress>
        <progress id="pg2"></progress>
        <meter id="mt1" value="0.6"></meter>
        <meter id="mt2" value="30" min="0" max="100" low="40" high="80" optimum="90"></meter>
        <form action="https://g.test/s"><input type="text" name="t" value="v"><progress name="nope" value="0.5"></progress><meter name="nope2" value="0.5"></meter></form>
        """;
    using var gView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await gView.LoadBytesAsync(Encoding.UTF8.GetBytes(gaugePage));
    await gView.RunScriptsAsync();
    gView.Relayout(800, 600);
    object? GEv(string script) => gView.Evaluate(script);
    double GNum(string script) => Convert.ToDouble(GEv(script), System.Globalization.CultureInfo.InvariantCulture);
    Check(GNum("document.getElementById('pg1').value") == 30 && GNum("document.getElementById('pg1').max") == 100
        && Math.Abs(GNum("document.getElementById('pg1').position") - 0.3) < 1e-9,
        "gauge: progress value/max/position read through the IDL numbers");
    Check(GNum("document.getElementById('pg2').position") == -1 && GNum("document.getElementById('pg2').value") == 0,
        "gauge: an indeterminate progress has position -1 and value 0");
    Check(GNum("document.getElementById('mt1').min") == 0 && GNum("document.getElementById('mt1').max") == 1
        && GNum("document.getElementById('mt1').low") == 0 && GNum("document.getElementById('mt1').high") == 1
        && GNum("document.getElementById('mt1').optimum") == 0.5,
        "gauge: meter defaults are min 0, max 1, low min, high max, optimum midpoint");
    Check(GNum("document.getElementById('mt2').low") == 40 && GNum("document.getElementById('mt2').high") == 80
        && GNum("document.getElementById('mt2').optimum") == 90 && GNum("document.getElementById('mt2').value") == 30,
        "gauge: meter attributes read through");
    GEv("document.getElementById('pg1').value = 150");
    Check(GNum("document.getElementById('pg1').value") == 100 && GNum("document.getElementById('pg1').position") == 1,
        "gauge: a set value clamps to the max");
    GEv("document.getElementById('pg1').setAttribute('max', '0')");
    Check(GNum("document.getElementById('pg1').max") == 1, "gauge: a non-positive max reads as 1");
    GEv("document.getElementById('pg1').setAttribute('max', '100')");
    GEv("document.getElementById('pg1').max = 0");
    Check(GNum("document.getElementById('pg1').max") == 100, "gauge: setting a non-positive max is a no-op (ReflectPositive)");
    GEv("document.getElementById('mt2').setAttribute('high', '10')");
    Check(GNum("document.getElementById('mt2').high") == 40, "gauge: a high below the low rises to the low");
    GEv("document.getElementById('mt2').setAttribute('min', '200')");
    Check(GNum("document.getElementById('mt2').max") == 200, "gauge: a max below the min rises to the min");
    // Boxes and the snapshot.
    var gControls = gView.GetControls();
    var pg1 = gControls.First(c => c.NodeId == gView.Document!.Descendants(gView.Document.DocumentNode).First(n => n.GetAttribute("id") == "pg1").Id);
    var mt1 = gControls.First(c => c.NodeId == gView.Document!.Descendants(gView.Document.DocumentNode).First(n => n.GetAttribute("id") == "mt1").Id);
    Check(pg1.Kind == "Progress" && pg1.Role == "progressbar" && pg1.Name == "Upload" && pg1.Value == "1",
        $"gauge: the snapshot shows the progress with its label name and current value ({pg1.Kind}/{pg1.Role}/{pg1.Name}/{pg1.Value})");
    Check(mt1.Kind == "Meter" && mt1.Role == "meter" && mt1.Value == "0.6", "gauge: the snapshot shows the meter");
    Check(pg1.Box is { Width: 160, Height: 16 } && mt1.Box is { Width: 80, Height: 16 },
        $"gauge: default boxes are 10em and 5em wide, 1em tall (progress {pg1.Box?.Width}x{pg1.Box?.Height}, meter {mt1.Box?.Width}x{mt1.Box?.Height})");
    // A label click reaches the gauge but never focuses it.
    gView.Evaluate("window.__log=[]; document.getElementById('pg1').addEventListener('click', e => window.__log.push('click'))");
    var qBaseGd35 = gView.QueuedInputsProcessed + gView.QueuedInputsDiscarded;
    gView.DispatchClick(20, (pg1.Box?.Y ?? 0) + 8);
    await InputSettled(gView, qBaseGd35);
    Check(gView.Evaluate("window.__log.join(',')") as string == "click" && gView.FocusedControlId is null,
        "gauge: clicking the label fires the gauge's click without focusing it");
    // Submission excludes both gauges.
    var gFetch = new RecordingFetcher();
    using var gsView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), gFetch), pageCapabilities: networkGrant);
    await gsView.LoadBytesAsync(Encoding.UTF8.GetBytes(gaugePage));
    await gsView.RunScriptsAsync();
    gsView.Relayout(800, 600);
    gsView.Evaluate("document.querySelector('form').requestSubmit()");
    if (gsView.LastSubmissionTask is { } gSub) await gSub;
    Check(gFetch.Requests.Count == 1 && gFetch.Requests[0].Url == "https://g.test:443/s?t=v",
        $"gauge: submission carries neither gauge (url: {(gFetch.Requests.Count > 0 ? gFetch.Requests[0].Url : "none")})");
    Console.WriteLine("Browser gauge checks passed");
}
else Console.WriteLine("Browser gauge checks skipped (JavaScriptCore or lexbor unavailable)");
    }

    // 93c: the page-side IME state machine fails closed headlessly (no
    internal static async Task Section093c()
    {
// 93c: the page-side IME state machine fails closed headlessly (no
// focus, or no active composition, refuses the step and changes
// nothing). No OS input method exists in this harness — composition
// is driven directly — so this covers the page side only; the OS
// candidate session is recorded as blocked in the slice report.
{
    using var imeView = new BrowserPageView(new BrowserSession(new FakeParser()));
    await imeView.LoadBytesAsync(Encoding.UTF8.GetBytes("input:hello"));
    Check(!imeView.BeginComposition(), "93: a composition with no focused control is refused");
    Check(!imeView.UpdateComposition("x"), "93: an update with no active composition is refused");
    Check(!imeView.EndComposition(), "93: an end with no active composition is refused");
    Check(imeView.GetControls().Single(c => c.Kind == "TextInput").Value == "hello", "93: the refused steps change nothing");
    Console.WriteLine("Browser IME fail-closed checks passed");
}
    }

    // ---- 115. File-picker marshalling (scrolling programme, Report 9,
    internal static async Task Section115()
    {
// ---- 115. File-picker marshalling (scrolling programme, Report 9,
// Gate C): the correction for the Report 7/8 open item "the
// file-picker follow-up is not marshalled". A queued click that
// activates a file control records the intent on the owner thread
// (FilePickerRequested) and returns - the owner never shows or
// waits for the native picker; the shell shows it on the UI
// thread; the result is posted back as host work
// (SetControlFileFromPicker) and its input/change events run on
// the owner thread, in click -> input -> change order. Outside
// owner-input mode the delivery is the direct synchronous call.
if (JavaScriptCoreEngine.IsAvailable && LexborHtmlParser.IsAvailable)
{
    var savedOwner115 = BrowserPageView.OwnerPumpEnabled;
    var savedInput115 = BrowserPageView.OwnerInputEnabled;
    BrowserPageView.OwnerPumpEnabled = true;
    BrowserPageView.OwnerInputEnabled = true;
    try
    {
        using var view115 = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        string? pickerNode115 = null;
        var pickerEventThread115 = 0;
        var pickerEvents115 = 0;
        view115.FilePickerRequested += nodeId =>
        {
            pickerNode115 = nodeId;
            pickerEventThread115 = Environment.CurrentManagedThreadId;
            System.Threading.Interlocked.Increment(ref pickerEvents115);
        };
        await view115.LoadBytesAsync(Encoding.UTF8.GetBytes("""
            <script>
            window.__log = [];
            document.addEventListener('DOMContentLoaded', () => {
              var up = document.getElementById('up');
              up.addEventListener('click', () => window.__log.push('up-click'));
              up.addEventListener('input', () => window.__log.push('up-input'));
              up.addEventListener('change', () => window.__log.push('up-change'));
            });
            </script>
            <input type='file' id='up'>
            """));
        await view115.RunScriptsAsync();
        view115.Relayout(800, 600);
        var claimed115 = false;
        for (var i = 0; i < 200 && !claimed115; i++)
        {
            view115.DispatchClick(1, 1);
            claimed115 = view115.DispatchClickWasQueued;
            if (!claimed115) await Task.Delay(10);
        }
        Check(claimed115, "115: clicks queue once the owner has claimed the document");
        var fileControl115 = view115.GetControls().Single(c => c.Kind == "File");
        (double X, double Y) CentreOf115(string id) => (
            (double)view115.Evaluate($"document.getElementById('{id}').getBoundingClientRect().x") + 6,
            (double)view115.Evaluate($"document.getElementById('{id}').getBoundingClientRect().y") + 6);
        async Task<bool> WaitProcessed115(long target)
        {
            var poll115 = Task.Run(async () =>
            {
                while (view115.QueuedInputsProcessed + view115.QueuedInputsDiscarded < target) await Task.Delay(10);
                return true;
            });
            var done115 = await Task.WhenAny(poll115, Task.Delay(TimeSpan.FromSeconds(15)));
            return done115 == poll115 && poll115.Result;
        }
        var baseline115 = view115.QueuedInputsProcessed + view115.QueuedInputsDiscarded;
        var (upX115, upY115) = CentreOf115("up");
        var ack115 = System.Diagnostics.Stopwatch.StartNew();
        view115.DispatchClick(upX115, upY115);
        ack115.Stop();
        Check(view115.DispatchClickWasQueued && ack115.ElapsedMilliseconds < 1000,
            $"115: the file click's acknowledgement is the post ({ack115.ElapsedMilliseconds}ms)");
        Check(await WaitProcessed115(baseline115 + 1), "115: the owner processed the queued file click");
        Check(pickerEvents115 == 1 && pickerNode115 == fileControl115.NodeId,
            $"115: the picker intent was recorded exactly once, for the file control (events={pickerEvents115}, node={pickerNode115})");
        Check(pickerEventThread115 != 0 && pickerEventThread115 == view115.LastQueuedInputThreadId && pickerEventThread115 != Environment.CurrentManagedThreadId,
            $"115: the intent was recorded on the owner thread (event={pickerEventThread115}, owner={view115.LastQueuedInputThreadId}, caller={Environment.CurrentManagedThreadId}) - the owner did not show or wait for UI");
        Check(view115.FilePickerRequests == 1, "115: the view counts the recorded intent");
        var log115 = (string?)view115.Evaluate("__log.join(',')") ?? "";
        Check(log115 == "up-click",
            $"115: no input/change before a result exists - a cancelled picker would end here (log: {log115})");
        // Deliver a result the way the shell does after the picker
        // closes: from a non-owner (UI) thread. The call must post,
        // not apply.
        var post115 = System.Diagnostics.Stopwatch.StartNew();
        var posted115 = view115.SetControlFileFromPicker(fileControl115.NodeId, "notes.txt", Encoding.UTF8.GetBytes("hello"), "text/plain");
        post115.Stop();
        Check(posted115 && post115.ElapsedMilliseconds < 1000,
            $"115: the result delivery is a post, not a wait ({post115.ElapsedMilliseconds}ms)");
        var delivered115 = false;
        for (var i = 0; i < 300 && !delivered115; i++)
        {
            delivered115 = view115.FilePickerResultsProcessed >= 1;
            if (!delivered115) await Task.Delay(10);
        }
        Check(delivered115, "115: the posted result was applied by the owner");
        Check(view115.LastFilePickerResultThreadId == view115.LastQueuedInputThreadId && view115.LastFilePickerResultThreadId != Environment.CurrentManagedThreadId,
            $"115: the result was applied on the owner thread (result={view115.LastFilePickerResultThreadId}, owner={view115.LastQueuedInputThreadId})");
        log115 = (string?)view115.Evaluate("__log.join(',')") ?? "";
        Check(log115 == "up-click,up-input,up-change",
            $"115: click -> input -> change in browser order, all on the owner (log: {log115})");
        Check((string?)view115.Evaluate("document.getElementById('up').value") == "C:\\fakepath\\notes.txt",
            "115: the control carries the chosen file (fakepath value)");
        // Delivery during a busy callback: the post returns at
        // once and the result waits for the callback - no UI block,
        // no pre-emption, no circular wait.
        view115.Evaluate("setTimeout(() => { const t = Date.now(); while (Date.now() - t < 2500); window.__busyDone115 = 1; }, 300); 'ok'");
        await Task.Delay(700);
        var busyPost115 = System.Diagnostics.Stopwatch.StartNew();
        view115.SetControlFileFromPicker(fileControl115.NodeId, "busy.txt");
        busyPost115.Stop();
        Check(busyPost115.ElapsedMilliseconds < 500,
            $"115: a result posted during a busy callback returns immediately ({busyPost115.ElapsedMilliseconds}ms) - the UI never blocks on the owner");
        var busyDelivered115 = false;
        var busyWait115 = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 400 && !busyDelivered115; i++)
        {
            busyDelivered115 = view115.FilePickerResultsProcessed >= 2;
            if (!busyDelivered115) await Task.Delay(10);
        }
        busyWait115.Stop();
        Check(busyDelivered115 && busyWait115.ElapsedMilliseconds >= 1000,
            $"115: the busy-window result applied only after the callback finished ({busyWait115.ElapsedMilliseconds}ms) - acknowledgement and completion stay separate");
        log115 = (string?)view115.Evaluate("__log.join(',')") ?? "";
        Check(log115 == "up-click,up-input,up-change,up-input,up-change",
            $"115: the second delivery repeats input -> change in order (log: {log115})");
        Console.WriteLine("File-picker marshalling checks passed");
    }
    finally { BrowserPageView.OwnerPumpEnabled = savedOwner115; BrowserPageView.OwnerInputEnabled = savedInput115; }
    // Owner mode off: the delivery is the direct synchronous call -
    // the pre-Gate-C behaviour, unchanged. The off configuration is
    // established explicitly here (it must not be inherited from the
    // finally above, which restores the incoming regime) and the
    // incoming regime is restored again afterwards.
    var savedOwner115b = BrowserPageView.OwnerPumpEnabled;
    var savedInput115b = BrowserPageView.OwnerInputEnabled;
    BrowserPageView.OwnerPumpEnabled = false;
    BrowserPageView.OwnerInputEnabled = false;
    using var view115b = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
    await view115b.LoadBytesAsync(Encoding.UTF8.GetBytes("<input type='file' id='up2'>"));
    await view115b.RunScriptsAsync();
    view115b.Relayout(800, 600);
    var fileControl115b = view115b.GetControls().Single(c => c.Kind == "File");
    Check(view115b.SetControlFileFromPicker(fileControl115b.NodeId, "direct.txt"),
        "115: with owner-input off, the delivery applies directly (no queueing)");
    Check(view115b.GetControls().Single(c => c.Kind == "File").Value == "C:\\fakepath\\direct.txt",
        "115: with owner-input off, the chosen file is visible immediately after the call");
    BrowserPageView.OwnerPumpEnabled = savedOwner115b;
    BrowserPageView.OwnerInputEnabled = savedInput115b;
}
else Console.WriteLine("115: skipped (no Lexbor/JSC)");

CheckSwitchIsolation("after section 115");
    }

    // 255: button control metrics (R8 calibration). The host derives a
    internal static async Task Section255()
    {
// 255: button control metrics (R8 calibration). The host derives a
// button's border-box height as content + UA padding (1px 6px) +
// border (2px): one text line at the element's font when the button
// carries a label, no content line when it is childless (Chrome
// sizes a childless <button> at its padding and border alone, while
// an empty <input> button keeps one text line). The zero intrinsic
// for the childless button lets layout's padding floor and
// button-grow rebuild the total from the computed padding and
// border, so author padding applies (a styled empty button stands
// at its padding+border total; a zeroed one collapses to 0x0).
// Specified heights keep the box-sizing interaction: border-box
// holds the total, content-box adds padding and border on top.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var btn255Fetcher = new Btn255Fetcher();
    using var btn255View = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), btn255Fetcher), btn255Fetcher, networkGrant);
    await btn255View.NavigateAsync(new Uri("http://btn255.test/"));
    btn255View.Relayout(1280, 800);
    double BW255(string id) => double.Parse((string)btn255View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().width)"), CultureInfo.InvariantCulture);
    double BH255(string id) => double.Parse((string)btn255View.Evaluate($"String(document.getElementById('{id}').getBoundingClientRect().height)"), CultureInfo.InvariantCulture);
    Check(Math.Abs(BH255("u1") - 21) < 0.6,
        $"255: unstyled button height derivation -- one text line plus UA padding and border (u1 h {BH255("u1")}, want 21)");
    Check(Math.Abs(BH255("u2") - 21) < 0.6,
        $"255: unstyled input submit keeps the same line (u2 h {BH255("u2")}, want 21)");
    Check(Math.Abs(BH255("g1") - 38) < 0.6,
        $"255: styled padding case -- 19px/1 line plus 8+7 padding and 2px border (g1 h {BH255("g1")}, want 38)");
    Check(Math.Abs(BH255("e1") - 6) < 0.6 && Math.Abs(BW255("e1") - 16) < 0.6,
        $"255: childless button has no content line -- padding and border alone (e1 {BW255("e1")}x{BH255("e1")}, want 16x6)");
    Check(Math.Abs(BH255("e2") - 19) < 0.6 && Math.Abs(BW255("e2") - 24) < 0.6,
        $"255: styled empty button totals its author padding and border (e2 {BW255("e2")}x{BH255("e2")}, want 24x19)");
    Check(Math.Abs(BH255("e3")) < 0.6 && Math.Abs(BW255("e3")) < 0.6,
        $"255: zeroed empty button collapses (e3 {BW255("e3")}x{BH255("e3")}, want 0x0)");
    Check(Math.Abs(BH255("h1") - 56) < 0.6 && Math.Abs(BW255("h1") - 116) < 0.6,
        $"255: box-sizing content-box adds padding and border onto the specified height (h1 {BW255("h1")}x{BH255("h1")}, want 116x56)");
    Check(Math.Abs(BH255("h2") - 50) < 0.6 && Math.Abs(BW255("h2") - 100) < 0.6,
        $"255: box-sizing border-box holds the specified height (h2 {BW255("h2")}x{BH255("h2")}, want 100x50)");
    Console.WriteLine("button metrics checks passed");
}
else Console.WriteLine("255: skipped (no Lexbor/JSC)");

// ---------------------------------------------------------------------
    }

    // 261: the S9-5 general control-metrics calibration (Group A
    internal static async Task Section261()
    {
// 261: the S9-5 general control-metrics calibration (Group A
// closure item 1.1, register LED-57), measured against Chrome
// 158. Four mechanisms. (a) The text-input width unit is the
// ceiling of the x advance for a proportional face and the exact
// advance for a monospace face; the old round-to-even unit lost
// 7px per size step at 13px. (b) A control's used line-height is
// its own: the UA sheet carries line-height: normal on controls
// (an ancestor's line-height never reaches in), and the engine
// passes a definite line-height on the control itself to the
// host metrics, which use it for the text input, date/time and
// file heights and the textarea row height; buttons size from
// their content line and selects ignore it, as Chrome does.
// Submit inputs do not follow it either. (c) The metrics carry
// their own terms (a BorderBox flag): totals for the button,
// select, color, checkbox, radio and range kinds, content sizes
// for the rest; layout converts between the metrics' terms and
// the element's box-sizing, so an author border-box reset no
// longer collapses an auto-sized input to its content size (the
// Slashdot search field: 16 tall where Chrome measures 33; the
// reduced construction is cz below). A button with content sizes
// from that content, never from the metrics floor. In quirks
// mode an input or textarea with no author box-sizing computes
// to border-box, so specified sizes read as totals there and as
// content sizes in standards mode. (d) The textarea width is
// cols advances plus a constant 15px scroll reserve (not a line
// height), with a monospace advance lifted to the next integer
// when its fraction exceeds a half (the hinted-advance class).
// Recorded residuals, pinned as-is where exact: Chrome's input
// allowance reads 1px under the ceiling model at 11/14/15px and
// the select height reads 1px under textHeight + 4 at 16px and
// up (the integer platform-metrics class); a proportional-face
// textarea's width follows Chrome's average-width term, not the
// 0 advance.
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var s261Fetcher = new ControlMetrics261Fetcher();
    async Task<Dictionary<string, double[]>> M261(string path, string[] ids)
    {
        using var view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), s261Fetcher), s261Fetcher, networkGrant);
        await view.NavigateAsync(new Uri("http://s261.test" + path));
        view.Relayout(1280, 800);
        var idList = string.Join(",", ids.Select(id => $"\"{id}\""));
        var json = (string)view.Evaluate($"(()=>{{const ids=[{idList}];const o={{}};for(const id of ids){{const e=document.getElementById(id);if(!e){{o[id]=null;continue;}}const r=e.getBoundingClientRect();o[id]=[+r.x.toFixed(2),+r.y.toFixed(2),+r.width.toFixed(2),+r.height.toFixed(2)]}}return JSON.stringify(o)}})()");
        var result = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var property in System.Text.Json.JsonDocument.Parse(json).RootElement.EnumerateObject())
            result[property.Name] = property.Value.ValueKind == System.Text.Json.JsonValueKind.Null ? [-999, -999, -999, -999] : [property.Value[0].GetDouble(), property.Value[1].GetDouble(), property.Value[2].GetDouble(), property.Value[3].GetDouble()];
        return result;
    }
    var m261 = await M261("/std", ["ca", "cb", "cc", "cd", "ce", "cf", "cg", "ch", "ci", "cj", "ck", "cl", "cm", "cn", "co", "cp", "cq", "cr", "cs", "ct", "cu", "cv", "cw", "cx", "cy", "cz"]);
    Check(Math.Abs(m261["ca"][2] - 177) < 0.6 && Math.Abs(m261["ca"][3] - 21) < 0.6 && Math.Abs(m261["cb"][2] - 176) < 0.6,
        $"261: default text inputs measure 177 x 21 and the 13px unit is the ceiling of the x advance (ca {m261["ca"][2]} x {m261["ca"][3]}, cb w {m261["cb"][2]}, want 177 x 21 / 176)");
    Check(Math.Abs(m261["cc"][2] - 316) < 0.6 && Math.Abs(m261["cd"][2] - 158) < 0.6,
        $"261: the size attribute scales by the unit, and a monospace unit is the exact advance (size=40 w {m261["cc"][2]}, mono w {m261["cd"][2]}, want 316 / 158)");
    Check(Math.Abs(m261["ce"][3] - 36) < 0.6 && Math.Abs(m261["cf"][2] - 108) < 0.6 && Math.Abs(m261["cg"][3] - 46) < 0.6,
        $"261: in standards mode a specified size on a text input is a content size (h30 {m261["ce"][3]}, w100 {m261["cf"][2]}, h24 with 9px padding {m261["cg"][3]}, want 36 / 108 / 46)");
    Check(Math.Abs(m261["ch"][3] - 36) < 0.6 && Math.Abs(m261["ci"][3] - 21) < 0.6 && Math.Abs(m261["cj"][3] - 21) < 0.6 && Math.Abs(m261["ck"][3] - 25.98) < 0.6,
        $"261: a control's line-height is its own -- set on the control it sizes by it, an ancestor's never reaches in (input lh30 {m261["ch"][3]}, input under lh2 {m261["ci"][3]}, button under lh2 {m261["cj"][3]}, button lh1.5 {m261["ck"][3]}, want 36 / 21 / 21 / 25.98)");
    Check(Math.Abs(m261["cl"][3] - 59.31) < 0.6 && Math.Abs(m261["cm"][3] - 26.66) < 0.6 && Math.Abs(m261["cn"][3] - 32.66) < 0.6,
        $"261: the textarea row height, the file height and the date height follow the control's line-height (textarea {m261["cl"][3]}, file {m261["cm"][3]}, date {m261["cn"][3]}, want 59.31 / 26.66 / 32.66)");
    Check(Math.Abs(m261["co"][2] - 16) < 0.6 && Math.Abs(m261["co"][3] - 6) < 0.6 && Math.Abs(m261["cp"][3] - 21) < 0.6 && Math.Abs(m261["cq"][3] - 19) < 0.6 && Math.Abs(m261["cr"][3] - 19) < 0.6,
        $"261: a childless button is its UA edges alone, and submit inputs and selects do not follow line-height (button {m261["co"][2]} x {m261["co"][3]}, submit lh2 {m261["cp"][3]}, select {m261["cq"][3]} / lh2 {m261["cr"][3]}, want 16 x 6 / 21 / 19 / 19)");
    Check(Math.Abs(m261["cs"][2] - 161) < 0.6 && Math.Abs(m261["ct"][2] - 181) < 0.6 && Math.Abs(m261["cu"][2] - 221) < 0.6 && Math.Abs(m261["cv"][2] - 101) < 0.6 && Math.Abs(m261["cw"][2] - 341) < 0.6,
        $"261: textarea widths are cols advances plus the constant scroll reserve, the monospace advance quantized (12px {m261["cs"][2]}, 14px {m261["ct"][2]}, 18px {m261["cu"][2]}, cols10 {m261["cv"][2]}, cols40 {m261["cw"][2]}, want 161 / 181 / 221 / 101 / 341)");
    Check(Math.Abs(m261["cx"][3] - 19) < 0.6 && Math.Abs(m261["cy"][3] - 17) < 0.6,
        $"261: a button with content sizes from its content and the author edges, not the metrics floor (padding 0 h {m261["cx"][3]}, border 0 h {m261["cy"][3]}, want 19 / 17)");
    Check(Math.Abs(m261["cz"][3] - 33) < 0.6 && Math.Abs(m261["cz"][2] - 120) < 0.6,
        $"261: under an author border-box reset an auto-sized input keeps its edges and line (the Slashdot construction: {m261["cz"][2]} x {m261["cz"][3]}, want 120 x 33)");
    var q261 = await M261("/quirks", ["qa", "qb", "qc", "qd", "qe", "qf"]);
    Check(Math.Abs(q261["qa"][2] - 150) < 0.6 && Math.Abs(q261["qb"][3] - 30) < 0.6 && Math.Abs(q261["qc"][3] - 60) < 0.6,
        $"261: in quirks mode specified sizes on text entries read as border-box totals (w150 {q261["qa"][2]}, h30 {q261["qb"][3]}, textarea h60 {q261["qc"][3]}, want 150 / 30 / 60)");
    Check(Math.Abs(q261["qd"][2] - 158) < 0.6 && Math.Abs(q261["qe"][2] - 150) < 0.6 && Math.Abs(q261["qf"][2] - 177) < 0.6 && Math.Abs(q261["qf"][3] - 21) < 0.6,
        $"261: an author box-sizing wins in quirks mode too, and auto sizes are unchanged (content-box w {q261["qd"][2]}, border-box w {q261["qe"][2]}, default {q261["qf"][2]} x {q261["qf"][3]}, want 158 / 150 / 177 x 21)");
}
else Console.WriteLine("261: skipped (no Lexbor/JSC)");
    }
}

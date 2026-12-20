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
    // ---- 364. Blob/File endings + FormData constructors (F3) ----
    // Transcribed from FileAPI/blob/Blob-constructor-endings.html
    // (line-break conversion read back through FileReader) and
    // FileAPI/file/File-constructor-endings.html (same, plus name
    // and type), FileAPI/blob/Blob-constructor-endings.any.js (the
    // endings enum surface), FileAPI/file/send-file-form-punctuation.html
    // (DataTransfer round-trip, file input files/fakepath, multipart
    // name/filename escaping -- the echo-server leg is parked as
    // harness-limited: the rig serves static files only), and
    // xhr/formdata/constructor-formelement.html,
    // constructor-submitter.html,
    // constructor-submitter-coordinate.html (construct-from-form
    // algorithm, submitter validation, image x/y).
    internal static async Task Section364()
    {
// ---- 364. Blob/File endings + FormData constructors (F3)
    var fetch = new RecordingScriptFetcher();
    using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
    await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
    await view.RunScriptsAsync();
    view.Relayout(400, 300);

        static string BlobRead(string blobJs) =>
            "(function(){ window.__r364 = 'pending'; window.__e364 = null;"
            + " var rr = new FileReader();"
            + " rr.onload = function(){ window.__r364 = rr.result; };"
            + " rr.onerror = function(){ window.__r364 = 'ERR'; };"
            + " try { rr.readAsText(" + blobJs + "); } catch (e) { window.__r364 = 'THROW:' + e.name; }"
            + " return 'started'; })()";

        async Task<string> ReadText(string blobJs)
        {
            view.Evaluate(BlobRead(blobJs));
            for (var i = 0; i < 300 && (view.Evaluate("window.__r364") as string) == "pending"; i++)
            {
                view.PumpScriptTasks();
                await Task.Delay(10);
            }
            return view.Evaluate("window.__r364") as string ?? "null";
        }

        // Endings: transparent and unspecified leave breaks alone.
        Check(await ReadText("new Blob(['a\\rb\\nc\\r\\nd'])") == "a\rb\nc\r\nd",
            "364: transparent endings preserve CR, LF, and CRLF");
        Check(await ReadText("new Blob(['a\\rb\\nc\\r\\nd'], {endings:'transparent'})") == "a\rb\nc\r\nd",
            "364: explicit transparent endings preserve line breaks");
        // Endings: native rewrites every break (lone CR included).
        Check(await ReadText("new Blob(['\\r'], {endings:'native'})") == "\r\n",
            "364: native endings convert a lone CR");
        Check(await ReadText("new Blob(['a\\rb\\nc\\r\\nd'], {endings:'native'})") == "a\r\nb\r\nc\r\nd",
            "364: native endings convert CR, LF, and CRLF each once");
        Check(await ReadText("new Blob(['\\r\\n\\n\\r'], {endings:'native'})") == "\r\n\r\n\r\n",
            "364: native endings convert a mixed break run");
        Check(await ReadText("new Blob(['\\n\\r'], {endings:'native'})") == "\r\n\r\n",
            "364: native endings convert LFCR to two breaks");
        // File keeps name and type through the conversion.
        Check(await ReadText("new File(['a\\rb'], 'f.txt', {type: 'text/plain', endings: 'native'})") == "a\r\nb",
            "364: File constructor applies native endings to string parts");
        Check(view.Evaluate("(function(){ var f = new File(['x'], 'f.txt', {type: 'text/plain'}); return f.name + '|' + f.type + '|' + f.size; })()") as string == "f.txt|text/plain|1",
            "364: File keeps name, type, and size");
        Check(view.Evaluate("(function(){ try { new Blob([], {endings:'invalidEnumValue'}); return 'nothrow'; } catch (e) { return e.name; } })()") as string == "TypeError",
            "364: invalid endings value throws TypeError");
        Check(view.Evaluate("(function(){ try { new Blob([], {endings:'NATIVE'}); return 'nothrow'; } catch (e) { return e.name; } })()") as string == "TypeError",
            "364: endings enum is case-sensitive");
        Check(view.Evaluate("(function(){ try { new Blob([], { get endings() { throw {name:'test'}; } }); return 'nothrow'; } catch (e) { return e.name || e; } })()") as string == "test",
            "364: Blob constructor propagates endings getter exceptions");
        Check(view.Evaluate("(function(){ var got = false; new Blob([], { get endings() { got = true; } }); return got ? 'yes' : 'no'; })()") as string == "yes",
            "364: Blob constructor reads the endings property");
        // Unpaired surrogates round-trip through IDL strings.
        Check(view.Evaluate("(function(){ var s = 'submit-me-18-' + String.fromCharCode(56321); var i = document.createElement('input'); i.name = s; i.value = s; return (i.name === s && i.value === s) ? 'yes' : 'no'; })()") as string == "yes",
            "364: input name and value retain unpaired surrogates");
        Check(view.Evaluate("(function(){ var i = document.createElement('input'); i.type = 'text'; i.value = 'value\\n\\r'; return i.value === 'value' ? 'yes' : 'no:' + JSON.stringify(i.value); })()") as string == "yes",
            "364: text input value strips newlines");
        Check(view.Evaluate("(function(){ var i = document.createElement('input'); i.name = 'submit-me-\\r19\\n'; return i.name === 'submit-me-\\r19\\n' ? 'yes' : 'no'; })()") as string == "yes",
            "364: input name keeps CR and LF");
        Check(view.Evaluate("(function(){ var i = document.createElement('input'); i.value = 'v'; return (i.value === 'v' && i.getAttribute('value') === null) ? 'yes' : 'no'; })()") as string == "yes",
            "364: detached input value does not touch the default attribute");

        // Construct-from-form over the formelement fixture
        // (origin: xhr/formdata/constructor-formelement.html --
        // the WPT markup is transcribed to DOM construction
        // because the harness parser speaks only its line
        // dialect, not HTML; script assertions adapted to
        // return values).
        Check(view.Evaluate("(function(){"
            + " var form = document.createElement('form'); document.body.appendChild(form);"
            + " function mk(tag, attrs, parent) { var el = document.createElement(tag);"
            + "  for (var k in attrs) el.setAttribute(k, attrs[k]);"
            + "  (parent || form).appendChild(el); return el; }"
            + " function t(type, name, value, attrs) { var a = {type: type};"
            + "  if (name !== null) a.name = name; if (value !== null) a.value = value;"
            + "  if (attrs) for (var k in attrs) a[k] = attrs[k]; return mk('input', a); }"
            + " mk('output', {name: 'do-not-submit-me-1'});"
            + " var dl = mk('datalist', {});"
            + " mk('input', {type: 'text', name: 'do-not-submit-me-2', value: 'bad'}, dl);"
            + " var dsel = mk('select', {name: 'do-not-submit-me-3'}, dl);"
            + " mk('option', {value: 'bad', selected: ''}, dsel);"
            + " var dcb = mk('input', {type: 'checkbox', name: 'do-not-submit-me-4', checked: '', value: 'bad'}, dl);"
            + " dcb.checked = true;"
            + " t('text', 'do-not-submit-me-5', 'bad', {disabled: ''});"
            + " var fs = mk('fieldset', {disabled: ''});"
            + " mk('input', {type: 'text', name: 'do-not-submit-me-6', value: 'bad'}, fs);"
            + " mk('button', {name: 'do-not-submit-me-7'});"
            + " t('submit', 'do-not-submit-me-8', 'bad');"
            + " t('reset', 'do-not-submit-me-9', 'bad');"
            + " t('image', 'do-not-submit-me-10', 'bad');"
            + " t('checkbox', 'do-not-submit-me-11', 'on');"
            + " t('radio', 'do-not-submit-me-12', 'on');"
            + " t('text', null, 'do-not-submit-me-13');"
            + " t('text', '', 'do-not-submit-me-14');"
            + " mk('object', {name: 'do-not-submit-me-15'});"
            + " var s1 = mk('select', {name: 'select-1'});"
            + " mk('option', {value: 'do-not-submit-me-16', disabled: ''}, s1);"
            + " mk('option', {value: 'do-not-submit-me-17'}, s1);"
            + " mk('option', {value: 'do-not-submit-me-18', disabled: '', selected: ''}, s1);"
            + " var s2 = mk('select', {name: 'select-2'});"
            + " mk('option', {value: 'do-not-submit-me-19'}, s2);"
            + " mk('option', {value: 'submit-me-1', selected: ''}, s2);"
            + " var s3 = mk('select', {name: 'select-3', multiple: ''});"
            + " mk('option', {value: 'do-not-submit-me-20'}, s3);"
            + " mk('option', {value: 'submit-me-2', selected: ''}, s3);"
            + " mk('option', {value: 'do-not-submit-me-21'}, s3);"
            + " mk('option', {value: 'submit-me-3', selected: ''}, s3);"
            + " var c4 = t('checkbox', 'submit-me-4', 'checkbox-1', {checked: ''}); c4.checked = true;"
            + " var c5 = t('checkbox', 'submit-me-5', null, {checked: ''}); c5.checked = true;"
            + " var r6 = t('radio', 'submit-me-6', 'radio-1', {checked: ''}); r6.checked = true;"
            + " var r7 = t('radio', 'submit-me-7', null, {checked: ''}); r7.checked = true;"
            + " t('file', 'file-1', null);"
            + " t('text', 'submit-me-8', 'text-1');"
            + " t('text', 'submit-me-8', 'text-2');"
            + " t('search', 'submit-me-9', 'search-1');"
            + " t('url', 'submit-me-10', 'url-1');"
            + " t('hidden', 'submit-me-11', 'hidden-1');"
            + " t('password', 'submit-me-12', 'password-1');"
            + " t('number', 'submit-me-13', '11');"
            + " t('range', 'submit-me-14', '11');"
            + " t('color', 'submit-me-15', '#123456');"
            + " var ta = mk('textarea', {name: 'submit-me-16'});"
            + " ta.appendChild(document.createTextNode('textarea value\\nwith linebreaks set to LF'));"
            + " t('text', 'dirname-is-special', 'dirname-value', {dirname: 'submit-me-17'});"
            + " t('text', 'submit-me-21', null);"
            + " var input = document.createElement('input');"
            + " input.name = 'submit-me-18-' + String.fromCharCode(56321);"
            + " input.value = 'value-' + String.fromCharCode(56321);"
            + " form.appendChild(input);"
            + " var input2 = document.createElement('input');"
            + " input2.name = 'submit-me-\\r19\\n'; input2.value = 'value\\n\\r';"
            + " form.appendChild(input2);"
            + " var fd = new FormData(form);"
            + " var expected = [['select-2',['submit-me-1']],['select-3',['submit-me-2','submit-me-3']],"
            + "  ['submit-me-4',['checkbox-1']],['submit-me-5',['on']],['submit-me-6',['radio-1']],['submit-me-7',['on']],"
            + "  ['submit-me-8',['text-1','text-2']],['submit-me-9',['search-1']],['submit-me-10',['url-1']],"
            + "  ['submit-me-11',['hidden-1']],['submit-me-12',['password-1']],['submit-me-13',['11']],"
            + "  ['submit-me-14',['11']],['submit-me-15',['#123456']],"
            + "  ['submit-me-16',['textarea value\\nwith linebreaks set to LF']],"
            + "  ['dirname-is-special',['dirname-value']],['submit-me-17',['ltr']],"
            + "  ['submit-me-18-\\uFFFD',['value-\\uFFFD']],['submit-me-\\r19\\n',['value']],['submit-me-21',['']]];"
            + " for (var t of expected) {"
            + "  if (JSON.stringify(fd.getAll(t[0])) !== JSON.stringify(t[1]))"
            + "   return 'no:' + t[0] + '=' + JSON.stringify(fd.getAll(t[0])); }"
            + " if (fd.get('submit-me-13') !== '11') return 'no:get13';"
            + " if (fd.get('submit-me-15') !== '#123456') return 'no:get15';"
            + " if (fd.has('submit-me-14') !== true) return 'no:has14';"
            + " if (fd.has('missing') !== false) return 'no:hasMissing';"
            + " var fe = fd.getAll('file-1');"
            + " if (fe.length !== 1) return 'no:fileLen';"
            + " if (fe[0] !== fd.get('file-1')) return 'no:fileIdent';"
            + " if (fe[0].constructor !== File) return 'no:fileCtor';"
            + " if (fe[0].size !== 0 || fe[0].name !== '' || fe[0].type !== 'application/octet-stream') return 'no:fileMeta';"
            + " if (JSON.stringify(fd.keys()).indexOf('do-not-submit') >= 0) return 'no:excluded';"
            + " return 'yes'; })()") as string == "yes",
            "364: FormData constructs the entry set from the form (exclusions, defaults, dirname, surrogate name)");

        // Submitter validation and entries (origin:
        // xhr/formdata/constructor-submitter.html).
        Check(view.Evaluate("(function(){"
            + " var form = document.createElement('form'); form.id = 'myform364'; document.body.appendChild(form);"
            + " function tx(name, value, type) { var i = document.createElement('input');"
            + "  if (type) i.type = type; i.name = name; i.value = value; form.appendChild(i); return i; }"
            + " var n1 = tx('n1', 'v1'); tx('n3', 'v3');"
            + " var fd0 = new FormData(form, null);"
            + " if (JSON.stringify(fd0.entries()) !== JSON.stringify([['n1','v1'],['n3','v3']])) return 'no:nullsub:' + JSON.stringify(fd0.entries());"
            + " var fdU = new FormData(undefined, undefined);"
            + " if (fdU.entries().length !== 0) return 'no:undef';"
            + " var named = document.createElement('button');"
            + " named.setAttribute('name', 'named'); named.setAttribute('value', 'GO'); form.appendChild(named);"
            + " var fd1 = new FormData(form, named);"
            + " if (JSON.stringify(fd1.entries()) !== JSON.stringify([['n1','v1'],['n3','v3'],['named','GO']]))"
            + "  return 'no:named:' + JSON.stringify(fd1.entries());"
            + " var outer = document.createElement('button');"
            + " outer.setAttribute('name', 'outerNamed'); outer.setAttribute('value', 'GO');"
            + " outer.setAttribute('form', 'myform364'); document.body.appendChild(outer);"
            + " var fdO = new FormData(form, outer);"
            + " if (JSON.stringify(fdO.entries()) !== JSON.stringify([['outerNamed','GO'],['n1','v1'],['n3','v3']]))"
            + "  return 'no:outer:' + JSON.stringify(fdO.entries());"
            + " var un = document.createElement('button'); form.appendChild(un);"
            + " if (JSON.stringify(new FormData(form, un).entries()).length === 0) return 'no:unnamedEmpty';"
            + " try { new FormData(form, n1); return 'no:t1'; }"
            + " catch (e) { if (e.name !== 'TypeError') return 'no:t1name:' + e.name; }"
            + " var other = document.createElement('form'); document.body.appendChild(other);"
            + " var un2 = document.createElement('button'); un2.name = 'u2'; other.appendChild(un2);"
            + " try { new FormData(form, un2); return 'no:t2'; }"
            + " catch (e) { if (e.name !== 'NotFoundError') return 'no:t2name:' + e.name; }"
            + " return 'yes'; })()") as string == "yes",
            "364: submitter validation (null, unnamed, TypeError, NotFoundError) and tree-order entries");
        Check(view.Evaluate("(function(){"
            + " var form = document.createElement('form'); document.body.appendChild(form);"
            + " function tx(name, value) { var i = document.createElement('input'); i.name = name; i.value = value; form.appendChild(i); return i; }"
            + " tx('n1', 'v1'); tx('n3', 'v3');"
            + " var img = document.createElement('input'); img.type = 'image'; img.name = 'namedImage'; form.appendChild(img);"
            + " img.click();"
            + " var fd = new FormData(form, img);"
            + " var want = JSON.stringify([['n1','v1'],['n3','v3'],['namedImage.x','0'],['namedImage.y','0']]);"
            + " if (JSON.stringify(fd.entries()) !== want) return 'no:click:' + JSON.stringify(fd.entries());"
            + " var img2 = document.createElement('input'); img2.type = 'image'; img2.name = 'unact'; form.appendChild(img2);"
            + " var fd2 = new FormData(form, img2);"
            + " if (fd2.get('unact.x') !== '0' || fd2.get('unact.y') !== '0') return 'no:unact';"
            + " var img3 = document.createElement('input'); img3.type = 'image'; form.appendChild(img3);"
            + " var fd3 = new FormData(form, img3);"
            + " if (fd3.get('x') !== '0' || fd3.get('y') !== '0') return 'no:unnamedxy';"
            + " return 'yes'; })()") as string == "yes",
            "364: image submitter contributes x/y (activated, unactivated, unnamed)");
        view.Relayout(800, 600);
        Check(view.Evaluate("(function(){"
            + " var form = document.createElement('form'); document.body.appendChild(form);"
            + " var img = document.createElement('input'); img.type = 'image'; img.name = 'im';"
            + " img.style.width = '100px'; img.style.height = '100px'; form.appendChild(img);"
            + " var r = img.getBoundingClientRect();"
            + " var cx = Math.round((r.left + r.right) / 7);"
            + " var cy = Math.round((r.top + r.bottom) / 4);"
            + " var got = null;"
            + " form.addEventListener('submit', function(e){ e.preventDefault();"
            + "  var fd = new FormData(form, img); got = [fd.get('im.x'), fd.get('im.y')]; });"
            + " img.dispatchEvent(new MouseEvent('click', {bubbles: true, clientX: cx, clientY: cy}));"
            + " return (got && got[0] === String(cx) && got[1] === String(cy)) ? 'yes' : 'no:' + JSON.stringify(got); })()") as string == "yes",
            "364: dispatched click coordinates flow to image submitter x/y");

        // DataTransfer round-trip, file input files, and the
        // fakepath (origin: send-file-form-punctuation.html; the
        // server-echo leg is parked -- see the multipart pin below
        // for the byte-exact serialization half).
        Check(view.Evaluate("(function(){"
            + " var dt = new DataTransfer();"
            + " if (dt.files.length !== 0) return 'no:empty';"
            + " dt.items.add(new File(['abc'], 'a.txt', {type: 'text/plain'}));"
            + " if (dt.files.length !== 1 || dt.files[0].name !== 'a.txt') return 'no:dt';"
            + " if (dt.files.item(0).size !== 3) return 'no:item';"
            + " var fi = document.createElement('input'); fi.type = 'file'; fi.name = 'f';"
            + " document.body.appendChild(fi);"
            + " fi.files = dt.files;"
            + " if (fi.files.length !== 1 || fi.files[0].name !== 'a.txt') return 'no:assign';"
            + " if (fi.value.split(/[\\\\/]/).pop() !== 'a.txt') return 'no:value:' + fi.value;"
            + " fi.value = 'C:\\\\fakepath\\\\b.txt';"
            + " if (fi.value !== 'C:\\\\fakepath\\\\a.txt') return 'no:setvalue:' + fi.value;"
            + " return 'yes'; })()") as string == "yes",
            "364: DataTransfer items/files, file input files assignment, fakepath value (non-empty set is a no-op with a selection)");

        // Multipart serialization byte-exactness through a real
        // fetch POST (the helper's escaping rules; the loopback is
        // the RecordingFetcher, which captures the bytes -- the
        // rig's static server cannot run the echo endpoint).
        // The view navigates to a same-origin URL first: the
        // fetch layer resolves against the page URL.
        await view.NavigateAsync(new Uri("https://post364.test/"));
        await view.RunScriptsAsync();
        view.Evaluate("(function(){"
            + " var fd = new FormData();"
            + " fd.append('a\"b', 'x\\ny');"
            + " fd.append('c\\rd', 'v');"
            + " fd.append('f', new File(['data'], 'f\"e\\rf.txt', {type: 'text/plain'}));"
            + " window.__post364 = 'pending';"
            + " fetch('https://post364.test/post', {method: 'POST', body: fd})"
            + "  .then(function(r){ return r.text(); })"
            + "  .then(function(t){ window.__post364 = t; }, function(e){ window.__post364 = 'ERR:' + e; });"
            + " return 'sent'; })()");
        for (var i = 0; i < 300 && (view.Evaluate("window.__post364") as string) == "pending"; i++)
        {
            view.PumpScriptTasks();
            await Task.Delay(10);
        }
        Check((view.Evaluate("window.__post364") as string) == "text:landed",
            "364: fetch POST with FormData body round-trips");
        {
            var posted = fetch.Requests.LastOrDefault(r => r.Method == "POST");
            Check(posted != default && posted.ContentType is not null && posted.ContentType.StartsWith("multipart/form-data; boundary=", StringComparison.Ordinal),
                "364: fetch POST sends multipart content type");
            if (posted.ContentType is { } contentType)
            {
                var boundary = contentType.Substring("multipart/form-data; boundary=".Length);
                var body = posted.Body ?? "";
                var expected = "--" + boundary + "\r\n"
                    + "Content-Disposition: form-data; name=\"a%22b\"\r\n\r\nx\r\ny\r\n"
                    + "--" + boundary + "\r\n"
                    + "Content-Disposition: form-data; name=\"c%0Dd\"\r\n\r\nv\r\n"
                    + "--" + boundary + "\r\n"
                    + "Content-Disposition: form-data; name=\"f\"; filename=\"f%22e%0Df.txt\"\r\n"
                    + "Content-Type: text/plain\r\n\r\ndata\r\n"
                    + "--" + boundary + "--\r\n";
                Check(body == expected, "364: multipart escaping is byte-exact (quotes, CR, LF)");
            }
            else Check(false, "364: multipart escaping is byte-exact (quotes, CR, LF)");
        }

        Console.WriteLine("Browser F3 blob/file/formdata checks passed");
    }

    // ---- 379. FormData filename gate + formdata event (G6) ----
    // Transcribed from xhr/formdata/append-formelement.html,
    // set-formelement.html (the filename option is Blob-only)
    // and xhr/formdata.html (construction and submission fire
    // formdata; reentrant construction throws).
    internal static async Task Section379()
    {
        var fetch379 = new RecordingScriptFetcher();
        using var view379 = new BrowserPageView(new BrowserSession(new FakeParser(), fetch379), fetch379, pageCapabilities: networkGrant);
        await view379.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
        await view379.RunScriptsAsync();
        string F379(string s) => view379.Evaluate(s) as string ?? "";
        bool B379(string s) => F379(s) == "yes";
        Check(B379("(function(){ var fd = new FormData(); try { fd.append('a', 'b', 'c'); return 'no'; } catch (e) { return e.name === 'TypeError' && !fd.has('a') ? 'yes' : 'no:' + e.name; } })()"),
            "379: append with a string value and a filename throws TypeError and adds nothing (append-formelement origin)");
        Check(B379("(function(){ var fd = new FormData(); try { fd.set('a', 'b', 'c'); return 'no'; } catch (e) { return e.name === 'TypeError' && !fd.has('a') ? 'yes' : 'no:' + e.name; } })()"),
            "379: set with a string value and a filename throws TypeError and adds nothing (set-formelement origin)");
        Check(B379("(function(){ var fd = new FormData(); var t = ''; try { fd.append('a', new URLSearchParams(), 'c'); t = 'no'; } catch (e) { t = e.name; } fd.append('b', new Blob(['v'], { type: 'text/plain' }), 'f.txt'); fd.append('c', 'plain'); return t === 'TypeError' && fd.get('b') instanceof Blob && fd.get('c') === 'plain' ? 'yes' : 'no:' + t; })()"),
            "379: a platform-object value with a filename throws, while Blob-with-filename and plain appends work");
        Check(B379("(function(){ var form = document.createElement('form'); form.innerHTML = '<input name=n1 value=v1>'; document.body.appendChild(form); var seen = null, during = null, type = null; form.addEventListener('formdata', function(e){ e.formData.append('h1', 'vh1'); seen = e.formData; during = e.formData.get('h1'); type = e.type; }); var fd = new FormData(form); var ok = type === 'formdata' && during === 'vh1' && fd.get('h1') === 'vh1' && fd.get('n1') === 'v1'; form.remove(); return ok ? 'yes' : 'no'; })()"),
            "379: construction fires formdata with a shared entry list (formdata.html origin)");
        Check(B379("(function(){ var form = document.createElement('form'); form.innerHTML = '<input name=n1 value=v1>'; document.body.appendChild(form); var seen = null; form.addEventListener('formdata', function(e){ seen = e.formData; }); var fd = new FormData(form); var diff = fd !== seen; seen.append('later-key', 'later-value'); var diverged = !fd.has('later-key'); form.remove(); return diff && diverged ? 'yes' : 'no'; })()"),
            "379: the event's formData is a different object that diverges after dispatch");
        Check(B379("(function(){ var form = document.createElement('form'); form.innerHTML = '<input name=n11 value=v11>'; document.body.appendChild(form); var counter = 0, err = null; form.addEventListener('formdata', function(e){ counter++; try { new FormData(e.target); } catch (ex) { err = ex.name; } }); new FormData(form); var ok = counter === 1 && err === 'InvalidStateError'; form.remove(); return ok ? 'yes' : 'no'; })()"),
            "379: reentrant construction in the handler throws InvalidStateError and fires exactly once");
        Check(B379("(function(){ var fd = new FormData(); var fired = 0; var form = document.createElement('form'); form.innerHTML = '<input name=n value=v>'; document.body.appendChild(form); form.addEventListener('formdata', function(){ fired++; }); new FormData(); var ok = fired === 0 && fd.entries().length === 0; form.remove(); return ok ? 'yes' : 'no'; })()"),
            "379: constructing without a form fires no event and stays empty");
        Check(B379("(function(){ var form = document.createElement('form'); form.innerHTML = '<input name=n11 value=v11>'; document.body.appendChild(form); var counter = 0; form.addEventListener('formdata', function(){ counter++; }); new FormData(form); form.submit(); return counter === 2 ? 'yes' : 'no:' + counter; })()"),
            "379: form.submit() constructs the entry list and fires formdata");
        Check(B379("(function(){ var before = window.location.href; var form = document.createElement('form'); form.action = '/common/blank.html'; form.target = 'frame379'; form.innerHTML = '<input name=q value=1>'; document.body.appendChild(form); var counter = 0; form.addEventListener('formdata', function(){ counter++; }); form.submit(); var ok = counter === 1 && window.location.href === before; form.remove(); return ok ? 'yes' : 'no'; })()"),
            "379: a named-frame submit still fires formdata but the response navigation is dropped (F8 pilot)");
        Console.WriteLine("Browser G6 formdata checks passed");
    }
}

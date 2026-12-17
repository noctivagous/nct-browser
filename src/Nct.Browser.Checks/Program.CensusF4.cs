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
    // ---- 365. DOM reflection remainder (F4) ----
    // Transcribed from html/dom/aria-element-reflection.html
    // (element-reference reflection for the eight members; the
    // singular ariaErrorMessageElement is asserted ABSENT),
    // html/dom/documents/dom-tree-accessors/Document.body.html
    // (getter/setter semantics on detached and page documents),
    // and dom/attributes-are-nodes.html (Attr-is-Node plus the
    // HierarchyRequestError mutation guards). Window named-property
    // access (bare id-globals) is pinned alongside the aria
    // reflection: every recorded aria failure dies on its first
    // bare global, so the pins prove both the reflection and the
    // globals that let the file's assertions run. Fixture markup
    // is transcribed to DOM construction (the harness parser
    // speaks only its line dialect); script assertions adapted
    // to return values.
    internal static async Task Section365()
    {
        var fetch = new RecordingScriptFetcher();
        using var view = new BrowserPageView(new BrowserSession(new FakeParser(), fetch), fetch, pageCapabilities: networkGrant);
        await view.LoadBytesAsync(Encoding.UTF8.GetBytes("text:page"));
        await view.RunScriptsAsync();
        view.Relayout(400, 300);

        static string Yn(string expr) => "(function(){ try { return (" + expr + ") ? 'yes' : 'no'; } catch (e) { return 'THROW:' + (e && e.name || e); } })()";
        string Eval(string expr) => view.Evaluate(Yn(expr)) as string ?? "null";

        // ---- Aria element reflection: singular ----
        Check(Eval("(function(){ var p = document.createElement('div'); p.id = 'f4act';"
            + " p.setAttribute('aria-activedescendant', 'x'); document.body.appendChild(p);"
            + " return p.ariaActiveDescendantElement === null; })()") == "yes",
            "365: unresolvable singular content id reads null");
        Check(Eval("(function(){ var p = document.getElementById('f4act');"
            + " var o = document.createElement('div'); o.id = 'f4i1'; p.appendChild(o);"
            + " p.setAttribute('aria-activedescendant', 'f4i1');"
            + " return p.ariaActiveDescendantElement === o; })()") == "yes",
            "365: parsed singular content resolves the element");
        Check(Eval("(function(){ var p = document.getElementById('f4act');"
            + " return p.ariaActiveDescendantElement === p.ariaActiveDescendantElement; })()") == "yes",
            "365: singular getter is SameValue across reads");
        Check(Eval("(function(){ var p = document.getElementById('f4act');"
            + " var o2 = document.createElement('div'); o2.id = 'f4i2'; p.appendChild(o2);"
            + " p.setAttribute('aria-activedescendant', 'f4i2');"
            + " return p.ariaActiveDescendantElement === o2; })()") == "yes",
            "365: setting the content attribute updates the singular reference");
        Check(Eval("(function(){ var p = document.getElementById('f4act'); var o = document.getElementById('f4i1');"
            + " p.ariaActiveDescendantElement = o;"
            + " return p.ariaActiveDescendantElement === o && p.getAttribute('aria-activedescendant') === ''; })()") == "yes",
            "365: IDL set resolves and writes empty-string content");
        Check(Eval("(function(){ var p = document.getElementById('f4act');"
            + " p.ariaActiveDescendantElement = null;"
            + " return p.ariaActiveDescendantElement === null && p.hasAttribute('aria-activedescendant') === false; })()") == "yes",
            "365: IDL null clears the slot and removes the content attribute");
        Check(Eval("(function(){ var p = document.getElementById('f4act');"
            + " p.setAttribute('aria-activedescendant', 'no-such-id');"
            + " return p.getAttribute('aria-activedescendant') === 'no-such-id' && p.ariaActiveDescendantElement === null; })()") == "yes",
            "365: non-DOM content keeps the attribute and nulls the reference");
        Check(Eval("(function(){ var p = document.createElement('div'); p.id = 'f4dup'; document.body.appendChild(p);"
            + " var a = document.createElement('div'); a.id = 'f4dupid'; p.appendChild(a);"
            + " var b = document.createElement('div'); b.id = 'f4dupid'; p.appendChild(b);"
            + " p.setAttribute('aria-activedescendant', 'f4dupid');"
            + " a.removeAttribute('id'); b.setAttribute('id', 'f4dupid');"
            + " return p.ariaActiveDescendantElement === b; })()") == "yes",
            "365: content resolution follows the first element in tree order");
        Check(Eval("(function(){ var p = document.createElement('div'); p.id = 'f4del'; document.body.appendChild(p);"
            + " var c = document.createElement('div'); c.id = 'f4delc'; p.appendChild(c);"
            + " p.setAttribute('aria-activedescendant', 'f4delc');"
            + " p.removeChild(c);"
            + " return p.getAttribute('aria-activedescendant') === 'f4delc' && p.ariaActiveDescendantElement === null; })()") == "yes",
            "365: deleting a content-set element nulls the getter, keeps the attribute");
        Check(Eval("(function(){ var p = document.getElementById('f4del');"
            + " var d = document.createElement('div'); d.id = 'f4deld'; p.appendChild(d);"
            + " p.ariaActiveDescendantElement = d;"
            + " p.removeChild(d);"
            + " return p.ariaActiveDescendantElement === null && p.getAttribute('aria-activedescendant') === ''; })()") == "yes",
            "365: deleting an IDL-set element nulls the getter, keeps empty content");
        Check(Eval("(function(){ var p = document.createElement('div'); p.id = 'f4chg'; document.body.appendChild(p);"
            + " var c = document.createElement('div'); c.id = 'f4chgid'; p.appendChild(c);"
            + " p.setAttribute('aria-activedescendant', 'f4chgid');"
            + " c.setAttribute('id', 'f4chgnew');"
            + " var contentNull = p.ariaActiveDescendantElement === null;"
            + " p.ariaActiveDescendantElement = c;"
            + " c.setAttribute('id', 'f4chgnewer');"
            + " return contentNull && p.ariaActiveDescendantElement === c && p.getAttribute('aria-activedescendant') === ''; })()") == "yes",
            "365: id change drops content resolution but keeps the explicit reference");
        // Shadow and cross-document scope.
        Check(Eval("(function(){ var host = document.createElement('div'); host.id = 'f4sh'; document.body.appendChild(host);"
            + " var root = host.attachShadow({mode: 'open'});"
            + " var link = document.createElement('a'); root.appendChild(link);"
            + " var light = document.createElement('p'); light.id = 'f4light'; document.body.appendChild(light);"
            + " var cross = light.ariaActiveDescendantElement;"
            + " light.ariaActiveDescendantElement = link;"
            + " var blocked = light.ariaActiveDescendantElement === null;"
            + " link.ariaActiveDescendantElement = light;"
            + " return cross === null && blocked && link.ariaActiveDescendantElement === light && link.getAttribute('aria-activedescendant') === ''; })()") == "yes",
            "365: shadow-descendant reference blocked, lighter-scope reference allowed");
        Check(Eval("(function(){ var p = document.createElement('div'); p.id = 'f4from'; document.body.appendChild(p);"
            + " var s = document.createElement('span'); s.setAttribute('id', 'f4tospan');"
            + " p.ariaActiveDescendantElement = s;"
            + " var before = p.ariaActiveDescendantElement === null && p.getAttribute('aria-activedescendant') === '';"
            + " p.appendChild(s);"
            + " return before && p.ariaActiveDescendantElement === s; })()") == "yes",
            "365: detached reference hidden until inserted, then exposed");
        Check(Eval("(function(){ var host = document.createElement('div'); host.id = 'f4xdoc'; document.body.appendChild(host);"
            + " var other = document.implementation.createHTMLDocument('other');"
            + " var s = other.createElement('span'); other.body.appendChild(s);"
            + " host.ariaActiveDescendantElement = s;"
            + " var blocked = host.ariaActiveDescendantElement === null;"
            + " host.appendChild(s);"
            + " return blocked && host.ariaActiveDescendantElement === s; })()") == "yes",
            "365: cross-document reference hidden until moved in");
        Check(Eval("(function(){ var other = document.implementation.createHTMLDocument('other2');"
            + " var d = other.createElement('div'); var s = other.createElement('span');"
            + " d.appendChild(s); other.body.appendChild(d);"
            + " d.ariaActiveDescendantElement = s;"
            + " var same = d.ariaActiveDescendantElement === s;"
            + " document.body.appendChild(document.adoptNode(d));"
            + " return same && d.ariaActiveDescendantElement === s; })()") == "yes",
            "365: adopting an element keeps references");
        Check(Eval("(function(){ var p = document.createElement('div'); p.id = 'f4reph'; document.body.appendChild(p);"
            + " var host = document.createElement('div'); document.body.appendChild(host);"
            + " var root = host.attachShadow({mode: 'open'});"
            + " var el = document.createElement('span'); el.id = 'f4repel'; p.appendChild(el);"
            + " p.ariaActiveDescendantElement = el;"
            + " root.appendChild(el);"
            + " var hidden = p.ariaActiveDescendantElement === null;"
            + " p.appendChild(el);"
            + " return hidden && p.ariaActiveDescendantElement === el; })()") == "yes",
            "365: reparent into shadow hides the reference, move back restores it");
        // TypeError matrix (badInputValues).
        Check(Eval("(function(){ var b = document.createElement('div'); document.body.appendChild(b);"
            + " var r = [];"
            + " try { b.ariaActiveDescendantElement = 's'; } catch (e) { r.push(e.name); }"
            + " try { b.ariaActiveDescendantElement = 1; } catch (e) { r.push(e.name); }"
            + " try { b.ariaActiveDescendantElement = [b]; } catch (e) { r.push(e.name); }"
            + " try { b.ariaControlsElements = 's'; } catch (e) { r.push(e.name); }"
            + " try { b.ariaControlsElements = 1; } catch (e) { r.push(e.name); }"
            + " try { b.ariaControlsElements = [1]; } catch (e) { r.push(e.name); }"
            + " try { b.ariaControlsElements = b; } catch (e) { r.push(e.name); }"
            + " return r.length === 7 && r.every(function(x){ return x === 'TypeError'; }); })()") == "yes",
            "365: wrong-type sets throw TypeError");
        Check(Eval("(function(){ return ('ariaErrorMessageElement' in document.createElement('div')) === false; })()") == "yes",
            "365: singular ariaErrorMessageElement is not defined");
        // ---- Aria element reflection: FrozenArray members ----
        Check(Eval("(function(){ var s = document.createElement('span'); s.id = 'f4err'; document.body.appendChild(s);"
            + " var i = document.createElement('input'); i.id = 'f4time'; document.body.appendChild(i);"
            + " i.setAttribute('aria-errormessage', 'f4err');"
            + " var els = i.ariaErrorMessageElements;"
            + " var e = document.createElement('input'); e.setAttribute('aria-errormessage', ''); document.body.appendChild(e);"
            + " var w = document.createElement('input'); w.setAttribute('aria-errormessage', ' '); document.body.appendChild(w);"
            + " var m = document.createElement('input'); document.body.appendChild(m);"
            + " return els.length === 1 && els[0] === s && e.ariaErrorMessageElements.length === 0"
            + "  && w.ariaErrorMessageElements.length === 0 && m.ariaErrorMessageElements === null; })()") == "yes",
            "365: arrays parse content, empty reads [], missing reads null");
        Check(Eval("(function(){ var i = document.getElementById('f4time'); var s = document.getElementById('f4err');"
            + " i.ariaErrorMessageElements = [s];"
            + " var a = i.ariaErrorMessageElements;"
            + " return i.getAttribute('aria-errormessage') === '' && a.length === 1 && a[0] === s"
            + "  && a === i.ariaErrorMessageElements && Object.isFrozen(a); })()") == "yes",
            "365: array IDL set writes empty content, caches frozen SameValue array");
        Check(Eval("(function(){ var i = document.getElementById('f4time');"
            + " i.ariaErrorMessageElements = [];"
            + " var a = i.ariaErrorMessageElements;"
            + " return a.length === 0 && i.getAttribute('aria-errormessage') === '' && a === i.ariaErrorMessageElements; })()") == "yes",
            "365: array IDL set [] keeps empty content and reads []");
        Check(Eval("(function(){ var i = document.getElementById('f4time'); var s = document.getElementById('f4err');"
            + " i.ariaErrorMessageElements = [s];"
            + " i.removeAttribute('aria-errormessage');"
            + " var nulled = i.ariaErrorMessageElements === null && i.hasAttribute('aria-errormessage') === false;"
            + " i.setAttribute('aria-errormessage', 'f4err');"
            + " var back = i.ariaErrorMessageElements.length === 1;"
            + " i.ariaErrorMessageElements = null;"
            + " return nulled && back && i.ariaErrorMessageElements === null && i.hasAttribute('aria-errormessage') === false; })()") == "yes",
            "365: content removal clears explicit, IDL null removes content");
        Check(Eval("(function(){ var a = document.createElement('a'); a.id = 'f4link1'; document.body.appendChild(a);"
            + " var p1 = document.createElement('div'); p1.id = 'f4panel1'; document.body.appendChild(p1);"
            + " var p2 = document.createElement('div'); p2.id = 'f4panel2'; document.body.appendChild(p2);"
            + " a.setAttribute('aria-controls', 'f4panel1 f4panel2');"
            + " var got = a.ariaControlsElements;"
            + " return got.length === 2 && got[0] === p1 && got[1] === p2; })()") == "yes",
            "365: multi-token content resolves in order");
        Check(Eval("(function(){ var h = document.createElement('h2'); h.id = 'f4head';"
            + " h.setAttribute('aria-flowto', 'f4art1 f4art2'); document.body.appendChild(h);"
            + " return h.ariaFlowToElements.length === 0; })()") == "yes",
            "365: unresolvable content tokens resolve to []");
        Check(Eval("(function(){ var host = document.createElement('div'); host.id = 'f4ldh'; document.body.appendChild(host);"
            + " var root = host.attachShadow({mode: 'open'});"
            + " var c1 = document.createElement('article'); c1.setAttribute('id', 'f4sc1'); root.appendChild(c1);"
            + " var t1 = document.createElement('p'); t1.id = 'f4lt1'; document.body.appendChild(t1);"
            + " var t2 = document.createElement('p'); t2.id = 'f4lt2'; document.body.appendChild(t2);"
            + " host.setAttribute('aria-flowto', 'f4sc1');"
            + " var hidden = host.ariaFlowToElements.length === 0;"
            + " host.ariaFlowToElements = [c1, t1, t2];"
            + " var got = host.ariaFlowToElements;"
            + " return hidden && got.length === 2 && got[0] === t1 && got[1] === t2 && host.getAttribute('aria-flowto') === ''; })()") == "yes",
            "365: IDL arrays drop invalid-scope members, keep content empty");
        Check(Eval("(function(){ var c = document.createElement('div'); c.id = 'f4cash'; document.body.appendChild(c);"
            + " var e1 = document.createElement('div'); e1.id = 'f4ce1'; document.body.appendChild(e1);"
            + " var e2 = document.createElement('div'); e2.id = 'f4ce2'; document.body.appendChild(e2);"
            + " c.ariaControlsElements = [e1, e2];"
            + " var a1 = c.ariaControlsElements;"
            + " c.ariaDescribedByElements = [e1];"
            + " var same = c.ariaControlsElements === a1;"
            + " c.ariaControlsElements = [e2];"
            + " var a2 = c.ariaControlsElements;"
            + " return same && a2.length === 1 && a2[0] === e2 && a2 !== a1; })()") == "yes",
            "365: array cache is per-attribute and refreshes on change");
        // ---- Window named-property access (bare id-globals) ----
        Check(Eval("(function(){ var d = document.createElement('div'); d.id = 'f4named'; document.body.appendChild(d);"
            + " return f4named === d && f4named === document.getElementById('f4named'); })()") == "yes",
            "365: bare id-global resolves the element");
        Check(Eval("(function(){ var d = document.createElement('div'); document.body.appendChild(d);"
            + " d.setAttribute('id', 'f4late');"
            + " var same = f4late === d;"
            + " d.setAttribute('id', 'f4later');"
            + " return same && f4later === d && typeof f4late === 'undefined'; })()") == "yes",
            "365: late id assignment installs the global, rename re-resolves");
        Check(Eval("(function(){ var d = document.getElementById('f4named');"
            + " d.remove();"
            + " return typeof f4named === 'undefined' && document.getElementById('f4named') === null; })()") == "yes",
            "365: removal drops the named reference");
        Check(Eval("(function(){ var host = document.createElement('div'); host.id = 'f4nsh'; document.body.appendChild(host);"
            + " var root = host.attachShadow({mode: 'open'});"
            + " var inner = document.createElement('span'); inner.id = 'f4shadowid'; root.appendChild(inner);"
            + " return typeof f4shadowid === 'undefined'; })()") == "yes",
            "365: shadow-tree ids are not window named properties");
        Check(Eval("(function(){ var d = document.createElement('div'); d.id = 'f4loc'; document.body.appendChild(d);"
            + " return typeof location !== 'undefined' && location !== d && document.getElementById('f4loc') === d; })()") == "yes",
            "365: existing globals win over named access");
        // ---- Document.body getter ----
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " return doc.body === null; })()") == "yes",
            "365: childless detached document reads null body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement); doc.appendChild(doc.createElement('html'));"
            + " return doc.body === null; })()") == "yes",
            "365: childless html element reads null body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElement('html'));"
            + " var b = html.appendChild(doc.createElement('body'));"
            + " html.appendChild(doc.createElement('frameset'));"
            + " return doc.body === b; })()") == "yes",
            "365: body followed by frameset reads the body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElement('html'));"
            + " var f = html.appendChild(doc.createElement('frameset'));"
            + " html.appendChild(doc.createElement('body'));"
            + " return doc.body === f; })()") == "yes",
            "365: frameset followed by body reads the frameset");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElementNS('http://example.org/test', 'html'));"
            + " html.appendChild(doc.createElement('body')); html.appendChild(doc.createElement('frameset'));"
            + " return doc.body === null; })()") == "yes",
            "365: non-HTML html root reads null body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElement('html'));"
            + " html.appendChild(doc.createElementNS('http://example.org/test', 'body'));"
            + " var b = html.appendChild(doc.createElement('body'));"
            + " return doc.body === b; })()") == "yes",
            "365: non-HTML body is skipped for the body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElement('html'));"
            + " var x = html.appendChild(doc.createElement('x'));"
            + " x.appendChild(doc.createElement('body'));"
            + " var b = html.appendChild(doc.createElement('body'));"
            + " return doc.body === b; })()") == "yes",
            "365: nested-only body is skipped for the body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement); doc.appendChild(doc.createElement('body'));"
            + " return doc.body === null; })()") == "yes",
            "365: root-level body reads null");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement); doc.appendChild(doc.createElementNS('http://example.org/test', 'frameset'));"
            + " return doc.body === null; })()") == "yes",
            "365: non-HTML root frameset reads null");
        Check(Eval("(function(){ return document.body !== null && (document.body instanceof HTMLBodyElement) && document.body.tagName === 'BODY'; })()") == "yes",
            "365: existing page document keeps its body");
        // ---- Document.body setter ----
        Check(Eval("(function(){ var before = document.body; var name = 'nothing';"
            + " try { document.body = 'text'; } catch (e) { name = e.name; }"
            + " return name === 'TypeError' && document.body === before; })()") == "yes",
            "365: string body assignment throws TypeError, body unchanged");
        Check(Eval("(function(){ var before = document.body; var name = 'nothing';"
            + " try { document.body = document.createElement('div'); } catch (e) { name = e.name; }"
            + " return name === 'HierarchyRequestError' && document.body === before; })()") == "yes",
            "365: div body assignment throws HierarchyRequestError, body unchanged");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement); var name = 'nothing';"
            + " try { doc.body = doc.createElement('body'); } catch (e) { name = e.name; }"
            + " return name === 'HierarchyRequestError' && doc.body === null; })()") == "yes",
            "365: body assignment with no root throws HierarchyRequestError");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument();"
            + " var nb = doc.createElement('body'); doc.body = nb;"
            + " return doc.body === nb; })()") == "yes",
            "365: body assignment replaces the default body by identity");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument();"
            + " var nf = doc.createElement('frameset'); doc.body = nf;"
            + " return doc.body === nf; })()") == "yes",
            "365: frameset assignment replaces the default body");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElement('html'));"
            + " var f = html.appendChild(doc.createElement('frameset'));"
            + " var b = doc.createElement('body'); doc.body = b;"
            + " return f.parentNode === null && doc.body === b; })()") == "yes",
            "365: body assignment replaces an existing frameset");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement);"
            + " var html = doc.appendChild(doc.createElement('html'));"
            + " var b = html.appendChild(doc.createElement('body'));"
            + " var f1 = html.appendChild(doc.createElement('frameset'));"
            + " var f2 = doc.createElement('frameset'); doc.body = f2;"
            + " return b.parentNode === null && f1.parentNode === html && doc.body === f2 && f2.nextSibling === f1; })()") == "yes",
            "365: frameset assignment replaces the first body, keeps the second");
        Check(Eval("(function(){ var doc = document.implementation.createHTMLDocument('');"
            + " doc.removeChild(doc.documentElement); doc.appendChild(doc.createElement('test'));"
            + " var nb = doc.createElement('body'); doc.body = nb;"
            + " return doc.documentElement.firstChild === nb && doc.body === null; })()") == "yes",
            "365: body assignment under a test root inserts but still reads null");
        // ---- Attr-is-Node ----
        Check(Eval("(function(){ var a = document.createAttribute('f4attr');"
            + " return (a instanceof Node) && (a instanceof Attr) && (a instanceof EventTarget); })()") == "yes",
            "365: attribute instances are Nodes, Attrs, and EventTargets");
        Check(Eval("(function(){ return Attr.prototype instanceof Node; })()") == "yes",
            "365: Attr.prototype is instanceof Node");
        Check(Eval("(function(){ var p = document.createElement('div'); document.body.appendChild(p);"
            + " var t = document.createElement('span'); p.appendChild(t);"
            + " var a = document.createAttribute('f4x'); var r = [];"
            + " try { p.appendChild(a); } catch (e) { r.push(e instanceof DOMException ? e.name + ':' + e.code : 'notdom:' + (e && e.name)); }"
            + " try { p.replaceChild(a, t); } catch (e) { r.push(e instanceof DOMException ? e.name + ':' + e.code : 'notdom:' + (e && e.name)); }"
            + " try { p.insertBefore(a, t); } catch (e) { r.push(e instanceof DOMException ? e.name + ':' + e.code : 'notdom:' + (e && e.name)); }"
            + " return r.length === 3 && r[0] === 'HierarchyRequestError:3' && r[1] === 'HierarchyRequestError:3' && r[2] === 'HierarchyRequestError:3'; })()") == "yes",
            "365: append/replace/insert of an Attr throw HierarchyRequestError DOMExceptions");
        Check(Eval("(function(){ var p = document.createElement('div'); document.body.appendChild(p);"
            + " var t = document.createElement('span'); p.appendChild(t);"
            + " var a = document.createAttribute('f4y');"
            + " try { p.appendChild(a); } catch (e) { }"
            + " return p.childNodes.length === 1 && p.firstChild === t; })()") == "yes",
            "365: failed Attr append leaves the tree unchanged");
        Check(Eval("(function(){ var p = document.createElement('div'); document.body.appendChild(p);"
            + " var t = document.createElement('span'); var r = p.appendChild(t);"
            + " return r === t && p.firstChild === t; })()") == "yes",
            "365: the Attr guard does not break the normal append path");
    }
}

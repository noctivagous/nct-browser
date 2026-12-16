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

sealed class NC145Fetcher : PageFetcher
{
    private const string Html = "<html><head></head><body>"
        + "<div id=\"outer\" class=\"wrap\"><button id=\"button\" class=\"style-scope yt-icon-button\"><span id=\"ic\"></span></button></div>"
        + "<template id=\"tpl\"><button id=\"stamped\" class=\"style-scope yt-icon-button\"></button></template>"
        + "<div id=\"host\"></div>"
        + "</body></html>";

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes(Html)));
}

internal partial class Program
{

    // ---- 123. NodeFilter, document.createTreeWalker and
    internal static async Task Section123()
    {
// ---- 123. NodeFilter, document.createTreeWalker and
// document.createNodeIterator (phase 8). Implemented over the
// live DOM surface, so traversal observes mutations as they
// happen; the walker's REJECT prunes a subtree while the
// iterator's REJECT only skips the node (the spec difference).
if (OperatingSystem.IsWindows() && LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var twFetch = new Dom8Fetcher();
    using var twView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), twFetch), twFetch, pageCapabilities: networkGrant);
    await twView.NavigateAsync(new Uri("https://dom8.test/walk"));
    await twView.RunScriptsAsync();
    string TEv(string s) => twView.Evaluate(s) as string ?? "";
    bool TB(string s) => TEv(s) == "yes";
    Check(TB("typeof NodeFilter === 'object' && NodeFilter.FILTER_ACCEPT === 1 && NodeFilter.FILTER_REJECT === 2 && NodeFilter.FILTER_SKIP === 3 ? 'yes' : 'no'"), "123: NodeFilter result constants");
    Check(TB("NodeFilter.SHOW_ELEMENT === 1 && NodeFilter.SHOW_ATTRIBUTE === 2 && NodeFilter.SHOW_TEXT === 4 && NodeFilter.SHOW_COMMENT === 128 && NodeFilter.SHOW_DOCUMENT === 256 && NodeFilter.SHOW_DOCUMENT_FRAGMENT === 1024 && NodeFilter.SHOW_ALL === 4294967295 ? 'yes' : 'no'"), "123: NodeFilter SHOW_* constants");
    Check(TB("typeof document.createTreeWalker === 'function' && typeof document.createNodeIterator === 'function' ? 'yes' : 'no'"), "123: createTreeWalker and createNodeIterator exist");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'root,a,b,c,d' ? 'yes' : 'no'; })()"), "123: walker visits elements in document order, root included");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ALL); var names = []; var n; while ((n = w.nextNode())) names.push(n.nodeName); return names.join(',') === 'DIV,P,#text,B,#text,#text,#comment,P,#text,SPAN' ? 'yes' : 'no'; })()"), "123: SHOW_ALL walker visits text and comment nodes in order");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_TEXT); var texts = []; var n; while ((n = w.nextNode())) texts.push(n.data); return texts.join(',') === 'one,bold,two,three' ? 'yes' : 'no'; })()"), "123: whatToShow masks node types (SHOW_TEXT)");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT, function (n) { return n.id === 'a' ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT; }); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'root,c,d' ? 'yes' : 'no'; })()"), "123: a function filter's FILTER_REJECT prunes the subtree");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT, { acceptNode: function (n) { return n.id === 'b' ? NodeFilter.FILTER_SKIP : NodeFilter.FILTER_ACCEPT; } }); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'root,a,c,d' ? 'yes' : 'no'; })()"), "123: an {acceptNode} object filter's FILTER_SKIP skips one node");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var first = w.nextNode(); var a = w.nextNode(); var fc = w.firstChild(); var back = w.parentNode(); return first.id === 'root' && a.id === 'a' && fc.id === 'b' && back.id === 'a' && w.currentNode.id === 'a' ? 'yes' : 'no'; })()"), "123: walker firstChild/parentNode navigation and currentNode");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var n; while ((n = w.nextNode())) {} var prev = w.previousNode(); var prev2 = w.previousNode(); return prev.id === 'c' && prev2.id === 'b' ? 'yes' : 'no'; })()"), "123: walker previousNode walks back from the end");
    Check(TB("(function(){ var it = document.createNodeIterator(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); var ids = []; var n; while ((n = it.nextNode())) ids.push(n.id); return ids.join(',') === 'root,a,b,c,d' ? 'yes' : 'no'; })()"), "123: NodeIterator visits elements in document order");
    Check(TB("(function(){ var it = document.createNodeIterator(document.getElementById('root'), NodeFilter.SHOW_ELEMENT, function (n) { return n.id === 'a' ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT; }); var ids = []; var n; while ((n = it.nextNode())) ids.push(n.id); return ids.join(',') === 'root,b,c,d' ? 'yes' : 'no'; })()"), "123: NodeIterator FILTER_REJECT skips the node only, not its subtree");
    Check(TB("(function(){ var it = document.createNodeIterator(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); it.nextNode(); it.nextNode(); var back = it.previousNode(); return back.id === 'root' && it.referenceNode.id === 'root' ? 'yes' : 'no'; })()"), "123: NodeIterator previousNode and referenceNode");
    Check(TB("(function(){ var w = document.createTreeWalker(document.getElementById('root'), NodeFilter.SHOW_ELEMENT); w.nextNode(); w.nextNode(); var extra = document.createElement('i'); extra.id = 'e'; document.getElementById('root').appendChild(extra); document.getElementById('c').remove(); var ids = []; var n; while ((n = w.nextNode())) ids.push(n.id); return ids.join(',') === 'b,d,e' ? 'yes' : 'no'; })()"), "123: walker is live against DOM mutation (append seen, removal skipped)");
}
else Console.WriteLine("123: skipped (no Lexbor/JSC)");
    }

    // ---- 145. Node constants and Element.matches.
    internal static async Task Section145()
    {
// ---- 145. Node constants and Element.matches.
// The kevlar "Illegal invocation" mechanism, reduced by the QS
// diagnosis (tasks-lists/youtube-capability-programme.md): the
// webcomponents bundle classifies every node with
// node.nodeType === Node.ELEMENT_NODE and matches candidates with
// a matcher captured at load from Element.prototype.matches. NCT
// had neither surface: the Node constants were undefined (so every
// element failed the === test, the polyfill's composed-tree
// querySelector search found nothing, the first scoped query in
// yt-icon-button's onPressedChanged_ returned null, and the chain
// _.iB(null).querySelector threw Illegal invocation on a
// null-this receiver JSC presented as the global object), and
// Element.matches did not exist at all (the composed search threw
// "na.call" once the constants were fixed). The emulated
// shadow-root stamp also threw inside the bundle: its scope guard
// nodeType !== Node.ELEMENT_NODE passed the polyfill's own root
// object (whose nodeType is likewise undefined) into a getAttribute
// call. This section pins both surfaces and the reduced lifecycle
// shape: a template-clone stamp followed by a composed walk in the
// bundle's own form (nodeType-constant gate + matches).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var nc145Fetch = new NC145Fetcher();
    using var view145 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), nc145Fetch), nc145Fetch, networkGrant);
    await view145.NavigateAsync(new Uri("https://nc145.test/"));
    await view145.RunScriptsAsync();
    string S145(string s) => view145.Evaluate(s) as string ?? "";
    bool B145(string s) => S145(s) == "yes";
    Check(B145("(function(){ var names = ['ELEMENT_NODE','ATTRIBUTE_NODE','TEXT_NODE','CDATA_SECTION_NODE','ENTITY_REFERENCE_NODE','ENTITY_NODE','PROCESSING_INSTRUCTION_NODE','COMMENT_NODE','DOCUMENT_NODE','DOCUMENT_TYPE_NODE','DOCUMENT_FRAGMENT_NODE','NOTATION_NODE']; var values = [1,2,3,4,5,6,7,8,9,10,11,12]; for (var i = 0; i < names.length; i++) if (Node[names[i]] !== values[i]) return 'no'; return 'yes'; })()"),
        "145: Node carries all twelve WebIDL nodeType constants with their standard values");
    Check(B145("(function(){ var d = Object.getOwnPropertyDescriptor(Node, 'ELEMENT_NODE'); return (d && d.value === 1 && d.writable === false && d.enumerable === true && d.configurable === false) ? 'yes' : 'no'; })()"),
        "145: a Node constant has the WebIDL constant descriptor (read-only, enumerable, non-configurable)");
    Check(B145("(function(){ var el = document.createElement('div'); return (Node.prototype.ELEMENT_NODE === 1 && el.ELEMENT_NODE === 1 && el.DOCUMENT_FRAGMENT_NODE === 11) ? 'yes' : 'no'; })()"),
        "145: the constants are on Node.prototype and read through to instances");
    Check(B145("(function(){ var b = document.getElementById('button'); var f = document.createDocumentFragment(); var t = document.createTextNode('x'); return (b.nodeType === Node.ELEMENT_NODE && f.nodeType === Node.DOCUMENT_FRAGMENT_NODE && t.nodeType === Node.TEXT_NODE && document.nodeType === Node.DOCUMENT_NODE) ? 'yes' : 'no'; })()"),
        "145: nodeType values cohere with the constants (the polyfill's classification comparisons)");
    Check(B145("(function(){ return (typeof Element.prototype.matches === 'function' && document.getElementById('button').matches === Element.prototype.matches) ? 'yes' : 'no'; })()"),
        "145: Element.prototype.matches exists and is the function instances dispatch to (the bundle captures it from the prototype)");
    Check(B145("(function(){ var b = document.getElementById('button'); return (b.matches('button') && b.matches('#button') && b.matches('.style-scope') && b.matches('button.style-scope.yt-icon-button')) ? 'yes' : 'no'; })()"),
        "145: matches() accepts tag, id, class and compound selectors");
    Check(B145("(function(){ var b = document.getElementById('button'); try { return (b.matches('#outer #button') && b.matches('div.wrap > button') && !b.matches('a') && !b.matches('#ic')) ? 'yes' : 'no'; } catch (e) { return 'no'; } })()"),
        "145: matches() honours ancestor context and non-matches");
    Check(B145("(function(){ var b = document.getElementById('button'); return (b.matches('span, button') && !b.matches('span, a') && document.querySelector('span, button') === b) ? 'yes' : 'no'; })()"),
        "145: a selector LIST matches from matches() exactly as from querySelector -- any member matches, first in document order (section 247's ParseList; this pin previously recorded the engine's missing list support and is amended by that landing, as the section 128 pin was by its fix");
    Check(B145("(function(){ var el = document.createElement('yt-icon-button'); el.setAttribute('class', 'style-scope'); return (el.matches('yt-icon-button.style-scope') && !el.matches('#button')) ? 'yes' : 'no'; })()"),
        "145: matches() works on a detached element");
    Check(B145("(function(){ try { Element.prototype.matches.call(document, 'div'); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "145: matches() on a foreign receiver throws Illegal invocation (the registered brand check)");
    Check(B145("(function(){ try { Element.prototype.matches.call(document.getElementById('tpl').content, 'div'); return 'no'; } catch (e) { return (e instanceof TypeError) ? 'yes' : 'no'; } })()"),
        "145: matches() on a template-content fragment receiver also throws -- matches carries the strict Element brand, excluding NCT's fragment/shadow-root nodes, which the engine models as Element-kind (the rest of the Element surface keeps the Node brand -- Polymer's template walk calls hasAttributes() on comment nodes and NCT serves it");
    Check(B145("(function(){ var host = document.getElementById('host'); var tpl = document.getElementById('tpl'); host.appendChild(tpl.content.cloneNode(true)); function walk(n) { for (var c = n.firstChild; c; c = c.nextSibling) { if (c.nodeType === Node.ELEMENT_NODE && c.matches('#stamped')) return c; var r = walk(c); if (r) return r; } return null; } var found = walk(host); return (found && found.id === 'stamped') ? 'yes' : 'no'; })()"),
        "145: the reduced kevlar shape -- a template-clone stamp, then a composed walk gated on Node.ELEMENT_NODE testing matches('#stamped'), finds the stamped button");
    Console.WriteLine("Node constants + Element.matches checks passed");
}
else Console.WriteLine("145: skipped (no Lexbor/JSC)");
    }

    // ---- 165. Interface migration S1: the CharacterData/Text
    internal static async Task Section165()
    {
// ---- 165. Interface migration S1: the CharacterData/Text
// function family moves home (tasks-lists/
// youtube-capability-programme.md, interface-exposure coherence
// thread). substringData, appendData, insertData, deleteData
// and replaceData left the shared class table and are
// registered on CharacterData.prototype under the
// CharacterData brand; splitText left for Text.prototype under
// the new Text brand, and text wrappers take a dedicated Text
// class spliced onto Text.prototype, whose parent is
// CharacterData.prototype since this step. The checks pin the
// moved family's three faces -- absent on elements (Chrome's
// shape), present and serving on the kinds that declare them,
// TypeError when borrowed onto wrong receivers -- the four
// expectations this step promotes out of
// tools/interface-exposure-expectations.html (the advisor's
// promotion rule: an expectation that starts passing enters
// the regression suite in the same change), and the Polymer
// conditional traversal unchanged (the consultation's rule:
// if it fails, the branch difference is investigated -- the
// table claims are not restored).
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server165 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok165"));
    server165.SetRoot("""
        <html><head><title>165</title></head><body>
        <div id="host165"><span id="a165">A</span>mid<span id="b165">B</span><!-- c165 --></div>
        <template id="tpl165"><div class="a" id="t165a">x</div>text-in-template<!-- tc165 --><span id="t165b"></span></template>
        </body></html>
        """);
    var fetcher165 = new PageFetcher();
    using var view165 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher165), fetcher165, networkGrant);
    await view165.NavigateAsync(new Uri($"http://127.0.0.1:{server165.Port}/"));
    await view165.RunScriptsAsync();
    string S165(string s) => view165.Evaluate(s) as string ?? "";
    bool B165(string s) => S165(s) == "yes";
    // The Polymer conditional traversal, unchanged by the move
    // (the section-163 expressions on this section's page).
    Check(B165("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.body); return found.join(',') === 'DIV,id:host165,SPAN,id:a165,SPAN,id:b165,TEMPLATE,id:tpl165' ? 'yes' : 'no'; })()"),
        "165: the Polymer conditional traversal over body completes unchanged after the S1 move");
    Check(B165("(function(){ var found = []; (function walk(n){ for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.hasAttributes && c.hasAttributes()) found.push(c.nodeName); if (c.getAttribute && c.getAttribute('id')) found.push('id:' + c.getAttribute('id')); walk(c); } })(document.getElementById('tpl165').content); return found.join(',') === 'DIV,id:t165a,SPAN,id:t165b' ? 'yes' : 'no'; })()"),
        "165: the same traversal over template content completes unchanged after the S1 move");
    // Face 1: absent on elements (Chrome's shape). The first is
    // a promoted expectation (div.substringData is absent).
    Check(B165("(function(){ var d = document.createElement('div'); return typeof d.substringData === 'undefined' && typeof d.appendData === 'undefined' && typeof d.insertData === 'undefined' && typeof d.deleteData === 'undefined' && typeof d.replaceData === 'undefined' && typeof d.splitText === 'undefined' ? 'yes' : 'no'; })()"),
        "165: the six moved names are absent on elements (promoted expectation: div.substringData is absent; div.splitText is absent)");
    Check(B165("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('z'); return typeof c.splitText === 'undefined' ? 'yes' : 'no'; })()"),
        "165: splitText is absent on comment nodes (it is Text's member, not CharacterData's)");
    // The registered homes: own properties of the declaring
    // prototypes, and nowhere they do not belong.
    Check(B165("(function(){ var cd = CharacterData.prototype, tp = Text.prototype, ep = Element.prototype; var names = ['substringData', 'appendData', 'insertData', 'deleteData', 'replaceData']; for (var i = 0; i < names.length; i++) { if (!Object.prototype.hasOwnProperty.call(cd, names[i]) || typeof cd[names[i]] !== 'function') return 'no'; } return Object.prototype.hasOwnProperty.call(tp, 'splitText') && typeof tp.splitText === 'function' && !Object.prototype.hasOwnProperty.call(cd, 'splitText') && !Object.prototype.hasOwnProperty.call(ep, 'substringData') && !Object.prototype.hasOwnProperty.call(ep, 'splitText') ? 'yes' : 'no'; })()"),
        "165: the five data methods are own functions of CharacterData.prototype; splitText is an own function of Text.prototype only");
    Check(B165("(function(){ return typeof CharacterData.prototype.substringData === 'function' ? 'yes' : 'no'; })()"),
        "165: CharacterData.prototype.substringData is a function (promoted expectation)");
    Check(B165("(function(){ return Object.getPrototypeOf(Text.prototype) === CharacterData.prototype ? 'yes' : 'no'; })()"),
        "165: Text.prototype chains to CharacterData.prototype (promoted expectation)");
    Check(B165("(function(){ return [CharacterData.prototype.substringData.length, CharacterData.prototype.appendData.length, CharacterData.prototype.insertData.length, CharacterData.prototype.deleteData.length, CharacterData.prototype.replaceData.length, Text.prototype.splitText.length].join(',') === '2,1,2,2,3,1' ? 'yes' : 'no'; })()"),
        "165: the moved functions carry their Web IDL lengths (2,1,2,2,3 and 1)");
    // Face 2: present and serving on the kinds that declare
    // them, resolved through the registered homes.
    Check(B165("(function(){ var t = document.createTextNode('hello'); var c = document.implementation.createHTMLDocument('x').createComment('page'); return t.substringData(1, 3) === 'ell' && c.substringData(1, 3) === 'age' ? 'yes' : 'no'; })()"),
        "165: substringData serves text and comment nodes from its registered home");
    Check(B165("(function(){ var t = document.createTextNode('hello'); var c = document.implementation.createHTMLDocument('x').createComment('page'); return t.substringData === CharacterData.prototype.substringData && c.substringData === CharacterData.prototype.substringData && t.splitText === Text.prototype.splitText ? 'yes' : 'no'; })()"),
        "165: instance lookup resolves to the registered prototype members (identity through the chain)");
    Check(B165("(function(){ var t = document.createTextNode('hello'); t.appendData('!'); t.insertData(0, '>'); t.deleteData(0, 1); t.replaceData(5, 1, '?'); return t.data === 'hello?' ? 'yes' : 'no'; })()"),
        "165: appendData/insertData/deleteData/replaceData compose on a text node");
    Check(B165("(function(){ var c = document.implementation.createHTMLDocument('x').createComment('page'); c.appendData('!'); c.deleteData(0, 1); return c.data === 'age!' ? 'yes' : 'no'; })()"),
        "165: the data methods mutate a comment node (the CharacterData brand's population includes comments)");
    Check(B165("(function(){ var t = document.createTextNode('hello'); var rest = t.splitText(2); return t.data === 'he' && rest.data === 'llo' && rest instanceof Text && rest.splitText === Text.prototype.splitText && rest.substringData(0, 2) === 'll' ? 'yes' : 'no'; })()"),
        "165: splitText splits, returns a Text node, and the new node carries the moved surface");
    // The chain service the re-parentings had to preserve:
    // data / length and the NonDocumentTypeChildNode accessors
    // reach a text wrapper through Text.prototype's parent --
    // since S2's pulled-forward piece the pair is homed on
    // CharacterData.prototype itself (before that it reached
    // the text chain through Element.prototype, ancestry doing
    // the mixin's work).
    Check(B165("(function(){ var host = document.getElementById('host165'); var mid = host.childNodes[1]; return mid.nodeType === 3 && mid.data === 'mid' && mid.length === 3 && mid.previousElementSibling.id === 'a165' && mid.nextElementSibling.id === 'b165' ? 'yes' : 'no'; })()"),
        "165: a text node keeps data/length and its element-sibling accessors through the Text -> CharacterData chain (the pair homed on CharacterData.prototype)");
    // Face 3: borrowed onto wrong receivers, the brand rejects
    // with a TypeError (Chrome's shape); borrowed onto the
    // right kind, the one authoritative operation serves.
    Check(B165("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var d = document.createElement('div'); return tt(function () { CharacterData.prototype.substringData.call(d, 0, 1); }) ? 'yes' : 'no'; })()"),
        "165: CharacterData.prototype.substringData borrowed onto an element throws TypeError");
    Check(B165("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } return tt(function () { CharacterData.prototype.substringData.call({}, 0, 1); }) ? 'yes' : 'no'; })()"),
        "165: CharacterData.prototype.substringData borrowed onto a plain object throws TypeError");
    Check(B165("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var d = document.createElement('div'); return tt(function () { CharacterData.prototype.appendData.call(d, 'x'); }) ? 'yes' : 'no'; })()"),
        "165: CharacterData.prototype.appendData borrowed onto an element throws TypeError");
    Check(B165("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var c = document.implementation.createHTMLDocument('x').createComment('z'); return tt(function () { Text.prototype.splitText.call(c, 0); }) ? 'yes' : 'no'; })()"),
        "165: Text.prototype.splitText borrowed onto a comment throws TypeError (the Text brand, not the CharacterData brand)");
    Check(B165("(function(){ function tt(fn) { try { fn(); return false; } catch (e) { return e instanceof TypeError; } } var d = document.createElement('div'); return tt(function () { Text.prototype.splitText.call(d, 0); }) ? 'yes' : 'no'; })()"),
        "165: Text.prototype.splitText borrowed onto an element throws TypeError");
    Check(B165("(function(){ var t = document.createTextNode('hello'); var r = CharacterData.prototype.substringData.call(t, 1, 3); var t2 = document.createTextNode('hey'); var rest = Text.prototype.splitText.call(t2, 1); return r === 'ell' && t2.data === 'h' && rest.data === 'ey' ? 'yes' : 'no'; })()"),
        "165: the registered operations serve when borrowed onto their own kinds (one authoritative operation per member)");
    // Patchability: the moved members are real prototype
    // members, so a page patch governs instance lookup (the
    // property the ShadyDOM patch census watches).
    Check(B165("(function(){ var orig = CharacterData.prototype.substringData; var marker = function () { return 'patched'; }; CharacterData.prototype.substringData = marker; var t = document.createTextNode('hello'); var governed = t.substringData === marker; CharacterData.prototype.substringData = orig; return governed ? 'yes' : 'no'; })()"),
        "165: a page patch of CharacterData.prototype.substringData governs text-node lookup");
    // Recorded S1 scope: wholeText stayed absent through S1
    // (an S1-adjacent decision in the S0 inventory). S5 builds
    // it (Node completeness): the pin flips to presence, and
    // section 170 pins its service.
    Check(B165("(function(){ var t = document.createTextNode('hello'); return typeof t.wholeText === 'string' && t.wholeText === 'hello' ? 'yes' : 'no'; })()"),
        "165: wholeText is present since S5 (the S1 absence pin superseded)");

    Console.WriteLine("interface migration S1 checks passed");
}
else Console.WriteLine("165: skipped (no Lexbor/JSC)");
    }

    // ---- 170. Interface migration S5: Node completeness, the
    internal static async Task Section170()
    {
// ---- 170. Interface migration S5: Node completeness, the
// function-table remainder homed, per-tag identity and the
// leftover census items (tasks-lists/youtube-capability-
// programme.md, interface-exposure coherence thread; the
// advisor consultation's S5). (1) Node completeness: baseURI
// and the eight utility methods the S0 inventory measured
// absent join Node.prototype under the Node brand, with the
// DOCUMENT_POSITION_* constants. (2) The 32 function-table
// claims at S3's count home on their declaring interfaces
// under their declaring brands (group 12), and the
// ElementFunctions and DocumentFunctions tables are empty:
// nothing is claimed on a receiver its interface does not
// declare. (3) SVGGraphicsElement takes its spec place
// between SVGElement and SVGAElement (S3's recorded
// parentage deviation closes) as getBBox's home. (4) Per-tag
// identity: TagInterfaceByTag covers the full mapping and
// every tag class's prototype is ADOPTED as its interface
// prototype (the S3 helper generalized), so
// getPrototypeOf(div) === HTMLDivElement.prototype; unknown
// elements route to an adopted HTMLUnknownElement class.
// (5) createComment joins the main document. The eight
// expectations the census still failed at S4 pass here and
// are promoted into this section (the census reads 35 of
// 35). Three standing pins were superseded by this step's
// worklist and updated in place: the SVG-geometry zero-rect
// pin (getBBox is absent off the graphics population now),
// section 165's wholeText absence pin, section 139's repair
// contrast and section 167's unrouted-div identity pin.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var server170 = new MiniHttpServer(_ => (200, "Content-Type: text/plain", "ok170"));
    server170.SetRoot("""
        <html><head><title>170</title></head><body>
        <div id="host170"><span id="inner170">hi</span><!-- c170 --></div>
        </body></html>
        """);
    var fetcher170 = new PageFetcher();
    using var view170 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher170), fetcher170, networkGrant);
    await view170.NavigateAsync(new Uri($"http://127.0.0.1:{server170.Port}/"));
    await view170.RunScriptsAsync();
    string S170(string s) => view170.Evaluate(s) as string ?? "";
    bool B170(string s) => S170(s) == "yes";
    view170.Evaluate("""
        window.__s170 = (function () {
          var div = document.createElement('div'); div.setAttribute('data-x', '1'); div.setAttribute('id', 'd1');
          var span = document.createElement('span');
          var canvas = document.createElement('canvas');
          var text = document.createTextNode('hello');
          var comment = null;
          (function walk(n) { for (var i = 0; i < n.childNodes.length; i++) { var c = n.childNodes[i]; if (c.nodeType === 8) comment = c; walk(c); } })(document.body);
          var frag = document.createDocumentFragment();
          var shadow = document.getElementById('host170').attachShadow({ mode: 'open' });
          var doctype = document.implementation.createDocumentType('html', '', '');
          var NS = 'http://www.w3.org/2000/svg';
          var svg = document.createElementNS(NS, 'svg');
          var svgRect = document.createElementNS(NS, 'rect'); svgRect.setAttribute('x', '1'); svgRect.setAttribute('y', '2'); svgRect.setAttribute('width', '30'); svgRect.setAttribute('height', '40');
          var svgG = document.createElementNS(NS, 'g');
          svg.appendChild(svgRect); svg.appendChild(svgG); document.body.appendChild(svg);
          return { div: div, span: span, canvas: canvas, text: text, comment: comment, frag: frag, shadow: shadow, doctype: doctype, svg: svg, svgRect: svgRect, svgG: svgG, NS: NS };
        })();
        """);
    // The eight promoted census expectations.
    Check(B170("(function(){ var m = window.__s170; return typeof m.div.getBBox === 'undefined' ? 'yes' : 'no'; })()"),
        "170: census promotion -- div.getBBox is absent (getBBox homes on SVGGraphicsElement.prototype)");
    Check(B170("(function(){ var m = window.__s170; return typeof m.div.getContext === 'undefined' ? 'yes' : 'no'; })()"),
        "170: census promotion -- div.getContext is absent (getContext homes on HTMLCanvasElement.prototype)");
    Check(B170("(function(){ var m = window.__s170; return typeof m.text.click === 'undefined' ? 'yes' : 'no'; })()"),
        "170: census promotion -- text.click is absent (click homes on HTMLElement.prototype)");
    Check(B170("(function(){ var m = window.__s170; return Object.getPrototypeOf(m.div) === HTMLDivElement.prototype ? 'yes' : 'no'; })()"),
        "170: census promotion -- getPrototypeOf(div) === HTMLDivElement.prototype (per-tag adoption)");
    Check(B170("(function(){ return typeof Element.prototype.getAttributeNS === 'function' ? 'yes' : 'no'; })()"),
        "170: census promotion -- Element.prototype.getAttributeNS is a function");
    Check(B170("(function(){ var m = window.__s170; var orig = Element.prototype.getAttributeNS; var marker = function () { return 'patched'; }; Element.prototype.getAttributeNS = marker; var governed = m.div.getAttributeNS === marker; Element.prototype.getAttributeNS = orig; return governed && m.div.getAttributeNS === orig ? 'yes' : 'no'; })()"),
        "170: census promotion -- a patch of Element.prototype.getAttributeNS governs lookup (the registered layer's patchability)");
    Check(B170("(function(){ return typeof Document.prototype.createElement === 'function' && Object.prototype.hasOwnProperty.call(Document.prototype, 'createElement') ? 'yes' : 'no'; })()"),
        "170: census promotion -- Document.prototype.createElement is a function (an own registered member, not a class-table claim)");
    Check(B170("(function(){ var c = document.createComment('cm'); return typeof document.createComment === 'function' && c.nodeType === 8 && c.data === 'cm' && c instanceof Comment && Object.getPrototypeOf(c) === Comment.prototype ? 'yes' : 'no'; })()"),
        "170: census promotion -- typeof document.createComment is function, and the main document's product is a Comment of the S3 class");
    // Node completeness.
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(Node.prototype, 'baseURI') && m.div.baseURI === location.href && document.baseURI === location.href && m.text.baseURI === location.href ? 'yes' : 'no'; })()"),
        "170: Node.prototype carries baseURI as an own accessor; elements, text and the document read the page URL");
    Check(B170("(function(){ return ['getRootNode','hasChildNodes','isEqualNode','isSameNode','normalize','compareDocumentPosition','lookupPrefix','lookupNamespaceURI','isDefaultNamespace'].every(function (n) { return typeof Node.prototype[n] === 'function'; }) ? 'yes' : 'no'; })()"),
        "170: the eight Node utility methods are functions on Node.prototype");
    Check(B170("(function(){ return Node.DOCUMENT_POSITION_DISCONNECTED === 1 && Node.DOCUMENT_POSITION_PRECEDING === 2 && Node.DOCUMENT_POSITION_FOLLOWING === 4 && Node.DOCUMENT_POSITION_CONTAINS === 8 && Node.DOCUMENT_POSITION_CONTAINED_BY === 16 && Node.DOCUMENT_POSITION_IMPLEMENTATION_SPECIFIC === 32 && Node.prototype.DOCUMENT_POSITION_FOLLOWING === 4 ? 'yes' : 'no'; })()"),
        "170: the DOCUMENT_POSITION_* constants stand on Node and Node.prototype");
    Check(B170("(function(){ var m = window.__s170; var s = document.getElementById('inner170'); var inner = document.createElement('i'); m.shadow.appendChild(inner); var d = document.createElement('div'); var t = document.createTextNode('z'); d.appendChild(t); var f = document.createDocumentFragment(); var fi = document.createElement('i'); f.appendChild(fi); return s.getRootNode() === document && inner.getRootNode() === m.shadow && inner.getRootNode({ composed: true }) === document && m.shadow.getRootNode() === m.shadow && d.getRootNode() === d && t.getRootNode() === d && fi.getRootNode() === f ? 'yes' : 'no'; })()"),
        "170: getRootNode -- document for tree nodes, the shadow root uncomposed and the document composed, self for a detached root, the fragment for its children");
    Check(B170("(function(){ var m = window.__s170; var d = document.createElement('div'); var e = document.createElement('div'); d.appendChild(document.createTextNode('x')); return d.hasChildNodes() === true && e.hasChildNodes() === false && m.text.hasChildNodes() === false ? 'yes' : 'no'; })()"),
        "170: hasChildNodes answers from the child list");
    Check(B170("(function(){ var m = window.__s170; return m.div.isSameNode(m.div) === true && m.div.isSameNode(m.span) === false && m.div.isSameNode(null) === false ? 'yes' : 'no'; })()"),
        "170: isSameNode is wrapper identity");
    Check(B170("(function(){ function build(v) { var d = document.createElement('div'); d.setAttribute('a', v); d.appendChild(document.createTextNode('x')); var s = document.createElement('span'); s.textContent = 'y'; d.appendChild(s); return d; } var a = build('1'), b = build('2'), c = build('1'); var m = window.__s170; return a.isEqualNode(c) === true && a.isEqualNode(b) === false && m.text.isEqualNode(document.createTextNode('hello')) === true && m.text.isEqualNode(document.createTextNode('bye')) === false && a.isEqualNode(null) === false ? 'yes' : 'no'; })()"),
        "170: isEqualNode deep-compares kind, attributes, text and children");
    Check(B170("(function(){ var h = document.createElement('div'); var a = document.createElement('a'); var b = document.createElement('b'); h.appendChild(a); h.appendChild(b); var x = document.createElement('a'); var y = document.createElement('b'); return a.compareDocumentPosition(b) === 4 && b.compareDocumentPosition(a) === 2 && h.compareDocumentPosition(a) === 20 && a.compareDocumentPosition(h) === 10 && h.compareDocumentPosition(h) === 0 && x.compareDocumentPosition(y) === 37 ? 'yes' : 'no'; })()"),
        "170: compareDocumentPosition -- following 4, preceding 2, contained-by 20, contains 10, self 0, disconnected 37 (Chrome's measured values)");
    Check(B170("(function(){ var d = document.createElement('div'); d.appendChild(document.createTextNode('a')); d.appendChild(document.createTextNode('b')); d.appendChild(document.createTextNode('')); var s = document.createElement('span'); d.appendChild(s); d.appendChild(document.createTextNode('c')); d.appendChild(document.createTextNode('d')); d.normalize(); return d.childNodes.length === 3 && d.childNodes[0].data === 'ab' && d.childNodes[2].data === 'cd' ? 'yes' : 'no'; })()"),
        "170: normalize merges adjacent text runs and removes empty text nodes across the subtree");
    Check(B170("(function(){ var root = document.createElementNS('urn:x', 'p:root'); root.setAttribute('xmlns:p', 'urn:x'); root.setAttribute('xmlns', 'urn:default'); var child = document.createElementNS('urn:x', 'p:child'); root.appendChild(child); return child.lookupNamespaceURI('p') === 'urn:x' && child.lookupPrefix('urn:x') === 'p' && child.isDefaultNamespace('urn:default') === true && child.lookupNamespaceURI('') === 'urn:default' && root.lookupPrefix('urn:default') === null && child.lookupNamespaceURI('xml') === 'http://www.w3.org/XML/1998/namespace' ? 'yes' : 'no'; })()"),
        "170: the namespace utilities answer from xmlns declarations on the ancestor chain (with the predefined xml namespace)");
    // ChildNode on its spec populations.
    Check(B170("(function(){ return ['before','after','replaceWith','remove'].every(function (n) { return Object.prototype.hasOwnProperty.call(Element.prototype, n) && Object.prototype.hasOwnProperty.call(CharacterData.prototype, n) && Object.prototype.hasOwnProperty.call(DocumentType.prototype, n); }) ? 'yes' : 'no'; })()"),
        "170: ChildNode's four members are own on Element.prototype, CharacterData.prototype and DocumentType.prototype");
    Check(B170("(function(){ var m = window.__s170; return typeof document.before === 'undefined' && typeof m.frag.before === 'undefined' && typeof document.remove === 'undefined' && typeof m.frag.remove === 'undefined' ? 'yes' : 'no'; })()"),
        "170: ChildNode is absent on Document and DocumentFragment receivers (Chrome's shape)");
    Check(B170("(function(){ function ids(h) { return Array.prototype.map.call(h.childNodes, function (n) { return n.id || n.data || n.nodeName; }).join(','); } var h = document.createElement('div'); var b = document.createElement('b'); b.id = 'B'; h.appendChild(b); var x = document.createElement('i'); x.id = 'X'; b.before(x); var y = document.createElement('u'); y.id = 'Y'; b.after(y); b.before('str'); return ids(h) === 'X,str,B,Y' ? 'yes' : 'no'; })()"),
        "170: before/after insert nodes and converted strings in order around the receiver");
    Check(B170("(function(){ function ids(h) { return Array.prototype.map.call(h.childNodes, function (n) { return n.id || n.data || n.nodeName; }).join(','); } var h = document.createElement('div'); var b = document.createElement('b'); b.id = 'B'; h.appendChild(b); var z = document.createElement('s'); z.id = 'Z'; b.replaceWith(z, 'txt'); var step1 = ids(h) === 'Z,txt'; var h2 = document.createElement('div'); var A = document.createElement('a'); A.id = 'A'; var B = document.createElement('b'); B.id = 'B'; var C = document.createElement('c'); C.id = 'C'; h2.appendChild(A); h2.appendChild(B); h2.appendChild(C); B.replaceWith(A); var step2 = ids(h2) === 'A,C'; return step1 && step2 ? 'yes' : 'no'; })()"),
        "170: replaceWith substitutes the converted arguments, and a same-parent argument takes the receiver's place");
    Check(B170("(function(){ function ids(h) { return Array.prototype.map.call(h.childNodes, function (n) { return n.id; }).join(','); } var h = document.createElement('div'); var A = document.createElement('a'); A.id = 'A'; var B = document.createElement('b'); B.id = 'B'; var C = document.createElement('c'); C.id = 'C'; h.appendChild(A); h.appendChild(B); h.appendChild(C); C.before(A); var step1 = ids(h) === 'B,A,C'; var d = document.createElement('div'); d.before(d); d.replaceWith(d); var step2 = d.parentNode === null; var e = document.createElement('div'); var hp = document.createElement('div'); hp.appendChild(e); e.replaceWith(); var step3 = hp.childNodes.length === 0; return step1 && step2 && step3 ? 'yes' : 'no'; })()"),
        "170: ChildNode moves apply the post-detachment arithmetic (C.before(A) yields B,A,C); self-arguments are no-ops; replaceWith() with no arguments removes");
    Check(B170("(function(){ var m = window.__s170; var dt = m.doctype; var before = typeof dt.before === 'function' && typeof dt.remove === 'function'; dt.remove(); dt.before(document.createElement('div')); dt.after('x'); dt.replaceWith('y'); return before ? 'yes' : 'no'; })()"),
        "170: a doctype's ChildNode members are present and no-op (every reachable doctype is parentless; the bespoke marker registration)");
    Check(B170("(function(){ var h = document.createElement('div'); var a = document.createElement('a'); var t = document.createTextNode('t'); h.appendChild(a); h.appendChild(t); a.remove(); var n1 = h.childNodes.length; t.remove(); return n1 === 1 && h.childNodes.length === 0 ? 'yes' : 'no'; })()"),
        "170: ChildNode remove serves element and text receivers");
    // wholeText.
    Check(B170("(function(){ var d = document.createElement('div'); var t1 = document.createTextNode('ab'); var t2 = document.createTextNode('cd'); var s = document.createElement('span'); var t3 = document.createTextNode('ef'); d.appendChild(t1); d.appendChild(t2); d.appendChild(s); d.appendChild(t3); return Object.prototype.hasOwnProperty.call(Text.prototype, 'wholeText') && t1.wholeText === 'abcd' && t2.wholeText === 'abcd' && t3.wholeText === 'ef' ? 'yes' : 'no'; })()"),
        "170: Text.prototype carries wholeText; the value is the contiguous text run (an element sibling breaks it)");
    // Element additions.
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(Element.prototype, 'getAttributeNames') && JSON.stringify(m.div.getAttributeNames()) === '[\"data-x\",\"id\"]' ? 'yes' : 'no'; })()"),
        "170: getAttributeNames returns the attribute names in store order");
    Check(B170("(function(){ var inner = document.getElementById('inner170'); var m = window.__s170; return Object.prototype.hasOwnProperty.call(Element.prototype, 'closest') && inner.closest('div') === document.getElementById('host170') && inner.closest('#inner170') === inner && inner.closest('table') === null && typeof m.text.closest === 'undefined' ? 'yes' : 'no'; })()"),
        "170: closest walks self and ancestors with the matches selector core; absent on text");
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(Document.prototype, 'getElementsByTagNameNS') && Object.prototype.hasOwnProperty.call(Element.prototype, 'getElementsByTagNameNS') && !Object.prototype.hasOwnProperty.call(DocumentFragment.prototype, 'getElementsByTagNameNS') ? 'yes' : 'no'; })()"),
        "170: getElementsByTagNameNS homes on Document.prototype and Element.prototype only");
    Check(B170("(function(){ var m = window.__s170; var before = document.getElementsByTagNameNS('*', 'div').length; var plain = document.getElementsByTagName('div').length; var svgN = document.getElementsByTagNameNS(m.NS, 'rect').length; var d2 = document.createElement('div'); document.body.appendChild(d2); var after = document.getElementsByTagNameNS('*', 'div').length; d2.remove(); return before === plain && svgN === 1 && after === before + 1 ? 'yes' : 'no'; })()"),
        "170: getElementsByTagNameNS is live, matches by namespace and local name, and agrees with the plain collection on HTML names");
    Check(B170("(function(){ return Object.prototype.hasOwnProperty.call(Element.prototype, 'getElementsByTagName') && Object.prototype.hasOwnProperty.call(Document.prototype, 'getElementsByTagName') && !Object.prototype.hasOwnProperty.call(DocumentFragment.prototype, 'getElementsByTagName') && Object.prototype.hasOwnProperty.call(Element.prototype, 'getElementsByClassName') && Object.prototype.hasOwnProperty.call(Document.prototype, 'getElementsByClassName') && !Object.prototype.hasOwnProperty.call(DocumentFragment.prototype, 'getElementsByClassName') ? 'yes' : 'no'; })()"),
        "170: getElementsByTagName/ClassName home on Element.prototype and Document.prototype, not on DocumentFragment.prototype");
    Check(B170("(function(){ var f = document.createDocumentFragment(); var i = document.createElement('i'); i.id = 'inge170'; var w = document.createElement('div'); w.appendChild(i); f.appendChild(w); var m = window.__s170; var si = document.createElement('i'); si.id = 'singe170'; m.shadow.appendChild(si); return Object.prototype.hasOwnProperty.call(DocumentFragment.prototype, 'getElementById') && f.getElementById('inge170') === i && f.getElementById('nope') === null && m.shadow.getElementById('singe170') === si && typeof m.shadow.getElementsByTagName === 'undefined' ? 'yes' : 'no'; })()"),
        "170: DocumentFragment.getElementById searches the receiver's own subtree (a shadow root's shadow tree included); the shadow class's old getElementsByTagName claim is gone");
    // The 33-name presence matrices (Chrome-measured strings; toBlob joined at A9).
    Check(B170("(function(){ var NAMES = ['getContext','toDataURL','toBlob','assignedNodes','assignedElements','getAttributeNS','setAttributeNS','hasAttributeNS','removeAttributeNS','getAttributeNode','getAttributeNodeNS','setAttributeNode','setAttributeNodeNS','getBBox','remove','getElementsByTagName','getElementsByClassName','getBoundingClientRect','getClientRects','attachShadow','getAnimations','insertAdjacentHTML','click','checkValidity','reportValidity','setCustomValidity','requestSubmit','submit','show','showModal','close','setSelectionRange','select']; var m = window.__s170; function mx(o) { return NAMES.map(function (n) { return typeof o[n] === 'function' ? '1' : '0'; }).join(''); } return mx(m.div) === '000001111111101111111110000000000' && mx(m.text) === '000000000000001000000000000000000' ? 'yes' : 'no'; })()"),
        "170: the presence matrix on a div and a text node matches Chrome's (the homed names resolve; everything else is absent)");
    Check(B170("(function(){ var NAMES = ['getContext','toDataURL','toBlob','assignedNodes','assignedElements','getAttributeNS','setAttributeNS','hasAttributeNS','removeAttributeNS','getAttributeNode','getAttributeNodeNS','setAttributeNode','setAttributeNodeNS','getBBox','remove','getElementsByTagName','getElementsByClassName','getBoundingClientRect','getClientRects','attachShadow','getAnimations','insertAdjacentHTML','click','checkValidity','reportValidity','setCustomValidity','requestSubmit','submit','show','showModal','close','setSelectionRange','select']; var m = window.__s170; function mx(o) { return NAMES.map(function (n) { return typeof o[n] === 'function' ? '1' : '0'; }).join(''); } return mx(m.comment) === '000000000000001000000000000000000' && mx(m.frag) === '000000000000000000000000000000000' ? 'yes' : 'no'; })()"),
        "170: the presence matrix on a comment (ChildNode remove only) and a fragment (nothing) matches Chrome's");
    Check(B170("(function(){ var NAMES = ['getContext','toDataURL','toBlob','assignedNodes','assignedElements','getAttributeNS','setAttributeNS','hasAttributeNS','removeAttributeNS','getAttributeNode','getAttributeNodeNS','setAttributeNode','setAttributeNodeNS','getBBox','remove','getElementsByTagName','getElementsByClassName','getBoundingClientRect','getClientRects','attachShadow','getAnimations','insertAdjacentHTML','click','checkValidity','reportValidity','setCustomValidity','requestSubmit','submit','show','showModal','close','setSelectionRange','select']; var m = window.__s170; function mx(o) { return NAMES.map(function (n) { return typeof o[n] === 'function' ? '1' : '0'; }).join(''); } return mx(m.canvas) === '111001111111101111111110000000000' && mx(m.svgRect) === '000001111111111111111100000000000' ? 'yes' : 'no'; })()"),
        "170: the presence matrix on a canvas (the Element set plus getContext/toDataURL/toBlob) and an SVG rect (the Element set plus getBBox) matches Chrome's");
    // Homes, lengths and identity for the homed families.
    Check(B170("(function(){ return [Element.prototype.getAttributeNS.length, Element.prototype.setAttributeNS.length, Element.prototype.hasAttributeNS.length, Element.prototype.removeAttributeNS.length, Element.prototype.getAttributeNode.length, Element.prototype.getAttributeNodeNS.length, Element.prototype.setAttributeNode.length, Element.prototype.setAttributeNodeNS.length, Element.prototype.attachShadow.length, Element.prototype.insertAdjacentHTML.length, Element.prototype.getElementsByTagName.length, Element.prototype.getElementsByClassName.length, Document.prototype.getElementsByTagNameNS.length].join('|') === '2|3|2|2|1|2|1|1|1|2|1|1|2' ? 'yes' : 'no'; })()"),
        "170: the homed functions carry Chrome's measured lengths");
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(HTMLCanvasElement.prototype, 'getContext') && Object.prototype.hasOwnProperty.call(HTMLCanvasElement.prototype, 'toDataURL') && Object.prototype.hasOwnProperty.call(HTMLCanvasElement.prototype, 'toBlob') && HTMLCanvasElement.prototype.getContext.length === 1 && HTMLCanvasElement.prototype.toDataURL.length === 0 && HTMLCanvasElement.prototype.toBlob.length === 1 && typeof m.canvas.getContext('2d') === 'object' && typeof m.canvas.toDataURL() === 'string' ? 'yes' : 'no'; })()"),
        "170: getContext/toDataURL/toBlob home on HTMLCanvasElement.prototype and serve as before (home only -- the context surface is unchanged)");
    Check(B170("(function(){ var s = document.createElement('slot'); return Object.prototype.hasOwnProperty.call(HTMLSlotElement.prototype, 'assignedNodes') && Object.prototype.hasOwnProperty.call(HTMLSlotElement.prototype, 'assignedElements') && Array.isArray(s.assignedNodes()) && Array.isArray(s.assignedElements()) ? 'yes' : 'no'; })()"),
        "170: the slot pair homes on HTMLSlotElement.prototype");
    Check(B170("(function(){ var d = document.createElement('div'); var n = 0; d.addEventListener('click', function () { n++; }); d.click(); return Object.prototype.hasOwnProperty.call(HTMLElement.prototype, 'click') && HTMLElement.prototype.click.length === 0 && n === 1 ? 'yes' : 'no'; })()"),
        "170: click homes on HTMLElement.prototype and fires");
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(HTMLInputElement.prototype, 'checkValidity') && Object.prototype.hasOwnProperty.call(HTMLFormElement.prototype, 'checkValidity') && Object.prototype.hasOwnProperty.call(HTMLFieldSetElement.prototype, 'checkValidity') && Object.prototype.hasOwnProperty.call(HTMLOutputElement.prototype, 'checkValidity') && !Object.prototype.hasOwnProperty.call(HTMLFormElement.prototype, 'setCustomValidity') && typeof m.div.checkValidity === 'undefined' && typeof document.createElement('fieldset').checkValidity() === 'boolean' ? 'yes' : 'no'; })()"),
        "170: the validity trio homes on the accessor population plus form (form takes check/report only, Chrome's shape); a fieldset serves through the widened gate");
    Check(B170("(function(){ var d = document.createElement('dialog'); var seq = [Object.prototype.hasOwnProperty.call(HTMLDialogElement.prototype, 'show'), Object.prototype.hasOwnProperty.call(HTMLDialogElement.prototype, 'showModal'), Object.prototype.hasOwnProperty.call(HTMLDialogElement.prototype, 'close')]; d.show(); seq.push(d.open); d.close(); seq.push(d.open); return seq.join('|') === 'true|true|true|true|false' ? 'yes' : 'no'; })()"),
        "170: the dialog trio homes on HTMLDialogElement.prototype and serves");
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(HTMLInputElement.prototype, 'setSelectionRange') && Object.prototype.hasOwnProperty.call(HTMLInputElement.prototype, 'select') && Object.prototype.hasOwnProperty.call(HTMLTextAreaElement.prototype, 'setSelectionRange') && HTMLInputElement.prototype.setSelectionRange.length === 2 && typeof m.div.setSelectionRange === 'undefined' ? 'yes' : 'no'; })()"),
        "170: the selection pair homes on HTMLInputElement.prototype and HTMLTextAreaElement.prototype");
    Check(B170("(function(){ var m = window.__s170; return Object.prototype.hasOwnProperty.call(Element.prototype, 'getAnimations') && Object.prototype.hasOwnProperty.call(Document.prototype, 'getAnimations') && Object.prototype.hasOwnProperty.call(ShadowRoot.prototype, 'getAnimations') && Array.isArray(m.div.getAnimations()) && Array.isArray(document.getAnimations()) && Array.isArray(m.shadow.getAnimations()) ? 'yes' : 'no'; })()"),
        "170: getAnimations homes on Element.prototype, Document.prototype and ShadowRoot.prototype");
    Check(B170("(function(){ var m = window.__s170; var a = m.div.getAttributeNode('data-x'); return a instanceof Attr && a.value === '1' && m.div.getAttributeNodeNS('', 'data-x') === a ? 'yes' : 'no'; })()"),
        "170: the AttrNode family serves the canonical Attr wrappers from Element.prototype");
    Check(B170("(function(){ var d = document.createElement('div'); d.setAttributeNS('urn:x', 'p:at', 'v'); var got = d.getAttributeNS('urn:x', 'at'); var has = d.hasAttributeNS('urn:x', 'at'); d.removeAttributeNS('urn:x', 'at'); return got === 'v' && has === true && d.getAttributeNS('urn:x', 'at') === null ? 'yes' : 'no'; })()"),
        "170: the namespace attribute family round-trips from Element.prototype");
    // The SVG chain.
    Check(B170("(function(){ var m = window.__s170; return typeof SVGGraphicsElement === 'function' && Object.getPrototypeOf(SVGAElement.prototype) === SVGGraphicsElement.prototype && Object.getPrototypeOf(SVGGraphicsElement.prototype) === SVGElement.prototype && Object.prototype.hasOwnProperty.call(SVGGraphicsElement.prototype, 'getBBox') && m.svgRect instanceof SVGGraphicsElement && typeof m.svgRect.getBBox === 'function' && typeof m.svgG.getBBox === 'function' ? 'yes' : 'no'; })()"),
        "170: SVGGraphicsElement stands between SVGElement and SVGAElement; getBBox homes there and resolves on graphics elements");
    // Document placement and the emptied tables.
    Check(B170("(function(){ return ['createElement','createElementNS','createTextNode','createDocumentFragment','createAttribute','createAttributeNS','createComment','getElementsByTagName','getElementsByClassName','getAnimations','adoptNode','hasFocus','getSelection'].every(function (n) { return Object.prototype.hasOwnProperty.call(Document.prototype, n); }) && document.createElement === Document.prototype.createElement && Document.prototype.createElement.length === 1 && Document.prototype.createElementNS.length === 2 && Document.prototype.createTextNode.length === 1 && Document.prototype.createComment.length === 1 ? 'yes' : 'no'; })()"),
        "170: the Document family homes on Document.prototype (the DocumentFunctions table is empty -- instances resolve the registered functions themselves)");
    Check(B170("(function(){ var m = window.__s170; return !m.div.hasOwnProperty('getElementsByTagName') && m.div.getElementsByTagName === Element.prototype.getElementsByTagName && !m.div.hasOwnProperty('click') && m.div.click === HTMLElement.prototype.click ? 'yes' : 'no'; })()"),
        "170: the ElementFunctions table is empty at the descriptor level -- a plain element resolves the homed names through the prototypes, identically the registered functions, with no class-table copy");
    Check(B170("(function(){ var orig = Document.prototype.createElement; var marker = function () { return 'patched'; }; try { Document.prototype.createElement = marker; return document.createElement === marker ? 'yes' : 'no'; } finally { Document.prototype.createElement = orig; } })()"),
        "170: a patch of Document.prototype.createElement governs lookup");
    // The insertBefore arithmetic the ChildNode moves share.
    Check(B170("(function(){ function ids(h) { return Array.prototype.map.call(h.childNodes, function (n) { return n.id; }).join(','); } var h = document.createElement('div'); var A = document.createElement('a'); A.id = 'A'; var B = document.createElement('b'); B.id = 'B'; var C = document.createElement('c'); C.id = 'C'; h.appendChild(A); h.appendChild(B); h.appendChild(C); h.insertBefore(A, C); return ids(h) === 'B,A,C' ? 'yes' : 'no'; })()"),
        "170: insertBefore of a same-parent node from before the reference lands immediately before it ([A,B,C] insertBefore(A, C) is [B,A,C], Chrome's order)");
    // Per-tag identity beyond the census's div.
    Check(B170("(function(){ function idof(el, ctor) { return Object.getPrototypeOf(el) === ctor.prototype; } var u = document.createElement('wibble170'); return idof(document.createElement('canvas'), HTMLCanvasElement) && idof(document.createElement('span'), HTMLSpanElement) && idof(document.createElement('p'), HTMLParagraphElement) && idof(document.createElement('a'), HTMLAnchorElement) && idof(document.createElement('template'), HTMLTemplateElement) && idof(document.createElement('td'), HTMLTableCellElement) && idof(document.createElement('h2'), HTMLHeadingElement) && idof(document.createElement('audio'), HTMLAudioElement) && Object.getPrototypeOf(document.createElement('audio')) !== HTMLMediaElement.prototype && idof(u, HTMLUnknownElement) && u instanceof HTMLUnknownElement && Object.prototype.toString.call(document.createElement('div')) === '[object HTMLDivElement]' ? 'yes' : 'no'; })()"),
        "170: per-tag identity across the mapping (media elements take their own interfaces over HTMLMediaElement; an unmapped tag takes the adopted HTMLUnknownElement)");

    Console.WriteLine("interface migration S5 checks passed");
}
else Console.WriteLine("170: skipped (no Lexbor/JSC)");
    }
}

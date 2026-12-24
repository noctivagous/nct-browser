using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nct.Layout.Browser;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{

    // ---- interface migration S5: Node completeness and the new

    /// <summary>Node.baseURI (S5): the document's base URL. The
    /// bindings resolve no &lt;base&gt; element, so the value is
    /// the current navigation URL -- the source document.URL
    /// reads -- or about:blank for a detached document's nodes
    /// (that document never navigates).</summary>
    private static IntPtr GetBaseURI(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "about:blank");
        if (!string.IsNullOrEmpty(target.Bindings.DocumentKeyOf(target.Node)))
            return MakeString(ctx, "about:blank");
        return MakeString(ctx, target.Bindings.navigation?.CurrentUrl ?? "about:blank");
    }

    private static BrowserDocument.Node RootOf(DomBindings bindings, BrowserDocument.Node node, bool composed)
    {
        // Shadow maps are per store: resolve against the node's own
        // document (the page store would miss for scoped nodes and
        // could hit a colliding page id).
        var doc = bindings.ChildScopeOf(node) ?? bindings.document;
        var current = node;
        while (true)
        {
            if (current.Parent is { } parent) { current = parent; continue; }
            if (composed && doc.HostOf(current) is { } host) { current = host; continue; }
            return current;
        }
    }

    private static IntPtr CallGetRootNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        var composed = false;
        if (count >= 1)
        {
            var options = ReadArg(arguments, 0);
            if (options != IntPtr.Zero && JSValueIsObject(ctx, options))
                composed = JSValueToBoolean(ctx, GetNamedProp(ctx, options, "composed"));
        }
        return target.Bindings.WrapNode(RootOf(target.Bindings, target.Node, composed));
    }

    private static IntPtr CallHasChildNodes(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        return JSValueMakeBoolean(ctx, target is not null && target.Node.Children.Count > 0);
    }

    private static BrowserDocument.Node? NodeArg(IntPtr ctx, IntPtr arguments, nuint count)
    {
        if (count < 1) return null;
        var arg = ReadArg(arguments, 0);
        if (arg == IntPtr.Zero || !JSValueIsObject(ctx, arg)) return null;
        try { return TargetOf(arg)?.Node; } catch (InvalidCastException) { return null; }
    }

    private static IntPtr CallIsSameNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        var other = NodeArg(ctx, arguments, count);
        return JSValueMakeBoolean(ctx, target is not null && other is not null && other.Id == target.Node.Id);
    }

    private static IntPtr CallIsEqualNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        var other = NodeArg(ctx, arguments, count);
        return JSValueMakeBoolean(ctx, target is not null && other is not null && NodesEqual(target.Node, other));
    }

    /// <summary>The isEqualNode deep comparison: kind, namespace,
    /// name, text data, the attribute map (the facade's plain
    /// snapshot -- the enumeration boundary el.attributes
    /// observes) and the child list, recursively.</summary>
    private static bool NodesEqual(BrowserDocument.Node a, BrowserDocument.Node b)
    {
        if (a.Kind != b.Kind) return false;
        if (!string.Equals(a.Namespace, b.Namespace, StringComparison.Ordinal)) return false;
        switch (a.Kind)
        {
            case BrowserNodeKind.Text:
            case BrowserNodeKind.Comment:
                return string.Equals(a.Text, b.Text, StringComparison.Ordinal);
            case BrowserNodeKind.Element:
                if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal)) return false;
                var attrsA = a.Attributes;
                var attrsB = b.Attributes;
                if (attrsA.Count != attrsB.Count) return false;
                var mapB = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pair in attrsB) mapB[pair.Key] = pair.Value;
                foreach (var pair in attrsA)
                    if (!mapB.TryGetValue(pair.Key, out var valueB) || !string.Equals(pair.Value, valueB, StringComparison.Ordinal))
                        return false;
                break;
            case BrowserNodeKind.Document:
                break;
            default:
                if (!string.Equals(a.Name, b.Name, StringComparison.Ordinal)) return false;
                break;
        }
        var childrenA = a.Children;
        var childrenB = b.Children;
        if (childrenA.Count != childrenB.Count) return false;
        for (int i = 0; i < childrenA.Count; i++)
            if (!NodesEqual(childrenA[i], childrenB[i])) return false;
        return true;
    }

    private static IntPtr CallNormalize(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () => NormalizeSubtree(target.Bindings.document, target.Node));
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>normalize(): merge each run of adjacent text
    /// siblings into its first member and remove empty text
    /// nodes, over the whole subtree.</summary>
    private static void NormalizeSubtree(BrowserDocument document, BrowserDocument.Node node)
    {
        foreach (var child in node.Children.ToArray())
            NormalizeSubtree(document, child);
        BrowserDocument.Node? run = null;
        foreach (var child in node.Children.ToArray())
        {
            if (child.Kind == BrowserNodeKind.Text)
            {
                if (run is null) { run = child; continue; }
                document.SetText(run, (run.Text ?? "") + (child.Text ?? ""));
                document.Remove(node, child);
            }
            else run = null;
        }
        foreach (var child in node.Children.ToArray())
            if (child.Kind == BrowserNodeKind.Text && string.IsNullOrEmpty(child.Text))
                document.Remove(node, child);
    }

    private static List<BrowserDocument.Node> AncestorChain(BrowserDocument.Node node)
    {
        var chain = new List<BrowserDocument.Node>();
        for (var current = node; current is not null; current = current.Parent)
            chain.Add(current);
        return chain;
    }

    private static IntPtr CallCompareDocumentPosition(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNumber(ctx, 0);
        var other = NodeArg(ctx, arguments, count);
        var result = 0.0;
        Guard(ctx, ref exception, () =>
        {
            if (other is null)
                throw new InvalidOperationException("Node.compareDocumentPosition: the argument is not a Node.");
            var a = target.Node;
            var b = other;
            // Identity is reference-exact (node ids are unique per
            // store only -- a bare-id compare would equate a child
            // node with a colliding page node).
            if (ReferenceEquals(a, b)) { result = 0; return; }
            var rootA = RootOf(target.Bindings, a, composed: false);
            var rootB = RootOf(target.Bindings, b, composed: false);
            // Disconnected: Chrome's measured answer for detached
            // pairs is DISCONNECTED | IMPLEMENTATION_SPECIFIC |
            // FOLLOWING (37); cross-tree ordering beyond that is
            // implementation-specific by definition. Roots are
            // store-singletons, so reference comparison is
            // store-safe: nodes from different stores never share
            // a root object.
            if (!ReferenceEquals(rootA, rootB)) { result = 1 | 32 | 4; return; }
            var chainA = AncestorChain(a);
            var chainB = AncestorChain(b);
            if (chainB.Any(n => n.Id == a.Id)) { result = 16 | 4; return; } // b is contained by a and follows it
            if (chainA.Any(n => n.Id == b.Id)) { result = 8 | 2; return; } // b contains a and precedes it
            // Siblings in the tree-order sense: walk both
            // root-first chains to the divergence and compare the
            // branch children under the lowest common ancestor.
            var downA = Enumerable.Reverse(chainA).ToList();
            var downB = Enumerable.Reverse(chainB).ToList();
            int i = 0;
            while (i < downA.Count && i < downB.Count && downA[i].Id == downB[i].Id) i++;
            var branchA = downA[i];
            var branchB = downB[i];
            var parent = branchA.Parent!;
            int indexA = IndexOfChild(parent, branchA);
            int indexB = IndexOfChild(parent, branchB);
            result = indexB < indexA ? 2 : 4;
        });
        return JSValueMakeNumber(ctx, result);
    }

    /// <summary>The namespace lookup walk shared by the XPath
    /// engine's internal prefix resolution: xmlns / xmlns:prefix
    /// declarations on the node and its element ancestors, plus
    /// the element's own prefix binding. This is the XPath
    /// mechanism only -- the DOM Node namespace utilities below
    /// follow the HTML-document rule instead (A5).</summary>
    // T2d: an element's own prefix binding (DOM locate-a-namespace
    // step 1). Script-created elements consult the creation record:
    // the facade strips the prefix at creation, so the stored name
    // no longer names it. Detached documents keep qualified names,
    // and parsed content may too, so a stored name carrying a colon
    // is the fallback. No record and no colon means no prefix.
    private string? OwnNamespacePrefix(BrowserDocument.Node node)
    {
        if (nsPrefixByNode.TryGetValue(node, out var recorded)) return recorded;
        var ownName = node.Name ?? "";
        var colon = ownName.IndexOf(':');
        return colon >= 0 ? ownName[..colon] : null;
    }

    /// <summary>A5: the creation record alone (nsPrefixByNode).
    /// A recorded prefix is a real binding from createElementNS;
    /// a colon in a stored name is not -- parsed HTML elements
    /// carry the colon as part of the local name with a null
    /// prefix (Chrome: P:FOO tag, null prefix, all lookups null),
    /// so the fallback must never answer the DOM lookups.</summary>
    private string? RecordedPrefix(BrowserDocument.Node node) =>
        nsPrefixByNode.TryGetValue(node, out var recorded) && recorded.Length > 0 ? recorded : null;

    private string? LookupNamespaceUri(BrowserDocument.Node node, string? prefix)
    {
        BrowserDocument.Node? start = node.Kind == BrowserNodeKind.Document
            ? node.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element)
            : node;
        for (var current = start; current is not null; current = current.Parent)
        {
            if (current.Kind != BrowserNodeKind.Element) continue;
            if (current.Namespace is not null
                && string.Equals(OwnNamespacePrefix(current), prefix, StringComparison.Ordinal))
                return current.Namespace;
            var declared = string.IsNullOrEmpty(prefix)
                ? current.GetAttribute("xmlns")
                : current.GetAttribute("xmlns:" + prefix);
            if (declared is not null) return declared.Length == 0 ? null : declared;
        }
        return null;
    }

    /// <summary>A5: the DOM Node namespace lookup (locate-a-namespace),
    /// measured against Chrome 158. The predefined xml/xmlns
    /// namespaces answer directly; otherwise the element's own
    /// creation-record binding answers (a recorded prefix equal to
    /// the queried one resolves to the element's namespace), then
    /// the default xmlns declaration by name up the ancestor chain.
    /// Prefixed xmlns declarations are NOT consulted: in an HTML
    /// document they carry no attribute namespace (parsed and
    /// script-set alike), and neither lookup honors them -- every
    /// such probe reads null. The name-based prefixed walk above
    /// stays for the XPath engine only.</summary>
    private string? LookupNamespaceUriDom(BrowserDocument.Node node, string? prefix)
    {
        // The own binding answers real prefixes only; a null or
        // empty prefix falls through to the default declaration
        // (a recorded prefix never matches it).
        if (!string.IsNullOrEmpty(prefix)
            && node.Kind == BrowserNodeKind.Element && node.Namespace is not null
            && string.Equals(RecordedPrefix(node), prefix, StringComparison.Ordinal))
            return node.Namespace;
        if (!string.IsNullOrEmpty(prefix)) return null;
        BrowserDocument.Node? start = node.Kind == BrowserNodeKind.Document
            ? node.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element)
            : node;
        for (var current = start; current is not null; current = current.Parent)
        {
            if (current.Kind != BrowserNodeKind.Element) continue;
            var declared = current.GetAttribute("xmlns");
            if (declared is not null) return declared.Length == 0 ? null : declared;
        }
        return null;
    }

    private static IntPtr CallLookupNamespaceURI(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        var prefix = count >= 1 && !JSValueIsNull(ctx, ReadArg(arguments, 0)) && !JSValueIsUndefined(ctx, ReadArg(arguments, 0))
            ? ToManagedString(ctx, ReadArg(arguments, 0)) : null;
        if (prefix == "xml") return MakeString(ctx, "http://www.w3.org/XML/1998/namespace");
        if (prefix == "xmlns") return MakeString(ctx, "http://www.w3.org/2000/xmlns/");
        var found = target.Bindings.LookupNamespaceUriDom(target.Node, prefix);
        return found is null ? JSValueMakeNull(ctx) : MakeString(ctx, found);
    }

    /// <summary>A5: the DOM prefix lookup (locate-a-namespace-prefix),
    /// measured against Chrome 158. A null namespace answers null;
    /// otherwise the context element's own creation-record binding
    /// answers when its namespace matches (the T3 follow-up arm --
    /// detached and undeclared script elements resolve their own
    /// prefix). No declaration walk follows: prefixed xmlns
    /// declarations in an HTML document are invisible to this
    /// lookup (parsed and script-set alike read null), and the
    /// default xmlns declaration never yields a prefix.</summary>
    private static IntPtr CallLookupPrefix(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var ns = ToManagedString(ctx, ReadArg(arguments, 0));
        if (ns == "http://www.w3.org/XML/1998/namespace") return MakeString(ctx, "xml");
        if (ns == "http://www.w3.org/2000/xmlns/") return MakeString(ctx, "xmlns");
        BrowserDocument.Node? start = target.Node.Kind == BrowserNodeKind.Document
            ? target.Node.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element)
            : target.Node;
        if (start?.Kind == BrowserNodeKind.Element && start.Namespace is not null
            && string.Equals(start.Namespace, ns, StringComparison.Ordinal)
            && target.Bindings.RecordedPrefix(start) is { } own)
            return MakeString(ctx, own);
        return JSValueMakeNull(ctx);
    }

    private static IntPtr CallIsDefaultNamespace(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeBoolean(ctx, false);
        var ns = count >= 1 && !JSValueIsNull(ctx, ReadArg(arguments, 0)) && !JSValueIsUndefined(ctx, ReadArg(arguments, 0))
            ? ToManagedString(ctx, ReadArg(arguments, 0)) : null;
        var found = target.Bindings.LookupNamespaceUriDom(target.Node, null);
        return JSValueMakeBoolean(ctx, string.Equals(found ?? "", ns ?? "", StringComparison.Ordinal));
    }

    /// <summary>Text.wholeText (S5): the concatenation of this
    /// node's data with its contiguous text siblings'.</summary>
    private static IntPtr GetWholeText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "");
        var node = target.Node;
        var parent = node.Parent;
        if (parent is null) return MakeString(ctx, node.Text ?? "");
        var siblings = parent.Children;
        int at = IndexOfChild(parent, node);
        if (at < 0) return MakeString(ctx, node.Text ?? "");
        int start = at;
        while (start > 0 && siblings[start - 1].Kind == BrowserNodeKind.Text) start--;
        int end = at;
        while (end + 1 < siblings.Count && siblings[end + 1].Kind == BrowserNodeKind.Text) end++;
        var builder = new StringBuilder();
        for (int i = start; i <= end; i++) builder.Append(siblings[i].Text);
        return MakeString(ctx, builder.ToString());
    }

    // ---- ChildNode before / after / replaceWith (S5) -----------

    private static List<BrowserDocument.Node> ConvertChildNodeArgs(IntPtr ctx, IntPtr arguments, nuint count, DomBindings bindings, BrowserDocument? scope)
    {
        var nodes = new List<BrowserDocument.Node>();
        for (int i = 0; i < (int)count; i++)
        {
            var arg = ReadArg(arguments, i);
            BrowserDocument.Node? node = null;
            if (arg != IntPtr.Zero && JSValueIsObject(ctx, arg))
            {
                try { node = TargetOf(arg)?.Node; } catch (InvalidCastException) { }
            }
            if (node is null)
            {
                node = bindings.DocOfScope(scope).CreateText(ToManagedString(ctx, arg));
                bindings.RecordCreationScope(scope, node);
            }
            nodes.Add(node);
        }
        return nodes;
    }

    private static bool IsInclusiveAncestor(DomBindings bindings, BrowserDocument.Node candidate, BrowserDocument.Node node)
    {
        // A cycle is impossible across stores (the engine rejects
        // the insert), and bare ids collide across stores, so a
        // foreign candidate never qualifies -- without this gate a
        // coincidental id match would throw for the wrong reason.
        if (!bindings.NodesShareStore(candidate, node)) return false;
        for (var current = node; current is not null; current = current.Parent)
            if (ReferenceEquals(current, candidate)) return true;
        return false;
    }

    /// <summary>Inserts one converted node before the reference
    /// child (appends when the reference is null), applying the
    /// facade's post-detachment index convention -- the same
    /// adjustment insertBefore takes.</summary>
    private static void InsertConvertedBefore(BrowserDocument document, BrowserDocument.Node parent, BrowserDocument.Node node, BrowserDocument.Node? reference, DomBindings bindings)
    {
        int? index = null;
        if (reference is not null)
        {
            int at = IndexOfChild(parent, reference);
            if (node.Parent?.Id == parent.Id)
            {
                int current = IndexOfChild(parent, node);
                if (current >= 0 && current < at) at--;
            }
            index = at;
        }
        InsertChild(document, parent, node, index, bindings);
    }

    private static BrowserDocument.Node? FollowingReference(BrowserDocument.Node parent, BrowserDocument.Node self, HashSet<string> excluded)
    {
        var siblings = parent.Children;
        int at = IndexOfChild(parent, self);
        for (int i = at + 1; i < siblings.Count; i++)
            if (!excluded.Contains(siblings[i].Id)) return siblings[i];
        return null;
    }

    private static IntPtr CallChildNodeBefore(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () =>
        {
            var self = target.Node;
            var parent = self.Parent;
            if (parent is null) return;
            var nodes = ConvertChildNodeArgs(ctx, arguments, count, target.Bindings, target.Scope);
            foreach (var node in nodes)
                if (IsInclusiveAncestor(target.Bindings, node, parent))
                    throw new InvalidOperationException("ChildNode.before: an argument is an inclusive ancestor of the parent.");
            foreach (var node in nodes)
            {
                if (ReferenceEquals(node, self)) continue;
                InsertConvertedBefore(target.Bindings.DocOf(target), parent, node, self, target.Bindings);
            }
        });
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallChildNodeAfter(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () =>
        {
            var self = target.Node;
            var parent = self.Parent;
            if (parent is null) return;
            var nodes = ConvertChildNodeArgs(ctx, arguments, count, target.Bindings, target.Scope);
            foreach (var node in nodes)
                if (IsInclusiveAncestor(target.Bindings, node, parent))
                    throw new InvalidOperationException("ChildNode.after: an argument is an inclusive ancestor of the parent.");
            var reference = FollowingReference(parent, self, new HashSet<string>(nodes.Select(n => n.Id)));
            foreach (var node in nodes)
            {
                if (ReferenceEquals(node, self)) continue;
                InsertConvertedBefore(target.Bindings.DocOf(target), parent, node, reference, target.Bindings);
            }
        });
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallChildNodeReplaceWith(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () =>
        {
            var self = target.Node;
            var parent = self.Parent;
            if (parent is null) return;
            var converted = ConvertChildNodeArgs(ctx, arguments, count, target.Bindings, target.Scope);
            var selfIncluded = converted.Any(n => ReferenceEquals(n, self));
            var nodes = converted.Where(n => !ReferenceEquals(n, self)).ToList();
            // el.replaceWith(el) leaves el in place (Chrome).
            if (nodes.Count == 0 && selfIncluded) return;
            foreach (var node in nodes)
                if (IsInclusiveAncestor(target.Bindings, node, parent))
                    throw new InvalidOperationException("ChildNode.replaceWith: an argument is an inclusive ancestor of the parent.");
            var reference = FollowingReference(parent, self, new HashSet<string>(converted.Select(n => n.Id)));
            target.Bindings.DocOf(target).Remove(parent, self);
            foreach (var node in nodes)
                InsertConvertedBefore(target.Bindings.DocOf(target), parent, node, reference, target.Bindings);
        });
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Document.createComment on the MAIN document
    /// (S5): the name existed only on detached documents until
    /// this step; the main document's product is the facade's
    /// comment node wrapped by the Comment class, exactly the
    /// createTextNode shape.</summary>
    private static IntPtr CallCreateComment(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        var data = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : "";
        var comment = target.Bindings.DocOf(target).CreateComment(data);
        target.Bindings.RecordCreationScope(target.Scope, comment);
        return target.Bindings.WrapNode(comment);
    }

    /// <summary>getElementsByTagNameNS (S5) on Document and
    /// Element receivers: a live collection of the "tagns" kind
    /// (see LiveCollectionTarget.Current).</summary>
    private static IntPtr CallGetElementsByTagNameNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeNull(ctx);
        var ns = ToManagedString(ctx, ReadArg(arguments, 0));
        var name = ToManagedString(ctx, ReadArg(arguments, 1));
        return target.Bindings.MakeLiveCollection(target.Node, "tagns", ns + "\u0001" + name);
    }

    /// <summary>DocumentFragment.getElementById (S5,
    /// NonElementParentNode): the receiver's own subtree -- for a
    /// shadow root receiver, the shadow tree. (The document
    /// receiver keeps CallGetElementById; the shadow class's old
    /// table entry fell back to the document-wide search for
    /// every receiver, which this registration replaces for
    /// fragment receivers.)</summary>
    private static IntPtr CallFragmentGetElementById(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var wanted = ToManagedString(ctx, ReadArg(arguments, 0));
        var found = target.Bindings.DocOf(target).Descendants(target.Node)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == wanted);
        return found is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(found);
    }

    /// <summary>Element.getAttributeNames (S5): the facade's
    /// attribute snapshot keys in store order -- the same
    /// enumeration el.attributes observes (namespace attributes
    /// under encoded keys do not enumerate there either; the
    /// recorded facade boundary).</summary>
    private static IntPtr CallGetAttributeNames(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var names = target.Node.Attributes.Select(a => MakeString(ctx, a.Key)).ToArray();
        return target.Bindings.MakeArray(names);
    }

    /// <summary>Element.closest (S5): the selector core
    /// CallMatches uses, walked over the element and its element
    /// ancestors.</summary>
    /// <summary>Parses a script-supplied selector LIST (section
    /// 247): querySelector, querySelectorAll, matches and closest
    /// all take a list, so the parse is BrowserSelector.ParseList
    /// -- a single complex selector is a one-member list, and any
    /// invalid member fails the whole list. A rejection is
    /// logged with the selector text before the exception continues
    /// to the script (the stylesheet path has always logged its
    /// skipped selectors; the script path was silent, which made
    /// "Unsupported selector syntax" diagnostics unactionable).</summary>
    private static BrowserSelectorList ParseSelectorLogged(string selectorText)
    {
        try { return BrowserSelector.ParseList(selectorText); }
        catch (FormatException ex) { BrowserDebugLog.Log("selector", $"unsupported selector '{selectorText}': {ex.Message}"); throw; }
    }

    private static IntPtr CallClosest(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? found = null;
        Guard(ctx, ref exception, () =>
        {
            var selector = ParseSelectorLogged(ToManagedString(ctx, ReadArg(arguments, 0)));
            for (var node = target.Node; node is not null; node = node.Parent)
            {
                if (node.Kind != BrowserNodeKind.Element) continue;
                if (selector.Matches(target.Bindings.DocOf(target), target.Bindings.DocOf(target).DocumentNode, node, target.Bindings.SelectorInteraction(target.Bindings.DocOf(target)))) { found = node; break; }
            }
        });
        return found is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(found);
    }

    // ---- CharacterData surface ------------------------------------------------

    // The implementations behind the registered CharacterData
    // accessors (InstallMigratedMembers group 8): the brand
    // already gates the receiver to text/comment targets, and
    // these gate again on node kind as the second line. The
    // CharacterData methods below were table-served until S1
    // registered them (group 9) behind the same brand; their
    // kind gates remain as that second line. Tom's Hardware's
    // scripts referenced the
    // CharacterData global itself and died.

    private static bool IsCharacterData(BrowserDocument.Node node) =>
        node.Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment;

    private static IntPtr GetNodeName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "");
        // S4: the fragment-shaped names answer from the
        // classification (the seam), not from DisplayName's
        // case mapping, which uppercases the facade's
        // "#document-fragment" store name into
        // "#DOCUMENT-FRAGMENT" -- a derivation that disagreed
        // with the classification's own kinds (Chrome:
        // "#document-fragment"). The shadow-root case is the
        // classification's IsShadowRoot, the same facade record
        // the HostOf test read before.
        var classification = target.Bindings.Classify(target.Node);
        if (classification.IsShadowRoot) return MakeString(ctx, "#shadow-root");
        if (classification.IsFragment || classification.IsTemplateContent) return MakeString(ctx, "#document-fragment");
        return MakeString(ctx, DisplayName(target.Node));
    }

    private static IntPtr GetNodeValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        return IsCharacterData(target.Node) ? MakeString(ctx, target.Node.Text) : JSValueMakeNull(ctx);
    }

    private static bool SetNodeValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsCharacterData(target.Node)) return true;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetText(target.Node, JSValueIsNull(ctx, value) ? "" : ToManagedString(ctx, value)));
    }

    private static IntPtr GetData(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsCharacterData(target.Node)) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Node.Text);
    }

    private static bool SetData(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsCharacterData(target.Node)) return true;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetText(target.Node, ToManagedString(ctx, value)));
    }

    private static IntPtr GetDataLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsCharacterData(target.Node)) return JSValueMakeUndefined(ctx);
        return JSValueMakeNumber(ctx, target.Node.Text.Length);
    }

    private static int DataOffset(IntPtr ctx, IntPtr arguments, int index, int length, out bool inRange)
    {
        var raw = (long)JSValueToNumber(ctx, ReadArg(arguments, index), out _);
        inRange = raw >= 0 && raw <= length;
        return (int)Math.Clamp(raw, 0, length);
    }

    private static IntPtr CallSubstringData(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsCharacterData(target.Node) || count < 1) return MakeString(ctx, "");
        var text = target.Node.Text;
        var offset = DataOffset(ctx, arguments, 0, text.Length, out var inRange);
        if (!inRange) { exception = target.Bindings.MakeNamedError("IndexSizeError", "The offset is out of range."); return JSValueMakeUndefined(ctx); }
        var length = count >= 2 ? Math.Max(0L, (long)JSValueToNumber(ctx, ReadArg(arguments, 1), out _)) : text.Length - offset;
        return MakeString(ctx, text.Substring(offset, (int)Math.Min(length, text.Length - offset)));
    }

    private static IntPtr CallAppendData(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsCharacterData(target.Node) || count < 1) return JSValueMakeUndefined(ctx);
        var extra = ToManagedString(ctx, ReadArg(arguments, 0));
        Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetText(target.Node, target.Node.Text + extra));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallInsertData(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsCharacterData(target.Node) || count < 2) return JSValueMakeUndefined(ctx);
        var text = target.Node.Text;
        var offset = DataOffset(ctx, arguments, 0, text.Length, out var inRange);
        if (!inRange) { exception = target.Bindings.MakeNamedError("IndexSizeError", "The offset is out of range."); return JSValueMakeUndefined(ctx); }
        var extra = ToManagedString(ctx, ReadArg(arguments, 1));
        Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetText(target.Node, text.Insert(offset, extra)));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallDeleteData(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsCharacterData(target.Node) || count < 2) return JSValueMakeUndefined(ctx);
        var text = target.Node.Text;
        var offset = DataOffset(ctx, arguments, 0, text.Length, out var inRange);
        if (!inRange) { exception = target.Bindings.MakeNamedError("IndexSizeError", "The offset is out of range."); return JSValueMakeUndefined(ctx); }
        var length = Math.Max(0L, (long)JSValueToNumber(ctx, ReadArg(arguments, 1), out _));
        Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetText(target.Node, text.Remove(offset, (int)Math.Min(length, text.Length - offset))));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallReplaceData(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsCharacterData(target.Node) || count < 3) return JSValueMakeUndefined(ctx);
        var text = target.Node.Text;
        var offset = DataOffset(ctx, arguments, 0, text.Length, out var inRange);
        if (!inRange) { exception = target.Bindings.MakeNamedError("IndexSizeError", "The offset is out of range."); return JSValueMakeUndefined(ctx); }
        var length = Math.Max(0L, (long)JSValueToNumber(ctx, ReadArg(arguments, 1), out _));
        var extra = ToManagedString(ctx, ReadArg(arguments, 2));
        Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetText(target.Node,
            text.Remove(offset, (int)Math.Min(length, text.Length - offset)).Insert(offset, extra)));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSplitText(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || target.Node.Kind != BrowserNodeKind.Text || count < 1) return JSValueMakeNull(ctx);
        var node = target.Node;
        var text = node.Text;
        var offset = DataOffset(ctx, arguments, 0, text.Length, out var inRange);
        if (!inRange) { exception = target.Bindings.MakeNamedError("IndexSizeError", "The offset is out of range."); return JSValueMakeUndefined(ctx); }
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            created = document.CreateText(text[offset..]);
            target.Bindings.RecordCreationScope(target.Scope, created);
            document.SetText(node, text[..offset]);
            if (node.Parent is { } parent) document.Insert(parent, created, IndexOfChild(parent, node) + 1);
        });
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(created);
    }

    private static void SerializeNode(BrowserDocument document, StringBuilder builder, BrowserDocument.Node node)
    {
        switch (node.Kind)
        {
            case BrowserNodeKind.Text:
                builder.Append(node.Text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\u00A0", "&nbsp;"));
                break;
            case BrowserNodeKind.Comment:
                builder.Append("<!--").Append(node.Text).Replace("-->", "--&gt;").Append("-->");
                break;
            case BrowserNodeKind.Element:
                var name = node.Name ?? "";
                builder.Append('<').Append(name);
                foreach (var (attrName, attrValue) in node.Attributes)
                    builder.Append(' ').Append(attrName).Append("=\"")
                           .Append(attrValue.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("\u00A0", "&nbsp;")).Append('"');
                builder.Append('>');
                if (!VoidElements.Contains(name))
                {
                    // A template element serializes its CONTENTS
                    // (which are not its children) between its tags.
                    var inner = document.TemplateContentOf(node) ?? node;
                    foreach (var child in inner.Children) SerializeNode(document, builder, child);
                    builder.Append("</").Append(name).Append('>');
                }
                break;
        }
    }

    /// <summary>innerHTML setter: replaces the element's children with the
    /// parsed fragment (context = the element itself), through the same
    /// Lexbor fragment parse + HtmlImport path as insertAdjacentHTML, so
    /// the new children are ordinary document nodes: they generate boxes,
    /// lay out and paint like parser-built or DOM-API-built content.</summary>
    private static bool SetInnerHTML(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            var node = target.Node;
            // A template's innerHTML is its contents' innerHTML:
            // clear and fill the contents fragment, parsing in
            // the template element's context.
            var fill = document.TemplateContentOf(node) ?? node;
            foreach (var child in fill.Children) document.Remove(fill, child);
            var html = ToManagedString(ctx, value);
            if (html.Length > 0)
            {
                var inserted = InsertFragment(target.Bindings, document, fill, 0, node, html, "innerHTML");
                target.Bindings.NoteFragmentScripts(inserted, fill);
            }
        });
    }

    /// <summary>SVGGraphicsElement.getBBox(): the paint-layer geometry
    /// service's answer for the element (GEOMETRY-CONTRACT class 2).
    /// Elements without SVG geometry read the defined zero rect.</summary>
    private static IntPtr CallGetBBox(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        var bbox = target?.Bindings.LayoutFor(target)?.GetSvgBBox(target.Node.Id);
        var rect = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        void Set(string name, double value)
        {
            var jsName = JSStringCreateWithUTF8CString(name);
            JSObjectSetProperty(ctx, rect, jsName, JSValueMakeNumber(ctx, value), 0, out _);
            JSStringRelease(jsName);
        }
        Set("x", bbox?.X ?? 0);
        Set("y", bbox?.Y ?? 0);
        Set("width", bbox?.Width ?? 0);
        Set("height", bbox?.Height ?? 0);
        return rect;
    }

    /// <summary>SVGElement.createSVGRect(): the SVG 1.1 factory
    /// for a detached SVGRect, defined zero-initialised. Pages
    /// (D3-era survey code among them) call it off any SVG
    /// element, and a missing function throws where Chrome
    /// returns an object, so the host carries it on
    /// SVGElement.prototype like focus/blur above.</summary>
    private static IntPtr CallCreateSVGRect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var rect = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        void Set(string name)
        {
            var jsName = JSStringCreateWithUTF8CString(name);
            JSObjectSetProperty(ctx, rect, jsName, JSValueMakeNumber(ctx, 0), 0, out _);
            JSStringRelease(jsName);
        }
        Set("x");
        Set("y");
        Set("width");
        Set("height");
        return rect;
    }

    private static IntPtr CallGetAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var value = target.Node.GetAttribute(ToManagedString(ctx, ReadArg(arguments, 0)));
        return value is null ? JSValueMakeNull(ctx) : MakeString(ctx, value);
    }

    private static IntPtr CallSetAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && count >= 2)
        {
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            var value = ToManagedString(ctx, ReadArg(arguments, 1));
            var oldValue = target.Node.GetAttribute(name);
            Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, name, value));
            if (exception == IntPtr.Zero && oldValue != value) target.Bindings.FireAttributeChanged(target.Node, name, oldValue, value);
            if (exception == IntPtr.Zero && name is not null) target.Bindings.NoteContentAttributeSet(target.Node, name, value);
            if (exception == IntPtr.Zero && name is not null) target.Bindings.NoteAriaContentSet(target.Node, name);
            // WHATWG 4.8.11 attribute-change steps: setting src (non-null)
            // on a media element invokes the load algorithm.
            if (exception == IntPtr.Zero && value is not null &&
                name is not null && name.Equals("src", StringComparison.OrdinalIgnoreCase))
                target.Bindings.MediaSrcAttributeSet(target.Node);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRemoveAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && count >= 1)
        {
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            var oldValue = target.Node.GetAttribute(name);
            var foundBefore = target.Bindings.DocOf(target).FindAttribute(target.Node, name);
            var removed = false;
            Guard(ctx, ref exception, () => removed = target.Bindings.DocOf(target).RemoveAttribute(target.Node, name));
            if (exception == IntPtr.Zero && removed)
            {
                if (foundBefore is { } f) target.Bindings.DetachAttr(target.Node, f.Namespace, f.LocalName, f.Value);
                target.Bindings.FireAttributeChanged(target.Node, name, oldValue, null);
                if (name is not null) target.Bindings.NoteContentAttributeRemoved(target.Node, name);
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHasAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, target.Node.GetAttribute(ToManagedString(ctx, ReadArg(arguments, 0))) is not null);
    }

    /// <summary>Element.hasAttributes (this tranche, new): the
    /// plural companion of hasAttribute -- true when the element
    /// carries any attribute. Polymer's template parse calls it
    /// (guarded) on every template child; without it the guarded
    /// per-child attribute parse is silently skipped, diverging
    /// from Chrome in the same function whose unguarded
    /// attributes.length read was the kevlar upgrade failure.</summary>
    private static IntPtr CallHasAttributes(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, target.Node.Attributes.Count > 0);
    }

    /// <summary>Element.toggleAttribute (A3.3, new): removes the
    /// attribute and returns false when present (unless force is
    /// true), sets it to the empty string and returns true when
    /// absent (unless force is false). Attribute-change
    /// notification follows setAttribute/removeAttribute's
    /// discipline.</summary>
    private static IntPtr CallToggleAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        bool? force = count >= 2 && !JSValueIsUndefined(ctx, ReadArg(arguments, 1)) ? JSValueToBoolean(ctx, ReadArg(arguments, 1)) : null;
        var oldValue = target.Node.GetAttribute(name);
        var present = oldValue is not null;
        var foundBefore = present ? target.Bindings.DocOf(target).FindAttribute(target.Node, name) : null;
        if (present && force != true)
        {
            var removed = false;
            Guard(ctx, ref exception, () => removed = target.Bindings.DocOf(target).RemoveAttribute(target.Node, name));
            if (exception == IntPtr.Zero && removed) { if (foundBefore is { } f) target.Bindings.DetachAttr(target.Node, f.Namespace, f.LocalName, f.Value); target.Bindings.FireAttributeChanged(target.Node, name, oldValue, null); present = false; }
        }
        else if (!present && force != false)
        {
            Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, name, ""));
            if (exception == IntPtr.Zero) { target.Bindings.FireAttributeChanged(target.Node, name, null, ""); if (name is not null) target.Bindings.NoteAriaContentSet(target.Node, name); present = true; }
        }
        return JSValueMakeBoolean(ctx, present);
    }

    /// <summary>Inserts a node into a parent at an optional index,
    /// splicing a document fragment's children in its place (the
    /// fragment is left empty), as the DOM insertion algorithm
    /// requires. Whether a child splices is a classification
    /// question, answered by the S0 seam (Classify): the fragment
    /// population is the tracked fragment records plus template
    /// contents (the facade record) -- the same population
    /// GetNodeType and the Fragment brand compose. S4 rewired
    /// this funnel (and CallPrepend's arithmetic below) off the
    /// raw fragmentIds test it carried before: the answers were
    /// already the same, but only because every script door to
    /// a template content registers its id in fragmentIds
    /// first -- a producer-maintained invariant the census
    /// recorded; the classification makes it unnecessary. A
    /// shadow root is NOT spliced: it falls through to the
    /// facade Insert, which rejects it, as before.</summary>
    private static void InsertChild(BrowserDocument document, BrowserDocument.Node parent, BrowserDocument.Node child, int? index, DomBindings bindings)
    {
        // Inserting into a template element inserts into its
        // contents (the DOM's template insertion behaviour);
        // the contents are not the element's children.
        if (document.TemplateContentOf(parent) is { } content) parent = content;
        var parentKey = bindings.DocumentKeyOf(parent);
        var childClassification = bindings.Classify(child);
        if (childClassification.IsFragment || childClassification.IsTemplateContent)
        {
            int at = index ?? parent.Children.Count;
            foreach (var grand in child.Children.ToArray())
            {
                document.Insert(parent, grand, at < parent.Children.Count ? at : null);
                // Adoption keys live in the page's bare-id map
                // (iframes block-out): a scoped parent's subtree
                // resolves by root-walk instead, and writing its
                // bare ids would misattribute colliding page nodes.
                if (!parentKey.StartsWith("child:", StringComparison.Ordinal))
                    bindings.SetSubtreeDocumentKey(grand, parentKey);
                bindings.UpgradeInsertedSubtree(grand);
                at++;
            }
            return;
        }
        if (index is { } i && i < parent.Children.Count) document.Insert(parent, child, i);
        else document.Insert(parent, child);
        // Adoption on insertion: the inserted subtree takes the
        // parent's document (key "" is the page document).
        if (!parentKey.StartsWith("child:", StringComparison.Ordinal))
            bindings.SetSubtreeDocumentKey(child, parentKey);
        bindings.UpgradeInsertedSubtree(child);
    }

    // F4: an Attr node is never a valid child -- the blind
    // TargetOf cast below faults on AttrHolder private data with
    // an InvalidCastException the callback marshals as a string
    // (the recorded attributes-are-nodes failure), so the Attr
    // check runs first and raises the genuine HierarchyRequestError
    // DOMException the subtests assert (name, code, instanceof).
    private static IntPtr CallAppendChild(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var childObject = ReadArg(arguments, 0);
        if (JSValueIsObject(ctx, childObject) && AttrStateOf(childObject) is not null)
        {
            exception = target.Bindings.MakeNamedError("HierarchyRequestError", "appendChild: an attribute node cannot be inserted as a child.");
            return JSValueMakeNull(ctx);
        }
        var child = TargetOf(childObject);
        if (child is null) return JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () => InsertChild(target.Bindings.DocOf(target), target.Node, child.Node, null, target.Bindings));
        return childObject;
    }

    private static IntPtr CallInsertBefore(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var childObject = ReadArg(arguments, 0);
        if (JSValueIsObject(ctx, childObject) && AttrStateOf(childObject) is not null)
        {
            exception = target.Bindings.MakeNamedError("HierarchyRequestError", "insertBefore: an attribute node cannot be inserted as a child.");
            return JSValueMakeNull(ctx);
        }
        var child = TargetOf(childObject);
        if (child is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? reference = null;
        if (count >= 2 && !JSValueIsNull(ctx, ReadArg(arguments, 1)) && !JSValueIsUndefined(ctx, ReadArg(arguments, 1)))
            reference = TargetOf(ReadArg(arguments, 1))?.Node;
        Guard(ctx, ref exception, () =>
        {
            int? index = null;
            if (reference is not null)
            {
                int at = IndexOfChild(target.Node, reference);
                if (at < 0) throw new InvalidOperationException("insertBefore: the reference node is not a child of this node.");
                // S5 (measured against Chrome): the facade's
                // Insert index counts positions in the child
                // list AFTER the moved child detaches, so a
                // same-parent move from before the reference
                // inserts one slot earlier than the reference's
                // pre-detachment index -- [A,B,C].insertBefore(A,
                // C) is [B,A,C], not [B,C,A]. (CallReplaceChild
                // already had the correct shape: it removes
                // first and computes the index fresh.)
                if (ReferenceEquals(child.Node.Parent, target.Node))
                {
                    int childAt = IndexOfChild(target.Node, child.Node);
                    if (childAt >= 0 && childAt < at) at--;
                }
                index = at;
            }
            InsertChild(target.Bindings.DocOf(target), target.Node, child.Node, index, target.Bindings);
        });
        return childObject;
    }

    private static IntPtr CallRemoveChild(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var childObject = ReadArg(arguments, 0);
        var child = TargetOf(childObject);
        if (child is null) return JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () =>
        {
            if (!ReferenceEquals(child.Node.Parent, target.Node)) throw new InvalidOperationException("removeChild: the node is not a child of this node.");
            target.Bindings.DocOf(target).Remove(target.Node, child.Node);
        });
        return childObject;
    }

    /// <summary>Node.replaceChild (A3.3: the one Node mutation
    /// operation with no prior implementation). Replaces oldChild
    /// with newChild and returns oldChild; the insertion goes
    /// through InsertChild, so fragment splicing, template-content
    /// redirection and adoption behave as appendChild's do. The
    /// insertion reference is oldChild's next sibling, adjusted
    /// when that sibling is newChild itself; newChild === oldChild
    /// is a no-op returning oldChild.</summary>
    private static IntPtr CallReplaceChild(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeNull(ctx);
        var newObject = ReadArg(arguments, 0);
        var oldObject = ReadArg(arguments, 1);
        // A null/undefined argument is not a node (TargetOf on the
        // null immediate faults inside JSObjectGetPrivate -- the
        // hazard CallContains' note records).
        if (JSValueIsNull(ctx, newObject) || JSValueIsUndefined(ctx, newObject) || JSValueIsNull(ctx, oldObject) || JSValueIsUndefined(ctx, oldObject)) return JSValueMakeNull(ctx);
        if (JSValueIsObject(ctx, newObject) && AttrStateOf(newObject) is not null)
        {
            exception = target.Bindings.MakeNamedError("HierarchyRequestError", "replaceChild: an attribute node cannot be inserted as a child.");
            return JSValueMakeNull(ctx);
        }
        var newChild = TargetOf(newObject);
        var oldChild = TargetOf(oldObject);
        if (newChild is null || oldChild is null) return JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            var parent = target.Node;
            if (!ReferenceEquals(oldChild.Node.Parent, parent)) throw new InvalidOperationException("replaceChild: the node to be replaced is not a child of this node.");
            if (ReferenceEquals(newChild.Node, oldChild.Node)) return;
            var siblings = parent.Children;
            int oldAt = IndexOfChild(parent, oldChild.Node);
            BrowserDocument.Node? reference = oldAt + 1 < siblings.Count ? siblings[oldAt + 1] : null;
            if (reference is not null && ReferenceEquals(reference, newChild.Node))
                reference = oldAt + 2 < siblings.Count ? siblings[oldAt + 2] : null;
            document.Remove(parent, oldChild.Node);
            int? index = reference is null ? null : IndexOfChild(parent, reference);
            InsertChild(document, parent, newChild.Node, index, target.Bindings);
        });
        return oldObject;
    }

    /// <summary>Node.contains (A3.3, new): an inclusive ancestor
    /// walk over the light tree; contains(null) is false. Shadow
    /// content is not contained by its host under this walk (the
    /// composed-tree relation is isConnected's business).</summary>
    private static IntPtr CallContains(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        // contains(null) is spec'd input (false), and the null
        // immediate must never reach TargetOf: JSObjectGetPrivate
        // dereferences the value cell, and the null/undefined
        // immediates have none -- a hard native fault, measured
        // (section 139's first run died here, 0xC0000005 in
        // JSObjectGetPrivate via TargetOf). The same latent hazard
        // sits under every pre-existing implementation that
        // TargetOf's a possibly-null argument; contains is the
        // first to meet it because null is a named input here.
        var arg = ReadArg(arguments, 0);
        if (JSValueIsNull(ctx, arg) || JSValueIsUndefined(ctx, arg)) return JSValueMakeBoolean(ctx, false);
        var other = TargetOf(arg);
        if (other is null) return JSValueMakeBoolean(ctx, false);
        // Reference-exact: bare ids collide across stores, so a
        // scoped node would otherwise "contain" a colliding page
        // node and vice versa.
        for (var current = other.Node; current is not null; current = current.Parent)
            if (ReferenceEquals(current, target.Node)) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, false);
    }

    private static IntPtr CallCreateDocumentFragment(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? fragment = null;
        Guard(ctx, ref exception, () =>
        {
            fragment = target.Bindings.DocOf(target).CreateElement("#document-fragment");
            target.Bindings.RecordCreationScope(target.Scope, fragment);
            target.Bindings.fragmentIds.Add(target.Bindings.StoreQualifiedId(fragment));
        });
        return fragment is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(fragment);
    }

    private static IntPtr CallRemove(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target?.Node.Parent is { } parent)
            Guard(ctx, ref exception, () => target.Bindings.DocOf(target).Remove(parent, target.Node));
        return JSValueMakeUndefined(ctx);
    }

    private static BrowserDocument.Node CloneNodeTree(BrowserDocument document, BrowserDocument.Node node, bool deep)
    {
        var clone = node.Kind switch
        {
            // S4: a shadow root clones as a document fragment
            // (Chrome's shape): the clone has no host, so it
            // takes the fragment store name, and the clone /
            // import consumers register its fragment
            // classification from the source's classification
            // (below).
            BrowserNodeKind.Element when document.HostOf(node) is not null => document.CreateElement("#document-fragment"),
            BrowserNodeKind.Element => document.CreateElement(node.Name!, node.Namespace),
            BrowserNodeKind.Text => document.CreateText(node.Text),
            BrowserNodeKind.Comment => document.CreateComment(node.Text),
            _ => document.CreateText(""),
        };
        if (node.Kind == BrowserNodeKind.Element)
            foreach (var (name, value) in node.Attributes) document.SetAttribute(clone, name, value);
        if (deep)
        {
            foreach (var child in node.Children) document.Insert(clone, CloneNodeTree(document, child, true));
            // A deep clone of a template clones its contents
            // into the clone's own contents fragment (the clone
            // received a fresh fragment from CreateElement).
            if (document.TemplateContentOf(node) is { } sourceContent && document.TemplateContentOf(clone) is { } cloneContent)
                foreach (var child in sourceContent.Children) document.Insert(cloneContent, CloneNodeTree(document, child, true));
        }
        return clone;
    }

    private static IntPtr CallCloneNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        bool deep = count >= 1 && JSValueToBoolean(ctx, ReadArg(arguments, 0));
        BrowserDocument.Node? clone = null;
        Guard(ctx, ref exception, () =>
        {
            clone = CloneNodeTree(target.Bindings.DocOf(target), target.Node, deep);
            target.Bindings.RecordCreationScope(target.Scope, clone);
            target.Bindings.CarryScriptStateToClone(target.Node, clone);
            target.Bindings.CarryClonableShadow(target.Node, clone, deep);
            // S4: the clone's fragment classification carries
            // from the source's classification (the seam), not
            // the raw fragment record alone: fragment records,
            // template contents and shadow roots all clone as
            // fragments.
            var sourceClassification = target.Bindings.Classify(target.Node);
            if (sourceClassification.IsFragment || sourceClassification.IsTemplateContent || sourceClassification.IsShadowRoot)
                target.Bindings.fragmentIds.Add(target.Bindings.StoreQualifiedId(clone));
        });
        return clone is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(clone);
    }

    // ---- core Node surface: nodeType, child/sibling navigation, dataset ---

    // The traversal properties every DOM library assumes. childNodes
    // re-snapshots on each read (the same shape as children above);
    // the getElementsBy* collections are the live surface.

    private static IntPtr GetNodeType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNumber(ctx, 0);
        // S3: the fragment test consults the classification (the
        // S0 record noted this getter as the fourth fragmentIds
        // consumer the seam did not rewire): a fragment record, a
        // template content or a shadow root all read 11.
        var classification = target.Bindings.Classify(target.Node);
        if (classification.IsFragment || classification.IsTemplateContent || classification.IsShadowRoot)
            return JSValueMakeNumber(ctx, 11);
        return JSValueMakeNumber(ctx, target.Node.Kind switch
        {
            BrowserNodeKind.Element => 1,
            BrowserNodeKind.Text => 3,
            BrowserNodeKind.Comment => 8,
            _ => 9,
        });
    }

    private static IntPtr GetFirstChild(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var first = target?.Node.Children.FirstOrDefault();
        return first is null || target is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(first);
    }

    private static IntPtr GetLastChild(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var last = target?.Node.Children.LastOrDefault();
        return last is null || target is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(last);
    }

    private static IntPtr GetChildNodes(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        return target.Bindings.MakeLiveNodeList(target.Node);
    }

    private static IntPtr GetParentNode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target?.Node.Parent is { } parent ? target.Bindings.WrapNode(parent) : JSValueMakeNull(ctx);
    }

    private static IntPtr SiblingOf(IntPtr ctx, IntPtr obj, int delta)
    {
        var target = TargetOf(obj);
        if (target?.Node.Parent is not { } parent) return JSValueMakeNull(ctx);
        var siblings = parent.Children;
        for (int i = 0; i < siblings.Count; i++)
            if (siblings[i].Id == target.Node.Id)
            {
                int at = i + delta;
                return at >= 0 && at < siblings.Count ? target.Bindings.WrapNode(siblings[at]) : JSValueMakeNull(ctx);
            }
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetNextSibling(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SiblingOf(ctx, obj, +1);
    }

    private static IntPtr GetPreviousSibling(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SiblingOf(ctx, obj, -1);
    }

    // dataset: a DOMStringMap over the element's data-* attributes,
    // dynamic like the style object — camelCase names map to
    // kebab-case attributes, so reads, writes and deletes are
    // attribute operations the cascade and getAttribute both see.

    private IntPtr CreateDatasetClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctDataset"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasDatasetProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getDatasetProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(setDatasetProperty),
            deleteProperty = Marshal.GetFunctionPointerForDelegate(deleteDatasetProperty),
        };
        return JSClassCreate(ref definition);
    }

    private static IntPtr GetDataset(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        if (bindings.datasets.TryGetValue(target.Node.Id, out var cached)) return cached;
        var handle = GCHandle.Alloc(new Target(bindings, target.Node));
        var map = JSObjectMake(ctx, bindings.datasetClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(ctx, map);
        bindings.datasets[target.Node.Id] = map;
        return map;
    }

    private static string DatasetKey(IntPtr propertyName) => "data-" + CamelToKebab(FromName(propertyName));

    private static bool DatasetHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName) =>
        TargetOf(obj)?.Node.GetAttribute(DatasetKey(propertyName)) is not null;

    private static IntPtr DatasetGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var value = target?.Node.GetAttribute(DatasetKey(propertyName));
        return value is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, value);
    }

    private static bool DatasetSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        target.Bindings.DocOf(target).SetAttribute(target.Node, DatasetKey(propertyName), ToManagedString(ctx, value));
        return true;
    }

    private static bool DatasetDeleteProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        target.Bindings.DocOf(target).RemoveAttribute(target.Node, DatasetKey(propertyName));
        return true;
    }

    // ---- NodeFilter / TreeWalker / NodeIterator ---------------------------

    // Implemented in script over the live node surface (nodeType,
    // childNodes, firstChild/lastChild, siblings, parentNode), in
    // the structuredClone/geometry tradition: the traversal is
    // live against DOM mutation because every step re-reads the
    // live accessors. The walker's FILTER_REJECT prunes a subtree;
    // the iterator is a flat document-order sequence where REJECT
    // only skips the node.
    private void InstallTraversal()
    {
        var doc = GetGlobalProp("document");
        var installer = EvaluateFunction(TraversalSetupSource);
        if (installer == IntPtr.Zero || doc == IntPtr.Zero) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, doc);
            JSObjectCallAsFunction(context, installer, JSContextGetGlobalObject(context), 1, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // document.createRange + Range, implemented in script over the live
    // node surface next to the traversal family (Tranche A).
    private void InstallRange()
    {
        var doc = GetGlobalProp("document");
        var installer = EvaluateFunction(RangeSetupSource);
        if (installer == IntPtr.Zero || doc == IntPtr.Zero) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, doc);
            JSObjectCallAsFunction(context, installer, JSContextGetGlobalObject(context), 1, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}

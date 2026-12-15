using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.XPath;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- XPath (T2d) -----------------------------------------------------------------
    // document.evaluate + XPathEvaluator + XPathExpression + XPathNSResolver +
    // XPathResult for the light tree (seed gap batch-3 #1; entirely absent
    // before this step: zero XPath hits in src). The engine is a pinned
    // submodule, so the store exposes no namespaced-attribute enumeration;
    // the design works within that: the projection copies plain attributes
    // (xmlns:* declarations included, which is what makes prefixes
    // resolvable), and namespaced attributes stay readable through
    // getAttributeNS but off the attribute axis -- a recorded limit.
    //
    // Mechanism: each evaluate() projects the light-tree scope into a
    // System.Xml.XmlDocument snapshot and runs the BCL XPath 1.0 engine
    // over it (full axes/functions fidelity for the supported model),
    // mapping result nodes back to live wrappers by identity. Results
    // snapshot at evaluate time; the document Version stamps iterators
    // (mutation invalidates them, per spec). Shadow roots and template
    // contents never enter the projection (same invisibility as
    // querySelector's light-tree scope). Element prefixes lost at
    // createElementNS are re-synthesized from in-scope xmlns:* (the
    // lookupNamespaceURI walk); unresolvable URIs get ns{N} with a root
    // declaration, so URI-keyed matching stays exact.
    //
    // Covered: evaluate/createExpression/createNSResolver on live,
    // child and detached documents; XPathEvaluator construction +
    // evaluate; scalar types with XPath coercions; node iterators and
    // snapshots with invalidation; single-node results; malformed
    // expressions throw SyntaxError, type mismatches TypeError (the
    // modern Chrome names for INVALID_EXPRESSION_ERR / TYPE_ERR).
    // Follow-ups, not this step: Attr-context evaluate, namespace-axis
    // nodes beyond their xmlns:* attribute mapping, expression result
    // reuse, validation-blocking submit (T2c note), namespace-URI
    // attribute-axis enumeration (needs engine enumeration).
    private sealed class XPathEvaluatorState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
    }

    private sealed class XPathExpressionState(DomBindings bindings, XPathExpression compiled)
    {
        public DomBindings Bindings = bindings;
        public XPathExpression Compiled = compiled;
    }

    private sealed class XPathNSResolverState(DomBindings bindings, BrowserDocument.Node node)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument.Node Node = node;
    }

    private sealed class XPathItem
    {
        public required BrowserDocument.Node Real;
        public string? AttrLocal;
        public string? AttrValue;
    }

    private sealed class XPathResultState(DomBindings bindings, BrowserDocument document, long version)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument Document = document;
        public long Version = version;
        public ushort RequestedType;
        public ushort ResolvedType;
        public double NumberValue;
        public string StringValue = "";
        public bool BooleanValue;
        public List<XPathItem> Nodes = new();
        public int IteratorIndex;
    }

    private static readonly HashSet<IntPtr> xpathEvaluatorHandles = new();
    private static readonly HashSet<IntPtr> xpathExpressionHandles = new();
    private static readonly HashSet<IntPtr> xpathResultHandles = new();
    private static readonly HashSet<IntPtr> xpathNSResolverHandles = new();

    private IntPtr xpathEvaluatorClass;
    private IntPtr xpathExpressionClass;
    private IntPtr xpathResultClass;
    private IntPtr xpathNSResolverClass;

    private static XPathEvaluatorState? XPathEvaluatorTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as XPathEvaluatorState;
    }

    private static XPathExpressionState? XPathExpressionTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as XPathExpressionState;
    }

    private static XPathResultState? XPathResultTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as XPathResultState;
    }

    private static XPathNSResolverState? XPathNSResolverTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as XPathNSResolverState;
    }

    private void InstallXPath()
    {
        xpathEvaluatorClass = CreateConstructibleClass("XPathEvaluator",
            [],
            [("createExpression", CallCreateExpression, 2), ("createNSResolver", CallCreateNSResolver, 1), ("evaluate", CallEvaluatorEvaluate, 5)],
            ConstructXPathEvaluator);
        // Evaluated factory (the Blob pattern): JSObjectMakeConstructor
        // objects report typeof "object" on this JavaScriptCore build,
        // and the surface pin requires a genuine function.
        SetGlobal("__nctMakeXPathEvaluator", MakeHostFunction("makeXPathEvaluator"));
        var evaluatorFunc = EvaluateFunction("(function XPathEvaluator(){ if (!new.target) throw new TypeError(\"Constructor XPathEvaluator requires 'new' operator.\"); var o = __nctMakeXPathEvaluator(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("XPathEvaluator", evaluatorFunc);
        interfaceNames[evaluatorFunc] = "XPathEvaluator";
        InstallHasInstance("XPathEvaluator");
        var evaluatorIface = ClassProtoOf(xpathEvaluatorClass);
        SetProp(evaluatorFunc, "prototype", evaluatorIface);
        SetProp(evaluatorIface, "constructor", evaluatorFunc);

        xpathExpressionClass = CreateClass("XPathExpression",
            [],
            [("evaluate", CallXPathExpressionEvaluate, 3)]);
        var objectProto = EvaluateFunction("(Object.prototype)");
        MakeInterface("XPathExpression", objectProto, InterfaceKind.Illegal);
        var expressionProto = AdoptClassPrototype(xpathExpressionClass, "XPathExpression", objectProto);

        xpathResultClass = CreateClass("XPathResult",
            [("resultType", GetXPathResultType, null, 2), ("numberValue", GetXPathNumberValue, null, 2),
             ("stringValue", GetXPathStringValue, null, 2), ("booleanValue", GetXPathBooleanValue, null, 2),
             ("singleNodeValue", GetXPathSingleNodeValue, null, 2), ("invalidIteratorState", GetXPathInvalidIteratorState, null, 2),
             ("snapshotLength", GetXPathSnapshotLength, null, 2)],
            [("iterateNext", CallXPathIterateNext, 0), ("snapshotItem", CallXPathSnapshotItem, 1)]);
        MakeInterface("XPathResult", objectProto, InterfaceKind.Illegal);
        var resultProto = AdoptClassPrototype(xpathResultClass, "XPathResult", objectProto);
        RunScript("""
            (function () {
              var values = {
                ANY_TYPE: 0, NUMBER_TYPE: 1, STRING_TYPE: 2, BOOLEAN_TYPE: 3,
                UNORDERED_NODE_ITERATOR_TYPE: 4, ORDERED_NODE_ITERATOR_TYPE: 5,
                UNORDERED_NODE_SNAPSHOT_TYPE: 6, ORDERED_NODE_SNAPSHOT_TYPE: 7,
                ANY_UNORDERED_NODE_TYPE: 8, FIRST_ORDERED_NODE_TYPE: 9
              };
              for (var key in values) { XPathResult[key] = values[key]; XPathResult.prototype[key] = values[key]; }
            })();
            """);

        xpathNSResolverClass = CreateClass("XPathNSResolver",
            [],
            [("lookupNamespaceURI", CallXPathNSLookup, 1)]);
    }

    private static IntPtr ConstructXPathEvaluator(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new XPathEvaluatorState(bindings);
        var obj = JSObjectMake(ctx, bindings.xpathEvaluatorClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        xpathEvaluatorHandles.Add(obj);
        return obj;
    }

    private IntPtr MakeXPathEvaluatorFromHost(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (disposed) return JSValueMakeUndefined(ctx);
        var state = new XPathEvaluatorState(this);
        var obj = JSObjectMake(ctx, xpathEvaluatorClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        xpathEvaluatorHandles.Add(obj);
        return obj;
    }

    // ---- projection ------------------------------------------------------------------
    private sealed class XPathProjection
    {
        public required XmlDocument Document;
        public readonly Dictionary<XmlNode, BrowserDocument.Node> Real = new();
        public readonly Dictionary<string, XmlNode> ByRealId = new();
        public readonly Dictionary<string, string> Synthesized = new(StringComparer.Ordinal);
        public int SynthCounter;
    }

    private static string XPathLocalName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var colon = name.IndexOf(':');
        return colon >= 0 ? name[(colon + 1)..] : name;
    }

    private string? XPathInScopePrefix(BrowserDocument.Node node, string uri)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            if (current.Kind != BrowserNodeKind.Element) continue;
            if (string.Equals(LookupNamespaceUri(current, null) ?? "", uri, StringComparison.Ordinal))
            {
                var local = XPathLocalName(current.Name);
                if (!string.IsNullOrEmpty(local)) return "";
            }
            foreach (var pair in current.Attributes)
            {
                if (pair.Key.StartsWith("xmlns:", StringComparison.Ordinal) && string.Equals(pair.Value, uri, StringComparison.Ordinal))
                    return pair.Key.Substring(6);
            }
        }
        return null;
    }

    private void ProjectXPathNode(XPathProjection projection, XmlNode parent, BrowserDocument.Node node)
    {
        switch (node.Kind)
        {
            case BrowserNodeKind.Element:
            {
                var uri = node.Namespace ?? "";
                var local = XPathLocalName(node.Name);
                XmlElement element;
                if (string.IsNullOrEmpty(uri)) element = projection.Document.CreateElement(local);
                else
                {
                    var prefix = XPathInScopePrefix(node, uri);
                    if (prefix is null)
                    {
                        if (!projection.Synthesized.TryGetValue(uri, out prefix))
                        {
                            prefix = "ns" + projection.SynthCounter++;
                            projection.Synthesized[uri] = prefix;
                        }
                    }
                    element = string.IsNullOrEmpty(prefix)
                        ? projection.Document.CreateElement(local, uri)
                        : projection.Document.CreateElement(prefix, local, uri);
                }
                parent.AppendChild(element);
                projection.Real[element] = node;
                projection.ByRealId[node.Id] = element;
                foreach (var pair in node.Attributes)
                {
                    var key = pair.Key;
                    try
                    {
                        if (key.StartsWith("xmlns:", StringComparison.Ordinal))
                            element.SetAttribute(key, pair.Value);
                        else if (key == "xmlns")
                            element.SetAttribute(key, pair.Value);
                        else if (key.Contains(':'))
                        {
                            var colon = key.IndexOf(':');
                            var attrPrefix = key[..colon];
                            var attrLocal = key[(colon + 1)..];
                            var attrNs = LookupNamespaceUri(node, attrPrefix);
                            if (string.IsNullOrEmpty(attrNs)) element.SetAttribute(attrLocal, pair.Value);
                            else
                            {
                                var created = projection.Document.CreateAttribute(attrPrefix, attrLocal, attrNs);
                                created.Value = pair.Value;
                                element.SetAttributeNode(created);
                            }
                        }
                        else element.SetAttribute(key, pair.Value);
                    }
                    catch (XmlException) { try { element.SetAttribute(XPathLocalName(key), pair.Value); } catch (XmlException) { } }
                }
                foreach (var child in node.Children) ProjectXPathNode(projection, element, child);
                break;
            }
            case BrowserNodeKind.Text:
                parent.AppendChild(projection.Document.CreateTextNode(node.Text));
                projection.Real[parent.LastChild!] = node;
                break;
            case BrowserNodeKind.Comment:
                parent.AppendChild(projection.Document.CreateComment(node.Text));
                projection.Real[parent.LastChild!] = node;
                break;
        }
    }

    private XPathProjection ProjectXPathScope(BrowserDocument document, BrowserDocument.Node scopeRoot)
    {
        var projection = new XPathProjection { Document = new XmlDocument() };
        if (scopeRoot.Kind == BrowserNodeKind.Document)
        {
            foreach (var child in scopeRoot.Children) ProjectXPathNode(projection, projection.Document, child);
            projection.Real[projection.Document] = scopeRoot;
            projection.ByRealId[scopeRoot.Id] = projection.Document;
        }
        else
        {
            ProjectXPathNode(projection, projection.Document, scopeRoot);
        }
        foreach (var (uri, prefix) in projection.Synthesized)
        {
            try { projection.Document.DocumentElement?.SetAttribute("xmlns:" + prefix, uri); } catch (XmlException) { }
        }
        return projection;
    }

    // ---- namespace resolution -----------------------------------------------------------
    private static readonly Regex XPathPrefixProbe = new(@"(?<![A-Za-z0-9_.\-])([A-Za-z_][\w.\-]*):(?!:)", RegexOptions.Compiled);

    private string? CallResolverPrefix(IntPtr ctx, IntPtr resolver, IntPtr lookupFn, string prefix, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var thisObject = resolver;
        if (lookupFn != IntPtr.Zero)
        {
            var argBuffer = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(argBuffer, 0, MakeString(ctx, prefix));
                var found = JSObjectCallAsFunction(ctx, lookupFn, thisObject, 1, argBuffer, out exception);
                if (exception != IntPtr.Zero || found == IntPtr.Zero) return null;
                if (JSValueIsNull(ctx, found) || JSValueIsUndefined(ctx, found)) return null;
                return ToManagedString(ctx, found);
            }
            finally { Marshal.FreeHGlobal(argBuffer); }
        }
        return null;
    }

    private XmlNamespaceManager BuildXPathManager(IntPtr ctx, string expression, IntPtr resolver, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var manager = new XmlNamespaceManager(new NameTable());
        manager.AddNamespace("xml", "http://www.w3.org/XML/1998/namespace");
        if (resolver == IntPtr.Zero || JSValueIsNull(ctx, resolver) || JSValueIsUndefined(ctx, resolver)) return manager;
        IntPtr lookupFn = IntPtr.Zero;
        IntPtr lookupThis = resolver;
        if (IsFunctionValue(ctx, resolver))
        {
            lookupFn = resolver;
            lookupThis = JSContextGetGlobalObject(ctx);
        }
        else if (JSValueIsObject(ctx, resolver))
        {
            var candidate = GetNamedProp(ctx, resolver, "lookupNamespaceURI");
            if (candidate != IntPtr.Zero && IsFunctionValue(ctx, candidate)) lookupFn = candidate;
            else return manager;
        }
        else return manager;
        foreach (Match match in XPathPrefixProbe.Matches(expression))
        {
            var prefix = match.Groups[1].Value;
            if (manager.HasNamespace(prefix)) continue;
            var uri = CallResolverPrefix(ctx, lookupThis, lookupFn, prefix, out exception);
            if (exception != IntPtr.Zero) return manager;
            if (!string.IsNullOrEmpty(uri)) manager.AddNamespace(prefix, uri);
        }
        return manager;
    }

    private static IntPtr CallXPathNSLookup(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = xpathNSResolverHandles.Contains(thisObject) ? XPathNSResolverTargetOf(thisObject) : null;
        if (state is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeNull(ctx); }
        var prefix = count >= 1 && !JSValueIsNull(ctx, ReadArg(arguments, 0)) && !JSValueIsUndefined(ctx, ReadArg(arguments, 0))
            ? ToManagedString(ctx, ReadArg(arguments, 0)) : null;
        if (prefix == "xml") return MakeString(ctx, "http://www.w3.org/XML/1998/namespace");
        if (prefix == "xmlns") return MakeString(ctx, "http://www.w3.org/2000/xmlns/");
        var found = state.Bindings.LookupNamespaceUri(state.Node, prefix);
        return found is null ? JSValueMakeNull(ctx) : MakeString(ctx, found);
    }

    // ---- expression --------------------------------------------------------------------
    private IntPtr MakeXPathExpression(IntPtr ctx, string expression, IntPtr resolver, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        XPathExpression compiled;
        try
        {
            var manager = BuildXPathManager(ctx, expression, resolver, out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
            compiled = XPathExpression.Compile(expression, manager);
        }
        catch (XPathException ex)
        {
            exception = MakeNamedErrorStatic(ctx, "SyntaxError", ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        var state = new XPathExpressionState(this, compiled);
        var obj = JSObjectMake(ctx, xpathExpressionClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        xpathExpressionHandles.Add(obj);
        return obj;
    }

    private static IntPtr CallCreateExpression(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var evaluator = xpathEvaluatorHandles.Contains(thisObject) ? XPathEvaluatorTargetOf(thisObject) : null;
        if (evaluator is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var resolver = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeNull(ctx);
        return evaluator.Bindings.MakeXPathExpression(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), resolver, out exception);
    }

    private static IntPtr CallCreateNSResolver(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var evaluator = xpathEvaluatorHandles.Contains(thisObject) ? XPathEvaluatorTargetOf(thisObject) : null;
        if (evaluator is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var nodeTarget = SafeTargetOf(ReadArg(arguments, 0));
        if (nodeTarget is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The node resolver is not a node."); return JSValueMakeUndefined(ctx); }
        var bindings = evaluator.Bindings;
        var state = new XPathNSResolverState(bindings, nodeTarget.Node);
        var obj = JSObjectMake(ctx, bindings.xpathNSResolverClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        xpathNSResolverHandles.Add(obj);
        return obj;
    }

    private static IntPtr CallEvaluatorEvaluate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var evaluator = xpathEvaluatorHandles.Contains(thisObject) ? XPathEvaluatorTargetOf(thisObject) : null;
        if (evaluator is null || count < 2)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var contextTarget = SafeTargetOf(ReadArg(arguments, 1));
        if (contextTarget is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The context node is not a node."); return JSValueMakeUndefined(ctx); }
        return evaluator.Bindings.EvaluateXPath(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), contextTarget,
            count >= 3 ? ReadArg(arguments, 2) : JSValueMakeNull(ctx),
            count >= 4 ? (ushort)JSValueToNumber(ctx, ReadArg(arguments, 3), out _) : (ushort)0, out exception);
    }

    // ---- document entry points ------------------------------------------------------------
    private static IntPtr CallDocumentEvaluate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = SafeTargetOf(thisObject);
        if (target is null || count < 2)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var contextTarget = SafeTargetOf(ReadArg(arguments, 1));
        if (contextTarget is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The context node is not a node."); return JSValueMakeUndefined(ctx); }
        return target.Bindings.EvaluateXPath(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), contextTarget,
            count >= 3 ? ReadArg(arguments, 2) : JSValueMakeNull(ctx),
            count >= 4 ? (ushort)JSValueToNumber(ctx, ReadArg(arguments, 3), out _) : (ushort)0, out exception);
    }

    private static IntPtr CallDetachedEvaluate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 2)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        // The context node may be the detached document wrapper
        // itself (WebIDL lets the context be the Document node):
        // it carries a DetachedDocumentState, not a Target, so a
        // blind TargetOf here throws inside this native callback
        // and takes the process down. Resolve it to the detached
        // root; genuine node arguments go through the record check.
        BrowserDocument.Node contextNode;
        var contextArg = ReadArg(arguments, 1);
        var contextDetached = DetachedStateOf(contextArg);
        if (contextDetached is not null) contextNode = contextDetached.Html;
        else
        {
            var contextTarget = SafeTargetOf(contextArg);
            if (contextTarget is null)
            { exception = MakeNamedErrorStatic(ctx, "TypeError", "The context node is not a node."); return JSValueMakeUndefined(ctx); }
            contextNode = contextTarget.Node;
        }
        var bindings = state.Bindings;
        var document = bindings.document;
        XPathExpression compiled;
        try
        {
            var manager = bindings.BuildXPathManager(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), count >= 3 ? ReadArg(arguments, 2) : JSValueMakeNull(ctx), out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
            compiled = XPathExpression.Compile(ToManagedString(ctx, ReadArg(arguments, 0)), manager);
        }
        catch (XPathException ex)
        {
            exception = MakeNamedErrorStatic(ctx, "SyntaxError", ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        var type = count >= 4 ? (ushort)JSValueToNumber(ctx, ReadArg(arguments, 3), out _) : (ushort)0;
        return bindings.EvaluateCompiledXPathOnScope(ctx, compiled, document, state.Html, contextNode, type, out exception);
    }

    private static IntPtr CallDetachedCreateExpression(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var resolver = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeNull(ctx);
        return state.Bindings.MakeXPathExpression(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), resolver, out exception);
    }

    private static IntPtr CallDetachedCreateNSResolver(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var nodeTarget = TargetOf(ReadArg(arguments, 0));
        if (nodeTarget is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The node resolver is not a node."); return JSValueMakeUndefined(ctx); }
        var resolverState = new XPathNSResolverState(state.Bindings, nodeTarget.Node);
        var obj = JSObjectMake(ctx, state.Bindings.xpathNSResolverClass, GCHandle.ToIntPtr(GCHandle.Alloc(resolverState)));
        JSValueProtect(ctx, obj);
        xpathNSResolverHandles.Add(obj);
        return obj;
    }

    private static IntPtr CallDocumentCreateExpression(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = SafeTargetOf(thisObject);
        if (target is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var resolver = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeNull(ctx);
        return target.Bindings.MakeXPathExpression(ctx, ToManagedString(ctx, ReadArg(arguments, 0)), resolver, out exception);
    }

    private static IntPtr CallDocumentCreateNSResolver(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = SafeTargetOf(thisObject);
        if (target is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var nodeTarget = SafeTargetOf(ReadArg(arguments, 0));
        if (nodeTarget is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The node resolver is not a node."); return JSValueMakeUndefined(ctx); }
        var bindings = target.Bindings;
        var state = new XPathNSResolverState(bindings, nodeTarget.Node);
        var obj = JSObjectMake(ctx, bindings.xpathNSResolverClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        xpathNSResolverHandles.Add(obj);
        return obj;
    }

    private static IntPtr CallXPathExpressionEvaluate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = xpathExpressionHandles.Contains(thisObject) ? XPathExpressionTargetOf(thisObject) : null;
        if (state is null || count < 1)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var contextTarget = SafeTargetOf(ReadArg(arguments, 0));
        if (contextTarget is null)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The context node is not a node."); return JSValueMakeUndefined(ctx); }
        var type = count >= 2 ? (ushort)JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : (ushort)0;
        return state.Bindings.EvaluateCompiledXPath(ctx, state.Compiled, contextTarget, type, out exception);
    }

    // ---- evaluation core -------------------------------------------------------------------
    private IntPtr EvaluateXPath(IntPtr ctx, string expression, Target contextTarget, IntPtr resolver, ushort type, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        XPathExpression compiled;
        try
        {
            var manager = BuildXPathManager(ctx, expression, resolver, out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
            compiled = XPathExpression.Compile(expression, manager);
        }
        catch (XPathException ex)
        {
            exception = MakeNamedErrorStatic(ctx, "SyntaxError", ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        return EvaluateCompiledXPath(ctx, compiled, contextTarget, type, out exception);
    }

    private IntPtr EvaluateCompiledXPath(IntPtr ctx, XPathExpression compiled, Target contextTarget, ushort type, out IntPtr exception)
        => EvaluateCompiledXPathOnScope(ctx, compiled, DocOf(contextTarget), DocOf(contextTarget).DocumentNode, contextTarget.Node, type, out exception);

    private IntPtr EvaluateCompiledXPathOnScope(IntPtr ctx, XPathExpression compiled, BrowserDocument document, BrowserDocument.Node scopeRoot, BrowserDocument.Node contextNode, ushort type, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (type > 9)
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "Unknown result type."); return JSValueMakeUndefined(ctx); }
        var projection = ProjectXPathScope(document, scopeRoot);
        if (!projection.ByRealId.TryGetValue(contextNode.Id, out var contextXml))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The context node is not in the document."); return JSValueMakeUndefined(ctx); }
        object raw;
        try
        {
            var navigator = contextXml.CreateNavigator();
            raw = navigator.Evaluate(compiled);
        }
        catch (XPathException ex)
        {
            exception = MakeNamedErrorStatic(ctx, "SyntaxError", ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        var state = new XPathResultState(this, document, document.Version) { RequestedType = type };
        switch (raw)
        {
            case double number:
                state.NumberValue = number;
                state.StringValue = XPathStringOfNumber(number);
                state.BooleanValue = !double.IsNaN(number) && number != 0;
                state.ResolvedType = type == 0 ? (ushort)1 : type;
                if (type is not (0 or 1 or 2 or 3))
                { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is a number, not a node set."); return JSValueMakeUndefined(ctx); }
                if (type is 2 or 3)
                {
                    if (type == 2) state.StringValue = XPathStringOfNumber(number);
                    else state.BooleanValue = !double.IsNaN(number) && number != 0;
                }
                break;
            case string text:
                state.StringValue = text;
                state.NumberValue = XPathNumberOfString(text);
                state.BooleanValue = text.Length > 0;
                state.ResolvedType = type == 0 ? (ushort)2 : type;
                if (type is not (0 or 1 or 2 or 3))
                { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is a string, not a node set."); return JSValueMakeUndefined(ctx); }
                break;
            case bool flag:
                state.BooleanValue = flag;
                state.NumberValue = flag ? 1 : 0;
                state.StringValue = flag ? "true" : "false";
                state.ResolvedType = type == 0 ? (ushort)3 : type;
                if (type is not (0 or 1 or 2 or 3))
                { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is a boolean, not a node set."); return JSValueMakeUndefined(ctx); }
                break;
            case XPathNodeIterator nodes:
                state.ResolvedType = type == 0 ? (ushort)4 : type;
                if (type is 1 or 2 or 3)
                { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is a node set, not a scalar."); return JSValueMakeUndefined(ctx); }
                while (nodes.MoveNext())
                {
                    var current = nodes.Current;
                    if (current is null) continue;
                    var item = MapXPathNode(current, projection);
                    if (item is not null) state.Nodes.Add(item);
                }
                if (type is 8 or 9 && state.Nodes.Count == 0)
                {
                    // singleNodeValue reads null; the iterator reads
                    // empty without tripping the invalid flag.
                }
                break;
            default:
                exception = MakeNamedErrorStatic(ctx, "TypeError", "Unsupported XPath result.");
                return JSValueMakeUndefined(ctx);
        }
        var obj = JSObjectMake(ctx, xpathResultClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        xpathResultHandles.Add(obj);
        return obj;
    }

    private static string XPathStringOfNumber(double number)
    {
        if (double.IsNaN(number)) return "NaN";
        if (double.IsPositiveInfinity(number)) return "Infinity";
        if (double.IsNegativeInfinity(number)) return "-Infinity";
        if (number == Math.Truncate(number) && Math.Abs(number) < 1e21) return ((long)number).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static double XPathNumberOfString(string text)
    {
        var trimmed = text.Trim();
        if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)) return value;
        return double.NaN;
    }

    private XPathItem? MapXPathNode(XPathNavigator navigator, XPathProjection projection)
    {
        var underlying = navigator.UnderlyingObject as XmlNode;
        if (underlying is null) return null;
        if (underlying is XmlAttribute attr)
        {
            if (attr.OwnerElement is null || !projection.Real.TryGetValue(attr.OwnerElement, out var owner)) return null;
            return new XPathItem { Real = owner, AttrLocal = attr.LocalName, AttrValue = attr.Value };
        }
        if (!projection.Real.TryGetValue(underlying, out var real)) return null;
        return new XPathItem { Real = real };
    }

    // ---- result members ----------------------------------------------------------------------
    private IntPtr WrapXPathItem(IntPtr ctx, XPathItem item)
    {
        if (item.AttrLocal is not null)
        {
            var found = item.Real.Kind == BrowserNodeKind.Element
                ? DocOfNode(item.Real).FindAttribute(item.Real, item.AttrLocal)
                : null;
            if (found is { } f) return AttrFor(item.Real, f.Namespace, f.Prefix, f.LocalName, item.AttrValue ?? f.Value);
            return AttrFor(item.Real, null, null, item.AttrLocal, item.AttrValue ?? "");
        }
        return WrapNode(item.Real);
    }

    private static XPathResultState? XPathResultChecked(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = xpathResultHandles.Contains(thisObject) ? XPathResultTargetOf(thisObject) : null;
        if (state is null) exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation");
        return state;
    }

    private static IntPtr GetXPathResultType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        return state is null ? JSValueMakeUndefined(ctx) : JSValueMakeNumber(ctx, state.ResolvedType);
    }

    private static IntPtr GetXPathNumberValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (1 or 2 or 3))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not a scalar."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNumber(ctx, state.ResolvedType == 1 ? state.NumberValue : state.ResolvedType == 2 ? XPathNumberOfString(state.StringValue) : state.BooleanValue ? 1 : 0);
    }

    private static IntPtr GetXPathStringValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (1 or 2 or 3))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not a scalar."); return JSValueMakeUndefined(ctx); }
        return MakeString(ctx, state.ResolvedType == 2 ? state.StringValue : state.ResolvedType == 1 ? XPathStringOfNumber(state.NumberValue) : state.BooleanValue ? "true" : "false");
    }

    private static IntPtr GetXPathBooleanValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (1 or 2 or 3))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not a scalar."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeBoolean(ctx, state.ResolvedType == 3 ? state.BooleanValue : state.ResolvedType == 1 ? (!double.IsNaN(state.NumberValue) && state.NumberValue != 0) : state.StringValue.Length > 0);
    }

    private static IntPtr GetXPathSingleNodeValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (8 or 9))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not a single node."); return JSValueMakeUndefined(ctx); }
        if (state.Document.Version != state.Version || state.Nodes.Count == 0) return JSValueMakeNull(ctx);
        return state.Bindings.WrapXPathItem(ctx, state.Nodes[0]);
    }

    private static IntPtr GetXPathInvalidIteratorState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, state.Document.Version != state.Version);
    }

    private static IntPtr GetXPathSnapshotLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, obj, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (6 or 7))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not a snapshot."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNumber(ctx, state.Nodes.Count);
    }

    private static IntPtr CallXPathIterateNext(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (4 or 5))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not an iterator."); return JSValueMakeUndefined(ctx); }
        if (state.Document.Version != state.Version || state.IteratorIndex >= state.Nodes.Count) return JSValueMakeNull(ctx);
        return state.Bindings.WrapXPathItem(ctx, state.Nodes[state.IteratorIndex++]);
    }

    private static IntPtr CallXPathSnapshotItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        var state = XPathResultChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ResolvedType is not (6 or 7))
        { exception = MakeNamedErrorStatic(ctx, "TypeError", "The result is not a snapshot."); return JSValueMakeUndefined(ctx); }
        if (state.Document.Version != state.Version || count < 1) return JSValueMakeNull(ctx);
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        if (index < 0 || index >= state.Nodes.Count) return JSValueMakeNull(ctx);
        return state.Bindings.WrapXPathItem(ctx, state.Nodes[index]);
    }
}

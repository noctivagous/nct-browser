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

    // ---- tranche 2: DOMImplementation + detached documents -----------

    // T2: validate the allocation record BEFORE dereferencing
    // (the CallHostFunction discipline): a receiver whose
    // private data names no live allocation for exactly this
    // object -- a class prototype, a foreign object, or a stale
    // or recycled slot -- is not a target. Without this the
    // hard cast in TargetOf reads garbage (prototype receivers
    // AV in ChkCastClassSpecial, which no catch can contain).
    private static Target? SafeTargetOf(IntPtr obj)
    {
        try
        {
            var priv = JSObjectGetPrivate(obj);
            if (priv == IntPtr.Zero) return null;
            if (!IsLivePrivateData(obj, priv)) return null;
            return TargetOf(obj);
        }
        catch (InvalidCastException) { return null; }
    }

    // T2: the allocation record is validated BEFORE dereferencing
    // (the CallHostFunction discipline) -- a stale or recycled
    // private-data slot AVs in the cast helper, which no catch
    // can contain.
    private static ImplementationState? ImplementationStateOf(IntPtr obj)
    {
        try { var priv = JSObjectGetPrivate(obj); if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null; return (ImplementationState)GCHandle.FromIntPtr(priv).Target!; }
        catch (InvalidCastException) { return null; }
    }

    private static DetachedDocumentState? DetachedStateOf(IntPtr obj)
    {
        try { var priv = JSObjectGetPrivate(obj); if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null; return (DetachedDocumentState)GCHandle.FromIntPtr(priv).Target!; }
        catch (InvalidCastException) { return null; }
    }

    /// <summary>True when the node sits inside a template contents
    /// fragment (the fragment itself included): the inert zone.</summary>
    private bool InTemplateContent(BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (document.TemplateHostOf(current) is not null) return true;
        return false;
    }

    /// <summary>The key of the document owning a node: "" for the
    /// page document, "child:" + the iframe node id for a loaded
    /// child's document, else the detached document's key. The
    /// child check runs first and skips the page-keyed maps
    /// entirely: child node ids collide with page ids (sequential
    /// per store), so consulting those maps would misattribute
    /// child nodes to page documents and vice versa.</summary>
    internal string DocumentKeyOf(BrowserDocument.Node node)
    {
        if (ChildScopeOf(node) is { } scope) return "child:" + ChildScopeKey(scope);
        var current = node;
        while (true)
        {
            if (ReferenceEquals(current, document.DocumentNode)) return "";
            if (detachedRoots.TryGetValue(current.Id, out var state)) return state.Key;
            if (nodeDocumentKeys.TryGetValue(current.Id, out var key)) return key;
            if (current.Parent is { } parent) { current = parent; continue; }
            if (document.TemplateHostOf(current) is { } host) { current = host; continue; }
            return "";
        }
    }

    /// <summary>Re-owns a subtree (template contents included) to a
    /// document key; "" clears the association (the page document).</summary>
    internal void SetSubtreeDocumentKey(BrowserDocument.Node node, string key)
    {
        void SetOne(BrowserDocument.Node n)
        {
            if (key.Length == 0) nodeDocumentKeys.Remove(n.Id); else nodeDocumentKeys[n.Id] = key;
        }
        void Apply(BrowserDocument.Node n)
        {
            SetOne(n);
            if (document.TemplateContentOf(n) is { } content)
            {
                Apply(content);
                foreach (var d in document.Descendants(content)) Apply(d);
            }
        }
        Apply(node);
        foreach (var descendant in document.Descendants(node)) Apply(descendant);
    }

    /// <summary>The JS document object owning a node: the detached
    /// document's object, a loaded child's document object, or the
    /// page document's wrapper.</summary>
    internal IntPtr DocumentObjectFor(BrowserDocument.Node node)
    {
        var key = DocumentKeyOf(node);
        if (key.StartsWith("child:", StringComparison.Ordinal)
            && childDocuments.TryGetValue(key["child:".Length..], out var child)) return child;
        if (key.Length > 0 && detachedDocuments.TryGetValue(key, out var state)) return state.Object;
        return WrapNode(document.DocumentNode);
    }

    /// <summary>The JS wrapper for a loaded child document: the
    /// child's DocumentNode under the document class, SameObject per
    /// iframe node id. A re-navigation (a new store for the same
    /// iframe) drops the previous store's wrappers first, so stale
    /// wrappers can never resolve against the new tree.</summary>
    internal IntPtr WrapChildDocument(string iframeNodeId, BrowserDocument child)
    {
        if (childDocumentRefs.TryGetValue(iframeNodeId, out var known))
        {
            if (ReferenceEquals(known, child) && childDocuments.TryGetValue(iframeNodeId, out var cached)) return cached;
            DropChildScope(known);
        }
        childDocumentRefs[iframeNodeId] = child;
        childScopeIds[child] = iframeNodeId;
        var obj = MakeWrapper(documentClass, child.DocumentNode, child);
        childDocuments[iframeNodeId] = obj;
        return obj;
    }

    /// <summary>Forgets one child store's wrappers and scope: called
    /// when the iframe re-navigates (a new store replaces the old)
    /// so old wrappers stop resolving. The old wrapper objects stay
    /// alive against their detached store -- the detached-document
    /// precedent -- they just never see the new tree.</summary>
    private void DropChildScope(BrowserDocument old)
    {
        scopedWrappers.Remove(old);
        childScopeIds.Remove(old);
        childDocumentRefs.Where(kv => ReferenceEquals(kv.Value, old)).Select(kv => kv.Key).ToList()
            .ForEach(id => { childDocuments.Remove(id); childDocumentRefs.Remove(id); });
    }

    // Live-document document.title, mirroring the detached
    // implementation's semantics on the live document state:
    // the getter returns the text of the first title element
    // under head ("" when there is none); the setter replaces
    // that text, creating and inserting a title element under
    // head when absent. With no head element the setter is a
    // no-op success, per spec.
    private static BrowserDocument.Node? LiveTitleElement(BrowserDocument document)
    {
        var head = document.Descendants(document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "head", StringComparison.OrdinalIgnoreCase));
        return head?.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "title", StringComparison.OrdinalIgnoreCase));
    }

    private static IntPtr GetTitle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "");
        var title = LiveTitleElement(target.Bindings.document);
        if (title is null) return MakeString(ctx, "");
        var builder = new StringBuilder();
        foreach (var descendant in target.Bindings.document.Descendants(title))
            if (descendant.Kind == BrowserNodeKind.Text) builder.Append(descendant.Text);
        return MakeString(ctx, builder.ToString());
    }

    private static bool SetTitle(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.document;
            var head = document.Descendants(document.DocumentNode)
                .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "head", StringComparison.OrdinalIgnoreCase));
            if (head is null) return;
            var title = head.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "title", StringComparison.OrdinalIgnoreCase));
            if (title is null)
            {
                title = document.CreateElement("title");
                document.Insert(head, title);
            }
            foreach (var child in title.Children) document.Remove(title, child);
            var text = ToManagedString(ctx, value);
            if (text.Length > 0) document.Insert(title, document.CreateText(text));
        });
    }

    private static IntPtr GetOwnerDocument(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        if (target.Node.Kind == BrowserNodeKind.Document) return JSValueMakeNull(ctx);
        return target.Bindings.DocumentObjectFor(target.Node);
    }

    private static IntPtr GetDocumentOwnerDocument(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetTemplateContent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (target.Bindings.DocOf(target).TemplateContentOf(target.Node) is { } content)
        {
            // Registering the contents id makes the wrapper a
            // DocumentFragment: nodeType 11 and fragment insertion
            // semantics, so appendChild(content) stamps its
            // children and leaves it empty. Template contents are
            // never anyone's child, so a scoped one resolves its
            // store only through this record.
            target.Bindings.RecordCreationScope(target.Scope, content);
            target.Bindings.fragmentIds.Add(target.Bindings.StoreQualifiedId(content));
            return target.Bindings.WrapNode(content);
        }
        return JSValueMakeUndefined(ctx);
    }

    // ---- slot surface (tranche 4) -------------------------------------

    // HTMLSlotElement's members, host-dispatched from the flat element
    // surface the way template.content is: `name` reflects the name
    // attribute on <slot> elements only (undefined elsewhere - the
    // pre-tranche behaviour for every other element kind),
    // assignedNodes / assignedElements answer the HONEST current
    // state (no distribution is implemented, so the lists are empty),
    // and assignedSlot is null for every slotable node (Element and
    // Text). Slot distribution itself is the consultation-gated
    // cluster and is NOT built here.

    private static bool IsSlotElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && !InSvgSubtree(node)
        && string.Equals(node.Name, "slot", StringComparison.OrdinalIgnoreCase);

    private static IntPtr GetSlotName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is not null && IsSlotElement(target.Node)
            ? MakeString(ctx, target.Node.GetAttribute("name") ?? "")
            : JSValueMakeUndefined(ctx);
    }

    private static bool SetSlotName(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsSlotElement(target.Node)) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "name", ToManagedString(ctx, value)));
    }

    private static IntPtr GetAssignedSlot(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is not null && target.Node.Kind is BrowserNodeKind.Element or BrowserNodeKind.Text
            ? JSValueMakeNull(ctx) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSlotAssignedNodes(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        return target is not null && IsSlotElement(target.Node)
            ? JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _)
            : JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSlotAssignedElements(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        return target is not null && IsSlotElement(target.Node)
            ? JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _)
            : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetImplementation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        return bindings.mainImplementationObject != IntPtr.Zero
            ? bindings.mainImplementationObject
            : bindings.mainImplementationObject = bindings.MakeImplementationObject(null);
    }

    private IntPtr MakeImplementationObject(string? ownerKey)
    {
        var handle = GCHandle.Alloc(new ImplementationState(this, ownerKey));
        var obj = JSObjectMake(context, implementationClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        return obj;
    }

    private IntPtr MakeDetachedDocumentObject(DetachedDocumentState state)
    {
        var handle = GCHandle.Alloc(state);
        var obj = JSObjectMake(context, detachedDocumentClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        state.Object = obj;
        state.ImplementationObject = MakeImplementationObject(state.Key);
        return obj;
    }

    private (string, CallAsFunctionCallback, uint)[] ImplementationFunctions() =>
    [
        ("hasFeature", callImplHasFeature, 0),
        ("createHTMLDocument", callImplCreateHTMLDocument, 0),
        ("createDocumentType", callImplCreateDocumentType, 0)
    ];

    private static IntPtr CallImplHasFeature(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        // The modern DOM spec: hasFeature always returns true.
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, true);
    }

    private static IntPtr CallImplCreateDocumentType(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = ImplementationStateOf(thisObject);
        if (state is null) return JSValueMakeNull(ctx);
        var bindings = state.Bindings;
        var name = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : "";
        var publicId = count >= 2 ? ToManagedString(ctx, ReadArg(arguments, 1)) : "";
        var systemId = count >= 3 ? ToManagedString(ctx, ReadArg(arguments, 2)) : "";
        // The facade has no doctype node kind, so the doctype is a
        // plain object carrying the DocumentType surface values;
        // the marker property drives instanceof via hasInstance,
        // and the prototype is set (safe on a classless object -
        // the MakeWrapper hazard applies to class objects).
        // S2 branch correction: the own values are assigned
        // BEFORE the prototype is set. Since this step,
        // Node.prototype carries registered accessors for
        // nodeType / nodeName / nodeValue / ownerDocument, and a
        // [[Set]] on the already-re-prototyped object dispatches
        // to the branded nodeValue setter, which rejects the
        // non-node receiver (Illegal invocation). Assigned while
        // the chain is still Object.prototype, the values land
        // as own data properties and shadow the accessors --
        // the masquerade's intent all along. (A real per-kind
        // DocumentType wrapper is S3's ancestry work.)
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetPropStatic(ctx, obj, "__nctDocumentType", JSValueMakeBoolean(ctx, true));
        SetPropStatic(ctx, obj, "name", MakeString(ctx, name));
        SetPropStatic(ctx, obj, "nodeName", MakeString(ctx, name));
        SetPropStatic(ctx, obj, "publicId", MakeString(ctx, publicId));
        SetPropStatic(ctx, obj, "systemId", MakeString(ctx, systemId));
        SetPropStatic(ctx, obj, "nodeType", JSValueMakeNumber(ctx, 10));
        SetPropStatic(ctx, obj, "nodeValue", JSValueMakeNull(ctx));
        SetPropStatic(ctx, obj, "ownerDocument",
            state.OwnerKey is { } key && bindings.detachedDocuments.TryGetValue(key, out var owner)
                ? owner.Object
                : bindings.WrapNode(bindings.document.DocumentNode));
        if (bindings.documentTypePrototype != IntPtr.Zero) JSObjectSetPrototype(ctx, obj, bindings.documentTypePrototype);
        return obj;
    }

    private static IntPtr CallImplCreateHTMLDocument(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = ImplementationStateOf(thisObject);
        if (state is null) return JSValueMakeNull(ctx);
        var bindings = state.Bindings;
        var document = bindings.document;
        IntPtr result = JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () =>
        {
            var html = document.CreateElement("html");
            var head = document.CreateElement("head");
            var body = document.CreateElement("body");
            document.Insert(html, head);
            document.Insert(html, body);
            // Spec: a title element exists only when a title is given.
            if (count >= 1 && !JSValueIsUndefined(ctx, ReadArg(arguments, 0)))
            {
                var title = document.CreateElement("title");
                document.Insert(head, title);
                var text = ToManagedString(ctx, ReadArg(arguments, 0));
                if (text.Length > 0) document.Insert(title, document.CreateText(text));
            }
            var key = Guid.NewGuid().ToString("N");
            var detached = new DetachedDocumentState(bindings, key, html, head, body);
            bindings.detachedDocuments[key] = detached;
            bindings.detachedRoots[html.Id] = detached;
            bindings.SetSubtreeDocumentKey(html, key);
            result = bindings.MakeDetachedDocumentObject(detached);
        });
        return result;
    }

    /// <summary>Detached-document import: the adopter shares the page
    /// store, so the page document and bare-id keys apply unchanged.</summary>
    private IntPtr ImportNodeCore(IntPtr ctx, IntPtr nodeObject, bool deep, string adopterKey, ref IntPtr exception)
    {
        var source = SafeTargetOf(nodeObject);
        if (source is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? clone = null;
        Guard(ctx, ref exception, () =>
        {
            clone = CloneNodeTree(document, source.Node, deep);
            CarryScriptStateToClone(source.Node, clone);
            CarryClonableShadow(source.Node, clone, deep);
            var sourceClassification = Classify(source.Node);
            if (sourceClassification.IsFragment || sourceClassification.IsTemplateContent || sourceClassification.IsShadowRoot)
                fragmentIds.Add(StoreQualifiedId(clone));
            SetSubtreeDocumentKey(clone, adopterKey);
        });
        return clone is null ? JSValueMakeNull(ctx) : WrapNode(clone);
    }

    private IntPtr ImportNodeCore(IntPtr ctx, Target adopter, IntPtr nodeObject, bool deep, ref IntPtr exception)
    {
        var source = SafeTargetOf(nodeObject);
        if (source is null) return JSValueMakeNull(ctx);
        var adopterDoc = DocOf(adopter);
        BrowserDocument.Node? clone = null;
        Guard(ctx, ref exception, () =>
        {
            clone = CloneNodeTree(adopterDoc, source.Node, deep);
            RecordCreationScope(adopter.Scope, clone);
            CarryScriptStateToClone(source.Node, clone);
            CarryClonableShadow(source.Node, clone, deep);
            // S4: as in CallCloneNode, the clone's fragment
            // classification carries from the source's
            // classification, not the raw records.
            var sourceClassification = Classify(source.Node);
            if (sourceClassification.IsFragment || sourceClassification.IsTemplateContent || sourceClassification.IsShadowRoot)
                fragmentIds.Add(StoreQualifiedId(clone));
            // Adoption keys live in the page's bare-id map: a scoped
            // adopter resolves ownership by root-walk instead, so it
            // writes nothing (writing would misattribute page nodes).
            if (adopter.Scope is null) SetSubtreeDocumentKey(clone, "");
        });
        return clone is null ? JSValueMakeNull(ctx) : WrapNode(clone);
    }

    /// <summary>Detached-document adoption: the adopter shares the
    /// page store, so the page document and bare-id keys apply
    /// unchanged. Cross-store (scoped) nodes fail closed in the
    /// engine's remove, as in the Document path.</summary>
    private IntPtr AdoptNodeCore(IntPtr ctx, IntPtr nodeObject, string adopterKey, ref IntPtr exception)
    {
        var target = SafeTargetOf(nodeObject);
        if (target is null) return JSValueMakeNull(ctx);
        var ok = Guard(ctx, ref exception, () =>
        {
            if (target.Node.Kind == BrowserNodeKind.Document) throw new InvalidOperationException("adoptNode: a document cannot be adopted.");
            if (document.HostOf(target.Node) is not null) throw new InvalidOperationException("adoptNode: a shadow root cannot be adopted.");
            if (target.Node.Parent is { } parent) document.Remove(parent, target.Node);
            SetSubtreeDocumentKey(target.Node, adopterKey);
        });
        return ok ? nodeObject : JSValueMakeNull(ctx);
    }

    private IntPtr AdoptNodeCore(IntPtr ctx, Target adopter, IntPtr nodeObject, ref IntPtr exception)
    {
        var target = SafeTargetOf(nodeObject);
        if (target is null) return JSValueMakeNull(ctx);
        var adopterDoc = DocOf(adopter);
        var ok = Guard(ctx, ref exception, () =>
        {
            if (target.Node.Kind == BrowserNodeKind.Document) throw new InvalidOperationException("adoptNode: a document cannot be adopted.");
            if (adopterDoc.HostOf(target.Node) is not null) throw new InvalidOperationException("adoptNode: a shadow root cannot be adopted.");
            if (target.Node.Parent is { } parent) adopterDoc.Remove(parent, target.Node);
            // Cross-store adoption cannot complete (nodes never
            // change stores -- the engine rejects the remove above),
            // so reaching here means the adopter store owns the
            // node; page adoption clears keys, scoped adoption
            // resolves by root-walk and writes nothing.
            if (adopter.Scope is null) SetSubtreeDocumentKey(target.Node, "");
        });
        return ok ? nodeObject : JSValueMakeNull(ctx);
    }

    private static IntPtr CallImportNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var deep = count >= 2 && JSValueToBoolean(ctx, ReadArg(arguments, 1));
        return target.Bindings.ImportNodeCore(ctx, target, ReadArg(arguments, 0), deep, ref exception);
    }

    private static IntPtr CallAdoptNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        return target.Bindings.AdoptNodeCore(ctx, target, ReadArg(arguments, 0), ref exception);
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] DetachedDocumentValues() =>
    [
        ("__nctDetachedDocument", getDetachedMarker, null, 2),
        ("nodeType", getDetachedNodeType, null, 2),
        ("nodeName", getDetachedNodeName, null, 2),
        ("ownerDocument", getDocumentOwnerDocument, null, 2),
        ("doctype", getDetachedDoctype, null, 2),
        ("documentElement", getDetachedDocumentElement, null, 2),
        ("head", getDetachedHead, null, 2),
        ("body", getDetachedBody, null, 2),
        ("title", getDetachedTitle, setDetachedTitle, 0),
        ("implementation", getDetachedImplementation, null, 2),
        ("scripts", getDetachedScripts, null, 2),
        ("all", getDetachedAll, null, 2),
        ("readyState", getDetachedReadyState, null, 2),
        ("defaultView", getDetachedDefaultView, null, 2)
    ];

    private (string, CallAsFunctionCallback, uint)[] DetachedDocumentFunctions() =>
    [
        ("createElement", callDetachedCreateElement, 0),
        ("createElementNS", callDetachedCreateElementNS, 0),
        ("createTextNode", callDetachedCreateTextNode, 0),
        ("createComment", callDetachedCreateComment, 0),
        ("createDocumentFragment", callDetachedCreateDocumentFragment, 0),
        ("importNode", callDetachedImportNode, 0),
        ("adoptNode", callDetachedAdoptNode, 0),
        ("getElementById", callDetachedGetElementById, 0),
        ("evaluate", CallDetachedEvaluate, 5),
        ("createExpression", CallDetachedCreateExpression, 2),
        ("createNSResolver", CallDetachedCreateNSResolver, 1)
    ];

    private static IntPtr GetDetachedMarker(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, true);
    }

    private static IntPtr GetDetachedNodeType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, 9);
    }

    private static IntPtr GetDetachedNodeName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "#document");
    }

    private static IntPtr GetDetachedDoctype(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // createHTMLDocument documents carry no doctype node.
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetDetachedDocumentElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        return state is null ? JSValueMakeNull(ctx) : state.Bindings.WrapElement(state.Html);
    }

    private static IntPtr GetDetachedHead(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        return state is null ? JSValueMakeNull(ctx) : state.Bindings.WrapElement(state.Head);
    }

    private static IntPtr GetDetachedBody(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        return state is null ? JSValueMakeNull(ctx) : state.Bindings.WrapElement(state.Body);
    }

    private static IntPtr GetDetachedImplementation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        return state is null ? JSValueMakeNull(ctx) : state.ImplementationObject;
    }

    private static BrowserDocument.Node? DetachedTitleElement(DetachedDocumentState state) =>
        state.Head.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "title", StringComparison.OrdinalIgnoreCase));

    private static IntPtr GetDetachedTitle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        if (state is null) return MakeString(ctx, "");
        var title = DetachedTitleElement(state);
        if (title is null) return MakeString(ctx, "");
        var builder = new StringBuilder();
        foreach (var descendant in state.Bindings.document.Descendants(title))
            if (descendant.Kind == BrowserNodeKind.Text) builder.Append(descendant.Text);
        return MakeString(ctx, builder.ToString());
    }

    private static bool SetDetachedTitle(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        if (state is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            var document = state.Bindings.document;
            var title = DetachedTitleElement(state);
            if (title is null)
            {
                title = document.CreateElement("title");
                document.Insert(state.Head, title);
                state.Bindings.SetSubtreeDocumentKey(title, state.Key);
            }
            foreach (var child in title.Children) document.Remove(title, child);
            var text = ToManagedString(ctx, value);
            if (text.Length > 0) document.Insert(title, document.CreateText(text));
        });
    }

    private static IntPtr CallDetachedCreateElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? node = null;
        Guard(ctx, ref exception, () =>
        {
            node = state.Bindings.document.CreateElement(ToManagedString(ctx, ReadArg(arguments, 0)));
            state.Bindings.SetSubtreeDocumentKey(node, state.Key);
        });
        return node is null ? JSValueMakeNull(ctx) : state.Bindings.WrapElement(node);
    }

    private static IntPtr CallDetachedCreateElementNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 2) return JSValueMakeNull(ctx);
        BrowserDocument.Node? node = null;
        Guard(ctx, ref exception, () =>
        {
            var ns = ToManagedString(ctx, ReadArg(arguments, 0));
            var qualified = ToManagedString(ctx, ReadArg(arguments, 1));
            var cut = qualified.IndexOf(':');
            node = state.Bindings.document.CreateElement(qualified, ns.Length == 0 ? null : ns);
            if (node is not null && cut >= 0 && ns.Length > 0) state.Bindings.RecordNamespacePrefix(node, qualified[..cut]);
            state.Bindings.SetSubtreeDocumentKey(node, state.Key);
        });
        return node is null ? JSValueMakeNull(ctx) : state.Bindings.WrapElement(node);
    }

    private static IntPtr CallDetachedCreateTextNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? node = null;
        Guard(ctx, ref exception, () =>
        {
            node = state.Bindings.document.CreateText(ToManagedString(ctx, ReadArg(arguments, 0)));
            state.Bindings.SetSubtreeDocumentKey(node, state.Key);
        });
        return node is null ? JSValueMakeNull(ctx) : state.Bindings.WrapNode(node);
    }

    private static IntPtr CallDetachedCreateComment(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? node = null;
        Guard(ctx, ref exception, () =>
        {
            node = state.Bindings.document.CreateComment(ToManagedString(ctx, ReadArg(arguments, 0)));
            state.Bindings.SetSubtreeDocumentKey(node, state.Key);
        });
        return node is null ? JSValueMakeNull(ctx) : state.Bindings.WrapNode(node);
    }

    private static IntPtr CallDetachedCreateDocumentFragment(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? node = null;
        Guard(ctx, ref exception, () =>
        {
            node = state.Bindings.document.CreateElement("#document-fragment");
            state.Bindings.fragmentIds.Add(node.Id);
            state.Bindings.SetSubtreeDocumentKey(node, state.Key);
        });
        return node is null ? JSValueMakeNull(ctx) : state.Bindings.WrapNode(node);
    }

    private static IntPtr CallDetachedImportNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeNull(ctx);
        var deep = count >= 2 && JSValueToBoolean(ctx, ReadArg(arguments, 1));
        return state.Bindings.ImportNodeCore(ctx, ReadArg(arguments, 0), deep, state.Key, ref exception);
    }

    private static IntPtr CallDetachedAdoptNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeNull(ctx);
        return state.Bindings.AdoptNodeCore(ctx, ReadArg(arguments, 0), state.Key, ref exception);
    }

    private static IntPtr CallDetachedGetElementById(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeNull(ctx);
        var id = ToManagedString(ctx, ReadArg(arguments, 0));
        var document = state.Bindings.document;
        BrowserDocument.Node? found = null;
        Guard(ctx, ref exception, () =>
        {
            foreach (var node in new[] { state.Html }.Concat(document.Descendants(state.Html)))
                if (node.Kind == BrowserNodeKind.Element && node.GetAttribute("id") == id) { found = node; break; }
        });
        return found is null ? JSValueMakeNull(ctx) : state.Bindings.WrapNode(found);
    }

    // Section 280 note: querySelector / querySelectorAll are
    // deliberately NOT added to the island table above --
    // section 169 X5 pins the registered Document/Node
    // surfaces absent on a detached document (the recorded
    // S4 boundary), so DOMParser documents, which are
    // island documents, answer queries through the island's
    // own getElementById, as createHTMLDocument documents
    // do. Chrome has the selectors there; the island
    // boundary is the standing record.

    private static IntPtr GetLang(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute("lang") ?? "");
    }

    private static bool SetLang(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "lang", ToManagedString(ctx, value)));
    }

    private static int IndexOfChild(BrowserDocument.Node parent, BrowserDocument.Node child)
    {
        var children = parent.Children;
        for (int i = 0; i < children.Count; i++) if (children[i].Id == child.Id) return i;
        return -1;
    }

    /// <summary>Parses the fragment with Lexbor (context = the element, or its
    /// parent for beforebegin/afterend, per the HTML fragment algorithm),
    /// builds the nodes through HtmlImport into this document, and inserts
    /// them at the position. Mutations land in the façade journal like any
    /// other edit.</summary>
    private static IntPtr CallInsertAdjacentHTML(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeUndefined(ctx);
        // Table-served, so it takes the coordinator's operation
        // scope explicitly (DS1): the registered-member adapters
        // carry it for their operations; this is the one
        // table-served mutator that can insert a script.
        target.Bindings.BeginScriptOperation();
        try
        {
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            var node = target.Node;
            var position = ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant();
            var html = ToManagedString(ctx, ReadArg(arguments, 1));
            BrowserDocument.Node parent;
            BrowserDocument.Node contextNode;
            int index;
            switch (position)
            {
                case "beforebegin":
                    if (node.Parent is not { } before) return;
                    parent = before;
                    contextNode = before.Kind == BrowserNodeKind.Element ? before : node;
                    index = IndexOfChild(before, node);
                    break;
                case "afterbegin":
                    parent = node; contextNode = node; index = 0;
                    break;
                case "beforeend":
                    parent = node; contextNode = node; index = parent.Children.Count;
                    break;
                case "afterend":
                    if (node.Parent is not { } after) return;
                    parent = after;
                    contextNode = after.Kind == BrowserNodeKind.Element ? after : node;
                    index = IndexOfChild(after, node) + 1;
                    break;
                default:
                    throw new ArgumentException($"insertAdjacentHTML: unsupported position '{position}'.");
            }
            var inserted = InsertFragment(document, parent, index, contextNode, html, "insertAdjacentHTML");
            target.Bindings.NoteFragmentScripts(inserted, parent);
        });
        }
        finally { target.Bindings.EndScriptOperation(); }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Parses an HTML fragment in the context node's context,
    /// imports it into the document and inserts the roots at the index.
    /// Shared by insertAdjacentHTML and the innerHTML setter.</summary>
    private static List<BrowserDocument.Node> InsertFragment(BrowserDocument document, BrowserDocument.Node parent, int index, BrowserDocument.Node contextNode, string html, string logTag)
    {
        var parsed = new LexborHtmlParser().ParseFragment(html, contextNode.Name ?? "body");
        var diagnostics = new List<string>(parsed.Diagnostics);
        var inserted = new List<BrowserDocument.Node>();
        int at = index;
        foreach (var root in parsed.Nodes)
        {
            var created = HtmlImport.ImportSubtree(document, root, diagnostics);
            if (created is null) continue;
            if (at >= parent.Children.Count) document.Insert(parent, created);
            else document.Insert(parent, created, at);
            inserted.Add(created);
            at++;
        }
        foreach (var diagnostic in diagnostics) BrowserDebugLog.Log("dom", $"{logTag}: {diagnostic}");
        return inserted;
    }

    /// <summary>ParentNode.append: inserts nodes (or strings, as
    /// text nodes) at the end of the element, in argument order —
    /// the counterpart of prepend, exposed by Tom's Hardware's
    /// document.head.append(...) call.</summary>
    private static IntPtr CallAppend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            for (int i = 0; i < (int)count; i++)
            {
                var arg = ReadArg(arguments, i);
                var child = TargetOf(arg)?.Node;
                if (child is null)
                {
                    child = document.CreateText(ToManagedString(ctx, arg));
                    target.Bindings.RecordCreationScope(target.Scope, child);
                }
                InsertChild(document, target.Node, child, null, target.Bindings);
            }
        });
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>ParentNode.prepend: inserts nodes (or strings, as text nodes)
    /// at the start of the element, in argument order.</summary>
    private static IntPtr CallPrepend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            int at = 0;
            for (int i = 0; i < (int)count; i++)
            {
                var arg = ReadArg(arguments, i);
                var child = TargetOf(arg)?.Node;
                if (child is null)
                {
                    child = document.CreateText(ToManagedString(ctx, arg));
                    target.Bindings.RecordCreationScope(target.Scope, child);
                }
                var childClassification = target.Bindings.Classify(child);
                int inserted = childClassification.IsFragment || childClassification.IsTemplateContent ? child.Children.Count : 1;
                InsertChild(document, target.Node, child, at, target.Bindings);
                at += inserted;
            }
        });
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>ParentNode.replaceChildren (A3.3, new): removes
    /// every child, then inserts the converted arguments (nodes,
    /// or strings as text nodes) in order -- CallAppend's
    /// conversion over an emptied parent.</summary>
    private static IntPtr CallReplaceChildren(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            var parent = target.Node;
            if (document.TemplateContentOf(parent) is { } content) parent = content;
            foreach (var child in parent.Children.ToArray()) document.Remove(parent, child);
            for (int i = 0; i < (int)count; i++)
            {
                var arg = ReadArg(arguments, i);
                var child = TargetOf(arg)?.Node;
                if (child is null)
                {
                    child = document.CreateText(ToManagedString(ctx, arg));
                    target.Bindings.RecordCreationScope(target.Scope, child);
                }
                InsertChild(document, target.Node, child, null, target.Bindings);
            }
        });
        return JSValueMakeUndefined(ctx);
    }

    // ---- document surface -----------------------------------------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] DocumentValues() =>
    [
        ("nodeType", getNodeType, null, 2),
        ("fonts", getDocumentFonts, null, 2),
        ("doctype", getDoctype, null, 2),
        ("compatMode", getCompatMode, null, 2),
        ("URL", getDocumentURL, null, 2),
        ("location", getDocumentLocation, setDocumentLocation, 0),
        ("documentElement", getDocumentElement, null, 2),
        ("body", getBody, null, 2),
        ("head", getHead, null, 2),
        ("title", getTitle, setTitle, 0),
        // A3.3: activeElement left this table -- registered on
        // Document.prototype (InstallMigratedMembers).
        ("scripts", getDocumentScripts, null, 2),
        ("all", getDocumentAll, null, 2),
        ("readyState", getDocumentReadyState, null, 2),
        ("visibilityState", getDocumentVisibilityState, null, 2),
        ("cookie", getDocumentCookie, setDocumentCookie, 0),
        ("implementation", getImplementation, null, 2),
        ("ownerDocument", getDocumentOwnerDocument, null, 2)
    ];

    // S5: this table is EMPTY and the method stays only as the
    // document class's (now empty) function-table argument. The
    // creation family, the collections, getAnimations,
    // getSelection, adoptNode and hasFocus homed on
    // Document.prototype in InstallMigratedMembers group 12
    // (createComment joins them there -- new on the main
    // document). Document instances now resolve every Document
    // member through the prototype chain, Chrome's shape.
    private (string, CallAsFunctionCallback, uint)[] DocumentFunctions() =>
    [
    ];

    private static IntPtr GetDocumentElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var root = target.Bindings.DocOf(target).DocumentNode.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
        return root is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(root);
    }

    // ---- A3.1: document.scripts and the lifecycle surface ----------

    //
    // document.scripts is a live HTMLCollection of the document's
    // script elements in tree order: the LiveCollection machinery
    // scoped at the document node, so the same collection object
    // reflects later insertions and removals on every read, its
    // entries are the shared per-node wrappers every other DOM API
    // hands out, and Array.from / indexed / item / namedItem access
    // behave as they do for getElementsByTagName. It cannot leak
    // shadow-tree or template-content scripts: Descendants walks
    // the light tree only (shadow roots and template contents live
    // in the engine's side maps, never as children). It is a DOM
    // surface only -- the navigation pipeline keeps its own script
    // inventory for execution, a different concept that neither
    // reads nor feeds this collection.

    private static IntPtr GetDocumentScripts(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        return target.Bindings.MakeLiveCollection(target.Node, "tag", "script");
    }

    private static IntPtr GetDetachedScripts(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        return state.Bindings.MakeLiveCollection(state.Html, "tag", "script");
    }

    // ---- document.all (HTMLAllCollection) -------------------------

    //
    // document.all did not exist at all: it read undefined, where
    // the platform object is an HTMLAllCollection of every element
    // in the document. The absence is not cosmetic -- the classic
    // undetectable idiom `value === document.all` compares against
    // the one falsy object, so with document.all === undefined the
    // comparison `undefined === document.all` is TRUE, and code
    // that uses it to mean "no value yet" (kevlar's resin DOM-value
    // sanitizer: `if (!value && value !== document.all) return
    // value`) takes the sanitize branch for genuinely-undefined
    // values and substitutes its innocuous string into them. On the
    // kevlar page that put the string "zClosurez" into the boolean
    // hidden property of the mini-guide entries' icons (truthy ->
    // attribute -> display:none; the -30 geometry residual). With
    // document.all an object, undefined no longer equals it and the
    // value passes through untouched, as in Chrome.
    //
    // The collection itself is the LiveCollection machinery scoped
    // at the document node with kind "all" (every descendant
    // element), on its own HTMLAllCollection class so its
    // @@toStringTag and instanceof resolve to the right interface;
    // the named getter resolves members by id / name.
    //
    // NOT the spec's [[IsHTMLDDA]] object: a real document.all is
    // falsy, loosely equals null/undefined and reports typeof
    // "undefined" -- an undetectable object, which the JSC C API
    // cannot mint (it needs a MasqueradesAsUndefined structure,
    // i.e. a native-side factory beside NCTJSCCreateRealmContext).
    // This collection is an ordinary truthy object; the recorded
    // residual is that `if (document.all)` IE-sniffing would take
    // the object branch. Kevlar's bundle contains no truthiness
    // use (three uses, all the === idiom above); the native
    // follow-up is recorded in the capability ledger.

    private static IntPtr GetDocumentAll(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        return target.Bindings.MakeLiveCollection(target.Node, "all", "");
    }

    private static IntPtr GetDetachedAll(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = DetachedStateOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        // Scoped at the detached root element; the "all" membership
        // includes the scope element itself (see Current()).
        return state.Bindings.MakeLiveCollection(state.Html, "all", "");
    }

    private static IntPtr GetDocumentReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Bindings.DocumentReadyState ?? "complete");
    }

    private static IntPtr GetDetachedReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "complete");
    }

    // Section 280: a detached document has no browsing context,
    // so its defaultView is null (Chrome 158 measured).
    private static IntPtr GetDetachedDefaultView(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetDocumentVisibilityState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "visible");
    }

    /// <summary>document.hasFocus(): the page document holds focus
    /// while its window is the focused surface. NCT presents one
    /// page surface per window, focused while it is the active one;
    /// the headless and windowed hosts both present it that way,
    /// matching the Chrome baseline the diagnosis recorded (hasFocus
    /// true on the served page).</summary>
    private static IntPtr CallDocumentHasFocus(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        // A child document's browsing context is never the focused
        // surface (see GetActiveElement): false, not the page's
        // answer.
        return JSValueMakeBoolean(ctx, target is not null && target.Scope is null);
    }

    private static IntPtr GetBody(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)

    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var body = target.Bindings.DocOf(target).Descendants(target.Bindings.DocOf(target).DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "body", StringComparison.OrdinalIgnoreCase));
        return body is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(body);
    }

    private static IntPtr GetDoctype(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // The HTML import does not keep the doctype as a node
        // ("Document type was omitted" is its recorded diagnostic),
        // so document.doctype is null — the spec's answer for a
        // document with no doctype. The DocumentType global exists
        // so feature checks and instanceof references resolve.
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetCompatMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // The compatibility mode the parser derived from the
        // doctype, recorded on the document at import:
        // "BackCompat" for a quirks-mode document, "CSS1Compat"
        // otherwise (limited-quirks included, as in Chrome).
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target is not null && target.Bindings.DocOf(target).CompatMode == HtmlCompatMode.Quirks ? "BackCompat" : "CSS1Compat");
    }

    private static IntPtr GetHead(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var head = target.Bindings.DocOf(target).Descendants(target.Bindings.DocOf(target).DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "head", StringComparison.OrdinalIgnoreCase));
        return head is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(head);
    }

    private static IntPtr CallGetElementById(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var wanted = ToManagedString(ctx, ReadArg(arguments, 0));
        BrowserDocument.Node? found;
        if (target.Bindings.DocOf(target).HostOf(target.Node) is not null)
            found = target.Bindings.DocOf(target).Descendants(target.Node)
                .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == wanted);
        else
            found = target.Bindings.DocOf(target).GetElementById(wanted);
        return found is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(found);
    }

    private static IntPtr CallDocumentWrite(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
        => CallDocumentWriteImpl(ctx, thisObject, count, arguments, out exception, newline: false);

    private static IntPtr CallDocumentWriteln(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
        => CallDocumentWriteImpl(ctx, thisObject, count, arguments, out exception, newline: true);

    /// <summary>document.write/writeln: concatenates the arguments
    /// and hands the markup to the parser-insertion bridge. Without
    /// a bridge the call is ignored; bridge failures surface as
    /// script diagnostics through Guard, never as native-crossing
    /// exceptions.</summary>
    private static IntPtr CallDocumentWriteImpl(IntPtr ctx, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception, bool newline)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || target.Bindings.parserInsertion is not { } bridge) return JSValueMakeUndefined(ctx);
        var builder = new StringBuilder();
        for (var i = 0; i < (int)count; i++) builder.Append(ToManagedString(ctx, ReadArg(arguments, i)));
        if (newline) builder.Append('\n');
        Guard(ctx, ref exception, () => bridge.Write(builder.ToString()));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallCreateElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = target.Bindings.DocOf(target).CreateElement(ToManagedString(ctx, ReadArg(arguments, 0))));
        if (created is not null) target.Bindings.RecordCreationScope(target.Scope, created);
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(created);
    }

    private static IntPtr CallCreateElementNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeNull(ctx);
        var ns = ToManagedString(ctx, ReadArg(arguments, 0));
        var name = ToManagedString(ctx, ReadArg(arguments, 1));
        // A qualified name may carry a prefix (svg:rect); the local name
        // is what box generation keys on. The prefix is recorded
        // bindings-side (T2d): the facade strips it, so the
        // engine-side record cannot answer locate-a-namespace.
        int colon = name.IndexOf(':');
        string? createdPrefix = colon >= 0 ? name[..colon] : null;
        if (colon >= 0) name = name[(colon + 1)..];
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = target.Bindings.DocOf(target).CreateElement(name, ns.Length == 0 ? null : ns));
        if (created is not null) target.Bindings.RecordCreationScope(target.Scope, created);
        if (created is not null && createdPrefix is not null && ns.Length > 0) target.Bindings.RecordNamespacePrefix(created, createdPrefix);
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(created);
    }

    private static IntPtr CallCreateTextNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = target.Bindings.DocOf(target).CreateText(count < 1 ? "" : ToManagedString(ctx, ReadArg(arguments, 0))));
        if (created is not null) target.Bindings.RecordCreationScope(target.Scope, created);
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(created);
    }

    // ---- selectors, relatives, classList --------------------------------------

    private static bool InSvgSubtree(BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (string.Equals(current.Name, "svg", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private IntPtr WrapNode(BrowserDocument.Node node)
    {
        if (ReferenceEquals(node, document.DocumentNode))
            return wrappers.TryGetValue(node.Id, out var doc) ? doc : WrapElement(node);
        // A loaded child's DocumentNode takes the canonical child
        // document wrapper -- the same SameObject contentDocument
        // returns (WrapChildDocument), not a second wrapper from
        // the scope cache. WrapElement would route a Document-kind
        // node to the element class; every other child node routes
        // through WrapElement, whose MakeWrapper detects the scope.
        if (ChildScopeOf(node) is { } scope && ReferenceEquals(node, scope.DocumentNode))
            return WrapChildDocument(ChildScopeKey(scope), scope);
        return WrapElement(node);
    }

    private static BrowserDocument.Node? ScopeOf(IntPtr thisObject) => TargetOf(thisObject)?.Node;

    /// <summary>Element.matches: single-node selector matching
    /// against the document-wide ancestor boundary. Registered on
    /// the Element interface prototype (group 4) -- it was absent
    /// entirely, and prototype-capturing consumers (the
    /// webcomponents bundle captures Element.prototype.matches at
    /// load as its composed-tree matcher) read undefined and threw
    /// on first use.</summary>
    private static IntPtr CallMatches(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        var matched = false;
        Guard(ctx, ref exception, () =>
        {
            var selector = ParseSelectorLogged(ToManagedString(ctx, ReadArg(arguments, 0)));
            matched = selector.Matches(target.Bindings.DocOf(target), target.Bindings.DocOf(target).DocumentNode, target.Node, target.Bindings.SelectorInteraction(target.Bindings.DocOf(target)));
        });
        return JSValueMakeBoolean(ctx, matched);
    }

    private static IntPtr CallQuerySelector(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? found = null;
        Guard(ctx, ref exception, () =>
        {
            var selector = ParseSelectorLogged(ToManagedString(ctx, ReadArg(arguments, 0)));
            found = selector.QueryAll(target.Bindings.DocOf(target), target.Node, target.Bindings.SelectorInteraction(target.Bindings.DocOf(target))).FirstOrDefault();
        });
        if (QsTraceEnabled)
        {
            var sel = ToManagedString(ctx, ReadArg(arguments, 0));
            if (true)
            {
                var node = target.Node;
                var doc = target.Bindings.DocOf(target);
                var shadow = node.Kind == BrowserNodeKind.Element ? doc.ShadowRootOf(node) : null;
                var shadowInfo = "shadow=n/a";
                if (shadow is not null)
                {
                    var inShadow = BrowserSelector.ParseList(sel).QueryAll(doc, shadow).FirstOrDefault();
                    shadowInfo = $"shadowChildren={shadow.Children.Count} inShadow={(inShadow is null ? "null" : inShadow.Name + "#" + inShadow.Id)}";
                }
                BrowserDebugLog.Log("qstrace", $"QS sel={(sel.Length > 40 ? sel.Substring(0, 40) : sel)} recv kind={node.Kind} name={node.Name ?? "<null>"} id={node.Id} isShadow={(doc.HostOf(node) is not null)} isFrag={target.Bindings.fragmentIds.Contains(target.Bindings.StoreQualifiedId(node))} hasShadow={(shadow is not null)} {shadowInfo} found={(found is null ? "null" : found.Name + "#" + found.Id)}");
            }
        }
        return found is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(found);
    }

    private static IntPtr CallQuerySelectorAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        IReadOnlyList<BrowserDocument.Node> found = [];
        Guard(ctx, ref exception, () =>
        {
            var selector = ParseSelectorLogged(ToManagedString(ctx, ReadArg(arguments, 0)));
            found = selector.QueryAll(target.Bindings.DocOf(target), target.Node, target.Bindings.SelectorInteraction(target.Bindings.DocOf(target)));
        });
        if (QsTraceEnabled)
        {
            var selAll = ToManagedString(ctx, ReadArg(arguments, 0));
            if (selAll.Length > 40) selAll = selAll.Substring(0, 40);
            BrowserDebugLog.Log("qstrace", $"QSA sel={selAll} recv kind={target.Node.Kind} name={target.Node.Name ?? "<null>"} id={target.Node.Id} found={found.Count}");
        }
        return target.Bindings.MakeNodeList(found.Select(n => target.Bindings.WrapNode(n)).ToArray());
    }

    private IntPtr MakeArray(IntPtr[] items)
    {
        if (items.Length == 0) return JSObjectMakeArray(context, 0, IntPtr.Zero, out _);
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * items.Length);
        try
        {
            Marshal.Copy(items, 0, buffer, items.Length);
            return JSObjectMakeArray(context, (nuint)items.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ---- live collections (getElementsByTagName / getElementsByClassName) --

    private IntPtr CreateLiveCollectionClass(string className)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(className),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasCollectionProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getCollectionProperty),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr MakeLiveCollection(BrowserDocument.Node scope, string kind, string query)
    {
        var key = scope.Id + "|" + kind + "|" + query;
        if (liveCollections.TryGetValue(key, out var cached)) return cached;
        var handle = GCHandle.Alloc(new LiveCollectionTarget(this, scope, kind, query));
        var cls = kind switch
        {
            "all" => allCollectionClass,
            "formControls" => formControlsCollectionClass,
            "formControlsNamed" => radioNodeListClass,
            _ => liveCollectionClass,
        };
        var obj = JSObjectMake(context, cls, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        liveCollections[key] = obj;
        return obj;
    }

    private static LiveCollectionTarget? LiveTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as LiveCollectionTarget;
    }

    private static IntPtr CallGetElementsByTagName(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeUndefined(ctx);
        return target.Bindings.MakeLiveCollection(target.Node, "tag", ToManagedString(ctx, ReadArg(arguments, 0)));
    }

    private static IntPtr CallGetElementsByClassName(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeUndefined(ctx);
        return target.Bindings.MakeLiveCollection(target.Node, "class", ToManagedString(ctx, ReadArg(arguments, 0)));
    }

    private static bool IsCanonicalIndex(string name, out uint index)
    {
        index = 0;
        if (name.Length == 0 || name.Length > 10) return false;
        foreach (var c in name) if (c is < '0' or > '9') return false;
        if (name.Length > 1 && name[0] == '0') return false;
        return uint.TryParse(name, out index) && index != 4294967295u;
    }

    private static bool CollectionHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName)
    {
        var target = LiveTargetOf(obj);
        if (target is null) return false;
        var name = FromName(propertyName);
        if (name is "length" or "item" or "namedItem") return true;
        if (IsCanonicalIndex(name, out var index)) return index < (uint)target.Current().Count;
        // HTMLAllCollection's named getter: document.all exposes its
        // members by id / name as properties of the collection itself.
        if (target.Kind == "all") return NamedCollectionMatch(target, name) is not null;
        // form.elements (T2b): named properties plus value on the
        // RadioNodeList kind; everything else answers through the
        // index/length/item/namedItem shape above.
        if (target.Kind is "formControls" or "formControlsNamed" && FormControlsNamedNodes(target, name).Count > 0) return true;
        if (target.Kind == "formControlsNamed" && name == "value") return true;
        return false;
    }

    private static BrowserDocument.Node? NamedCollectionMatch(LiveCollectionTarget target, string name)
    {
        foreach (var node in target.Current())
            if (node.GetAttribute("id") == name || node.GetAttribute("name") == name)
                return node;
        return null;
    }

    private static IntPtr CollectionGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = LiveTargetOf(obj);
        if (target is null) return IntPtr.Zero;
        var name = FromName(propertyName);
        if (name == "length") return JSValueMakeNumber(ctx, target.Current().Count);
        // item / namedItem are host functions bound to this collection.
        // (They cannot ride the class's static function table: once
        // hasProperty claims them, JSC requires getProperty to produce
        // them and errors when it returns nothing.)
        if (name == "item")
        {
            target.ItemFn = target.ItemFn != IntPtr.Zero ? target.ItemFn : target.Bindings.MakeHostFunction("collectionItem", target);
            return target.ItemFn;
        }
        if (name == "namedItem")
        {
            target.NamedItemFn = target.NamedItemFn != IntPtr.Zero ? target.NamedItemFn : target.Bindings.MakeHostFunction("collectionNamedItem", target);
            return target.NamedItemFn;
        }
        if (IsCanonicalIndex(name, out var index))
        {
            var items = target.Current();
            return index < (uint)items.Count ? target.Bindings.WrapNode(items[(int)index]) : JSValueMakeUndefined(ctx);
        }
        if (target.Kind == "all" && NamedCollectionMatch(target, name) is { } named)
            return target.Bindings.WrapNode(named);
        if (target.Kind is "formControls" or "formControlsNamed")
        {
            if (name == "value" && target.Kind == "formControlsNamed") return RadioNodeListValue(ctx, target);
            return target.Bindings.FormControlsNamed(target, name);
        }
        return IntPtr.Zero;
    }

    private IntPtr CollectionItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not LiveCollectionTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var index = JSValueToNumber(ctx, args[0], out _);
        var items = target.Current();
        return double.IsNaN(index) || index < 0 || index >= items.Count
            ? JSValueMakeNull(ctx)
            : WrapNode(items[(int)index]);
    }

    private IntPtr CollectionNamedItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not LiveCollectionTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        if (target.Kind is "formControls" or "formControlsNamed")
            return FormControlsNamed(target, ToManagedString(ctx, args[0]));
        var wanted = ToManagedString(ctx, args[0]);
        foreach (var node in target.Current())
            if (node.GetAttribute("id") == wanted || node.GetAttribute("name") == wanted)
                return WrapNode(node);
        return JSValueMakeNull(ctx);
    }

    // ---- form.elements (T2b) ------------------------------------------------
    // The form's listed controls as a live HTMLFormControlsCollection
    // (the formControls LiveCollectionTarget kind, re-queried on every
    // access like the tag/class collections). Listed = button,
    // fieldset, input, object, output, select, textarea; owned = the
    // nearest ancestor form, or the form= attribute's id target.
    // A form= owner inside another form belongs to the id target;
    // a descendant with form= pointing elsewhere is excluded. The
    // walk is document order, so the collection is too.
    private static bool IsListedControl(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name &&
        (name.Equals("button", StringComparison.OrdinalIgnoreCase) || name.Equals("fieldset", StringComparison.OrdinalIgnoreCase)
         || name.Equals("input", StringComparison.OrdinalIgnoreCase) || name.Equals("object", StringComparison.OrdinalIgnoreCase)
         || name.Equals("output", StringComparison.OrdinalIgnoreCase) || name.Equals("select", StringComparison.OrdinalIgnoreCase)
         || name.Equals("textarea", StringComparison.OrdinalIgnoreCase));

    private static bool IsFormElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("form", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<BrowserDocument.Node> FormControlsOf(DomBindings bindings, BrowserDocument.Node form, string? nameFilter = null)
    {
        var result = new List<BrowserDocument.Node>();
        var document = bindings.DocOfNode(form);
        var formId = form.GetAttribute("id");
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (!IsListedControl(node)) continue;
            if (nameFilter is not null
                && !string.Equals(nameFilter, node.GetAttribute("id"), StringComparison.Ordinal)
                && !string.Equals(nameFilter, node.GetAttribute("name"), StringComparison.Ordinal)) continue;
            var ownerAttr = node.GetAttribute("form");
            if (!string.IsNullOrEmpty(ownerAttr))
            {
                if (string.IsNullOrEmpty(formId) || !string.Equals(ownerAttr, formId, StringComparison.Ordinal)) continue;
            }
            else
            {
                var owner = node.Parent;
                while (owner is not null && !IsFormElement(owner)) owner = owner.Parent;
                if (!ReferenceEquals(owner, form)) continue;
            }
            result.Add(node);
        }
        return result;
    }

    // The named getter: id matches win over name matches; multiple
    // same-name radios share one live RadioNodeList (whose value is
    // the checked member's); any other multiple match reads the
    // first, as in browsers. Null when nothing matches.
    private static IReadOnlyList<BrowserDocument.Node> FormControlsNamedNodes(LiveCollectionTarget target, string name)
    {
        var items = target.Current();
        var byId = items.Where(n => string.Equals(name, n.GetAttribute("id"), StringComparison.Ordinal)).ToArray();
        if (byId.Length > 0) return byId;
        return items.Where(n => string.Equals(name, n.GetAttribute("name"), StringComparison.Ordinal)).ToArray();
    }

    private static bool IsNamedRadio(BrowserDocument.Node node, string name) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } tag && tag.Equals("input", StringComparison.OrdinalIgnoreCase)
        && string.Equals(node.GetAttribute("type") ?? "text", "radio", StringComparison.OrdinalIgnoreCase)
        && string.Equals(name, node.GetAttribute("name"), StringComparison.Ordinal);

    private IntPtr FormControlsNamed(LiveCollectionTarget target, string name)
    {
        var matches = FormControlsNamedNodes(target, name);
        if (matches.Count == 0) return JSValueMakeNull(context);
        if (matches.Count > 1 && matches.All(n => IsNamedRadio(n, name)))
            return MakeLiveCollection(target.Scope, "formControlsNamed", name);
        return WrapNode(matches[0]);
    }

    private static IntPtr RadioNodeListValue(IntPtr ctx, LiveCollectionTarget target)
    {
        foreach (var node in target.Current())
        {
            var on = target.Bindings.controls?.GetControlChecked(target.Bindings.ControlKeyOfNode(node))
                ?? node.GetAttribute("checked") is not null;
            if (on) return MakeString(ctx, node.GetAttribute("value") ?? "on");
        }
        return MakeString(ctx, "");
    }

    // ---- NamedNodeMap + Element.attributes ----------------------------

    private IntPtr CreateNamedNodeMapClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NamedNodeMap"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasNamedNodeMapProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getNamedNodeMapProperty),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr MakeNamedNodeMap(BrowserDocument.Node node)
    {
        if (namedNodeMaps.TryGetValue(node.Id, out var cached)) return cached;
        var handle = GCHandle.Alloc(new NamedNodeMapTarget(this, node));
        var obj = JSObjectMake(context, namedNodeMapClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        namedNodeMaps[node.Id] = obj;
        return obj;
    }

    private static NamedNodeMapTarget? NamedNodeMapTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as NamedNodeMapTarget;
    }

    private static IntPtr GetAttributes(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        return target.Bindings.MakeNamedNodeMap(target.Node);
    }

    private AttrState MapAttrState(string? ns, string? prefix, string local, string value, BrowserDocument.Node node) =>
        new()
        {
            Bindings = this,
            Name = ns is null ? local : (prefix is null ? local : prefix + ":" + local),
            NamespaceURI = ns,
            Prefix = prefix,
            LocalName = local,
            Value = value,
            OwnerNode = node,
        };

    // Store-qualified (iframes block-out): a scoped node's bare
    // id collides with page ids, so Attr objects would otherwise
    // be shared across stores. Page nodes keep bare-id keys.
    private string AttrCacheKey(BrowserDocument.Node node, string? ns, string localName) =>
        StoreQualifiedId(node) + "\n" + (ns ?? "") + "\n" + localName;

    private IntPtr AttrFor(BrowserDocument.Node node, string? ns, string? prefix, string local, string value)
    {
        var key = AttrCacheKey(node, ns, local);
        if (attrWrappers.TryGetValue(key, out var cached)) return cached;
        var state = MapAttrState(ns, prefix, local, value, node);
        state.CacheKey = key;
        var obj = MakeAttr(state);
        attrWrappers[key] = obj;
        return obj;
    }

    private void DetachAttr(BrowserDocument.Node node, string? ns, string localName, string lastValue)
    {
        var key = AttrCacheKey(node, ns, localName);
        if (!attrWrappers.TryGetValue(key, out var obj)) return;
        attrWrappers.Remove(key);
        var state = AttrStateOf(obj);
        if (state is null) return;
        state.Value = lastValue;
        state.OwnerNode = null;
        state.CacheKey = null;
    }

    private void RegisterCanonicalAttr(BrowserDocument.Node node, IntPtr attrObj, AttrState state)
    {
        var key = AttrCacheKey(node, state.NamespaceURI, state.LocalName);
        state.CacheKey = key;
        attrWrappers[key] = attrObj;
    }

    private IntPtr AttrForMapEntry(BrowserDocument.Node node, KeyValuePair<string, string> entry)
    {
        var found = (ChildScopeOf(node) ?? document).FindAttribute(node, entry.Key);
        return found is { } f
            ? AttrFor(node, f.Namespace, f.Prefix, f.LocalName, f.Value)
            : AttrFor(node, null, null, entry.Key, entry.Value);
    }

    private static bool IsNamedNodeMapMember(string name) =>
        name is "length" or "item" or "getNamedItem" or "getNamedItemNS"
            or "setNamedItem" or "setNamedItemNS" or "removeNamedItem" or "removeNamedItemNS";

    private static bool NamedNodeMapHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName)
    {
        var target = NamedNodeMapTargetOf(obj);
        if (target is null) return false;
        var name = FromName(propertyName);
        if (IsNamedNodeMapMember(name)) return true;
        if (IsCanonicalIndex(name, out var index)) return index < (uint)target.Current().Count;
        foreach (var entry in target.Current())
            if (entry.Key == name) return true;
        return false;
    }

    private static IntPtr NamedNodeMapGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = NamedNodeMapTargetOf(obj);
        if (target is null) return IntPtr.Zero;
        var name = FromName(propertyName);
        if (name == "length") return JSValueMakeNumber(ctx, target.Current().Count);
        // The methods are host functions bound to this map (the
        // LiveCollection discipline: once hasProperty claims them,
        // getProperty must produce them).
        if (name == "item")
            return target.ItemFn = target.ItemFn != IntPtr.Zero ? target.ItemFn : target.Bindings.MakeHostFunction("namedNodeMapItem", target);
        if (name == "getNamedItem")
            return target.GetNamedItemFn = target.GetNamedItemFn != IntPtr.Zero ? target.GetNamedItemFn : target.Bindings.MakeHostFunction("namedNodeMapGetNamedItem", target);
        if (name == "getNamedItemNS")
            return target.GetNamedItemNSFn = target.GetNamedItemNSFn != IntPtr.Zero ? target.GetNamedItemNSFn : target.Bindings.MakeHostFunction("namedNodeMapGetNamedItemNS", target);
        if (name == "setNamedItem")
            return target.SetNamedItemFn = target.SetNamedItemFn != IntPtr.Zero ? target.SetNamedItemFn : target.Bindings.MakeHostFunction("namedNodeMapSetNamedItem", target);
        if (name == "setNamedItemNS")
            return target.SetNamedItemNSFn = target.SetNamedItemNSFn != IntPtr.Zero ? target.SetNamedItemNSFn : target.Bindings.MakeHostFunction("namedNodeMapSetNamedItemNS", target);
        if (name == "removeNamedItem")
            return target.RemoveNamedItemFn = target.RemoveNamedItemFn != IntPtr.Zero ? target.RemoveNamedItemFn : target.Bindings.MakeHostFunction("namedNodeMapRemoveNamedItem", target);
        if (name == "removeNamedItemNS")
            return target.RemoveNamedItemNSFn = target.RemoveNamedItemNSFn != IntPtr.Zero ? target.RemoveNamedItemNSFn : target.Bindings.MakeHostFunction("namedNodeMapRemoveNamedItemNS", target);
        if (IsCanonicalIndex(name, out var index))
        {
            var items = target.Current();
            return index < (uint)items.Count ? target.Bindings.AttrForMapEntry(target.Node, items[(int)index]) : JSValueMakeUndefined(ctx);
        }
        foreach (var entry in target.Current())
            if (entry.Key == name) return target.Bindings.AttrForMapEntry(target.Node, entry);
        return IntPtr.Zero;
    }

    private IntPtr NamedNodeMapItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var index = JSValueToNumber(ctx, args[0], out _);
        var items = target.Current();
        return double.IsNaN(index) || index < 0 || index >= items.Count
            ? JSValueMakeNull(ctx)
            : AttrForMapEntry(target.Node, items[(int)index]);
    }

    private IntPtr NamedNodeMapGetNamedItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var found = document.FindAttribute(target.Node, ToManagedString(ctx, args[0]));
        if (found is null) return JSValueMakeNull(ctx);
        var (ns, prefix, local, value) = found.Value;
        return AttrFor(target.Node, ns, prefix, local, value);
    }

    private IntPtr NamedNodeMapGetNamedItemNSCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 2) return JSValueMakeNull(ctx);
        var ns = NsArg(ctx, args[0]);
        var local = ToManagedString(ctx, args[1]);
        if (string.IsNullOrEmpty(ns))
        {
            var plain = target.Node.GetAttribute(local);
            return plain is null ? JSValueMakeNull(ctx) : AttrFor(target.Node, null, null, local, plain);
        }
        var found = document.GetAttributeNodeNS(target.Node, ns, local);
        if (found is null) return JSValueMakeNull(ctx);
        var (prefix, qname, value) = found.Value;
        return AttrFor(target.Node, ns, prefix, local, value);
    }

    private IntPtr NamedNodeMapSetNamedItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        // The element-side setAttributeNode core, with this map's
        // element as the target (the core reads the Attr argument's
        // state and performs the same InUseAttribute validation).
        var exception = IntPtr.Zero;
        var result = SetAttributeNodeCore(ctx, new Target(this, target.Node), args[0], ref exception);
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return result;
    }

    private IntPtr NamedNodeMapRemoveNamedItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var wanted = ToManagedString(ctx, args[0]);
        var found = document.FindAttribute(target.Node, wanted);
        if (found is null)
        {
            pendingHostException = MakeNamedError("NotFoundError", $"No attribute named '{wanted}' exists on this element.");
            return JSValueMakeNull(ctx);
        }
        var (ns, prefix, local, value) = found.Value;
        var removed = AttrFor(target.Node, ns, prefix, local, value);
        if (ns is null) document.RemoveAttribute(target.Node, wanted);
        else document.RemoveAttributeNS(target.Node, ns, local);
        DetachAttr(target.Node, ns, local, value);
        return removed;
    }

    private IntPtr NamedNodeMapRemoveNamedItemNSCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 2) return JSValueMakeNull(ctx);
        var ns = NsArg(ctx, args[0]);
        var local = ToManagedString(ctx, args[1]);
        if (string.IsNullOrEmpty(ns))
        {
            var plain = target.Node.GetAttribute(local);
            if (plain is null)
            {
                pendingHostException = MakeNamedError("NotFoundError", $"No attribute named '{local}' exists on this element.");
                return JSValueMakeNull(ctx);
            }
            var removedPlain = AttrFor(target.Node, null, null, local, plain);
            document.RemoveAttribute(target.Node, local);
            DetachAttr(target.Node, null, local, plain);
            return removedPlain;
        }
        var found = document.GetAttributeNodeNS(target.Node, ns, local);
        if (found is null)
        {
            pendingHostException = MakeNamedError("NotFoundError", $"No attribute in namespace '{ns}' with local name '{local}' exists on this element.");
            return JSValueMakeNull(ctx);
        }
        var (foundPrefix, qname, foundValue) = found.Value;
        var removed = AttrFor(target.Node, ns, foundPrefix, local, foundValue);
        document.RemoveAttributeNS(target.Node, ns, local);
        DetachAttr(target.Node, ns, local, foundValue);
        return removed;
    }

    private static IntPtr GetParentElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Node.Parent is { Kind: BrowserNodeKind.Element } parent) return target.Bindings.WrapNode(parent);
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetChildren(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        return target.Bindings.MakeLiveCollection(target.Node, "children", "");
    }

    // ---- DOMParser ---------------------------------------------------

    // Section 280: the DOMParser global was absent entirely
    // (feature probes threw ReferenceError; Tom's Hardware's
    // integrity check names DOMParser.prototype.parseFromString
    // as a failed property). The constructor follows the
    // MessageChannel JS-install shape; parseFromString itself is
    // host work: text/html goes through the Lexbor document
    // parser and the subtree import the fragment path uses, and
    // the XML types through a managed XML reader -- both land
    // as detached documents in the page store, the
    // createHTMLDocument shape. A malformed XML input yields
    // the parsererror document, as in Chrome.
    private void InstallDOMParser()
    {
        SetGlobal("__nctParseFromString", MakeHostFunction("domParserParse"));
        var installer = EvaluateFunction(DOMParserSetupSource);
        if (installer == IntPtr.Zero) return;
        JSObjectCallAsFunction(context, installer, JSContextGetGlobalObject(context), 0, IntPtr.Zero, out _);
    }

    private IntPtr ParseFromStringCall(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 2)
        {
            exception = MakeNamedError("TypeError", $"Failed to execute 'parseFromString' on 'DOMParser': 2 arguments required, but only {args.Length} present.");
            return JSValueMakeUndefined(ctx);
        }
        var str = ToManagedString(ctx, args[0]);
        var type = ToManagedString(ctx, args[1]).Trim().ToLowerInvariant();
        if (type is not ("text/html" or "text/xml" or "application/xml" or "application/xhtml+xml" or "image/svg+xml"))
        {
            exception = MakeNamedError("TypeError", $"Failed to execute 'parseFromString' on 'DOMParser': The provided value '{type}' is not a valid enum value.");
            return JSValueMakeUndefined(ctx);
        }
        IntPtr result = JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () => { result = BuildParsedDocument(str, type); });
        return result;
    }

    private IntPtr BuildParsedDocument(string str, string type)
    {
        BrowserDocument.Node html, head, body;
        if (type == "text/html")
        {
            var parsed = new LexborHtmlParser().Parse(Encoding.UTF8.GetBytes(str), null);
            var diagnostics = new List<string>(parsed.Diagnostics);
            var source = parsed.Nodes.FirstOrDefault(n => n.Kind == ImportedHtmlKind.Element && n.Name == "html")
                ?? parsed.Nodes.FirstOrDefault(n => n.Kind == ImportedHtmlKind.Element);
            var imported = source is null ? null : HtmlImport.ImportSubtree(document, source, diagnostics);
            foreach (var diagnostic in diagnostics) BrowserDebugLog.Log("dom", $"DOMParser: {diagnostic}");
            if (imported is null)
            {
                html = document.CreateElement("html");
                head = document.CreateElement("head");
                body = document.CreateElement("body");
                document.Insert(html, head);
                document.Insert(html, body);
            }
            else
            {
                html = imported;
                head = html.Children.FirstOrDefault(c => c.Kind == BrowserNodeKind.Element && c.Name == "head") ?? document.CreateElement("head");
                body = html.Children.FirstOrDefault(c => c.Kind == BrowserNodeKind.Element && c.Name == "body") ?? document.CreateElement("body");
            }
        }
        else
        {
            (html, head, body) = BuildXmlDocument(str);
        }
        var key = Guid.NewGuid().ToString("N");
        var detached = new DetachedDocumentState(this, key, html, head, body);
        detachedDocuments[key] = detached;
        detachedRoots[html.Id] = detached;
        SetSubtreeDocumentKey(html, key);
        return MakeDetachedDocumentObject(detached);
    }

    private (BrowserDocument.Node Html, BrowserDocument.Node Head, BrowserDocument.Node Body) BuildXmlDocument(string str)
    {
        XDocument? xdoc = null;
        string? error = null;
        try
        {
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null };
            using var reader = System.Xml.XmlReader.Create(new System.IO.StringReader(str), settings);
            xdoc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (System.Xml.XmlException ex) { error = ex.Message; }
        BrowserDocument.Node root;
        if (xdoc?.Root is { } xroot) root = ImportXmlElement(xroot);
        else
        {
            root = document.CreateElement("parsererror", "http://www.mozilla.org/newlayout/xml/parsererror.xml");
            document.Insert(root, document.CreateText(error ?? "error"));
        }
        // A detached XML document has no head or body element;
        // the state carries unparented placeholders so the
        // detached shape holds. Chrome reads null for both --
        // the one recorded divergence of this surface.
        return (root, document.CreateElement("head"), document.CreateElement("body"));
    }

    private BrowserDocument.Node ImportXmlElement(XElement element)
    {
        var node = document.CreateElement(XmlQualifiedName(element.Name, element), element.Name.NamespaceName.Length > 0 ? element.Name.NamespaceName : null);
        foreach (var attribute in element.Attributes())
            document.SetAttribute(node, XmlAttributeName(attribute), attribute.Value);
        foreach (var child in element.Nodes())
        {
            BrowserDocument.Node? created = child switch
            {
                XElement e => ImportXmlElement(e),
                XText t => document.CreateText(t.Value),
                XComment c => document.CreateComment(c.Value),
                _ => null,
            };
            if (created is not null) document.Insert(node, created);
        }
        return node;
    }

    private static string XmlQualifiedName(XName name, XElement context)
    {
        var prefix = context.GetPrefixOfNamespace(name.Namespace);
        return string.IsNullOrEmpty(prefix) ? name.LocalName : prefix + ":" + name.LocalName;
    }

    private static string XmlAttributeName(XAttribute attribute)
    {
        if (attribute.IsNamespaceDeclaration)
            return attribute.Name.LocalName == "xmlns" ? "xmlns" : "xmlns:" + attribute.Name.LocalName;
        var prefix = attribute.Parent?.GetPrefixOfNamespace(attribute.Name.Namespace);
        return string.IsNullOrEmpty(prefix) ? attribute.Name.LocalName : prefix + ":" + attribute.Name.LocalName;
    }
}

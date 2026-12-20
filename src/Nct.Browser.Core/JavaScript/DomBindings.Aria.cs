using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- enumerated ARIA reflection (T4) ---------------------------------------
    // WPT html/dom/aria-attribute-reflection-enumerated.tentative.html, driven
    // by html/dom/elements-aria-enumerated.js: 20 enumerated IDL attributes on
    // the div column (the only column mergeElements defines). Every entry is a
    // nullable enumerated reflection with an explicit keyword list, missing
    // default, invalid default and (vestigial, transcribed anyway) nonCanon
    // map. The getter/setter pair below is the harness's enumExpected plus
    // its set-direction rules, transcribed exactly:
    //   get: absent -> missing default (null reads back null); present ->
    //     ASCII-case-insensitive keyword match -> canonical keyword, else the
    //     invalid default; either result passes through the nonCanon remap.
    //     ASCII-only folding matters: the harness lowercases [A-Z] alone, so
    //     the Kelvin (U+212A) and long-s (U+017F) idl/dom variants must NOT
    //     match their keywords and fall to the invalid default.
    //   set: null/undefined removes the content attribute; any other value
    //     writes its JS-string form verbatim (even "" and even a keyword in
    //     non-canonical case -- canonicalization happens only on read).
    // The members register on Element.prototype with the Element brand, the
    // same home the generic id/className members use, so every element kind
    // (div included) inherits them.
    private sealed record AriaEnumEntry(
        string DomAttr,
        string[] Keywords,
        string? MissingDefault,
        string? InvalidDefault,
        Dictionary<string, string>? NonCanon);

    private static readonly Dictionary<string, AriaEnumEntry> AriaEnums = new()
    {
        ["ariaAtomic"] = new("aria-atomic", ["true", "false"], null, "false", new() { [""] = "false" }),
        ["ariaAutoComplete"] = new("aria-autocomplete", ["inline", "list", "both", "none"], "none", "none", null),
        ["ariaBusy"] = new("aria-busy", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaChecked"] = new("aria-checked", ["true", "false", "mixed"], null, null, null),
        ["ariaCurrent"] = new("aria-current", ["page", "step", "location", "date", "time", "true", "false"], "false", "true", new() { [""] = "false" }),
        ["ariaDisabled"] = new("aria-disabled", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaExpanded"] = new("aria-expanded", ["true", "false"], null, null, null),
        ["ariaHasPopup"] = new("aria-haspopup", ["true", "false", "menu", "dialog", "listbox", "tree", "grid"], null, "false", null),
        ["ariaHidden"] = new("aria-hidden", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaInvalid"] = new("aria-invalid", ["true", "false", "spelling", "grammar"], "false", "true", new() { [""] = "false" }),
        ["ariaLive"] = new("aria-live", ["polite", "assertive", "off"], "off", "off", null),
        ["ariaModal"] = new("aria-modal", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaMultiLine"] = new("aria-multiline", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaMultiSelectable"] = new("aria-multiselectable", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaOrientation"] = new("aria-orientation", ["horizontal", "vertical"], null, null, null),
        ["ariaPressed"] = new("aria-pressed", ["true", "false", "mixed"], null, null, null),
        ["ariaReadOnly"] = new("aria-readonly", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaRequired"] = new("aria-required", ["true", "false"], "false", "false", new() { [""] = "false" }),
        ["ariaSelected"] = new("aria-selected", ["true", "false"], null, null, null),
        ["ariaSort"] = new("aria-sort", ["ascending", "descending", "other", "none"], "none", "none", null),
    };

    private static bool AsciiEqualsFold(string a, string b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x == y) continue;
            if (x is >= 'A' and <= 'Z') x = (char)(x + 32);
            if (y is >= 'A' and <= 'Z') y = (char)(y + 32);
            if (x != y) return false;
        }
        return true;
    }

    private static IntPtr GetAriaEnum(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!AriaEnums.TryGetValue(Utf8FromJsString(propertyName), out var entry)) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute(entry.DomAttr);
        if (raw is null)
            return entry.MissingDefault is null ? JSValueMakeNull(ctx) : MakeString(ctx, entry.MissingDefault);
        foreach (var keyword in entry.Keywords)
        {
            if (!AsciiEqualsFold(raw, keyword)) continue;
            if (entry.NonCanon is not null && entry.NonCanon.TryGetValue(keyword, out var canon))
                return MakeString(ctx, canon);
            return MakeString(ctx, keyword);
        }
        if (entry.InvalidDefault is null) return JSValueMakeNull(ctx);
        if (entry.NonCanon is not null && entry.NonCanon.TryGetValue(entry.InvalidDefault, out var canonInvalid))
            return MakeString(ctx, canonInvalid);
        return MakeString(ctx, entry.InvalidDefault);
    }

    // ---- plain string ARIA reflection (T5) ------------------------------------
    // WPT html/dom/aria-attribute-reflection.html: the members of
    // that file the enumerated table does not cover (role plus
    // the non-enumerated aria* names). Each test reads the
    // content attribute verbatim, writes it verbatim, and drops
    // it on null/undefined (reading null absent). No folding,
    // no defaults -- the enumerated members already installed
    // satisfy that file's remaining tests through the T4 path.
    private static readonly Dictionary<string, string> AriaStrings = new()
    {
        ["role"] = "role",
        ["ariaBrailleLabel"] = "aria-braillelabel",
        ["ariaBrailleRoleDescription"] = "aria-brailleroledescription",
        ["ariaColCount"] = "aria-colcount",
        ["ariaColIndex"] = "aria-colindex",
        ["ariaColSpan"] = "aria-colspan",
        ["ariaKeyShortcuts"] = "aria-keyshortcuts",
        ["ariaLabel"] = "aria-label",
        ["ariaLevel"] = "aria-level",
        ["ariaPlaceholder"] = "aria-placeholder",
        ["ariaPosInSet"] = "aria-posinset",
        ["ariaRelevant"] = "aria-relevant",
        ["ariaRoleDescription"] = "aria-roledescription",
        ["ariaRowCount"] = "aria-rowcount",
        ["ariaRowIndex"] = "aria-rowindex",
        ["ariaRowSpan"] = "aria-rowspan",
        ["ariaSetSize"] = "aria-setsize",
        ["ariaValueMax"] = "aria-valuemax",
        ["ariaValueMin"] = "aria-valuemin",
        ["ariaValueNow"] = "aria-valuenow",
        ["ariaValueText"] = "aria-valuetext",
    };

    private static IntPtr GetAriaString(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!AriaStrings.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute(attribute);
        return raw is null ? JSValueMakeNull(ctx) : MakeString(ctx, raw);
    }

    private static bool SetAriaEnum(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!AriaEnums.TryGetValue(Utf8FromJsString(propertyName), out var entry)) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, entry.DomAttr);
            else
                target.Bindings.DocOf(target).SetAttribute(target.Node, entry.DomAttr, ToManagedString(ctx, value));
        });
    }

    private static bool SetAriaString(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!AriaStrings.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, attribute);
            else
                target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, ToManagedString(ctx, value));
        });
    }

    // ---- element-reference ARIA reflection (F4) -------------------------------
    // WPT html/dom/aria-element-reflection.html: the singular
    // ariaActiveDescendantElement plus the seven FrozenArray
    // members (ariaErrorMessage/Details/Controls/DescribedBy/
    // FlowTo/LabelledBy/OwnsElements). The singular
    // ariaErrorMessageElement deliberately does NOT exist (the
    // file asserts its absence). Semantics, transcribed from the
    // file's assertions:
    // - Content missing -> null (singular and arrays). Content
    //   present but empty/whitespace-only -> [] (arrays; the
    //   singular has no such case and reads null).
    // - Content resolution is tree-scoped: the first element in
    //   tree order within the host's own tree whose id matches
    //   (duplicate ids resolve to the first; unresolvable tokens
    //   drop; shadow-tree ids are invisible from the light tree
    //   and light-tree ids invisible from a shadow tree).
    // - IDL set (non-null) stores the explicit reference,
    //   writes the content attribute to "", and never throws for
    //   scope: an out-of-scope reference reads back null/[] but
    //   the slot is kept intact, so a later move into scope (or
    //   back) re-exposes the same element. IDL set null clears
    //   the slot AND removes the content attribute (the link2
    //   removeAttribute case proves removal clears the slot too,
    //   so content-removal paths clear alongside the engine
    //   removal).
    // - Scope for an explicitly set reference: the reference's
    //   tree is the host's tree or a lighter one (walking up from
    //   the host's tree through shadow hosts to the document);
    //   anything else (detached nodes, shadow-descendant trees,
    //   other documents) reads null/[] until restored.
    // - Getters return cached frozen wrappers with SameValue
    //   identity across reads while the resolved reference is
    //   unchanged (singular identity rides the shared per-node
    //   wrappers; arrays cache per resolved id list).
    // - Wrong-type sets throw TypeError: singular takes Element
    //   or null/undefined only; arrays take real Arrays of
    //   Elements (a bare Element, string, number, or an array
    //   with a non-Element all throw).
    private static readonly Dictionary<string, string> AriaElementSingles = new()
    {
        ["ariaActiveDescendantElement"] = "aria-activedescendant",
    };

    private static readonly Dictionary<string, string> AriaElementArrays = new()
    {
        ["ariaErrorMessageElements"] = "aria-errormessage",
        ["ariaDetailsElements"] = "aria-details",
        ["ariaControlsElements"] = "aria-controls",
        ["ariaDescribedByElements"] = "aria-describedby",
        ["ariaFlowToElements"] = "aria-flowto",
        ["ariaLabelledByElements"] = "aria-labelledby",
        ["ariaOwnsElements"] = "aria-owns",
    };

    // Explicitly set references, keyed by (host node id, content
    // attribute): the internal slot. Absent key means unset (the
    // getter computes from the content attribute).
    private readonly Dictionary<(string, string), List<BrowserDocument.Node>> ariaExplicit = new();
    // Frozen-array cache, keyed the same: the resolved node-id
    // list the cached array was built from.
    private readonly Dictionary<(string, string), (List<string>, IntPtr)> ariaArrayCache = new();

    private static BrowserDocument.Node AriaTreeRoot(BrowserDocument.Node node)
    {
        var current = node;
        while (current.Parent is { } parent) current = parent;
        return current;
    }

    // True when the candidate's tree is the host's tree or a
    // lighter one (the host chain climbs through shadow hosts
    // to the document). Both nodes must live in the same store;
    // detached and cross-document roots never qualify.
    private static bool AriaInScope(DomBindings bindings, BrowserDocument.Node host, BrowserDocument.Node candidate)
    {
        if (!ReferenceEquals(bindings.DocOfNode(host), bindings.DocOfNode(candidate))) return false;
        var document = bindings.DocOfNode(host);
        var refRoot = AriaTreeRoot(candidate);
        var root = AriaTreeRoot(host);
        var guard = 0;
        while (guard++ < 64)
        {
            if (ReferenceEquals(root, refRoot)) return true;
            BrowserDocument.Node? next = null;
            try { next = document.HostOf(root); } catch { next = null; }
            if (next is null)
            {
                try { next = document.TemplateHostOf(root); } catch { next = null; }
            }
            if (next is null) return false;
            root = AriaTreeRoot(next);
        }
        return false;
    }

    private static List<BrowserDocument.Node> AriaResolveContent(DomBindings bindings, BrowserDocument.Node host, string contentAttr)
    {
        var result = new List<BrowserDocument.Node>();
        var raw = host.GetAttribute(contentAttr);
        if (raw is null) return result;
        var root = AriaTreeRoot(host);
        var document = bindings.DocOfNode(host);
        var candidates = new[] { root }.Concat(document.Descendants(root));
        foreach (var token in raw.Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var node in candidates)
            {
                if (node.Kind == BrowserNodeKind.Element && node.GetAttribute("id") == token)
                {
                    result.Add(node);
                    break;
                }
            }
        }
        return result;
    }

    private static IntPtr AriaFreezeArray(DomBindings bindings, IntPtr ctx, IntPtr[] items)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(items.Length, 1));
        try
        {
            for (var i = 0; i < items.Length; i++) Marshal.WriteIntPtr(buffer, i * IntPtr.Size, items[i]);
            var array = JSObjectMakeArray(ctx, (nuint)items.Length, buffer, out _);
            if (array == IntPtr.Zero) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
            var objectCtor = bindings.GetGlobalProp("Object");
            var freeze = objectCtor == IntPtr.Zero ? IntPtr.Zero : GetNamedProp(ctx, objectCtor, "freeze");
            if (freeze != IntPtr.Zero)
            {
                var fargs = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    Marshal.WriteIntPtr(fargs, array);
                    JSObjectCallAsFunction(ctx, freeze, objectCtor, 1, fargs, out _);
                }
                finally { Marshal.FreeHGlobal(fargs); }
            }
            return array;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static void AriaWriteContent(DomBindings bindings, BrowserDocument.Node host, string contentAttr, string? value)
    {
        var document = bindings.DocOfNode(host);
        var oldValue = host.GetAttribute(contentAttr);
        if (value is null) document.RemoveAttribute(host, contentAttr);
        else document.SetAttribute(host, contentAttr, value);
        bindings.FireAttributeChanged(host, contentAttr, oldValue, value);
    }

    private static IntPtr GetAriaElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!AriaElementSingles.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        if (bindings.ariaExplicit.TryGetValue((target.Node.Id, attribute), out var explicitRef) && explicitRef.Count > 0)
        {
            var node = explicitRef[0];
            return AriaInScope(bindings, target.Node, node) ? bindings.WrapElement(node) : JSValueMakeNull(ctx);
        }
        var raw = target.Node.GetAttribute(attribute);
        if (string.IsNullOrEmpty(raw)) return JSValueMakeNull(ctx);
        var token = raw.Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (token is null) return JSValueMakeNull(ctx);
        var root = AriaTreeRoot(target.Node);
        foreach (var node in new[] { root }.Concat(bindings.DocOfNode(target.Node).Descendants(root)))
            if (node.Kind == BrowserNodeKind.Element && node.GetAttribute("id") == token)
                return bindings.WrapElement(node);
        return JSValueMakeNull(ctx);
    }

    private static bool SetAriaElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!AriaElementSingles.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return false;
        var bindings = target.Bindings;
        var key = (target.Node.Id, attribute);
        if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
        {
            bindings.ariaExplicit.Remove(key);
            AriaWriteContent(bindings, target.Node, attribute, null);
            return true;
        }
        var element = JSValueIsObject(ctx, value) ? SafeTargetOf(value) : null;
        if (element is null || element.Node.Kind != BrowserNodeKind.Element)
        {
            exception = bindings.MakeNamedError("TypeError", $"{Utf8FromJsString(propertyName)}: the value must be an Element or null.");
            return true;
        }
        bindings.ariaExplicit[key] = [element.Node];
        AriaWriteContent(bindings, target.Node, attribute, "");
        return true;
    }

    private static IntPtr GetAriaElements(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!AriaElementArrays.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        var key = (target.Node.Id, attribute);
        List<BrowserDocument.Node> resolved;
        if (bindings.ariaExplicit.TryGetValue(key, out var explicitRef))
            resolved = explicitRef.Where(n => AriaInScope(bindings, target.Node, n)).ToList();
        else if (target.Node.GetAttribute(attribute) is null)
            return JSValueMakeNull(ctx);
        else
            resolved = AriaResolveContent(bindings, target.Node, attribute);
        var ids = resolved.Select(n => n.Id).ToList();
        if (bindings.ariaArrayCache.TryGetValue(key, out var cached) && cached.Item1.SequenceEqual(ids))
            return cached.Item2;
        var items = resolved.Select(bindings.WrapElement).ToArray();
        var array = AriaFreezeArray(bindings, ctx, items);
        if (bindings.ariaArrayCache.TryGetValue(key, out var old)) JSValueUnprotect(ctx, old.Item2);
        JSValueProtect(ctx, array);
        bindings.ariaArrayCache[key] = (ids, array);
        return array;
    }

    private static bool SetAriaElements(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!AriaElementArrays.TryGetValue(Utf8FromJsString(propertyName), out var attribute)) return false;
        var bindings = target.Bindings;
        var key = (target.Node.Id, attribute);
        if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
        {
            bindings.ariaExplicit.Remove(key);
            AriaWriteContent(bindings, target.Node, attribute, null);
            return true;
        }
        if (!JSValueIsArray(ctx, value))
        {
            exception = bindings.MakeNamedError("TypeError", $"{Utf8FromJsString(propertyName)}: the value must be a sequence of Elements or null.");
            return true;
        }
        var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, value, "length"), out _);
        var list = new List<BrowserDocument.Node>();
        for (var i = 0; i < length; i++)
        {
            var item = JSObjectGetPropertyAtIndex(ctx, value, (uint)i, out _);
            var element = JSValueIsObject(ctx, item) ? SafeTargetOf(item) : null;
            if (element is null || element.Node.Kind != BrowserNodeKind.Element)
            {
                exception = bindings.MakeNamedError("TypeError", $"{Utf8FromJsString(propertyName)}: every sequence member must be an Element.");
                return true;
            }
            list.Add(element.Node);
        }
        bindings.ariaExplicit[key] = list;
        AriaWriteContent(bindings, target.Node, attribute, "");
        return true;
    }

    // Setting the content attribute clears the explicitly set
    // reference too (G6: the aria files set IDL to [] and then
    // setAttribute back to an id -- content wins; removal
    // already cleared via the DetachAttr choke). Every
    // content-SET path that takes an arbitrary name funnels
    // through here; the IDL setters bypass it (they set the
    // slot alongside the engine write).
    internal void NoteAriaContentSet(BrowserDocument.Node node, string name) =>
        ClearAriaExplicit(node, name);

    // Removing the content attribute clears the explicitly set
    // reference (the link2 removeAttribute case): the
    // content-removal paths call this alongside the engine
    // removal.
    internal void ClearAriaExplicit(BrowserDocument.Node node, string name)
    {
        foreach (var pair in AriaElementSingles.Values.Concat(AriaElementArrays.Values))
            if (string.Equals(pair, name, StringComparison.OrdinalIgnoreCase))
                ariaExplicit.Remove((node.Id, pair));
    }

    // ---- window named-property access for element ids (F4) ----
    // The recorded aria failures never reach a reflection
    // assertion: every one dies on its first bare id-global
    // (ReferenceError: Can't find variable). The window named
    // properties (HTML "named objects", id variant) close that:
    // each id present in the page document resolves as a
    // globalThis accessor whose getter live-resolves through
    // getElementById (first in tree order), so removals, moves,
    // renames and detachments need no per-change bookkeeping --
    // only the first appearance of an id installs the getter.
    // Recorded boundaries: id-only (name="" form controls are a
    // later tranche), page document only (shadow-tree and
    // detached-document ids never install -- the sweep walks the
    // light page tree, and the getter resolves page-wide), an
    // existing global property (builtin, var/function, or an
    // earlier install) always wins, and the property is
    // configurable but non-enumerable (spec says enumerable; the
    // census pins enumerate globals, so the quieter shape holds
    // until a pin demands otherwise).
    private readonly HashSet<string> namedAccessDefined = new(StringComparer.Ordinal);

    private void InstallNamedAccess()
    {
        SetGlobal("__nctNamedAccess", MakeHostFunction("namedAccessGetter"));
        document.Mutated += OnDocumentMutatedForNamedAccess;
    }

    // True when the node sits in the page document's light
    // tree: named properties expose page-tree ids only, never
    // shadow-tree or detached ids.
    private bool IsInPageTree(BrowserDocument.Node node)
    {
        var current = node;
        while (current.Parent is { } parent) current = parent;
        return ReferenceEquals(current, document.DocumentNode);
    }

    private void OnDocumentMutatedForNamedAccess(BrowserMutation mutation)
    {
        if (disposed) return;
        try
        {
            if (mutation.Kind == "attribute")
            {
                if (!string.Equals(mutation.Attribute, "id", StringComparison.OrdinalIgnoreCase)) return;
                var node = document.GetById(mutation.NodeId);
                if (node is null || node.Kind != BrowserNodeKind.Element) return;
                if (!IsInPageTree(node)) return;
                var id = node.GetAttribute("id");
                if (!string.IsNullOrEmpty(id)) EnsureNamedGlobal(id);
                return;
            }
            if (mutation.Kind is not ("move" or "create")) return;
            var target = document.GetById(mutation.NodeId);
            if (target is null || !IsInPageTree(target)) return;
            if (target.Kind == BrowserNodeKind.Element)
            {
                var tid = target.GetAttribute("id");
                if (!string.IsNullOrEmpty(tid)) EnsureNamedGlobal(tid);
            }
            foreach (var descendant in document.Descendants(target))
            {
                if (descendant.Kind != BrowserNodeKind.Element) continue;
                var did = descendant.GetAttribute("id");
                if (!string.IsNullOrEmpty(did)) EnsureNamedGlobal(did);
            }
        }
        catch { }
    }

    // The pre-script sweep: parser imports record no mutations,
    // so the first evaluation after (mid-import frontiers
    // included) installs the globals for everything parsed so
    // far. The engine calls this on every Evaluate; the
    // HashSet makes repeat sweeps a single tree walk with no
    // installs.
    internal void SyncNamedAccess()
    {
        if (disposed) return;
        try
        {
            foreach (var node in document.Descendants(document.DocumentNode))
            {
                if (node.Kind != BrowserNodeKind.Element) continue;
                var id = node.GetAttribute("id");
                if (!string.IsNullOrEmpty(id)) EnsureNamedGlobal(id);
            }
        }
        catch { }
    }

    private void EnsureNamedGlobal(string id)
    {
        if (disposed || string.IsNullOrEmpty(id)) return;
        if (!namedAccessDefined.Add(id)) return;
        try
        {
            var global = JSContextGetGlobalObject(context);
            var nameRef = JSStringCreateWithUTF8CString(id);
            try
            {
                // A builtin, an earlier install, or a page var /
                // function with the same name wins; named access
                // never shadows.
                if (JSObjectHasProperty(context, global, nameRef)) return;
            }
            finally { JSStringRelease(nameRef); }
            var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(descriptor, "get", MakeHostFunction("namedAccessGetter", id));
            // The setter shadows the named property with an own
            // data property (the browser shape): a page `var i`
            // or assignment over an element id must win over the
            // getter, not silently die on a setter-less accessor
            // (the section 265 multicol fill loops died exactly
            // this way -- `var i` at top level coexists with
            // <div id="i">).
            SetProp(descriptor, "set", MakeHostFunction("namedAccessSetter", id));
            SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, false));
            SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
            var objectCtor = GetGlobalProp("Object");
            var defineProperty = objectCtor == IntPtr.Zero ? IntPtr.Zero : GetNamedProp(context, objectCtor, "defineProperty");
            if (defineProperty == IntPtr.Zero) return;
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.WriteIntPtr(args, 0, global);
                Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, id));
                Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
                JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
            }
            finally { Marshal.FreeHGlobal(args); }
        }
        catch { }
    }

    private IntPtr NamedAccessGetter(IntPtr ctx, HostFunction host)
    {
        if (disposed) return JSValueMakeUndefined(ctx);
        try
        {
            if (host.State is not string id || string.IsNullOrEmpty(id)) return JSValueMakeUndefined(ctx);
            var found = document.GetElementById(id);
            if (found is null || found.Kind != BrowserNodeKind.Element) return JSValueMakeUndefined(ctx);
            return WrapElement(found);
        }
        catch { return JSValueMakeUndefined(ctx); }
    }

    private IntPtr NamedAccessSetter(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (disposed) return JSValueMakeUndefined(ctx);
        try
        {
            if (host.State is not string id || string.IsNullOrEmpty(id)) return JSValueMakeUndefined(ctx);
            var value = args.Length > 0 ? args[0] : JSValueMakeUndefined(ctx);
            var global = JSContextGetGlobalObject(context);
            var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(descriptor, "value", value);
            SetProp(descriptor, "writable", JSValueMakeBoolean(context, true));
            SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
            SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
            var objectCtor = GetGlobalProp("Object");
            var defineProperty = objectCtor == IntPtr.Zero ? IntPtr.Zero : GetNamedProp(context, objectCtor, "defineProperty");
            if (defineProperty == IntPtr.Zero) return JSValueMakeUndefined(ctx);
            var argv = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.WriteIntPtr(argv, 0, global);
                Marshal.WriteIntPtr(argv, IntPtr.Size, MakeString(context, id));
                Marshal.WriteIntPtr(argv, IntPtr.Size * 2, descriptor);
                JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, argv, out _);
            }
            finally { Marshal.FreeHGlobal(argv); }
        }
        catch { }
        return JSValueMakeUndefined(ctx);
    }
}

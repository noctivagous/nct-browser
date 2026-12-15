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

    // ---- element surface ------------------------------------------------------

    /// <summary>The dedicated HTMLScriptElement wrapper class
    /// (DS1): InstallMigratedMembers splices its prototype onto
    /// HTMLScriptElement.prototype, so the registered script
    /// members are genuinely in a script element's chain (the
    /// Document / ShadowRoot dedicated-class precedent). The
    /// class is named for the interface, following the
    /// interface-named collection classes. Its value table is
    /// the element table MINUS src: a name left in a class table
    /// is consulted ahead of the chain and would shadow the
    /// registered src accessor on the interface prototype (the
    /// A3.3 shadowing rule).</summary>
    private IntPtr CreateScriptElementClass() =>
        CreateClass("HTMLScriptElement",
            ElementValues().Where(value => value.Item1 != "src").ToArray(),
            ElementFunctions(), eventTargetClass);

    /// <summary>The dedicated CharacterData wrapper class
    /// (guide-400/home-feed diagnosis, 2026-12-05): comment
    /// wrappers take it instead of the shared element class
    /// (text wrappers took it until S1 gave them the dedicated
    /// Text class below), and InstallMigratedMembers splices
    /// its prototype
    /// onto CharacterData.prototype, where the registered data /
    /// length accessors live. The table is the shared element
    /// table (which no longer carries those names -- see
    /// ElementValues); the class exists because the splice
    /// target differs per class -- the DS1 script-class
    /// precedent, applied to the node-kind split the shared
    /// class could not express.</summary>
    private IntPtr CreateCharacterDataClass() =>
        CreateClass("NctCharacterData", ElementValues(), ElementFunctions(), eventTargetClass);

    /// <summary>The dedicated Text wrapper class (interface
    /// migration S1): text wrappers take it instead of the
    /// character-data class, and InstallMigratedMembers splices
    /// its prototype onto Text.prototype, where the registered
    /// splitText lives -- the per-kind splice the S0 worklist
    /// recorded as the S1 design decision (option (c)), pulled
    /// forward for Text only; comment wrappers keep the
    /// character-data class. The class is named for the
    /// interface (the DS1 script-class precedent), so the class
    /// name JSC synthesizes as the instance @@toStringTag is
    /// "Text". Its tables are the shared element tables, like
    /// the character-data class's; the names S1 migrates are
    /// out of those tables in the same change, so splitText and
    /// the CharacterData methods resolve for text wrappers
    /// through the spliced chain (Text.prototype, then its
    /// parent CharacterData.prototype) instead of a table
    /// claim.</summary>
    private IntPtr CreateTextClass() =>
        CreateClass("Text", ElementValues(), ElementFunctions(), eventTargetClass);

    // Interface migration S2: the table is EMPTY. All 47
    // accessors that stood here moved home in this step --
    // Node's four to Node.prototype, Element's eleven to
    // Element.prototype, the mixin members (dataset, style,
    // assignedSlot) to their mixin surfaces, and the
    // per-element-interface accessors to their individual
    // interfaces -- registered as real descriptors under their
    // declaring brands by InstallMigratedMembers (group 10),
    // with the S0 inventory's over-serving corrections applied
    // in the same change. The function remains because the
    // class factories share it (the script class's src filter
    // below is a no-op over the empty table now; src is a
    // registered HTMLScriptElement member since DS1).
    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] ElementValues() =>
    [];

    // S5: this table is EMPTY and the method stays only as the
    // classes' (now empty) function-table argument. The last 32
    // claims it carried at S3's count homed on their declaring
    // interfaces in InstallMigratedMembers group 12 -- the
    // namespace attribute family and the geometry / shadow /
    // collection members on Element.prototype, getBBox on
    // SVGGraphicsElement.prototype, getContext / toDataURL on
    // HTMLCanvasElement.prototype, the slot pair on
    // HTMLSlotElement.prototype, click on HTMLElement.prototype,
    // the form / dialog / selection / validity families on their
    // per-interface prototypes, and ChildNode remove on Element
    // and CharacterData. With the table empty, no class claims a
    // function its interface does not declare: the H4 exception
    // (the shared-table over-claim) is closed.
    private (string, CallAsFunctionCallback, uint)[] ElementFunctions() =>
    [
    ];

    private static IntPtr GetTagName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target is null || target.Node.Kind != BrowserNodeKind.Element ? "" : DisplayName(target.Node));
    }

    /// <summary>The nodeName/tagName presentation of a node: HTML
    /// elements report their name uppercased (the parser stores it
    /// lowercased), foreign (SVG/MathML) elements keep their case,
    /// and the non-element kinds report their #names.</summary>
    private static string DisplayName(BrowserDocument.Node node) => node.Kind switch
    {
        BrowserNodeKind.Text => "#text",
        BrowserNodeKind.Comment => "#comment",
        BrowserNodeKind.Document => "#document",
        _ => node.Namespace is null or "http://www.w3.org/1999/xhtml" ? (node.Name?.ToUpperInvariant() ?? "") : (node.Name ?? ""),
    };

    /// <summary>iframe.contentDocument in the block-out: the real
    /// loaded child document object (SameObject per iframe) when
    /// the bridge holds a same-origin child, null otherwise --
    /// cross-origin children are refused at load so never present,
    /// and an unloaded frame has no content navigable. Document
    /// members resolve against the child store through the
    /// wrapper's scope (see Target.Scope); members that cannot
    /// work without a realm read the spec's null (defaultView,
    /// activeElement, elementFromPoint) rather than a fake.
    /// Undefined on non-iframe receivers (existing shape).</summary>
    private static IntPtr GetContentDocument(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !string.Equals(target.Node.Name, "iframe", StringComparison.OrdinalIgnoreCase))
            return JSValueMakeUndefined(ctx);
        return target.Bindings.browsingContexts.TryGetChildDocument(target.Node.Id, out var child) && child is not null
            ? target.Bindings.WrapChildDocument(target.Node.Id, child)
            : JSValueMakeNull(ctx);
    }

    /// <summary>iframe.contentWindow in the block-out: null, always
    /// (checklist flag F2). A WindowProxy needs a child realm and
    /// none exists -- every engine owns a separate JavaScript context
    /// group, so no live object can cross into the parent's realm.
    /// Returning the parent window here would be the plausible fake
    /// this slice exists to avoid; the bridge is where a future
    /// shared-context-group realm plugs in. Undefined on
    /// non-iframe receivers (existing shape).</summary>
    private static IntPtr GetContentWindow(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is not null && string.Equals(target.Node.Name, "iframe", StringComparison.OrdinalIgnoreCase)
            ? JSValueMakeNull(ctx) : JSValueMakeUndefined(ctx);
    }

    // iframe.width / height: DOMString reflections of the content
    // attributes (HTML Standard, HTMLIFrameElement). Without them an
    // assignment created an own property on the JS wrapper and the
    // layout never saw the size -- a script-sized tracking iframe
    // (the Slashdot body iframe, register LC-19) stayed at the
    // 300x150 default instead of 1x1 (section 264).
    private static IntPtr GetIframeWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute("width") ?? "");
    }

    private static bool SetIframeWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "width", ToManagedString(ctx, value)));
    }

    private static IntPtr GetIframeHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute("height") ?? "");
    }

    private static bool SetIframeHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "height", ToManagedString(ctx, value)));
    }

    // HTMLIFrameElement reflections (iframes block-out): srcdoc,
    // name, allow, allowFullscreen, referrerPolicy, loading and the
    // obsolete align/scrolling/frameBorder/longDesc/marginHeight/
    // marginWidth are content-attribute reflections in the same
    // shape as the width/height pair above -- the brand gate on the
    // interface table scopes them to iframe receivers, and setters
    // write through the receiver's own document scope. sandbox is
    // the parsed token list (GetSandbox), not a string. Setters
    // store only: dynamic re-navigation on attribute change is the
    // named F8 gap (the collection pass runs once per navigation).
    private static IntPtr GetIframeStringAttr(IntPtr ctx, IntPtr obj, string attribute)
    {
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute(attribute) ?? "");
    }

    private static bool SetIframeStringAttr(IntPtr ctx, IntPtr obj, IntPtr value, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, ToManagedString(ctx, value)));
    }

    private static IntPtr GetIframeSrcdoc(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "srcdoc"); }

    private static bool SetIframeSrcdoc(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "srcdoc", out exception); }

    private static IntPtr GetIframeAlign(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "align"); }

    private static bool SetIframeAlign(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "align", out exception); }

    private static IntPtr GetIframeScrolling(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "scrolling"); }

    private static bool SetIframeScrolling(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "scrolling", out exception); }

    private static IntPtr GetIframeFrameBorder(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "frameborder"); }

    private static bool SetIframeFrameBorder(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "frameborder", out exception); }

    private static IntPtr GetIframeLongDesc(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "longdesc"); }

    private static bool SetIframeLongDesc(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "longdesc", out exception); }

    private static IntPtr GetIframeMarginHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "marginheight"); }

    private static bool SetIframeMarginHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "marginheight", out exception); }

    private static IntPtr GetIframeMarginWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return GetIframeStringAttr(ctx, obj, "marginwidth"); }

    private static bool SetIframeMarginWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    { return SetIframeStringAttr(ctx, obj, value, "marginwidth", out exception); }

    private static IntPtr GetId(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute("id") ?? "");
    }

    private static bool SetId(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "id", ToManagedString(ctx, value)));
    }

    // The src IDL reflection for the elements whose content
    // attribute is src: the getter resolves the attribute against
    // the document URL (a browser returns the absolute URL), the
    // setter writes the attribute verbatim. Other elements have no
    // src property in this table's terms (undefined / no-op).
    private static bool IsSrcElement(BrowserDocument.Node node) =>
        node.Name is "img" or "script" or "iframe" or "input" or "audio" or "video" or "source" or "track" or "embed";

    private static IntPtr GetSrc(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsSrcElement(target.Node)) return JSValueMakeUndefined(ctx);
        var attribute = target.Node.GetAttribute("src");
        if (attribute is null) return MakeString(ctx, "");
        if (target.Bindings.BaseUrlString(target) is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, attribute, out var resolved))
            return MakeString(ctx, resolved.AbsoluteUri);
        return MakeString(ctx, attribute);
    }

    private static bool SetSrc(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsSrcElement(target.Node)) return false;
        var ok = Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "src", ToManagedString(ctx, value)));
        if (ok && exception == IntPtr.Zero) target.Bindings.MediaSrcAttributeSet(target.Node);
        return ok;
    }

    // The href IDL reflection for the elements whose content
    // attribute is href (link, a, area, base): the getter
    // resolves the attribute against the document URL (a browser
    // returns the absolute URL), the setter writes the attribute
    // verbatim -- the GetSrc shape. rel likewise reflects on
    // link / a / area. Without these, the app's player-css
    // bootstrap (createElement('link'); link.rel = 'stylesheet';
    // link.href = url) left both as expandos, and the stylesheet
    // collection -- which reads attributes -- never saw a
    // stylesheet link at all.
    private static bool IsHrefElement(BrowserDocument.Node node) =>
        node.Name is "link" or "a" or "area" or "base";

    // ---- img load state (T2a) ------------------------------------------------
    // complete / naturalWidth / naturalHeight / currentSrc read the
    // host image bridge; without a bridge (or for a node the host
    // never collected) every read is the absent shape. complete is
    // true with no src or once the current source settled either
    // way (broken counts as complete, per spec); sizes are 0 and
    // currentSrc "" until a decoded image is available.
    private static ImageState? ImageStateOf(BrowserDocument.Node node, DomBindings bindings)
        => bindings.images?.GetImageState(node.Id);

    private static IntPtr GetImageComplete(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeBoolean(ctx, false);
        if (target.Node.GetAttribute("src") is null) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, ImageStateOf(target.Node, target.Bindings) is { Settled: true });
    }

    private static IntPtr GetImageNaturalWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNumber(ctx, 0);
        return JSValueMakeNumber(ctx, ImageStateOf(target.Node, target.Bindings)?.NaturalWidth ?? 0);
    }

    private static IntPtr GetImageNaturalHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNumber(ctx, 0);
        return JSValueMakeNumber(ctx, ImageStateOf(target.Node, target.Bindings)?.NaturalHeight ?? 0);
    }

    private static IntPtr GetImageCurrentSrc(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var source = target is null ? null : ImageStateOf(target.Node, target.Bindings)?.Source;
        if (target is null || string.IsNullOrEmpty(source)) return MakeString(ctx, "");
        if (target.Bindings.BaseUrlString(target) is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, source, out var resolved))
            return MakeString(ctx, resolved.AbsoluteUri);
        return MakeString(ctx, source);
    }

    // decode() resolves undefined once the current source is
    // decodable and rejects EncodingError when it is not; a load
    // still in flight parks a native deferred promise that the
    // settle step resolves (same deferred shape as fetch). A src
    // change supersedes parked waiters with AbortError.
    private readonly Dictionary<string, List<(IntPtr Resolve, IntPtr Reject)>> imageDecodeWaiters = new(StringComparer.Ordinal);

    private static IntPtr CallImageDecode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "EncodingError", "No image to decode."));
        var src = target.Node.GetAttribute("src");
        if (src is null) return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "EncodingError", "No image to decode."));
        var state = ImageStateOf(target.Node, target.Bindings);
        if (state is { Available: true }) return ResolvePromiseWith(ctx, JSValueMakeUndefined(ctx));
        if (state is { Settled: true }) return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "EncodingError", "The image could not be decoded."));
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "EncodingError", "Could not create the decode promise."));
        JSValueProtect(ctx, resolve);
        JSValueProtect(ctx, reject);
        var bindings = target.Bindings;
        var key = target.Node.Id + "\n" + src;
        if (!bindings.imageDecodeWaiters.TryGetValue(key, out var waiters)) bindings.imageDecodeWaiters[key] = waiters = new();
        waiters.Add((resolve, reject));
        return promise;
    }

    private void SettleImageDecodeWaiters(BrowserDocument.Node node, string src, bool success)
    {
        var prefix = node.Id + "\n";
        foreach (var key in imageDecodeWaiters.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            var waiters = imageDecodeWaiters[key];
            imageDecodeWaiters.Remove(key);
            var current = string.Equals(key, prefix + src, StringComparison.Ordinal);
            foreach (var (resolve, reject) in waiters)
            {
                if (current && success) CallWithOneArg(resolve, JSValueMakeUndefined(context));
                else CallWithOneArg(reject, MakeNamedError(current ? "EncodingError" : "AbortError",
                    current ? "The image could not be decoded." : "The image load was superseded."));
                if (resolve != IntPtr.Zero) JSValueUnprotect(context, resolve);
                if (reject != IntPtr.Zero) JSValueUnprotect(context, reject);
            }
        }
    }

    private static IntPtr GetHref(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsHrefElement(target.Node)) return JSValueMakeUndefined(ctx);
        var attribute = target.Node.GetAttribute("href");
        if (attribute is null) return MakeString(ctx, "");
        if (target.Bindings.BaseUrlString(target) is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, attribute, out var resolved))
            return MakeString(ctx, resolved.AbsoluteUri);
        return MakeString(ctx, attribute);
    }

    private static bool SetHref(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsHrefElement(target.Node)) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "href", ToManagedString(ctx, value)));
    }

    // S2 correction: the rel gate gains HTMLFormElement (the
    // pre-S2 gate predates the form interface's rel attribute).
    private static bool IsRelElement(BrowserDocument.Node node) =>
        node.Name is "link" or "a" or "area" or "form";

    private static IntPtr GetRel(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsRelElement(target.Node)) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Node.GetAttribute("rel") ?? "");
    }

    private static bool SetRel(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsRelElement(target.Node)) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "rel", ToManagedString(ctx, value)));
    }

    // ---- form controls: value / focus / activation through the bridge ----

    private static bool IsFormControl(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name &&
        (name.Equals("input", StringComparison.OrdinalIgnoreCase) || name.Equals("button", StringComparison.OrdinalIgnoreCase)
         || name.Equals("textarea", StringComparison.OrdinalIgnoreCase) || name.Equals("select", StringComparison.OrdinalIgnoreCase));

    private static bool IsInputElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("input", StringComparison.OrdinalIgnoreCase);

    /// <summary>The validity / validationMessage accessor
    /// population (S2 over-serving correction): the form controls
    /// plus fieldset and output. The form element is NOT in the
    /// set -- it carries the checkValidity / reportValidity
    /// methods (IsValidityTarget below keeps it, as Chrome does)
    /// but no validity attribute; the pre-S2 table served the
    /// accessors on every form control AND, through the shared
    /// table, on form and everything else.</summary>
    private static bool IsValidityAccessorTarget(BrowserDocument.Node node) =>
        IsFormControl(node) || (node.Kind == BrowserNodeKind.Element && node.Name is { } name
            && (name.Equals("fieldset", StringComparison.OrdinalIgnoreCase) || name.Equals("output", StringComparison.OrdinalIgnoreCase)));

    private static bool IsGauge(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name
        && (name.Equals("progress", StringComparison.OrdinalIgnoreCase) || name.Equals("meter", StringComparison.OrdinalIgnoreCase));

    /// <summary>The descendant text of a node (the GetTextContent
    /// aggregation), for the value reflections whose IDL value is
    /// text-defined (output, and option when it carries no value
    /// attribute).</summary>
    private static string TextContentOf(BrowserDocument document, BrowserDocument.Node node)
    {
        var builder = new StringBuilder();
        foreach (var descendant in document.Descendants(node))
            if (descendant.Kind == BrowserNodeKind.Text) builder.Append(descendant.Text);
        return builder.ToString();
    }

    /// <summary>A long-valued content attribute (li.value): the
    /// attribute parsed as a long, 0 when absent or unparseable.</summary>
    private static long ParseLongAttribute(BrowserDocument.Node node, string attribute)
    {
        var raw = node.GetAttribute(attribute);
        return raw is not null && long.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
    }

    private static IntPtr GetValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        // The gauge elements' value IDL attribute is a NUMBER,
        // sanitized by the HTML rules (GaugeValues) — unlike the
        // string value of the state-backed controls below.
        if (IsGauge(target.Node))
        {
            if (target.Node.Name.Equals("progress", StringComparison.OrdinalIgnoreCase))
                return JSValueMakeNumber(ctx, GaugeValues.Progress(target.Node).Value ?? 0);
            return JSValueMakeNumber(ctx, GaugeValues.Meter(target.Node).Value);
        }
        // The value population beyond the state-backed controls
        // (S2): data reflects its value attribute as a string, li
        // as a long, option is its value attribute or (absent the
        // attribute) its text, output is its text content. The
        // pre-S2 gate answered undefined for all four -- the
        // accessor was homed on their interfaces in this step,
        // so the population had to be served, not just moved.
        if (target.Node.Name is { } valueName)
        {
            if (valueName.Equals("data", StringComparison.OrdinalIgnoreCase))
                return MakeString(ctx, target.Node.GetAttribute("value") ?? "");
            if (valueName.Equals("li", StringComparison.OrdinalIgnoreCase))
                return JSValueMakeNumber(ctx, ParseLongAttribute(target.Node, "value"));
            if (valueName.Equals("option", StringComparison.OrdinalIgnoreCase))
                return MakeString(ctx, target.Node.GetAttribute("value") ?? TextContentOf(target.Bindings.DocOf(target), target.Node));
            if (valueName.Equals("output", StringComparison.OrdinalIgnoreCase))
                return MakeString(ctx, TextContentOf(target.Bindings.DocOf(target), target.Node));
        }
        if (!IsFormControl(target.Node)) return JSValueMakeUndefined(ctx);
        // The host's control state is the live value; without a bridge
        // (bare bindings), the value attribute is all there is.
        var value = target.Bindings.controls?.GetControlValue(target.Bindings.ControlKeyOf(target)) ?? target.Node.GetAttribute("value") ?? "";
        return MakeString(ctx, value);
    }

    private static bool SetValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (IsGauge(target.Node))
        {
            // IDL reflection sweep (surface 4): progress/meter
            // value is a plain double reflection (non-finite
            // values throw per Web IDL).
            return ReflectDoubleSet(ctx, obj, "value", value, false, out exception);
        }
        // The setter half of the S2 value population extension:
        // data and option write the value attribute, li writes
        // the long, output replaces its text content.
        if (target.Node.Name is { } setName)
        {
            if (setName.Equals("data", StringComparison.OrdinalIgnoreCase) || setName.Equals("option", StringComparison.OrdinalIgnoreCase))
                return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "value", ToManagedString(ctx, value)));
            if (setName.Equals("li", StringComparison.OrdinalIgnoreCase))
            {
                var number = (long)JSValueToNumber(ctx, value, out _);
                return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "value",
                    number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            if (setName.Equals("output", StringComparison.OrdinalIgnoreCase))
            {
                var outputText = ToManagedString(ctx, value);
                return Guard(ctx, ref exception, () =>
                {
                    var document = target.Bindings.DocOf(target);
                    foreach (var child in target.Node.Children) document.Remove(target.Node, child);
                    if (outputText.Length > 0) document.Insert(target.Node, document.CreateText(outputText));
                });
            }
        }
        if (!IsFormControl(target.Node)) return false;
        var text = ToManagedString(ctx, value);
        if (target.Bindings.controls is { } bridge) bridge.SetControlValue(target.Bindings.ControlKeyOf(target), text);
        else target.Bindings.DocOf(target).SetAttribute(target.Node, "value", text);
        return true;
    }

    // ---- gauge elements (progress / meter): numeric IDL attributes

    private static IntPtr GetGaugeNumber(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // HTMLInputElement's max and min are STRING reflections
        // of the content attributes (S2): the gauge accessors
        // homed on HTMLInputElement.prototype for those two
        // names answer here, ahead of the gauge gate. The
        // pre-S2 table answered undefined for them on input.
        if (target is not null && attribute is "max" or "min" && IsInputElement(target.Node))
            return MakeString(ctx, target.Node.GetAttribute(attribute) ?? "");
        if (target is null || !IsGauge(target.Node)) return JSValueMakeUndefined(ctx);
        bool progress = target.Node.Name.Equals("progress", StringComparison.OrdinalIgnoreCase);
        var meter = GaugeValues.Meter(target.Node);
        return attribute switch
        {
            "max" => JSValueMakeNumber(ctx, progress ? GaugeValues.Progress(target.Node).Max : meter.Max),
            "min" when !progress => JSValueMakeNumber(ctx, meter.Min),
            "low" when !progress => JSValueMakeNumber(ctx, meter.Low),
            "high" when !progress => JSValueMakeNumber(ctx, meter.High),
            "optimum" when !progress => JSValueMakeNumber(ctx, meter.Optimum),
            _ => JSValueMakeUndefined(ctx),
        };
    }

    private static bool SetGaugeNumber(IntPtr ctx, IntPtr obj, IntPtr value, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // The setter half of the input max / min string
        // reflection: the attribute is written verbatim.
        if (target is not null && attribute is "max" or "min" && IsInputElement(target.Node))
            return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, ToManagedString(ctx, value)));
        if (target is null || !IsGauge(target.Node)) return false;
        // IDL reflection sweep (surface 4): the gauge setters
        // are typed double reflections -- non-finite values
        // throw, and progress max (limited to only positive
        // numbers) ignores values <= 0. progress has no other
        // double members (its value rides SetValue's gauge
        // branch, likewise a plain double reflection).
        bool progress = target.Node.Name.Equals("progress", StringComparison.OrdinalIgnoreCase);
        if (progress && attribute != "max") return false;
        return ReflectDoubleSet(ctx, obj, attribute, value, progress && attribute == "max", out exception);
    }

    private static IntPtr GetGaugeMax(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) => GetGaugeNumber(ctx, obj, "max", out exception);

    private static bool SetGaugeMax(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) => SetGaugeNumber(ctx, obj, value, "max", out exception);

    private static IntPtr GetGaugeMin(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) => GetGaugeNumber(ctx, obj, "min", out exception);

    private static bool SetGaugeMin(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) => SetGaugeNumber(ctx, obj, value, "min", out exception);

    private static IntPtr GetGaugeLow(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) => GetGaugeNumber(ctx, obj, "low", out exception);

    private static bool SetGaugeLow(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) => SetGaugeNumber(ctx, obj, value, "low", out exception);

    private static IntPtr GetGaugeHigh(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) => GetGaugeNumber(ctx, obj, "high", out exception);

    private static bool SetGaugeHigh(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) => SetGaugeNumber(ctx, obj, value, "high", out exception);

    private static IntPtr GetGaugeOptimum(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) => GetGaugeNumber(ctx, obj, "optimum", out exception);

    private static bool SetGaugeOptimum(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) => SetGaugeNumber(ctx, obj, value, "optimum", out exception);

    private static IntPtr GetGaugePosition(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsGauge(target.Node)
            || !target.Node.Name.Equals("progress", StringComparison.OrdinalIgnoreCase)) return JSValueMakeUndefined(ctx);
        return JSValueMakeNumber(ctx, GaugeValues.Progress(target.Node).Position ?? -1);
    }

    // ---- IDL reflection sweep (surface 4): generic

    // content-attribute reflection factories. Each factory takes
    // the content attribute name (and the reflection parameters
    // the HTML Standard's Reflect* annotations carry) and returns
    // the Get/Set callbacks a DefineRegisteredAccessors tuple
    // needs -- the table-driven half of the sweep, following the
    // GetScriptReflectedAttribute precedent. The brand on the
    // registration is the receiver gate (S2); these factories do
    // no tag gating of their own. Typed rules below implement
    // the "Reflecting content attributes in IDL attributes"
    // algorithms (section 2.6.1): string (missing -> ""), boolean
    // (presence), URL (resolve, missing/failure -> ""), long
    // (int32 range, default, -1 for non-negative without
    // default), unsigned long (minimum, positive, clamped
    // range, default), double (positive, default), and the
    // limited-to-known-values enumerated branch (ASCII
    // case-insensitive match, canonical keyword, missing and
    // invalid defaults). CEReactions are not modelled; the
    // attribute write is the observable half.
    private static IntPtr ReflectStringGet(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, target.Node.GetAttribute(attribute) ?? "");
    }

    private static bool ReflectStringSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, ToManagedString(ctx, value)));
    }

    private static IntPtr ReflectBoolGet(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is null ? JSValueMakeUndefined(ctx) : JSValueMakeBoolean(ctx, target.Node.GetAttribute(attribute) is not null);
    }

    private static bool ReflectBoolSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueToBoolean(ctx, value)) target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, "");
            else target.Bindings.DocOf(target).RemoveAttribute(target.Node, attribute);
        });
    }

    private static string? ReflectResolveUrl(Target target, string? raw)
    {
        if (raw is null) return null;
        if (target.Bindings.BaseUrlString(target) is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, raw, out var resolved))
            return resolved.AbsoluteUri;
        return raw;
    }

    private static IntPtr ReflectUrlGet(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, ReflectResolveUrl(target, target.Node.GetAttribute(attribute)) ?? "");
    }

    private static bool ReflectUrlSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, attribute, value, out exception);

    private static string? ReflectEnumMatch(string? raw, string[] keywords, string? missingDefault, string? invalidDefault)
    {
        if (raw is null) return missingDefault;
        foreach (var keyword in keywords)
            if (string.Equals(raw, keyword, StringComparison.OrdinalIgnoreCase)) return keyword;
        return invalidDefault;
    }

    private static IntPtr ReflectEnumGet(IntPtr ctx, IntPtr obj, string attribute, string[] keywords, string? missingDefault, string? invalidDefault, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, ReflectEnumMatch(target.Node.GetAttribute(attribute), keywords, missingDefault, invalidDefault) ?? "");
    }

    private static IntPtr ReflectNullableEnumGet(IntPtr ctx, IntPtr obj, string attribute, string[] keywords, string? missingDefault, string? invalidDefault, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var match = ReflectEnumMatch(target.Node.GetAttribute(attribute), keywords, missingDefault, invalidDefault);
        return match is null ? JSValueMakeNull(ctx) : MakeString(ctx, match);
    }

    private static bool ReflectNullableEnumSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, attribute);
            else
                target.Bindings.DocOf(target).SetAttribute(target.Node, attribute, ToManagedString(ctx, value));
        });
    }

    private static long? ReflectParseLong(string? raw, bool nonNegative)
    {
        if (raw is null) return null;
        var text = raw.Trim();
        if (nonNegative)
        {
            if (text.StartsWith('-') || text.StartsWith('+')) return null;
            if (!long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return null;
            return parsed is >= -2147483648 and <= 2147483647 ? parsed : null;
        }
        if (!long.TryParse(text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var signed)) return null;
        return signed is >= -2147483648 and <= 2147483647 ? signed : null;
    }

    private static IntPtr ReflectLongGet(IntPtr ctx, IntPtr obj, string attribute, long? defaultValue, bool nonNegative, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var parsed = ReflectParseLong(target.Node.GetAttribute(attribute), nonNegative);
        if (parsed.HasValue) return JSValueMakeNumber(ctx, parsed.Value);
        if (defaultValue.HasValue) return JSValueMakeNumber(ctx, defaultValue.Value);
        return JSValueMakeNumber(ctx, nonNegative ? -1 : 0);
    }

    private static bool ReflectLongSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, bool nonNegative, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var number = (long)JSValueToNumber(ctx, value, out _);
        if (nonNegative && number < 0)
        {
            exception = MakeNamedErrorStatic(ctx, "IndexSizeError", "The value is negative.");
            return false;
        }
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, attribute,
            number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static long? ReflectParseULong(string? raw)
    {
        if (raw is null) return null;
        var text = raw.Trim();
        if (text.StartsWith('-') || text.StartsWith('+')) return null;
        if (!long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed)) return null;
        return parsed is >= 0 and <= 2147483647 ? parsed : null;
    }

    private static IntPtr ReflectULongGet(IntPtr ctx, IntPtr obj, string attribute, long? defaultValue, bool positive, long rangeMin, long rangeMax, bool clamped, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        long minimum = clamped ? rangeMin : positive ? 1 : 0;
        long maximum = clamped ? rangeMax : 2147483647;
        var parsed = ReflectParseULong(target.Node.GetAttribute(attribute));
        if (parsed.HasValue && parsed.Value >= minimum && parsed.Value <= maximum) return JSValueMakeNumber(ctx, parsed.Value);
        if (parsed.HasValue && clamped) return JSValueMakeNumber(ctx, parsed.Value < minimum ? minimum : maximum);
        if (defaultValue.HasValue) return JSValueMakeNumber(ctx, defaultValue.Value);
        return JSValueMakeNumber(ctx, minimum);
    }

    private static bool ReflectULongSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, long? defaultValue, bool positive, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var number = (long)JSValueToNumber(ctx, value, out _);
        if (positive && number == 0)
        {
            exception = MakeNamedErrorStatic(ctx, "IndexSizeError", "The value is zero.");
            return false;
        }
        long minimum = positive ? 1 : 0;
        long newValue = defaultValue ?? minimum;
        if (number >= minimum && number <= 2147483647) newValue = number;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, attribute,
            newValue.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static double? ReflectParseDouble(string? raw)
    {
        if (raw is null) return null;
        return double.TryParse(raw.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && !double.IsNaN(parsed) ? parsed : null;
    }

    private static IntPtr ReflectDoubleGet(IntPtr ctx, IntPtr obj, string attribute, double? defaultValue, bool positive, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var parsed = ReflectParseDouble(target.Node.GetAttribute(attribute));
        if (parsed.HasValue && parsed.Value > 0) return JSValueMakeNumber(ctx, parsed.Value);
        if (parsed.HasValue && !positive) return JSValueMakeNumber(ctx, parsed.Value);
        if (defaultValue.HasValue) return JSValueMakeNumber(ctx, defaultValue.Value);
        return JSValueMakeNumber(ctx, 0);
    }

    private static bool ReflectDoubleSet(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, bool positive, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var number = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(number) || double.IsInfinity(number))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "The value is not a finite floating-point number.");
            return false;
        }
        if (positive && number <= 0) return true;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, attribute,
            number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    // ---- IDL reflection sweep (surface 4): custom

    // prose-defined reflections. Each follows its section's
    // getter/setter steps against the state NCT models (content
    // attributes, the element tree, control state); state NCT
    // does not model is recorded in the section 288 ledger entry as a named
    // gap rather than built here.

    private static bool TranslateEnabled(BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
        {
            var raw = current.GetAttribute("translate");
            if (raw is null) continue;
            if (string.Equals(raw, "yes", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(raw, "no", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    private static IntPtr GetTranslate(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is null ? JSValueMakeUndefined(ctx) : JSValueMakeBoolean(ctx, TranslateEnabled(target.Node));
    }

    private static bool SetTranslate(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var on = JSValueToBoolean(ctx, value);
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "translate", on ? "yes" : "no"));
    }

    private static bool IsDraggableByDefault(BrowserDocument.Node node)
    {
        var name = node.Name;
        if (string.Equals(name, "img", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "object", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(name, "a", StringComparison.OrdinalIgnoreCase)) return node.GetAttribute("href") is not null;
        return false;
    }

    private static IntPtr GetDraggable(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("draggable");
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, true);
        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, IsDraggableByDefault(target.Node));
    }

    private static bool SetDraggable(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var on = JSValueToBoolean(ctx, value);
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "draggable", on ? "true" : "false"));
    }

    private static IntPtr GetSpellcheck(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // The per-element default behavior is UA-defined (user
        // preferences NCT does not model): NCT treats every
        // element as true-by-default, which matches the
        // observable getter for the missing/invalid states.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("spellcheck");
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, true);
        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, true);
    }

    private static bool SetSpellcheck(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var on = JSValueToBoolean(ctx, value);
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "spellcheck", on ? "true" : "false"));
    }

    private static IntPtr GetContentEditable(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("contenteditable");
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || (raw is not null && raw.Length == 0))
            return MakeString(ctx, "true");
        if (string.Equals(raw, "plaintext-only", StringComparison.OrdinalIgnoreCase))
            return MakeString(ctx, "plaintext-only");
        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
            return MakeString(ctx, "false");
        return MakeString(ctx, "inherit");
    }

    private static bool SetContentEditable(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var text = ToManagedString(ctx, value);
        if (string.Equals(text, "inherit", StringComparison.OrdinalIgnoreCase))
            return Guard(ctx, ref exception, () => target.Bindings.document.RemoveAttribute(target.Node, "contenteditable"));
        string canonical;
        if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) canonical = "true";
        else if (string.Equals(text, "plaintext-only", StringComparison.OrdinalIgnoreCase)) canonical = "plaintext-only";
        else if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) canonical = "false";
        else
        {
            exception = MakeNamedErrorStatic(ctx, "SyntaxError", "The contentEditable value is not a valid keyword.");
            return false;
        }
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "contenteditable", canonical));
    }

    private static bool IsNativelyFocusable(BrowserDocument.Node node)
    {
        var name = node.Name;
        if (name is null) return false;
        if (string.Equals(name, "a", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "area", StringComparison.OrdinalIgnoreCase))
            return node.GetAttribute("href") is not null;
        if (string.Equals(name, "input", StringComparison.OrdinalIgnoreCase))
            return !string.Equals(node.GetAttribute("type"), "hidden", StringComparison.OrdinalIgnoreCase)
                && node.GetAttribute("disabled") is null;
        return string.Equals(name, "select", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "textarea", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "button", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "iframe", StringComparison.OrdinalIgnoreCase);
    }

    private static IntPtr GetTabIndex(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // The tabindex value (parsed content attribute) when
        // present and valid, else the focusable default. NCT
        // has no shadow-DOM or delegated-focus model; the
        // static tag test above is the state that exists.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var parsed = ReflectParseLong(target.Node.GetAttribute("tabindex"), false);
        if (parsed.HasValue) return JSValueMakeNumber(ctx, parsed.Value);
        return JSValueMakeNumber(ctx, IsNativelyFocusable(target.Node) ? 0 : -1);
    }

    private static bool SetTabIndex(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectLongSet(ctx, obj, "tabindex", value, false, out exception);

    private static string OwnAutocapitalizationHint(BrowserDocument.Node node)
    {
        var raw = node.GetAttribute("autocapitalize");
        if (raw is null || raw.Length == 0) return "";
        foreach (var keyword in AutocapitalizeKeywords)
            if (string.Equals(raw, keyword, StringComparison.OrdinalIgnoreCase)) return keyword;
        return "sentences";
    }

    private static bool IsAutocapitalizeInheriting(BrowserDocument.Node node) =>
        node.Name is "button" or "fieldset" or "input" or "output" or "select" or "textarea";

    private static IntPtr GetAutocapitalize(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // No form-owner model: inheriting elements without an
        // own hint fall through to the default, recorded as a
        // named gap in the section 288 ledger entry.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var own = OwnAutocapitalizationHint(target.Node);
        if (own.Length > 0) return MakeString(ctx, own is "off" ? "none" : own is "on" ? "sentences" : own);
        return MakeString(ctx, "");
    }

    private static bool SetAutocapitalize(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "autocapitalize", value, out exception);

    private static IntPtr GetWritingSuggestions(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("writingsuggestions");
        if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, "false");
        if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, "true");
        for (var current = target.Node.Parent; current is not null; current = current.Parent)
        {
            var parentRaw = current.GetAttribute("writingsuggestions");
            if (string.Equals(parentRaw, "false", StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, "false");
        }
        return MakeString(ctx, "true");
    }

    private static bool SetWritingSuggestions(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "writingsuggestions", value, out exception);

    private static IntPtr GetAutocorrect(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // No form-owner model: inheriting url/email/password
        // inputs still resolve through the same steps against
        // the state that exists (own attribute only).
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("autocorrect");
        if (string.Equals(raw, "on", StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, true);
        if (string.Equals(raw, "off", StringComparison.OrdinalIgnoreCase)) return JSValueMakeBoolean(ctx, false);
        var name = target.Node.Name;
        if (IsAutocapitalizeInheriting(target.Node))
        {
            if (string.Equals(name, "input", StringComparison.OrdinalIgnoreCase))
            {
                var type = target.Node.GetAttribute("type");
                if (string.Equals(type, "url", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(type, "email", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(type, "password", StringComparison.OrdinalIgnoreCase))
                    return JSValueMakeBoolean(ctx, false);
            }
            return JSValueMakeBoolean(ctx, true);
        }
        return JSValueMakeBoolean(ctx, true);
    }

    private static bool SetAutocorrect(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var on = JSValueToBoolean(ctx, value);
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "autocorrect", on ? "on" : "off"));
    }

    private static bool IsSubmitButton(BrowserDocument.Node node)
    {
        var raw = node.GetAttribute("type");
        if (raw is null) return true;
        if (string.Equals(raw, "submit", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(raw, "button", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(raw, "reset", StringComparison.OrdinalIgnoreCase)) return false;
        // Any other value (including the "auto" keyword) maps to
        // the Auto state; the Auto state is a submit button only
        // when BOTH command and commandfor are absent and the
        // parent is not a select element.
        if (node.GetAttribute("command") is not null || node.GetAttribute("commandfor") is not null) return false;
        if (node.Parent is not null && string.Equals(node.Parent.Name, "select", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static IntPtr GetButtonType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (IsSubmitButton(target.Node)) return MakeString(ctx, "submit");
        var raw = target.Node.GetAttribute("type");
        if (string.Equals(raw, "auto", StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, "button");
        if (string.Equals(raw, "button", StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, "button");
        if (string.Equals(raw, "reset", StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, "reset");
        return MakeString(ctx, "button");
    }

    private static bool SetButtonType(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "type", value, out exception);

    private static IntPtr GetButtonCommand(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("command");
        if (raw is null) return MakeString(ctx, "");
        foreach (var keyword in ButtonCommandKeywords)
            if (string.Equals(raw, keyword, StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, keyword);
        if (raw.StartsWith("--")) return MakeString(ctx, raw);
        return MakeString(ctx, "");
    }

    private static bool SetButtonCommand(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "command", value, out exception);

    private static IntPtr GetInputTypeReflect(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("type");
        if (raw is not null)
            foreach (var keyword in InputTypeKeywords)
                if (string.Equals(raw, keyword, StringComparison.OrdinalIgnoreCase)) return MakeString(ctx, keyword);
        return MakeString(ctx, "text");
    }

    private static bool SetInputTypeReflect(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "type", value, out exception);

    private static IntPtr GetAutocomplete(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // The IDL-exposed autofill value needs the autofill
        // processing model (hint sets, scopes, form owners)
        // NCT does not model: against the state that exists
        // the content attribute reads back verbatim and a
        // missing attribute exposes "on" (the no-form-owner
        // default). Recorded as a named gap in
        // the section 288 ledger entry.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Node.GetAttribute("autocomplete") ?? "on");
    }

    private static bool SetAutocomplete(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "autocomplete", value, out exception);

    private static IntPtr GetSubmitUrl(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        // form.action and formAction: the getter returns the
        // document URL when the attribute is missing or empty,
        // resolves otherwise, and falls back to the raw value
        // when resolution fails.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute(attribute);
        if (string.IsNullOrEmpty(raw))
            return MakeString(ctx, target.Bindings.navigation?.CurrentUrl ?? "about:blank");
        return MakeString(ctx, ReflectResolveUrl(target, raw) ?? raw);
    }

    private static bool SetSubmitUrl(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, attribute, value, out exception);

    private static IntPtr GetFormAction(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
        => GetSubmitUrl(ctx, obj, "formaction", out exception);

    private static bool SetFormAction(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => SetSubmitUrl(ctx, obj, "formaction", value, out exception);

    private static IntPtr GetAction(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
        => GetSubmitUrl(ctx, obj, "action", out exception);

    private static bool SetAction(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => SetSubmitUrl(ctx, obj, "action", value, out exception);

    private static IntPtr GetImageDimension(IntPtr ctx, IntPtr obj, string attribute, bool isInput, out IntPtr exception)
    {
        // img height/width and input type=image height/width:
        // the rendered dimensions when rendered, else the
        // content attributes defaulting to the natural size.
        // NCT has no rendering or natural-size model for these
        // paths, so the getter reads the content attribute
        // (missing/invalid -> 0); rendered-vs-natural is a
        // named gap in the section 288 ledger entry.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (isInput && !string.Equals(target.Node.GetAttribute("type"), "image", StringComparison.OrdinalIgnoreCase))
            return JSValueMakeNumber(ctx, 0);
        return ReflectULongGet(ctx, obj, attribute, null, false, 0, 0, false, out exception);
    }

    private static IntPtr GetImageWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
        => GetImageDimension(ctx, obj, "width", false, out exception);

    private static IntPtr GetImageHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
        => GetImageDimension(ctx, obj, "height", false, out exception);

    private static bool SetImageWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectULongSet(ctx, obj, "width", value, null, false, out exception);

    private static bool SetImageHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectULongSet(ctx, obj, "height", value, null, false, out exception);

    private static IntPtr GetInputDimension(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!string.Equals(target.Node.GetAttribute("type"), "image", StringComparison.OrdinalIgnoreCase))
            return JSValueMakeNumber(ctx, 0);
        var attribute = ToManagedString(ctx, propertyName);
        return ReflectULongGet(ctx, obj, attribute, null, false, 0, 0, false, out exception);
    }

    private static bool SetInputDimension(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectULongSet(ctx, obj, ToManagedString(ctx, propertyName), value, null, false, out exception);

    private static IntPtr GetMarqueeLoop(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var parsed = ReflectParseLong(target.Node.GetAttribute("loop"), false);
        if (parsed.HasValue && parsed.Value >= 1) return JSValueMakeNumber(ctx, parsed.Value);
        return JSValueMakeNumber(ctx, -1);
    }

    private static bool SetMarqueeLoop(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var number = (long)JSValueToNumber(ctx, value, out _);
        if (number != -1 && number <= 0) return true;
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "loop",
            number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static IntPtr GetOptionLabel(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Node.GetAttribute("label") ?? TextContentOf(target.Bindings.DocOf(target), target.Node));
    }

    private static bool SetOptionLabel(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => ReflectStringSet(ctx, obj, "label", value, out exception);

    private static IntPtr GetElementReflection(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        // commandForElement / popoverTargetElement: the
        // element-reference reflection. The explicitly-set
        // element lives in a per-bindings weak map; otherwise
        // the content attribute resolves by id in the same
        // tree. NCT has no shadow DOM, so same-root is the
        // same document.
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var key = target.Node.Id + "\n" + attribute;
        if (target.Bindings.reflectedElements.TryGetValue(key, out var weak)
            && weak.TryGetTarget(out var explicitElement)
            && explicitElement is not null)
        {
            if (target.Bindings.document.Descendants(target.Bindings.document.DocumentNode).Any(n => n.Id == explicitElement.Id))
                return target.Bindings.WrapElement(explicitElement);
            return JSValueMakeNull(ctx);
        }
        var raw = target.Node.GetAttribute(attribute);
        if (string.IsNullOrEmpty(raw)) return JSValueMakeNull(ctx);
        var match = target.Bindings.document.Descendants(target.Bindings.document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == raw);
        return match is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(match);
    }

    private static bool SetElementReflection(IntPtr ctx, IntPtr obj, string attribute, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!JSValueIsNull(ctx, value) && !JSValueIsUndefined(ctx, value) && SafeTargetOf(value) is null)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "The value is not an element.");
            return false;
        }
        return Guard(ctx, ref exception, () =>
        {
            var key = target.Node.Id + "\n" + attribute;
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
            {
                target.Bindings.reflectedElements.Remove(key);
                target.Bindings.document.RemoveAttribute(target.Node, attribute);
                return;
            }
            var elementTarget = SafeTargetOf(value)!;
            target.Bindings.reflectedElements[key] =
                new WeakReference<BrowserDocument.Node>(elementTarget.Node);
            target.Bindings.document.SetAttribute(target.Node, attribute, "");
        });
    }

    private static IntPtr GetCommandForElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
        => GetElementReflection(ctx, obj, "commandfor", out exception);

    private static bool SetCommandForElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => SetElementReflection(ctx, obj, "commandfor", value, out exception);

    private static IntPtr GetPopoverTargetElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
        => GetElementReflection(ctx, obj, "popovertarget", out exception);

    private static bool SetPopoverTargetElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
        => SetElementReflection(ctx, obj, "popovertarget", value, out exception);

    private static IntPtr GetChecked(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // S2 correction: checked is HTMLInputElement's member
        // only (the pre-S2 gate served it on every form control).
        if (target is null || !IsInputElement(target.Node)) return JSValueMakeUndefined(ctx);
        // The host's control state is the live checked state; without a
        // bridge, the checked attribute is all there is.
        var value = target.Bindings.controls?.GetControlChecked(target.Bindings.ControlKeyOf(target)) ?? target.Node.GetAttribute("checked") is not null;
        return JSValueMakeBoolean(ctx, value);
    }

    // ---- text selection facets ----

    private static IntPtr GetSelectionDirection(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormControl(target.Node)) return MakeString(ctx, "none");
        if (target.Bindings.controls?.GetSelection(target.Bindings.ControlKeyOf(target)) is not { } selection) return MakeString(ctx, "none");
        string direction = selection.Anchor == selection.Caret ? "none" : selection.Caret > selection.Anchor ? "forward" : "backward";
        return MakeString(ctx, direction);
    }

    private static IntPtr GetSelectionStart(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls?.GetSelection(target.Bindings.ControlKeyOf(target)) is { } selection)
            return JSValueMakeNumber(ctx, Math.Min(selection.Anchor, selection.Caret));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetSelectionEnd(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls?.GetSelection(target.Bindings.ControlKeyOf(target)) is { } selection)
            return JSValueMakeNumber(ctx, Math.Max(selection.Anchor, selection.Caret));
        return JSValueMakeUndefined(ctx);
    }

    private static bool SetSelectionStart(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls is { } bridge && bridge.GetSelection(target.Bindings.ControlKeyOf(target)) is { } selection)
        {
            int start = (int)JSValueToNumber(ctx, value, out _);
            int end = Math.Max(selection.Anchor, selection.Caret);
            bridge.SetSelection(target.Bindings.ControlKeyOf(target), start, Math.Max(start, end));
            return true;
        }
        return false;
    }

    private static bool SetSelectionEnd(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls is { } bridge && bridge.GetSelection(target.Bindings.ControlKeyOf(target)) is { } selection)
        {
            int end = (int)JSValueToNumber(ctx, value, out _);
            int start = Math.Min(selection.Anchor, selection.Caret);
            bridge.SetSelection(target.Bindings.ControlKeyOf(target), Math.Min(start, end), end);
            return true;
        }
        return false;
    }

    private static IntPtr CallSetSelectionRange(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target?.Bindings.controls is { } bridge && count >= 2)
        {
            var args = new IntPtr[3];
            Marshal.Copy(arguments, args, 0, (int)Math.Min(count, 3u));
            int start = (int)JSValueToNumber(ctx, args[0], out _);
            int end = (int)JSValueToNumber(ctx, args[1], out _);
            // The optional direction: "backward" anchors at the end
            // and leaves the caret at the start.
            if (count >= 3 && ToManagedString(ctx, args[2]) == "backward") bridge.SetSelection(target.Bindings.ControlKeyOf(target), end, start);
            else bridge.SetSelection(target.Bindings.ControlKeyOf(target), start, end);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSubmitFormElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint argumentCount, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && string.Equals(target.Node.Name, "form", StringComparison.OrdinalIgnoreCase))
        {
            // A child form has no navigation of its own (checklist
            // flag F8): submitting must neither navigate the parent
            // (the only navigation bridge in the pilot) nor vanish
            // silently, so it is diagnosed and dropped.
            if (target.Scope is not null)
            {
                target.Bindings.browsingContexts.Diagnose("iframe form submission is outside the pilot (dropped).");
                return JSValueMakeUndefined(ctx);
            }
            target.Bindings.controls?.SubmitForm(target.Bindings.ControlKeyOf(target));
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSelect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target?.Bindings.controls is { } bridge && bridge.GetSelection(target.Bindings.ControlKeyOf(target)) is not null)
            bridge.SetSelection(target.Bindings.ControlKeyOf(target), 0, int.MaxValue);
        return JSValueMakeUndefined(ctx);
    }

    // ---- constraint validation facets ----

    // S5: the validity population widens to the S2 accessor set
    // (the interfaces the validity trio homes on) plus form --
    // checkValidity / reportValidity now serve fieldset and
    // output receivers through the bridge instead of reading the
    // benign default their prototype presence used to mask.
    private static bool IsValidityTarget(BrowserDocument.Node node) =>
        IsValidityAccessorTarget(node) || (node.Kind == BrowserNodeKind.Element && node.Name.Equals("form", StringComparison.OrdinalIgnoreCase));

    private static IntPtr GetValidity(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsValidityAccessorTarget(target.Node)) return JSValueMakeUndefined(ctx);
        var record = target.Bindings.controls?.GetValidity(target.Bindings.ControlKeyOf(target));
        // The form controls keep the pre-S2 answer when the
        // bridge holds no record (undefined). fieldset and
        // output -- the pair this step's correction adds to the
        // set -- have no per-node bridge record by construction,
        // so they synthesize the all-clear state: every flag
        // false, valid true. A fieldset whose descendants are
        // invalid still reads all-clear here; aggregating
        // descendant validity is bridge work this step does not
        // claim (recorded in the ledger).
        if (record is null && IsFormControl(target.Node)) return JSValueMakeUndefined(ctx);
        var result = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        void SetFlag(string flagName, bool flagValue)
        {
            var jsName = JSStringCreateWithUTF8CString(flagName);
            JSObjectSetProperty(ctx, result, jsName, JSValueMakeBoolean(ctx, flagValue), 0, out _);
            JSStringRelease(jsName);
        }
        SetFlag("valueMissing", record?.ValueMissing ?? false);
        SetFlag("typeMismatch", record?.TypeMismatch ?? false);
        SetFlag("patternMismatch", record?.PatternMismatch ?? false);
        SetFlag("tooLong", record?.TooLong ?? false);
        SetFlag("tooShort", record?.TooShort ?? false);
        SetFlag("rangeUnderflow", record?.RangeUnderflow ?? false);
        SetFlag("rangeOverflow", record?.RangeOverflow ?? false);
        SetFlag("stepMismatch", record?.StepMismatch ?? false);
        SetFlag("customError", record?.CustomError ?? false);
        SetFlag("valid", record?.Valid ?? true);
        return result;
    }

    private static IntPtr GetValidationMessage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsValidityAccessorTarget(target.Node)) return MakeString(ctx, "");
        return MakeString(ctx, target.Bindings.controls?.GetValidationMessage(target.Bindings.ControlKeyOf(target)) ?? "");
    }

    private static IntPtr CallCheckValidity(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsValidityTarget(target.Node)) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, target.Bindings.controls?.CheckValidity(target.Bindings.ControlKeyOf(target)) ?? true);
    }

    private static IntPtr CallReportValidity(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsValidityTarget(target.Node)) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, target.Bindings.controls?.ReportValidity(target.Bindings.ControlKeyOf(target)) ?? true);
    }

    private static IntPtr CallSetCustomValidity(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        // S5: setCustomValidity's gate widens with its home --
        // the accessor population (fieldset and output included).
        if (target is not null && IsValidityAccessorTarget(target.Node) && target.Bindings.controls is { } bridge && count >= 1)
        {
            var args = new IntPtr[1];
            Marshal.Copy(arguments, args, 0, 1);
            bridge.SetCustomValidity(target.Bindings.ControlKeyOf(target), ToManagedString(ctx, args[0]) ?? "");
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRequestSubmit(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && target.Node.Kind == BrowserNodeKind.Element && target.Node.Name.Equals("form", StringComparison.OrdinalIgnoreCase))
        {
            // Same refusal as submit: no child navigation exists.
            if (target.Scope is not null)
            {
                target.Bindings.browsingContexts.Diagnose("iframe form submission is outside the pilot (dropped).");
                return JSValueMakeUndefined(ctx);
            }
            target.Bindings.controls?.RequestSubmit(target.Bindings.ControlKeyOf(target));
        }
        return JSValueMakeUndefined(ctx);
    }

    // ---- details and dialog: the open attribute as an IDL

    private static bool IsDetailsOrDialog(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name
        && (name.Equals("details", StringComparison.OrdinalIgnoreCase) || name.Equals("dialog", StringComparison.OrdinalIgnoreCase));

    private static bool IsDialog(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("dialog", StringComparison.OrdinalIgnoreCase);

    private static IntPtr GetOpen(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsDetailsOrDialog(target.Node)) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, target.Node.GetAttribute("open") is not null);
    }

    private static bool SetOpen(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsDetailsOrDialog(target.Node)) return false;
        var on = JSValueToBoolean(ctx, value);
        return Guard(ctx, ref exception, () =>
        {
            if (on) target.Bindings.DocOf(target).SetAttribute(target.Node, "open", "");
            else target.Bindings.DocOf(target).RemoveAttribute(target.Node, "open");
        });
    }

    // The hidden IDL reflection (geometry-residuals tranche,
    // 2026-12-06): a boolean reflection on every element --
    // the getter is the attribute's presence, the setter adds
    // or removes it. Kevlar's templates drive whole subtrees
    // through it (Polymer's hidden bindings set the
    // PROPERTY), and the app stylesheet hides [hidden] with
    // display: none !important; without the reflection the
    // assignment landed as an expando, the attribute never
    // existed, the selector never matched, and the elements
    // the app meant to hide -- the mini-guide ally span, the
    // rich grid's empty title container, the feed nudge's
    // empty button container -- took layout space instead.
    // IDL reflection sweep (surface 4): the hidden IDL
    // attribute is (boolean or unrestricted double or
    // DOMString)? -- "until-found" reads back as the string,
    // any other present value reads true, absent reads false.
    // Setting follows the union conversion: null/undefined,
    // false, "", 0 and NaN remove; a string "until-found"
    // (ASCII case-insensitive) sets "until-found"; anything
    // else sets the empty string. This replaces the boolean
    // presence version, which lost the until-found state.
    private static IntPtr GetHidden(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || target.Node.Kind != BrowserNodeKind.Element) return JSValueMakeUndefined(ctx);
        var raw = target.Node.GetAttribute("hidden");
        if (raw is null) return JSValueMakeBoolean(ctx, false);
        if (string.Equals(raw, "until-found", StringComparison.OrdinalIgnoreCase))
            return MakeString(ctx, "until-found");
        return JSValueMakeBoolean(ctx, true);
    }

    private static bool SetHidden(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || target.Node.Kind != BrowserNodeKind.Element) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
            {
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, "hidden");
                return;
            }
            if (JSValueIsBoolean(ctx, value))
            {
                if (JSValueToBoolean(ctx, value)) target.Bindings.DocOf(target).SetAttribute(target.Node, "hidden", "");
                else target.Bindings.DocOf(target).RemoveAttribute(target.Node, "hidden");
                return;
            }
            if (JSValueIsNumber(ctx, value))
            {
                var number = JSValueToNumber(ctx, value, out _);
                if (number == 0 || double.IsNaN(number)) target.Bindings.DocOf(target).RemoveAttribute(target.Node, "hidden");
                else target.Bindings.DocOf(target).SetAttribute(target.Node, "hidden", "");
                return;
            }
            var text = ToManagedString(ctx, value);
            if (string.Equals(text, "until-found", StringComparison.OrdinalIgnoreCase))
                target.Bindings.DocOf(target).SetAttribute(target.Node, "hidden", "until-found");
            else if (text.Length == 0)
                target.Bindings.DocOf(target).RemoveAttribute(target.Node, "hidden");
            else
                target.Bindings.DocOf(target).SetAttribute(target.Node, "hidden", "");
        });
    }

    private static IntPtr GetReturnValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsDialog(target.Node)) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Bindings.dialogReturnValues.TryGetValue(target.Bindings.ControlKeyOf(target), out var value) ? value : "");
    }

    private static bool SetReturnValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsDialog(target.Node)) return false;
        var text = ToManagedString(ctx, value);
        return Guard(ctx, ref exception, () => target.Bindings.dialogReturnValues[target.Bindings.ControlKeyOf(target)] = text);
    }

    private static IntPtr CallDialogShow(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsDialog(target.Node) && target.Node.GetAttribute("open") is null)
            target.Bindings.DocOf(target).SetAttribute(target.Node, "open", "");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallDialogShowModal(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        // Modality is NOT implemented in this slice: showModal
        // renders the dialog open, exactly like show() — no top
        // layer, no inert background, no backdrop, no Esc cancel.
        // The gap is recorded in the architecture doc.
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsDialog(target.Node) && target.Node.GetAttribute("open") is null)
            target.Bindings.DocOf(target).SetAttribute(target.Node, "open", "");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallDialogClose(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsDialog(target.Node) && target.Node.GetAttribute("open") is not null)
        {
            if (count >= 1) target.Bindings.dialogReturnValues[target.Bindings.ControlKeyOf(target)] = ToManagedString(ctx, ReadArg(arguments, 0));
            target.Bindings.DocOf(target).RemoveAttribute(target.Node, "open");
            target.Bindings.DispatchEvent(target.Node, "close");
        }
        return JSValueMakeUndefined(ctx);
    }

    // ---- getSelection: a deliberately small, read-mostly surface

    private IntPtr MakeSelectionObject()
    {
        var handle = GCHandle.Alloc(new BindingsHolder(this));
        return JSObjectMake(context, selectionClass, GCHandle.ToIntPtr(handle));
    }

    private static IntPtr CallDocumentGetSelection(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        return target is null ? JSValueMakeNull(ctx) : target.Bindings.MakeSelectionObject();
    }

    private static DomBindings? SelectionBindingsOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as BindingsHolder)?.Bindings;
    }

    private static IntPtr GetSelectionAnchorNode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = SelectionBindingsOf(obj);
        if (bindings?.controls?.GetPageSelection() is not { } selection) return JSValueMakeNull(ctx);
        var node = bindings.document.Descendants(bindings.document.DocumentNode).FirstOrDefault(n => n.Id == selection.AnchorNodeId);
        return node is null ? JSValueMakeNull(ctx) : bindings.WrapElement(node);
    }

    private static IntPtr GetSelectionFocusNode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = SelectionBindingsOf(obj);
        if (bindings?.controls?.GetPageSelection() is not { } selection) return JSValueMakeNull(ctx);
        var node = bindings.document.Descendants(bindings.document.DocumentNode).FirstOrDefault(n => n.Id == selection.FocusNodeId);
        return node is null ? JSValueMakeNull(ctx) : bindings.WrapElement(node);
    }

    private static IntPtr GetSelectionAnchorOffset(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, SelectionBindingsOf(obj)?.controls?.GetPageSelection()?.AnchorOffset ?? 0);
    }

    private static IntPtr GetSelectionFocusOffset(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, SelectionBindingsOf(obj)?.controls?.GetPageSelection()?.FocusOffset ?? 0);
    }

    private static IntPtr GetSelectionIsCollapsed(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, SelectionBindingsOf(obj)?.controls?.GetPageSelection()?.Collapsed ?? true);
    }

    private static IntPtr GetSelectionRangeCount(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, SelectionBindingsOf(obj)?.controls?.GetPageSelection() is null ? 0 : 1);
    }

    private static IntPtr GetSelectionType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var selection = SelectionBindingsOf(obj)?.controls?.GetPageSelection();
        return MakeString(ctx, selection is null ? "None" : selection.Collapsed ? "Caret" : "Range");
    }

    private static IntPtr CallSelectionToString(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, SelectionBindingsOf(thisObject)?.controls?.GetPageSelection()?.Text ?? "");
    }

    private static IntPtr CallSelectionRemoveAllRanges(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        SelectionBindingsOf(thisObject)?.controls?.ClearPageSelection();
        return JSValueMakeUndefined(ctx);
    }

    private static bool SetChecked(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsInputElement(target.Node)) return false;
        var on = JSValueToBoolean(ctx, value);
        if (target.Bindings.controls is { } bridge) bridge.SetControlChecked(target.Bindings.ControlKeyOf(target), on);
        else if (on) target.Bindings.DocOf(target).SetAttribute(target.Node, "checked", "");
        else target.Bindings.DocOf(target).RemoveAttribute(target.Node, "checked");
        return true;
    }

    private static bool IsSelect(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("select", StringComparison.OrdinalIgnoreCase);

    private static List<BrowserDocument.Node> OptionElements(DomBindings bindings, BrowserDocument.Node select)
    {
        var options = new List<BrowserDocument.Node>();
        foreach (var node in bindings.DocOfNode(select).Descendants(select))
            if (node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("option", StringComparison.OrdinalIgnoreCase))
                options.Add(node);
        return options;
    }

    private static IntPtr GetSelectedIndex(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsSelect(target.Node)) return JSValueMakeUndefined(ctx);
        if (target.Bindings.controls?.GetControlSelectedIndex(target.Bindings.ControlKeyOf(target)) is { } live) return JSValueMakeNumber(ctx, live);
        var options = OptionElements(target.Bindings, target.Node);
        int index = options.FindIndex(o => o.GetAttribute("selected") is not null);
        return JSValueMakeNumber(ctx, index >= 0 ? index : options.Count > 0 ? 0 : -1);
    }

    private static bool SetSelectedIndex(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsSelect(target.Node)) return false;
        var index = (int)JSValueToNumber(ctx, value, out _);
        if (target.Bindings.controls is { } bridge) bridge.SetControlSelectedIndex(target.Bindings.ControlKeyOf(target), index);
        else
        {
            var options = OptionElements(target.Bindings, target.Node);
            for (int i = 0; i < options.Count; i++)
            {
                if (i == index) target.Bindings.DocOf(target).SetAttribute(options[i], "selected", "");
                else target.Bindings.DocOf(target).RemoveAttribute(options[i], "selected");
            }
        }
        return true;
    }

    // ---- form.elements + form.reset (T2b) -------------------------------------
    // elements is the live HTMLFormControlsCollection (the
    // formControls collection kind); length mirrors its count.
    // reset() fires a cancelable non-bubbling reset event, then
    // restores every listed control to its parse-time default
    // through the same stores the setters use (the host bridge
    // when present, the attributes otherwise).
    private static IntPtr GetFormElements(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Bindings.MakeLiveCollection(target.Node, "formControls", "");
    }

    private static IntPtr GetFormLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormElement(target.Node)) return JSValueMakeUndefined(ctx);
        return JSValueMakeNumber(ctx, FormControlsOf(target.Bindings, target.Node).Count);
    }

    private static IntPtr CallFormReset(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsFormElement(target.Node)) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        var state = new EventState { Type = "reset", TargetNode = target.Node, Bindings = bindings, Bubbles = false, Cancelable = true };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(ctx, bindings.eventClass, GCHandle.ToIntPtr(handle));
        if (bindings.DispatchEventObject(state, eventObject, honorBubbles: true)) return JSValueMakeUndefined(ctx);
        foreach (var control in FormControlsOf(bindings, target.Node)) ResetControl(bindings, control);
        // T2c: owner-form reset fires formResetCallback on the
        // form's associated custom elements.
        bindings.FireFormReset(target.Node);
        return JSValueMakeUndefined(ctx);
    }

    private static void ResetControl(DomBindings bindings, BrowserDocument.Node node)
    {
        var document = bindings.DocOfNode(node);
        var key = bindings.ControlKeyOfNode(node);
        var tag = node.Name ?? "";
        if (tag.Equals("input", StringComparison.OrdinalIgnoreCase))
        {
            var type = node.GetAttribute("type") ?? "text";
            if (type.Equals("checkbox", StringComparison.OrdinalIgnoreCase) || type.Equals("radio", StringComparison.OrdinalIgnoreCase))
            {
                var on = node.GetAttribute("checked") is not null;
                if (bindings.controls is { } checkedBridge) checkedBridge.SetControlChecked(key, on);
                else if (on) document.SetAttribute(node, "checked", "");
                else document.RemoveAttribute(node, "checked");
            }
            else if (!type.Equals("file", StringComparison.OrdinalIgnoreCase))
            {
                var def = node.GetAttribute("value") ?? "";
                if (bindings.controls is { } valueBridge) valueBridge.SetControlValue(key, def);
                else document.SetAttribute(node, "value", def);
            }
        }
        else if (tag.Equals("textarea", StringComparison.OrdinalIgnoreCase))
        {
            var def = TextContentOf(document, node);
            if (bindings.controls is { } textBridge) textBridge.SetControlValue(key, def);
            else document.SetAttribute(node, "value", def);
        }
        else if (tag.Equals("select", StringComparison.OrdinalIgnoreCase))
        {
            var options = OptionElements(bindings, node);
            var index = options.FindIndex(o => o.GetAttribute("selected") is not null);
            if (index < 0) index = options.Count > 0 ? 0 : -1;
            if (bindings.controls is { } selectBridge) selectBridge.SetControlSelectedIndex(key, index);
            else for (int i = 0; i < options.Count; i++)
            {
                if (i == index) document.SetAttribute(options[i], "selected", "");
                else document.RemoveAttribute(options[i], "selected");
            }
        }
    }

    private static IntPtr GetOffsetWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var size = target?.Bindings.LayoutFor(target)?.GetOffsetSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Width) : 0);
    }

    private static IntPtr GetOffsetHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var size = target?.Bindings.LayoutFor(target)?.GetOffsetSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Height) : 0);
    }

    // clientWidth/clientHeight answer the padding-box size and
    // clientLeft/clientTop the border widths, all from the layout
    // bridge. These were simply absent before: kevlar's rich grid
    // gates its whole reflow on hostElement.clientWidth, so the
    // grid never populated shownItems and its contents never
    // stamped (the CSSStyleDeclaration defect below was the second
    // blocker on the same path).
    private static IntPtr GetClientWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // CSSOM View: the root element's client size is the
        // viewport's (below, section 280's note).
        if (target is not null && IsViewportRoot(target))
            return JSValueMakeNumber(ctx, Math.Round(target.Bindings.ViewportMetric("innerWidth")));
        var size = target?.Bindings.LayoutFor(target)?.GetClientSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Width) : 0);
    }

    // Section 280: CSSOM View gives the root element's
    // clientWidth/clientHeight as the VIEWPORT dimensions, not
    // the root box's own size -- the box is only as tall as its
    // content, so a short page read back a content height (41px
    // on a near-empty page) where Chrome reads the viewport
    // height. Tom's Hardware's integrity check reads exactly
    // this pair on documentElement. (Quirks mode, where the
    // body element answers instead, keeps the standing box
    // behaviour.) A detached document's root is unparented, so
    // it keeps the box answer -- 0 without layout, as in
    // Chrome.
    private static bool IsViewportRoot(Target target)
        => target.Scope is null
           && target.Node.Parent is { Kind: BrowserNodeKind.Document }
           && target.Bindings.DocOf(target).CompatMode != HtmlCompatMode.Quirks;

    private static IntPtr GetClientHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is not null && IsViewportRoot(target))
            return JSValueMakeNumber(ctx, Math.Round(target.Bindings.ViewportMetric("innerHeight")));
        var size = target?.Bindings.LayoutFor(target)?.GetClientSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Height) : 0);
    }

    private static IntPtr GetClientLeft(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var offset = target?.Bindings.LayoutFor(target)?.GetClientOffset(target.Node.Id);
        return JSValueMakeNumber(ctx, offset is { } o ? Math.Round(o.X) : 0);
    }

    private static IntPtr GetClientTop(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var offset = target?.Bindings.LayoutFor(target)?.GetClientOffset(target.Node.Id);
        return JSValueMakeNumber(ctx, offset is { } o ? Math.Round(o.Y) : 0);
    }

    // ---- the style object (a minimal CSSStyleDeclaration) ---------------

    // Properties are dynamic: any camelCase name maps to the kebab-case
    // declaration in the element's style attribute, so a script write is
    // an attribute write — the cascade sees it as the inline style and
    // the next layout applies it. cssText reads/writes the whole block.

    private IntPtr CreateStyleClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctStyle"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            hasProperty = Marshal.GetFunctionPointerForDelegate(styleHasProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(styleGetProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(styleSetProperty)
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr MakeStyleWrapper(BrowserDocument.Node node)
    {
        if (styleWrappers.TryGetValue(node.Id, out var cached)) return cached;
        var handle = GCHandle.Alloc(new Target(this, node));
        var obj = JSObjectMake(context, styleClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        styleWrappers[node.Id] = obj;
        styleWrapperHandles.Add(obj);
        return obj;
    }

    private static IntPtr GetStyle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is null ? JSValueMakeUndefined(ctx) : target.Bindings.MakeStyleWrapper(target.Node);
    }

    private static bool StyleHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName) => StyleWrapperTargetOf(obj) is not null;

    private static IntPtr StyleGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = StyleWrapperTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var name = FromName(propertyName);
        // The CSSStyleDeclaration method surface and structural members
        // resolve BEFORE the named declaration lookup below: that lookup
        // answers every name with a declaration value ("" when unset),
        // so setProperty and its siblings read as empty strings and any
        // caller invoking one throws (the kevlar renderer stamper calls
        // el.style.setProperty while stamping and aborted the stamp).
        switch (name)
        {
            case "cssText": return MakeString(ctx, target.Node.GetAttribute("style") ?? "");
            case "setProperty": return target.Bindings.GetStyleMethodFn("setProperty");
            case "getPropertyValue": return target.Bindings.GetStyleMethodFn("getPropertyValue");
            case "getPropertyPriority": return target.Bindings.GetStyleMethodFn("getPropertyPriority");
            case "removeProperty": return target.Bindings.GetStyleMethodFn("removeProperty");
            case "item": return target.Bindings.GetStyleMethodFn("item");
            case "length": return JSValueMakeNumber(ctx, ParseDeclarations(target.Node.GetAttribute("style")).Count);
            case "parentRule": return JSValueMakeNull(ctx);
        }
        if (IsCanonicalIndex(name, out var index))
        {
            var declarations = ParseDeclarations(target.Node.GetAttribute("style"));
            return index < (uint)declarations.Count ? MakeString(ctx, declarations[(int)index].Name) : IntPtr.Zero;
        }
        var kebab = CamelToKebab(name);
        foreach (var (declName, declValue) in ParseDeclarations(target.Node.GetAttribute("style")))
            if (declName == kebab) return MakeString(ctx, StripImportant(declValue));
        return MakeString(ctx, "");
    }

    private static bool StyleSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = StyleWrapperTargetOf(obj);
        if (target is null) return false;
        var name = FromName(propertyName);
        // Method names and structural members are not declarations:
        // declining keeps an assignment from writing a bogus
        // "set-property" declaration into the style attribute.
        if (name is "setProperty" or "getPropertyValue" or "getPropertyPriority" or "removeProperty" or "item" or "length" or "parentRule") return false;
        var text = ToManagedString(ctx, value);
        if (name == "cssText")
        {
            target.Bindings.DocOf(target).SetAttribute(target.Node, "style", text);
            return true;
        }
        var declarations = ParseDeclarations(target.Node.GetAttribute("style"));
        var kebab = CamelToKebab(name);
        declarations.RemoveAll(d => d.Name == kebab);
        if (text.Length > 0) declarations.Add((kebab, text));
        target.Bindings.DocOf(target).SetAttribute(target.Node, "style",
            string.Join("; ", declarations.Select(d => $"{d.Name}: {d.Value}")));
        return true;
    }

    // ---- CSSStyleDeclaration methods (host-backed) ----------------------

    private IntPtr GetStyleMethodFn(string method)
    {
        if (styleMethodFns.TryGetValue(method, out var cached)) return cached;
        var source = method switch
        {
            "setProperty" => "(function (name, value, priority) { return __nctStyleSetProperty(this, name, value, priority); })",
            "getPropertyValue" => "(function (name) { return __nctStyleGetPropertyValue(this, name); })",
            "getPropertyPriority" => "(function (name) { return __nctStyleGetPropertyPriority(this, name); })",
            "removeProperty" => "(function (name) { return __nctStyleRemoveProperty(this, name); })",
            "item" => "(function (index) { return __nctStyleItem(this, index); })",
            _ => null,
        };
        if (source is null) return JSValueMakeUndefined(context);
        var fn = EvaluateFunction(source);
        if (fn != IntPtr.Zero) JSValueProtect(context, fn);
        styleMethodFns[method] = fn;
        return fn;
    }

    private static (List<(string Name, string Value)> Declarations, int Index) StyleDeclarationOf(Target target, string name)
    {
        var declarations = ParseDeclarations(target.Node.GetAttribute("style"));
        var key = name.Trim().ToLowerInvariant();
        return (declarations, declarations.FindIndex(d => d.Name == key));
    }

    private static void WriteStyleDeclarations(Target target, List<(string Name, string Value)> declarations)
        => target.Bindings.DocOf(target).SetAttribute(target.Node, "style",
            string.Join("; ", declarations.Select(d => $"{d.Name}: {d.Value}")));

    private static string StripImportant(string value)
        => value.EndsWith("!important", StringComparison.OrdinalIgnoreCase)
            ? value[..^"!important".Length].TrimEnd() : value;

    private IntPtr CallStyleSetProperty(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 3) return JSValueMakeUndefined(ctx);
        var target = StyleWrapperTargetOf(args[0]);
        if (target is null) return JSValueMakeUndefined(ctx);
        var name = ToManagedString(ctx, args[1]).Trim().ToLowerInvariant();
        if (name.Length == 0) return JSValueMakeUndefined(ctx);
        var value = ToManagedString(ctx, args[2]).Trim();
        var priority = args.Length > 3 && !JSValueIsUndefined(ctx, args[3]) && !JSValueIsNull(ctx, args[3])
            ? ToManagedString(ctx, args[3]).Trim() : "";
        var (declarations, index) = StyleDeclarationOf(target, name);
        if (index >= 0) declarations.RemoveAt(index);
        if (value.Length > 0)
            declarations.Add((name, string.Equals(priority, "important", StringComparison.OrdinalIgnoreCase)
                ? value + " !important" : value));
        WriteStyleDeclarations(target, declarations);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CallStyleGetPropertyValue(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = StyleWrapperTargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var (declarations, index) = StyleDeclarationOf(target, ToManagedString(ctx, args[1]));
        return MakeString(ctx, index >= 0 ? StripImportant(declarations[index].Value) : "");
    }

    private IntPtr CallStyleGetPropertyPriority(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = StyleWrapperTargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var (declarations, index) = StyleDeclarationOf(target, ToManagedString(ctx, args[1]));
        return MakeString(ctx, index >= 0 && declarations[index].Value.EndsWith("!important", StringComparison.OrdinalIgnoreCase) ? "important" : "");
    }

    private IntPtr CallStyleRemoveProperty(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = StyleWrapperTargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var (declarations, index) = StyleDeclarationOf(target, ToManagedString(ctx, args[1]));
        if (index < 0) return MakeString(ctx, "");
        var old = StripImportant(declarations[index].Value);
        declarations.RemoveAt(index);
        WriteStyleDeclarations(target, declarations);
        return MakeString(ctx, old);
    }

    private IntPtr CallStyleItem(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = StyleWrapperTargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var declarations = ParseDeclarations(target.Node.GetAttribute("style"));
        var index = (int)JSValueToNumber(ctx, args[1], out _);
        return MakeString(ctx, index >= 0 && index < declarations.Count ? declarations[index].Name : "");
    }

    private static List<(string Name, string Value)> ParseDeclarations(string? style)
    {
        var result = new List<(string, string)>();
        if (style is null) return result;
        foreach (var part in style.Split(';'))
        {
            var colon = part.IndexOf(':');
            if (colon < 0) continue;
            var name = part[..colon].Trim().ToLowerInvariant();
            if (name.Length > 0) result.Add((name, part[(colon + 1)..].Trim()));
        }
        return result;
    }

    private static string CamelToKebab(string name)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var c in name)
        {
            if (char.IsUpper(c)) { builder.Append('-'); builder.Append(char.ToLowerInvariant(c)); }
            else builder.Append(c);
        }
        return builder.ToString();
    }

    private static string FromName(IntPtr jsString) => Utf8FromJsString(jsString);

    // ---- computed style and animations (Tier-3 rendering slice) -----

    private static AnimationTarget? AnimationTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (AnimationTarget?)GCHandle.FromIntPtr(priv).Target;
    }

    // The computed style is dynamic-only (no static table): property
    // names resolve through the getProperty callback. getPropertyValue
    // is the one exception in form: the callback returns a genuine JS
    // closure delegating to the __nctComputedGetPropertyValue host
    // global, because an API host-function object returned through
    // this callback is not callable in this JavaScriptCore build
    // (found at the Tier-3 integration gate, 2026-12-03).
    private IntPtr CreateComputedStyleClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctComputedStyle"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            hasProperty = Marshal.GetFunctionPointerForDelegate(computedStyleHasProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(computedStyleGetProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(computedStyleSetProperty)
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr CreateAnimationClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctAnimation"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            staticValues = BuildStaticValues(
            [
                ("playState", getAnimationPlayState, null, 2),
                ("currentTime", getAnimationCurrentTime, setAnimationCurrentTime, 0),
                ("startTime", getAnimationStartTime, null, 2),
                ("animationName", getAnimationName, null, 2),
                ("transitionProperty", getTransitionProperty, null, 2),
                ("id", getAnimationId, null, 2),
            ]),
            staticFunctions = BuildStaticFunctions(
            [
                ("pause", callAnimationPause, 0),
                ("play", callAnimationPlay, 0),
                ("cancel", callAnimationCancel, 0),
            ]),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr MakeComputedStyleWrapper(BrowserDocument.Node node)
    {
        var handle = GCHandle.Alloc(new Target(this, node));
        var obj = JSObjectMake(context, computedStyleClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        computedStyleObjects.Add(obj);
        styleWrapperHandles.Add(obj);
        return obj;
    }

    private IntPtr MakeAnimationWrapper(string animationId)
    {
        var handle = GCHandle.Alloc(new AnimationTarget(this, animationId));
        var obj = JSObjectMake(context, animationClass, GCHandle.ToIntPtr(handle));
        return obj;
    }

    private IntPtr CallGetComputedStyle(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 1) return JSValueMakeUndefined(ctx);
        var target = TargetOf(args[0]);
        if (target is null || target.Node.Kind != BrowserNodeKind.Element) return JSValueMakeUndefined(ctx);
        return target.Bindings.MakeComputedStyleWrapper(target.Node);
    }

    private static bool ComputedStyleHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName) => StyleWrapperTargetOf(obj) is not null;

    private static IntPtr ComputedStyleGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = StyleWrapperTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var name = FromName(propertyName);
        if (name == "getPropertyValue") return target.Bindings.GetComputedGetPropertyValueFn();
        // T1: computed length reads a number per CSSOM (the pin
        // guards typeof number); the count is the snapshot's own
        // cascaded declarations, so it agrees with value reads.
        if (name == "length") return JSValueMakeNumber(ctx, target.Bindings.animations?.GetComputedPropertyCount(target.Node.Id) ?? 0);
        // The remaining CSSStyleDeclaration method names must not fall
        // through to the computed-value lookup (they read as "" there --
        // the same defect class the inline style object had). A computed
        // declaration is read-only: setProperty is a no-op and
        // removeProperty/getPropertyPriority/item answer empty.
        if (name is "setProperty" or "removeProperty" or "getPropertyPriority" or "item")
            return target.Bindings.GetComputedStyleStubFn(name);
        var value = target.Bindings.animations?.GetComputedProperty(target.Node.Id, CamelToKebab(name));
        return MakeString(ctx, value ?? "");
    }

    private static bool ComputedStyleSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        // The computed style is read-only: writes are ignored.
        exception = IntPtr.Zero;
        return StyleWrapperTargetOf(obj) is not null;
    }

    private IntPtr GetComputedGetPropertyValueFn()
    {
        if (computedGetPropertyValueJsFn == IntPtr.Zero)
        {
            computedGetPropertyValueJsFn = EvaluateFunction("(function (name) { return __nctComputedGetPropertyValue(this, name); })");
            if (computedGetPropertyValueJsFn != IntPtr.Zero) JSValueProtect(context, computedGetPropertyValueJsFn);
        }
        return computedGetPropertyValueJsFn;
    }

    private IntPtr GetComputedStyleStubFn(string method)
    {
        if (computedStyleStubFns.TryGetValue(method, out var cached)) return cached;
        var fn = EvaluateFunction(method == "setProperty" ? "(function () { return undefined; })" : "(function () { return ''; })");
        if (fn != IntPtr.Zero) JSValueProtect(context, fn);
        computedStyleStubFns[method] = fn;
        return fn;
    }

    private IntPtr CallComputedGetPropertyValue(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = StyleWrapperTargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var name = CamelToKebab(ToManagedString(ctx, args[1]));
        var value = target.Bindings.animations?.GetComputedProperty(target.Node.Id, name);
        return MakeString(ctx, value ?? "");
    }

    private static IntPtr CallGetAnimations(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || target.Node.Kind != BrowserNodeKind.Element) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var subtree = count > 0 && ReadArg(arguments, 0) != IntPtr.Zero && JSValueIsObject(ctx, ReadArg(arguments, 0))
            && JSValueToBoolean(ctx, GetNamedProp(ctx, ReadArg(arguments, 0), "subtree"));
        var snapshots = target.Bindings.animations?.GetAnimations(target.Node.Id, subtree) ?? [];
        return target.Bindings.MakeArray(snapshots.Select(s => target.Bindings.MakeAnimationWrapper(s.Id)).ToArray());
    }

    private static IntPtr CallDocumentGetAnimations(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var subtree = count > 0 && ReadArg(arguments, 0) != IntPtr.Zero && JSValueIsObject(ctx, ReadArg(arguments, 0))
            && JSValueToBoolean(ctx, GetNamedProp(ctx, ReadArg(arguments, 0), "subtree"));
        var snapshots = target.Bindings.animations?.GetAnimations(null, subtree) ?? [];
        return target.Bindings.MakeArray(snapshots.Select(s => target.Bindings.MakeAnimationWrapper(s.Id)).ToArray());
    }

    private AnimationSnapshot? LookupAnimation(AnimationTarget target)
    {
        var all = animations?.GetAnimations(null, false) ?? [];
        return all.FirstOrDefault(s => s.Id == target.AnimationId);
    }

    private static IntPtr GetAnimationPlayState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Bindings.LookupAnimation(target)?.PlayState ?? "idle");
    }

    private static IntPtr GetAnimationCurrentTime(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var snapshot = target.Bindings.LookupAnimation(target);
        return snapshot is null ? JSValueMakeNull(ctx) : JSValueMakeNumber(ctx, snapshot.CurrentTimeMs);
    }

    private static bool SetAnimationCurrentTime(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        if (target is null) return false;
        var ms = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(ms)) return true;
        target.Bindings.animations?.SetAnimationCurrentTime(target.AnimationId, ms);
        return true;
    }

    private static IntPtr GetAnimationStartTime(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var snapshot = target.Bindings.LookupAnimation(target);
        return snapshot is null ? JSValueMakeNull(ctx) : JSValueMakeNumber(ctx, snapshot.StartTimeMs);
    }

    private static IntPtr GetAnimationName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var snapshot = target.Bindings.LookupAnimation(target);
        return MakeString(ctx, snapshot is { Kind: "CSSAnimation" } ? snapshot.Name : "");
    }

    private static IntPtr GetTransitionProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var snapshot = target.Bindings.LookupAnimation(target);
        return MakeString(ctx, snapshot is { Kind: "CSSTransition" } ? snapshot.Name : "");
    }

    private static IntPtr GetAnimationId(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(obj);
        return target is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, target.AnimationId);
    }

    private static IntPtr CallAnimationPause(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(thisObject);
        if (target is not null) target.Bindings.animations?.PauseAnimation(target.AnimationId);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallAnimationPlay(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(thisObject);
        if (target is not null) target.Bindings.animations?.PlayAnimation(target.AnimationId);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallAnimationCancel(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = AnimationTargetOf(thisObject);
        if (target is not null) target.Bindings.animations?.CancelAnimation(target.AnimationId);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFocus(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsFormControl(target.Node)) target.Bindings.controls?.FocusControl(target.Bindings.ControlKeyOf(target));
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>HTMLElement.blur (A3.3, new): the counterpart of
    /// focus -- when the receiver holds the host focus (a control
    /// or a summary element), the bridge clears it, and
    /// document.activeElement falls back to the body.</summary>
    private static IntPtr CallBlur(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && target.Bindings.controls?.FocusedControlId == target.Bindings.ControlKeyOf(target))
            target.Bindings.controls?.BlurControl(target.Bindings.ControlKeyOf(target));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallClickElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        // UI Events: click is composed (crosses shadow boundaries).
        if (target is not null) target.Bindings.DispatchEvent(target.Node, "click", composed: true);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetActiveElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        // Focus is per page in the pilot (see LayoutFor's note on
        // scope): a child document never holds focus, so its
        // activeElement is the spec's null rather than the page's.
        if (target.Scope is not null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        if (bindings.controls?.FocusedControlId is { } focusedId
            && bindings.document.Descendants(bindings.document.DocumentNode).FirstOrDefault(n => n.Id == focusedId) is { } focused)
            return bindings.WrapElement(focused);
        var body = bindings.document.Descendants(bindings.document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "body", StringComparison.OrdinalIgnoreCase));
        return body is null ? JSValueMakeNull(ctx) : bindings.WrapElement(body);
    }

    private static IntPtr GetTextContent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "");
        var node = target.Node;
        if (node.Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment) return MakeString(ctx, node.Text);
        if (target.Bindings.DocOf(target).TemplateContentOf(node) is { } textContentOfTemplate) node = textContentOfTemplate;
        var builder = new StringBuilder();
        foreach (var descendant in target.Bindings.DocOf(target).Descendants(node))
            if (descendant.Kind == BrowserNodeKind.Text) builder.Append(descendant.Text);
        return MakeString(ctx, builder.ToString());
    }

    private static bool SetTextContent(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.DocOf(target);
            var node = target.Node;
            if (node.Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment)
            {
                document.SetText(node, ToManagedString(ctx, value));
                return;
            }
            if (document.TemplateContentOf(node) is { } textTargetOfTemplate) node = textTargetOfTemplate;
            foreach (var child in node.Children) document.Remove(node, child);
            var text = ToManagedString(ctx, value);
            if (text.Length > 0) document.Insert(node, document.CreateText(text));
        });
    }

    private static IntPtr GetInnerHTML(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "");
        var builder = new StringBuilder();
        var node = target.Node;
        if (target.Bindings.DocOf(target).TemplateContentOf(node) is { } innerOfTemplate) node = innerOfTemplate;
        foreach (var child in node.Children) SerializeNode(target.Bindings.DocOf(target), builder, child);
        return MakeString(ctx, builder.ToString());
    }

    // ---- Element traversal + className (A3.3, new) -------------------------

    // The ParentNode/Element traversal accessors the descriptor
    // inventory requires. children above is the snapshot shape;
    // these follow it (fresh reads of the facade child list,
    // element-kind filtered).

    private static IntPtr GetFirstElementChild(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var first = target?.Node.Children.FirstOrDefault(c => c.Kind == BrowserNodeKind.Element);
        return first is null || target is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(first);
    }

    private static IntPtr GetLastElementChild(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var last = target?.Node.Children.LastOrDefault(c => c.Kind == BrowserNodeKind.Element);
        return last is null || target is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(last);
    }

    private static IntPtr GetChildElementCount(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return JSValueMakeNumber(ctx, target?.Node.Children.Count(c => c.Kind == BrowserNodeKind.Element) ?? 0);
    }

    private static IntPtr ElementSiblingOf(IntPtr ctx, IntPtr obj, int delta)
    {
        var target = TargetOf(obj);
        if (target?.Node.Parent is not { } parent) return JSValueMakeNull(ctx);
        var siblings = parent.Children;
        int at = IndexOfChild(parent, target.Node);
        if (at < 0) return JSValueMakeNull(ctx);
        for (int i = at + delta; i >= 0 && i < siblings.Count; i += delta)
            if (siblings[i].Kind == BrowserNodeKind.Element) return target.Bindings.WrapNode(siblings[i]);
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetPreviousElementSibling(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return ElementSiblingOf(ctx, obj, -1);
    }

    private static IntPtr GetNextElementSibling(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return ElementSiblingOf(ctx, obj, 1);
    }

    /// <summary>Element.className (A3.3, new): the class attribute
    /// as a string, empty when absent.</summary>
    private static IntPtr GetClassName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute("class") ?? "");
    }

    private static bool SetClassName(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.DocOf(target).SetAttribute(target.Node, "class", ToManagedString(ctx, value)));
    }

    /// <summary>Node.isConnected (A3.3, new; beyond the 71-save
    /// inventory -- the polyfill extracts this getter when present,
    /// inventory Table 2). The composed-tree relation: the light
    /// tree reaches the document, or the shadow tree's host does --
    /// IsEffectivelyConnected, the same predicate custom-element
    /// lifecycle uses. The facade's own IsConnected walks parents
    /// only and would read false for shadow content.</summary>
    private IntPtr GetIsConnected(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return JSValueMakeBoolean(ctx, target is not null && IsEffectivelyConnected(target.Node));
    }

    // ---- Attr + namespace attribute surface (tranche 3, item 3) ---

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] AttrValues() =>
    [
        ("name", getAttrName, null, 2),
        ("value", getAttrValue, setAttrValue, 0),
        ("namespaceURI", getAttrNamespaceURI, null, 2),
        ("prefix", getAttrPrefix, null, 2),
        ("localName", getAttrLocalName, null, 2),
        ("ownerElement", getAttrOwnerElement, null, 2),
        ("specified", getAttrSpecified, null, 2),
        // T2d: the Node-inherited trio homed on the Attr class
        // (the CharacterData precedent: homing, not ancestry --
        // Node.prototype's brand rejects AttrState carriers).
        // nodeValue mirrors value, setter included.
        ("nodeType", getAttrNodeType, null, 2),
        ("nodeName", getAttrNodeName, null, 2),
        ("nodeValue", getAttrNodeValue, setAttrValue, 0)
    ];

    private IntPtr MakeAttr(AttrState state)
    {
        state.Bindings = this;
        var obj = JSObjectMake(context, attrClass, GCHandle.ToIntPtr(GCHandle.Alloc(new AttrHolder(state))));
        JSValueProtect(context, obj);
        return obj;
    }

    private static IntPtr GetAttrName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, AttrStateOf(obj)?.Name ?? ""); }

    private static IntPtr GetAttrValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = AttrStateOf(obj);
        if (state is null) return MakeString(ctx, "");
        // S3: an owned attribute's value reads live from the
        // owner's store (the section 141 snapshot limitation
        // closes for owned attributes); a detached attribute
        // serves its snapshot.
        if (state.OwnerNode is { } owner)
        {
            var live = state.NamespaceURI is { } ns
                ? state.Bindings!.document.GetAttributeNS(owner, ns, state.LocalName)
                : owner.GetAttribute(state.Name);
            if (live is not null) return MakeString(ctx, live);
        }
        return MakeString(ctx, state.Value);
    }

    private static IntPtr GetAttrNamespaceURI(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = AttrStateOf(obj);
        return state?.NamespaceURI is { } ns ? MakeString(ctx, ns) : JSValueMakeNull(ctx);
    }

    private static IntPtr GetAttrPrefix(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = AttrStateOf(obj);
        return state?.Prefix is { } prefix ? MakeString(ctx, prefix) : JSValueMakeNull(ctx);
    }

    private static IntPtr GetAttrLocalName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, AttrStateOf(obj)?.LocalName ?? ""); }

    private static IntPtr GetAttrNodeType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, AttrStateOf(obj) is null ? 0 : 2); }

    private static IntPtr GetAttrNodeName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, AttrStateOf(obj)?.Name ?? ""); }

    private static IntPtr GetAttrNodeValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) => GetAttrValue(ctx, obj, propertyName, out exception);

    private static IntPtr GetAttrSpecified(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, true); }

    private static IntPtr GetAttrOwnerElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = AttrStateOf(obj);
        if (state?.OwnerNode is not { } owner) return JSValueMakeNull(ctx);
        // S3: ownership is live -- an attribute whose entry has
        // left the owner's store no longer reports an owner (the
        // removal paths detach the state as well; this
        // read-through covers removals that bypass them).
        var present = state.NamespaceURI is { } ns
            ? state.Bindings!.document.GetAttributeNS(owner, ns, state.LocalName) is not null
            : owner.GetAttribute(state.Name) is not null;
        return present ? state.Bindings!.WrapElement(owner) : JSValueMakeNull(ctx);
    }

    private static bool SetAttrValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = AttrStateOf(obj);
        if (state is null) return true;
        var text = ToManagedString(ctx, value);
        state.Value = text;
        if (state.OwnerNode is { } owner)
        {
            if (state.NamespaceURI is { } ns) state.Bindings!.document.SetAttributeNS(owner, ns, state.Name, text);
            else state.Bindings!.document.SetAttribute(owner, state.Name, text);
        }
        return true;
    }

    // ---- SVGAnimatedString + SVGAElement.href (S3 / S2b) ------

    private static SvgAnimatedStringState? SvgAnimatedStringStateOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as SvgAnimatedStringHolder)?.State;
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] SvgAnimatedStringValues() =>
    [
        ("baseVal", getSvgBaseVal, setSvgBaseVal, 0),
        ("animVal", getSvgAnimVal, null, 2)
    ];

    private static string SvgHrefOf(BrowserDocument.Node node) => node.GetAttribute("href") ?? "";

    private static IntPtr GetSvgBaseVal(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SvgAnimatedStringStateOf(obj);
        return state is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, SvgHrefOf(state.Node));
    }

    private static IntPtr GetSvgAnimVal(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SvgAnimatedStringStateOf(obj);
        return state is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, SvgHrefOf(state.Node));
    }

    private static bool SetSvgBaseVal(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SvgAnimatedStringStateOf(obj);
        if (state is null) return true;
        state.Bindings.DocOfNode(state.Node).SetAttribute(state.Node, "href", ToManagedString(ctx, value));
        return true;
    }

    /// <summary>SVGAElement.href (S3 / S2b): the node's
    /// SVGAnimatedString object, created once and cached, so
    /// repeated reads are identical. Registered on
    /// SVGAElement.prototype under the SvgAElement brand; like
    /// every registry getter it still re-checks the target
    /// shape itself.</summary>
    private static IntPtr GetSvgHref(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        if (bindings.svgAnimatedStrings.TryGetValue(target.Node.Id, out var cached)) return cached;
        var state = new SvgAnimatedStringState(target.Node, bindings);
        var animated = JSObjectMake(ctx, bindings.svgAnimatedStringClass, GCHandle.ToIntPtr(GCHandle.Alloc(new SvgAnimatedStringHolder(state))));
        JSValueProtect(ctx, animated);
        bindings.svgAnimatedStrings[target.Node.Id] = animated;
        return animated;
    }

    private static IntPtr GetNamespaceURI(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        // Script-created HTML elements carry no store namespace;
        // their namespace is the HTML namespace of their document.
        return MakeString(ctx, target.Node.Namespace ?? "http://www.w3.org/1999/xhtml");
    }

    private static IntPtr GetPrefix(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // The store keeps local names only (createElementNS strips
        // the prefix at creation; parsed foreign names arrive
        // prefix-free), so an element's prefix reads null -
        // recorded deviation in the capability ledger.
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetLocalName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var name = target.Node.Name ?? "";
        return MakeString(ctx, target.Node.Namespace is null or "http://www.w3.org/1999/xhtml" ? name.ToLowerInvariant() : name);
    }

    /// <summary>The DOM spec's "validate and extract" for a
    /// qualified name against a namespace: returns an error name
    /// ("InvalidCharacterError" / "NamespaceError") or null, and
    /// splits the qualified name into prefix and local name.</summary>
    private static string? ValidateQualifiedName(string? ns, string qname, out string? prefix, out string local)
    {
        prefix = null;
        local = qname;
        if (qname.Length == 0) return "InvalidCharacterError";
        foreach (var c in qname)
            if (char.IsWhiteSpace(c) || c is '/' or '>' or '=' or '<' or '\'' or '"' or '\0') return "InvalidCharacterError";
        var colon = qname.IndexOf(':');
        if (colon == 0 || colon == qname.Length - 1 || (colon > 0 && qname.IndexOf(':', colon + 1) >= 0)) return "InvalidCharacterError";
        if (colon > 0) { prefix = qname[..colon]; local = qname[(colon + 1)..]; }
        if (prefix is not null && string.IsNullOrEmpty(ns)) return "NamespaceError";
        if (prefix == "xml" && ns != XmlNamespace) return "NamespaceError";
        if ((prefix == "xmlns" || (prefix is null && local == "xmlns")) && ns != XmlnsNamespace) return "NamespaceError";
        if (ns == XmlnsNamespace && prefix != "xmlns" && local != "xmlns") return "NamespaceError";
        return null;
    }

    private static string? NsArg(IntPtr ctx, IntPtr value) =>
        value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value) ? null : ToManagedString(ctx, value);

    private static IntPtr CallSetAttributeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 3) return JSValueMakeUndefined(ctx);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var qname = ToManagedString(ctx, ReadArg(arguments, 1));
        var value = ToManagedString(ctx, ReadArg(arguments, 2));
        if (ValidateQualifiedName(ns, qname, out _, out _) is { } error)
        {
            exception = target.Bindings.MakeNamedError(error, $"Invalid qualified name '{qname}' for namespace '{ns}'.");
            return JSValueMakeUndefined(ctx);
        }
        if (string.IsNullOrEmpty(ns)) target.Bindings.DocOf(target).SetAttribute(target.Node, qname, value);
        else target.Bindings.DocOf(target).SetAttributeNS(target.Node, ns, qname, value);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallGetAttributeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeNull(ctx);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var local = ToManagedString(ctx, ReadArg(arguments, 1));
        var value = string.IsNullOrEmpty(ns)
            ? target.Node.GetAttribute(local)
            : target.Bindings.DocOf(target).GetAttributeNS(target.Node, ns, local);
        return value is null ? JSValueMakeNull(ctx) : MakeString(ctx, value);
    }

    private static IntPtr CallHasAttributeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeBoolean(ctx, false);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var local = ToManagedString(ctx, ReadArg(arguments, 1));
        return JSValueMakeBoolean(ctx, string.IsNullOrEmpty(ns)
            ? target.Node.GetAttribute(local) is not null
            : target.Bindings.DocOf(target).GetAttributeNS(target.Node, ns, local) is not null);
    }

    private static IntPtr CallRemoveAttributeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeUndefined(ctx);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var local = ToManagedString(ctx, ReadArg(arguments, 1));
        var oldValue = string.IsNullOrEmpty(ns) ? target.Node.GetAttribute(local) : target.Bindings.DocOf(target).GetAttributeNS(target.Node, ns, local);
        if (string.IsNullOrEmpty(ns)) { target.Bindings.DocOf(target).RemoveAttribute(target.Node, local); if (oldValue is not null) target.Bindings.DetachAttr(target.Node, null, local, oldValue); }
        else { target.Bindings.DocOf(target).RemoveAttributeNS(target.Node, ns, local); if (oldValue is not null) target.Bindings.DetachAttr(target.Node, ns, local, oldValue); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallGetAttributeNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var found = target.Bindings.DocOf(target).FindAttribute(target.Node, ToManagedString(ctx, ReadArg(arguments, 0)));
        if (found is null) return JSValueMakeNull(ctx);
        var (ns, prefix, local, value) = found.Value;
        return target.Bindings.AttrFor(target.Node, ns, prefix, local, value);
    }

    private static IntPtr CallGetAttributeNodeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeNull(ctx);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var local = ToManagedString(ctx, ReadArg(arguments, 1));
        if (string.IsNullOrEmpty(ns))
        {
            var plain = target.Node.GetAttribute(local);
            return plain is null ? JSValueMakeNull(ctx) : target.Bindings.AttrFor(target.Node, null, null, local, plain);
        }
        var found = target.Bindings.DocOf(target).GetAttributeNodeNS(target.Node, ns, local);
        if (found is null) return JSValueMakeNull(ctx);
        var (prefix, qname, value) = found.Value;
        return target.Bindings.AttrFor(target.Node, ns, prefix, local, value);
    }

    private static IntPtr SetAttributeNodeCore(IntPtr ctx, Target target, IntPtr attrObj, ref IntPtr exception)
    {
        var attr = AttrStateOf(attrObj);
        if (attr is null) { exception = target.Bindings.MakeNamedError("TypeError", "setAttributeNode requires an Attr node."); return JSValueMakeNull(ctx); }
        if (attr.OwnerNode is { } owner && !ReferenceEquals(owner, target.Node))
        {
            exception = target.Bindings.MakeNamedError("InUseAttributeError", "The attribute is already in use on another element.");
            return JSValueMakeNull(ctx);
        }
        IntPtr replaced = JSValueMakeNull(ctx);
        if (attr.NamespaceURI is { } ns)
        {
            var old = target.Bindings.DocOf(target).GetAttributeNodeNS(target.Node, ns, attr.LocalName);
            if (old is not null)
            {
                var (oldPrefix, oldQName, oldValue) = old.Value;
                // S3: the replaced attribute is its canonical
                // object, detached by the replacement (its value
                // becomes a snapshot, its owner null).
                replaced = target.Bindings.AttrFor(target.Node, ns, oldPrefix, attr.LocalName, oldValue);
                target.Bindings.DetachAttr(target.Node, ns, attr.LocalName, oldValue);
            }
            target.Bindings.DocOf(target).SetAttributeNS(target.Node, ns, attr.Name, attr.Value);
        }
        else
        {
            var oldValue = target.Node.GetAttribute(attr.Name);
            if (oldValue is not null && !ReferenceEquals(attr.OwnerNode, target.Node))
            {
                var foundOld = target.Bindings.DocOf(target).FindAttribute(target.Node, attr.Name);
                if (foundOld is { } f)
                {
                    replaced = target.Bindings.AttrFor(target.Node, f.Namespace, f.Prefix, f.LocalName, f.Value);
                    target.Bindings.DetachAttr(target.Node, f.Namespace, f.LocalName, f.Value);
                }
                else replaced = target.Bindings.MakeAttr(new AttrState { Name = attr.Name, LocalName = attr.LocalName, Value = oldValue });
            }
            target.Bindings.DocOf(target).SetAttribute(target.Node, attr.Name, attr.Value);
        }
        attr.OwnerNode = target.Node;
        // S3: the incoming attribute becomes the canonical object
        // for its (owner, namespace, local name).
        target.Bindings.RegisterCanonicalAttr(target.Node, attrObj, attr);
        return replaced;
    }

    private static IntPtr CallSetAttributeNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        return SetAttributeNodeCore(ctx, target, ReadArg(arguments, 0), ref exception);
    }

    private static IntPtr CallSetAttributeNodeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        return SetAttributeNodeCore(ctx, target, ReadArg(arguments, 0), ref exception);
    }

    private static IntPtr CallCreateAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        if (ValidateQualifiedName(null, name, out _, out _) is { } error)
        {
            exception = target.Bindings.MakeNamedError(error, $"Invalid attribute name '{name}'.");
            return JSValueMakeNull(ctx);
        }
        return target.Bindings.MakeAttr(new AttrState { Name = name, LocalName = name });
    }

    private static IntPtr CallCreateAttributeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeNull(ctx);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var qname = ToManagedString(ctx, ReadArg(arguments, 1));
        if (ValidateQualifiedName(ns, qname, out var prefix, out var local) is { } error)
        {
            exception = target.Bindings.MakeNamedError(error, $"Invalid qualified name '{qname}' for namespace '{ns}'.");
            return JSValueMakeNull(ctx);
        }
        return target.Bindings.MakeAttr(new AttrState { Name = qname, NamespaceURI = string.IsNullOrEmpty(ns) ? null : ns, Prefix = prefix, LocalName = local });
    }

    /// <summary>The host halves of the Text/Comment constructors:
    /// build the node in this bindings' document and hand back its
    /// wrapper, which the JS constructor returns in place of its
    /// implicit this.</summary>
    private IntPtr ConstructTextFromHost(IntPtr ctx, IntPtr[] args) =>
        WrapNode(document.CreateText(args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) ? ToManagedString(ctx, args[0]) : ""));

    private IntPtr ConstructCommentFromHost(IntPtr ctx, IntPtr[] args) =>
        WrapNode(document.CreateComment(args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) ? ToManagedString(ctx, args[0]) : ""));

    private static NodeListTarget? NodeListTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as NodeListTarget;
    }

    private IntPtr CreateNodeListClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            attributes = 1,
            className = AllocUtf8("NodeList"),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasNodeListProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getNodeListProperty),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private static bool NodeListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        var target = NodeListTargetOf(obj);
        if (target is null) return false;
        var prop = FromName(name);
        if (prop is "length" or "item") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)target.Count;
    }

    private static IntPtr NodeListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = NodeListTargetOf(obj);
        if (target is null) return IntPtr.Zero;
        var prop = FromName(name);
        switch (prop)
        {
            case "length": return JSValueMakeNumber(ctx, target.Count);
            case "item":
                return target.ItemFn = target.ItemFn != IntPtr.Zero ? target.ItemFn : target.Bindings.MakeHostFunction("nodeListItemMethod", target);
        }
        return IsCanonicalIndex(prop, out var index) && index < (uint)target.Count ? target.ValueAt((int)index) : IntPtr.Zero;
    }

    private IntPtr MakeNodeList(IntPtr[] items)
    {
        var target = new NodeListTarget { Bindings = this, Items = items };
        var handle = GCHandle.Alloc(target);
        return JSObjectMake(context, nodeListClass, GCHandle.ToIntPtr(handle));
    }

    private IntPtr MakeLiveNodeList(BrowserDocument.Node scope)
    {
        if (nodeLists.TryGetValue(scope.Id, out var cached)) return cached;
        var target = new NodeListTarget { Bindings = this, Scope = scope };
        var handle = GCHandle.Alloc(target);
        var obj = JSObjectMake(context, nodeListClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        nodeLists[scope.Id] = obj;
        return obj;
    }

    private void SetHiddenProp(IntPtr obj, string name, IntPtr value)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        try { JSObjectSetProperty(context, obj, jsName, value, 2, out _); }
        finally { JSStringRelease(jsName); }
    }

    private IntPtr NodeListItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NodeListTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var index = (int)JSValueToNumber(ctx, args[0], out _);
        return (uint)index < (uint)target.Count ? target.ValueAt(index) : JSValueMakeNull(ctx);
    }

    /// <summary>Gives an interface constructor a working instanceof
    /// through Symbol.hasInstance: the wrappers are class objects
    /// whose prototype chain cannot be extended (see MakeWrapper),
    /// so the constructor itself answers the question from the
    /// object's private data. The shared host function is reached
    /// through a helper global the defineProperty snippet reads.</summary>
    private void InstallHasInstance(string name)
    {
        if (hasInstanceFunction == IntPtr.Zero)
        {
            hasInstanceFunction = MakeHostFunction("interfaceHasInstance");
            SetGlobal("__nctHasInstance", hasInstanceFunction);
        }
        // The bare name, not window.<name>: the interfaces are
        // installed before the constructor sets the window global.
        var source = JSStringCreateWithUTF8CString($"Object.defineProperty({name}, Symbol.hasInstance, {{ value: __nctHasInstance, configurable: true }})");
        try { JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _); }
        finally { JSStringRelease(source); }
    }
}

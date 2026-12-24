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

    // ---- Custom Elements + Shadow DOM (slice 109) ---------------------------

    private static bool IsValidShadowHost(BrowserDocument.Node host)
    {
        if (host.Kind != BrowserNodeKind.Element || host.Name is null) return false;
        if (host.Namespace is not (null or "http://www.w3.org/1999/xhtml")) return false;
        var name = host.Name.ToLowerInvariant();
        return ValidShadowHostNames.Contains(name) || IsValidCustomElementName(name);
    }

    private void SetGlobal(string name, IntPtr value)
    {
        var global = JSContextGetGlobalObject(context);
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(context, global, jsName, value, 0, out var setEx);
        if (MtTraceEnabled && name == "queueMicrotask")
        {
            var readback = JSObjectGetProperty(context, global, jsName, out _);
            TraceMt($"SetGlobal queueMicrotask value=0x{value:X} readback=0x{readback:X} same={readback == value} setException={setEx != IntPtr.Zero}");
        }
        JSStringRelease(jsName);
    }

    // ---- Custom Elements + Shadow DOM (slice 109) -------------------------

    private void InstallCustomElements()
    {
        document.Mutated += OnDocumentMutatedForCustomElements;
        document.Mutated += OnDocumentMutatedForQsTrace;
        // A pristine element wrapper to copy static functions from:
        // setPrototypeOf on a class-object wrapper drops its static
        // function table on this build (see MakeWrapper), so an
        // upgrade re-attaches the functions it dropped — missing
        // ones only, so a custom prototype member wins.
        elementStaticsTemplate = WrapElement(document.CreateElement("div"));
        setPrototypeHelper = EvaluateFunction("((function(o,p){Object.setPrototypeOf(o,p);}))");
        repairStaticsHelper = EvaluateFunction("((function(w,t){for(var k in t){if(!(k in w)){try{w[k]=t[k];}catch(e){}}}}))");
        ordinaryInstanceOfHelper = EvaluateFunction("((function(o,c){try{return c.prototype.isPrototypeOf(o);}catch(e){return false;}}))");
        shadowRootClass = CreateClass("ShadowRoot", ShadowRootValues(), ShadowRootFunctions(), eventTargetClass);
        // A3.3: the ShadowRoot interface prototype chains through
        // DocumentFragment (the spec chain), and the shadow wrapper
        // class chain splices through it, so a shadow root resolves
        // the migrated Node members and the DocumentFragment
        // (ParentNode) members by genuine prototype lookup.
        shadowRootInterfacePrototype = MakeInterface("ShadowRoot", documentFragmentPrototype, InterfaceKind.Illegal);
        // S3: the shadow class's class prototype is ADOPTED as
        // ShadowRoot.prototype (exact immediate identity; parent
        // DocumentFragment.prototype, the spec chain) -- the
        // adoption replaces the splice here. The class is named
        // ShadowRoot (not NctShadowRoot) so the class prototype's
        // inherited @@toStringTag names the interface, Chrome's
        // "[object ShadowRoot]".
        shadowRootInterfacePrototype = AdoptClassPrototype(shadowRootClass, "ShadowRoot", documentFragmentPrototype);
        // ShadowRoot.innerHTML is its own spec member (the one
        // member of the old shadow table the spliced chain does
        // not otherwise provide: Node.prototype carries textContent
        // and the traversal accessors, DocumentFragment.prototype
        // the ParentNode surface, but innerHTML lives on Element /
        // HTMLElement / HTMLTemplateElement and ShadowRoot).
        DefineRegisteredAccessors(shadowRootInterfacePrototype, ReceiverBrand.Fragment,
            ("innerHTML", GetInnerHTML, SetInnerHTML));
        // adoptedStyleSheets (Stage 3 CSSOM lane, queue 8.2): the
        // DocumentOrShadowRoot mixin member on shadow roots, ED
        // CSSOM-1 6.2.3. Plain DocumentFragments never reach this
        // registration (only shadow wrappers chain through the
        // ShadowRoot interface prototype).
        DefineRegisteredAccessors(shadowRootInterfacePrototype, ReceiverBrand.Fragment,
            ("adoptedStyleSheets", getAdoptedStyleSheets, setAdoptedStyleSheets));
        // S5: ShadowRoot.getAnimations joins the registered layer
        // (Document.prototype and Element.prototype take theirs
        // in InstallMigratedMembers group 12). The implementation
        // is the per-node one; a shadow root is Element-kind in
        // the facade's store, so it serves the shadow tree.
        DefineRegisteredMethods(shadowRootInterfacePrototype, ReceiverBrand.Fragment,
            ("getAnimations", CallGetAnimations, 0));
        // The registry object's prototype IS
        // CustomElementRegistry.prototype: the ShadyDOM bundle
        // defineProperty()s "define" onto that prototype right
        // after assigning customElements.define, and the two must
        // be one method on one chain (tranche 4 census).
        var registryPrototype = MakeInterface("CustomElementRegistry", IntPtr.Zero, InterfaceKind.Illegal);
        var registry = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSObjectSetPrototype(context, registry, registryPrototype);
        SetProp(registry, "define", MakeHostFunction("customElements.define"));
        SetProp(registry, "get", MakeHostFunction("customElements.get"));
        SetProp(registry, "whenDefined", MakeHostFunction("customElements.whenDefined"));
        SetGlobal("customElements", registry);
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] ShadowRootValues() =>
    [
        ("nodeType", getShadowNodeType, null, 2),
        ("nodeName", getNodeName, null, 2),
        ("host", getShadowHost, null, 2),
        ("mode", getShadowMode, null, 2)
        // A3.3: innerHTML, textContent, childNodes, children,
        // parentNode, firstChild and lastChild left this table --
        // the shadow wrapper chain splices through the ShadowRoot
        // and DocumentFragment interface prototypes, where the
        // migrated members are registered.
    ];

    private (string, CallAsFunctionCallback, uint)[] ShadowRootFunctions() =>
    [
        // A3.3: appendChild, removeChild, insertBefore,
        // querySelector and querySelectorAll left this table --
        // served by the migrated Node / DocumentFragment
        // registrations through the spliced shadow chain.
        // S5: the table empties. getElementById is served by the
        // DocumentFragment.prototype registration (the shadow
        // chain passes it), and getElementsByTagName /
        // getElementsByClassName are absent on shadow roots in
        // Chrome -- the class table was the only thing claiming
        // them, ahead of the chain.
    ];

    private IntPtr WrapShadowRoot(BrowserDocument.Node node) => MakeWrapper(shadowRootClass, node);

    private static IntPtr CallAttachShadow(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        if (QsTraceEnabled)
            BrowserDebugLog.Log("qstrace", $"attachShadow host name={target.Node.Name ?? "<null>"} id={target.Node.Id} kind={target.Node.Kind}");
        if (target.Node.Kind != BrowserNodeKind.Element)
        { exception = target.Bindings.MakeNamedError("NotSupportedError", "attachShadow requires an element host."); return JSValueMakeUndefined(ctx); }
        string? mode = null;
        var delegatesFocus = false;
        var slotAssignment = "named";
        var clonable = false;
        var serializable = false;
        if (count >= 1)
        {
            var init = ReadArg(arguments, 0);
            if (!JSValueIsUndefined(ctx, init) && !JSValueIsNull(ctx, init) && JSValueIsObject(ctx, init))
            {
                mode = target.Bindings.GetStringProp(ctx, init, "mode");
                delegatesFocus = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "delegatesFocus"));
                var slotRaw = GetNamedProp(ctx, init, "slotAssignment");
                if (!JSValueIsUndefined(ctx, slotRaw) && !JSValueIsNull(ctx, slotRaw))
                {
                    slotAssignment = ToManagedString(ctx, slotRaw);
                    if (slotAssignment != "named" && slotAssignment != "manual")
                    { exception = target.Bindings.MakeNamedError("TypeError", $"Failed to execute 'attachShadow' on 'Element': The provided value '{slotAssignment}' is not a valid enum value."); return JSValueMakeUndefined(ctx); }
                }
                clonable = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "clonable"));
                serializable = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "serializable"));
            }
        }
        if (mode != "open" && mode != "closed")
        { exception = target.Bindings.MakeNamedError("TypeError", "attachShadow requires a mode of 'open' or 'closed'."); return JSValueMakeUndefined(ctx); }
        if (!IsValidShadowHost(target.Node))
        { exception = target.Bindings.MakeNamedError("NotSupportedError", $"attachShadow: '{target.Node.Name}' is not a valid shadow host."); return JSValueMakeUndefined(ctx); }
        BrowserDocument.Node? shadow = null;
        try { shadow = target.Bindings.DocOf(target).AttachShadowRoot(target.Node); }
        catch (Exception ex) { exception = target.Bindings.MakeNamedError("NotSupportedError", ex.Message); return JSValueMakeUndefined(ctx); }
        // Shadow roots are never anyone's child: like template
        // contents, a scoped one resolves its store only through
        // this record.
        target.Bindings.RecordCreationScope(target.Scope, shadow);
        target.Bindings.shadowModes[target.Bindings.StoreQualifiedId(shadow)] = mode;
        target.Bindings.shadowFlags[target.Bindings.StoreQualifiedId(shadow)] = new ShadowRootFlags(delegatesFocus, slotAssignment, clonable, serializable);
        return target.Bindings.WrapShadowRoot(shadow);
    }

    private static IntPtr GetShadowRoot(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var shadow = target.Bindings.DocOf(target).ShadowRootOf(target.Node);
        if (shadow is null) return JSValueMakeNull(ctx);
        // A closed root reads as null from script, but rendering is
        // identical (box generation never consults the mode).
        if (!target.Bindings.shadowModes.TryGetValue(target.Bindings.StoreQualifiedId(shadow), out var mode) || mode != "open") return JSValueMakeNull(ctx);
        return target.Bindings.WrapShadowRoot(shadow);
    }

    private static IntPtr GetShadowHost(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var host = target is null ? null : target.Bindings.DocOf(target).HostOf(target.Node);
        return host is null ? JSValueMakeNull(ctx) : target!.Bindings.WrapElement(host);
    }

    private static IntPtr GetShadowMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is not null && target.Bindings.shadowModes.TryGetValue(target.Node.Id, out var mode))
            return MakeString(ctx, mode);
        return MakeString(ctx, "open");
    }

    private static IntPtr GetShadowNodeType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, 11);
    }

    /// <summary>A valid custom element name: lowercase ASCII start,
    /// lowercase alphanumerics plus . _ -, at least one hyphen, and
    /// never one of the reserved names.</summary>
    private static bool IsValidCustomElementName(string name)
    {
        if (string.IsNullOrEmpty(name) || !name.Contains('-')) return false;
        if (name[0] is < 'a' or > 'z') return false;
        foreach (var c in name)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-')) return false;
        return name is not ("annotation-xml" or "color-profile" or "font-face" or "font-face-src"
            or "font-face-uri" or "font-face-format" or "font-face-name" or "missing-glyph");
    }

    private IntPtr CustomElementsDefine(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (disposed) return JSValueMakeUndefined(ctx);
        if (args.Length < 2)
        { exception = MakeNamedError("TypeError", "customElements.define requires a name and a constructor."); return JSValueMakeUndefined(ctx); }
        var name = ToManagedString(ctx, args[0]);
        var ctor = args[1];
        TraceCe($"define ENTRY name='{name}'");
        if (ctor == IntPtr.Zero || !JSValueIsObject(ctx, ctor) || !IsFunctionValue(ctx, ctor))
        { exception = MakeNamedError("TypeError", "customElements.define requires a constructor function."); return JSValueMakeUndefined(ctx); }
        if (!IsValidCustomElementName(name))
        { TraceCe($"define REJECTED name='{name}' reason=invalid-name"); exception = MakeNamedError("SyntaxError", $"'{name}' is not a valid custom element name."); return JSValueMakeUndefined(ctx); }
        var key = name.ToLowerInvariant();
        if (customElementRegistry.ContainsKey(key))
        { TraceCe($"define REJECTED name='{name}' reason=already-defined"); exception = MakeNamedError("NotSupportedError", $"'{name}' is already defined as a custom element."); return JSValueMakeUndefined(ctx); }
        if (customElementRegistry.Values.Any(d => d.Ctor == ctor))
        { TraceCe($"define REJECTED name='{name}' reason=ctor-reused"); exception = MakeNamedError("NotSupportedError", "The constructor is already used for another custom element."); return JSValueMakeUndefined(ctx); }
        // observedAttributes is read once at define time; a throwing
        // getter fails the define itself.
        var observed = Array.Empty<string>();
        var observedProp = GetPropEx(ctx, ctor, "observedAttributes", out var observedEx);
        if (observedEx != IntPtr.Zero) { TraceCe($"define REJECTED name='{name}' reason=observedAttributes-threw error={DescribeExceptionForTrace(observedEx)}"); exception = observedEx; return JSValueMakeUndefined(ctx); }
        if (observedProp != IntPtr.Zero && !JSValueIsUndefined(ctx, observedProp) && !JSValueIsNull(ctx, observedProp))
        {
            if (!JSValueIsObject(ctx, observedProp))
            { exception = MakeNamedError("TypeError", "observedAttributes must be an array."); return JSValueMakeUndefined(ctx); }
            var lengthValue = GetPropEx(ctx, observedProp, "length", out var lengthEx);
            if (lengthEx != IntPtr.Zero) { exception = lengthEx; return JSValueMakeUndefined(ctx); }
            var length = lengthValue == IntPtr.Zero ? 0 : (int)Math.Clamp(JSValueToNumber(ctx, lengthValue, out _), 0, 1024);
            var list = new List<string>();
            for (uint i = 0; i < (uint)length; i++)
            {
                var item = JSObjectGetPropertyAtIndex(ctx, observedProp, i, out var itemEx);
                if (itemEx != IntPtr.Zero) { exception = itemEx; return JSValueMakeUndefined(ctx); }
                list.Add(ToManagedString(ctx, item));
            }
            observed = list.ToArray();
        }
        var isClass = IsClassConstructor(ctor);
        JSValueProtect(ctx, ctor);
        var definition = new CustomElementDefinition(key, ctor, observed, isClass);
        // T2c: `static formAssociated` is read once at define time,
        // like observedAttributes; a throwing getter fails the
        // define itself.
        var formAssociatedProp = GetPropEx(ctx, ctor, "formAssociated", out var formAssociatedEx);
        if (formAssociatedEx != IntPtr.Zero) { TraceCe($"define REJECTED name='{name}' reason=formAssociated-threw error={DescribeExceptionForTrace(formAssociatedEx)}"); exception = formAssociatedEx; return JSValueMakeUndefined(ctx); }
        if (formAssociatedProp != IntPtr.Zero && !JSValueIsUndefined(ctx, formAssociatedProp) && !JSValueIsNull(ctx, formAssociatedProp))
            definition.FormAssociated = JSValueToBoolean(ctx, formAssociatedProp);
        customElementRegistry[key] = definition;
        TraceCe($"define ACCEPTED name='{key}' isClass={definition.IsClass} observed=[{string.Join(",", definition.ObservedAttributes)}]");
        if (whenDefinedWaiters.Remove(key, out var waiters))
            foreach (var (resolve, reject) in waiters)
            {
                CallWithOneArg(resolve, JSValueMakeUndefined(ctx));
                if (resolve != IntPtr.Zero) JSValueUnprotect(context, resolve);
                if (reject != IntPtr.Zero) JSValueUnprotect(context, reject);
            }
        // Upgrade pre-existing elements with this tag (parser,
        // innerHTML and createElement output included).
        var sweepCandidates = document.DescendantsIncludingShadows(document.DocumentNode)
            .Where(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, key, StringComparison.OrdinalIgnoreCase)).ToArray();
        TraceCe($"define SWEEP name='{key}' candidates={sweepCandidates.Length} [{string.Join(",", sweepCandidates.Select(c => c.Id))}]");
        foreach (var element in sweepCandidates)
            UpgradeElement(element, definition);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CustomElementsGet(IntPtr ctx, IntPtr[] args)
    {
        if (disposed || args.Length < 1) return JSValueMakeUndefined(ctx);
        var key = ToManagedString(ctx, args[0]).ToLowerInvariant();
        return customElementRegistry.TryGetValue(key, out var definition) ? definition.Ctor : JSValueMakeUndefined(ctx);
    }

    private IntPtr CustomElementsWhenDefined(IntPtr ctx, IntPtr[] args)
    {
        var name = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "";
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        JSValueProtect(ctx, resolve);
        JSValueProtect(ctx, reject);
        var key = name.ToLowerInvariant();
        if (!IsValidCustomElementName(name))
        {
            CallWithOneArg(reject, MakeNamedError("SyntaxError", $"'{name}' is not a valid custom element name."));
            JSValueUnprotect(ctx, resolve);
            JSValueUnprotect(ctx, reject);
            return promise;
        }
        if (customElementRegistry.ContainsKey(key))
        {
            CallWithOneArg(resolve, JSValueMakeUndefined(ctx));
            JSValueUnprotect(ctx, resolve);
            JSValueUnprotect(ctx, reject);
            return promise;
        }
        if (!whenDefinedWaiters.TryGetValue(key, out var list)) whenDefinedWaiters[key] = list = new();
        list.Add((resolve, reject));
        return promise;
    }

    private bool IsClassConstructor(IntPtr ctor)
    {
        try
        {
            var fn = GetGlobalProp("Function");
            if (fn == IntPtr.Zero) return true;
            var proto = GetNamedProp(context, fn, "prototype");
            if (proto == IntPtr.Zero) return true;
            var toStringFn = GetNamedProp(context, proto, "toString");
            if (toStringFn == IntPtr.Zero || !IsFunctionValue(context, toStringFn)) return true;
            var result = JSObjectCallAsFunction(context, toStringFn, ctor, 0, IntPtr.Zero, out var ex);
            if (ex != IntPtr.Zero || result == IntPtr.Zero) return true;
            return ToManagedString(context, result).StartsWith("class ", StringComparison.Ordinal);
        }
        catch { return true; }
    }

    /// <summary>The wrapper's current [[Prototype]], read through
    /// the native API. The script-helper version of this read was
    /// silently dead: its source literal carried an extra closing
    /// parenthesis, so the helper never evaluated, every read came
    /// back Zero, and the failed-construction prototype rollback
    /// in UpgradeElement (which restores the pre-construction
    /// prototype only when it is non-Zero) never ran -- a throwing
    /// constructor left the element wearing the class prototype
    /// (section 118). The native call is the same one the realm
    /// construction assertions use.</summary>
    private IntPtr GetWrapperPrototype(IntPtr wrapper) => JSObjectGetPrototype(context, wrapper);

    /// <summary>Sets the wrapper's [[Prototype]] through the
    /// evaluated helper. A3.3 (advisor finding A): the helper's
    /// exception is REPORTED, not discarded -- a failed
    /// establishment (Object.setPrototypeOf on a non-extensible
    /// element throws) must surface to the construction bridge so
    /// the construction fails instead of proceeding against the
    /// wrong prototype. Returns false on any failure, including a
    /// missing helper.</summary>
    private bool SetWrapperPrototype(IntPtr wrapper, IntPtr proto)
    {
        if (setPrototypeHelper == IntPtr.Zero) return false;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, wrapper);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, proto);
            JSObjectCallAsFunction(context, setPrototypeHelper, JSContextGetGlobalObject(context), 2, buffer, out var exception);
            return exception == IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Re-attaches class-static members the prototype
    /// adoption dropped. The helper catches per-key errors itself,
    /// so a false return means the repair pass did not run at all
    /// (missing helper or template), which the bridge treats as an
    /// establishment failure like any other (A3.3, finding A).</summary>
    private bool RepairWrapperStatics(IntPtr wrapper)
    {
        if (repairStaticsHelper == IntPtr.Zero || elementStaticsTemplate == IntPtr.Zero) return false;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, wrapper);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, elementStaticsTemplate);
            JSObjectCallAsFunction(context, repairStaticsHelper, JSContextGetGlobalObject(context), 2, buffer, out var exception);
            return exception == IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Establishes the custom prototype on a wrapper and
    /// re-attaches any class-static members the adoption dropped
    /// (missing names only, so a custom prototype member wins).
    /// Called by the host bridge at construction entry (A3.2) and
    /// by the legacy-constructor path before invocation. Returns
    /// whether the establishment fully landed; a false return is a
    /// failed construction, never a silent skip (A3.3, finding A:
    /// the pre-A3.3 shape discarded the helpers' exceptions, so a
    /// failed establishment let the constructor body run against
    /// the pre-construction prototype).</summary>
    private bool EstablishCustomPrototype(IntPtr wrapper, CustomElementDefinition definition)
    {
        var proto = GetNamedProp(context, definition.Ctor, "prototype");
        if (proto == IntPtr.Zero || JSValueIsUndefined(context, proto) || JSValueIsNull(context, proto)) return false;
        if (!SetWrapperPrototype(wrapper, proto)) return false;
        return RepairWrapperStatics(wrapper);
    }

    /// <summary>The host half of the HTMLElement constructor: the
    /// JS shim forwards new.target. At the A3.2 construction
    /// boundary the bridge validates the construction state -- the
    /// innermost pending construction must belong to new.target's
    /// definition and must not have been served yet -- then
    /// establishes the custom prototype on the pending node's
    /// wrapper and returns the branded wrapper, so the constructor
    /// body executes with the class prototype already in place.
    /// Recorded deviations of this bridge: autonomous construction
    /// (new on a defined autonomous constructor with an empty
    /// construction stack) creates the element directly, per the
    /// current HTML constructor steps; a construction whose
    /// new.target matches no definition (a stale super(), or one
    /// custom element's constructor constructing another) is
    /// rejected rather than served the wrong wrapper -- the old
    /// bridge silently served the pending wrapper in that case.
    /// Any other construction is the platform's illegal-constructor
    /// TypeError.</summary>
    private IntPtr ConstructHTMLElementFromHost(IntPtr ctx, IntPtr[] args)
    {
        if (!disposed && pendingConstructionStack.Count > 0)
        {
            var entry = pendingConstructionStack.Peek();
            var newTarget = args.Length >= 1 ? args[0] : IntPtr.Zero;
            if (newTarget == IntPtr.Zero || !JSValueIsStrictEqual(ctx, newTarget, entry.Definition.Ctor))
            {
                TraceCe($"bridge REJECT node={entry.Node.Id} tag='{entry.Node.Name}' def='{entry.Definition.Name}' reason=newtarget-mismatch");
                pendingHostException = MakeNamedError("TypeError", "Custom element construction: new.target does not match the element under construction.");
                return JSValueMakeUndefined(ctx);
            }
            if (entry.Served)
            {
                TraceCe($"bridge REJECT node={entry.Node.Id} tag='{entry.Node.Name}' def='{entry.Definition.Name}' reason=already-served");
                pendingHostException = MakeNamedError("TypeError", "Custom element construction: the element under construction was already initialized.");
                return JSValueMakeUndefined(ctx);
            }
            entry.Served = true;
            TraceCe($"bridge SERVED node={entry.Node.Id} tag='{entry.Node.Name}' def='{entry.Definition.Name}'");
            var wrapper = WrapElement(entry.Node);
            entry.PreviousPrototype = GetWrapperPrototype(wrapper);
            if (!EstablishCustomPrototype(wrapper, entry.Definition))
            {
                // A3.3 (finding A): establishment failed -- restore
                // the pre-construction prototype if the set half
                // landed, and fail the construction through the
                // pending host exception, so super() throws inside
                // the derived constructor and its body never runs
                // against the wrong prototype. UpgradeElement's
                // exception path then marks the element failed.
                if (entry.PreviousPrototype != IntPtr.Zero && GetWrapperPrototype(wrapper) != entry.PreviousPrototype)
                    SetWrapperPrototype(wrapper, entry.PreviousPrototype);
                pendingHostException = MakeNamedError("TypeError", "Custom element construction: failed to establish the custom prototype on the element under construction.");
                return JSValueMakeUndefined(ctx);
            }
            return wrapper;
        }
        // Autonomous construction: the HTML constructor with an empty
        // construction stack and a NewTarget that names a registered
        // autonomous custom element creates the element directly,
        // like document.createElement (routers instantiate route
        // components with `new`, and the current spec and WPT suite
        // allow it: `new` on a defined autonomous element succeeds).
        // A stale super() (no registry match for new.target) still
        // rejects below, and a re-entrant construction for an
        // already-served entry is rejected by the served guard
        // above, so the same element can never construct twice.
        if (!disposed && args.Length >= 1 && args[0] != IntPtr.Zero)
        {
            CustomElementDefinition? autonomous = null;
            foreach (var candidate in customElementRegistry.Values)
                if (JSValueIsStrictEqual(ctx, args[0], candidate.Ctor)) { autonomous = candidate; break; }
            if (autonomous is not null)
            {
                var created = document.CreateElement(autonomous.Name);
                if (created is not null)
                {
                    TraceCe($"bridge AUTONOMOUS-CREATE tag='{autonomous.Name}'");
                    UpgradeElement(created, autonomous);
                    return WrapElement(created);
                }
            }
        }
        TraceCe("bridge REJECT reason=no-pending-construction (autonomous new)");
        pendingHostException = MakeNamedError("TypeError", "Illegal constructor.");
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Runs the user constructor for one element and marks
    /// it customized. Classes construct via `new Ctor()` through
    /// the pending-node bridge, which establishes the class
    /// prototype at construction entry (A3.2); plain functions are
    /// called with the wrapper as this after the same
    /// establishment. A throwing constructor leaves the element in
    /// the spec's failed state: the pre-construction prototype is
    /// restored, the element is marked failed (never retried, no
    /// lifecycle callbacks), and the exception is reported through
    /// the engine's normal error reporting.</summary>
    private void UpgradeElement(BrowserDocument.Node node, CustomElementDefinition definition)
    {
        TraceCe($"upgrade ENTRY node={node.Id} tag='{node.Name}' def='{definition.Name}' attrs={node.Attributes.Count} children={node.Children.Count} customized={customizedElements.ContainsKey(node.Id)} failed={failedElementIds.Contains(node.Id)} inFlight={upgradingIds.Contains(node.Id)}");
        if (disposed || customizedElements.ContainsKey(node.Id) || failedElementIds.Contains(node.Id) || !upgradingIds.Add(node.Id))
        {
            TraceCe($"upgrade SKIP node={node.Id} tag='{node.Name}' def='{definition.Name}' disposed={disposed} customized={customizedElements.ContainsKey(node.Id)} failed={failedElementIds.Contains(node.Id)}");
            return;
        }
        try
        {
            if (disposed) return;
            var wrapper = WrapElement(node);
            IntPtr exception = IntPtr.Zero;
            if (definition.IsClass)
            {
                var entry = new PendingConstruction(node, definition);
                pendingConstructionStack.Push(entry);
                IntPtr constructed = IntPtr.Zero;
                try
                {
                    constructed = JSObjectCallAsConstructor(context, definition.Ctor, 0, IntPtr.Zero, out exception);
                }
                finally
                {
                    if (pendingConstructionStack.Count > 0 && ReferenceEquals(pendingConstructionStack.Peek(), entry))
                        pendingConstructionStack.Pop();
                }
                if (exception != IntPtr.Zero)
                {
                    if (entry.Served && entry.PreviousPrototype != IntPtr.Zero)
                        SetWrapperPrototype(wrapper, entry.PreviousPrototype);
                    failedElementIds.Add(node.Id);
                    TraceCe($"upgrade FAILED node={node.Id} tag='{node.Name}' def='{definition.Name}' kind=constructor-exception error={DescribeExceptionForTrace(exception)}");
                    scheduler.Errors.Add($"custom element '{definition.Name}' constructor: {ToManagedString(context, exception)}");
                    return;
                }
                if (disposed) return;
                if (!entry.Served)
                {
                    failedElementIds.Add(node.Id);
                    TraceCe($"upgrade FAILED node={node.Id} tag='{node.Name}' def='{definition.Name}' kind=not-served");
                    scheduler.Errors.Add($"custom element '{definition.Name}': constructor did not initialize the upgraded element.");
                    return;
                }
                // A3.3 (advisor finding B): the construction's
                // return value is inspected. A constructor that
                // returns a different object has not constructed
                // THIS element. Chrome for Testing 158 measured
                // (C:\dev\bprobe): no exception reaches page code
                // on either the createElement or the parser path;
                // the element is left uncustomized -- no lifecycle
                // callbacks, no retry on insertion -- the failed
                // state, as for a throwing constructor (Chrome's
                // two paths differ only in whether the class
                // prototype residue remains; NCT has one upgrade
                // path and rolls the prototype back, matching its
                // createElement outcome and NCT's throwing-
                // constructor shape). A primitive return lands in
                // the same failed state: measured (section 140),
                // the [[Construct]] result for a primitive-returning
                // derived constructor is an object other than the
                // wrapper (not the wrapper, not the primitive), so
                // this guard catches it -- NCT matches Chrome on
                // both return kinds.
                if (constructed != IntPtr.Zero && JSValueIsObject(context, constructed) && constructed != wrapper)
                {
                    if (entry.PreviousPrototype != IntPtr.Zero)
                        SetWrapperPrototype(wrapper, entry.PreviousPrototype);
                    failedElementIds.Add(node.Id);
                    TraceCe($"upgrade FAILED node={node.Id} tag='{node.Name}' def='{definition.Name}' kind=returned-different-object");
                    scheduler.Errors.Add($"custom element '{definition.Name}': constructor returned a different object; the element was not constructed.");
                    return;
                }
            }
            else
            {
                var previousPrototype = GetWrapperPrototype(wrapper);
                if (!EstablishCustomPrototype(wrapper, definition))
                {
                    // A3.3 (finding A): the legacy path fails the
                    // construction the same way -- the constructor
                    // is never invoked against the wrong prototype.
                    if (previousPrototype != IntPtr.Zero && GetWrapperPrototype(wrapper) != previousPrototype)
                        SetWrapperPrototype(wrapper, previousPrototype);
                    failedElementIds.Add(node.Id);
                    TraceCe($"upgrade FAILED node={node.Id} tag='{node.Name}' def='{definition.Name}' kind=establish-failed");
                    scheduler.Errors.Add($"custom element '{definition.Name}': failed to establish the custom prototype.");
                    return;
                }
                JSObjectCallAsFunction(context, definition.Ctor, wrapper, 0, IntPtr.Zero, out exception);
                if (exception != IntPtr.Zero)
                {
                    if (previousPrototype != IntPtr.Zero) SetWrapperPrototype(wrapper, previousPrototype);
                    failedElementIds.Add(node.Id);
                    TraceCe($"upgrade FAILED node={node.Id} tag='{node.Name}' def='{definition.Name}' kind=constructor-exception-legacy error={DescribeExceptionForTrace(exception)}");
                    scheduler.Errors.Add($"custom element '{definition.Name}' constructor: {ToManagedString(context, exception)}");
                    return;
                }
                if (disposed) return;
            }
            TraceCe($"upgrade SUCCESS node={node.Id} tag='{node.Name}' def='{definition.Name}' connected={IsEffectivelyConnected(node)}");
            customizedElements[node.Id] = definition;
            // T2c: an upgrade can associate a form-associated host
            // (parser-inserted into a form before its definition
            // registered).
            EvaluateFormAssociation(node);
            // Attributes already present replay as (name, null, value).
            foreach (var attribute in definition.ObservedAttributes)
            {
                var current = node.GetAttribute(attribute);
                if (current is not null) FireAttributeChanged(node, attribute, null, current);
            }
            if (IsEffectivelyConnected(node)) FireConnected(node);
        }
        finally { upgradingIds.Remove(node.Id); }
    }

    /// <summary>Calls one lifecycle method on an element's wrapper
    /// when present and callable; a throwing callback is reported
    /// through the engine's normal error reporting.</summary>
    private void CallLifecycleMethod(BrowserDocument.Node node, string method, IntPtr[] args)
    {
        if (disposed) return;
        if (!wrappers.TryGetValue(node.Id, out var wrapper)) return;
        var fn = GetNamedProp(context, wrapper, method);
        if (fn == IntPtr.Zero || !JSValueIsObject(context, fn) || !IsFunctionValue(context, fn)) return;
        var buffer = IntPtr.Zero;
        try
        {
            if (args.Length > 0)
            {
                buffer = Marshal.AllocHGlobal(IntPtr.Size * args.Length);
                for (int i = 0; i < args.Length; i++) Marshal.WriteIntPtr(buffer, i * IntPtr.Size, args[i]);
            }
            JSObjectCallAsFunction(context, fn, wrapper, (nuint)args.Length, buffer, out var ex);
            if (ex != IntPtr.Zero)
            {
                TraceCe($"lifecycle THREW node={node.Id} tag='{node.Name}' method={method} error={DescribeExceptionForTrace(ex)}");
                scheduler.Errors.Add($"{method}: {ToManagedString(context, ex)}");
            }
        }
        finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); }
    }

    private void FireConnected(BrowserDocument.Node node)
    {
        if (customizedElements.ContainsKey(node.Id))
        {
            TraceCe($"connectedCallback DELIVER node={node.Id} tag='{node.Name}'");
            CallLifecycleMethod(node, "connectedCallback", []);
        }
    }

    private void FireDisconnected(BrowserDocument.Node node)
    {
        if (customizedElements.ContainsKey(node.Id))
            CallLifecycleMethod(node, "disconnectedCallback", []);
    }

    private void FireAttributeChanged(BrowserDocument.Node node, string name, string? oldValue, string? newValue)
    {
        if (disposed || !customizedElements.TryGetValue(node.Id, out var definition)) return;
        if (!definition.ObservedAttributes.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase))) return;
        var reported = node.Namespace is null or "http://www.w3.org/1999/xhtml" ? name.ToLowerInvariant() : name;
        CallLifecycleMethod(node, "attributeChangedCallback",
        [
            MakeString(context, reported),
            oldValue is null ? JSValueMakeNull(context) : MakeString(context, oldValue),
            newValue is null ? JSValueMakeNull(context) : MakeString(context, newValue),
        ]);
    }

    /// <summary>Whether a node renders as connected: the light tree
    /// reaches the document, or the shadow tree's host does.</summary>
    private bool IsEffectivelyConnected(BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (current.Id == document.DocumentNode.Id) return true;
        var top = node;
        while (top.Parent is not null) top = top.Parent;
        return document.HostOf(top) is { } host && IsEffectivelyConnected(host);
    }
}

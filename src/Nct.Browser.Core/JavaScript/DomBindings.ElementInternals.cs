using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- form-associated custom elements (T2c) -------------------------------
    // attachInternals() + the ElementInternals interface for custom
    // elements that opt in with `static formAssociated = true`
    // (scorecard headline gap 10, seed gap batch-3 #3). Until this
    // step there was no attachInternals, no ElementInternals, and
    // no form-association machinery at all.
    //
    // Shape: the internals wrapper carries an ElementInternalsState
    // private (NOT a Target -- element receivers must not resolve
    // through it), resolved only behind the internalsWrapperHandles
    // identity gate (the T1 brand discipline: class-prototype
    // receivers carry non-GCHandle private bits that terminate the
    // process). Members are registered as real descriptors on the
    // adopted ElementInternals.prototype (the section-280 pattern),
    // dispatching through CallHostFunction by name.
    //
    // Covered: attachInternals (autonomous form-associated custom
    // hosts only, once-only), validity/validationMessage/
    // checkValidity/reportValidity(+invalid event)/setValidity,
    // setFormValue (stored; submitted with the owner form),
    // form/willValidate/labels/shadowRoot, formAssociatedCallback
    // (associate + disassociate + upgrade), formResetCallback (on
    // owner-form reset). Follow-ups, not this step: validation
    // blocking submission, new FormData(form) seeding (U11),
    // formDisabledCallback/formStateRestoreCallback, states,
    // aria-mixin reflections.
    private sealed class ElementInternalsState(DomBindings bindings, BrowserDocument.Node host)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument.Node Host = host;
        public bool ValueMissing, TypeMismatch, PatternMismatch, TooLong, TooShort, RangeUnderflow, RangeOverflow, StepMismatch, CustomError;
        public string Message = "";
        public string FormValue = "";
        public bool HasFormValue;
        public string? AssociatedFormId;
        public IntPtr Wrapper;
        public IntPtr ValidityObject;
    }

    private readonly Dictionary<string, ElementInternalsState> internalsByHost = new(StringComparer.Ordinal);
    private IntPtr internalsClass;
    private IntPtr elementInternalsInterfacePrototype;

    private static ElementInternalsState? InternalsTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as ElementInternalsState;
    }

    private void InstallElementInternalsInterface()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("ElementInternals"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        internalsClass = JSClassCreate(ref definition);
        MakeInterface("ElementInternals", IntPtr.Zero, InterfaceKind.Illegal);
        var objectProto = EvaluateFunction("(Object.prototype)");
        elementInternalsInterfacePrototype = AdoptClassPrototype(internalsClass, "ElementInternals", objectProto);
        DefineSymbolProperty(elementInternalsInterfacePrototype, "Symbol.toStringTag", MakeString(context, "ElementInternals"), writable: false, enumerable: false);
        DefinePrototypeAccessor(elementInternalsInterfacePrototype, "validity", MakeHostFunction("internalsValidityGet"));
        DefinePrototypeAccessor(elementInternalsInterfacePrototype, "validationMessage", MakeHostFunction("internalsValidationMessageGet"));
        DefinePrototypeAccessor(elementInternalsInterfacePrototype, "form", MakeHostFunction("internalsFormGet"));
        DefinePrototypeAccessor(elementInternalsInterfacePrototype, "willValidate", MakeHostFunction("internalsWillValidateGet"));
        DefinePrototypeAccessor(elementInternalsInterfacePrototype, "labels", MakeHostFunction("internalsLabelsGet"));
        DefinePrototypeAccessor(elementInternalsInterfacePrototype, "shadowRoot", MakeHostFunction("internalsShadowRootGet"));
        DefinePrototypeValue(elementInternalsInterfacePrototype, "checkValidity", MakeHostFunction("internalsCheckValidity"));
        DefinePrototypeValue(elementInternalsInterfacePrototype, "reportValidity", MakeHostFunction("internalsReportValidity"));
        DefinePrototypeValue(elementInternalsInterfacePrototype, "setValidity", MakeHostFunction("internalsSetValidity"));
        DefinePrototypeValue(elementInternalsInterfacePrototype, "setFormValue", MakeHostFunction("internalsSetFormValue"));
    }

    private static ElementInternalsState? InternalsOfChecked(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = internalsWrapperHandles.Contains(thisObject) ? InternalsTargetOf(thisObject) : null;
        if (state is null) exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation");
        return state;
    }

    private static bool ValidOf(ElementInternalsState state) =>
        !(state.ValueMissing || state.TypeMismatch || state.PatternMismatch || state.TooLong || state.TooShort
          || state.RangeUnderflow || state.RangeOverflow || state.StepMismatch || state.CustomError);

    private static IntPtr BuildValidityObject(IntPtr ctx, ElementInternalsState state)
    {
        var result = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        void SetFlag(string flagName, bool flagValue)
        {
            var jsName = JSStringCreateWithUTF8CString(flagName);
            JSObjectSetProperty(ctx, result, jsName, JSValueMakeBoolean(ctx, flagValue), 0, out _);
            JSStringRelease(jsName);
        }
        SetFlag("valueMissing", state.ValueMissing);
        SetFlag("typeMismatch", state.TypeMismatch);
        SetFlag("patternMismatch", state.PatternMismatch);
        SetFlag("tooLong", state.TooLong);
        SetFlag("tooShort", state.TooShort);
        SetFlag("rangeUnderflow", state.RangeUnderflow);
        SetFlag("rangeOverflow", state.RangeOverflow);
        SetFlag("stepMismatch", state.StepMismatch);
        SetFlag("customError", state.CustomError);
        SetFlag("valid", ValidOf(state));
        JSValueProtect(ctx, result);
        return result;
    }

    // ---- attachInternals ----------------------------------------------------
    private static IntPtr CallAttachInternals(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) { exception = MakeNamedErrorStatic(ctx, "TypeError", "attachInternals requires an element."); return JSValueMakeUndefined(ctx); }
        var bindings = target.Bindings;
        if (!bindings.customizedElements.TryGetValue(target.Node.Id, out var definition) || !definition.FormAssociated)
        { exception = MakeNamedErrorStatic(ctx, "NotSupportedError", "attachInternals requires a form-associated custom element."); return JSValueMakeUndefined(ctx); }
        if (bindings.internalsByHost.ContainsKey(target.Node.Id))
        { exception = MakeNamedErrorStatic(ctx, "NotSupportedError", "attachInternals has already been called for this element."); return JSValueMakeUndefined(ctx); }
        var state = new ElementInternalsState(bindings, target.Node);
        var handle = GCHandle.Alloc(state);
        var obj = JSObjectMake(ctx, bindings.internalsClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(ctx, obj);
        state.Wrapper = obj;
        bindings.internalsByHost[target.Node.Id] = state;
        DomBindings.internalsWrapperHandles.Add(obj);
        bindings.EvaluateFormAssociation(target.Node);
        return obj;
    }

    // ---- association --------------------------------------------------------
    private static bool IsFormOwnerCandidate(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } tag && tag.Equals("form", StringComparison.OrdinalIgnoreCase);

    private BrowserDocument.Node? OwnerFormOf(BrowserDocument.Node host)
    {
        var document = DocOfNode(host);
        var ownerAttr = host.GetAttribute("form");
        if (!string.IsNullOrEmpty(ownerAttr))
        {
            var candidate = document.GetById(ownerAttr);
            return candidate is not null && IsFormOwnerCandidate(candidate) ? candidate : null;
        }
        var current = host.Parent;
        while (current is not null && !IsFormOwnerCandidate(current)) current = current.Parent;
        return current;
    }

    private void EvaluateFormAssociation(BrowserDocument.Node host)
    {
        if (!internalsByHost.TryGetValue(host.Id, out var state)) return;
        var formId = OwnerFormOf(host)?.Id;
        if (state.AssociatedFormId == formId) return;
        state.AssociatedFormId = formId;
        BrowserDocument.Node? form = null;
        if (formId is not null) form = DocOfNode(host).GetById(formId);
        CallLifecycleMethod(host, "formAssociatedCallback",
            form is null ? [JSValueMakeNull(context)] : [WrapNode(form)]);
    }

    private void FireFormReset(BrowserDocument.Node form)
    {
        foreach (var state in internalsByHost.Values)
        {
            if (!string.Equals(state.AssociatedFormId, form.Id, StringComparison.Ordinal)) continue;
            var document = DocOfNode(state.Host);
            if (!ReferenceEquals(document.GetById(state.Host.Id), state.Host)) continue;
            CallLifecycleMethod(state.Host, "formResetCallback", []);
        }
    }

    // ---- ElementInternals members --------------------------------------------
    private IntPtr InternalsValidityGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.ValidityObject == IntPtr.Zero) state.ValidityObject = BuildValidityObject(ctx, state);
        return state.ValidityObject;
    }

    private IntPtr InternalsValidationMessageGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, state.Message);
    }

    private IntPtr InternalsFormGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (state.AssociatedFormId is not { } formId) return JSValueMakeNull(ctx);
        var form = bindings.DocOfNode(state.Host).GetById(formId);
        return form is null ? JSValueMakeNull(ctx) : bindings.WrapNode(form);
    }

    private IntPtr InternalsWillValidateGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, state.AssociatedFormId is not null && state.Host.GetAttribute("disabled") is null);
    }

    private IntPtr InternalsLabelsGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return state.Bindings.MakeNodeList([]);
    }

    private IntPtr InternalsShadowRootGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        var shadow = bindings.DocOfNode(state.Host).ShadowRootOf(state.Host);
        return shadow is null ? JSValueMakeNull(ctx) : bindings.WrapShadowRoot(shadow);
    }

    private IntPtr InternalsCheckValidity(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, ValidOf(state));
    }

    private IntPtr InternalsReportValidity(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (ValidOf(state)) return JSValueMakeBoolean(ctx, true);
        var bindings = state.Bindings;
        var invalid = new EventState { Type = "invalid", TargetNode = state.Host, Bindings = bindings, Bubbles = false, Cancelable = true };
        var handle = GCHandle.Alloc(invalid);
        var eventObject = JSObjectMake(ctx, bindings.eventClass, GCHandle.ToIntPtr(handle));
        bindings.DispatchEventObject(invalid, eventObject, honorBubbles: true);
        return JSValueMakeBoolean(ctx, false);
    }

    private IntPtr InternalsSetValidity(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        var flags = args.Length > 0 ? args[0] : IntPtr.Zero;
        bool Flag(string name) => flags != IntPtr.Zero && JSValueIsObject(ctx, flags) && JSValueToBoolean(ctx, GetNamedProp(ctx, flags, name));
        state.ValueMissing = Flag("valueMissing");
        state.TypeMismatch = Flag("typeMismatch");
        state.PatternMismatch = Flag("patternMismatch");
        state.TooLong = Flag("tooLong");
        state.TooShort = Flag("tooShort");
        state.RangeUnderflow = Flag("rangeUnderflow");
        state.RangeOverflow = Flag("rangeOverflow");
        state.StepMismatch = Flag("stepMismatch");
        state.CustomError = Flag("customError");
        state.Message = args.Length > 1 ? ToManagedString(ctx, args[1]) : "";
        if (state.ValidityObject != IntPtr.Zero) { JSValueUnprotect(ctx, state.ValidityObject); state.ValidityObject = IntPtr.Zero; }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr InternalsSetFormValue(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        var state = InternalsOfChecked(ctx, thisObject, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        state.FormValue = args.Length > 0 ? ToManagedString(ctx, args[0]) : "";
        state.HasFormValue = true;
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>The (host id, value) pairs the owner form's
    /// submission encodes (T2c): form-associated custom elements
    /// with a stored value join the host-collected pairs under
    /// their name attribute.</summary>
    public IReadOnlyList<(string HostId, string Value)> GetFormAssociatedValues(string formId)
    {
        var result = new List<(string, string)>();
        foreach (var state in internalsByHost.Values)
            if (state.HasFormValue && string.Equals(state.AssociatedFormId, formId, StringComparison.Ordinal))
                result.Add((state.Host.Id, state.FormValue));
        return result;
    }
}

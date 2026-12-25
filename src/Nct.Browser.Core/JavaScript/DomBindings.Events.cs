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

    // ---- MutationObserver ---------------------------------------------------

    private void InstallMutationObserver()
    {
        mutationObserverClass = CreateConstructibleClass("MutationObserver",
            [],
            [("observe", callObserverObserve, 0), ("disconnect", callObserverDisconnect, 0), ("takeRecords", callObserverTakeRecords, 0)],
            constructMutationObserver);
        // Evaluated factory (Event/Blob shape): JSObjectMakeConstructor
        // objects report typeof 'object' on this build (section 83),
        // which breaks Function.prototype.toString and the isNative
        // helpers transpiled bundles rely on. The MakeConstructor
        // object below only donates its .prototype linkage.
        mutationObserverCtorObject = JSObjectMakeConstructor(context, mutationObserverClass, constructMutationObserver);
        var mutationObserverFunc = EvaluateFunction("(function MutationObserver(callback) { if (!new.target) throw new TypeError(\"Constructor MutationObserver requires 'new' operator.\"); var o = __nctMakeMutationObserver(callback); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeMutationObserver", MakeHostFunction("makeCtor.MutationObserver", new CtorTarget(mutationObserverFunc, constructMutationObserver)));
        MigrateCtorToFactory(ref mutationObserverCtorObject, mutationObserverFunc, "MutationObserver", []);
        document.Mutated += OnDocumentMutated;
    }

    private static MutationObserverState? ObserverOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as MutationObserverState;
    }

    private static IntPtr ConstructMutationObserver(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var callback = count > 0 ? ReadArg(arguments, 0) : IntPtr.Zero;
        if (callback == IntPtr.Zero || !IsFunctionValue(ctx, callback)) return JSValueMakeUndefined(ctx);
        var state = new MutationObserverState(bindings, callback);
        var obj = JSObjectMake(ctx, bindings.mutationObserverClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, callback);
        JSValueProtect(ctx, obj);
        state.Wrapper = obj;
        bindings.mutationObservers.Add(state);
        return obj;
    }

    private static IntPtr CallObserverObserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = ObserverOf(thisObject);
        if (state is null || count < 1) return JSValueMakeUndefined(ctx);
        if (TargetOf(ReadArg(arguments, 0)) is not { } target) return JSValueMakeUndefined(ctx);
        var options = count > 1 ? ReadArg(arguments, 1) : IntPtr.Zero;
        state.Bindings.AddRegistration(state, target.Node, options, ctx, ref exception);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallObserverDisconnect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = ObserverOf(thisObject);
        if (state is null) return JSValueMakeUndefined(ctx);
        state.Registrations.Clear();
        state.Pending.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallObserverTakeRecords(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = ObserverOf(thisObject);
        if (state is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var records = state.Pending.Select(state.Bindings.MakeMutationRecord).ToArray();
        state.Pending.Clear();
        return state.Bindings.MakeArray(records);
    }

    private void AddRegistration(MutationObserverState state, BrowserDocument.Node target, IntPtr options, IntPtr ctx, ref IntPtr exception)
    {
        var reg = new MutationRegistration { Target = target };
        if (options != IntPtr.Zero && JSValueIsObject(ctx, options))
        {
            bool Bool(string name) => JSValueToBoolean(ctx, GetNamedProp(ctx, options, name));
            reg.ChildList = Bool("childList");
            reg.Attributes = Bool("attributes");
            reg.CharacterData = Bool("characterData");
            reg.Subtree = Bool("subtree");
            reg.AttributeOldValue = Bool("attributeOldValue");
            reg.CharacterDataOldValue = Bool("characterDataOldValue");
            var filter = GetNamedProp(ctx, options, "attributeFilter");
            if (filter != IntPtr.Zero && JSValueIsObject(ctx, filter))
            {
                var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, filter, "length"), out _);
                reg.AttributeFilter = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < length; i++)
                    if (ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, filter, (uint)i, out _)) is { } name) reg.AttributeFilter.Add(name);
            }
            // The spec's implications: oldValue/filter options imply
            // their observation type.
            if (reg.AttributeOldValue || reg.AttributeFilter is not null) reg.Attributes = true;
            if (reg.CharacterDataOldValue) reg.CharacterData = true;
        }
        if (!reg.ChildList && !reg.Attributes && !reg.CharacterData)
        {
            exception = MakeNamedError("TypeError", "observe requires at least one of childList, attributes, characterData");
            return;
        }
        state.Registrations.RemoveAll(r => ReferenceEquals(r.Target, target));
        state.Registrations.Add(reg);
    }

    private void OnDocumentMutated(BrowserMutation mutation)
    {
        if (disposed || mutationObservers.Count == 0) return;
        List<PendingMutation>? candidates = null;
        switch (mutation.Kind)
        {
            case "move":
            case "detach":
                if (mutation.OldParentId is { } oldId && document.GetById(oldId) is { } oldParent && document.GetById(mutation.NodeId) is { } moved)
                {
                    var siblings = oldParent.Children;
                    BrowserDocument.Node? prev = mutation.OldIndex is { } oi && oi > 0 && oi - 1 < siblings.Count ? siblings[oi - 1] : null;
                    BrowserDocument.Node? next = mutation.OldIndex is { } oj && oj >= 0 && oj < siblings.Count ? siblings[oj] : null;
                    (candidates ??= []).Add(new("childList", oldParent, [], [moved], prev, next, null, null));
                }
                if (mutation.Kind == "move" && mutation.NewParentId is { } newId && document.GetById(newId) is { } newParent && document.GetById(mutation.NodeId) is { } added)
                {
                    var siblings = newParent.Children;
                    BrowserDocument.Node? prev = mutation.NewIndex is { } ni && ni > 0 && ni - 1 < siblings.Count ? siblings[ni - 1] : null;
                    BrowserDocument.Node? next = mutation.NewIndex is { } nj && nj >= 0 && nj + 1 < siblings.Count ? siblings[nj + 1] : null;
                    (candidates ??= []).Add(new("childList", newParent, [added], [], prev, next, null, null));
                }
                break;
            case "attribute":
                if (document.GetById(mutation.NodeId) is { } el)
                    (candidates ??= []).Add(new("attributes", el, [], [], null, null, mutation.Attribute, mutation.OldValue));
                break;
            case "text":
                if (document.GetById(mutation.NodeId) is { } text)
                    (candidates ??= []).Add(new("characterData", text, [], [], null, null, null, mutation.OldValue));
                break;
        }
        if (candidates is null) return;
        foreach (var state in mutationObservers.ToArray())
        {
            if (state.Registrations.Count == 0) continue;
            foreach (var candidate in candidates)
            {
                var matched = false;
                var wantsOld = false;
                foreach (var reg in state.Registrations)
                {
                    if (!RegistrationMatches(reg, candidate)) continue;
                    matched = true;
                    if (candidate.Type == "attributes" && reg.AttributeOldValue) wantsOld = true;
                    if (candidate.Type == "characterData" && reg.CharacterDataOldValue) wantsOld = true;
                }
                if (!matched) continue;
                if (state.Pending.Count == 0) QueueMutationDelivery(state);
                state.Pending.Add(wantsOld ? candidate : candidate with { OldValue = null });
            }
        }
    }

    private static bool RegistrationMatches(MutationRegistration reg, PendingMutation candidate)
    {
        var typeOk = candidate.Type switch
        {
            "childList" => reg.ChildList,
            "attributes" => reg.Attributes && (reg.AttributeFilter is null || (candidate.AttributeName is not null && reg.AttributeFilter.Contains(candidate.AttributeName))),
            "characterData" => reg.CharacterData,
            _ => false,
        };
        if (!typeOk) return false;
        if (ReferenceEquals(reg.Target, candidate.Target)) return true;
        if (!reg.Subtree) return false;
        for (var node = candidate.Target.Parent; node is not null; node = node.Parent)
            if (ReferenceEquals(node, reg.Target)) return true;
        return false;
    }

    private void QueueMutationDelivery(MutationObserverState state)
    {
        if (state.DeliveryQueued) return;
        // Delivery rides the same native microtask path as
        // queueMicrotask (Workstream A), so observer delivery inherits
        // the scheduling fix. If the enqueue fails (no shim, disposed
        // context) the flag stays down and a later mutation retries.
        var deliver = MakeHostFunction("mutationDeliver", state);
        if (EnqueueNativeMicrotask(deliver))
        {
            state.DeliveryQueued = true;
            return;
        }
        // Fallback (stock JavaScriptCore only — the limited development
        // configuration): deliver through the installed queueMicrotask
        // function, as before the native path. Without this, observer
        // delivery never runs where the shim export is absent and
        // DeliveryQueued stays down. On a custom build the fallback is
        // not used: a missing enqueue export there is the capability
        // failure recorded at install, not a degradation trigger.
        if (CustomJscPresent || queueMicrotaskFunction == IntPtr.Zero) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, deliver);
            JSObjectCallAsFunction(context, queueMicrotaskFunction, JSContextGetGlobalObject(context), 1, buffer, out _);
            state.DeliveryQueued = true;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private IntPtr DeliverMutations(IntPtr ctx, HostFunction host)
    {
        if (host.State is not MutationObserverState state || state.Pending.Count == 0) return JSValueMakeUndefined(ctx);
        var pending = state.Pending.ToArray();
        state.Pending.Clear();
        state.DeliveryQueued = false;
        var records = MakeArray(pending.Select(MakeMutationRecord).ToArray());
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, records);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, state.Wrapper);
            JSObjectCallAsFunction(ctx, state.Callback, state.Wrapper, 2, buffer, out var ex);
            if (ex != IntPtr.Zero) scheduler.Errors.Add($"MutationObserver callback: {ToManagedString(ctx, ex)}");
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr MakeMutationRecord(PendingMutation pending)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "type", MakeString(context, pending.Type));
        SetProp(obj, "target", WrapObservedNode(pending.Target));
        SetProp(obj, "addedNodes", MakeArray(pending.Added.Select(WrapObservedNode).ToArray()));
        SetProp(obj, "removedNodes", MakeArray(pending.Removed.Select(WrapObservedNode).ToArray()));
        SetProp(obj, "previousSibling", pending.PreviousSibling is null ? JSValueMakeNull(context) : WrapObservedNode(pending.PreviousSibling));
        SetProp(obj, "nextSibling", pending.NextSibling is null ? JSValueMakeNull(context) : WrapObservedNode(pending.NextSibling));
        SetProp(obj, "attributeName", pending.AttributeName is null ? JSValueMakeNull(context) : MakeString(context, pending.AttributeName));
        SetProp(obj, "attributeNamespace", JSValueMakeNull(context));
        SetProp(obj, "oldValue", pending.OldValue is null ? JSValueMakeNull(context) : MakeString(context, pending.OldValue));
        return obj;
    }

    /// <summary>A record's node reference: the live wrapper, or null
    /// when the node's branch has been released since the mutation
    /// (ordinary detaches keep their wrappers and stay referenceable,
    /// as the spec requires).</summary>
    private IntPtr WrapObservedNode(BrowserDocument.Node node) =>
        document.GetById(node.Id) is null ? JSValueMakeNull(context) : WrapNode(node);

    // ---- events -----------------------------------------------------------------

    private static AttrState? AttrStateOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return (GCHandle.FromIntPtr(priv).Target as AttrHolder)?.State;
    }

    private static MqlState? MqlOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return (GCHandle.FromIntPtr(priv).Target as MqlHolder)?.State;
    }

    private static EventState? EventStateOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return (EventState)GCHandle.FromIntPtr(priv).Target!;
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] EventValues() =>
    [
        ("type", getEventType, null, 2),
        ("target", getEventTarget, null, 2),
        ("currentTarget", getEventCurrentTarget, null, 2),
        ("detail", getEventDetail, null, 2),
        ("eventPhase", getEventPhase, null, 2),
        ("bubbles", getEventBubbles, null, 2),
        ("cancelable", getEventCancelable, null, 2),
        ("defaultPrevented", getEventDefaultPrevented, null, 2),
        ("composed", getEventComposed, null, 2),
        // F2: legacy returnValue (read false-when-canceled, write
        // false prevents) and the srcElement target alias.
        // G3: settable entries carry attributes 0, not the
        // read-only 2 the getters use -- JSC never calls a
        // class-table setter on a read-only static value (the
        // returnValue write never fired until this fix).
        ("returnValue", getEventReturnValue, setEventReturnValue, 0),
        ("srcElement", getEventTarget, null, 2),
        // G3: legacy cancelBubble (the stop-propagation flag,
        // settable to true only).
        ("cancelBubble", getEventCancelBubble, setEventCancelBubble, 0)
    ];

    private (string, CallAsFunctionCallback, uint)[] EventFunctions() =>
    [
        ("preventDefault", callPreventDefault, 0),
        ("stopPropagation", callStopPropagation, 0),
        ("stopImmediatePropagation", callStopImmediatePropagation, 0),
        ("composedPath", callComposedPath, 0),
        // G3: legacy initializer (createEvent's companion).
        ("initEvent", callInitEvent, 3),
        // G3: the legacy per-kind initializers the boot
        // polyfills still call (kevlar: initCustomEvent).
        ("initCustomEvent", callInitCustomEvent, 4),
        ("initUIEvent", callInitUIEvent, 5),
        ("initMouseEvent", callInitMouseEvent, 15)
    ];

    private static IntPtr GetEventType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, EventStateOf(obj)?.Type ?? "");
    }

    private static IntPtr GetEventPhase(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, EventStateOf(obj)?.Phase ?? 0);
    }

    private static IntPtr CallStopImmediatePropagation(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (EventStateOf(thisObject) is { } state) { state.Stopped = true; state.StoppedImmediate = true; }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetEventTarget(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        if (state.TargetObject != IntPtr.Zero) return state.TargetObject;
        if (state.TargetNode is null) return JSValueMakeNull(ctx);
        // The bindings instance is reachable through any wrapper's target; event
        // objects are only created by DispatchEvent, which stores it on the state.
        return state.Bindings!.WrapNode(state.TargetNode);
    }

    private static IntPtr GetEventCurrentTarget(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        if (state.CurrentObject != IntPtr.Zero) return state.CurrentObject;
        if (state.CurrentNode is null) return JSValueMakeNull(ctx);
        return state.Bindings!.WrapNode(state.CurrentNode);
    }

    private static IntPtr CallPreventDefault(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: no effect when the event is not cancelable.
        if (EventStateOf(thisObject) is { } state && state.Cancelable) state.Prevented = true;
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetEventCancelBubble(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return JSValueMakeBoolean(ctx, state is not null && (state.Stopped || state.StoppedImmediate));
    }

    private static bool SetEventCancelBubble(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: setting true sets the stop-propagation flag; false
        // is ignored, including mid-propagation.
        if (EventStateOf(obj) is { } state && JSValueToBoolean(ctx, value)) state.Stopped = true;
        return true;
    }

    private static IntPtr CallInitCustomEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: initCustomEvent(type, bubbles, cancelable, detail).
        // G6: the type parameter is mandatory (a zero-argument
        // call throws TypeError) and an absent detail defaults
        // to null, not undefined (CustomEvent.html).
        if (EventStateOf(thisObject) is { } state)
        {
            if (count < 1)
            {
                if (state.Bindings is { } bindings)
                    exception = bindings.MakeNamedError("TypeError", "Failed to execute 'initCustomEvent' on 'CustomEvent': 1 argument required, but only 0 present.");
                return JSValueMakeUndefined(ctx);
            }
            state.Type = ToManagedString(ctx, ReadArg(arguments, 0));
            if (count >= 2) state.Bubbles = JSValueToBoolean(ctx, ReadArg(arguments, 1));
            if (count >= 3) state.Cancelable = JSValueToBoolean(ctx, ReadArg(arguments, 2));
            if (count >= 4)
            {
                state.Detail = ReadArg(arguments, 3);
                if (state.Detail != IntPtr.Zero) JSValueProtect(ctx, state.Detail);
            }
            else
            {
                state.Detail = JSValueMakeNull(ctx);
                JSValueProtect(ctx, state.Detail);
            }
            state.Prevented = false;
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallInitUIEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: initUIEvent(type, bubbles, cancelable, view, detail).
        if (EventStateOf(thisObject) is { } state)
        {
            if (count >= 1) state.Type = ToManagedString(ctx, ReadArg(arguments, 0));
            if (count >= 2) state.Bubbles = JSValueToBoolean(ctx, ReadArg(arguments, 1));
            if (count >= 3) state.Cancelable = JSValueToBoolean(ctx, ReadArg(arguments, 2));
            if (count >= 5) state.DetailNumber = JSValueToNumber(ctx, ReadArg(arguments, 4), out _);
            state.Prevented = false;
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallInitMouseEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: initMouseEvent(type, bubbles, cancelable, view,
        // detail, screenX, screenY, clientX, clientY, ctrlKey,
        // altKey, shiftKey, metaKey, button, relatedTarget).
        if (EventStateOf(thisObject) is { } state)
        {
            if (count >= 1) state.Type = ToManagedString(ctx, ReadArg(arguments, 0));
            if (count >= 2) state.Bubbles = JSValueToBoolean(ctx, ReadArg(arguments, 1));
            if (count >= 3) state.Cancelable = JSValueToBoolean(ctx, ReadArg(arguments, 2));
            if (count >= 5) state.DetailNumber = JSValueToNumber(ctx, ReadArg(arguments, 4), out _);
            if (count >= 6) state.ScreenX = JSValueToNumber(ctx, ReadArg(arguments, 5), out _);
            if (count >= 7) state.ScreenY = JSValueToNumber(ctx, ReadArg(arguments, 6), out _);
            if (count >= 8) state.ClientX = JSValueToNumber(ctx, ReadArg(arguments, 7), out _);
            if (count >= 9) state.ClientY = JSValueToNumber(ctx, ReadArg(arguments, 8), out _);
            if (count >= 10) state.CtrlKey = JSValueToBoolean(ctx, ReadArg(arguments, 9));
            if (count >= 11) state.AltKey = JSValueToBoolean(ctx, ReadArg(arguments, 10));
            if (count >= 12) state.ShiftKey = JSValueToBoolean(ctx, ReadArg(arguments, 11));
            if (count >= 13) state.MetaKey = JSValueToBoolean(ctx, ReadArg(arguments, 12));
            if (count >= 14) state.Button = (int)JSValueToNumber(ctx, ReadArg(arguments, 13), out _);
            if (count >= 15) state.RelatedTargetValue = ReadArg(arguments, 14);
            state.Prevented = false;
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallInitEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: legacy initializer (DOM Level 3): type, bubbles,
        // cancelable, and the canceled flag is unset.
        if (EventStateOf(thisObject) is { } state)
        {
            if (count >= 1) state.Type = ToManagedString(ctx, ReadArg(arguments, 0));
            if (count >= 2) state.Bubbles = JSValueToBoolean(ctx, ReadArg(arguments, 1));
            if (count >= 3) state.Cancelable = JSValueToBoolean(ctx, ReadArg(arguments, 2));
            // G3: initialization clears the canceled AND stop
            // flags (Chrome-measured: initEvent resets a
            // cancelBubble=true write).
            state.Prevented = false;
            state.Stopped = false;
            state.StoppedImmediate = false;
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetEventReturnValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, !(EventStateOf(obj)?.Prevented ?? false));
    }

    private static bool SetEventReturnValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // G3: a false returnValue is preventDefault, so it honors
        // cancelability the same way.
        if (EventStateOf(obj) is { } state && state.Cancelable && !JSValueToBoolean(ctx, value)) state.Prevented = true;
        return true;
    }

    private static IntPtr CallStopPropagation(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (EventStateOf(thisObject) is { } state) state.Stopped = true;
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Resolves the receiver of a migrated EventTarget
    /// operation to its bucket in the ONE listener registry (Agenda
    /// A, A2; advisor Q3 — no second registry, no special
    /// page-facing dispatch path): the global object reads through
    /// the same registry as every node, under the window bucket.
    /// Brand is private data, never the prototype chain (the A0
    /// brand rule): a node wrapper brands by its Target, a detached
    /// document by its state, a standalone target by its state, the
    /// global by identity. Anything else — a plain object, a forged
    /// Object.create(EventTarget.prototype) — resolves to null and
    /// the operation throws Illegal invocation.</summary>
    private static EventTargetReceiver? ResolveEventTargetReceiver(IntPtr ctx, IntPtr thisObject)
    {
        if (thisObject == IntPtr.Zero) return null;
        if (thisObject == JSContextGetGlobalObject(ctx))
        {
            var bindings = BindingsForContext(ctx);
            return bindings is null ? null : new EventTargetReceiver(bindings, WindowListenerKey, thisObject, null);
        }
        if (SafeTargetOf(thisObject) is { } target)
            return new EventTargetReceiver(target.Bindings, target.Bindings.ControlKeyOf(target), thisObject, target.Node);
        if (DetachedStateOf(thisObject) is { } detached)
            return new EventTargetReceiver(detached.Bindings, "#doc-" + detached.Key, thisObject, null);
        if (EventTargetStateOf(thisObject) is { } standalone)
            return new EventTargetReceiver(standalone.Bindings, standalone.Key, thisObject, null);
        // Web Animations targets carry their state in private data; the
        // IsObject guard keeps the receiver validation total (a primitive
        // thisObject would fault inside JavaScriptCore on GetPrivate).
        if (JSValueIsObject(ctx, thisObject))
        {
            AnimationTarget? animation = null;
            try { animation = AnimationTargetOf(thisObject); } catch (InvalidCastException) { }
            if (animation is not null)
                return new EventTargetReceiver(animation.Bindings, animation.Bindings.AnimationListenerKey(animation), thisObject, null);
        }
        if (IdbTargetOf(ctx, thisObject) is { } idb)
            return new EventTargetReceiver(idb.Bindings, idb.Key, thisObject, null);
        return null;
    }

    private static IntPtr CallAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var receiver = ResolveEventTargetReceiver(ctx, thisObject);
        if (receiver is null)
        {
            if (BindingsForContext(ctx) is { } owner)
                exception = owner.MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        if (count >= 2)
        {
            var (capture, once) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            receiver.Bindings.AddListener(receiver.Key, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture, once);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var receiver = ResolveEventTargetReceiver(ctx, thisObject);
        if (receiver is null)
        {
            if (BindingsForContext(ctx) is { } owner)
                exception = owner.MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        if (count >= 2)
        {
            var (capture, _) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            receiver.Bindings.RemoveListener(receiver.Key, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture);
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>The addEventListener options argument: a boolean is
    /// the capture flag; an object carries capture/once/passive.
    /// passive is accepted and ignored — no default action in this
    /// subset is cancelable by a passive-sensitive path.</summary>
    private static (bool Capture, bool Once) ParseListenerOptions(IntPtr ctx, IntPtr options)
    {
        if (options == IntPtr.Zero || JSValueIsUndefined(ctx, options) || JSValueIsNull(ctx, options)) return (false, false);
        if (!JSValueIsObject(ctx, options)) return (JSValueToBoolean(ctx, options), false);
        return (JSValueToBoolean(ctx, GetNamedProp(ctx, options, "capture")),
                JSValueToBoolean(ctx, GetNamedProp(ctx, options, "once")));
    }

    /// <summary>Delivers an event object to the window bucket's
    /// listeners, at-target phase (the migrated dispatchEvent with
    /// the global as receiver). The event's target reads as the
    /// document, matching DispatchWindowEvent's lifecycle delivery.
    /// Returns whether the default was prevented.</summary>
    private bool DispatchAtWindow(EventState state, IntPtr eventObject)
    {
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue(state.Type, out var list) || list.Count == 0)
            return state.Prevented;
        state.TargetNode ??= document.DocumentNode;
        state.CurrentNode = document.DocumentNode;
        state.CurrentObject = IntPtr.Zero;
        state.Phase = 2;
        // G3: window listeners see window.event (the document
        // is never shadow-encapsulated).
        PushWindowEvent(eventObject, document.DocumentNode);
        var callArgs = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(callArgs, eventObject);
            var global = JSContextGetGlobalObject(context);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(WindowListenerKey, state.Type, entry.Function, entry.Capture);
                var ex = InvokeListener(entry.Function, global, callArgs);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
            // The window's event-handler IDL attribute runs where the
            // window listeners run, after them.
            RunEventHandler(WindowListenerKey, state.Type, global, callArgs, state);
        }
        finally { Marshal.FreeHGlobal(callArgs); state.Phase = 0; state.CurrentNode = null; PopWindowEvent(); }
        return state.Prevented;
    }

    /// <summary>Delivers an event object to a non-node target's own
    /// listeners (a standalone EventTarget, a detached document):
    /// at-target phase, every listener in registration order,
    /// capture and bubble alike — the at-target rule DeliverTo
    /// applies at a node target. The event's target and
    /// currentTarget read as the receiver object itself.</summary>
    private bool DispatchAtSelf(EventState state, IntPtr eventObject, IntPtr self, string key)
    {
        if (!listeners.TryGetValue(key, out var byType) || !byType.TryGetValue(state.Type, out var list) || list.Count == 0)
            return state.Prevented;
        state.TargetObject = self;
        state.CurrentObject = self;
        state.CurrentNode = null;
        state.Phase = 2;
        // G3: standalone targets always expose window.event (no
        // node means no shadow encapsulation).
        PushWindowEvent(eventObject, null);
        var callArgs = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(callArgs, eventObject);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(key, state.Type, entry.Function, entry.Capture);
                var ex = InvokeListener(entry.Function, self, callArgs);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(callArgs); state.Phase = 0; state.CurrentObject = IntPtr.Zero; PopWindowEvent(); }
        return state.Prevented;
    }

    /// <summary>Fires an event at the window itself (lifecycle events).
    /// The event's target reads as the document, as it does for load in
    /// browsers. Returns true when a listener called preventDefault.</summary>
    internal bool DispatchWindowEvent(string type)
    {
        List<ListenerEntry>? listenerList = null;
        if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue(type, out var found) && found.Count > 0)
            listenerList = found;
        if (listenerList is null && !eventHandlers.ContainsKey(HandlerKey(WindowListenerKey, type))) return false;
        var state = new EventState { Type = type, TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            var global = JSContextGetGlobalObject(context);
            if (listenerList is not null)
            {
                foreach (var entry in listenerList.ToArray())
                {
                    if (entry.Once) RemoveListener(WindowListenerKey, type, entry.Function, entry.Capture);
                    var ex = InvokeListener(entry.Function, global, args);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                    if (state.StoppedImmediate) break;
                }
            }
            RunEventHandler(WindowListenerKey, type, global, args, state);
        }
        finally { Marshal.FreeHGlobal(args); }
        return state.Prevented;
    }

    private void AddListener(string nodeId, string type, IntPtr function, bool capture = false, bool once = false)
    {
        // A non-object listener (null, undefined, a boolean, a
        // number) can never be called back; storing it would pass
        // an immediate to JSObjectCallAsFunction at dispatch and
        // fault inside JavaScriptCore (same family as
        // IsFunctionValue above). WebIDL ignores a null listener;
        // other primitives are dropped here rather than stored.
        if (!JSValueIsObject(context, function)) return;
        if (!listeners.TryGetValue(nodeId, out var byType)) listeners[nodeId] = byType = new(StringComparer.Ordinal);
        if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
        if (list.Any(e => e.Function == function && e.Capture == capture)) return;
        JSValueProtect(context, function);
        list.Add(new ListenerEntry(function, capture, once));
    }

    private void RemoveListener(string nodeId, string type, IntPtr function, bool capture = false)
    {
        if (!listeners.TryGetValue(nodeId, out var byType) || !byType.TryGetValue(type, out var list)) return;
        var index = list.FindIndex(e => e.Function == function && e.Capture == capture);
        if (index < 0) return;
        list.RemoveAt(index);
        JSValueUnprotect(context, function);
    }

    /// <summary>Invokes one registered listener. A plain function is
    /// called with the target as this; an EventListener object gets
    /// its handleEvent called with the object as this (lit-html
    /// registers its template event parts this way — a plain
    /// JSObjectCallAsFunction on the object itself silently never
    /// runs). Returns the thrown exception, if any.</summary>
    private IntPtr InvokeListener(IntPtr function, IntPtr thisArg, IntPtr args)
    {
        IntPtr target = function;
        IntPtr self = thisArg;
        if (!IsFunctionValue(context, function))
        {
            var handler = function != IntPtr.Zero && JSValueIsObject(context, function)
                ? GetNamedProp(context, function, "handleEvent")
                : IntPtr.Zero;
            if (handler == IntPtr.Zero || !IsFunctionValue(context, handler)) return IntPtr.Zero;
            target = handler;
            self = function;
        }
        JSObjectCallAsFunction(context, target, self, 1, args, out var ex);
        return ex;
    }

    internal bool DispatchEvent(BrowserDocument.Node target, string type, bool composed = false)
    {
        // F2: internal click dispatches (.click(), bridge taps) are
        // PointerEvent clicks per UI Events, so they activate.
        var state = new EventState { Type = type, TargetNode = target, Bindings = this, Bubbles = true, Cancelable = true, Composed = composed, Kind = type == "click" ? "PointerEvent" : "Event" };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        var result = DispatchEventObject(state, eventObject, honorBubbles: false);
        if (!disposed && type == "DOMContentLoaded" && target == document.DocumentNode) ScanMediaElementsForSelection();
        return result;
    }

    /// <summary>Queues an engine-side transition/animation completion
    /// event: posted to the page scheduler (never dispatched inline,
    /// so frame-turn sampling cannot reenter script), built on the
    /// dedicated interface class with constructor-shaped state so
    /// the interface reads back genuinely. transitionend and
    /// animationend bubble per spec and are not cancelable.</summary>
    internal void PostTransitionEnd(BrowserDocument.Node target, string propertyName, double elapsedSeconds)
    {
        PostCompletionEvent(target, "transitionend", "TransitionEvent", propertyName, "", elapsedSeconds);
    }

    internal void PostAnimationEnd(BrowserDocument.Node target, string animationName, double elapsedSeconds)
    {
        PostCompletionEvent(target, "animationend", "AnimationEvent", "", animationName, elapsedSeconds);
    }

    private void PostCompletionEvent(BrowserDocument.Node target, string type, string kind, string propertyName, string animationName, double elapsedSeconds)
    {
        var state = new EventState { Type = type, TargetNode = target, Bindings = this, Bubbles = true, Cancelable = false, Kind = kind, PropertyName = propertyName, AnimationName = animationName, ElapsedTime = elapsedSeconds, PseudoElement = "" };
        scheduler.Post(() =>
        {
            if (disposed) return;
            var obj = NewEventObject(context, kind, state);
            JSValueProtect(context, obj);
            try { DispatchEventObject(state, obj, honorBubbles: true); }
            finally { JSValueUnprotect(context, obj); }
        });
    }

    /// <summary>Delivers an event object to listeners along the
    /// target's ancestor chain. Internal dispatches always bubble
    /// (the historical behavior the page pipeline relies on);
    /// page-constructed events dispatched through dispatchEvent
    /// honor their bubbles flag. Returns whether the default was
    /// prevented.</summary>
    private bool DispatchEventObject(EventState state, IntPtr eventObject, bool honorBubbles)
    {
        var target = state.TargetNode;
        if (target is null) return state.Prevented;
        var path = BuildDispatchPath(target, state.Composed);
        // F2: activation target selection + legacy-pre-activation
        // run before any listener (whatwg/dom dispatch steps
        // 5-12). The event target is captured here: a nested
        // redispatch during post-click handling re-targets the
        // shared state, and the outer activation must still run
        // against the original target.
        var eventTarget = target;
        var activationTarget = SelectActivationTarget(this, state, path);
        var preChecked = false;
        List<(BrowserDocument.Node Mate, bool Was)>? preGroup = null;
        if (activationTarget is not null && IsCheckable(activationTarget))
        {
            preChecked = GetChecked(activationTarget);
            preGroup = [];
            foreach (var mate in RadioGroup(activationTarget)) preGroup.Add((mate, GetChecked(mate)));
            ToggleChecked(activationTarget);
        }
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            // Capture: window first, then root down to the
            // target's parent. Runs even for non-bubbling
            // events, as in browsers; only the bubble phase
            // honors the bubbles flag.
            state.Phase = 1;
            if (!state.Stopped) DeliverToWindow(state, args, capture: true);
            for (int i = path.Count - 1; i >= 1 && !state.Stopped; i--)
                DeliverTo(path[i], state, args, capture: true);
            // Target: every listener in registration order,
            // capture and bubble alike.
            state.Phase = 2;
            if (!state.Stopped) DeliverTo(target, state, args, capture: null);
            // Bubble: parent up to the root and back to the
            // window, entered only when it runs (G3: a
            // non-bubbling event never sits in phase 3,
            // matching the post-click state pins).
            if (!state.Stopped && (!honorBubbles || state.Bubbles))
            {
                state.Phase = 3;
                for (int i = 1; i < path.Count && !state.Stopped; i++)
                    DeliverTo(path[i], state, args, capture: false);
                if (!state.Stopped) DeliverToWindow(state, args, capture: false);
            }
            // G3: post-invocation cleanup runs before activation
            // behavior (whatwg/dom dispatch step 14, Chrome-measured):
            // phase back to NONE, currentTarget cleared, and the
            // stop flags unset, so the event reads post-dispatch
            // state in post-click handlers. The composed path
            // already gates on phase, and target/srcElement are
            // retained.
            state.Phase = 0;
            state.CurrentNode = null;
            state.CurrentObject = IntPtr.Zero;
            state.Stopped = false;
            state.StoppedImmediate = false;
            // F2: activation / legacy-canceled-activation run after
            // listeners (whatwg/dom dispatch step 12). The
            // captured original target feeds label forwarding: it
            // must not see a nested redispatch's re-targeting.
            if (activationTarget is not null)
            {
                // F3: capture the click point for an image-button
                // activation before the behavior runs (FormData
                // reads it as name.x/name.y).
                if (!state.Prevented) NoteImageClickCoords(activationTarget, state.ClientX, state.ClientY);
                if (!state.Prevented) RunActivationBehavior(activationTarget, eventTarget);
                else if (IsCheckable(activationTarget)) RunLegacyCanceledActivation(activationTarget, preChecked, preGroup ?? []);
            }
        }
        finally { Marshal.FreeHGlobal(args); state.Phase = 0; state.CurrentNode = null; }
        return state.Prevented;
    }

    // G3: window.event lifecycle. The global carries an own
    // "event" property (installed undefined at setup). While a
    // node's listeners run, it reads the event being delivered
    // — or undefined when the current target sits inside a
    // shadow tree (the disjoint rule the event-global lane
    // measures). Outside delivery the resting value stands
    // (undefined unless page script wrote it). Nesting stacks.
    private readonly Stack<IntPtr> windowEventStack = new();

    private bool IsShadowEncapsulated(BrowserDocument.Node? node)
    {
        for (var n = node; n is not null; n = n.Parent)
            if (Classify(n).IsShadowRoot) return true;
        return false;
    }

    private void PushWindowEvent(IntPtr eventObject, BrowserDocument.Node? currentTarget)
    {
        var global = JSContextGetGlobalObject(context);
        var previous = GetNamedProp(context, global, "event");
        if (previous != IntPtr.Zero) JSValueProtect(context, previous);
        windowEventStack.Push(previous);
        var visible = currentTarget is not null && IsShadowEncapsulated(currentTarget)
            ? JSValueMakeUndefined(context)
            : eventObject;
        SetProp(context, global, "event", visible);
    }

    private void PopWindowEvent()
    {
        var global = JSContextGetGlobalObject(context);
        var previous = windowEventStack.Count > 0 ? windowEventStack.Pop() : IntPtr.Zero;
        SetProp(context, global, "event", previous != IntPtr.Zero ? previous : JSValueMakeUndefined(context));
        if (previous != IntPtr.Zero) JSValueUnprotect(context, previous);
    }

    /// <summary>Builds the propagation path (whatwg/dom event
    /// path): target up through parents, hopping each shadow
    /// root to its host while the event is composed; a
    /// non-composed event stops at its shadow root. G3: the
    /// shadow-tree lanes (event dispatched inside/outside)
    /// need the composed hop -- without it a composed
    /// shadow dispatch never reaches the host.</summary>
    private List<BrowserDocument.Node> BuildDispatchPath(BrowserDocument.Node target, bool composed)
    {
        var path = new List<BrowserDocument.Node>();
        var node = target;
        while (node is not null)
        {
            path.Add(node);
            var parent = node.Parent;
            if (parent is null && composed && Classify(node).IsShadowRoot)
                parent = DocOfNode(node).HostOf(node);
            node = parent;
        }
        return path;
    }

    /// <summary>Invokes one node's listeners for the event.
    /// stopPropagation leaves the node's remaining listeners alone
    /// (it only stops later phases and nodes); stopImmediatePropagation
    /// ends delivery at once. once listeners are removed before
    /// they run, so a re-entrant dispatch cannot re-enter them.</summary>
    private void DeliverTo(BrowserDocument.Node node, EventState state, IntPtr args, bool? capture)
    {
        // G3: node delivery clears the standalone slot (a prior
        // window struct must not leak into currentTarget).
        state.CurrentNode = node;
        state.CurrentObject = IntPtr.Zero;
        // G3: window.event tracks the delivery node (hidden
        // inside shadow trees), restored after. The args
        // block carries the event object in its one slot.
        PushWindowEvent(Marshal.ReadIntPtr(args), node);
        try
        {
            DeliverToInner(node, state, args, capture);
        }
        finally { PopWindowEvent(); }
    }

    /// <summary>Delivers an event to the window bucket as one
    /// propagation-path struct: window capture first, window
    /// bubble last (G3: bubbled node events reach window
    /// listeners, which the bubbles lane measures). The window
    /// is never shadow-encapsulated, so window.event is always
    /// exposed here; currentTarget reads as the global object.
    /// IDL handlers run on the bubble struct only, matching
    /// the node convention.</summary>
    private void DeliverToWindow(EventState state, IntPtr args, bool capture)
    {
        var global = JSContextGetGlobalObject(context);
        state.CurrentNode = null;
        state.CurrentObject = global;
        PushWindowEvent(Marshal.ReadIntPtr(args), null);
        try
        {
            if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue(state.Type, out var list))
            {
                foreach (var entry in list.ToArray())
                {
                    if (entry.Capture != capture) continue;
                    if (entry.Once) RemoveListener(WindowListenerKey, state.Type, entry.Function, entry.Capture);
                    JSObjectCallAsFunction(context, entry.Function, global, 1, args, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                    if (state.StoppedImmediate) break;
                }
            }
            if (!capture && eventHandlers.ContainsKey(HandlerKey(WindowListenerKey, state.Type)))
                RunEventHandler(WindowListenerKey, state.Type, global, args, state);
        }
        finally { PopWindowEvent(); }
    }

    private void DeliverToInner(BrowserDocument.Node node, EventState state, IntPtr args, bool? capture)
    {
        // Listener keys are scope-namespaced (iframes block-out):
        // a child node's listeners live under its scope key, never
        // under the bare node id that may collide with a page node.
        var key = ListenerKeyOf(node);
        if (listeners.TryGetValue(key, out var byType) && byType.TryGetValue(state.Type, out var list))
        {
            foreach (var entry in list.ToArray())
            {
                if (capture is { } wanted && entry.Capture != wanted) continue;
                if (entry.Once) RemoveListener(key, state.Type, entry.Function, entry.Capture);
                var ex = InvokeListener(entry.Function, WrapNode(node), args);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        // Event-handler IDL attributes run at target and on bubble
        // at their own node, after the node's listeners; never on
        // capture. A node with no listeners still runs its handler.
        if (capture != true) EnsureContentHandler(node, key, state.Type);
        if (capture != true && eventHandlers.ContainsKey(HandlerKey(key, state.Type)))
            RunEventHandler(key, state.Type, WrapNode(node), args, state);
    }

    // ---- Event-handler IDL attributes (T6) ------------------------------------
    // node.onclick plus window.onmessage/onmessageerror: one
    // function slot per (target bucket, type) beside the listener
    // registry. Handlers are not listeners: they never capture,
    // they run at target and on bubble at their own node, and the
    // window pair runs where the window listeners run. A
    // non-object set removes the handler (the WebIDL
    // LegacyTreatNonObjectAsNull shape); the getter returns the
    // function or null. Content attributes (onclick="...") are
    // NOT compiled here -- parked (see the T6 report): compiling
    // them needs the document scope chain the engine does not
    // have, and silently compiling in the wrong scope would be
    // worse than absent.
    private readonly Dictionary<string, IntPtr> eventHandlers = new(StringComparer.Ordinal);

    private static string HandlerKey(string bucket, string type) => bucket + "\0" + type;

    private void SetEventHandler(string bucket, string type, IntPtr value)
    {
        var key = HandlerKey(bucket, type);
        if (eventHandlers.TryGetValue(key, out var old) && old != IntPtr.Zero) JSValueUnprotect(context, old);
        if (value == IntPtr.Zero || !JSValueIsObject(context, value)) { eventHandlers.Remove(key); return; }
        JSValueProtect(context, value);
        eventHandlers[key] = value;
    }

    private IntPtr GetEventHandler(string bucket, string type)
        => eventHandlers.TryGetValue(HandlerKey(bucket, type), out var fn) && fn != IntPtr.Zero ? fn : JSValueMakeNull(context);

    // ---- Event-handler content attributes (A1) -----------------------------
    // Compile-on-write plus lazy ensure. Parse/import, setAttribute and
    // removeAttribute all funnel through the attribute store with no hook,
    // so the IDL getter and node dispatch recompile from the stored body
    // when the slot is empty and the attribute changed since the slot was
    // last settled: a direct IDL set records the current body as consumed
    // so a removed handler is not resurrected by the next lazy pass. The
    // compiled function closes over the spec scope chain (element, form
    // owner when present, document) with nested with() layers over live
    // wrappers, and runs through the T6 dispatch path unchanged with
    // thisArg = the element and the event object as `event`.
    private static readonly Dictionary<string, string> HandlerAttrNames = new(StringComparer.Ordinal)
    {
        ["click"] = "onclick",
    };

    private readonly Dictionary<string, string> consumedHandlerSources = new(StringComparer.Ordinal);

    private static string JsonEscape(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < ' ' || c == (char)0x2028 || c == (char)0x2029) { sb.Append("\\u"); sb.Append(((int)c).ToString("x4")); }
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private IntPtr CompileContentHandler(string body)
    {
        var wrapped = "with(this){with(this.form||{}){with(document){" + body + "}}}";
        var src = "new Function(\"event\"," + JsonEscape(wrapped) + ")";
        var js = JSStringCreateWithUTF8CString(src);
        try
        {
            var fn = JSEvaluateScript(context, js, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero || fn == IntPtr.Zero)
            {
                if (ex != IntPtr.Zero) BrowserDebugLog.Log("event-handler", "content-attribute compile failed: " + ToManagedString(context, ex));
                return IntPtr.Zero;
            }
            JSValueProtect(context, fn);
            return fn;
        }
        finally { JSStringRelease(js); }
    }

    internal void EnsureContentHandler(BrowserDocument.Node node, string bucket, string type)
    {
        var hkey = HandlerKey(bucket, type);
        if (eventHandlers.TryGetValue(hkey, out var cur) && cur != IntPtr.Zero) return;
        if (!HandlerAttrNames.TryGetValue(type, out var attr)) return;
        var body = node.GetAttribute(attr);
        consumedHandlerSources.TryGetValue(hkey, out var last);
        if (body == last) return;
        if (string.IsNullOrEmpty(body))
        {
            consumedHandlerSources[hkey] = body ?? "";
            return;
        }
        var fn = CompileContentHandler(body);
        consumedHandlerSources[hkey] = body;
        if (fn == IntPtr.Zero) return;
        if (eventHandlers.TryGetValue(hkey, out var old) && old != IntPtr.Zero) JSValueUnprotect(context, old);
        eventHandlers[hkey] = fn;
    }

    internal void NoteDirectHandlerSet(BrowserDocument.Node node, string bucket, string type)
    {
        if (!HandlerAttrNames.TryGetValue(type, out var attr)) return;
        consumedHandlerSources[HandlerKey(bucket, type)] = node.GetAttribute(attr) ?? "";
    }

    internal void NoteContentAttributeSet(BrowserDocument.Node node, string name, string? value)
    {
        if (node.Kind != BrowserNodeKind.Element) return;
        if (!ElementHandlerTypes.TryGetValue(name.ToLowerInvariant(), out var type)) return;
        var bucket = ListenerKeyOf(node);
        var hkey = HandlerKey(bucket, type);
        if (string.IsNullOrEmpty(value))
        {
            if (eventHandlers.TryGetValue(hkey, out var old) && old != IntPtr.Zero) { JSValueUnprotect(context, old); eventHandlers.Remove(hkey); }
            consumedHandlerSources[hkey] = "";
            return;
        }
        var fn = CompileContentHandler(value);
        if (eventHandlers.TryGetValue(hkey, out var prev) && prev != IntPtr.Zero) JSValueUnprotect(context, prev);
        if (fn != IntPtr.Zero) eventHandlers[hkey] = fn; else eventHandlers.Remove(hkey);
        consumedHandlerSources[hkey] = value;
    }

    internal void NoteContentAttributeRemoved(BrowserDocument.Node node, string name)
    {
        NoteContentAttributeSet(node, name, "");
    }

    private static readonly Dictionary<string, string> ElementHandlerTypes = new(StringComparer.Ordinal)
    {
        ["onclick"] = "click",
    };

    // ---- Wider on* name registration (A3) -----------------------------------
    // The remaining spec handler names from the pinned WPT IDL snapshot
    // (wpt-master.zip, interfaces/html.idl: GlobalEventHandlers x76,
    // WindowEventHandlers x18): the T6 mechanism is name-generic (one
    // slot per (bucket, type); dispatch runs any type), so registration
    // is table extension. ElementHandlerTypes keys are the on* names
    // for element AND document IDL routing (the getter/setter read the
    // property name); HandlerAttrNames maps type->attribute for the A1
    // content-attribute path. Document adds onreadystatechange; window
    // names install through the generic __nctGet/SetWindowHandler pair
    // (see InstallWindowEventHandlerProperties). Body/frameset
    // WindowEventHandlers forwarding is out (no forwarding path).
    private static readonly string[] A3GlobalHandlerTypes =
    [
        "abort", "auxclick", "beforeinput", "beforematch", "beforetoggle",
        "blur", "cancel", "canplay", "canplaythrough", "change", "close",
        "command", "contextlost", "contextmenu", "contextrestored", "copy",
        "cuechange", "cut", "dblclick", "drag", "dragend", "dragenter",
        "dragleave", "dragover", "dragstart", "drop", "durationchange",
        "emptied", "ended", "error", "focus", "formdata", "input",
        "invalid", "keydown", "keypress", "keyup", "load", "loadeddata",
        "loadedmetadata", "loadstart", "mousedown", "mouseenter",
        "mouseleave", "mousemove", "mouseout", "mouseover", "mouseup",
        "paste", "pause", "play", "playing", "progress", "ratechange",
        "reset", "resize", "scroll", "scrollend", "securitypolicyviolation",
        "seeked", "seeking", "select", "slotchange", "stalled", "submit",
        "suspend", "timeupdate", "toggle", "volumechange", "waiting",
        "webkitanimationend", "webkitanimationiteration",
        "webkitanimationstart", "webkittransitionend", "wheel",
    ];

    private static readonly string[] A3WindowOnlyHandlerTypes =
    [
        "afterprint", "beforeprint", "beforeunload", "hashchange",
        "languagechange", "offline", "online", "pagehide", "pagereveal",
        "pageshow", "pageswap", "popstate", "storage", "unload",
    ];

    static DomBindings()
    {
        foreach (var type in A3GlobalHandlerTypes)
        {
            ElementHandlerTypes["on" + type] = type;
            HandlerAttrNames[type] = "on" + type;
        }
        ElementHandlerTypes["onreadystatechange"] = "readystatechange";
    }

    private static (string, GetPropertyCallback?, SetPropertyCallback?)[]
        HandlerAccessorEntries(string[] types, bool includeClick)
    {
        var entries = new List<(string, GetPropertyCallback?, SetPropertyCallback?)>();
        if (includeClick) entries.Add(("onclick", GetElementHandler, SetElementHandler));
        foreach (var type in types) entries.Add(("on" + type, GetElementHandler, SetElementHandler));
        return entries.ToArray();
    }

    private static IntPtr GetElementHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        if (!ElementHandlerTypes.TryGetValue(Utf8FromJsString(propertyName), out var type)) return JSValueMakeUndefined(ctx);
        var bucket = target.Bindings.ListenerKeyOf(target.Node);
        target.Bindings.EnsureContentHandler(target.Node, bucket, type);
        return target.Bindings.GetEventHandler(bucket, type);
    }

    private static bool SetElementHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (!ElementHandlerTypes.TryGetValue(Utf8FromJsString(propertyName), out var type)) return false;
        var bucket = target.Bindings.ListenerKeyOf(target.Node);
        target.Bindings.SetEventHandler(bucket, type, value);
        target.Bindings.NoteDirectHandlerSet(target.Node, bucket, type);
        return true;
    }

    /// <summary>Runs the stored handler for a bucket/type after the
    /// bucket's listeners, with the same this-arg and event object.
    /// Skipped on immediate-stop like the listeners are; capture
    /// delivery never runs handlers.</summary>
    private void RunEventHandler(string bucket, string type, IntPtr thisArg, IntPtr args, EventState state)
    {
        if (state.StoppedImmediate) return;
        if (!eventHandlers.TryGetValue(HandlerKey(bucket, type), out var handler) || handler == IntPtr.Zero) return;
        JSObjectCallAsFunction(context, handler, thisArg, 1, args, out var ex);
        if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
    }

    private static IntPtr CallDispatchEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var receiver = ResolveEventTargetReceiver(ctx, thisObject);
        if (receiver is null)
        {
            if (BindingsForContext(ctx) is { } owner)
                exception = owner.MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeBoolean(ctx, true);
        }
        var bindings = receiver.Bindings;
        if (count < 1 || EventStateOf(ReadArg(arguments, 0)) is not { } state)
        {
            exception = bindings.MakeNamedError("TypeError", "dispatchEvent requires an Event argument.");
            return JSValueMakeBoolean(ctx, true);
        }
        state.Bindings ??= bindings;
        var eventObject = ReadArg(arguments, 0);
        if (receiver.Node is { } node)
        {
            state.TargetNode = node;
            bindings.DispatchEventObject(state, eventObject, honorBubbles: true);
            return JSValueMakeBoolean(ctx, !(state.Cancelable && state.Prevented));
        }
        if (receiver.Key == WindowListenerKey)
            return JSValueMakeBoolean(ctx, !bindings.DispatchAtWindow(state, eventObject));
        var selfPrevented = bindings.DispatchAtSelf(state, eventObject, receiver.Self, receiver.Key);
        return JSValueMakeBoolean(ctx, !(state.Cancelable && selfPrevented));
    }

    // ---- UI event family (tranche 3, item 1) ----------------------

    //
    // Per-kind host classes over the shared EventState: each class
    // carries the base event values plus its kind's fields, so a
    // constructed MouseEvent reads clientX/button/modifiers while
    // a plain Event does not grow them. UIEvent.detail is the
    // numeric detail (CustomEvent keeps the value detail on the
    // base class). getModifierState answers from the modifier set
    // the init dictionary's four booleans seed.

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] UIEventValues() =>
    [
        ("type", getEventType, null, 2),
        ("target", getEventTarget, null, 2),
        ("currentTarget", getEventCurrentTarget, null, 2),
        ("detail", getUIEventDetail, null, 2),
        ("view", getEventView, null, 2),
        ("eventPhase", getEventPhase, null, 2),
        ("bubbles", getEventBubbles, null, 2),
        ("cancelable", getEventCancelable, null, 2),
        ("defaultPrevented", getEventDefaultPrevented, null, 2),
        ("composed", getEventComposed, null, 2),
        // F2: Event.prototype members shared down the UIEvent
        // chain (returnValue; srcElement target alias). G3 adds
        // cancelBubble; settable entries carry attributes 0 (see
        // EventValues).
        ("returnValue", getEventReturnValue, setEventReturnValue, 0),
        ("srcElement", getEventTarget, null, 2),
        ("cancelBubble", getEventCancelBubble, setEventCancelBubble, 0)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MouseEventValues() =>
    [
        .. UIEventValues(),
        ("clientX", getClientX, null, 2),
        ("clientY", getClientY, null, 2),
        ("screenX", getScreenX, null, 2),
        ("screenY", getScreenY, null, 2),
        ("button", getButton, null, 2),
        ("buttons", getButtons, null, 2),
        ("which", getWhich, null, 2),
        ("ctrlKey", getCtrlKey, null, 2),
        ("shiftKey", getShiftKey, null, 2),
        ("altKey", getAltKey, null, 2),
        ("metaKey", getMetaKey, null, 2),
        ("relatedTarget", getRelatedTarget, null, 2)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] PointerEventValues() =>
    [
        .. MouseEventValues(),
        ("pointerId", getPointerId, null, 2),
        ("width", getPointerWidth, null, 2),
        ("height", getPointerHeight, null, 2),
        ("pressure", getPressure, null, 2),
        ("tangentialPressure", getTangentialPressure, null, 2),
        ("tiltX", getTiltX, null, 2),
        ("tiltY", getTiltY, null, 2),
        ("twist", getTwist, null, 2),
        ("pointerType", getPointerType, null, 2),
        ("isPrimary", getIsPrimary, null, 2)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] KeyboardEventValues() =>
    [
        .. UIEventValues(),
        ("key", getKey, null, 2),
        ("code", getCode, null, 2),
        ("keyCode", getKeyCode, null, 2),
        ("which", getWhich, null, 2),
        ("charCode", getCharCode, null, 2),
        ("location", getLocation, null, 2),
        ("repeat", getRepeat, null, 2),
        ("isComposing", getIsComposing, null, 2),
        ("ctrlKey", getCtrlKey, null, 2),
        ("shiftKey", getShiftKey, null, 2),
        ("altKey", getAltKey, null, 2),
        ("metaKey", getMetaKey, null, 2)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] FocusEventValues() =>
    [
        .. UIEventValues(),
        ("relatedTarget", getRelatedTarget, null, 2)
    ];

    // G3: ErrorEvent (the error-reporting payload).
    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] ErrorEventValues() =>
    [
        .. EventValues(),
        ("message", getErrorEventMessage, null, 2),
        ("filename", getErrorEventFilename, null, 2),
        ("lineno", getErrorEventLineno, null, 2),
        ("colno", getErrorEventColno, null, 2),
        ("error", getErrorEventError, null, 2)
    ];

    private static IntPtr GetErrorEventMessage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.ErrorMessage ?? ""); }
    private static IntPtr GetErrorEventFilename(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.ErrorFilename ?? ""); }
    private static IntPtr GetErrorEventLineno(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ErrorLineno ?? 0); }
    private static IntPtr GetErrorEventColno(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ErrorColno ?? 0); }
    private static IntPtr GetErrorEventError(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; var value = EventStateOf(obj)?.ErrorValue ?? IntPtr.Zero; return value == IntPtr.Zero ? JSValueMakeNull(ctx) : value; }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] WheelEventValues() =>
    [
        .. MouseEventValues(),
        ("deltaX", getDeltaX, null, 2),
        ("deltaY", getDeltaY, null, 2),
        ("deltaZ", getDeltaZ, null, 2),
        ("deltaMode", getDeltaMode, null, 2)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] InputEventValues() =>
    [
        .. UIEventValues(),
        ("data", getInputData, null, 2),
        ("inputType", getInputType, null, 2),
        ("isComposing", getIsComposing, null, 2)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] CompositionEventValues() =>
    [
        .. UIEventValues(),
        ("data", getCompositionData, null, 2)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] AnimationEventValues() =>
    [
        .. EventValues(),
        ("animationName", getAnimationEventName, null, 2),
        ("elapsedTime", getElapsedTime, null, 2),
        ("pseudoElement", getPseudoElement, null, 2)
    ];

    // ---- MessageEvent (T6, dispatch typed in A2) -------------------------------
    // The message payload surface reads the per-event state, for
    // CONSTRUCTED and (since A2) postMessage-dispatched events alike:
    // data/origin/lastEventId/source/ports. Dispatched message events
    // are built on the dedicated class with constructor-shaped state,
    // so the interface reads back genuinely. messageerror dispatch
    // keeps its own-prop surface (unchanged in A2).
    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MessageEventValues() =>
    [
        .. EventValues(),
        ("data", getMessageEventData, null, 2),
        ("origin", getMessageEventOrigin, null, 2),
        ("lastEventId", getMessageEventLastEventId, null, 2),
        ("source", getMessageEventSource, null, 2),
        ("ports", getMessageEventPorts, null, 2),
    ];

    private static IntPtr GetMessageEventData(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; var state = EventStateOf(obj); return state is null ? JSValueMakeNull(ctx) : state.MessageHasData ? state.MessageDataValue : JSValueMakeNull(ctx); }

    private static IntPtr GetMessageEventOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.MessageOrigin ?? ""); }

    private static IntPtr GetMessageEventLastEventId(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.MessageLastEventId ?? ""); }

    private static IntPtr GetMessageEventSource(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; var source = EventStateOf(obj)?.MessageSourceValue ?? IntPtr.Zero; return source == IntPtr.Zero ? JSValueMakeNull(ctx) : source; }

    private static IntPtr GetMessageEventPorts(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return EventStateOf(obj)?.MessagePortsValue ?? JSValueMakeNull(ctx); }

    private static IntPtr GetAnimationEventName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.AnimationName ?? ""); }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] TransitionEventValues() =>
    [
        .. EventValues(),
        ("propertyName", GetTransitionEventPropertyName, null, 2),
        ("elapsedTime", GetElapsedTime, null, 2),
        ("pseudoElement", GetPseudoElement, null, 2)
    ];

    private static IntPtr GetTransitionEventPropertyName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.PropertyName ?? ""); }

    private static IntPtr GetElapsedTime(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ElapsedTime ?? 0); }

    private static IntPtr GetPseudoElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.PseudoElement ?? ""); }

    private (string, CallAsFunctionCallback, uint)[] MouseEventFunctions() =>
    [
        .. EventFunctions(),
        ("getModifierState", callGetModifierState, 0)
    ];

    private (string, CallAsFunctionCallback, uint)[] KeyboardEventFunctions() =>
    [
        .. EventFunctions(),
        ("getModifierState", callGetModifierState, 0)
    ];

    private static IntPtr GetUIEventDetail(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, EventStateOf(obj)?.DetailNumber ?? 0);
    }

    private static IntPtr GetEventView(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSContextGetGlobalObject(ctx);
    }

    private static IntPtr GetClientX(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ClientX ?? 0); }

    private static IntPtr GetClientY(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ClientY ?? 0); }

    private static IntPtr GetScreenX(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ScreenX ?? 0); }

    private static IntPtr GetScreenY(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.ScreenY ?? 0); }

    private static IntPtr GetButton(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.Button ?? 0); }

    private static IntPtr GetButtons(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.Buttons ?? 0); }

    private static IntPtr GetWhich(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.Which ?? 0); }

    private static IntPtr GetKeyCode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.KeyCode ?? 0); }

    private static IntPtr GetCharCode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.CharCode ?? 0); }

    private static IntPtr GetCtrlKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.CtrlKey ?? false); }

    private static IntPtr GetShiftKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.ShiftKey ?? false); }

    private static IntPtr GetAltKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.AltKey ?? false); }

    private static IntPtr GetMetaKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.MetaKey ?? false); }

    private static IntPtr GetRelatedTarget(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return state is null || state.RelatedTargetValue == IntPtr.Zero ? JSValueMakeNull(ctx) : state.RelatedTargetValue;
    }

    private static IntPtr CallGetModifierState(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(thisObject);
        if (state is null || count < 1) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, state.Modifiers.Contains(ToManagedString(ctx, ReadArg(arguments, 0))));
    }

    private static IntPtr GetPointerId(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.PointerId ?? 0); }

    private static IntPtr GetPointerWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.PointerWidth ?? 1); }

    private static IntPtr GetPointerHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.PointerHeight ?? 1); }

    private static IntPtr GetPressure(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.Pressure ?? 0); }

    private static IntPtr GetTangentialPressure(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.TangentialPressure ?? 0); }

    private static IntPtr GetTiltX(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.TiltX ?? 0); }

    private static IntPtr GetTiltY(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.TiltY ?? 0); }

    private static IntPtr GetTwist(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.Twist ?? 0); }

    private static IntPtr GetPointerType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.PointerType ?? ""); }

    private static IntPtr GetIsPrimary(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.IsPrimary ?? false); }

    private static IntPtr GetKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.Key ?? ""); }

    private static IntPtr GetCode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.Code ?? ""); }

    private static IntPtr GetLocation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.Location ?? 0); }

    private static IntPtr GetRepeat(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Repeat ?? false); }

    private static IntPtr GetIsComposing(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.IsComposing ?? false); }

    private static IntPtr GetDeltaX(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.DeltaX ?? 0); }

    private static IntPtr GetDeltaY(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.DeltaY ?? 0); }

    private static IntPtr GetDeltaZ(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.DeltaZ ?? 0); }

    private static IntPtr GetDeltaMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, EventStateOf(obj)?.DeltaMode ?? 0); }

    private static IntPtr GetInputData(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return state?.Data is { } data ? MakeString(ctx, data) : JSValueMakeNull(ctx);
    }

    private static IntPtr GetInputType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.InputType ?? ""); }

    private static IntPtr GetCompositionData(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.Data ?? ""); }

    // ---- MessageChannel / MessagePort + structured-clone transport --------

    // Surface 3: host-backed entangled endpoints (MessagePortHost) with the
    // envelope codec (StructuredCloneCodec) as the serialiser. The port
    // message queue lives on the endpoint: messages posted before start()
    // queue there; assigning onmessage implicitly starts the port; close()
    // detaches + disentangles and drops the queue; a transferred port is
    // adopted in the receiving realm and arrives in event.ports. Delivery
    // is always a page task, never synchronous.
    private void InstallMessageChannel()
    {
        SetGlobal("__nctHostEncode", MakeHostFunction("transportHostEncode"));
        SetGlobal("__nctHostDecode", MakeHostFunction("transportHostDecode"));
        SetGlobal("__nctPortCreatePair", MakeHostFunction("portCreatePair"));
        SetGlobal("__nctPortTarget", MakeHostFunction("portTarget"));
        SetGlobal("__nctPortPost", MakeHostFunction("portPost"));
        SetGlobal("__nctPortTransferPrepare", MakeHostFunction("portTransferPrepare"));
        SetGlobal("__nctPortAdopt", MakeHostFunction("portAdopt"));
        SetGlobal("__nctPortRegister", MakeHostFunction("portRegister"));
        SetGlobal("__nctPortStart", MakeHostFunction("portStart"));
        SetGlobal("__nctPortClose", MakeHostFunction("portClose"));
        EvaluateFunction(StructuredCloneCodec.CodecSource);
        EvaluateFunction(StructuredCloneCodec.PortsSource);
        MessagePortHost.RegisterRealm(this,
            task => scheduler.Post(() =>
            {
                try { if (!disposed) task(); }
                catch { /* a dead page never receives the message */ }
            }),
            (endpointId, envelope) => DeliverPortMessage(endpointId, envelope));
    }

    /// <summary>Serialises a value with the messaging codec: the shared
    /// envelope (structured-clone semantics + transfer) as a JSON string.
    /// A serialisation failure comes back as a JS DataCloneError/TypeError
    /// in <paramref name="exception"/>.</summary>
    private string? TransportEncode(IntPtr value, IntPtr options, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var encode = GetGlobalProp("__nctEncode");
        if (encode == IntPtr.Zero) { exception = MakeNamedError("Error", "The messaging serialiser is not installed."); return null; }
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, value);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, options);
            var result = JSObjectCallAsFunction(context, encode, JSContextGetGlobalObject(context), 2, buffer, out var ex);
            if (ex != IntPtr.Zero) { exception = ex; return null; }
            return ToManagedString(context, result);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Deserialises a messaging envelope back into this realm.
    /// Returns false (with the JS error in <paramref name="exception"/>)
    /// when the envelope cannot be rebuilt here.</summary>
    private bool TransportDecode(string envelope, out IntPtr value, out IntPtr ports, out IntPtr exception)
    {
        value = IntPtr.Zero;
        ports = IntPtr.Zero;
        exception = IntPtr.Zero;
        var decode = GetGlobalProp("__nctDecode");
        if (decode == IntPtr.Zero) { exception = MakeNamedError("Error", "The messaging serialiser is not installed."); return false; }
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, MakeString(context, envelope));
            var result = JSObjectCallAsFunction(context, decode, JSContextGetGlobalObject(context), 1, buffer, out var ex);
            if (ex != IntPtr.Zero || result == IntPtr.Zero) { exception = ex != IntPtr.Zero ? ex : MakeNamedError("DataCloneError", "The message cannot be deserialized."); return false; }
            value = GetNamedProp(context, result, "v");
            ports = GetNamedProp(context, result, "p");
            if (value == IntPtr.Zero || ports == IntPtr.Zero) { exception = MakeNamedError("DataCloneError", "The message cannot be deserialized."); return false; }
            return true;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Delivers one queued port message (posted from any realm) to
    /// the wrapper bound to <paramref name="endpointId"/>: decode in this
    /// realm, then dispatch. A decode failure fires messageerror at the
    /// port (spec §9.4.4 post steps); a gone/closed wrapper drops.</summary>
    private void DeliverPortMessage(string endpointId, string envelope)
    {
        if (disposed || !portWrappers.TryGetValue(endpointId, out var wrapper) || wrapper == IntPtr.Zero) return;
        if (TransportDecode(envelope, out var value, out var ports, out _))
        {
            var evt = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(evt, "type", MakeString(context, "message"));
            SetProp(evt, "data", value);
            SetProp(evt, "origin", MakeString(context, ""));
            SetProp(evt, "source", JSValueMakeNull(context));
            SetProp(evt, "ports", ports);
            DispatchToPort(wrapper, evt);
        }
        else
        {
            var evt = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(evt, "type", MakeString(context, "messageerror"));
            SetProp(evt, "data", JSValueMakeUndefined(context));
            SetProp(evt, "origin", MakeString(context, ""));
            SetProp(evt, "source", JSValueMakeNull(context));
            SetProp(evt, "ports", MakeArray([]));
            DispatchToPort(wrapper, evt);
        }
    }

    private void DispatchToPort(IntPtr wrapper, IntPtr evt)
    {
        if (disposed) return;
        var dispatch = GetNamedProp(context, wrapper, "_dispatch");
        if (dispatch == IntPtr.Zero || !JSObjectIsFunction(context, dispatch)) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, evt);
            JSObjectCallAsFunction(context, dispatch, wrapper, 1, buffer, out var ex);
            if (ex != IntPtr.Zero) scheduler.Errors.Add("port dispatch: " + ToManagedString(context, ex));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>The codec's host leaf (surface 3): Blob/File values encode
    /// to transport nodes (bytes + type); every other host wrapper is a
    /// DataCloneError, never a silent plain-object copy. Plain values
    /// answer undefined so the script walker continues.</summary>
    private IntPtr TransportHostEncode(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !JSValueIsObject(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var priv = JSObjectGetPrivate(args[0]);
        if (priv == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        object? target;
        try { target = GCHandle.FromIntPtr(priv).Target; }
        catch (Exception) { return JSValueMakeUndefined(ctx); }
        if (target is BlobHolder blob)
            return EncodeBlobNode(ctx, Convert.ToBase64String(blob.State.Data), blob.State.Type, isFile: false, name: null, lastModified: 0);
        if (target is FileHolder file)
            return EncodeBlobNode(ctx, Convert.ToBase64String(file.State.Data), file.State.Type, isFile: true, file.State.Name, file.State.LastModified);
        return MakeNamedError("DataCloneError", "The value cannot be cloned in this slice.");
    }

    private IntPtr EncodeBlobNode(IntPtr ctx, string base64, string type, bool isFile, string? name, long lastModified)
    {
        var node = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(node, "t", MakeString(ctx, isFile ? "file" : "blob"));
        SetProp(node, "b", MakeString(ctx, base64));
        SetProp(node, "type", MakeString(ctx, type));
        if (isFile)
        {
            SetProp(node, "name", MakeString(ctx, name ?? ""));
            SetProp(node, "last", JSValueMakeNumber(ctx, lastModified));
        }
        return node;
    }

    /// <summary>The codec's host decode (surface 3): Blob/File nodes are
    /// rebuilt with their bytes; anything else the walker could not make
    /// is a DataCloneError (surfaced as messageerror at delivery).</summary>
    private IntPtr TransportHostDecode(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !JSValueIsObject(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var tag = ToManagedString(ctx, GetNamedProp(ctx, args[0], "t"));
        if (tag is not ("blob" or "file")) return MakeNamedError("DataCloneError", "The value cannot be deserialized.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(ToManagedString(ctx, GetNamedProp(ctx, args[0], "b"))); }
        catch (Exception) { return MakeNamedError("DataCloneError", "The value cannot be deserialized."); }
        var type = ToManagedString(ctx, GetNamedProp(ctx, args[0], "type"));
        if (tag == "file")
        {
            var name = ToManagedString(ctx, GetNamedProp(ctx, args[0], "name"));
            var lastProp = GetNamedProp(ctx, args[0], "last");
            var last = lastProp == IntPtr.Zero ? 0 : (long)JSValueToNumber(ctx, lastProp, out _);
            var fileObj = JSObjectMake(ctx, fileClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileHolder(new BlobState { Data = bytes, Type = type, Name = name, LastModified = last }, this))));
            JSValueProtect(ctx, fileObj);
            return fileObj;
        }
        var blobObj = JSObjectMake(ctx, blobClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BlobHolder(new BlobState { Data = bytes, Type = type }, this))));
        JSValueProtect(ctx, blobObj);
        return blobObj;
    }

    private IntPtr PortCreatePair(IntPtr ctx)
    {
        var (a, b) = MessagePortHost.CreatePair(this);
        return MakeArray([MakeString(ctx, a), MakeString(ctx, b)]);
    }

    private IntPtr PortTarget(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0) return JSValueMakeNull(ctx);
        var id = ToManagedString(ctx, args[0]);
        return MessagePortHost.TargetOf(id) is { } target ? MakeString(ctx, target) : JSValueMakeNull(ctx);
    }

    private IntPtr PortPost(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length >= 2)
            MessagePortHost.Post(ToManagedString(ctx, args[0]), ToManagedString(ctx, args[1]));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr PortTransferPrepare(IntPtr ctx, IntPtr[] args)
    {
        var srcIds = new List<string>();
        if (args.Length >= 1 && JSValueIsObject(ctx, args[0]))
        {
            var lengthProp = GetNamedProp(ctx, args[0], "length");
            var length = lengthProp == IntPtr.Zero ? 0 : (int)JSValueToNumber(ctx, lengthProp, out _);
            for (var i = 0; i < length; i++)
            {
                var item = JSObjectGetPropertyAtIndex(ctx, args[0], (uint)i, out _);
                if (item != IntPtr.Zero) srcIds.Add(ToManagedString(ctx, item));
            }
        }
        if (MessagePortHost.PrepareTransfer(srcIds) is null)
            return MakeNamedError("DataCloneError", "A detached port cannot be transferred.");
        return MakeArray(srcIds.Select(id => MakeString(ctx, id)).ToArray());
    }

    private IntPtr PortAdopt(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeNamedError("DataCloneError", "The port cannot be adopted here.");
        var srcId = ToManagedString(ctx, args[0]);
        var wrapper = args[1];
        if (MessagePortHost.Adopt(srcId, this) is not { } freshId)
            return MakeNamedError("DataCloneError", "The port was never transferred here.");
        JSValueProtect(ctx, wrapper);
        portWrappers[freshId] = wrapper;
        return MakeString(ctx, freshId);
    }

    private IntPtr PortRegister(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeNamedError("DataCloneError", "The port cannot be registered here.");
        var id = ToManagedString(ctx, args[0]);
        var wrapper = args[1];
        if (!MessagePortHost.Contains(id))
            return MakeNamedError("DataCloneError", "The port cannot be registered here.");
        JSValueProtect(ctx, wrapper);
        portWrappers[id] = wrapper;
        return wrapper;
    }

    private IntPtr PortStart(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length >= 1) MessagePortHost.Start(ToManagedString(ctx, args[0]));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr PortClose(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length >= 1)
        {
            var id = ToManagedString(ctx, args[0]);
            MessagePortHost.Close(id);
            if (portWrappers.TryGetValue(id, out var wrapper) && wrapper != IntPtr.Zero)
                JSValueUnprotect(ctx, wrapper);
            portWrappers.Remove(id);
        }
        return JSValueMakeUndefined(ctx);
    }
}

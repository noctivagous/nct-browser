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

    // ---- Promise rejection reporting (Workstream B) -----------------

    private static bool ProbeNativeRejection() =>
        NativeLibrary.TryLoad(Lib, typeof(DomBindings).Assembly, null, out var handle)
        && NativeLibrary.TryGetExport(handle, "NCTJSCSetUnhandledRejectionCallback", out _)
        && NativeLibrary.TryGetExport(handle, "NCTJSCPromiseIsHandled", out _);

    internal static void OnNativePromiseRejection(IntPtr ctx, IntPtr promise, IntPtr reason, int operation)
    {
        try
        {
            DomBindings? bindings;
            lock (microtaskGate)
            {
                if (!microtaskBindings.TryGetValue(ctx, out var weak) || !weak.TryGetTarget(out bindings))
                {
                    TraceRejStatic(ctx, $"tracker op={operation} promise=0x{promise:X} REGISTRY MISS");
                    return;
                }
            }
            TraceRejStatic(ctx, $"tracker op={operation} promise=0x{promise:X} -> b#{bindings.InstanceId} disposed={bindings.disposed}");
            if (operation == 1) bindings.OnPromiseHandled(promise, reason);
        }
        catch { /* the reporting path must never throw into the engine */ }
    }

    private void OnPromiseHandled(IntPtr promise, IntPtr reason)
    {
        TraceRej($"OnPromiseHandled promise=0x{promise:X} disposed={disposed} dispatching={dispatchingRejections.Contains(promise)} outstanding={outstandingRejections.Contains(promise)} outstandingCount={outstandingRejections.Count}");
        if (disposed) return;
        if (dispatchingRejections.Contains(promise))
        {
            // Handled while its unhandledrejection event is being
            // dispatched: record it so the delivery flow, once the
            // dispatch completes, does NOT register the promise as
            // outstanding — and no rejectionhandled follows (see
            // DeliverRejectionNotification).
            handledDuringDispatch.Add(promise);
            return;
        }
        if (!outstandingRejections.Remove(promise)) return; // never reported: nothing to do
        // Schedule rejectionhandled as a subsequent task, carrying the
        // tracker's live promise/reason (protected until the task runs).
        JSValueProtect(context, promise);
        JSValueProtect(context, reason);
        pendingRejectionProtects.Add((promise, reason));
        TraceRej($"OnPromiseHandled promise=0x{promise:X} posting DeliverRejectionHandled task");
        scheduler.Post(() => DeliverRejectionHandled(promise, reason));
    }

    private IntPtr UnhandledRejectionNotify(IntPtr ctx, IntPtr[] args)
    {
        if (disposed || args.Length < 2) return JSValueMakeUndefined(ctx);
        var promise = args[0];
        var reason = args[1];
        TraceRej($"notify promise=0x{promise:X} posting DeliverRejectionNotification task");
        JSValueProtect(context, promise);
        JSValueProtect(context, reason);
        pendingRejectionProtects.Add((promise, reason));
        scheduler.Post(() => DeliverRejectionNotification(promise, reason));
        return JSValueMakeUndefined(ctx);
    }

    private void ReleasePendingProtect(IntPtr promise, IntPtr reason)
    {
        if (pendingRejectionProtects.Remove((promise, reason)))
        {
            JSValueUnprotect(context, promise);
            JSValueUnprotect(context, reason);
        }
    }

    private void CreateOutstandingWeakSet()
    {
        var source = JSStringCreateWithUTF8CString("(function () { var ws = new WeakSet(); return [ws, WeakSet.prototype.add, WeakSet.prototype.has, WeakSet.prototype.delete]; })()");
        try
        {
            var result = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out var exception);
            if (exception != IntPtr.Zero || result == IntPtr.Zero || !JSValueIsObject(context, result)) return;
            var values = new[] { JSObjectGetPropertyAtIndex(context, result, 0, out _), JSObjectGetPropertyAtIndex(context, result, 1, out _), JSObjectGetPropertyAtIndex(context, result, 2, out _), JSObjectGetPropertyAtIndex(context, result, 3, out _) };
            if (values.Any(v => v == IntPtr.Zero)) return;
            foreach (var value in values) JSValueProtect(context, value);
            outstandingWeakSet = values[0];
            weakSetAddFn = values[1];
            weakSetHasFn = values[2];
            weakSetDeleteFn = values[3];
        }
        finally { JSStringRelease(source); }
    }

    private bool WeakSetCall(IntPtr fn, IntPtr promise)
    {
        if (outstandingWeakSet == IntPtr.Zero || fn == IntPtr.Zero) return false;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, promise);
            var result = JSObjectCallAsFunction(context, fn, outstandingWeakSet, 1, buffer, out var exception);
            return exception == IntPtr.Zero && result != IntPtr.Zero && JSValueToBoolean(context, result);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Registers a reported promise as outstanding in both
    /// the candidate filter and the authoritative WeakSet.</summary>
    private void OutstandingAdd(IntPtr promise)
    {
        outstandingRejections.Add(promise);
        WeakSetCall(weakSetAddFn, promise);
    }

    /// <summary>The authoritative outstanding test: engine object
    /// identity via the WeakSet. Falls back to the candidate filter
    /// only when the WeakSet could not be created (an engine without
    /// the intrinsic — not expected on the custom build).</summary>
    private bool OutstandingIsAuthoritative(IntPtr promise) =>
        outstandingWeakSet == IntPtr.Zero ? outstandingRejections.Contains(promise) : WeakSetCall(weakSetHasFn, promise);

    private void OutstandingForget(IntPtr promise)
    {
        outstandingRejections.Remove(promise);
        WeakSetCall(weakSetDeleteFn, promise);
    }

    private void DeliverRejectionNotification(IntPtr promise, IntPtr reason)
    {
        TraceRej($"DeliverRejectionNotification promise=0x{promise:X} disposed={disposed}");
        if (disposed) { ReleasePendingProtect(promise, reason); return; }
        // Recheck handled state natively at task time: a promise
        // handled between the checkpoint and this task stays silent.
        if (NativeRejectionAvailable && NCTJSCPromiseIsHandled(context, promise))
        {
            TraceRej($"DeliverRejectionNotification promise=0x{promise:X} suppressed: handled at task time");
            ReleasePendingProtect(promise, reason);
            return;
        }
        var state = new EventState
        {
            Type = "unhandledrejection", Bindings = this, Cancelable = true,
            IsPromiseRejection = true, PromiseValue = promise, ReasonValue = reason,
            TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Phase = 2,
        };
        var eventObject = JSObjectMake(context, rejectionEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        dispatchingRejections.Add(promise);
        try
        {
            if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue("unhandledrejection", out var list) && list.Count > 0)
                DeliverToWindowListeners(state, eventObject, list);
        }
        finally { dispatchingRejections.Remove(promise); state.Phase = 0; state.CurrentNode = null; }
        if (disposed) { ReleasePendingProtect(promise, reason); return; }
        // Default reporting (the console report) unless a listener
        // cancelled the event. preventDefault does NOT mark the
        // promise handled: it stays outstanding below either way.
        if (!state.Prevented)
        {
            string text;
            try { text = ToManagedString(context, reason); } catch { text = "(unprintable reason)"; }
            DispatchErrors.Add("Unhandled promise rejection: " + text);
        }
        if (handledDuringDispatch.Remove(promise))
        {
            // Handled synchronously DURING the dispatch above: under
            // the current HTML algorithm the promise is never
            // inserted into the outstanding-rejections list in this
            // case, so NO rejectionhandled follows (advisor timing
            // correction, reversing the original B instruction;
            // Chrome agrees — of the four attach timings, only an
            // attach after outstanding registration produces
            // rejectionhandled). The promise simply leaves no trace.
            TraceRej($"DeliverRejectionNotification promise=0x{promise:X} handled during dispatch; not registered outstanding, no rejectionhandled");
            ReleasePendingProtect(promise, reason);
            return;
        }
        // Track weakly from here: drop the protects, keep the marker
        // in the candidate filter and the authoritative WeakSet.
        OutstandingAdd(promise);
        TraceRej($"DeliverRejectionNotification promise=0x{promise:X} added to outstanding (count={outstandingRejections.Count})");
        ReleasePendingProtect(promise, reason);
    }

    private void DeliverRejectionHandled(IntPtr promise, IntPtr reason)
    {
        TraceRej($"DeliverRejectionHandled promise=0x{promise:X} disposed={disposed} listeners={(listeners.TryGetValue(WindowListenerKey, out var bt) && bt.TryGetValue("rejectionhandled", out var rl) ? rl.Count : 0)}");
        if (disposed) { ReleasePendingProtect(promise, reason); return; }
        // Authoritative identity check: the tracker forward's live
        // promise must be the very object that was reported. A
        // candidate-filter hit on a recycled address (the reported
        // promise was collected; an unrelated promise now occupies
        // its address) fails the WeakSet test and is suppressed.
        if (!OutstandingIsAuthoritative(promise))
        {
            TraceRej($"DeliverRejectionHandled promise=0x{promise:X} suppressed: not in the authoritative outstanding set");
            OutstandingForget(promise);
            ReleasePendingProtect(promise, reason);
            return;
        }
        OutstandingForget(promise);
        var state = new EventState
        {
            Type = "rejectionhandled", Bindings = this, Cancelable = true,
            IsPromiseRejection = true, PromiseValue = promise, ReasonValue = reason,
            TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Phase = 2,
        };
        var eventObject = JSObjectMake(context, rejectionEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        try
        {
            if (listeners.TryGetValue(WindowListenerKey, out var byType) && byType.TryGetValue("rejectionhandled", out var list) && list.Count > 0)
                DeliverToWindowListeners(state, eventObject, list);
        }
        finally { state.Phase = 0; state.CurrentNode = null; }
        ReleasePendingProtect(promise, reason);
    }

    private static IntPtr GetRejectionPromise(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return state is null || state.PromiseValue == IntPtr.Zero ? JSValueMakeUndefined(ctx) : state.PromiseValue;
    }

    private static IntPtr GetRejectionReason(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return state is null || state.ReasonValue == IntPtr.Zero ? JSValueMakeUndefined(ctx) : state.ReasonValue;
    }

    /// <summary>The host half of the PromiseRejectionEvent
    /// constructor. The JS constructor body validates the init dict
    /// (promise and reason are required WebIDL members) and throws
    /// the TypeError itself; this half only reads the members. The
    /// promise member is an object member in WebIDL: any OBJECT
    /// (not only a real Promise) is accepted and preserved by
    /// identity, while primitive values are rejected by the JS
    /// constructor body above before this half runs.</summary>
    private IntPtr ConstructPromiseRejectionEventFromHost(IntPtr ctx, IntPtr[] args)
    {
        var state = new EventState { Type = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "", Bindings = this, IsPromiseRejection = true };
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var init = args[1];
            state.Bubbles = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "bubbles"));
            state.Cancelable = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "cancelable"));
            state.Composed = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "composed"));
            state.PromiseValue = GetNamedProp(ctx, init, "promise");
            state.ReasonValue = GetNamedProp(ctx, init, "reason");
            if (state.PromiseValue != IntPtr.Zero) JSValueProtect(ctx, state.PromiseValue);
            if (state.ReasonValue != IntPtr.Zero) JSValueProtect(ctx, state.ReasonValue);
            constructedRejectionValues.Add((state.PromiseValue, state.ReasonValue));
        }
        var obj = JSObjectMake(ctx, rejectionEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private IntPtr WindowHandlerGet(IntPtr ctx, IntPtr[] args)
    {
        var type = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "";
        return windowHandlerProps.TryGetValue(type, out var fn) ? fn : JSValueMakeNull(ctx);
    }

    private IntPtr WindowHandlerSet(IntPtr ctx, IntPtr[] args)
    {
        var type = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "";
        var value = args.Length >= 2 ? args[1] : JSValueMakeNull(ctx);
        if (!listeners.TryGetValue(WindowListenerKey, out var byType)) listeners[WindowListenerKey] = byType = new(StringComparer.Ordinal);
        if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
        // Replacing the handler property removes the old registration
        // (an event handler property is one listener slot).
        var old = list.FindIndex(e => e.IsHandlerProp);
        if (old >= 0) { JSValueUnprotect(context, list[old].Function); list.RemoveAt(old); }
        windowHandlerProps.Remove(type);
        if (JSValueIsObject(ctx, value) && IsFunctionValue(ctx, value))
        {
            JSValueProtect(context, value);
            list.Add(new ListenerEntry(value, false, false, true));
            windowHandlerProps[type] = value;
        }
        return JSValueMakeUndefined(ctx);
    }

    private void InstallPromiseRejectionReporting()
    {
        rejectionEventClass = CreateClass("NctPromiseRejectionEvent",
            EventValues().Concat(new (string, GetPropertyCallback?, SetPropertyCallback?, uint)[]
            {
                ("promise", getRejectionPromise, null, 2),
                ("reason", getRejectionReason, null, 2),
            }).ToArray(),
            EventFunctions());
        if (!NativeRejectionAvailable) return;
        CreateOutstandingWeakSet();
        rejectionNotifyFunction = MakeHostFunction("unhandledRejectionNotify");
        NCTJSCSetUnhandledRejectionCallback(context, rejectionNotifyFunction);
        // window.onunhandledrejection / window.onrejectionhandled as
        // accessor properties on the global object, backed by host
        // functions (the location accessor's pattern).
        SetGlobal("__nctGetWindowHandler", MakeHostFunction("windowHandlerGet"));
        SetGlobal("__nctSetWindowHandler", MakeHostFunction("windowHandlerSet"));
        foreach (var (prop, type) in new[] { ("onunhandledrejection", "unhandledrejection"), ("onrejectionhandled", "rejectionhandled") })
        {
            var source = JSStringCreateWithUTF8CString(
                $"Object.defineProperty(globalThis, '{prop}', {{ get: function () {{ return __nctGetWindowHandler('{type}'); }}, set: function (f) {{ __nctSetWindowHandler('{type}', f); }}, configurable: true, enumerable: true }})");
            try { JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _); }
            finally { JSStringRelease(source); }
        }
    }

    private static IntPtr GetDocumentCookie(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var bindings = target?.Bindings;
        if (bindings?.cookies is { } jar && target is not null && bindings.BaseUrlString(target) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return MakeString(ctx, jar.GetDocumentCookie(uri));
        return MakeString(ctx, "");
    }

    

    /// <summary>queueMicrotask is a Web API, not ECMAScript. When the
    /// loaded JavaScriptCore exports the enqueue shim (Workstream A), the
    /// host function enqueues on the VM's native microtask queue, so
    /// ordering against promise continuations is the engine's own FIFO
    /// and no page-replaceable Promise can redirect it (a
    /// Promise.prototype.then route starves under a prototype patch).
    /// Otherwise (stock JavaScriptCore without the shim), install the
    /// WebIDL-enforcing Promise wrapper instead of leaving the global
    /// absent: a non-function argument throws a TypeError and the
    /// callback runs with no arguments. NCT_QM_NATIVE=1 captures the
    /// realm's native Promise at install time for the fallback path.</summary>
    private IntPtr CreateQueueMicrotaskFunction()
    {
        TraceMt($"CreateQueueMicrotaskFunction native={NativeMicrotaskAvailable} custom={CustomJscPresent}");
        if (NativeMicrotaskAvailable)
        {
            var fn = MakeHostFunction("queueMicrotask");
            // Web IDL shape: the callable host object reports JSC's
            // default function name ('' ) and length (0), and both are
            // non-writable (plain assignment silently fails), so
            // redefine them through Object.defineProperty — they are
            // configurable. The webappapis conformance checks pin
            // queueMicrotask.length === 1 and .name === 'queueMicrotask'.
            var shape = EvaluateFunction("(function (f, n, l) { Object.defineProperty(f, 'name', { value: n, configurable: true }); Object.defineProperty(f, 'length', { value: l, configurable: true }); })");
            if (shape != IntPtr.Zero)
            {
                var shapeBuffer = Marshal.AllocHGlobal(IntPtr.Size * 3);
                try
                {
                    Marshal.WriteIntPtr(shapeBuffer, 0, fn);
                    Marshal.WriteIntPtr(shapeBuffer, IntPtr.Size, MakeString(context, "queueMicrotask"));
                    Marshal.WriteIntPtr(shapeBuffer, IntPtr.Size * 2, JSValueMakeNumber(context, 1));
                    JSObjectCallAsFunction(context, shape, JSContextGetGlobalObject(context), 3, shapeBuffer, out _);
                }
                finally { Marshal.FreeHGlobal(shapeBuffer); }
            }
            return fn;
        }
        if (CustomJscPresent)
        {
            // A custom build without the enqueue export is a stale or
            // partial binary: surface a capability failure rather than
            // silently degrading host scheduling to a Promise path
            // (the fwcdn programme's invariant). queueMicrotask stays
            // uninstalled, as in Workstream A's native-only resolution.
            scheduler.Errors.Add("queueMicrotask unavailable: the custom JavaScriptCore build lacks NCTJSCEnqueueMicrotask (stale or partial native binary).");
            return IntPtr.Zero;
        }
        // Stock JavaScriptCore: the documented limited development
        // configuration (tools/javascriptcore/README.md). No NCT shim
        // exports exist there, so host scheduling falls back to a
        // WebIDL-validating Promise-based queueMicrotask. This path is
        // known-insufficient against page Promise replacement and
        // prototype patching (fixtures A/B fail on it by design); it
        // is not the production configuration and inherits none of
        // Workstream A's acceptance. The NCT_QM_NATIVE diagnostic
        // variant of this fallback, deleted on main by Workstream A,
        // is not restored.
        var source = JSStringCreateWithUTF8CString("(function queueMicrotask(fn) { if (typeof fn !== 'function') throw new TypeError('queueMicrotask requires a function.'); Promise.resolve().then(function () { fn(); }); })");
        try
        {
            var fn = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero || fn == IntPtr.Zero) return IntPtr.Zero;
            JSValueProtect(context, fn);
            return fn;
        }
        finally { JSStringRelease(source); }
    }

    private IntPtr QueueMicrotaskNative(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var enqueued = args.Length >= 1 && NCTJSCEnqueueMicrotask(context, args[0]);
        TraceMt($"enqueue queueMicrotask callCtx=0x{ctx:X} -> {(enqueued ? "ok" : "FAIL")}");
        if (!enqueued)
        {
            exception = MakeNamedError("TypeError", "queueMicrotask requires a function argument.");
            return JSValueMakeUndefined(ctx);
        }
        return JSValueMakeUndefined(ctx);
    }

    // ---- structuredClone (webappapis slice) ---------------------------

    //
    // The value half lives in script, where typeof/instanceof classify
    // exactly: primitives pass through; Date, RegExp (source and flags;
    // lastIndex resets, as the battery requires), ArrayBuffer (slice),
    // typed arrays and DataView (fresh buffer, same offset/length),
    // Map/Set (cloned keys and values), plain objects and arrays
    // (enumerable own string and symbol keys, holes kept), boxed
    // primitives, and Errors (same constructor, message, name and
    // cause; custom properties are dropped, as the battery requires)
    // recurse with a seen-map, so cycles and shared references keep
    // their identity, and class instances clone as plain objects (the
    // prototype is dropped, as the battery requires). Anything else
    // throws a DataCloneError: functions, symbols, promises, WeakMaps,
    // DOM nodes, and any other host object. The native half answers
    // one question the script cannot: whether a value is a host
    // wrapper (non-null JSC private data).
    // Blobs clone natively (bytes plus type); every other wrapper is
    // an explicit DataCloneError, never a silent plain-object copy.
    // Transfer lists are rejected with a DataCloneError: detaching
    // needs engine support this slice does not have.
    private void InstallStructuredClone()
    {
        SetGlobal("__nctHostClone", MakeHostFunction("cloneHostValue"));
        SetGlobal("structuredClone", EvaluateFunction(@"(function structuredClone(value) {
  function dataCloneError(message) {
    var e = new Error(message);
    e.name = 'DataCloneError';
    return e;
  }
  var options = arguments.length > 1 ? arguments[1] : undefined;
  if (options !== undefined && options !== null && typeof options !== 'object' && typeof options !== 'function') throw new TypeError('structuredClone options must be an object.');
  var transfer = (options === undefined || options === null) ? undefined : options.transfer;
  if (transfer !== undefined && transfer !== null) {
    if (typeof transfer === 'string' || ((typeof transfer !== 'object' && typeof transfer !== 'function') || typeof transfer.length !== 'number')) throw new TypeError('structuredClone transfer must be a sequence.');
    if (transfer.length > 0) throw dataCloneError('transfer is not supported in this slice.');
  }
  var seen = new Map();
  function copyOwn(from, to) {
    var keys = Object.keys(from);
    for (var i = 0; i < keys.length; i++) to[keys[i]] = clone(from[keys[i]]);
    if (typeof Object.getOwnPropertySymbols === 'function') {
      var syms = Object.getOwnPropertySymbols(from);
      for (var j = 0; j < syms.length; j++) {
        if (Object.prototype.propertyIsEnumerable.call(from, syms[j])) to[syms[j]] = clone(from[syms[j]]);
      }
    }
  }
  function clone(v) {
    if (v === null || v === undefined) return v;
    var t = typeof v;
    if (t === 'boolean' || t === 'number' || t === 'string' || t === 'bigint') return v;
    if (t === 'function' || t === 'symbol') throw dataCloneError('The value cannot be cloned.');
    var hosted = __nctHostClone(v);
    if (hosted !== undefined) {
      if (hosted instanceof Error) throw hosted;
      return hosted;
    }
    if (seen.has(v)) return seen.get(v);
    var out;
    if (v instanceof Date) { out = new Date(v.getTime()); seen.set(v, out); return out; }
    if (v instanceof RegExp) { out = new RegExp(v.source, v.flags); seen.set(v, out); return out; }
    if (v instanceof ArrayBuffer) {
      if (v.resizable || v.growable) throw dataCloneError('A resizable ArrayBuffer cannot be cloned in this slice.');
      out = v.slice(0); seen.set(v, out); return out;
    }
    if (typeof SharedArrayBuffer === 'function' && v instanceof SharedArrayBuffer) throw dataCloneError('A SharedArrayBuffer cannot be cloned in this slice.');
    if (typeof ArrayBuffer === 'function' && ArrayBuffer.isView(v)) {
      var buf = clone(v.buffer);
      if (v instanceof DataView) out = new DataView(buf, v.byteOffset, v.byteLength);
      else out = new v.constructor(buf, v.byteOffset, v.length);
      seen.set(v, out); return out;
    }
    if (v instanceof Map) { out = new Map(); seen.set(v, out); v.forEach(function (val, key) { out.set(clone(key), clone(val)); }); return out; }
    if (v instanceof Set) { out = new Set(); seen.set(v, out); v.forEach(function (val) { out.add(clone(val)); }); return out; }
    if (Array.isArray(v)) { out = new Array(v.length); seen.set(v, out); copyOwn(v, out); return out; }
    if (t === 'object') {
      var proto = Object.getPrototypeOf(v);
      if (proto === Object.prototype || proto === null) {
        out = (proto === null) ? Object.create(null) : {};
        seen.set(v, out); copyOwn(v, out); return out;
      }
      if (v instanceof Boolean || v instanceof Number || v instanceof String || v instanceof BigInt) {
        out = Object(v.valueOf()); seen.set(v, out); return out;
      }
      if (v instanceof Error) {
        var message = ('message' in v) ? v.message : '';
        try { out = new v.constructor(message); }
        catch (ignored) { out = new Error(message); }
        if (out.name !== v.name) { try { out.name = v.name; } catch (ignoredName) {} }
        if (v.cause !== undefined) { try { out.cause = clone(v.cause); } catch (ignoredCause) {} }
        seen.set(v, out); return out;
      }
      if (typeof Promise === 'function' && v instanceof Promise) throw dataCloneError('A Promise cannot be cloned.');
      if (typeof WeakMap === 'function' && v instanceof WeakMap) throw dataCloneError('A WeakMap cannot be cloned.');
      if (typeof WeakSet === 'function' && v instanceof WeakSet) throw dataCloneError('A WeakSet cannot be cloned.');
      if (typeof WeakRef === 'function' && v instanceof WeakRef) throw dataCloneError('A WeakRef cannot be cloned.');
      if (typeof FinalizationRegistry === 'function' && v instanceof FinalizationRegistry) throw dataCloneError('A FinalizationRegistry cannot be cloned.');
      // An ordinary object with a custom prototype (a class instance):
      // the prototype is dropped and the own properties are cloned
      // into a plain object, as the battery requires. Host wrappers
      // never reach here — __nctHostClone above already rejected them.
      out = {}; seen.set(v, out); copyOwn(v, out); return out;
    }
    throw dataCloneError('The value cannot be cloned in this slice.');
  }
  return clone(value);
})"));
    }

    private IntPtr CloneHostValue(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !JSValueIsObject(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var priv = JSObjectGetPrivate(args[0]);
        if (priv == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        object? target;
        try { target = GCHandle.FromIntPtr(priv).Target; }
        catch (Exception) { return JSValueMakeUndefined(ctx); }
        if (target is BlobHolder holder)
            return MakeBlobJsObject((byte[])holder.State.Data.Clone(), holder.State.Type);
        return MakeNamedError("DataCloneError", "The value cannot be cloned in this slice.");
    }

    private void PerformanceAdd(string name, string entryType, double startTime, double duration)
    {
        while (performanceEntries.Count >= 1000) performanceEntries.RemoveAt(0);
        performanceEntries.Add((name, entryType, startTime, duration));
    }

    private IntPtr PerformanceEntryObject((string Name, string EntryType, double StartTime, double Duration) entry)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "name", MakeString(context, entry.Name));
        SetProp(obj, "entryType", MakeString(context, entry.EntryType));
        SetProp(obj, "startTime", JSValueMakeNumber(context, entry.StartTime));
        SetProp(obj, "duration", JSValueMakeNumber(context, entry.Duration));
        return obj;
    }

    private IntPtr PerformanceMark(IntPtr ctx, IntPtr[] args, ref IntPtr exception)
    {
        if (args.Length < 1) { exception = MakeNamedError("TypeError", "performance.mark requires a name."); return JSValueMakeUndefined(ctx); }
        var name = ToManagedString(ctx, args[0]);
        double start = clock.Elapsed.TotalMilliseconds;
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var startTime = GetNamedProp(ctx, args[1], "startTime");
            if (!JSValueIsUndefined(ctx, startTime)) start = JSValueToNumber(ctx, startTime, out _);
        }
        if (start < 0) { exception = MakeNamedError("SyntaxError", "The startTime of a mark cannot be negative."); return JSValueMakeUndefined(ctx); }
        PerformanceAdd(name, "mark", start, 0);
        return PerformanceEntryObject((name, "mark", start, 0));
    }

    private double? PerformanceMarkTime(string name) =>
        performanceEntries.LastOrDefault(e => e.EntryType == "mark" && e.Name == name) is { } found && found.Name == name ? found.StartTime : null;

    private IntPtr PerformanceMeasure(IntPtr ctx, IntPtr[] args, ref IntPtr exception)
    {
        if (args.Length < 1) { exception = MakeNamedError("TypeError", "performance.measure requires a name."); return JSValueMakeUndefined(ctx); }
        var name = ToManagedString(ctx, args[0]);
        double? start = null, end = null, duration = null;

        double ResolveTime(IntPtr value, string what)
        {
            if (JSValueIsNumber(ctx, value)) return JSValueToNumber(ctx, value, out _);
            var markName = ToManagedString(ctx, value);
            if (PerformanceMarkTime(markName) is { } t) return t;
            throw new PlatformMeasureException($"The mark '{markName}' does not exist (measuring {what}).");
        }

        try
        {
            if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
            {
                var options = args[1];
                var durationValue = GetNamedProp(ctx, options, "duration");
                if (!JSValueIsUndefined(ctx, durationValue)) duration = JSValueToNumber(ctx, durationValue, out _);
                var startValue = GetNamedProp(ctx, options, "start");
                if (!JSValueIsUndefined(ctx, startValue)) start = ResolveTime(startValue, "start");
                var endValue = GetNamedProp(ctx, options, "end");
                if (!JSValueIsUndefined(ctx, endValue)) end = ResolveTime(endValue, "end");
            }
            else
            {
                if (args.Length >= 2 && !JSValueIsUndefined(ctx, args[1])) start = ResolveTime(args[1], "start");
                if (args.Length >= 3 && !JSValueIsUndefined(ctx, args[2])) end = ResolveTime(args[2], "end");
            }
        }
        catch (PlatformMeasureException ex) { exception = MakeNamedError("SyntaxError", ex.Message); return JSValueMakeUndefined(ctx); }

        double finalStart, finalDuration;
        if (duration is { } d)
        {
            if (d < 0) { exception = MakeNamedError("TypeError", "The duration of a measure cannot be negative."); return JSValueMakeUndefined(ctx); }
            finalDuration = d;
            finalStart = start ?? (end is { } e ? e - d : 0);
        }
        else
        {
            finalStart = start ?? 0;
            finalDuration = (end ?? clock.Elapsed.TotalMilliseconds) - finalStart;
        }
        PerformanceAdd(name, "measure", finalStart, finalDuration);
        return PerformanceEntryObject((name, "measure", finalStart, finalDuration));
    }

    private void PerformanceClear(IntPtr[] args, string entryType)
    {
        string? name = args.Length > 0 ? ToManagedString(context, args[0]) : null;
        performanceEntries.RemoveAll(e => e.EntryType == entryType && (name is null || e.Name == name));
    }

    private IntPtr PerformanceEntries(IntPtr ctx, string? type, string? name)
    {
        var matches = performanceEntries.Where(e => (type is null || e.EntryType == type) && (name is null || e.Name == name)).ToArray();
        return MakeArray(matches.Select(PerformanceEntryObject).ToArray());
    }

    // crypto.getRandomValues fills an integer typed array from the
    // operating system's random source (never Math.random); the
    // 64KiB quota and the float/BigInt exclusions follow the spec.
    // Typed-array type ordinals are pinned from the bundled
    // JavaScriptCore headers (JSValueRef.h): integer views are
    // 0-6, Float32/Float64 are 7-8, BigInt views are 11-12.
    private IntPtr CryptoGetRandomValues(IntPtr ctx, IntPtr[] args, ref IntPtr exception)
    {
        var arrayType = args.Length >= 1 ? JSValueGetTypedArrayType(ctx, args[0]) : 10;
        if (args.Length < 1 || arrayType < 0 || arrayType > 6)
        {
            exception = MakeNamedError("TypeError", "getRandomValues requires an integer typed array.");
            return JSValueMakeUndefined(ctx);
        }
        // The byte length comes from JSObjectGetTypedArrayByteLength:
        // the BytesPtr out-parameter reads 0 on this JavaScriptCore
        // build (measured, Checks section 83), while the pointer
        // itself is the live backing store.
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, args[0], out _);
        var byteLength = JSObjectGetTypedArrayByteLength(ctx, args[0]);
        if (ptr == IntPtr.Zero) { exception = MakeNamedError("TypeError", "getRandomValues requires an integer typed array."); return JSValueMakeUndefined(ctx); }
        if (byteLength > 65536) { exception = MakeNamedError("QuotaExceededError", "getRandomValues is limited to 65536 bytes per call."); return JSValueMakeUndefined(ctx); }
        var bytes = new byte[(int)byteLength];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return args[0];
    }

    private IntPtr CryptoRandomUuid(IntPtr ctx)
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0f) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3f) | 0x80);
        var hex = Convert.ToHexString(bytes).ToLowerInvariant();
        var uuid = $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
        return MakeString(ctx, uuid);
    }

    // subtle.digest for the SHA family, resolved with a real
    // ArrayBuffer over a CRT-owned copy (the engine frees it
    // through the deallocator when the buffer is collected).
    private IntPtr CryptoDigest(IntPtr ctx, IntPtr[] args, ref IntPtr exception)
    {
        string algorithm = "";
        if (args.Length >= 1)
            algorithm = JSValueIsObject(ctx, args[0]) ? ToManagedString(ctx, GetNamedProp(ctx, args[0], "name")) : ToManagedString(ctx, args[0]);
        byte[] data = [];
        if (args.Length >= 2)
        {
            // Same measured quirk as getRandomValues: lengths come
            // from the dedicated ByteLength functions, not the
            // BytesPtr out-parameters. The kind decides which pair.
            var kind = JSValueGetTypedArrayType(ctx, args[1]);
            var (ptr, length) = kind == 9
                ? (JSObjectGetArrayBufferBytesPtr(ctx, args[1], out _), JSObjectGetArrayBufferByteLength(ctx, args[1]))
                : (JSObjectGetTypedArrayBytesPtr(ctx, args[1], out _), JSObjectGetTypedArrayByteLength(ctx, args[1]));
            if (ptr != IntPtr.Zero && length <= 64 * 1024 * 1024)
            {
                data = new byte[(int)length];
                Marshal.Copy(ptr, data, 0, data.Length);
            }
        }
        byte[] hash;
        try
        {
            hash = algorithm.ToUpperInvariant() switch
            {
                "SHA-1" => System.Security.Cryptography.SHA1.HashData(data),
                "SHA-256" => System.Security.Cryptography.SHA256.HashData(data),
                "SHA-384" => System.Security.Cryptography.SHA384.HashData(data),
                "SHA-512" => System.Security.Cryptography.SHA512.HashData(data),
                _ => throw new PlatformMeasureException($"Unsupported digest algorithm '{algorithm}'."),
            };
        }
        catch (PlatformMeasureException ex)
        {
            // Workstream C: native deferred rejection (see
            // ResolvedPromise) — no read of the global Promise.
            return RejectedPromise(ctx, MakeNamedError("NotSupportedError", ex.Message));
        }
        var buffer = CryptoMalloc((nuint)hash.Length);
        Marshal.Copy(hash, 0, buffer, hash.Length);
        var arrayBuffer = JSObjectMakeArrayBufferWithBytesNoCopy(ctx, buffer, (nuint)hash.Length, arrayBufferDeallocator, IntPtr.Zero);
        return ResolvedPromise(ctx, arrayBuffer);
    }
}

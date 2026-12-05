using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Nct.Layout.Browser;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;

namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// The DOM bindings: a `document` global whose objects are thin wrappers over
/// BrowserDocument node identities — the engine architecture rule (wrappers
/// refer to node identities; there is no second tree). Every mutation goes
/// through the façade, so script changes land in the same mutation journal as
/// any other edit and the next whole-document style/layout pass sees them.
///
/// v1 surface: document.getElementById / createElement / createTextNode / body /
/// documentElement; element tagName, id, textContent, getAttribute,
/// setAttribute, appendChild, remove. Later additions: querySelector(All),
/// parentElement, children, classList, events, lang, insertAdjacentHTML
/// (Lexbor fragment parse), innerHTML (same fragment path; the getter
/// serializes the live subtree), prepend, a navigator global, a window
/// self-reference, the timer functions (setTimeout/setInterval and their
/// clears, registered on the engine's task scheduler) and queueMicrotask
/// (language/languages). Wrapper identity is stable per context:
/// the same node always yields the same JS object (cache + JSValueProtect);
/// the private data is a GCHandle to the managed target, freed by the class
/// finalize callback or at binding disposal.
/// </summary>
internal sealed class DomBindings : IDisposable
{
    private const string Lib = "JavaScriptCore";

    private readonly IntPtr context;
    // The realm construction's returned objects (Option E): the
    // final globalThis proxy and the realm's Window.prototype /
    // EventTarget.prototype, handed over by the engine, which
    // created the realm through NCTJSCCreateRealmContext. The
    // EventTarget.prototype is authoritative -- the same object the
    // global's chain reaches -- and is adopted, never re-created,
    // in InstallRealmInfrastructure.
    private readonly IntPtr realmGlobalThis;
    private readonly IntPtr realmWindowPrototype;
    private readonly IntPtr realmEventTargetPrototype;
    private readonly BrowserDocument document;
    private readonly Dictionary<string, IntPtr> wrappers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BrowserDocument.Node> seenNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> classLists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> liveCollections = new(StringComparer.Ordinal);
    private IntPtr liveCollectionClass;
    private IntPtr namedNodeMapClass;
    private readonly Dictionary<string, IntPtr> namedNodeMaps = new(StringComparer.Ordinal);
    private IntPtr nodeListClass;
    private readonly Dictionary<string, IntPtr> nodeLists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> datasets = new(StringComparer.Ordinal);
    private IntPtr datasetClass;
    private readonly HashSet<string> fragmentIds = new(StringComparer.Ordinal);
    // Tranche 2 (Part B): template contents + detached documents.
    // nodeDocumentKeys maps a facade node id to the key of the
    // detached document that owns it; absence means the page
    // document. detachedRoots maps a detached document's root
    // element id to its state, so ownership resolves by walking
    // the parent chain as well as by the explicit map.
    private readonly Dictionary<string, string> nodeDocumentKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DetachedDocumentState> detachedDocuments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DetachedDocumentState> detachedRoots = new(StringComparer.Ordinal);
    private IntPtr implementationClass;
    private IntPtr detachedDocumentClass;
    private IntPtr documentTypePrototype;
    private IntPtr mainImplementationObject;
    private readonly record struct ListenerEntry(IntPtr Function, bool Capture, bool Once, bool IsHandlerProp = false);
    private readonly Dictionary<string, Dictionary<string, List<ListenerEntry>>> listeners = new(StringComparer.Ordinal);
    // DS1: the script execution coordinator (design record:
    // tasks-lists/youtube-capability-programme.md, DS1). The
    // coordinator is document-scoped: it lives here, in the
    // per-document bindings, and PageContext owns it in the
    // design's terms (the bindings instance is created per
    // context and executes through the context's existing
    // execution owner -- the callbacks the drain runs inside
    // already execute under the owner's claim in owner mode).
    private enum ScriptProvenance { Parser, Created, Fragment }
    private enum ScriptPreparation { Unprepared, Prepared, NotExecutable, ModuleDeferred }
    private enum ScriptFetchState { NotRequested, Fetching, Fetched, Failed }

    /// <summary>DS2's scheduling categories, fixed at preparation
    /// from the record's force-async state: an async script's
    /// delivery is posted the moment its fetch completes; an
    /// ordered script (async = false assigned before preparation)
    /// is delivered only when every ordered script prepared
    /// before it has reached its own delivery. A later
    /// async-property change does not move a prepared script
    /// between categories -- preparation is when the standard
    /// places the script on its list.</summary>
    private enum ScriptScheduling { Async, Ordered }

    /// <summary>The element-owned script state record (DS1): one
    /// per script element the coordinator has seen, keyed by node
    /// id in scriptStates. A script element with NO record reads
    /// as the default record -- parser provenance, not started,
    /// no force-async: the coordinator never prepares parser
    /// scripts (the navigation pass owns them outright, including
    /// when page code moves them), so no record is needed until
    /// one of the record's facts changes.</summary>
    private sealed class ScriptState
    {
        public ScriptProvenance Provenance = ScriptProvenance.Parser;
        public bool AlreadyStarted;
        public bool ForceAsync;
        public ScriptPreparation Preparation = ScriptPreparation.Unprepared;
        public string? PreparationDocumentKey;
        public ScriptFetchState FetchState = ScriptFetchState.NotRequested;
        public string? LastError;
        // DS2: the external-classic fetch record. Scheduling and
        // Sequence are fixed at preparation; RequestUrl is the
        // resolved URL captured at preparation (the fetch's
        // identity -- a later src change cannot move it);
        // FinalUrl is the response URL after redirects (the
        // executed script's source URL); FetchedSource holds a
        // completed fetch an ordered script is still queued
        // behind; FetchError is the resource-failure message when
        // FetchState is Failed. The evaluation outcome stays in
        // LastError: a fetched script that throws is an uncaught
        // page error, never a resource failure -- the advisor's
        // Q4 taxonomy, kept apart in the record itself.
        public ScriptScheduling Scheduling;
        public long Sequence;
        public string? RequestUrl;
        public string? FinalUrl;
        public string? FetchedSource;
        public string? FetchError;
        // DS4: the request configuration snapshotted at
        // preparation, like the scheduling category -- the
        // crossorigin mode the classic fetch resolves through
        // the shared CORS configuration path (None = the
        // ordinary checked fetch, no CORS evaluation), and
        // whether this element's load-delay obligation is
        // currently held (set at preparation, cleared exactly
        // once by the terminal disposition: execution + event,
        // error delivery, or retirement).
        public PageScriptCorsMode CorsMode;
        public string? Integrity;
        public bool LoadDelayHeld;
    }

    private readonly Dictionary<string, ScriptState> scriptStates = new(StringComparer.Ordinal);
    private readonly Queue<string> scriptCandidates = new();
    private readonly HashSet<string> scriptCandidateSet = new(StringComparer.Ordinal);
    private int scriptOperationDepth;
    // DS2: the preparation sequence and the ordered queue (in
    // preparation order). DS4: the load-delay accounting the
    // step-0 Q7 design placed here -- a counter of OBLIGATIONS,
    // one per prepared dynamic script element (classic external
    // or module), held from preparation until the element's
    // terminal disposition (execution + its event, its error
    // delivery, or its retirement). It deliberately does NOT
    // count fetches: a fetched script still queued behind an
    // ordered head, and a module whose graph is still being
    // prepared, both carry their obligation until they complete.
    // Nothing here fires lifecycle events -- the pass consults
    // the counter at its single lifecycle firing point, so no
    // second firing path can grow.
    private long scriptSequence;
    private readonly List<(BrowserDocument.Node Node, ScriptState State)> orderedScriptQueue = [];
    private int pendingDynamicScriptObligations;

    /// <summary>The dynamic-script load-delay obligations
    /// currently held (DS4): the navigation pass reads this at
    /// its single lifecycle firing point and waits for it to
    /// reach zero before firing the window load event.</summary>
    internal int PendingDynamicScriptObligations => pendingDynamicScriptObligations;

    private void HoldLoadDelay(ScriptState state)
    {
        if (state.LoadDelayHeld) return;
        state.LoadDelayHeld = true;
        pendingDynamicScriptObligations++;
    }

    private void ReleaseLoadDelay(ScriptState state)
    {
        if (!state.LoadDelayHeld) return;
        state.LoadDelayHeld = false;
        pendingDynamicScriptObligations--;
    }
    private readonly Stack<BrowserDocument.Node> currentScriptStack = new();
    private readonly Dictionary<string, IntPtr> scriptHandlerValues = new(StringComparer.Ordinal);
    private IntPtr scriptElementClass;
    private IntPtr characterDataClass;
    private IntPtr scriptElementPrototype;
    private readonly Dictionary<string, string> dialogReturnValues = new(StringComparer.Ordinal);
    private IntPtr classListClass;
    private IntPtr eventClass;
    private IntPtr uiEventClass;
    private IntPtr mouseEventClass;
    private IntPtr pointerEventClass;
    private IntPtr keyboardEventClass;
    private IntPtr focusEventClass;
    private IntPtr wheelEventClass;
    private IntPtr inputEventClass;
    private IntPtr compositionEventClass;
    private IntPtr animationEventClass;
    private IntPtr mediaQueryListEventClass;
    private IntPtr mediaQueryListClass;
    private IntPtr attrClass;
    private readonly List<MqlState> mediaQueryLists = [];
    private readonly List<IntPtr> allocations = [];
    private readonly JsTaskScheduler scheduler;
    private readonly IControlBridge? controls;
    private readonly IElementLayoutBridge? layout;
    private readonly IAnimationBridge? animations;
    private readonly IFontLoadingBridge? fonts;
    private IntPtr hostFunctionClass;
    private IntPtr functionPrototype;
    private IntPtr queueMicrotaskFunction;

    // Native microtask support (Workstream A): the custom JSC build
    // exports NCTJSCEnqueueMicrotask, and callbacks ride the VM's own
    // microtask queue as dispatcher tasks — true FIFO against native
    // promise jobs, with no page-replaceable global consulted. The
    // static registry routes the shim's uncaught-exception callback
    // (registered once per process by JavaScriptCoreEngine) to the
    // bindings instance that owns the reporting context.
    private static readonly object microtaskGate = new();
    private static readonly Dictionary<IntPtr, WeakReference<DomBindings>> microtaskBindings = new();

    // Diagnostic routing trace (NCT_REJECTION_TRACE=1, inert by
    // default; the NCT_SPIN_TRACE pattern): every rejection-reporting
    // hop logs the context pointer, this instance's id and the
    // outstanding-set state, so a bare-engine run and a full-page run
    // can be compared hop by hop. Instance ids are process-wide and
    // monotonic, so a superseded bindings instance is visible as a
    // different id on the same context pointer.
    private static int bindingsInstanceSeq;
    internal readonly int InstanceId;
    private static bool RejTraceEnabled => Environment.GetEnvironmentVariable("NCT_REJECTION_TRACE") == "1";
    private void TraceRej(string message)
    {
        if (RejTraceEnabled) BrowserDebugLog.Log("rejtrace", $"b#{InstanceId} ctx=0x{context:X} {message}");
    }
    private static void TraceRejStatic(IntPtr ctx, string message)
    {
        if (RejTraceEnabled) BrowserDebugLog.Log("rejtrace", $"ctx=0x{ctx:X} {message}");
    }

    // Microtask-lifetime trace (NCT_MICROTASK_TRACE=1, inert by
    // default; the NCT_REJECTION_TRACE pattern): every native
    // microtask enqueue result, bindings registration and disposal
    // (with the registry owner at disposal time) is logged under a
    // process-wide sequence, so the four lifetimes the invalidation
    // seam conflates -- native context, binding instance, document
    // generation, queued callback -- can be told apart hop by hop.
    private static int mtSeq;
    private static bool MtTraceEnabled => Environment.GetEnvironmentVariable("NCT_MICROTASK_TRACE") == "1";
    private void TraceMt(string message)
    {
        if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"#{System.Threading.Interlocked.Increment(ref mtSeq)} b#{InstanceId} ctx=0x{context:X} {message}");
    }
    // Custom-element trace (NCT_CE_TRACE=1, inert by default; the
    // NCT_REJECTION_TRACE pattern): define entry/acceptance, the
    // define sweep's candidate discovery, upgrade entry and every
    // upgrade outcome (including the constructor exception's
    // name/message/stack), host-bridge consumption and
    // connectedCallback delivery. It exists because the upgrade
    // machinery reports failures only into scheduler.Errors, which
    // reaches no headless surface (the A3.4 instrumentation gap):
    // with the trace on, the same events land in the debug log an
    // attempt captures.
    private static bool CeTraceEnabled => Environment.GetEnvironmentVariable("NCT_CE_TRACE") == "1";
    private void TraceCe(string message)
    {
        if (CeTraceEnabled) BrowserDebugLog.Log("cetrace", $"b#{InstanceId} ctx=0x{context:X} {message}");
    }

    // Registered-member brand trace (NCT_QS_TRACE=1, inert by
    // default): every brand REJECTION in the A3.3 registry is
    // logged with the receiver classification, so an Illegal
    // invocation splits into an identity failure (SafeTargetOf
    // null: the receiver carries no Target private data) and a
    // classification failure (a recognized target the brand
    // rejects), with the exact inputs the brand consulted.
    private static bool QsTraceEnabled => Environment.GetEnvironmentVariable("NCT_QS_TRACE") == "1";

    /// <summary>Renders a JS exception value for the CE trace:
    /// name, message and stack when the value carries them (an
    /// Error object), else its plain string form. Never throws;
    /// used only on trace paths.</summary>
    private string DescribeExceptionForTrace(IntPtr exception)
    {
        try
        {
            if (exception == IntPtr.Zero) return "<no exception value>";
            if (JSValueIsObject(context, exception))
            {
                var nameValue = GetPropEx(context, exception, "name", out _);
                var messageValue = GetPropEx(context, exception, "message", out _);
                var nameText = nameValue == IntPtr.Zero ? "" : ToManagedString(context, nameValue);
                var messageText = messageValue == IntPtr.Zero ? "" : ToManagedString(context, messageValue);
                if (nameText.Length > 0 || messageText.Length > 0)
                {
                    var stackValue = GetPropEx(context, exception, "stack", out _);
                    var stackText = stackValue == IntPtr.Zero ? "" : ToManagedString(context, stackValue);
                    return $"{nameText}: {messageText}" + (stackText.Length > 0 ? $" | stack: {stackText}" : "");
                }
            }
            return ToManagedString(context, exception);
        }
        catch { return "<undescribable exception value>"; }
    }
    private static readonly Lazy<bool> nativeMicrotaskAvailable = new(ProbeNativeMicrotask);
    internal static bool NativeMicrotaskAvailable => nativeMicrotaskAvailable.Value;

    private static bool ProbeNativeMicrotask() =>
        NativeLibrary.TryLoad(Lib, typeof(DomBindings).Assembly, null, out var handle)
        && NativeLibrary.TryGetExport(handle, "NCTJSCEnqueueMicrotask", out _);

    private static readonly Lazy<bool> customJscPresent = new(ProbeCustomJsc);

    /// <summary>True when the loaded JavaScriptCore is NCT's custom
    /// build — identified by the module-shim export, present in every
    /// custom build since the shim landed — rather than a stock build.
    /// The distinction decides what a missing NCTJSCEnqueueMicrotask
    /// means: on a custom build it is a stale or partial binary (a
    /// capability failure to surface); on a stock build it selects the
    /// documented limited development configuration (see
    /// CreateQueueMicrotaskFunction).</summary>
    internal static bool CustomJscPresent => customJscPresent.Value;

    private static bool ProbeCustomJsc() =>
        NativeLibrary.TryLoad(Lib, typeof(DomBindings).Assembly, null, out var handle)
        && NativeLibrary.TryGetExport(handle, "NCTJSCSetModuleFetchCallback", out _);

    /// <summary>The shim's uncaught-exception entry point (routed by
    /// JavaScriptCoreEngine): the original thrown value from a
    /// microtask callback — or, through the same event-loop hook, an
    /// uncaught internal-job exception — reaches the owning page's
    /// error reporting. Never throws back into the engine.</summary>
    internal static void OnNativeUncaughtException(IntPtr ctx, IntPtr value)
    {
        try
        {
            DomBindings? bindings;
            lock (microtaskGate)
            {
                if (!microtaskBindings.TryGetValue(ctx, out var weak) || !weak.TryGetTarget(out bindings)) return;
            }
            bindings.RecordUncaughtException(value);
        }
        catch { /* the reporting path must never throw into the engine */ }
    }

    private void RecordUncaughtException(IntPtr value)
    {
        if (disposed) return;
        var text = value == IntPtr.Zero ? "" : ToManagedString(context, value);
        DispatchErrors.Add(text);
        scheduler.Errors.Add(text);
    }

    /// <summary>Enqueues a callback value on the VM's native microtask
    /// queue. False when the context is disposed or the loaded
    /// JavaScriptCore has no shim export.</summary>
    internal bool EnqueueNativeMicrotask(IntPtr callback)
    {
        if (disposed || !NativeMicrotaskAvailable) return false;
        var enqueued = NCTJSCEnqueueMicrotask(context, callback);
        TraceMt($"enqueue native -> {(enqueued ? "ok" : "FAIL")}");
        return enqueued;
    }

    // ---- Promise rejection reporting (Workstream B) -----------------
    // The shim's tracker override (base implementation first, then a
    // forward to the host) and the VM's realm unhandledRejectionCallback
    // feed two entry points here:
    //  - UnhandledRejectionNotify is a JS host function installed as
    //    the realm callback. The VM calls it at checkpoint exhaustion
    //    with (promise, reason) for promises still unhandled then. Per
    //    the advisor's amendment it must NOT dispatch the event inside
    //    the checkpoint: it only protects the two values (temporary
    //    rooting for a pending notification) and posts a task to the
    //    page scheduler.
    //  - OnNativePromiseRejection is the tracker's managed forward
    //    (routed by JavaScriptCoreEngine, keyed by context through the
    //    same registry Workstream A uses). Only Handle matters here:
    //    Reject needs no action (the VM's own list drives the notify
    //    callback), while a Handle for an already-reported promise
    //    schedules rejectionhandled as a subsequent task.
    // Outstanding (already-reported) promises are tracked WEAKLY:
    // nothing here JSValueProtects a reported promise, so one the
    // page drops can still be collected -- the HTML outstanding list
    // may be forgotten at any time. Identity is two-layer (B
    // corrections): the bare-pointer set below is a candidate filter
    // (a live object's address is stable, so it has no false
    // negatives), and the intrinsic WeakSet beside it is the
    // authoritative, GC-aware membership test (see its comment).
    // Identity for a later rejectionhandled comes from the tracker
    // forward itself (the live promise and its current reason), not
    // from stored refs.
    private static readonly Lazy<bool> nativeRejectionAvailable = new(ProbeNativeRejection);
    internal static bool NativeRejectionAvailable => nativeRejectionAvailable.Value;

    private static bool ProbeNativeRejection() =>
        NativeLibrary.TryLoad(Lib, typeof(DomBindings).Assembly, null, out var handle)
        && NativeLibrary.TryGetExport(handle, "NCTJSCSetUnhandledRejectionCallback", out _)
        && NativeLibrary.TryGetExport(handle, "NCTJSCPromiseIsHandled", out _);

    private IntPtr rejectionEventClass;
    private IntPtr rejectionNotifyFunction;
    private readonly HashSet<IntPtr> outstandingRejections = new();
    // GC-aware outstanding identity (B corrections): the bare-pointer
    // set above is only a candidate filter. A collected promise's
    // address can be recycled by an unrelated promise, and a raw
    // pointer cannot tell the two apart. The AUTHORITATIVE membership
    // test is an intrinsic WeakSet held natively: created at install,
    // protected for this bindings' lifetime, never exposed to page
    // script (its add/has/delete functions are captured at creation,
    // so later prototype patching cannot reach them). WeakSet
    // membership is engine object identity — the GC removes a
    // collected promise's entry itself, and a recycled address is a
    // different object that can never match. The set is consulted
    // inside the posted delivery task, never in the tracker forward,
    // so no JS runs on the tracker's call stack.
    private IntPtr outstandingWeakSet;
    private IntPtr weakSetAddFn;
    private IntPtr weakSetHasFn;
    private IntPtr weakSetDeleteFn;
    private readonly HashSet<IntPtr> dispatchingRejections = new();
    private readonly HashSet<IntPtr> handledDuringDispatch = new();
    private readonly List<(IntPtr Promise, IntPtr Reason)> pendingRejectionProtects = [];
    private readonly List<(IntPtr Promise, IntPtr Reason)> constructedRejectionValues = [];
    private readonly Dictionary<string, IntPtr> windowHandlerProps = new(StringComparer.Ordinal);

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

    private static readonly GetPropertyCallback getRejectionPromise = GetRejectionPromise;
    private static readonly GetPropertyCallback getRejectionReason = GetRejectionReason;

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
        if (JSValueIsObject(ctx, value) && JSObjectIsFunction(ctx, value))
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
    private readonly List<IntPtr> hostFunctionObjects = [];
    private IntPtr xhrUploadClass;
    private readonly Dictionary<int, IntPtr> timerCallbacks = new();
    private readonly Dictionary<int, IntPtr[]> timerExtraArgs = new();

    // Native callback delegates, rooted for the process lifetime: JSC calls
    // through these function pointers whenever script touches a wrapper.
    private static readonly GetPropertyCallback getTagName = GetTagName;
    private static readonly GetPropertyCallback getIframeRealm = GetIframeRealm;
    private static readonly GetPropertyCallback getId = GetId;
    private static readonly SetPropertyCallback setId = SetId;
    private static readonly GetPropertyCallback getSrc = GetSrc;
    private static readonly GetPropertyCallback getHref = GetHref;
    private static readonly GetPropertyCallback getRel = GetRel;
    private static readonly SetPropertyCallback setSrc = SetSrc;
    private static readonly SetPropertyCallback setHref = SetHref;
    private static readonly SetPropertyCallback setRel = SetRel;
    private static readonly GetPropertyCallback getTextContent = GetTextContent;
    private static readonly SetPropertyCallback setTextContent = SetTextContent;
    private static readonly GetPropertyCallback getInnerHTML = GetInnerHTML;
    private static readonly SetPropertyCallback setInnerHTML = SetInnerHTML;
    private static readonly CallAsFunctionCallback callCanvasGetContext = CallCanvasGetContext;
    private static readonly CallAsFunctionCallback callCanvasToDataUrl = CallCanvasToDataUrl;
    private static readonly CallAsFunctionCallback callGetAttribute = CallGetAttribute;
    private static readonly CallAsFunctionCallback callGetBBox = CallGetBBox;
    private static readonly CallAsFunctionCallback callSetAttribute = CallSetAttribute;
    private static readonly CallAsFunctionCallback callRemoveAttribute = CallRemoveAttribute;
    private static readonly CallAsFunctionCallback callHasAttribute = CallHasAttribute;
    private static readonly CallAsFunctionCallback callHasAttributes = CallHasAttributes;
    private static readonly CallAsFunctionCallback callAppendChild = CallAppendChild;
    private static readonly CallAsFunctionCallback callRemove = CallRemove;
    private static readonly GetPropertyCallback getDocumentElement = GetDocumentElement;
    private static readonly GetPropertyCallback getBody = GetBody;
    private static readonly GetPropertyCallback getHead = GetHead;
    private static readonly CallAsFunctionCallback callGetElementById = CallGetElementById;
    private static readonly CallAsFunctionCallback callCreateElement = CallCreateElement;
    private static readonly CallAsFunctionCallback callCreateElementNS = CallCreateElementNS;
    private static readonly CallAsFunctionCallback callCreateTextNode = CallCreateTextNode;
    private static readonly GetPropertyCallback getTemplateContent = GetTemplateContent;
    private static readonly GetPropertyCallback getSlotName = GetSlotName;
    private static readonly SetPropertyCallback setSlotName = SetSlotName;
    private static readonly GetPropertyCallback getAssignedSlot = GetAssignedSlot;
    private static readonly CallAsFunctionCallback callSlotAssignedNodes = CallSlotAssignedNodes;
    private static readonly CallAsFunctionCallback callSlotAssignedElements = CallSlotAssignedElements;
    private static readonly GetPropertyCallback getOwnerDocument = GetOwnerDocument;
    private static readonly GetPropertyCallback getDocumentOwnerDocument = GetDocumentOwnerDocument;
    private static readonly GetPropertyCallback getImplementation = GetImplementation;
    private static readonly CallAsFunctionCallback callImportNode = CallImportNode;
    private static readonly CallAsFunctionCallback callAdoptNode = CallAdoptNode;
    private static readonly CallAsFunctionCallback callImplHasFeature = CallImplHasFeature;
    private static readonly CallAsFunctionCallback callImplCreateHTMLDocument = CallImplCreateHTMLDocument;
    private static readonly CallAsFunctionCallback callImplCreateDocumentType = CallImplCreateDocumentType;
    private static readonly GetPropertyCallback getDetachedMarker = GetDetachedMarker;
    private static readonly GetPropertyCallback getDetachedNodeType = GetDetachedNodeType;
    private static readonly GetPropertyCallback getDetachedNodeName = GetDetachedNodeName;
    private static readonly GetPropertyCallback getDetachedDocumentElement = GetDetachedDocumentElement;
    private static readonly GetPropertyCallback getDetachedHead = GetDetachedHead;
    private static readonly GetPropertyCallback getDetachedBody = GetDetachedBody;
    private static readonly GetPropertyCallback getDetachedTitle = GetDetachedTitle;
    private static readonly SetPropertyCallback setDetachedTitle = SetDetachedTitle;
    private static readonly GetPropertyCallback getDetachedImplementation = GetDetachedImplementation;
    private static readonly GetPropertyCallback getDetachedDoctype = GetDetachedDoctype;
    private static readonly CallAsFunctionCallback callDetachedCreateElement = CallDetachedCreateElement;
    private static readonly CallAsFunctionCallback callDetachedCreateElementNS = CallDetachedCreateElementNS;
    private static readonly CallAsFunctionCallback callDetachedCreateTextNode = CallDetachedCreateTextNode;
    private static readonly CallAsFunctionCallback callDetachedCreateComment = CallDetachedCreateComment;
    private static readonly CallAsFunctionCallback callDetachedCreateDocumentFragment = CallDetachedCreateDocumentFragment;
    private static readonly CallAsFunctionCallback callDetachedImportNode = CallDetachedImportNode;
    private static readonly CallAsFunctionCallback callDetachedAdoptNode = CallDetachedAdoptNode;
    private static readonly CallAsFunctionCallback callDetachedGetElementById = CallDetachedGetElementById;
    private static readonly GetPropertyCallback getDocumentScripts = GetDocumentScripts;
    private static readonly GetPropertyCallback getDocumentReadyState = GetDocumentReadyState;
    private static readonly GetPropertyCallback getDocumentVisibilityState = GetDocumentVisibilityState;
    private static readonly CallAsFunctionCallback callDocumentHasFocus = CallDocumentHasFocus;
    private static readonly GetPropertyCallback getDetachedScripts = GetDetachedScripts;
    private static readonly GetPropertyCallback getDetachedReadyState = GetDetachedReadyState;
    private static readonly FinalizeCallback finalizeCallback = OnFinalize;
    private static readonly CallAsFunctionCallback callQuerySelector = CallQuerySelector;
    private static readonly CallAsFunctionCallback callMatches = CallMatches;
    private static readonly CallAsFunctionCallback callQuerySelectorAll = CallQuerySelectorAll;
    private static readonly CallAsFunctionCallback callGetElementsByTagName = CallGetElementsByTagName;
    private static readonly CallAsFunctionCallback callGetElementsByClassName = CallGetElementsByClassName;
    private static readonly GetPropertyCallback getCollectionProperty = CollectionGetProperty;
    private static readonly HasPropertyCallback hasCollectionProperty = CollectionHasProperty;
    private static readonly GetPropertyCallback getNamedNodeMapProperty = NamedNodeMapGetProperty;
    private static readonly HasPropertyCallback hasNamedNodeMapProperty = NamedNodeMapHasProperty;
    private static readonly HasPropertyCallback hasClassListProperty = ClassListHasProperty;
    private static readonly GetPropertyCallback getClassListProperty = ClassListGetProperty;
    private static readonly SetPropertyCallback setClassListProperty = ClassListSetProperty;
    private static readonly HasPropertyCallback hasNodeListProperty = NodeListHasProperty;
    private static readonly GetPropertyCallback getNodeListProperty = NodeListGetProperty;
    private static readonly GetPropertyCallback getNodeType = GetNodeType;
    private static readonly GetPropertyCallback getNodeName = GetNodeName;
    private static readonly GetPropertyCallback getNodeValue = GetNodeValue;
    private static readonly SetPropertyCallback setNodeValue = SetNodeValue;
    private static readonly GetPropertyCallback getData = GetData;
    private static readonly SetPropertyCallback setData = SetData;
    private static readonly GetPropertyCallback getDataLength = GetDataLength;
    private static readonly CallAsFunctionCallback callSubstringData = CallSubstringData;
    private static readonly CallAsFunctionCallback callAppendData = CallAppendData;
    private static readonly CallAsFunctionCallback callInsertData = CallInsertData;
    private static readonly CallAsFunctionCallback callDeleteData = CallDeleteData;
    private static readonly CallAsFunctionCallback callReplaceData = CallReplaceData;
    private static readonly CallAsFunctionCallback callSplitText = CallSplitText;
    private static readonly GetPropertyCallback getFirstChild = GetFirstChild;
    private static readonly GetPropertyCallback getLastChild = GetLastChild;
    private static readonly GetPropertyCallback getChildNodes = GetChildNodes;
    private static readonly GetPropertyCallback getParentNode = GetParentNode;
    private static readonly GetPropertyCallback getNextSibling = GetNextSibling;
    private static readonly GetPropertyCallback getPreviousSibling = GetPreviousSibling;
    private static readonly GetPropertyCallback getDataset = GetDataset;
    private static readonly CallAsFunctionCallback callCloneNode = CallCloneNode;
    private static readonly CallAsFunctionCallback callCreateDocumentFragment = CallCreateDocumentFragment;
    private static readonly CallAsFunctionCallback callInsertBefore = CallInsertBefore;
    private static readonly CallAsFunctionCallback callRemoveChild = CallRemoveChild;
    private static readonly CallAsFunctionCallback callAttachShadow = CallAttachShadow;
    private static readonly GetPropertyCallback getShadowRoot = GetShadowRoot;
    private static readonly GetPropertyCallback getShadowHost = GetShadowHost;
    private static readonly GetPropertyCallback getShadowMode = GetShadowMode;
    private static readonly GetPropertyCallback getShadowNodeType = GetShadowNodeType;
    private static readonly GetPropertyCallback getDatasetProperty = DatasetGetProperty;
    private static readonly SetPropertyCallback setDatasetProperty = DatasetSetProperty;
    private static readonly HasPropertyCallback hasDatasetProperty = DatasetHasProperty;
    private static readonly DeletePropertyCallback deleteDatasetProperty = DatasetDeleteProperty;
    private static readonly GetPropertyCallback getStorageProperty = StorageGetProperty;
    private static readonly SetPropertyCallback setStorageProperty = StorageSetProperty;
    private static readonly HasPropertyCallback hasStorageProperty = StorageHasProperty;
    private static readonly DeletePropertyCallback deleteStorageProperty = StorageDeleteProperty;
    private static readonly GetPropertyNamesCallback getStoragePropertyNames = StorageGetPropertyNames;
    private static readonly GetPropertyCallback getParentElement = GetParentElement;
    private static readonly GetPropertyCallback getChildren = GetChildren;
    private static readonly GetPropertyCallback getAttributes = GetAttributes;
    private static readonly GetPropertyCallback getLabelControl = GetLabelControl;
    private static readonly GetPropertyCallback getLabels = GetLabels;
    private static readonly GetPropertyCallback getClassList = GetClassList;
    private static readonly CallAsFunctionCallback callAddEventListener = CallAddEventListener;
    private static readonly CallAsFunctionCallback callRemoveEventListener = CallRemoveEventListener;
    private static readonly CallAsFunctionCallback callInsertAdjacentHTML = CallInsertAdjacentHTML;
    private static readonly CallAsFunctionCallback callHostFunction = CallHostFunction;
    private static readonly CallAsFunctionCallback callPrepend = CallPrepend;
    private static readonly CallAsFunctionCallback callAppend = CallAppend;
    private static readonly GetPropertyCallback getDoctype = GetDoctype;
    private static readonly GetPropertyCallback getLang = GetLang;
    private static readonly SetPropertyCallback setLang = SetLang;
    private static readonly GetPropertyCallback getNavigatorCookieEnabled = GetNavigatorCookieEnabled;
    private static readonly GetPropertyCallback getDocumentCookie = GetDocumentCookie;
    private static readonly SetPropertyCallback setDocumentCookie = SetDocumentCookie;

    private static IntPtr GetNavigatorCookieEnabled(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, BindingsOfObject(obj)?.cookies is not null);
    }

    private static IntPtr GetDocumentCookie(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = TargetOf(obj)?.Bindings;
        if (bindings?.cookies is { } jar && bindings.navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return MakeString(ctx, jar.GetDocumentCookie(uri));
        return MakeString(ctx, "");
    }

    private static bool SetDocumentCookie(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = TargetOf(obj)?.Bindings;
        if (bindings?.cookies is { } jar && bindings.navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && ToManagedString(ctx, value) is { } cookie)
            jar.SetDocumentCookie(uri, cookie);
        return true;
    }

    private static readonly GetPropertyCallback getNavigatorLanguage = GetNavigatorLanguage;
    private static readonly GetPropertyCallback getNavigatorLanguages = GetNavigatorLanguages;
    private static readonly GetPropertyCallback getNavigatorUserAgent = GetNavigatorUserAgent;
    private static readonly GetPropertyCallback getValue = GetValue;
    private static readonly SetPropertyCallback setValue = SetValue;
    private static readonly GetPropertyCallback getChecked = GetChecked;
    private static readonly SetPropertyCallback setChecked = SetChecked;
    private static readonly GetPropertyCallback getSelectionStart = GetSelectionStart;
    private static readonly GetPropertyCallback getSelectionDirection = GetSelectionDirection;
    private static readonly SetPropertyCallback setSelectionStart = SetSelectionStart;
    private static readonly GetPropertyCallback getSelectionEnd = GetSelectionEnd;
    private static readonly SetPropertyCallback setSelectionEnd = SetSelectionEnd;
    private static readonly CallAsFunctionCallback callSetSelectionRange = CallSetSelectionRange;
    private static readonly CallAsFunctionCallback callSubmitFormElement = CallSubmitFormElement;
    private static readonly CallAsFunctionCallback callSelect = CallSelect;
    private static readonly GetPropertyCallback getValidity = GetValidity;
    private static readonly GetPropertyCallback getValidationMessage = GetValidationMessage;
    private static readonly CallAsFunctionCallback callCheckValidity = CallCheckValidity;
    private static readonly CallAsFunctionCallback callReportValidity = CallReportValidity;
    private static readonly CallAsFunctionCallback callSetCustomValidity = CallSetCustomValidity;
    private static readonly CallAsFunctionCallback callRequestSubmit = CallRequestSubmit;
    private static readonly GetPropertyCallback getOpen = GetOpen;
    private static readonly SetPropertyCallback setOpen = SetOpen;
    private static readonly GetPropertyCallback getReturnValue = GetReturnValue;
    private static readonly SetPropertyCallback setReturnValue = SetReturnValue;
    private static readonly GetPropertyCallback getSelectionAnchorNode = GetSelectionAnchorNode;
    private static readonly GetPropertyCallback getSelectionAnchorOffset = GetSelectionAnchorOffset;
    private static readonly GetPropertyCallback getSelectionFocusNode = GetSelectionFocusNode;
    private static readonly GetPropertyCallback getSelectionFocusOffset = GetSelectionFocusOffset;
    private static readonly GetPropertyCallback getSelectionIsCollapsed = GetSelectionIsCollapsed;
    private static readonly GetPropertyCallback getSelectionRangeCount = GetSelectionRangeCount;
    private static readonly GetPropertyCallback getSelectionType = GetSelectionType;
    private static readonly CallAsFunctionCallback callSelectionToString = CallSelectionToString;
    private static readonly CallAsFunctionCallback callSelectionRemoveAllRanges = CallSelectionRemoveAllRanges;
    private static readonly CallAsFunctionCallback callDocumentGetSelection = CallDocumentGetSelection;
    private static readonly CallAsFunctionCallback callDialogShow = CallDialogShow;
    private static readonly CallAsFunctionCallback callDialogShowModal = CallDialogShowModal;
    private static readonly CallAsFunctionCallback callDialogClose = CallDialogClose;
    private static readonly GetPropertyCallback getSelectedIndex = GetSelectedIndex;
    private static readonly GetPropertyCallback getGaugeMax = GetGaugeMax;
    private static readonly SetPropertyCallback setGaugeMax = SetGaugeMax;
    private static readonly GetPropertyCallback getGaugeMin = GetGaugeMin;
    private static readonly SetPropertyCallback setGaugeMin = SetGaugeMin;
    private static readonly GetPropertyCallback getGaugeLow = GetGaugeLow;
    private static readonly SetPropertyCallback setGaugeLow = SetGaugeLow;
    private static readonly GetPropertyCallback getGaugeHigh = GetGaugeHigh;
    private static readonly SetPropertyCallback setGaugeHigh = SetGaugeHigh;
    private static readonly GetPropertyCallback getGaugeOptimum = GetGaugeOptimum;
    private static readonly SetPropertyCallback setGaugeOptimum = SetGaugeOptimum;
    private static readonly GetPropertyCallback getGaugePosition = GetGaugePosition;
    private static readonly SetPropertyCallback setSelectedIndex = SetSelectedIndex;
    private static readonly CallAsFunctionCallback callFocus = CallFocus;
    private static readonly CallAsFunctionCallback callClickElement = CallClickElement;
    private static readonly GetPropertyCallback getActiveElement = GetActiveElement;
    private static readonly GetPropertyCallback getOffsetWidth = GetOffsetWidth;
    private static readonly GetPropertyCallback getOffsetHeight = GetOffsetHeight;
    private static readonly GetPropertyCallback getClientWidth = GetClientWidth;
    private static readonly GetPropertyCallback getClientHeight = GetClientHeight;
    private static readonly GetPropertyCallback getClientLeft = GetClientLeft;
    private static readonly GetPropertyCallback getClientTop = GetClientTop;
    private static readonly GetPropertyCallback getStyle = GetStyle;
    private static readonly HasPropertyCallback styleHasProperty = StyleHasProperty;
    private static readonly GetPropertyCallback styleGetProperty = StyleGetProperty;
    private static readonly SetPropertyCallback styleSetProperty = StyleSetProperty;
    private static readonly GetPropertyCallback getEventType = GetEventType;
    private static readonly GetPropertyCallback getHistoryLength = GetHistoryLength;
    private static readonly GetPropertyCallback getHistoryState = GetHistoryState;
    private static readonly GetPropertyCallback getScrollRestoration = GetScrollRestoration;
    private static readonly SetPropertyCallback setScrollRestoration = SetScrollRestoration;
    private static readonly CallAsFunctionCallback callHistoryPushState = CallHistoryPushState;
    private static readonly CallAsFunctionCallback callHistoryReplaceState = CallHistoryReplaceState;
    private static readonly CallAsFunctionCallback callHistoryBack = CallHistoryBack;
    private static readonly CallAsFunctionCallback callHistoryForward = CallHistoryForward;
    private static readonly CallAsFunctionCallback callHistoryGo = CallHistoryGo;
    private static readonly GetPropertyCallback getTextEncoderEncoding = GetTextEncoderEncoding;
    private static readonly CallAsFunctionCallback callTextEncode = CallTextEncode;
    private static readonly CallAsFunctionCallback callTextEncodeInto = CallTextEncodeInto;
    private static readonly GetPropertyCallback getTextDecoderEncoding = GetTextDecoderEncoding;
    private static readonly GetPropertyCallback getTextDecoderFatal = GetTextDecoderFatal;
    private static readonly GetPropertyCallback getTextDecoderIgnoreBom = GetTextDecoderIgnoreBom;
    private static readonly CallAsFunctionCallback callTextDecode = CallTextDecode;
    private static readonly GetPropertyCallback getBlobSize = GetBlobSize;
    private static readonly GetPropertyCallback getBlobType = GetBlobType;
    private static readonly GetPropertyCallback getFileName = GetFileName;
    private static readonly GetPropertyCallback getFileLastModified = GetFileLastModified;
    private static readonly CallAsFunctionCallback callBlobText = CallBlobText;
    private static readonly CallAsFunctionCallback callBlobArrayBuffer = CallBlobArrayBuffer;
    private static readonly CallAsFunctionCallback callBlobSlice = CallBlobSlice;
    private static readonly GetPropertyCallback getXhrReadyState = GetXhrReadyState;
    private static readonly GetPropertyCallback getXhrStatus = GetXhrStatus;
    private static readonly GetPropertyCallback getXhrStatusText = GetXhrStatusText;
    private static readonly GetPropertyCallback getXhrResponseText = GetXhrResponseText;
    private static readonly GetPropertyCallback getXhrResponse = GetXhrResponse;
    private static readonly GetPropertyCallback getXhrResponseType = GetXhrResponseType;
    private static readonly SetPropertyCallback setXhrResponseType = SetXhrResponseType;
    private static readonly GetPropertyCallback getXhrWithCredentials = GetXhrWithCredentials;
    private static readonly SetPropertyCallback setXhrWithCredentials = SetXhrWithCredentials;
    private static readonly GetPropertyCallback getXhrTimeout = GetXhrTimeout;
    private static readonly SetPropertyCallback setXhrTimeout = SetXhrTimeout;
    private static readonly GetPropertyCallback getXhrHandler = GetXhrHandler;
    private static readonly SetPropertyCallback setXhrHandler = SetXhrHandler;
    private static readonly CallAsFunctionCallback callXhrOpen = CallXhrOpen;
    private static readonly CallAsFunctionCallback callXhrSetRequestHeader = CallXhrSetRequestHeader;
    private static readonly CallAsFunctionCallback callXhrSend = CallXhrSend;
    private static readonly CallAsFunctionCallback callXhrAbort = CallXhrAbort;
    private static readonly CallAsFunctionCallback callXhrGetResponseHeader = CallXhrGetResponseHeader;
    private static readonly CallAsFunctionCallback callXhrGetAllResponseHeaders = CallXhrGetAllResponseHeaders;
    private static readonly CallAsFunctionCallback callXhrAddEventListener = CallXhrAddEventListener;
    private static readonly CallAsFunctionCallback callXhrRemoveEventListener = CallXhrRemoveEventListener;
    private static readonly GetPropertyCallback getXhrResponseUrl = GetXhrResponseUrl;
    private static readonly GetPropertyCallback getXhrUpload = GetXhrUpload;
    private static readonly CallAsFunctionCallback callXhrOverrideMimeType = CallXhrOverrideMimeType;
    private static readonly CallAsFunctionCallback callXhrUploadAddEventListener = CallXhrUploadAddEventListener;
    private static readonly CallAsFunctionCallback callXhrUploadRemoveEventListener = CallXhrUploadRemoveEventListener;
    private static readonly GetPropertyCallback getXhrUploadHandler = GetXhrUploadHandler;
    private static readonly SetPropertyCallback setXhrUploadHandler = SetXhrUploadHandler;
    private static readonly CallAsFunctionCallback callFormDataAppend = CallFormDataAppend;
    private static readonly CallAsFunctionCallback callFormDataSet = CallFormDataSet;
    private static readonly CallAsFunctionCallback callFormDataGet = CallFormDataGet;
    private static readonly CallAsFunctionCallback callFormDataGetAll = CallFormDataGetAll;
    private static readonly CallAsFunctionCallback callFormDataHas = CallFormDataHas;
    private static readonly CallAsFunctionCallback callFormDataDelete = CallFormDataDelete;
    private static readonly CallAsFunctionCallback callGetBoundingClientRect = CallGetBoundingClientRect;
    private static readonly CallAsFunctionCallback callGetClientRects = CallGetClientRects;
    private static readonly CallAsFunctionCallback callIoObserve = CallIoObserve;
    private static readonly CallAsFunctionCallback callIoUnobserve = CallIoUnobserve;
    private static readonly CallAsFunctionCallback callIoDisconnect = CallIoDisconnect;
    private static readonly CallAsFunctionCallback callIoTakeRecords = CallIoTakeRecords;
    private static readonly CallAsFunctionCallback callRoObserve = CallRoObserve;
    private static readonly CallAsFunctionCallback callRoUnobserve = CallRoUnobserve;
    private static readonly CallAsFunctionCallback callRoDisconnect = CallRoDisconnect;
    private static readonly CallAsFunctionCallback callRoTakeRecords = CallRoTakeRecords;
    private static readonly GetPropertyCallback getEventPhase = GetEventPhase;
    private static readonly GetPropertyCallback getEventTarget = GetEventTarget;
    private static readonly GetPropertyCallback getEventDetail = GetEventDetail;
    private static readonly GetPropertyCallback getUIEventDetail = GetUIEventDetail;
    private static readonly GetPropertyCallback getEventView = GetEventView;
    private static readonly GetPropertyCallback getClientX = GetClientX;
    private static readonly GetPropertyCallback getClientY = GetClientY;
    private static readonly GetPropertyCallback getScreenX = GetScreenX;
    private static readonly GetPropertyCallback getScreenY = GetScreenY;
    private static readonly GetPropertyCallback getButton = GetButton;
    private static readonly GetPropertyCallback getButtons = GetButtons;
    private static readonly GetPropertyCallback getCtrlKey = GetCtrlKey;
    private static readonly GetPropertyCallback getShiftKey = GetShiftKey;
    private static readonly GetPropertyCallback getAltKey = GetAltKey;
    private static readonly GetPropertyCallback getMetaKey = GetMetaKey;
    private static readonly GetPropertyCallback getRelatedTarget = GetRelatedTarget;
    private static readonly CallAsFunctionCallback callGetModifierState = CallGetModifierState;
    private static readonly GetPropertyCallback getPointerId = GetPointerId;
    private static readonly GetPropertyCallback getPointerWidth = GetPointerWidth;
    private static readonly GetPropertyCallback getPointerHeight = GetPointerHeight;
    private static readonly GetPropertyCallback getPressure = GetPressure;
    private static readonly GetPropertyCallback getTangentialPressure = GetTangentialPressure;
    private static readonly GetPropertyCallback getTiltX = GetTiltX;
    private static readonly GetPropertyCallback getTiltY = GetTiltY;
    private static readonly GetPropertyCallback getTwist = GetTwist;
    private static readonly GetPropertyCallback getPointerType = GetPointerType;
    private static readonly GetPropertyCallback getIsPrimary = GetIsPrimary;
    private static readonly GetPropertyCallback getKey = GetKey;
    private static readonly GetPropertyCallback getCode = GetCode;
    private static readonly GetPropertyCallback getLocation = GetLocation;
    private static readonly GetPropertyCallback getRepeat = GetRepeat;
    private static readonly GetPropertyCallback getIsComposing = GetIsComposing;
    private static readonly GetPropertyCallback getDeltaX = GetDeltaX;
    private static readonly GetPropertyCallback getAnimationEventName = GetAnimationEventName;
    private static readonly GetPropertyCallback getElapsedTime = GetElapsedTime;
    private static readonly GetPropertyCallback getPseudoElement = GetPseudoElement;
    private static readonly GetPropertyCallback getDeltaY = GetDeltaY;
    private static readonly GetPropertyCallback getDeltaZ = GetDeltaZ;
    private static readonly GetPropertyCallback getDeltaMode = GetDeltaMode;
    private static readonly GetPropertyCallback getInputData = GetInputData;
    private static readonly GetPropertyCallback getInputType = GetInputType;
    private static readonly GetPropertyCallback getCompositionData = GetCompositionData;
    private static readonly GetPropertyCallback getMqlEventMedia = GetMqlEventMedia;
    private static readonly GetPropertyCallback getMqlEventMatches = GetMqlEventMatches;
    private static readonly GetPropertyCallback getMqlMatches = GetMqlMatches;
    private static readonly GetPropertyCallback getMqlMedia = GetMqlMedia;
    private static readonly GetPropertyCallback getMqlOnchange = GetMqlOnchange;
    private static readonly SetPropertyCallback setMqlOnchange = SetMqlOnchange;
    private static readonly CallAsFunctionCallback callMqlAddEventListener = CallMqlAddEventListener;
    private static readonly CallAsFunctionCallback callMqlAddListener = CallMqlAddListener;
    private static readonly CallAsFunctionCallback callMqlRemoveListener = CallMqlRemoveListener;
    private static readonly CallAsFunctionCallback callMqlRemoveEventListener = CallMqlRemoveEventListener;
    private static readonly CallAsFunctionCallback callMqlDispatchEvent = CallMqlDispatchEvent;
    private static readonly GetPropertyCallback getAttrName = GetAttrName;
    private static readonly GetPropertyCallback getAttrValue = GetAttrValue;
    private static readonly SetPropertyCallback setAttrValue = SetAttrValue;
    private static readonly GetPropertyCallback getAttrNamespaceURI = GetAttrNamespaceURI;
    private static readonly GetPropertyCallback getAttrPrefix = GetAttrPrefix;
    private static readonly GetPropertyCallback getAttrLocalName = GetAttrLocalName;
    private static readonly GetPropertyCallback getAttrOwnerElement = GetAttrOwnerElement;
    private static readonly GetPropertyCallback getAttrSpecified = GetAttrSpecified;
    private static readonly GetPropertyCallback getNamespaceURI = GetNamespaceURI;
    private static readonly GetPropertyCallback getPrefix = GetPrefix;
    private static readonly GetPropertyCallback getLocalName = GetLocalName;
    private static readonly CallAsFunctionCallback callGetAttributeNS = CallGetAttributeNS;
    private static readonly CallAsFunctionCallback callSetAttributeNS = CallSetAttributeNS;
    private static readonly CallAsFunctionCallback callHasAttributeNS = CallHasAttributeNS;
    private static readonly CallAsFunctionCallback callRemoveAttributeNS = CallRemoveAttributeNS;
    private static readonly CallAsFunctionCallback callGetAttributeNode = CallGetAttributeNode;
    private static readonly CallAsFunctionCallback callGetAttributeNodeNS = CallGetAttributeNodeNS;
    private static readonly CallAsFunctionCallback callSetAttributeNode = CallSetAttributeNode;
    private static readonly CallAsFunctionCallback callSetAttributeNodeNS = CallSetAttributeNodeNS;
    private static readonly CallAsFunctionCallback callCreateAttribute = CallCreateAttribute;
    private static readonly CallAsFunctionCallback callCreateAttributeNS = CallCreateAttributeNS;
    private static readonly GetPropertyCallback getEventBubbles = GetEventBubbles;
    private static readonly GetPropertyCallback getEventCancelable = GetEventCancelable;
    private static readonly GetPropertyCallback getEventDefaultPrevented = GetEventDefaultPrevented;
    private static readonly GetPropertyCallback getEventCurrentTarget = GetEventCurrentTarget;
    private static readonly CallAsFunctionCallback callPreventDefault = CallPreventDefault;
    private static readonly CallAsFunctionCallback callStopPropagation = CallStopPropagation;
    private static readonly CallAsFunctionCallback callStopImmediatePropagation = CallStopImmediatePropagation;
    private IntPtr elementClass;
    private IntPtr styleClass;
    private readonly Dictionary<string, IntPtr> styleWrappers = new(StringComparer.Ordinal);
    private IntPtr documentClass;
    private IntPtr selectionClass;
    private IntPtr navigatorClass;
    private IntPtr abortControllerClass;
    private IntPtr abortSignalClass;
    private IntPtr urlClass;
    private IntPtr urlSearchParamsClass;
    private IntPtr urlCtorObject;
    private IntPtr urlParamsCtorObject;
    private IntPtr imageCtorObject;
    private IntPtr abortSignalCtorObject;
    private IntPtr abortControllerCtorObject;
    private readonly List<UrlSearchParamsState> urlParamsStates = [];
    private readonly IPageNetworkBridge? network;
    private readonly INavigationBridge? navigation;
    // DS3: the realm's module host (the engine): the persistent
    // module registry and the native entry kick the coordinator's
    // module path consumes. Null only in a bindings instance no
    // engine built, which cannot occur through BindDocument.
    private readonly IModuleScriptHost? moduleHost;
    private readonly CookieJar? cookies;
    private readonly WebStorage? storage;
    private readonly WebStorage? sessionStorage;
    private readonly ICanvasBridge? canvas;
    private IntPtr storageClass;
    private IntPtr localStorageObject;
    private IntPtr sessionStorageObject;
    private Action<WebStorage.StorageMutation>? localStorageMutationHandler;
    private Action<WebStorage.StorageMutation>? sessionStorageMutationHandler;
    private readonly Dictionary<string, IntPtr> storageMethods = new(StringComparer.Ordinal);
    private IntPtr locationClass;
    private IntPtr historyClass;
    private string scrollRestoration = "auto";
    private IntPtr performanceClass;
    private IntPtr textEncoderClass;
    private IntPtr textDecoderClass;
    private IntPtr blobClass;
    private IntPtr fileClass;
    private IntPtr blobSeqHelper;
    private readonly IBlobUrlRegistry? blobUrls;
    private IntPtr xhrClass;
    private IntPtr formDataClass;

    private sealed class XhrState
    {
        public required DomBindings Bindings;
        public required IntPtr Self;
        public string Method = "GET";
        public string Url = "";
        public bool Opened;
        public bool Sent;
        public bool Done;
        public int Generation;
        public int ReadyState;
        public List<KeyValuePair<string, string>> RequestHeaders = [];
        public string ResponseType = "";
        public bool WithCredentials;
        public double TimeoutMs;
        public int Status;
        public byte[] ResponseBytes = [];
        public string ResponseCharset = "utf-8";
        public IReadOnlyList<KeyValuePair<string, string>> ResponseHeaders = [];
        public string ResponseUrl = "";
        public string? OverrideCharset;
        public string? OverrideType;
        public bool UploadActive;
        public long UploadLength;
        public IntPtr UploadObj = IntPtr.Zero;
        public Dictionary<string, List<IntPtr>> Listeners = new(StringComparer.Ordinal);
        public Dictionary<string, IntPtr> Handlers = new(StringComparer.Ordinal);
        public Dictionary<string, List<IntPtr>> UploadListeners = new(StringComparer.Ordinal);
        public Dictionary<string, IntPtr> UploadHandlers = new(StringComparer.Ordinal);
    }

    private sealed class XhrHolder(XhrState state) { public XhrState State = state; }

    private sealed class FormDataEntry { public required string Name; public string? Text; public BlobState? Blob; public string? FileName; }
    private sealed class FormDataState { public List<FormDataEntry> Entries = []; }
    private sealed class FormDataHolder(FormDataState state, DomBindings bindings) { public FormDataState State = state; public DomBindings Bindings = bindings; }

    private readonly record struct RectD(double X, double Y, double Width, double Height)
    {
        public double Right => X + Width;
        public double Bottom => Y + Height;
    }

    private sealed class ObservedTarget
    {
        public required BrowserDocument.Node Node;
        public required IntPtr Wrapper;
        public string Signature = "";
        public bool Delivered;
        public double Width;
        public double Height;
    }

    private sealed class IntersectionObserverState
    {
        public required DomBindings Bindings;
        public required IntPtr Callback;
        public required IntPtr Self;
        public BrowserDocument.Node? Root;
        public double[] Thresholds = [0];
        public (double Value, bool Percent)[] Margins = [(0, false), (0, false), (0, false), (0, false)];
        public Dictionary<string, ObservedTarget> Targets = [];
    }

    private sealed class IntersectionObserverHolder(IntersectionObserverState state) { public IntersectionObserverState State = state; }

    private sealed class ResizeObserverState
    {
        public required DomBindings Bindings;
        public required IntPtr Callback;
        public required IntPtr Self;
        public Dictionary<string, ObservedTarget> Targets = [];
    }

    private sealed class ResizeObserverHolder(ResizeObserverState state) { public ResizeObserverState State = state; }

    private readonly List<IntersectionObserverState> intersectionObservers = [];
    private readonly List<ResizeObserverState> resizeObservers = [];
    private IntPtr intersectionObserverClass;
    private IntPtr resizeObserverClass;

    // ---- CSS Geometry Interfaces (slice 111) -------------------------------
    // DOMPoint(ReadOnly), DOMRect(ReadOnly), DOMQuad and
    // DOMMatrix(ReadOnly) live as real JS classes evaluated once per
    // context (see GeometrySetupSource; the math-heavy parts stay in
    // script rather than reimplemented in C#). The originals are
    // captured here, published as window globals and protected, so
    // host-side construction (getBoundingClientRect / getClientRects /
    // observer entries) stays a genuine DOMRect even if the page
    // replaces window.DOMRect.
    private IntPtr domPointReadOnlyCtor;
    private IntPtr domPointCtor;
    private IntPtr domRectReadOnlyCtor;
    private IntPtr domRectCtor;
    private IntPtr domQuadCtor;
    private IntPtr domMatrixReadOnlyCtor;
    private IntPtr domMatrixCtor;

    private sealed class TextDecoderState { public required IncrementalDecoder Decoder; public required string Canonical; public bool Fatal; public bool IgnoreBom; }
    private sealed class TextDecoderHolder(TextDecoderState state, DomBindings bindings) { public TextDecoderState State = state; public DomBindings Bindings = bindings; }
    private sealed class BlobState { public required byte[] Data; public required string Type; public string? Name; public long LastModified; }
    private sealed class BlobHolder(BlobState state, DomBindings bindings) { public BlobState State = state; public DomBindings Bindings = bindings; }
    private sealed class FileHolder(BlobState state, DomBindings bindings) { public BlobState State = state; public DomBindings Bindings = bindings; }
    private readonly Dictionary<IntPtr, string> interfaceNames = [];
    private IntPtr hasInstanceFunction;
    private IntPtr nodePrototype;
    private IntPtr elementPrototype;
    private IntPtr characterDataPrototype;
    private IntPtr htmlElementPrototype;
    private IntPtr documentPrototype;
    // A3.3 descriptor migration: the DocumentFragment and
    // HTMLTemplateElement interface prototypes, captured at
    // InstallInterfaces (both were previously created and
    // discarded) so migrated members can be defined on them, and
    // the ShadowRoot interface prototype, captured at
    // InstallCustomElements for the shadow wrapper chain splice.
    private IntPtr documentFragmentPrototype;
    private IntPtr templateElementPrototype;
    private IntPtr shadowRootInterfacePrototype;
    // Iteration protocols (collection-classes tranche): the four
    // collection interface prototypes, captured so the iteration
    // surface is installed on the genuine realm-local prototypes
    // (the A3.3 direction), and the realm's Array iteration
    // intrinsics, captured at realm initialization -- never
    // re-looked-up from a possibly-patched Array.prototype.
    private IntPtr domTokenListPrototype;
    private IntPtr nodeListPrototype;
    private IntPtr htmlCollectionPrototype;

    // Class prototype objects that received a prototype splice
    // (SpliceClassPrototype; the EventTarget splice in
    // InstallRealmInfrastructure). A class's prototype object is
    // materialized per context by JSC and is NOT rooted by the
    // class definition: while no instance of the class is alive,
    // the garbage collector can reclaim it, and the next instance
    // materializes with a FRESH prototype whose [[Prototype]] is
    // the default -- the splice silently gone. That is the kevlar
    // "{} is not iterable" mechanism, reduced in the operand
    // diagnosis (tasks-lists/youtube-capability-programme.md):
    // YouTube's boot allocates heavily before its components
    // iterate classList / attributes, the collection classes'
    // spliced prototypes are collected in that window, and the
    // interface prototypes -- reachable from the global
    // constructors -- survive and look installed. Rooted here
    // for the bindings' lifetime and unprotected in Dispose,
    // like every other protected value the bindings own.
    private readonly List<IntPtr> splicedClassPrototypes = new();

    private void RootSplicedClassPrototype(IntPtr classPrototype)
    {
        if (classPrototype == IntPtr.Zero || splicedClassPrototypes.Contains(classPrototype)) return;
        JSValueProtect(context, classPrototype);
        splicedClassPrototypes.Add(classPrototype);
    }
    private IntPtr namedNodeMapPrototype;
    private IntPtr arrayValuesIntrinsic;
    private IntPtr arrayKeysIntrinsic;
    private IntPtr arrayEntriesIntrinsic;
    private IntPtr arrayForEachIntrinsic;
    private IntPtr symbolDefineHelper;
    private IntPtr accessorDefineHelper;
    // Rooting for the A3.3 registry adapters: every adapter
    // delegate handed to JSObjectMakeFunctionWithCallback is held
    // here for the bindings' lifetime (the same discipline as
    // staticGetWrappers for the class-table getters).
    private readonly List<CallAsFunctionCallback> registeredAdapters = [];
    // Agenda A realm infrastructure (A1): the EventTarget class,
    // its JSC-generated prototype object (the ONE authoritative
    // EventTarget.prototype for this realm, shared by the adopted
    // Window chain and the DOM wrapper class chains), and the
    // adopted Window prototype (the global object class's own
    // prototype object, populated and re-chained in place).
    private IntPtr eventTargetClass;
    private IntPtr eventTargetPrototype;
    private IntPtr windowPrototype;
    private IntPtr descriptorFixupHelper;
    private IntPtr interfaceIdentityHelper;
    private readonly List<(string Name, string EntryType, double StartTime, double Duration)> performanceEntries = [];
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly double timeOriginMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly List<AbortSignalState> abortSignals = [];
    private IntPtr mutationObserverClass;
    private readonly List<MutationObserverState> mutationObservers = [];
    // ---- Custom Elements + Shadow DOM (slice 109) ---------------------------
    // Registry per document/context: tag name (lowercase) -> definition.
    // Customized state per node id. Construction follows the A3.2
    // boundary: the pending-node bridge establishes ctor.prototype
    // on the wrapper (plus the static-function repair for the
    // class-object quirk the wrappers carry) when super() reaches
    // the host HTMLElement constructor, BEFORE the constructor
    // body executes; plain-function constructors get the same
    // establishment before invocation with the wrapper as this.
    private sealed class CustomElementDefinition(string name, IntPtr ctor, string[] observedAttributes, bool isClass)
    {
        public string Name = name;
        public IntPtr Ctor = ctor;
        public string[] ObservedAttributes = observedAttributes;
        public bool IsClass = isClass;
    }
    private readonly Dictionary<string, CustomElementDefinition> customElementRegistry = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CustomElementDefinition> customizedElements = new(StringComparer.Ordinal);
    private readonly HashSet<string> upgradingIds = new(StringComparer.Ordinal);
    // A3.2 construction stack: one entry per in-flight custom
    // element construction (see PendingConstruction below, declared
    // with the construction machinery). failedElementIds is the
    // spec's failed state: a throwing constructor's element is
    // never retried and receives no lifecycle callbacks.
    private readonly HashSet<string> failedElementIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(IntPtr Resolve, IntPtr Reject)>> whenDefinedWaiters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> shadowModes = new(StringComparer.Ordinal);
    private IntPtr shadowRootClass;
    private IntPtr setPrototypeHelper;
    private readonly List<FetchCall> fetchCalls = [];
    private readonly Dictionary<string, CanvasState> canvasStates = new(StringComparer.Ordinal);
    private bool disposed;

    public DomBindings(IntPtr context, IntPtr realmGlobalThis, IntPtr realmWindowPrototype, IntPtr realmEventTargetPrototype, BrowserDocument document, JsTaskScheduler scheduler, IControlBridge? controls = null, IElementLayoutBridge? layout = null, IPageNetworkBridge? network = null, INavigationBridge? navigation = null, CookieJar? cookies = null, WebStorage? storage = null, WebStorage? sessionStorage = null, ICanvasBridge? canvas = null, IBlobUrlRegistry? blobUrls = null, IAnimationBridge? animations = null, IFontLoadingBridge? fonts = null, IModuleScriptHost? modules = null)
    {
        InstanceId = System.Threading.Interlocked.Increment(ref bindingsInstanceSeq);
        this.context = context;
        this.realmGlobalThis = realmGlobalThis;
        this.realmWindowPrototype = realmWindowPrototype;
        this.realmEventTargetPrototype = realmEventTargetPrototype;
        this.document = document;
        this.scheduler = scheduler;
        this.controls = controls;
        this.layout = layout;
        this.animations = animations;
        this.fonts = fonts;
        this.moduleHost = modules;
        this.network = network;
        this.navigation = navigation;
        this.cookies = cookies;
        this.storage = storage;
        this.sessionStorage = sessionStorage;
        this.canvas = canvas;
        lock (microtaskGate) microtaskBindings[context] = new WeakReference<DomBindings>(this);
        TraceRej("bindings constructed and registered");
        TraceMt("registered");
        if (navigation?.Timing is { NavigationStart: > 0 } timing0) timeOriginMs = timing0.NavigationStart;
        this.blobUrls = blobUrls;
        document.Mutated += OnDocumentMutatedForScripts;
        InstallRealmInfrastructure();
        elementClass = CreateClass("NctElement", ElementValues(), ElementFunctions(), eventTargetClass);
        scriptElementClass = CreateScriptElementClass();
        characterDataClass = CreateCharacterDataClass();
        styleClass = CreateStyleClass();
        computedStyleClass = CreateComputedStyleClass();
            animationClass = CreateAnimationClass();
        documentClass = CreateClass("NctDocument", DocumentValues(), DocumentFunctions(), eventTargetClass);
        implementationClass = CreateClass("NctDOMImplementation", [], ImplementationFunctions());
        detachedDocumentClass = CreateClass("NctDetachedDocument", DetachedDocumentValues(), DetachedDocumentFunctions(), eventTargetClass);
        selectionClass = CreateClass("NctSelection",
        [
            ("anchorNode", getSelectionAnchorNode, null, 2),
            ("anchorOffset", getSelectionAnchorOffset, null, 2),
            ("focusNode", getSelectionFocusNode, null, 2),
            ("focusOffset", getSelectionFocusOffset, null, 2),
            ("isCollapsed", getSelectionIsCollapsed, null, 2),
            ("rangeCount", getSelectionRangeCount, null, 2),
            ("type", getSelectionType, null, 2),
        ],
        [
            ("toString", callSelectionToString, 0),
            ("removeAllRanges", callSelectionRemoveAllRanges, 0),
        ]);
        classListClass = CreateClassListClass();
        liveCollectionClass = CreateLiveCollectionClass();
        namedNodeMapClass = CreateNamedNodeMapClass();
        nodeListClass = CreateNodeListClass();
        datasetClass = CreateDatasetClass();
        eventClass = CreateClass("NctEvent", EventValues(), EventFunctions());
        uiEventClass = CreateClass("NctUIEvent", UIEventValues(), EventFunctions());
        mouseEventClass = CreateClass("NctMouseEvent", MouseEventValues(), MouseEventFunctions());
        pointerEventClass = CreateClass("NctPointerEvent", PointerEventValues(), MouseEventFunctions());
        keyboardEventClass = CreateClass("NctKeyboardEvent", KeyboardEventValues(), KeyboardEventFunctions());
        focusEventClass = CreateClass("NctFocusEvent", FocusEventValues(), EventFunctions());
        wheelEventClass = CreateClass("NctWheelEvent", WheelEventValues(), MouseEventFunctions());
        inputEventClass = CreateClass("NctInputEvent", InputEventValues(), EventFunctions());
        compositionEventClass = CreateClass("NctCompositionEvent", CompositionEventValues(), EventFunctions());
        animationEventClass = CreateClass("NctAnimationEvent", AnimationEventValues(), EventFunctions());
        mediaQueryListEventClass = CreateClass("NctMediaQueryListEvent", MediaQueryListEventValues(), EventFunctions());
        mediaQueryListClass = CreateClass("NctMediaQueryList", MediaQueryListValues(), MediaQueryListFunctions(), eventTargetClass);
        attrClass = CreateClass("NctAttr", AttrValues(), []);
        var documentObject = MakeWrapper(documentClass, document.DocumentNode);
        var global = JSContextGetGlobalObject(context);
        var name = JSStringCreateWithUTF8CString("document");
        JSObjectSetProperty(context, global, name, documentObject, 0, out _);
        JSStringRelease(name);

        navigatorClass = CreateClass("NctNavigator",
        [
            ("language", getNavigatorLanguage, null, 2),
            ("languages", getNavigatorLanguages, null, 2),
            ("cookieEnabled", getNavigatorCookieEnabled, null, 2),
            ("userAgent", getNavigatorUserAgent, null, 2),
            ("appVersion", getNavigatorUserAgent, null, 2)
        ], []);
        var navigatorObject = JSObjectMake(context, navigatorClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        var navName = JSStringCreateWithUTF8CString("navigator");
        JSObjectSetProperty(context, global, navName, navigatorObject, 0, out _);
        JSStringRelease(navName);

        // window is the global object itself; the timer functions and
        // queueMicrotask are the scheduling surface (see JsTaskScheduler).
        SetGlobal("window", global);
        // Same-realm frame aliases: with no child realms exposed (the
        // iframe pilot keeps contentWindow null), frames, parent and
        // top are the window itself, as they are for a top-level page
        // in a browser. Tom's Hardware's consent stubs read
        // window.frames[...] during initialisation.
        SetGlobal("frames", global);
        SetGlobal("parent", global);
        SetGlobal("top", global);
        hostFunctionClass = CreateHostFunctionClass();
        // No addEventListener / removeEventListener / dispatchEvent
        // globals (Agenda A, A2): window's copies are the inherited
        // EventTarget members, reached through the adopted Window
        // prototype. Installing them as own properties of the global
        // (the pre-A2 arrangement) shadowed the prototype members,
        // which is what left the ShadyDOM installer's saved natives
        // unreachable through window.
        SetGlobal("setTimeout", MakeHostFunction("setTimeout"));
        SetGlobal("clearTimeout", MakeHostFunction("clearTimeout"));
        SetGlobal("setInterval", MakeHostFunction("setInterval"));
        SetGlobal("clearInterval", MakeHostFunction("clearInterval"));
        SetGlobal("requestAnimationFrame", MakeHostFunction("requestAnimationFrame"));
        SetGlobal("cancelAnimationFrame", MakeHostFunction("cancelAnimationFrame"));
        SetGlobal("__nctPostTask", MakeHostFunction("postHostTask"));
        SetGlobal("getSelection", MakeHostFunction("getSelection"));
        SetGlobal("getComputedStyle", MakeHostFunction("getComputedStyle"));
        SetGlobal("__nctComputedGetPropertyValue", MakeHostFunction("computedGetPropertyValue"));
        SetGlobal("__nctStyleSetProperty", MakeHostFunction("styleSetPropertyCall"));
        SetGlobal("__nctStyleGetPropertyValue", MakeHostFunction("styleGetPropertyValueCall"));
        SetGlobal("__nctStyleGetPropertyPriority", MakeHostFunction("styleGetPropertyPriorityCall"));
        SetGlobal("__nctStyleRemoveProperty", MakeHostFunction("styleRemovePropertyCall"));
        SetGlobal("__nctStyleItem", MakeHostFunction("styleItemCall"));
        queueMicrotaskFunction = CreateQueueMicrotaskFunction();
        if (queueMicrotaskFunction != IntPtr.Zero) SetGlobal("queueMicrotask", queueMicrotaskFunction);
        InstallAbortAndFetch();
        InstallFetchApi();
        InstallFontLoading();
        InstallPromiseRejectionReporting();
        InstallPerformanceAndLocation();
        InstallMutationObserver();
        InstallUrlAndImage();
        InstallStorage();
        InstallWindowPlatform();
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

    // ---- timers and host functions -------------------------------------------
    //
    // setTimeout/setInterval are callable class instances whose private data
    // names the function and points back at this bindings instance. The
    // callback is protected for the timer's whole life and registered on the
    // engine's task scheduler; nothing here runs JS directly — the scheduler
    // (pumped by the host through IJsEngine.RunTasks) invokes the action,
    // which calls the JS function. Disposal cancels every live timer and
    // unprotects its callback: a replaced page's timers can never fire.

    private sealed class HostFunction(DomBindings bindings, string name)
    {
        public DomBindings Bindings = bindings;
        public object? State;
        public string Name = name;
        // The JS object this record was created for, recorded at
        // creation. CallHostFunction validates it against the called
        // object: if a private-data handle was ever recycled onto
        // this record (the stage-4 cross-talk), the resolved record's
        // Object cannot match the called object, and the call is
        // dropped instead of dispatching to the wrong handler.
        public IntPtr Object;
    }

    private IntPtr CreateHostFunctionClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctHostFunction"),
            callAsFunction = Marshal.GetFunctionPointerForDelegate(callHostFunction),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr MakeHostFunction(string name, object? state = null)
    {
        var hostRecord = new HostFunction(this, name) { State = state };
        var handle = GCHandle.Alloc(hostRecord);
        var obj = JSObjectMake(context, hostFunctionClass, GCHandle.ToIntPtr(handle));
        hostRecord.Object = obj;
        TraceMt($"makehost {name} obj=0x{obj:X} handle=0x{GCHandle.ToIntPtr(handle):X}");
        // A callable class instance does not inherit Function.prototype
        // on this JavaScriptCore build, so .bind/.call/.apply read as
        // undefined on every host function — Tom's Hardware died on
        // crypto.randomUUID.bind. The host-function class carries no
        // static values or functions, so setting the prototype cannot
        // drop a static table (the hazard recorded at MakeWrapper).
        if (functionPrototype == IntPtr.Zero) functionPrototype = EvaluateFunction("(Function.prototype)");
        if (functionPrototype != IntPtr.Zero) JSObjectSetPrototype(context, obj, functionPrototype);
        JSValueProtect(context, obj);
        hostFunctionObjects.Add(obj);
        return obj;
    }

    private static IntPtr CallHostFunction(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(function);
        if (priv == IntPtr.Zero)
        {
            if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"hostcall ENTRY function=0x{function:X} callCtx=0x{ctx:X} PRIVATE-DATA-ZERO (silent return)");
            return JSValueMakeUndefined(ctx);
        }
        // Validate BEFORE dereferencing the handle (native
        // lifetime investigation): the allocation record must
        // name exactly this private-data value for this object.
        // Only then is the handle known to belong to a live
        // allocation owned by this object, and resolving its
        // target safe. A mismatch means stale or recycled
        // private data; dropping the call is the safe failure.
        if (!IsLivePrivateData(function, priv))
        {
            if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"hostcall ENTRY function=0x{function:X} STALE PRIVATE DATA (no live allocation record); call dropped");
            return JSValueMakeUndefined(ctx);
        }
        var host = (HostFunction)GCHandle.FromIntPtr(priv).Target!;
        var bindings = host.Bindings;
        bindings.TraceMt($"hostcall {host.Name} function=0x{function:X} disposed={bindings.disposed}");
        if (host.Object != function)
        {
            // Private-data cross-talk (stage-4): the handle in this
            // object's slot resolves to a record created for a
            // different object. Dropping the call is the safe
            // failure; dispatching would run the wrong handler with
            // this call's arguments (a queueMicrotask callback was
            // consumed as an AbortSignal.abort reason this way).
            if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"hostcall {host.Name} function=0x{function:X} IDENTITY MISMATCH (record object=0x{host.Object:X}); call dropped");
            return JSValueMakeUndefined(ctx);
        }
        if (bindings.disposed) return JSValueMakeUndefined(ctx);
        var args = new IntPtr[count];
        for (nuint i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, (int)i * IntPtr.Size);
        if (host.Name.StartsWith("storage.", StringComparison.Ordinal)) return bindings.StorageDispatch(ctx, host.Name, thisObject, args, out exception);
        if (host.Name == "makeTextDecoder") return bindings.MakeTextDecoderObject(ctx, args, out exception);
        if (host.Name == "makeIntersectionObserver") return bindings.MakeIntersectionObserverObject(ctx, args, out exception);
        if (host.Name.StartsWith("metric.", StringComparison.Ordinal)) return JSValueMakeNumber(ctx, bindings.ViewportMetric(host.Name[7..]));
        if (host.Name.StartsWith("base64.", StringComparison.Ordinal) || host.Name.StartsWith("perf.", StringComparison.Ordinal) || host.Name.StartsWith("crypto.", StringComparison.Ordinal))
            return bindings.PlatformDispatch(ctx, host.Name, args, out exception);
        var result = host.Name switch
        {
            "constructEventTarget" => bindings.ConstructEventTargetFromHost(ctx, args),
            "setTimeout" => bindings.StartTimer(ctx, args, interval: false),
            "setInterval" => bindings.StartTimer(ctx, args, interval: true),
            "clearTimeout" or "clearInterval" => bindings.StopTimer(ctx, args),
            "AbortSignal.abort" => bindings.AbortSignalStatic(ctx, args),
            "AbortSignal.timeout" => bindings.AbortSignalTimeout(ctx, args),
            "performanceNow" => JSValueMakeNumber(ctx, bindings.clock.Elapsed.TotalMilliseconds),
            "locationAccessorGet" => bindings.LocationAccessorGet(),
            "locationAccessorSet" => bindings.LocationAccessorSet(ctx, args),
            "mutationDeliver" => bindings.DeliverMutations(ctx, host),
            "interfaceHasInstance" => bindings.InterfaceHasInstance(ctx, thisObject, args),
            "constructEventHost" => bindings.ConstructEventFromHost(ctx, args),
            "matchMedia" => bindings.MatchMedia(ctx, args),
            "constructPromiseRejectionEvent" => bindings.ConstructPromiseRejectionEventFromHost(ctx, args),
            "unhandledRejectionNotify" => bindings.UnhandledRejectionNotify(ctx, args),
            "windowHandlerGet" => bindings.WindowHandlerGet(ctx, args),
            "windowHandlerSet" => bindings.WindowHandlerSet(ctx, args),
            "constructTextHost" => bindings.ConstructTextFromHost(ctx, args),
            "constructCommentHost" => bindings.ConstructCommentFromHost(ctx, args),
            "constructHTMLElementHost" => bindings.ConstructHTMLElementFromHost(ctx, args),
            "customElements.define" => bindings.CustomElementsDefine(ctx, args, out exception),
            "customElements.get" => bindings.CustomElementsGet(ctx, args),
            "customElements.whenDefined" => bindings.CustomElementsWhenDefined(ctx, args),
            "makeTextEncoder" => bindings.MakeTextEncoderObject(ctx),
            "makeXhr" => bindings.MakeXhrObject(ctx),
            "makeResizeObserver" => bindings.MakeResizeObserverObject(ctx, args),
            "windowPostMessage" => bindings.PostMessage(ctx, args, out exception),
            "requestAnimationFrame" => bindings.RequestAnimationFrame(ctx, args),
            "cancelAnimationFrame" => bindings.CancelAnimationFrame(ctx, args),
            "postHostTask" => bindings.PostHostTask(ctx, args),
            "queueMicrotask" => bindings.QueueMicrotaskNative(ctx, args, out exception),
            "cloneHostValue" => bindings.CloneHostValue(ctx, args),

            "makeFormData" => bindings.MakeFormDataObject(ctx),
            "makeBlob" => bindings.MakeBlobFromHost(ctx, args, out exception),
            "makeFile" => bindings.MakeFileFromHost(ctx, args, out exception),
            "urlCanParse" => bindings.UrlCanParse(ctx, args, out exception),
            "urlParse" => bindings.UrlParse(ctx, args, out exception),
            "urlCreateObjectURL" => bindings.UrlCreateObjectURL(ctx, args, out exception),
            "urlRevokeObjectURL" => bindings.UrlRevokeObjectURL(ctx, args, out exception),
            "getSelection" => bindings.MakeSelectionObject(),
            "getComputedStyle" => bindings.CallGetComputedStyle(ctx, args),
        "computedGetPropertyValue" => bindings.CallComputedGetPropertyValue(ctx, args),
                "styleSetPropertyCall" => bindings.CallStyleSetProperty(ctx, args),
                "styleGetPropertyValueCall" => bindings.CallStyleGetPropertyValue(ctx, args),
                "styleGetPropertyPriorityCall" => bindings.CallStyleGetPropertyPriority(ctx, args),
                "styleRemovePropertyCall" => bindings.CallStyleRemoveProperty(ctx, args),
                "styleItemCall" => bindings.CallStyleItem(ctx, args),
                "fetch" => bindings.StartFetch(ctx, args),
            "fetchAbort" => bindings.FetchAbort(ctx, host),
            "canvasFillRect" => bindings.CanvasRect(ctx, host, args, stroke: false),
            "canvasStrokeRect" => bindings.CanvasRect(ctx, host, args, stroke: true),
            "canvasClearRect" => bindings.CanvasClearRect(ctx, host, args),
            "canvasBeginPath" => bindings.CanvasBeginPath(ctx, host),
            "canvasMoveTo" => bindings.CanvasPathTo(ctx, host, args, move: true),
            "canvasLineTo" => bindings.CanvasPathTo(ctx, host, args, move: false),
            "canvasClosePath" => bindings.CanvasClosePath(ctx, host),
            "canvasFill" => bindings.CanvasPathPaint(ctx, host, stroke: false),
            "canvasStroke" => bindings.CanvasPathPaint(ctx, host, stroke: true),
            "canvasStyleGet" => bindings.CanvasStyleGet(ctx, host),
            "canvasStyleSet" => bindings.CanvasStyleSet(ctx, host, args),
            "responseStaticError" => bindings.ResponseStaticError(ctx, host),
            "responseStaticRedirect" => bindings.ResponseStaticRedirect(ctx, host, args),
            "collectionItem" => bindings.CollectionItemCall(ctx, host, args),
            "collectionNamedItem" => bindings.CollectionNamedItemCall(ctx, host, args),
            "namedNodeMapItem" => bindings.NamedNodeMapItemCall(ctx, host, args),
            "classListAdd" => bindings.ClassListAddCall(ctx, host, args),
            "classListRemove" => bindings.ClassListRemoveCall(ctx, host, args),
            "classListContains" => bindings.ClassListContainsCall(ctx, host, args),
            "classListToggle" => bindings.ClassListToggleCall(ctx, host, args),
            "classListItem" => bindings.ClassListItemCall(ctx, host, args),
            "classListToString" => bindings.ClassListToStringCall(ctx, host, args),
            "nodeListItemMethod" => bindings.NodeListItemCall(ctx, host, args),
            "namedNodeMapGetNamedItem" => bindings.NamedNodeMapGetNamedItemCall(ctx, host, args),
            "namedNodeMapGetNamedItemNS" => bindings.NamedNodeMapGetNamedItemNSCall(ctx, host, args),
            "namedNodeMapSetNamedItem" => bindings.NamedNodeMapSetNamedItemCall(ctx, host, args),
            "namedNodeMapSetNamedItemNS" => bindings.NamedNodeMapSetNamedItemCall(ctx, host, args),
            "namedNodeMapRemoveNamedItem" => bindings.NamedNodeMapRemoveNamedItemCall(ctx, host, args),
            "namedNodeMapRemoveNamedItemNS" => bindings.NamedNodeMapRemoveNamedItemNSCall(ctx, host, args),
            _ => JSValueMakeUndefined(ctx),
        };
        // Host functions return values, never exceptions; a host
        // function that must throw (Response.redirect's argument
        // validation) stages the error here instead.
        if (bindings.pendingHostException != IntPtr.Zero)
        {
            exception = bindings.pendingHostException;
            bindings.pendingHostException = IntPtr.Zero;
            return JSValueMakeUndefined(ctx);
        }
        return result;
    }

    private IntPtr pendingHostException = IntPtr.Zero;
    // The delay is a WebIDL long (timer initialization steps): the
    // number converts with ECMAScript ToInt32, so 2**32 wraps to 0
    // (the type-long WPT cases), and a negative result waits 0 ms.
    // Extra arguments after the delay are forwarded to the callback
    // (the arguments.html case); each is protected for the timer's
    // life beside the callback. A string handler is not evaluated —
    // script compilation from timers is out of this slice — so a
    // non-function first argument schedules nothing (handle 0).
    private static int TimerDelayMs(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2 || JSValueIsUndefined(ctx, args[1])) return 0;
        var ms = ToInt32(JSValueToNumber(ctx, args[1], out _));
        return Math.Max(0, ms);
    }

    private static int ToInt32(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0) return 0;
        var truncated = Math.Truncate(value) % 4294967296.0;
        if (truncated < 0) truncated += 4294967296.0;
        if (truncated >= 2147483648.0) truncated -= 4294967296.0;
        return (int)truncated;
    }

    private IntPtr StartTimer(IntPtr ctx, IntPtr[] args, bool interval)
    {
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeNumber(ctx, 0);
        var function = args[0];
        var ms = TimerDelayMs(ctx, args);
        var extra = new IntPtr[Math.Max(0, args.Length - 2)];
        for (var i = 0; i < extra.Length; i++) { extra[i] = args[i + 2]; JSValueProtect(context, extra[i]); }
        JSValueProtect(context, function);
        var id = 0;
        var action = () =>
        {
            var argv = IntPtr.Zero;
            try
            {
                if (extra.Length > 0)
                {
                    argv = Marshal.AllocHGlobal(IntPtr.Size * extra.Length);
                    for (var i = 0; i < extra.Length; i++) Marshal.WriteIntPtr(argv, i * IntPtr.Size, extra[i]);
                }
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), (nuint)extra.Length, argv, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"timer {id}: {ToManagedString(context, ex)}");
            }
            finally
            {
                if (argv != IntPtr.Zero) Marshal.FreeHGlobal(argv);
                if (!interval) ReleaseTimerCallback(id);
            }
        };
        id = scheduler.Schedule(action, TimeSpan.FromMilliseconds(ms), interval ? TimeSpan.FromMilliseconds(ms) : null);
        timerCallbacks[id] = function;
        if (extra.Length > 0) timerExtraArgs[id] = extra;
        return JSValueMakeNumber(ctx, id);
    }

    private IntPtr StopTimer(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length > 0)
        {
            var id = (int)JSValueToNumber(ctx, args[0], out _);
            scheduler.Cancel(id);
            ReleaseTimerCallback(id);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void ReleaseTimerCallback(int id)
    {
        if (timerCallbacks.Remove(id, out var function)) JSValueUnprotect(context, function);
        if (timerExtraArgs.Remove(id, out var extra)) foreach (var value in extra) JSValueUnprotect(context, value);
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


    // ---- AbortController / AbortSignal and fetch() -------------------------
    //
    // The Web IDL pilot family (see plans/web-idl-bindings.md). The IDL
    // subset exercised: constructors, a readonly attribute (signal,
    // aborted, reason), methods with an optional argument (abort),
    // statics (AbortSignal.abort / .timeout), an event-handler attribute
    // (onabort) and addEventListener/removeEventListener for one event
    // type. DOMException is not modelled: the default reasons are Error
    // objects renamed AbortError / TimeoutError. fetch() (P3
    // surface): a URL (or an object with a url property) plus an
    // init object supporting any method, author headers (plain
    // object or array of pairs), string bodies, credentials omit /
    // same-origin / include, mode cors / same-origin, and an
    // AbortSignal that settles the promise with its reason.
    // Anything beyond that REJECTS with a TypeError rather than
    // being silently ignored (cors-design.md §6: unsupported
    // options fail closed). Cross-origin responses are
    // CORS-evaluated (with preflight for non-simple requests) by
    // the host bridge.

    private sealed class AbortSignalState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public bool Aborted;
        public IntPtr Reason = IntPtr.Zero;
        public IntPtr Wrapper = IntPtr.Zero;
        public IntPtr OnAbort = IntPtr.Zero;
        public List<(IntPtr Callback, bool Once)> Listeners = [];
    }

    private sealed class AbortControllerState(DomBindings bindings, AbortSignalState signal)
    {
        public DomBindings Bindings = bindings;
        public AbortSignalState Signal = signal;
    }

    // ---- MutationObserver state -------------------------------------------
    // Records are captured from the document facade's mutation hook
    // (BrowserDocument.Mutated) at mutation time — siblings and old
    // values are exact then — and delivered as one callback per
    // observer at the microtask checkpoint (JSC drains its job
    // queue when the stack empties, so a promise-queued delivery
    // lands exactly at the checkpoint). Scoped slice: childList /
    // attributes / characterData with subtree, attributeFilter and
    // oldValue options; takeRecords and disconnect. NOT in scope:
    // transient registered observers (a removed node's observers
    // keep no special lifetime), attributeNamespace (always null).

    private sealed class MutationObserverState(DomBindings bindings, IntPtr callback)
    {
        public DomBindings Bindings = bindings;
        public IntPtr Callback = callback;
        public IntPtr Wrapper = IntPtr.Zero;
        public List<MutationRegistration> Registrations = [];
        public List<PendingMutation> Pending = [];
        public bool DeliveryQueued;
    }

    private sealed class MutationRegistration
    {
        public required BrowserDocument.Node Target;
        public bool ChildList, Attributes, CharacterData, Subtree, AttributeOldValue, CharacterDataOldValue;
        public HashSet<string>? AttributeFilter;
    }

    private sealed record PendingMutation(string Type, BrowserDocument.Node Target,
        List<BrowserDocument.Node> Added, List<BrowserDocument.Node> Removed,
        BrowserDocument.Node? PreviousSibling, BrowserDocument.Node? NextSibling,
        string? AttributeName, string? OldValue);

    /// <summary>The global constructor objects are instances of their
    /// own class whose private data is this holder, so the constructor
    /// callback can recover the bindings instance.</summary>
    private sealed class BindingsHolder(DomBindings bindings) { public DomBindings Bindings = bindings; }

    private sealed class FetchCall(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public IntPtr Resolve = IntPtr.Zero;
        public IntPtr Reject = IntPtr.Zero;
        public bool Settled;
    }

    // (ResponseState lives with the Tier-2 Fetch API section below.)

    private static readonly CallAsConstructorCallback constructAbortController = ConstructAbortController;
    private static readonly CallAsConstructorCallback constructMutationObserver = ConstructMutationObserver;
    private static readonly CallAsFunctionCallback callObserverObserve = CallObserverObserve;
    private static readonly CallAsFunctionCallback callObserverDisconnect = CallObserverDisconnect;
    private static readonly CallAsFunctionCallback callObserverTakeRecords = CallObserverTakeRecords;
    private static readonly CallAsConstructorCallback constructAbortSignal = ConstructAbortSignal;
    private static readonly CallAsConstructorCallback constructUrl = ConstructUrl;
    private static readonly CallAsConstructorCallback constructUrlSearchParams = ConstructUrlSearchParams;
    private static readonly CallAsConstructorCallback constructImage = ConstructImage;
    private static readonly GetPropertyCallback getUrlProperty = GetUrlProperty;
    private static readonly SetPropertyCallback setUrlProperty = SetUrlProperty;
    private static readonly GetPropertyCallback getUrlSearchParams = GetUrlSearchParams;
    private static readonly GetPropertyCallback getParamsSize = GetParamsSize;
    private static readonly CallAsFunctionCallback callUrlToString = CallUrlToString;
    private static readonly CallAsFunctionCallback callParamsAppend = CallParamsAppend;
    private static readonly CallAsFunctionCallback callParamsSet = CallParamsSet;
    private static readonly CallAsFunctionCallback callParamsGet = CallParamsGet;
    private static readonly CallAsFunctionCallback callParamsGetAll = CallParamsGetAll;
    private static readonly CallAsFunctionCallback callParamsHas = CallParamsHas;
    private static readonly CallAsFunctionCallback callParamsDelete = CallParamsDelete;
    private static readonly CallAsFunctionCallback callParamsSort = CallParamsSort;
    private static readonly CallAsFunctionCallback callParamsToString = CallParamsToString;
    private static readonly CallAsFunctionCallback callParamsForEach = CallParamsForEach;
    private static readonly GetPropertyCallback getSignal = GetSignal;
    private static readonly CallAsFunctionCallback callControllerAbort = CallControllerAbort;
    private static readonly GetPropertyCallback getAborted = GetAborted;
    private static readonly GetPropertyCallback getReason = GetReason;
    private static readonly GetPropertyCallback getOnAbort = GetOnAbort;
    private static readonly SetPropertyCallback setOnAbort = SetOnAbort;
    private static readonly CallAsFunctionCallback callSignalAddEventListener = CallSignalAddEventListener;
    private static readonly CallAsFunctionCallback callSignalRemoveEventListener = CallSignalRemoveEventListener;
    private static readonly CallAsFunctionCallback callThrowIfAborted = CallThrowIfAborted;

    // ---- performance and location ------------------------------------------
    //
    // performance is a plain object: now() reads the bindings' monotonic
    // clock (a Stopwatch started at construction) and timeOrigin is the
    // construction instant. location exists only with a navigation
    // bridge: its parts are computed from the bridge's current URL, and
    // setting href / assign / replace / reload asks the bridge to
    // navigate (the script keeps running; the document is replaced
    // when the navigation publishes).

    private static readonly GetPropertyCallback getLocationHref = GetLocationHref;
    private static readonly SetPropertyCallback setLocationHref = SetLocationHref;
    private static readonly GetPropertyCallback getLocationProtocol = GetLocationProtocol;
    private static readonly GetPropertyCallback getLocationHost = GetLocationHost;
    private static readonly GetPropertyCallback getLocationHostname = GetLocationHostname;
    private static readonly GetPropertyCallback getLocationPort = GetLocationPort;
    private static readonly GetPropertyCallback getLocationPathname = GetLocationPathname;
    private static readonly GetPropertyCallback getLocationSearch = GetLocationSearch;
    private static readonly GetPropertyCallback getLocationHash = GetLocationHash;
    private static readonly GetPropertyCallback getLocationOrigin = GetLocationOrigin;
    private static readonly CallAsFunctionCallback callLocationAssign = CallLocationAssign;
    private static readonly CallAsFunctionCallback callLocationReplace = CallLocationReplace;
    private static readonly CallAsFunctionCallback callLocationReload = CallLocationReload;
    private static readonly CallAsFunctionCallback callLocationToString = CallLocationToString;
    private static readonly GetPropertyCallback getDocumentURL = GetDocumentURL;
    private static readonly GetPropertyCallback getDocumentLocation = GetDocumentLocation;
    private static readonly SetPropertyCallback setDocumentLocation = SetDocumentLocation;
    private IntPtr locationObject;

    private void InstallPerformanceAndLocation()
    {
        performanceClass = CreateClass("NctPerformance", [], []);
        var performance = JSObjectMake(context, performanceClass, IntPtr.Zero);
        SetProp(performance, "now", MakeHostFunction("performanceNow"));
        SetProp(performance, "timeOrigin", JSValueMakeNumber(context, timeOriginMs));
        SetProp(performance, "mark", MakeHostFunction("perf.mark"));
        SetProp(performance, "measure", MakeHostFunction("perf.measure"));
        SetProp(performance, "clearMarks", MakeHostFunction("perf.clearMarks"));
        SetProp(performance, "clearMeasures", MakeHostFunction("perf.clearMeasures"));
        SetProp(performance, "getEntries", MakeHostFunction("perf.getEntries"));
        SetProp(performance, "getEntriesByType", MakeHostFunction("perf.getEntriesByType"));
        SetProp(performance, "getEntriesByName", MakeHostFunction("perf.getEntriesByName"));
        timingClass = CreateClass("NctPerformanceTiming", TimingValues(), []);
        var timing = JSObjectMake(context, timingClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        JSValueProtect(context, timing);
        timingObject = timing;
        SetProp(performance, "timing", timing);
        SetGlobal("performance", performance);

        if (navigation is null) return;
        locationClass = CreateClass("NctLocation",
        [
            ("href", getLocationHref, setLocationHref, 0),
            ("protocol", getLocationProtocol, null, 2),
            ("host", getLocationHost, null, 2),
            ("hostname", getLocationHostname, null, 2),
            ("port", getLocationPort, null, 2),
            ("pathname", getLocationPathname, null, 2),
            ("search", getLocationSearch, null, 2),
            ("hash", getLocationHash, null, 2),
            ("origin", getLocationOrigin, null, 2)
        ],
        [
            ("assign", callLocationAssign, 0),
            ("replace", callLocationReplace, 0),
            ("reload", callLocationReload, 0),
            ("toString", callLocationToString, 0)
        ]);
        var location = JSObjectMake(context, locationClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        locationObject = location;
        // The Location object is rooted ONLY here: the window
        // accessor's getter returns it, but no JS property holds it
        // (the descriptor holds the get/set functions, not the
        // object), so without protection the GC collects it under
        // real-page pressure and the stale pointer later reads as
        // whatever object reused the slot — observed live on Tom's
        // Hardware as window.location returning an event object in
        // one run and a {href: <last module URL>} object in
        // another, which is also why the Slashdot location reads
        // failed live but never in fixtures. Every other natively
        // held value in this class is protected or SetGlobal'd;
        // this one was missed. Unprotected in Dispose.
        JSValueProtect(context, locationObject);
        InstallLocationAccessor();
        InstallHistory();
    }

    /// <summary>The page-visible history object: the view owns the
    /// session-history list (it outlives this document's realm);
    /// the bindings own only the state serialization — state is
    /// stored as its JSON.stringify form, the structured-clone
    /// subset recorded in the API programme — and the popstate /
    /// hashchange delivery on traversal.</summary>
    private void InstallHistory()
    {
        historyClass = CreateClass("NctHistory",
        [
            ("length", getHistoryLength, null, 2),
            ("state", getHistoryState, null, 2),
            ("scrollRestoration", getScrollRestoration, setScrollRestoration, 0)
        ],
        [
            ("pushState", callHistoryPushState, 0),
            ("replaceState", callHistoryReplaceState, 0),
            ("back", callHistoryBack, 0),
            ("forward", callHistoryForward, 0),
            ("go", callHistoryGo, 0)
        ]);
        var history = JSObjectMake(context, historyClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        SetGlobal("history", history);
    }

    private static IntPtr GetHistoryLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, BindingsOfObject(obj)?.navigation?.HistoryLength ?? 0);
    }

    private static IntPtr GetHistoryState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings is null) return JSValueMakeNull(ctx);
        return bindings.navigation?.HistoryStateJson is { } json ? bindings.JsonParse(ctx, json) : JSValueMakeNull(ctx);
    }

    private static IntPtr GetScrollRestoration(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BindingsOfObject(obj)?.scrollRestoration ?? "auto");
    }

    private static bool SetScrollRestoration(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(obj) is { } bindings)
        {
            var text = ToManagedString(ctx, value);
            if (text is "auto" or "manual") bindings.scrollRestoration = text;
        }
        return true;
    }

    private static IntPtr CallHistoryPushState(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        HistoryStateCall(ctx, thisObject, count, arguments, out exception, replace: false);

    private static IntPtr CallHistoryReplaceState(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        HistoryStateCall(ctx, thisObject, count, arguments, out exception, replace: true);

    private static IntPtr HistoryStateCall(IntPtr ctx, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception, bool replace)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(thisObject);
        if (bindings?.navigation is not { } nav) return JSValueMakeUndefined(ctx);
        var stateJson = bindings.JsonStringify(ctx, count >= 1 ? ReadArg(arguments, 0) : JSValueMakeUndefined(ctx), out var serError);
        if (serError != IntPtr.Zero) { exception = serError; return JSValueMakeUndefined(ctx); }
        string? url = null;
        if (count >= 3 && !JSValueIsUndefined(ctx, ReadArg(arguments, 2)) && !JSValueIsNull(ctx, ReadArg(arguments, 2)))
            url = ToManagedString(ctx, ReadArg(arguments, 2));
        try
        {
            if (replace) nav.ReplaceHistoryState(stateJson, url);
            else nav.PushHistoryState(stateJson, url);
        }
        catch (HistoryBridgeException ex) { exception = bindings.MakeNamedError(ex.ErrorName, ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHistoryBack(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        BindingsOfObject(thisObject)?.navigation?.TraverseHistory(-1);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHistoryForward(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        BindingsOfObject(thisObject)?.navigation?.TraverseHistory(1);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHistoryGo(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject)?.navigation is { } nav && count >= 1)
        {
            var delta = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
            if (delta == 0) { if (nav.CurrentUrl is { } url) nav.Navigate(url); }
            else nav.TraverseHistory(delta);
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Serializes a state value with the realm's own
    /// JSON.stringify: an undefined result (undefined, functions,
    /// symbols) stores as null state; a throw (cyclic structures,
    /// BigInt) becomes a DataCloneError, the name browsers use for
    /// uncloneable state.</summary>
    private string? JsonStringify(IntPtr ctx, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var json = GetGlobalProp("JSON");
        var stringify = GetNamedProp(ctx, json, "stringify");
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, value);
            var result = JSObjectCallAsFunction(ctx, stringify, json, 1, args, out var ex);
            if (ex != IntPtr.Zero) { exception = MakeNamedError("DataCloneError", "The provided value cannot be serialized into history state."); return null; }
            return JSValueIsUndefined(ctx, result) ? null : ToManagedString(ctx, result);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr JsonParse(IntPtr ctx, string json)
    {
        var jsonObject = GetGlobalProp("JSON");
        var parse = GetNamedProp(ctx, jsonObject, "parse");
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, MakeString(ctx, json));
            var result = JSObjectCallAsFunction(ctx, parse, jsonObject, 1, args, out var ex);
            return ex != IntPtr.Zero || result == IntPtr.Zero ? JSValueMakeNull(ctx) : result;
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    /// <summary>Fires popstate at the window with the traversed
    /// entry's state (parsed back into this realm). Called by the
    /// view through the engine when a traversal settles.</summary>
    internal bool DispatchPopStateEvent(string? stateJson)
    {
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue("popstate", out var list) || list.Count == 0) return false;
        var state = new EventState { Type = "popstate", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        SetProp(eventObject, "state", stateJson is null ? JSValueMakeNull(context) : JsonParse(context, stateJson));
        DeliverToWindowListeners(state, eventObject, list);
        return state.Prevented;
    }

    /// <summary>Fires hashchange at the window for a traversal (or
    /// fragment navigation) where the fragment changed.</summary>
    internal bool DispatchHashChangeEvent(string oldUrl, string newUrl)
    {
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue("hashchange", out var list) || list.Count == 0) return false;
        var state = new EventState { Type = "hashchange", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        SetProp(eventObject, "oldURL", MakeString(context, oldUrl));
        SetProp(eventObject, "newURL", MakeString(context, newUrl));
        DeliverToWindowListeners(state, eventObject, list);
        return state.Prevented;
    }

    private void DeliverToWindowListeners(EventState state, IntPtr eventObject, List<ListenerEntry> list)
    {
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            var global = JSContextGetGlobalObject(context);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(WindowListenerKey, state.Type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    /// <summary>window.location is an ACCESSOR on the global object,
    /// not a plain value (the HTML [LegacyUnforgeable] shape):
    /// reading it returns the Location object, and ASSIGNING to it
    /// (location = url) navigates — the form real pages use and a
    /// plain SetGlobal value silently swallowed (the assignment
    /// just rebound the global variable). The descriptor is built
    /// natively and applied through Object.defineProperty; its
    /// get/set are host functions, so no setup script or helper
    /// globals pollute the realm.</summary>
    private void InstallLocationAccessor()
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("locationAccessorGet"));
        SetProp(descriptor, "set", MakeHostFunction("locationAccessorSet"));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, false));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var global = JSContextGetGlobalObject(context);
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, global);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, "location"));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr LocationAccessorGet() => locationObject;

    private IntPtr LocationAccessorSet(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length > 0 && navigation is { } nav && ToManagedString(ctx, args[0]) is { } url) nav.Navigate(url);
        return JSValueMakeUndefined(ctx);
    }

    // document.URL / document.location: the same navigation bridge
    // (and the same Location object) as window.location, read through
    // the document. Slashdot scripts 4/22/24/25 died on
    // document.URL.indexOf and script 29 on document.location.href.
    private static IntPtr GetDocumentURL(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Bindings.navigation?.CurrentUrl ?? "about:blank");
    }

    private static IntPtr GetDocumentLocation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var location = target?.Bindings.locationObject ?? IntPtr.Zero;
        return location != IntPtr.Zero ? location : JSValueMakeNull(ctx);
    }

    private static bool SetDocumentLocation(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.navigation is { } nav && ToManagedString(ctx, value) is { } url) nav.Navigate(url);
        return true;
    }

    private static DomBindings? BindingsOfObject(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : ((BindingsHolder)GCHandle.FromIntPtr(priv).Target!).Bindings;
    }

    private static Uri? LocationUri(IntPtr obj) =>
        BindingsOfObject(obj)?.navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;

    private static IntPtr GetLocationHref(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BindingsOfObject(obj)?.navigation?.CurrentUrl ?? "about:blank");
    }

    private static bool SetLocationHref(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(obj)?.navigation is { } nav && ToManagedString(ctx, value) is { } url) nav.Navigate(url);
        return true;
    }

    private static IntPtr LocationPart(IntPtr ctx, IntPtr obj, out IntPtr exception, Func<Uri, string> part)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, LocationUri(obj) is { } uri ? part(uri) : "");
    }

    private static IntPtr GetLocationProtocol(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Scheme + ":");

    private static IntPtr GetLocationHost(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Authority);

    private static IntPtr GetLocationHostname(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Host);

    private static IntPtr GetLocationPort(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.IsDefaultPort ? "" : uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static IntPtr GetLocationPathname(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.AbsolutePath);

    private static IntPtr GetLocationSearch(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Query);

    private static IntPtr GetLocationHash(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Fragment);

    private static IntPtr GetLocationOrigin(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception) =>
        LocationPart(ctx, obj, out exception, uri => uri.Scheme is "http" or "https" ? $"{uri.Scheme}://{uri.Authority}" : "null");

    private static IntPtr CallLocationAssign(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var argv = ReadArgs(arguments, (int)count);
        if (BindingsOfObject(thisObject)?.navigation is { } nav && argv.Length > 0 && ToManagedString(ctx, argv[0]) is { } url) nav.Navigate(url);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallLocationReplace(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        CallLocationAssign(ctx, function, thisObject, count, arguments, out exception);

    private static IntPtr CallLocationReload(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject)?.navigation is { } nav && nav.CurrentUrl is { } url) nav.Navigate(url);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallLocationToString(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BindingsOfObject(thisObject)?.navigation?.CurrentUrl ?? "about:blank");
    }

    private void InstallAbortAndFetch()
    {
        abortSignalClass = CreateConstructibleClass("AbortSignal",
            [("aborted", getAborted, null, 2), ("reason", getReason, null, 2), ("onabort", getOnAbort, setOnAbort, 0)],
            [("addEventListener", callSignalAddEventListener, 0), ("removeEventListener", callSignalRemoveEventListener, 0), ("throwIfAborted", callThrowIfAborted, 0)],
            constructAbortSignal);
        abortControllerClass = CreateConstructibleClass("AbortController",
            [("signal", getSignal, null, 2)],
            [("abort", callControllerAbort, 0)],
            constructAbortController);
        // Real constructor functions, like URL and MutationObserver:
        // instanceof only honours the prototype walk for those
        // (class objects used as constructors report false — the
        // section-64 measurement; AbortController/AbortSignal were
        // the recorded follow-on and are converted here too).
        abortSignalCtorObject = JSObjectMakeConstructor(context, abortSignalClass, constructAbortSignal);
        constructorBindings[abortSignalCtorObject] = this;
        SetProp(abortSignalCtorObject, "abort", MakeHostFunction("AbortSignal.abort"));
        SetProp(abortSignalCtorObject, "timeout", MakeHostFunction("AbortSignal.timeout"));
        SetGlobal("AbortSignal", abortSignalCtorObject);
        abortControllerCtorObject = JSObjectMakeConstructor(context, abortControllerClass, constructAbortController);
        constructorBindings[abortControllerCtorObject] = this;
        SetGlobal("AbortController", abortControllerCtorObject);
        if (network is not null) SetGlobal("fetch", MakeHostFunction("fetch"));
    }

    private IntPtr CreateConstructibleClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions, CallAsConstructorCallback constructor, CallAsFunctionCallback? callAsFunction = null)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(name),
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            callAsFunction = callAsFunction is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(callAsFunction),
            callAsConstructor = Marshal.GetFunctionPointerForDelegate(constructor),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    // WebIDL constructors require 'new': calling one as a plain
    // function throws a TypeError (URL, URLSearchParams, Blob, File).
    private static readonly CallAsFunctionCallback throwWithoutNew = ThrowWithoutNew;

    private static IntPtr ThrowWithoutNew(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        var bindings = BindingsOfRegisteredConstructor(function);
        exception = bindings is null
            ? MakeString(ctx, "TypeError: Constructor requires 'new' operator.")
            : bindings.MakeNamedError("TypeError", "Constructor requires 'new' operator.");
        return JSValueMakeUndefined(ctx);
    }

    private void SetProp(IntPtr obj, string name, IntPtr value)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(context, obj, jsName, value, 0, out _);
        JSStringRelease(jsName);
    }

    private IntPtr GetGlobalProp(string name)
    {
        var global = JSContextGetGlobalObject(context);
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(context, global, jsName, out _);
        JSStringRelease(jsName);
        return value;
    }

    private static DomBindings? BindingsOfConstructor(IntPtr constructor)
    {
        var priv = JSObjectGetPrivate(constructor);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as BindingsHolder)?.Bindings;
    }

    private static IntPtr ConstructAbortController(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new AbortControllerState(bindings, bindings.NewAbortSignal());
        return JSObjectMake(ctx, bindings.abortControllerClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
    }

    private static IntPtr ConstructAbortSignal(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        return bindings.NewAbortSignal().Wrapper;
    }

    // ---- MutationObserver ---------------------------------------------------

    private IntPtr mutationObserverCtorObject;

    private void InstallMutationObserver()
    {
        mutationObserverClass = CreateConstructibleClass("MutationObserver",
            [],
            [("observe", callObserverObserve, 0), ("disconnect", callObserverDisconnect, 0), ("takeRecords", callObserverTakeRecords, 0)],
            constructMutationObserver);
        // A real constructor function (JSObjectMakeConstructor),
        // like URL: instanceof only honours the prototype walk for
        // those (see InstallUrlAndImage's note).
        mutationObserverCtorObject = JSObjectMakeConstructor(context, mutationObserverClass, constructMutationObserver);
        constructorBindings[mutationObserverCtorObject] = this;
        SetGlobal("MutationObserver", mutationObserverCtorObject);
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
        if (callback == IntPtr.Zero || !JSObjectIsFunction(ctx, callback)) return JSValueMakeUndefined(ctx);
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

    private AbortSignalState NewAbortSignal()
    {
        var state = new AbortSignalState(this);
        var obj = JSObjectMake(context, abortSignalClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(context, obj);
        state.Wrapper = obj;
        abortSignals.Add(state);
        return state;
    }

    private static AbortSignalState? SignalOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as AbortSignalState;
    }

    private static AbortControllerState? ControllerOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as AbortControllerState;
    }

    private static IntPtr GetSignal(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return ControllerOf(obj)?.Signal.Wrapper ?? JSValueMakeUndefined(ctx);
    }

    // ---- URL / URLSearchParams / Image (Slashdot follow-on) --------------
    //
    // The model lives in UrlModel.cs; these are the JSC classes.
    // URL and URLSearchParams are constructible classes in the
    // AbortController pattern. Image is a constructor whose result
    // is an ordinary element wrapper for a detached <img> node —
    // the beacon pattern (new Image(); img.src = ...; appendChild)
    // then works through the existing element and image machinery,
    // including discovery once the node joins the document.

    private void InstallUrlAndImage()
    {
        urlSearchParamsClass = CreateConstructibleClass("URLSearchParams",
            [("size", getParamsSize, null, 2)],
            [
                ("append", callParamsAppend, 0), ("set", callParamsSet, 0),
                ("get", callParamsGet, 0), ("getAll", callParamsGetAll, 0),
                ("has", callParamsHas, 0), ("delete", callParamsDelete, 0),
                ("sort", callParamsSort, 0), ("toString", callParamsToString, 0),
                ("forEach", callParamsForEach, 0)
            ],
            constructUrlSearchParams, throwWithoutNew);
        urlParamsCtorObject = JSObjectMakeConstructor(context, urlSearchParamsClass, constructUrlSearchParams);
        constructorBindings[urlParamsCtorObject] = this;
        SetGlobal("URLSearchParams", urlParamsCtorObject);

        urlClass = CreateConstructibleClass("URL",
            [
                ("href", getUrlProperty, setUrlProperty, 0),
                ("protocol", getUrlProperty, setUrlProperty, 0),
                ("username", getUrlProperty, setUrlProperty, 0),
                ("password", getUrlProperty, setUrlProperty, 0),
                ("host", getUrlProperty, setUrlProperty, 0),
                ("hostname", getUrlProperty, setUrlProperty, 0),
                ("port", getUrlProperty, setUrlProperty, 0),
                ("pathname", getUrlProperty, setUrlProperty, 0),
                ("search", getUrlProperty, setUrlProperty, 0),
                ("hash", getUrlProperty, setUrlProperty, 0),
                ("origin", getUrlProperty, null, 2),
                ("searchParams", getUrlSearchParams, null, 2)
            ],
            [("toString", callUrlToString, 0), ("toJSON", callUrlToString, 0)],
            constructUrl, throwWithoutNew);
        urlCtorObject = JSObjectMakeConstructor(context, urlClass, constructUrl);
        constructorBindings[urlCtorObject] = this;
        SetProp(urlCtorObject, "canParse", MakeHostFunction("urlCanParse"));
        SetProp(urlCtorObject, "parse", MakeHostFunction("urlParse"));
        SetProp(urlCtorObject, "createObjectURL", MakeHostFunction("urlCreateObjectURL"));
        SetProp(urlCtorObject, "revokeObjectURL", MakeHostFunction("urlRevokeObjectURL"));
        SetProp(urlCtorObject, "length", JSValueMakeNumber(context, 1));
        SetGlobal("URL", urlCtorObject);

        // Image's instances are element-class objects, so its
        // constructor is built over the element class: Image.prototype
        // is the element prototype, and a constructed image satisfies
        // instanceof Image (every element shares that prototype in
        // the one-element-class design — the recorded trade-off).
        imageCtorObject = JSObjectMakeConstructor(context, elementClass, constructImage);
        constructorBindings[imageCtorObject] = this;
        SetGlobal("Image", imageCtorObject);
    }

    // The constructor globals above are real constructor functions
    // (JSObjectMakeConstructor), not class objects: instanceof only
    // honours the prototype walk for them — a JSObjectMake class
    // object used as a constructor reports false even when
    // getPrototypeOf(instance) === ctor.prototype (measured,
    // Checks section 64). A constructor function carries no private
    // data, so the callbacks recover their bindings from this
    // registry, keyed by the constructor object and cleared on
    // Dispose. (AbortController/AbortSignal and MutationObserver
    // use the same route; the abort pair's conversion closed the
    // follow-on this note originally recorded.)
    private static readonly Dictionary<IntPtr, DomBindings> constructorBindings = [];

    private static DomBindings? BindingsOfRegisteredConstructor(IntPtr constructor) =>
        constructorBindings.TryGetValue(constructor, out var bindings) ? bindings : null;

    private static UrlState? UrlOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as UrlState;
    }

    private static UrlSearchParamsState? ParamsOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as UrlSearchParamsState;
    }

    private static IntPtr GetNamedProp(IntPtr ctx, IntPtr obj, string name)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, obj, jsName, out _);
        JSStringRelease(jsName);
        return value;
    }

    private static List<string> CallObjectKeys(IntPtr ctx, IntPtr obj)
    {
        var keys = new List<string>();
        var objectCtor = GetGlobalPropStatic(ctx, "Object");
        var keysFn = objectCtor == IntPtr.Zero ? IntPtr.Zero : GetNamedProp(ctx, objectCtor, "keys");
        if (keysFn == IntPtr.Zero) return keys;
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, obj);
            var result = JSObjectCallAsFunction(ctx, keysFn, objectCtor, 1, args, out _);
            if (result == IntPtr.Zero || !JSValueIsObject(ctx, result)) return keys;
            var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, result, "length"), out _);
            for (var i = 0; i < length; i++)
                keys.Add(ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, result, (uint)i, out _)));
            return keys;
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private static IntPtr GetGlobalPropStatic(IntPtr ctx, string name)
    {
        var global = JSContextGetGlobalObject(ctx);
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, global, jsName, out _);
        JSStringRelease(jsName);
        return value;
    }

    private static IntPtr ConstructUrl(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        if (count < 1) { exception = bindings.MakeNamedError("TypeError", "URL requires a url argument."); return JSValueMakeUndefined(ctx); }
        var input = ToManagedString(ctx, ReadArg(arguments, 0));
        string? baseHref = null;
        if (count >= 2 && !JSValueIsUndefined(ctx, ReadArg(arguments, 1)) && !JSValueIsNull(ctx, ReadArg(arguments, 1)))
        {
            var baseArg = ReadArg(arguments, 1);
            baseHref = UrlOf(baseArg)?.Href ?? ToManagedString(ctx, baseArg);
        }
        else if (bindings.navigation?.CurrentUrl is { } current) baseHref = current;
        // The base defaults to the document's URL only when the
        // caller passed none; an explicit unresolvable pair throws.
        var parsed = UrlState.TryParse(input, baseHref);
        if (parsed is null)
        {
            exception = bindings.MakeNamedError("TypeError", $"Invalid URL: {input}");
            return JSValueMakeUndefined(ctx);
        }
        return bindings.MakeUrlObject(ctx, parsed);
    }

    private IntPtr MakeUrlObject(IntPtr ctx, UrlState parsed)
    {
        parsed.Bindings = this;
        return JSObjectMake(ctx, urlClass, GCHandle.ToIntPtr(GCHandle.Alloc(parsed)));
    }

    private static string UrlInputString(IntPtr ctx, IntPtr value) =>
        UrlOf(value)?.Href ?? ToManagedString(ctx, value);

    private static string? UrlBaseString(IntPtr ctx, IntPtr[] args, int index, DomBindings bindings)
    {
        if (args.Length <= index || JSValueIsUndefined(ctx, args[index]) || JSValueIsNull(ctx, args[index]))
        {
            if (index == 1) return null; // canParse/parse: no implicit document base.
            return bindings.navigation?.CurrentUrl;
        }
        return UrlInputString(ctx, args[index]);
    }

    private IntPtr UrlCanParse(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1)
        {
            // A missing URL argument is a TypeError; an undefined one
            // stringifies and fails to parse.
            exception = MakeNamedError("TypeError", "URL.canParse requires a url argument.");
            return JSValueMakeUndefined(ctx);
        }
        var input = UrlInputString(ctx, args[0]);
        var baseHref = UrlBaseString(ctx, args, 1, this);
        return JSValueMakeBoolean(ctx, UrlState.TryParse(input, baseHref) is not null);
    }

    private IntPtr UrlParse(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1)
        {
            exception = MakeNamedError("TypeError", "URL.parse requires a url argument.");
            return JSValueMakeUndefined(ctx);
        }
        var input = UrlInputString(ctx, args[0]);
        var baseHref = UrlBaseString(ctx, args, 1, this);
        return UrlState.TryParse(input, baseHref) is { } parsed
            ? MakeUrlObject(ctx, parsed)
            : JSValueMakeNull(ctx);
    }

    private IntPtr UrlCreateObjectURL(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1 || BlobOf(ctx, args[0]) is not { } blob)
        {
            exception = MakeNamedError("TypeError", "URL.createObjectURL requires a Blob argument.");
            return JSValueMakeUndefined(ctx);
        }
        if (blobUrls is null)
        {
            exception = MakeNamedError("TypeError", "URL.createObjectURL is not supported in this context.");
            return JSValueMakeUndefined(ctx);
        }
        var origin = "null";
        if (navigation?.CurrentUrl is { } current && UrlState.TryParse(current, null) is { } parsed)
            origin = parsed.Origin;
        return MakeString(ctx, blobUrls.Create(blob.Data, blob.Type, origin));
    }

    private IntPtr UrlRevokeObjectURL(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length >= 1 && blobUrls is not null)
            blobUrls.Revoke(ToManagedString(ctx, args[0]));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr ConstructUrlSearchParams(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new UrlSearchParamsState();
        if (count >= 1 && !JSValueIsUndefined(ctx, ReadArg(arguments, 0)))
        {
            var init = ReadArg(arguments, 0);
            if (JSValueIsString(ctx, init))
            {
                var text = ToManagedString(ctx, init);
                state.ReplaceWith(text.StartsWith('?') ? text[1..] : text);
            }
            else if (ParamsOf(init) is { } other)
            {
                state.Pairs.AddRange(other.Pairs);
            }
            else if (JSValueIsObject(ctx, init))
            {
                // Array of pairs, or a record of string values.
                var lengthProp = GetNamedProp(ctx, init, "length");
                if (JSValueIsNumber(ctx, lengthProp))
                {
                    var length = (int)JSValueToNumber(ctx, lengthProp, out _);
                    for (var i = 0; i < length; i++)
                    {
                        var pair = JSObjectGetPropertyAtIndex(ctx, init, (uint)i, out _);
                        var pairLength = JSValueIsObject(ctx, pair) ? GetNamedProp(ctx, pair, "length") : JSValueMakeUndefined(ctx);
                        if (!JSValueIsNumber(ctx, pairLength) || (int)JSValueToNumber(ctx, pairLength, out _) != 2)
                        {
                            exception = bindings.MakeNamedError("TypeError", "URLSearchParams sequence items must be pairs.");
                            return JSValueMakeUndefined(ctx);
                        }
                        state.Append(
                            ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, pair, 0, out _)),
                            ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, pair, 1, out _)));
                    }
                }
                else
                {
                    // Record init: own enumerable string keys, in
                    // order — Object.keys is exactly that set, so
                    // enumeration goes through the engine's own
                    // function rather than the C API's property-name
                    // array.
                    var keys = CallObjectKeys(ctx, init);
                    for (var i = 0; i < keys.Count; i++)
                        state.Append(keys[i], ToManagedString(ctx, GetNamedProp(ctx, init, keys[i])));
                }
            }
        }
        return JSObjectMake(ctx, bindings.urlSearchParamsClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
    }

    private static IntPtr ConstructImage(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = bindings.document.CreateElement("img"));
        if (created is null) return JSValueMakeUndefined(ctx);
        if (count >= 1 && JSValueIsNumber(ctx, ReadArg(arguments, 0)))
            bindings.document.SetAttribute(created, "width", ((uint)JSValueToNumber(ctx, ReadArg(arguments, 0), out _)).ToString(CultureInfo.InvariantCulture));
        if (count >= 2 && JSValueIsNumber(ctx, ReadArg(arguments, 1)))
            bindings.document.SetAttribute(created, "height", ((uint)JSValueToNumber(ctx, ReadArg(arguments, 1), out _)).ToString(CultureInfo.InvariantCulture));
        return bindings.WrapElement(created);
    }

    private static IntPtr GetUrlProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (UrlOf(obj) is not { } url) return JSValueMakeUndefined(ctx);
        return FromName(propertyName) switch
        {
            "href" => MakeString(ctx, url.Href),
            "protocol" => MakeString(ctx, url.Scheme + ":"),
            "username" => MakeString(ctx, url.Username),
            "password" => MakeString(ctx, url.Password),
            "host" => MakeString(ctx, url.Host is null ? "" : url.Host + (url.Port is { } p && p != UrlState.DefaultPort(url.Scheme) ? ":" + p : "")),
            "hostname" => MakeString(ctx, url.Host ?? ""),
            "port" => MakeString(ctx, url.Port is { } p && p != UrlState.DefaultPort(url.Scheme) ? p.ToString(CultureInfo.InvariantCulture) : ""),
            "pathname" => MakeString(ctx, url.Host is not null && url.Path.Length == 0 ? "/" : url.Path),
            "search" => MakeString(ctx, url.Params.Serialize() is { Length: > 0 } s ? "?" + s : ""),
            "hash" => MakeString(ctx, url.Fragment is { Length: > 0 } f ? "#" + f : ""),
            "origin" => MakeString(ctx, url.Origin),
            _ => JSValueMakeUndefined(ctx),
        };
    }

    private static bool SetUrlProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (UrlOf(obj) is not { } url) return false;
        var text = ToManagedString(ctx, value);
        switch (FromName(propertyName))
        {
            case "href":
                if (!url.TrySetHref(text))
                {
                    if (url.Bindings is { } b) exception = b.MakeNamedError("TypeError", $"Invalid URL: {text}");
                    return false;
                }
                return true;
            case "protocol":
                var scheme = text.TrimEnd(':').ToLowerInvariant();
                if (scheme.Length > 0 && char.IsLetter(scheme[0]) && scheme.All(c => char.IsLetterOrDigit(c) || c is '+' or '-' or '.')) url.Scheme = scheme;
                return true;
            case "username": url.Username = text; return true;
            case "password": url.Password = text; return true;
            case "host":
                if (url.Host is not null && UrlState.TryParse(url.Scheme + "://" + text + "/", null) is { } hostParsed)
                { url.Host = hostParsed.Host; url.Port = hostParsed.Port; }
                return true;
            case "hostname":
                if (url.Host is not null && UrlState.TryParse(url.Scheme + "://" + text + "/", null) is { } nameParsed) url.Host = nameParsed.Host;
                return true;
            case "port":
                text = text.Trim();
                if (text.Length == 0) url.Port = null;
                else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port <= 65535)
                    url.Port = port == UrlState.DefaultPort(url.Scheme) ? null : port;
                return true;
            case "pathname":
                if (url.Host is not null) url.Path = text.StartsWith('/') ? text : "/" + text;
                return true;
            case "search":
                var query = text.StartsWith('?') ? text[1..] : text;
                if (query.Length == 0) { url.Params.ReplaceWith(""); url.QueryPresent = false; }
                else { url.Params.ReplaceWith(query); url.QueryPresent = true; }
                return true;
            case "hash":
                url.Fragment = text.Length == 0 ? null : text.StartsWith('#') ? text[1..] : text;
                return true;
            default: return false;
        }
    }

    private static IntPtr GetUrlSearchParams(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (UrlOf(obj) is not { } url) return JSValueMakeUndefined(ctx);
        var bindings = url.Bindings;
        if (bindings is null) return JSValueMakeUndefined(ctx);
        if (url.Params.Wrapper == IntPtr.Zero)
        {
            var wrapper = JSObjectMake(ctx, bindings.urlSearchParamsClass, GCHandle.ToIntPtr(GCHandle.Alloc(url.Params)));
            JSValueProtect(ctx, wrapper);
            bindings.urlParamsStates.Add(url.Params);
            url.Params.Wrapper = wrapper;
        }
        return url.Params.Wrapper;
    }

    private static IntPtr CallUrlToString(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return UrlOf(thisObject) is { } url ? MakeString(ctx, url.Href) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetParamsSize(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return ParamsOf(obj) is { } state ? JSValueMakeNumber(ctx, state.Pairs.Count) : JSValueMakeUndefined(ctx);
    }

    private static string? ArgString(IntPtr ctx, IntPtr arguments, nuint count, int index) =>
        count > (nuint)index ? ToManagedString(ctx, ReadArg(arguments, index)) : null;

    private static IntPtr CallParamsAppend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ParamsOf(thisObject) is { } state && ArgString(ctx, arguments, count, 0) is { } n && ArgString(ctx, arguments, count, 1) is { } v) state.Append(n, v);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallParamsSet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ParamsOf(thisObject) is { } state && ArgString(ctx, arguments, count, 0) is { } n && ArgString(ctx, arguments, count, 1) is { } v) state.Set(n, v);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallParamsGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ParamsOf(thisObject) is { } state && ArgString(ctx, arguments, count, 0) is { } n)
            return state.Get(n) is { } v ? MakeString(ctx, v) : JSValueMakeNull(ctx);
        return JSValueMakeNull(ctx);
    }

    private static IntPtr CallParamsGetAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var values = ParamsOf(thisObject) is { } state && ArgString(ctx, arguments, count, 0) is { } n
            ? state.GetAll(n).Select(v => MakeString(ctx, v)).ToArray()
            : [];
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(1, values.Length));
        try
        {
            Marshal.Copy(values, 0, buffer, values.Length);
            return JSObjectMakeArray(ctx, (nuint)values.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static IntPtr CallParamsHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var result = ParamsOf(thisObject) is { } state && ArgString(ctx, arguments, count, 0) is { } n
            && state.Has(n, ArgString(ctx, arguments, count, 1));
        return JSValueMakeBoolean(ctx, result);
    }

    private static IntPtr CallParamsDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ParamsOf(thisObject) is { } state && ArgString(ctx, arguments, count, 0) is { } n)
            state.Delete(n, ArgString(ctx, arguments, count, 1));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallParamsSort(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        ParamsOf(thisObject)?.Sort();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallParamsToString(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return ParamsOf(thisObject) is { } state ? MakeString(ctx, state.Serialize()) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallParamsForEach(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ParamsOf(thisObject) is not { } state || count < 1 || !JSValueIsObject(ctx, ReadArg(arguments, 0))) return JSValueMakeUndefined(ctx);
        var callback = ReadArg(arguments, 0);
        var thisArg = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeUndefined(ctx);
        foreach (var (name, value) in state.Pairs.ToArray())
        {
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.Copy([MakeString(ctx, value), MakeString(ctx, name), thisObject], 0, args, 3);
                JSObjectCallAsFunction(ctx, callback, thisArg, 3, args, out var callException);
                if (callException != IntPtr.Zero) { exception = callException; break; }
            }
            finally { Marshal.FreeHGlobal(args); }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallControllerAbort(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ControllerOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var reason = count > 0 ? Marshal.ReadIntPtr(arguments) : IntPtr.Zero;
        state.Bindings.AbortSignal(state.Signal, reason, "AbortError");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetAborted(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, SignalOf(obj)?.Aborted ?? false);
    }

    private static IntPtr GetReason(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(obj);
        return state is { Aborted: true } ? state.Reason : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetOnAbort(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(obj);
        return state is null || state.OnAbort == IntPtr.Zero ? JSValueMakeNull(ctx) : state.OnAbort;
    }

    private static bool SetOnAbort(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(obj);
        if (state is null) return false;
        if (state.OnAbort != IntPtr.Zero) JSValueUnprotect(ctx, state.OnAbort);
        state.OnAbort = JSObjectIsFunction(ctx, value) ? value : IntPtr.Zero;
        if (state.OnAbort != IntPtr.Zero) JSValueProtect(ctx, state.OnAbort);
        return true;
    }

    private static IntPtr CallSignalAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var args = ReadArgs(arguments, (int)count);
        if (ToManagedString(ctx, args[0]) != "abort" || !JSObjectIsFunction(ctx, args[1])) return JSValueMakeUndefined(ctx);
        bool once = false;
        if (count > 2 && JSValueIsObject(ctx, args[2]))
        {
            var onceName = JSStringCreateWithUTF8CString("once");
            once = JSValueToBoolean(ctx, JSObjectGetProperty(ctx, args[2], onceName, out _));
            JSStringRelease(onceName);
        }
        if (state.Listeners.Any(l => l.Callback == args[1])) return JSValueMakeUndefined(ctx);
        JSValueProtect(ctx, args[1]);
        state.Listeners.Add((args[1], once));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSignalRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var args = ReadArgs(arguments, (int)count);
        if (ToManagedString(ctx, args[0]) != "abort") return JSValueMakeUndefined(ctx);
        int index = state.Listeners.FindIndex(l => l.Callback == args[1]);
        if (index >= 0) { JSValueUnprotect(ctx, state.Listeners[index].Callback); state.Listeners.RemoveAt(index); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallThrowIfAborted(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(thisObject);
        if (state is { Aborted: true }) exception = state.Reason;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr AbortSignalStatic(IntPtr ctx, IntPtr[] args)
    {
        var state = NewAbortSignal();
        AbortSignal(state, args.Length > 0 ? args[0] : IntPtr.Zero, "AbortError");
        return state.Wrapper;
    }

    private IntPtr AbortSignalTimeout(IntPtr ctx, IntPtr[] args)
    {
        var state = NewAbortSignal();
        var ms = args.Length > 0 ? JSValueToNumber(ctx, args[0], out _) : 0;
        if (double.IsNaN(ms) || ms < 0) ms = 0;
        scheduler.Schedule(() => { if (!disposed) AbortSignal(state, IntPtr.Zero, "TimeoutError"); }, TimeSpan.FromMilliseconds(ms));
        return state.Wrapper;
    }

    /// <summary>Fires a signal: idempotent; the reason is the supplied
    /// value or a fresh named Error. Listeners run in registration
    /// order with the signal as this and a {type, target} event.</summary>
    private void AbortSignal(AbortSignalState state, IntPtr reason, string defaultName)
    {
        if (state.Aborted || disposed) return;
        state.Aborted = true;
        state.Reason = reason != IntPtr.Zero ? reason : MakeNamedError(defaultName, defaultName == "TimeoutError" ? "The operation timed out" : "The operation was aborted");
        JSValueProtect(context, state.Reason);
        var listeners = state.Listeners.ToArray();
        state.Listeners.RemoveAll(l => l.Once);
        var ev = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(ev, "type", MakeString(context, "abort"));
        SetProp(ev, "target", state.Wrapper);
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, ev);
            foreach (var (callback, _) in listeners) CallAbortListener(callback, state.Wrapper, buffer);
            if (state.OnAbort != IntPtr.Zero) CallAbortListener(state.OnAbort, state.Wrapper, buffer);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void CallAbortListener(IntPtr callback, IntPtr thisObject, IntPtr argsBuffer)
    {
        JSObjectCallAsFunction(context, callback, thisObject, 1, argsBuffer, out var ex);
        if (ex != IntPtr.Zero) scheduler.Errors.Add($"abort listener: {ToManagedString(context, ex)}");
    }

    /// <summary>True for the realm's standard Error subclass names:
    /// those must be constructed as genuine instances (a page testing
    /// e instanceof TypeError must see a TypeError, per Web IDL), not
    /// as a generic Error with the name overwritten. DOMException-style
    /// names (DataCloneError, NotSupportedError, ...) keep the
    /// Error-plus-name shape, which is their platform convention.</summary>
    private static bool IsErrorConstructorName(string name) =>
        name is "Error" or "TypeError" or "RangeError" or "SyntaxError" or "ReferenceError" or "URIError" or "EvalError";

    private IntPtr MakeNamedError(string name, string message)
    {
        if (IsErrorConstructorName(name))
        {
            var ctor = GetGlobalProp(name);
            if (ctor != IntPtr.Zero && JSValueIsObject(context, ctor))
            {
                var buffer = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    Marshal.WriteIntPtr(buffer, MakeString(context, message));
                    var err = JSObjectCallAsConstructor(context, ctor, 1, buffer, out var ctorEx);
                    if (ctorEx == IntPtr.Zero && err != IntPtr.Zero) return err;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        var source = JSStringCreateWithUTF8CString("new Error('" + message.Replace("'", "") + "')");
        try
        {
            var error = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero || error == IntPtr.Zero) return MakeString(context, name + ": " + message);
            SetProp(error, "name", MakeString(context, name));
            return error;
        }
        finally { JSStringRelease(source); }
    }

    private static IntPtr[] ReadArgs(IntPtr arguments, int count)
    {
        var args = new IntPtr[count];
        for (int i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, i * IntPtr.Size);
        return args;
    }

    // ---- fetch() -----------------------------------------------------------

    private IntPtr StartFetch(IntPtr ctx, IntPtr[] args)
    {
        if (network is null || args.Length == 0) return JSValueMakeUndefined(ctx);
        // Seed the plan from a Request object, a legacy {url}
        // object, or a URL string; an init dictionary overrides per
        // member. Parsing is shared with the Request constructor
        // (ApplyRequestInit), so fetch() and Request accept the same
        // subset: any non-forbidden method; author headers as a
        // plain object, a sequence of pairs, or a Headers instance;
        // string/Blob/FormData/BufferSource/params bodies;
        // credentials omit / same-origin / include; mode cors /
        // same-origin; redirect follow / error / manual; an
        // AbortSignal. Rejected members fail closed with a TypeError.
        string? unsupported = null;
        var plan = new RequestState(this);
        if (RequestOf(args[0]) is { } source)
        {
            if (source.Body?.Used == true)
                unsupported = "request body has already been consumed.";
            else
            {
                plan.Url = source.Url;
                plan.Method = source.Method;
                plan.Headers.Entries.AddRange(source.Headers.Entries);
                plan.Body = source.Body is { } sourceBody ? new BodyState(sourceBody.Bytes, sourceBody.ContentType, sourceBody.Charset) : null;
                plan.Mode = source.Mode;
                plan.Credentials = source.Credentials;
                plan.Redirect = source.Redirect;
                plan.Cache = source.Cache;
                plan.Referrer = source.Referrer;
                plan.Integrity = source.Integrity;
                plan.Keepalive = source.Keepalive;
                plan.Duplex = source.Duplex;
                plan.Signal = source.Signal;
            }
        }
        else if (JSValueIsObject(ctx, args[0]))
        {
            plan.Url = GetStringProp(ctx, args[0], "url") ?? "";
        }
        else plan.Url = ToManagedString(ctx, args[0]);
        var init = IntPtr.Zero;
        if (RequestOf(args[0]) is null && JSValueIsObject(ctx, args[0])) init = args[0];
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1])) init = args[1];
        if (unsupported is null && init != IntPtr.Zero)
            unsupported = ApplyRequestInit(ctx, init, plan);

        var call = new FetchCall(this);
        fetchCalls.Add(call);
        // Workstream C: the promise is a native deferred promise
        // (JSObjectMakeDeferredPromise) — the realm's intrinsic
        // %Promise% by construction, never the page-replaceable
        // global constructor. Its resolving functions are the
        // executor-captured pair, protected until settlement.
        var promise = JSObjectMakeDeferredPromise(ctx, out var fetchResolve, out var fetchReject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero) { fetchCalls.Remove(call); return JSValueMakeUndefined(ctx); }
        call.Resolve = fetchResolve;
        call.Reject = fetchReject;
        JSValueProtect(ctx, call.Resolve);
        JSValueProtect(ctx, call.Reject);
        if (unsupported is not null)
        {
            CompleteFetch(call, null, new PageFetchFailure($"fetch option not supported in this subset: {unsupported}"));
            return promise;
        }
        if (plan.Signal is { } signal)
        {
            if (signal.Aborted) { CompleteFetchAborted(call, signal); return promise; }
            signal.Listeners.Add((MakeHostFunction("fetchAbort", new FetchAbortHook(call, signal)), false));
        }
        // The transport carries Content-Type beside the author
        // headers (as it always has); an explicit author header
        // wins over the body's implied type.
        var headers = plan.Headers.Entries.Where(h => h.Key != "content-type").ToList();
        var contentType = plan.Headers.Entries.FirstOrDefault(h => h.Key == "content-type").Value ?? plan.Body?.ContentType;
        network.Fetch(new PageFetchRequest(plan.Url, plan.Method, headers, plan.Body?.Bytes, contentType, plan.Credentials, plan.Mode, plan.Redirect),
            (result, failure) => CompleteFetch(call, result, failure));
        return promise;
    }

    /// <summary>The Fetch Standard's normalized methods are
    /// uppercased; any other method keeps its case.</summary>
    private static string NormalizeFetchMethod(string method) =>
        method.ToUpperInvariant() is { } upper && upper is "DELETE" or "GET" or "HEAD" or "OPTIONS" or "POST" or "PUT" or "PATCH"
            ? upper : method;

    private IntPtr FetchAbort(IntPtr ctx, HostFunction host)
    {
        if (host.State is FetchAbortHook hook) CompleteFetchAborted(hook.Call, hook.Signal);
        return JSValueMakeUndefined(ctx);
    }

    private sealed class FetchAbortHook(FetchCall call, AbortSignalState signal)
    {
        public FetchCall Call = call;
        public AbortSignalState Signal = signal;
    }

    /// <summary>Settles a fetch with its signal's reason, as the
    /// Fetch Standard prescribes. The bridge request is not
    /// cancelled on the wire in this subset; its completion arrives
    /// later and is discarded by the Settled guard.</summary>
    private void CompleteFetchAborted(FetchCall call, AbortSignalState signal)
    {
        if (call.Settled || disposed) return;
        call.Settled = true;
        fetchCalls.Remove(call);
        var reason = signal.Reason != IntPtr.Zero ? signal.Reason : MakeNamedError("AbortError", "The operation was aborted");
        CallWithOneArg(call.Reject, reason);
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
    }

    /// <summary>Reads a string property of a JS object, or null when
    /// absent or not a string.</summary>
    private string? GetStringProp(IntPtr ctx, IntPtr obj, string name)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, obj, jsName, out _);
        JSStringRelease(jsName);
        return value != IntPtr.Zero && JSValueIsString(ctx, value) ? ToManagedString(ctx, value) : null;
    }

    private bool HasFetchProp(IntPtr ctx, IntPtr obj, string name)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, obj, jsName, out _);
        JSStringRelease(jsName);
        return value != IntPtr.Zero && !JSValueIsUndefined(ctx, value) && !JSValueIsNull(ctx, value);
    }

    private void CompleteFetch(FetchCall call, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (call.Settled || disposed) return;
        call.Settled = true;
        fetchCalls.Remove(call);
        if (result is null)
            CallWithOneArg(call.Reject, MakeNamedError("TypeError", "fetch failed: " + (failure?.Message ?? "network error")));
        else
            CallWithOneArg(call.Resolve, MakeResponseObject(ResponseState.FromResult(this, result)));
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
    }

    private void CallWithOneArg(IntPtr function, IntPtr arg)
    {
        if (function == IntPtr.Zero) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, arg);
            JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), 1, buffer, out var ex);
            if (ex != IntPtr.Zero) scheduler.Errors.Add($"fetch settlement: {ToManagedString(context, ex)}");
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ---- Tier-2 Fetch API: Headers, Request, Response ------------------------
    //
    // The Fetch Standard surface over the same checked transport as
    // fetch() (docs/cors-design.md). Headers is a real constructor
    // class with the guard model: standalone headers carry no guard,
    // Request headers silently drop the Fetch forbidden header
    // names, Response headers silently drop the response-guard names
    // (Set-Cookie/Set-Cookie2 — the bridge already withholds them
    // from the script-visible set). Request construction resolves
    // relative URLs against the page; Response construction and
    // fetch(Request) follow the standard's member and copy rules.
    // Iteration is per-instance host iterators over a sorted
    // snapshot (live-mutation-during-iteration is a documented gap:
    // the snapshot does not move). Members not backed by the
    // transport fail closed: mode 'no-cors' (no opaque responses),
    // non-empty integrity (nothing verifies it), multipart
    // formData() (no multipart decoder).

    private sealed class HeadersState(string guard)
    {
        public string Guard = guard;
        public List<KeyValuePair<string, string>> Entries = [];
        public IntPtr Wrapper = IntPtr.Zero;
    }

    private sealed class HeadersHolder(HeadersState state, DomBindings bindings) { public HeadersState State = state; public DomBindings Bindings = bindings; }

    private sealed class BodyState(byte[] bytes, string contentType, string charset = "utf-8")
    {
        public byte[] Bytes = bytes;
        public string ContentType = contentType;
        public string Charset = charset;
        public bool Used;
    }

    private sealed class RequestState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public string Url = "";
        public string Method = "GET";
        public HeadersState Headers = new("request");
        public BodyState? Body;
        public string Mode = "cors";
        public string Credentials = "same-origin";
        public string Redirect = "follow";
        public string Cache = "default";
        public string Referrer = "";
        public string Integrity = "";
        public bool Keepalive;
        public string Duplex = "";
        public AbortSignalState? Signal;
        public IntPtr Wrapper = IntPtr.Zero;
    }

    private sealed class RequestHolder(RequestState state) { public RequestState State = state; }

    private sealed class ResponseState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public int Status = 200;
        public string StatusText = "";
        public string Url = "";
        public bool Redirected;
        public string Type = "default";
        public HeadersState Headers = new("response");
        public BodyState Body = new([], "");
        public IntPtr Wrapper = IntPtr.Zero;

        public static ResponseState FromResult(DomBindings bindings, PageFetchResult result)
        {
            var state = new ResponseState(bindings)
            {
                Status = result.Status,
                StatusText = result.StatusText,
                Url = result.FinalUrl,
                Redirected = result.Redirected,
                Type = result.Type,
            };
            var headers = new HeadersState("response");
            if (result.Headers is { } list && list.Count > 0)
                foreach (var h in list) headers.Entries.Add(new(h.Key.ToLowerInvariant(), h.Value));
            else if (result.ContentType is { } ct)
                headers.Entries.Add(new("content-type", result.CharacterSet is { Length: > 0 } cs && !ct.Contains("charset", StringComparison.OrdinalIgnoreCase)
                    ? ct + "; charset=" + cs : ct));
            var contentType = headers.Entries.FirstOrDefault(h => h.Key == "content-type").Value ?? result.ContentType ?? "";
            state.Body = new BodyState(result.Bytes, contentType, result.CharacterSet ?? "utf-8");
            // An opaque-redirect or network-error response exposes
            // no headers to mutate: the guard is immutable.
            if (result.Type is "opaqueredirect" or "error") headers.Guard = "immutable";
            state.Headers = headers;
            return state;
        }
    }

    private sealed class ResponseHolder(ResponseState state) { public ResponseState State = state; }

    private static readonly CallAsConstructorCallback constructHeaders = ConstructHeaders;
    private static readonly CallAsConstructorCallback constructRequest = ConstructRequest;
    private static readonly CallAsConstructorCallback constructResponse = ConstructResponse;
    private static readonly CallAsFunctionCallback callHeadersAppend = CallHeadersAppend;
    private static readonly CallAsFunctionCallback callHeadersDelete = CallHeadersDelete;
    private static readonly CallAsFunctionCallback callHeadersGet = CallHeadersGet;
    private static readonly CallAsFunctionCallback callHeadersHas = CallHeadersHas;
    private static readonly CallAsFunctionCallback callHeadersSet = CallHeadersSet;
    private static readonly CallAsFunctionCallback callHeadersKeys = CallHeadersKeys;
    private static readonly CallAsFunctionCallback callHeadersValues = CallHeadersValues;
    private static readonly CallAsFunctionCallback callHeadersEntries = CallHeadersEntries;
    private static readonly CallAsFunctionCallback callHeadersForEach = CallHeadersForEach;
    private static readonly CallAsFunctionCallback callHeadersGetSetCookie = CallHeadersGetSetCookie;
    private static readonly CallAsFunctionCallback callBodyText = CallBodyText;
    private static readonly CallAsFunctionCallback callBodyArrayBuffer = CallBodyArrayBuffer;
    private static readonly CallAsFunctionCallback callBodyBlob = CallBodyBlob;
    private static readonly CallAsFunctionCallback callBodyJson = CallBodyJson;
    private static readonly CallAsFunctionCallback callBodyFormData = CallBodyFormData;
    private static readonly CallAsFunctionCallback callRequestClone = CallRequestClone;
    private static readonly CallAsFunctionCallback callResponseClone = CallResponseClone;
    private static readonly GetPropertyCallback getRequestMethod = GetRequestMethod;
    private static readonly GetPropertyCallback getRequestUrl = GetRequestUrl;
    private static readonly GetPropertyCallback getRequestHeaders = GetRequestHeaders;
    private static readonly GetPropertyCallback getRequestMode = GetRequestMode;
    private static readonly GetPropertyCallback getRequestCredentials = GetRequestCredentials;
    private static readonly GetPropertyCallback getRequestRedirect = GetRequestRedirect;
    private static readonly GetPropertyCallback getRequestCache = GetRequestCache;
    private static readonly GetPropertyCallback getRequestReferrer = GetRequestReferrer;
    private static readonly GetPropertyCallback getRequestIntegrity = GetRequestIntegrity;
    private static readonly GetPropertyCallback getRequestKeepalive = GetRequestKeepalive;
    private static readonly GetPropertyCallback getRequestDuplex = GetRequestDuplex;
    private static readonly GetPropertyCallback getRequestSignal = GetRequestSignal;
    private static readonly GetPropertyCallback getRequestBodyNull = GetRequestBodyNull;
    private static readonly GetPropertyCallback getResponseBodyNull = GetResponseBodyNull;
    private static readonly GetPropertyCallback getRequestBodyUsed = GetRequestBodyUsed;
    private static readonly GetPropertyCallback getResponseStatus = GetResponseStatus;
    private static readonly GetPropertyCallback getResponseStatusText = GetResponseStatusText;
    private static readonly GetPropertyCallback getResponseOk = GetResponseOk;
    private static readonly GetPropertyCallback getResponseUrl = GetResponseUrl;
    private static readonly GetPropertyCallback getResponseRedirected = GetResponseRedirected;
    private static readonly GetPropertyCallback getResponseType = GetResponseType;
    private static readonly GetPropertyCallback getResponseHeaders = GetResponseHeaders;
    private static readonly GetPropertyCallback getResponseBodyUsed = GetResponseBodyUsed;

    private IntPtr headersClass;
    private IntPtr requestClass;
    private IntPtr responseClass;
    private IntPtr headersCtorObject;
    private IntPtr requestCtorObject;
    private IntPtr responseCtorObject;
    private IntPtr tagIterableFunction;

    /// <summary>Wrappers whose C# state must outlive the call that
    /// created them (Headers/Request/Response objects): protected
    /// while their bindings live, released with them. Plain JS
    /// objects need no such rooting; host iterators are referenced
    /// only from script.</summary>
    private readonly List<IntPtr> fetchObjectWrappers = [];

    private void InstallFetchApi()
    {
        headersClass = CreateClass("NctHeaders", [],
        [
            ("append", callHeadersAppend, 0),
            ("delete", callHeadersDelete, 0),
            ("get", callHeadersGet, 0),
            ("has", callHeadersHas, 0),
            ("set", callHeadersSet, 0),
            ("keys", callHeadersKeys, 0),
            ("values", callHeadersValues, 0),
            ("entries", callHeadersEntries, 0),
            ("forEach", callHeadersForEach, 0),
            ("getSetCookie", callHeadersGetSetCookie, 0),
        ]);
        requestClass = CreateConstructibleClass("NctRequest",
        [
            ("method", getRequestMethod, null, 2),
            ("url", getRequestUrl, null, 2),
            ("headers", getRequestHeaders, null, 2),
            ("mode", getRequestMode, null, 2),
            ("credentials", getRequestCredentials, null, 2),
            ("redirect", getRequestRedirect, null, 2),
            ("cache", getRequestCache, null, 2),
            ("referrer", getRequestReferrer, null, 2),
            ("integrity", getRequestIntegrity, null, 2),
            ("keepalive", getRequestKeepalive, null, 2),
            ("duplex", getRequestDuplex, null, 2),
            ("signal", getRequestSignal, null, 2),
            ("body", getRequestBodyNull, null, 2),
            ("bodyUsed", getRequestBodyUsed, null, 2),
        ],
        [
            ("text", callBodyText, 0),
            ("arrayBuffer", callBodyArrayBuffer, 0),
            ("blob", callBodyBlob, 0),
            ("json", callBodyJson, 0),
            ("formData", callBodyFormData, 0),
            ("clone", callRequestClone, 0),
        ], constructRequest);
        responseClass = CreateConstructibleClass("NctResponse",
        [
            ("status", getResponseStatus, null, 2),
            ("statusText", getResponseStatusText, null, 2),
            ("ok", getResponseOk, null, 2),
            ("url", getResponseUrl, null, 2),
            ("redirected", getResponseRedirected, null, 2),
            ("type", getResponseType, null, 2),
            ("headers", getResponseHeaders, null, 2),
            ("body", getResponseBodyNull, null, 2),
            ("bodyUsed", getResponseBodyUsed, null, 2),
        ],
        [
            ("text", callBodyText, 0),
            ("arrayBuffer", callBodyArrayBuffer, 0),
            ("blob", callBodyBlob, 0),
            ("json", callBodyJson, 0),
            ("formData", callBodyFormData, 0),
            ("clone", callResponseClone, 0),
        ], constructResponse);
        headersCtorObject = JSObjectMakeConstructor(context, headersClass, constructHeaders);
        constructorBindings[headersCtorObject] = this;
        SetGlobal("Headers", headersCtorObject);
        requestCtorObject = JSObjectMakeConstructor(context, requestClass, constructRequest);
        constructorBindings[requestCtorObject] = this;
        SetGlobal("Request", requestCtorObject);
        responseCtorObject = JSObjectMakeConstructor(context, responseClass, constructResponse);
        constructorBindings[responseCtorObject] = this;
        SetGlobal("Response", responseCtorObject);
        SetProp(responseCtorObject, "error", MakeHostFunction("responseStaticError"));
        SetProp(responseCtorObject, "redirect", MakeHostFunction("responseStaticRedirect"));
        // Symbol-keyed properties are outside the P/Invoke surface,
        // so iteration is tagged from script: Headers iterates its
        // entries; each iterator returns itself.
        tagIterableFunction = EvaluateFunction("((function(){ return function(o, m){ o[Symbol.iterator] = function(){ return this[m](); }; }; })())");
        if (tagIterableFunction != IntPtr.Zero)
        {
            var proto = GetNamedProp(context, headersCtorObject, "prototype");
            if (proto != IntPtr.Zero) CallTagFunction(tagIterableFunction, [proto, MakeString(context, "entries")]);
        }
    }

    private void CallTagFunction(IntPtr fn, IntPtr[] args)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * args.Length);
        try
        {
            Marshal.Copy(args, 0, buffer, args.Length);
            JSObjectCallAsFunction(context, fn, JSContextGetGlobalObject(context), (nuint)args.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static HeadersState? HeadersOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as HeadersHolder)?.State;
    }

    private static RequestState? RequestOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as RequestHolder)?.State;
    }

    private static ResponseState? ResponseOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as ResponseHolder)?.State;
    }

    /// <summary>A Fetch header name: a non-empty HTTP token.</summary>
    private static bool IsHeaderName(string name) =>
        name.Length > 0 && name.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
            or '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~');

    /// <summary>The Fetch forbidden request-header names: silently
    /// dropped under the "request" guard (and in XHR
    /// setRequestHeader), never an error.</summary>
    private static bool IsForbiddenRequestHeader(string lowerName) =>
        lowerName is "accept-charset" or "accept-encoding" or "access-control-request-headers"
            or "access-control-request-method" or "connection" or "content-length" or "cookie" or "cookie2"
            or "date" or "dnt" or "expect" or "host" or "keep-alive" or "origin" or "referer"
            or "set-cookie" or "te" or "trailer" or "transfer-encoding" or "upgrade" or "via"
            || lowerName.StartsWith("proxy-", StringComparison.Ordinal)
            || lowerName.StartsWith("sec-", StringComparison.Ordinal);

    private static string? AppendHeader(HeadersState state, string name, string value)
    {
        if (state.Guard == "immutable") return "headers: this Headers list is immutable.";
        var lower = name.ToLowerInvariant();
        if (!IsHeaderName(name)) return $"headers: '{name}' is not a valid header name.";
        if (value.Any(c => c is '\0' or '\r' or '\n')) return "headers: value contains a forbidden byte.";
        var normalized = value.Trim(' ', '\t');
        if (state.Guard == "request" && IsForbiddenRequestHeader(lower)) return null;
        if (state.Guard == "response" && lower is "set-cookie" or "set-cookie2") return null;
        state.Entries.Add(new(lower, normalized));
        return null;
    }

    /// <summary>Fills a Headers list from a HeadersInit: a Headers
    /// instance (copied verbatim), a sequence of [name, value]
    /// pairs, or a record. Values stringify as the standard
    /// prescribes (null becomes "null"). The guard filters as the
    /// list is filled.</summary>
    private static string? FillHeaders(IntPtr ctx, IntPtr init, HeadersState state)
    {
        if (HeadersOf(init) is { } source)
        {
            state.Entries.AddRange(source.Entries);
            return null;
        }
        if (!JSValueIsObject(ctx, init)) return "headers (expected an object, a sequence of pairs, or a Headers instance).";
        var lengthProp = GetNamedProp(ctx, init, "length");
        if (JSValueIsNumber(ctx, lengthProp))
        {
            var length = (int)JSValueToNumber(ctx, lengthProp, out _);
            for (var i = 0; i < length; i++)
            {
                var pair = JSObjectGetPropertyAtIndex(ctx, init, (uint)i, out _);
                if (!JSValueIsObject(ctx, pair)) return "headers (sequence items must be [name, value] pairs).";
                var name = ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, pair, 0, out _));
                var value = ToManagedString(ctx, JSObjectGetPropertyAtIndex(ctx, pair, 1, out _));
                if (AppendHeader(state, name, value) is { } error) return error;
            }
            return null;
        }
        foreach (var key in CallObjectKeys(ctx, init))
            if (AppendHeader(state, key, ToManagedString(ctx, GetNamedProp(ctx, init, key))) is { } error) return error;
        return null;
    }

    /// <summary>The Fetch sorted-and-combined view: one entry per
    /// name, values joined with ", ", ordered by name.</summary>
    private static List<KeyValuePair<string, string>> SortedHeaders(HeadersState state) =>
        state.Entries.GroupBy(h => h.Key, StringComparer.Ordinal)
            .Select(g => new KeyValuePair<string, string>(g.Key, string.Join(", ", g.Select(h => h.Value))))
            .OrderBy(h => h.Key, StringComparer.Ordinal)
            .ToList();

    private IntPtr MakeHeadersObject(HeadersState state)
    {
        var obj = JSObjectMake(context, headersClass, GCHandle.ToIntPtr(GCHandle.Alloc(new HeadersHolder(state, this))));
        state.Wrapper = obj;
        JSValueProtect(context, obj);
        fetchObjectWrappers.Add(obj);
        return obj;
    }

    private static DomBindings? HeadersBindings(IntPtr thisObject)
    {
        var priv = JSObjectGetPrivate(thisObject);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as HeadersHolder)?.Bindings;
    }

    private static IntPtr ConstructHeaders(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new HeadersState("none");
        if (count >= 1)
        {
            var init = ReadArg(arguments, 0);
            if (init == IntPtr.Zero || JSValueIsNull(ctx, init))
            {
                exception = bindings.MakeNamedError("TypeError", "Headers requires an object, a sequence, or a Headers instance.");
                return JSValueMakeUndefined(ctx);
            }
            if (!JSValueIsUndefined(ctx, init) && FillHeaders(ctx, init, state) is { } error)
            {
                exception = bindings.MakeNamedError("TypeError", error);
                return JSValueMakeUndefined(ctx);
            }
        }
        return bindings.MakeHeadersObject(state);
    }

    private static IntPtr CallHeadersAppend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is { } state && count >= 2
            && AppendHeader(state, ToManagedString(ctx, ReadArg(arguments, 0)), ToManagedString(ctx, ReadArg(arguments, 1))) is { } error)
            exception = MakeNamedErrorStatic(ctx, "TypeError", error);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr MakeNamedErrorStatic(IntPtr ctx, string name, string message)
    {
        if (IsErrorConstructorName(name))
        {
            var ctor = GetGlobalPropStatic(ctx, name);
            if (ctor != IntPtr.Zero && JSValueIsObject(ctx, ctor))
            {
                var buffer = Marshal.AllocHGlobal(IntPtr.Size);
                try
                {
                    Marshal.WriteIntPtr(buffer, MakeString(ctx, message));
                    var err = JSObjectCallAsConstructor(ctx, ctor, 1, buffer, out var ctorEx);
                    if (ctorEx == IntPtr.Zero && err != IntPtr.Zero) return err;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        var source = JSStringCreateWithUTF8CString("new Error('" + message.Replace("'", "") + "')");
        try
        {
            var error = JSEvaluateScript(ctx, source, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero || error == IntPtr.Zero) return JSValueMakeNull(ctx);
            SetPropStatic(ctx, error, "name", MakeString(ctx, name));
            return error;
        }
        finally { JSStringRelease(source); }
    }

    private static IntPtr CallHeadersDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is { } state && count >= 1)
        {
            if (state.Guard == "immutable")
            {
                exception = MakeNamedErrorStatic(ctx, "TypeError", "headers: this Headers list is immutable.");
                return JSValueMakeUndefined(ctx);
            }
            state.Entries.RemoveAll(h => h.Key == ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant());
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHeadersGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant();
        var values = state.Entries.Where(h => h.Key == name).Select(h => h.Value).ToList();
        return values.Count == 0 ? JSValueMakeNull(ctx) : MakeString(ctx, string.Join(", ", values));
    }

    private static IntPtr CallHeadersHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = ToManagedString(ctx, ReadArg(arguments, 0)).ToLowerInvariant();
        return JSValueMakeBoolean(ctx, state.Entries.Any(h => h.Key == name));
    }

    private static IntPtr CallHeadersSet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is { } state && count >= 2)
        {
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            var value = ToManagedString(ctx, ReadArg(arguments, 1));
            var lower = name.ToLowerInvariant();
            if (!IsHeaderName(name) || value.Any(c => c is '\0' or '\r' or '\n'))
            {
                exception = MakeNamedErrorStatic(ctx, "TypeError", "headers: invalid name or value.");
                return JSValueMakeUndefined(ctx);
            }
            if (state.Guard == "immutable")
            {
                exception = MakeNamedErrorStatic(ctx, "TypeError", "headers: this Headers list is immutable.");
                return JSValueMakeUndefined(ctx);
            }
            if (state.Guard == "request" && IsForbiddenRequestHeader(lower)) return JSValueMakeUndefined(ctx);
            if (state.Guard == "response" && lower is "set-cookie" or "set-cookie2") return JSValueMakeUndefined(ctx);
            state.Entries.RemoveAll(h => h.Key == lower);
            state.Entries.Add(new(lower, value.Trim(' ', '\t')));
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr MakePairArray(IntPtr ctx, KeyValuePair<string, string> entry)
    {
        var items = new[] { MakeString(ctx, entry.Key), MakeString(ctx, entry.Value) };
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.Copy(items, 0, buffer, 2);
            return JSObjectMakeArray(ctx, 2, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Headers iteration rides the realm's own Array
    /// iterator: the methods build a snapshot array and return its
    /// values() iterator, so for..of, spread, .next() and the
    /// prototype chain are the engine's own. The snapshot does not
    /// move under live mutation (a documented gap).</summary>
    private static IntPtr ArrayIteratorOf(DomBindings bindings, IntPtr ctx, HeadersState state, Func<KeyValuePair<string, string>, IntPtr> project)
    {
        var array = bindings.MakeArray(SortedHeaders(state).Select(project).ToArray());
        var values = GetNamedProp(ctx, array, "values");
        if (values == IntPtr.Zero || !JSObjectIsFunction(ctx, values)) return JSValueMakeUndefined(ctx);
        return JSObjectCallAsFunction(ctx, values, array, 0, IntPtr.Zero, out _);
    }

    private static IntPtr CallHeadersKeys(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = HeadersOf(thisObject);
        var bindings = HeadersBindings(thisObject);
        return state is null || bindings is null ? JSValueMakeUndefined(ctx) : ArrayIteratorOf(bindings, ctx, state, e => MakeString(ctx, e.Key));
    }

    private static IntPtr CallHeadersValues(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = HeadersOf(thisObject);
        var bindings = HeadersBindings(thisObject);
        return state is null || bindings is null ? JSValueMakeUndefined(ctx) : ArrayIteratorOf(bindings, ctx, state, e => MakeString(ctx, e.Value));
    }

    private static IntPtr CallHeadersEntries(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = HeadersOf(thisObject);
        var bindings = HeadersBindings(thisObject);
        return state is null || bindings is null ? JSValueMakeUndefined(ctx) : ArrayIteratorOf(bindings, ctx, state, e => MakePairArray(ctx, e));
    }

    private static IntPtr CallHeadersForEach(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is not { } state || count < 1 || !JSValueIsObject(ctx, ReadArg(arguments, 0))) return JSValueMakeUndefined(ctx);
        var callback = ReadArg(arguments, 0);
        var thisArg = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeUndefined(ctx);
        foreach (var entry in SortedHeaders(state))
        {
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.Copy([MakeString(ctx, entry.Value), MakeString(ctx, entry.Key), thisObject], 0, args, 3);
                JSObjectCallAsFunction(ctx, callback, thisArg, 3, args, out var callException);
                if (callException != IntPtr.Zero) { exception = callException; break; }
            }
            finally { Marshal.FreeHGlobal(args); }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHeadersGetSetCookie(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = HeadersBindings(thisObject);
        if (HeadersOf(thisObject) is not { } state || bindings is null) return bindings?.MakeArray([]) ?? JSValueMakeUndefined(ctx);
        return bindings.MakeArray(state.Entries.Where(h => h.Key == "set-cookie").Select(h => MakeString(ctx, h.Value)).ToArray());
    }

    private static void SetPropStatic(IntPtr ctx, IntPtr obj, string name, IntPtr value)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(ctx, obj, jsName, value, 0, out _);
        JSStringRelease(jsName);
    }

    private enum FetchBodyKind { Text, Blob, Form, Params, Buffer }

    /// <summary>Reads a BodyInit value: string, Blob, FormData,
    /// URLSearchParams or a BufferSource. Anything else is outside
    /// the subset and reported as an error. The suggested content
    /// type travels with kinds that define one; the caller applies
    /// the text/plain default for string and params bodies.</summary>
    private static (byte[] Bytes, FetchBodyKind Kind, string? SuggestedType)? ExtractBody(IntPtr ctx, IntPtr value, out string? error)
    {
        error = null;
        if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return null;
        if (JSValueIsString(ctx, value))
            return (System.Text.Encoding.UTF8.GetBytes(ToManagedString(ctx, value)), FetchBodyKind.Text, null);
        if (BlobOf(ctx, value) is { } blobBody) return (blobBody.Data, FetchBodyKind.Blob, blobBody.Type);
        if (FormDataHolderOf(value) is { } formBody)
        {
            var (body, contentType) = EncodeMultipart(formBody.State);
            return (body, FetchBodyKind.Form, contentType);
        }
        if (ParamsOf(value) is { } paramsState)
            return (System.Text.Encoding.UTF8.GetBytes(paramsState.Serialize()), FetchBodyKind.Params, "application/x-www-form-urlencoded;charset=UTF-8");
        if (BytesFromBufferSource(ctx, value) is { } bufferBody) return (bufferBody, FetchBodyKind.Buffer, null);
        error = "body (unsupported body type).";
        return null;
    }

    private static string DefaultBodyContentType(FetchBodyKind kind, string? suggested) => kind switch
    {
        FetchBodyKind.Text or FetchBodyKind.Params => "text/plain;charset=UTF-8",
        FetchBodyKind.Blob => suggested is { Length: > 0 } t ? t : "application/octet-stream",
        FetchBodyKind.Form => suggested ?? "multipart/form-data",
        _ => suggested ?? "",
    };

    // Workstream C's construction, extended to the fetch slice's body
    // helpers by the integration reconciliation: a settled native
    // deferred promise (JSObjectMakeDeferredPromise) — the page's
    // Promise constructor and statics are never read. (The slice's
    // original helpers here called the dynamic Promise.resolve /
    // Promise.reject; that is exactly the dependency Workstream C
    // removed, so the merged helpers settle through
    // SettledNativePromise instead.)
    private static IntPtr ResolvePromiseWith(IntPtr ctx, IntPtr value) => SettledNativePromise(ctx, value, reject: false);

    private static IntPtr RejectPromiseWith(IntPtr ctx, IntPtr error) => SettledNativePromise(ctx, error, reject: true);

    private static BodyState? BodyOfThis(IntPtr thisObject, out DomBindings? bindings)
    {
        bindings = null;
        if (RequestOf(thisObject) is { } request) { bindings = request.Bindings; return request.Body; }
        if (ResponseOf(thisObject) is { } response) { bindings = response.Bindings; return response.Body; }
        return null;
    }

    /// <summary>Disturbs the body for one consumption: a used body
    /// rejects with a TypeError, as the standard prescribes.</summary>
    private static IntPtr DisturbBody(IntPtr ctx, BodyState body, out bool ok)
    {
        if (body.Used)
        {
            ok = false;
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "Body has already been consumed."));
        }
        body.Used = true;
        ok = true;
        return IntPtr.Zero;
    }

    private static IntPtr CallBodyText(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, MakeString(ctx, TextDecoding.DecodeBytes(body.Bytes, body.Charset)));
    }

    private static IntPtr CallBodyArrayBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, bindings.MakeArrayBufferFromBytes(ctx, body.Bytes));
    }

    private static IntPtr CallBodyBlob(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, bindings.MakeBlobJsObject(body.Bytes, body.ContentType));
    }

    private static IntPtr CallBodyJson(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        var text = TextDecoding.DecodeBytes(body.Bytes, body.Charset);
        var json = GetGlobalPropStatic(ctx, "JSON");
        var parse = GetNamedProp(ctx, json, "parse");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, MakeString(ctx, text));
            var parsed = JSObjectCallAsFunction(ctx, parse, json, 1, buffer, out var ex);
            if (ex != IntPtr.Zero) return RejectPromiseWith(ctx, ex);
            return ResolvePromiseWith(ctx, parsed);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static IntPtr CallBodyFormData(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        var essence = body.ContentType.Split(';')[0].Trim().ToLowerInvariant();
        if (essence != "application/x-www-form-urlencoded")
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "formData supports urlencoded bodies in this subset (no multipart decoder)."));
        var form = new FormDataState();
        foreach (var pair in TextDecoding.DecodeBytes(body.Bytes, body.Charset).Split('&'))
        {
            var cut = pair.IndexOf('=');
            var name = cut < 0 ? pair : pair[..cut];
            var value = cut < 0 ? "" : pair[(cut + 1)..];
            form.Entries.Add(new FormDataEntry { Name = UrlFormDecode(name), Text = UrlFormDecode(value) });
        }
        return ResolvePromiseWith(ctx, bindings.MakeFormDataObject(form));
    }

    private static string UrlFormDecode(string part) =>
        Uri.UnescapeDataString(part.Replace('+', ' '));

    private IntPtr MakeRequestObject(RequestState state)
    {
        var obj = JSObjectMake(context, requestClass, GCHandle.ToIntPtr(GCHandle.Alloc(new RequestHolder(state))));
        state.Wrapper = obj;
        state.Headers.Wrapper = MakeHeadersObject(state.Headers);
        JSValueProtect(context, obj);
        fetchObjectWrappers.Add(obj);
        return obj;
    }

    private IntPtr MakeResponseObject(ResponseState state)
    {
        var obj = JSObjectMake(context, responseClass, GCHandle.ToIntPtr(GCHandle.Alloc(new ResponseHolder(state))));
        state.Wrapper = obj;
        state.Headers.Wrapper = MakeHeadersObject(state.Headers);
        JSValueProtect(context, obj);
        fetchObjectWrappers.Add(obj);
        return obj;
    }

    private static IntPtr ConstructRequest(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        if (count < 1)
        {
            exception = bindings.MakeNamedError("TypeError", "Request requires an input URL or Request.");
            return JSValueMakeUndefined(ctx);
        }
        var state = new RequestState(bindings);
        var input = ReadArg(arguments, 0);
        if (RequestOf(input) is { } source)
        {
            if (source.Body?.Used == true)
            {
                exception = bindings.MakeNamedError("TypeError", "Request input body has already been consumed.");
                return JSValueMakeUndefined(ctx);
            }
            state.Url = source.Url;
            state.Method = source.Method;
            state.Headers.Entries.AddRange(source.Headers.Entries);
            state.Body = source.Body is { } sourceBody ? new BodyState(sourceBody.Bytes, sourceBody.ContentType, sourceBody.Charset) : null;
            state.Mode = source.Mode;
            state.Credentials = source.Credentials;
            state.Redirect = source.Redirect;
            state.Cache = source.Cache;
            state.Referrer = source.Referrer;
            state.Integrity = source.Integrity;
            state.Keepalive = source.Keepalive;
            state.Duplex = source.Duplex;
            state.Signal = source.Signal;
        }
        else
        {
            var raw = ToManagedString(ctx, input);
            if (bindings.ResolveRequestUrl(raw) is not { } resolved)
            {
                exception = bindings.MakeNamedError("TypeError", "Request input URL does not resolve against the page URL.");
                return JSValueMakeUndefined(ctx);
            }
            state.Url = resolved;
        }
        var init = count >= 2 ? ReadArg(arguments, 1) : IntPtr.Zero;
        if (init != IntPtr.Zero && !JSValueIsUndefined(ctx, init) && !JSValueIsNull(ctx, init)
            && bindings.ApplyRequestInit(ctx, init, state) is { } error)
        {
            exception = bindings.MakeNamedError("TypeError", error);
            return JSValueMakeUndefined(ctx);
        }
        // The body's implied content type lives on the headers, as
        // the standard's fill prescribes (an explicit header wins).
        if (state.Body is { } requestBody && !state.Headers.Entries.Any(h => h.Key == "content-type") && requestBody.ContentType.Length > 0)
            state.Headers.Entries.Add(new("content-type", requestBody.ContentType));
        return bindings.MakeRequestObject(state);
    }

    private static IntPtr ConstructResponse(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new ResponseState(bindings);
        var bodyValue = count >= 1 ? ReadArg(arguments, 0) : IntPtr.Zero;
        var hasBody = bodyValue != IntPtr.Zero && !JSValueIsUndefined(ctx, bodyValue) && !JSValueIsNull(ctx, bodyValue);
        if (hasBody)
        {
            var extracted = ExtractBody(ctx, bodyValue, out var bodyError);
            if (extracted is null)
            {
                exception = bindings.MakeNamedError("TypeError", bodyError ?? "Response body (unsupported body type).");
                return JSValueMakeUndefined(ctx);
            }
            state.Body = new BodyState(extracted.Value.Bytes, DefaultBodyContentType(extracted.Value.Kind, extracted.Value.SuggestedType));
        }
        var init = count >= 2 ? ReadArg(arguments, 1) : IntPtr.Zero;
        var status = 200;
        var statusText = "";
        var headers = new HeadersState("response");
        if (init != IntPtr.Zero && !JSValueIsUndefined(ctx, init) && !JSValueIsNull(ctx, init))
        {
            if (!JSValueIsObject(ctx, init))
            {
                exception = bindings.MakeNamedError("TypeError", "Response init must be an object.");
                return JSValueMakeUndefined(ctx);
            }
            var statusProp = GetNamedProp(ctx, init, "status");
            if (statusProp != IntPtr.Zero && !JSValueIsUndefined(ctx, statusProp) && !JSValueIsNull(ctx, statusProp))
                status = (int)JSValueToNumber(ctx, statusProp, out _);
            var statusTextProp = GetNamedProp(ctx, init, "statusText");
            if (statusTextProp != IntPtr.Zero && !JSValueIsUndefined(ctx, statusTextProp) && !JSValueIsNull(ctx, statusTextProp))
                statusText = ToManagedString(ctx, statusTextProp);
            var headersProp = GetNamedProp(ctx, init, "headers");
            if (headersProp != IntPtr.Zero && !JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp)
                && FillHeaders(ctx, headersProp, headers) is { } headersError)
            {
                exception = bindings.MakeNamedError("TypeError", headersError);
                return JSValueMakeUndefined(ctx);
            }
        }
        if (status is < 200 or > 599)
        {
            exception = bindings.MakeNamedError("RangeError", "Response status must be in the range 200 to 599.");
            return JSValueMakeUndefined(ctx);
        }
        if (statusText.Any(c => c is < ' ' and not '\t' || c > '~' || c is '\x7f'))
        {
            exception = bindings.MakeNamedError("TypeError", "Response statusText is not a valid reason phrase.");
            return JSValueMakeUndefined(ctx);
        }
        if (status is 101 or 204 or 205 or 304 && hasBody)
        {
            exception = bindings.MakeNamedError("TypeError", "A null-body status cannot carry a body.");
            return JSValueMakeUndefined(ctx);
        }
        state.Status = status;
        state.StatusText = statusText;
        if (!headers.Entries.Any(h => h.Key == "content-type") && state.Body.ContentType.Length > 0)
            headers.Entries.Add(new("content-type", state.Body.ContentType));
        state.Headers = headers;
        return bindings.MakeResponseObject(state);
    }

    private static IntPtr PropString(IntPtr ctx, IntPtr obj, string name, out IntPtr exception, Func<RequestState, string> request, Func<ResponseState, string> response)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req) return MakeString(ctx, request(req));
        if (ResponseOf(obj) is { } res) return MakeString(ctx, response(res));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRequestMethod(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "method", out exception, r => r.Method, _ => "GET");
    private static IntPtr GetRequestUrl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "url", out exception, r => r.Url, r => r.Url);
    private static IntPtr GetRequestMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "mode", out exception, r => r.Mode, _ => "cors");
    private static IntPtr GetRequestCredentials(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "credentials", out exception, r => r.Credentials, _ => "same-origin");
    private static IntPtr GetRequestRedirect(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "redirect", out exception, r => r.Redirect, _ => "follow");
    private static IntPtr GetRequestCache(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "cache", out exception, r => r.Cache, _ => "default");
    private static IntPtr GetRequestReferrer(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "referrer", out exception, r => r.Referrer, _ => "about:client");

    private static IntPtr GetRequestIntegrity(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "integrity", out exception, r => r.Integrity, _ => "");

    private static IntPtr GetRequestKeepalive(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req) return JSValueMakeBoolean(ctx, req.Keepalive);
        return JSValueMakeBoolean(ctx, false);
    }

    private static IntPtr GetRequestDuplex(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "duplex", out exception, r => r.Duplex, _ => "");

    /// <summary>The streaming body is not modelled in this slice:
    /// bodies are consumed whole through text()/json() and friends,
    /// so the stream member reads null (as it does for a
    /// network-error response).</summary>
    private static IntPtr GetRequestBodyNull(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetResponseBodyNull(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetRequestHeaders(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req) return req.Headers.Wrapper;
        if (ResponseOf(obj) is { } res) return res.Headers.Wrapper;
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRequestSignal(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req && req.Signal is { } signal) return signal.Wrapper;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetRequestBodyUsed(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req) return JSValueMakeBoolean(ctx, req.Body?.Used ?? false);
        if (ResponseOf(obj) is { } res) return JSValueMakeBoolean(ctx, res.Body.Used);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetResponseStatus(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, ResponseOf(obj)?.Status ?? 0);
    }

    private static IntPtr GetResponseStatusText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, ResponseOf(obj)?.StatusText ?? "");
    }

    private static IntPtr GetResponseOk(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, ResponseOf(obj) is { } res && res.Status is >= 200 and <= 299);
    }

    private static IntPtr GetResponseUrl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, ResponseOf(obj)?.Url ?? "");
    }

    private static IntPtr GetResponseRedirected(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, ResponseOf(obj)?.Redirected ?? false);
    }

    private static IntPtr GetResponseType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, ResponseOf(obj)?.Type ?? "default");
    }

    private static IntPtr GetResponseHeaders(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ResponseOf(obj) is { } res) return res.Headers.Wrapper;
        if (RequestOf(obj) is { } req) return req.Headers.Wrapper;
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetResponseBodyUsed(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ResponseOf(obj) is { } res) return JSValueMakeBoolean(ctx, res.Body.Used);
        if (RequestOf(obj) is { } req) return JSValueMakeBoolean(ctx, req.Body?.Used ?? false);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRequestClone(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(thisObject) is not { } source) return JSValueMakeUndefined(ctx);
        var bindings = source.Bindings;
        if (source.Body?.Used == true)
        {
            exception = bindings.MakeNamedError("TypeError", "Request body has already been consumed.");
            return JSValueMakeUndefined(ctx);
        }
        var copy = new RequestState(bindings)
        {
            Url = source.Url,
            Method = source.Method,
            Body = source.Body is { } body ? new BodyState(body.Bytes, body.ContentType, body.Charset) : null,
            Mode = source.Mode,
            Credentials = source.Credentials,
            Redirect = source.Redirect,
            Cache = source.Cache,
            Referrer = source.Referrer,
            Signal = source.Signal,
        };
        copy.Headers.Entries.AddRange(source.Headers.Entries);
        return bindings.MakeRequestObject(copy);
    }

    private static IntPtr CallResponseClone(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ResponseOf(thisObject) is not { } source) return JSValueMakeUndefined(ctx);
        var bindings = source.Bindings;
        if (source.Body.Used)
        {
            exception = bindings.MakeNamedError("TypeError", "Response body has already been consumed.");
            return JSValueMakeUndefined(ctx);
        }
        var copy = new ResponseState(bindings)
        {
            Status = source.Status,
            StatusText = source.StatusText,
            Url = source.Url,
            Redirected = source.Redirected,
            Type = source.Type,
            Body = new BodyState(source.Body.Bytes, source.Body.ContentType, source.Body.Charset),
        };
        copy.Headers.Entries.AddRange(source.Headers.Entries);
        return bindings.MakeResponseObject(copy);
    }

    private IntPtr ResponseStaticError(IntPtr ctx, HostFunction host)
    {
        var state = new ResponseState(this) { Status = 0, Type = "error" };
        state.Headers = new HeadersState("immutable");
        return MakeResponseObject(state);
    }

    /// <summary>Response.redirect(url, status): invalid input throws
    /// through the host-function pending channel, since the host
    /// dispatcher returns values, not exceptions.</summary>
    private IntPtr ResponseStaticRedirect(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        var target = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "";
        var status = args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) ? (int)JSValueToNumber(ctx, args[1], out _) : 302;
        if (status is not (301 or 302 or 303 or 307 or 308))
        {
            pendingHostException = MakeNamedError("RangeError", "Response.redirect status must be 301, 302, 303, 307 or 308.");
            return JSValueMakeUndefined(ctx);
        }
        if (ResolveRequestUrl(target) is not { } resolved)
        {
            pendingHostException = MakeNamedError("TypeError", "Response.redirect URL does not resolve against the page URL.");
            return JSValueMakeUndefined(ctx);
        }
        var state = new ResponseState(this) { Status = status };
        state.Headers.Entries.Add(new("location", resolved));
        return MakeResponseObject(state);
    }

    /// <summary>Resolves a request URL against the page URL, or
    /// parses it absolute. Null when neither works.</summary>
    private string? ResolveRequestUrl(string raw)
    {
        if (navigation?.CurrentUrl is { } baseUrl && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, raw, out var resolved))
            return resolved.AbsoluteUri;
        if (Uri.TryCreate(raw, UriKind.Absolute, out var absolute)
            && absolute.Scheme is "http" or "https")
            return absolute.AbsoluteUri;
        return null;
    }

    private static readonly string[] ValidModes = ["cors", "same-origin"];
    private static readonly string[] ValidCredentials = ["omit", "same-origin", "include"];
    private static readonly string[] ValidRedirects = ["follow", "error", "manual"];
    private static readonly string[] ValidCaches = ["default", "no-store", "reload", "no-cache", "force-cache", "only-if-cached"];
    private static readonly string[] ValidReferrerPolicies = ["", "no-referrer", "no-referrer-when-downgrade", "same-origin", "origin",
        "strict-origin", "origin-when-cross-origin", "strict-origin-when-cross-origin", "unsafe-url"];

    /// <summary>Applies a RequestInit dictionary onto a request
    /// state (a fresh construction or a fetch() override). Returns
    /// the failure message, if any. Accepted-but-unimplemented
    /// members (cache, referrer, referrerPolicy, keepalive, duplex)
    /// are recorded and ignored — the transport behind them is a
    /// plain network fetch with no cache, no referrer emission and
    /// no streaming. Rejected members fail closed: a non-empty
    /// integrity (nothing verifies it), window (must be null),
    /// mode 'no-cors' (no opaque responses).</summary>
    private string? ApplyRequestInit(IntPtr ctx, IntPtr init, RequestState state)
    {
        var methodProp = GetNamedProp(ctx, init, "method");
        if (methodProp != IntPtr.Zero && !JSValueIsUndefined(ctx, methodProp) && !JSValueIsNull(ctx, methodProp))
        {
            var method = NormalizeFetchMethod(ToManagedString(ctx, methodProp));
            if (method is "CONNECT" or "TRACE" or "TRACK")
                return $"method '{method}' is forbidden.";
            state.Method = method;
        }
        var headersProp = GetNamedProp(ctx, init, "headers");
        if (headersProp != IntPtr.Zero && !JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp))
        {
            if (HeadersOf(headersProp) is { } source)
            {
                state.Headers.Entries.Clear();
                state.Headers.Entries.AddRange(source.Entries.Where(h => !(state.Headers.Guard == "request" && IsForbiddenRequestHeader(h.Key))));
            }
            else
            {
                var fresh = new HeadersState(state.Headers.Guard);
                if (FillHeaders(ctx, headersProp, fresh) is { } headersError) return headersError;
                state.Headers = fresh;
            }
        }
        var bodyProp = GetNamedProp(ctx, init, "body");
        var hasBody = bodyProp != IntPtr.Zero && !JSValueIsUndefined(ctx, bodyProp) && !JSValueIsNull(ctx, bodyProp);
        if (hasBody)
        {
            var extracted = ExtractBody(ctx, bodyProp, out var bodyError);
            if (extracted is null) return bodyError ?? "body (unsupported body type).";
            state.Body = new BodyState(extracted.Value.Bytes, extracted.Value.SuggestedType ?? DefaultBodyContentType(extracted.Value.Kind, null));
        }
        if (hasBody && state.Method is "GET" or "HEAD")
            return $"method '{state.Method}' cannot carry a body.";
        if (!hasBody && GetNamedProp(ctx, init, "body") != IntPtr.Zero)
        {
            // Explicit null/undefined body clears a copied one.
            state.Body = null;
        }
        var credentialsProp = GetNamedProp(ctx, init, "credentials");
        if (credentialsProp != IntPtr.Zero && !JSValueIsUndefined(ctx, credentialsProp) && !JSValueIsNull(ctx, credentialsProp))
        {
            var credentials = ToManagedString(ctx, credentialsProp);
            if (Array.IndexOf(ValidCredentials, credentials) < 0) return $"credentials '{credentials}'.";
            state.Credentials = credentials;
        }
        var modeProp = GetNamedProp(ctx, init, "mode");
        if (modeProp != IntPtr.Zero && !JSValueIsUndefined(ctx, modeProp) && !JSValueIsNull(ctx, modeProp))
        {
            var mode = ToManagedString(ctx, modeProp);
            if (mode == "no-cors") return "mode 'no-cors' is not supported in this subset (no opaque responses).";
            if (Array.IndexOf(ValidModes, mode) < 0) return $"mode '{mode}'.";
            state.Mode = mode;
        }
        var redirectProp = GetNamedProp(ctx, init, "redirect");
        if (redirectProp != IntPtr.Zero && !JSValueIsUndefined(ctx, redirectProp) && !JSValueIsNull(ctx, redirectProp))
        {
            var redirect = ToManagedString(ctx, redirectProp);
            if (Array.IndexOf(ValidRedirects, redirect) < 0) return $"redirect '{redirect}'.";
            state.Redirect = redirect;
        }
        var cacheProp = GetNamedProp(ctx, init, "cache");
        if (cacheProp != IntPtr.Zero && !JSValueIsUndefined(ctx, cacheProp) && !JSValueIsNull(ctx, cacheProp))
        {
            var cache = ToManagedString(ctx, cacheProp);
            if (Array.IndexOf(ValidCaches, cache) < 0) return $"cache '{cache}'.";
            state.Cache = cache;
        }
        var referrerProp = GetNamedProp(ctx, init, "referrer");
        if (referrerProp != IntPtr.Zero && !JSValueIsUndefined(ctx, referrerProp) && !JSValueIsNull(ctx, referrerProp))
            state.Referrer = ToManagedString(ctx, referrerProp);
        var referrerPolicyProp = GetNamedProp(ctx, init, "referrerPolicy");
        if (referrerPolicyProp != IntPtr.Zero && !JSValueIsUndefined(ctx, referrerPolicyProp) && !JSValueIsNull(ctx, referrerPolicyProp))
        {
            var policy = ToManagedString(ctx, referrerPolicyProp);
            if (Array.IndexOf(ValidReferrerPolicies, policy) < 0) return $"referrerPolicy '{policy}'.";
        }
        var integrityProp = GetNamedProp(ctx, init, "integrity");
        if (integrityProp != IntPtr.Zero && !JSValueIsUndefined(ctx, integrityProp) && !JSValueIsNull(ctx, integrityProp)
            && ToManagedString(ctx, integrityProp) is { Length: > 0 } integrity)
            return $"integrity '{integrity}' cannot be verified in this subset.";
        var keepaliveProp = GetNamedProp(ctx, init, "keepalive");
        if (keepaliveProp != IntPtr.Zero && !JSValueIsUndefined(ctx, keepaliveProp) && !JSValueIsNull(ctx, keepaliveProp))
            state.Keepalive = JSValueToBoolean(ctx, keepaliveProp);
        var duplexProp = GetNamedProp(ctx, init, "duplex");
        if (duplexProp != IntPtr.Zero && !JSValueIsUndefined(ctx, duplexProp) && !JSValueIsNull(ctx, duplexProp))
        {
            var duplex = ToManagedString(ctx, duplexProp);
            if (duplex != "half") return $"duplex '{duplex}' (only 'half' is defined).";
            state.Duplex = duplex;
        }
        var windowProp = GetNamedProp(ctx, init, "window");
        if (windowProp != IntPtr.Zero && !JSValueIsUndefined(ctx, windowProp) && !JSValueIsNull(ctx, windowProp))
            return "window must be null.";
        var signalProp = GetNamedProp(ctx, init, "signal");
        if (signalProp != IntPtr.Zero && !JSValueIsUndefined(ctx, signalProp) && !JSValueIsNull(ctx, signalProp))
        {
            if (!JSValueIsObject(ctx, signalProp) || SignalOf(signalProp) is not { } signal)
                return "signal (not an AbortSignal).";
            state.Signal = signal;
        }
        // keepalive and duplex ride the plain transport: accepted, ignored.
        return null;
    }

    // ---- navigator ------------------------------------------------------------

    private static IntPtr GetNavigatorLanguage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "en-US");
    }

    // userAgent and appVersion share the wire identity: appVersion
    // is defined as the user-agent string without a leading
    // "Mozilla/" prefix, and this browser's UA carries none, so
    // both properties return the fetcher's UA string. (Slashdot's
    // bundle died at load because userAgent was absent: its
    // uaMatch(navigator.userAgent) received undefined and threw on
    // a.toLowerCase() — Checks section 63.)
    private static IntPtr GetNavigatorUserAgent(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, PageFetcher.EffectiveUserAgent);
    }

    private static IntPtr GetNavigatorLanguages(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var items = new[] { MakeString(ctx, "en-US"), MakeString(ctx, "en") };
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * items.Length);
        try
        {
            Marshal.Copy(items, 0, buffer, items.Length);
            return JSObjectMakeArray(ctx, (nuint)items.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ---- wrapper management -------------------------------------------------

    private sealed class Target(DomBindings bindings, BrowserDocument.Node node)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument.Node Node = node;
    }

    private IntPtr MakeWrapper(IntPtr jsClass, BrowserDocument.Node node)
    {
        seenNodes[node.Id] = node;
        if (wrappers.TryGetValue(node.Id, out var cached)) return cached;
        var handle = GCHandle.Alloc(new Target(this, node));
        var obj = JSObjectMake(context, jsClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        // The wrapper deliberately keeps the prototype JavaScriptCore
        // gave it. Setting one of the interface prototypes here was
        // tried and measured (Checks probe, 2026-12-02): on this
        // build, JSObjectSetPrototype on a class object drops the
        // class's static function table - document.createElement and
        // document.addEventListener read as undefined afterwards,
        // while callback-backed values (document.body) survive.
        // instanceof for the interfaces is therefore provided by
        // Symbol.hasInstance on the constructors (see MakeInterface),
        // not by the prototype chain.
        wrappers[node.Id] = obj;
        return obj;
    }

    internal IntPtr WrapElement(BrowserDocument.Node node)
    {
        // Script elements take the dedicated HTMLScriptElement
        // class (DS1), so the registered interface members are in
        // their chain; text and comment nodes take the dedicated
        // CharacterData class, whose chain carries the registered
        // data / length accessors; every other node takes the
        // shared element class. SVG-subtree scripts keep the
        // shared class: they are SVGScriptElement territory, not
        // HTML scripts.
        var wrapperClass = elementClass;
        if (node.Kind == BrowserNodeKind.Element && scriptElementClass != IntPtr.Zero
            && string.Equals(node.Name, "script", StringComparison.OrdinalIgnoreCase) && !InSvgSubtree(node))
            wrapperClass = scriptElementClass;
        else if (node.Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment && characterDataClass != IntPtr.Zero)
            wrapperClass = characterDataClass;
        var wrapper = MakeWrapper(wrapperClass, node);
        MaybeUpgradeOnWrap(node);
        return wrapper;
    }

    /// <summary>Upgrades a freshly wrapped element when its tag was
    /// defined before the wrapper existed (parser, innerHTML and
    /// createElement paths all land here). Already-customized nodes
    /// and in-flight upgrades are skipped; a throwing constructor
    /// leaves the element uncustomized.</summary>
    private void MaybeUpgradeOnWrap(BrowserDocument.Node node)
    {
        if (disposed || node.Kind != BrowserNodeKind.Element || node.Name is null) return;
        if (customizedElements.ContainsKey(node.Id) || upgradingIds.Contains(node.Id)) return;
        // Template content is inert: its elements are not
        // upgraded while they sit in a contents fragment (no
        // constructor, no callbacks). WrapElement re-checks on
        // every wrap, so the upgrade lands on the first wrap
        // after the node is stamped into a tree.
        if (InTemplateContent(node)) return;
        if (customElementRegistry.TryGetValue(node.Name.ToLowerInvariant(), out var definition))
            UpgradeElement(node, definition);
    }

    private static Target? TargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (Target)GCHandle.FromIntPtr(priv).Target!;
    }

    // ---- class construction -------------------------------------------------

    private IntPtr AllocUtf8(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value + '\0');
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        allocations.Add(ptr);
        return ptr;
    }

    private readonly List<GetPropertyCallback> staticGetWrappers = new();
    private readonly List<SetPropertyCallback> staticSetWrappers = new();

    /// <summary>Wraps a static-value setter with the same
    /// custom-element prototype guard as WrapStaticGet (A3.3,
    /// completing the pair section 138's fix left half done: it
    /// wrapped getters only, and a custom SETTER under a table
    /// name -- a class-chain `set id` against the table's id
    /// setter -- was silently pre-empted by the table, verified
    /// by section 140's fixture before this fix). When the
    /// receiver is a customized element whose prototype chain
    /// defines the name, the setter declines (a false return
    /// makes JavaScriptCore continue the [[Set]] into the chain),
    /// and the chain's own accessor answers with the wrapper as
    /// receiver. Non-customized receivers never decline.</summary>
    private SetPropertyCallback WrapStaticSet(string name, SetPropertyCallback raw)
    {
        SetPropertyCallback wrapped = (ctx, obj, propertyName, value, out exception) =>
        {
            if (DeclinesToCustomPrototype(ctx, obj, name))
            {
                exception = IntPtr.Zero;
                return false;
            }
            return raw(ctx, obj, propertyName, value, out exception);
        };
        staticSetWrappers.Add(wrapped);
        return wrapped;
    }

    /// <summary>Wraps a static-value getter with the custom-element
    /// prototype guard. A wrapper's class table is consulted as the
    /// object's OWN property slot, ahead of its [[Prototype]] chain,
    /// so for a customized element a table entry shadows a member
    /// the element's class chain defines under the same name -- a
    /// class accessor named e.g. `value` read as the table's
    /// undefined instead of invoking the getter (section 138's
    /// multilevel fixture). In the platform order the class chain
    /// comes first: the platform members the table emulates live on
    /// the interface prototypes BELOW the custom chain. So when the
    /// receiver is a customized element whose current prototype
    /// chain defines the name, the getter declines (a null return
    /// makes JavaScriptCore continue the lookup into the chain --
    /// JSCallbackObject::getStaticValue), and the chain's own
    /// accessor or data property answers with the wrapper as
    /// receiver. Non-customized receivers never decline. Static
    /// FUNCTIONS cannot decline (the function table claims by
    /// name), so a custom method named like a platform method
    /// remains shadowed -- a recorded limitation of the
    /// single-class wrapper model.</summary>
    private GetPropertyCallback WrapStaticGet(string name, GetPropertyCallback raw)
    {
        GetPropertyCallback wrapped = (ctx, obj, propertyName, out exception) =>
        {
            if (DeclinesToCustomPrototype(ctx, obj, name))
            {
                exception = IntPtr.Zero;
                return IntPtr.Zero;
            }
            return raw(ctx, obj, propertyName, out exception);
        };
        staticGetWrappers.Add(wrapped);
        return wrapped;
    }

    private bool DeclinesToCustomPrototype(IntPtr ctx, IntPtr obj, string name)
    {
        // SafeTargetOf, not TargetOf: this guard runs for EVERY
        // class's value reads, including classes whose private data
        // is another target type (collections, class lists, ...),
        // where TargetOf's unchecked cast would throw inside the
        // JavaScriptCore callback.
        var target = SafeTargetOf(obj);
        if (target is null) return false;
        // "Customized" spans the construction window itself: the
        // prototype is established at the construction boundary,
        // before the constructor body runs, while the element is
        // only marked customized after the constructor returns --
        // so an in-flight upgrade (upgradingIds, which also covers
        // the lifecycle-callback phase) qualifies alongside the
        // completed state.
        if (!target.Bindings.customizedElements.ContainsKey(target.Node.Id)
            && !target.Bindings.upgradingIds.Contains(target.Node.Id)) return false;
        var proto = JSObjectGetPrototype(ctx, obj);
        if (proto == IntPtr.Zero) return false;
        var nameRef = JSStringCreateWithUTF8CString(name);
        try { return JSObjectHasProperty(ctx, proto, nameRef); }
        finally { JSStringRelease(nameRef); }
    }

    private IntPtr BuildStaticValues((string Name, GetPropertyCallback? Get, SetPropertyCallback? Set, uint Attributes)[] entries)
    {
        var size = Marshal.SizeOf<JSStaticValue>();
        var array = Marshal.AllocHGlobal(size * (entries.Length + 1));
        allocations.Add(array);
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = new JSStaticValue
            {
                name = AllocUtf8(entries[i].Name),
                getProperty = entries[i].Get is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(WrapStaticGet(entries[i].Name, entries[i].Get!)),
                setProperty = entries[i].Set is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(WrapStaticSet(entries[i].Name, entries[i].Set!)),
                attributes = entries[i].Attributes
            };
            Marshal.StructureToPtr(entry, array + i * size, false);
        }
        Marshal.StructureToPtr(new JSStaticValue(), array + entries.Length * size, false);
        return array;
    }

    private IntPtr BuildStaticFunctions((string Name, CallAsFunctionCallback Call, uint Attributes)[] entries)
    {
        var size = Marshal.SizeOf<JSStaticFunction>();
        var array = Marshal.AllocHGlobal(size * (entries.Length + 1));
        allocations.Add(array);
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = new JSStaticFunction
            {
                name = AllocUtf8(entries[i].Name),
                callAsFunction = Marshal.GetFunctionPointerForDelegate(entries[i].Call),
                attributes = entries[i].Attributes
            };
            Marshal.StructureToPtr(entry, array + i * size, false);
        }
        Marshal.StructureToPtr(new JSStaticFunction(), array + entries.Length * size, false);
        return array;
    }

    private IntPtr CreateClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions)
        => CreateClass(name, values, functions, IntPtr.Zero);

    /// <summary>Creates a wrapper class chained to a parent class
    /// (the A0 spike's candidate B): the child's instances get the
    /// child class's own prototype object, whose prototype is the
    /// parent class's prototype object — genuine inheritance with
    /// each class's static table preserved on its own prototype, no
    /// per-instance prototype surgery.</summary>
    private IntPtr CreateClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions, IntPtr parentClass)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(name),
            parentClass = parentClass,
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            // Exactly one class level owns private-data
            // finalization: the chain root (no parentClass).
            // JSC's destructor invokes the finalize callback of
            // EVERY class in the parentClass chain (JSObjectRef.h:
            // "called on the most derived class first, and the
            // least derived class last"), so registering it at
            // every level delivers it once per level for one
            // object -- the duplicate finalizes the native
            // lifetime investigation measured (7,086 in one
            // Checks run, all from the five classes chained to
            // NctEventTarget). The allocation record in
            // OnFinalize is the second line of defence.
            finalize = parentClass == IntPtr.Zero
                ? Marshal.GetFunctionPointerForDelegate(finalizeCallback)
                : IntPtr.Zero
        };
        return JSClassCreate(ref definition);
    }

    // Private-data handle lifetime (stage-4 correction, revised
    // by the native lifetime investigation, 2026-12-04): a
    // GCHandle slot value is recyclable the moment it is freed,
    // so a finalize that frees a handle it does not own can free
    // a DIFFERENT live object's handle (the section-135
    // cross-talk: a queueMicrotask call dispatched to
    // AbortSignal.abort through a recycled slot). Stage 4 keyed
    // exactly-once on the object ADDRESS (a tombstone set); the
    // investigation established the duplicates are legitimate
    // per-level invocations -- JSC's destructor calls every
    // parentClass level's finalize -- and that the tombstone
    // itself leaked: any later object allocated at a tombstoned
    // address had its (first, legitimate) finalize skipped, so
    // its handle was never freed (11,052 of 27,874 allocations
    // in one Checks run; the tombstone grew monotonically to
    // 16,569 entries and outstanding handles never returned to
    // baseline). The correction keys ownership on the
    // ALLOCATION: the JSObjectMake wrapper records each
    // private-data allocation (object -> handle value) in a
    // live record; OnFinalize retires an allocation only when
    // the record names exactly the private-data value this
    // object carries, removing the record as it frees, so a
    // duplicate or stale finalize can never free another
    // allocation's handle, and a new allocation at a reused
    // address owns its handle independently. CreateClass
    // additionally registers the finalize callback only on
    // chain roots, so the per-level duplicates no longer occur.
    private static readonly Dictionary<IntPtr, IntPtr> livePrivateData = new();
    private static readonly object privateDataGate = new();
    private static long privateDataAllocs, privateDataFrees, privateDataDuplicates;

    /// <summary>Diagnostics for the Checks stress section: the
    /// allocation-record counters and the live record count.
    /// A correct run retires every allocation exactly once:
    /// frees == allocs once all realms are disposed, duplicates
    /// == 0, live == 0.</summary>
    internal static (long Allocs, long Frees, long Duplicates, int Live) PrivateDataDiagnostics()
    {
        lock (privateDataGate) return (privateDataAllocs, privateDataFrees, privateDataDuplicates, livePrivateData.Count);
    }

    /// <summary>Dispatch-time validation: true only when the
    /// live allocation record names exactly this private-data
    /// value for this object -- checked BEFORE any dereference
    /// of the handle it points to.</summary>
    private static bool IsLivePrivateData(IntPtr obj, IntPtr priv)
    {
        lock (privateDataGate) return livePrivateData.TryGetValue(obj, out var owned) && owned == priv;
    }

    private static void OnFinalize(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return;
        lock (privateDataGate)
        {
            if (!livePrivateData.TryGetValue(obj, out var owned) || owned != priv)
            {
                // Not this allocation's retirement: a finalize
                // for an allocation already retired, a stale
                // finalize for a previous allocation at this
                // address, or an object with no recorded
                // allocation. Never free a handle this call
                // does not own.
                privateDataDuplicates++;
                if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"FINALIZE obj=0x{obj:X} priv=0x{priv:X} NOT-OWNED (duplicate or stale finalize; handle left alone)");
                return;
            }
            livePrivateData.Remove(obj);
            privateDataFrees++;
        }
        var handle = GCHandle.FromIntPtr(priv);
        if (MtTraceEnabled) BrowserDebugLog.Log("mttrace", $"FINALIZE obj=0x{obj:X} priv=0x{priv:X} allocated={handle.IsAllocated} target={(handle.IsAllocated ? handle.Target?.GetType().Name ?? "?" : "-")}");
        if (handle.IsAllocated) handle.Free();
    }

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
    /// (guide-400/home-feed diagnosis, 2026-12-05): text and
    /// comment wrappers take it instead of the shared element
    /// class, and InstallMigratedMembers splices its prototype
    /// onto CharacterData.prototype, where the registered data /
    /// length accessors live. The table is the shared element
    /// table (which no longer carries those names -- see
    /// ElementValues); the class exists because the splice
    /// target differs per class -- the DS1 script-class
    /// precedent, applied to the node-kind split the shared
    /// class could not express.</summary>
    private IntPtr CreateCharacterDataClass() =>
        CreateClass("NctCharacterData", ElementValues(), ElementFunctions(), eventTargetClass);

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] ElementValues() =>
    [
        ("tagName", getTagName, null, 2),
        ("namespaceURI", getNamespaceURI, null, 2),
        ("prefix", getPrefix, null, 2),
        ("localName", getLocalName, null, 2),
        ("contentDocument", getIframeRealm, null, 2),
        ("contentWindow", getIframeRealm, null, 2),
        ("id", getId, setId, 0),
        ("src", getSrc, setSrc, 0),
        ("href", getHref, setHref, 0),
        ("rel", getRel, setRel, 0),
        // A3.3: textContent, innerHTML, parentElement, children,
        // firstChild, lastChild, childNodes, parentNode,
        // nextSibling and previousSibling left this table -- they
        // are registered as real descriptors on the Node and
        // Element interface prototypes (InstallMigratedMembers),
        // and a name left in the table would shadow the chain.
        ("nodeType", getNodeType, null, 2),
        ("nodeName", getNodeName, null, 2),
        ("nodeValue", getNodeValue, setNodeValue, 0),
        // data and length left this table (guide-400/home-feed
        // diagnosis): they are CharacterData members, registered
        // on CharacterData.prototype by InstallMigratedMembers
        // and reached through the dedicated character-data class.
        // In the shared table they claimed the names for EVERY
        // node -- a class table is consulted as the wrapper's own
        // property slot, ahead of its chain, and its setter's
        // answer ends the [[Set]] -- so `element.data = x` on any
        // element whose class chain defines no data accessor was
        // silently swallowed by the CharacterData setter's kind
        // gate instead of creating the expando a browser creates.
        // That is kevlar's renderer-data idiom: ytd-browse's
        // two-column child never received its data, and the whole
        // renderer subtree under it never stamped.
        ("dataset", getDataset, null, 2),
        ("control", getLabelControl, null, 2),
        ("labels", getLabels, null, 2),
        ("classList", getClassList, null, 2),
        ("lang", getLang, setLang, 0),
        ("value", getValue, setValue, 0),
        ("checked", getChecked, setChecked, 0),
        ("selectionDirection", getSelectionDirection, null, 2),
        ("selectionStart", getSelectionStart, setSelectionStart, 0),
        ("selectionEnd", getSelectionEnd, setSelectionEnd, 0),
        ("validity", getValidity, null, 2),
        ("validationMessage", getValidationMessage, null, 2),
        ("selectedIndex", getSelectedIndex, setSelectedIndex, 0),
        ("max", getGaugeMax, setGaugeMax, 0),
        ("min", getGaugeMin, setGaugeMin, 0),
        ("low", getGaugeLow, setGaugeLow, 0),
        ("high", getGaugeHigh, setGaugeHigh, 0),
        ("optimum", getGaugeOptimum, setGaugeOptimum, 0),
        ("position", getGaugePosition, null, 0),
        ("open", getOpen, setOpen, 0),
        ("returnValue", getReturnValue, setReturnValue, 0),
        ("offsetWidth", getOffsetWidth, null, 2),
        ("offsetHeight", getOffsetHeight, null, 2),
        ("clientWidth", getClientWidth, null, 2),
        ("clientHeight", getClientHeight, null, 2),
        ("clientLeft", getClientLeft, null, 2),
        ("clientTop", getClientTop, null, 2),
        ("shadowRoot", getShadowRoot, null, 2),
        ("content", getTemplateContent, null, 2),
        ("name", getSlotName, setSlotName, 0),
        ("assignedSlot", getAssignedSlot, null, 2),
        ("ownerDocument", getOwnerDocument, null, 2),
        ("style", getStyle, null, 2)
    ];

    private (string, CallAsFunctionCallback, uint)[] ElementFunctions() =>
    [
        ("getContext", callCanvasGetContext, 0),
        ("assignedNodes", callSlotAssignedNodes, 0),
        ("assignedElements", callSlotAssignedElements, 0),
        ("toDataURL", callCanvasToDataUrl, 0),
        // A3.3: getAttribute, setAttribute, hasAttribute,
        // removeAttribute, appendChild, cloneNode, insertBefore,
        // removeChild, querySelector, querySelectorAll, prepend,
        // append and focus left this table -- registered on the
        // Node and Element interface prototypes instead.
        ("getAttributeNS", callGetAttributeNS, 0),
        ("setAttributeNS", callSetAttributeNS, 0),
        ("hasAttributeNS", callHasAttributeNS, 0),
        ("removeAttributeNS", callRemoveAttributeNS, 0),
        ("getAttributeNode", callGetAttributeNode, 0),
        ("getAttributeNodeNS", callGetAttributeNodeNS, 0),
        ("setAttributeNode", callSetAttributeNode, 0),
        ("setAttributeNodeNS", callSetAttributeNodeNS, 0),
        ("getBBox", callGetBBox, 0),
        ("remove", callRemove, 0),
        ("getElementsByTagName", callGetElementsByTagName, 0),
        ("getElementsByClassName", callGetElementsByClassName, 0),
        ("getBoundingClientRect", callGetBoundingClientRect, 0),
        ("attachShadow", callAttachShadow, 0),
        ("getClientRects", callGetClientRects, 0),
        ("getAnimations", callGetAnimations, 0),
        ("substringData", callSubstringData, 0),
        ("appendData", callAppendData, 0),
        ("insertData", callInsertData, 0),
        ("deleteData", callDeleteData, 0),
        ("replaceData", callReplaceData, 0),
        ("splitText", callSplitText, 0),
        ("insertAdjacentHTML", callInsertAdjacentHTML, 0),
        ("click", callClickElement, 0),
        ("checkValidity", callCheckValidity, 0),
        ("reportValidity", callReportValidity, 0),
        ("setCustomValidity", callSetCustomValidity, 0),
        ("requestSubmit", callRequestSubmit, 0),
        ("show", callDialogShow, 0),
        ("showModal", callDialogShowModal, 0),
        ("close", callDialogClose, 0),
        ("setSelectionRange", callSetSelectionRange, 0),
        ("submit", callSubmitFormElement, 0),
        ("select", callSelect, 0)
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

    /// <summary>iframe.contentDocument / contentWindow in the
    /// pilot: the child document renders (the host loads, styles,
    /// lays out and paints it), but its realm is not exposed —
    /// every engine owns a separate JavaScript context group, so
    /// no live object can cross into the parent's realm. Both
    /// properties read as null on an iframe, undefined elsewhere.</summary>
    private static IntPtr GetIframeRealm(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is not null && string.Equals(target.Node.Name, "iframe", StringComparison.OrdinalIgnoreCase)
            ? JSValueMakeNull(ctx) : JSValueMakeUndefined(ctx);
    }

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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "id", ToManagedString(ctx, value)));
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
        if (target.Bindings.navigation?.CurrentUrl is { } baseUrl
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "src", ToManagedString(ctx, value)));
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

    private static IntPtr GetHref(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsHrefElement(target.Node)) return JSValueMakeUndefined(ctx);
        var attribute = target.Node.GetAttribute("href");
        if (attribute is null) return MakeString(ctx, "");
        if (target.Bindings.navigation?.CurrentUrl is { } baseUrl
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "href", ToManagedString(ctx, value)));
    }

    private static bool IsRelElement(BrowserDocument.Node node) =>
        node.Name is "link" or "a" or "area";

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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "rel", ToManagedString(ctx, value)));
    }

    // ---- form controls: value / focus / activation through the bridge ----

    private static bool IsFormControl(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name &&
        (name.Equals("input", StringComparison.OrdinalIgnoreCase) || name.Equals("button", StringComparison.OrdinalIgnoreCase)
         || name.Equals("textarea", StringComparison.OrdinalIgnoreCase) || name.Equals("select", StringComparison.OrdinalIgnoreCase));

    private static bool IsGauge(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name
        && (name.Equals("progress", StringComparison.OrdinalIgnoreCase) || name.Equals("meter", StringComparison.OrdinalIgnoreCase));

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
        if (!IsFormControl(target.Node)) return JSValueMakeUndefined(ctx);
        // The host's control state is the live value; without a bridge
        // (bare bindings), the value attribute is all there is.
        var value = target.Bindings.controls?.GetControlValue(target.Node.Id) ?? target.Node.GetAttribute("value") ?? "";
        return MakeString(ctx, value);
    }

    private static bool SetValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        if (IsGauge(target.Node))
        {
            double number = JSValueToNumber(ctx, value, out _);
            return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "value",
                number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        if (!IsFormControl(target.Node)) return false;
        var text = ToManagedString(ctx, value);
        if (target.Bindings.controls is { } bridge) bridge.SetControlValue(target.Node.Id, text);
        else target.Bindings.document.SetAttribute(target.Node, "value", text);
        return true;
    }

    // ---- gauge elements (progress / meter): numeric IDL attributes
    // reflecting the content attributes through GaugeValues ----

    private static IntPtr GetGaugeNumber(IntPtr ctx, IntPtr obj, string attribute, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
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
        if (target is null || !IsGauge(target.Node)) return false;
        bool progress = target.Node.Name.Equals("progress", StringComparison.OrdinalIgnoreCase);
        if (progress && attribute != "max") return false;
        double number = JSValueToNumber(ctx, value, out _);
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, attribute,
            number.ToString(System.Globalization.CultureInfo.InvariantCulture)));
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

    private static IntPtr GetChecked(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormControl(target.Node)) return JSValueMakeUndefined(ctx);
        // The host's control state is the live checked state; without a
        // bridge, the checked attribute is all there is.
        var value = target.Bindings.controls?.GetControlChecked(target.Node.Id) ?? target.Node.GetAttribute("checked") is not null;
        return JSValueMakeBoolean(ctx, value);
    }

    // ---- text selection facets ----

    private static IntPtr GetSelectionDirection(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormControl(target.Node)) return MakeString(ctx, "none");
        if (target.Bindings.controls?.GetSelection(target.Node.Id) is not { } selection) return MakeString(ctx, "none");
        string direction = selection.Anchor == selection.Caret ? "none" : selection.Caret > selection.Anchor ? "forward" : "backward";
        return MakeString(ctx, direction);
    }

    private static IntPtr GetSelectionStart(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls?.GetSelection(target.Node.Id) is { } selection)
            return JSValueMakeNumber(ctx, Math.Min(selection.Anchor, selection.Caret));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetSelectionEnd(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls?.GetSelection(target.Node.Id) is { } selection)
            return JSValueMakeNumber(ctx, Math.Max(selection.Anchor, selection.Caret));
        return JSValueMakeUndefined(ctx);
    }

    private static bool SetSelectionStart(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls is { } bridge && bridge.GetSelection(target.Node.Id) is { } selection)
        {
            int start = (int)JSValueToNumber(ctx, value, out _);
            int end = Math.Max(selection.Anchor, selection.Caret);
            bridge.SetSelection(target.Node.Id, start, Math.Max(start, end));
            return true;
        }
        return false;
    }

    private static bool SetSelectionEnd(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target?.Bindings.controls is { } bridge && bridge.GetSelection(target.Node.Id) is { } selection)
        {
            int end = (int)JSValueToNumber(ctx, value, out _);
            int start = Math.Min(selection.Anchor, selection.Caret);
            bridge.SetSelection(target.Node.Id, Math.Min(start, end), end);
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
            if (count >= 3 && ToManagedString(ctx, args[2]) == "backward") bridge.SetSelection(target.Node.Id, end, start);
            else bridge.SetSelection(target.Node.Id, start, end);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSubmitFormElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint argumentCount, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && string.Equals(target.Node.Name, "form", StringComparison.OrdinalIgnoreCase))
            target.Bindings.controls?.SubmitForm(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSelect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target?.Bindings.controls is { } bridge && bridge.GetSelection(target.Node.Id) is not null)
            bridge.SetSelection(target.Node.Id, 0, int.MaxValue);
        return JSValueMakeUndefined(ctx);
    }

    // ---- constraint validation facets ----

    private static bool IsValidityTarget(BrowserDocument.Node node) =>
        IsFormControl(node) || (node.Kind == BrowserNodeKind.Element && node.Name.Equals("form", StringComparison.OrdinalIgnoreCase));

    private static IntPtr GetValidity(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormControl(target.Node)) return JSValueMakeUndefined(ctx);
        if (target.Bindings.controls?.GetValidity(target.Node.Id) is not { } validity) return JSValueMakeUndefined(ctx);
        var result = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        void SetFlag(string flagName, bool flagValue)
        {
            var jsName = JSStringCreateWithUTF8CString(flagName);
            JSObjectSetProperty(ctx, result, jsName, JSValueMakeBoolean(ctx, flagValue), 0, out _);
            JSStringRelease(jsName);
        }
        SetFlag("valueMissing", validity.ValueMissing);
        SetFlag("typeMismatch", validity.TypeMismatch);
        SetFlag("patternMismatch", validity.PatternMismatch);
        SetFlag("tooLong", validity.TooLong);
        SetFlag("tooShort", validity.TooShort);
        SetFlag("rangeUnderflow", validity.RangeUnderflow);
        SetFlag("rangeOverflow", validity.RangeOverflow);
        SetFlag("stepMismatch", validity.StepMismatch);
        SetFlag("customError", validity.CustomError);
        SetFlag("valid", validity.Valid);
        return result;
    }

    private static IntPtr GetValidationMessage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFormControl(target.Node)) return MakeString(ctx, "");
        return MakeString(ctx, target.Bindings.controls?.GetValidationMessage(target.Node.Id) ?? "");
    }

    private static IntPtr CallCheckValidity(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsValidityTarget(target.Node)) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, target.Bindings.controls?.CheckValidity(target.Node.Id) ?? true);
    }

    private static IntPtr CallReportValidity(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsValidityTarget(target.Node)) return JSValueMakeBoolean(ctx, true);
        return JSValueMakeBoolean(ctx, target.Bindings.controls?.ReportValidity(target.Node.Id) ?? true);
    }

    private static IntPtr CallSetCustomValidity(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsFormControl(target.Node) && target.Bindings.controls is { } bridge && count >= 1)
        {
            var args = new IntPtr[1];
            Marshal.Copy(arguments, args, 0, 1);
            bridge.SetCustomValidity(target.Node.Id, ToManagedString(ctx, args[0]) ?? "");
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRequestSubmit(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && target.Node.Kind == BrowserNodeKind.Element && target.Node.Name.Equals("form", StringComparison.OrdinalIgnoreCase))
            target.Bindings.controls?.RequestSubmit(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    // ---- details and dialog: the open attribute as an IDL
    // property, and the dialog's show/showModal/close ----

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
            if (on) target.Bindings.document.SetAttribute(target.Node, "open", "");
            else target.Bindings.document.RemoveAttribute(target.Node, "open");
        });
    }

    private static IntPtr GetReturnValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsDialog(target.Node)) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Bindings.dialogReturnValues.TryGetValue(target.Node.Id, out var value) ? value : "");
    }

    private static bool SetReturnValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsDialog(target.Node)) return false;
        var text = ToManagedString(ctx, value);
        return Guard(ctx, ref exception, () => target.Bindings.dialogReturnValues[target.Node.Id] = text);
    }

    private static IntPtr CallDialogShow(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsDialog(target.Node) && target.Node.GetAttribute("open") is null)
            target.Bindings.document.SetAttribute(target.Node, "open", "");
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
            target.Bindings.document.SetAttribute(target.Node, "open", "");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallDialogClose(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsDialog(target.Node) && target.Node.GetAttribute("open") is not null)
        {
            if (count >= 1) target.Bindings.dialogReturnValues[target.Node.Id] = ToManagedString(ctx, ReadArg(arguments, 0));
            target.Bindings.document.RemoveAttribute(target.Node, "open");
            target.Bindings.DispatchEvent(target.Node, "close");
        }
        return JSValueMakeUndefined(ctx);
    }

    // ---- getSelection: a deliberately small, read-mostly surface
    // over the host's page selection. anchor/focus ends, collapse
    // state, rangeCount (0 or 1), type, toString() and
    // removeAllRanges(). There are no Range objects: getRangeAt,
    // addRange, collapse and setBaseAndExtent do not exist here,
    // and no Selection API conformance is claimed (see the
    // architecture doc's selection notes). ----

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
        if (target is null || !IsFormControl(target.Node)) return false;
        var on = JSValueToBoolean(ctx, value);
        if (target.Bindings.controls is { } bridge) bridge.SetControlChecked(target.Node.Id, on);
        else if (on) target.Bindings.document.SetAttribute(target.Node, "checked", "");
        else target.Bindings.document.RemoveAttribute(target.Node, "checked");
        return true;
    }

    private static bool IsSelect(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("select", StringComparison.OrdinalIgnoreCase);

    private static List<BrowserDocument.Node> OptionElements(DomBindings bindings, BrowserDocument.Node select)
    {
        var options = new List<BrowserDocument.Node>();
        foreach (var node in bindings.document.Descendants(select))
            if (node.Kind == BrowserNodeKind.Element && node.Name is { } name && name.Equals("option", StringComparison.OrdinalIgnoreCase))
                options.Add(node);
        return options;
    }

    private static IntPtr GetSelectedIndex(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsSelect(target.Node)) return JSValueMakeUndefined(ctx);
        if (target.Bindings.controls?.GetControlSelectedIndex(target.Node.Id) is { } live) return JSValueMakeNumber(ctx, live);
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
        if (target.Bindings.controls is { } bridge) bridge.SetControlSelectedIndex(target.Node.Id, index);
        else
        {
            var options = OptionElements(target.Bindings, target.Node);
            for (int i = 0; i < options.Count; i++)
            {
                if (i == index) target.Bindings.document.SetAttribute(options[i], "selected", "");
                else target.Bindings.document.RemoveAttribute(options[i], "selected");
            }
        }
        return true;
    }

    private static IntPtr GetOffsetWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var size = target?.Bindings.layout?.GetOffsetSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Width) : 0);
    }

    private static IntPtr GetOffsetHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var size = target?.Bindings.layout?.GetOffsetSize(target.Node.Id);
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
        var size = target?.Bindings.layout?.GetClientSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Width) : 0);
    }

    private static IntPtr GetClientHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var size = target?.Bindings.layout?.GetClientSize(target.Node.Id);
        return JSValueMakeNumber(ctx, size is { } s ? Math.Round(s.Height) : 0);
    }

    private static IntPtr GetClientLeft(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var offset = target?.Bindings.layout?.GetClientOffset(target.Node.Id);
        return JSValueMakeNumber(ctx, offset is { } o ? Math.Round(o.X) : 0);
    }

    private static IntPtr GetClientTop(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var offset = target?.Bindings.layout?.GetClientOffset(target.Node.Id);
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
        return obj;
    }

    private static IntPtr GetStyle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is null ? JSValueMakeUndefined(ctx) : target.Bindings.MakeStyleWrapper(target.Node);
    }

    private static bool StyleHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName) => TargetOf(obj) is not null;

    private static IntPtr StyleGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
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
        var target = TargetOf(obj);
        if (target is null) return false;
        var name = FromName(propertyName);
        // Method names and structural members are not declarations:
        // declining keeps an assignment from writing a bogus
        // "set-property" declaration into the style attribute.
        if (name is "setProperty" or "getPropertyValue" or "getPropertyPriority" or "removeProperty" or "item" or "length" or "parentRule") return false;
        var text = ToManagedString(ctx, value);
        if (name == "cssText")
        {
            target.Bindings.document.SetAttribute(target.Node, "style", text);
            return true;
        }
        var declarations = ParseDeclarations(target.Node.GetAttribute("style"));
        var kebab = CamelToKebab(name);
        declarations.RemoveAll(d => d.Name == kebab);
        if (text.Length > 0) declarations.Add((kebab, text));
        target.Bindings.document.SetAttribute(target.Node, "style",
            string.Join("; ", declarations.Select(d => $"{d.Name}: {d.Value}")));
        return true;
    }

    // ---- CSSStyleDeclaration methods (host-backed) ----------------------
    // One realm-level JS shim per method (the GetComputedGetPropertyValueFn
    // pattern): the shim forwards `this` to a __nct* host function, which
    // resolves the wrapper's Target. Function identity is stable across
    // accesses and shared by every style wrapper in the realm.

    private readonly Dictionary<string, IntPtr> styleMethodFns = new();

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
        => target.Bindings.document.SetAttribute(target.Node, "style",
            string.Join("; ", declarations.Select(d => $"{d.Name}: {d.Value}")));

    private static string StripImportant(string value)
        => value.EndsWith("!important", StringComparison.OrdinalIgnoreCase)
            ? value[..^"!important".Length].TrimEnd() : value;

    private IntPtr CallStyleSetProperty(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 3) return JSValueMakeUndefined(ctx);
        var target = TargetOf(args[0]);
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
        var target = TargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var (declarations, index) = StyleDeclarationOf(target, ToManagedString(ctx, args[1]));
        return MakeString(ctx, index >= 0 ? StripImportant(declarations[index].Value) : "");
    }

    private IntPtr CallStyleGetPropertyPriority(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = TargetOf(args[0]);
        if (target is null) return MakeString(ctx, "");
        var (declarations, index) = StyleDeclarationOf(target, ToManagedString(ctx, args[1]));
        return MakeString(ctx, index >= 0 && declarations[index].Value.EndsWith("!important", StringComparison.OrdinalIgnoreCase) ? "important" : "");
    }

    private IntPtr CallStyleRemoveProperty(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return MakeString(ctx, "");
        var target = TargetOf(args[0]);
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
        var target = TargetOf(args[0]);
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
    //
    // getComputedStyle() reads the animated computed value (cascade plus
    // the animation/transition overlay) through the animation bridge;
    // without a bridge every property reads "". getAnimations() on
    // elements and the document lists the page animation state's live
    // records (transitions first, then CSS animations) as Animation
    // wrappers with the Web Animations play state, currentTime (live),
    // pause()/play()/cancel() and a settable currentTime. Wrappers are
    // fresh per call — identity is a documented gap; control flows
    // through the bridge's record ids, so pause/play/cancel still land.

    private IntPtr computedStyleClass;
    private IntPtr animationClass;

    private static readonly CallAsFunctionCallback callGetAnimations = CallGetAnimations;
    private static readonly CallAsFunctionCallback callDocumentGetAnimations = CallDocumentGetAnimations;
    private static readonly CallAsFunctionCallback callAnimationPause = CallAnimationPause;
    private static readonly CallAsFunctionCallback callAnimationPlay = CallAnimationPlay;
    private static readonly CallAsFunctionCallback callAnimationCancel = CallAnimationCancel;
    private static readonly HasPropertyCallback computedStyleHasProperty = ComputedStyleHasProperty;
    private static readonly GetPropertyCallback computedStyleGetProperty = ComputedStyleGetProperty;
    private static readonly SetPropertyCallback computedStyleSetProperty = ComputedStyleSetProperty;
    private static readonly GetPropertyCallback getAnimationPlayState = GetAnimationPlayState;
    private static readonly GetPropertyCallback getAnimationCurrentTime = GetAnimationCurrentTime;
    private static readonly SetPropertyCallback setAnimationCurrentTime = SetAnimationCurrentTime;
    private static readonly GetPropertyCallback getAnimationStartTime = GetAnimationStartTime;
    private static readonly GetPropertyCallback getAnimationName = GetAnimationName;
    private static readonly GetPropertyCallback getTransitionProperty = GetTransitionProperty;
    private static readonly GetPropertyCallback getAnimationId = GetAnimationId;

    private sealed record AnimationTarget(DomBindings Bindings, string AnimationId);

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

    private static bool ComputedStyleHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName) => TargetOf(obj) is not null;

    private static IntPtr ComputedStyleGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeUndefined(ctx);
        var name = FromName(propertyName);
        if (name == "getPropertyValue") return target.Bindings.GetComputedGetPropertyValueFn();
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
        return TargetOf(obj) is not null;
    }

    private IntPtr computedGetPropertyValueJsFn;

    private IntPtr GetComputedGetPropertyValueFn()
    {
        if (computedGetPropertyValueJsFn == IntPtr.Zero)
        {
            computedGetPropertyValueJsFn = EvaluateFunction("(function (name) { return __nctComputedGetPropertyValue(this, name); })");
            if (computedGetPropertyValueJsFn != IntPtr.Zero) JSValueProtect(context, computedGetPropertyValueJsFn);
        }
        return computedGetPropertyValueJsFn;
    }

    private readonly Dictionary<string, IntPtr> computedStyleStubFns = new();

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
        var target = TargetOf(args[0]);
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
        if (target is not null && IsFormControl(target.Node)) target.Bindings.controls?.FocusControl(target.Node.Id);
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
        if (target is not null && target.Bindings.controls?.FocusedControlId == target.Node.Id)
            target.Bindings.controls?.BlurControl(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallClickElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null) target.Bindings.DispatchEvent(target.Node, "click");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetActiveElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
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
        if (target.Bindings.document.TemplateContentOf(node) is { } textContentOfTemplate) node = textContentOfTemplate;
        var builder = new StringBuilder();
        foreach (var descendant in target.Bindings.document.Descendants(node))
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
            var document = target.Bindings.document;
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
        if (target.Bindings.document.TemplateContentOf(node) is { } innerOfTemplate) node = innerOfTemplate;
        foreach (var child in node.Children) SerializeNode(target.Bindings.document, builder, child);
        return MakeString(ctx, builder.ToString());
    }

    // ---- CharacterData surface ------------------------------------------------
    // The implementations behind the registered CharacterData
    // accessors (InstallMigratedMembers group 8): the brand
    // already gates the receiver to text/comment targets, and
    // these gate again on node kind for the table-era callers
    // that remain (the CharacterData methods below are still
    // table-served). Tom's Hardware's scripts referenced the
    // CharacterData global itself and died.

    private static bool IsCharacterData(BrowserDocument.Node node) =>
        node.Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment;

    private static IntPtr GetNodeName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return MakeString(ctx, "");
        if (target.Bindings.document.HostOf(target.Node) is not null) return MakeString(ctx, "#shadow-root");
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetText(target.Node, JSValueIsNull(ctx, value) ? "" : ToManagedString(ctx, value)));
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetText(target.Node, ToManagedString(ctx, value)));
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
        Guard(ctx, ref exception, () => target.Bindings.document.SetText(target.Node, target.Node.Text + extra));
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
        Guard(ctx, ref exception, () => target.Bindings.document.SetText(target.Node, text.Insert(offset, extra)));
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
        Guard(ctx, ref exception, () => target.Bindings.document.SetText(target.Node, text.Remove(offset, (int)Math.Min(length, text.Length - offset))));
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
        Guard(ctx, ref exception, () => target.Bindings.document.SetText(target.Node,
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
            var document = target.Bindings.document;
            created = document.CreateText(text[offset..]);
            document.SetText(node, text[..offset]);
            if (node.Parent is { } parent) document.Insert(parent, created, IndexOfChild(parent, node) + 1);
        });
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(created);
    }

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
        { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr" };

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
            var document = target.Bindings.document;
            var node = target.Node;
            // A template's innerHTML is its contents' innerHTML:
            // clear and fill the contents fragment, parsing in
            // the template element's context.
            var fill = document.TemplateContentOf(node) ?? node;
            foreach (var child in fill.Children) document.Remove(fill, child);
            var html = ToManagedString(ctx, value);
            if (html.Length > 0)
            {
                var inserted = InsertFragment(document, fill, 0, node, html, "innerHTML");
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
        var bbox = target?.Bindings.layout?.GetSvgBBox(target.Node.Id);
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
            Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, name, value));
            if (exception == IntPtr.Zero && oldValue != value) target.Bindings.FireAttributeChanged(target.Node, name, oldValue, value);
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
            var removed = false;
            Guard(ctx, ref exception, () => removed = target.Bindings.document.RemoveAttribute(target.Node, name));
            if (exception == IntPtr.Zero && removed) target.Bindings.FireAttributeChanged(target.Node, name, oldValue, null);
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
        if (present && force != true)
        {
            var removed = false;
            Guard(ctx, ref exception, () => removed = target.Bindings.document.RemoveAttribute(target.Node, name));
            if (exception == IntPtr.Zero && removed) { target.Bindings.FireAttributeChanged(target.Node, name, oldValue, null); present = false; }
        }
        else if (!present && force != false)
        {
            Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, name, ""));
            if (exception == IntPtr.Zero) { target.Bindings.FireAttributeChanged(target.Node, name, null, ""); present = true; }
        }
        return JSValueMakeBoolean(ctx, present);
    }

    /// <summary>Inserts a node into a parent at an optional index,
    /// splicing a document fragment's children in its place (the
    /// fragment is left empty), as the DOM insertion algorithm
    /// requires. Fragments are facade elements named
    /// #document-fragment whose ids the bindings track.</summary>
    private static void InsertChild(BrowserDocument document, BrowserDocument.Node parent, BrowserDocument.Node child, int? index, DomBindings bindings)
    {
        // Inserting into a template element inserts into its
        // contents (the DOM's template insertion behaviour);
        // the contents are not the element's children.
        if (document.TemplateContentOf(parent) is { } content) parent = content;
        var parentKey = bindings.DocumentKeyOf(parent);
        if (bindings.fragmentIds.Contains(child.Id))
        {
            int at = index ?? parent.Children.Count;
            foreach (var grand in child.Children.ToArray())
            {
                document.Insert(parent, grand, at < parent.Children.Count ? at : null);
                bindings.SetSubtreeDocumentKey(grand, parentKey);
                at++;
            }
            return;
        }
        if (index is { } i && i < parent.Children.Count) document.Insert(parent, child, i);
        else document.Insert(parent, child);
        // Adoption on insertion: the inserted subtree takes the
        // parent's document (key "" is the page document).
        bindings.SetSubtreeDocumentKey(child, parentKey);
    }

    private static IntPtr CallAppendChild(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var childObject = ReadArg(arguments, 0);
        var child = TargetOf(childObject);
        if (child is null) return JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () => InsertChild(target.Bindings.document, target.Node, child.Node, null, target.Bindings));
        return childObject;
    }

    private static IntPtr CallInsertBefore(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var childObject = ReadArg(arguments, 0);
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
                index = at;
            }
            InsertChild(target.Bindings.document, target.Node, child.Node, index, target.Bindings);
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
            if (child.Node.Parent?.Id != target.Node.Id) throw new InvalidOperationException("removeChild: the node is not a child of this node.");
            target.Bindings.document.Remove(target.Node, child.Node);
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
        var newChild = TargetOf(newObject);
        var oldChild = TargetOf(oldObject);
        if (newChild is null || oldChild is null) return JSValueMakeNull(ctx);
        Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.document;
            var parent = target.Node;
            if (oldChild.Node.Parent?.Id != parent.Id) throw new InvalidOperationException("replaceChild: the node to be replaced is not a child of this node.");
            if (newChild.Node.Id == oldChild.Node.Id) return;
            var siblings = parent.Children;
            int oldAt = IndexOfChild(parent, oldChild.Node);
            BrowserDocument.Node? reference = oldAt + 1 < siblings.Count ? siblings[oldAt + 1] : null;
            if (reference is not null && reference.Id == newChild.Node.Id)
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
        for (var current = other.Node; current is not null; current = current.Parent)
            if (current.Id == target.Node.Id) return JSValueMakeBoolean(ctx, true);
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
            fragment = target.Bindings.document.CreateElement("#document-fragment");
            target.Bindings.fragmentIds.Add(fragment.Id);
        });
        return fragment is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(fragment);
    }

    private static IntPtr CallRemove(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target?.Node.Parent is { } parent)
            Guard(ctx, ref exception, () => target.Bindings.document.Remove(parent, target.Node));
        return JSValueMakeUndefined(ctx);
    }

    private static BrowserDocument.Node CloneNodeTree(BrowserDocument document, BrowserDocument.Node node, bool deep)
    {
        var clone = node.Kind switch
        {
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
            clone = CloneNodeTree(target.Bindings.document, target.Node, deep);
            target.Bindings.CarryScriptStateToClone(target.Node, clone);
            if (target.Bindings.fragmentIds.Contains(target.Node.Id)) target.Bindings.fragmentIds.Add(clone.Id);
        });
        return clone is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(clone);
    }

    // ---- tranche 2: DOMImplementation + detached documents -----------
    // document.implementation is a stable per-document object;
    // createHTMLDocument builds an independent detached document
    // whose nodes live in the SAME facade store as the page (node
    // ids are unique store-wide and wrappers are shared), with
    // ownership tracked JS-side: nodeDocumentKeys maps a node id to
    // its detached document's key (absence = the page document) and
    // detachedRoots maps each detached root element id to its
    // state. ownerDocument resolves through DocumentKeyOf, which
    // walks the parent chain (insertion adopts by structure), the
    // detached roots and the explicit map. Deviations from a
    // multi-document engine, recorded honestly: a detached
    // document's nodes are facade nodes of the page store, so
    // cross-document identity is at the JS-object level - importNode
    // clones facade nodes rather than re-parenting foreign ones,
    // and template contents owned by a template in any document
    // resolve their ownerDocument through their host.

    private sealed class ImplementationState(DomBindings bindings, string? ownerKey)
    {
        public readonly DomBindings Bindings = bindings;
        public readonly string? OwnerKey = ownerKey;
    }

    private sealed class DetachedDocumentState(DomBindings bindings, string key, BrowserDocument.Node html, BrowserDocument.Node head, BrowserDocument.Node body)
    {
        public readonly DomBindings Bindings = bindings;
        public readonly string Key = key;
        public readonly BrowserDocument.Node Html = html;
        public readonly BrowserDocument.Node Head = head;
        public readonly BrowserDocument.Node Body = body;
        public IntPtr Object;
        public IntPtr ImplementationObject;
    }

    private static Target? SafeTargetOf(IntPtr obj)
    {
        try { return TargetOf(obj); } catch (InvalidCastException) { return null; }
    }

    private static ImplementationState? ImplementationStateOf(IntPtr obj)
    {
        try { var priv = JSObjectGetPrivate(obj); return priv == IntPtr.Zero ? null : (ImplementationState)GCHandle.FromIntPtr(priv).Target!; }
        catch (InvalidCastException) { return null; }
    }

    private static DetachedDocumentState? DetachedStateOf(IntPtr obj)
    {
        try { var priv = JSObjectGetPrivate(obj); return priv == IntPtr.Zero ? null : (DetachedDocumentState)GCHandle.FromIntPtr(priv).Target!; }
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
    /// page document, else the detached document's key.</summary>
    internal string DocumentKeyOf(BrowserDocument.Node node)
    {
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
    /// document's object, or the page document's wrapper.</summary>
    internal IntPtr DocumentObjectFor(BrowserDocument.Node node)
    {
        var key = DocumentKeyOf(node);
        if (key.Length > 0 && detachedDocuments.TryGetValue(key, out var state)) return state.Object;
        return WrapNode(document.DocumentNode);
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
        if (target.Bindings.document.TemplateContentOf(target.Node) is { } content)
        {
            // Registering the contents id makes the wrapper a
            // DocumentFragment: nodeType 11 and fragment insertion
            // semantics, so appendChild(content) stamps its
            // children and leaves it empty.
            target.Bindings.fragmentIds.Add(content.Id);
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "name", ToManagedString(ctx, value)));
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
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        if (bindings.documentTypePrototype != IntPtr.Zero) JSObjectSetPrototype(ctx, obj, bindings.documentTypePrototype);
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

    private IntPtr ImportNodeCore(IntPtr ctx, IntPtr nodeObject, bool deep, string adopterKey, ref IntPtr exception)
    {
        var source = SafeTargetOf(nodeObject);
        if (source is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? clone = null;
        Guard(ctx, ref exception, () =>
        {
            clone = CloneNodeTree(document, source.Node, deep);
            CarryScriptStateToClone(source.Node, clone);
            if (fragmentIds.Contains(source.Node.Id) || document.TemplateHostOf(source.Node) is not null)
                fragmentIds.Add(clone.Id);
            SetSubtreeDocumentKey(clone, adopterKey);
        });
        return clone is null ? JSValueMakeNull(ctx) : WrapNode(clone);
    }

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

    private static IntPtr CallImportNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var deep = count >= 2 && JSValueToBoolean(ctx, ReadArg(arguments, 1));
        return target.Bindings.ImportNodeCore(ctx, ReadArg(arguments, 0), deep, "", ref exception);
    }

    private static IntPtr CallAdoptNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        return target.Bindings.AdoptNodeCore(ctx, ReadArg(arguments, 0), "", ref exception);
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
        ("readyState", getDetachedReadyState, null, 2)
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
        ("getElementById", callDetachedGetElementById, 0)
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
            node = state.Bindings.document.CreateElement(ToManagedString(ctx, ReadArg(arguments, 1)), ns.Length == 0 ? null : ns);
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "lang", ToManagedString(ctx, value)));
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
            var document = target.Bindings.document;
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
            var document = target.Bindings.document;
            for (int i = 0; i < (int)count; i++)
            {
                var arg = ReadArg(arguments, i);
                var child = TargetOf(arg)?.Node ?? document.CreateText(ToManagedString(ctx, arg));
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
            var document = target.Bindings.document;
            int at = 0;
            for (int i = 0; i < (int)count; i++)
            {
                var arg = ReadArg(arguments, i);
                var child = TargetOf(arg)?.Node ?? document.CreateText(ToManagedString(ctx, arg));
                int inserted = target.Bindings.fragmentIds.Contains(child.Id) ? child.Children.Count : 1;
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
            var document = target.Bindings.document;
            var parent = target.Node;
            if (document.TemplateContentOf(parent) is { } content) parent = content;
            foreach (var child in parent.Children.ToArray()) document.Remove(parent, child);
            for (int i = 0; i < (int)count; i++)
            {
                var arg = ReadArg(arguments, i);
                var child = TargetOf(arg)?.Node ?? document.CreateText(ToManagedString(ctx, arg));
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
        ("URL", getDocumentURL, null, 2),
        ("location", getDocumentLocation, setDocumentLocation, 0),
        ("documentElement", getDocumentElement, null, 2),
        ("body", getBody, null, 2),
        ("head", getHead, null, 2),
        // A3.3: activeElement left this table -- registered on
        // Document.prototype (InstallMigratedMembers).
        ("scripts", getDocumentScripts, null, 2),
        ("readyState", getDocumentReadyState, null, 2),
        ("visibilityState", getDocumentVisibilityState, null, 2),
        ("cookie", getDocumentCookie, setDocumentCookie, 0),
        ("implementation", getImplementation, null, 2),
        ("ownerDocument", getDocumentOwnerDocument, null, 2)
    ];

    private (string, CallAsFunctionCallback, uint)[] DocumentFunctions() =>
    [
        // A3.3: getElementById, querySelector, querySelectorAll
        // and importNode left this table -- registered on
        // Document.prototype (InstallMigratedMembers). Creation
        // stays table-served in this tranche (the inventory's
        // Document saves name no creation member).
        ("createElement", callCreateElement, 0),
        ("createDocumentFragment", callCreateDocumentFragment, 0),
        ("createElementNS", callCreateElementNS, 0),
        ("createAttribute", callCreateAttribute, 0),
        ("createAttributeNS", callCreateAttributeNS, 0),
        ("createTextNode", callCreateTextNode, 0),
        ("getElementsByTagName", callGetElementsByTagName, 0),
        ("getElementsByClassName", callGetElementsByClassName, 0),
        ("getSelection", callDocumentGetSelection, 0),
        ("getAnimations", callDocumentGetAnimations, 0),
        ("adoptNode", callAdoptNode, 0),
        ("hasFocus", callDocumentHasFocus, 0)
    ];

    private static IntPtr GetDocumentElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var root = target.Bindings.document.DocumentNode.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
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

    /// <summary>The document's ready state, driven by the view's
    /// lifecycle: "loading" from bindings construction (the state
    /// page scripts observe while they run), "interactive" when
    /// the view reaches its DOMContentLoaded step, "complete" at
    /// its load step (BrowserPageView sets both through the
    /// engine, in dispatch order). A detached document is complete
    /// at creation and reports so through its own table.</summary>
    internal string DocumentReadyState { get; private set; } = "loading";

    internal void SetDocumentReadyState(string state) => DocumentReadyState = state;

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
        return JSValueMakeBoolean(ctx, target is not null);
    }

    private static IntPtr GetBody(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)

    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var body = target.Bindings.document.Descendants(target.Bindings.document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "body", StringComparison.OrdinalIgnoreCase));
        return body is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(body);
    }

    private static IntPtr GetDoctype(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // The HTML import does not represent the doctype as a node
        // ("Document type was omitted" is its recorded diagnostic),
        // so document.doctype is null — the spec's answer for a
        // document with no doctype. The DocumentType global exists
        // so feature checks and instanceof references resolve.
        exception = IntPtr.Zero;
        return JSValueMakeNull(ctx);
    }

    private static IntPtr GetHead(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var head = target.Bindings.document.Descendants(target.Bindings.document.DocumentNode)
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
        if (target.Bindings.document.HostOf(target.Node) is not null)
            found = target.Bindings.document.Descendants(target.Node)
                .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == wanted);
        else
            found = target.Bindings.document.GetElementById(wanted);
        return found is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(found);
    }

    private static IntPtr CallCreateElement(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = target.Bindings.document.CreateElement(ToManagedString(ctx, ReadArg(arguments, 0))));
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
        // is what box generation keys on.
        int colon = name.IndexOf(':');
        if (colon >= 0) name = name[(colon + 1)..];
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = target.Bindings.document.CreateElement(name, ns.Length == 0 ? null : ns));
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(created);
    }

    private static IntPtr CallCreateTextNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeNull(ctx);
        BrowserDocument.Node? created = null;
        Guard(ctx, ref exception, () => created = target.Bindings.document.CreateText(count < 1 ? "" : ToManagedString(ctx, ReadArg(arguments, 0))));
        return created is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(created);
    }


    // ---- selectors, relatives, classList --------------------------------------

    private static bool InSvgSubtree(BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (string.Equals(current.Name, "svg", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private IntPtr WrapNode(BrowserDocument.Node node) =>
        ReferenceEquals(node, document.DocumentNode) && wrappers.TryGetValue(node.Id, out var doc) ? doc : WrapElement(node);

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
            var selector = BrowserSelector.Parse(ToManagedString(ctx, ReadArg(arguments, 0)));
            matched = selector.Matches(target.Bindings.document, target.Bindings.document.DocumentNode, target.Node);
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
            var selector = BrowserSelector.Parse(ToManagedString(ctx, ReadArg(arguments, 0)));
            found = selector.QueryAll(target.Bindings.document, target.Node).FirstOrDefault();
        });
        if (QsTraceEnabled)
        {
            var sel = ToManagedString(ctx, ReadArg(arguments, 0));
            if (true)
            {
                var node = target.Node;
                var doc = target.Bindings.document;
                var shadow = node.Kind == BrowserNodeKind.Element ? doc.ShadowRootOf(node) : null;
                var shadowInfo = "shadow=n/a";
                if (shadow is not null)
                {
                    var inShadow = BrowserSelector.Parse(sel).QueryAll(doc, shadow).FirstOrDefault();
                    shadowInfo = $"shadowChildren={shadow.Children.Count} inShadow={(inShadow is null ? "null" : inShadow.Name + "#" + inShadow.Id)}";
                }
                BrowserDebugLog.Log("qstrace", $"QS sel={(sel.Length > 40 ? sel.Substring(0, 40) : sel)} recv kind={node.Kind} name={node.Name ?? "<null>"} id={node.Id} isShadow={(doc.HostOf(node) is not null)} isFrag={target.Bindings.fragmentIds.Contains(node.Id)} hasShadow={(shadow is not null)} {shadowInfo} found={(found is null ? "null" : found.Name + "#" + found.Id)}");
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
            var selector = BrowserSelector.Parse(ToManagedString(ctx, ReadArg(arguments, 0)));
            found = selector.QueryAll(target.Bindings.document, target.Node);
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
    // An HTMLCollection that re-runs its query on EVERY access: the
    // same wrapper object reflects later insertions, removals and
    // class changes. That liveness is the behaviour libraries rely on
    // — Slashdot's bundle died calling document.getElementsByTagName
    // ("*") during its own initialization, before jQuery existed.
    // length and indexed access are dynamic properties; item() and
    // namedItem() are host functions handed out by the same dynamic
    // getter. Wrapper identity is stable per (scope, kind, query)
    // for the life of these bindings.

    private sealed class LiveCollectionTarget(DomBindings bindings, BrowserDocument.Node scope, string kind, string query)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument.Node Scope = scope;
        public string Kind = kind;
        public string Query = query;
        public IntPtr ItemFn;
        public IntPtr NamedItemFn;

        public IReadOnlyList<BrowserDocument.Node> Current()
        {
            if (Kind == "children") return Scope.Children.Where(n => n.Kind == BrowserNodeKind.Element).ToArray();
            var all = Bindings.document.Descendants(Scope).Where(n => n.Kind == BrowserNodeKind.Element);
            if (Kind == "tag")
            {
                if (Query == "*") return all.ToArray();
                return all.Where(n => string.Equals(n.Name, Query,
                    n.Namespace is null or "http://www.w3.org/1999/xhtml" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)).ToArray();
            }
            var wanted = Query.Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries);
            if (wanted.Length == 0) return [];
            return all.Where(n =>
            {
                var have = (n.GetAttribute("class") ?? "").Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries);
                return wanted.All(w => have.Contains(w, StringComparer.Ordinal));
            }).ToArray();
        }
    }

    private IntPtr CreateLiveCollectionClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("HTMLCollection"),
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
        var obj = JSObjectMake(context, liveCollectionClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        liveCollections[key] = obj;
        return obj;
    }

    private static LiveCollectionTarget? LiveTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as LiveCollectionTarget;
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
        return IsCanonicalIndex(name, out var index) && index < (uint)target.Current().Count;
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
        var wanted = ToManagedString(ctx, args[0]);
        foreach (var node in target.Current())
            if (node.GetAttribute("id") == wanted || node.GetAttribute("name") == wanted)
                return WrapNode(node);
        return JSValueMakeNull(ctx);
    }

    // ---- NamedNodeMap + Element.attributes ----------------------------
    // The element's attribute list as a live platform object (the
    // DOM `attributes` attribute of Element; the NamedNodeMap
    // interface). NCT previously had get/setAttribute and
    // getAttributeNode but no attributes property at all:
    // el.attributes read undefined on every element. That absence
    // is what killed the kevlar ytd-app upgrade (A3.4 follow-up
    // diagnosis, NCT_CE_TRACE run kd-ce2): Polymer's template parse
    // (_parseTemplateChildNodes) reads a nested template element's
    // attributes.length unguarded while constructing against the
    // PARSED element -- its light DOM carries the template child --
    // and the constructor died with "undefined is not an object
    // (evaluating 'N.attributes.length')"; a bare createElement
    // product never runs that parse during construction, which is
    // why fresh construction completed in A3.4.
    //
    // The map follows the LiveCollection class shape: a dedicated
    // callback class (hasProperty/getProperty) over a per-element
    // target, allocated through the recording JSObjectMake wrapper
    // and finalized by the shared root finalize (the class has no
    // parentClass, so it is its own single owner). length, item,
    // getNamedItem(+NS), setNamedItem(+NS), removeNamedItem(+NS),
    // indexed access and named access all resolve live against the
    // facade's attribute store on every access. One map per
    // element, cached and protected, so el.attributes ===
    // el.attributes. Entries are the same snapshot Attr wrappers
    // getAttributeNode returns (MakeAttr). Recorded boundaries:
    // the facade's attribute snapshot (Node.Attributes) carries
    // the plain attributes, so namespace attributes stored under
    // encoded keys do not enumerate here -- they stay reachable
    // through getNamedItemNS / getAttributeNodeNS, the same
    // boundary the facade's own serialization snapshot observes;
    // and the fixed member names win over a same-named attribute
    // in the dynamic lookup (an attribute literally named "length"
    // or "item" is reachable through getNamedItem).

    private sealed class NamedNodeMapTarget(DomBindings bindings, BrowserDocument.Node node)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument.Node Node = node;
        public IntPtr ItemFn;
        public IntPtr GetNamedItemFn;
        public IntPtr GetNamedItemNSFn;
        public IntPtr SetNamedItemFn;
        public IntPtr SetNamedItemNSFn;
        public IntPtr RemoveNamedItemFn;
        public IntPtr RemoveNamedItemNSFn;

        public IReadOnlyList<KeyValuePair<string, string>> Current() => Node.Attributes;
    }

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
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as NamedNodeMapTarget;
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

    private IntPtr AttrForMapEntry(BrowserDocument.Node node, KeyValuePair<string, string> entry)
    {
        var found = document.FindAttribute(node, entry.Key);
        return found is { } f
            ? MakeAttr(MapAttrState(f.Namespace, f.Prefix, f.LocalName, f.Value, node))
            : MakeAttr(MapAttrState(null, null, entry.Key, entry.Value, node));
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
        return MakeAttr(MapAttrState(ns, prefix, local, value, target.Node));
    }

    private IntPtr NamedNodeMapGetNamedItemNSCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not NamedNodeMapTarget target || args.Length < 2) return JSValueMakeNull(ctx);
        var ns = NsArg(ctx, args[0]);
        var local = ToManagedString(ctx, args[1]);
        if (string.IsNullOrEmpty(ns))
        {
            var plain = target.Node.GetAttribute(local);
            return plain is null ? JSValueMakeNull(ctx) : MakeAttr(MapAttrState(null, null, local, plain, target.Node));
        }
        var found = document.GetAttributeNodeNS(target.Node, ns, local);
        if (found is null) return JSValueMakeNull(ctx);
        var (prefix, qname, value) = found.Value;
        return MakeAttr(new AttrState { Bindings = this, Name = qname, NamespaceURI = ns, Prefix = prefix, LocalName = local, Value = value, OwnerNode = target.Node });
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
        var removed = MakeAttr(MapAttrState(ns, prefix, local, value, target.Node));
        if (ns is null) document.RemoveAttribute(target.Node, wanted);
        else document.RemoveAttributeNS(target.Node, ns, local);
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
            var removedPlain = MakeAttr(MapAttrState(null, null, local, plain, target.Node));
            document.RemoveAttribute(target.Node, local);
            return removedPlain;
        }
        var found = document.GetAttributeNodeNS(target.Node, ns, local);
        if (found is null)
        {
            pendingHostException = MakeNamedError("NotFoundError", $"No attribute in namespace '{ns}' with local name '{local}' exists on this element.");
            return JSValueMakeNull(ctx);
        }
        var (foundPrefix, qname, foundValue) = found.Value;
        var removed = MakeAttr(new AttrState { Bindings = this, Name = qname, NamespaceURI = ns, Prefix = foundPrefix, LocalName = local, Value = foundValue, OwnerNode = target.Node });
        document.RemoveAttributeNS(target.Node, ns, local);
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
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "class", ToManagedString(ctx, value)));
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

    // ---- core Node surface: nodeType, child/sibling navigation, dataset ---
    // The traversal properties every DOM library assumes. childNodes
    // re-snapshots on each read (the same shape as children above);
    // the getElementsBy* collections are the live surface.

    private static IntPtr GetNodeType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNumber(ctx, 0);
        if (target.Bindings.fragmentIds.Contains(target.Node.Id)) return JSValueMakeNumber(ctx, 11);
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
        target.Bindings.document.SetAttribute(target.Node, DatasetKey(propertyName), ToManagedString(ctx, value));
        return true;
    }

    private static bool DatasetDeleteProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        target.Bindings.document.RemoveAttribute(target.Node, DatasetKey(propertyName));
        return true;
    }

    // ---- Web Storage (localStorage / sessionStorage) --------------------
    //
    // One Storage object per document per store, both fronted by
    // the same class: the object itself carries which store it
    // belongs to (a StorageHolder), and every callback and method
    // dispatch resolves the store from the object. localStorage's
    // store belongs to the fetcher (shared across views, persisted
    // by the app); sessionStorage's belongs to the view (one tab),
    // in-memory only. The area is chosen by the document's CURRENT
    // origin at each access (the document.cookie pattern),
    // serialized the way location.origin serializes it. A document
    // with no http(s) origin has no area: every operation throws a
    // SecurityError-named error (the design record in
    // docs/page-network-access.md explains the operation-level
    // throw). Named properties are the stored keys, dataset-style;
    // the API members (length, getItem, setItem, removeItem, clear,
    // key) win over a key of the same name on reads, as in browsers,
    // and the method functions are cached so their identity is
    // stable across reads. Mutations raise storage events in the
    // OTHER documents sharing the store (OnStorageMutated).

    /// <summary>Which store a storage object fronts, and whether
    /// it is the session store (for the event's storageArea and
    /// the SecurityError wording).</summary>
    private sealed class StorageHolder(DomBindings bindings, WebStorage store, bool isSession)
    {
        public DomBindings Bindings = bindings;
        public WebStorage Store = store;
        public bool IsSession = isSession;
    }

    private static StorageHolder? StorageHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as StorageHolder;
    }

    private void InstallStorage()
    {
        if (storage is null && sessionStorage is null) return;
        storageClass = CreateStorageClass();
        if (storage is not null)
        {
            localStorageObject = JSObjectMake(context, storageClass, GCHandle.ToIntPtr(GCHandle.Alloc(new StorageHolder(this, storage, false))));
            SetGlobal("localStorage", localStorageObject);
            localStorageMutationHandler = mutation => OnStorageMutated(mutation, isSession: false);
            storage.Mutated += localStorageMutationHandler;
        }
        if (sessionStorage is not null)
        {
            sessionStorageObject = JSObjectMake(context, storageClass, GCHandle.ToIntPtr(GCHandle.Alloc(new StorageHolder(this, sessionStorage, true))));
            SetGlobal("sessionStorage", sessionStorageObject);
            sessionStorageMutationHandler = mutation => OnStorageMutated(mutation, isSession: true);
            sessionStorage.Mutated += sessionStorageMutationHandler;
        }
    }

    /// <summary>Turns another document's storage mutation into
    /// this window's storage event. Skipped for the document that
    /// made the change (browsers never echo it) and for other
    /// origins. Dispatch is synchronous with the mutation: script
    /// execution here is pumped on one thread per view, so the
    /// receiving context is entered on that same thread; browsers
    /// queue the event as a task instead — the recorded
    /// difference.</summary>
    private void OnStorageMutated(WebStorage.StorageMutation mutation, bool isSession)
    {
        if (disposed || mutation.Source == this) return;
        if (StorageOrigin(this) is not { } origin || origin != mutation.Origin) return;
        // The event's url is the MUTATING document's, per spec —
        // read from the source bindings when the mutator was one.
        var url = (mutation.Source as DomBindings)?.navigation?.CurrentUrl ?? navigation?.CurrentUrl ?? "";
        try { DispatchStorageEvent(mutation, isSession, url); }
        catch (Exception ex) { DispatchErrors.Add($"storage event: {ex.Message}"); }
    }

    private void DispatchStorageEvent(WebStorage.StorageMutation mutation, bool isSession, string url)
    {
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue("storage", out var list) || list.Count == 0) return;
        var state = new EventState { Type = "storage", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        SetProp(eventObject, "key", mutation.Key is { } k ? MakeString(context, k) : JSValueMakeNull(context));
        SetProp(eventObject, "oldValue", mutation.OldValue is { } ov ? MakeString(context, ov) : JSValueMakeNull(context));
        SetProp(eventObject, "newValue", mutation.NewValue is { } nv ? MakeString(context, nv) : JSValueMakeNull(context));
        SetProp(eventObject, "url", MakeString(context, url));
        SetProp(eventObject, "storageArea", isSession ? sessionStorageObject : localStorageObject);
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            var global = JSContextGetGlobalObject(context);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(WindowListenerKey, "storage", entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr CreateStorageClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctStorage"),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasStorageProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getStorageProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(setStorageProperty),
            deleteProperty = Marshal.GetFunctionPointerForDelegate(deleteStorageProperty),
            getPropertyNames = Marshal.GetFunctionPointerForDelegate(getStoragePropertyNames),
        };
        return JSClassCreate(ref definition);
    }

    private static string? StorageOrigin(DomBindings bindings)
    {
        if (bindings.navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https")
            return $"{uri.Scheme}://{uri.Authority}";
        return null;
    }

    private static bool IsStorageMethod(string name) => name is "getItem" or "setItem" or "removeItem" or "clear" or "key";

    private IntPtr StorageMethod(string name)
    {
        if (!storageMethods.TryGetValue(name, out var fn))
        {
            fn = MakeHostFunction("storage." + name);
            storageMethods[name] = fn;
        }
        return fn;
    }

    private static IntPtr StorageGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = StorageHolderOf(obj);
        if (holder is null) return JSValueMakeUndefined(ctx);
        var bindings = holder.Bindings;
        var name = FromName(propertyName);
        if (name == "length")
        {
            if (StorageOrigin(bindings) is not { } origin) { exception = bindings.MakeNamedError("SecurityError", "storage is not available for this document's origin."); return JSValueMakeUndefined(ctx); }
            return JSValueMakeNumber(ctx, holder.Store.Count(origin));
        }
        if (IsStorageMethod(name)) return bindings.StorageMethod(name);
        if (StorageOrigin(bindings) is { } o && holder.Store.GetItem(o, name) is { } value) return MakeString(ctx, value);
        return JSValueMakeUndefined(ctx);
    }

    private static bool StorageHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName)
    {
        var holder = StorageHolderOf(obj);
        if (holder is null) return false;
        var name = FromName(propertyName);
        if (name == "length" || IsStorageMethod(name)) return true;
        return StorageOrigin(holder.Bindings) is { } o && holder.Store.GetItem(o, name) is not null;
    }

    private static bool StorageSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = StorageHolderOf(obj);
        if (holder is null) return false;
        var bindings = holder.Bindings;
        if (StorageOrigin(bindings) is not { } origin) { exception = bindings.MakeNamedError("SecurityError", "storage is not available for this document's origin."); return true; }
        try { holder.Store.SetItem(origin, FromName(propertyName), ToManagedString(ctx, value) ?? "", bindings); }
        catch (WebStorageQuotaException) { exception = bindings.MakeNamedError("QuotaExceededError", "The storage quota for this origin has been exceeded."); }
        return true;
    }

    private static bool StorageDeleteProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = StorageHolderOf(obj);
        if (holder is null) return false;
        var name = FromName(propertyName);
        if (name == "length" || IsStorageMethod(name)) return false;
        if (StorageOrigin(holder.Bindings) is { } origin) holder.Store.RemoveItem(origin, name, holder.Bindings);
        return true;
    }

    private static void StorageGetPropertyNames(IntPtr ctx, IntPtr obj, IntPtr propertyNames)
    {
        var holder = StorageHolderOf(obj);
        if (holder is null || StorageOrigin(holder.Bindings) is not { } origin) return;
        foreach (var key in holder.Store.Keys(origin))
        {
            var jsKey = JSStringCreateWithUTF8CString(key);
            JSPropertyNameAccumulatorAddName(propertyNames, jsKey);
            JSStringRelease(jsKey);
        }
    }

    private IntPtr StorageDispatch(IntPtr ctx, string name, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // The method functions are shared between the two storage
        // objects; the store is the one the method was called ON
        // (an unbound call falls back to the local store).
        var store = StorageHolderOf(thisObject)?.Store ?? storage;
        if (store is null) return JSValueMakeUndefined(ctx);
        if (StorageOrigin(this) is not { } origin)
        {
            exception = MakeNamedError("SecurityError", "storage is not available for this document's origin.");
            return JSValueMakeUndefined(ctx);
        }
        string? Key(int index) => args.Length > index ? ToManagedString(ctx, args[index]) : null;
        switch (name)
        {
            case "storage.getItem":
                if (Key(0) is not { } getKey) { exception = MakeNamedError("TypeError", "getItem requires a key argument."); return JSValueMakeUndefined(ctx); }
                return store.GetItem(origin, getKey) is { } value ? MakeString(ctx, value) : JSValueMakeNull(ctx);
            case "storage.setItem":
                if (Key(0) is not { } setKey || Key(1) is not { } setValue) { exception = MakeNamedError("TypeError", "setItem requires key and value arguments."); return JSValueMakeUndefined(ctx); }
                try { store.SetItem(origin, setKey, setValue, this); }
                catch (WebStorageQuotaException) { exception = MakeNamedError("QuotaExceededError", "The storage quota for this origin has been exceeded."); }
                return JSValueMakeUndefined(ctx);
            case "storage.removeItem":
                if (Key(0) is { } removeKey) store.RemoveItem(origin, removeKey, this);
                return JSValueMakeUndefined(ctx);
            case "storage.clear":
                store.Clear(origin, this);
                return JSValueMakeUndefined(ctx);
            case "storage.key":
                if (args.Length == 0) { exception = MakeNamedError("TypeError", "key requires an index argument."); return JSValueMakeUndefined(ctx); }
                var index = (int)JSValueToNumber(ctx, args[0], out _);
                return store.Key(origin, index) is { } keyName ? MakeString(ctx, keyName) : JSValueMakeNull(ctx);
            default: return JSValueMakeUndefined(ctx);
        }
    }

    // ---- Canvas 2D (pilot slice, P7) --------------------------------
    //
    // The bindings own the 2D context's state (current path, parsed
    // styles) and forward drawing commands to the host's canvas
    // bridge, which owns the backing bitmap in the rendering layer
    // (the scripting core names no raster types). A store is
    // created at the first getContext or toDataURL, sized from the
    // element's width/height attributes — the size is fixed at
    // creation in this slice; later attribute changes do not
    // resize it. The host caps backing stores (4096px per side);
    // past the cap the bridge refuses and getContext returns null.
    // The 2D surface: fillRect, strokeRect, clearRect,
    // beginPath/moveTo/lineTo/closePath, fill, stroke, and the
    // fillStyle/strokeStyle/lineWidth properties (host accessors
    // over the state's parsed values; an unparseable color
    // assignment is ignored, as in browsers).

    private sealed class CanvasState
    {
        public required BrowserDocument.Node Node;
        public List<CanvasPathOp> PathOps = [];
        public CanvasColor FillColor = new(0, 0, 0, 255);
        public CanvasColor StrokeColor = new(0, 0, 0, 255);
        public string FillStyleText = "#000000";
        public string StrokeStyleText = "#000000";
        public double LineWidth = 1;
        public IntPtr ContextObject;
    }

    private sealed class CanvasStyleHook(CanvasState state, string property)
    {
        public CanvasState State = state;
        public string Property = property;
    }

    private CanvasState? GetOrCreateCanvasState(BrowserDocument.Node node)
    {
        if (canvas is null) return null;
        if (canvasStates.TryGetValue(node.Id, out var existing)) return existing;
        var width = 300;
        var height = 150;
        if (node.GetAttribute("width") is { } w && int.TryParse(w, out var wv) && wv > 0) width = wv;
        if (node.GetAttribute("height") is { } h && int.TryParse(h, out var hv) && hv > 0) height = hv;
        if (!canvas.EnsureStore(node.Id, width, height)) return null;
        var state = new CanvasState { Node = node };
        canvasStates[node.Id] = state;
        return state;
    }

    private static IntPtr CallCanvasGetContext(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !string.Equals(target.Node.Name, "canvas", StringComparison.OrdinalIgnoreCase)) return JSValueMakeUndefined(ctx);
        var kind = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : null;
        if (!string.Equals(kind, "2d", StringComparison.Ordinal)) return JSValueMakeNull(ctx);
        var state = target.Bindings.GetOrCreateCanvasState(target.Node);
        if (state is null) return JSValueMakeNull(ctx);
        return state.ContextObject != IntPtr.Zero ? state.ContextObject : state.ContextObject = target.Bindings.BuildCanvasContext(state);
    }

    private static IntPtr CallCanvasToDataUrl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !string.Equals(target.Node.Name, "canvas", StringComparison.OrdinalIgnoreCase)) return JSValueMakeUndefined(ctx);
        var state = target.Bindings.GetOrCreateCanvasState(target.Node);
        if (state is null || target.Bindings.canvas is not { } bridge) return JSValueMakeUndefined(ctx);
        return bridge.ToPng(target.Node.Id) is { } png
            ? MakeString(ctx, "data:image/png;base64," + Convert.ToBase64String(png))
            : JSValueMakeUndefined(ctx);
    }

    private IntPtr BuildCanvasContext(CanvasState state)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        JSValueProtect(context, obj);
        SetProp(obj, "canvas", WrapNode(state.Node));
        SetProp(obj, "fillRect", MakeHostFunction("canvasFillRect", state));
        SetProp(obj, "strokeRect", MakeHostFunction("canvasStrokeRect", state));
        SetProp(obj, "clearRect", MakeHostFunction("canvasClearRect", state));
        SetProp(obj, "beginPath", MakeHostFunction("canvasBeginPath", state));
        SetProp(obj, "moveTo", MakeHostFunction("canvasMoveTo", state));
        SetProp(obj, "lineTo", MakeHostFunction("canvasLineTo", state));
        SetProp(obj, "closePath", MakeHostFunction("canvasClosePath", state));
        SetProp(obj, "fill", MakeHostFunction("canvasFill", state));
        SetProp(obj, "stroke", MakeHostFunction("canvasStroke", state));
        InstallCanvasStyleAccessor(obj, state, "fillStyle");
        InstallCanvasStyleAccessor(obj, state, "strokeStyle");
        InstallCanvasStyleAccessor(obj, state, "lineWidth");
        return obj;
    }

    private void InstallCanvasStyleAccessor(IntPtr obj, CanvasState state, string property)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("canvasStyleGet", new CanvasStyleHook(state, property)));
        SetProp(descriptor, "set", MakeHostFunction("canvasStyleSet", new CanvasStyleHook(state, property)));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, obj);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, property));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private static double CanvasNum(IntPtr ctx, IntPtr[] args, int index) =>
        args.Length > index ? JSValueToNumber(ctx, args[index], out _) : 0;

    private IntPtr CanvasRect(IntPtr ctx, HostFunction host, IntPtr[] args, bool stroke)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        var x = CanvasNum(ctx, args, 0); var y = CanvasNum(ctx, args, 1);
        var w = CanvasNum(ctx, args, 2); var h = CanvasNum(ctx, args, 3);
        if (stroke) canvas.StrokeRect(s.Node.Id, x, y, w, h, s.StrokeColor, s.LineWidth);
        else canvas.FillRect(s.Node.Id, x, y, w, h, s.FillColor);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasClearRect(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        canvas.ClearRect(s.Node.Id, CanvasNum(ctx, args, 0), CanvasNum(ctx, args, 1), CanvasNum(ctx, args, 2), CanvasNum(ctx, args, 3));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasBeginPath(IntPtr ctx, HostFunction host)
    {
        if (host.State is CanvasState s) s.PathOps.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasPathTo(IntPtr ctx, HostFunction host, IntPtr[] args, bool move)
    {
        if (host.State is not CanvasState s) return JSValueMakeUndefined(ctx);
        s.PathOps.Add(new(move ? 'M' : 'L', CanvasNum(ctx, args, 0), CanvasNum(ctx, args, 1)));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasClosePath(IntPtr ctx, HostFunction host)
    {
        if (host.State is CanvasState s) s.PathOps.Add(new('Z', 0, 0));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasPathPaint(IntPtr ctx, HostFunction host, bool stroke)
    {
        if (host.State is not CanvasState s || canvas is null) return JSValueMakeUndefined(ctx);
        if (stroke) canvas.StrokePath(s.Node.Id, s.PathOps, s.StrokeColor, s.LineWidth);
        else canvas.FillPath(s.Node.Id, s.PathOps, s.FillColor);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CanvasStyleGet(IntPtr ctx, HostFunction host)
    {
        if (host.State is not CanvasStyleHook hook) return JSValueMakeUndefined(ctx);
        return hook.Property switch
        {
            "lineWidth" => JSValueMakeNumber(ctx, hook.State.LineWidth),
            "strokeStyle" => MakeString(ctx, hook.State.StrokeStyleText),
            _ => MakeString(ctx, hook.State.FillStyleText),
        };
    }

    private IntPtr CanvasStyleSet(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not CanvasStyleHook hook || args.Length == 0) return JSValueMakeUndefined(ctx);
        switch (hook.Property)
        {
            case "lineWidth":
                var w = JSValueToNumber(ctx, args[0], out _);
                if (w > 0 && double.IsFinite(w)) hook.State.LineWidth = w;
                break;
            case "strokeStyle":
                if (ToManagedString(ctx, args[0]) is { } ss && ParseCanvasColor(ss) is { } sc) { hook.State.StrokeColor = sc; hook.State.StrokeStyleText = ss; }
                break;
            default:
                if (ToManagedString(ctx, args[0]) is { } fs && ParseCanvasColor(fs) is { } fc) { hook.State.FillColor = fc; hook.State.FillStyleText = fs; }
                break;
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>The pilot's color grammar: #rgb / #rrggbb /
    /// #rrggbbaa, rgb()/rgba() with integer channels, and the
    /// common named colors. Anything else returns null and the
    /// assignment is ignored.</summary>
    private static CanvasColor? ParseCanvasColor(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t.StartsWith('#'))
        {
            var hex = t[1..];
            static int Pair(string s, int i) => Convert.ToInt32(s.Substring(i, 2), 16);
            try
            {
                return hex.Length switch
                {
                    3 => new CanvasColor((byte)(Convert.ToInt32(hex[0].ToString(), 16) * 17), (byte)(Convert.ToInt32(hex[1].ToString(), 16) * 17), (byte)(Convert.ToInt32(hex[2].ToString(), 16) * 17), 255),
                    6 => new CanvasColor((byte)Pair(hex, 0), (byte)Pair(hex, 2), (byte)Pair(hex, 4), 255),
                    8 => new CanvasColor((byte)Pair(hex, 0), (byte)Pair(hex, 2), (byte)Pair(hex, 4), (byte)Pair(hex, 6)),
                    _ => null,
                };
            }
            catch { return null; }
        }
        if (t.StartsWith("rgb"))
        {
            var inner = t[(t.IndexOf('(') + 1)..t.LastIndexOf(')')];
            var parts = inner.Split([',', '/'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && int.TryParse(parts[0], out var r) && int.TryParse(parts[1], out var g) && int.TryParse(parts[2], out var b))
            {
                byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
                var a = parts.Length >= 4 && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var av) ? (byte)Math.Clamp(av * 255, 0, 255) : (byte)255;
                return new CanvasColor(Clamp(r), Clamp(g), Clamp(b), a);
            }
            return null;
        }
        return t switch
        {
            "black" => new CanvasColor(0, 0, 0, 255), "white" => new CanvasColor(255, 255, 255, 255),
            "red" => new CanvasColor(255, 0, 0, 255), "green" => new CanvasColor(0, 128, 0, 255),
            "blue" => new CanvasColor(0, 0, 255, 255), "yellow" => new CanvasColor(255, 255, 0, 255),
            "gray" or "grey" => new CanvasColor(128, 128, 128, 255), "silver" => new CanvasColor(192, 192, 192, 255),
            "maroon" => new CanvasColor(128, 0, 0, 255), "olive" => new CanvasColor(128, 128, 0, 255),
            "lime" => new CanvasColor(0, 255, 0, 255), "aqua" => new CanvasColor(0, 255, 255, 255),
            "teal" => new CanvasColor(0, 128, 128, 255), "navy" => new CanvasColor(0, 0, 128, 255),
            "fuchsia" => new CanvasColor(255, 0, 255, 255), "purple" => new CanvasColor(128, 0, 128, 255),
            "orange" => new CanvasColor(255, 165, 0, 255), "pink" => new CanvasColor(255, 192, 203, 255),
            "brown" => new CanvasColor(165, 42, 42, 255), "cyan" => new CanvasColor(0, 255, 255, 255),
            "magenta" => new CanvasColor(255, 0, 255, 255), "transparent" => new CanvasColor(0, 0, 0, 0),
            _ => null,
        };
    }

    // label.control: the label's labeled control (null on non-label
    // elements and when the association does not resolve).
    private static IntPtr GetLabelControl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !LabelAssociation.IsLabel(target.Node)) return JSValueMakeNull(ctx);
        var control = LabelAssociation.LabeledControl(target.Bindings.document, target.Node);
        return control is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(control);
    }

    // control.labels: the labels whose labeled control is this
    // element, in tree order (empty on other elements).
    private static IntPtr GetLabels(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var labels = LabelAssociation.LabelsFor(target.Bindings.document, target.Node).Select(n => target.Bindings.WrapNode(n)).ToArray();
        return target.Bindings.MakeArray(labels);
    }

    private sealed class ClassListTarget(Target element)
    {
        public Target Element = element;
        public IntPtr AddFn;
        public IntPtr RemoveFn;
        public IntPtr ContainsFn;
        public IntPtr ToggleFn;
        public IntPtr ItemFn;
        public IntPtr ToStringFn;
    }

    private static ClassListTarget? ClassListTargetOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (ClassListTarget)GCHandle.FromIntPtr(priv).Target!;
    }

    private static IntPtr GetClassList(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        if (bindings.classLists.TryGetValue(target.Node.Id, out var cached)) return cached;
        var handle = GCHandle.Alloc(new ClassListTarget(target));
        var list = JSObjectMake(ctx, bindings.classListClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(ctx, list);
        bindings.classLists[target.Node.Id] = list;
        return list;
    }

    // The token set is the ordered-set parse of the class
    // attribute: duplicates collapse at parse (Chrome: class="x x
    // y" has classList.length 2), and every read re-parses the
    // live attribute, so the list is live by construction.
    private static List<string> ClassesOf(BrowserDocument.Node node) =>
        (node.GetAttribute("class") ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();

    private static void SetClasses(DomBindings bindings, BrowserDocument.Node node, List<string> classes)
    {
        if (classes.Count == 0) bindings.document.RemoveAttribute(node, "class");
        else bindings.document.SetAttribute(node, "class", string.Join(" ", classes));
    }

    // DOMTokenList as a dedicated callback class (the
    // NamedNodeMap / LiveCollection shape): the class attribute
    // is the storage -- ClassesOf re-reads (and dedups) it on
    // every access, so length / indexed access / item / value are
    // live, and the realm Array iterator installed on
    // DOMTokenList.prototype reads them step by step, which is
    // Chrome's mutation-during-iteration semantics. replace /
    // supports are not implemented (recorded remainder); add /
    // remove keep their pre-existing single-token behaviour.
    private IntPtr CreateClassListClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            attributes = 1,
            className = AllocUtf8("DOMTokenList"),
            hasProperty = Marshal.GetFunctionPointerForDelegate(hasClassListProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate(getClassListProperty),
            setProperty = Marshal.GetFunctionPointerForDelegate(setClassListProperty),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private static bool ClassListHasProperty(IntPtr ctx, IntPtr obj, IntPtr name)
    {
        var target = ClassListTargetOf(obj);
        if (target is null) return false;
        var prop = FromName(name);
        if (prop is "length" or "item" or "value" or "toString" or "add" or "remove" or "contains" or "toggle") return true;
        return IsCanonicalIndex(prop, out var index) && index < (uint)ClassesOf(target.Element.Node).Count;
    }

    private static IntPtr ClassListGetProperty(IntPtr ctx, IntPtr obj, IntPtr name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(obj);
        if (target is null) return IntPtr.Zero;
        var bindings = target.Element.Bindings;
        var prop = FromName(name);
        var classes = ClassesOf(target.Element.Node);
        switch (prop)
        {
            case "length": return JSValueMakeNumber(ctx, classes.Count);
            case "value": return MakeString(ctx, string.Join(" ", classes));
            case "item":
                return target.ItemFn = target.ItemFn != IntPtr.Zero ? target.ItemFn : bindings.MakeHostFunction("classListItem", target);
            case "toString":
                return target.ToStringFn = target.ToStringFn != IntPtr.Zero ? target.ToStringFn : bindings.MakeHostFunction("classListToString", target);
            case "add":
                return target.AddFn = target.AddFn != IntPtr.Zero ? target.AddFn : bindings.MakeHostFunction("classListAdd", target);
            case "remove":
                return target.RemoveFn = target.RemoveFn != IntPtr.Zero ? target.RemoveFn : bindings.MakeHostFunction("classListRemove", target);
            case "contains":
                return target.ContainsFn = target.ContainsFn != IntPtr.Zero ? target.ContainsFn : bindings.MakeHostFunction("classListContains", target);
            case "toggle":
                return target.ToggleFn = target.ToggleFn != IntPtr.Zero ? target.ToggleFn : bindings.MakeHostFunction("classListToggle", target);
        }
        if (IsCanonicalIndex(prop, out var index))
            return index < (uint)classes.Count ? MakeString(ctx, classes[(int)index]) : IntPtr.Zero;
        return IntPtr.Zero;
    }

    private static bool ClassListSetProperty(IntPtr ctx, IntPtr obj, IntPtr name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(obj);
        if (target is null) return false;
        if (FromName(name) != "value") return false;
        var tokens = ToManagedString(ctx, value).Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToList();
        SetClasses(target.Element.Bindings, target.Element.Node, tokens);
        return true;
    }

    private IntPtr ClassListAddCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeUndefined(ctx);
        var exception = IntPtr.Zero;
        Guard(ctx, ref exception, () =>
        {
            var classes = ClassesOf(target.Element.Node);
            var name = ToManagedString(ctx, args[0]);
            if (!classes.Contains(name)) { classes.Add(name); SetClasses(target.Element.Bindings, target.Element.Node, classes); }
        });
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr ClassListRemoveCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeUndefined(ctx);
        var exception = IntPtr.Zero;
        Guard(ctx, ref exception, () =>
        {
            var classes = ClassesOf(target.Element.Node);
            if (classes.Remove(ToManagedString(ctx, args[0]))) SetClasses(target.Element.Bindings, target.Element.Node, classes);
        });
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr ClassListContainsCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, ClassesOf(target.Element.Node).Contains(ToManagedString(ctx, args[0])));
    }

    private IntPtr ClassListToggleCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeBoolean(ctx, false);
        bool present = false;
        var exception = IntPtr.Zero;
        Guard(ctx, ref exception, () =>
        {
            var classes = ClassesOf(target.Element.Node);
            var name = ToManagedString(ctx, args[0]);
            if (classes.Remove(name)) present = false;
            else { classes.Add(name); present = true; }
            SetClasses(target.Element.Bindings, target.Element.Node, classes);
        });
        if (exception != IntPtr.Zero) pendingHostException = exception;
        return JSValueMakeBoolean(ctx, present);
    }

    private IntPtr ClassListItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target || args.Length < 1) return JSValueMakeNull(ctx);
        var classes = ClassesOf(target.Element.Node);
        var index = (int)JSValueToNumber(ctx, args[0], out _);
        return (uint)index < (uint)classes.Count ? MakeString(ctx, classes[index]) : JSValueMakeNull(ctx);
    }

    private IntPtr ClassListToStringCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ClassListTarget target) return MakeString(ctx, "");
        return MakeString(ctx, string.Join(" ", ClassesOf(target.Element.Node)));
    }

    // ---- events -----------------------------------------------------------------

    private sealed class EventState
    {
        public DomBindings? Bindings;
        public string Type = "";
        public BrowserDocument.Node? TargetNode;
        public BrowserDocument.Node? CurrentNode;
        // Non-node targets (Agenda A, A2): a standalone EventTarget
        // or a detached document has no facade node, so its event
        // target / currentTarget are the JS receiver objects
        // themselves. Zero means "read from the node slots".
        public IntPtr TargetObject;
        public IntPtr CurrentObject;
        public bool Prevented;
        public bool Stopped;
        public bool StoppedImmediate;
        public int Phase;
        public bool Bubbles;
        public bool Cancelable;
        public bool Composed;
        public bool IsCustom;
        public IntPtr Detail;
        public bool IsPromiseRejection;
        public IntPtr PromiseValue;
        public IntPtr ReasonValue;
        // UI event family (tranche 3): Kind is the interface name
        // ("Event", "CustomEvent", "UIEvent", "MouseEvent",
        // "PointerEvent", "KeyboardEvent", "FocusEvent",
        // "WheelEvent", "InputEvent", "CompositionEvent",
        // "MediaQueryListEvent"); the remaining fields are the
        // per-kind init state, read by the kind classes' getters.
        public string Kind = "Event";
        public double DetailNumber;
        public double ClientX, ClientY, ScreenX, ScreenY;
        public int Button, Buttons;
        public bool CtrlKey, ShiftKey, AltKey, MetaKey;
        public readonly HashSet<string> Modifiers = [];
        public IntPtr RelatedTargetValue;
        public double PointerId, PointerWidth = 1, PointerHeight = 1, Pressure, TangentialPressure;
        public int TiltX, TiltY, Twist;
        public string PointerType = "";
        public bool IsPrimary;
        public string Key = "", Code = "";
        public int Location;
        public bool Repeat, IsComposing;
        public double DeltaX, DeltaY, DeltaZ;
        public int DeltaMode;
        public string? Data;
        public string InputType = "";
        public string MediaText = "";
        public bool MatchesValue;
        // AnimationEvent (tranche 4 census amendment): the kevlar
        // build names the bare global in decorator metadata.
        public string AnimationName = "";
        public double ElapsedTime;
        public string PseudoElement = "";
    }

    private sealed class AttrState
    {
        public DomBindings? Bindings;
        public string Name = "";
        public string? NamespaceURI;
        public string? Prefix;
        public string LocalName = "";
        public string Value = "";
        public BrowserDocument.Node? OwnerNode;
    }

    private sealed class AttrHolder(AttrState state) { public AttrState State = state; }

    private static AttrState? AttrStateOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as AttrHolder)?.State;
    }

    private sealed class MqlState
    {
        public DomBindings? Bindings;
        public string Media = "";
        public CssMediaCondition? Condition;
        public bool LastMatches;
        public IntPtr Self;
        // One ordered handler list: the onchange IDL handler is an
        // entry with OnChange set, positioned at its set time, so
        // delivery order is registration order across both kinds.
        public readonly List<(string Type, IntPtr Callback, bool OnChange)> Listeners = [];
    }

    private sealed class MqlHolder(MqlState state) { public MqlState State = state; }

    private static MqlState? MqlOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as MqlHolder)?.State;
    }

    private static EventState? EventStateOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (EventState)GCHandle.FromIntPtr(priv).Target!;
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
        ("defaultPrevented", getEventDefaultPrevented, null, 2)
    ];

    private (string, CallAsFunctionCallback, uint)[] EventFunctions() =>
    [
        ("preventDefault", callPreventDefault, 0),
        ("stopPropagation", callStopPropagation, 0),
        ("stopImmediatePropagation", callStopImmediatePropagation, 0)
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
        if (EventStateOf(thisObject) is { } state) state.Prevented = true;
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallStopPropagation(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (EventStateOf(thisObject) is { } state) state.Stopped = true;
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>A resolved EventTarget receiver: the bindings that
    /// own it, its listener-bucket key in the one registry, the JS
    /// receiver object, and its facade node when it has one.</summary>
    private sealed record EventTargetReceiver(DomBindings Bindings, string Key, IntPtr Self, BrowserDocument.Node? Node);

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
            return new EventTargetReceiver(target.Bindings, target.Node.Id, thisObject, target.Node);
        if (DetachedStateOf(thisObject) is { } detached)
            return new EventTargetReceiver(detached.Bindings, "#doc-" + detached.Key, thisObject, null);
        if (EventTargetStateOf(thisObject) is { } standalone)
            return new EventTargetReceiver(standalone.Bindings, standalone.Key, thisObject, null);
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

    // Window listeners live in their own bucket of the one
    // registry: the window is the global object, not a node, so it
    // has no node id to key by. Since A2 the bucket is reached
    // through the same migrated operations as every other target —
    // the global receiver resolves to it in
    // ResolveEventTargetReceiver. Node events do not bubble to the
    // window in this subset; the page pipeline fires the window
    // lifecycle events (DOMContentLoaded's window step, load)
    // through DispatchWindowEvent.
    private const string WindowListenerKey = "#window";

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
        state.Phase = 2;
        var callArgs = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(callArgs, eventObject);
            var global = JSContextGetGlobalObject(context);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(WindowListenerKey, state.Type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, global, 1, callArgs, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(callArgs); state.Phase = 0; state.CurrentNode = null; }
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
        state.Phase = 2;
        var callArgs = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(callArgs, eventObject);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(key, state.Type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, self, 1, callArgs, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(callArgs); state.Phase = 0; state.CurrentObject = IntPtr.Zero; }
        return state.Prevented;
    }

    /// <summary>Fires an event at the window itself (lifecycle events).
    /// The event's target reads as the document, as it does for load in
    /// browsers. Returns true when a listener called preventDefault.</summary>
    internal bool DispatchWindowEvent(string type)
    {
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue(type, out var list) || list.Count == 0) return false;
        var state = new EventState { Type = type, TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            var global = JSContextGetGlobalObject(context);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(WindowListenerKey, type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(args); }
        return state.Prevented;
    }

    private void AddListener(string nodeId, string type, IntPtr function, bool capture = false, bool once = false)
    {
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

    /// <summary>Dispatches a bubbling event from the target up through its
    /// ancestors (document last). Returns true when a listener called
    /// preventDefault. Listener exceptions are collected into DispatchErrors.</summary>
    public List<string> DispatchErrors { get; } = [];

    internal bool DispatchEvent(BrowserDocument.Node target, string type)
    {
        var state = new EventState { Type = type, TargetNode = target, Bindings = this, Bubbles = true, Cancelable = true };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        return DispatchEventObject(state, eventObject, honorBubbles: false);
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
        var path = new List<BrowserDocument.Node>();
        for (var node = target; node is not null; node = node.Parent) path.Add(node);
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            // Capture: root down to the target's parent. Runs even
            // for non-bubbling events, as in browsers; only the
            // bubble phase honors the bubbles flag.
            state.Phase = 1;
            for (int i = path.Count - 1; i >= 1 && !state.Stopped; i--)
                DeliverTo(path[i], state, args, capture: true);
            // Target: every listener in registration order,
            // capture and bubble alike.
            state.Phase = 2;
            if (!state.Stopped) DeliverTo(target, state, args, capture: null);
            // Bubble: parent up to the root.
            state.Phase = 3;
            if (!state.Stopped && (!honorBubbles || state.Bubbles))
                for (int i = 1; i < path.Count && !state.Stopped; i++)
                    DeliverTo(path[i], state, args, capture: false);
        }
        finally { Marshal.FreeHGlobal(args); state.Phase = 0; state.CurrentNode = null; }
        return state.Prevented;
    }

    /// <summary>Invokes one node's listeners for the event.
    /// stopPropagation leaves the node's remaining listeners alone
    /// (it only stops later phases and nodes); stopImmediatePropagation
    /// ends delivery at once. once listeners are removed before
    /// they run, so a re-entrant dispatch cannot re-enter them.</summary>
    private void DeliverTo(BrowserDocument.Node node, EventState state, IntPtr args, bool? capture)
    {
        state.CurrentNode = node;
        if (!listeners.TryGetValue(node.Id, out var byType) || !byType.TryGetValue(state.Type, out var list)) return;
        foreach (var entry in list.ToArray())
        {
            if (capture is { } wanted && entry.Capture != wanted) continue;
            if (entry.Once) RemoveListener(node.Id, state.Type, entry.Function, entry.Capture);
            JSObjectCallAsFunction(context, entry.Function, WrapNode(node), 1, args, out var ex);
            if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            if (state.StoppedImmediate) break;
        }
    }

    private static readonly CallAsFunctionCallback callDispatchEvent = CallDispatchEvent;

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


    // ---- binding registry + realm infrastructure (Agenda A) --------
    //
    // The declarative binding registry: an interface entry names
    // its members (with Web IDL lengths) once, and the install path
    // builds the interface from a JSC class (candidate B: the
    // class's own prototype object is the interface prototype,
    // chained to the parent interface's class by parentClass), a
    // JS-function constructor returning host-built instances, and a
    // descriptor correction where the audit shows JSC's generated
    // descriptors miss the Web IDL contract. The registry grows
    // per interface as Agenda A migrates them; EventTarget is the
    // first entry (A1/A2) and the mechanism A3 extends.

    /// <summary>One registered interface member: the Web IDL name
    /// and the length the descriptor contract requires.</summary>
    private sealed record RegisteredMember(string Name, int Length);

    /// <summary>EventTarget's registered members, with their Web
    /// IDL lengths.</summary>
    private static readonly RegisteredMember[] EventTargetMembers =
    [
        new("addEventListener", 2),
        new("removeEventListener", 2),
        new("dispatchEvent", 1),
    ];

    /// <summary>Builds the realm's binding infrastructure before
    /// any wrapper class or page script exists (A1): the EventTarget
    /// class and its authoritative prototype, the registered
    /// members defined on it, and the adoption of the global's own prototype
    /// object as Window.prototype. Everything here is per-realm
    /// state on this bindings instance — no process-global
    /// prototypes — so two contexts never share a prototype object
    /// (the realm-separation acceptance item).</summary>
    private void InstallRealmInfrastructure()
    {
        // Option E (stage 5): the realm arrived with its chain
        // already built by NCTJSCCreateRealmContext -- global ->
        // Window.prototype -> EventTarget.prototype ->
        // Object.prototype, both prototype objects created in this
        // realm's VM by the construction itself and returned through
        // the engine. They are authoritative: the bindings adopt the
        // returned objects themselves (never a class prototype read
        // off a throwaway instance, never the global's prototype
        // adopted in place -- the first A1/A2 attempt's mechanism),
        // and the chain identity is asserted here, at construction:
        // the context's global object IS the returned final proxy,
        // its prototype IS the returned Window.prototype, and that
        // object's prototype IS the returned EventTarget.prototype.
        // A mismatch is a construction defect and fails loudly.
        eventTargetPrototype = realmEventTargetPrototype;
        windowPrototype = realmWindowPrototype;
        JSValueProtect(context, eventTargetPrototype);
        JSValueProtect(context, windowPrototype);
        var global = JSContextGetGlobalObject(context);
        if (global != realmGlobalThis)
            throw new InvalidOperationException("Realm construction mismatch: the context's global object is not the final proxy returned by NCTJSCCreateRealmContext.");
        if (JSObjectGetPrototype(context, global) != windowPrototype)
            throw new InvalidOperationException("Realm construction mismatch: the global's prototype is not the construction-returned Window.prototype.");
        if (JSObjectGetPrototype(context, windowPrototype) != eventTargetPrototype)
            throw new InvalidOperationException("Realm construction mismatch: Window.prototype's prototype is not the construction-returned EventTarget.prototype.");
        // The EventTarget class still provides what a plain object
        // cannot: the private-data brand and finalization for
        // standalone targets, and the parentClass chain the wrapper
        // classes hang from. Its own prototype object is spliced
        // ABOVE the authoritative object, so wrapper instances and
        // standalone targets alike reach the same
        // construction-returned EventTarget.prototype through their
        // chains that the window chain reaches directly.
        eventTargetClass = CreateClass("NctEventTarget", [], []);
        var probe = JSObjectMake(context, eventTargetClass, IntPtr.Zero);
        var classPrototype = JSObjectGetPrototype(context, probe);
        JSObjectSetPrototype(context, classPrototype, eventTargetPrototype);
        RootSplicedClassPrototype(classPrototype);
        DefineRegisteredMembers(eventTargetPrototype, EventTargetMembers);
    }

    /// <summary>Defines a registered interface's members as real
    /// own properties of its prototype object. The descriptor
    /// audit (Agenda A, A1/A2), measured against the production
    /// JSC build, settled why the members cannot ride the class's
    /// static table: a class static's own descriptor has stable
    /// function identity, the correct name and configurable:
    /// true, but writable/enumerable read false and the function
    /// length reads 0 where Web IDL requires true/true and the
    /// argument count — and the descriptor is SYNTHESIZED from
    /// the class definition on every read for a static-table
    /// name: redefining the property stores a real property that
    /// governs lookup (a different value reads back and
    /// dispatches through it) while getOwnPropertyDescriptor
    /// keeps reporting the class flags, so no in-place correction
    /// can produce a conforming descriptor read. The class
    /// therefore contributes the prototype object, the
    /// parentClass chain, the private-data brand and
    /// finalization, and each member is explicitly defined on
    /// the prototype: the value is a real function from
    /// JSObjectMakeFunctionWithCallback (correct name, native
    /// code), stored with attribute set 0 (writable/enumerable/
    /// configurable all true — the Web IDL shape), with only the
    /// length defined explicitly (a function's length property is
    /// configurable). JSC supplies everything else; nothing
    /// overrides what it supplies correctly.</summary>
    private void DefineRegisteredMembers(IntPtr prototype, RegisteredMember[] members)
    {
        foreach (var member in members)
        {
            var callback = member.Name switch
            {
                "addEventListener" => callAddEventListener,
                "removeEventListener" => callRemoveEventListener,
                "dispatchEvent" => callDispatchEvent,
                _ => throw new InvalidOperationException("unregistered EventTarget member " + member.Name),
            };
            SetProp(prototype, member.Name, MakeRegisteredFunction(member.Name, callback, member.Length));
        }
    }

    private IntPtr MakeRegisteredFunction(string name, CallAsFunctionCallback callback, int length)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        IntPtr fn;
        try { fn = JSObjectMakeFunctionWithCallback(context, jsName, callback); }
        finally { JSStringRelease(jsName); }
        if (fn == IntPtr.Zero) return fn;
        JSValueProtect(context, fn);
        hostFunctionObjects.Add(fn);
        if (descriptorFixupHelper == IntPtr.Zero)
            descriptorFixupHelper = EvaluateFunction("((function (fn, len) { Object.defineProperty(fn, 'length', { value: len }); }))");
        if (descriptorFixupHelper != IntPtr.Zero)
        {
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, fn);
                Marshal.WriteIntPtr(buffer, IntPtr.Size, JSValueMakeNumber(context, length));
                JSObjectCallAsFunction(context, descriptorFixupHelper, JSContextGetGlobalObject(context), 2, buffer, out _);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return fn;
    }

    /// <summary>Wires a registered interface's constructor /
    /// prototype identity: the constructor's "prototype" property
    /// takes the authoritative prototype object (a JS function's
    /// own prototype property is writable but not configurable on
    /// this build, so the value is assigned — the same shape every
    /// MakeInterface interface has), and the prototype's
    /// "constructor" is defined with the Web IDL attributes
    /// (writable, non-enumerable, configurable).</summary>
    private void InstallInterfaceIdentity(IntPtr ctor, IntPtr prototype)
    {
        SetProp(ctor, "prototype", prototype);
        if (interfaceIdentityHelper == IntPtr.Zero)
            interfaceIdentityHelper = EvaluateFunction("((function (proto, ctor) { Object.defineProperty(proto, 'constructor', { value: ctor, writable: true, enumerable: false, configurable: true }); }))");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, prototype);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, ctor);
            JSObjectCallAsFunction(context, interfaceIdentityHelper, JSContextGetGlobalObject(context), 2, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // ---- A3.3 general descriptor registry --------------------------------
    // DefineRegisteredMembers above is the dedicated EventTarget
    // instance of the descriptor pattern (Agenda A, A2). A3.3
    // generalizes it to the Node / Element / Document groups: the
    // same descriptor discipline (real own descriptors on the
    // authoritative interface prototypes, Web IDL attributes,
    // receiver brand from private data -- never from the prototype
    // chain), with the existing managed implementations preserved
    // behind brand-validating adapters. The two definition paths
    // (EventTarget's name switch, this general registry) are one
    // discipline; new groups register here.

    /// <summary>Receiver brands for migrated members. The brand is
    /// the wrapper's private data (a genuine bindings Target),
    /// independent of the receiver's prototype chain, so a forged
    /// Object.create(Node.prototype) resolves to null and the
    /// operation throws Illegal invocation -- the A2 rule. Node is
    /// any node wrapper; Document adds the document-node kind (the
    /// Document prototype is reachable from the one document
    /// wrapper's chain and by forged .call from any wrapper);
    /// Fragment adds fragment-ness (a tracked fragment id or a
    /// shadow root), for the same reason.</summary>
    private enum ReceiverBrand { Node, Document, Fragment, ElementStrict, ScriptElement, CharacterData }

    private static Target? BrandTarget(ReceiverBrand brand, IntPtr receiver)
    {
        var target = SafeTargetOf(receiver);
        if (target is null)
        {
            if (QsTraceEnabled)
                BrowserDebugLog.Log("qstrace", $"brand={brand} REJECT identity: SafeTargetOf=null (receiver carries no Target private data)");
            return null;
        }
        var accepted = brand switch
        {
            ReceiverBrand.Node => target,
            // ElementStrict is the pure Element brand: an
            // Element-kind node that is neither a fragment nor a
            // shadow root. It is used only by members Chrome does
            // not put on non-element nodes at all (matches is the
            // first). The rest of the Element surface keeps the
            // Node brand: NCT's wrappers resolve it for every node
            // kind, and frameworks depend on that service --
            // Polymer's template walk calls hasAttributes() on
            // comment nodes and the A3.3 state served it (the
            // strict brand rejected it and ytd-app's upgrade
            // failed on the rejection; see the ledger).
            ReceiverBrand.ElementStrict => target.Node.Kind == BrowserNodeKind.Element
                && !target.Bindings.fragmentIds.Contains(target.Node.Id)
                && target.Bindings.document.HostOf(target.Node) is null ? target : null,
            ReceiverBrand.Document => target.Node.Kind == BrowserNodeKind.Document ? target : null,
            // The HTMLScriptElement brand (DS1): an Element-kind
            // script node outside any SVG subtree -- the same
            // population WrapElement gives the dedicated class.
            ReceiverBrand.ScriptElement => target.Node.Kind == BrowserNodeKind.Element
                && string.Equals(target.Node.Name, "script", StringComparison.OrdinalIgnoreCase)
                && !InSvgSubtree(target.Node) ? target : null,
            // The CharacterData brand: text and comment targets --
            // the population WrapElement gives the dedicated class.
            ReceiverBrand.CharacterData => IsCharacterData(target.Node) ? target : null,
            ReceiverBrand.Fragment => target.Bindings.fragmentIds.Contains(target.Node.Id) || target.Bindings.document.HostOf(target.Node) is not null ? target : null,
            _ => null,
        };
        if (accepted is null && QsTraceEnabled)
            BrowserDebugLog.Log("qstrace", $"brand={brand} REJECT classification: b#{target.Bindings.InstanceId} kind={target.Node.Kind} name={target.Node.Name ?? "<null>"} id={target.Node.Id} inFragmentIds={target.Bindings.fragmentIds.Contains(target.Node.Id)} hostOf={(target.Bindings.document.HostOf(target.Node) is not null)} templateHostOf={(target.Bindings.document.TemplateHostOf(target.Node) is not null)}");
        return accepted;
    }

    /// <summary>QS-trace only: describes a receiver that carries
    /// no Target private data, from inside the realm at the moment
    /// of rejection (tag, node fields, own keys, prototype chain,
    /// JS stack), so a foreign receiver can be told apart from a
    /// null one and from a platform wrapper. Never throws.</summary>
    private string DescribeForeignReceiver(IntPtr receiver)
    {
        try
        {
            if (qsDescribeHelper == IntPtr.Zero)
                qsDescribeHelper = EvaluateFunction("((function (o) { function tag(x) { try { return Object.prototype.toString.call(x); } catch (e) { return '<err>'; } } function cn(x) { try { var c = x && x.constructor; return c && c.name ? c.name : ''; } catch (e) { return '<err>'; } } var parts = []; parts.push('tag=' + tag(o)); parts.push('typeof=' + typeof o); try { parts.push('nodeType=' + o.nodeType); } catch (e) { parts.push('nodeType=<err>'); } try { parts.push('nodeName=' + o.nodeName); } catch (e) { parts.push('nodeName=<err>'); } try { parts.push('own=' + Object.getOwnPropertyNames(o).slice(0, 24).join(',')); } catch (e) { parts.push('own=<err>'); } var chain = []; var p = o; var d = 0; while (p && d < 8) { chain.push(cn(p) || tag(p)); p = Object.getPrototypeOf(p); d++; } parts.push('chain=' + chain.join('>')); try { parts.push('hasNodeProp=' + ('node' in o)); } catch (e) { } try { if (o && typeof o === 'object' && 'node' in o) parts.push('o.node tag=' + tag(o.node) + ' nodeName=' + o.node.nodeName); } catch (e) { parts.push('o.node=<err>'); } try { parts.push('stack=' + String(new Error().stack).split('\\n').slice(1, 7).join(' | ')); } catch (e) { } return parts.join(' ;; '); }))");
            var buffer = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, receiver);
                var result = JSObjectCallAsFunction(context, qsDescribeHelper, JSContextGetGlobalObject(context), 1, buffer, out _);
                return result == IntPtr.Zero ? "<no result>" : ToManagedString(context, result);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (Exception ex) { return "<describe failed: " + ex.Message + ">"; }
    }

    /// <summary>QS-trace only: at the kevlar yt-icon rejection,
    /// dump where #button and tp-yt-paper-button elements exist in
    /// the composed tree (light DOM + every shadow tree), so a
    /// query-scope divergence can be told apart from a template
    /// that was never stamped. Never throws.</summary>
    private void DumpComposedStateForQsTrace()
    {
        try
        {
            var doc = document;
            var lightButton = BrowserSelector.Parse("#button").QueryAll(doc, doc.DocumentNode).FirstOrDefault();
            BrowserDebugLog.Log("qstrace", $"composed: lightDOM #button={(lightButton is null ? "null" : lightButton.Name + "#" + lightButton.Id)} shadowRoots={doc.ShadowRoots.Count} templateContents={doc.TemplateContents.Count}");
            foreach (var shadow in doc.ShadowRoots)
            {
                var host = doc.HostOf(shadow);
                var inShadow = BrowserSelector.Parse("#button").QueryAll(doc, shadow).FirstOrDefault();
                var childNames = string.Join(",", shadow.Children.Take(12).Select(c => c.Name ?? "?"));
                BrowserDebugLog.Log("qstrace", $"composed: shadow of host={(host is null ? "?" : host.Name + "#" + host.Id)} children={shadow.Children.Count} [{childNames}] #button={(inShadow is null ? "null" : inShadow.Name + "#" + inShadow.Id)}");
            }
            foreach (var content in doc.TemplateContents)
            {
                var host = doc.TemplateHostOf(content);
                var inContent = BrowserSelector.Parse("#button").QueryAll(doc, content).FirstOrDefault();
                var icons = BrowserSelector.Parse("yt-icon-button").QueryAll(doc, content).Count;
                var childNames = string.Join(",", content.Children.Take(12).Select(c => c.Name ?? "?"));
                BrowserDebugLog.Log("qstrace", $"composed: template of host={(host is null ? "?" : host.Name + "#" + host.Id)} children={content.Children.Count} [{childNames}] #button={(inContent is null ? "null" : inContent.Name + "#" + inContent.Id)} icons={icons}");
            }
            var frags = doc.Descendants(doc.DocumentNode).Where(n => n.Name == "#document-fragment").ToArray();
            foreach (var frag in frags.Take(10))
            {
                var th = doc.TemplateHostOf(frag);
                var sh = doc.HostOf(frag);
                var btn = BrowserSelector.Parse("#button").QueryAll(doc, frag).FirstOrDefault();
                var childNames = string.Join(",", frag.Children.Take(10).Select(c => c.Name ?? "?"));
                BrowserDebugLog.Log("qstrace", $"composed: fragment id={frag.Id} templateHost={(th is null ? "null" : th.Name + "#" + th.Id)} shadowHost={(sh is null ? "null" : sh.Name + "#" + sh.Id)} children={frag.Children.Count} [{childNames}] #button={(btn is null ? "null" : btn.Name + "#" + btn.Id)}");
            }
            BrowserDebugLog.Log("qstrace", $"composed: fragments reachable from document={frags.Length}");
            var iconHosts = BrowserSelector.Parse("yt-icon-button").QueryAll(doc, doc.DocumentNode);
            foreach (var icon in iconHosts.Take(6))
            {
                var sr = doc.ShadowRootOf(icon);
                var parent = icon.Parent;
                BrowserDebugLog.Log("qstrace", $"composed: iconbutton id={icon.Id} parent={(parent is null ? "null" : parent.Name + "#" + parent.Id)} shadowRoot={(sr is null ? "null" : sr.Id)} lightChildren={icon.Children.Count}");
            }
            BrowserDebugLog.Log("qstrace", $"composed: iconbuttons in light DOM={iconHosts.Count}");
            var iconNodes = doc.Descendants(doc.DocumentNode).Where(n => n.Name == "yt-icon-button").ToArray();
            foreach (var icon in iconNodes.Take(4))
            {
                var chain = new System.Collections.Generic.List<string>();
                for (var n = icon; n is not null && chain.Count < 7; n = n.Parent)
                    chain.Add(n.Name + "#" + n.Id);
                var sr2 = doc.ShadowRootOf(icon);
                BrowserDebugLog.Log("qstrace", $"composed: iconnode id={icon.Id} chain={string.Join(" <- ", chain)} shadowRoot={(sr2 is null ? "null" : sr2.Id)} children={icon.Children.Count} [{string.Join(",", icon.Children.Take(8).Select(c => c.Name ?? "?"))}]");
            }
            BrowserDebugLog.Log("qstrace", $"composed: iconnodes via Descendants={iconNodes.Length}");
            var mast = doc.Descendants(doc.DocumentNode).FirstOrDefault(n => n.Name == "ytd-masthead");
            if (mast is not null)
            {
                var sub = doc.Descendants(mast);
                var hist = string.Join(",", sub.Where(n => n.Kind == BrowserNodeKind.Element).GroupBy(n => n.Name).OrderByDescending(g => g.Count()).Take(18).Select(g => g.Key + "x" + g.Count()));
                BrowserDebugLog.Log("qstrace", $"composed: masthead id={mast.Id} descendants={sub.Count} [{hist}]");
            }
        }
        catch (Exception ex) { BrowserDebugLog.Log("qstrace", "composed dump failed: " + ex.Message); }
    }

    private IntPtr InvokeRegisteredGetter(IntPtr ctx, IntPtr receiver, string name, GetPropertyCallback impl, ReceiverBrand brand, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var brandTarget = BrandTarget(brand, receiver);
        if (brandTarget is null)
        {
            if (QsTraceEnabled)
                BrowserDebugLog.Log("qstrace", $"b#{InstanceId} member=get {name} brand={brand} REJECT");
            exception = MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        var nameRef = JSStringCreateWithUTF8CString(name);
        // DS1: every registered-member dispatch is a potential
        // post-operation boundary for the script coordinator (see
        // BeginScriptOperation) -- getters included, uniformly,
        // so the boundary has exactly one definition.
        brandTarget.Bindings.BeginScriptOperation();
        try { return impl(ctx, receiver, nameRef, out exception); }
        catch (Exception ex) { exception = MakeString(ctx, ex.Message); return JSValueMakeUndefined(ctx); }
        finally { JSStringRelease(nameRef); brandTarget.Bindings.EndScriptOperation(); }
    }

    private bool InvokeRegisteredSetter(IntPtr ctx, IntPtr receiver, string name, SetPropertyCallback impl, ReceiverBrand brand, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var brandTarget = BrandTarget(brand, receiver);
        if (brandTarget is null)
        {
            if (QsTraceEnabled)
                BrowserDebugLog.Log("qstrace", $"b#{InstanceId} member=set {name} brand={brand} REJECT");
            exception = MakeNamedError("TypeError", "Illegal invocation");
            return true;
        }
        var nameRef = JSStringCreateWithUTF8CString(name);
        brandTarget.Bindings.BeginScriptOperation();
        try { return impl(ctx, receiver, nameRef, value, out exception); }
        catch (Exception ex) { exception = MakeString(ctx, ex.Message); return true; }
        finally { JSStringRelease(nameRef); brandTarget.Bindings.EndScriptOperation(); }
    }

    private IntPtr InvokeRegisteredMethod(IntPtr ctx, IntPtr function, IntPtr receiver, CallAsFunctionCallback impl, ReceiverBrand brand, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var brandTarget = BrandTarget(brand, receiver);
        if (brandTarget is null)
        {
            if (QsTraceEnabled)
            {
                var arg0 = count >= 1 && JSValueIsString(ctx, ReadArg(arguments, 0)) ? ToManagedString(ctx, ReadArg(arguments, 0)) : "<none>";
                if (arg0.Length > 80) arg0 = arg0.Substring(0, 80);
                BrowserDebugLog.Log("qstrace", $"b#{InstanceId} member={impl.Method.Name} brand={brand} REJECT arg0={arg0}");
                if (SafeTargetOf(receiver) is null)
                {
                    BrowserDebugLog.Log("qstrace", "foreign receiver: " + DescribeForeignReceiver(receiver));
                    if (impl.Method.Name == "CallQuerySelector")
                        DumpComposedStateForQsTrace();
                }
            }
            exception = MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        brandTarget.Bindings.BeginScriptOperation();
        try { return impl(ctx, function, receiver, count, arguments, out exception); }
        catch (Exception ex) { exception = MakeString(ctx, ex.Message); return JSValueMakeUndefined(ctx); }
        finally { brandTarget.Bindings.EndScriptOperation(); }
    }

    /// <summary>Defines migrated operations as real own data
    /// properties of the interface prototype: a genuine function
    /// object (JSObjectMakeFunctionWithCallback via
    /// MakeRegisteredFunction, correct name and Web IDL length),
    /// stored with attribute set 0 (writable / enumerable /
    /// configurable -- the Web IDL shape), dispatching through a
    /// brand-validating adapter to the existing implementation.</summary>
    private void DefineRegisteredMethods(IntPtr prototype, ReceiverBrand brand, params (string Name, CallAsFunctionCallback Call, int Length)[] members)
    {
        foreach (var (name, call, length) in members)
        {
            var impl = call;
            var memberBrand = brand;
            CallAsFunctionCallback adapter = (c, fn, self, n, args, out ex) => InvokeRegisteredMethod(c, fn, self, impl, memberBrand, n, args, out ex);
            registeredAdapters.Add(adapter);
            SetProp(prototype, name, MakeRegisteredFunction(name, adapter, length));
        }
    }

    /// <summary>Defines migrated attributes as real own accessor
    /// properties of the interface prototype (enumerable,
    /// configurable -- the Web IDL shape), the getter/setter being
    /// genuine function objects dispatching through
    /// brand-validating adapters to the existing implementations.</summary>
    private void DefineRegisteredAccessors(IntPtr prototype, ReceiverBrand brand, params (string Name, GetPropertyCallback? Get, SetPropertyCallback? Set)[] members)
    {
        foreach (var (name, get, set) in members)
        {
            IntPtr getterFn = IntPtr.Zero, setterFn = IntPtr.Zero;
            if (get is not null)
            {
                var impl = get;
                var memberBrand = brand;
                var memberName = name;
                CallAsFunctionCallback adapter = (c, fn, self, n, args, out ex) => InvokeRegisteredGetter(c, self, memberName, impl, memberBrand, out ex);
                registeredAdapters.Add(adapter);
                getterFn = MakeRegisteredFunction(name, adapter, 0);
            }
            if (set is not null)
            {
                var impl = set;
                var memberBrand = brand;
                var memberName = name;
                CallAsFunctionCallback adapter = (c, fn, self, n, args, out ex) =>
                {
                    InvokeRegisteredSetter(c, self, memberName, impl, memberBrand, n >= 1 ? ReadArg(args, 0) : JSValueMakeUndefined(c), out ex);
                    return JSValueMakeUndefined(c);
                };
                registeredAdapters.Add(adapter);
                setterFn = MakeRegisteredFunction(name, adapter, 1);
            }
            DefineAccessor(prototype, name, getterFn, setterFn);
        }
    }

    private void DefineAccessor(IntPtr prototype, string name, IntPtr getter, IntPtr setter)
    {
        if (accessorDefineHelper == IntPtr.Zero)
            accessorDefineHelper = EvaluateFunction("((function (p, n, g, s) { var d = { enumerable: true, configurable: true }; if (g !== undefined) d.get = g; if (s !== undefined) d.set = s; Object.defineProperty(p, n, d); }))");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 4);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, prototype);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, MakeString(context, name));
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 2, getter == IntPtr.Zero ? JSValueMakeUndefined(context) : getter);
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 3, setter == IntPtr.Zero ? JSValueMakeUndefined(context) : setter);
            JSObjectCallAsFunction(context, accessorDefineHelper, JSContextGetGlobalObject(context), 4, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Splices an interface prototype into a wrapper
    /// class's chain: the class's own prototype object (read off a
    /// throwaway instance) is re-prototyped onto the interface
    /// prototype. The A3.3 probe (16/16 against the certified JSC)
    /// measured that this preserves the class's static tables and
    /// the parentClass table for instances -- the tables are
    /// consulted as the instance's own slot ahead of the chain --
    /// while instances gain genuine lookup through the interface
    /// prototypes. This is the operation InstallRealmInfrastructure
    /// performs on the EventTarget class prototype, generalized to
    /// classes with non-empty tables. A name REMOVED from a class
    /// table then resolves through the spliced chain; a name left
    /// in a table still shadows the chain (also probe-measured),
    /// which is why migration removes each migrated name from its
    /// table in the same change.</summary>
    private void SpliceClassPrototype(IntPtr jsClass, IntPtr interfacePrototype)
    {
        var probe = JSObjectMake(context, jsClass, IntPtr.Zero);
        var classPrototype = JSObjectGetPrototype(context, probe);
        JSObjectSetPrototype(context, classPrototype, interfacePrototype);
          RootSplicedClassPrototype(classPrototype);
    }

    /// <summary>A standalone EventTarget (new EventTarget()): its
    /// only state is its listener-bucket key in the one registry,
    /// unique per instance.</summary>
    private sealed class EventTargetState(DomBindings bindings, string key)
    {
        public DomBindings Bindings = bindings;
        public string Key = key;
        public IntPtr Object;
    }

    private static EventTargetState? EventTargetStateOf(IntPtr obj)
    {
        try { var priv = JSObjectGetPrivate(obj); return priv == IntPtr.Zero ? null : (EventTargetState)GCHandle.FromIntPtr(priv).Target!; }
        catch (InvalidCastException) { return null; }
    }

    /// <summary>The host half of the EventTarget constructor: a
    /// class instance carrying only its listener-bucket identity.
    /// A derived construction (class X extends EventTarget) passes
    /// its own constructor as new.target; the instance then takes
    /// the derived prototype, mirroring native class semantics —
    /// the derived prototype chains to EventTarget.prototype, so
    /// the migrated members still resolve through it.</summary>
    private IntPtr ConstructEventTargetFromHost(IntPtr ctx, IntPtr[] args)
    {
        var state = new EventTargetState(this, "#et-" + Guid.NewGuid().ToString("N"));
        var obj = JSObjectMake(context, eventTargetClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        state.Object = obj;
        if (args.Length >= 1 && JSValueIsObject(ctx, args[0]))
        {
            var own = GetNamedProp(ctx, JSContextGetGlobalObject(ctx), "EventTarget");
            if (args[0] != own)
            {
                var proto = GetNamedProp(ctx, args[0], "prototype");
                if (proto != IntPtr.Zero && JSValueIsObject(ctx, proto)) JSObjectSetPrototype(context, obj, proto);
            }
        }
        return obj;
    }

    /// <summary>The bindings instance owning a context, for the
    /// static native callbacks whose receiver carries no private
    /// data (the global object above all).</summary>
    private static DomBindings? BindingsForContext(IntPtr ctx)
    {
        lock (microtaskGate)
            return microtaskBindings.TryGetValue(ctx, out var weak) && weak.TryGetTarget(out var bindings) ? bindings : null;
    }

    // ---- window platform surface (web-platform API programme, slice 1) ------
    //
    // self, atob/btoa, crypto (OS randomness + SHA digests),
    // performance entries (mark/measure), and the interface
    // constructors (EventTarget, Node, Element, HTMLElement,
    // Document, Event, CustomEvent) whose absence was the first
    // causal failure on Tom's Hardware and NVIDIA's scripts.

    private void InstallWindowPlatform()
    {
        var global = JSContextGetGlobalObject(context);
        SetGlobal("__nctConstructHTMLElement", MakeHostFunction("constructHTMLElementHost"));
        SetGlobal("self", global);
        SetGlobal("atob", MakeHostFunction("base64.atob"));
        SetGlobal("btoa", MakeHostFunction("base64.btoa"));
        InstallStructuredClone();
        InstallTraversal();
        InstallMessageChannel();

        var cryptoClass = CreateClass("NctCrypto", [], []);
        var crypto = JSObjectMake(context, cryptoClass, IntPtr.Zero);
        SetProp(crypto, "getRandomValues", MakeHostFunction("crypto.getRandomValues"));
        SetProp(crypto, "randomUUID", MakeHostFunction("crypto.randomUUID"));
        var subtleClass = CreateClass("NctSubtleCrypto", [], []);
        var subtle = JSObjectMake(context, subtleClass, IntPtr.Zero);
        SetProp(subtle, "digest", MakeHostFunction("crypto.digest"));
        SetProp(crypto, "subtle", subtle);
        SetGlobal("crypto", crypto);

        InstallInterfaces();
        InstallCustomElements();
        InstallTextBlobAndFile();
        InstallXhrAndFormData();
        InstallGeometryAndObservers();
    }

    // Iteration protocols for the collection classes. Chrome
    // measurement (Chrome for Testing 158, recorded in
    // tasks-lists/youtube-capability-programme.md): the
    // collection prototypes hold the realm's OWN Array iteration
    // functions -- DOMTokenList.prototype.values ===
    // Array.prototype.values (identity, not a wrapper), NodeList
    // likewise, HTMLCollection.prototype[Symbol.iterator] ===
    // Array.prototype.values, NamedNodeMap likewise, and forEach
    // === Array.prototype.forEach where present -- so the
    // iterators are genuine ArrayIterators over the list object,
    // which is what produces Chrome's index-based live mutation
    // semantics (an appended item is visited; removing the
    // visited item skips the next) and its generic receiver
    // behaviour (no brand check: null/undefined receivers throw
    // the Array TypeError, a plain array-like iterates its
    // length/indices). The surface matrix per Web IDL + Chrome:
    // DOMTokenList and NodeList get values/keys/entries/forEach
    // + Symbol.iterator (=== values); HTMLCollection and
    // NamedNodeMap get Symbol.iterator ONLY. The intrinsics are
    // captured here, at realm initialization, before any page
    // script can patch Array.prototype; each collection class
    // serves live length + indexed access from its native
    // storage, so the shared ArrayIterator stepping is live for
    // DOMTokenList / childNodes / HTMLCollection / NamedNodeMap
    // and static for querySelectorAll NodeLists (whose storage
    // is a creation-time snapshot). This is the one shared
    // indexed-iteration abstraction: (current length, indexed
    // value, position) read from the native collection storage.
    // The Symbol.toStringTag definitions below are the spec
    // surface; note the engine ALSO synthesizes an own
    // @@toStringTag on callback-class objects from the C class
    // name (Object.prototype.toString on any NCT host object
    // reads "[object <class name>]" -- NctElement, NctDocument),
    // so the four collection classes are named after their
    // interfaces (DOMTokenList / NodeList / HTMLCollection /
    // NamedNodeMap), which makes their Object.prototype.toString
    // results match Chrome exactly.
    private void InstallCollectionIteration()
    {
        var arrayPrototype = EvaluateFunction("(Array.prototype)");
        arrayValuesIntrinsic = GetNamedProp(context, arrayPrototype, "values");
        arrayKeysIntrinsic = GetNamedProp(context, arrayPrototype, "keys");
        arrayEntriesIntrinsic = GetNamedProp(context, arrayPrototype, "entries");
        arrayForEachIntrinsic = GetNamedProp(context, arrayPrototype, "forEach");
        JSValueProtect(context, arrayValuesIntrinsic);
        JSValueProtect(context, arrayKeysIntrinsic);
        JSValueProtect(context, arrayEntriesIntrinsic);
        JSValueProtect(context, arrayForEachIntrinsic);
        SpliceClassPrototype(classListClass, domTokenListPrototype);
        SpliceClassPrototype(nodeListClass, nodeListPrototype);
        SpliceClassPrototype(liveCollectionClass, htmlCollectionPrototype);
        SpliceClassPrototype(namedNodeMapClass, namedNodeMapPrototype);
        foreach (var proto in new[] { domTokenListPrototype, nodeListPrototype })
        {
            SetProp(proto, "values", arrayValuesIntrinsic);
            SetProp(proto, "keys", arrayKeysIntrinsic);
            SetProp(proto, "entries", arrayEntriesIntrinsic);
            SetProp(proto, "forEach", arrayForEachIntrinsic);
            DefineSymbolProperty(proto, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        }
        DefineSymbolProperty(htmlCollectionPrototype, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        DefineSymbolProperty(namedNodeMapPrototype, "Symbol.iterator", arrayValuesIntrinsic, writable: true, enumerable: false);
        DefineSymbolProperty(domTokenListPrototype, "Symbol.toStringTag", MakeString(context, "DOMTokenList"), writable: false, enumerable: false);
        DefineSymbolProperty(nodeListPrototype, "Symbol.toStringTag", MakeString(context, "NodeList"), writable: false, enumerable: false);
        DefineSymbolProperty(htmlCollectionPrototype, "Symbol.toStringTag", MakeString(context, "HTMLCollection"), writable: false, enumerable: false);
        DefineSymbolProperty(namedNodeMapPrototype, "Symbol.toStringTag", MakeString(context, "NamedNodeMap"), writable: false, enumerable: false);
    }

    private void DefineSymbolProperty(IntPtr obj, string symbolExpression, IntPtr value, bool writable, bool enumerable)
    {
        if (symbolDefineHelper == IntPtr.Zero)
            symbolDefineHelper = EvaluateFunction("(function (o, s, v, w, e) { Object.defineProperty(o, s, { value: v, writable: w, enumerable: e, configurable: true }); })");
        var symbol = EvaluateFunction("(" + symbolExpression + ")");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * 5);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, obj);
            Marshal.WriteIntPtr(buffer, IntPtr.Size, symbol);
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 2, value);
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 3, JSValueMakeBoolean(context, writable));
            Marshal.WriteIntPtr(buffer, IntPtr.Size * 4, JSValueMakeBoolean(context, enumerable));
            JSObjectCallAsFunction(context, symbolDefineHelper, JSContextGetGlobalObject(context), 5, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>The Node interface's WebIDL constants (nodeType
    /// discriminants). Frameworks and polyfills branch on them
    /// constantly -- the webcomponents bundle's composed-tree walk
    /// tests node.nodeType === Node.ELEMENT_NODE for every node, so
    /// with the constants absent (undefined) every comparison
    /// misclassifies: real elements fail the === test (the composed
    /// querySelector search finds nothing) and the polyfill's own
    /// root objects, whose nodeType is also undefined, pass the !==
    /// guard into code that calls getAttribute on them (the emulated
    /// shadow-root append throws). Installed on the interface object
    /// and the interface prototype with the WebIDL constant
    /// descriptor (read-only, enumerable, non-configurable), so
    /// instances read them through the prototype chain.</summary>
    private void InstallNodeConstants()
    {
        RunScript("""
            (function () {
              var values = {
                ELEMENT_NODE: 1, ATTRIBUTE_NODE: 2, TEXT_NODE: 3,
                CDATA_SECTION_NODE: 4, ENTITY_REFERENCE_NODE: 5, ENTITY_NODE: 6,
                PROCESSING_INSTRUCTION_NODE: 7, COMMENT_NODE: 8, DOCUMENT_NODE: 9,
                DOCUMENT_TYPE_NODE: 10, DOCUMENT_FRAGMENT_NODE: 11, NOTATION_NODE: 12
              };
              var descriptors = {};
              for (var name in values)
                descriptors[name] = { value: values[name], writable: false, enumerable: true, configurable: false };
              Object.defineProperties(Node, descriptors);
              Object.defineProperties(Node.prototype, descriptors);
            })()
            """);
    }

    private void InstallInterfaces()
    {
        SetGlobal("postMessage", MakeHostFunction("windowPostMessage"));
        SetGlobal("matchMedia", MakeHostFunction("matchMedia"));
        SetGlobal("__nctConstructEvent", MakeHostFunction("constructEventHost"));
        SetGlobal("__nctConstructPromiseRejectionEvent", MakeHostFunction("constructPromiseRejectionEvent"));
        SetGlobal("__nctConstructText", MakeHostFunction("constructTextHost"));
        SetGlobal("__nctConstructComment", MakeHostFunction("constructCommentHost"));
        var eventTargetPrototype = InstallEventTargetInterface();
        nodePrototype = MakeInterface("Node", eventTargetPrototype, InterfaceKind.Illegal);
        InstallNodeConstants();
        elementPrototype = MakeInterface("Element", nodePrototype, InterfaceKind.Illegal);
        htmlElementPrototype = MakeInterface("HTMLElement", elementPrototype, InterfaceKind.HtmlElement);
        documentPrototype = MakeInterface("Document", nodePrototype, InterfaceKind.Illegal);
        documentTypePrototype = MakeInterface("DocumentType", nodePrototype, InterfaceKind.Illegal);
        templateElementPrototype = MakeInterface("HTMLTemplateElement", htmlElementPrototype, InterfaceKind.Illegal);
        documentFragmentPrototype = MakeInterface("DocumentFragment", nodePrototype, InterfaceKind.Illegal);
        // CharacterData's prototype parent is Element.prototype,
        // not Node.prototype (a recorded inversion): character-data
        // wrappers splice onto CharacterData.prototype (see
        // InstallMigratedMembers), and they must keep resolving the
        // Element surface they reach today through the shared
        // element class -- frameworks call Element members on
        // comment nodes (the section-145 lesson). instanceof is
        // hasInstance-based, not chain-based, so the inversion
        // does not leak there.
        characterDataPrototype = MakeInterface("CharacterData", elementPrototype, InterfaceKind.Illegal);
        var textPrototype = MakeInterface("Text", nodePrototype, InterfaceKind.Text);
        MakeInterface("Comment", nodePrototype, InterfaceKind.Comment);
        // Tranche 4 (missing-interface census): the two character-data
        // kinds the ShadyDOM patch table patches unconditionally. The
        // DOM model has no CDATA or processing-instruction node kind
        // (BrowserNodeKind is Document / Element / Text / Comment),
        // so these are patchable interface shells whose instanceof is
        // never true for an engine node - recorded in the ledger.
        MakeInterface("CDATASection", textPrototype, InterfaceKind.Illegal);
        MakeInterface("ProcessingInstruction", characterDataPrototype, InterfaceKind.Illegal);
        // Referenced by the kevlar build family: window.Range is
        // read on a deferred path in the downloaded build, and the
        // build served in the tranche-4 close-out (dj9j8Ua1l2Y)
        // references the bare global during evaluation - script 27
        // died on it after this tranche's first attempt. Shells
        // only: no createRange and no boundary-point machinery
        // exist yet (interface-present, range-machinery-absent in
        // the ledger).
        var abstractRangePrototype = MakeInterface("AbstractRange", IntPtr.Zero, InterfaceKind.Illegal);
        MakeInterface("Range", abstractRangePrototype, InterfaceKind.Illegal);
        domTokenListPrototype = MakeInterface("DOMTokenList", IntPtr.Zero, InterfaceKind.Illegal);
        nodeListPrototype = MakeInterface("NodeList", IntPtr.Zero, InterfaceKind.Illegal);
        htmlCollectionPrototype = MakeInterface("HTMLCollection", IntPtr.Zero, InterfaceKind.Illegal);
        namedNodeMapPrototype = MakeInterface("NamedNodeMap", IntPtr.Zero, InterfaceKind.Illegal);
        InstallCollectionIteration();
        var eventPrototype = MakeInterface("Event", IntPtr.Zero, InterfaceKind.Event);
        MakeInterface("CustomEvent", eventPrototype, InterfaceKind.CustomEvent);
        MakeInterface("PromiseRejectionEvent", eventPrototype, InterfaceKind.PromiseRejectionEvent);
        var uiEventPrototype = MakeInterface("UIEvent", eventPrototype, InterfaceKind.UIEvent);
        var mouseEventPrototype = MakeInterface("MouseEvent", uiEventPrototype, InterfaceKind.MouseEvent);
        MakeInterface("PointerEvent", mouseEventPrototype, InterfaceKind.PointerEvent);
        MakeInterface("KeyboardEvent", uiEventPrototype, InterfaceKind.KeyboardEvent);
        MakeInterface("FocusEvent", uiEventPrototype, InterfaceKind.FocusEvent);
        MakeInterface("WheelEvent", mouseEventPrototype, InterfaceKind.WheelEvent);
        MakeInterface("InputEvent", uiEventPrototype, InterfaceKind.InputEvent);
        MakeInterface("CompositionEvent", uiEventPrototype, InterfaceKind.CompositionEvent);
        MakeInterface("AnimationEvent", eventPrototype, InterfaceKind.AnimationEvent);
        MakeInterface("MediaQueryList", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("MediaQueryListEvent", eventPrototype, InterfaceKind.MediaQueryListEvent);
        InstallElementInterfaces();
        InstallDOMException();
        InstallCssNamespace();
        InstallWindowInterface(eventTargetPrototype);
        InstallMigratedMembers();
    }

    /// <summary>A3.3: the descriptor migration proper. Every member
    /// below is defined as a real own descriptor on its
    /// authoritative interface prototype (the general registry),
    /// dispatching to the SAME managed implementation that served
    /// it from the class tables until this tranche, behind the
    /// brand adapter; the corresponding names were removed from
    /// the class tables in the same change (a table name shadows
    /// the chain -- probe-measured), so lookup now genuinely
    /// traverses the prototypes and a page patch of a prototype
    /// member governs lookup (the A2 acceptance shape, generalized).
    /// Groups follow the brief: (1) Node traversal, (2) Node
    /// mutation, (3) Element traversal, (4) Element attributes,
    /// (5) Document operations, (6) HTMLElement base -- plus the
    /// DocumentFragment (ParentNode) surface the shadow chain
    /// needs, HTMLTemplateElement.innerHTML, and Node.isConnected
    /// (beyond the 71 saves: the polyfill extracts that getter
    /// when present, inventory Table 2). Document creation members
    /// stay table-served (no creation member is in the inventory's
    /// Document saves); detached documents are not migrated (their
    /// class is not spliced and their table is untouched).</summary>
    private void InstallMigratedMembers()
    {
        // (1) Node traversal.
        DefineRegisteredAccessors(nodePrototype, ReceiverBrand.Node,
            ("parentNode", GetParentNode, null),
            ("parentElement", GetParentElement, null),
            ("firstChild", GetFirstChild, null),
            ("lastChild", GetLastChild, null),
            ("previousSibling", GetPreviousSibling, null),
            ("nextSibling", GetNextSibling, null),
            ("childNodes", GetChildNodes, null),
            ("textContent", GetTextContent, SetTextContent),
            ("isConnected", GetIsConnected, null));
        // (2) Node mutation.
        DefineRegisteredMethods(nodePrototype, ReceiverBrand.Node,
            ("appendChild", CallAppendChild, 1),
            ("insertBefore", CallInsertBefore, 2),
            ("removeChild", CallRemoveChild, 1),
            ("replaceChild", CallReplaceChild, 2),
            ("cloneNode", CallCloneNode, 0),
            ("contains", CallContains, 1));
        // (3) Element traversal.
        DefineRegisteredAccessors(elementPrototype, ReceiverBrand.Node,
            ("children", GetChildren, null),
            ("firstElementChild", GetFirstElementChild, null),
            ("lastElementChild", GetLastElementChild, null),
            ("childElementCount", GetChildElementCount, null),
            ("previousElementSibling", GetPreviousElementSibling, null),
            ("nextElementSibling", GetNextElementSibling, null),
            ("attributes", getAttributes, null),
            ("innerHTML", GetInnerHTML, SetInnerHTML),
            ("className", GetClassName, SetClassName));
        // (4) Element attributes, ParentNode mutation, focus/blur.
        DefineRegisteredMethods(elementPrototype, ReceiverBrand.Node,
            ("getAttribute", CallGetAttribute, 1),
            ("setAttribute", CallSetAttribute, 2),
            ("hasAttribute", CallHasAttribute, 1),
            ("hasAttributes", CallHasAttributes, 0),
            ("removeAttribute", CallRemoveAttribute, 1),
            ("toggleAttribute", CallToggleAttribute, 1),
            ("querySelector", CallQuerySelector, 1),
            ("querySelectorAll", CallQuerySelectorAll, 1),
            ("append", CallAppend, 0),
            ("prepend", CallPrepend, 0),
            ("replaceChildren", CallReplaceChildren, 0),
            ("focus", CallFocus, 0),
            ("blur", CallBlur, 0));
        // Element.matches: the strict Element brand (see
        // BrandTarget). Registered on the Element prototype, where
        // prototype-capturing consumers read it.
        DefineRegisteredMethods(elementPrototype, ReceiverBrand.ElementStrict,
            ("matches", CallMatches, 1));
        // (5) Document operations.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("children", GetChildren, null),
            ("firstElementChild", GetFirstElementChild, null),
            ("lastElementChild", GetLastElementChild, null),
            ("childElementCount", GetChildElementCount, null),
            ("activeElement", GetActiveElement, null));
        DefineRegisteredMethods(documentPrototype, ReceiverBrand.Document,
            ("importNode", CallImportNode, 1),
            ("getElementById", CallGetElementById, 1),
            ("querySelector", CallQuerySelector, 1),
            ("querySelectorAll", CallQuerySelectorAll, 1),
            ("append", CallAppend, 0),
            ("prepend", CallPrepend, 0),
            ("replaceChildren", CallReplaceChildren, 0),
            ("elementFromPoint", CallElementFromPoint, 2),
            ("elementsFromPoint", CallElementsFromPoint, 2));
        // DocumentFragment: the ParentNode surface, reached by
        // shadow roots through the spliced shadow chain.
        DefineRegisteredAccessors(documentFragmentPrototype, ReceiverBrand.Fragment,
            ("children", GetChildren, null),
            ("firstElementChild", GetFirstElementChild, null),
            ("lastElementChild", GetLastElementChild, null),
            ("childElementCount", GetChildElementCount, null));
        DefineRegisteredMethods(documentFragmentPrototype, ReceiverBrand.Fragment,
            ("querySelector", CallQuerySelector, 1),
            ("querySelectorAll", CallQuerySelectorAll, 1),
            ("append", CallAppend, 0),
            ("prepend", CallPrepend, 0),
            ("replaceChildren", CallReplaceChildren, 0));
        // (6) HTMLElement base: the inventory's duplicate saves
        // (parentElement, contains, children, innerHTML, className,
        // focus, blur) get their own descriptors here, so a lookup
        // starting at HTMLElement.prototype -- and the polyfill's
        // saves against it -- meet real members.
        DefineRegisteredAccessors(htmlElementPrototype, ReceiverBrand.Node,
            ("parentElement", GetParentElement, null),
            ("children", GetChildren, null),
            ("innerHTML", GetInnerHTML, SetInnerHTML),
            ("className", GetClassName, SetClassName));
        DefineRegisteredMethods(htmlElementPrototype, ReceiverBrand.Node,
            ("contains", CallContains, 1),
            ("focus", CallFocus, 0),
            ("blur", CallBlur, 0));
        // HTMLTemplateElement.innerHTML (one inventory save).
        DefineRegisteredAccessors(templateElementPrototype, ReceiverBrand.Node,
            ("innerHTML", GetInnerHTML, SetInnerHTML));
        // (7) HTMLScriptElement (DS1): the genuine interface
        // surface, registered on the interface prototype under
        // the ScriptElement brand -- before DS1 the prototype
        // carried no own members at all and was not in a script
        // element's chain (the DS1 step-0 census). src reuses the
        // shared table implementation (the same reflection,
        // reached through the brand-validating adapter now that
        // the dedicated class's table omits the name). integrity
        // is attribute reflection only: no SRI enforcement
        // exists anywhere in the fetch pipeline, and none is
        // implied by the surface (recorded DS1 scope).
        DefineRegisteredAccessors(scriptElementPrototype, ReceiverBrand.ScriptElement,
            ("src", GetSrc, SetSrc),
            ("async", GetScriptAsync, SetScriptAsync),
            ("defer", GetScriptDefer, SetScriptDefer),
            ("type", GetScriptType, SetScriptType),
            ("text", GetScriptText, SetScriptText),
            ("crossOrigin", GetScriptCrossOrigin, SetScriptCrossOrigin),
            ("referrerPolicy", GetScriptReferrerPolicy, SetScriptReferrerPolicy),
            ("integrity", GetScriptIntegrity, SetScriptIntegrity),
            ("noModule", GetScriptNoModule, SetScriptNoModule),
            ("onload", GetScriptOnload, SetScriptOnload),
            ("onerror", GetScriptOnerror, SetScriptOnerror));
        // (8) CharacterData (guide-400/home-feed diagnosis):
        // data and length, the CharacterData members the shared
        // element table used to claim for every node, registered
        // here on their authoritative prototype under the
        // CharacterData brand. Text and comment wrappers reach
        // them through the dedicated character-data class,
        // spliced below.
        DefineRegisteredAccessors(characterDataPrototype, ReceiverBrand.CharacterData,
            ("data", GetData, SetData),
            ("length", GetDataLength, null));
        // document.currentScript (DS1): the coordinator-owned
        // stack's top, or null outside classic script execution.
        DefineRegisteredAccessors(documentPrototype, ReceiverBrand.Document,
            ("currentScript", GetCurrentScript, null));
        // The splices: element and document wrappers now resolve
        // through the interface prototypes. The shadow wrapper
        // class splices in InstallCustomElements (its class is
        // created there, after this runs).
        SpliceClassPrototype(elementClass, elementPrototype);
        SpliceClassPrototype(documentClass, documentPrototype);
        SpliceClassPrototype(scriptElementClass, scriptElementPrototype);
        SpliceClassPrototype(characterDataClass, characterDataPrototype);
    }

    /// <summary>Installs the EventTarget interface from the
    /// registry (Agenda A, A2): the constructor is an evaluated JS
    /// function — typeof "function", the correct name — returning
    /// the host-built class instance, the shape the Event family
    /// already uses; its prototype property IS the authoritative
    /// class prototype built in InstallRealmInfrastructure. No
    /// Symbol.hasInstance predicate is installed for EventTarget:
    /// genuine inheritance covers instanceof for every EventTarget
    /// in this realm (node, document, detached-document and MQL
    /// wrappers chain through their classes' parentClass; the
    /// global chains through the adopted Window prototype;
    /// standalone instances are made with the class itself). The
    /// hasInstance compensation remains for the interfaces A3 has
    /// not migrated yet — the rule is per interface.</summary>
    private IntPtr InstallEventTargetInterface()
    {
        SetGlobal("__nctConstructEventTarget", MakeHostFunction("constructEventTarget"));
        var ctor = EvaluateFunction("(function EventTarget() { return __nctConstructEventTarget(new.target); })");
        interfaceNames[ctor] = "EventTarget";
        InstallInterfaceIdentity(ctor, eventTargetPrototype);
        SetGlobal("EventTarget", ctor);
        return eventTargetPrototype;
    }

    // ---- tranche 4: census interfaces ----------------------------------
    // Everything in this block exists because the Part A census of the
    // served YouTube bundles showed a reference NCT did not satisfy
    // (tasks-lists/youtube-capability-programme.md, tranche 4). The
    // exposure depth per interface follows the census: real tag-backed
    // interfaces for element kinds the engine creates, shells where a
    // bundle only patches or names the global, and per-interface
    // deviations recorded in the ledger.

    /// <summary>The HTML element interface for each tag name the
    /// engine creates, keyed by interface name. HTMLTemplateElement
    /// is deliberately absent: it predates the table and its
    /// instanceof arm resolves through IsTemplateElement.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> TagInterfaces = new Dictionary<string, string[]>
    {
        ["HTMLAnchorElement"] = ["a"],
        ["HTMLAreaElement"] = ["area"],
        ["HTMLAudioElement"] = ["audio"],
        ["HTMLBRElement"] = ["br"],
        ["HTMLBaseElement"] = ["base"],
        ["HTMLBodyElement"] = ["body"],
        ["HTMLButtonElement"] = ["button"],
        ["HTMLCanvasElement"] = ["canvas"],
        ["HTMLDListElement"] = ["dl"],
        ["HTMLDataElement"] = ["data"],
        ["HTMLDataListElement"] = ["datalist"],
        ["HTMLDetailsElement"] = ["details"],
        ["HTMLDialogElement"] = ["dialog"],
        ["HTMLDivElement"] = ["div"],
        ["HTMLEmbedElement"] = ["embed"],
        ["HTMLFieldSetElement"] = ["fieldset"],
        ["HTMLFormElement"] = ["form"],
        ["HTMLHRElement"] = ["hr"],
        ["HTMLHeadElement"] = ["head"],
        ["HTMLHeadingElement"] = ["h1", "h2", "h3", "h4", "h5", "h6"],
        ["HTMLHtmlElement"] = ["html"],
        ["HTMLIFrameElement"] = ["iframe"],
        ["HTMLImageElement"] = ["img"],
        ["HTMLInputElement"] = ["input"],
        ["HTMLLIElement"] = ["li"],
        ["HTMLLabelElement"] = ["label"],
        ["HTMLLegendElement"] = ["legend"],
        ["HTMLLinkElement"] = ["link"],
        ["HTMLMapElement"] = ["map"],
        ["HTMLMediaElement"] = ["audio", "video"],
        ["HTMLMenuElement"] = ["menu"],
        ["HTMLMetaElement"] = ["meta"],
        ["HTMLMeterElement"] = ["meter"],
        ["HTMLModElement"] = ["ins", "del"],
        ["HTMLOListElement"] = ["ol"],
        ["HTMLObjectElement"] = ["object"],
        ["HTMLOptGroupElement"] = ["optgroup"],
        ["HTMLOptionElement"] = ["option"],
        ["HTMLOutputElement"] = ["output"],
        ["HTMLParagraphElement"] = ["p"],
        ["HTMLParamElement"] = ["param"],
        ["HTMLPictureElement"] = ["picture"],
        ["HTMLPreElement"] = ["pre"],
        ["HTMLProgressElement"] = ["progress"],
        ["HTMLQuoteElement"] = ["blockquote", "q"],
        ["HTMLScriptElement"] = ["script"],
        ["HTMLSelectElement"] = ["select"],
        ["HTMLSlotElement"] = ["slot"],
        ["HTMLSourceElement"] = ["source"],
        ["HTMLSpanElement"] = ["span"],
        ["HTMLStyleElement"] = ["style"],
        ["HTMLTableCaptionElement"] = ["caption"],
        ["HTMLTableCellElement"] = ["td", "th"],
        ["HTMLTableColElement"] = ["col", "colgroup"],
        ["HTMLTableElement"] = ["table"],
        ["HTMLTableRowElement"] = ["tr"],
        ["HTMLTableSectionElement"] = ["tbody", "thead", "tfoot"],
        ["HTMLTextAreaElement"] = ["textarea"],
        ["HTMLTimeElement"] = ["time"],
        ["HTMLTitleElement"] = ["title"],
        ["HTMLTrackElement"] = ["track"],
        ["HTMLUListElement"] = ["ul"],
        ["HTMLVideoElement"] = ["video"],
    };

    private static readonly HashSet<string> KnownHtmlTags =
        new(TagInterfaces.Values.SelectMany(tags => tags).Concat(["template"]));

    private void InstallElementInterfaces()
    {
        var mediaPrototype = MakeInterface("HTMLMediaElement", htmlElementPrototype, InterfaceKind.Illegal);
        foreach (var name in TagInterfaces.Keys)
        {
            if (name is "HTMLMediaElement") continue;
            var parent = name is "HTMLAudioElement" or "HTMLVideoElement" ? mediaPrototype : htmlElementPrototype;
            var prototype = MakeInterface(name, parent, InterfaceKind.Illegal);
            // DS1: the script interface prototype is captured --
            // InstallMigratedMembers registers the genuine
            // members on it and splices the dedicated class.
            if (name is "HTMLScriptElement") scriptElementPrototype = prototype;
        }
        MakeInterface("HTMLUnknownElement", htmlElementPrototype, InterfaceKind.Illegal);
        // Referenced by the kevlar build's decorator metadata only;
        // the engine has no fenced-frame element kind, so this is a
        // shell: <fencedframe> elements resolve to HTMLUnknownElement
        // and instanceof HTMLFencedFrameElement is never true.
        MakeInterface("HTMLFencedFrameElement", htmlElementPrototype, InterfaceKind.Illegal);
    }

    /// <summary>An element is HTMLUnknownElement when it is an HTML
    /// element whose tag is in no known interface's tag set and is
    /// not a valid (actual or potential) custom element name - the
    /// HTML standard's create-an-element rule.</summary>
    private bool IsHtmlUnknownElement(BrowserDocument.Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is null || InSvgSubtree(node)) return false;
        if (node.Namespace is not (null or "http://www.w3.org/1999/xhtml")) return false;
        if (KnownHtmlTags.Contains(node.Name)) return false;
        if (IsValidCustomElementName(node.Name)) return false;
        if (customizedElements.ContainsKey(node.Id)) return false;
        return true;
    }

    private void InstallWindowInterface(IntPtr eventTargetPrototype)
    {
        // The Window interface object: its prototype IS the adopted
        // prototype — the global object class's own prototype
        // object, re-chained to EventTarget.prototype in
        // InstallRealmInfrastructure (Agenda A, A1). The global's
        // chain is therefore global -> Window.prototype ->
        // EventTarget.prototype -> Object.prototype, and natives
        // saved from EventTarget.prototype read back through
        // window, which is the read-back the ShadyDOM installer's
        // Gb() performs. The tranche-4 blocker (an immutable global
        // [[Prototype]] with no Window position in the chain) is
        // closed by adoption, not assignment: the prototype object
        // was never replaced, only populated and re-chained (A0,
        // candidate A). The hasInstance predicate stays (it also
        // answers for the global, consistently with the now-genuine
        // chain); only EventTarget's compensation was retired.
        var ctor = EvaluateFunction("(function Window() { throw new TypeError('Illegal constructor'); })");
        interfaceNames[ctor] = "Window";
        InstallInterfaceIdentity(ctor, windowPrototype);
        SetGlobal("Window", ctor);
        InstallHasInstance("Window");
    }

    private void InstallDOMException()
    {
        // A real constructible interface (the kevlar build does
        // `new DOMException(message, name)` in its abort machinery):
        // instances are plain objects built on DOMException.prototype,
        // whose own prototype is Error.prototype, carrying message /
        // name / legacy code. The 25 legacy code constants sit on
        // both the constructor and the prototype, per spec.
        var errorPrototype = EvaluateFunction("(Error.prototype)");
        var proto = MakeInterface("DOMException", errorPrototype, InterfaceKind.DOMException);
        var ctor = GetNamedProp(context, JSContextGetGlobalObject(context), "DOMException");
        (string, double)[] codes =
        [
            ("INDEX_SIZE_ERR", 1), ("DOMSTRING_SIZE_ERR", 2), ("HIERARCHY_REQUEST_ERROR", 3),
            ("WRONG_DOCUMENT_ERR", 4), ("INVALID_CHARACTER_ERR", 5), ("NO_DATA_ALLOWED_ERR", 6),
            ("NO_MODIFICATION_ALLOWED_ERR", 7), ("NOT_FOUND_ERR", 8), ("NOT_SUPPORTED_ERR", 9),
            ("INUSE_ATTRIBUTE_ERR", 10), ("INVALID_STATE_ERR", 11), ("SYNTAX_ERR", 12),
            ("INVALID_MODIFICATION_ERR", 13), ("NAMESPACE_ERR", 14), ("INVALID_ACCESS_ERR", 15),
            ("VALIDATION_ERR", 16), ("TYPE_MISMATCH_ERR", 17), ("SECURITY_ERR", 18),
            ("NETWORK_ERR", 19), ("ABORT_ERR", 20), ("URL_MISMATCH_ERR", 21),
            ("QUOTA_EXCEEDED_ERR", 22), ("TIMEOUT_ERR", 23), ("INVALID_NODE_TYPE_ERR", 24),
            ("DATA_CLONE_ERR", 25),
        ];
        foreach (var (codeName, codeValue) in codes)
        {
            var value = JSValueMakeNumber(context, codeValue);
            SetProp(ctor, codeName, value);
            SetProp(proto, codeName, value);
        }
    }

    private void InstallCssNamespace()
    {
        // The CSS namespace object. The served bundles guard on it at
        // load (typeof CSS / !CSS.supports feature detection), so
        // `supports` stays ABSENT - that is the answer the guards are
        // written to handle - plus one deferred unguarded call,
        // CSS.escape, a pure string function implemented to spec.
        var css = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(css, "escape", EvaluateFunction("(function escape(ident) { var s = String(ident); var out = ''; for (var i = 0; i < s.length; i++) { var c = s.charCodeAt(i); if (c === 0) { out += '\\uFFFD'; continue; } if ((c >= 1 && c <= 31) || c === 127 || (i === 0 && c >= 48 && c <= 57) || (i === 1 && c >= 48 && c <= 57 && s.charCodeAt(0) === 45)) { out += '\\\\' + c.toString(16) + ' '; continue; } if (i === 0 && c === 45 && s.length === 1) { out += '\\\\-'; continue; } if (c >= 128 || c === 45 || c === 95 || (c >= 48 && c <= 57) || (c >= 65 && c <= 90) || (c >= 97 && c <= 122)) { out += s.charAt(i); continue; } out += '\\\\' + s.charAt(i); } return out; })"));
        SetGlobal("CSS", css);
    }

    /// <summary>Creates an interface constructor whose prototype is a
    /// fresh object chained to the parent interface's prototype, and
    /// registers the global. Returns the prototype object.</summary>
    private enum InterfaceKind { Illegal, Event, CustomEvent, Text, Comment, PromiseRejectionEvent, HtmlElement, UIEvent, MouseEvent, PointerEvent, KeyboardEvent, FocusEvent, WheelEvent, InputEvent, CompositionEvent, MediaQueryListEvent, DOMException, AnimationEvent }

    /// <summary>Creates an interface constructor and its prototype.
    /// The constructor is a real JavaScript function, evaluated from
    /// a one-line source: JSObjectMakeConstructor objects report
    /// typeof "object" on this JavaScriptCore build (measured,
    /// Checks section 83), which fails the feature checks pages run
    /// first. Illegal interfaces throw from the function body; the
    /// event interfaces return the object a host bridge builds with
    /// the event class, which a constructor may do in place of
    /// its implicit this. Returns the prototype object.</summary>
    private IntPtr MakeInterface(string name, IntPtr parentPrototype, InterfaceKind kind)
    {
        var proto = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        if (parentPrototype != IntPtr.Zero) JSObjectSetPrototype(context, proto, parentPrototype);
        var ctor = EvaluateFunction(kind switch
        {
            InterfaceKind.Event => "(function Event(type, init) { return __nctConstructEvent(type, init, 'Event'); })",
            InterfaceKind.HtmlElement => "(function HTMLElement() { return __nctConstructHTMLElement(new.target); })",
            InterfaceKind.CustomEvent => "(function CustomEvent(type, init) { return __nctConstructEvent(type, init, 'CustomEvent'); })",
            InterfaceKind.UIEvent => "(function UIEvent(type, init) { return __nctConstructEvent(type, init, 'UIEvent'); })",
            InterfaceKind.MouseEvent => "(function MouseEvent(type, init) { return __nctConstructEvent(type, init, 'MouseEvent'); })",
            InterfaceKind.PointerEvent => "(function PointerEvent(type, init) { return __nctConstructEvent(type, init, 'PointerEvent'); })",
            InterfaceKind.KeyboardEvent => "(function KeyboardEvent(type, init) { return __nctConstructEvent(type, init, 'KeyboardEvent'); })",
            InterfaceKind.FocusEvent => "(function FocusEvent(type, init) { return __nctConstructEvent(type, init, 'FocusEvent'); })",
            InterfaceKind.WheelEvent => "(function WheelEvent(type, init) { return __nctConstructEvent(type, init, 'WheelEvent'); })",
            InterfaceKind.InputEvent => "(function InputEvent(type, init) { return __nctConstructEvent(type, init, 'InputEvent'); })",
            InterfaceKind.CompositionEvent => "(function CompositionEvent(type, init) { return __nctConstructEvent(type, init, 'CompositionEvent'); })",
            InterfaceKind.MediaQueryListEvent => "(function MediaQueryListEvent(type, init) { return __nctConstructEvent(type, init, 'MediaQueryListEvent'); })",
            InterfaceKind.PromiseRejectionEvent => "(function PromiseRejectionEvent(type, init) { if (!init || (typeof init !== 'object' && typeof init !== 'function') || !('promise' in init) || !('reason' in init)) throw new TypeError('PromiseRejectionEvent constructor: an init dict with promise and reason members is required.'); if (init.promise === null || (typeof init.promise !== 'object' && typeof init.promise !== 'function')) throw new TypeError('PromiseRejectionEvent constructor: the promise member must be an object.'); return __nctConstructPromiseRejectionEvent(type, init); })",
            InterfaceKind.AnimationEvent => "(function AnimationEvent(type, init) { return __nctConstructEvent(type, init, 'AnimationEvent'); })",
            InterfaceKind.DOMException => "(function DOMException(message, name) { if (!new.target) throw new TypeError('DOMException constructor: use new.'); var codes = {IndexSizeError:1,DOMStringSizeError:2,HierarchyRequestError:3,WrongDocumentError:4,InvalidCharacterError:5,NoDataAllowedError:6,NoModificationAllowedError:7,NotFoundError:8,NotSupportedError:9,InUseAttributeError:10,InvalidStateError:11,SyntaxError:12,InvalidModificationError:13,NamespaceError:14,InvalidAccessError:15,ValidationError:16,TypeMismatchError:17,SecurityError:18,NetworkError:19,AbortError:20,URLMismatchError:21,QuotaExceededError:22,TimeoutError:23,InvalidNodeTypeError:24,DataCloneError:25}; var o = {}; Object.setPrototypeOf(o, DOMException.prototype); o.message = message === undefined ? '' : String(message); o.name = name === undefined ? 'Error' : String(name); o.code = codes[o.name] || 0; return o; })",
            InterfaceKind.Text => "(function Text(data) { return __nctConstructText(data); })",
            InterfaceKind.Comment => "(function Comment(data) { return __nctConstructComment(data); })",
            _ => $"(function {name}() {{ throw new TypeError('Illegal constructor'); }})",
        });
        interfaceNames[ctor] = name;
        SetProp(ctor, "prototype", proto);
        SetProp(proto, "constructor", ctor);
        SetGlobal(name, ctor);
        InstallHasInstance(name);
        return proto;
    }

    private IntPtr EvaluateFunction(string sourceText)
    {
        var source = JSStringCreateWithUTF8CString(sourceText);
        try
        {
            var fn = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _);
            if (fn != IntPtr.Zero) JSValueProtect(context, fn);
            return fn;
        }
        finally { JSStringRelease(source); }
    }

    /// <summary>The host half of the Event/CustomEvent constructors:
    /// builds the event object with the event class from the
    /// (type, init, custom) arguments the JS constructor forwards.</summary>
    private IntPtr ConstructEventFromHost(IntPtr ctx, IntPtr[] args)
    {
        // The third argument is the interface kind tag the JS
        // constructor forwards ('Event', 'CustomEvent', 'UIEvent',
        // 'MouseEvent', ...). A boolean is still accepted for the
        // legacy call shape (true meant CustomEvent).
        var kind = "Event";
        if (args.Length >= 3)
            kind = JSValueIsBoolean(ctx, args[2])
                ? (JSValueToBoolean(ctx, args[2]) ? "CustomEvent" : "Event")
                : ToManagedString(ctx, args[2]);
        var state = new EventState { Type = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "", Bindings = this, IsCustom = kind == "CustomEvent", Kind = kind };
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var init = args[1];
            state.Bubbles = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "bubbles"));
            state.Cancelable = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "cancelable"));
            state.Composed = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "composed"));
            if (kind == "CustomEvent")
            {
                state.Detail = GetNamedProp(ctx, init, "detail");
                if (state.Detail != IntPtr.Zero) JSValueProtect(ctx, state.Detail);
            }
            if (kind is "UIEvent" or "MouseEvent" or "PointerEvent" or "KeyboardEvent" or "FocusEvent" or "WheelEvent" or "InputEvent" or "CompositionEvent")
                state.DetailNumber = InitNumber(ctx, init, "detail", 0);
            if (kind is "MouseEvent" or "PointerEvent" or "WheelEvent")
            {
                state.ClientX = InitNumber(ctx, init, "clientX", 0);
                state.ClientY = InitNumber(ctx, init, "clientY", 0);
                state.ScreenX = InitNumber(ctx, init, "screenX", 0);
                state.ScreenY = InitNumber(ctx, init, "screenY", 0);
                state.Button = (int)InitNumber(ctx, init, "button", 0);
                state.Buttons = (int)InitNumber(ctx, init, "buttons", 0);
                ReadModifiers(ctx, init, state);
                state.RelatedTargetValue = InitObjectValue(ctx, init, "relatedTarget");
            }
            if (kind == "PointerEvent")
            {
                state.PointerId = InitNumber(ctx, init, "pointerId", 0);
                state.PointerWidth = InitNumber(ctx, init, "width", 1);
                state.PointerHeight = InitNumber(ctx, init, "height", 1);
                state.Pressure = InitNumber(ctx, init, "pressure", 0);
                state.TangentialPressure = InitNumber(ctx, init, "tangentialPressure", 0);
                state.TiltX = (int)InitNumber(ctx, init, "tiltX", 0);
                state.TiltY = (int)InitNumber(ctx, init, "tiltY", 0);
                state.Twist = (int)InitNumber(ctx, init, "twist", 0);
                state.PointerType = InitString(ctx, init, "pointerType", "");
                state.IsPrimary = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isPrimary"));
            }
            if (kind == "KeyboardEvent")
            {
                state.Key = InitString(ctx, init, "key", "");
                state.Code = InitString(ctx, init, "code", "");
                state.Location = (int)InitNumber(ctx, init, "location", 0);
                state.Repeat = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "repeat"));
                state.IsComposing = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isComposing"));
                ReadModifiers(ctx, init, state);
            }
            if (kind == "FocusEvent")
                state.RelatedTargetValue = InitObjectValue(ctx, init, "relatedTarget");
            if (kind == "WheelEvent")
            {
                state.DeltaX = InitNumber(ctx, init, "deltaX", 0);
                state.DeltaY = InitNumber(ctx, init, "deltaY", 0);
                state.DeltaZ = InitNumber(ctx, init, "deltaZ", 0);
                state.DeltaMode = (int)InitNumber(ctx, init, "deltaMode", 0);
            }
            if (kind == "InputEvent")
            {
                var data = GetNamedProp(ctx, init, "data");
                state.Data = data == IntPtr.Zero || JSValueIsUndefined(ctx, data) || JSValueIsNull(ctx, data) ? null : ToManagedString(ctx, data);
                state.InputType = InitString(ctx, init, "inputType", "");
                state.IsComposing = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "isComposing"));
            }
            if (kind == "CompositionEvent")
            {
                var data = GetNamedProp(ctx, init, "data");
                state.Data = data == IntPtr.Zero || JSValueIsUndefined(ctx, data) || JSValueIsNull(ctx, data) ? "" : ToManagedString(ctx, data);
            }
            if (kind == "MediaQueryListEvent")
            {
                state.MediaText = InitString(ctx, init, "media", "");
                state.MatchesValue = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "matches"));
            }
            if (kind == "AnimationEvent")
            {
                state.AnimationName = InitString(ctx, init, "animationName", "");
                state.ElapsedTime = InitNumber(ctx, init, "elapsedTime", 0);
                state.PseudoElement = InitString(ctx, init, "pseudoElement", "");
            }
        }
        var cls = kind switch
        {
            "UIEvent" => uiEventClass,
            "MouseEvent" => mouseEventClass,
            "PointerEvent" => pointerEventClass,
            "KeyboardEvent" => keyboardEventClass,
            "FocusEvent" => focusEventClass,
            "WheelEvent" => wheelEventClass,
            "InputEvent" => inputEventClass,
            "CompositionEvent" => compositionEventClass,
            "AnimationEvent" => animationEventClass,
            "MediaQueryListEvent" => mediaQueryListEventClass,
            _ => eventClass,
        };
        var obj = JSObjectMake(ctx, cls, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private static double InitNumber(IntPtr ctx, IntPtr init, string name, double fallback)
    {
        var value = GetNamedProp(ctx, init, name);
        if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return fallback;
        var number = JSValueToNumber(ctx, value, out _);
        return double.IsFinite(number) ? number : fallback;
    }

    private static string InitString(IntPtr ctx, IntPtr init, string name, string fallback)
    {
        var value = GetNamedProp(ctx, init, name);
        return value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value) ? fallback : ToManagedString(ctx, value);
    }

    private static IntPtr InitObjectValue(IntPtr ctx, IntPtr init, string name)
    {
        var value = GetNamedProp(ctx, init, name);
        if (value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return IntPtr.Zero;
        JSValueProtect(ctx, value);
        return value;
    }

    private static void ReadModifiers(IntPtr ctx, IntPtr init, EventState state)
    {
        state.CtrlKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "ctrlKey"));
        state.ShiftKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "shiftKey"));
        state.AltKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "altKey"));
        state.MetaKey = JSValueToBoolean(ctx, GetNamedProp(ctx, init, "metaKey"));
        if (state.CtrlKey) state.Modifiers.Add("Control");
        if (state.ShiftKey) state.Modifiers.Add("Shift");
        if (state.AltKey) state.Modifiers.Add("Alt");
        if (state.MetaKey) state.Modifiers.Add("Meta");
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
        ("defaultPrevented", getEventDefaultPrevented, null, 2)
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

    private static IntPtr GetAnimationEventName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.AnimationName ?? ""); }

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

    // ---- matchMedia (tranche 3, item 2) ---------------------------
    //
    // One media evaluator, two consumers: the query is parsed by
    // the engine's CssStylesheetParser.TryParseMediaCondition and
    // evaluated by CssMediaContext against the live viewport -
    // the same code the cascade's @media uses. `matches` is read
    // live on every access; change events are delivered from
    // NotifyLayoutChanged when an evaluation flips.

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaQueryListValues() =>
    [
        ("matches", getMqlMatches, null, 2),
        ("media", getMqlMedia, null, 2),
        ("onchange", getMqlOnchange, setMqlOnchange, 0)
    ];

    private (string, CallAsFunctionCallback, uint)[] MediaQueryListFunctions() =>
    [
        ("addEventListener", callMqlAddEventListener, 0),
        ("removeEventListener", callMqlRemoveEventListener, 0),
        ("addListener", callMqlAddListener, 0),
        ("removeListener", callMqlRemoveListener, 0),
        ("dispatchEvent", callMqlDispatchEvent, 0)
    ];

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaQueryListEventValues() =>
    [
        .. EventValues(),
        ("media", getMqlEventMedia, null, 2),
        ("matches", getMqlEventMatches, null, 2)
    ];

    private static IntPtr GetMqlEventMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.MediaText ?? ""); }
    private static IntPtr GetMqlEventMatches(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, EventStateOf(obj)?.MatchesValue ?? false); }

    private IntPtr MatchMedia(IntPtr ctx, IntPtr[] args)
    {
        var query = args.Length >= 1 ? ToManagedString(ctx, args[0]) : "";
        var state = new MqlState { Bindings = this, Media = query, Condition = CssStylesheetParser.TryParseMediaCondition(query) };
        state.LastMatches = EvaluateMql(state);
        var obj = JSObjectMake(ctx, mediaQueryListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new MqlHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        mediaQueryLists.Add(state);
        return obj;
    }

    private bool EvaluateMql(MqlState state)
    {
        if (state.Condition is null) return false;
        var viewport = layout?.GetViewportRect() ?? (0, 0, 1024, 768);
        return new CssMediaContext(viewport.Item3, viewport.Item4, "screen").Matches(state.Condition);
    }

    private void DeliverMediaQueryChanges()
    {
        if (mediaQueryLists.Count == 0) return;
        foreach (var state in mediaQueryLists.ToArray())
        {
            var now = EvaluateMql(state);
            if (now == state.LastMatches) continue;
            state.LastMatches = now;
            var evState = new EventState { Bindings = this, Type = "change", Kind = "MediaQueryListEvent", MediaText = state.Media, MatchesValue = now };
            var evObj = JSObjectMake(context, mediaQueryListEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(evState)));
            JSValueProtect(context, evObj);
            foreach (var (type, callback, _) in state.Listeners.ToArray())
                if (type == "change") InvokeMqlListener(callback, state.Self, evObj);
        }
    }

    private void InvokeMqlListener(IntPtr callback, IntPtr self, IntPtr evObj)
    {
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, evObj);
            JSObjectCallAsFunction(context, callback, self, 1, args, out var ex);
            if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private static IntPtr GetMqlMatches(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(obj);
        return JSValueMakeBoolean(ctx, state is not null && state.Bindings!.EvaluateMql(state));
    }

    private static IntPtr GetMqlMedia(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, MqlOf(obj)?.Media ?? "");
    }

    private static IntPtr GetMqlOnchange(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        foreach (var (type, callback, onChange) in state.Listeners)
            if (onChange) return callback;
        return JSValueMakeNull(ctx);
    }

    private static bool SetMqlOnchange(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(obj);
        if (state is null) return true;
        state.Listeners.RemoveAll(e => e.OnChange);
        if (JSObjectIsFunction(ctx, value)) { JSValueProtect(ctx, value); state.Listeners.Add(("change", value, true)); }
        return true;
    }

    private static IntPtr CallMqlAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 2)
        {
            var type = ToManagedString(ctx, ReadArg(arguments, 0));
            var callback = ReadArg(arguments, 1);
            if (JSObjectIsFunction(ctx, callback) && !state.Listeners.Any(e => e.Type == type && e.Callback == callback && !e.OnChange))
            {
                JSValueProtect(ctx, callback);
                state.Listeners.Add((type, callback, false));
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    // Legacy addListener/removeListener take ONLY the callback;
    // the type is implicitly "change".
    private static IntPtr CallMqlAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 1)
        {
            var callback = ReadArg(arguments, 0);
            if (JSObjectIsFunction(ctx, callback) && !state.Listeners.Any(e => e.Type == "change" && e.Callback == callback && !e.OnChange))
            {
                JSValueProtect(ctx, callback);
                state.Listeners.Add(("change", callback, false));
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMqlRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 1)
        {
            var callback = ReadArg(arguments, 0);
            state.Listeners.RemoveAll(e => e.Type == "change" && e.Callback == callback && !e.OnChange);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMqlRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        if (state is not null && count >= 2)
        {
            var type = ToManagedString(ctx, ReadArg(arguments, 0));
            var callback = ReadArg(arguments, 1);
            state.Listeners.RemoveAll(e => e.Type == type && e.Callback == callback && !e.OnChange);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMqlDispatchEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = MqlOf(thisObject);
        var evState = count >= 1 ? EventStateOf(ReadArg(arguments, 0)) : null;
        if (state is null || evState is null)
        {
            if (state is not null) exception = state.Bindings!.MakeNamedError("TypeError", "dispatchEvent requires an Event object.");
            return JSValueMakeBoolean(ctx, false);
        }
        // Delivered to this list's own listeners only; the event's
        // target/currentTarget are node-shaped in this bindings
        // design and are not set for a MediaQueryList dispatch
        // (recorded deviation).
        foreach (var (type, callback, _) in state.Listeners.ToArray())
            if (type == evState.Type) state.Bindings!.InvokeMqlListener(callback, state.Self, ReadArg(arguments, 0));
        return JSValueMakeBoolean(ctx, !evState.Prevented);
    }

    // ---- Attr + namespace attribute surface (tranche 3, item 3) ---
    //
    // Attr objects are host objects over an AttrState; an owned
    // Attr writes through to the engine store on value assignment.
    // Namespaced storage lives in the engine (BrowserDocument's
    // NS accessors); the bindings own the spec's qualified-name
    // validation and the null-namespace equivalence (a null or
    // empty namespace is the plain attribute path).

    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] AttrValues() =>
    [
        ("name", getAttrName, null, 2),
        ("value", getAttrValue, setAttrValue, 0),
        ("namespaceURI", getAttrNamespaceURI, null, 2),
        ("prefix", getAttrPrefix, null, 2),
        ("localName", getAttrLocalName, null, 2),
        ("ownerElement", getAttrOwnerElement, null, 2),
        ("specified", getAttrSpecified, null, 2)
    ];

    private IntPtr MakeAttr(AttrState state)
    {
        state.Bindings = this;
        var obj = JSObjectMake(context, attrClass, GCHandle.ToIntPtr(GCHandle.Alloc(new AttrHolder(state))));
        JSValueProtect(context, obj);
        return obj;
    }

    private static IntPtr GetAttrName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, AttrStateOf(obj)?.Name ?? ""); }
    private static IntPtr GetAttrValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, AttrStateOf(obj)?.Value ?? ""); }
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
    private static IntPtr GetAttrSpecified(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, true); }

    private static IntPtr GetAttrOwnerElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = AttrStateOf(obj);
        return state?.OwnerNode is { } owner ? state.Bindings!.WrapElement(owner) : JSValueMakeNull(ctx);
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
        if (string.IsNullOrEmpty(ns)) target.Bindings.document.SetAttribute(target.Node, qname, value);
        else target.Bindings.document.SetAttributeNS(target.Node, ns, qname, value);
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
            : target.Bindings.document.GetAttributeNS(target.Node, ns, local);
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
            : target.Bindings.document.GetAttributeNS(target.Node, ns, local) is not null);
    }

    private static IntPtr CallRemoveAttributeNS(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 2) return JSValueMakeUndefined(ctx);
        var ns = NsArg(ctx, ReadArg(arguments, 0));
        var local = ToManagedString(ctx, ReadArg(arguments, 1));
        if (string.IsNullOrEmpty(ns)) target.Bindings.document.RemoveAttribute(target.Node, local);
        else target.Bindings.document.RemoveAttributeNS(target.Node, ns, local);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallGetAttributeNode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var found = target.Bindings.document.FindAttribute(target.Node, ToManagedString(ctx, ReadArg(arguments, 0)));
        if (found is null) return JSValueMakeNull(ctx);
        var (ns, prefix, local, value) = found.Value;
        return target.Bindings.MakeAttr(new AttrState { Name = ns is null ? local : (prefix is null ? local : prefix + ":" + local), NamespaceURI = ns, Prefix = prefix, LocalName = local, Value = value, OwnerNode = target.Node });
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
            return plain is null ? JSValueMakeNull(ctx) : target.Bindings.MakeAttr(new AttrState { Name = local, LocalName = local, Value = plain, OwnerNode = target.Node });
        }
        var found = target.Bindings.document.GetAttributeNodeNS(target.Node, ns, local);
        if (found is null) return JSValueMakeNull(ctx);
        var (prefix, qname, value) = found.Value;
        return target.Bindings.MakeAttr(new AttrState { Name = qname, NamespaceURI = ns, Prefix = prefix, LocalName = local, Value = value, OwnerNode = target.Node });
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
            var old = target.Bindings.document.GetAttributeNodeNS(target.Node, ns, attr.LocalName);
            if (old is not null)
            {
                var (oldPrefix, oldQName, oldValue) = old.Value;
                replaced = target.Bindings.MakeAttr(new AttrState { Name = oldQName, NamespaceURI = ns, Prefix = oldPrefix, LocalName = attr.LocalName, Value = oldValue });
            }
            target.Bindings.document.SetAttributeNS(target.Node, ns, attr.Name, attr.Value);
        }
        else
        {
            var oldValue = target.Node.GetAttribute(attr.Name);
            if (oldValue is not null && !ReferenceEquals(attr.OwnerNode, target.Node))
                replaced = target.Bindings.MakeAttr(new AttrState { Name = attr.Name, LocalName = attr.LocalName, Value = oldValue });
            target.Bindings.document.SetAttribute(target.Node, attr.Name, attr.Value);
        }
        attr.OwnerNode = target.Node;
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

    // NodeList as a dedicated callback class over native storage:
    // a STATIC target holds the wrapped values snapshotted at
    // creation (querySelectorAll results never change), a LIVE
    // target re-reads the scope's current children on every
    // access (childNodes). The realm Array iterator installed on
    // NodeList.prototype steps length + indexed access, so each
    // target kind yields exactly its spec semantics under
    // mutation during iteration. (The array-backed MakeNodeList
    // this replaces could not express the live kind at all: a
    // held childNodes reference never saw later mutations.)
    private sealed class NodeListTarget
    {
        public required DomBindings Bindings;
        public BrowserDocument.Node? Scope;
        public IntPtr[]? Items;
        public IntPtr ItemFn;
        public int Count => Items is not null ? Items.Length : Scope!.Children.Count;
        public IntPtr ValueAt(int index) => Items is not null ? Items[index] : Bindings.WrapNode(Scope!.Children[index]);
    }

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

    // ---- Custom Elements + Shadow DOM (slice 109) -------------------------
    //
    // window.customElements (define/get/whenDefined) with a
    // per-document registry; Element.attachShadow/shadowRoot with
    // open/closed modes; upgrade on define() and on wrapper creation
    // (parser, createElement and innerHTML paths); constructor
    // invocation with the wrapper as this; prototype adoption; and
    // connected/disconnected/attributeChanged callbacks.
    // Not built: :host, ::slotted and :host-context selectors;
    // slot assignment (a <slot> renders its fallback children);
    // autonomous construction (`new Ctor()` outside an upgrade
    // throws); upgrade of cloned nodes is lazy (a clone upgrades
    // on first wrap, where the platform would leave it
    // uncustomized).

    private IntPtr elementStaticsTemplate;
    private IntPtr repairStaticsHelper;
    private IntPtr qsDescribeHelper;
    private IntPtr ordinaryInstanceOfHelper;
    /// <summary>One in-flight custom-element construction (A3.2):
    /// the pending node, its definition, whether the host bridge
    /// has served it (super() reached the bridge exactly once),
    /// and the wrapper's pre-construction prototype, restored if
    /// the constructor fails.</summary>
    private sealed class PendingConstruction(BrowserDocument.Node node, CustomElementDefinition definition)
    {
        public BrowserDocument.Node Node = node;
        public CustomElementDefinition Definition = definition;
        public bool Served;
        public IntPtr PreviousPrototype = IntPtr.Zero;
    }
    private readonly Stack<PendingConstruction> pendingConstructionStack = new();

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
        shadowRootClass = CreateClass("NctShadowRoot", ShadowRootValues(), ShadowRootFunctions(), eventTargetClass);
        // A3.3: the ShadowRoot interface prototype chains through
        // DocumentFragment (the spec chain), and the shadow wrapper
        // class chain splices through it, so a shadow root resolves
        // the migrated Node members and the DocumentFragment
        // (ParentNode) members by genuine prototype lookup.
        shadowRootInterfacePrototype = MakeInterface("ShadowRoot", documentFragmentPrototype, InterfaceKind.Illegal);
        SpliceClassPrototype(shadowRootClass, shadowRootInterfacePrototype);
        // ShadowRoot.innerHTML is its own spec member (the one
        // member of the old shadow table the spliced chain does
        // not otherwise provide: Node.prototype carries textContent
        // and the traversal accessors, DocumentFragment.prototype
        // the ParentNode surface, but innerHTML lives on Element /
        // HTMLElement / HTMLTemplateElement and ShadowRoot).
        DefineRegisteredAccessors(shadowRootInterfacePrototype, ReceiverBrand.Fragment,
            ("innerHTML", GetInnerHTML, SetInnerHTML));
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
        ("getElementById", callGetElementById, 0),
        ("getElementsByTagName", callGetElementsByTagName, 0),
        ("getElementsByClassName", callGetElementsByClassName, 0),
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
        if (count >= 1)
        {
            var init = ReadArg(arguments, 0);
            if (!JSValueIsUndefined(ctx, init) && !JSValueIsNull(ctx, init) && JSValueIsObject(ctx, init))
                mode = target.Bindings.GetStringProp(ctx, init, "mode");
        }
        if (mode != "open" && mode != "closed")
        { exception = target.Bindings.MakeNamedError("TypeError", "attachShadow requires a mode of 'open' or 'closed'."); return JSValueMakeUndefined(ctx); }
        BrowserDocument.Node? shadow = null;
        try { shadow = target.Bindings.document.AttachShadowRoot(target.Node); }
        catch (Exception ex) { exception = target.Bindings.MakeNamedError("NotSupportedError", ex.Message); return JSValueMakeUndefined(ctx); }
        target.Bindings.shadowModes[shadow.Id] = mode;
        return target.Bindings.WrapShadowRoot(shadow);
    }

    private static IntPtr GetShadowRoot(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var shadow = target.Bindings.document.ShadowRootOf(target.Node);
        if (shadow is null) return JSValueMakeNull(ctx);
        // A closed root reads as null from script, but rendering is
        // identical (box generation never consults the mode).
        if (!target.Bindings.shadowModes.TryGetValue(shadow.Id, out var mode) || mode != "open") return JSValueMakeNull(ctx);
        return target.Bindings.WrapShadowRoot(shadow);
    }

    private static IntPtr GetShadowHost(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        var host = target is null ? null : target.Bindings.document.HostOf(target.Node);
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
        if (ctor == IntPtr.Zero || !JSValueIsObject(ctx, ctor) || !JSObjectIsFunction(ctx, ctor))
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
        var sweepCandidates = document.Descendants(document.DocumentNode)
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
            if (toStringFn == IntPtr.Zero || !JSObjectIsFunction(context, toStringFn)) return true;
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
    /// (new on a custom constructor outside an upgrade) stays the
    /// illegal-constructor TypeError, and a construction whose
    /// new.target is not the definition's constructor (for example
    /// Reflect.construct with a substituted new.target, or one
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
        if (fn == IntPtr.Zero || !JSValueIsObject(context, fn) || !JSObjectIsFunction(context, fn)) return;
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

    // ---- DS1: the script execution coordinator -------------------
    //
    // Preparation is driven by the mutation journal's synchronous
    // event (step 0, Q1: the journal exposes individual entries
    // only -- there is no compound-operation boundary at engine
    // level), with candidates collected at fire time and drained
    // at the post-operation boundary the bindings themselves
    // define: the operation-depth counter wrapped around every
    // registered-member dispatch (InvokeRegisteredMethod /
    // Getter / Setter), plus the one table-served mutator that
    // can carry a script trigger (insertAdjacentHTML). A drain
    // may evaluate a script whose own DOM operations drain again,
    // nested -- the standard's ordering (an inline script
    // inserted by a running script executes inside the insertion
    // call), and safe here because the engine gate is a
    // reentrant Monitor (step 0, Q2).

    private static bool IsScriptElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element
        && string.Equals(node.Name, "script", StringComparison.OrdinalIgnoreCase);

    private ScriptState ScriptStateOf(BrowserDocument.Node node) =>
        scriptStates.TryGetValue(node.Id, out var state) ? state : new ScriptState();

    private ScriptState GetOrCreateScriptState(BrowserDocument.Node node)
    {
        if (!scriptStates.TryGetValue(node.Id, out var state))
            scriptStates[node.Id] = state = new ScriptState();
        return state;
    }

    private void BeginScriptOperation() => scriptOperationDepth++;

    private void EndScriptOperation()
    {
        if (scriptOperationDepth > 0) scriptOperationDepth--;
        if (scriptOperationDepth == 0) DrainScriptCandidates();
    }

    /// <summary>The candidate collector: a synchronous Mutated
    /// subscription resolving scope at fire time (the B0 probe's
    /// rule -- lazy journal resolution loses exactly the
    /// ReleaseDetached case). It never prepares anything itself;
    /// preparation waits for the post-operation boundary.</summary>
    private void OnDocumentMutatedForScripts(BrowserMutation mutation)
    {
        if (disposed) return;
        switch (mutation.Kind)
        {
            case "create":
                // Provenance stamping: a script the bindings see
                // created was NOT parser-inserted (the initial
                // import records no mutations), so it is a
                // script-created script: force-async until its
                // async state says otherwise. Fragment parsing
                // re-stamps its scripts in NoteFragmentScripts
                // and cloning carries state in
                // CarryScriptStateToClone; both run later in the
                // same operation, ahead of the drain.
                if (document.GetById(mutation.NodeId) is { } created && IsScriptElement(created))
                {
                    var state = GetOrCreateScriptState(created);
                    state.Provenance = ScriptProvenance.Created;
                    state.ForceAsync = true;
                }
                break;
            case "move":
                if (document.GetById(mutation.NodeId) is not { } moved) break;
                if (IsScriptElement(moved)) EnqueueScriptCandidate(moved);
                else if (moved.Kind == BrowserNodeKind.Element)
                    foreach (var descendant in document.Descendants(moved))
                        if (IsScriptElement(descendant)) EnqueueScriptCandidate(descendant);
                // A node landing inside a script element is the
                // script's child-text trigger.
                if (mutation.NewParentId is { } parentId && document.GetById(parentId) is { } newParent && IsScriptElement(newParent))
                    EnqueueScriptCandidate(newParent);
                break;
            case "text":
                if (document.GetById(mutation.NodeId)?.Parent is { } textParent && IsScriptElement(textParent))
                    EnqueueScriptCandidate(textParent);
                break;
            case "attribute":
                if (string.Equals(mutation.Attribute, "src", StringComparison.OrdinalIgnoreCase)
                    && document.GetById(mutation.NodeId) is { } attributed && IsScriptElement(attributed))
                    EnqueueScriptCandidate(attributed);
                // An async content-attribute change through any
                // path clears the force-async flag (Chrome's
                // measured semantics, base-boot verification):
                // after an explicit attribute write the IDL
                // getter is purely attribute-driven.
                if (string.Equals(mutation.Attribute, "async", StringComparison.OrdinalIgnoreCase)
                    && document.GetById(mutation.NodeId) is { } asyncAttributed && IsScriptElement(asyncAttributed))
                    GetOrCreateScriptState(asyncAttributed).ForceAsync = false;
                break;
            case "release":
                scriptStates.Remove(mutation.NodeId);
                break;
        }
    }

    private void EnqueueScriptCandidate(BrowserDocument.Node node)
    {
        if (scriptCandidateSet.Add(node.Id)) scriptCandidates.Enqueue(node.Id);
    }

    private void DrainScriptCandidates()
    {
        if (disposed) return;
        while (scriptCandidates.Count > 0)
        {
            var nodeId = scriptCandidates.Dequeue();
            scriptCandidateSet.Remove(nodeId);
            // Full revalidation per candidate: the tree may have
            // moved on since the mutation that queued it.
            if (document.GetById(nodeId) is { } node && IsScriptElement(node))
                PrepareScript(node);
        }
    }

    /// <summary>Prepares one candidate script element, in the
    /// HTML standard's prepare-a-script shape as far as DS1
    /// reaches: eligibility and state here, synchronous execution
    /// for inline classic scripts, and for external classic
    /// scripts the start of the checked fetch, whose completion
    /// DS2 delivers asynchronously. Module scripts are
    /// classified and deferred to DS3's registry work.</summary>
    private void PrepareScript(BrowserDocument.Node node)
    {
        var state = GetOrCreateScriptState(node);
        if (state.AlreadyStarted) return;
        // Parser-inserted scripts belong to the navigation pass,
        // unconditionally: page code moving one does not make it
        // dynamic (the pass owns its one execution).
        if (state.Provenance == ScriptProvenance.Parser) return;
        if (!IsEffectivelyConnected(node)) return;
        if (DocumentKeyOf(node).Length != 0) return;
        var typeAttribute = node.GetAttribute("type")?.Trim();
        var isModule = string.Equals(typeAttribute, "module", StringComparison.OrdinalIgnoreCase);
        if (!isModule && !IsClassicScriptType(typeAttribute))
        {
            // Not a script at all in the executable sense (data
            // block, importmap, unknown type): the classification
            // is recorded but the element is NOT marked started,
            // so a later type change reconsiders it.
            state.Preparation = ScriptPreparation.NotExecutable;
            return;
        }
        if (isModule)
        {
            PrepareModuleScript(node, state);
            return;
        }
        state.Preparation = ScriptPreparation.Prepared;
        state.PreparationDocumentKey = DocumentKeyOf(node);
        var src = node.GetAttribute("src");
        if (!string.IsNullOrEmpty(src))
        {
            // External classic (DS2): preparation marks the
            // element started (a later src change does not
            // re-prepare), captures the fetch identity and the
            // scheduling category, and starts the checked fetch.
            // Execution and the load/error delivery happen when
            // the fetch completes, posted onto the page's task
            // queue -- never inline in the inserting operation,
            // and never on the transport's continuation thread.
            state.AlreadyStarted = true;
            state.Scheduling = state.ForceAsync || node.GetAttribute("async") is not null
                ? ScriptScheduling.Async : ScriptScheduling.Ordered;
            state.Sequence = ++scriptSequence;
            state.RequestUrl = ResolveScriptUrl(src);
            // DS4: the request configuration is snapshotted at
            // preparation, like the scheduling category -- the
            // crossorigin mode and the integrity metadata are
            // the element's at preparation; a later attribute
            // change does not move the fetch.
            state.CorsMode = CrossOriginModeOf(node);
            state.Integrity = node.GetAttribute("integrity");
            state.FetchState = ScriptFetchState.Fetching;
            if (state.Scheduling == ScriptScheduling.Ordered)
                orderedScriptQueue.Add((node, state));
            HoldLoadDelay(state);
            StartDynamicScriptFetch(node, state);
            return;
        }
        var source = ScriptTextOf(node);
        // An empty inline script is NOT marked started: it has
        // nothing to run yet, and a later src assignment or text
        // change must reconsider it (the create -> append ->
        // set src sequence depends on this).
        if (string.IsNullOrWhiteSpace(source)) return;
        state.AlreadyStarted = true;
        ExecuteDynamicInlineScript(node, source);
        // No completion event follows: Chrome measurement (DS3,
        // the ds3-chrome probe) shows a dynamically inserted
        // INLINE classic script fires NEITHER load nor error, in
        // every form measured (text set before insertion, text
        // set after insertion, handler assigned after insertion,
        // a throwing body) -- DS2's synchronous load dispatch
        // here was removed on that evidence, and section 147's
        // fixture now asserts the absence. A throw stays the
        // page's uncaught error, recorded by the evaluation;
        // error events are resource failures, and an inline
        // script has no resource.
    }

    /// <summary>The classic-script type test, mirroring the
    /// navigation pass's IsExecutableScriptType (BrowserPageView):
    /// an empty or missing type and the JavaScript MIME spellings
    /// are executable classic types. Kept in step with the pass
    /// by the section-146 fixtures, which exercise the
    /// classification on the dynamic path.</summary>
    private static bool IsClassicScriptType(string? typeAttribute)
    {
        if (string.IsNullOrEmpty(typeAttribute)) return true;
        return typeAttribute.ToLowerInvariant() is
            "text/javascript" or "application/javascript" or "text/ecmascript" or "application/ecmascript"
            or "text/jscript" or "text/livescript" or "text/x-javascript" or "application/x-javascript";
    }

    private string ScriptTextOf(BrowserDocument.Node node)
    {
        var builder = new StringBuilder();
        foreach (var descendant in document.Descendants(node))
            if (descendant.Kind == BrowserNodeKind.Text) builder.Append(descendant.Text);
        return builder.ToString();
    }

    /// <summary>Executes a dynamic inline classic script
    /// synchronously, on the inserting operation's stack: a
    /// nested JSEvaluateScript inside the host callback that
    /// triggered preparation -- supported by the engine gate's
    /// reentrancy (step 0, Q2) and proven by the section-146
    /// ordering fixture. A throw is the page's uncaught error:
    /// recorded on the state record and logged; it does not
    /// propagate into the DOM operation, and no element error
    /// event fires for it (error events are resource failures;
    /// DS2's result type keeps the two apart).</summary>
    private void ExecuteDynamicInlineScript(BrowserDocument.Node node, string source) =>
        EvaluateDynamicScript(node, source, navigation?.CurrentUrl, "inline");

    /// <summary>Evaluates one dynamic classic script's source
    /// under the coordinator's currentScript association (the
    /// shared evaluation both dynamic paths use; the navigation
    /// pass has its own, in BrowserPageView). A throw is the
    /// page's uncaught error: recorded on the state record
    /// (LastError) and logged; it never propagates to the caller
    /// and never becomes an element error event.</summary>
    private void EvaluateDynamicScript(BrowserDocument.Node node, string source, string? sourceUrl, string kindLabel)
    {
        var state = GetOrCreateScriptState(node);
        PushCurrentScript(node);
        try
        {
            var jsSource = JSStringCreateWithUTF8CString(source);
            var jsUrl = sourceUrl is { } url ? JSStringCreateWithUTF8CString(url) : IntPtr.Zero;
            try
            {
                JSEvaluateScript(context, jsSource, IntPtr.Zero, jsUrl, 1, out var exception);
                if (exception != IntPtr.Zero)
                {
                    state.LastError = ToManagedString(context, exception);
                    BrowserDebugLog.Log("script", $"dynamic {kindLabel} script threw: {state.LastError}");
                }
            }
            finally
            {
                JSStringRelease(jsSource);
                if (jsUrl != IntPtr.Zero) JSStringRelease(jsUrl);
            }
        }
        finally { PopCurrentScript(); }
    }

    // ---- DS2: dynamic external classic scripts ------------------
    // Preparation (above) starts the fetch; everything from here
    // is delivered on the page's task queue. The fetch rides the
    // network bridge (the host's checked transport: per-hop
    // policy, the private-network address gate, subresource
    // cookies -- step 0, Q6), whose completion contract delivers
    // on the engine's task queue, never inline and never on a
    // transport continuation thread. There is no second
    // task-pumping authority: a fetch completion never evaluates
    // anything itself -- it records the outcome and posts the
    // delivery (an execution, or an error event) as a task of
    // its own, and the page's existing owner/pump runs it.

    /// <summary>The crossorigin mode a script element's fetch
    /// resolves through (DS4): the CORS settings attribute's
    /// rule, the same sanitization the crossOrigin reflection
    /// applies -- an absent attribute is no CORS mode at all
    /// (the ordinary checked fetch); "use-credentials" (any
    /// case) is the credentialed CORS mode; anything else
    /// present is the anonymous CORS mode.</summary>
    private static PageScriptCorsMode CrossOriginModeOf(BrowserDocument.Node node)
    {
        var attribute = node.GetAttribute("crossorigin");
        if (attribute is null) return PageScriptCorsMode.None;
        return string.Equals(attribute, "use-credentials", StringComparison.OrdinalIgnoreCase)
            ? PageScriptCorsMode.UseCredentials : PageScriptCorsMode.Anonymous;
    }

    /// <summary>Subresource Integrity for a fetched dynamic
    /// classic script (DS4): the integrity metadata's tokens
    /// (algorithm-base64, an optional ?options suffix ignored)
    /// are parsed, the STRONGEST recognized algorithm present
    /// decides (sha512 over sha384 over sha256), and the
    /// response bytes' digest must match at least one token of
    /// that algorithm. No metadata -- or no recognized token --
    /// is no constraint, the platform rule. A mismatch is a
    /// resource failure: the caller makes the error event the
    /// terminal delivery and the bytes never execute.</summary>
    private static bool VerifyScriptIntegrity(ScriptState state, byte[] bytes)
    {
        var metadata = state.Integrity;
        if (string.IsNullOrWhiteSpace(metadata)) return true;
        string? strongest = null;
        var digests = new List<(string Algorithm, byte[] Digest)>();
        foreach (var token in metadata.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var core = token.Split('?')[0];
            var dash = core.IndexOf('-');
            if (dash <= 0) continue;
            var algorithm = core[..dash].ToLowerInvariant();
            if (algorithm is not ("sha256" or "sha384" or "sha512")) continue;
            byte[] digest;
            try { digest = Convert.FromBase64String(core[(dash + 1)..]); }
            catch (FormatException) { continue; }
            digests.Add((algorithm, digest));
            if (strongest is null || SriStrength(algorithm) > SriStrength(strongest)) strongest = algorithm;
        }
        if (strongest is null) return true;
        var computed = strongest switch
        {
            "sha512" => System.Security.Cryptography.SHA512.HashData(bytes),
            "sha384" => System.Security.Cryptography.SHA384.HashData(bytes),
            _ => System.Security.Cryptography.SHA256.HashData(bytes),
        };
        foreach (var (algorithm, digest) in digests)
            if (algorithm == strongest && digest.AsSpan().SequenceEqual(computed)) return true;
        BrowserDebugLog.Log("script", $"dynamic script integrity mismatch: {state.RequestUrl} ({strongest})");
        return false;

        static int SriStrength(string algorithm) => algorithm switch { "sha512" => 3, "sha384" => 2, _ => 1 };
    }

    /// <summary>Resolves a script's src attribute against the
    /// page URL -- the src getter's own rule: the fetch's
    /// identity is the resolved URL, captured at preparation (a
    /// later src change does not re-prepare, so it cannot move
    /// the fetch).</summary>
    private string ResolveScriptUrl(string src)
    {
        if (navigation?.CurrentUrl is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, src, out var resolved))
            return resolved.AbsoluteUri;
        return src;
    }

    private void StartDynamicScriptFetch(BrowserDocument.Node node, ScriptState state)
    {
        BrowserDebugLog.Log("script", $"dynamic script fetch started: {state.RequestUrl} (seq={state.Sequence}, {(state.Scheduling == ScriptScheduling.Ordered ? "ordered" : "async")})");
        if (network is null)
        {
            // No network bridge in this context (a bare engine):
            // the fetch fails as a resource failure, delivered
            // through the queue like any other completion --
            // never inline in the inserting operation.
            scheduler.Post(() => CompleteDynamicScriptFetch(node, state, null,
                new PageFetchFailure("dynamic script fetch has no network bridge in this context")));
            return;
        }
        network.FetchClassicScript(new PageClassicScriptRequest(state.RequestUrl!, state.CorsMode), (result, failure) => CompleteDynamicScriptFetch(node, state, result, failure));
    }

    /// <summary>The fetch completion: runs as a task on the
    /// page's queue (the bridge's delivery contract). It records
    /// the outcome on the state record and posts the terminal
    /// delivery; it never evaluates. Staleness is rejected on
    /// identity, not on ids: the state record instance and the
    /// node wrapper must both be the ones preparation captured
    /// (a released node's record is gone from scriptStates and
    /// its wrapper no longer resolves, so a completion for a
    /// retired element is discarded here -- no evaluation in a
    /// replacement realm, no event on a dead element). Removal
    /// from the tree is NOT retirement: a detached-but-live
    /// element's fetch still completes and its script still
    /// executes, as in browsers.</summary>
    private void CompleteDynamicScriptFetch(BrowserDocument.Node node, ScriptState state, PageScriptFetchResult? result, PageFetchFailure? failure)
    {
        if (state.FetchState != ScriptFetchState.Fetching) return; // a duplicate or late completion has nothing to release twice
        // The fetch is over, whatever its outcome -- but the
        // load-delay obligation is NOT released here (DS4): it
        // is released by the terminal disposition (the posted
        // execution or error delivery), so a fetched script
        // still queued behind an ordered head keeps holding it.
        // Only the retirement path below releases here, because
        // no terminal delivery will be posted for it.
        if (!DynamicDeliveryLive(node, state))
        {
            // Retired while the fetch was in flight: the outcome
            // is discarded and the obligation ends here, but an
            // ordered entry must still release its position or
            // the queue behind it would hold forever.
            ReleaseLoadDelay(state);
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "the script element was retired while its fetch was in flight";
            if (state.Scheduling == ScriptScheduling.Ordered) DrainOrderedScriptQueue();
            return;
        }
        if (failure is not null || result is null || result.Status is < 200 or > 299)
        {
            // Resource failure: a transport or policy error, or
            // a response whose status is not an ok status (a 404
            // body is not a script, and never executes). The
            // terminal delivery is the element error event.
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = failure?.Message
                ?? (result is null ? "the fetch produced no result" : $"HTTP {result.Status}");
            BrowserDebugLog.Log("script", $"dynamic script fetch failed: {state.RequestUrl}: {state.FetchError}");
        }
        else if (!VerifyScriptIntegrity(state, result.Bytes))
        {
            // Subresource Integrity (DS4): the response's bytes
            // do not match the element's integrity metadata --
            // a resource failure, in the same taxonomy as a
            // transport failure: the error event is the terminal
            // delivery and the bytes never execute.
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "the response's bytes do not match the element's integrity metadata (SRI); the source was not used";
            BrowserDebugLog.Log("script", $"dynamic script integrity failure: {state.RequestUrl}");
        }
        else
        {
            state.FetchState = ScriptFetchState.Fetched;
            state.FinalUrl = result.FinalUrl;
            state.FetchedSource = TextDecoding.DecodeBytes(result.Bytes, result.CharacterSet);
            BrowserDebugLog.Log("script", $"dynamic script fetched: {state.RequestUrl} -> {result.FinalUrl} ({result.Bytes.Length} bytes)");
        }
        if (state.Scheduling == ScriptScheduling.Ordered) DrainOrderedScriptQueue();
        else if (state.FetchState == ScriptFetchState.Fetched)
            scheduler.Post(() => ExecuteDynamicExternalScript(node, state));
        else
            scheduler.Post(() => DeliverDynamicScriptError(node, state));
    }

    /// <summary>Releases the ordered queue's runnable prefix:
    /// entries whose fetch has reached an outcome, in
    /// preparation order. A failed entry releases its position
    /// (its delivery is the error event) and the next entry
    /// proceeds; an entry still fetching holds every entry
    /// behind it. Each delivery is posted as its own task, so
    /// executions keep the queue's one-script-per-task shape and
    /// the microtask checkpoint falls between them, as it does
    /// between the navigation pass's scripts.</summary>
    private void DrainOrderedScriptQueue()
    {
        var progressed = false;
        while (orderedScriptQueue.Count > 0)
        {
            var (node, state) = orderedScriptQueue[0];
            if (state.FetchState == ScriptFetchState.Fetching) break;
            if (OrderedCrossQueueBlocked(state)) break;
            orderedScriptQueue.RemoveAt(0);
            progressed = true;
            if (state.FetchState == ScriptFetchState.Fetched)
                scheduler.Post(() => ExecuteDynamicExternalScript(node, state));
            else if (state.FetchState == ScriptFetchState.Failed)
                scheduler.Post(() => DeliverDynamicScriptError(node, state));
            // Any other state is an entry whose fetch never
            // started or whose record was superseded: drop it
            // and keep draining -- a dead head must not hold
            // the queue.
        }
        // A classic delivery posted here may release an ordered
        // module queued behind it (the cross-queue gate below).
        if (progressed) DrainOrderedModuleQueue();
    }

    /// <summary>The cross-queue half of the ordered gate (DS4,
    /// the ordered-boundary completion): the platform has ONE
    /// list of scripts that will execute in order, and this
    /// coordinator keeps it as two queues -- the ordered classic
    /// queue and the ordered module queue. An entry may proceed
    /// only when no entry with a smaller preparation sequence in
    /// the OTHER queue is still waiting: an ordered module does
    /// not kick ahead of a slow ordered classic inserted before
    /// it, and an ordered classic does not execute ahead of an
    /// ordered module inserted before it that is still
    /// discovering its graph. An entry leaves its queue when its
    /// delivery is POSTED, and the scheduler runs posted tasks
    /// in order, so a successor posted after its cross-queue
    /// predecessor's delivery still runs after it. Each drain
    /// re-invokes the other when it made progress, so a release
    /// on either side re-tests both heads; the re-invocation is
    /// progress-guarded and the queues are finite, so the pair
    /// always settles.</summary>
    private bool OrderedCrossQueueBlocked(ScriptState state)
    {
        foreach (var (_, otherState) in orderedScriptQueue)
            if (otherState.Sequence < state.Sequence) return true;
        foreach (var walk in orderedModuleQueue)
            if (walk.State.Sequence < state.Sequence) return true;
        return false;
    }

    /// <summary>The staleness revalidation every posted delivery
    /// runs first: the bindings live, the state record is still
    /// the preparation instance, and the node wrapper still
    /// resolves to the same node. This is the coordinator's
    /// generation stamp: identity, not ids, so a recycled node
    /// id can never receive a retired script's delivery.</summary>
    private bool DynamicDeliveryLive(BrowserDocument.Node node, ScriptState state) =>
        !disposed
        && scriptStates.TryGetValue(node.Id, out var current) && ReferenceEquals(current, state)
        && ReferenceEquals(document.GetById(node.Id), node);

    /// <summary>Executes one fetched dynamic classic script, as
    /// its own task on the page's queue: the navigation pass's
    /// shape (currentScript pushed around the evaluation; the
    /// source URL is the response's final URL, the script's base
    /// URL after redirects) through the coordinator's evaluation
    /// path. The load event follows the execution in the same
    /// task -- including when the script threw: the throw is the
    /// page's uncaught error (recorded as LastError by the
    /// evaluation), and the error event is reserved for resource
    /// failures.</summary>
    private void ExecuteDynamicExternalScript(BrowserDocument.Node node, ScriptState state)
    {
        // The terminal disposition (DS4): the element's
        // load-delay obligation ends with this task, whether or
        // not the element is still live to be executed -- the
        // obligation was the coordinator's, not the element's.
        ReleaseLoadDelay(state);
        if (!DynamicDeliveryLive(node, state)) return;
        var source = state.FetchedSource ?? "";
        state.FetchedSource = null;
        BrowserDebugLog.Log("script", $"dynamic script executing: {state.RequestUrl} (seq={state.Sequence})");
        EvaluateDynamicScript(node, source, state.FinalUrl ?? state.RequestUrl, "external");
        DispatchScriptEvent(node, "load");
    }

    /// <summary>Delivers a resource failure: the element error
    /// event, as its own task. The fetched body (if the failure
    /// carried one, like a 404 page) never executes.</summary>
    private void DeliverDynamicScriptError(BrowserDocument.Node node, ScriptState state)
    {
        // The terminal disposition (DS4): as for execution, the
        // load-delay obligation ends with this task.
        ReleaseLoadDelay(state);
        if (!DynamicDeliveryLive(node, state)) return;
        BrowserDebugLog.Log("script", $"dynamic script error event: {state.RequestUrl}: {state.FetchError}");
        DispatchScriptEvent(node, "error");
    }

    /// <summary>Dispatches a script load/error event: the
    /// platform's non-bubbling dispatch, built on the existing
    /// event machinery with the bubbles flag honored
    /// (DispatchEventObject's honorBubbles path) rather than a
    /// parallel mechanism. The capture phase runs from the root,
    /// so document capture listeners are reached with the
    /// element as target -- the base loader's RMb watchdog is
    /// exactly that shape, and its stopPropagation call then
    /// prevents the target delivery, as in browsers; the target
    /// phase delivers to the element's listeners and its
    /// handler property; and there is no bubble phase. This is
    /// the general mechanism for non-bubbling events, not a
    /// script special case; the historical DispatchEvent keeps
    /// its always-bubbles behaviour for the pipeline's existing
    /// callers. One standing subset limit, unchanged: window
    /// listeners are not on a node's propagation path in this
    /// codebase, so a window capture listener does not see
    /// resource events here as it would in a browser.</summary>
    private void DispatchScriptEvent(BrowserDocument.Node node, string type)
    {
        var state = new EventState { Type = type, TargetNode = node, Bindings = this, Bubbles = false, Cancelable = false };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        DispatchEventObject(state, eventObject, honorBubbles: true);
    }

    // ---- stylesheet link load/error delivery ----------------------
    // The view settles every <link rel=stylesheet> fetch through
    // the engine's NotifyLinkSettled. Delivery is posted to the
    // page scheduler (never made from a fetch continuation) and
    // fires once per (element, href): a recollection re-settling
    // the same href does not re-fire, a detached element receives
    // nothing, and an element whose href changed since the fetch
    // belongs to a new load cycle the next collection settles.
    // The event reuses the script path's non-bubbling delivery --
    // a link's load does not bubble in a browser either. Kevlar's
    // player bootstrap Promise.all()s exactly this event (the
    // player-css link) with the player script's load; the script
    // half already fired, the link half never did, and the player
    // never initialized.
    private readonly HashSet<string> linkLoadsDelivered = new(StringComparer.Ordinal);

    public void NotifyLinkSettled(BrowserDocument.Node node, string href, bool success)
    {
        scheduler.Post(() =>
        {
            if (disposed) return;
            if (!ReferenceEquals(document.GetById(node.Id), node)) return;
            if (!string.Equals(node.GetAttribute("href"), href, StringComparison.Ordinal)) return;
            if (!linkLoadsDelivered.Add(node.Id + "\n" + href)) return;
            DispatchScriptEvent(node, success ? "load" : "error");
        });
    }

    // ---- DS3: dynamic module scripts ------------------------
    // Preparation classifies a module script to this path (the
    // record's Preparation stays ModuleDeferred: the marker now
    // means the module path owns the record, where DS1 left the
    // path unbuilt). A per-element graph walk discovers the
    // module graph through the persistent realm-owned registry
    // (IModuleScriptHost, implemented by the engine): each
    // module is fetched at most once per realm through the
    // module bridge (the checked CORS-mode transport), the
    // fetch is shared with every other walk and with runtime
    // imports, and the entry is kicked through the native
    // loader only when the walk's whole transitive closure is
    // registered -- the loader links and evaluates; the
    // coordinator never does.
    //
    // The walk's traversal state is its own: the visited set
    // and the pending queue are graph-local (cycle safety lives
    // there) and are never conflated with registry availability,
    // which other walks and the on-demand path also move. A
    // module is registered BEFORE its specifiers are scanned
    // (the navigation pass's order), so a cycle back-edge reads
    // Available, never Fetching: two walks discovering
    // overlapping cyclic graphs cannot wait on each other in a
    // circle, because at most one direction of any cycle can be
    // in flight.
    //
    // Element completion is per element, never per module: two
    // elements naming one module share its single native
    // evaluation identity, and each still kicks (the loader
    // returns the already-evaluated module) and fires its own
    // load. A module graph's failure completes every element
    // waiting on it with an error: a walk parked on a shared
    // fetch wakes to the Failed state and fails in turn.
    private sealed class ModuleWalk
    {
        public required BrowserDocument.Node Node;
        public required ScriptState State;
        public required string EntryKey;
        public readonly Queue<(string Key, Uri? Base)> Pending = new();
        public readonly HashSet<string> Visited = new(StringComparer.Ordinal);
        public string? Failure;
        public bool DiscoveryDone;
        public bool Completed;
    }

    private readonly Dictionary<string, ModuleWalk> moduleWalks = new(StringComparer.Ordinal);
    private readonly List<ModuleWalk> orderedModuleQueue = [];

    /// <summary>Prepares one dynamic module script: the
    /// scheduling category is snapshotted exactly as for classic
    /// scripts (force-async, or an async attribute, delivers on
    /// graph completion; async = false joins the ordered module
    /// queue, whose entries initiate in preparation order), the
    /// entry is captured, and the graph walk starts. Evaluation
    /// is never synchronous at insertion -- modules are deferred
    /// by nature, and the kick is posted as a task when the
    /// graph is ready.</summary>
    private void PrepareModuleScript(BrowserDocument.Node node, ScriptState state)
    {
        state.Preparation = ScriptPreparation.ModuleDeferred;
        state.PreparationDocumentKey = DocumentKeyOf(node);
        state.Scheduling = state.ForceAsync || node.GetAttribute("async") is not null
            ? ScriptScheduling.Async : ScriptScheduling.Ordered;
        state.Sequence = ++scriptSequence;
        if (moduleHost is null || !moduleHost.ModulesReady)
        {
            state.AlreadyStarted = true;
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "native modules are unavailable in this JavaScriptCore build (the module shim export is missing)";
            HoldLoadDelay(state);
            scheduler.Post(() => { if (DynamicDeliveryLive(node, state)) DispatchScriptEvent(node, "error"); ReleaseLoadDelay(state); });
            return;
        }
        var src = node.GetAttribute("src");
        if (!string.IsNullOrEmpty(src))
        {
            state.AlreadyStarted = true;
            state.FetchState = ScriptFetchState.Fetching;
            HoldLoadDelay(state);
            state.RequestUrl = ResolveScriptUrl(src);
            var walk = new ModuleWalk { Node = node, State = state, EntryKey = state.RequestUrl };
            moduleWalks[node.Id] = walk;
            if (state.Scheduling == ScriptScheduling.Ordered) orderedModuleQueue.Add(walk);
            walk.Pending.Enqueue((state.RequestUrl, null));
            ProcessModuleWalk(walk);
            return;
        }
        var source = ScriptTextOf(node);
        // An empty inline module is NOT marked started, the
        // classic rule: it has nothing to run yet, and a later
        // text change must reconsider it.
        if (string.IsNullOrWhiteSpace(source)) return;
        state.AlreadyStarted = true;
        state.FetchState = ScriptFetchState.Fetching;
        HoldLoadDelay(state);
        if (navigation?.CurrentUrl is not { } pageUrl || !Uri.TryCreate(pageUrl, UriKind.Absolute, out var pageUri))
        {
            state.FetchState = ScriptFetchState.Failed;
            state.FetchError = "an inline module has no base URI";
            scheduler.Post(() => { if (DynamicDeliveryLive(node, state)) DispatchScriptEvent(node, "error"); ReleaseLoadDelay(state); });
            return;
        }
        // An inline module's entry key is synthetic and unique
        // to the element; its specifiers resolve against the
        // page URL (the pending item's base), as the navigation
        // pass's inline modules resolve against the document.
        var entryKey = pageUrl + "#module-dyn-" + node.Id;
        state.RequestUrl = entryKey;
        var inlineWalk = new ModuleWalk { Node = node, State = state, EntryKey = entryKey };
        moduleWalks[node.Id] = inlineWalk;
        if (state.Scheduling == ScriptScheduling.Ordered) orderedModuleQueue.Add(inlineWalk);
        moduleHost.RegisterModuleSource(new ModuleRegistryKey(entryKey), source);
        inlineWalk.Pending.Enqueue((entryKey, pageUri));
        ProcessModuleWalk(inlineWalk);
    }

    /// <summary>Advances one graph walk as far as the registry
    /// lets it: available modules are scanned (their specifiers
    /// join the pending queue, resolved against the module's
    /// canonical URL), a failed module fails the walk, a module
    /// another walk is fetching parks this one on the registry's
    /// waiter, and a not-yet-requested module is claimed and its
    /// fetch started (the completion resumes the walk). When
    /// the pending queue drains, discovery is done: the walk's
    /// completion is posted (or, for an ordered module, the
    /// ordered queue is drained).</summary>
    private void ProcessModuleWalk(ModuleWalk walk)
    {
        if (walk.Completed || walk.DiscoveryDone || moduleHost is not { } host) return;
        while (walk.Pending.Count > 0)
        {
            var (key, baseOverride) = walk.Pending.Peek();
            var registryKey = new ModuleRegistryKey(key);
            switch (host.GetModuleState(registryKey))
            {
                case ModuleRegistryState.Available:
                {
                    walk.Pending.Dequeue();
                    if (!host.TryGetModuleSource(registryKey, out var source, out var canonical))
                    {
                        // Available on the state read, sourceless
                        // on this one (a replacement registration
                        // removed it in between): fail the walk
                        // rather than kick a graph the loader
                        // cannot serve.
                        walk.Failure ??= $"the module {key} is registered as available but has no source";
                        continue;
                    }
                    if (!walk.Visited.Add(canonical)) continue;
                    walk.Visited.Add(key);
                    ScanModuleSpecifiers(walk, source, baseOverride ?? new Uri(canonical));
                    continue;
                }
                case ModuleRegistryState.Failed:
                    walk.Pending.Dequeue();
                    walk.Failure ??= host.GetModuleError(registryKey) ?? $"the module {key} failed to load";
                    continue;
                case ModuleRegistryState.Fetching:
                    // Another walk (or the pass, or the on-demand
                    // path) owns this fetch: park until the
                    // registry settles the key. The key stays at
                    // the head of the queue; resumption
                    // reprocesses it in its settled state.
                    host.WhenModuleSettled(registryKey, _ => scheduler.Post(() =>
                    {
                        if (!walk.Completed) ProcessModuleWalk(walk);
                    }));
                    return;
                case ModuleRegistryState.NotRequested:
                    if (!host.TryBeginModuleFetch(registryKey))
                        continue; // lost a claim race: re-read the state
                    walk.Pending.Dequeue();
                    StartModuleFetch(walk, key);
                    return; // the fetch completion resumes the walk
            }
        }
        walk.DiscoveryDone = true;
        if (walk.State.Scheduling == ScriptScheduling.Ordered) DrainOrderedModuleQueue();
        else if (walk.Failure is not null) scheduler.Post(() => DeliverModuleError(walk));
        else scheduler.Post(() => KickModuleWalk(walk));
    }

    /// <summary>Scans one registered module's static specifiers
    /// into the walk's pending queue, resolved against the
    /// module's own URL -- the navigation pass's discovery rules
    /// (a bare specifier without an import map fails; a
    /// specifier that does not resolve fails).</summary>
    private void ScanModuleSpecifiers(ModuleWalk walk, string source, Uri baseUri)
    {
        foreach (var specifier in ModuleGraphScanner.Specifiers(source))
        {
            if (!Uri.TryCreate(specifier, UriKind.Absolute, out _) && !specifier.StartsWith('/') && !specifier.StartsWith("./", StringComparison.Ordinal) && !specifier.StartsWith("../", StringComparison.Ordinal))
            {
                walk.Failure ??= $"the bare specifier '{specifier}' needs an import map, which is not supported; the module was not executed";
                return;
            }
            Uri depUri;
            try { depUri = new Uri(baseUri, specifier); }
            catch (Exception ex) { walk.Failure ??= $"the specifier '{specifier}' does not resolve: {ex.Message}"; return; }
            var dep = depUri.AbsoluteUri;
            if (!walk.Visited.Contains(dep)) walk.Pending.Enqueue((dep, null));
        }
    }

    private void StartModuleFetch(ModuleWalk walk, string key)
    {
        BrowserDebugLog.Log("script", $"dynamic module fetch started: {key} (seq={walk.State.Sequence})");
        // No load-delay increment here (DS4): the obligation is
        // per ELEMENT -- held at preparation, released at the
        // element's terminal disposition -- so a graph's fetch
        // count never was the obligation's lifetime. DS3 counted
        // fetches in this counter; DS4's accounting replaces
        // that with the element obligation.
        if (network is null)
        {
            // No network bridge in this context: the fetch fails
            // as a resource failure, delivered through the queue
            // like any other completion -- never inline in the
            // inserting operation.
            scheduler.Post(() => CompleteModuleFetchForWalk(walk, key, null,
                new PageFetchFailure("dynamic module fetch has no network bridge in this context")));
            return;
        }
        network.FetchModuleScript(key, (result, failure) => CompleteModuleFetchForWalk(walk, key, result, failure));
    }

    /// <summary>A dynamic module fetch's completion: runs as a
    /// task on the page's queue (the bridge's delivery
    /// contract). The REGISTRY settles first, whatever became of
    /// the element that claimed the fetch -- a claim must always
    /// be settled, because other walks may be parked on the key,
    /// and a retired element must not take their completion down
    /// with it. Only then does the claiming walk resume: a
    /// fetched module is scanned (registered under its final
    /// URL; its specifiers resolve against that URL) and
    /// discovery continues. Removal from the tree is not
    /// retirement, the classic rule; a released element retires
    /// its walk silently.</summary>
    private void CompleteModuleFetchForWalk(ModuleWalk walk, string requestedKey, PageModuleFetchResult? result, PageFetchFailure? failure)
    {
        if (moduleHost is not { } host) return;
        var registryKey = new ModuleRegistryKey(requestedKey);
        string? fetchedSource = null;
        string? finalUrl = null;
        try
        {
            if (failure is not null || result is null)
                host.FailModuleFetch(registryKey, failure?.Message ?? "the fetch produced no result");
            else if (result.Status is < 200 or > 299)
                host.FailModuleFetch(registryKey, $"HTTP {result.Status}");
            else if (result.ContentType is { } contentType && !IsJavaScriptModuleMime(contentType))
                host.FailModuleFetch(registryKey, $"the response MIME type '{contentType}' is not a JavaScript MIME type; the module was not executed");
            else
            {
                fetchedSource = TextDecoding.DecodeBytes(result.Bytes, result.CharacterSet);
                finalUrl = result.FinalUrl;
                host.CompleteModuleFetch(registryKey, fetchedSource, finalUrl);
            }
        }
        catch (ObjectDisposedException) { return; } // the realm went away mid-settle; nothing may complete
        if (walk.Completed || disposed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) { RetireModuleWalk(walk); return; }
        if (fetchedSource is not null && finalUrl is not null)
        {
            // The fetched module was registered (under its final
            // URL) BEFORE its specifiers are scanned, so a cycle
            // back-edge to it reads Available, never Fetching.
            if (walk.Visited.Add(finalUrl))
            {
                walk.Visited.Add(requestedKey);
                ScanModuleSpecifiers(walk, fetchedSource, new Uri(finalUrl));
            }
        }
        else if (host.GetModuleState(registryKey) == ModuleRegistryState.Failed)
        {
            walk.Failure ??= host.GetModuleError(registryKey) ?? $"the module {requestedKey} failed to load";
        }
        ProcessModuleWalk(walk);
    }

    /// <summary>The module MIME test, mirroring the navigation
    /// pass's IsJavaScriptMime (BrowserPageView): a module
    /// response whose content type is present and not a
    /// JavaScript type is a resource failure and never
    /// registers.</summary>
    private static bool IsJavaScriptModuleMime(string contentType) =>
        contentType.Trim().ToLowerInvariant() is
            "text/javascript" or "application/javascript"
            or "text/ecmascript" or "application/ecmascript"
            or "text/jscript" or "application/x-javascript" or "text/x-javascript"
            or "application/x-ecmascript" or "text/x-ecmascript";

    /// <summary>Retires a walk whose element is gone: no kick,
    /// no event, and an ordered queue behind it is released.</summary>
    private void RetireModuleWalk(ModuleWalk walk)
    {
        walk.Completed = true;
        ReleaseLoadDelay(walk.State);
        moduleWalks.Remove(walk.Node.Id);
        if (orderedModuleQueue.Remove(walk)) DrainOrderedModuleQueue();
    }

    /// <summary>Releases the ordered module queue's runnable
    /// head: an entry whose discovery has finished, in
    /// preparation order. A head still discovering holds every
    /// entry behind it; a failed head delivers its error and
    /// releases its position. Each completion is posted as its
    /// own task, the classic queues' shape.</summary>
    private void DrainOrderedModuleQueue()
    {
        var progressed = false;
        while (orderedModuleQueue.Count > 0)
        {
            var head = orderedModuleQueue[0];
            if (head.Completed) { orderedModuleQueue.RemoveAt(0); progressed = true; continue; }
            if (!head.DiscoveryDone) break;
            if (OrderedCrossQueueBlocked(head.State)) break;
            orderedModuleQueue.RemoveAt(0);
            progressed = true;
            if (head.Failure is not null) scheduler.Post(() => DeliverModuleError(head));
            else scheduler.Post(() => KickModuleWalk(head));
        }
        // A module kick posted here may release an ordered
        // classic queued behind it (the cross-queue gate above).
        if (progressed) DrainOrderedScriptQueue();
    }

    /// <summary>Delivers a module graph failure: the element
    /// error event, as its own task. Every element whose walk
    /// depended on the failed module delivers its own -- a
    /// shared failure is not one element's event.</summary>
    private void DeliverModuleError(ModuleWalk walk)
    {
        if (walk.Completed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) { RetireModuleWalk(walk); return; }
        walk.Completed = true;
        moduleWalks.Remove(walk.Node.Id);
        walk.State.FetchState = ScriptFetchState.Failed;
        walk.State.FetchError = walk.Failure;
        BrowserDebugLog.Log("script", $"dynamic module error event: {walk.EntryKey}: {walk.Failure}");
        DispatchScriptEvent(walk.Node, "error");
        ReleaseLoadDelay(walk.State);
    }

    /// <summary>Kicks one prepared dynamic module element
    /// through the native loader, as its own task on the page's
    /// queue. The kick's initiation is the completion the
    /// element observes: Chrome measurement (DS3, the
    /// ds3-chrome probe) puts the load event AT evaluation
    /// initiation -- a module whose evaluation throws still
    /// fires load (the throw is the page's uncaught error), and
    /// a top-level await does not hold the event (load fired
    /// with only the module's synchronous prefix run; the
    /// await's continuation landed some 300ms later). The
    /// settlement is still observed: an evaluation rejection is
    /// recorded on the state record as the page's uncaught
    /// error, the classic taxonomy. currentScript is never
    /// pushed for module evaluation, so a module reads null --
    /// DS1's contract, fixture-verified on this path in section
    /// 149.</summary>
    private void KickModuleWalk(ModuleWalk walk)
    {
        if (walk.Completed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) { RetireModuleWalk(walk); return; }
        if (moduleHost is not { } host) { RetireModuleWalk(walk); return; }
        walk.Completed = true;
        moduleWalks.Remove(walk.Node.Id);
        walk.State.FetchState = ScriptFetchState.Fetched;
        Task<string?> evaluation;
        try { evaluation = host.StartModuleEntry(walk.EntryKey, navigation?.CurrentUrl ?? ""); }
        catch (ObjectDisposedException) { return; }
        // The load delivery is posted, not fired inline: the
        // native evaluation's synchronous prefix runs as the
        // queue's jobs turn (the microtask checkpoint between
        // this task and the next), and Chrome's order is the
        // prefix first, the event second -- both inside the
        // same turn, some 300ms before a top-level await's
        // continuation in the measured fixture.
        var loadNode = walk.Node;
        var loadState = walk.State;
        scheduler.Post(() => { if (DynamicDeliveryLive(loadNode, loadState)) DispatchScriptEvent(loadNode, "load"); ReleaseLoadDelay(loadState); });
        _ = evaluation.ContinueWith(t =>
        {
            var error = t.Status == TaskStatus.RanToCompletion ? t.Result
                : t.Exception?.GetBaseException().Message ?? "the module evaluation faulted";
            if (error is not null) scheduler.Post(() => RecordModuleEvaluationError(walk, error));
        }, TaskScheduler.Default);
    }

    private void RecordModuleEvaluationError(ModuleWalk walk, string error)
    {
        if (disposed) return;
        if (!DynamicDeliveryLive(walk.Node, walk.State)) return;
        walk.State.LastError = error;
        BrowserDebugLog.Log("script", $"dynamic module evaluation error (the page's uncaught error): {walk.EntryKey}: {error}");
    }

    /// <summary>The coordinator-owned currentScript stack:
    /// pushed for the duration of every classic script execution
    /// (the navigation pass's, through the engine, and dynamic
    /// inline execution here) and popped on completion, so a
    /// script that synchronously inserts another script sees its
    /// own association restored afterwards. Module evaluation
    /// never pushes; timer and event callbacks run unpushed and
    /// read null.</summary>
    internal void PushCurrentScript(BrowserDocument.Node node) => currentScriptStack.Push(node);

    internal void PopCurrentScript()
    {
        if (currentScriptStack.Count > 0) currentScriptStack.Pop();
    }

    private static IntPtr GetCurrentScript(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var bindings = target.Bindings;
        return bindings.currentScriptStack.Count > 0
            ? bindings.WrapElement(bindings.currentScriptStack.Peek())
            : JSValueMakeNull(ctx);
    }

    /// <summary>Records that the navigation pass executed this
    /// script element (called through the engine from the pass's
    /// execution path): the already-started flag is what a later
    /// clone carries, so a clone of an executed parser script
    /// does not execute either.</summary>
    internal void MarkScriptExecuted(BrowserDocument.Node node)
    {
        var state = GetOrCreateScriptState(node);
        state.AlreadyStarted = true;
        if (state.Preparation == ScriptPreparation.Unprepared)
            state.Preparation = ScriptPreparation.Prepared;
    }

    /// <summary>Fragment-parsing provenance (innerHTML,
    /// insertAdjacentHTML): scripts the fragment parser produces
    /// are marked already-started at creation -- they must never
    /// execute, however they are later inserted -- EXCEPT inside
    /// template content, where inertness comes from
    /// connectedness instead, so a stamped clone of template
    /// content executes (the Chrome shape). Called at the two
    /// InsertFragment call sites with exactly the roots that
    /// parse inserted, inside the same operation -- ahead of
    /// the drain.</summary>
    private void NoteFragmentScripts(IReadOnlyList<BrowserDocument.Node> insertedRoots, BrowserDocument.Node insertionScope)
    {
        void Visit(BrowserDocument.Node node, bool inertZone)
        {
            if (IsScriptElement(node))
            {
                var state = GetOrCreateScriptState(node);
                state.Provenance = ScriptProvenance.Fragment;
                if (!inertZone) state.AlreadyStarted = true;
            }
            foreach (var child in node.Children) Visit(child, inertZone);
            if (document.TemplateContentOf(node) is { } content)
                foreach (var child in content.Children) Visit(child, true);
        }
        var scopeInert = InTemplateContent(insertionScope);
        foreach (var root in insertedRoots) Visit(root, scopeInert);
    }

    /// <summary>Cloning carries the source's already-started
    /// flag (the standard's cloning steps for script elements):
    /// a clone of a started script never executes; a clone of an
    /// unstarted one is a fresh script-created element (its
    /// creation was stamped by the create case in the mutation
    /// handler) and executes on insertion.</summary>
    private void CarryScriptStateToClone(BrowserDocument.Node source, BrowserDocument.Node clone)
    {
        void Carry(BrowserDocument.Node sourceNode, BrowserDocument.Node cloneNode)
        {
            if (IsScriptElement(sourceNode) && IsScriptElement(cloneNode))
            {
                var sourceState = ScriptStateOf(sourceNode);
                var cloneState = GetOrCreateScriptState(cloneNode);
                cloneState.AlreadyStarted = sourceState.AlreadyStarted;
                cloneState.Preparation = ScriptPreparation.Unprepared;
            }
            var sourceChildren = sourceNode.Children;
            var cloneChildren = cloneNode.Children;
            for (int i = 0; i < sourceChildren.Count && i < cloneChildren.Count; i++)
                Carry(sourceChildren[i], cloneChildren[i]);
            if (document.TemplateContentOf(sourceNode) is { } sourceContent && document.TemplateContentOf(cloneNode) is { } cloneContent)
            {
                var sourceContentChildren = sourceContent.Children;
                var cloneContentChildren = cloneContent.Children;
                for (int i = 0; i < sourceContentChildren.Count && i < cloneContentChildren.Count; i++)
                    Carry(sourceContentChildren[i], cloneContentChildren[i]);
            }
        }
        Carry(source, clone);
    }

    // ---- DS1: the HTMLScriptElement members ----------------------
    // Class-table-shaped callbacks registered on the interface
    // prototype by InstallMigratedMembers group (7), dispatched
    // through the brand-validating adapters (ScriptElement
    // brand). src is the exception: it reuses the shared table
    // implementation (GetSrc / SetSrc) directly.

    private static IntPtr GetScriptReflectedAttribute(IntPtr ctx, IntPtr obj, string name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target?.Node.GetAttribute(name) ?? "");
    }

    private static bool SetScriptReflectedAttribute(IntPtr ctx, IntPtr obj, string name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, name, ToManagedString(ctx, value)));
    }

    private static IntPtr GetScriptBooleanAttribute(IntPtr ctx, IntPtr obj, string name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return JSValueMakeBoolean(ctx, target is not null && target.Node.GetAttribute(name) is not null);
    }

    private static bool SetScriptBooleanAttribute(IntPtr ctx, IntPtr obj, string name, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueToBoolean(ctx, value)) target.Bindings.document.SetAttribute(target.Node, name, "");
            else target.Bindings.document.RemoveAttribute(target.Node, name);
        });
    }

    /// <summary>script.async, Chrome-measured semantics
    /// (base-boot verification, Checks section 148): the getter
    /// is the force-async state OR the content attribute. The
    /// setter clears the force-async state and reflects the
    /// value into the content attribute (present iff true) --
    /// so a parser-inserted script carrying the attribute whose
    /// async property is set false reads false, as in Chrome.
    /// An async attribute change through any other path also
    /// clears the state (the Mutated collector's attribute
    /// case). Before this correction (DS1) the setter was
    /// state-only: created scripts set true read back true but
    /// grew no attribute, and the parser-attribute case above
    /// diverged.</summary>
    private static IntPtr GetScriptAsync(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx,
            target.Bindings.ScriptStateOf(target.Node).ForceAsync || target.Node.GetAttribute("async") is not null);
    }

    private static bool SetScriptAsync(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            target.Bindings.GetOrCreateScriptState(target.Node).ForceAsync = false;
            if (JSValueToBoolean(ctx, value)) target.Bindings.document.SetAttribute(target.Node, "async", "");
            else target.Bindings.document.RemoveAttribute(target.Node, "async");
        });
    }

    private static IntPtr GetScriptDefer(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptBooleanAttribute(ctx, obj, "defer", out exception);

    private static bool SetScriptDefer(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptBooleanAttribute(ctx, obj, "defer", value, out exception);

    private static IntPtr GetScriptNoModule(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptBooleanAttribute(ctx, obj, "nomodule", out exception);

    private static bool SetScriptNoModule(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptBooleanAttribute(ctx, obj, "nomodule", value, out exception);

    private static IntPtr GetScriptType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptReflectedAttribute(ctx, obj, "type", out exception);

    private static bool SetScriptType(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptReflectedAttribute(ctx, obj, "type", value, out exception);

    private static IntPtr GetScriptReferrerPolicy(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptReflectedAttribute(ctx, obj, "referrerpolicy", out exception);

    private static bool SetScriptReferrerPolicy(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptReflectedAttribute(ctx, obj, "referrerpolicy", value, out exception);

    /// <summary>script.integrity: content-attribute reflection
    /// only. No SRI enforcement exists anywhere in the fetch
    /// pipeline (step 0, Q6); the surface does not imply any.</summary>
    private static IntPtr GetScriptIntegrity(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptReflectedAttribute(ctx, obj, "integrity", out exception);

    private static bool SetScriptIntegrity(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptReflectedAttribute(ctx, obj, "integrity", value, out exception);

    /// <summary>script.text: the concatenated child text (the
    /// same walk as textContent); the setter replaces all
    /// children with one text node -- its mutations re-enter
    /// preparation through the journal like any other text
    /// change.</summary>
    private static IntPtr GetScriptText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return MakeString(ctx, target is null ? "" : target.Bindings.ScriptTextOf(target.Node));
    }

    private static bool SetScriptText(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            var document = target.Bindings.document;
            var node = target.Node;
            foreach (var child in node.Children) document.Remove(node, child);
            var text = ToManagedString(ctx, value);
            if (text.Length > 0) document.Insert(node, document.CreateText(text));
        });
    }

    /// <summary>script.crossOrigin: the CORS settings attribute
    /// reflection -- absent reads null, "use-credentials" (any
    /// case) reads "use-credentials", anything else present
    /// reads "anonymous"; the setter sanitizes the same way and
    /// null removes the attribute.</summary>
    private static IntPtr GetScriptCrossOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var attribute = target.Node.GetAttribute("crossorigin");
        if (attribute is null) return JSValueMakeNull(ctx);
        return MakeString(ctx, string.Equals(attribute, "use-credentials", StringComparison.OrdinalIgnoreCase) ? "use-credentials" : "anonymous");
    }

    private static bool SetScriptCrossOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        return Guard(ctx, ref exception, () =>
        {
            if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
                target.Bindings.document.RemoveAttribute(target.Node, "crossorigin");
            else
            {
                var text = ToManagedString(ctx, value);
                target.Bindings.document.SetAttribute(target.Node, "crossorigin",
                    string.Equals(text, "use-credentials", StringComparison.OrdinalIgnoreCase) ? "use-credentials" : "anonymous");
            }
        });
    }

    /// <summary>The script event-handler attributes (onload /
    /// onerror): the handler-property half of the one listeners
    /// registry, mirroring the window handler properties
    /// (WindowHandlerSet) -- replacing the property removes the
    /// old IsHandlerProp registration, a callable value is
    /// protected and registered, anything else clears the slot.
    /// The value store is per (node, type). Delivery of load /
    /// error is DS2's; the attribute surface and its
    /// registration land now.</summary>
    private static IntPtr GetScriptHandler(IntPtr ctx, IntPtr obj, string type, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        return target.Bindings.scriptHandlerValues.TryGetValue(target.Node.Id + "\n" + type, out var fn) ? fn : JSValueMakeNull(ctx);
    }

    private static bool SetScriptHandler(IntPtr ctx, IntPtr obj, string type, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var bindings = target.Bindings;
        if (!bindings.listeners.TryGetValue(target.Node.Id, out var byType)) bindings.listeners[target.Node.Id] = byType = new(StringComparer.Ordinal);
        if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
        var old = list.FindIndex(e => e.IsHandlerProp);
        if (old >= 0) { JSValueUnprotect(bindings.context, list[old].Function); list.RemoveAt(old); }
        bindings.scriptHandlerValues.Remove(target.Node.Id + "\n" + type);
        if (JSValueIsObject(ctx, value) && JSObjectIsFunction(ctx, value))
        {
            JSValueProtect(bindings.context, value);
            list.Add(new ListenerEntry(value, false, false, true));
            bindings.scriptHandlerValues[target.Node.Id + "\n" + type] = value;
        }
        return true;
    }

    private static IntPtr GetScriptOnload(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptHandler(ctx, obj, "load", out exception);

    private static bool SetScriptOnload(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptHandler(ctx, obj, "load", value, out exception);

    private static IntPtr GetScriptOnerror(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetScriptHandler(ctx, obj, "error", out exception);

    private static bool SetScriptOnerror(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetScriptHandler(ctx, obj, "error", value, out exception);

    private void ForEachInComposedTree(BrowserDocument.Node node, Action<BrowserDocument.Node> action)
    {
        action(node);
        foreach (var child in document.Descendants(node))
        {
            action(child);
            if (document.ShadowRootOf(child) is { } shadow)
                ForEachInComposedTree(shadow, action);
        }
        if (document.ShadowRootOf(node) is { } own)
            ForEachInComposedTree(own, action);
    }

    /// <summary>Insertion/removal detection for lifecycle callbacks,
    /// off the same mutation journal MutationObserver uses.
    /// Delivery is synchronous at the mutation point. A move across
    /// the connected boundary fires disconnected (for a connected
    /// old parent) then connected (for a connected new parent), as
    /// the removal-then-insertion steps do.</summary>
    /// <summary>QS-trace only: watch the mutation journal for the
    /// kevlar stamp moves -- fragment insertions and any mutation
    /// whose node or parent is a yt-icon-button. Never throws.</summary>
    private void OnDocumentMutatedForQsTrace(BrowserMutation mutation)
    {
        if (!QsTraceEnabled || disposed) return;
        if (mutation.Kind is "attribute" or "text") return;
        try
        {
            var node = document.GetById(mutation.NodeId);
            if (node is null) return;
            var newParent = mutation.NewParentId is { } np ? document.GetById(np) : null;
            var oldParent = mutation.OldParentId is { } op ? document.GetById(op) : null;
            var isFrag = node.Name == "#document-fragment";
            var isIcon = node.Name == "yt-icon-button";
            var parentIcon = newParent?.Name == "yt-icon-button" || oldParent?.Name == "yt-icon-button";
            if (!isFrag && !isIcon && !parentIcon) return;
            var kids = isFrag || isIcon
                ? $" kids={node.Children.Count} [{string.Join(",", node.Children.Take(8).Select(c => c.Name ?? "?"))}]"
                : "";
            var btn = isFrag ? BrowserSelector.Parse("#button").QueryAll(document, node).FirstOrDefault() : null;
            BrowserDebugLog.Log("qstrace", $"mut kind={mutation.Kind} node={node.Name}#{node.Id}{kids} oldParent={(oldParent is null ? "null" : oldParent.Name + "#" + oldParent.Id)} newParent={(newParent is null ? "null" : newParent.Name + "#" + newParent.Id)}" + (isFrag ? $" fragHasButton={(btn is null ? "no" : btn.Name + "#" + btn.Id)}" : ""));
        }
        catch { /* trace only */ }
    }

    private void OnDocumentMutatedForCustomElements(BrowserMutation mutation)
    {
        if (disposed) return;
        if (mutation.Kind == "release")
        {
            customizedElements.Remove(mutation.NodeId);
            return;
        }
        if (mutation.Kind is not ("move" or "detach")) return;
        if (customizedElements.Count == 0 && customElementRegistry.Count == 0) return;
        var node = document.GetById(mutation.NodeId);
        if (node is null) return;
        var oldParent = mutation.OldParentId is null ? null : document.GetById(mutation.OldParentId);
        var wasConnected = oldParent is not null && IsEffectivelyConnected(oldParent);
        var isConnected = IsEffectivelyConnected(node);
        if (mutation.Kind == "detach" && node.Parent is not null) return;
        if (wasConnected) ForEachInComposedTree(node, FireDisconnected);
        if (isConnected)
        {
            // An element can enter the connected tree carrying a
            // definition it was never upgraded with - the template
            // case: it sat in inert content while its definition
            // registered, unreachable by the define sweep and by
            // upgrade-on-wrap's inert guard. Upgrade such elements
            // now, on entry; UpgradeElement fires their connected
            // callback itself, so the pass below skips them.
            var upgradedOnEntry = new HashSet<string>();
            ForEachInComposedTree(node, n =>
            {
                var wasCustomized = customizedElements.ContainsKey(n.Id);
                MaybeUpgradeOnWrap(n);
                if (!wasCustomized && customizedElements.ContainsKey(n.Id)) upgradedOnEntry.Add(n.Id);
            });
            ForEachInComposedTree(node, n => { if (!upgradedOnEntry.Contains(n.Id)) FireConnected(n); });
        }
    }

    private IntPtr InterfaceHasInstance(IntPtr ctx, IntPtr thisObject, IntPtr[] args)
    {
        if (args.Length < 1 || !JSValueIsObject(ctx, args[0]))
            return JSValueMakeBoolean(ctx, false);
        if (!interfaceNames.TryGetValue(thisObject, out var name))
        {
            // A user constructor that inherited a platform
            // Symbol.hasInstance (class X extends HTMLElement):
            // fall back to the ordinary prototype-chain walk
            // (isPrototypeOf), without which every such
            // instanceof reads false. The walk runs in script:
            // the native prototype accessor is unreliable on
            // class-object wrappers in this build.
            if (ordinaryInstanceOfHelper == IntPtr.Zero) return JSValueMakeBoolean(ctx, false);
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, args[0]);
                Marshal.WriteIntPtr(buffer, IntPtr.Size, thisObject);
                var result = JSObjectCallAsFunction(ctx, ordinaryInstanceOfHelper, JSContextGetGlobalObject(ctx), 2, buffer, out _);
                return JSValueMakeBoolean(ctx, result != IntPtr.Zero && JSValueToBoolean(ctx, result));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        var obj = args[0];
        if (obj == JSContextGetGlobalObject(ctx))
            return JSValueMakeBoolean(ctx, name is "EventTarget" or "Window");
        if (name == "NodeList")
        {
            if (JSValueToBoolean(ctx, GetNamedProp(ctx, obj, "__nctNodeList")))
                return JSValueMakeBoolean(ctx, true);
            NodeListTarget? listTarget = null;
            try { listTarget = NodeListTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, listTarget is not null);
        }
        if (name == "DOMTokenList")
        {
            ClassListTarget? tokenTarget = null;
            try { tokenTarget = ClassListTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, tokenTarget is not null);
        }
        MqlState? mql = null;
        try { mql = MqlOf(obj); } catch (InvalidCastException) { }
        if (mql is not null)
            return JSValueMakeBoolean(ctx, name is "MediaQueryList" or "EventTarget");
        if (name == "HTMLCollection")
        {
            LiveCollectionTarget? live = null;
            try { live = LiveTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, live is not null);
        }
        if (name == "NamedNodeMap")
        {
            NamedNodeMapTarget? mapTarget = null;
            try { mapTarget = NamedNodeMapTargetOf(obj); } catch (InvalidCastException) { }
            return JSValueMakeBoolean(ctx, mapTarget is not null);
        }
        if (name == "DocumentType")
            return JSValueMakeBoolean(ctx, JSValueToBoolean(ctx, GetNamedProp(ctx, obj, "__nctDocumentType")));
        if (JSValueToBoolean(ctx, GetNamedProp(ctx, obj, "__nctDetachedDocument")))
            return JSValueMakeBoolean(ctx, name is "EventTarget" or "Node" or "Document");
        // Node wrappers carry a Target in their private data and
        // event objects an EventState; both casts are blind, so each
        // is attempted under a guard and the other is tried on a miss.
        Target? target = null;
        try { target = TargetOf(obj); } catch (InvalidCastException) { }
        if (target is not null)
        {
            var node = target.Node;
            if (name == "HTMLUnknownElement")
                return JSValueMakeBoolean(ctx, target.Bindings.IsHtmlUnknownElement(node));
            if (TagInterfaces.TryGetValue(name, out var tagSet))
                return JSValueMakeBoolean(ctx, node.Kind == BrowserNodeKind.Element && !InSvgSubtree(node)
                    && node.Name is not null && tagSet.Contains(node.Name));
            return JSValueMakeBoolean(ctx, name switch
            {
                "EventTarget" or "Node" => true,
                "Document" => node.Kind == BrowserNodeKind.Document,
                "Element" => node.Kind == BrowserNodeKind.Element,
                "HTMLElement" => node.Kind == BrowserNodeKind.Element && !InSvgSubtree(node),
                "ShadowRoot" => node.Kind == BrowserNodeKind.Element && target.Bindings.document.HostOf(node) is not null,
                "HTMLTemplateElement" => BrowserDocument.IsTemplateElement(node),
                "DocumentFragment" => target.Bindings.fragmentIds.Contains(node.Id) || target.Bindings.document.TemplateHostOf(node) is not null,
                "CharacterData" => node.Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment,
                "Text" => node.Kind == BrowserNodeKind.Text,
                "Comment" => node.Kind == BrowserNodeKind.Comment,
                _ => false,
            });
        }
        EventState? state = null;
        try { state = EventStateOf(obj); } catch (InvalidCastException) { }
        if (state is not null)
            return JSValueMakeBoolean(ctx, name switch
            {
                "Event" => true,
                "CustomEvent" => state.IsCustom,
                "PromiseRejectionEvent" => state.IsPromiseRejection,
                "UIEvent" => state.Kind is "UIEvent" or "MouseEvent" or "PointerEvent" or "KeyboardEvent" or "FocusEvent" or "WheelEvent" or "InputEvent" or "CompositionEvent",
                "MouseEvent" => state.Kind is "MouseEvent" or "PointerEvent" or "WheelEvent",
                "PointerEvent" => state.Kind == "PointerEvent",
                "KeyboardEvent" => state.Kind == "KeyboardEvent",
                "FocusEvent" => state.Kind == "FocusEvent",
                "WheelEvent" => state.Kind == "WheelEvent",
                "InputEvent" => state.Kind == "InputEvent",
                "CompositionEvent" => state.Kind == "CompositionEvent",
                "AnimationEvent" => state.Kind == "AnimationEvent",
                "MediaQueryListEvent" => state.Kind == "MediaQueryListEvent",
                _ => false
            });
        if (name is "DOMException" or "CustomElementRegistry")
        {
            // Plain-object interfaces whose instances are not node
            // wrappers: resolve by the ordinary prototype walk
            // (DOMException instances are built on
            // DOMException.prototype; the customElements object is
            // chained to CustomElementRegistry.prototype).
            if (ordinaryInstanceOfHelper == IntPtr.Zero) return JSValueMakeBoolean(ctx, false);
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, obj);
                Marshal.WriteIntPtr(buffer, IntPtr.Size, thisObject);
                var result = JSObjectCallAsFunction(ctx, ordinaryInstanceOfHelper, JSContextGetGlobalObject(ctx), 2, buffer, out _);
                return JSValueMakeBoolean(ctx, result != IntPtr.Zero && JSValueToBoolean(ctx, result));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return JSValueMakeBoolean(ctx, false);
    }

    private static IntPtr GetEventDetail(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        return state is null || state.Detail == IntPtr.Zero ? JSValueMakeUndefined(ctx) : state.Detail;
    }

    private static IntPtr GetEventBubbles(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Bubbles ?? false);
    }

    private static IntPtr GetEventCancelable(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Cancelable ?? false);
    }

    private static IntPtr GetEventDefaultPrevented(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, EventStateOf(obj)?.Prevented ?? false);
    }

    private IntPtr PlatformDispatch(IntPtr ctx, string name, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        switch (name)
        {
            case "base64.atob": return Base64(ctx, args, decode: true, ref exception);
            case "base64.btoa": return Base64(ctx, args, decode: false, ref exception);
            case "perf.mark": return PerformanceMark(ctx, args, ref exception);
            case "perf.measure": return PerformanceMeasure(ctx, args, ref exception);
            case "perf.clearMarks": PerformanceClear(args, "mark"); return JSValueMakeUndefined(ctx);
            case "perf.clearMeasures": PerformanceClear(args, "measure"); return JSValueMakeUndefined(ctx);
            case "perf.getEntries": return PerformanceEntries(ctx, null, null);
            case "perf.getEntriesByType": return PerformanceEntries(ctx, args.Length > 0 ? ToManagedString(ctx, args[0]) : null, null);
            case "perf.getEntriesByName": return PerformanceEntries(ctx, args.Length > 1 ? ToManagedString(ctx, args[1]) : null, args.Length > 0 ? ToManagedString(ctx, args[0]) : null);
            case "crypto.getRandomValues": return CryptoGetRandomValues(ctx, args, ref exception);
            case "crypto.randomUUID": return CryptoRandomUuid(ctx);
            case "crypto.digest": return CryptoDigest(ctx, args, ref exception);
            default: return JSValueMakeUndefined(ctx);
        }
    }

    // atob/btoa follow the HTML forgiving-base64 rules: whitespace is
    // stripped, missing padding is supplied, and anything outside the
    // alphabet (or a code point above 255 for btoa) is an
    // InvalidCharacterError. Strings are byte strings: code point =
    // byte value.
    private IntPtr Base64(IntPtr ctx, IntPtr[] args, bool decode, ref IntPtr exception)
    {
        if (args.Length < 1) { exception = MakeNamedError("TypeError", (decode ? "atob" : "btoa") + " requires an argument."); return JSValueMakeUndefined(ctx); }
        var input = ToManagedString(ctx, args[0]);
        if (!decode)
        {
            var bytes = new byte[input.Length];
            for (int i = 0; i < input.Length; i++)
            {
                if (input[i] > 255) { exception = MakeNamedError("InvalidCharacterError", "The string to be encoded contains characters outside of the Latin1 range."); return JSValueMakeUndefined(ctx); }
                bytes[i] = (byte)input[i];
            }
            return MakeString(ctx, Convert.ToBase64String(bytes));
        }
        var stripped = new string(input.Where(c => c is not (' ' or '\t' or '\n' or '\f' or '\r')).ToArray());
        if (stripped.Length % 4 == 1) { exception = MakeNamedError("InvalidCharacterError", "The string to be decoded is not correctly encoded."); return JSValueMakeUndefined(ctx); }
        var body = stripped.TrimEnd('=');
        if (stripped.Length - body.Length > 2 || body.Contains('='))
        { exception = MakeNamedError("InvalidCharacterError", "The string to be decoded is not correctly encoded."); return JSValueMakeUndefined(ctx); }
        var padded = body + new string('=', (4 - body.Length % 4) % 4);
        byte[] decoded;
        try { decoded = Convert.FromBase64String(padded); }
        catch (FormatException) { exception = MakeNamedError("InvalidCharacterError", "The string to be decoded is not correctly encoded."); return JSValueMakeUndefined(ctx); }
        var chars = new ushort[decoded.Length];
        for (int i = 0; i < decoded.Length; i++) chars[i] = decoded[i];
        var jsString = JSStringCreateWithCharacters(chars, (nuint)chars.Length);
        var result = JSValueMakeString(ctx, jsString);
        JSStringRelease(jsString);
        return result;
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

    private sealed class PlatformMeasureException(string message) : Exception(message);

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

    private delegate void ArrayBufferDeallocator(IntPtr bytes, IntPtr deallocatorContext);
    private static readonly ArrayBufferDeallocator arrayBufferDeallocator = (bytes, _) => CryptoFree(bytes);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "malloc")] private static extern IntPtr CryptoMalloc(nuint size);
    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "free")] private static extern void CryptoFree(IntPtr ptr);

    // ---- text encoding and Blob (API programme, slice 4a) ------------
    //
    // TextEncoder/TextDecoder cover UTF-8 (plus the Latin1 labels
    // the WHATWG encoding standard maps to windows-1252, decoded
    // here as ISO-8859-1). Blob parts accept strings, buffer
    // sources and other Blobs. The constructors are evaluated
    // functions for the same measured reason as the interfaces
    // (JSObjectMakeConstructor reports typeof "object").

    private void InstallTextBlobAndFile()
    {
        textEncoderClass = CreateClass("NctTextEncoder",
            [("encoding", getTextEncoderEncoding, null, 2)],
            [("encode", callTextEncode, 0), ("encodeInto", callTextEncodeInto, 0)]);
        textDecoderClass = CreateClass("NctTextDecoder",
            [("encoding", getTextDecoderEncoding, null, 2), ("fatal", getTextDecoderFatal, null, 2), ("ignoreBOM", getTextDecoderIgnoreBom, null, 2)],
            [("decode", callTextDecode, 0)]);
        // Blob and File follow the MakeInterface pattern: evaluated
        // factory functions (a call without 'new' throws on the
        // new.target guard) whose .prototype is the class's own
        // prototype object, so instances keep their methods and
        // instanceof works through the function chain. File's
        // prototype chains to Blob's; both carry their
        // Symbol.toStringTag. (JSObjectMakeConstructor objects are
        // typeof 'object' on this JavaScriptCore build — measured in
        // section 83 — so the URL-style constructor cannot serve
        // here.)
        blobClass = CreateClass("Blob",
            [("size", getBlobSize, null, 2), ("type", getBlobType, null, 2)],
            [("text", callBlobText, 0), ("arrayBuffer", callBlobArrayBuffer, 0), ("slice", callBlobSlice, 0)]);
        fileClass = CreateClass("File",
            [("size", getBlobSize, null, 2), ("type", getBlobType, null, 2), ("name", getFileName, null, 2), ("lastModified", getFileLastModified, null, 2)],
            [("text", callBlobText, 0), ("arrayBuffer", callBlobArrayBuffer, 0), ("slice", callBlobSlice, 0)]);
        SetGlobal("__nctMakeBlob", MakeHostFunction("makeBlob"));
        SetGlobal("__nctMakeFile", MakeHostFunction("makeFile"));
        var blobFunc = EvaluateFunction("(function Blob(...args){"
            + " if (!new.target) throw new TypeError(\"Constructor Blob requires 'new' operator.\");"
            + " var o = __nctMakeBlob(args[0], args[1]);"
            + " Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var fileFunc = EvaluateFunction("(function File(bits, name){"
            + " if (!new.target) throw new TypeError(\"Constructor File requires 'new' operator.\");"
            + " var o = __nctMakeFile(bits, name, arguments.length > 2 ? arguments[2] : undefined);"
            + " Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("Blob", blobFunc);
        SetGlobal("File", fileFunc);
        var blobIface = ClassProtoOf(blobClass);
        var fileIface = ClassProtoOf(fileClass);
        SetProp(blobFunc, "prototype", blobIface);
        SetProp(fileFunc, "prototype", fileIface);
        SetProp(blobIface, "constructor", blobFunc);
        SetProp(fileIface, "constructor", fileFunc);
        JSObjectSetPrototype(context, fileIface, blobIface);
        RunScript("Blob.prototype[Symbol.toStringTag] = 'Blob';"
            + "File.prototype[Symbol.toStringTag] = 'File';");
        SetGlobal("__nctMakeTextEncoder", MakeHostFunction("makeTextEncoder"));
        SetGlobal("__nctMakeTextDecoder", MakeHostFunction("makeTextDecoder"));
        SetGlobal("TextEncoder", EvaluateFunction("(function TextEncoder() { return __nctMakeTextEncoder(); })"));
        SetGlobal("TextDecoder", EvaluateFunction("(function TextDecoder(label, options) { return __nctMakeTextDecoder(label, options); })"));
        // The Blob/File sequence helper: iterates the parts argument
        // through the engine's own iterator protocol (custom iterables,
        // live arrays and throwing getters behave as specified) and
        // hands the collected items back for byte conversion.
        blobSeqHelper = EvaluateFunction("(function __nctBlobSeq(parts) {"
            + " if (parts === undefined) return [];"
            + " if ((typeof parts !== 'object' && typeof parts !== 'function') || parts === null)"
            + " throw new TypeError('Blob parts must be a sequence');"
            + " var out = []; for (var item of parts) out.push(item); return out; })");
    }

    private void RunScript(string source)
    {
        var script = JSStringCreateWithUTF8CString(source);
        try { JSEvaluateScript(context, script, IntPtr.Zero, IntPtr.Zero, 1, out _); }
        finally { JSStringRelease(script); }
    }

    /// <summary>The class's own prototype object (the instance
    /// prototype a JSObjectMake call links to), read off a
    /// throwaway instance.</summary>
    private IntPtr ClassProtoOf(IntPtr cls)
    {
        var tmp = JSObjectMake(context, cls, IntPtr.Zero);
        return tmp == IntPtr.Zero ? IntPtr.Zero : JSObjectGetPrototype(context, tmp);
    }

    private IntPtr MakeTextEncoderObject(IntPtr ctx)
    {
        var obj = JSObjectMake(ctx, textEncoderClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private IntPtr MakeTextDecoderObject(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var label = args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) ? ToManagedString(ctx, args[0]) : "utf-8";
        // Labels resolve through the shared WHATWG table (the same
        // boundary the transport decodes through); an unknown label
        // is a RangeError.
        if (!TextEncodings.TryResolveLabel(label, out var info))
        {
            exception = MakeNamedError("RangeError", $"The encoding label '{label}' is not supported.");
            return JSValueMakeUndefined(ctx);
        }
        var fatal = false;
        var ignoreBom = false;
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            fatal = JSValueToBoolean(ctx, GetNamedProp(ctx, args[1], "fatal"));
            ignoreBom = JSValueToBoolean(ctx, GetNamedProp(ctx, args[1], "ignoreBOM"));
        }
        var state = new TextDecoderState
        {
            Decoder = new IncrementalDecoder(info, fatal, ignoreBom),
            Canonical = info.CanonicalName,
            Fatal = fatal,
            IgnoreBom = ignoreBom,
        };
        var obj = JSObjectMake(ctx, textDecoderClass, GCHandle.ToIntPtr(GCHandle.Alloc(new TextDecoderHolder(state, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private static TextDecoderState? DecoderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as TextDecoderHolder)?.State;
    }

    private static BlobHolder? BlobHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as BlobHolder;
    }

    private static FileHolder? FileHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as FileHolder;
    }

    private static BlobState? BlobOf(IntPtr ctx, IntPtr obj)
    {
        if (!JSValueIsObject(ctx, obj)) return null;
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return null;
        return GCHandle.FromIntPtr(priv).Target switch
        {
            BlobHolder blob => blob.State,
            FileHolder file => file.State,
            _ => null,
        };
    }

    /// <summary>Reads a BufferSource (typed array, ArrayBuffer, or
    /// DataView-shaped object) into managed bytes. Lengths come
    /// from the dedicated ByteLength functions — the BytesPtr
    /// out-parameters read 0 on this JavaScriptCore build.</summary>
    private static byte[]? BytesFromBufferSource(IntPtr ctx, IntPtr value)
    {
        if (!JSValueIsObject(ctx, value)) return null;
        var kind = JSValueGetTypedArrayType(ctx, value);
        IntPtr ptr;
        nuint length;
        if (kind == 9)
        {
            ptr = JSObjectGetArrayBufferBytesPtr(ctx, value, out _);
            length = JSObjectGetArrayBufferByteLength(ctx, value);
        }
        else if (kind is >= 0 and <= 8 or 11 or 12)
        {
            ptr = JSObjectGetTypedArrayBytesPtr(ctx, value, out _);
            length = JSObjectGetTypedArrayByteLength(ctx, value);
        }
        else
        {
            var buffer = GetNamedProp(ctx, value, "buffer");
            if (buffer == IntPtr.Zero || !JSValueIsObject(ctx, buffer)) return null;
            var basePtr = JSObjectGetArrayBufferBytesPtr(ctx, buffer, out _);
            if (basePtr == IntPtr.Zero) return null;
            var offset = (int)JSValueToNumber(ctx, GetNamedProp(ctx, value, "byteOffset"), out _);
            var len = (int)JSValueToNumber(ctx, GetNamedProp(ctx, value, "byteLength"), out _);
            ptr = basePtr + offset;
            length = (nuint)len;
        }
        if (ptr == IntPtr.Zero || length > 256 * 1024 * 1024) return null;
        var bytes = new byte[(int)length];
        if (bytes.Length > 0) Marshal.Copy(ptr, bytes, 0, bytes.Length);
        return bytes;
    }

    private IntPtr MakeUint8Array(IntPtr ctx, byte[] bytes)
    {
        var array = JSObjectMakeTypedArray(ctx, 3, (nuint)bytes.Length, out _);
        if (array == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, array, out _);
        if (ptr != IntPtr.Zero && bytes.Length > 0) Marshal.Copy(bytes, 0, ptr, bytes.Length);
        JSValueProtect(ctx, array);
        return array;
    }

    private IntPtr MakeArrayBufferFromBytes(IntPtr ctx, byte[] bytes)
    {
        var buffer = CryptoMalloc((nuint)bytes.Length);
        if (bytes.Length > 0) Marshal.Copy(bytes, 0, buffer, bytes.Length);
        return JSObjectMakeArrayBufferWithBytesNoCopy(ctx, buffer, (nuint)bytes.Length, arrayBufferDeallocator, IntPtr.Zero);
    }

    // Workstream C — intrinsic host promises. Web IDL requires a
    // browser-created promise to be the realm's intrinsic %Promise%,
    // so host code must never construct one through the current
    // global Promise (page-replaceable), its statics (page-patchable)
    // or the current prototype. The pinned JSC build exposes the
    // native capability directly in the plain-C API:
    // JSObjectMakeDeferredPromise (JSObjectRef.h:490, exported by
    // the production DLL) creates a genuine native JSPromise of the
    // realm and hands back its resolving functions — the
    // executor-captured settlement pattern fetch already used, with
    // no constructor capture to protect, leak or go stale, and no
    // shim addition. Every host promise in this file is created
    // here (fetch, Response.json/text, crypto.subtle.digest, Blob
    // via ResolvedPromise/RejectedPromise).
    private static IntPtr SettledNativePromise(IntPtr ctx, IntPtr value, bool reject)
    {
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var rejectFn, out var exception);
        if (exception != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var settle = reject ? rejectFn : resolve;
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, value);
            JSObjectCallAsFunction(ctx, settle, JSValueMakeUndefined(ctx), 1, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
        return promise;
    }

    private IntPtr ResolvedPromise(IntPtr ctx, IntPtr value) => SettledNativePromise(ctx, value, reject: false);

    private IntPtr RejectedPromise(IntPtr ctx, IntPtr value) => SettledNativePromise(ctx, value, reject: true);


    // ---- Font Loading API (FontFace + document.fonts, section 110) ----
    //
    // The set lives host-side (Rendering's FontFaceSet, behind
    // IFontLoadingBridge — Core may not reference it); these
    // wrappers only read attributes and ask for transitions. URL
    // loads fetch through the page's checked script transport (the
    // same IPageNetworkBridge as fetch()); completion arrives on
    // the engine task queue, so settlement touches JS on the engine
    // thread. Background @font-face settlement arrives the same
    // way (NotifyFontFaceSettled, queued by the host). Promises are
    // native deferred promises, never the page-replaceable global.

    private IntPtr fontFaceClass;
    private IntPtr fontFaceCtorObject;
    private IntPtr fontSetClass;
    private IntPtr fontsWrapper;
    private readonly Dictionary<object, FontFaceState> fontFaces = new(ReferenceEqualityComparer.Instance);
    private readonly List<(IntPtr Resolve, IntPtr Reject)> readyWaiters = [];

    private sealed class FontFaceState(DomBindings bindings, IFontFaceHandle handle)
    {
        public DomBindings Bindings = bindings;
        public IFontFaceHandle Handle = handle;
        public byte[]? Bytes;
        public string? Url;
        public string Display = "auto";
        public string Stretch = "normal";
        public IntPtr Wrapper;
        public IntPtr Resolve;
        public IntPtr Reject;
        public IntPtr Loaded;
        public bool Settled;
        public readonly List<Action<bool>> SettledHooks = [];
    }

    private sealed class FontFaceHolder(FontFaceState state) { public FontFaceState State = state; }

    private static FontFaceState? FontFaceOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as FontFaceHolder)?.State;
    }

    private static readonly CallAsConstructorCallback constructFontFace = ConstructFontFace;
    private static readonly GetPropertyCallback getFontFaceFamily = GetFontFaceFamily;
    private static readonly GetPropertyCallback getFontFaceStyle = GetFontFaceStyle;
    private static readonly GetPropertyCallback getFontFaceWeight = GetFontFaceWeight;
    private static readonly GetPropertyCallback getFontFaceStretch = GetFontFaceStretch;
    private static readonly GetPropertyCallback getFontFaceDisplay = GetFontFaceDisplay;
    private static readonly GetPropertyCallback getFontFaceStatus = GetFontFaceStatus;
    private static readonly GetPropertyCallback getFontFaceLoaded = GetFontFaceLoaded;
    private static readonly CallAsFunctionCallback callFontFaceLoad = CallFontFaceLoad;
    private static readonly GetPropertyCallback getDocumentFonts = GetDocumentFonts;
    private static readonly GetPropertyCallback getFontsSize = GetFontsSize;
    private static readonly GetPropertyCallback getFontsReady = GetFontsReady;
    private static readonly CallAsFunctionCallback callFontsAdd = CallFontsAdd;
    private static readonly CallAsFunctionCallback callFontsDelete = CallFontsDelete;
    private static readonly CallAsFunctionCallback callFontsHas = CallFontsHas;
    private static readonly CallAsFunctionCallback callFontsClear = CallFontsClear;
    private static readonly CallAsFunctionCallback callFontsForEach = CallFontsForEach;
    private static readonly CallAsFunctionCallback callFontsKeys = CallFontsKeys;
    private static readonly CallAsFunctionCallback callFontsValues = CallFontsValues;
    private static readonly CallAsFunctionCallback callFontsEntries = CallFontsEntries;
    private static readonly CallAsFunctionCallback callFontsLoad = CallFontsLoad;
    private static readonly CallAsFunctionCallback callFontsCheck = CallFontsCheck;

    private void InstallFontLoading()
    {
        fontFaceClass = CreateConstructibleClass("NctFontFace",
        [
            ("family", getFontFaceFamily, null, 2),
            ("style", getFontFaceStyle, null, 2),
            ("weight", getFontFaceWeight, null, 2),
            ("stretch", getFontFaceStretch, null, 2),
            ("display", getFontFaceDisplay, null, 2),
            ("status", getFontFaceStatus, null, 2),
            ("loaded", getFontFaceLoaded, null, 2),
        ],
        [
            ("load", callFontFaceLoad, 0),
        ], constructFontFace, throwWithoutNew);
        fontFaceCtorObject = JSObjectMakeConstructor(context, fontFaceClass, constructFontFace);
        constructorBindings[fontFaceCtorObject] = this;
        SetGlobal("FontFace", fontFaceCtorObject);
        fontSetClass = CreateClass("NctFontFaceSet",
        [
            ("size", getFontsSize, null, 2),
            ("ready", getFontsReady, null, 2),
        ],
        [
            ("add", callFontsAdd, 0),
            ("delete", callFontsDelete, 0),
            ("has", callFontsHas, 0),
            ("clear", callFontsClear, 0),
            ("forEach", callFontsForEach, 0),
            ("keys", callFontsKeys, 0),
            ("values", callFontsValues, 0),
            ("entries", callFontsEntries, 0),
            ("load", callFontsLoad, 0),
            ("check", callFontsCheck, 0),
        ]);
        // One wrapper per bindings (document.fonts is specified to
        // return the same object). The Set's [Symbol.iterator] is
        // tagged on the instance — there is only ever this one.
        fontsWrapper = JSObjectMake(context, fontSetClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        JSValueProtect(context, fontsWrapper);
        if (tagIterableFunction != IntPtr.Zero)
            CallTagFunction(tagIterableFunction, [fontsWrapper, MakeString(context, "values")]);
    }

    private static IntPtr GetDocumentFonts(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = TargetOf(obj)?.Bindings ?? BindingsOfObject(obj);
        if (bindings is null || bindings.disposed || bindings.fontsWrapper == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        return bindings.fontsWrapper;
    }

    /// <summary>Parses a FontFace source string: either a bare URL or
    /// the CSS url(...) form (quotes stripped). Data: URLs are not
    /// carried (the checked script transport has no data: branch);
    /// local() is not carried either, like the @font-face parser.</summary>
    private static string? ParseFontSourceUrl(string source)
    {
        var trimmed = source.Trim();
        if (trimmed.StartsWith("url(", StringComparison.OrdinalIgnoreCase) && trimmed.EndsWith(")"))
        {
            var inner = trimmed[4..^1].Trim();
            if (inner.Length >= 2 && inner[0] is '"' or '\'' && inner[^1] == inner[0])
                inner = inner[1..^1];
            trimmed = inner.Trim();
        }
        if (trimmed.Length == 0 || trimmed.StartsWith("local(", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        return trimmed;
    }

    /// <summary>Parses a font-weight descriptor: a number, "normal"
    /// (400), "bold" (700), or a "min max" range pair.</summary>
    private static (int Min, int Max) ParseFontWeight(string? descriptor, int defaultMin = 400, int defaultMax = 400)
    {
        if (string.IsNullOrWhiteSpace(descriptor)) return (defaultMin, defaultMax);
        var token = descriptor.Trim().ToLowerInvariant();
        if (token == "normal") return (400, 400);
        if (token == "bold") return (700, 700);
        var parts = token.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 1 && int.TryParse(parts[0], out var lo))
        {
            var hi = parts.Length >= 2 && int.TryParse(parts[1], out var parsed) ? parsed : lo;
            return (Math.Clamp(Math.Min(lo, hi), 1, 1000), Math.Clamp(Math.Max(lo, hi), 1, 1000));
        }
        return (defaultMin, defaultMax);
    }

    private static string NormalizeFontStyle(string? descriptor)
    {
        var token = descriptor?.Trim().ToLowerInvariant().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return token is "italic" or "oblique" ? token : "normal";
    }

    private static IntPtr ConstructFontFace(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        if (bindings.fonts is null)
        {
            exception = bindings.MakeNamedError("TypeError", "Font loading is unavailable in this context.");
            return JSValueMakeUndefined(ctx);
        }
        if (count < 2)
        {
            exception = bindings.MakeNamedError("TypeError", "FontFace requires a family and a source.");
            return JSValueMakeUndefined(ctx);
        }
        var args = ReadArgs(arguments, (int)count);
        if (!JSValueIsString(ctx, args[0]) || ToManagedString(ctx, args[0]).Trim().Length == 0)
        {
            exception = bindings.MakeNamedError("TypeError", "FontFace requires a non-empty family name.");
            return JSValueMakeUndefined(ctx);
        }
        var family = ToManagedString(ctx, args[0]).Trim();
        // Unquote a quoted family ("'Test Face'" -> "Test Face").
        if (family.Length >= 2 && family[0] is '"' or '\'' && family[^1] == family[0])
            family = family[1..^1];
        byte[]? bytes = null;
        string? url = null;
        if (JSValueIsString(ctx, args[1]))
        {
            url = ParseFontSourceUrl(ToManagedString(ctx, args[1]));
            if (url is null)
            {
                exception = bindings.MakeNamedError("TypeError", "FontFace source is not a usable URL (local() and data: sources are not carried).");
                return JSValueMakeUndefined(ctx);
            }
        }
        else if (BytesFromBufferSource(ctx, args[1]) is { } bufferBytes)
        {
            bytes = bufferBytes;
        }
        else
        {
            exception = bindings.MakeNamedError("TypeError", "FontFace source must be a URL string, an ArrayBuffer or a typed-array view.");
            return JSValueMakeUndefined(ctx);
        }
        var (weightMin, weightMax) = (400, 400);
        var style = "normal";
        var display = "auto";
        var stretch = "normal";
        if (count >= 3 && JSValueIsObject(ctx, args[2]))
        {
            var styleProp = bindings.GetStringProp(ctx, args[2], "style");
            if (styleProp is not null) style = NormalizeFontStyle(styleProp);
            var weightProp = bindings.GetStringProp(ctx, args[2], "weight");
            if (weightProp is not null) (weightMin, weightMax) = ParseFontWeight(weightProp);
            else
            {
                var weightValue = GetNamedProp(ctx, args[2], "weight");
                if (weightValue != IntPtr.Zero && JSValueIsNumber(ctx, weightValue))
                {
                    var n = (int)JSValueToNumber(ctx, weightValue, out _);
                    if (!double.IsNaN(n)) weightMin = weightMax = Math.Clamp(n, 1, 1000);
                }
            }
            var displayProp = bindings.GetStringProp(ctx, args[2], "display");
            if (!string.IsNullOrWhiteSpace(displayProp)) display = displayProp.Trim();
            var stretchProp = bindings.GetStringProp(ctx, args[2], "stretch");
            if (!string.IsNullOrWhiteSpace(stretchProp)) stretch = stretchProp.Trim();
        }
        var handle = bindings.fonts.Add(family, url ?? "", weightMin, weightMax, style);
        var state = new FontFaceState(bindings, handle) { Bytes = bytes, Url = url, Display = display, Stretch = stretch };
        var wrapper = JSObjectMake(ctx, bindings.fontFaceClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FontFaceHolder(state))));
        state.Wrapper = wrapper;
        JSValueProtect(ctx, wrapper);
        // A face seeded from an already-settled entry (an @font-face
        // rule whose fetch landed before script first touched it)
        // reports a pre-settled loaded promise; otherwise the
        // deferred triple below settles when the load does.
        if (handle.Status == "loaded")
        {
            state.Settled = true;
            state.Loaded = SettledNativePromise(ctx, wrapper, reject: false);
        }
        else if (handle.Status == "error")
        {
            state.Settled = true;
            state.Loaded = SettledNativePromise(ctx,
                MakeNamedErrorStatic(ctx, "NetworkError", "The font failed to load."), reject: true);
        }
        else
        {
            var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var promiseEx);
            if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero)
            {
                exception = bindings.MakeNamedError("OperationError", "FontFace could not create its loaded promise.");
                return JSValueMakeUndefined(ctx);
            }
            state.Loaded = promise;
            state.Resolve = resolve;
            state.Reject = reject;
            JSValueProtect(ctx, resolve);
            JSValueProtect(ctx, reject);
        }
        lock (bindings.fontFaces) bindings.fontFaces[handle] = state;
        return wrapper;
    }

    private static IntPtr GetFontFaceFamily(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return FontFaceOf(obj) is { } state ? MakeString(ctx, state.Handle.Family) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetFontFaceStyle(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return FontFaceOf(obj) is { } state ? MakeString(ctx, state.Handle.Style) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetFontFaceWeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FontFaceOf(obj) is not { } state) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, state.Handle.WeightMin == state.Handle.WeightMax
            ? state.Handle.WeightMin.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : state.Handle.WeightMin.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + state.Handle.WeightMax.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static IntPtr GetFontFaceStretch(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return FontFaceOf(obj) is { } state ? MakeString(ctx, state.Stretch) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetFontFaceDisplay(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return FontFaceOf(obj) is { } state ? MakeString(ctx, state.Display) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetFontFaceStatus(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return FontFaceOf(obj) is { } state ? MakeString(ctx, state.Handle.Status) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetFontFaceLoaded(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return FontFaceOf(obj) is { } state ? state.Loaded : JSValueMakeUndefined(ctx);
    }

    /// <summary>Starts (or joins) a face load: byte sources decode
    /// through the host bridge inline; URL sources fetch through the
    /// page's checked script transport and decode on completion.
    /// Returns the face's loaded promise in every case.</summary>
    private static IntPtr CallFontFaceLoad(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FontFaceOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        state.Bindings.StartFaceLoad(state);
        return state.Loaded;
    }

    /// <summary>Engine-thread only: every entry point (load(),
    /// fonts.load(), the background @font-face notification) funnels
    /// through here, so a face loads at most once and every waiter
    /// shares one promise.</summary>
    private void StartFaceLoad(FontFaceState state)
    {
        if (disposed || state.Settled) return;
        if (state.Handle.Status == "loaded")
        {
            // Already landed (a background fetch settled it first):
            // adopt the settled promise without refetching.
            SettleFace(state, true, null);
            return;
        }
        if (state.Handle.Status == "loading" && state.Resolve != IntPtr.Zero) return;
        if (state.Handle.Status == "error" || state.Resolve == IntPtr.Zero)
            ResetFacePromise(state);
        fonts?.MarkLoading(state.Handle);
        if (state.Bytes is { } bytes)
        {
            var error = fonts?.RegisterBytes(state.Handle, bytes);
            SettleFace(state, error is null, error);
            return;
        }
        if (network is null || state.Url is null)
        {
            var error = "Font loading is unavailable for this source.";
            fonts?.MarkError(state.Handle, error);
            SettleFace(state, false, error);
            return;
        }
        network.Fetch(new PageFetchRequest(state.Url, "GET", [], null, null, "same-origin", "cors"),
            (result, failure) => OnFontUrlLoaded(state, result, failure));
    }

    /// <summary>Replaces a spent promise triple so a retry (after an
    /// error, or a second load() call) hands out a fresh loaded
    /// promise. Earlier promises keep their settlement.</summary>
    private void ResetFacePromise(FontFaceState state)
    {
        if (state.Resolve != IntPtr.Zero) JSValueUnprotect(context, state.Resolve);
        if (state.Reject != IntPtr.Zero) JSValueUnprotect(context, state.Reject);
        state.Resolve = state.Reject = IntPtr.Zero;
        state.Settled = false;
        var promise = JSObjectMakeDeferredPromise(context, out var resolve, out var reject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero)
        {
            state.Loaded = RejectedPromise(context,
                MakeNamedError("OperationError", "FontFace could not create its loaded promise."));
            return;
        }
        state.Loaded = promise;
        state.Resolve = resolve;
        state.Reject = reject;
        JSValueProtect(context, resolve);
        JSValueProtect(context, reject);
    }

    /// <summary>Completion of a FontFace URL fetch, on the engine
    /// task queue: non-200 and empty bodies fail like the @font-face
    /// fetch ("HTTP {code}"), decodable bytes register and settle.</summary>
    private void OnFontUrlLoaded(FontFaceState state, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (disposed || state.Settled || fonts is null) return;
        if (!fontFaces.ContainsKey(state.Handle)) return;
        string? error = failure?.Message;
        if (error is null)
        {
            if (result is null || result.Status != 200) error = $"HTTP {result?.Status ?? 0}";
            else if (result.Bytes.Length == 0) error = "the font data is empty";
        }
        if (error is null) error = fonts.RegisterBytes(state.Handle, result!.Bytes);
        else fonts.MarkError(state.Handle, error);
        SettleFace(state, error is null, error);
    }

    private void SettleFace(FontFaceState state, bool ok, string? error)
    {
        if (state.Settled) return;
        state.Settled = true;
        if (ok) CallWithOneArg(state.Resolve, state.Wrapper);
        else CallWithOneArg(state.Reject, MakeNamedError("NetworkError", error ?? "The font failed to load."));
        if (state.Resolve != IntPtr.Zero) JSValueUnprotect(context, state.Resolve);
        if (state.Reject != IntPtr.Zero) JSValueUnprotect(context, state.Reject);
        state.Resolve = state.Reject = IntPtr.Zero;
        var hooks = state.SettledHooks.ToArray();
        state.SettledHooks.Clear();
        foreach (var hook in hooks) hook(ok);
        CheckReadyPromises();
    }

    /// <summary>Background @font-face settlement, marshalled by the
    /// host onto the engine task queue: settles the face's loaded
    /// promise (when script has wrapped it) and re-checks ready.</summary>
    internal void OnBackgroundFontFaceSettled(object handle)
    {
        if (disposed || fonts is null) return;
        FontFaceState? state;
        lock (fontFaces) fontFaces.TryGetValue(handle, out state);
        if (state is not null && !state.Settled)
            SettleFace(state, state.Handle.Status == "loaded", state.Handle.Status == "loaded" ? null : "The font failed to load.");
        else CheckReadyPromises();
    }

    /// <summary>Wraps a host-set entry, creating the script face on
    /// first touch. Engine-thread only.</summary>
    private FontFaceState GetOrCreateFaceState(IFontFaceHandle handle)
    {
        lock (fontFaces) if (fontFaces.TryGetValue(handle, out var existing)) return existing;
        var state = new FontFaceState(this, handle) { Url = handle.Source.Length > 0 ? handle.Source : null };
        var wrapper = JSObjectMake(context, fontFaceClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FontFaceHolder(state))));
        state.Wrapper = wrapper;
        JSValueProtect(context, wrapper);
        if (handle.Status == "loaded")
        {
            state.Settled = true;
            state.Loaded = ResolvedPromise(context, wrapper);
        }
        else if (handle.Status == "error")
        {
            state.Settled = true;
            state.Loaded = RejectedPromise(context, MakeNamedError("NetworkError", "The font failed to load."));
        }
        else
        {
            var promise = JSObjectMakeDeferredPromise(context, out var resolve, out var reject, out var promiseEx);
            if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero)
            {
                state.Settled = true;
                state.Loaded = RejectedPromise(context, MakeNamedError("OperationError", "FontFace could not create its loaded promise."));
            }
            else
            {
                state.Loaded = promise;
                state.Resolve = resolve;
                state.Reject = reject;
                JSValueProtect(context, resolve);
                JSValueProtect(context, reject);
            }
        }
        lock (fontFaces) fontFaces[handle] = state;
        return state;
    }

    private static IntPtr GetFontsSize(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings is null || bindings.disposed || bindings.fonts is null) return JSValueMakeUndefined(ctx);
        return JSValueMakeNumber(ctx, bindings.fonts.Snapshot().Count);
    }

    private static IntPtr GetFontsReady(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(obj) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        JSValueProtect(ctx, resolve);
        JSValueProtect(ctx, reject);
        // A fresh promise every access (per spec); when nothing is
        // pending it resolves immediately with the set.
        if (!bindings.fonts.HasPending())
        {
            bindings.CallWithOneArg(resolve, bindings.fontsWrapper);
            JSValueUnprotect(ctx, resolve);
            JSValueUnprotect(ctx, reject);
            return promise;
        }
        bindings.readyWaiters.Add((resolve, reject));
        return promise;
    }

    /// <summary>Resolves every pending ready promise with the set.
    /// Engine-thread only; called after each face settlement.</summary>
    private void CheckReadyPromises()
    {
        if (disposed || fonts is null || fontsWrapper == IntPtr.Zero) return;
        if (fonts.HasPending() || readyWaiters.Count == 0) return;
        var waiters = readyWaiters.ToArray();
        readyWaiters.Clear();
        foreach (var (resolve, reject) in waiters)
        {
            CallWithOneArg(resolve, fontsWrapper);
            JSValueUnprotect(context, resolve);
            JSValueUnprotect(context, reject);
        }
    }

    private static IntPtr CallFontsAdd(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        if (count < 1 || FontFaceOf(ReadArg(arguments, 0)) is not { } state) return thisObject;
        if (!bindings.fonts.Contains(state.Handle)
            && !(ReferenceEquals(state.Bindings.fonts, bindings.fonts) && bindings.fonts.Adopt(state.Handle)))
        {
            // A face from another context: the host set holds its own
            // entries, so an equivalent entry is added (the foreign
            // object itself is not adopted — a documented limit).
            bindings.fonts.Add(state.Handle.Family, state.Handle.Source,
                state.Handle.WeightMin, state.Handle.WeightMax, state.Handle.Style);
        }
        return thisObject;
    }

    private static IntPtr CallFontsDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        if (count < 1 || FontFaceOf(ReadArg(arguments, 0)) is not { } state)
            return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, bindings.fonts.Remove(state.Handle));
    }

    private static IntPtr CallFontsHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        if (count < 1 || FontFaceOf(ReadArg(arguments, 0)) is not { } state)
            return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, bindings.fonts.Contains(state.Handle));
    }

    private static IntPtr CallFontsClear(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        bindings.fonts.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFontsForEach(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null
            || count < 1 || !JSValueIsObject(ctx, ReadArg(arguments, 0))) return JSValueMakeUndefined(ctx);
        var callback = ReadArg(arguments, 0);
        var thisArg = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeUndefined(ctx);
        foreach (var handle in bindings.fonts.Snapshot())
        {
            var wrapper = bindings.GetOrCreateFaceState(handle).Wrapper;
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.Copy([wrapper, wrapper, thisObject], 0, args, 3);
                JSObjectCallAsFunction(ctx, callback, thisArg, 3, args, out var callException);
                if (callException != IntPtr.Zero) { exception = callException; break; }
            }
            finally { Marshal.FreeHGlobal(args); }
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Iteration rides the realm's own Array iterator (the
    /// Headers pattern): the method builds a snapshot array and
    /// returns its values() iterator.</summary>
    private IntPtr FacesArrayIterator(IntPtr[] items)
    {
        var array = MakeArray(items);
        var values = GetNamedProp(context, array, "values");
        if (values == IntPtr.Zero || !JSObjectIsFunction(context, values)) return JSValueMakeUndefined(context);
        return JSObjectCallAsFunction(context, values, array, 0, IntPtr.Zero, out _);
    }

    private static IntPtr CallFontsKeys(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // Set semantics: keys() yields the values.
        return CallFontsValues(ctx, function, thisObject, count, arguments, out exception);
    }

    private static IntPtr CallFontsValues(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        return bindings.FacesArrayIterator(bindings.fonts.Snapshot()
            .Select(h => bindings.GetOrCreateFaceState(h).Wrapper).ToArray());
    }

    private static IntPtr CallFontsEntries(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        var pairs = bindings.fonts.Snapshot()
            .Select(h => bindings.GetOrCreateFaceState(h).Wrapper).ToArray();
        var items = new IntPtr[pairs.Length];
        for (int i = 0; i < pairs.Length; i++)
        {
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.Copy([pairs[i], pairs[i]], 0, buffer, 2);
                items[i] = JSObjectMakeArray(ctx, 2, buffer, out _);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return bindings.FacesArrayIterator(items);
    }

    /// <summary>A parsed CSS font shorthand-ish value: families plus
    /// the requested weight and style. The text argument of load /
    /// check is accepted and ignored (no unicode-range filtering in
    /// this subset).</summary>
    private sealed record ParsedFontRequest(List<string> Families, int Weight, string Style);

    private static ParsedFontRequest? ParseFontRequest(string font)
    {
        // Tokenize respecting quotes; '/' only matters glued to a
        // size (16px/1.5) — a standalone '/' introduces line-height.
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        var quote = '\0';
        foreach (var c in font)
        {
            if (quote != '\0')
            {
                current.Append(c);
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                current.Append(c);
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (quote != '\0') return null;
        if (current.Length > 0) tokens.Add(current.ToString());
        if (tokens.Count == 0) return null;
        var sizeIndex = -1;
        for (int i = 0; i < tokens.Count; i++)
        {
            if (IsFontSizeToken(tokens[i])) { sizeIndex = i; break; }
        }
        if (sizeIndex < 0 || sizeIndex == tokens.Count - 1) return null;
        var weight = 400;
        var style = "normal";
        for (int i = 0; i < sizeIndex; i++)
        {
            var pre = tokens[i].ToLowerInvariant();
            if (pre == "italic") style = "italic";
            else if (pre is "normal" or "oblique") { if (pre == "oblique") style = "oblique"; }
            else if (pre is "bold" or "bolder") weight = 700;
            else if (pre == "lighter") weight = 100;
            else if (int.TryParse(pre, out var n) && n is >= 1 and <= 1000) weight = n;
            else return null;
        }
        int familyStart = sizeIndex + 1;
        var sizeToken = tokens[sizeIndex];
        var slash = sizeToken.IndexOf('/');
        if (slash >= 0 && slash != sizeToken.Length - 1)
        {
            // "16px/1.5": line-height glued to the size — consumed.
        }
        else if (familyStart < tokens.Count && tokens[familyStart].StartsWith("/"))
        {
            familyStart++;
        }
        if (familyStart >= tokens.Count) return null;
        var families = new List<string>();
        var tail = new System.Text.StringBuilder();
        var q = '\0';
        foreach (var c in string.Join(" ", tokens.Skip(familyStart)))
        {
            if (q != '\0')
            {
                if (c == q) q = '\0';
                else tail.Append(c);
                continue;
            }
            if (c is '"' or '\'')
            {
                // An apostrophe inside an unquoted name (d'Nealian)
                // is a name character, not a quote: only treat a
                // quote as opening when it starts a family segment.
                if (c == '\'' && tail.ToString().Trim().Length > 0) { tail.Append(c); continue; }
                q = c;
                continue;
            }
            if (c == ',')
            {
                if (tail.ToString().Trim() is { Length: > 0 } name) families.Add(name);
                tail.Clear();
                continue;
            }
            tail.Append(c);
        }
        if (tail.ToString().Trim() is { Length: > 0 } last) families.Add(last);
        if (families.Count == 0) return null;
        return new ParsedFontRequest(families, weight, style);
    }

    private static bool IsFontSizeToken(string token)
    {
        var core = token;
        var slash = core.IndexOf('/');
        if (slash >= 0) core = core[..slash];
        core = core.Trim().ToLowerInvariant();
        if (core is "xx-small" or "x-small" or "small" or "medium" or "large" or "x-large" or "xx-large" or "smaller" or "larger")
            return true;
        var match = System.Text.RegularExpressions.Regex.Match(core,
            @"^(\d+\.?\d*|\.\d+)(px|pt|pc|in|cm|mm|q|em|rem|ex|rex|cap|rcap|ch|rch|ic|ric|lh|rlh|vw|vh|vi|vb|vmin|vmax|cqw|cqh|cqi|cqb|cqmin|cqmax|%)?$");
        return match.Success;
    }

    private static IntPtr CallFontsLoad(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        if (count < 1 || !JSValueIsString(ctx, ReadArg(arguments, 0)))
        {
            exception = bindings.MakeNamedError("TypeError", "document.fonts.load requires a font string.");
            return JSValueMakeUndefined(ctx);
        }
        if (ParseFontRequest(ToManagedString(ctx, ReadArg(arguments, 0))) is not { } parsed)
        {
            exception = bindings.MakeNamedError("SyntaxError", "document.fonts.load could not parse the font string.");
            return JSValueMakeUndefined(ctx);
        }
        return bindings.FontsLoad(parsed);
    }

    private static IntPtr CallFontsCheck(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(thisObject) is not { } bindings || bindings.disposed || bindings.fonts is null)
            return JSValueMakeUndefined(ctx);
        if (count < 1 || !JSValueIsString(ctx, ReadArg(arguments, 0)))
        {
            exception = bindings.MakeNamedError("TypeError", "document.fonts.check requires a font string.");
            return JSValueMakeUndefined(ctx);
        }
        if (ParseFontRequest(ToManagedString(ctx, ReadArg(arguments, 0))) is not { } parsed)
        {
            exception = bindings.MakeNamedError("SyntaxError", "document.fonts.check could not parse the font string.");
            return JSValueMakeUndefined(ctx);
        }
        // Available iff every set face for each requested family is
        // loaded; families with no face in the set resolve from the
        // system and count as available (check never starts a load).
        var snapshot = bindings.fonts.Snapshot();
        foreach (var family in parsed.Families)
        {
            var related = snapshot.Where(h => string.Equals(h.Family, family, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (related.Any(h => h.Status != "loaded")) return JSValueMakeBoolean(ctx, false);
        }
        return JSValueMakeBoolean(ctx, true);
    }

    /// <summary>Starts load() on every set face matching the parsed
    /// families and resolves with the loaded faces in set order
    /// (rejecting on the first failure). Engine-thread only.</summary>
    private IntPtr FontsLoad(ParsedFontRequest parsed)
    {
        var ctx = context;
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        JSValueProtect(ctx, resolve);
        JSValueProtect(ctx, reject);
        var matches = fonts!.Snapshot()
            .Where(h => parsed.Families.Any(f => string.Equals(f, h.Family, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        if (matches.Length == 0)
        {
            CallWithOneArg(resolve, MakeArray([]));
            JSValueUnprotect(ctx, resolve);
            JSValueUnprotect(ctx, reject);
            return promise;
        }
        var remaining = matches.Length;
        string? firstError = null;
        var wrappers = matches.Select(h => GetOrCreateFaceState(h).Wrapper).ToArray();
        void Finish()
        {
            if (firstError is null) CallWithOneArg(resolve, MakeArray(wrappers));
            else CallWithOneArg(reject, MakeNamedError("NetworkError", firstError));
            JSValueUnprotect(ctx, resolve);
            JSValueUnprotect(ctx, reject);
        }
        foreach (var handle in matches)
        {
            var state = GetOrCreateFaceState(handle);
            if (state.Settled)
            {
                if (state.Handle.Status != "loaded" && firstError is null)
                    firstError = "The font failed to load.";
                if (--remaining == 0) Finish();
                continue;
            }
            state.SettledHooks.Add(ok =>
            {
                if (!ok && firstError is null) firstError = "The font failed to load.";
                if (--remaining == 0) Finish();
            });
            StartFaceLoad(state);
        }
        return promise;
    }

    // ---- Blob / File construction (FileAPI) ------------------------
    //
    // Parts iterate through the engine's own iterator protocol (the
    // __nctBlobSeq helper): custom iterables, live arrays and throwing
    // getters behave as specified, and a non-object parts argument is
    // a TypeError. Each item is a Blob (bytes as-is), a buffer source
    // (raw bytes) or stringified to UTF-8; endings:"native" rewrites
    // newlines in the stringified parts. Option getters that throw
    // propagate exactly.

    private IntPtr MakeBlobFromHost(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var parts = args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx);
        var options = args.Length >= 2 ? args[1] : JSValueMakeUndefined(ctx);
        if (BuildBlobState(ctx, parts, options, out var state, out exception) is not { } built || exception != IntPtr.Zero)
            return JSValueMakeUndefined(ctx);
        var obj = JSObjectMake(ctx, blobClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BlobHolder(built, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private IntPtr MakeFileFromHost(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1 || JSValueIsUndefined(ctx, args[0]))
        {
            exception = MakeNamedError("TypeError", "File bits are required.");
            return JSValueMakeUndefined(ctx);
        }
        if (args.Length < 2 || JSValueIsUndefined(ctx, args[1]))
        {
            exception = MakeNamedError("TypeError", "File name is required.");
            return JSValueMakeUndefined(ctx);
        }
        var name = ToManagedStringEx(ctx, args[1], out exception);
        if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var options = args.Length >= 3 ? args[2] : JSValueMakeUndefined(ctx);
        if (BuildBlobState(ctx, args[0], options, out var state, out exception) is not { } built || exception != IntPtr.Zero)
            return JSValueMakeUndefined(ctx);
        built.Name = name;
        built.LastModified = FileLastModifiedOption(ctx, options, out exception);
        if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var obj = JSObjectMake(ctx, fileClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileHolder(built, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private BlobState? BuildBlobState(IntPtr ctx, IntPtr partsValue, IntPtr optionsValue, out BlobState? state, out IntPtr exception)
    {
        state = null;
        var endingsNative = BlobEndingsNative(ctx, optionsValue, this, out exception);
        if (exception != IntPtr.Zero) return null;
        var type = BlobTypeOption(ctx, optionsValue, out exception);
        if (exception != IntPtr.Zero) return null;
        var items = BlobPartsArray(ctx, partsValue, out exception);
        if (exception != IntPtr.Zero) return null;
        var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, items, "length"), out _);
        var chunks = new List<byte[]>();
        for (uint i = 0; i < Math.Min(length, 100000); i++)
        {
            chunks.Add(BlobPartBytesEx(ctx, JSObjectGetPropertyAtIndex(ctx, items, i, out _), endingsNative, out exception));
            if (exception != IntPtr.Zero) return null;
        }
        var total = chunks.Sum(c => c.Length);
        var data = new byte[total];
        var at = 0;
        foreach (var chunk in chunks) { chunk.CopyTo(data, at); at += chunk.Length; }
        state = new BlobState { Data = data, Type = type };
        return state;
    }

    private IntPtr BlobPartsArray(IntPtr ctx, IntPtr parts, out IntPtr exception)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, parts);
            return JSObjectCallAsFunction(ctx, blobSeqHelper, JSContextGetGlobalObject(ctx), 1, buffer, out exception);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static byte[] BlobPartBytesEx(IntPtr ctx, IntPtr part, bool endingsNative, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, part) is { } blob) return blob.Data;
        if (BytesFromBufferSource(ctx, part) is { } buffer) return buffer;
        var text = ToManagedStringEx(ctx, part, out exception);
        if (exception != IntPtr.Zero) return [];
        return System.Text.Encoding.UTF8.GetBytes(ApplyEndings(text, endingsNative));
    }

    private static string ApplyEndings(string text, bool native) =>
        native && OperatingSystem.IsWindows()
            ? text.Replace("\r\n", "\n").Replace("\n", "\r\n")
            : text;

    private static string BlobTypeOption(IntPtr ctx, IntPtr options, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return "";
        var raw = GetPropEx(ctx, options, "type", out exception);
        if (exception != IntPtr.Zero || raw == IntPtr.Zero || JSValueIsUndefined(ctx, raw)) return "";
        var text = ToManagedStringEx(ctx, raw, out exception);
        if (exception != IntPtr.Zero) return "";
        return text.All(c => c is >= ' ' and <= '~') ? text.ToLowerInvariant() : "";
    }

    private static bool BlobEndingsNative(IntPtr ctx, IntPtr options, DomBindings bindings, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return false;
        var raw = GetPropEx(ctx, options, "endings", out exception);
        if (exception != IntPtr.Zero || raw == IntPtr.Zero || JSValueIsUndefined(ctx, raw)) return false;
        var text = ToManagedStringEx(ctx, raw, out exception);
        if (exception != IntPtr.Zero) return false;
        if (text is "transparent") return false;
        if (text is "native") return true;
        exception = bindings.MakeNamedError("TypeError", "Blob endings must be 'transparent' or 'native'.");
        return false;
    }

    private static long FileLastModifiedOption(IntPtr ctx, IntPtr options, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (options == IntPtr.Zero || !JSValueIsObject(ctx, options)) return now;
        var raw = GetPropEx(ctx, options, "lastModified", out exception);
        if (exception != IntPtr.Zero || raw == IntPtr.Zero || JSValueIsUndefined(ctx, raw)) return now;
        var number = JSValueToNumber(ctx, raw, out _);
        if (double.IsNaN(number)) return 0;
        if (number >= long.MaxValue) return long.MaxValue;
        if (number <= long.MinValue) return long.MinValue;
        return (long)Math.Truncate(number);
    }

    private static DomBindings? BindingsOfBlobObject(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target switch
        {
            BlobHolder blob => blob.Bindings,
            FileHolder file => file.Bindings,
            _ => null,
        };
    }

    private static IntPtr GetTextEncoderEncoding(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, "utf-8");
    }

    private static IntPtr CallTextEncode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(thisObject);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var text = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : "";
        return bindings.MakeUint8Array(ctx, System.Text.Encoding.UTF8.GetBytes(text));
    }

    /// <summary>TextEncoder.encodeInto: writes the UTF-8 bytes into a
    /// Uint8Array destination, stopping at the first code point that
    /// would overflow, and reports {read, written}. Bytes past
    /// 'written' are never touched. A lone surrogate encodes as
    /// U+FFFD and consumes one unit; a pair consumes two.</summary>
    private static IntPtr CallTextEncodeInto(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(thisObject);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var text = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) : "";
        // JSTypedArrayType 3 is Uint8Array; anything else (clamped
        // arrays, buffers, views) is a TypeError.
        if (count < 2 || JSValueGetTypedArrayType(ctx, ReadArg(arguments, 1)) != 3)
        {
            exception = bindings.MakeNamedError("TypeError", "encodeInto requires a Uint8Array destination.");
            return JSValueMakeUndefined(ctx);
        }
        var dest = ReadArg(arguments, 1);
        var ptr = JSObjectGetTypedArrayBytesPtr(ctx, dest, out _);
        var capacity = (long)JSObjectGetTypedArrayByteLength(ctx, dest);
        var read = 0;
        var written = 0;
        var at = 0;
        while (at < text.Length)
        {
            byte[] encoded;
            int units;
            var c = text[at];
            if (char.IsHighSurrogate(c) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]))
            {
                encoded = System.Text.Encoding.UTF8.GetBytes(text.Substring(at, 2));
                units = 2;
            }
            else if (char.IsSurrogate(c))
            {
                encoded = [0xEF, 0xBF, 0xBD];
                units = 1;
            }
            else
            {
                encoded = System.Text.Encoding.UTF8.GetBytes(text.Substring(at, 1));
                units = 1;
            }
            if (written + encoded.Length > capacity) break;
            if (encoded.Length > 0) Marshal.Copy(encoded, 0, ptr + written, encoded.Length);
            written += encoded.Length;
            read += units;
            at += units;
        }
        return bindings.JsonParse(ctx, "{\"read\":" + read + ",\"written\":" + written + "}");
    }

    private static IntPtr GetTextDecoderEncoding(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, DecoderOf(obj)?.Canonical ?? "utf-8");
    }

    private static IntPtr GetTextDecoderFatal(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, DecoderOf(obj)?.Fatal ?? false);
    }

    private static IntPtr GetTextDecoderIgnoreBom(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, DecoderOf(obj)?.IgnoreBom ?? false);
    }

    private static IntPtr CallTextDecode(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(thisObject);
        var holder = priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as TextDecoderHolder;
        var state = holder?.State;
        if (state is null) return MakeString(ctx, "");
        var bytes = count >= 1 ? BytesFromBufferSource(ctx, ReadArg(arguments, 0)) ?? [] : [];
        // The stream option keeps an incomplete trailing sequence
        // buffered in the decoder; a plain call flushes and resets.
        var stream = count >= 2 && JSValueIsObject(ctx, ReadArg(arguments, 1))
            && JSValueToBoolean(ctx, GetNamedProp(ctx, ReadArg(arguments, 1), "stream"));
        try
        {
            return MakeString(ctx, state.Decoder.Decode(bytes, stream));
        }
        catch (TextDecodeException)
        {
            exception = holder!.Bindings.MakeNamedError("TypeError", "The encoded data was not valid for the decoder's encoding.");
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetBlobSize(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, BlobOf(ctx, obj)?.Data.Length ?? 0);
    }

    private static IntPtr GetBlobType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, BlobOf(ctx, obj)?.Type ?? "");
    }

    private static IntPtr GetFileName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, FileHolderOf(obj)?.State.Name ?? "");
    }

    private static IntPtr GetFileLastModified(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, FileHolderOf(obj)?.State.LastModified ?? 0);
    }

    private static IntPtr CallBlobText(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, thisObject) is not { } state || BindingsOfBlobObject(thisObject) is not { } bindings)
            return JSValueMakeUndefined(ctx);
        return bindings.ResolvedPromise(ctx, MakeString(ctx, System.Text.Encoding.UTF8.GetString(state.Data)));
    }

    private static IntPtr CallBlobArrayBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, thisObject) is not { } state || BindingsOfBlobObject(thisObject) is not { } bindings)
            return JSValueMakeUndefined(ctx);
        return bindings.ResolvedPromise(ctx, bindings.MakeArrayBufferFromBytes(ctx, state.Data));
    }

    private static long BlobSliceIndex(IntPtr ctx, IntPtr value, bool isStart, long size)
    {
        if (JSValueIsUndefined(ctx, value)) return isStart ? 0 : size;
        var number = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(number)) return 0;
        var clamped = number >= long.MaxValue ? long.MaxValue : number <= long.MinValue ? long.MinValue : (long)Math.Truncate(number);
        return clamped < 0 ? Math.Max(size + clamped, 0) : Math.Min(clamped, size);
    }

    private static IntPtr CallBlobSlice(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BlobOf(ctx, thisObject) is not { } state || BindingsOfBlobObject(thisObject) is not { } bindings)
            return JSValueMakeUndefined(ctx);
        var size = (long)state.Data.Length;
        var start = count >= 1 ? BlobSliceIndex(ctx, ReadArg(arguments, 0), isStart: true, size) : 0;
        var end = count >= 2 ? BlobSliceIndex(ctx, ReadArg(arguments, 1), isStart: false, size) : size;
        var span = (int)Math.Max(end - start, 0);
        var type = "";
        if (count >= 3 && !JSValueIsUndefined(ctx, ReadArg(arguments, 2)))
        {
            var raw = ToManagedStringEx(ctx, ReadArg(arguments, 2), out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
            if (raw.All(c => c is >= ' ' and <= '~')) type = raw.ToLowerInvariant();
        }
        var sliced = new BlobState { Data = state.Data.AsSpan((int)start, span).ToArray(), Type = type };
        var obj = JSObjectMake(ctx, bindings.blobClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BlobHolder(sliced, bindings))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    // ---- XMLHttpRequest and FormData (API programme, slice 4b) -------
    //
    // XHR rides the same IPageNetworkBridge as fetch(), so the
    // capability grant, CORS (with preflight), redirect policy and
    // the private-network gate apply unchanged — the transport
    // completes once with the full body, so readyState walks
    // 2 -> 3 -> 4 in the completion and progress fires once.
    // Synchronous XHR is refused with InvalidAccessError rather
    // than emulated. FormData covers the entry list and multipart
    // encoding; its iterators are not yet provided.

    private void InstallXhrAndFormData()
    {
        xhrClass = CreateClass("NctXMLHttpRequest",
        [
            ("readyState", getXhrReadyState, null, 2),
            ("status", getXhrStatus, null, 2),
            ("statusText", getXhrStatusText, null, 2),
            ("responseText", getXhrResponseText, null, 2),
            ("response", getXhrResponse, null, 2),
            ("responseType", getXhrResponseType, setXhrResponseType, 0),
            ("withCredentials", getXhrWithCredentials, setXhrWithCredentials, 0),
            ("timeout", getXhrTimeout, setXhrTimeout, 0),
            ("onreadystatechange", getXhrHandler, setXhrHandler, 0),
            ("onload", getXhrHandler, setXhrHandler, 0),
            ("onerror", getXhrHandler, setXhrHandler, 0),
            ("onloadend", getXhrHandler, setXhrHandler, 0),
            ("onloadstart", getXhrHandler, setXhrHandler, 0),
            ("onprogress", getXhrHandler, setXhrHandler, 0),
            ("onabort", getXhrHandler, setXhrHandler, 0),
            ("ontimeout", getXhrHandler, setXhrHandler, 0),
            ("responseURL", getXhrResponseUrl, null, 2),
            ("upload", getXhrUpload, null, 2)
        ],
        [
            ("open", callXhrOpen, 0),
            ("setRequestHeader", callXhrSetRequestHeader, 0),
            ("send", callXhrSend, 0),
            ("abort", callXhrAbort, 0),
            ("getResponseHeader", callXhrGetResponseHeader, 0),
            ("getAllResponseHeaders", callXhrGetAllResponseHeaders, 0),
            ("addEventListener", callXhrAddEventListener, 0),
            ("removeEventListener", callXhrRemoveEventListener, 0),
            ("overrideMimeType", callXhrOverrideMimeType, 0)
        ]);
        xhrUploadClass = CreateClass("NctXhrUpload",
        [
            ("onloadstart", getXhrUploadHandler, setXhrUploadHandler, 0),
            ("onprogress", getXhrUploadHandler, setXhrUploadHandler, 0),
            ("onload", getXhrUploadHandler, setXhrUploadHandler, 0),
            ("onerror", getXhrUploadHandler, setXhrUploadHandler, 0),
            ("onabort", getXhrUploadHandler, setXhrUploadHandler, 0),
            ("ontimeout", getXhrUploadHandler, setXhrUploadHandler, 0),
            ("onloadend", getXhrUploadHandler, setXhrUploadHandler, 0)
        ],
        [
            ("addEventListener", callXhrUploadAddEventListener, 0),
            ("removeEventListener", callXhrUploadRemoveEventListener, 0)
        ]);
        formDataClass = CreateClass("NctFormData", [],
        [
            ("append", callFormDataAppend, 0),
            ("set", callFormDataSet, 0),
            ("get", callFormDataGet, 0),
            ("getAll", callFormDataGetAll, 0),
            ("has", callFormDataHas, 0),
            ("delete", callFormDataDelete, 0)
        ]);
        SetGlobal("__nctMakeXhr", MakeHostFunction("makeXhr"));
        SetGlobal("__nctMakeFormData", MakeHostFunction("makeFormData"));
        var xhrCtor = EvaluateFunction("(function XMLHttpRequest() { return __nctMakeXhr(); })");
        SetXhrConstants(xhrCtor);
        SetGlobal("XMLHttpRequest", xhrCtor);
        SetGlobal("FormData", EvaluateFunction("(function FormData() { return __nctMakeFormData(); })"));
    }

    private void SetXhrConstants(IntPtr target)
    {
        SetProp(target, "UNSENT", JSValueMakeNumber(context, 0));
        SetProp(target, "OPENED", JSValueMakeNumber(context, 1));
        SetProp(target, "HEADERS_RECEIVED", JSValueMakeNumber(context, 2));
        SetProp(target, "LOADING", JSValueMakeNumber(context, 3));
        SetProp(target, "DONE", JSValueMakeNumber(context, 4));
    }

    private IntPtr MakeXhrObject(IntPtr ctx)
    {
        var state = new XhrState { Bindings = this, Self = IntPtr.Zero };
        var obj = JSObjectMake(ctx, xhrClass, GCHandle.ToIntPtr(GCHandle.Alloc(new XhrHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        SetXhrConstants(obj);
        return obj;
    }

    private IntPtr MakeFormDataObject(IntPtr ctx)
    {
        var obj = JSObjectMake(ctx, formDataClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FormDataHolder(new FormDataState(), this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    /// <summary>Wraps a decoded form state (Response/Request
    /// formData()): the holder keeps the entries alive for the
    /// wrapper's life.</summary>
    private IntPtr MakeFormDataObject(FormDataState state)
    {
        var obj = JSObjectMake(context, formDataClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FormDataHolder(state, this))));
        JSValueProtect(context, obj);
        return obj;
    }

    private static XhrState? XhrOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as XhrHolder)?.State;
    }

    private static FormDataHolder? FormDataHolderOf(IntPtr obj)
    {
        if (obj == IntPtr.Zero) return null;
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as FormDataHolder;
    }

    private static IntPtr GetXhrReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, XhrOf(obj)?.ReadyState ?? 0);
    }

    private static IntPtr GetXhrStatus(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, XhrOf(obj)?.Status ?? 0);
    }

    private static readonly Dictionary<int, string> StatusTexts = new()
    {
        [200] = "OK", [201] = "Created", [202] = "Accepted", [204] = "No Content",
        [301] = "Moved Permanently", [302] = "Found", [304] = "Not Modified", [307] = "Temporary Redirect", [308] = "Permanent Redirect",
        [400] = "Bad Request", [401] = "Unauthorized", [403] = "Forbidden", [404] = "Not Found", [405] = "Method Not Allowed",
        [500] = "Internal Server Error", [502] = "Bad Gateway", [503] = "Service Unavailable",
    };

    private static IntPtr GetXhrStatusText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var status = XhrOf(obj)?.Status ?? 0;
        return MakeString(ctx, StatusTexts.TryGetValue(status, out var text) ? text : "");
    }

    private static string XhrResponseText(XhrState state)
    {
        try { return System.Text.Encoding.GetEncoding(state.OverrideCharset ?? state.ResponseCharset).GetString(state.ResponseBytes); }
        catch { return System.Text.Encoding.UTF8.GetString(state.ResponseBytes); }
    }

    private static IntPtr GetXhrResponseText(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(obj);
        if (state is null) return MakeString(ctx, "");
        if (state.ResponseType is not ("" or "text"))
        {
            exception = state.Bindings.MakeNamedError("InvalidStateError", "responseText is only available when responseType is '' or 'text'.");
            return JSValueMakeUndefined(ctx);
        }
        return MakeString(ctx, XhrResponseText(state));
    }

    private static IntPtr GetXhrResponse(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(obj);
        if (state is null) return JSValueMakeNull(ctx);
        var bindings = state.Bindings;
        switch (state.ResponseType)
        {
            case "" or "text":
                return MakeString(ctx, XhrResponseText(state));
            case "json":
                if (!state.Done) return JSValueMakeNull(ctx);
                try { return bindings.JsonParse(ctx, XhrResponseText(state)); }
                catch { return JSValueMakeNull(ctx); }
            case "arraybuffer":
                return state.Done ? bindings.MakeArrayBufferFromBytes(ctx, state.ResponseBytes) : JSValueMakeNull(ctx);
            case "blob":
                return state.Done ? bindings.MakeBlobJsObject(state.ResponseBytes, state.OverrideType ?? state.ResponseHeaders.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value ?? "") : JSValueMakeNull(ctx);
            default:
                return JSValueMakeNull(ctx);
        }
    }

    private static IntPtr GetXhrResponseType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, XhrOf(obj)?.ResponseType ?? "");
    }

    private static bool SetXhrResponseType(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(obj);
        if (state is null) return true;
        var text = ToManagedString(ctx, value);
        if (text is "" or "text" or "json" or "arraybuffer" or "blob" or "document") state.ResponseType = text;
        return true;
    }

    private static IntPtr GetXhrWithCredentials(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeBoolean(ctx, XhrOf(obj)?.WithCredentials ?? false);
    }

    private static bool SetXhrWithCredentials(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (XhrOf(obj) is { } state) state.WithCredentials = JSValueToBoolean(ctx, value);
        return true;
    }

    private static IntPtr GetXhrTimeout(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, XhrOf(obj)?.TimeoutMs ?? 0);
    }

    private static bool SetXhrTimeout(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (XhrOf(obj) is { } state) state.TimeoutMs = Math.Max(0, JSValueToNumber(ctx, value, out _));
        return true;
    }

    private static IntPtr GetXhrHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(obj);
        var name = Utf8FromJsString(propertyName);
        if (state is not null && name.StartsWith("on", StringComparison.Ordinal) && state.Handlers.TryGetValue(name[2..], out var fn)) return fn;
        return JSValueMakeNull(ctx);
    }

    private static bool SetXhrHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(obj);
        var name = Utf8FromJsString(propertyName);
        if (state is null || !name.StartsWith("on", StringComparison.Ordinal)) return true;
        var key = name[2..];
        if (state.Handlers.TryGetValue(key, out var old)) JSValueUnprotect(ctx, old);
        if (JSObjectIsFunction(ctx, value)) { JSValueProtect(ctx, value); state.Handlers[key] = value; }
        else state.Handlers.Remove(key);
        return true;
    }

    private static IntPtr CallXhrAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var type = ToManagedString(ctx, ReadArg(arguments, 0));
        var fn = ReadArg(arguments, 1);
        if (!state.Listeners.TryGetValue(type, out var list)) state.Listeners[type] = list = [];
        if (!list.Contains(fn)) { JSValueProtect(ctx, fn); list.Add(fn); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var type = ToManagedString(ctx, ReadArg(arguments, 0));
        var fn = ReadArg(arguments, 1);
        if (state.Listeners.TryGetValue(type, out var list) && list.Remove(fn)) JSValueUnprotect(ctx, fn);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrOpen(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var isAsync = count < 3 || JSValueToBoolean(ctx, ReadArg(arguments, 2));
        if (!isAsync)
        {
            exception = state.Bindings.MakeNamedError("InvalidAccessError", "Synchronous XMLHttpRequest is not supported in this browser subset.");
            return JSValueMakeUndefined(ctx);
        }
        var method = NormalizeFetchMethod(ToManagedString(ctx, ReadArg(arguments, 0)));
        if (method is "CONNECT" or "TRACE" or "TRACK")
        {
            exception = state.Bindings.MakeNamedError("SecurityError", $"XHR open forbids the method {method}.");
            return JSValueMakeUndefined(ctx);
        }
        state.Method = method;
        state.Url = ToManagedString(ctx, ReadArg(arguments, 1));
        state.Opened = true;
        state.Sent = false;
        state.Done = false;
        state.Generation++;
        state.Status = 0;
        state.ResponseBytes = [];
        state.ResponseHeaders = [];
        state.ResponseUrl = "";
        state.OverrideCharset = null;
        state.OverrideType = null;
        state.UploadActive = false;
        state.UploadLength = 0;
        state.RequestHeaders.Clear();
        state.Bindings.SetXhrReadyState(state, 1);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrSetRequestHeader(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        if (!state.Opened || state.Sent)
        {
            exception = state.Bindings.MakeNamedError("InvalidStateError", "setRequestHeader requires an opened, unsent request.");
            return JSValueMakeUndefined(ctx);
        }
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var value = ToManagedString(ctx, ReadArg(arguments, 1));
        // Forbidden header names are silently ignored, as with the
        // Fetch request guard.
        if (IsForbiddenRequestHeader(name.ToLowerInvariant())) return JSValueMakeUndefined(ctx);
        var existing = state.RequestHeaders.FindIndex(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0) state.RequestHeaders[existing] = new(name, state.RequestHeaders[existing].Value + ", " + value);
        else state.RequestHeaders.Add(new(name, value));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrSend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (!state.Opened || state.Sent)
        {
            exception = state.Bindings.MakeNamedError("InvalidStateError", "send requires an opened request that has not been sent.");
            return JSValueMakeUndefined(ctx);
        }
        state.Bindings.XhrSend(state, count >= 1 ? ReadArg(arguments, 0) : IntPtr.Zero);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrAbort(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (XhrOf(thisObject) is { } state) state.Bindings.XhrAbort(state);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrGetResponseHeader(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null || count < 1 || state.ReadyState < 2) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var values = state.ResponseHeaders.Where(h => h.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).ToList();
        return values.Count == 0 ? JSValueMakeNull(ctx) : MakeString(ctx, string.Join(", ", values));
    }

    private static IntPtr CallXhrGetAllResponseHeaders(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(thisObject);
        if (state is null || state.ReadyState < 2) return MakeString(ctx, "");
        var text = string.Concat(state.ResponseHeaders
            .Where(h => !h.Key.Equals("set-cookie", StringComparison.OrdinalIgnoreCase) && !h.Key.Equals("set-cookie2", StringComparison.OrdinalIgnoreCase))
            .OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .Select(h => $"{h.Key.ToLowerInvariant()}: {h.Value}\r\n"));
        return MakeString(ctx, text);
    }

    private void SetXhrReadyState(XhrState state, int value)
    {
        state.ReadyState = value;
        FireXhrEvent(state, "readystatechange");
    }

    private static IntPtr GetXhrResponseUrl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, XhrOf(obj)?.ResponseUrl ?? "");
    }

    private static XhrState? XhrUploadOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return null;
        var target = GCHandle.FromIntPtr(priv).Target;
        if (target is XhrUploadHolder holder) return holder.State;
        return (target as XhrHolder)?.State is { } direct && direct.UploadObj == obj ? direct : null;
    }

    private sealed class XhrUploadHolder(XhrState state) { public XhrState State = state; }

    private IntPtr MakeXhrUploadObject(XhrState state)
    {
        var obj = JSObjectMake(context, xhrUploadClass, GCHandle.ToIntPtr(GCHandle.Alloc(new XhrUploadHolder(state))));
        JSValueProtect(context, obj);
        return obj;
    }

    private static IntPtr GetXhrUpload(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrOf(obj);
        var bindings = state?.Bindings;
        if (state is null || bindings is null) return JSValueMakeUndefined(ctx);
        if (state.UploadObj == IntPtr.Zero) state.UploadObj = bindings.MakeXhrUploadObject(state);
        return state.UploadObj;
    }

    private static IntPtr GetXhrUploadHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrUploadOf(obj);
        var name = Utf8FromJsString(propertyName);
        if (state is not null && name.StartsWith("on", StringComparison.Ordinal) && state.UploadHandlers.TryGetValue(name[2..], out var fn)) return fn;
        return JSValueMakeNull(ctx);
    }

    private static bool SetXhrUploadHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrUploadOf(obj);
        var name = Utf8FromJsString(propertyName);
        if (state is null || !name.StartsWith("on", StringComparison.Ordinal)) return true;
        var key = name[2..];
        if (state.UploadHandlers.TryGetValue(key, out var old)) JSValueUnprotect(ctx, old);
        if (JSObjectIsFunction(ctx, value)) { JSValueProtect(ctx, value); state.UploadHandlers[key] = value; }
        else state.UploadHandlers.Remove(key);
        return true;
    }

    private static IntPtr CallXhrUploadAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrUploadOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var type = ToManagedString(ctx, ReadArg(arguments, 0));
        var fn = ReadArg(arguments, 1);
        if (!state.UploadListeners.TryGetValue(type, out var list)) state.UploadListeners[type] = list = [];
        if (!list.Contains(fn)) { JSValueProtect(ctx, fn); list.Add(fn); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallXhrUploadRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = XhrUploadOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var type = ToManagedString(ctx, ReadArg(arguments, 0));
        var fn = ReadArg(arguments, 1);
        if (state.UploadListeners.TryGetValue(type, out var list) && list.Remove(fn)) JSValueUnprotect(ctx, fn);
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>overrideMimeType(mime): the transport still delivers
    /// bytes; the override replaces the charset used for
    /// responseText (and the type exposed for blob responses).</summary>
    private static IntPtr CallXhrOverrideMimeType(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (XhrOf(thisObject) is not { } state || count < 1) return JSValueMakeUndefined(ctx);
        var mime = ToManagedString(ctx, ReadArg(arguments, 0));
        var parts = mime.Split(';');
        state.OverrideType = parts[0].Trim().ToLowerInvariant();
        foreach (var part in parts.Skip(1))
        {
            var cut = part.IndexOf('=');
            if (cut > 0 && part[..cut].Trim().Equals("charset", StringComparison.OrdinalIgnoreCase))
                state.OverrideCharset = part[(cut + 1)..].Trim().Trim('"');
        }
        return JSValueMakeUndefined(ctx);
    }

    private void FireXhrUploadEvent(XhrState state, string type, (long Loaded, long Total, bool Computable)? progress = null)
    {
        if (state.UploadObj == IntPtr.Zero && state.UploadListeners.Count == 0 && state.UploadHandlers.Count == 0) return;
        if (state.UploadObj == IntPtr.Zero) state.UploadObj = MakeXhrUploadObject(state);
        var evState = new EventState { Type = type, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(evState)));
        if (progress is { } p)
        {
            SetProp(eventObject, "lengthComputable", JSValueMakeBoolean(context, p.Computable));
            SetProp(eventObject, "loaded", JSValueMakeNumber(context, p.Loaded));
            SetProp(eventObject, "total", JSValueMakeNumber(context, p.Total));
        }
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            if (state.UploadListeners.TryGetValue(type, out var list))
                foreach (var fn in list.ToArray())
                {
                    JSObjectCallAsFunction(context, fn, state.UploadObj, 1, args, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                }
            if (state.UploadHandlers.TryGetValue(type, out var handler))
            {
                JSObjectCallAsFunction(context, handler, state.UploadObj, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void FireXhrEvent(XhrState state, string type, (long Loaded, long Total, bool Computable)? progress = null)
    {
        var evState = new EventState { Type = type, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(evState)));
        if (progress is { } p)
        {
            SetProp(eventObject, "lengthComputable", JSValueMakeBoolean(context, p.Computable));
            SetProp(eventObject, "loaded", JSValueMakeNumber(context, p.Loaded));
            SetProp(eventObject, "total", JSValueMakeNumber(context, p.Total));
        }
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            if (state.Listeners.TryGetValue(type, out var list))
                foreach (var fn in list.ToArray())
                {
                    JSObjectCallAsFunction(context, fn, state.Self, 1, args, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                }
            if (state.Handlers.TryGetValue(type, out var handler))
            {
                JSObjectCallAsFunction(context, handler, state.Self, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void XhrSend(XhrState state, IntPtr bodyValue)
    {
        byte[]? body = null;
        string? contentType = null;
        if (bodyValue != IntPtr.Zero && !JSValueIsUndefined(context, bodyValue) && !JSValueIsNull(context, bodyValue) && state.Method is not ("GET" or "HEAD"))
        {
            if (JSValueIsString(context, bodyValue)) body = System.Text.Encoding.UTF8.GetBytes(ToManagedString(context, bodyValue));
            else if (BlobOf(context, bodyValue) is { } blobBody) { body = blobBody.Data; if (blobBody.Type.Length > 0) contentType = blobBody.Type; }
            else if (FormDataHolderOf(bodyValue) is { } formBody) (body, contentType) = EncodeMultipart(formBody.State);
            else if (BytesFromBufferSource(context, bodyValue) is { } bufferBody) body = bufferBody;
            else if (JSValueIsObject(context, bodyValue))
            {
                var toString = GetNamedProp(context, bodyValue, "toString");
                if (toString != IntPtr.Zero && JSObjectIsFunction(context, toString))
                {
                    var text = JSObjectCallAsFunction(context, toString, bodyValue, 0, IntPtr.Zero, out var ex);
                    if (ex == IntPtr.Zero && text != IntPtr.Zero) { body = System.Text.Encoding.UTF8.GetBytes(ToManagedString(context, text)); contentType = "application/x-www-form-urlencoded;charset=UTF-8"; }
                }
            }
        }
        var headers = state.RequestHeaders.ToList();
        if (body is not null && contentType is null) contentType = "text/plain;charset=UTF-8";
        if (contentType is not null && !headers.Any(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
            headers.Add(new("Content-Type", contentType));
        state.Sent = true;
        state.UploadActive = body is { Length: > 0 };
        state.UploadLength = body?.Length ?? 0;
        var generation = ++state.Generation;
        FireXhrEvent(state, "loadstart", (0, 0, false));
        if (state.UploadActive) state.Bindings.FireXhrUploadEvent(state, "loadstart", (0, state.UploadLength, true));
        if (network is null)
        {
            CompleteXhr(state, generation, null, new PageFetchFailure("XMLHttpRequest has no network bridge in this context."));
            return;
        }
        if (state.TimeoutMs > 0)
        {
            var ms = state.TimeoutMs;
            scheduler.Schedule(() => { if (!state.Done && state.Generation == generation) FinishXhrWithErrorEvent(state, "timeout"); }, TimeSpan.FromMilliseconds(ms), null);
        }
        var request = new PageFetchRequest(state.Url, state.Method, headers, body,
            headers.FirstOrDefault(h => h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value,
            state.WithCredentials ? "include" : "same-origin", "cors");
        network.Fetch(request, (result, failure) => CompleteXhr(state, generation, result, failure));
    }

    private void XhrAbort(XhrState state)
    {
        if (!state.Sent || state.Done) { state.ReadyState = 0; return; }
        state.Generation++;
        FinishXhrWithErrorEvent(state, "abort");
    }

    private void FinishXhrWithErrorEvent(XhrState state, string kind)
    {
        state.Done = true;
        state.Status = 0;
        state.ResponseUrl = "";
        SetXhrReadyState(state, 4);
        // The upload mirrors the terminal event when a body was
        // sent — before the main object's own terminal events, as
        // the XHR event order prescribes. The transport gives no
        // send progress, so the completion carries the whole byte
        // count at once.
        if (state.UploadActive)
        {
            FireXhrUploadEvent(state, kind);
            FireXhrUploadEvent(state, "loadend");
            state.UploadActive = false;
        }
        FireXhrEvent(state, kind);
        FireXhrEvent(state, "loadend");
    }

    private void CompleteXhr(XhrState state, int generation, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (state.Done || state.Generation != generation) return;
        if (result is null)
        {
            FinishXhrWithErrorEvent(state, "error");
            return;
        }
        state.Status = result.Status;
        state.ResponseBytes = result.Bytes;
        state.ResponseHeaders = result.Headers ?? [];
        state.ResponseCharset = result.CharacterSet ?? "utf-8";
        state.ResponseUrl = result.FinalUrl;
        SetXhrReadyState(state, 2);
        if (result.Bytes.Length > 0)
        {
            SetXhrReadyState(state, 3);
            var lengthHeader = state.ResponseHeaders.FirstOrDefault(h => h.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Value;
            var computable = long.TryParse(lengthHeader, out var total);
            FireXhrEvent(state, "progress", (result.Bytes.Length, computable ? total : result.Bytes.Length, computable));
        }
        state.Done = true;
        SetXhrReadyState(state, 4);
        if (state.UploadActive)
        {
            FireXhrUploadEvent(state, "progress", (state.UploadLength, state.UploadLength, true));
            FireXhrUploadEvent(state, "load");
            FireXhrUploadEvent(state, "loadend");
            state.UploadActive = false;
        }
        FireXhrEvent(state, "load");
        FireXhrEvent(state, "loadend");
    }

    private IntPtr MakeBlobJsObject(byte[] data, string type)
    {
        var obj = JSObjectMake(context, blobClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BlobHolder(new BlobState { Data = data, Type = type }, this))));
        JSValueProtect(context, obj);
        return obj;
    }

    // ---- FormData ----

    private static void FormDataAdd(FormDataState state, IntPtr ctx, IntPtr nameValue, IntPtr valueValue, IntPtr fileNameValue, bool replace)
    {
        var name = ToManagedString(ctx, nameValue);
        if (replace) state.Entries.RemoveAll(e => e.Name == name);
        var entry = new FormDataEntry { Name = name };
        if (BlobOf(ctx, valueValue) is { } blob)
        {
            entry.Blob = blob;
            entry.FileName = fileNameValue != IntPtr.Zero && !JSValueIsUndefined(ctx, fileNameValue) ? ToManagedString(ctx, fileNameValue) : "blob";
        }
        else entry.Text = ToManagedString(ctx, valueValue);
        state.Entries.Add(entry);
    }

    private static IntPtr CallFormDataAppend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is { } holder && count >= 2)
            FormDataAdd(holder.State, ctx, ReadArg(arguments, 0), ReadArg(arguments, 1), count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero, replace: false);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFormDataSet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is { } holder && count >= 2)
            FormDataAdd(holder.State, ctx, ReadArg(arguments, 0), ReadArg(arguments, 1), count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero, replace: true);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFormDataGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var entry = holder.State.Entries.FirstOrDefault(e => e.Name == name);
        if (entry is null) return JSValueMakeNull(ctx);
        return entry.Blob is { } blob ? holder.Bindings.MakeBlobJsObject(blob.Data, blob.Type) : MakeString(ctx, entry.Text ?? "");
    }

    private static IntPtr CallFormDataGetAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeUndefined(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var values = holder.State.Entries.Where(e => e.Name == name)
            .Select(e => e.Blob is { } blob ? holder.Bindings.MakeBlobJsObject(blob.Data, blob.Type) : MakeString(ctx, e.Text ?? ""))
            .ToList();
        return holder.Bindings.MakeArray(values.ToArray());
    }

    private static IntPtr CallFormDataHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        return JSValueMakeBoolean(ctx, holder.State.Entries.Any(e => e.Name == name));
    }

    private static IntPtr CallFormDataDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is { } holder && count >= 1)
            holder.State.Entries.RemoveAll(e => e.Name == ToManagedString(ctx, ReadArg(arguments, 0)));
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Multipart encoding for fetch/XHR sends: string
    /// parts as form fields, Blob parts as file fields. Names are
    /// written raw in this subset (no percent-escaping of quotes
    /// or newlines in names).</summary>
    private static (byte[] Body, string ContentType) EncodeMultipart(FormDataState state)
    {
        var boundary = "----NctBrowserFormBoundary" + Guid.NewGuid().ToString("N")[..16];
        using var ms = new System.IO.MemoryStream();
        void Write(string text) { var b = System.Text.Encoding.UTF8.GetBytes(text); ms.Write(b, 0, b.Length); }
        foreach (var entry in state.Entries)
        {
            Write($"--{boundary}\r\n");
            if (entry.Blob is { } blob)
            {
                Write($"Content-Disposition: form-data; name=\"{entry.Name}\"; filename=\"{entry.FileName ?? "blob"}\"\r\n");
                Write($"Content-Type: {(blob.Type.Length > 0 ? blob.Type : "application/octet-stream")}\r\n\r\n");
                ms.Write(blob.Data, 0, blob.Data.Length);
                Write("\r\n");
            }
            else
            {
                Write($"Content-Disposition: form-data; name=\"{entry.Name}\"\r\n\r\n{entry.Text ?? ""}\r\n");
            }
        }
        Write($"--{boundary}--\r\n");
        return (ms.ToArray(), $"multipart/form-data; boundary={boundary}");
    }

    // ---- geometry and layout observers (API programme, slice 5) ------
    //
    // getBoundingClientRect and the window metrics read the layout
    // bridge (the current snapshot plus the shell-reported scroll
    // offset). ResizeObserver and IntersectionObserver recompute
    // on layout notifications — the view queues one after every
    // new layout and every scroll change — and deliver only
    // changes, plus the initial observation. Roots are the
    // viewport or an element; rootMargin accepts px and %.

    /// <summary>Installs the CSS Geometry Interfaces surface
    /// (slice 111): DOMPoint(ReadOnly), DOMRect(ReadOnly), DOMQuad
    /// and DOMMatrix(ReadOnly) as real JS classes. The math-heavy
    /// parts (4x4 multiply, transform-list parsing, inversion) live
    /// in the evaluated setup class source below, so instances get
    /// the right prototype/constructor names and native instanceof
    /// for free; host-side rect construction goes through the
    /// captured originals.</summary>
    private void InstallGeometryTypes()
    {
        var source = JSStringCreateWithUTF8CString(GeometrySetupSource);
        IntPtr result;
        try
        {
            result = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out var exception);
            if (exception != IntPtr.Zero || result == IntPtr.Zero || !JSValueIsObject(context, result)) return;
        }
        finally { JSStringRelease(source); }
        domPointReadOnlyCtor = CaptureGeometryCtor(result, "DOMPointReadOnly");
        domPointCtor = CaptureGeometryCtor(result, "DOMPoint");
        domRectReadOnlyCtor = CaptureGeometryCtor(result, "DOMRectReadOnly");
        domRectCtor = CaptureGeometryCtor(result, "DOMRect");
        domQuadCtor = CaptureGeometryCtor(result, "DOMQuad");
        domMatrixReadOnlyCtor = CaptureGeometryCtor(result, "DOMMatrixReadOnly");
        domMatrixCtor = CaptureGeometryCtor(result, "DOMMatrix");
    }

    private IntPtr CaptureGeometryCtor(IntPtr holder, string name)
    {
        var ctor = GetNamedProp(context, holder, name);
        if (ctor == IntPtr.Zero || !JSObjectIsFunction(context, ctor)) return IntPtr.Zero;
        JSValueProtect(context, ctor);
        SetGlobal(name, ctor);
        return ctor;
    }

    private const string GeometrySetupSource = """
        (() => {
          function own(o, name, value) { Object.defineProperty(o, name, { value: value, writable: true, configurable: true }); }
          function reqObject(v, what) {
            if (v === null || v === undefined || (typeof v !== 'object' && typeof v !== 'function'))
              throw new TypeError(what + ' must be an object.');
          }

          // ---- DOMPoint ----
          class DOMPointReadOnly {
            constructor(x, y, z, w) {
              own(this, '_x', Number(x === undefined ? 0 : x));
              own(this, '_y', Number(y === undefined ? 0 : y));
              own(this, '_z', Number(z === undefined ? 0 : z));
              own(this, '_w', Number(w === undefined ? 1 : w));
            }
            get x() { return this._x; }
            get y() { return this._y; }
            get z() { return this._z; }
            get w() { return this._w; }
            static fromPoint(p) {
              if (p === undefined) p = {};
              reqObject(p, 'DOMPoint.fromPoint argument');
              return new this(
                p.x === undefined ? 0 : Number(p.x),
                p.y === undefined ? 0 : Number(p.y),
                p.z === undefined ? 0 : Number(p.z),
                p.w === undefined ? 1 : Number(p.w));
            }
            matrixTransform(m) {
              if (!(m instanceof DOMMatrixReadOnly))
                throw new TypeError('DOMPoint.matrixTransform requires a DOMMatrix.');
              return m.transformPoint(this);
            }
            toJSON() { return { x: this._x, y: this._y, z: this._z, w: this._w }; }
          }
          // NOTE: the getters are redeclared here: a subclass
          // setter alone would shadow (not extend) the inherited
          // getter, reading back as undefined.
          class DOMPoint extends DOMPointReadOnly {
            get x() { return this._x; }
            set x(v) { this._x = Number(v); }
            get y() { return this._y; }
            set y(v) { this._y = Number(v); }
            get z() { return this._z; }
            set z(v) { this._z = Number(v); }
            get w() { return this._w; }
            set w(v) { this._w = Number(v); }
          }

          // ---- DOMRect ----
          class DOMRectReadOnly {
            constructor(x, y, width, height) {
              own(this, '_x', Number(x === undefined ? 0 : x));
              own(this, '_y', Number(y === undefined ? 0 : y));
              own(this, '_w', Number(width === undefined ? 0 : width));
              own(this, '_h', Number(height === undefined ? 0 : height));
            }
            get x() { return this._x; }
            get y() { return this._y; }
            get width() { return this._w; }
            get height() { return this._h; }
            get top() { return Math.min(this._y, this._y + this._h); }
            get right() { return Math.max(this._x, this._x + this._w); }
            get bottom() { return Math.max(this._y, this._y + this._h); }
            get left() { return Math.min(this._x, this._x + this._w); }
            static fromRect(r) {
              if (r === undefined) r = {};
              reqObject(r, 'DOMRect.fromRect argument');
              return new this(
                r.x === undefined ? 0 : Number(r.x),
                r.y === undefined ? 0 : Number(r.y),
                r.width === undefined ? 0 : Number(r.width),
                r.height === undefined ? 0 : Number(r.height));
            }
            toJSON() {
              return { x: this.x, y: this.y, width: this.width, height: this.height,
                top: this.top, right: this.right, bottom: this.bottom, left: this.left };
            }
          }
          // NOTE: the getters are redeclared here (see DOMPoint):
          // a lone subclass setter would shadow the base getter.
          class DOMRect extends DOMRectReadOnly {
            get x() { return this._x; }
            set x(v) { this._x = Number(v); }
            get y() { return this._y; }
            set y(v) { this._y = Number(v); }
            get width() { return this._w; }
            set width(v) { this._w = Number(v); }
            get height() { return this._h; }
            set height(v) { this._h = Number(v); }
          }

          // ---- DOMQuad ----
          function quadPoint(v, what) {
            if (v === undefined) return { x: 0, y: 0, z: 0, w: 1 };
            if (v === null || (typeof v !== 'object' && typeof v !== 'function'))
              throw new TypeError('DOMQuad constructor: ' + what + ' must be a point dictionary.');
            return { x: v.x === undefined ? 0 : Number(v.x),
              y: v.y === undefined ? 0 : Number(v.y),
              z: v.z === undefined ? 0 : Number(v.z),
              w: v.w === undefined ? 1 : Number(v.w) };
          }
          class DOMQuad {
            constructor(p1, p2, p3, p4) {
              own(this, '_p1', quadPoint(p1, 'p1'));
              own(this, '_p2', quadPoint(p2, 'p2'));
              own(this, '_p3', quadPoint(p3, 'p3'));
              own(this, '_p4', quadPoint(p4, 'p4'));
            }
            get p1() { const p = this._p1; return new DOMPoint(p.x, p.y, p.z, p.w); }
            get p2() { const p = this._p2; return new DOMPoint(p.x, p.y, p.z, p.w); }
            get p3() { const p = this._p3; return new DOMPoint(p.x, p.y, p.z, p.w); }
            get p4() { const p = this._p4; return new DOMPoint(p.x, p.y, p.z, p.w); }
            getBounds() {
              const x1 = Math.min(this._p1.x, this._p2.x, this._p3.x, this._p4.x);
              const y1 = Math.min(this._p1.y, this._p2.y, this._p3.y, this._p4.y);
              const x2 = Math.max(this._p1.x, this._p2.x, this._p3.x, this._p4.x);
              const y2 = Math.max(this._p1.y, this._p2.y, this._p3.y, this._p4.y);
              return new DOMRectReadOnly(x1, y1, x2 - x1, y2 - y1);
            }
            get bounds() { return this.getBounds(); }
            static fromRect(r) {
              if (r === undefined) r = {};
              reqObject(r, 'DOMQuad.fromRect argument');
              const x = r.x === undefined ? 0 : Number(r.x);
              const y = r.y === undefined ? 0 : Number(r.y);
              const w = r.width === undefined ? 0 : Number(r.width);
              const h = r.height === undefined ? 0 : Number(r.height);
              return new this({ x: x, y: y }, { x: x + w, y: y }, { x: x + w, y: y + h }, { x: x, y: y + h });
            }
            static fromQuad(q) {
              reqObject(q, 'DOMQuad.fromQuad argument');
              const keys = ['p1', 'p2', 'p3', 'p4'];
              for (const k of keys)
                if (q[k] === undefined) throw new TypeError('DOMQuad.fromQuad requires ' + k + '.');
              return new this(q.p1, q.p2, q.p3, q.p4);
            }
            toJSON() {
              const j = p => ({ x: p.x, y: p.y, z: p.z, w: p.w });
              return { p1: j(this._p1), p2: j(this._p2), p3: j(this._p3), p4: j(this._p4) };
            }
          }

          // ---- DOMMatrix ----
          // Storage order is m11, m12, m13, m14, m21, ... m44 (the
          // canonical 16-sequence shared by the sequence constructor,
          // toFloat32Array/toFloat64Array and matrix3d() serialisation).
          // Points are row vectors: x' = m11*x + m21*y + m31*z + m41*w.
          // Composition post-multiplies (M.translate(t) is M * T), and
          // the CSS transform list applies left to right by the same
          // successive post-multiplication, so a parsed list and the
          // equivalent method chain agree.
          const MID = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
          function mulM(a, b) {
            const c = new Array(16);
            for (let r = 0; r < 4; r++)
              for (let col = 0; col < 4; col++) {
                let s = 0;
                for (let k = 0; k < 4; k++) s += a[r * 4 + k] * b[k * 4 + col];
                c[r * 4 + col] = s;
              }
            return c;
          }
          function invertM(m) {
            const a = [];
            for (let r = 0; r < 4; r++)
              a.push([m[r * 4], m[r * 4 + 1], m[r * 4 + 2], m[r * 4 + 3],
                r === 0 ? 1 : 0, r === 1 ? 1 : 0, r === 2 ? 1 : 0, r === 3 ? 1 : 0]);
            for (let c = 0; c < 4; c++) {
              let piv = c;
              for (let r = c; r < 4; r++) if (Math.abs(a[r][c]) > Math.abs(a[piv][c])) piv = r;
              if (a[piv][c] === 0) return null;
              if (piv !== c) { const t = a[piv]; a[piv] = a[c]; a[c] = t; }
              const d = a[c][c];
              for (let k = 0; k < 8; k++) a[c][k] /= d;
              for (let r = 0; r < 4; r++) {
                if (r === c) continue;
                const f = a[r][c];
                if (f !== 0) for (let k = 0; k < 8; k++) a[r][k] -= f * a[c][k];
              }
            }
            const inv = [];
            for (let r = 0; r < 4; r++) for (let k = 4; k < 8; k++) inv.push(a[r][k]);
            return inv;
          }
          function parseNum(t) {
            const s = String(t).trim();
            if (s === '') return NaN;
            return Number(s);
          }
          function toLength(t) {
            const s = String(t).trim().toLowerCase();
            if (s.endsWith('px')) return parseNum(s.slice(0, -2));
            if (s.endsWith('%')) return parseNum(s.slice(0, -1));
            return parseNum(s);
          }
          function toAngle(t) {
            const s = String(t).trim().toLowerCase();
            const units = [['grad', 0.9], ['rad', 180 / Math.PI], ['deg', 1], ['turn', 360]];
            for (const u of units) {
              if (s.endsWith(u[0])) {
                const v = parseNum(s.slice(0, -u[0].length));
                return Number.isNaN(v) ? NaN : v * u[1];
              }
            }
            return parseNum(s);
          }
          function transM(tx, ty, tz) { const m = MID.slice(); m[12] = tx; m[13] = ty; m[14] = tz; return m; }
          function scaleM(sx, sy, sz) { const m = MID.slice(); m[0] = sx; m[5] = sy; m[10] = sz; return m; }
          function rotAxisM(x, y, z, deg) {
            const len = Math.sqrt(x * x + y * y + z * z);
            if (!(len > 0)) return MID.slice();
            x /= len; y /= len; z /= len;
            const r = deg * Math.PI / 180, c = Math.cos(r), s = Math.sin(r), t = 1 - c;
            return [
              x * x * t + c, -(x * y * t - z * s), x * z * t + y * s, 0,
              -(x * y * t + z * s), y * y * t + c, -(y * z * t - x * s), 0,
              x * z * t - y * s, -(y * z * t + x * s), z * z * t + c, 0,
              0, 0, 0, 1];
          }
          function functionMatrix(name, args) {
            const nums = args.map(parseNum);
            const bad = nums.some(Number.isNaN);
            switch (name) {
              case 'matrix': {
                if (args.length !== 6 || bad) return null;
                return [nums[0], nums[1], 0, 0, nums[2], nums[3], 0, 0, 0, 0, 1, 0, nums[4], nums[5], 0, 1];
              }
              case 'matrix3d': {
                if (args.length !== 16 || bad) return null;
                return nums.slice();
              }
              case 'translate': {
                if (args.length < 1 || args.length > 3) return null;
                const v = args.map(toLength);
                if (v.some(Number.isNaN)) return null;
                return transM(v[0], args.length > 1 ? v[1] : 0, args.length > 2 ? v[2] : 0);
              }
              case 'translatex': {
                if (args.length !== 1) return null;
                const v = toLength(args[0]);
                if (Number.isNaN(v)) return null;
                return transM(v, 0, 0);
              }
              case 'translatey': {
                if (args.length !== 1) return null;
                const v = toLength(args[0]);
                if (Number.isNaN(v)) return null;
                return transM(0, v, 0);
              }
              case 'translatez': {
                if (args.length !== 1) return null;
                const v = toLength(args[0]);
                if (Number.isNaN(v)) return null;
                return transM(0, 0, v);
              }
              case 'translate3d': {
                if (args.length !== 3) return null;
                const v = args.map(toLength);
                if (v.some(Number.isNaN)) return null;
                return transM(v[0], v[1], v[2]);
              }
              case 'scale': {
                if (args.length < 1 || args.length > 3) return null;
                if (bad) return null;
                return scaleM(nums[0], args.length > 1 ? nums[1] : nums[0], args.length > 2 ? nums[2] : 1);
              }
              case 'scalex': {
                if (args.length !== 1 || bad) return null;
                return scaleM(nums[0], 1, 1);
              }
              case 'scaley': {
                if (args.length !== 1 || bad) return null;
                return scaleM(1, nums[0], 1);
              }
              case 'scalez': {
                if (args.length !== 1 || bad) return null;
                return scaleM(1, 1, nums[0]);
              }
              case 'scale3d': {
                if (args.length !== 3 || bad) return null;
                return scaleM(nums[0], nums[1], nums[2]);
              }
              case 'rotate': {
                if (args.length < 1 || args.length > 3) return null;
                const v = args.map(toAngle);
                if (v.some(Number.isNaN)) return null;
                if (args.length === 1) return rotAxisM(0, 0, 1, v[0]);
                return mulM(mulM(rotAxisM(1, 0, 0, v[0]), rotAxisM(0, 1, 0, v[1])),
                  rotAxisM(0, 0, 1, args.length > 2 ? v[2] : 0));
              }
              case 'rotatex': {
                if (args.length !== 1) return null;
                const v = toAngle(args[0]);
                if (Number.isNaN(v)) return null;
                return rotAxisM(1, 0, 0, v);
              }
              case 'rotatey': {
                if (args.length !== 1) return null;
                const v = toAngle(args[0]);
                if (Number.isNaN(v)) return null;
                return rotAxisM(0, 1, 0, v);
              }
              case 'rotatez': {
                if (args.length !== 1) return null;
                const v = toAngle(args[0]);
                if (Number.isNaN(v)) return null;
                return rotAxisM(0, 0, 1, v);
              }
              case 'rotate3d': {
                if (args.length !== 4) return null;
                const x = parseNum(args[0]), y = parseNum(args[1]), z = parseNum(args[2]), a = toAngle(args[3]);
                if (Number.isNaN(x) || Number.isNaN(y) || Number.isNaN(z) || Number.isNaN(a)) return null;
                return rotAxisM(x, y, z, a);
              }
              case 'skew': {
                if (args.length < 1 || args.length > 2) return null;
                const v = args.map(toAngle);
                if (v.some(Number.isNaN)) return null;
                const tx = Math.tan(v[0] * Math.PI / 180);
                const ty = args.length > 1 ? Math.tan(v[1] * Math.PI / 180) : 0;
                return [1, ty, 0, 0, tx, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
              }
              case 'skewx': {
                if (args.length !== 1) return null;
                const v = toAngle(args[0]);
                if (Number.isNaN(v)) return null;
                const t = Math.tan(v * Math.PI / 180);
                return [1, 0, 0, 0, t, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
              }
              case 'skewy': {
                if (args.length !== 1) return null;
                const v = toAngle(args[0]);
                if (Number.isNaN(v)) return null;
                const t = Math.tan(v * Math.PI / 180);
                return [1, t, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];
              }
              case 'perspective': {
                if (args.length !== 1) return null;
                const v = toLength(args[0]);
                if (Number.isNaN(v) || v <= 0) return null;
                const m = MID.slice();
                m[14] = -1 / v;
                return m;
              }
              default: return null;
            }
          }
          function parseTransformList(src) {
            const text = String(src).trim().toLowerCase();
            if (text === '' || text === 'none') return MID.slice();
            let m = MID.slice();
            let i = 0;
            const isGap = ch => ch === ' ' || ch === '\t' || ch === '\n' || ch === '\r' || ch === '\f' || ch === ',';
            const isName = ch => (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9');
            while (true) {
              while (i < text.length && isGap(text[i])) i++;
              if (i >= text.length) break;
              let j = i;
              while (j < text.length && isName(text[j])) j++;
              const name = text.slice(i, j);
              if (name === '') return null;
              while (j < text.length && isGap(text[j])) j++;
              if (j >= text.length || text[j] !== '(') return null;
              let depth = 0, k = j;
              for (; k < text.length; k++) {
                if (text[k] === '(') depth++;
                else if (text[k] === ')') { depth--; if (depth === 0) break; }
              }
              if (k >= text.length) return null;
              const parts = text.slice(j + 1, k).split(',').join(' ').split(/\s+/).filter(s => s.length > 0);
              const f = functionMatrix(name, parts);
              if (f === null) return null;
              m = mulM(m, f);
              i = k + 1;
            }
            return m;
          }
          function dictMatrix(d) {
            const c16 = ['m11', 'm12', 'm13', 'm14', 'm21', 'm22', 'm23', 'm24',
              'm31', 'm32', 'm33', 'm34', 'm41', 'm42', 'm43', 'm44'];
            const c6 = ['a', 'b', 'c', 'd', 'e', 'f'];
            const m = MID.slice();
            if (c16.some(k => d[k] !== undefined)) {
              for (let k = 0; k < 16; k++) if (d[c16[k]] !== undefined) m[k] = Number(d[c16[k]]);
              return m;
            }
            if (c6.some(k => d[k] !== undefined)) {
              m[0] = d.a !== undefined ? Number(d.a) : 1;
              m[1] = d.b !== undefined ? Number(d.b) : 0;
              m[4] = d.c !== undefined ? Number(d.c) : 0;
              m[5] = d.d !== undefined ? Number(d.d) : 1;
              m[12] = d.e !== undefined ? Number(d.e) : 0;
              m[13] = d.f !== undefined ? Number(d.f) : 0;
            }
            return m;
          }
          function floatSeq(a, what) {
            reqObject(a, 'DOMMatrix.' + what + ' argument');
            if (typeof a.length !== 'number' || a.length !== 16)
              throw new TypeError('DOMMatrix.' + what + ' requires 16 elements.');
            const v = [];
            for (let k = 0; k < 16; k++) v.push(Number(a[k]));
            return v;
          }
          function reqMatrix(o, what) {
            if (!(o instanceof DOMMatrixReadOnly))
              throw new TypeError(what + ' requires a DOMMatrix.');
            return o;
          }
          function nan16() { return new Array(16).fill(NaN); }
          class DOMMatrixReadOnly {
            constructor(init) {
              let m;
              if (init === undefined) m = MID.slice();
              else if (typeof init === 'string') {
                const p = parseTransformList(init);
                if (p === null) throw new TypeError('DOMMatrix constructor: could not parse the transform list.');
                m = p;
              }
              else if (init instanceof DOMMatrixReadOnly) m = init._m.slice();
              else if (init === null) throw new TypeError('DOMMatrix constructor: invalid initializer.');
              else if (typeof init === 'object' || typeof init === 'function') {
                if (typeof init.length === 'number') {
                  const len = init.length;
                  if (len !== 6 && len !== 16)
                    throw new TypeError('DOMMatrix constructor: a number sequence must have 6 or 16 elements.');
                  const v = [];
                  for (let k = 0; k < len; k++) v.push(Number(init[k]));
                  m = len === 6
                    ? [v[0], v[1], 0, 0, v[2], v[3], 0, 0, 0, 0, 1, 0, v[4], v[5], 0, 1]
                    : v.slice(0, 16);
                } else {
                  m = dictMatrix(init);
                }
              }
              else throw new TypeError('DOMMatrix constructor: invalid initializer.');
              own(this, '_m', m);
            }
            get a() { return this._m[0]; }
            get b() { return this._m[1]; }
            get c() { return this._m[4]; }
            get d() { return this._m[5]; }
            get e() { return this._m[12]; }
            get f() { return this._m[13]; }
            get m11() { return this._m[0]; }
            get m12() { return this._m[1]; }
            get m13() { return this._m[2]; }
            get m14() { return this._m[3]; }
            get m21() { return this._m[4]; }
            get m22() { return this._m[5]; }
            get m23() { return this._m[6]; }
            get m24() { return this._m[7]; }
            get m31() { return this._m[8]; }
            get m32() { return this._m[9]; }
            get m33() { return this._m[10]; }
            get m34() { return this._m[11]; }
            get m41() { return this._m[12]; }
            get m42() { return this._m[13]; }
            get m43() { return this._m[14]; }
            get m44() { return this._m[15]; }
            get is2D() {
              const m = this._m;
              return m[2] === 0 && m[3] === 0 && m[6] === 0 && m[7] === 0 &&
                m[8] === 0 && m[9] === 0 && m[10] === 1 && m[11] === 0 &&
                m[14] === 0 && m[15] === 1;
            }
            get isIdentity() {
              const m = this._m;
              for (let k = 0; k < 16; k++) if (m[k] !== MID[k]) return false;
              return true;
            }
            static fromMatrix(o) {
              if (o === undefined) o = {};
              return new this(o);
            }
            static fromFloat32Array(a) { return new this(floatSeq(a, 'fromFloat32Array')); }
            static fromFloat64Array(a) { return new this(floatSeq(a, 'fromFloat64Array')); }
            multiply(o) {
              reqMatrix(o, 'DOMMatrix.multiply');
              return new DOMMatrix(mulM(this._m, o._m));
            }
            translate(tx, ty, tz) {
              return new DOMMatrix(mulM(this._m, transM(
                Number(tx === undefined ? 0 : tx),
                Number(ty === undefined ? 0 : ty),
                Number(tz === undefined ? 0 : tz))));
            }
            scale(sx, sy, sz, ox, oy, oz) {
              return new DOMMatrix(mulM(this._m, scaleArgs(sx, sy, sz, ox, oy, oz)));
            }
            rotate(rx, ry, rz) {
              return new DOMMatrix(mulM(this._m, rotateArgs(rx, ry, rz)));
            }
            skewX(sx) {
              const t = Math.tan(Number(sx === undefined ? 0 : sx) * Math.PI / 180);
              return new DOMMatrix(mulM(this._m, [1, 0, 0, 0, t, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]));
            }
            skewY(sy) {
              const t = Math.tan(Number(sy === undefined ? 0 : sy) * Math.PI / 180);
              return new DOMMatrix(mulM(this._m, [1, t, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]));
            }
            flipX() {
              const m = MID.slice();
              m[0] = -1;
              return new DOMMatrix(mulM(this._m, m));
            }
            flipY() {
              const m = MID.slice();
              m[5] = -1;
              return new DOMMatrix(mulM(this._m, m));
            }
            inverse() {
              const inv = invertM(this._m);
              return new DOMMatrix(inv === null ? nan16() : inv);
            }
            transformPoint(p) {
              if (p === undefined) p = {};
              reqObject(p, 'DOMMatrix.transformPoint argument');
              const x = p.x === undefined ? 0 : Number(p.x);
              const y = p.y === undefined ? 0 : Number(p.y);
              const z = p.z === undefined ? 0 : Number(p.z);
              const w = p.w === undefined ? 1 : Number(p.w);
              const m = this._m;
              let X = m[0] * x + m[4] * y + m[8] * z + m[12] * w;
              let Y = m[1] * x + m[5] * y + m[9] * z + m[13] * w;
              let Z = m[2] * x + m[6] * y + m[10] * z + m[14] * w;
              const W = m[3] * x + m[7] * y + m[11] * z + m[15] * w;
              if (W !== 0 && W !== 1) { X /= W; Y /= W; Z /= W; }
              return new DOMPoint(X, Y, Z, W);
            }
            toFloat32Array() { return new Float32Array(this._m); }
            toFloat64Array() { return new Float64Array(this._m); }
            toJSON() {
              const m = this._m;
              return { a: m[0], b: m[1], c: m[4], d: m[5], e: m[12], f: m[13],
                m11: m[0], m12: m[1], m13: m[2], m14: m[3],
                m21: m[4], m22: m[5], m23: m[6], m24: m[7],
                m31: m[8], m32: m[9], m33: m[10], m34: m[11],
                m41: m[12], m42: m[13], m43: m[14], m44: m[15] };
            }
            toString() {
              const m = this._m;
              if (this.is2D)
                return 'matrix(' + m[0] + ', ' + m[1] + ', ' + m[4] + ', ' + m[5] + ', ' + m[12] + ', ' + m[13] + ')';
              return 'matrix3d(' + m.join(', ') + ')';
            }
          }
          function scaleArgs(sx, sy, sz, ox, oy, oz) {
            const X = sx === undefined ? 1 : Number(sx);
            const Y = sy === undefined ? X : Number(sy);
            const Z = sz === undefined ? 1 : Number(sz);
            let m = scaleM(X, Y, Z);
            if (ox !== undefined || oy !== undefined || oz !== undefined) {
              const X0 = ox === undefined ? 0 : Number(ox);
              const Y0 = oy === undefined ? 0 : Number(oy);
              const Z0 = oz === undefined ? 0 : Number(oz);
              m = mulM(mulM(transM(X0, Y0, Z0), m), transM(-X0, -Y0, -Z0));
            }
            return m;
          }
          function rotateArgs(rx, ry, rz) {
            if (ry === undefined && rz === undefined)
              return rotAxisM(0, 0, 1, Number(rx === undefined ? 0 : rx));
            return mulM(mulM(
              rotAxisM(1, 0, 0, Number(rx === undefined ? 0 : rx)),
              rotAxisM(0, 1, 0, Number(ry === undefined ? 0 : ry))),
              rotAxisM(0, 0, 1, Number(rz === undefined ? 0 : rz)));
          }
          // NOTE: getters redeclared beside the setters (see
          // DOMPoint): lone subclass setters shadow base getters.
          class DOMMatrix extends DOMMatrixReadOnly {
            get a() { return this._m[0]; }
            set a(v) { this._m[0] = Number(v); }
            get b() { return this._m[1]; }
            set b(v) { this._m[1] = Number(v); }
            get c() { return this._m[4]; }
            set c(v) { this._m[4] = Number(v); }
            get d() { return this._m[5]; }
            set d(v) { this._m[5] = Number(v); }
            get e() { return this._m[12]; }
            set e(v) { this._m[12] = Number(v); }
            get f() { return this._m[13]; }
            set f(v) { this._m[13] = Number(v); }
            get m11() { return this._m[0]; }
            set m11(v) { this._m[0] = Number(v); }
            get m12() { return this._m[1]; }
            set m12(v) { this._m[1] = Number(v); }
            get m13() { return this._m[2]; }
            set m13(v) { this._m[2] = Number(v); }
            get m14() { return this._m[3]; }
            set m14(v) { this._m[3] = Number(v); }
            get m21() { return this._m[4]; }
            set m21(v) { this._m[4] = Number(v); }
            get m22() { return this._m[5]; }
            set m22(v) { this._m[5] = Number(v); }
            get m23() { return this._m[6]; }
            set m23(v) { this._m[6] = Number(v); }
            get m24() { return this._m[7]; }
            set m24(v) { this._m[7] = Number(v); }
            get m31() { return this._m[8]; }
            set m31(v) { this._m[8] = Number(v); }
            get m32() { return this._m[9]; }
            set m32(v) { this._m[9] = Number(v); }
            get m33() { return this._m[10]; }
            set m33(v) { this._m[10] = Number(v); }
            get m34() { return this._m[11]; }
            set m34(v) { this._m[11] = Number(v); }
            get m41() { return this._m[12]; }
            set m41(v) { this._m[12] = Number(v); }
            get m42() { return this._m[13]; }
            set m42(v) { this._m[13] = Number(v); }
            get m43() { return this._m[14]; }
            set m43(v) { this._m[14] = Number(v); }
            get m44() { return this._m[15]; }
            set m44(v) { this._m[15] = Number(v); }
            multiplySelf(o) {
              reqMatrix(o, 'DOMMatrix.multiplySelf');
              this._m = mulM(this._m, o._m);
              return this;
            }
            translateSelf(tx, ty, tz) {
              this._m = mulM(this._m, transM(
                Number(tx === undefined ? 0 : tx),
                Number(ty === undefined ? 0 : ty),
                Number(tz === undefined ? 0 : tz)));
              return this;
            }
            scaleSelf(sx, sy, sz, ox, oy, oz) {
              this._m = mulM(this._m, scaleArgs(sx, sy, sz, ox, oy, oz));
              return this;
            }
            rotateSelf(rx, ry, rz) {
              this._m = mulM(this._m, rotateArgs(rx, ry, rz));
              return this;
            }
            skewXSelf(sx) {
              const t = Math.tan(Number(sx === undefined ? 0 : sx) * Math.PI / 180);
              this._m = mulM(this._m, [1, 0, 0, 0, t, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
              return this;
            }
            skewYSelf(sy) {
              const t = Math.tan(Number(sy === undefined ? 0 : sy) * Math.PI / 180);
              this._m = mulM(this._m, [1, t, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);
              return this;
            }
            invertSelf() {
              const inv = invertM(this._m);
              this._m = inv === null ? nan16() : inv;
              return this;
            }
          }

          // WebIDL @@toStringTag per interface, so
          // Object.prototype.toString reports [object DOMPoint]
          // etc. (a subclass inherits its parent's tag, hence one
          // entry per class rather than relying on inheritance).
          const tags = [[DOMPointReadOnly, 'DOMPointReadOnly'], [DOMPoint, 'DOMPoint'],
            [DOMRectReadOnly, 'DOMRectReadOnly'], [DOMRect, 'DOMRect'],
            [DOMQuad, 'DOMQuad'], [DOMMatrixReadOnly, 'DOMMatrixReadOnly'], [DOMMatrix, 'DOMMatrix']];
          for (const pair of tags)
            Object.defineProperty(pair[0].prototype, Symbol.toStringTag, { value: pair[1], configurable: true });

          return { DOMPointReadOnly: DOMPointReadOnly, DOMPoint: DOMPoint,
            DOMRectReadOnly: DOMRectReadOnly, DOMRect: DOMRect,
            DOMQuad: DOMQuad, DOMMatrixReadOnly: DOMMatrixReadOnly, DOMMatrix: DOMMatrix };
        })();
        """;

    private void InstallGeometryAndObservers()
    {
        InstallWindowMetrics();
        InstallGeometryTypes();
        intersectionObserverClass = CreateClass("NctIntersectionObserver", [],
        [
            ("observe", callIoObserve, 0),
            ("unobserve", callIoUnobserve, 0),
            ("disconnect", callIoDisconnect, 0),
            ("takeRecords", callIoTakeRecords, 0)
        ]);
        resizeObserverClass = CreateClass("NctResizeObserver", [],
        [
            ("observe", callRoObserve, 0),
            ("unobserve", callRoUnobserve, 0),
            ("disconnect", callRoDisconnect, 0),
            ("takeRecords", callRoTakeRecords, 0)
        ]);
        SetGlobal("__nctMakeIntersectionObserver", MakeHostFunction("makeIntersectionObserver"));
        SetGlobal("__nctMakeResizeObserver", MakeHostFunction("makeResizeObserver"));
        SetGlobal("IntersectionObserver", EvaluateFunction("(function IntersectionObserver(callback, options) { return __nctMakeIntersectionObserver(callback, options); })"));
        SetGlobal("ResizeObserver", EvaluateFunction("(function ResizeObserver(callback) { return __nctMakeResizeObserver(callback); })"));
    }

    /// <summary>innerWidth/innerHeight/scrollX/scrollY (and the
    /// pageXOffset/pageYOffset aliases) as accessor properties on
    /// the global object, defined natively like window.location:
    /// their values move with the viewport, so plain values would
    /// go stale.</summary>
    private void InstallWindowMetrics()
    {
        foreach (var name in new[] { "innerWidth", "innerHeight", "scrollX", "scrollY", "pageXOffset", "pageYOffset" })
        {
            var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(descriptor, "get", MakeHostFunction("metric." + name));
            SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
            SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
            var objectCtor = GetGlobalProp("Object");
            var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
            var global = JSContextGetGlobalObject(context);
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.WriteIntPtr(args, 0, global);
                Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
                Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
                JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
            }
            finally { Marshal.FreeHGlobal(args); }
        }
    }

    private double ViewportMetric(string name)
    {
        var viewport = layout?.GetViewportRect() ?? (0, 0, 1024, 768);
        return name switch
        {
            "innerWidth" => viewport.Item3,
            "innerHeight" => viewport.Item4,
            "scrollX" or "pageXOffset" => viewport.Item1,
            "scrollY" or "pageYOffset" => viewport.Item2,
            _ => 0,
        };
    }

    private RectD ViewportRectD() =>
        layout?.GetViewportRect() is { } v ? new RectD(v.X, v.Y, v.Width, v.Height) : new RectD(0, 0, 1024, 768);

    /// <summary>Rect-shaped layout answers (slice 111): genuine
    /// DOMRect instances built through the captured original
    /// constructor, so `instanceof DOMRect` holds. The plain-object
    /// shape below is only the fallback when geometry setup
    /// failed; it preserves the same numeric properties.</summary>
    private IntPtr MakeRectObject(RectD rect)
    {
        if (domRectCtor != IntPtr.Zero)
        {
            var args = new[]
            {
                JSValueMakeNumber(context, rect.X),
                JSValueMakeNumber(context, rect.Y),
                JSValueMakeNumber(context, rect.Width),
                JSValueMakeNumber(context, rect.Height),
            };
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * args.Length);
            try
            {
                Marshal.Copy(args, 0, buffer, args.Length);
                var obj = JSObjectCallAsConstructor(context, domRectCtor, (nuint)args.Length, buffer, out var exception);
                if (exception == IntPtr.Zero && obj != IntPtr.Zero) return obj;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return MakePlainRectObject(rect);
    }

    private IntPtr MakePlainRectObject(RectD rect)
    {
        var obj = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "x", JSValueMakeNumber(context, rect.X));
        SetProp(obj, "y", JSValueMakeNumber(context, rect.Y));
        SetProp(obj, "width", JSValueMakeNumber(context, rect.Width));
        SetProp(obj, "height", JSValueMakeNumber(context, rect.Height));
        SetProp(obj, "top", JSValueMakeNumber(context, rect.Y));
        SetProp(obj, "left", JSValueMakeNumber(context, rect.X));
        SetProp(obj, "right", JSValueMakeNumber(context, rect.Right));
        SetProp(obj, "bottom", JSValueMakeNumber(context, rect.Bottom));
        return obj;
    }

    /// <summary>The element's client rect: its document-space
    /// border box shifted into viewport coordinates.</summary>
    private RectD ClientRectOf(BrowserDocument.Node node)
    {
        var viewport = ViewportRectD();
        return layout?.GetBorderBoxRect(node.Id) is { } r
            ? new RectD(r.X - viewport.X, r.Y - viewport.Y, r.Width, r.Height)
            : new RectD(0, 0, 0, 0);
    }

    private static IntPtr CallGetBoundingClientRect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        return target is null ? JSValueMakeUndefined(ctx) : target.Bindings.MakeRectObject(target.Bindings.ClientRectOf(target.Node));
    }

    private static IntPtr CallGetClientRects(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null) return JSValueMakeUndefined(ctx);
        var bindings = target.Bindings;
        return bindings.layout?.GetBorderBoxRect(target.Node.Id) is null
            ? bindings.MakeArray([])
            : bindings.MakeArray([bindings.MakeRectObject(bindings.ClientRectOf(target.Node))]);
    }

    /// <summary>Document.elementFromPoint / elementsFromPoint
    /// (A3.3, new): hit-testing over the layout bridge's border
    /// boxes in viewport coordinates. Candidates are the
    /// document's light-tree elements with non-empty rects
    /// containing the point; the topmost is the LAST in document
    /// order (the paint-order approximation this subset keeps --
    /// no stacking-context resolution). Without a layout bridge
    /// every rect is zero and the answer is honestly empty: null
    /// and [] respectively. Shadow content is not a candidate;
    /// its host is, which is the retargeted answer.</summary>
    private List<BrowserDocument.Node> ElementsFromPoint(double x, double y)
    {
        var hits = new List<BrowserDocument.Node>();
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            var rect = ClientRectOf(node);
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            if (x >= rect.X && x < rect.X + rect.Width && y >= rect.Y && y < rect.Y + rect.Height) hits.Add(node);
        }
        hits.Reverse();
        return hits;
    }

    private IntPtr CallElementFromPoint(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var x = count >= 1 ? JSValueToNumber(ctx, ReadArg(arguments, 0), out _) : 0;
        var y = count >= 2 ? JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : 0;
        var hits = ElementsFromPoint(x, y);
        return hits.Count == 0 ? JSValueMakeNull(ctx) : WrapNode(hits[0]);
    }

    private IntPtr CallElementsFromPoint(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var x = count >= 1 ? JSValueToNumber(ctx, ReadArg(arguments, 0), out _) : 0;
        var y = count >= 2 ? JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : 0;
        return MakeArray(ElementsFromPoint(x, y).Select(n => WrapNode(n)).ToArray());
    }

    // ---- observers ----

    private IntPtr MakeIntersectionObserverObject(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length < 1 || !JSObjectIsFunction(ctx, args[0]))
        {
            exception = MakeNamedError("TypeError", "IntersectionObserver requires a callback.");
            return JSValueMakeUndefined(ctx);
        }
        var state = new IntersectionObserverState { Bindings = this, Callback = args[0], Self = IntPtr.Zero };
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var options = args[1];
            var root = GetNamedProp(ctx, options, "root");
            if (root != IntPtr.Zero && !JSValueIsUndefined(ctx, root) && !JSValueIsNull(ctx, root))
                state.Root = TargetOf(root)?.Node;
            var threshold = GetNamedProp(ctx, options, "threshold");
            if (threshold != IntPtr.Zero && !JSValueIsUndefined(ctx, threshold))
            {
                var values = new List<double>();
                if (JSValueIsNumber(ctx, threshold)) values.Add(JSValueToNumber(ctx, threshold, out _));
                else if (JSValueIsObject(ctx, threshold))
                {
                    var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, threshold, "length"), out _);
                    for (int i = 0; i < length; i++) values.Add(JSValueToNumber(ctx, JSObjectGetPropertyAtIndex(ctx, threshold, (uint)i, out _), out _));
                }
                if (values.Count > 0)
                {
                    if (values.Any(v => v < 0 || v > 1))
                    {
                        exception = MakeNamedError("RangeError", "IntersectionObserver thresholds must be between 0 and 1.");
                        return JSValueMakeUndefined(ctx);
                    }
                    state.Thresholds = values.OrderBy(v => v).ToArray();
                }
            }
            var margin = GetNamedProp(ctx, options, "rootMargin");
            if (margin != IntPtr.Zero && JSValueIsString(ctx, margin))
                state.Margins = ParseRootMargin(ToManagedString(ctx, margin));
        }
        JSValueProtect(ctx, state.Callback);
        var obj = JSObjectMake(ctx, intersectionObserverClass, GCHandle.ToIntPtr(GCHandle.Alloc(new IntersectionObserverHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        intersectionObservers.Add(state);
        return obj;
    }

    private static (double Value, bool Percent)[] ParseRootMargin(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        (double, bool) One(string part) =>
            part.EndsWith('%') && double.TryParse(part[..^1], out var pct) ? (pct, true)
            : part.EndsWith("px", StringComparison.OrdinalIgnoreCase) && double.TryParse(part[..^2], out var px) ? (px, false)
            : (0, false);
        var values = parts.Select(One).ToArray();
        return values.Length switch
        {
            1 => [values[0], values[0], values[0], values[0]],
            2 => [values[0], values[1], values[0], values[1]],
            3 => [values[0], values[1], values[2], values[1]],
            >= 4 => values[..4],
            _ => [(0, false), (0, false), (0, false), (0, false)],
        };
    }

    private IntPtr MakeResizeObserverObject(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 1 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var state = new ResizeObserverState { Bindings = this, Callback = args[0], Self = IntPtr.Zero };
        JSValueProtect(ctx, state.Callback);
        var obj = JSObjectMake(ctx, resizeObserverClass, GCHandle.ToIntPtr(GCHandle.Alloc(new ResizeObserverHolder(state))));
        state.Self = obj;
        JSValueProtect(ctx, obj);
        resizeObservers.Add(state);
        return obj;
    }

    private static IntersectionObserverState? IoOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as IntersectionObserverHolder)?.State;
    }

    private static ResizeObserverState? RoOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as ResizeObserverHolder)?.State;
    }

    private static IntPtr CallIoObserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (IoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
        {
            state.Targets[target.Node.Id] = new ObservedTarget { Node = target.Node, Wrapper = ReadArg(arguments, 0) };
            state.Bindings.scheduler.Post(() => state.Bindings.NotifyLayoutChanged());
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIoUnobserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (IoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
            state.Targets.Remove(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIoDisconnect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        IoOf(thisObject)?.Targets.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIoTakeRecords(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return IoOf(thisObject) is { } state ? state.Bindings.MakeArray([]) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoObserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
        {
            state.Targets[target.Node.Id] = new ObservedTarget { Node = target.Node, Wrapper = ReadArg(arguments, 0) };
            state.Bindings.scheduler.Post(() => state.Bindings.NotifyLayoutChanged());
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoUnobserve(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RoOf(thisObject) is { } state && count >= 1 && TargetOf(ReadArg(arguments, 0)) is { } target)
            state.Targets.Remove(target.Node.Id);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoDisconnect(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        RoOf(thisObject)?.Targets.Clear();
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRoTakeRecords(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return RoOf(thisObject) is { } state ? state.Bindings.MakeArray([]) : JSValueMakeUndefined(ctx);
    }

    /// <summary>Recomputes every live observer against the current
    /// snapshot and delivers the changes. Runs on the engine's
    /// task queue (observe posts one; the view queues one after
    /// each new layout and each scroll change).</summary>
    internal void NotifyLayoutChanged()
    {
        if (disposed) return;
        foreach (var state in intersectionObservers.ToArray()) DeliverIntersection(state);
        foreach (var state in resizeObservers.ToArray()) DeliverResize(state);
        DeliverMediaQueryChanges();
    }

    private void InvokeObserverCallback(IntPtr callback, IntPtr observerSelf, List<IntPtr> entries)
    {
        var args = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(args, MakeArray(entries.ToArray()));
            Marshal.WriteIntPtr(args, IntPtr.Size, observerSelf);
            JSObjectCallAsFunction(context, callback, JSContextGetGlobalObject(context), 2, args, out var ex);
            if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void DeliverIntersection(IntersectionObserverState state)
    {
        if (state.Targets.Count == 0) return;
        var root = state.Root is { } rootNode
            ? (layout?.GetBorderBoxRect(rootNode.Id) is { } rr ? new RectD(rr.X, rr.Y, rr.Width, rr.Height) : new RectD(0, 0, 0, 0))
            : ViewportRectD();
        double Margin((double Value, bool Percent) margin, double basis) => margin.Percent ? margin.Value * basis / 100.0 : margin.Value;
        var expanded = new RectD(
            root.X - Margin(state.Margins[3], root.Width),
            root.Y - Margin(state.Margins[0], root.Height),
            root.Width + Margin(state.Margins[3], root.Width) + Margin(state.Margins[1], root.Width),
            root.Height + Margin(state.Margins[0], root.Height) + Margin(state.Margins[2], root.Height));
        var viewport = ViewportRectD();
        var entries = new List<IntPtr>();
        foreach (var target in state.Targets.Values)
        {
            var doc = layout?.GetBorderBoxRect(target.Node.Id) is { } r ? new RectD(r.X, r.Y, r.Width, r.Height) : new RectD(0, 0, 0, 0);
            var ix = Math.Max(doc.X, expanded.X);
            var iy = Math.Max(doc.Y, expanded.Y);
            var iw = Math.Min(doc.Right, expanded.Right) - ix;
            var ih = Math.Min(doc.Bottom, expanded.Bottom) - iy;
            var isIntersecting = iw >= 0 && ih >= 0 && (iw > 0 && ih > 0 || doc.Width * doc.Height == 0);
            if (!isIntersecting) { iw = 0; ih = 0; }
            var area = doc.Width * doc.Height;
            var ratio = area > 0 ? Math.Clamp(iw * ih / area, 0, 1) : isIntersecting ? 1 : 0;
            var bucket = isIntersecting ? state.Thresholds.Count(t => ratio >= t) : -1;
            var signature = bucket.ToString();
            if (target.Delivered && target.Signature == signature) continue;
            target.Delivered = true;
            target.Signature = signature;
            var entry = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(entry, "target", target.Wrapper);
            SetProp(entry, "boundingClientRect", MakeRectObject(new RectD(doc.X - viewport.X, doc.Y - viewport.Y, doc.Width, doc.Height)));
            SetProp(entry, "rootBounds", MakeRectObject(new RectD(expanded.X - viewport.X, expanded.Y - viewport.Y, expanded.Width, expanded.Height)));
            SetProp(entry, "intersectionRect", MakeRectObject(isIntersecting ? new RectD(ix - viewport.X, iy - viewport.Y, iw, ih) : new RectD(0, 0, 0, 0)));
            SetProp(entry, "isIntersecting", JSValueMakeBoolean(context, isIntersecting));
            SetProp(entry, "intersectionRatio", JSValueMakeNumber(context, ratio));
            SetProp(entry, "time", JSValueMakeNumber(context, clock.Elapsed.TotalMilliseconds));
            entries.Add(entry);
        }
        if (entries.Count > 0) InvokeObserverCallback(state.Callback, state.Self, entries);
    }

    private void DeliverResize(ResizeObserverState state)
    {
        if (state.Targets.Count == 0) return;
        var entries = new List<IntPtr>();
        foreach (var target in state.Targets.Values)
        {
            var size = layout?.GetBorderBoxRect(target.Node.Id);
            var width = size?.Width ?? 0;
            var height = size?.Height ?? 0;
            if (target.Delivered && target.Width == width && target.Height == height) continue;
            target.Delivered = true;
            target.Width = width;
            target.Height = height;
            var entry = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(entry, "target", target.Wrapper);
            var contentRect = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(contentRect, "x", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "y", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "width", JSValueMakeNumber(context, width));
            SetProp(contentRect, "height", JSValueMakeNumber(context, height));
            SetProp(contentRect, "top", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "left", JSValueMakeNumber(context, 0));
            SetProp(contentRect, "right", JSValueMakeNumber(context, width));
            SetProp(contentRect, "bottom", JSValueMakeNumber(context, height));
            SetProp(entry, "contentRect", contentRect);
            var boxSize = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(boxSize, "inlineSize", JSValueMakeNumber(context, width));
            SetProp(boxSize, "blockSize", JSValueMakeNumber(context, height));
            SetProp(entry, "borderBoxSize", MakeArray([boxSize]));
            SetProp(entry, "contentBoxSize", MakeArray([boxSize]));
            entries.Add(entry);
        }
        if (entries.Count > 0) InvokeObserverCallback(state.Callback, state.Self, entries);
    }

    // ---- window.postMessage (API programme, slice 6) ------------------
    //
    // Same-realm staging of the §7 messaging work: a window can
    // post to itself, delivered as a task with a message event
    // (data through the same JSON serialization as history state,
    // origin set to this page's serialized origin, source the
    // window). Cross-frame delivery waits on the frame-realm
    // design recorded in the iframe pilot: child realms live in
    // separate JavaScriptCore context groups today, so there is
    // no shared heap to deliver into.

    private string SerializedOrigin()
    {
        if (navigation?.CurrentUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            return $"{uri.Scheme}://{uri.Authority}";
        return "null";
    }

    private IntPtr PostMessage(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var dataJson = JsonStringify(ctx, args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx), out var serError);
        if (serError != IntPtr.Zero) { exception = serError; return JSValueMakeUndefined(ctx); }
        string? targetOrigin = null;
        if (args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]))
        {
            if (JSValueIsObject(ctx, args[1]))
            {
                var prop = GetNamedProp(ctx, args[1], "targetOrigin");
                if (prop != IntPtr.Zero && !JSValueIsUndefined(ctx, prop)) targetOrigin = ToManagedString(ctx, prop);
            }
            else targetOrigin = ToManagedString(ctx, args[1]);
        }
        var origin = SerializedOrigin();
        if (targetOrigin is not (null or "*" or "/"))
        {
            if (!Uri.TryCreate(targetOrigin, UriKind.Absolute, out var targetUri) || targetUri.Scheme is not ("http" or "https"))
            {
                exception = MakeNamedError("SyntaxError", $"'{targetOrigin}' is not a valid target origin.");
                return JSValueMakeUndefined(ctx);
            }
            if ($"{targetUri.Scheme}://{targetUri.Authority}" != origin) return JSValueMakeUndefined(ctx); // addressed elsewhere: not delivered
        }
        scheduler.Post(() => DispatchMessageEvent(dataJson, origin));
        return JSValueMakeUndefined(ctx);
    }

    private void DispatchMessageEvent(string? dataJson, string origin)
    {
        if (disposed) return;
        if (!listeners.TryGetValue(WindowListenerKey, out var byType) || !byType.TryGetValue("message", out var list) || list.Count == 0) return;
        var state = new EventState { Type = "message", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this, Phase = 2 };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        SetProp(eventObject, "data", dataJson is null ? JSValueMakeNull(context) : JsonParse(context, dataJson));
        SetProp(eventObject, "origin", MakeString(context, origin));
        SetProp(eventObject, "source", JSContextGetGlobalObject(context));
        DeliverToWindowListeners(state, eventObject, list);
    }


    // ---- Phase 8 (YouTube parity, DOM-bindings cluster) -------------------
    // requestAnimationFrame, performance.timing, NodeFilter /
    // TreeWalker / NodeIterator, MessageChannel / MessagePort.

    private IntPtr timingClass;
    private IntPtr timingObject;
    private static readonly GetPropertyCallback getTimingField = GetTimingField;

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] TimingValues() =>
    [
        ("navigationStart", getTimingField, null, 2),
        ("unloadEventStart", getTimingField, null, 2),
        ("unloadEventEnd", getTimingField, null, 2),
        ("redirectStart", getTimingField, null, 2),
        ("redirectEnd", getTimingField, null, 2),
        ("fetchStart", getTimingField, null, 2),
        ("domainLookupStart", getTimingField, null, 2),
        ("domainLookupEnd", getTimingField, null, 2),
        ("connectStart", getTimingField, null, 2),
        ("connectEnd", getTimingField, null, 2),
        ("secureConnectionStart", getTimingField, null, 2),
        ("requestStart", getTimingField, null, 2),
        ("responseStart", getTimingField, null, 2),
        ("responseEnd", getTimingField, null, 2),
        ("domLoading", getTimingField, null, 2),
        ("domInteractive", getTimingField, null, 2),
        ("domContentLoadedEventStart", getTimingField, null, 2),
        ("domContentLoadedEventEnd", getTimingField, null, 2),
        ("domComplete", getTimingField, null, 2),
        ("loadEventStart", getTimingField, null, 2),
        ("loadEventEnd", getTimingField, null, 2)
    ];

    /// <summary>One PerformanceTiming field, read live from the
    /// navigation bridge's snapshot (the view's real stage
    /// milestones). Fields the pipeline does not produce read 0
    /// from the snapshot itself - nothing is fabricated here.</summary>
    private static IntPtr GetTimingField(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings is null) return JSValueMakeNumber(ctx, 0);
        var t = bindings.navigation?.Timing;
        double value = FromName(propertyName) switch
        {
            "navigationStart" => t?.NavigationStart ?? bindings.timeOriginMs,
            "unloadEventStart" => t?.UnloadEventStart ?? 0,
            "unloadEventEnd" => t?.UnloadEventEnd ?? 0,
            "redirectStart" => t?.RedirectStart ?? 0,
            "redirectEnd" => t?.RedirectEnd ?? 0,
            "fetchStart" => t?.FetchStart ?? 0,
            "domainLookupStart" => t?.DomainLookupStart ?? 0,
            "domainLookupEnd" => t?.DomainLookupEnd ?? 0,
            "connectStart" => t?.ConnectStart ?? 0,
            "connectEnd" => t?.ConnectEnd ?? 0,
            "secureConnectionStart" => t?.SecureConnectionStart ?? 0,
            "requestStart" => t?.RequestStart ?? 0,
            "responseStart" => t?.ResponseStart ?? 0,
            "responseEnd" => t?.ResponseEnd ?? 0,
            "domLoading" => t?.DomLoading ?? 0,
            "domInteractive" => t?.DomInteractive ?? 0,
            "domContentLoadedEventStart" => t?.DomContentLoadedEventStart ?? 0,
            "domContentLoadedEventEnd" => t?.DomContentLoadedEventEnd ?? 0,
            "domComplete" => t?.DomComplete ?? 0,
            "loadEventStart" => t?.LoadEventStart ?? 0,
            "loadEventEnd" => t?.LoadEventEnd ?? 0,
            _ => 0
        };
        return JSValueMakeNumber(ctx, value);
    }

    // ---- requestAnimationFrame -------------------------------------------
    // Callbacks are page tasks on the execution owner (posted to
    // the scheduler, never invoked from the registration call).
    // The frame itself is driven by the host's presentation
    // pulse: the animation bridge (IAnimationBridge.RequestFrame)
    // fires once per presentation, the same cadence that samples
    // CSS/WAAPI animations, and the timestamp is that clock's
    // current time. Without a host bridge (engine-only contexts)
    // the frame falls back to a 16 ms scheduler timer - the
    // existing timer machinery, not a second clock. Callbacks
    // registered during a frame run at the next frame.
    private readonly Dictionary<int, IntPtr> rafCallbacks = new();
    private int nextRafId;
    private bool rafFrameRequested;

    private IntPtr RequestAnimationFrame(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeNumber(ctx, 0);
        var function = args[0];
        JSValueProtect(context, function);
        var id = ++nextRafId;
        rafCallbacks[id] = function;
        if (!rafFrameRequested)
        {
            rafFrameRequested = true;
            if (animations is not null) animations.RequestFrame(() => scheduler.Post(DeliverRafCallbacks));
            else scheduler.Schedule(DeliverRafCallbacks, TimeSpan.FromMilliseconds(16));
        }
        return JSValueMakeNumber(ctx, id);
    }

    private IntPtr CancelAnimationFrame(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length > 0)
        {
            var id = (int)JSValueToNumber(ctx, args[0], out _);
            if (rafCallbacks.Remove(id, out var function)) JSValueUnprotect(context, function);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void DeliverRafCallbacks()
    {
        rafFrameRequested = false;
        if (disposed) { rafCallbacks.Clear(); return; }
        if (rafCallbacks.Count == 0) return;
        var due = rafCallbacks.OrderBy(kv => kv.Key).ToList();
        rafCallbacks.Clear();
        var timestamp = animations?.NowMilliseconds ?? clock.Elapsed.TotalMilliseconds;
        foreach (var (id, function) in due)
        {
            var argv = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(argv, JSValueMakeNumber(context, timestamp));
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), 1, argv, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"requestAnimationFrame {id}: {ToManagedString(context, ex)}");
            }
            finally
            {
                Marshal.FreeHGlobal(argv);
                JSValueUnprotect(context, function);
            }
        }
    }

    /// <summary>The one host primitive the script-side messaging
    /// surface needs: queue a page task (an owner task, so delivery
    /// is never synchronous) that invokes the given function with
    /// no arguments. A retired document's queued functions are
    /// dropped, never called.</summary>
    private IntPtr PostHostTask(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var function = args[0];
        JSValueProtect(context, function);
        scheduler.Post(() =>
        {
            try
            {
                if (disposed) return;
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), 0, IntPtr.Zero, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"host task: {ToManagedString(context, ex)}");
            }
            finally { JSValueUnprotect(context, function); }
        });
        return JSValueMakeUndefined(ctx);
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

    private const string TraversalSetupSource = @"(function (doc) {
  var ACCEPT = 1, REJECT = 2, SKIP = 3;
  var SHOW = {
    SHOW_ALL: 4294967295, SHOW_ELEMENT: 1, SHOW_ATTRIBUTE: 2, SHOW_TEXT: 4,
    SHOW_CDATA_SECTION: 8, SHOW_ENTITY_REFERENCE: 16, SHOW_ENTITY: 32,
    SHOW_PROCESSING_INSTRUCTION: 64, SHOW_COMMENT: 128, SHOW_DOCUMENT: 256,
    SHOW_DOCUMENT_TYPE: 512, SHOW_DOCUMENT_FRAGMENT: 1024, SHOW_NOTATION: 2048
  };
  var NodeFilter = { FILTER_ACCEPT: ACCEPT, FILTER_REJECT: REJECT, FILTER_SKIP: SKIP };
  for (var k in SHOW) NodeFilter[k] = SHOW[k];
  globalThis.NodeFilter = NodeFilter;
  function constants() { var o = { FILTER_ACCEPT: ACCEPT, FILTER_REJECT: REJECT, FILTER_SKIP: SKIP }; for (var k in SHOW) o[k] = SHOW[k]; return o; }
  function filterValue(filter, node) {
    if (filter === null || filter === undefined) return ACCEPT;
    var r = (typeof filter === 'function') ? filter(node) : filter.acceptNode(node);
    if (r === REJECT) return REJECT;
    if (r === SKIP) return SKIP;
    return ACCEPT;
  }
  function shown(node, whatToShow) { return (whatToShow & (1 << (node.nodeType - 1))) !== 0; }
  function walkerResult(node, whatToShow, filter) {
    var r = filterValue(filter, node);
    if (r === REJECT) return REJECT;
    if (!shown(node, whatToShow)) return SKIP;
    return r;
  }
  function successorAfterSubtree(node, root) {
    var n = node;
    while (n !== root) {
      if (n.nextSibling) return n.nextSibling;
      n = n.parentNode;
      if (!n) return null;
    }
    return null;
  }
  function successor(node, root) {
    if (node.firstChild) return node.firstChild;
    var n = node;
    while (n !== root) {
      if (n.nextSibling) return n.nextSibling;
      n = n.parentNode;
      if (!n) return null;
    }
    return null;
  }
  function predecessor(node, root) {
    if (node === root) return null;
    if (node.previousSibling) {
      var n = node.previousSibling;
      while (n.lastChild) n = n.lastChild;
      return n;
    }
    return node.parentNode;
  }
  function boundedSuccessor(node, bound) {
    var n = node;
    while (n !== bound) {
      if (n.nextSibling) return n.nextSibling;
      n = n.parentNode;
      if (!n) return null;
    }
    return null;
  }
  function boundedPredecessor(node, bound) {
    var n = node;
    while (n !== bound) {
      if (n.previousSibling) { var s = n.previousSibling; while (s.lastChild) s = s.lastChild; return s; }
      n = n.parentNode;
      if (!n) return null;
    }
    return null;
  }
  function makeWalker(root, whatToShow, filter) {
    var w = constants();
    w.root = root; w.whatToShow = whatToShow >>> 0; w.filter = filter; w.currentNode = root; w._started = false;
    w.nextNode = function () {
      var candidate = !w._started ? (w._started = true, w.root) : successor(w.currentNode, w.root);
      while (candidate) {
        var r = walkerResult(candidate, w.whatToShow, w.filter);
        if (r === ACCEPT) { w.currentNode = candidate; return candidate; }
        if (r === REJECT) { candidate = successorAfterSubtree(candidate, w.root); continue; }
        if (r === SKIP && candidate.firstChild) { candidate = candidate.firstChild; continue; }
        candidate = successor(candidate, w.root);
      }
      return null;
    };
    w.previousNode = function () {
      var candidate = predecessor(w.currentNode, w.root);
      while (candidate) {
        var r = walkerResult(candidate, w.whatToShow, w.filter);
        if (r === ACCEPT) { w.currentNode = candidate; return candidate; }
        candidate = predecessor(candidate, w.root);
      }
      return null;
    };
    w.parentNode = function () {
      if (w.currentNode === w.root) return null;
      var n = w.currentNode.parentNode;
      while (n) {
        if (walkerResult(n, w.whatToShow, w.filter) === ACCEPT) { w.currentNode = n; return n; }
        if (n === w.root) return null;
        n = n.parentNode;
      }
      return null;
    };
    w.firstChild = function () {
      var candidate = w.currentNode.firstChild;
      while (candidate) {
        var r = walkerResult(candidate, w.whatToShow, w.filter);
        if (r === ACCEPT) { w.currentNode = candidate; return candidate; }
        if (r === SKIP && candidate.firstChild) { candidate = candidate.firstChild; continue; }
        candidate = boundedSuccessor(candidate, w.currentNode);
      }
      return null;
    };
    w.lastChild = function () {
      var candidate = w.currentNode.lastChild;
      while (candidate) {
        var r = walkerResult(candidate, w.whatToShow, w.filter);
        if (r === ACCEPT) { w.currentNode = candidate; return candidate; }
        if (r === SKIP && candidate.lastChild) { candidate = candidate.lastChild; continue; }
        candidate = boundedPredecessor(candidate, w.currentNode);
      }
      return null;
    };
    w.nextSibling = function () {
      var candidate = w.currentNode.nextSibling;
      while (candidate) {
        var r = walkerResult(candidate, w.whatToShow, w.filter);
        if (r === ACCEPT) { w.currentNode = candidate; return candidate; }
        if (r === SKIP && candidate.firstChild) {
          var inner = w2firstAccepted(candidate, w);
          if (inner) return inner;
        }
        candidate = candidate.nextSibling;
      }
      return null;
    };
    w.previousSibling = function () {
      var candidate = w.currentNode.previousSibling;
      while (candidate) {
        var r = walkerResult(candidate, w.whatToShow, w.filter);
        if (r === ACCEPT) { w.currentNode = candidate; return candidate; }
        candidate = candidate.previousSibling;
      }
      return null;
    };
    function w2firstAccepted(node, walker) {
      var saved = walker.currentNode;
      walker.currentNode = node;
      var found = walker.firstChild();
      if (!found) walker.currentNode = saved;
      return found;
    }
    return w;
  }
  function makeIterator(root, whatToShow, filter) {
    var it = constants();
    it.root = root; it.whatToShow = whatToShow >>> 0; it.filter = filter;
    it.referenceNode = root; it.pointerBeforeReferenceNode = true;
    function iterAccept(node) {
      if (!shown(node, it.whatToShow)) return false;
      return filterValue(it.filter, node) === ACCEPT;
    }
    it.nextNode = function () {
      var candidate = it.pointerBeforeReferenceNode ? it.referenceNode : successor(it.referenceNode, it.root);
      while (candidate) {
        if (iterAccept(candidate)) { it.referenceNode = candidate; it.pointerBeforeReferenceNode = false; return candidate; }
        candidate = successor(candidate, it.root);
      }
      return null;
    };
    it.previousNode = function () {
      var candidate = predecessor(it.referenceNode, it.root);
      while (candidate) {
        if (iterAccept(candidate)) { it.referenceNode = candidate; it.pointerBeforeReferenceNode = true; return candidate; }
        candidate = predecessor(candidate, it.root);
      }
      return null;
    };
    it.detach = function () {};
    return it;
  }
  globalThis.TreeWalker = constants();
  globalThis.NodeIterator = constants();
  doc.createTreeWalker = function (root, whatToShow, filter) {
    if (!root) throw new TypeError('createTreeWalker requires a root node.');
    return makeWalker(root, whatToShow === undefined ? 4294967295 : whatToShow, filter === undefined ? null : filter);
  };
  doc.createNodeIterator = function (root, whatToShow, filter) {
    if (!root) throw new TypeError('createNodeIterator requires a root node.');
    return makeIterator(root, whatToShow === undefined ? 4294967295 : whatToShow, filter === undefined ? null : filter);
  };
})";

    // ---- MessageChannel / MessagePort -------------------------------------
    // Entangled port pairs in script over the one host primitive
    // (__nctPostTask): postMessage clones through the realm's
    // structuredClone (so cycles raise DataCloneError, exactly
    // the structured-clone path) and delivery is a page task -
    // never synchronous. Messages posted before start() queue on
    // the receiving port; assigning onmessage implicitly starts
    // the port; a closed port drops its queue and delivers
    // nothing further.
    private void InstallMessageChannel()
    {
        var installer = EvaluateFunction(MessageChannelSetupSource);
        if (installer == IntPtr.Zero) return;
        JSObjectCallAsFunction(context, installer, JSContextGetGlobalObject(context), 0, IntPtr.Zero, out _);
    }

    private const string MessageChannelSetupSource = @"(function () {
  function MessagePort() {
    this._other = null;
    this._queue = [];
    this._started = false;
    this._closed = false;
    this._listeners = [];
    this._onmessage = null;
  }
  MessagePort.prototype.postMessage = function (data) {
    if (this._closed) return;
    var other = this._other;
    if (!other || other._closed) return;
    var cloned = structuredClone(data);
    other._receive(cloned);
  };
  MessagePort.prototype._receive = function (data) {
    if (this._closed) return;
    if (this._started) {
      var self = this;
      __nctPostTask(function () { self._dispatch(data); });
    } else {
      this._queue.push(data);
    }
  };
  MessagePort.prototype._dispatch = function (data) {
    if (this._closed) return;
    var event = { type: 'message', data: data, origin: '', source: null, ports: [], target: this, currentTarget: this, bubbles: false, cancelable: false, timeStamp: 0 };
    if (typeof this._onmessage === 'function') this._onmessage.call(this, event);
    var listeners = this._listeners.slice();
    for (var i = 0; i < listeners.length; i++) listeners[i].call(this, event);
  };
  MessagePort.prototype.start = function () {
    if (this._closed || this._started) return;
    this._started = true;
    var pending = this._queue;
    this._queue = [];
    var self = this;
    for (var i = 0; i < pending.length; i++) {
      (function (d) { __nctPostTask(function () { self._dispatch(d); }); })(pending[i]);
    }
  };
  MessagePort.prototype.close = function () {
    this._closed = true;
    this._queue = [];
  };
  MessagePort.prototype.addEventListener = function (type, listener) {
    if (type === 'message' && typeof listener === 'function') this._listeners.push(listener);
  };
  MessagePort.prototype.removeEventListener = function (type, listener) {
    if (type !== 'message') return;
    var i = this._listeners.indexOf(listener);
    if (i >= 0) this._listeners.splice(i, 1);
  };
  MessagePort.prototype.dispatchEvent = function () { return true; };
  Object.defineProperty(MessagePort.prototype, 'onmessage', {
    get: function () { return this._onmessage; },
    set: function (fn) {
      this._onmessage = (typeof fn === 'function') ? fn : null;
      if (this._onmessage) this.start();
    },
    enumerable: true, configurable: true
  });
  function MessageChannel() {
    var a = new MessagePort();
    var b = new MessagePort();
    a._other = b;
    b._other = a;
    this.port1 = a;
    this.port2 = b;
  }
  globalThis.MessagePort = MessagePort;
  globalThis.MessageChannel = MessageChannel;
})";

    // ---- helpers ----------------------------------------------------------------

    private static IntPtr ReadArg(IntPtr arguments, int index) => Marshal.ReadIntPtr(arguments, index * IntPtr.Size);

    private static bool Guard(IntPtr ctx, ref IntPtr exception, Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { exception = MakeString(ctx, ex.Message); return false; }
    }

    private static IntPtr MakeString(IntPtr ctx, string value)
    {
        // JSStringCreateWithUTF8CString stops at the first NUL, so
        // decoded text containing U+0000 (routine for UTF-16) takes
        // the length-aware path instead of being truncated.
        if (value.IndexOf('\0') < 0)
        {
            var jsString = JSStringCreateWithUTF8CString(value);
            var result = JSValueMakeString(ctx, jsString);
            JSStringRelease(jsString);
            return result;
        }
        var chars = new ushort[value.Length];
        for (var i = 0; i < value.Length; i++) chars[i] = value[i];
        var wide = JSStringCreateWithCharacters(chars, (nuint)chars.Length);
        var wideResult = JSValueMakeString(ctx, wide);
        JSStringRelease(wide);
        return wideResult;
    }

    private static string ToManagedString(IntPtr ctx, IntPtr value)
    {
        var copy = JSValueToStringCopy(ctx, value, out _);
        if (copy == IntPtr.Zero) return "";
        try { return Utf8FromJsString(copy); }
        finally { JSStringRelease(copy); }
    }

    /// <summary>ToManagedString, but a throwing toString (or other
    /// conversion failure) comes back in exception for exact
    /// propagation instead of degrading to an empty string.</summary>
    private static string ToManagedStringEx(IntPtr ctx, IntPtr value, out IntPtr exception)
    {
        var copy = JSValueToStringCopy(ctx, value, out exception);
        if (copy == IntPtr.Zero) return "";
        try { return Utf8FromJsString(copy); }
        finally { JSStringRelease(copy); }
    }

    /// <summary>GetNamedProp, but a throwing getter comes back in
    /// exception for exact propagation.</summary>
    private static IntPtr GetPropEx(IntPtr ctx, IntPtr obj, string name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, obj, jsName, out exception);
        JSStringRelease(jsName);
        return value;
    }

    /// <summary>Converts a JSString to a managed string at its full
    /// length. The buffer is sized from JSStringGetMaximumUTF8CStringSize:
    /// JSStringGetUTF8CString silently truncates into a too-small
    /// buffer and reports only the bytes written, so a grow-on-demand
    /// loop over its return value never grows (every string past
    /// 8191 chars arrived truncated until this was sized up front —
    /// found by the section-59 storage quota checks).</summary>
    private static string Utf8FromJsString(IntPtr jsString)
    {
        var size = JSStringGetMaximumUTF8CStringSize(jsString);
        if (size == 0) return "";
        var buffer = new byte[size];
        var length = JSStringGetUTF8CString(jsString, buffer, (nuint)buffer.Length);
        return length == 0 ? "" : Encoding.UTF8.GetString(buffer, 0, (int)length - 1);
    }

    public void Dispose()
    {
        if (disposed) return;
        foreach (var function in rafCallbacks.Values) JSValueUnprotect(context, function);
        rafCallbacks.Clear();
        if (timingObject != IntPtr.Zero) JSValueUnprotect(context, timingObject);
        TraceRej($"bindings disposed (outstanding={outstandingRejections.Count})");
        disposed = true;
        // Workstream A liveness: flip this context's native alive flag
        // before anything else, so microtasks still queued for this
        // page are discarded by their dispatcher instead of running
        // into a successor page or a torn-down context (the VM queue
        // roots them, so releasing the context alone would not stop
        // them). Also drop the uncaught-exception routing entry.
        int registeredOwner;
        lock (microtaskGate)
        {
            registeredOwner = microtaskBindings.TryGetValue(context, out var ownerRef) && ownerRef.TryGetTarget(out var owner) ? owner.InstanceId : -1;
            microtaskBindings.Remove(context);
        }
        TraceMt($"dispose: registeredOwner={(registeredOwner < 0 ? "none" : "b#" + registeredOwner)} isSelf={registeredOwner == InstanceId} -> invalidate");
        if (NativeMicrotaskAvailable) NCTJSCInvalidateMicrotaskContext(context);
        if (storage is not null && localStorageMutationHandler is not null) storage.Mutated -= localStorageMutationHandler;
        if (sessionStorage is not null && sessionStorageMutationHandler is not null) sessionStorage.Mutated -= sessionStorageMutationHandler;
        foreach (var state in canvasStates.Values)
        {
            if (state.ContextObject != IntPtr.Zero) JSValueUnprotect(context, state.ContextObject);
        }
        canvasStates.Clear();
        foreach (var proto in splicedClassPrototypes) JSValueUnprotect(context, proto);
        splicedClassPrototypes.Clear();
        foreach (var obj in wrappers.Values) JSValueUnprotect(context, obj);
        wrappers.Clear();
        foreach (var obj in classLists.Values) JSValueUnprotect(context, obj);
        classLists.Clear();
        foreach (var obj in nodeLists.Values) JSValueUnprotect(context, obj);
        nodeLists.Clear();
        foreach (var obj in liveCollections.Values) JSValueUnprotect(context, obj);
        liveCollections.Clear();
        foreach (var obj in namedNodeMaps.Values) JSValueUnprotect(context, obj);
        namedNodeMaps.Clear();
        foreach (var obj in datasets.Values) JSValueUnprotect(context, obj);
        datasets.Clear();
        foreach (var state in urlParamsStates) if (state.Wrapper != IntPtr.Zero) JSValueUnprotect(context, state.Wrapper);
        urlParamsStates.Clear();
        constructorBindings.Remove(urlCtorObject);
        constructorBindings.Remove(urlParamsCtorObject);
        constructorBindings.Remove(imageCtorObject);
        constructorBindings.Remove(mutationObserverCtorObject);
        constructorBindings.Remove(abortControllerCtorObject);
        constructorBindings.Remove(abortSignalCtorObject);
        constructorBindings.Remove(headersCtorObject);
        constructorBindings.Remove(requestCtorObject);
        constructorBindings.Remove(responseCtorObject);
        foreach (var obj in fetchObjectWrappers) JSValueUnprotect(context, obj);
        fetchObjectWrappers.Clear();
        if (fontsWrapper != IntPtr.Zero) JSValueUnprotect(context, fontsWrapper);
        fontsWrapper = IntPtr.Zero;
        foreach (var state in fontFaces.Values)
        {
            if (state.Wrapper != IntPtr.Zero) JSValueUnprotect(context, state.Wrapper);
            if (!state.Settled)
            {
                if (state.Resolve != IntPtr.Zero) JSValueUnprotect(context, state.Resolve);
                if (state.Reject != IntPtr.Zero) JSValueUnprotect(context, state.Reject);
            }
        }
        fontFaces.Clear();
        foreach (var (resolve, reject) in readyWaiters)
        {
            if (resolve != IntPtr.Zero) JSValueUnprotect(context, resolve);
            if (reject != IntPtr.Zero) JSValueUnprotect(context, reject);
        }
        readyWaiters.Clear();
        if (fontFaceCtorObject != IntPtr.Zero) constructorBindings.Remove(fontFaceCtorObject);
        fontFaceCtorObject = IntPtr.Zero;
        foreach (var ctor in new[] { domPointReadOnlyCtor, domPointCtor, domRectReadOnlyCtor, domRectCtor, domQuadCtor, domMatrixReadOnlyCtor, domMatrixCtor })
            if (ctor != IntPtr.Zero) JSValueUnprotect(context, ctor);
        domPointReadOnlyCtor = domPointCtor = domRectReadOnlyCtor = domRectCtor = domQuadCtor = domMatrixReadOnlyCtor = domMatrixCtor = IntPtr.Zero;
        foreach (var byType in listeners.Values) foreach (var list in byType.Values) foreach (var entry in list) JSValueUnprotect(context, entry.Function);
        listeners.Clear();
        foreach (var id in timerCallbacks.Keys.ToArray()) { scheduler.Cancel(id); ReleaseTimerCallback(id); }
        timerCallbacks.Clear();
        foreach (var obj in hostFunctionObjects) JSValueUnprotect(context, obj);
        hostFunctionObjects.Clear();
        foreach (var state in abortSignals)
        {
            JSValueUnprotect(context, state.Wrapper);
            if (state.Reason != IntPtr.Zero) JSValueUnprotect(context, state.Reason);
            if (state.OnAbort != IntPtr.Zero) JSValueUnprotect(context, state.OnAbort);
            foreach (var (callback, _) in state.Listeners) JSValueUnprotect(context, callback);
        }
        abortSignals.Clear();
        document.Mutated -= OnDocumentMutated;
        document.Mutated -= OnDocumentMutatedForCustomElements;
        document.Mutated -= OnDocumentMutatedForScripts;
        foreach (var definition in customElementRegistry.Values)
            if (definition.Ctor != IntPtr.Zero) JSValueUnprotect(context, definition.Ctor);
        customElementRegistry.Clear();
        customizedElements.Clear();
        foreach (var waiter in whenDefinedWaiters.Values.SelectMany(list => list))
        {
            if (waiter.Resolve != IntPtr.Zero) JSValueUnprotect(context, waiter.Resolve);
            if (waiter.Reject != IntPtr.Zero) JSValueUnprotect(context, waiter.Reject);
        }
        whenDefinedWaiters.Clear();
        foreach (var state in mutationObservers)
        {
            if (state.Wrapper != IntPtr.Zero) JSValueUnprotect(context, state.Wrapper);
            if (state.Callback != IntPtr.Zero) JSValueUnprotect(context, state.Callback);
        }
        mutationObservers.Clear();
        foreach (var call in fetchCalls)
        {
            if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
            if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
        }
        fetchCalls.Clear();
        // queueMicrotaskFunction is a host function: hostFunctionObjects
        // above already unprotected it. Only clear the field here.
        queueMicrotaskFunction = IntPtr.Zero;
        if (blobSeqHelper != IntPtr.Zero) { JSValueUnprotect(context, blobSeqHelper); blobSeqHelper = IntPtr.Zero; }
        if (blobClass != IntPtr.Zero) JSClassRelease(blobClass);
        if (fileClass != IntPtr.Zero) JSClassRelease(fileClass);
        if (locationObject != IntPtr.Zero) { JSValueUnprotect(context, locationObject); locationObject = IntPtr.Zero; }
        // Workstream B teardown: pending notification tasks are
        // cancelled by the scheduler's own disposal; release the
        // temporary protects they held, drop the weak outstanding
        // markers, and release constructor-held event values.
        foreach (var (p, r) in pendingRejectionProtects)
        {
            if (p != IntPtr.Zero) JSValueUnprotect(context, p);
            if (r != IntPtr.Zero) JSValueUnprotect(context, r);
        }
        pendingRejectionProtects.Clear();
        outstandingRejections.Clear();
        dispatchingRejections.Clear();
        handledDuringDispatch.Clear();
        // The authoritative WeakSet and its captured methods were
        // protected at install; release them with the context. The
        // WeakSet itself roots nothing (weak membership), so no
        // reported promise is retained by this teardown path.
        foreach (var value in new[] { outstandingWeakSet, weakSetAddFn, weakSetHasFn, weakSetDeleteFn })
            if (value != IntPtr.Zero) JSValueUnprotect(context, value);
        outstandingWeakSet = weakSetAddFn = weakSetHasFn = weakSetDeleteFn = IntPtr.Zero;
        foreach (var (p, r) in constructedRejectionValues)
        {
            if (p != IntPtr.Zero) JSValueUnprotect(context, p);
            if (r != IntPtr.Zero) JSValueUnprotect(context, r);
        }
        constructedRejectionValues.Clear();
        windowHandlerProps.Clear();
        if (descriptorFixupHelper != IntPtr.Zero) { JSValueUnprotect(context, descriptorFixupHelper); descriptorFixupHelper = IntPtr.Zero; }
        if (symbolDefineHelper != IntPtr.Zero) { JSValueUnprotect(context, symbolDefineHelper); symbolDefineHelper = IntPtr.Zero; }
        foreach (var intrinsic in new[] { arrayValuesIntrinsic, arrayKeysIntrinsic, arrayEntriesIntrinsic, arrayForEachIntrinsic })
            if (intrinsic != IntPtr.Zero) JSValueUnprotect(context, intrinsic);
        arrayValuesIntrinsic = arrayKeysIntrinsic = arrayEntriesIntrinsic = arrayForEachIntrinsic = IntPtr.Zero;
        if (accessorDefineHelper != IntPtr.Zero) { JSValueUnprotect(context, accessorDefineHelper); accessorDefineHelper = IntPtr.Zero; }
        if (interfaceIdentityHelper != IntPtr.Zero) { JSValueUnprotect(context, interfaceIdentityHelper); interfaceIdentityHelper = IntPtr.Zero; }
        if (eventTargetPrototype != IntPtr.Zero) { JSValueUnprotect(context, eventTargetPrototype); eventTargetPrototype = IntPtr.Zero; }
        if (windowPrototype != IntPtr.Zero) { JSValueUnprotect(context, windowPrototype); windowPrototype = IntPtr.Zero; }
        if (eventTargetClass != IntPtr.Zero) JSClassRelease(eventTargetClass);
        if (hostFunctionClass != IntPtr.Zero) JSClassRelease(hostFunctionClass);
        if (elementClass != IntPtr.Zero) JSClassRelease(elementClass);
        if (characterDataClass != IntPtr.Zero) JSClassRelease(characterDataClass);
        if (documentClass != IntPtr.Zero) JSClassRelease(documentClass);
        if (navigatorClass != IntPtr.Zero) JSClassRelease(navigatorClass);
        if (classListClass != IntPtr.Zero) JSClassRelease(classListClass);
        if (nodeListClass != IntPtr.Zero) JSClassRelease(nodeListClass);
        if (eventClass != IntPtr.Zero) JSClassRelease(eventClass);
        if (rejectionEventClass != IntPtr.Zero) JSClassRelease(rejectionEventClass);
        if (mutationObserverClass != IntPtr.Zero) JSClassRelease(mutationObserverClass);
        if (abortControllerClass != IntPtr.Zero) JSClassRelease(abortControllerClass);
        if (abortSignalClass != IntPtr.Zero) JSClassRelease(abortSignalClass);
        if (locationClass != IntPtr.Zero) JSClassRelease(locationClass);
        if (performanceClass != IntPtr.Zero) JSClassRelease(performanceClass);
        if (storageClass != IntPtr.Zero) JSClassRelease(storageClass);
        storageMethods.Clear();
        // GCHandles are freed by OnFinalize as wrappers are collected after
        // the unprotect above; freeing them here too would double-free.
        foreach (var ptr in allocations) Marshal.FreeHGlobal(ptr);
        allocations.Clear();
    }

    // ---- native -------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct JSStaticValue { public IntPtr name; public IntPtr getProperty; public IntPtr setProperty; public uint attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct JSStaticFunction { public IntPtr name; public IntPtr callAsFunction; public uint attributes; }

    [StructLayout(LayoutKind.Sequential)]
    private struct JSClassDefinition
    {
        public int version; public uint attributes; public IntPtr className; public IntPtr parentClass;
        public IntPtr staticValues; public IntPtr staticFunctions;
        public IntPtr initialize; public IntPtr finalize; public IntPtr hasProperty; public IntPtr getProperty;
        public IntPtr setProperty; public IntPtr deleteProperty; public IntPtr getPropertyNames;
        public IntPtr callAsFunction; public IntPtr callAsConstructor; public IntPtr hasInstance; public IntPtr convertToType;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool HasPropertyCallback(IntPtr ctx, IntPtr obj, IntPtr propertyName);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetPropertyCallback(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool SetPropertyCallback(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool DeletePropertyCallback(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GetPropertyNamesCallback(IntPtr ctx, IntPtr obj, IntPtr propertyNames);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CallAsFunctionCallback(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception);
    private delegate IntPtr CallAsConstructorCallback(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FinalizeCallback(IntPtr obj);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSPropertyNameAccumulatorAddName(IntPtr accumulator, IntPtr propertyName);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSClassCreate(ref JSClassDefinition definition);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSClassRelease(IntPtr jsClass);
    [DllImport(Lib, EntryPoint = "JSObjectMake", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeNative(IntPtr ctx, IntPtr jsClass, IntPtr data);

    // Every private-data object in these bindings is created
    // through this wrapper so the allocation record (see
    // OnFinalize) sees each allocation: object -> the GCHandle
    // value it owns. Objects without private data (data == 0)
    // are not recorded; their finalizes return early.
    private static IntPtr JSObjectMake(IntPtr ctx, IntPtr jsClass, IntPtr data)
    {
        var obj = JSObjectMakeNative(ctx, jsClass, data);
        if (data != IntPtr.Zero && obj != IntPtr.Zero)
        {
            lock (privateDataGate)
            {
                livePrivateData[obj] = data;
                privateDataAllocs++;
            }
        }
        return obj;
    }
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeFunctionWithCallback(IntPtr ctx, IntPtr name, CallAsFunctionCallback callAsFunction);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSObjectSetPrototype(IntPtr ctx, IntPtr obj, IntPtr prototype);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPrototype(IntPtr ctx, IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSObjectHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringCreateWithCharacters([MarshalAs(UnmanagedType.LPArray)] ushort[] chars, nuint numChars);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern int JSValueGetTypedArrayType(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetTypedArrayBytesPtr(IntPtr ctx, IntPtr obj, out nuint byteLength);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetArrayBufferBytesPtr(IntPtr ctx, IntPtr obj, out nuint byteLength);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSObjectGetTypedArrayByteLength(IntPtr ctx, IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeTypedArray(IntPtr ctx, int arrayType, nuint length, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSObjectGetArrayBufferByteLength(IntPtr ctx, IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeArrayBufferWithBytesNoCopy(IntPtr ctx, IntPtr bytes, nuint byteLength, ArrayBufferDeallocator deallocator, IntPtr deallocatorContext);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPrivate(IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGetGlobalObject(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSObjectSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, uint attributes, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringCreateWithUTF8CString([MarshalAs(UnmanagedType.LPUTF8Str)] string str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSStringRelease(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetUTF8CString(IntPtr str, byte[] buffer, nuint size);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetMaximumUTF8CStringSize(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueToStringCopy(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeString(IntPtr ctx, IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeBoolean(IntPtr ctx, [MarshalAs(UnmanagedType.I1)] bool value);
    // JSC's C bool is one byte; an unmarshalled .NET bool reads four
    // bytes of the return register and can see garbage above AL.
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueToBoolean(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeArray(IntPtr ctx, nuint argumentCount, IntPtr arguments, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectCallAsFunction(IntPtr ctx, IntPtr obj, IntPtr thisObject, nuint argumentCount, IntPtr arguments, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectCallAsConstructor(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception);
    // Workstream C: the plain-C API's native deferred promise
    // (JSObjectRef.h) — a genuine realm %Promise% plus its resolving
    // functions, with no read of the page-visible Promise global.
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeDeferredPromise(IntPtr ctx, out IntPtr resolve, out IntPtr reject, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPropertyAtIndex(IntPtr ctx, IntPtr obj, uint index, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeConstructor(IntPtr ctx, IntPtr jsClass, CallAsConstructorCallback constructor);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNumber(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsBoolean(IntPtr ctx, IntPtr value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsObject(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsString(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsUndefined(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNull(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsStrictEqual(IntPtr ctx, IntPtr a, IntPtr b);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNumber(IntPtr ctx, double number);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSObjectIsFunction(IntPtr ctx, IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSEvaluateScript(IntPtr ctx, IntPtr script, IntPtr thisObject, IntPtr sourceURL, int startingLineNumber, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNull(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeUndefined(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueProtect(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueUnprotect(IntPtr ctx, IntPtr value);
    // Workstream A shim exports (custom JavaScriptCore build only;
    // presence is probed by NativeMicrotaskAvailable before any call).
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool NCTJSCEnqueueMicrotask(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void NCTJSCInvalidateMicrotaskContext(IntPtr ctx);
    // Workstream B shim exports (custom JavaScriptCore build only;
    // presence is probed by NativeRejectionAvailable before any call).
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool NCTJSCSetUnhandledRejectionCallback(IntPtr ctx, IntPtr callback);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool NCTJSCPromiseIsHandled(IntPtr ctx, IntPtr value);
}

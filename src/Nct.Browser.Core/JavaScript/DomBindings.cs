using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nct.Layout.Browser;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Lexbor;

namespace Nct.Browser.Core.JavaScript;

/// <summary>One adopted stylesheet as the cascade join reads it
/// (Stage 3 CSSOM lane, queue 8.2): the constructed sheet's
/// serialized rules, its sheet-level media queries and its disabled
/// flag. Produced by the bindings, converted by the host.</summary>
public sealed record AdoptedSheetData(string Text, string[] MediaQueries, bool Disabled);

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
internal sealed partial class DomBindings : IDisposable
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
    // ---- Child-frame scopes (iframes block-out) -------------------------
    // Wrappers for nodes of a loaded child document live here, never
    // in the shared dicts above: node ids are sequential per store,
    // so a child node id collides with a page node id, and sharing
    // would return the page's wrapper for the child's node (a
    // plausible fake). The outer key is the child BrowserDocument;

    // the inner key is the node id within that store. The child
    // document objects themselves are cached per iframe node id with
    // the child document reference they were built from, so a
    // re-navigation (a new store) drops the stale wrappers.
    private readonly Dictionary<BrowserDocument, Dictionary<string, IntPtr>> scopedWrappers = new();

    private readonly Dictionary<BrowserDocument, string> childScopeIds = new();

    private readonly Dictionary<BrowserDocument.Node, BrowserDocument> creationScopes = new();

    // T2d: createElementNS prefix bindings. The facade strips the
    // prefix at creation (box generation keys on the local name),
    // so the engine-side record cannot answer locate-a-namespace
    // step 1 (the element's own binding). Keyed by node reference:
    // ids are sequential per store and collide across documents.
    private readonly Dictionary<BrowserDocument.Node, string> nsPrefixByNode = new();

    internal void RecordNamespacePrefix(BrowserDocument.Node node, string prefix)
    {
        nsPrefixByNode[node] = prefix;
    }

    private readonly Dictionary<string, IntPtr> childDocuments = new(StringComparer.Ordinal);

    private readonly Dictionary<string, BrowserDocument> childDocumentRefs = new(StringComparer.Ordinal);

    private readonly Dictionary<string, IntPtr> sandboxLists = new(StringComparer.Ordinal);

    private readonly Dictionary<string, IntPtr> liveCollections = new(StringComparer.Ordinal);
    private IntPtr liveCollectionClass;
    private IntPtr allCollectionClass;
    private IntPtr formControlsCollectionClass;
    private IntPtr radioNodeListClass;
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
    // F4: the adopted Attr class prototype (Attr.prototype) for
    // the peer-less prototype instanceof answer.
    private IntPtr attrPrototype;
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
    private readonly Queue<string> stylesheetCandidates = new();
    private readonly HashSet<string> stylesheetCandidateSet = new(StringComparer.Ordinal);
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


    private readonly Stack<BrowserDocument.Node> currentScriptStack = new();
    private readonly Dictionary<string, IntPtr> scriptHandlerValues = new(StringComparer.Ordinal);
    // IDL reflection sweep (surface 4): the explicitly-set
    // element of each Element? reflection (commandForElement,
    // popoverTargetElement), keyed like scriptHandlerValues.
    private readonly Dictionary<string, WeakReference<BrowserDocument.Node>> reflectedElements = new(StringComparer.Ordinal);
    private IntPtr scriptElementClass;
    private IntPtr characterDataClass;
    private IntPtr textClass;
    // Interface migration S3: the dedicated classes whose class
    // prototypes are ADOPTED as their interface prototypes
    // (exact immediate identity -- see AdoptClassPrototype), the
    // minimal SVG chain's classes (S2b) and the
    // SVGAnimatedString class. Created in the constructor
    // beside the Text class.
    private IntPtr commentClass;
    private IntPtr fragmentClass;
    private IntPtr svgElementClass;
    private IntPtr svgAElementClass;
    private IntPtr svgGraphicsElementClass;
    private IntPtr unknownElementClass;
    private IntPtr svgAnimatedStringClass;
    private IntPtr scriptElementPrototype;
    // Interface migration S2: the dedicated per-interface wrapper
    // classes (the S1 Text precedent, generalized) and the tag
    // interface prototypes they adopt, keyed by interface name.
    // The classes are created in the constructor (before any
    // interface exists); the prototypes are captured in
    // InstallElementInterfaces. S5: TagInterfaceByTag is extended
    // to the full TagInterfaces mapping (the per-tag identity
    // work), so every HTML tag with a dedicated interface routes
    // to its class and is adopted onto that interface's
    // prototype; "script" stays out on purpose -- DS1's
    // dedicated script class owns that population.
    private readonly Dictionary<string, IntPtr> tagInterfaceClasses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> tagInterfacePrototypes = new(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, string> TagInterfaceByTag = new Dictionary<string, string>
    {
        ["a"] = "HTMLAnchorElement",
        ["area"] = "HTMLAreaElement",
        ["audio"] = "HTMLAudioElement",
        ["base"] = "HTMLBaseElement",
        ["blockquote"] = "HTMLQuoteElement",
        ["body"] = "HTMLBodyElement",
        ["br"] = "HTMLBRElement",
        ["button"] = "HTMLButtonElement",
        ["canvas"] = "HTMLCanvasElement",
        ["caption"] = "HTMLTableCaptionElement",
        ["col"] = "HTMLTableColElement",
        ["colgroup"] = "HTMLTableColElement",
        ["data"] = "HTMLDataElement",
        // IDL reflection sweep (surface 4): "dlist" was a
        // typo for "datalist" -- datalist elements routed to
        // the shared class and missed even the interface
        // prototype chain the table already built.
        ["datalist"] = "HTMLDataListElement",
        ["del"] = "HTMLModElement",
        ["details"] = "HTMLDetailsElement",
        ["dialog"] = "HTMLDialogElement",
        ["dir"] = "HTMLDirectoryElement",
        ["div"] = "HTMLDivElement",
        ["dl"] = "HTMLDListElement",
        ["embed"] = "HTMLEmbedElement",
        ["fieldset"] = "HTMLFieldSetElement",
        ["font"] = "HTMLFontElement",
        ["form"] = "HTMLFormElement",
        ["frame"] = "HTMLFrameElement",
        ["frameset"] = "HTMLFrameSetElement",
        ["h1"] = "HTMLHeadingElement",
        ["h2"] = "HTMLHeadingElement",
        ["h3"] = "HTMLHeadingElement",
        ["h4"] = "HTMLHeadingElement",
        ["h5"] = "HTMLHeadingElement",
        ["h6"] = "HTMLHeadingElement",
        ["head"] = "HTMLHeadElement",
        ["hr"] = "HTMLHRElement",
        ["html"] = "HTMLHtmlElement",
        ["iframe"] = "HTMLIFrameElement",
        ["img"] = "HTMLImageElement",
        ["input"] = "HTMLInputElement",
        ["ins"] = "HTMLModElement",
        ["label"] = "HTMLLabelElement",
        ["legend"] = "HTMLLegendElement",
        ["li"] = "HTMLLIElement",
        ["link"] = "HTMLLinkElement",
        ["map"] = "HTMLMapElement",
        ["marquee"] = "HTMLMarqueeElement",
        ["menu"] = "HTMLMenuElement",
        ["meta"] = "HTMLMetaElement",
        ["meter"] = "HTMLMeterElement",
        ["object"] = "HTMLObjectElement",
        ["ol"] = "HTMLOListElement",
        ["optgroup"] = "HTMLOptGroupElement",
        ["option"] = "HTMLOptionElement",
        ["output"] = "HTMLOutputElement",
        ["p"] = "HTMLParagraphElement",
        ["param"] = "HTMLParamElement",
        ["picture"] = "HTMLPictureElement",
        ["pre"] = "HTMLPreElement",
        ["progress"] = "HTMLProgressElement",
        ["q"] = "HTMLQuoteElement",
        ["select"] = "HTMLSelectElement",
        ["slot"] = "HTMLSlotElement",
        ["source"] = "HTMLSourceElement",
        ["span"] = "HTMLSpanElement",
        ["style"] = "HTMLStyleElement",
        ["table"] = "HTMLTableElement",
        ["tbody"] = "HTMLTableSectionElement",
        ["td"] = "HTMLTableCellElement",
        ["template"] = "HTMLTemplateElement",
        ["textarea"] = "HTMLTextAreaElement",
        ["tfoot"] = "HTMLTableSectionElement",
        ["th"] = "HTMLTableCellElement",
        ["thead"] = "HTMLTableSectionElement",
        ["time"] = "HTMLTimeElement",
        ["title"] = "HTMLTitleElement",
        ["tr"] = "HTMLTableRowElement",
        ["track"] = "HTMLTrackElement",
        ["ul"] = "HTMLUListElement",
        ["video"] = "HTMLVideoElement",
    };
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
    private IntPtr transitionEventClass;
    private IntPtr mediaQueryListEventClass;
    private IntPtr storageEventClass;
    private IntPtr messageEventClass;
    private IntPtr errorEventClass;
    private IntPtr mediaQueryListClass;
    private IntPtr attrClass;
    private readonly List<MqlState> mediaQueryLists = [];
    private readonly List<IntPtr> allocations = [];
    private readonly JsTaskScheduler scheduler;
    private readonly IControlBridge? controls;
    private readonly IElementLayoutBridge? layout;
    private readonly IAnimationBridge? animations;
    private readonly IImageBridge? images;
    private readonly IFontLoadingBridge? fonts;
    private IntPtr hostFunctionClass;
    private IntPtr functionPrototype;
    private IntPtr queueMicrotaskFunction;
    private readonly IWorkerBridge? workerBridge;
    private IntPtr workerInstanceClass;
    private IntPtr workerCtorObject;
    private readonly Dictionary<string, WorkerInstanceState> workerStates = new(StringComparer.Ordinal);
    private readonly List<IntPtr> workerWrappers = [];
    private readonly IServiceWorkerBridge? serviceWorkerBridge;
    private IntPtr swContainerClass;
    private IntPtr swContainerObject;
    private IntPtr cacheClass;
    private IntPtr cacheCtorObject;
    private IntPtr cacheStorageClass;
    private IntPtr cacheStorageCtorObject;
    private IntPtr cacheStorageObject = IntPtr.Zero;
    private readonly CacheStore? cacheStore;
    private readonly string? cacheOrigin;
    private readonly IPageNetworkBridge? cacheNetwork;
    private readonly List<CacheAddCall> cacheAddCalls = [];
    private IntPtr swRegistrationClass;
    private IntPtr swWorkerClass;
    private readonly List<IntPtr> swRegistrationWrappers = [];
    /// <summary>The last observed controller key (scope + active
    /// version), so a version swap under the same scope still reads as
    /// a controller change.</summary>
    private string? lastControllerScope;
    private SwPromiseCalls? swReadyCalls;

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












    private static readonly GetPropertyCallback getRejectionPromise = GetRejectionPromise;
    private static readonly GetPropertyCallback getRejectionReason = GetRejectionReason;






    private readonly List<IntPtr> hostFunctionObjects = [];
    private IntPtr xhrUploadClass;
    private readonly Dictionary<int, IntPtr> timerCallbacks = new();
    private readonly Dictionary<int, IntPtr[]> timerExtraArgs = new();

    // Native callback delegates, rooted for the process lifetime: JSC calls
    // through these function pointers whenever script touches a wrapper.
    private static readonly GetPropertyCallback getTagName = GetTagName;
    private static readonly GetPropertyCallback getContentDocument = GetContentDocument;

    private static readonly GetPropertyCallback getContentWindow = GetContentWindow;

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
    private static readonly CallAsFunctionCallback callCreateSVGRect = CallCreateSVGRect;
    private static readonly CallAsFunctionCallback callSetAttribute = CallSetAttribute;
    private static readonly CallAsFunctionCallback callRemoveAttribute = CallRemoveAttribute;
    private static readonly CallAsFunctionCallback callHasAttribute = CallHasAttribute;
    private static readonly CallAsFunctionCallback callHasAttributes = CallHasAttributes;
    private static readonly CallAsFunctionCallback callAppendChild = CallAppendChild;
    private static readonly CallAsFunctionCallback callRemove = CallRemove;
    private static readonly GetPropertyCallback getDocumentElement = GetDocumentElement;
    private static readonly GetPropertyCallback getBody = GetBody;
    private static readonly SetPropertyCallback setBody = SetBody;
    private static readonly GetPropertyCallback getHead = GetHead;
    private static readonly GetPropertyCallback getTitle = GetTitle;
    private static readonly SetPropertyCallback setTitle = SetTitle;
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
    private static readonly CallAsFunctionCallback callDetachedAppendChild = CallDetachedAppendChild;
    private static readonly CallAsFunctionCallback callDetachedRemoveChild = CallDetachedRemoveChild;
    private static readonly CallAsFunctionCallback callDetachedInsertBefore = CallDetachedInsertBefore;
    private static readonly CallAsFunctionCallback callDetachedReplaceChild = CallDetachedReplaceChild;
    private static readonly SetPropertyCallback setDetachedBody = SetDetachedBody;
    private static readonly GetPropertyCallback getDocumentScripts = GetDocumentScripts;
    private static readonly GetPropertyCallback getDocumentImages = GetDocumentImages;
    private static readonly GetPropertyCallback getDocumentForms = GetDocumentForms;
    private static readonly GetPropertyCallback getDocumentReadyState = GetDocumentReadyState;
    private static readonly GetPropertyCallback getDocumentVisibilityState = GetDocumentVisibilityState;
    private static readonly CallAsFunctionCallback callDocumentHasFocus = CallDocumentHasFocus;
    private static readonly GetPropertyCallback getDetachedScripts = GetDetachedScripts;
    private static readonly GetPropertyCallback getDocumentAll = GetDocumentAll;
    private static readonly GetPropertyCallback getDetachedAll = GetDetachedAll;
    private static readonly GetPropertyCallback getDetachedReadyState = GetDetachedReadyState;
    private static readonly GetPropertyCallback getDetachedDefaultView = GetDetachedDefaultView;
    private static readonly FinalizeCallback finalizeCallback = OnFinalize;
    private static readonly CallAsFunctionCallback callQuerySelector = CallQuerySelector;
    private static readonly CallAsFunctionCallback callMatches = CallMatches;
    private static readonly CallAsFunctionCallback callQuerySelectorAll = CallQuerySelectorAll;
    private static readonly CallAsFunctionCallback callGetElementsByTagName = CallGetElementsByTagName;
    private static readonly CallAsFunctionCallback callGetElementsByClassName = CallGetElementsByClassName;
    private static readonly GetPropertyCallback getCollectionProperty = CollectionGetProperty;
    private static readonly HasPropertyCallback hasCollectionProperty = CollectionHasProperty;
    private static readonly SetPropertyCallback setCollectionProperty = CollectionSetProperty;
    private static readonly DeletePropertyCallback deleteCollectionProperty = CollectionDeleteProperty;
    private static readonly GetPropertyNamesCallback getCollectionPropertyNames = CollectionGetPropertyNames;
    private static readonly GetPropertyCallback getNamedNodeMapProperty = NamedNodeMapGetProperty;
    private static readonly HasPropertyCallback hasNamedNodeMapProperty = NamedNodeMapHasProperty;
    private static readonly HasPropertyCallback hasClassListProperty = ClassListHasProperty;
    private static readonly GetPropertyCallback getClassListProperty = ClassListGetProperty;
    private static readonly HasPropertyCallback hasWebGlObjectProperty = WebGlObjectHasProperty;
    private static readonly GetPropertyCallback getWebGlObjectProperty = WebGlObjectGetProperty;
    private static readonly SetPropertyCallback setWebGlObjectProperty = WebGlObjectSetProperty;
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
    private static readonly GetPropertyCallback getCompatMode = GetCompatMode;
    private static readonly GetPropertyCallback getLang = GetLang;
    private static readonly SetPropertyCallback setLang = SetLang;
    private static readonly GetPropertyCallback getNavigatorCookieEnabled = GetNavigatorCookieEnabled;
    private static readonly GetPropertyCallback getDocumentCookie = GetDocumentCookie;
    private static readonly SetPropertyCallback setDocumentCookie = SetDocumentCookie;




    private static readonly GetPropertyCallback getNavigatorLanguage = GetNavigatorLanguage;
    private static readonly GetPropertyCallback getNavigatorLanguages = GetNavigatorLanguages;
    private static readonly GetPropertyCallback getNavigatorUserAgent = GetNavigatorUserAgent;
    private static readonly GetPropertyCallback getNavigatorPlatform = GetNavigatorPlatform;
    private static readonly GetPropertyCallback getScreenWidth = GetScreenWidth;
    private static readonly GetPropertyCallback getScreenHeight = GetScreenHeight;
    private static readonly GetPropertyCallback getScreenAvailLeft = GetScreenAvailLeft;
    private static readonly GetPropertyCallback getScreenAvailTop = GetScreenAvailTop;
    private static readonly GetPropertyCallback getScreenColorDepth = GetScreenColorDepth;
    private static readonly GetPropertyCallback getScreenIsExtended = GetScreenIsExtended;
    private static readonly GetPropertyCallback getScreenOrientation = GetScreenOrientation;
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
    private static readonly GetPropertyCallback getHidden = GetHidden;
    private static readonly SetPropertyCallback setHidden = SetHidden;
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
    private static readonly GetPropertyCallback getEventReturnValue = GetEventReturnValue;
    private static readonly SetPropertyCallback setEventReturnValue = SetEventReturnValue;
    private static readonly GetPropertyCallback getMessageEventData = GetMessageEventData;
    private static readonly GetPropertyCallback getMessageEventOrigin = GetMessageEventOrigin;
    private static readonly GetPropertyCallback getMessageEventLastEventId = GetMessageEventLastEventId;
    private static readonly GetPropertyCallback getMessageEventSource = GetMessageEventSource;
    private static readonly GetPropertyCallback getMessageEventPorts = GetMessageEventPorts;
    private static readonly GetPropertyCallback getElementHandler = GetElementHandler;
    private static readonly SetPropertyCallback setElementHandler = SetElementHandler;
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
    private static readonly CallAsFunctionCallback callFormDataEntries = CallFormDataEntries;
    private static readonly CallAsFunctionCallback callFormDataKeys = CallFormDataKeys;
    private static readonly CallAsFunctionCallback callFormDataValues = CallFormDataValues;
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
    private static readonly GetPropertyCallback getWhich = GetWhich;
    private static readonly GetPropertyCallback getKeyCode = GetKeyCode;
    private static readonly GetPropertyCallback getCharCode = GetCharCode;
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
    private static readonly GetPropertyCallback getAttrNodeType = GetAttrNodeType;
    private static readonly GetPropertyCallback getAttrNodeName = GetAttrNodeName;
    private static readonly GetPropertyCallback getAttrNodeValue = GetAttrNodeValue;
    private static readonly GetPropertyCallback getSvgBaseVal = GetSvgBaseVal;
    private static readonly SetPropertyCallback setSvgBaseVal = SetSvgBaseVal;
    private static readonly GetPropertyCallback getSvgAnimVal = GetSvgAnimVal;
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
    private static readonly GetPropertyCallback getEventComposed = GetEventComposed;
    private static readonly CallAsFunctionCallback callComposedPath = CallComposedPath;
    private static readonly GetPropertyCallback getEventDefaultPrevented = GetEventDefaultPrevented;
    private static readonly GetPropertyCallback getEventCurrentTarget = GetEventCurrentTarget;
    private static readonly CallAsFunctionCallback callPreventDefault = CallPreventDefault;
    private static readonly CallAsFunctionCallback callStopPropagation = CallStopPropagation;
    private static readonly CallAsFunctionCallback callStopImmediatePropagation = CallStopImmediatePropagation;
    private static readonly GetPropertyCallback getEventCancelBubble = GetEventCancelBubble;
    private static readonly SetPropertyCallback setEventCancelBubble = SetEventCancelBubble;
    private static readonly CallAsFunctionCallback callInitEvent = CallInitEvent;
    private static readonly CallAsFunctionCallback callCreateEvent = CallCreateEvent;
    private static readonly CallAsFunctionCallback callInitCustomEvent = CallInitCustomEvent;
    private static readonly CallAsFunctionCallback callInitUIEvent = CallInitUIEvent;
    private static readonly CallAsFunctionCallback callInitMouseEvent = CallInitMouseEvent;
    private static readonly GetPropertyCallback getErrorEventMessage = GetErrorEventMessage;
    private static readonly GetPropertyCallback getErrorEventFilename = GetErrorEventFilename;
    private static readonly GetPropertyCallback getErrorEventLineno = GetErrorEventLineno;
    private static readonly GetPropertyCallback getErrorEventColno = GetErrorEventColno;
    private static readonly GetPropertyCallback getErrorEventError = GetErrorEventError;
    private IntPtr elementClass;
    private IntPtr styleClass;
    private readonly Dictionary<string, IntPtr> styleWrappers = new(StringComparer.Ordinal);
    // T2c brand registry: every live ElementInternals wrapper handle
    // (the T1 brand discipline, extended: class-prototype receivers
    // carry non-GCHandle private bits that terminate the process,
    // so internals callbacks resolve by identity, never by touching
    // private data on unbranded receivers).
    private static readonly HashSet<IntPtr> internalsWrapperHandles = new();

    // T1 brand registry: every live NctStyle/NctComputedStyle wrapper handle.
    // Class-prototype objects can carry non-GCHandle private bits, and
    // GCHandle.FromIntPtr on such bits terminates the process instead of
    // throwing, so the style surface resolves targets by identity here
    // and never touches private data on unbranded receivers. Static
    // because the class callbacks are static delegates, matching the
    // neighboring static registries; entries live as long as the
    // wrappers they brand, which are JSValueProtect'd for the realm.
    private static readonly HashSet<IntPtr> styleWrapperHandles = new();
    private readonly HashSet<IntPtr> computedStyleObjects = [];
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
    // The child-context bridge (iframes block-out): the pilot
    // backend in the view answers from the page's ChildFrames
    // records; without it contentDocument reads null (the null
    // backend refuses every navigation). Never null after
    // construction (defaults to the null backend, on the
    // mediaBackend pattern).
    private readonly IBrowsingContextBridge browsingContexts;

    private IntPtr storageClass;
    private IntPtr storagePrototype;
    private IntPtr symbolCheckHelper;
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

    /// <summary>MessagePort wrappers by endpoint id (surface 3): every
    /// wrapper a host hook adopts or registers is protected here until
    /// its endpoint closes or these bindings are disposed.</summary>
    private readonly Dictionary<string, IntPtr> portWrappers = new(StringComparer.Ordinal);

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

    private sealed class FormDataEntry { public required string Name; public string? Text; public BlobState? Blob; public string? FileName; public IntPtr JsFile; }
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
    private IntPtr textPrototype;
    private IntPtr commentPrototype;
    private IntPtr svgElementPrototype;
    private IntPtr svgGraphicsElementPrototype;
    private IntPtr svgAElementPrototype;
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
    private IntPtr htmlAllCollectionPrototype;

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

    /// <summary>Adopts a wrapper class's class prototype AS an
    /// interface prototype (interface migration S3): the exact
    /// immediate-prototype identity the splice cannot deliver.
    /// The splice sets the class prototype's [[Prototype]] to
    /// the interface prototype, so an instance's immediate
    /// prototype is the anonymous class prototype, one step
    /// below the interface's -- Object.getPrototypeOf(instance)
    /// === Interface.prototype is false under a splice (the S1
    /// record). Adoption inverts the relationship: the class
    /// prototype object itself becomes the interface prototype
    /// (InstallInterfaceIdentity repoints the constructor's
    /// prototype property to it and names it as the prototype's
    /// constructor), so instances of the class have the
    /// interface prototype as their immediate prototype by
    /// construction. The class prototype's [[Prototype]] is set
    /// to the interface's spec parent prototype: ancestry and
    /// identity are one object graph, Chrome's shape. Rooting
    /// follows the section 144 discipline
    /// (RootSplicedClassPrototype); the adopted object is owned
    /// by the realm for its lifetime, like every interface
    /// prototype. Used for the kinds whose identity the census
    /// measures (Text, Comment, DocumentFragment, ShadowRoot,
    /// Attr); the per-tag classes keep the splice (their
    /// identity is outside the census contract -- the standing
    /// record).</summary>
    private IntPtr AdoptClassPrototype(IntPtr jsClass, string interfaceName, IntPtr parentPrototype)
    {
        var probe = JSObjectMake(context, jsClass, IntPtr.Zero);
        var classPrototype = JSObjectGetPrototype(context, probe);
        JSObjectSetPrototype(context, classPrototype, parentPrototype);
        RootSplicedClassPrototype(classPrototype);
        var ctor = GetGlobalProp(interfaceName);
        InstallInterfaceIdentity(ctor, classPrototype);
        return classPrototype;
    }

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
    // G5: the collection storage writers, captured at realm init
    // before page script can patch Object.defineProperty. The
    // store shape defines plain data properties (writable,
    // enumerable, configurable: the default-put shape); the sync
    // shape defines legacy named properties (readonly,
    // non-enumerable, configurable); the neutralize shape updates
    // only the value, keeping whatever attributes storage holds.
    private IntPtr collectionStoreHelper;
    private IntPtr collectionSyncHelper;
    private IntPtr collectionNeutralizeHelper;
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
        // T2c: `static formAssociated`, read once at define time.
        public bool FormAssociated;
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
    /// <summary>The non-mode ShadowOptions carried per shadow root
    /// (attachShadow init): parsed and validated, stored for the
    /// future manual-assignment design. No behavior reads them yet
    /// (delegatesFocus needs focus navigation, clonable feeds
    /// cloneNode below, serializable needs getHTML).</summary>
    private sealed record ShadowRootFlags(bool DelegatesFocus, string SlotAssignment, bool Clonable, bool Serializable);
    private readonly Dictionary<string, ShadowRootFlags> shadowFlags = new(StringComparer.Ordinal);
    /// <summary>Valid shadow host names (DOM Standard): the fixed
    /// HTML list plus any valid custom element name. Anything else
    /// (inputs, slots, SVG/MathML elements) rejects with
    /// NotSupportedError.</summary>
    private static readonly HashSet<string> ValidShadowHostNames = new(StringComparer.OrdinalIgnoreCase)
    { "article", "aside", "blockquote", "body", "div", "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "main", "nav", "p", "section", "span" };
    private IntPtr shadowRootClass;
    private IntPtr setPrototypeHelper;
    private readonly List<FetchCall> fetchCalls = [];
    private readonly Dictionary<string, CanvasState> canvasStates = new(StringComparer.Ordinal);
    private IntPtr webglObjectClass;
    private readonly Dictionary<string, WebGlState> webGlStates = new(StringComparer.Ordinal);
    private readonly IGlBridge? gl;
    private readonly IParserInsertionBridge? parserInsertion;
    private bool disposed;

    public DomBindings(IntPtr context, IntPtr realmGlobalThis, IntPtr realmWindowPrototype, IntPtr realmEventTargetPrototype, BrowserDocument document, JsTaskScheduler scheduler, IControlBridge? controls = null, IElementLayoutBridge? layout = null, IPageNetworkBridge? network = null, INavigationBridge? navigation = null, CookieJar? cookies = null, WebStorage? storage = null, WebStorage? sessionStorage = null, ICanvasBridge? canvas = null, IBlobUrlRegistry? blobUrls = null, IAnimationBridge? animations = null, IFontLoadingBridge? fonts = null, IModuleScriptHost? modules = null, IMediaPipelineBackend? mediaBackend = null, IWorkerBridge? workers = null, IBrowsingContextBridge? browsingContexts = null, IServiceWorkerBridge? serviceWorkers = null, CacheStore? cacheStore = null, string? cacheOrigin = null, IPageNetworkBridge? cacheNetwork = null, IGlBridge? gl = null, IParserInsertionBridge? parserInsertion = null, IImageBridge? images = null)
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
        this.browsingContexts = browsingContexts ?? new NullBrowsingContextBackend();
        this.workerBridge = workers;
        this.serviceWorkerBridge = serviceWorkers;
        this.cacheStore = cacheStore;
        this.cacheOrigin = cacheOrigin;
        this.cacheNetwork = cacheNetwork;
        this.gl = gl;
        this.parserInsertion = parserInsertion;
        this.images = images;
        lock (microtaskGate) microtaskBindings[context] = new WeakReference<DomBindings>(this);
        TraceRej("bindings constructed and registered");
        TraceMt("registered");
        if (navigation?.Timing is { NavigationStart: > 0 } timing0) timeOriginMs = timing0.NavigationStart;
        this.blobUrls = blobUrls;
        this.mediaBackend = mediaBackend ?? new NullMediaBackend();
        document.Mutated += OnDocumentMutatedForScripts;
        document.Mutated += OnDocumentMutatedForStylesheets;
        InstallRealmInfrastructure();
        elementClass = CreateClass("NctElement", ElementValues(), ElementFunctions(), eventTargetClass);
        unknownElementClass = CreateClass("HTMLUnknownElement", ElementValues(), ElementFunctions(), eventTargetClass);
        scriptElementClass = CreateScriptElementClass();
        characterDataClass = CreateCharacterDataClass();
        textClass = CreateTextClass();
        // S3: the adoption classes (Comment, DocumentFragment)
        // and the minimal SVG chain (S2b), created on the S2 tag
        // classes' pattern (the element tables, the EventTarget
        // class as parent so finalization stays at the chain
        // root). The Comment and fragment class prototypes are
        // adopted as their interface prototypes in
        // InstallInterfaces; the SVG classes splice in
        // InstallMigratedMembers group (11); the
        // SVGAnimatedString class serves the per-node animated
        // string objects behind SVGAElement.href.
        commentClass = CreateClass("Comment", ElementValues(), ElementFunctions(), eventTargetClass);
        fragmentClass = CreateClass("DocumentFragment", ElementValues(), ElementFunctions(), eventTargetClass);
        svgElementClass = CreateClass("SVGElement", ElementValues(), ElementFunctions(), eventTargetClass);
        svgGraphicsElementClass = CreateClass("SVGGraphicsElement", ElementValues(), ElementFunctions(), eventTargetClass);
        svgAElementClass = CreateClass("SVGAElement", ElementValues(), ElementFunctions(), eventTargetClass);
        svgAnimatedStringClass = CreateClass("SVGAnimatedString", SvgAnimatedStringValues(), [], eventTargetClass);
        // S2: the dedicated per-interface classes, created empty
        // of values (the accessor table is empty since this step)
        // and sharing the element function table, parented on the
        // EventTarget class like their siblings so private-data
        // finalization stays at the chain root. Each is spliced
        // onto its interface prototype in InstallMigratedMembers.
        foreach (var interfaceName in TagInterfaceByTag.Values.Distinct())
            tagInterfaceClasses[interfaceName] = CreateClass(interfaceName, ElementValues(), ElementFunctions(), eventTargetClass);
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
        webglObjectClass = CreateWebGlObjectClass();
        liveCollectionClass = CreateLiveCollectionClass("HTMLCollection");
        allCollectionClass = CreateLiveCollectionClass("HTMLAllCollection");
        formControlsCollectionClass = CreateLiveCollectionClass("HTMLFormControlsCollection");
        radioNodeListClass = CreateLiveCollectionClass("RadioNodeList");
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
        transitionEventClass = CreateClass("NctTransitionEvent", TransitionEventValues(), EventFunctions());
        mediaQueryListEventClass = CreateClass("NctMediaQueryListEvent", MediaQueryListEventValues(), EventFunctions());
        storageEventClass = CreateClass("NctStorageEvent", StorageEventValues(), EventFunctions());
        messageEventClass = CreateClass("NctMessageEvent", MessageEventValues(), EventFunctions());
        errorEventClass = CreateClass("NctErrorEvent", ErrorEventValues(), EventFunctions());
        mediaQueryListClass = CreateClass("NctMediaQueryList", MediaQueryListValues(), MediaQueryListFunctions(), eventTargetClass);
        attrClass = CreateClass("Attr", AttrValues(), []);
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
            ("appVersion", getNavigatorUserAgent, null, 2),
            ("platform", getNavigatorPlatform, null, 2),
            ("serviceWorker", getNavigatorServiceWorker, null, 2)
        ], []);
        var navigatorObject = JSObjectMake(context, navigatorClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        var navName = JSStringCreateWithUTF8CString("navigator");
        JSObjectSetProperty(context, global, navName, navigatorObject, 0, out _);
        JSStringRelease(navName);

        screenClass = CreateClass("NctScreen",
        [
            ("width", getScreenWidth, null, 2),
            ("height", getScreenHeight, null, 2),
            ("availWidth", getScreenWidth, null, 2),
            ("availHeight", getScreenHeight, null, 2),
            ("availLeft", getScreenAvailLeft, null, 2),
            ("availTop", getScreenAvailTop, null, 2),
            ("colorDepth", getScreenColorDepth, null, 2),
            ("pixelDepth", getScreenColorDepth, null, 2),
            ("isExtended", getScreenIsExtended, null, 2),
            ("orientation", getScreenOrientation, null, 2)
        ], []);
        screenObject = JSObjectMake(context, screenClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        var screenName = JSStringCreateWithUTF8CString("screen");
        JSObjectSetProperty(context, global, screenName, screenObject, 0, out _);
        JSStringRelease(screenName);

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
        // G3: window.event starts as an own undefined property;
        // delivery pushes/pops it (see DomBindings.Events).
        SetGlobal("event", JSValueMakeUndefined(context));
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
        InstallWebAnimations();
        InstallPromiseRejectionReporting();
        InstallPerformanceAndLocation();
        InstallMutationObserver();
        InstallCanvasGlobals();
        InstallUrlAndImage();
        InstallStorage();
        InstallWindowPlatform();
        InstallWorkers();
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




    private IntPtr pendingHostException = IntPtr.Zero;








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
    private static readonly CallAsFunctionCallback callParamsEntries = CallParamsEntries;
    private static readonly CallAsFunctionCallback callParamsKeys = CallParamsKeys;
    private static readonly CallAsFunctionCallback callParamsValues = CallParamsValues;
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











































    // WebIDL constructors require 'new': calling one as a plain
    // function throws a TypeError (URL, URLSearchParams, Blob, File).
    private static readonly CallAsFunctionCallback throwWithoutNew = ThrowWithoutNew;







    // ---- MutationObserver ---------------------------------------------------

    private IntPtr mutationObserverCtorObject;


















    // ---- URL / URLSearchParams / Image (Slashdot follow-on) --------------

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















































    // ---- fetch() -----------------------------------------------------------




    private sealed class FetchAbortHook(FetchCall call, AbortSignalState signal)
    {
        public FetchCall Call = call;
        public AbortSignalState Signal = signal;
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
    // transport fail closed: non-empty integrity (nothing verifies
    // it) and window; multipart formData() has no multipart decoder.
    // mode 'no-cors' resolves to opaque responses (surface 3).
    // Referrer/referrerPolicy are
    // processed per §5.4 (surface 2) though nothing is emitted;
    // ReadableStream bodies, the body getter for present bodies, and
    // textStream() are stream-blocked (checklist-fetch-api.md §I).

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
        public string Referrer = "client";
        public string ReferrerPolicy = "";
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
            // Fetch §5.6 creates the fetch() response with the
            // immutable guard (surface 2 row F8): script can read but
            // never mutate it. CORS exposed-header filtering happens
            // construction-upstream in the transport/CorsPolicy, so
            // nothing post-construction needs to mutate.
            headers.Guard = "immutable";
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
    private static readonly CallAsFunctionCallback callBodyBytes = CallBodyBytes;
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
    private static readonly GetPropertyCallback getRequestReferrerPolicy = GetRequestReferrerPolicy;
    private static readonly GetPropertyCallback getRequestDestination = GetRequestDestination;
    private static readonly GetPropertyCallback getRequestIsReloadNavigation = GetRequestIsReloadNavigation;
    private static readonly GetPropertyCallback getRequestIsHistoryNavigation = GetRequestIsHistoryNavigation;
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


























    private enum FetchBodyKind { Text, Blob, Form, Params, Buffer }



















































    private static readonly string[] ValidModes = ["cors", "same-origin", "no-cors"];
    private static readonly string[] ValidCredentials = ["omit", "same-origin", "include"];
    private static readonly string[] ValidRedirects = ["follow", "error", "manual"];
    private static readonly string[] ValidCaches = ["default", "no-store", "reload", "no-cache", "force-cache", "only-if-cached"];
    private static readonly string[] ValidReferrerPolicies = ["", "no-referrer", "no-referrer-when-downgrade", "same-origin", "origin",
        "strict-origin", "origin-when-cross-origin", "strict-origin-when-cross-origin", "unsafe-url"];



    // ---- navigator ------------------------------------------------------------




    // Section 280: the Screen object. window.screen did not
    // exist at all (nor did window.outerWidth / outerHeight /
    // devicePixelRatio, above) -- geometry cross-checks like
    // Tom's Hardware's integrity phase read exactly this family
    // and found undefined. The values are the ones this build
    // can state honestly: the display NCT knows is the
    // viewport it renders into (the App's window content; the
    // capture size in headless runs), available area equals
    // the full area (no taskbar is modelled), colour depth is
    // the universal 24, and there is one display.
    private IntPtr screenClass;
    private IntPtr screenObject;
    private bool screenInterfaceInstalled;











    // ---- wrapper management -------------------------------------------------

    private sealed class Target(DomBindings bindings, BrowserDocument.Node node)
    {
        public DomBindings Bindings = bindings;
        public BrowserDocument.Node Node = node;
        // The child document owning this node when the wrapper
        // reaches into a loaded iframe (iframes block-out); null
        // for page nodes. Document-scoped operations must resolve
        // through DocOf, never bindings.document directly -- a child
        // node belongs to a different store, and the page store
        // would answer for the wrong node (colliding ids) or throw.
        public BrowserDocument? Scope;
    }
    /// <summary>The store a target's document-scoped operations run
    /// against: the child document for iframe-reached wrappers, the
    /// page document otherwise.</summary>
    private BrowserDocument DocOf(Target target) => DocOfScope(target.Scope);

    /// <summary>The store for an explicit scope: the child document,
    /// or the page document for the null (page) scope.</summary>
    internal BrowserDocument DocOfScope(BrowserDocument? scope) => scope ?? document;

    /// <summary>The store owning a bare node: the node's own
    /// document, resolved by scope. For Attr states, which hold an
    /// owner node but no target.</summary>
    internal BrowserDocument DocOfNode(BrowserDocument.Node node) => DocOfScope(ChildScopeOf(node));

    /// <summary>The layout bridge for a target: null for
    /// iframe-reached wrappers (iframes block-out). Child layout
    /// lives in the child's own viewport coordinates and composing
    /// it into the parent viewport is layout work beyond this
    /// slice, so metrics on scoped nodes read the spec's empty
    /// (0 / empty rect) rather than the colliding page box.</summary>
    private IElementLayoutBridge? LayoutFor(Target? target) =>
        target?.Scope is null ? target?.Bindings.layout : null;

    /// <summary>The document base URL for a target: the child
    /// record's URI for iframe-reached wrappers (relative URLs in
    /// child content resolve against the child, never the parent),
    /// about:blank for detached-document nodes (createHTMLDocument
    /// and DOMParser documents have the about:blank URL, against
    /// which relative references do not resolve -- the A5 no-base
    /// item), the navigation's current URL for page nodes.</summary>
    private string? BaseUrlString(Target target)
    {
        if (target.Scope is not null && childScopeIds.TryGetValue(target.Scope, out var id)
            && browsingContexts.TryGetChildUri(id, out var uri) && uri is not null)
            return uri.AbsoluteUri;
        var key = DocumentKeyOf(target.Node);
        if (key.Length > 0 && !key.StartsWith("child:", StringComparison.Ordinal))
            return "about:blank";
        return navigation?.CurrentUrl;
    }

    /// <summary>F1: the document base URL for relative hyperlink
    /// resolution: the first base element's href resolved against
    /// the document URL, or the document URL when no usable base
    /// element exists (url/a-element.html sets the base element
    /// per case and resolves anchors against it, never against the
    /// document URL). document.URL itself keeps BaseUrlString.
    /// </summary>
    private string? DocumentBaseUrl(Target target)
    {
        var fallback = BaseUrlString(target);
        var doc = DocOf(target);
        foreach (var node in doc.Descendants(doc.DocumentNode))
        {
            if (!string.Equals(node.Name, "base", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrEmpty(node.GetAttribute("href"))) continue;
            if (UrlState.TryParse(node.GetAttribute("href")!, fallback)?.Href is { } resolved) return resolved;
            return fallback;
        }
        return fallback;
    }

    /// <summary>The control-state key for a target: control state is
    /// per page keyed by node id, and child node ids collide with
    /// page ids (sequential per store), so a scoped node keys under
    /// its iframe's node id and never touches the page's entries.</summary>
    private string ControlKeyOf(Target target) =>
        target.Scope is null ? target.Node.Id : ChildScopeKey(target.Scope) + "\0" + target.Node.Id;

    /// <summary>The control-state key for a bare node (T2b): same
    /// store-namespacing as ControlKeyOf, for the collection paths
    /// that hold nodes instead of targets.</summary>
    private string ControlKeyOfNode(BrowserDocument.Node node) => ListenerKeyOf(node);

    /// <summary>The interaction snapshot for script selector
    /// matching: only the live-checked set rides it (hover/focus are
    /// layout-side), so el.matches(':checked') and
    /// querySelector(':checked') agree with the cascade and with
    /// el.checked after script or clicks change checkedness
    /// (render-fixes tranche 2026-12-13, cluster F). Null when the
    /// host supplies no snapshot for the document -- matching then
    /// falls back to the checked attribute.</summary>
    private Nct.Layout.Browser.InteractionState? SelectorInteraction(BrowserDocument document)
    {
        var ids = controls?.GetLiveCheckedIds(document);
        if (liveChecked.Count == 0)
            return ids is { } set ? new Nct.Layout.Browser.InteractionState(CheckedNodeIds: set) : null;
        // F2: engine-side live checkedness for bridge-untracked
        // nodes rides the same snapshot so :checked agrees with
        // el.checked; bridge-tracked nodes defer to the bridge.
        // The set is seeded like the view's own construction
        // (tracked live state, else the checked attribute), so a
        // non-null snapshot stays complete on its own.
        var merged = ids is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(ids, StringComparer.Ordinal);
        var prefix = childScopeIds.TryGetValue(document, out var scopeId) ? scopeId + "\0" : null;
        foreach (var (key, live) in liveChecked)
        {
            if (!live.On) continue;
            string bare;
            if (prefix is null) { if (key.Contains('\0')) continue; bare = key; }
            else
            {
                if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                bare = key.Substring(prefix.Length);
            }
            if (controls?.GetControlChecked(key) is not null) continue;
            merged.Add(bare);
        }
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element || node.Name is not { } tag
                || !tag.Equals("input", StringComparison.OrdinalIgnoreCase)) continue;
            var type = node.GetAttribute("type") ?? "text";
            if (!type.Equals("checkbox", StringComparison.OrdinalIgnoreCase)
                && !type.Equals("radio", StringComparison.OrdinalIgnoreCase)) continue;
            if (node.GetAttribute("checked") is not null) merged.Add(node.Id);
        }
        return new Nct.Layout.Browser.InteractionState(CheckedNodeIds: merged);
    }

    /// <summary>The stable per-child scope key: the iframe node id
    /// whose child document this store is.</summary>
    private string ChildScopeKey(BrowserDocument scope) =>
        childScopeIds.TryGetValue(scope, out var id) ? id : throw new InvalidOperationException("Child scope is not registered.");

    /// <summary>The child document owning a node: the store its
    /// forest root lives in, or -- for a parentless node -- the store
    /// that created it. Null means the page store. Cheap when no
    /// child is loaded (one count check).</summary>
    internal BrowserDocument? ChildScopeOf(BrowserDocument.Node node)
    {
        if (childScopeIds.Count == 0 && creationScopes.Count == 0) return null;
        var current = node;
        while (current.Parent is { } parent) current = parent;
        foreach (var (doc, _) in childScopeIds)
            if (ReferenceEquals(current, doc.DocumentNode)) return doc;
        // A parentless node has no ancestor chain to walk: a fresh
        // scoped node resolves by its creating store (absence means
        // the page store -- page creation records nothing).
        if (node.Parent is null && creationScopes.TryGetValue(node, out var created)) return created;
        return null;
    }

    /// <summary>True when two nodes live in the same store: node ids
    /// are unique per store only, so every bare-id comparison across
    /// wrappers must be gated on this first.</summary>
    internal bool NodesShareStore(BrowserDocument.Node a, BrowserDocument.Node b) =>
        ReferenceEquals(ChildScopeOf(a), ChildScopeOf(b));

    /// <summary>Records the creating store of a fresh scoped node
    /// (iframes block-out): without this a parentless child-store
    /// node would resolve its scope as the page. Called at every
    /// creation site with the creating target's scope; page-created
    /// nodes record nothing. The entry is immutable truth -- a node
    /// never changes stores -- so re-parenting never updates it.</summary>
    internal void RecordCreationScope(BrowserDocument? scope, BrowserDocument.Node node)
    {
        if (scope is not null) creationScopes[node] = scope;
    }

    /// <summary>The listener key for a bare node: scope-namespaced
    /// for child nodes (see ControlKeyOf), the node id otherwise.
    /// Registration (ResolveEventTargetReceiver) already namespaces
    /// through ControlKeyOf; dispatch namespaces here.</summary>
    private string ListenerKeyOf(BrowserDocument.Node node) =>
        ChildScopeOf(node) is { } scope ? ChildScopeKey(scope) + "\0" + node.Id : node.Id;

    private IntPtr MakeWrapper(IntPtr jsClass, BrowserDocument.Node node) =>
        MakeWrapper(jsClass, node, ChildScopeOf(node));

    /// <summary>Wraps a node, honoring an explicit child scope (the
    /// createElement family passes the creating target's scope;

    /// ChildScopeOf covers every node already parented in a child
    /// tree). Scoped nodes never touch the shared caches or
    /// seenNodes: their ids collide with page ids, and sharing
    /// would hand back the page's wrapper. Null scope is the
    /// existing page path, unchanged.</summary>
    private IntPtr MakeWrapper(IntPtr jsClass, BrowserDocument.Node node, BrowserDocument? scope)
    {
        if (scope is not null)
        {
            if (!scopedWrappers.TryGetValue(scope, out var inner))
                scopedWrappers[scope] = inner = new(StringComparer.Ordinal);
            if (inner.TryGetValue(node.Id, out var scoped)) return scoped;
            var scopedHandle = GCHandle.Alloc(new Target(this, node) { Scope = scope });
            var scopedObj = JSObjectMake(context, jsClass, GCHandle.ToIntPtr(scopedHandle));
            JSValueProtect(context, scopedObj);
            inner[node.Id] = scopedObj;
            return scopedObj;
        }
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
        // their chain; text nodes take the dedicated Text class
        // (S1), whose chain carries splitText and, through
        // Text.prototype's parent, the registered CharacterData
        // members; comment nodes take the dedicated Comment class
        // (S3), whose adopted class prototype IS
        // Comment.prototype; fragment records, template contents
        // and shadow roots take their adopted-prototype classes
        // (S3); SVG-subtree elements take the SVG classes (S3);
        // HTML elements
        // whose tag S2 homed accessors on take that interface's
        // dedicated class (below); every other node takes the
        // shared element class. SVG-subtree
        // scripts keep the
        // shared class: they are SVGScriptElement territory, not
        // HTML scripts. The population tests are the S0
        // classification's (Classify, below); the class-
        // availability conditions stay here -- they are
        // installation state, not classification.
        var classification = Classify(node);
        var wrapperClass = elementClass;
        if (classification.IsScriptElement && scriptElementClass != IntPtr.Zero)
            wrapperClass = scriptElementClass;
        // S3: shadow roots route here too (X4 resolved): the
        // shadow facade path (WrapShadowRoot) consults this same
        // classification-driven routing, so the two historical
        // entry points converge on the one shadow class, and
        // MakeWrapper's per-node cache makes the wrapper unique.
        else if (classification.IsShadowRoot && shadowRootClass != IntPtr.Zero)
            wrapperClass = shadowRootClass;
        else if (classification.IsText && textClass != IntPtr.Zero)
            wrapperClass = textClass;
        // S3: comment nodes take the dedicated Comment class, so
        // a comment's chain is Comment -> CharacterData -> Node:
        // the spec ancestry with exact immediate identity.
        else if (classification.IsComment && commentClass != IntPtr.Zero)
            wrapperClass = commentClass;
        else if (classification.IsCharacterData && characterDataClass != IntPtr.Zero)
            wrapperClass = characterDataClass;
        // S3: fragment records and template contents take the
        // dedicated fragment class (its class prototype is
        // DocumentFragment.prototype by adoption), so their
        // chains never reach Element.prototype -- the ancestry
        // correction the unified Element brand composes with.
        else if ((classification.IsFragment || classification.IsTemplateContent) && fragmentClass != IntPtr.Zero)
            wrapperClass = fragmentClass;
        // S3 / S2b: SVG-subtree elements take the SVG classes, so
        // their chains run SVG(A)Element -> Element -> Node and
        // never pass HTMLElement.prototype (an SVG element's
        // hidden / lang read absent, Chrome's shape; until this
        // step the shared element class borrowed the HTMLElement
        // surface and its brand rejected on read).
        else if (classification.IsSvgElement && svgElementClass != IntPtr.Zero)
            wrapperClass = classification.Name is not null
                && classification.Name.Equals("a", StringComparison.OrdinalIgnoreCase)
                && svgAElementClass != IntPtr.Zero ? svgAElementClass
                // S5: the graphics population takes the
                // SVGGraphicsElement class (adopted onto that
                // interface's prototype in InstallInterfaces),
                // so getBBox resolves through their chains.
                : classification.IsSvgGraphicsElement && svgGraphicsElementClass != IntPtr.Zero ? svgGraphicsElementClass
                : svgElementClass;
        // S5: unknown elements take the HTMLUnknownElement
        // class, adopted onto that interface's prototype in
        // InstallElementInterfaces, so their wrapper identity
        // matches the hasInstance answer (before S5 they shared
        // the generic element class).
        else if (classification.IsElement && !classification.InSvgSubtree
            && IsHtmlUnknownElement(node) && unknownElementClass != IntPtr.Zero)
            wrapperClass = unknownElementClass;
        // S2: HTML elements whose tag has a dedicated interface
        // class take it, so the per-interface registered
        // accessors are in their chain. The population is the
        // classification's: an Element-kind node outside any SVG
        // subtree, in the HTML namespace (or the namespace-free
        // script-created case), under a routed tag name.
        else if (classification.IsElement && !classification.InSvgSubtree
            && classification.Namespace is null or "http://www.w3.org/1999/xhtml"
            && classification.Name is not null
            && TagInterfaceByTag.TryGetValue(classification.Name.ToLowerInvariant(), out var interfaceName)
            && tagInterfaceClasses.TryGetValue(interfaceName, out var tagClass))
            wrapperClass = tagClass;
        var wrapper = MakeWrapper(wrapperClass, node);
        MaybeUpgradeOnWrap(node);
        return wrapper;
    }

    /// <summary>Upgrades a freshly wrapped element when its tag was
    /// defined before the wrapper existed (parser, innerHTML and
    /// createElement paths all land here). Already-customized nodes
    /// and in-flight upgrades are skipped; a throwing constructor
    /// leaves the element uncustomized.</summary>
    /// <summary>Upgrades an inserted subtree: every element in the
    /// inserted tree (shadow-including) whose tag is a registered
    /// custom element constructs now, per the DOM insert steps.
    /// Without this, elements stamped after their define (router
    /// outlets, innerHTML panels) stay uncustomized: wrappers miss
    /// the class identity, instanceof checks fail, and app code
    /// falls back to new-on-the-constructor. MaybeUpgradeOnWrap
    /// carries every guard (template inertness, already-customized,
    /// in-flight, child scopes).</summary>
    private void UpgradeInsertedSubtree(BrowserDocument.Node node)
    {
        if (disposed) return;
        if (node.Kind == BrowserNodeKind.Element) MaybeUpgradeOnWrap(node);
        foreach (var descendant in document.DescendantsIncludingShadows(node))
            if (descendant.Kind == BrowserNodeKind.Element) MaybeUpgradeOnWrap(descendant);
    }

    private void MaybeUpgradeOnWrap(BrowserDocument.Node node)
    {
        if (disposed || node.Kind != BrowserNodeKind.Element || node.Name is null) return;
        // Child-document nodes are never upgraded (iframes
        // block-out): definitions live per realm and the child has
        // no registry, so its elements stay unresolved. (This also
        // keeps child ids -- sequential per store -- out of the
        // page-keyed customizedElements map.)
        if (ChildScopeOf(node) is not null) return;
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

    // T1 brand gate: only MakeStyleWrapper/MakeComputedStyleWrapper products
    // resolve; any other receiver (class prototypes, foreign objects) is an
    // illegal invocation and reads back as absent, matching the sibling
    // WrapElement brand discipline.
    private static Target? StyleWrapperTargetOf(IntPtr obj)
        => styleWrapperHandles.Contains(obj) ? TargetOf(obj) : null;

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
    /// receiver. Non-customized receivers never decline.
    ///
    /// The wrapper also runs the raw setter inside the script
    /// operation boundary (Begin/EndScriptOperation), as every
    /// registered-member dispatch does: a class-table setter is
    /// a member dispatch, and a mutation it makes (an href or
    /// src write above all) must drain the candidate queues at
    /// its own boundary. Without the boundary the candidate
    /// waited for some later registered dispatch to drain it --
    /// and a property set that was the last operation before an
    /// async wait never drained at all (the section-155 finding:
    /// link.href = ... on a connected stylesheet link never
    /// refetched). WrapStaticGet carries the same boundary for
    /// uniformity with the registered getters.</summary>
    private SetPropertyCallback WrapStaticSet(string name, SetPropertyCallback raw)
    {
        SetPropertyCallback wrapped = (ctx, obj, propertyName, value, out exception) =>
        {
            if (DeclinesToCustomPrototype(ctx, obj, name))
            {
                exception = IntPtr.Zero;
                return false;
            }
            var bindings = SafeTargetOf(obj)?.Bindings;
            if (bindings is null) return raw(ctx, obj, propertyName, value, out exception);
            bindings.BeginScriptOperation();
            try { return raw(ctx, obj, propertyName, value, out exception); }
            finally { bindings.EndScriptOperation(); }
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
            var bindings = SafeTargetOf(obj)?.Bindings;
            if (bindings is null) return raw(ctx, obj, propertyName, out exception);
            bindings.BeginScriptOperation();
            try { return raw(ctx, obj, propertyName, out exception); }
            finally { bindings.EndScriptOperation(); }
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
        if (target.Scope is not null) return false;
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

    private readonly List<CallAsFunctionCallback> staticCallWrappers = new();

    /// <summary>The function-table half of the class-table
    /// dispatch boundary (see WrapStaticSet): a table function
    /// (el.remove(), setAttributeNS, getAttributeNS, ...) is a
    /// member dispatch like any registered method, so it runs
    /// inside the same operation boundary and its mutations
    /// drain at its own end.</summary>
    private CallAsFunctionCallback WrapStaticCall(CallAsFunctionCallback raw)
    {
        CallAsFunctionCallback wrapped = (ctx, function, thisObject, count, arguments, out exception) =>
        {
            var bindings = SafeTargetOf(thisObject)?.Bindings;
            if (bindings is null) return raw(ctx, function, thisObject, count, arguments, out exception);
            bindings.BeginScriptOperation();
            try { return raw(ctx, function, thisObject, count, arguments, out exception); }
            finally { bindings.EndScriptOperation(); }
        };
        staticCallWrappers.Add(wrapped);
        return wrapped;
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
                callAsFunction = Marshal.GetFunctionPointerForDelegate(WrapStaticCall(entries[i].Call)),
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










































    // ---- form controls: value / focus / activation through the bridge ----










    // ---- gauge elements (progress / meter): numeric IDL attributes
    // reflecting the content attributes through GaugeValues ----





    // ---- IDL reflection sweep (surface 4): generic




















    // ---- IDL reflection sweep (surface 4): custom













    private static readonly string[] AutocapitalizeKeywords = ["off", "none", "on", "sentences", "words", "characters"];












    private static readonly string[] ButtonCommandKeywords =
        ["show-popover", "hide-popover", "toggle-popover", "show-modal", "close", "request-close", "show-picker"];



    private static readonly string[] InputTypeKeywords =
        ["hidden", "text", "search", "tel", "url", "email", "password", "date", "month",
         "week", "time", "datetime-local", "number", "range", "color", "checkbox", "radio",
         "file", "submit", "image", "reset", "button"];




























    // IDL reflection sweep (surface 4): the limited-to-known-values
    // keyword tables. Canonical form is the table entry (always
    // lowercase); comparison is ASCII case-insensitive. A missing
    // or invalid default of null means "no keyword" ("" for
    // non-nullable IDL, null for nullable IDL).
    private static readonly string[] DirKeywords = ["ltr", "rtl", "auto"];
    private static readonly string[] FetchPriorityKeywords = ["high", "low", "auto"];
    private static readonly string[] PreloadKeywords = ["none", "metadata", "auto"];
    private static readonly string[] LoadingKeywords = ["lazy", "eager"];
    private static readonly string[] DecodingKeywords = ["async", "sync", "auto"];
    private static readonly string[] CrossOriginKeywords = ["anonymous", "use-credentials"];
    private static readonly string[] ColorSpaceKeywords = ["limited-srgb", "display-p3"];
    private static readonly string[] TrackKindKeywords = ["subtitles", "captions", "descriptions", "chapters", "metadata"];
    private static readonly string[] ScopeKeywords = ["row", "col", "rowgroup", "colgroup"];
    private static readonly string[] MethodKeywords = ["get", "post", "dialog"];
    private static readonly string[] EnctypeKeywords = ["application/x-www-form-urlencoded", "multipart/form-data", "text/plain"];
    private static readonly string[] OnOffKeywords = ["on", "off"];
    private static readonly string[] WrapKeywords = ["soft", "hard"];
    private static readonly string[] EnterKeyHintKeywords = ["enter", "done", "go", "next", "previous", "search", "send"];
    private static readonly string[] InputModeKeywords = ["none", "text", "tel", "url", "email", "numeric", "decimal", "search"];
    private static readonly string[] PopoverKeywords = ["none", "manual", "auto"];
    private static readonly string[] PopoverTargetActionKeywords = ["toggle", "show", "hide"];
    private static readonly string[] ClosedByKeywords = ["any", "closerequest", "none"];
    private static readonly string[] ShadowRootModeKeywords = ["open", "closed"];
    private static readonly string[] ShadowRootSlotAssignmentKeywords = ["named", "manual"];
    private static readonly string[] AsKeywords =
        ["audio", "audioworklet", "document", "embed", "font", "frame", "iframe", "image",
         "json", "manifest", "object", "paintworklet", "report", "script", "serviceworker",
         "sharedworker", "style", "text", "track", "video", "worker", "xslt"];


    // ---- text selection facets ----









    // ---- interface migration S5: Node completeness and the new
    // implementations behind group 12's registrations -----------


















    // ---- ChildNode before / after / replaceWith (S5) -----------















    // ---- constraint validation facets ----








    // ---- details and dialog: the open attribute as an IDL
    // property, and the dialog's show/showModal/close ----












    // ---- getSelection: a deliberately small, read-mostly surface
    // over the host's page selection. anchor/focus ends, collapse
    // state, rangeCount (0 or 1), type, toString() and
    // removeAllRanges(). There are no Range objects: getRangeAt,
    // addRange, collapse and setBaseAndExtent do not exist here,
    // and no Selection API conformance is claimed (see the
    // architecture doc's selection notes). ----



























    // ---- the style object (a minimal CSSStyleDeclaration) ---------------






    // ---- CSSStyleDeclaration methods (host-backed) ----------------------
    // One realm-level JS shim per method (the GetComputedGetPropertyValueFn
    // pattern): the shim forwards `this` to a __nct* host function, which
    // resolves the wrapper's Target. Function identity is stable across
    // accesses and shared by every style wrapper in the realm.

    private readonly Dictionary<string, IntPtr> styleMethodFns = new();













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
    private static readonly SetPropertyCallback setAnimationStartTime = SetAnimationStartTime;
    private static readonly GetPropertyCallback getAnimationName = GetAnimationName;
    private static readonly GetPropertyCallback getTransitionProperty = GetTransitionProperty;
    private static readonly GetPropertyCallback getAnimationId = GetAnimationId;
    private static readonly SetPropertyCallback setAnimationId = SetAnimationId;
    private static readonly GetPropertyCallback getAnimationEffect = GetAnimationEffect;
    private static readonly SetPropertyCallback setAnimationEffect = SetAnimationEffect;
    private static readonly GetPropertyCallback getAnimationTimeline = GetAnimationTimeline;
    private static readonly SetPropertyCallback setAnimationTimeline = SetAnimationTimeline;
    private static readonly GetPropertyCallback getAnimationPlaybackRate = GetAnimationPlaybackRate;
    private static readonly SetPropertyCallback setAnimationPlaybackRate = SetAnimationPlaybackRate;
    private static readonly GetPropertyCallback getAnimationPending = GetAnimationPending;
    private static readonly GetPropertyCallback getAnimationReplaceState = GetAnimationReplaceState;
    private static readonly GetPropertyCallback getAnimationReady = GetAnimationReady;
    private static readonly GetPropertyCallback getAnimationFinished = GetAnimationFinished;
    private static readonly GetPropertyCallback getAnimationOnFinish = GetAnimationOnFinish;
    private static readonly SetPropertyCallback setAnimationOnFinish = SetAnimationOnFinish;
    private static readonly GetPropertyCallback getAnimationOnCancel = GetAnimationOnCancel;
    private static readonly SetPropertyCallback setAnimationOnCancel = SetAnimationOnCancel;
    private static readonly GetPropertyCallback getAnimationOnRemove = GetAnimationOnRemove;
    private static readonly SetPropertyCallback setAnimationOnRemove = SetAnimationOnRemove;
    private static readonly CallAsFunctionCallback callAnimationFinish = CallAnimationFinish;
    private static readonly CallAsFunctionCallback callAnimationReverse = CallAnimationReverse;
    private static readonly CallAsFunctionCallback callAnimationPersist = CallAnimationPersist;
    private static readonly CallAsFunctionCallback callAnimationCommitStyles = CallAnimationCommitStyles;
    private static readonly CallAsFunctionCallback callAnimationUpdatePlaybackRate = CallAnimationUpdatePlaybackRate;

    private sealed record AnimationTarget(DomBindings Bindings, string AnimationId, long Generation, JsAnimationState? Js);










    private IntPtr computedGetPropertyValueJsFn;


    private readonly Dictionary<string, IntPtr> computedStyleStubFns = new();
























    // ---- CharacterData surface ------------------------------------------------














    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
        { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr" };




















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
        // F4: the detached document's top-level child list (the
        // virtual document node's children). The engine store has
        // no node for the detached document itself, so document
        // appendChild/insertBefore/replaceChild/removeChild and
        // the documentElement getter read this list: it starts as
        // [html] (or the DOMParser root) and the mutation methods
        // below keep it exact. Nodes stay parentless in the shared
        // store, keyed by Key for adoption.
        public readonly List<BrowserDocument.Node> Roots = new();
        public IntPtr Object;
        public IntPtr ImplementationObject;
    }















    // ---- slot surface (tranche 4) -------------------------------------
















































    // ---- document surface -----------------------------------------------------




    // ---- A3.1: document.scripts and the lifecycle surface ----------


    // ---- document.all (HTMLAllCollection) -------------------------


    /// <summary>The document's ready state, driven by the view's
    /// lifecycle: "loading" from bindings construction (the state
    /// page scripts observe while they run), "interactive" when
    /// the view reaches its DOMContentLoaded step, "complete" at
    /// its load step (BrowserPageView sets both through the
    /// engine, in dispatch order). A detached document is complete
    /// at creation and reports so through its own table.</summary>
    internal string DocumentReadyState { get; private set; } = "loading";

    internal void SetDocumentReadyState(string state) => DocumentReadyState = state;















    // ---- selectors, relatives, classList --------------------------------------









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
        // G5: names this reconciler has mirrored into object
        // storage (tag/class/htmlimg kinds). Reads always resolve
        // live; the sets exist so access can tell a mirrored name
        // (serve live, refuse delete) from a user-owned name (fall
        // through to storage, converge on delete). PutNames holds
        // names the emulated put stored (defineProperty expandos
        // are invisible to native code, so absence from both sets
        // with a supported name means user-defined-by-define).
        public readonly HashSet<string> SyncedNames = new(StringComparer.Ordinal);
        public readonly HashSet<string> PutNames = new(StringComparer.Ordinal);
        public readonly HashSet<string> ShadowedNames = new(StringComparer.Ordinal);

        public IReadOnlyList<BrowserDocument.Node> Current()
        {
            if (Kind == "children") return Scope.Children.Where(n => n.Kind == BrowserNodeKind.Element).ToArray();
            if (Kind == "formControls" || Kind == "formControlsNamed")
                return FormControlsOf(Bindings, Scope, Kind == "formControlsNamed" ? Query : null);
            // Store-aware (iframes block-out): a scoped collection
            // searches the child store, never the page store.
            var all = (Bindings.ChildScopeOf(Scope) ?? Bindings.document).Descendants(Scope).Where(n => n.Kind == BrowserNodeKind.Element);
            if (Kind == "all")
            {
                // Scoped at the document node this is every element
                // in the document; scoped at an element (a detached
                // document's root) the scope element is itself a
                // member, ahead of its descendants.
                if (Scope.Kind != BrowserNodeKind.Element) return all.ToArray();
                var withRoot = new List<BrowserDocument.Node> { Scope };
                withRoot.AddRange(all);
                return withRoot;
            }
            if (Kind == "tag")
            {
                if (Query == "*") return all.ToArray();
                return all.Where(n => string.Equals(n.Name, Query,
                    n.Namespace is null or "http://www.w3.org/1999/xhtml" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)).ToArray();
            }
            if (Kind == "htmlimg")
            {
                // G5: document.images -- HTML img elements only (a
                // foreign-namespace img or an input[type=image] is
                // not a member).
                return all.Where(n => string.Equals(n.Name, "img", StringComparison.OrdinalIgnoreCase)
                    && (n.Namespace is null or "" or "http://www.w3.org/1999/xhtml")).ToArray();
            }
            if (Kind == "tagns")
            {
                // S5: getElementsByTagNameNS. The query carries
                // namespace + \u0001 + local name. A node's
                // effective namespace normalizes the store's null
                // (and empty) to the XHTML namespace -- the same
                // normalization GetAttributeNS applies -- so an
                // empty namespace argument matches nothing in an
                // HTML document, as in Chrome; "*" is the
                // wildcard on either axis, and the local-name
                // comparison is case-insensitive exactly for
                // XHTML-namespace nodes.
                var sep = Query.IndexOf('\u0001');
                var ns = Query[..sep];
                var local = Query[(sep + 1)..];
                return all.Where(n =>
                {
                    var effective = string.IsNullOrEmpty(n.Namespace) ? "http://www.w3.org/1999/xhtml" : n.Namespace;
                    if (ns != "*" && !string.Equals(effective, ns, StringComparison.Ordinal)) return false;
                    if (local == "*") return true;
                    return string.Equals(n.Name, local,
                        effective == "http://www.w3.org/1999/xhtml" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
                }).ToArray();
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






    // S3: the canonical attribute-object producer. An
    // element-owned attribute has ONE wrapper object per
    // (owner, namespace, local name), shared by the NamedNodeMap
    // entries, getAttributeNode and setAttributeNode's return --
    // Chrome's stable Attr identity (the section 141 record's
    // first limitation, closed here). The value and ownerElement
    // getters read through to the store while the attribute is
    // owned (the second limitation), and the removal paths
    // detach the canonical object (DetachAttr) so a removed
    // attribute keeps its last value with a null owner.
    private readonly Dictionary<string, IntPtr> attrWrappers = new(StringComparer.Ordinal);



















    // ---- Element traversal + className (A3.3, new) -------------------------









    // ---- core Node surface: nodeType, child/sibling navigation, dataset ---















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


























    private static readonly GetPropertyCallback getStorageEventKey = GetStorageEventKey;
    private static readonly GetPropertyCallback getStorageEventOldValue = GetStorageEventOldValue;
    private static readonly GetPropertyCallback getStorageEventNewValue = GetStorageEventNewValue;
    private static readonly GetPropertyCallback getStorageEventUrl = GetStorageEventUrl;
    private static readonly GetPropertyCallback getStorageEventStorageArea = GetStorageEventStorageArea;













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

    // One fillStyle/strokeStyle slot: a parsed color plus the
    // assigned text, or a live gradient/pattern object (the JS
    // wrapper is kept so the getter returns the same object).
    private sealed class CanvasPaintSlot
    {
        public CanvasColor Color = new(0, 0, 0, 255);
        public string Text = "#000000";
        public CanvasGradientState? Gradient;
        public CanvasPatternState? Pattern;
        public IntPtr LiveObject;
        public CanvasPaintSlot Clone() => new()
        {
            Color = Color, Text = Text, Gradient = Gradient, Pattern = Pattern, LiveObject = LiveObject,
        };
    }

    private sealed class CanvasState
    {
        public required BrowserDocument.Node Node;
        public int StoreWidth = 300;
        public int StoreHeight = 150;
        public List<CanvasPathOp> PathOps = [];
        public CanvasPaintSlot Fill = new();
        public CanvasPaintSlot Stroke = new();
        public double LineWidth = 1;
        public string LineCap = "butt";
        public string LineJoin = "miter";
        public double MiterLimit = 10;
        public List<double> LineDash = [];
        public double LineDashOffset = 0;
        public double GlobalAlpha = 1;
        public string Composite = "source-over";
        public CanvasColor ShadowColor = new(0, 0, 0, 0);
        public string ShadowColorText = "rgba(0, 0, 0, 0)";
        public double ShadowBlur = 0;
        public double ShadowX = 0;
        public double ShadowY = 0;
        public string FontText = "10px sans-serif";
        public CanvasFont Font = new(10, ["sans-serif"], "normal", "normal");
        public string TextAlign = "start";
        public string TextBaseline = "alphabetic";
        public string Direction = "inherit";
        public bool Smoothing = true;
        public string SmoothingQuality = "low";
        // The canvas 2D `filter` string, stored and serialized here
        // and applied by the store's brush mapping (G5).
        public string Filter = "none";
        // Current transform matrix (a, b, c, d, e, f).
        public double A = 1, B = 0, C = 0, D = 1, E = 0, F = 0;
        public Stack<CanvasSavedState> Saved = new();
        public IntPtr ContextObject;
    }

    // Everything save() preserves (the current default path is not
    // part of the drawing state, so PathOps is not captured).
    private sealed class CanvasSavedState
    {
        public required CanvasPaintSlot Fill;
        public required CanvasPaintSlot Stroke;
        public double LineWidth;
        public string LineCap = "butt";
        public string LineJoin = "miter";
        public double MiterLimit;
        public List<double> LineDash = [];
        public double LineDashOffset;
        public double GlobalAlpha;
        public string Composite = "source-over";
        public CanvasColor ShadowColor;
        public string ShadowColorText = "";
        public double ShadowBlur, ShadowX, ShadowY;
        public string FontText = "";
        public CanvasFont Font;
        public string TextAlign = "";
        public string TextBaseline = "";
        public string Direction = "";
        public bool Smoothing;
        public string SmoothingQuality = "";
        public string Filter = "";
        public double A, B, C, D, E, F;
    }

    // Per-canvas WebGL state. The live JS context object is cached
    // here (as CanvasState does for 2d); the backing GL surface lives
    // behind the bridge under BridgeContextId. The full method table
    // lands on the context object with B3.
    private sealed class WebGlState
    {
        public required BrowserDocument.Node Node;
        public required WebGlContextAttributes Attributes;
        public string BridgeContextId = "";
        public IntPtr ContextObject;
        public int Error;
        public bool FlipY = true;
        public bool PremultiplyAlpha = true;
        public uint UnpackColorspace = 0x9244;
        public int PackAlignment = 4;
        public int UnpackAlignment = 4;
        public int UnpackRowLength;
        public int UnpackImageHeight;
        public int UnpackSkipPixels;
        public int UnpackSkipRows;
        public int UnpackSkipImages;
        public int PackRowLength;
        public int PackSkipPixels;
        public int PackSkipRows;
        public int MaxVertexAttribs;
        public int StoreWidth = 300;
        public int StoreHeight = 150;
        public bool ContextLost;
        public bool LossErrorPending;
        public bool LossPrevented;
        public bool IsWebGL2;
        public Dictionary<int, int> ActiveQueries = new();
        public bool TransformFeedbackActive;
        public bool TransformFeedbackPaused;
        public readonly Dictionary<string, IntPtr> Extensions = new(StringComparer.Ordinal);
        public readonly List<IntPtr> Wrappers = new();
        public readonly List<WebGlObjectState> Objects = [];
        public readonly Dictionary<(int Program, string Name), IntPtr> UniformLocations = new();
        public readonly Dictionary<IntPtr, (int Program, string Name, int Handle)> UniformLocationInfo = new();
    }

    // One live WebGL object (buffer, framebuffer, renderbuffer,
    // texture, program, shader). The JS wrapper carries this record
    // as private data, so label reads are live and delete/is resolve
    // without a registry lookup. Shaders ride the same record with
    // IsShader set, since their bridge calls take a type.
    private sealed class WebGlObjectState
    {
        public required WebGlState Owner;
        public GlObjectKind Kind;
        public bool IsShader;
        public int Handle;
        public bool Deleted;
        public string Label = "";
        public IntPtr Wrapper;
        public bool TexDefined;
        public int TexWidth;
        public int TexHeight;
        public int TexDepth;
        public int TexFormat;
        public int TexInternal;
        public long BufSize;
        public long Handle64;
        public int ShaderType;
        public string? ShaderSource;
        public string? ManagedCompileError;
    }

    private sealed class CanvasStyleHook(CanvasState state, string property)
    {
        public CanvasState State = state;
        public string Property = property;
    }

    private sealed class CanvasPath2DState
    {
        public List<CanvasPathOp> Ops = [];
        public IntPtr Wrapper;
    }

    private sealed class CanvasGradientState
    {
        public CanvasGradientPaint Paint = new();
        public IntPtr Wrapper;
    }

    private sealed class CanvasPatternState
    {
        // Transform lives on the paint so setTransform updates the
        // live shared object used by later draws.
        public CanvasPatternPaint Paint = new();
        public IntPtr Wrapper;
    }

    private sealed class CanvasImageDataState
    {
        public int Width, Height;
        public byte[] Rgba = [];
        public IntPtr DataArray;
        public IntPtr Wrapper;
    }

    private sealed class CanvasBitmapState
    {
        public string HandleId = "";
        public int Width, Height;
        public bool Closed;
        public IntPtr Wrapper;
    }

    /// <summary>Named, recorded canvas no-ops: exposed members the
    /// adapter deliberately does not paint. Calling them never
    /// throws and never draws; the names are asserted by checks.</summary>
    internal static readonly string[] CanvasPlaceholderNames =
    [
        "filter",
        "video drawImage source",
        "video createPattern source",
        "createImageBitmap resize/options",
    ];





    // Wrapper identity for canvas value objects (Path2D,
    // gradients, patterns, ImageData, bitmaps): plain JS objects
    // carry no private data, so each wrapper is protected for the
    // bindings' life and resolved through these maps.
    private readonly Dictionary<IntPtr, CanvasPath2DState> canvasPath2Ds = new();
    private readonly Dictionary<IntPtr, CanvasGradientState> canvasGradients = new();
    private readonly Dictionary<IntPtr, CanvasPatternState> canvasPatterns = new();
    private readonly Dictionary<IntPtr, CanvasImageDataState> canvasImageDatas = new();
    private readonly Dictionary<IntPtr, CanvasBitmapState> canvasBitmaps = new();














































    // The validated globalCompositeOperation assignments; anything
    // else is ignored and the previous value holds.
    private static readonly HashSet<string> CanvasCompositeOps = new(StringComparer.Ordinal)
    {
        "source-over", "source-in", "source-out", "source-atop",
        "destination-over", "destination-in", "destination-out", "destination-atop",
        "lighter", "copy", "xor", "multiply", "screen", "overlay",
        "darken", "lighten", "color-dodge", "color-burn", "hard-light", "soft-light",
        "difference", "exclusion", "hue", "saturation", "color", "luminosity",
    };


















































    private sealed class ClassListTarget(Target element, string attribute = "class")
    {
        public Target Element = element;
        // The reflected content attribute: "class" for classList,
        // "sandbox" for the iframe sandbox token set (block-out).
        // Reads re-parse the live attribute and writes go through
        // the element's own document scope, so both lists stay live
        // and store-correct without a second implementation.
        public string Attribute = attribute;
        public IntPtr AddFn;
        public IntPtr RemoveFn;
        public IntPtr ContainsFn;
        public IntPtr ToggleFn;
        public IntPtr ItemFn;
        public IntPtr ToStringFn;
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
        // Legacy press identity: MouseEvent.which (button+1 on
        // press-type events, 1 while held on move-type events) and
        // KeyboardEvent keyCode/which/charCode. Constructors read
        // them from the init dict (init wins); real input paths set
        // them from the press. Leaflet gates dragging on which and
        // keyboard pan on keyCode, so synthetic events that omit
        // them read 0 where Chrome reads the press.
        public int Which, KeyCode, CharCode;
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
        public string PropertyName = "";
        public double ElapsedTime;
        public string PseudoElement = "";
        // ErrorEvent (G3): the error-reporting payload.
        public string ErrorMessage = "";
        public string ErrorFilename = "";
        public double ErrorLineno;
        public double ErrorColno;
        public IntPtr ErrorValue;
        // StorageEvent (section 272): the mutation payload, read by
        // the storage event class's getters; the area is the
        // receiving document's own storage object (protected at
        // construction when it came from page script).
        public string? StorageKey, StorageOldValue, StorageNewValue;
        public string StorageUrl = "";
        public IntPtr StorageAreaValue;
        // MessageEvent (T6): the message payload, read by the
        // message event class's getters; a value from page script
        // is protected at construction like CustomEvent detail.
        public IntPtr MessageDataValue;
        public bool MessageHasData;
        public string MessageOrigin = "";
        public string MessageLastEventId = "";
        public IntPtr MessageSourceValue;
        public IntPtr MessagePortsValue;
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
        // S3: the canonical-wrapper cache key (owner node id +
        // namespace + local name) while this attribute is the
        // element-owned canonical object; null for detached and
        // created attributes, which are never cached.
        public string? CacheKey;
    }

    private sealed class AttrHolder(AttrState state) { public AttrState State = state; }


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












    /// <summary>A resolved EventTarget receiver: the bindings that
    /// own it, its listener-bucket key in the one registry, the JS
    /// receiver object, and its facade node when it has one.</summary>
    private sealed record EventTargetReceiver(DomBindings Bindings, string Key, IntPtr Self, BrowserDocument.Node? Node);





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






    /// <summary>Dispatches a bubbling event from the target up through its
    /// ancestors (document last). Returns true when a listener called
    /// preventDefault. Listener exceptions are collected into DispatchErrors.</summary>
    public List<string> DispatchErrors { get; } = [];




    private static readonly CallAsFunctionCallback callDispatchEvent = CallDispatchEvent;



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

    /// <summary>Migrates a JSObjectMakeConstructor-based global to an
    /// evaluated factory function (section 83 follow-on: constructor
    /// objects report typeof 'object' on this build). The old object
    /// donates its .prototype linkage and any listed statics; the
    /// constructor registry entry moves to the factory, which becomes
    /// the global. The interface name re-registers only when the
    /// predicate dispatch already answers it (Animation family);
    /// otherwise instanceof keeps the ordinary walk fallback, which
    /// the genuine prototype chain now satisfies. Instance behavior
    /// is unchanged (same classes).</summary>
    private void MigrateCtorToFactory(ref IntPtr ctorField, IntPtr factoryFunc, string name, string[] statics, string? interfaceName = null)
    {
        var proto = GetNamedProp(context, ctorField, "prototype");
        foreach (var s in statics) SetProp(factoryFunc, s, GetNamedProp(context, ctorField, s));
        constructorBindings.Remove(ctorField);
        if (interfaceName is not null) interfaceNames.Remove(ctorField);
        ctorField = factoryFunc;
        constructorBindings[ctorField] = this;
        if (interfaceName is not null) interfaceNames[ctorField] = interfaceName;
        InstallInterfaceIdentity(ctorField, proto);
        SetGlobal(name, ctorField);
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

    // ---- S0: the authoritative node-interface classification --------
    // Interface-exposure coherence, step S0 (see the ledger): ONE
    // bindings-level classification of a wrapped node, consulted by
    // every consumer that answers "what interface kind is this
    // node" -- wrapper selection (WrapElement), interface
    // membership (InterfaceHasInstance) and receiver validation
    // (BrandTarget). Before S0 each of the three re-derived the
    // answer from the raw records (the facade node kind, the SVG
    // ancestor walk, the bindings fragment record, the facade
    // shadow and template records), and the derivations did not
    // all agree. The disagreements are properties of how the
    // consumers compose the fields below, and they are recorded
    // in the ledger as S3/S4 inputs (the Fragment brand's
    // population is wider than DocumentFragment membership on
    // shadow roots; the strict Element population excludes what
    // Element membership accepts; a template content's
    // fragment-ness by the bindings record depends on whether its
    // id reached fragmentIds, while membership also consults the
    // facade template record). S0 changes WHERE the answers come
    // from, not the answers: each consumer composes exactly its
    // previous predicate from these fields, so the disagreements
    // stay visible in one place until their step resolves them.
    // A consumer must not re-derive a population from the raw
    // records; new populations are added here.

    /// <summary>The classification of one facade node, computed by
    /// <see cref="Classify"/> from the node's own records: its
    /// facade kind, name and namespace, the SVG-subtree walk, the
    /// bindings fragment record (fragmentIds), the facade's
    /// shadow-root and template-content records (HostOf /
    /// TemplateHostOf), and the facade's template-element
    /// predicate. The facade has exactly four node kinds
    /// (Document, Element, Text, Comment); fragments, shadow
    /// roots and template contents are Element-kind nodes told
    /// apart by those side records, which is why the record
    /// carries the side records as separate fields instead of
    /// folding them into one kind: the consumers' populations
    /// differ exactly in which records they consult
    /// (DocumentFragment membership is IsFragment or
    /// IsTemplateContent; the Fragment brand is IsFragment or
    /// IsShadowRoot; the strict Element population is IsElement
    /// with neither a fragment nor a shadow record).</summary>
    private readonly record struct NodeInterfaceClassification(
        BrowserNodeKind Kind,
        string? Name,
        string? Namespace,
        bool InSvgSubtree,
        bool IsFragment,
        bool IsTemplateContent,
        bool IsShadowRoot,
        bool IsTemplateElement)
    {
        public bool IsElement => Kind == BrowserNodeKind.Element;
        public bool IsDocument => Kind == BrowserNodeKind.Document;
        public bool IsCharacterData => Kind is BrowserNodeKind.Text or BrowserNodeKind.Comment;
        public bool IsText => Kind == BrowserNodeKind.Text;
        public bool IsComment => Kind == BrowserNodeKind.Comment;

        /// <summary>The pure element population (interface
        /// migration S3): an Element-kind node carrying none of
        /// the fragment / template-content / shadow-root records.
        /// This is Chrome's Element membership shape -- fragments,
        /// template contents and shadow roots are not Elements --
        /// and, since S3's ancestry work gives those kinds chains
        /// that never reach Element.prototype, it is also the one
        /// Element brand population: membership and receiver
        /// validation finally compose the same predicate (the S0
        /// disagreements X1-X3 resolve on these fields; see
        /// BrandTarget and InterfaceHasInstance).</summary>
        public bool IsPureElement => IsElement && !IsFragment && !IsTemplateContent && !IsShadowRoot;

        /// <summary>The SVG element population (S3, closing
        /// S2b): an Element-kind node inside an SVG subtree (the
        /// walk) or carrying the SVG namespace (the walk cannot
        /// see a detached foreign element, so the namespace
        /// record is composed in -- the IsHtmlTag precedent).
        /// Serves the SVGElement / SVGAElement brands and
        /// membership arms and WrapElement's SVG routing.</summary>
        public bool IsSvgElement => IsElement
            && (InSvgSubtree || Namespace == "http://www.w3.org/2000/svg");

        /// <summary>The SVGGraphicsElement population (S5): the
        /// SVG graphics tag set -- the elements whose interface
        /// chain passes SVGGraphicsElement (the level S3 recorded
        /// missing between SVGElement and SVGAElement). Serves
        /// the SvgGraphicsElement brand, SVGGraphicsElement
        /// membership and WrapElement's graphics routing. The
        /// anchor is in the set: SVGAElement derives from
        /// SVGGraphicsElement, and its wrappers reach the
        /// interface through their own chain.</summary>
        public bool IsSvgGraphicsElement => IsSvgElement
            && Name is not null && SvgGraphicsNames.Contains(Name);

        private static readonly HashSet<string> SvgGraphicsNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "a", "svg", "g", "switch", "image", "path", "rect", "circle",
            "ellipse", "line", "polyline", "polygon", "text", "tspan",
            "textPath", "use", "foreignObject",
        };

        /// <summary>The HTML script element population: an
        /// Element-kind script outside any SVG subtree -- the
        /// population WrapElement gives the dedicated class and
        /// the ScriptElement brand serves. SVG-subtree scripts are
        /// SVGScriptElement territory, not HTML scripts.</summary>
        public bool IsScriptElement => IsElement && !InSvgSubtree
            && string.Equals(Name, "script", StringComparison.OrdinalIgnoreCase);

        /// <summary>The HTMLElement membership population: an
        /// Element-kind node outside any SVG subtree (fragments,
        /// template contents and shadow roots included -- they are
        /// Element-kind). S3's membership arms compose this with
        /// IsPureElement and the namespace condition (the same
        /// composition the HtmlElement brand uses), so the raw
        /// view remains only as the IsHtmlTag / brand input it
        /// always was.</summary>
        public bool IsHtmlElement => IsElement && !InSvgSubtree;
    }
    /// <summary>Computes the classification of a node from its
    /// records. Consulted by WrapElement, InterfaceHasInstance and
    /// BrandTarget (the last through the receiver's bindings).
    /// Side-effect free; the answer depends on the node only,
    /// never on wrapper or prototype state.</summary>
    /// <summary>The store-qualified key for a node: scope-namespaced
    /// for child-store nodes (iframes block-out), whose ids collide
    /// with page ids -- a bare-id set would confuse a scoped node
    /// with a page node sharing its id, and vice versa. Page nodes
    /// keep bare ids (unchanged). Used for the fragment record and
    /// the shadow-mode map.</summary>
    private string StoreQualifiedId(BrowserDocument.Node node) =>
        ChildScopeOf(node) is { } scope ? ChildScopeKey(scope) + "\0" + node.Id : node.Id;

    private NodeInterfaceClassification Classify(BrowserDocument.Node node)
    {
        // Template/shadow maps are per store: resolve against the
        // node's own document, never the page store (which would
        // miss for scoped nodes and -- worse -- could hit a
        // colliding page id).
        var doc = ChildScopeOf(node) ?? document;
        return new(
            node.Kind,
            node.Name,
            node.Namespace,
            InSvgSubtree(node),
            fragmentIds.Contains(StoreQualifiedId(node)),
            doc.TemplateHostOf(node) is not null,
            doc.HostOf(node) is not null,
            BrowserDocument.IsTemplateElement(node));
    }



    /// <summary>One per-interface brand population (S2): an HTML
    /// element (the classification's IsHtmlElement) under one tag
    /// name. The name comparison is case-insensitive, matching
    /// the classification's own script-element population. The
    /// namespace condition is the classification's own Namespace
    /// field: the SVG-subtree walk cannot see a DETACHED foreign
    /// element (a createElementNS rect has no svg ancestor), so
    /// without it a detached SVG element would pass an HTML
    /// interface's brand; the S2 faces probe measured exactly
    /// that on the hidden borrow. Attached foreign elements are
    /// already excluded by the subtree walk.</summary>
    private static bool IsHtmlTag(NodeInterfaceClassification classification, string tag) =>
        classification.IsHtmlElement
        && classification.Namespace is null or "http://www.w3.org/1999/xhtml"
        && string.Equals(classification.Name, tag, StringComparison.OrdinalIgnoreCase);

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
    private enum ReceiverBrand
    {
        Node, Document, Fragment, ScriptElement, CharacterData, Text,
        // S2: the generalized Element brand, the HTMLElement
        // brand, the HTMLMediaElement brand and one brand per
        // per-element interface S2 homes accessors on. Every
        // population is composed from the classification in
        // BrandTarget (the S0 seam's intended use).
        // S3: ElementStrict is retired -- matches joins the one
        // Element brand (the unification this step performs), and
        // the SVG brands arrive with the S2b chain.
        Element, HtmlElement, SvgElement, SvgAElement, SvgGraphicsElement, HtmlMediaElement,
        HtmlCanvasElement,
        HtmlInputElement, HtmlTextAreaElement, HtmlSelectElement, HtmlButtonElement,
        HtmlFieldSetElement, HtmlOutputElement, HtmlMeterElement, HtmlProgressElement,
        HtmlDataElement, HtmlLiElement, HtmlOptionElement, HtmlLabelElement,
        HtmlFormElement, HtmlIFrameElement, HtmlAnchorElement, HtmlAreaElement,
        HtmlBaseElement, HtmlLinkElement, HtmlImageElement, HtmlSourceElement,
        HtmlTrackElement, HtmlEmbedElement, HtmlDetailsElement, HtmlDialogElement,
        HtmlTemplateElement, HtmlSlotElement,
        // IDL reflection sweep (surface 4): one brand per
        // element interface the sweep registers reflected
        // attributes on. Populations compose from the same
        // IsHtmlTag classification as the S2/S5 brands.
        HtmlBodyElement, HtmlTableElement, HtmlTableCaptionElement, HtmlTableColElement,
        HtmlTableSectionElement, HtmlTableRowElement, HtmlTableCellElement, HtmlObjectElement,
        HtmlVideoElement, HtmlQuoteElement, HtmlModElement, HtmlOListElement,
        HtmlUListElement, HtmlMenuElement, HtmlDListElement, HtmlPreElement,
        HtmlParagraphElement, HtmlHeadingElement, HtmlHRElement, HtmlDivElement,
        HtmlBRElement, HtmlMapElement, HtmlParamElement, HtmlFontElement,
        HtmlMarqueeElement, HtmlFrameSetElement, HtmlFrameElement, HtmlDirectoryElement,
        HtmlHtmlElement, HtmlMetaElement, HtmlStyleElement, HtmlLegendElement,
        HtmlOptGroupElement, HtmlTimeElement,
    }

    private static Target? BrandTarget(ReceiverBrand brand, IntPtr receiver)
    {
        var target = SafeTargetOf(receiver);
        if (target is null)
        {
            if (QsTraceEnabled)
                BrowserDebugLog.Log("qstrace", $"brand={brand} REJECT identity: SafeTargetOf=null (receiver carries no Target private data)");
            return null;
        }
        // Every population below is composed from the S0
        // classification (Classify) -- the same fields
        // InterfaceHasInstance and WrapElement consult.
        var classification = target.Bindings.Classify(target.Node);
        var accepted = brand switch
        {
            ReceiverBrand.Node => target,
            ReceiverBrand.Document => classification.IsDocument ? target : null,
            // The HTMLScriptElement brand (DS1): the
            // classification's script population -- the same
            // population WrapElement gives the dedicated class.
            ReceiverBrand.ScriptElement => classification.IsScriptElement ? target : null,
            // The CharacterData brand: text and comment targets --
            // the population WrapElement gives the dedicated class.
            ReceiverBrand.CharacterData => classification.IsCharacterData ? target : null,
            // The Text brand (S1): text targets only -- the
            // population WrapElement gives the dedicated Text
            // class. splitText is its first member.
            ReceiverBrand.Text => classification.IsText ? target : null,
            // The Fragment brand (S3): the population is now
            // exactly DocumentFragment membership -- fragment
            // record, template content (the facade record, not
            // the lazy bindings record, so the answer no longer
            // depends on access history: X3) or shadow root (a
            // shadow root IS a DocumentFragment by ancestry since
            // this step's membership change: X1 resolved -- brand
            // and membership compose the same three records).
            ReceiverBrand.Fragment => classification.IsFragment || classification.IsTemplateContent || classification.IsShadowRoot ? target : null,
            // The Element brand, unified in S3: ONE population
            // for the whole Element surface -- accessors (S2),
            // the traversal/attribute methods (groups 3 and 4,
            // Node-branded until this step) and matches (the last
            // ElementStrict member) -- namely the classification's
            // pure element population, which is also Element
            // membership. S2 widened this brand to serve
            // fragment / template-content receivers because their
            // chains reached Element.prototype and a rejection
            // aborted kevlar's template stamp walk; S3's ancestry
            // work removes the reach itself (fragments and
            // template contents take the fragment class, whose
            // chain never passes Element.prototype), so the
            // members now read ABSENT on those kinds -- Chrome's
            // shape -- and the brand can be the strict declaring
            // population without the walk ever meeting a throw.
            // The H5 ruling is thereby closed for the registered
            // layer: direct access and .call enforce the identical
            // brand, because there is only the one dispatch.
            ReceiverBrand.Element => classification.IsPureElement ? target : null,
            // The S2 HTMLElement brand: the pure HTML element
            // population (the classification's IsHtmlElement,
            // minus the fragment / template-content / shadow
            // records S4 owns), with the classification's
            // Namespace field excluding detached foreign
            // elements the subtree walk cannot see (see
            // IsHtmlTag). lang, hidden and the offset
            // accessors validate against it; SVG and MathML
            // elements reaching HTMLElement.prototype through
            // the shared class chain are rejected (Chrome leaves
            // the names absent there -- the throw-on-read is the
            // recorded S3 ancestry wart class).
            ReceiverBrand.HtmlElement => classification.IsHtmlElement
                && !classification.IsFragment
                && !classification.IsTemplateContent
                && !classification.IsShadowRoot
                && classification.Namespace is null or "http://www.w3.org/1999/xhtml" ? target : null,
            // The per-interface brands (S2): the classification's
            // HTML element population under one tag name -- the
            // population WrapElement gives the interface's
            // dedicated class. The fragment / template-content /
            // shadow records never carry a tag name, so the name
            // test alone excludes them.
            ReceiverBrand.HtmlMediaElement => IsHtmlTag(classification, "audio") || IsHtmlTag(classification, "video") ? target : null,
            ReceiverBrand.HtmlInputElement => IsHtmlTag(classification, "input") ? target : null,
            ReceiverBrand.HtmlTextAreaElement => IsHtmlTag(classification, "textarea") ? target : null,
            ReceiverBrand.HtmlSelectElement => IsHtmlTag(classification, "select") ? target : null,
            ReceiverBrand.HtmlButtonElement => IsHtmlTag(classification, "button") ? target : null,
            ReceiverBrand.HtmlFieldSetElement => IsHtmlTag(classification, "fieldset") ? target : null,
            ReceiverBrand.HtmlOutputElement => IsHtmlTag(classification, "output") ? target : null,
            ReceiverBrand.HtmlMeterElement => IsHtmlTag(classification, "meter") ? target : null,
            ReceiverBrand.HtmlProgressElement => IsHtmlTag(classification, "progress") ? target : null,
            ReceiverBrand.HtmlDataElement => IsHtmlTag(classification, "data") ? target : null,
            ReceiverBrand.HtmlLiElement => IsHtmlTag(classification, "li") ? target : null,
            ReceiverBrand.HtmlOptionElement => IsHtmlTag(classification, "option") ? target : null,
            ReceiverBrand.HtmlLabelElement => IsHtmlTag(classification, "label") ? target : null,
            ReceiverBrand.HtmlFormElement => IsHtmlTag(classification, "form") ? target : null,
            ReceiverBrand.HtmlIFrameElement => IsHtmlTag(classification, "iframe") ? target : null,
            ReceiverBrand.HtmlAnchorElement => IsHtmlTag(classification, "a") ? target : null,
            ReceiverBrand.HtmlAreaElement => IsHtmlTag(classification, "area") ? target : null,
            ReceiverBrand.HtmlBaseElement => IsHtmlTag(classification, "base") ? target : null,
            ReceiverBrand.HtmlLinkElement => IsHtmlTag(classification, "link") ? target : null,
            ReceiverBrand.HtmlImageElement => IsHtmlTag(classification, "img") ? target : null,
            ReceiverBrand.HtmlSourceElement => IsHtmlTag(classification, "source") ? target : null,
            ReceiverBrand.HtmlTrackElement => IsHtmlTag(classification, "track") ? target : null,
            ReceiverBrand.HtmlEmbedElement => IsHtmlTag(classification, "embed") ? target : null,
            ReceiverBrand.HtmlDetailsElement => IsHtmlTag(classification, "details") ? target : null,
            ReceiverBrand.HtmlDialogElement => IsHtmlTag(classification, "dialog") ? target : null,
            ReceiverBrand.HtmlTemplateElement => classification.IsTemplateElement ? target : null,
            ReceiverBrand.HtmlSlotElement => IsHtmlTag(classification, "slot") ? target : null,
            // IDL reflection sweep (surface 4): per-interface
            // populations for the sweep's registrations.
            ReceiverBrand.HtmlBodyElement => IsHtmlTag(classification, "body") ? target : null,
            ReceiverBrand.HtmlTableElement => IsHtmlTag(classification, "table") ? target : null,
            ReceiverBrand.HtmlTableCaptionElement => IsHtmlTag(classification, "caption") ? target : null,
            ReceiverBrand.HtmlTableColElement => IsHtmlTag(classification, "col") || IsHtmlTag(classification, "colgroup") ? target : null,
            ReceiverBrand.HtmlTableSectionElement => IsHtmlTag(classification, "thead") || IsHtmlTag(classification, "tbody") || IsHtmlTag(classification, "tfoot") ? target : null,
            ReceiverBrand.HtmlTableRowElement => IsHtmlTag(classification, "tr") ? target : null,
            ReceiverBrand.HtmlTableCellElement => IsHtmlTag(classification, "td") || IsHtmlTag(classification, "th") ? target : null,
            ReceiverBrand.HtmlObjectElement => IsHtmlTag(classification, "object") ? target : null,
            ReceiverBrand.HtmlVideoElement => IsHtmlTag(classification, "video") ? target : null,
            ReceiverBrand.HtmlQuoteElement => IsHtmlTag(classification, "blockquote") || IsHtmlTag(classification, "q") ? target : null,
            ReceiverBrand.HtmlModElement => IsHtmlTag(classification, "ins") || IsHtmlTag(classification, "del") ? target : null,
            ReceiverBrand.HtmlOListElement => IsHtmlTag(classification, "ol") ? target : null,
            ReceiverBrand.HtmlUListElement => IsHtmlTag(classification, "ul") ? target : null,
            ReceiverBrand.HtmlMenuElement => IsHtmlTag(classification, "menu") ? target : null,
            ReceiverBrand.HtmlDListElement => IsHtmlTag(classification, "dl") ? target : null,
            ReceiverBrand.HtmlPreElement => IsHtmlTag(classification, "pre") ? target : null,
            ReceiverBrand.HtmlParagraphElement => IsHtmlTag(classification, "p") ? target : null,
            ReceiverBrand.HtmlHeadingElement => IsHtmlTag(classification, "h1") || IsHtmlTag(classification, "h2") || IsHtmlTag(classification, "h3") || IsHtmlTag(classification, "h4") || IsHtmlTag(classification, "h5") || IsHtmlTag(classification, "h6") ? target : null,
            ReceiverBrand.HtmlHRElement => IsHtmlTag(classification, "hr") ? target : null,
            ReceiverBrand.HtmlDivElement => IsHtmlTag(classification, "div") ? target : null,
            ReceiverBrand.HtmlBRElement => IsHtmlTag(classification, "br") ? target : null,
            ReceiverBrand.HtmlMapElement => IsHtmlTag(classification, "map") ? target : null,
            ReceiverBrand.HtmlParamElement => IsHtmlTag(classification, "param") ? target : null,
            ReceiverBrand.HtmlFontElement => IsHtmlTag(classification, "font") ? target : null,
            ReceiverBrand.HtmlMarqueeElement => IsHtmlTag(classification, "marquee") ? target : null,
            ReceiverBrand.HtmlFrameSetElement => IsHtmlTag(classification, "frameset") ? target : null,
            ReceiverBrand.HtmlFrameElement => IsHtmlTag(classification, "frame") ? target : null,
            ReceiverBrand.HtmlDirectoryElement => IsHtmlTag(classification, "dir") ? target : null,
            ReceiverBrand.HtmlHtmlElement => IsHtmlTag(classification, "html") ? target : null,
            ReceiverBrand.HtmlMetaElement => IsHtmlTag(classification, "meta") ? target : null,
            ReceiverBrand.HtmlStyleElement => IsHtmlTag(classification, "style") ? target : null,
            ReceiverBrand.HtmlLegendElement => IsHtmlTag(classification, "legend") ? target : null,
            ReceiverBrand.HtmlOptGroupElement => IsHtmlTag(classification, "optgroup") ? target : null,
            ReceiverBrand.HtmlTimeElement => IsHtmlTag(classification, "time") ? target : null,
            // The SVG brands (S3 / S2b): the classification's
            // SVG element population; the anchor brand adds the
            // tag name (SVG names are case-sensitive in the
            // facade's store for parsed content; the comparison
            // is case-insensitive like the classification's own
            // script population, which costs nothing -- an HTML
            // anchor is excluded by the SVG population test).
            ReceiverBrand.SvgElement => classification.IsSvgElement ? target : null,
            ReceiverBrand.SvgAElement => classification.IsSvgElement
                && string.Equals(classification.Name, "a", StringComparison.OrdinalIgnoreCase) ? target : null,
            // S5: the canvas brand (getContext / toDataURL home)
            // and the SVGGraphicsElement brand (getBBox home).
            ReceiverBrand.HtmlCanvasElement => IsHtmlTag(classification, "canvas") ? target : null,
            ReceiverBrand.SvgGraphicsElement => classification.IsSvgGraphicsElement ? target : null,
            _ => null,
        };
        if (accepted is null && QsTraceEnabled)
            BrowserDebugLog.Log("qstrace", $"brand={brand} REJECT classification: b#{target.Bindings.InstanceId} kind={target.Node.Kind} name={target.Node.Name ?? "<null>"} id={target.Node.Id} inFragmentIds={classification.IsFragment} hostOf={classification.IsShadowRoot} templateHostOf={classification.IsTemplateContent}");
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

    /// <summary>DocumentType's ChildNode members (S5): doctype
    /// wrappers are marker objects carrying no Target private
    /// data, so the brand adapters cannot validate them; this
    /// bespoke registration checks the marker instead. Every
    /// reachable doctype is parentless (the facade has no
    /// doctype node kind, document.doctype is always null and
    /// HTML import omits doctype nodes), so the shared ChildNode
    /// implementations -- which no-op without a parent -- are
    /// the correct service. The functions carry the registered
    /// layer's shape: own data properties on
    /// DocumentType.prototype, correct names, length 0.</summary>
    private void DefineDoctypeChildNodeMethods()
    {
        foreach (var (name, call) in new (string, CallAsFunctionCallback)[]
        {
            ("remove", CallRemove),
            ("before", CallChildNodeBefore),
            ("after", CallChildNodeAfter),
            ("replaceWith", CallChildNodeReplaceWith),
        })
        {
            var impl = call;
            CallAsFunctionCallback adapter = (c, fn, self, n, args, out ex) => InvokeDoctypeMethod(c, fn, self, impl, n, args, out ex);
            registeredAdapters.Add(adapter);
            SetProp(documentTypePrototype, name, MakeRegisteredFunction(name, adapter, 0));
        }
    }

    private IntPtr InvokeDoctypeMethod(IntPtr ctx, IntPtr function, IntPtr receiver, CallAsFunctionCallback impl, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var isMarker = receiver != IntPtr.Zero && JSValueIsObject(ctx, receiver)
            && JSValueToBoolean(ctx, GetNamedProp(ctx, receiver, "__nctDocumentType"));
        if (!isMarker && SafeTargetOf(receiver) is null)
        {
            exception = MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        BeginScriptOperation();
        try { return impl(ctx, function, receiver, count, arguments, out exception); }
        catch (Exception ex) { exception = MakeString(ctx, ex.Message); return JSValueMakeUndefined(ctx); }
        finally { EndScriptOperation(); }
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
        // IDL reflection sweep (surface 4): the standard's
        // remaining element interfaces (all carrying
        // reflected attributes).
        ["HTMLDirectoryElement"] = ["dir"],
        ["HTMLDivElement"] = ["div"],
        ["HTMLEmbedElement"] = ["embed"],
        ["HTMLFieldSetElement"] = ["fieldset"],
        ["HTMLFontElement"] = ["font"],
        ["HTMLFormElement"] = ["form"],
        ["HTMLFrameElement"] = ["frame"],
        ["HTMLFrameSetElement"] = ["frameset"],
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
        ["HTMLMarqueeElement"] = ["marquee"],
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






    // ---- Constructable stylesheets (Stage 3 CSSOM lane, queue 8.1, section 266) ----
    //
    // ED CSSOM-1 sections 6.1 (the constructor, the create-a-constructed-
    // CSSStyleSheet steps, the constructed flag / constructor document /
    // stylesheet base URL state), 6.1.1 (the StyleSheet base interface) and
    // 6.1.2 (the CSSStyleSheet IDL minus its mutation surface: ownerRule,
    // cssRules, replace/replaceSync). insertRule/deleteRule, the deprecated
    // rules/addRule/removeRule members and adoptedStyleSheets are later
    // blocks (8.6/8.5/8.2); the rule subclasses below carry no members.
    // A constructed sheet is never adopted yet (no adoptedStyleSheets, no
    // document sheets), so replace()/replaceSync() only reparse the
    // structural rule list below -- the engine's cascade parser and the
    // submodule are untouched (the Stage 3 engine fence).
    private IntPtr styleSheetClass;
    private IntPtr cssStyleSheetClass;
    private IntPtr cssRuleClass;
    private IntPtr cssStyleRuleClass;
    private IntPtr cssMediaRuleClass;
    private IntPtr cssSupportsRuleClass;
    private IntPtr cssFontFaceRuleClass;
    private IntPtr cssPageRuleClass;
    private IntPtr cssKeyframesRuleClass;
    private IntPtr cssKeyframeRuleClass;
    private IntPtr cssNamespaceRuleClass;
    private IntPtr cssImportRuleClass;
    private IntPtr cssContainerRuleClass;
    private IntPtr cssLayerBlockRuleClass;
    private IntPtr cssLayerStatementRuleClass;
    private IntPtr cssScopeRuleClass;
    private IntPtr cssCounterStyleRuleClass;
    private IntPtr cssFontFeatureValuesRuleClass;
    private IntPtr cssFontFeatureValuesMapClass;
    private IntPtr cssRuleStyleClass;
    private IntPtr cssRuleListClass;
    private IntPtr cssRuleListPrototype;
    private IntPtr cssChildRuleListClass;
    private IntPtr cssMediaListClass;
    private IntPtr styleSheetListClass;
    private IntPtr cssRulePrototype;

    private enum CssomRuleKind { Style, Media, Supports, FontFace, Page, Keyframes, Keyframe, Namespace, Import, Container, LayerBlock, LayerStatement, Scope, CounterStyle, FontFeatureValues }

    private sealed class CssomRule
    {
        public CssomRuleKind Kind;
        public string Prelude = "";
        public List<CssDeclaration> Declarations = [];
        public List<CssomRule> Children = [];
        public CssomRule? Parent;
        // @import payload (Import kind only): the raw href, the layer
        // (null = no layer production, "" = bare anonymous layer),
        // the supports() condition text (null = absent) and the
        // media query list text ("" = absent).
        public string ImportHref = "";
        public string? ImportLayer;
        public string? ImportSupports;
        public string ImportMedia = "";
        // @container payload (Container kind only).
        public string ContainerName = "";
        // @font-feature-values payload: the family name and the six
        // value maps (map kind -> entries in written order).
        public string FontFamily = "";
        public Dictionary<string, List<(string Name, List<int> Values)>> FontMaps = new(StringComparer.OrdinalIgnoreCase);
        // The nested sheet an @import pulls in (its media list is
        // the rule's media); null until resolved.
        public CssomSheetState? ImportSheet;
    }

    private sealed class CssomSheetState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public List<string> MediaQueries = [];
        public bool Disabled;
        // ED CSSOM-1 6.1: every sheet built by the IDL constructor
        // carries the constructed flag (section 266 sets it at
        // creation; the flag exists so the 8.2 adoption checks read
        // a real state rather than assuming it).
        public bool Constructed = true;
        // Document sheets (G2: parser and dynamic <style>) are not
        // constructed: they keep @import rules (the constructed
        // replace path strips them per ED 6.1.2) and their
        // ownerNode/parentStyleSheet answer the document linkage.
        public BrowserDocument.Node? OwnerNode;
        public CssomSheetState? ParentSheet;
        // The element text this state was parsed from (document
        // sheets only); a text change reparses on next access.
        public string? ParsedText;
        // A script mutation (insertRule/deleteRule/selectorText)
        // pushes the serialized sheet to the host as an override;
        // the text edit that follows a script mutation wins, so a
        // text-change reparse clears the override via the bridge.
        public bool HasOverride;
        public string? BaseUrl;
        public List<CssomRule> Rules = [];
        public bool DisallowModification;
        public IntPtr Self = IntPtr.Zero;
        public IntPtr CssRulesWrapper = IntPtr.Zero;
        public IntPtr MediaWrapper = IntPtr.Zero;
        public readonly Dictionary<CssomRule, IntPtr> RuleWrappers = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<CssomRule, IntPtr> ChildListWrappers = new(ReferenceEqualityComparer.Instance);
        public readonly Dictionary<(CssomRule, string), IntPtr> FontMapWrappers = new();
        public readonly Dictionary<CssomRule, IntPtr> RuleStyleWrappers = new(ReferenceEqualityComparer.Instance);
    }

    private sealed class CssomSheetHolder(CssomSheetState state) { public CssomSheetState State = state; }
    private sealed class CssomRuleHolder(CssomSheetState sheet, CssomRule rule) { public CssomSheetState Sheet = sheet; public CssomRule Rule = rule; }
    private sealed class CssomRuleListHolder(CssomSheetState sheet) { public CssomSheetState Sheet = sheet; }
    private sealed class CssomChildListHolder(CssomSheetState sheet, CssomRule parent) { public CssomSheetState Sheet = sheet; public CssomRule Parent = parent; }
    private sealed class CssomFontMapHolder(CssomSheetState sheet, CssomRule rule, string map) { public CssomSheetState Sheet = sheet; public CssomRule Rule = rule; public string Map = map; }
    private sealed class CssomRuleDeclarationHolder(CssomSheetState sheet, CssomRule rule) { public CssomSheetState Sheet = sheet; public CssomRule Rule = rule; }
    private sealed class CssomMediaListHolder(CssomSheetState sheet) { public CssomSheetState Sheet = sheet; }
    private sealed class CssomSheetListHolder(DomBindings bindings, BrowserDocument doc) { public DomBindings Bindings = bindings; public BrowserDocument Doc = doc; }





    private static readonly GetPropertyCallback getSheetType = GetSheetType;
    private static readonly GetPropertyCallback getSheetHref = GetSheetHref;
    private static readonly GetPropertyCallback getSheetOwnerNode = GetSheetOwnerNode;
    private static readonly GetPropertyCallback getSheetParent = GetSheetParent;
    private static readonly GetPropertyCallback getSheetTitle = GetSheetTitle;
    private static readonly GetPropertyCallback getSheetMedia = GetSheetMedia;
    private static readonly SetPropertyCallback setSheetMedia = SetSheetMedia;
    private static readonly GetPropertyCallback getSheetDisabled = GetSheetDisabled;
    private static readonly SetPropertyCallback setSheetDisabled = SetSheetDisabled;
    private static readonly GetPropertyCallback getCssOwnerRule = GetCssOwnerRule;
    private static readonly GetPropertyCallback getCssRules = GetCssRules;
    private static readonly CallAsFunctionCallback callCssReplace = CallCssReplace;
    private static readonly CallAsFunctionCallback callCssReplaceSync = CallCssReplaceSync;
    private static readonly GetPropertyCallback getRuleCssText = GetRuleCssText;
    private static readonly SetPropertyCallback setRuleCssText = SetRuleCssText;
    private static readonly GetPropertyCallback getRuleParent = GetRuleParent;
    private static readonly GetPropertyCallback getRuleSheet = GetRuleSheet;
    private static readonly GetPropertyCallback getRuleType = GetRuleType;
    private static readonly HasPropertyCallback hasCssChildListProperty = CssChildListHasProperty;
    private static readonly GetPropertyCallback getCssChildListProperty = CssChildListGetProperty;
    private static readonly CallAsFunctionCallback callCssChildListItem = CallCssChildListItem;
    private static readonly HasPropertyCallback hasCssRuleListProperty = CssRuleListHasProperty;
    private static readonly GetPropertyCallback getCssRuleListProperty = CssRuleListGetProperty;
    private static readonly CallAsFunctionCallback callCssRuleListItem = CallCssRuleListItem;
    private static readonly HasPropertyCallback hasCssMediaListProperty = CssMediaListHasProperty;
    private static readonly GetPropertyCallback getCssMediaListProperty = CssMediaListGetProperty;
    private static readonly SetPropertyCallback setCssMediaListProperty = CssMediaListSetProperty;
    private static readonly CallAsFunctionCallback callCssMediaListItem = CallCssMediaListItem;
    private static readonly GetPropertyCallback getRuleChildren = GetRuleChildrenCssRules;
    private static readonly CallAsFunctionCallback callCssInsertRule = CallCssInsertRule;
    private static readonly CallAsFunctionCallback callCssDeleteRule = CallCssDeleteRule;
    private static readonly CallAsFunctionCallback callGroupingInsertRule = CallGroupingInsertRule;
    private static readonly CallAsFunctionCallback callGroupingDeleteRule = CallGroupingDeleteRule;
    private static readonly CallAsFunctionCallback callKeyframesAppendRule = CallKeyframesAppendRule;
    private static readonly CallAsFunctionCallback callKeyframesFindRule = CallKeyframesFindRule;
    private static readonly CallAsFunctionCallback callKeyframesDeleteRule = CallKeyframesDeleteRule;
    private static readonly GetPropertyCallback getStyleRuleSelector = GetStyleRuleSelector;
    private static readonly SetPropertyCallback setStyleRuleSelector = SetStyleRuleSelector;
    private static readonly GetPropertyCallback getKeyframeKey = GetKeyframeKey;
    private static readonly SetPropertyCallback setKeyframeKey = SetKeyframeKey;
    private static readonly GetPropertyCallback getKeyframesName = GetKeyframesName;
    private static readonly SetPropertyCallback setKeyframesName = SetKeyframesName;
    private static readonly HasPropertyCallback hasKeyframesRuleProperty = KeyframesRuleHasProperty;
    private static readonly GetPropertyCallback getKeyframesRuleProperty = KeyframesRuleGetProperty;
    private static readonly GetPropertyCallback getImportHref = GetImportHref;
    private static readonly GetPropertyCallback getImportLayerName = GetImportLayerName;
    private static readonly GetPropertyCallback getImportMedia = GetImportMedia;
    private static readonly GetPropertyCallback getImportSheet = GetImportSheet;
    private static readonly GetPropertyCallback getContainerName = GetContainerName;
    private static readonly GetPropertyCallback getContainerQuery = GetContainerQuery;
    private static readonly GetPropertyCallback getContainerCondition = GetContainerCondition;
    private static readonly GetPropertyCallback getConditionCondition = GetConditionCondition;
    private static readonly GetPropertyCallback getNamespacePrefix = GetNamespacePrefix;
    private static readonly GetPropertyCallback getNamespaceUri = GetNamespaceUri;
    private static readonly GetPropertyCallback getFontFamily = GetFontFamily;
    private static readonly SetPropertyCallback setFontFamily = SetFontFamily;
    private static readonly GetPropertyCallback getFontMapAnnotation = GetFontMapByKind;
    private static readonly GetPropertyCallback getFontMapStyleset = GetFontMapByKind;
    private static readonly GetPropertyCallback getFontMapStylistic = GetFontMapByKind;
    private static readonly GetPropertyCallback getFontMapSwash = GetFontMapByKind;
    private static readonly GetPropertyCallback getFontMapOrnaments = GetFontMapByKind;
    private static readonly GetPropertyCallback getFontMapCharacterVariant = GetFontMapByKind;
    private static readonly GetPropertyCallback getFontMapSize = GetFontMapSize;
    private static readonly CallAsFunctionCallback callFontMapGet = CallFontMapGet;
    private static readonly CallAsFunctionCallback callFontMapSet = CallFontMapSet;
    private static readonly CallAsFunctionCallback callFontMapDelete = CallFontMapDelete;
    private static readonly CallAsFunctionCallback callFontMapHas = CallFontMapHas;
    private static readonly CallAsFunctionCallback callFontMapClear = CallFontMapClear;
    private static readonly GetPropertyCallback getRuleStyle = GetRuleStyle;
    private static readonly SetPropertyCallback setRuleStyleForward = SetRuleStyleForward;
    private static readonly GetPropertyCallback getRuleStyleText = GetRuleStyleText;
    private static readonly SetPropertyCallback setRuleStyleText = SetRuleStyleText;
    private static readonly GetPropertyCallback getRuleStyleLength = GetRuleStyleLength;
    private static readonly GetPropertyCallback getRuleStyleParent = GetRuleStyleParent;
    private static readonly HasPropertyCallback hasRuleStyleProperty = RuleStyleHasProperty;
    private static readonly GetPropertyCallback getRuleStyleProperty = RuleStyleGetProperty;
    private static readonly SetPropertyCallback setRuleStyleProperty = RuleStyleSetProperty;
    private static readonly CallAsFunctionCallback callRuleStyleSetProperty = CallRuleStyleSetProperty;
    private static readonly CallAsFunctionCallback callRuleStyleGetPropertyValue = CallRuleStyleGetPropertyValue;
    private static readonly CallAsFunctionCallback callRuleStyleGetPropertyPriority = CallRuleStyleGetPropertyPriority;
    private static readonly CallAsFunctionCallback callRuleStyleRemoveProperty = CallRuleStyleRemoveProperty;
    private static readonly CallAsFunctionCallback callRuleStyleItem = CallRuleStyleItem;
    private static readonly GetPropertyCallback getStyleSheets = GetStyleSheets;
    private static readonly GetPropertyCallback getStyleElementSheet = GetStyleElementSheet;
    private static readonly HasPropertyCallback hasCssSheetListProperty = CssSheetListHasProperty;
    private static readonly GetPropertyCallback getCssSheetListProperty = CssSheetListGetProperty;
    private static readonly CallAsFunctionCallback callCssSheetListItem = CallCssSheetListItem;


































































    // ---- adoptedStyleSheets (Stage 3 CSSOM lane, queue 8.2, section 275) ----
    //
    // ED CSSOM-1 6.2.3 on the DocumentOrShadowRoot mixin: the attribute
    // is an ObservableArray<CSSStyleSheet>. The getter returns the same
    // live array proxy on every read (Chrome 158: Array.isArray true,
    // Object.isFrozen false, identical across gets); indexed sets,
    // length truncation, deletion and the array methods mutate the
    // adoption through the per-index checks, while whole-array
    // assignment converts the sequence and replaces the list
    // atomically. The visible list object lives in script (a Proxy of
    // a plain array, so Array.isArray holds and the methods work);
    // the adopted state lives here, keyed by scope ("d" for the page
    // document, "s:<node id>" for a shadow root), and the host side
    // validates every element: a non-sheet is a TypeError, a sheet
    // whose constructed flag is unset or whose constructor document
    // is not this document is a NotAllowedError (ED 6.2.3, Chrome
    // messages pinned by section 275). Detached documents keep the
    // pre-existing shape (no migrated members there); the checks
    // below scope to the page document and its shadow roots.
    private readonly List<CssomSheetState> adoptedDocumentSheets = new();
    private readonly Dictionary<string, List<CssomSheetState>> adoptedShadowSheets = new(StringComparer.Ordinal);

    private static readonly GetPropertyCallback getAdoptedStyleSheets = GetAdoptedStyleSheets;
    private static readonly SetPropertyCallback setAdoptedStyleSheets = SetAdoptedStyleSheets;
















    // The script-side half of the ObservableArray surface: the visible
    // list object is a Proxy of a plain array (so Array.isArray holds
    // and push/pop/splice/index/length behave as arrays), while every
    // mutation funnels through the host checks and the atomic commit.
    // All lines below are ASCII by programme rule.
    private const string AdoptedGlueSource =
        "var __nctAdoptedByReceiver = new WeakMap();\n" +
        "function __nctAdoptedToIndex(p) {\n" +
        "  if (typeof p !== 'string' || p === '') return undefined;\n" +
        "  var n = Number(p);\n" +
        "  if (!Number.isInteger(n) || n < 0 || n > 4294967294) return undefined;\n" +
        "  if (String(n) !== p) return undefined;\n" +
        "  return n;\n" +
        "}\n" +
        "function __nctAdoptedSetTrap(t, scopeKey, iface, p, v) {\n" +
        "  if (p === 'length') {\n" +
        "    var n = Number(v);\n" +
        "    if (!Number.isInteger(n) || n < 0 || n > 4294967295) throw new RangeError('Invalid array length');\n" +
        "    if (n < t.length) { t.length = n; __nctAdoptedCommit(scopeKey, t, iface, 0); }\n" +
        "    return true;\n" +
        "  }\n" +
        "  if (typeof p === 'string') {\n" +
        "    var idx = __nctAdoptedToIndex(p);\n" +
        "    if (idx !== undefined) {\n" +
        "      if (idx > t.length) return true;\n" +
        "      __nctAdoptedCheck(v, iface, 0);\n" +
        "      t[idx] = v;\n" +
        "      __nctAdoptedCommit(scopeKey, t, iface, 0);\n" +
        "      return true;\n" +
        "    }\n" +
        "    t[p] = v;\n" +
        "    return true;\n" +
        "  }\n" +
        "  t[p] = v;\n" +
        "  return true;\n" +
        "}\n" +
        "function __nctAdoptedGet(receiver, scopeKey, iface) {\n" +
        "  var rec = __nctAdoptedByReceiver.get(receiver);\n" +
        "  if (rec) return rec.proxy;\n" +
        "  var backing = __nctAdoptedSnapshot(scopeKey);\n" +
        "  var proxy = new Proxy(backing, {\n" +
        "    get: function (t, p, r) { return Reflect.get(t, p, r); },\n" +
        "    set: function (t, p, v, r) { return __nctAdoptedSetTrap(t, scopeKey, iface, p, v); },\n" +
        "    deleteProperty: function (t, p) {\n" +
        "      if (typeof p === 'string') {\n" +
        "        var idx = __nctAdoptedToIndex(p);\n" +
        "        if (idx !== undefined) {\n" +
        "          if (idx >= t.length) return true;\n" +
        "          t.splice(idx, 1);\n" +
        "          __nctAdoptedCommit(scopeKey, t, iface, 0);\n" +
        "          return true;\n" +
        "        }\n" +
        "      }\n" +
        "      return Reflect.deleteProperty(t, p);\n" +
        "    },\n" +
        "    defineProperty: function (t, p, d) {\n" +
        "      if ((p === 'length' || (typeof p === 'string' && __nctAdoptedToIndex(p) !== undefined)) && d !== null && typeof d === 'object' && 'value' in d) {\n" +
        "        return __nctAdoptedSetTrap(t, scopeKey, iface, p, d.value);\n" +
        "      }\n" +
        "      return Reflect.defineProperty(t, p, d);\n" +
        "    }\n" +
        "  });\n" +
        "  __nctAdoptedByReceiver.set(receiver, { proxy: proxy, backing: backing });\n" +
        "  return proxy;\n" +
        "}\n" +
        "function __nctAdoptedSet(receiver, scopeKey, iface, value) {\n" +
        "  var seqErr = \"Failed to set the 'adoptedStyleSheets' property on '\" + iface + \"': The provided value cannot be converted to a sequence.\";\n" +
        "  if (value === null || value === undefined) throw new TypeError(seqErr);\n" +
        "  var vt = typeof value;\n" +
        "  if ((vt !== 'object' && vt !== 'function') || typeof value[Symbol.iterator] !== 'function') throw new TypeError(seqErr);\n" +
        "  var arr = Array.from(value);\n" +
        "  __nctAdoptedCommit(scopeKey, arr, iface, 1);\n" +
        "  var rec = __nctAdoptedByReceiver.get(receiver);\n" +
        "  if (rec) { rec.backing.length = 0; for (var i = 0; i < arr.length; i++) rec.backing.push(arr[i]); }\n" +
        "}\n";


    /// <summary>Creates an interface constructor whose prototype is a
    /// fresh object chained to the parent interface's prototype, and
    /// registers the global. Returns the prototype object.</summary>
    private enum InterfaceKind { Illegal, Event, CustomEvent, Text, Comment, PromiseRejectionEvent, HtmlElement, UIEvent, MouseEvent, PointerEvent, KeyboardEvent, FocusEvent, WheelEvent, InputEvent, CompositionEvent, MediaQueryListEvent, DOMException, AnimationEvent, TransitionEvent, CssStyleSheet, StorageEvent, MediaVideo, MediaAudio, MediaSourceCtor, TrackEventCtor, MessageEvent, ErrorEvent }








    // ---- UI event family (tranche 3, item 1) ----------------------






















    // ---- matchMedia (tranche 3, item 2) ---------------------------

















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






    // ---- SVGAnimatedString + SVGAElement.href (S3 / S2b) ------
    //
    // The animated string is a per-node host object: baseVal is
    // the raw href attribute value (Chrome-measured on the S3
    // faces page: NOT resolved against the document URL -- the
    // HTML anchor's href property resolves, the SVG one's
    // baseVal does not), animVal mirrors baseVal (no SMIL
    // machinery exists to diverge them), and setting baseVal
    // writes the attribute. One object per node (cached on the
    // bindings), so svgA.href === svgA.href.

    private sealed class SvgAnimatedStringState(BrowserDocument.Node node, DomBindings bindings)
    {
        public BrowserDocument.Node Node = node;
        public DomBindings Bindings = bindings;
    }

    private sealed class SvgAnimatedStringHolder(SvgAnimatedStringState state) { public SvgAnimatedStringState State = state; }


    private readonly Dictionary<string, IntPtr> svgAnimatedStrings = new(StringComparer.Ordinal);

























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
        // G5: an optional live query backing getElementsByName
        // (re-evaluated on every access, so the list stays live).
        public Func<IReadOnlyList<BrowserDocument.Node>>? LiveQuery;
        public int Count => LiveQuery is not null ? LiveQuery().Count : Items is not null ? Items.Length : Scope!.Children.Count;
        public IntPtr ValueAt(int index) => LiveQuery is not null ? Bindings.WrapNode(LiveQuery()[index]) : Items is not null ? Items[index] : Bindings.WrapNode(Scope!.Children[index]);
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


























    // ---- DS1: the script execution coordinator -------------------








    // ---- Post-pass dynamic stylesheets: the candidate collector --











    // ---- DS2: dynamic external classic scripts ------------------


    /// <summary>The ASCII whitespace the integrity metadata
    /// grammar separates tokens with (the SRI spec's split on
    /// ASCII whitespace: space, tab, LF, FF, CR).</summary>
    private static readonly char[] SriMetadataWhitespace = [' ', '\t', '\n', '\f', '\r'];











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



















    // ---- DS1: the HTMLScriptElement members ----------------------






































    // ---- structuredClone (webappapis slice) ---------------------------







    private sealed class PlatformMeasureException(string message) : Exception(message);






    private delegate void ArrayBufferDeallocator(IntPtr bytes, IntPtr deallocatorContext);
    private static readonly ArrayBufferDeallocator arrayBufferDeallocator = (bytes, _) => CryptoFree(bytes);

    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "malloc")] private static extern IntPtr CryptoMalloc(nuint size);
    [DllImport("ucrtbase.dll", CallingConvention = CallingConvention.Cdecl, EntryPoint = "free")] private static extern void CryptoFree(IntPtr ptr);

    // ---- text encoding and Blob (API programme, slice 4a) ------------
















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

































    /// <summary>A parsed CSS font shorthand-ish value: families plus
    /// the requested weight and style. The text argument of load /
    /// check is accepted and ignored (no unicode-range filtering in
    /// this subset).</summary>
    private sealed record ParsedFontRequest(List<string> Families, int Weight, string Style);






    // ---- Blob / File construction (FileAPI) ------------------------

























    // ---- XMLHttpRequest and FormData (API programme, slice 4b) -------









    private static readonly Dictionary<int, string> StatusTexts = new()
    {
        [200] = "OK", [201] = "Created", [202] = "Accepted", [204] = "No Content",
        [301] = "Moved Permanently", [302] = "Found", [304] = "Not Modified", [307] = "Temporary Redirect", [308] = "Permanent Redirect",
        [400] = "Bad Request", [401] = "Unauthorized", [403] = "Forbidden", [404] = "Not Found", [405] = "Method Not Allowed",
        [500] = "Internal Server Error", [502] = "Bad Gateway", [503] = "Service Unavailable",
    };
























    private sealed class XhrUploadHolder(XhrState state) { public XhrState State = state; }















    // ---- FormData ----









    // ---- geometry and layout observers (API programme, slice 5) ------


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













    // ---- observers ----


















    // ---- window.postMessage (API programme, slice 6) ------------------




    // ---- Dedicated workers (workers pilot) -----------------------------------
    //
    // A dedicated Worker is a page-side handle (instances of the Worker
    // constructor below) backed by a separate script realm the host owns
    // through IWorkerBridge: the constructor resolves and same-origin
    // checks the URL, the host fetches and evaluates the script off the
    // page's queue, and messages cross realms as surface-3 envelopes.
    // Termination and page teardown drop the realm; nothing pending ever
    // fires afterwards.

    private sealed class WorkerInstanceState(DomBindings bindings, string id, IWorkerBridge bridge)
    {
        public DomBindings Bindings = bindings;
        public string Id = id;
        public IWorkerBridge Bridge = bridge;
        public bool Closed;
        public IntPtr Wrapper;
        public IntPtr OnMessage;
        public IntPtr OnError;
        public IntPtr OnMessageError;
    }



    // ---- Cache Storage (Workers Remainder surface 1) ---------------------------
    //
    // Window bindings over the registry-owned CacheStore: a caches
    // CacheStorage instance on the window plus Cache / CacheStorage
    // classes (direct construction throws TypeError). Exposure is gated
    // at BindDocument time: only when the bound document's URL is
    // trustworthy (https or loopback). Pure store ops settle
    // synchronously on the page thread; add/addAll fetch through a
    // SkipServiceWorkers bridge for the same context (service-workers
    // mode none — never re-entering the registration), falling back to
    // the page bridge when no skip bridge was threaded in.

    private sealed class CacheStorageState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public CacheStore Store = null!;
        public string Origin = "";
        public IntPtr Wrapper;
    }

    private sealed class CacheState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public CacheStore Store = null!;
        public CacheStore.CacheHandle Handle = null!;
        public IntPtr Wrapper;
    }

    private sealed class CacheAddCall(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public CacheState? Cache;
        public IntPtr Resolve;
        public IntPtr Reject;
        public bool Settled;
        public bool Failed;
        public int Remaining;
        public readonly List<(CacheStore.RequestSnapshot Request, CacheStore.ResponseSnapshot Response)> Pairs = [];
    }





    private static readonly CallAsConstructorCallback constructCache = ConstructCache;
    private static readonly CallAsConstructorCallback constructCacheStorage = ConstructCacheStorage;



    private static readonly CallAsFunctionCallback callCacheStorageOpen = CallCacheStorageOpen;

    private static readonly CallAsFunctionCallback callCacheStorageHas = CallCacheStorageHas;

    private static readonly CallAsFunctionCallback callCacheStorageDelete = CallCacheStorageDelete;

    private static readonly CallAsFunctionCallback callCacheStorageKeys = CallCacheStorageKeys;

    private static readonly CallAsFunctionCallback callCacheStorageMatch = CallCacheStorageMatch;

    private static readonly CallAsFunctionCallback callCacheMatch = CallCacheMatch;

    private static readonly CallAsFunctionCallback callCacheMatchAll = CallCacheMatchAll;

    private static readonly CallAsFunctionCallback callCacheKeys = CallCacheKeys;

    private static readonly CallAsFunctionCallback callCacheDelete = CallCacheDelete;

    private static readonly CallAsFunctionCallback callCachePut = CallCachePut;

    private static readonly CallAsFunctionCallback callCacheAdd = CallCacheAdd;

    private static readonly CallAsFunctionCallback callCacheAddAll = CallCacheAddAll;















    // ---- Service workers (service-workers pilot) --------------------------------
    //
    // navigator.serviceWorker is the page's handle on the view's
    // registration set: register/getRegistration(s)/ready/controller plus
    // controllerchange, and per-registration update/unregister/updatefound.
    // Every async completion settles on the page's queue; nothing from a
    // disposed page runs. Registrations are view-wide and in-memory (they
    // die with the browser process).

    private sealed class SwContainerState(DomBindings bindings)
    {
        public DomBindings Bindings = bindings;
        public IntPtr Wrapper;
        public IntPtr OnControllerChange;
    }

    private sealed class SwRegistrationState(DomBindings bindings, string scope)
    {
        public DomBindings Bindings = bindings;
        public string Scope = scope;
        public IntPtr Wrapper;
        public IntPtr OnUpdateFound;
    }

    private sealed record SwPropKey(object Target, string Kind);














    private static readonly GetPropertyCallback getNavigatorServiceWorker = GetNavigatorServiceWorkerImpl;

    private static readonly CallAsFunctionCallback callSwRegister = CallSwRegister;
    private static readonly CallAsFunctionCallback callSwGetRegistration = CallSwGetRegistration;
    private static readonly CallAsFunctionCallback callSwGetRegistrations = CallSwGetRegistrations;
    private static readonly CallAsFunctionCallback callSwContainerAddListener = CallSwContainerAddListener;
    private static readonly CallAsFunctionCallback callSwContainerRemoveListener = CallSwContainerRemoveListener;
    private static readonly CallAsFunctionCallback callSwRegistrationUpdate = CallSwRegistrationUpdate;
    private static readonly CallAsFunctionCallback callSwRegistrationUnregister = CallSwRegistrationUnregister;
    private static readonly CallAsFunctionCallback callSwRegistrationAddListener = CallSwRegistrationAddListener;
    private static readonly CallAsFunctionCallback callSwRegistrationRemoveListener = CallSwRegistrationRemoveListener;

    private static readonly GetPropertyCallback getSwContainerController = GetSwContainerControllerImpl;

    private static readonly GetPropertyCallback getSwContainerReady = GetSwContainerReadyImpl;








    private sealed class SwPromiseCalls(DomBindings bindings)
    {
        public readonly DomBindings Bindings = bindings;
        public IntPtr Promise;
        public IntPtr Resolve;
        public IntPtr Reject;
        public bool Captured;
        public bool Settled;
    }






    private static readonly GetPropertyCallback getSwRegistrationScope = GetSwRegistrationScopeImpl;

    private static readonly GetPropertyCallback getSwRegistrationInstalling = GetSwRegistrationInstallingImpl;

    private static readonly GetPropertyCallback getSwRegistrationWaiting = GetSwRegistrationWaitingImpl;

    private static readonly GetPropertyCallback getSwRegistrationActive = GetSwRegistrationActiveImpl;





    private sealed class SwHandleState(string scriptUrl, string state)
    {
        public string ScriptUrl = scriptUrl;
        public string State = state;
    }




    private static readonly GetPropertyCallback getSwHandleScriptUrl = GetSwHandleScriptUrlImpl;

    private static readonly GetPropertyCallback getSwHandleState = GetSwHandleStateImpl;

    private static readonly CallAsFunctionCallback callWorkerPostMessage = CallWorkerPostMessage;
    private static readonly CallAsFunctionCallback callWorkerTerminate = CallWorkerTerminate;
    private static readonly CallAsFunctionCallback callWorkerAddListener = CallWorkerAddListener;
    private static readonly CallAsFunctionCallback callWorkerRemoveListener = CallWorkerRemoveListener;





    private sealed record WorkerPropKey(WorkerInstanceState State, string Kind);













    // ---- Phase 8 (YouTube parity, DOM-bindings cluster) -------------------
    // requestAnimationFrame, performance.timing, NodeFilter /
    // TreeWalker / NodeIterator, MessageChannel / MessagePort.

    private IntPtr timingClass;
    private IntPtr timingObject;
    private static readonly GetPropertyCallback getTimingField = GetTimingField;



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





    // ---- NodeFilter / TreeWalker / NodeIterator ---------------------------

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
    // The spec's filter order (S2 branch correction): the
    // whatToShow test runs BEFORE the page's filter is invoked,
    // so the filter is never called on a node outside the mask.
    // The pre-S2 order invoked the filter on every visited node;
    // a filter reading an Element member (n.id) on a text node
    // was answered harmlessly by the shared class table then,
    // and throws Illegal invocation now that id is a branded
    // Element.prototype accessor -- the branch difference, not
    // a reason to restore the table. The iterator below always
    // had this order.
    if (!shown(node, whatToShow)) return SKIP;
    return filterValue(filter, node);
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
    // nextNode always advances from currentNode: the first call
    // returns the first matching child, never the root itself
    // (Chromium's TreeWalker::nextNode starts from the current
    // node's firstChild; MDN likewise). lit-html's template
    // part indices assume this: yielding the root first shifts
    // every part by one, so values never commit and pages render
    // markers-only with no error.
    var w = constants();
    w.root = root; w.whatToShow = whatToShow >>> 0; w.filter = filter; w.currentNode = root;
    w.nextNode = function () {
      var candidate = successor(w.currentNode, w.root);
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

    // ---- Range / document.createRange ---------------------------------------
    // Implemented in script over the live node surface, like the
    // traversal family above: boundary validation, point ordering by
    // root-path comparison (no layout dependency), spec-shaped
    // clone/extract/delete (partial text via createTextNode slices;
    // moves via the bound appendChild so the tree stays live), and
    // createContextualFragment through a template element (verified
    // table-context parsing). getClientRects/getBoundingClientRect
    // are intentionally absent (no layout-range plumbing): feature
    // detection degrades instead of reading invented boxes.
    private const string RangeSetupSource = @"(function (doc) {
  function domErr(name, msg) {
    try { return new DOMException(msg, name); }
    catch (e) { var f = new Error(msg); f.name = name; return f; }
  }
  function isRangeNode(n) {
    if (!n || typeof n.nodeType !== 'number') return false;
    var t = n.nodeType;
    return t === 1 || t === 3 || t === 4 || t === 7 || t === 8 || t === 9 || t === 11;
  }
  function isTexty(n) { return n.nodeType === 3 || n.nodeType === 4; }
  function nodeLength(n) {
    if (isTexty(n) || n.nodeType === 7 || n.nodeType === 8) { var d = n.data; return (d === null || d === undefined) ? 0 : String(d).length; }
    return n.childNodes.length;
  }
  function childIndex(n) { var i = 0, p = n.previousSibling; while (p) { i++; p = p.previousSibling; } return i; }
  function containsNode(anc, n) { var x = n; while (x) { if (x === anc) return true; x = x.parentNode; } return false; }
  function treeRoot(n) { while (n.parentNode) n = n.parentNode; return n; }
  function checkBoundary(node, offset) {
    if (!isRangeNode(node)) throw domErr('InvalidNodeTypeError', 'Range boundary must be a Document, DocumentFragment, Element or character-data node.');
    var len = nodeLength(node);
    if (offset < 0 || offset > len) throw domErr('IndexSizeError', 'Range boundary offset out of bounds.');
  }
  // -1: point A before point B. Same-tree only; throws WrongDocumentError otherwise.
  function comparePoints(aN, aO, bN, bO) {
    if (aN === bN) return aO < bO ? -1 : (aO > bO ? 1 : 0);
    if (containsNode(aN, bN)) {
      var c = bN; while (c.parentNode !== aN) c = c.parentNode;
      return aO <= childIndex(c) ? -1 : 1; }
    if (containsNode(bN, aN)) {
      var c2 = aN; while (c2.parentNode !== bN) c2 = c2.parentNode; var i2 = childIndex(c2);
      return bO <= i2 ? 1 : -1; }
    var pa = [aN], pb = [bN], q;
    q = aN; while (q.parentNode) { q = q.parentNode; pa.unshift(q); }
    q = bN; while (q.parentNode) { q = q.parentNode; pb.unshift(q); }
    if (pa[0] !== pb[0]) throw domErr('WrongDocumentError', 'Boundary points come from different trees.');
    var k = 0;
    while (k < pa.length && k < pb.length && pa[k] === pb[k]) k++;
    return childIndex(pa[k]) < childIndex(pb[k]) ? -1 : 1;
  }
  function Range() {
    if (!(this instanceof Range)) throw new TypeError('Range constructor must be called with new.');
    this._sN = doc; this._sO = 0; this._eN = doc; this._eO = 0;
  }
  Range.START_TO_START = 0; Range.START_TO_END = 1; Range.END_TO_END = 2; Range.END_TO_START = 3;
  Range.prototype.START_TO_START = 0; Range.prototype.START_TO_END = 1;
  Range.prototype.END_TO_END = 2; Range.prototype.END_TO_START = 3;
  function getter(name, fn) { Object.defineProperty(Range.prototype, name, { get: fn, configurable: true, enumerable: true }); }
  getter('startContainer', function () { return this._sN; });
  getter('startOffset', function () { return this._sO; });
  getter('endContainer', function () { return this._eN; });
  getter('endOffset', function () { return this._eO; });
  getter('collapsed', function () { return this._sN === this._eN && this._sO === this._eO; });
  getter('commonAncestorContainer', function () {
    var n = this._sN;
    while (!containsNode(n, this._eN)) n = n.parentNode;
    return n;
  });
  Range.prototype.setStart = function (node, offset) {
    checkBoundary(node, offset);
    var neN = this._eN, neO = this._eO;
    if (treeRoot(node) === treeRoot(neN) && comparePoints(node, offset, neN, neO) > 0) { neN = node; neO = offset; }
    this._sN = node; this._sO = offset; this._eN = neN; this._eO = neO;
  };
  Range.prototype.setEnd = function (node, offset) {
    checkBoundary(node, offset);
    var nsN = this._sN, nsO = this._sO;
    if (treeRoot(nsN) === treeRoot(node) && comparePoints(nsN, nsO, node, offset) > 0) { nsN = node; nsO = offset; }
    this._sN = nsN; this._sO = nsO; this._eN = node; this._eO = offset;
  };
  function parentIndex(node, before) {
    var p = node.parentNode;
    if (!p) throw domErr('InvalidNodeTypeError', 'Range boundary node has no parent.');
    var i = childIndex(node);
    return [p, before ? i : i + 1];
  }
  Range.prototype.setStartBefore = function (node) { var t = parentIndex(node, true); this.setStart(t[0], t[1]); };
  Range.prototype.setStartAfter = function (node) { var t = parentIndex(node, false); this.setStart(t[0], t[1]); };
  Range.prototype.setEndBefore = function (node) { var t = parentIndex(node, true); this.setEnd(t[0], t[1]); };
  Range.prototype.setEndAfter = function (node) { var t = parentIndex(node, false); this.setEnd(t[0], t[1]); };
  Range.prototype.selectNode = function (node) {
    var t = parentIndex(node, true);
    this._sN = t[0]; this._sO = t[1]; this._eN = t[0]; this._eO = t[1] + 1;
  };
  Range.prototype.selectNodeContents = function (node) {
    checkBoundary(node, 0);
    this._sN = node; this._sO = 0; this._eN = node; this._eO = nodeLength(node);
  };
  Range.prototype.collapse = function (toStart) {
    if (toStart) { this._eN = this._sN; this._eO = this._sO; }
    else { this._sN = this._eN; this._sO = this._eO; }
  };
  Range.prototype.cloneRange = function () {
    var r = new Range(); r._sN = this._sN; r._sO = this._sO; r._eN = this._eN; r._eO = this._eO; return r;
  };
  Range.prototype.detach = function () {};
  function sameRoot(r) {
    if (treeRoot(r._sN) !== treeRoot(r._eN)) throw domErr('WrongDocumentError', 'Range endpoints come from different trees.');
  }
  function containedIn(r, n) {
    var p = n.parentNode;
    if (!p) return false;
    var i = childIndex(n);
    return comparePoints(r._sN, r._sO, p, i) <= 0 && comparePoints(p, i + 1, r._eN, r._eO) <= 0;
  }
  function partialIn(r, n) { return containsNode(n, r._sN) || containsNode(n, r._eN); }
  function textSlice(n, a, b) { return doc.createTextNode(String(n.data === null || n.data === undefined ? '' : n.data).substring(a, b)); }
  function clonePartial(r, n) {
    if (isTexty(n)) {
      if (n === r._sN && n === r._eN) return textSlice(n, r._sO, r._eO);
      if (n === r._sN) return textSlice(n, r._sO, nodeLength(n));
      if (n === r._eN) return textSlice(n, 0, r._eO);
      return doc.createTextNode(String(n.data === null || n.data === undefined ? '' : n.data));
    }
    var c = n.cloneNode(false), k;
    for (k = n.firstChild; k; k = k.nextSibling) {
      if (containedIn(r, k)) c.appendChild(k.cloneNode(true));
      else if (partialIn(r, k)) c.appendChild(clonePartial(r, k));
    }
    return c;
  }
  Range.prototype.cloneContents = function () {
    sameRoot(this);
    var frag = doc.createDocumentFragment();
    if (this._sN === this._eN && this._sO === this._eO) return frag;
    var sN = this._sN, sO = this._sO, eN = this._eN, eO = this._eO, r = this;
    if (sN === eN && isTexty(sN)) { frag.appendChild(textSlice(sN, sO, eO)); return frag; }
    var ca = sN;
    while (!containsNode(ca, eN)) ca = ca.parentNode;
    var k;
    for (k = ca.firstChild; k; k = k.nextSibling) {
      if (containedIn(r, k)) frag.appendChild(k.cloneNode(true));
      else if (partialIn(r, k)) frag.appendChild(clonePartial(r, k));
    }
    return frag;
  };
  function removeSubstring(n, a, b) {
    // Delete [a, b) from a text node via split/remove only (no data setter).
    var len = nodeLength(n);
    if (a <= 0 && b >= len) { n.parentNode.removeChild(n); return; }
    var drop = (a > 0) ? n.splitText(a) : n;
    if (b - a < nodeLength(drop)) drop.splitText(b - a);
    drop.parentNode.removeChild(drop);
  }
  Range.prototype.extractContents = function () {
    sameRoot(this);
    var frag = doc.createDocumentFragment();
    if (this._sN === this._eN && this._sO === this._eO) return frag;
    var sN = this._sN, sO = this._sO, eN = this._eN, eO = this._eO, r = this;
    if (sN === eN && isTexty(sN)) {
      frag.appendChild(textSlice(sN, sO, eO));
      removeSubstring(sN, sO, eO);
      return frag;
    }
    var nsN = sN, nsO = sO, neN = eN, neO = eO;
    if (isTexty(sN) && sO > 0 && sO < nodeLength(sN)) { var tail = sN.splitText(sO); nsN = sN.parentNode; nsO = childIndex(tail); }
    if (isTexty(eN) && eO > 0 && eO < nodeLength(eN)) { var tail2 = eN.splitText(eO); neN = eN.parentNode; neO = childIndex(tail2); }
    var ca = nsN;
    while (!containsNode(ca, neN)) ca = ca.parentNode;
    function contained2(n) {
      var p = n.parentNode;
      if (!p) return false;
      var i = childIndex(n);
      return comparePoints(nsN, nsO, p, i) <= 0 && comparePoints(p, i + 1, neN, neO) <= 0;
    }
    function partial2(n) { return containsNode(n, nsN) || containsNode(n, neN); }
    function extractPartial(n) {
      if (isTexty(n)) return n;
      var c = n.cloneNode(false), k, nxt;
      k = n.firstChild;
      while (k) {
        nxt = k.nextSibling;
        if (contained2(k)) c.appendChild(k);
        else if (partial2(k)) c.appendChild(extractPartial(k));
        k = nxt;
      }
      return c;
    }
    var first = null, k2 = ca.firstChild, nxt2;
    while (k2) {
      nxt2 = k2.nextSibling;
      if (contained2(k2)) { if (!first) first = [ca, childIndex(k2)]; frag.appendChild(k2); }
      else if (partial2(k2)) { if (!first) first = [ca, childIndex(k2)]; frag.appendChild(extractPartial(k2)); }
      k2 = nxt2;
    }
    if (first) { this._sN = first[0]; this._sO = Math.min(first[1], first[0].childNodes.length); this._eN = first[0]; this._eO = this._sO; }
    return frag;
  };
  Range.prototype.deleteContents = function () { this.extractContents(); };
  Range.prototype.insertNode = function (node) {
    sameRoot(this);
    var sN = this._sN, sO = this._sO, ref = null, k, i;
    if (isTexty(sN)) {
      if (!sN.parentNode) throw domErr('InvalidNodeTypeError', 'Cannot insert into a detached text range.');
      var len = nodeLength(sN);
      if (sO > 0 && sO < len) { ref = sN.splitText(sO); sN.parentNode.insertBefore(node, ref); }
      else if (sO === 0) sN.parentNode.insertBefore(node, sN);
      else sN.parentNode.insertBefore(node, sN.nextSibling);
    } else {
      k = sN.firstChild; i = 0;
      while (k && i < sO) { k = k.nextSibling; i++; }
      sN.insertBefore(node, k);
    }
  };
  Range.prototype.surroundContents = function (newParent) {
    sameRoot(this);
    var ca = this._sN;
    while (!containsNode(ca, this._eN)) ca = ca.parentNode;
    var k;
    for (k = ca.firstChild; k; k = k.nextSibling) {
      if (partialIn(this, k) && !isTexty(k)) throw domErr('InvalidStateError', 'surroundContents with a partially contained non-text node.');
    }
    var frag = this.extractContents();
    this.insertNode(newParent);
    newParent.appendChild(frag);
    this.selectNode(newParent);
  };
  Range.prototype.compareBoundaryPoints = function (how, source) {
    if (how !== 0 && how !== 1 && how !== 2 && how !== 3) throw domErr('NotSupportedError', 'compareBoundaryPoints how out of range.');
    if (!source || source._sN === undefined) throw new TypeError('compareBoundaryPoints requires a Range.');
    sameRoot(this); sameRoot(source);
    if (treeRoot(this._sN) !== treeRoot(source._sN)) throw domErr('WrongDocumentError', 'Ranges come from different trees.');
    var aN, aO, bN, bO;
    if (how === 0) { aN = this._sN; aO = this._sO; bN = source._sN; bO = source._sO; }
    else if (how === 2) { aN = this._eN; aO = this._eO; bN = source._eN; bO = source._eO; }
    else if (how === 1) { aN = this._eN; aO = this._eO; bN = source._sN; bO = source._sO; }
    else { aN = this._sN; aO = this._sO; bN = source._eN; bO = source._eO; }
    return comparePoints(aN, aO, bN, bO);
  };
  Range.prototype.toString = function () {
    var f = this.cloneContents();
    return f.textContent === null || f.textContent === undefined ? '' : String(f.textContent);
  };
  Range.prototype.createContextualFragment = function (str) {
    var n = this._sN, ctx = null, x = n;
    if (n.nodeType === 1) ctx = n;
    else { while (x && x.nodeType !== 1) x = x.parentNode; ctx = x; }
    if (!ctx) ctx = doc.createElement('div');
    var t = doc.createElement('template');
    t.innerHTML = String(str);
    var holder = t.content || t, frag = doc.createDocumentFragment(), k;
    while ((k = holder.firstChild)) frag.appendChild(k);
    return frag;
  };
  try {
    if (typeof AbstractRange !== 'undefined' && AbstractRange.prototype) Object.setPrototypeOf(Range.prototype, AbstractRange.prototype);
  } catch (e) {}
  globalThis.Range = Range;
  doc.createRange = function () { return new Range(); };
})";

    // ---- DOMParser ---------------------------------------------------

    private const string DOMParserSetupSource = @"(function () {
  function DOMParser() {}
  DOMParser.prototype.parseFromString = function (string, type) { return __nctParseFromString(string, type); };
  Object.defineProperty(DOMParser.prototype, Symbol.toStringTag, { value: 'DOMParser', configurable: true });
  globalThis.DOMParser = DOMParser;
})";







    // ---- MessageChannel / MessagePort + structured-clone transport --------
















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
        // the length-aware path instead of being truncated. The UTF-8
        // marshal also cannot carry lone surrogates (F3: IDL strings
        // round-trip them), so those take the same UTF-16 path.
        if (value.IndexOf('\0') < 0 && value.AsSpan().IndexOfAnyInRange('\ud800', '\udfff') < 0)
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
    /// length, reading UTF-16 units directly. The earlier UTF-8
    /// read (JSStringGetUTF8CString) silently dropped lone
    /// surrogates, so IDL strings could not round-trip them (F3:
    /// input.name must retain unpaired surrogates while byte
    /// encodings replace them with U+FFFD downstream). The
    /// characters pointer is only valid while the string lives,
    /// so the units are copied out immediately.</summary>
    private static string Utf8FromJsString(IntPtr jsString)
    {
        var length = (int)JSStringGetLength(jsString);
        if (length == 0) return "";
        var chars = new char[length];
        Marshal.Copy(JSStringGetCharactersPtr(jsString), chars, 0, length);
        return new string(chars);
    }

    public void Dispose()
    {
        if (disposed) return;
        IdbDispose();
        MessagePortHost.UnregisterRealm(this);
        foreach (var wrapper in portWrappers.Values) { try { JSValueUnprotect(context, wrapper); } catch { } }
        portWrappers.Clear();
        if (swReadyCalls is { } ready)
        {
            if (!ready.Settled) JSValueUnprotect(context, ready.Resolve);
            JSValueUnprotect(context, ready.Promise);
            swReadyCalls = null;
        }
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
        foreach (var webGl in webGlStates.Values)
        {
            if (webGl.ContextObject != IntPtr.Zero) JSValueUnprotect(context, webGl.ContextObject);
            foreach (var extension in webGl.Extensions.Values) JSValueUnprotect(context, extension);
            foreach (var wrapper in webGl.Wrappers) JSValueUnprotect(context, wrapper);
            if (webGl.BridgeContextId.Length != 0) gl?.DestroyContext(webGl.BridgeContextId);
        }
        webGlStates.Clear();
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
        constructorBindings.Remove(cacheCtorObject);
        constructorBindings.Remove(cacheStorageCtorObject);
        foreach (var obj in fetchObjectWrappers) JSValueUnprotect(context, obj);
        fetchObjectWrappers.Clear();
        cacheStorageObject = IntPtr.Zero;
        foreach (var call in cacheAddCalls)
        {
            if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
            if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
        }
        cacheAddCalls.Clear();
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
        foreach (var obj in mediaWrappers) if (obj != IntPtr.Zero) JSValueUnprotect(context, obj);
        mediaWrappers.Clear();
        foreach (var obj in mediaCues) if (obj != IntPtr.Zero) JSValueUnprotect(context, obj);
        mediaCues.Clear();
        foreach (var (resolve, reject) in mediaPending)
        {
            if (resolve != IntPtr.Zero) JSValueUnprotect(context, resolve);
            if (reject != IntPtr.Zero) JSValueUnprotect(context, reject);
        }
        mediaPending.Clear();
        mediaStates.Clear();
        mediaObjectUrls.Clear();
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
        document.Mutated -= OnDocumentMutatedForStylesheets;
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
        if (textClass != IntPtr.Zero) JSClassRelease(textClass);
        foreach (var jsClass in tagInterfaceClasses.Values) if (jsClass != IntPtr.Zero) JSClassRelease(jsClass);
        tagInterfaceClasses.Clear();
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
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetLength(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringGetCharactersPtr(IntPtr str);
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
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSObjectDeleteProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPropertyAtIndex(IntPtr ctx, IntPtr obj, uint index, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeConstructor(IntPtr ctx, IntPtr jsClass, CallAsConstructorCallback constructor);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNumber(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsBoolean(IntPtr ctx, IntPtr value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsObject(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsString(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsUndefined(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNull(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsArray(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsStrictEqual(IntPtr ctx, IntPtr a, IntPtr b);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNumber(IntPtr ctx, double number);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    /// <summary>The only safe way to ask whether a page-supplied
    /// JSValue is a function. JSObjectIsFunction takes a JSObjectRef:
    /// passing an immediate value (null, undefined, a boolean or a
    /// number -- none of which is a heap object) dereferences an
    /// invalid address inside JavaScriptCore and takes the process
    /// down with 0xC0000005 (the front-info capture crashes on
    /// nasa.gov / nps.gov / en.cppreference.com, 2026-12-06: a page
    /// assigning a non-function to an XMLHttpRequest on* handler
    /// during XHR event dispatch). JSValueIsObject is the JSValue-level
    /// test and is safe on every value; only heap objects reach the
    /// object-level test. Every JSObjectIsFunction call site in this
    /// class goes through here.</summary>
    private static bool IsFunctionValue(IntPtr ctx, IntPtr value) =>
        value != IntPtr.Zero && JSValueIsObject(ctx, value) && JSObjectIsFunction(ctx, value);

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

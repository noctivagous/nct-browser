using System.Runtime.InteropServices;
using System.Text;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.IndexedDb;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

/// <summary>A script evaluation failed; Message carries the JS exception's string form.</summary>
public sealed class JavaScriptException(string message) : Exception(message);

/// <summary>
/// JavaScriptCore (WinCairo-family build) behind IJsEngine, via the flat C API.
/// Verified end to end by spikes/JavaScriptCore (evaluate, callbacks, GC
/// protection, exceptions). v1 scope: Evaluate with primitive results —
/// numbers, strings, booleans, null/undefined; objects come back as their
/// string form until DOM bindings give them somewhere to live. One context per
/// engine, calls serialized; values are converted immediately, none are held
/// across calls, so no JSValueProtect bookkeeping is needed yet.
/// The native DLLs are not committed (JavaScriptCore.dll alone is ~35 MB);
/// see JavaScript/native/README.md for how to obtain them.
/// </summary>
public sealed class JavaScriptCoreEngine : IJsEngine, IModuleScriptHost
{
    private const string Lib = "JavaScriptCore";

    private static readonly Lazy<bool> available = new(() =>
        NativeLibrary.TryLoad(Lib, typeof(JavaScriptCoreEngine).Assembly, null, out _));
    public static bool IsAvailable => available.Value;

    // ---- native module support (custom JavaScriptCore build) ----
    // The custom build exports NCTJSCSetModuleFetchCallback (see
    // tools/javascriptcore/README.md); stock DLLs do not, and then
    // ModulesAvailable is false and module scripts fail with a
    // diagnostic. Registration is process-global in the shim; the
    // callback receives the requesting context, and this registry
    // routes it to that context's engine, whose source map the view
    // filled from the checked transport before evaluation — the
    // engine itself never fetches anything.
    private static readonly object moduleGate = new();
    private static readonly Dictionary<IntPtr, WeakReference<JavaScriptCoreEngine>> enginesByContext = new();
    private static ModuleFetchCallback? moduleFetchDelegate;
    private static ModuleResolveCallback? moduleResolveDelegate;

    // Shim-boundary tracing for module investigations (the fwcdn
    // module on Tom's Hardware never settles; the advisor's probe
    // spec, 2026-12-03): with NCT_MODULE_TRACE=1, every resolve and
    // fetch the native loader makes, and every entry kick, settle,
    // rejection and abandonment, is logged with module identity,
    // referrer and elapsed time. Script contents and credentials
    // are never logged — URLs and lengths only. Off by default:
    // module callbacks are frequent on module-heavy pages and the
    // debug log writes synchronously.
    private static readonly bool moduleTrace = Environment.GetEnvironmentVariable("NCT_MODULE_TRACE") == "1";
    private static readonly System.Diagnostics.Stopwatch moduleClock = System.Diagnostics.Stopwatch.StartNew();
    private static readonly Dictionary<int, long> moduleKickTimes = new();

    private static void TraceModule(string message)
    {
        if (moduleTrace) BrowserDebugLog.Log("module", $"+{moduleClock.ElapsedMilliseconds}ms {message}");
    }
    // Realm construction (Option E) is a hard capability: the
    // custom build's NCTJSCCreateRealmContext is the only
    // construction the realm architecture may use, and its absence
    // (a stock or stale/partial binary) fails loudly in the engine
    // constructor rather than falling back to a construction whose
    // global chain has no Window position.
    private static readonly Lazy<bool> realmConstructionAvailable = new(() =>
        IsAvailable
        && NativeLibrary.TryLoad(Lib, typeof(JavaScriptCoreEngine).Assembly, null, out var realmHandle)
        && NativeLibrary.TryGetExport(realmHandle, "NCTJSCCreateRealmContext", out _));

    /// <summary>True when the loaded JavaScriptCore exports the
    /// Option E realm construction entry point.</summary>
    public static bool RealmConstructionAvailable => realmConstructionAvailable.Value;

    private static readonly Lazy<bool> modulesAvailable = new(InitModuleSupport);
    private static bool moduleAliasesAvailable;

    // ---- uncaught-exception forwarding (Workstream A) ----
    // The shim forwards every exception the event loop reports
    // (microtask callback exceptions, and uncaught internal-job
    // exceptions through the same hook) to a process-global host
    // callback; DomBindings routes it by context to the owning page.
    private static readonly Lazy<bool> uncaughtAvailable = new(InitUncaughtSupport);
    private static UncaughtExceptionCallback? uncaughtDelegate;

    /// <summary>True when the loaded JavaScriptCore exports the
    /// Workstream A uncaught-exception callback registration.</summary>
    public static bool UncaughtReportingAvailable => uncaughtAvailable.Value;

    private static bool InitUncaughtSupport()
    {
        if (!IsAvailable) return false;
        if (!NativeLibrary.TryLoad(Lib, typeof(JavaScriptCoreEngine).Assembly, null, out var handle)) return false;
        if (!NativeLibrary.TryGetExport(handle, "NCTJSCSetUncaughtExceptionCallback", out var export)) return false;
        var setter = Marshal.GetDelegateForFunctionPointer<SetUncaughtExceptionCallbackNative>(export);
        uncaughtDelegate = OnUncaughtException;
        setter(Marshal.GetFunctionPointerForDelegate(uncaughtDelegate), IntPtr.Zero);
        return true;
    }

    private static void OnUncaughtException(IntPtr host, IntPtr ctx, IntPtr value) =>
        DomBindings.OnNativeUncaughtException(ctx, value);

    // ---- promise-rejection tracker forwarding (Workstream B) -------
    // The shim's tracker override calls the base implementation first
    // (populating the VM's notification list) and then forwards every
    // Reject/Handle operation to this process-global callback;
    // DomBindings routes it by context. Notification itself is the
    // VM's: the realm callback DomBindings installs through
    // NCTJSCSetUnhandledRejectionCallback.
    private static readonly Lazy<bool> rejectionAvailable = new(InitRejectionSupport);
    private static PromiseRejectionCallback? rejectionDelegate;

    /// <summary>True when the loaded JavaScriptCore exports the
    /// Workstream B promise-rejection registration.</summary>
    public static bool RejectionReportingAvailable => rejectionAvailable.Value;

    private static bool InitRejectionSupport()
    {
        if (!IsAvailable) return false;
        if (!NativeLibrary.TryLoad(Lib, typeof(JavaScriptCoreEngine).Assembly, null, out var handle)) return false;
        if (!NativeLibrary.TryGetExport(handle, "NCTJSCSetPromiseRejectionCallback", out var export)) return false;
        var setter = Marshal.GetDelegateForFunctionPointer<SetPromiseRejectionCallbackNative>(export);
        rejectionDelegate = OnPromiseRejection;
        setter(Marshal.GetFunctionPointerForDelegate(rejectionDelegate), IntPtr.Zero);
        return true;
    }

    private static void OnPromiseRejection(IntPtr host, IntPtr ctx, IntPtr promise, IntPtr reason, int operation) =>
        DomBindings.OnNativePromiseRejection(ctx, promise, reason, operation);

    /// <summary>True when the loaded JavaScriptCore is NCT's custom
    /// build with the module shim: native ES modules can run.</summary>
    public static bool ModulesAvailable => modulesAvailable.Value;

    /// <summary>True when the shim also exports the resolve callback,
    /// so redirect aliases apply: a module's identity is its final
    /// (response) URL. False on the first shim build, where modules
    /// key by requested URL instead.</summary>
    public static bool ModuleAliasesAvailable => modulesAvailable.Value && moduleAliasesAvailable;

    private static bool InitModuleSupport()
    {
        if (!IsAvailable) return false;
        if (!NativeLibrary.TryLoad(Lib, typeof(JavaScriptCoreEngine).Assembly, null, out var handle)) return false;
        if (!NativeLibrary.TryGetExport(handle, "NCTJSCSetModuleFetchCallback", out var export)) return false;
        var setter = Marshal.GetDelegateForFunctionPointer<SetModuleFetchCallbackNative>(export);
        moduleFetchDelegate = OnModuleFetch;
        setter(Marshal.GetFunctionPointerForDelegate(moduleFetchDelegate), IntPtr.Zero);
        if (NativeLibrary.TryGetExport(handle, "NCTJSCSetModuleResolveCallback", out var resolveExport))
        {
            var resolveSetter = Marshal.GetDelegateForFunctionPointer<SetModuleFetchCallbackNative>(resolveExport);
            moduleResolveDelegate = OnModuleResolve;
            resolveSetter(Marshal.GetFunctionPointerForDelegate(moduleResolveDelegate), IntPtr.Zero);
            moduleAliasesAvailable = true;
        }
        return true;
    }

    // The shim asks the host to canonicalize a specifier before the
    // engine keys or fetches anything: resolve it against the
    // referrer, then map the requested URL through the page's
    // redirect aliases (requested -> final response URL). Returning
    // zero means "no opinion" and the shim resolves with URL rules.
    private static IntPtr OnModuleResolve(IntPtr host, IntPtr ctx, IntPtr specifierPtr, IntPtr referrerPtr)
    {
        try
        {
            var specifier = Marshal.PtrToStringUni(specifierPtr);
            if (string.IsNullOrEmpty(specifier)) return IntPtr.Zero;
            var referrer = Marshal.PtrToStringUni(referrerPtr) ?? "";
            JavaScriptCoreEngine? engine;
            lock (moduleGate)
            {
                if (!enginesByContext.TryGetValue(ctx, out var weak) || !weak.TryGetTarget(out engine))
                    return IntPtr.Zero;
            }
            string? candidate = null;
            if (Uri.TryCreate(specifier, UriKind.Absolute, out var absolute)) candidate = absolute.AbsoluteUri;
            else if (Uri.TryCreate(referrer, UriKind.Absolute, out var referrerUri) &&
                     Uri.TryCreate(referrerUri, specifier, out var resolved)) candidate = resolved.AbsoluteUri;
            if (candidate is null)
            {
                TraceModule($"resolve specifier={specifier} referrer={referrer} -> (no opinion)");
                return IntPtr.Zero;
            }
            lock (engine.gate)
            {
                if (engine.disposed) return IntPtr.Zero;
                if (engine.moduleAliases.TryGetValue(candidate, out var canonical)) candidate = canonical;
            }
            TraceModule($"resolve specifier={specifier} referrer={referrer} -> {candidate}");
            var buffer = Malloc((nuint)((candidate.Length + 1) * 2));
            if (buffer == IntPtr.Zero) return IntPtr.Zero;
            Marshal.Copy(candidate.ToCharArray(), 0, buffer, candidate.Length);
            Marshal.WriteInt16(buffer, candidate.Length * 2, 0);
            return buffer;
        }
        catch { return IntPtr.Zero; }
    }

    private static IntPtr OnModuleFetch(IntPtr host, IntPtr ctx, IntPtr keyPtr, IntPtr referrerPtr)
    {
        try
        {
            var key = Marshal.PtrToStringUni(keyPtr);
            if (key is null) return IntPtr.Zero;
            var referrer = Marshal.PtrToStringUni(referrerPtr) ?? "";
            JavaScriptCoreEngine? engine;
            lock (moduleGate)
            {
                if (!enginesByContext.TryGetValue(ctx, out var weak) || !weak.TryGetTarget(out engine))
                    return IntPtr.Zero;
            }
            // The fetch runs on the evaluating thread, which already
            // holds the engine gate through Evaluate — Monitor is
            // reentrant, so this cannot deadlock in that flow.
            string? source;
            lock (engine.gate)
            {
                if (engine.disposed) return IntPtr.Zero;
                source = engine.moduleSources.TryGetValue(key, out var s) ? s
                    : engine.ondemandModuleSources.TryGetValue(key, out var od) ? od
                    : null;
                if (source is null && engine.ModuleSourceProvider is { } provider)
                {
                    // On-demand fetch (Report 6, WS1): the native
                    // loader's fetch contract is synchronous - the
                    // shim resolves or rejects the fetch promise
                    // inline - so a runtime module request can only
                    // be served by obtaining the source here, on the
                    // evaluating thread, inside the gate the
                    // evaluation already holds. The provider runs the
                    // checked module transport; any failure returns
                    // null and the import rejects, the browser
                    // outcome for a failed module fetch.
                    ModuleFetchResult? provided = null;
                    try { provided = provider(key); }
                    catch { provided = null; }
                    if (provided is not null)
                    {
                        engine.ondemandModuleSources[provided.FinalKey] = provided.Source;
                        if (!string.Equals(provided.FinalKey, key, StringComparison.Ordinal))
                        {
                            engine.ondemandModuleSources[key] = provided.Source;
                            engine.moduleAliases[key] = provided.FinalKey;
                        }
                        source = provided.Source;
                        TraceModule($"fetch key={key} referrer={referrer} -> on-demand {source.Length} chars (final={provided.FinalKey})");
                    }
                }
            }
            TraceModule(source is null
                ? $"fetch key={key} referrer={referrer} -> MISS (not in the registered graph, no on-demand source)"
                : $"fetch key={key} referrer={referrer} -> {source.Length} chars");
            if (source is null) return IntPtr.Zero;
            // The shim frees the returned buffer with the CRT free();
            // allocate from the same CRT (ucrtbase) so the pair matches.
            var buffer = Malloc((nuint)((source.Length + 1) * 2));
            if (buffer == IntPtr.Zero) return IntPtr.Zero;
            Marshal.Copy(source.ToCharArray(), 0, buffer, source.Length);
            Marshal.WriteInt16(buffer, source.Length * 2, 0);
            return buffer;
        }
        catch { return IntPtr.Zero; }
    }

    private readonly object gate = new();

    /// <summary>The lock every engine entry point takes while it runs
    /// page code or touches page state. Hosts that read the same state
    /// off the engine's thread — layout and painting above all — take
    /// this lock so a read never enumerates a collection a script is
    /// mutating. It is a Monitor: re-entrant for code already running
    /// under it (bindings that trigger layout mid-evaluation).</summary>
    public object SyncRoot => gate;
    private readonly JsTaskScheduler scheduler = new();
    private IntPtr group;
    private IntPtr context;
    private static int engineInstanceSeq;
    internal readonly int EngineInstanceId = System.Threading.Interlocked.Increment(ref engineInstanceSeq);
    private void TraceMtE(string message)
    {
        if (Environment.GetEnvironmentVariable("NCT_MICROTASK_TRACE") == "1")
            BrowserDebugLog.Log("mttrace", $"e#{EngineInstanceId} ctx=0x{context:X} {message}");
    }
    private IntPtr realmGlobalThis;
    private IntPtr realmWindowPrototype;
    private IntPtr realmEventTargetPrototype;

    /// <summary>The final globalThis proxy returned by the realm
    /// construction (NCTJSCCreateRealmContext): the object the
    /// context's global receiver resolves through.</summary>
    internal IntPtr RealmGlobalThis => realmGlobalThis;

    /// <summary>The construction-returned Window.prototype: the
    /// global's own prototype in this realm's chain.</summary>
    internal IntPtr RealmWindowPrototype => realmWindowPrototype;

    /// <summary>The construction-returned EventTarget.prototype:
    /// the authoritative EventTarget prototype object for this
    /// realm, the same object the window chain reaches.</summary>
    internal IntPtr RealmEventTargetPrototype => realmEventTargetPrototype;
    private DomBindings? dom;
    /// <summary>The document-bound bindings, when BindDocument has
    /// run: the view's live frame pump reaches the completion-event
    /// post helpers through this (Rendering sees Core internals).</summary>
    internal DomBindings? BoundBindings => disposed ? null : dom;
    private BrowserDocument? boundDocument;
    private bool disposed;
    private readonly Dictionary<string, string> moduleSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> moduleAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> ondemandModuleSources = new(StringComparer.Ordinal);
    // DS3: the persistent module registry's bookkeeping (the
    // sources themselves live in moduleSources /
    // ondemandModuleSources above, which the native loader's
    // fetch callback reads). States and errors are keyed by
    // registry key; waiters are single registrations released
    // when their key leaves the Fetching state.
    private readonly Dictionary<ModuleRegistryKey, ModuleRegistryState> moduleRegistry = new();
    private readonly Dictionary<ModuleRegistryKey, string> moduleRegistryErrors = new();
    private readonly List<(ModuleRegistryKey Key, Action<ModuleRegistryState> Continuation)> moduleWaiters = [];
    private readonly Dictionary<int, TaskCompletionSource<string?>> moduleCompletions = new();
    private int moduleCompletionSeq;
    private ModuleSettleCallback? settleDelegate;
    private IntPtr settleFunction;

    /// <summary>Installs the `document` global, bound to the given managed
    /// document. Script mutations go through the document façade and its
    /// mutation journal, like any other edit. Binding the SAME document
    /// again is a no-op: an engine belongs to one document for its life
    /// (one page context), and rebinding would dispose the bindings —
    /// silently dropping the page's event listeners and pending timers.
    /// Binding a different document replaces the bindings and everything
    /// they registered.</summary>
    public void BindDocument(BrowserDocument document, IControlBridge? controls = null, IElementLayoutBridge? layout = null, IPageNetworkBridge? network = null, INavigationBridge? navigation = null, CookieJar? cookies = null, WebStorage? storage = null, WebStorage? sessionStorage = null, ICanvasBridge? canvas = null, IBlobUrlRegistry? blobUrls = null, IAnimationBridge? animations = null, IFontLoadingBridge? fonts = null, IMediaPipelineBackend? mediaBackend = null, IWorkerBridge? workers = null, IBrowsingContextBridge? browsingContexts = null, IServiceWorkerBridge? serviceWorkers = null, CacheStore? cacheStore = null, string? cacheOrigin = null, IPageNetworkBridge? cacheNetwork = null, IndexedDb.IdbDatabaseManager? idb = null, IGlBridge? gl = null, IParserInsertionBridge? parserInsertion = null, IImageBridge? images = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (dom is not null && ReferenceEquals(boundDocument, document)) return;
            dom?.Dispose();
            boundDocument = document;
            dom = new DomBindings(context, realmGlobalThis, realmWindowPrototype, realmEventTargetPrototype, document, scheduler, controls, layout, network, navigation, cookies, storage, sessionStorage, canvas, blobUrls, animations, fonts, this, mediaBackend, workers, browsingContexts, serviceWorkers, cacheStore, cacheOrigin, cacheNetwork, gl, parserInsertion, images);
            dom.IdbDatabases = idb;
        }
    }

    /// <summary>Dispatches a bubbling event of the given type from the node
    /// (the control host fires "input" this way when a value is edited).
    /// Interaction events that cross shadow boundaries in browsers
    /// (input, change, click, composition) pass composed: true;
    /// submit and friends stay non-composed per spec. Returns true
    /// when a listener called preventDefault.</summary>
    public bool DispatchEvent(BrowserDocument.Node target, string type, bool composed = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(type);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // F2: host-driven control/keyboard events own their
            // activation; see DispatchClick.
            if (dom is { } d)
            {
                d.HostDispatchDepth++;
                try { return d.DispatchEvent(target, type, composed); }
                finally { d.HostDispatchDepth--; }
            }
            return false;
        }
    }

    /// <summary>Reads the bindings' aside checked entry for a
    /// control with no materialized bridge state yet (F2: a
    /// boundary script runs before any layout), without consuming
    /// it. The view's :checked snapshot peeks here so script-set
    /// liveness agrees with the cascade before the state exists.</summary>
    public (bool On, long Seq)? PeekPendingChecked(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.PeekPendingChecked(key);
        }
    }

    /// <summary>Removes and returns the bindings' aside checked
    /// entry for a control: the view calls this once when the
    /// control state materializes, so script-set liveness
    /// predating layout survives creation from the attributes.</summary>
    public (bool On, long Seq)? TakePendingChecked(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.TakePendingChecked(key);
        }
    }

    /// <summary>Removes and returns the bindings' aside value for
    /// a text-entry control: the view calls this once when the
    /// state materializes, so script-set values predating layout
    /// survive creation from the (default) attribute.</summary>
    public string? TakePendingValue(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.TakePendingValue(key);
        }
    }

    /// <summary>Drops the bindings' aside checked entry only when
    /// it is older than the given sequence: a materializing radio
    /// supersedes older same-group pendings, while a newer one
    /// still wins when it materializes.</summary>
    public void ClearPendingCheckedOlderThan(string key, long seq)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            dom?.ClearPendingCheckedOlderThan(key, seq);
        }
    }

    /// <summary>Settles a stylesheet link's fetch (the view's style
    /// collection calls this once per fetched link element): the
    /// bindings deliver the element's load or error event on the
    /// page scheduler. Quiet on disposal: a settle can race the
    /// page's teardown from the collection's async flow.</summary>
    public void NotifyLinkSettled(BrowserDocument.Node node, string href, bool success)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(href);
        lock (gate)
        {
            if (disposed) return;
            dom?.NotifyLinkSettled(node, href, success);
        }
    }

    /// <summary>Opens a new load cycle for a stylesheet link
    /// (the host's dynamic-stylesheet path calls this when it
    /// starts a fetch): the bindings' delivered record for the
    /// (element, href) pair is cleared, so the new cycle's
    /// settle can fire even when an earlier cycle for the same
    /// href already delivered -- an href round trip or a
    /// remove/reinsert is a new load in a browser, with its own
    /// event. A recollection re-settling a pair whose cycle it
    /// did not open still dedups as before.</summary>
    public void ResetLinkLoad(BrowserDocument.Node node, string href)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(href);
        lock (gate)
        {
            if (disposed) return;
            dom?.ResetLinkLoad(node, href);
        }
    }

    /// <summary>Settles a dynamic style element's @import fetch
    /// (the view's dynamic-stylesheet path calls this when the
    /// element's imports resolve): the bindings deliver the
    /// element's load or error event on the page scheduler.
    /// Mirrors NotifyLinkSettled (same scheduler, same
    /// once-per-source dedupe, same detached/changed-text
    /// guards).</summary>
    public void NotifyStyleSettled(BrowserDocument.Node node, string text, bool success)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(text);
        lock (gate)
        {
            if (disposed) return;
            dom?.NotifyStyleSettled(node, text, success);
        }
    }

    /// <summary>Opens a new load cycle for a style element's text
    /// (the host's dynamic-stylesheet path calls this when it
    /// starts an import expansion): the bindings' delivered
    /// record for the (element, text) pair is cleared, so the new
    /// cycle's settle fires its own event. Mirrors
    /// ResetLinkLoad.</summary>
    public void ResetStyleLoad(BrowserDocument.Node node, string text)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(text);
        lock (gate)
        {
            if (disposed) return;
            dom?.ResetStyleLoad(node, text);
        }
    }

    /// <summary>Settles an img's current-source load (the view's
    /// image collection calls this once per settled node): the
    /// bindings deliver the element's load or error event on the
    /// page scheduler. Quiet on disposal: a settle can race the
    /// page's teardown from the collection's async flow. Mirrors
    /// NotifyLinkSettled (same scheduler, same once-per-source
    /// dedupe, same detached/changed-source guards).</summary>
    public void NotifyImageSettled(BrowserDocument.Node node, string src, bool success)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(src);
        lock (gate)
        {
            if (disposed) return;
            dom?.NotifyImageSettled(node, src, success);
        }
    }

    /// <summary>Opens a new load cycle for an img's source (the
    /// view's image collection calls this when a source change
    /// sends the node back to fetch). Mirrors ResetLinkLoad.</summary>
    public void ResetImageLoad(BrowserDocument.Node node, string src)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(src);
        lock (gate)
        {
            if (disposed) return;
            dom?.ResetImageLoad(node, src);
        }
    }

    /// <summary>The (host id, value) pairs the owner form's
    /// submission encodes (T2c): form-associated custom elements
    /// with a stored value, resolved against the page document by
    /// the host. Empty outside a bound document.</summary>
    public IReadOnlyList<(string HostId, string Value)> GetFormAssociatedValues(string formId)
    {
        ArgumentNullException.ThrowIfNull(formId);
        lock (gate)
        {
            if (disposed) return [];
            return dom?.GetFormAssociatedValues(formId) ?? [];
        }
    }

    /// <summary>Advances the document's script-visible ready state
    /// (A3.1): the view sets "interactive" at its DOMContentLoaded
    /// step and "complete" at its load step, in dispatch order, so
    /// document.readyState reads correctly inside the handlers
    /// themselves.</summary>
    public void SetDocumentReadyState(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (gate)
        {
            if (disposed) return;
            dom?.SetDocumentReadyState(state);
        }
    }

    /// <summary>Pushes the script element a classic script
    /// execution belongs to onto the bindings' currentScript
    /// stack (DS1): the view's script pass pushes around every
    /// classic Evaluate; dynamic inline execution pushes inside
    /// the bindings themselves. Module evaluation never
    /// pushes.</summary>
    public void PushCurrentScript(BrowserDocument.Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (gate)
        {
            if (disposed) return;
            dom?.PushCurrentScript(node);
        }
    }

    public void PopCurrentScript()
    {
        lock (gate)
        {
            if (disposed) return;
            dom?.PopCurrentScript();
        }
    }

    /// <summary>Marks a script element executed (DS1): the
    /// navigation pass reports each parser script it runs, so
    /// the coordinator's state record carries the
    /// already-started fact a later clone inherits.</summary>
    public void MarkScriptExecuted(BrowserDocument.Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        lock (gate)
        {
            if (disposed) return;
            dom?.MarkScriptExecuted(node);
        }
    }

    /// <summary>Reads the page's adopted stylesheets for the cascade
    /// join (Stage 3 CSSOM lane, queue 8.2): the document list and,
    /// per shadow-root node id, each shadow list, as serial snapshots
    /// the host converts to engine sheets. Empty when no document is
    /// bound or the engine is disposed.</summary>
    public (List<AdoptedSheetData> Document, Dictionary<string, List<AdoptedSheetData>> Shadows) ReadAdoptedSnapshots()
    {
        lock (gate)
        {
            if (disposed || dom is null) return (new(), new());
            return (dom.SnapshotAdoptedDocumentSheets(), dom.SnapshotAdoptedShadowSheets());
        }
    }

    /// <summary>Fires a lifecycle event at the window (DOMContentLoaded's
    /// window step, load) through the DOM bindings.</summary>
    public bool DispatchWindowEvent(string type)

    {
        ArgumentNullException.ThrowIfNull(type);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.DispatchWindowEvent(type) ?? false;
        }
    }

    /// <summary>Delivers layout-observer callbacks (ResizeObserver,
    /// IntersectionObserver) against the newest snapshot. Called
    /// on the engine's task queue after a relayout or a scroll
    /// change; the bindings recompute and deliver only changes.</summary>
    public void NotifyLayoutChanged()
    {
        lock (gate)
        {
            if (disposed) return;
            dom?.NotifyLayoutChanged();
        }
    }

    /// <summary>Fires popstate at the window with the traversed
    /// entry's serialized state (see the session-history model in
    /// the view). Returns true when a listener called preventDefault.</summary>
    public bool DispatchPopState(string? stateJson)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.DispatchPopStateEvent(stateJson) ?? false;
        }
    }

    /// <summary>Fires hashchange at the window for a traversal
    /// whose fragment moved.</summary>
    public bool DispatchHashChange(string oldUrl, string newUrl)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return dom?.DispatchHashChangeEvent(oldUrl, newUrl) ?? false;
        }
    }

    /// <summary>Dispatches a bubbling click event from the given node through the
    /// DOM bindings. Returns true when a listener called preventDefault.</summary>
    public bool DispatchClick(BrowserDocument.Node target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // F2: host-driven taps own activation (the view toggles
            // controls and fires input/change/submit itself), so the
            // engine-side behavior below stays out of their dynamic
            // extent; script .click()/dispatchEvent paths are
            // unaffected (depth zero).
            if (dom is { } d)
            {
                d.HostDispatchDepth++;
                // A genuine activation click is composed per UI
                // Events: ancestors outside the target's shadow
                // tree hear it, as with a real user tap.
                try { return d.DispatchEvent(target, "click", composed: true); }
                finally { d.HostDispatchDepth--; }
            }
            return false;
        }
    }

    /// <summary>Errors thrown by event listeners during dispatch (diagnostics).</summary>
    public IReadOnlyList<string> DispatchErrors
    {
        get { lock (gate) { return dom?.DispatchErrors.ToArray() ?? []; } }
    }

    public JavaScriptCoreEngine()
    {
        if (!IsAvailable)
            throw new NotSupportedException("The JavaScriptCore native library is not present in this build. See src/Nct.Browser.Core/JavaScript/native/README.md.");
        group = JSContextGroupCreate();
        // Realm construction (Option E): the custom build's
        // NCTJSCCreateRealmContext creates the realm with its chain
        // already built -- global -> Window.prototype ->
        // EventTarget.prototype -> Object.prototype, all in the new
        // realm's VM, the global remaining a JSAPIGlobalObject with
        // the full NCT method table -- and returns the final
        // globalThis proxy plus the two prototype objects. The
        // export is REQUIRED (see RealmConstructionAvailable): the
        // stock JSGlobalContextCreateInGroup cannot produce this
        // realm (its NULL-class form leaves the global's prototype
        // as Object.prototype with no Window position; its
        // custom-class form runs the global on the base method
        // table and drops the NCT hooks), so there is no fallback.
        if (!RealmConstructionAvailable)
            throw new NotSupportedException("The loaded JavaScriptCore build lacks NCTJSCCreateRealmContext (stale or partial native binary); realm construction cannot proceed.");
        context = NCTJSCCreateRealmContext(group, out realmGlobalThis, out realmWindowPrototype, out realmEventTargetPrototype);
        if (group == IntPtr.Zero || context == IntPtr.Zero)
            throw new InvalidOperationException("JavaScriptCore failed to create a script context.");
        TraceMtE("context created");
        _ = ModulesAvailable; // registers the process-wide module fetch callback
        _ = UncaughtReportingAvailable; // registers the process-wide uncaught-exception callback
        _ = RejectionReportingAvailable; // registers the process-wide promise-rejection tracker callback (Workstream B: without this, the shim's tracker forward stays unregistered in any process that never evaluates the property — Checks section 95's availability assertion used to be the only evaluation, which is why bare-engine checks passed while real pages never saw a Handle forward)
        lock (moduleGate) enginesByContext[context] = new WeakReference<JavaScriptCoreEngine>(this);
        InstallModuleSettle();
    }

    /// <summary>Installs the __nctModuleSettle host function the
    /// module entry kick (EvaluateModuleEntryAsync) completes
    /// through: (id, ok, errorText). An NCT-internal name, not a
    /// web API.</summary>
    private void InstallModuleSettle()
    {
        settleDelegate = OnModuleSettle;
        var name = JSStringCreateWithUTF8CString("__nctModuleSettle");
        try
        {
            var fn = JSObjectMakeFunctionWithCallback(context, name, settleDelegate);
            if (fn == IntPtr.Zero) return;
            JSValueProtect(context, fn);
            settleFunction = fn;
            var prop = JSStringCreateWithUTF8CString("__nctModuleSettle");
            try { JSObjectSetProperty(context, JSContextGetGlobalObject(context), prop, fn, 0, out _); }
            finally { JSStringRelease(prop); }
        }
        finally { JSStringRelease(name); }
    }

    private IntPtr OnModuleSettle(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        try
        {
            if (count >= 3)
            {
                var id = (int)JSValueToNumber(ctx, Marshal.ReadIntPtr(arguments, 0), out _);
                var ok = JSValueToBoolean(ctx, Marshal.ReadIntPtr(arguments, IntPtr.Size));
                var error = ValueToString(Marshal.ReadIntPtr(arguments, IntPtr.Size * 2));
                TaskCompletionSource<string?>? pending = null;
                lock (gate)
                {
                    if (moduleCompletions.Remove(id, out var found)) pending = found;
                }
                if (moduleTrace)
                {
                    long elapsed = -1;
                    lock (moduleGate) { if (moduleKickTimes.Remove(id, out var kick)) elapsed = moduleClock.ElapsedMilliseconds - kick; }
                    TraceModule($"entry settle id={id} ok={ok} elapsed={elapsed}ms" + (ok ? "" : $" error={error}"));
                }
                pending?.TrySetResult(ok ? null : error);
            }
        }
        catch { /* a settle failure must not escape into the engine */ }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Replaces the module source map the native loader
    /// serves for this context: resolved absolute URL → source text.
    /// The view fills it from the checked transport (graph discovery)
    /// before kicking any module entry; a key absent from the map
    /// falls back to ModuleSourceProvider (an on-demand fetch) and
    /// fails its fetch only when no provider answers.</summary>
    /// <summary>One module source obtained on demand: the source
    /// text and the final URL it came from (the transport's
    /// response URL, after any redirects).</summary>
    public sealed record ModuleFetchResult(string Source, string FinalKey);

    /// <summary>Host hook for module fetches the registered graph
    /// cannot answer (scrolling programme, Report 6, WS1). The view
    /// installs it: it runs the same checked module transport graph
    /// discovery uses and returns null when the fetch fails
    /// (transport error, non-2xx status, non-JavaScript MIME, CORS
    /// refusal, page replaced), which rejects the import. Returned
    /// sources are cached in a page-lifetime map that graph
    /// registration never clears, so a module is fetched on demand
    /// at most once per page and later imports share the one
    /// module record. The hook runs under the engine gate on the
    /// evaluating thread - in settled owner mode that is the owner
    /// thread, so module work is part of the owner's work
    /// processing; in the settled pumping path it is the pump
    /// thread. No additional thread executes page code for module
    /// work, and there is no settlement loop: the loader drives
    /// the graph itself, one fetch callback per module.</summary>
    public Func<string, ModuleFetchResult?>? ModuleSourceProvider { get; set; }

    public void SetModuleSources(IReadOnlyDictionary<string, string> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // DS item (C) fix (section 194): bulk registration
            // is ADDITIVE -- the first registration of a source
            // wins and no bulk call ever removes one. The pass
            // supplies its accumulated set before each element's
            // evaluation, and each final URL is discovered once
            // per pass, so the pass's own registrations are
            // unaffected; what changes is that a source a dynamic
            // walk registered additively is no longer destroyed
            // by a later element's bulk call (the demotion section
            // 164C measured as a cost, whose refetch section 194
            // showed is a correctness exposure: a failed refetch
            // makes an already-evaluated module's later insertions
            // fail, and a changed-source refetch leaves the
            // registry holding a source the native loader never
            // evaluated). The realm is per-navigation (one engine
            // per page context), so a source retained for the
            // realm's life is retained for the page's life only.
            foreach (var (key, source) in sources)
                if (!moduleSources.ContainsKey(key)) moduleSources[key] = source;
            // DS3 coherence: a source the pass registers is
            // Available in the persistent registry too, so a
            // dynamic walk (or a state query) sees one realm
            // state whichever path registered the module.
            foreach (var key in sources.Keys)
            {
                var registryKey = new ModuleRegistryKey(key);
                moduleRegistry[registryKey] = ModuleRegistryState.Available;
                moduleRegistryErrors.Remove(registryKey);
            }
        }
        TraceModule($"sources registered: {sources.Count} modules");
    }

    /// <summary>Merges into the redirect alias map for this context:
    /// requested URL → final response URL, as discovery learned it
    /// from the transport. The shim's resolve step canonicalizes
    /// every specifier through it, so a module's identity, its
    /// import.meta.url and the base for its relative imports are
    /// the final URL — matching the HTML rules (a module script's
    /// base URL is its response URL). Sources are keyed by final
    /// URL in <see cref="SetModuleSources"/>.</summary>
    public void SetModuleAliases(IReadOnlyDictionary<string, string> aliases)
    {
        ArgumentNullException.ThrowIfNull(aliases);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // Additive, like SetModuleSources (the section-194
            // fix): the first registration of an alias wins and
            // no bulk call removes one, so a redirect a dynamic
            // fetch learned cannot be unlearned by a later bulk
            // registration that does not mention it.
            foreach (var (requested, final) in aliases)
                if (!moduleAliases.ContainsKey(requested)) moduleAliases[requested] = final;
        }
    }

    // ---- DS3: the persistent realm-owned module registry ----
    // The registry is an index and a fetch-sharing ledger over
    // the native loader's source store (moduleSources /
    // ondemandModuleSources), owned by this engine for its
    // realm's lifetime. It never links or evaluates anything:
    // the native loader does that, from the registered sources,
    // with its own cycle and live-binding semantics. The
    // navigation pass's bulk registration above is additive
    // too; the registry derives availability from the sources
    // actually present, so the two paths read one coherent
    // realm state.
    //
    // THE SEAM (DS4, amended by the DS item (C) fix in section
    // 194 -- the full statement is the registry's own contract
    // in ModuleRegistry.cs): bulk registration merges and
    // never removes, so a registered source -- the pass's or a
    // dynamic walk's -- stays available for the realm's life;
    // additive registration never discards an existing source;
    // ModuleRegistryKey (canonical URL + type) is the one
    // identity, and the source tables key by the same canonical
    // URL string, so the native host callback reached through
    // any entry point (pass registration, a dynamic walk, the
    // on-demand provider below) preserves one source identity
    // per module.

    private string CanonicalModuleUrlLocked(string url) =>
        moduleAliases.TryGetValue(url, out var canonical) ? canonical : url;

    /// <inheritdoc/>
    public bool ModulesReady => ModulesAvailable;

    /// <inheritdoc/>
    public ModuleRegistryState GetModuleState(ModuleRegistryKey key)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var canonical = CanonicalModuleUrlLocked(key.Url);
            var present = moduleSources.ContainsKey(canonical) || ondemandModuleSources.ContainsKey(canonical);
            // Availability is derived from the sources actually
            // registered: a source the pass or the on-demand
            // path registered reads Available with no DS3
            // bookkeeping at all. Registration never removes a
            // source (the section-194 additive rule), so a
            // stored Available always has its source; the
            // derivation stays the authority regardless, and a
            // stored Available with no source (unreachable
            // while registration is additive) still reads
            // NotRequested rather than a stale Available.
            if (present) return ModuleRegistryState.Available;
            var stored = moduleRegistry.TryGetValue(key with { Url = canonical }, out var s) ? s
                : moduleRegistry.TryGetValue(key, out var rs) ? rs
                : ModuleRegistryState.NotRequested;
            return stored == ModuleRegistryState.Available ? ModuleRegistryState.NotRequested : stored;
        }
    }

    /// <inheritdoc/>
    public string? GetModuleError(ModuleRegistryKey key)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (moduleRegistryErrors.TryGetValue(key, out var error)) return error;
            var canonical = CanonicalModuleUrlLocked(key.Url);
            return moduleRegistryErrors.TryGetValue(key with { Url = canonical }, out var canonicalError) ? canonicalError : null;
        }
    }

    /// <inheritdoc/>
    public bool TryGetModuleSource(ModuleRegistryKey key, out string source, out string canonicalUrl)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            canonicalUrl = CanonicalModuleUrlLocked(key.Url);
            if (moduleSources.TryGetValue(canonicalUrl, out var registered)) { source = registered; return true; }
            if (ondemandModuleSources.TryGetValue(canonicalUrl, out var ondemand)) { source = ondemand; return true; }
            source = "";
            return false;
        }
    }

    /// <inheritdoc/>
    public bool TryBeginModuleFetch(ModuleRegistryKey key)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (GetModuleState(key) != ModuleRegistryState.NotRequested) return false;
            moduleRegistry[key] = ModuleRegistryState.Fetching;
            var canonical = CanonicalModuleUrlLocked(key.Url);
            if (!string.Equals(canonical, key.Url, StringComparison.Ordinal))
                moduleRegistry[key with { Url = canonical }] = ModuleRegistryState.Fetching;
            TraceModule($"registry: fetch claimed for {key.Url}");
            return true;
        }
    }

    /// <inheritdoc/>
    public void CompleteModuleFetch(ModuleRegistryKey requestedKey, string source, string finalUrl)
    {
        List<Action<ModuleRegistryState>> release;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var finalKey = requestedKey with { Url = finalUrl };
            // The first registration wins: another request may
            // have reached the same final URL first, and module
            // identity must not change under it.
            if (!moduleSources.ContainsKey(finalUrl)) moduleSources[finalUrl] = source;
            if (!string.Equals(finalUrl, requestedKey.Url, StringComparison.Ordinal))
                moduleAliases[requestedKey.Url] = finalUrl;
            moduleRegistry[finalKey] = ModuleRegistryState.Available;
            moduleRegistryErrors.Remove(finalKey);
            moduleRegistry[requestedKey] = ModuleRegistryState.Available;
            moduleRegistryErrors.Remove(requestedKey);
            release = TakeModuleWaitersLocked(requestedKey, finalKey);
            TraceModule($"registry: {requestedKey.Url} -> available (final={finalUrl}, {source.Length} chars)");
        }
        PostModuleWaiters(release, ModuleRegistryState.Available);
    }

    /// <inheritdoc/>
    public void FailModuleFetch(ModuleRegistryKey key, string error)
    {
        List<Action<ModuleRegistryState>> release;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var canonical = CanonicalModuleUrlLocked(key.Url);
            var canonicalKey = key with { Url = canonical };
            moduleRegistry[key] = ModuleRegistryState.Failed;
            moduleRegistryErrors[key] = error;
            moduleRegistry[canonicalKey] = ModuleRegistryState.Failed;
            moduleRegistryErrors[canonicalKey] = error;
            release = TakeModuleWaitersLocked(key, canonicalKey);
            TraceModule($"registry: {key.Url} -> failed ({error})");
        }
        PostModuleWaiters(release, ModuleRegistryState.Failed);
    }

    /// <inheritdoc/>
    public void RegisterModuleSource(ModuleRegistryKey key, string source)
    {
        List<Action<ModuleRegistryState>> release;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!moduleSources.ContainsKey(key.Url)) moduleSources[key.Url] = source;
            moduleRegistry[key] = ModuleRegistryState.Available;
            moduleRegistryErrors.Remove(key);
            release = TakeModuleWaitersLocked(key, key);
        }
        PostModuleWaiters(release, ModuleRegistryState.Available);
    }

    /// <inheritdoc/>
    public void WhenModuleSettled(ModuleRegistryKey key, Action<ModuleRegistryState> continuation)
    {
        ArgumentNullException.ThrowIfNull(continuation);
        ModuleRegistryState state;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            state = GetModuleState(key);
            if (state == ModuleRegistryState.Fetching)
            {
                moduleWaiters.Add((key, continuation));
                return;
            }
        }
        // Not fetching: the continuation still runs as a queued
        // task, never inline on the caller's stack.
        scheduler.Post(() => continuation(state));
    }

    private List<Action<ModuleRegistryState>> TakeModuleWaitersLocked(ModuleRegistryKey first, ModuleRegistryKey second)
    {
        var release = new List<Action<ModuleRegistryState>>();
        for (var i = moduleWaiters.Count - 1; i >= 0; i--)
        {
            var entry = moduleWaiters[i];
            // A waiter registered under either the requested or
            // the canonical key names the same module; each
            // registration is released exactly once.
            var canonical = CanonicalModuleUrlLocked(entry.Key.Url);
            if (entry.Key.Equals(first) || entry.Key.Equals(second)
                || string.Equals(canonical, first.Url, StringComparison.Ordinal)
                || string.Equals(canonical, second.Url, StringComparison.Ordinal))
            {
                release.Add(entry.Continuation);
                moduleWaiters.RemoveAt(i);
            }
        }
        release.Reverse();
        return release;
    }

    private void PostModuleWaiters(List<Action<ModuleRegistryState>> waiters, ModuleRegistryState state)
    {
        foreach (var continuation in waiters)
            scheduler.Post(() => continuation(state));
    }

    /// <inheritdoc/>
    public Task<string?> StartModuleEntry(string key, string baseSourceUrl) =>
        EvaluateModuleEntryAsync(key, baseSourceUrl);

    /// <summary>Kicks a native module entry by its resolved key and
    /// completes when the module (and its graph) has evaluated:
    /// null on success, the error text on rejection. The kick is a
    /// dynamic import evaluated with the page URL as its source URL,
    /// so relative resolution inside it behaves as the page's.</summary>
    public async Task<string?> EvaluateModuleEntryAsync(string key, string baseSourceUrl, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!ModulesAvailable)
            return "native modules are unavailable in this JavaScriptCore build (the module shim export is missing)";
        TaskCompletionSource<string?> completion;
        int id;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            id = ++moduleCompletionSeq;
            completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            moduleCompletions[id] = completion;
        }
        var script = "import(" + System.Text.Json.JsonSerializer.Serialize(key)
            + ").then(function () { __nctModuleSettle(" + id + ", true, ''); }, function (e) { __nctModuleSettle(" + id
            + ", false, String(e && e.message ? e.message : e)); })";
        if (moduleTrace) { lock (moduleGate) moduleKickTimes[id] = moduleClock.ElapsedMilliseconds; }
        TraceModule($"entry kick id={id} key={key}");
        try { EvaluateCore(script, baseSourceUrl); }
        catch (JavaScriptException ex) { lock (gate) moduleCompletions.Remove(id); return ex.Message; }
        catch (ObjectDisposedException) { lock (gate) moduleCompletions.Remove(id); return "the page's script context was disposed"; }
        try { return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            if (moduleTrace)
            {
                long elapsed = -1;
                lock (moduleGate) { if (moduleKickTimes.Remove(id, out var kick)) elapsed = moduleClock.ElapsedMilliseconds - kick; }
                TraceModule($"entry ABANDONED id={id} key={key} after {elapsed}ms (the wait was cancelled; the module promise itself never settled or rejected)");
            }
            throw;
        }
        finally { lock (gate) moduleCompletions.Remove(id); }
    }

    /// <summary>The raw context handle for same-assembly hosts that
    /// install their own globals (worker realms). Zero after disposal.</summary>
    internal IntPtr ContextHandle
    {
        get { lock (gate) return disposed ? IntPtr.Zero : context; }
    }

    /// <summary>Delivers a worker-to-page message to the page Worker object
    /// with the given id. Safe after disposal (no delivery).</summary>
    public void DispatchWorkerMessage(string workerId, string? dataJson, string origin)
    {
        ArgumentNullException.ThrowIfNull(workerId);
        ArgumentNullException.ThrowIfNull(origin);
        lock (gate)
        {
            if (disposed) return;
            dom?.DispatchWorkerMessage(workerId, dataJson, origin);
        }
    }

    /// <summary>Delivers a worker error to the page Worker object with the
    /// given id. Safe after disposal (no delivery).</summary>
    public void DispatchWorkerError(string workerId, string message, string filename, int lineno, int colno)
    {
        ArgumentNullException.ThrowIfNull(workerId);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(filename);
        lock (gate)
        {
            if (disposed) return;
            dom?.DispatchWorkerError(workerId, message, filename, lineno, colno);
        }
    }

    public object? Evaluate(string script) => Evaluate(script, null);

    /// <summary>Evaluate with a source URL: the script's source
    /// origin becomes that URL, so a dynamic import() the script
    /// issues resolves against it (Report 6, WS1 - a classic script
    /// evaluated anonymously gives import() an empty referrer, the
    /// loader then keeps the raw relative specifier as the module
    /// key, and no registered source can ever match it).</summary>
    public object? Evaluate(string script, string? sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(script);
        var waitWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            // F4: parser imports record no document mutations, so
            // a script can otherwise read a bare id-global before
            // any install ran (the recorded aria deaths). The
            // pre-evaluation sweep installs the globals for
            // everything parsed so far; script-side additions are
            // installed synchronously by the mutation handler.
            dom?.SyncNamedAccess();
            var waited = waitWatch?.ElapsedMilliseconds ?? 0;
            var holdWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
            var result = EvaluateCore(script, sourceUrl);
            if (WheelTrace.Enabled) WheelTrace.Log($"engine Evaluate wait={waited}ms hold={holdWatch!.ElapsedMilliseconds}ms");
            return result;
        }
    }

    /// <summary>Evaluate under the engine gate (the caller holds it),
    /// optionally with a source URL — module entry kicks pass the
    /// page URL so dynamic-import resolution has the page as its
    /// referrer.</summary>
    private object? EvaluateCore(string script, string? sourceUrl)
    {
        var jsScript = JSStringCreateWithUTF8CString(script);
        // A zero string means the UTF-8 conversion failed; evaluating a
        // null script would silently no-op (the U+2019 bug — any script
        // containing a right single quote vanished without a trace).
        if (jsScript == IntPtr.Zero) throw new InvalidOperationException("JavaScriptCore could not convert the script text to UTF-8.");
        var jsUrl = sourceUrl is null ? IntPtr.Zero : JSStringCreateWithUTF8CString(sourceUrl);
        try
        {
            var result = JSEvaluateScript(context, jsScript, IntPtr.Zero, jsUrl, 1, out var exception);
            if (exception != IntPtr.Zero) throw new JavaScriptException(ValueToString(exception));
            return Convert(result);
        }
        finally
        {
            JSStringRelease(jsScript);
            if (jsUrl != IntPtr.Zero) JSStringRelease(jsUrl);
        }
    }

    // ---- the scheduling contract (see IJsEngine) ----

    /// <summary>The dynamic-script load-delay obligations the
    /// bound document's coordinator currently holds (DS4): one
    /// per prepared dynamic script element, from its preparation
    /// until its terminal disposition. The navigation pass
    /// consults this at its single lifecycle firing point; zero
    /// when no document is bound.</summary>
    public int PendingDynamicScriptObligations => dom?.PendingDynamicScriptObligations ?? 0;

    public void QueueTask(Action task)
    {
        ArgumentNullException.ThrowIfNull(task);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            scheduler.Post(task);
        }
    }

    /// <summary>A service-worker activation happened under this page
    /// (waiting phase): recompute the controller so a version swap under
    /// the same scope surfaces as controllerchange. Additive, no
    /// behaviour change otherwise.</summary>
    public void NoteServiceWorkerControllerChanged()
    {
        try { dom?.NoteServiceWorkerControllerChanged(); }
        catch { /* a reporting failure never breaks activation */ }
    }

    /// <summary>A background @font-face settlement for one host-set
    /// entry: marshalled onto the engine task queue so the face's
    /// loaded promise and document.fonts.ready settle on the engine
    /// thread. A torn-down page simply never completes (the fetch
    /// rule), and a page whose bindings were never created has no
    /// promises to settle.</summary>
    public void NotifyFontFaceSettled(object handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        lock (gate)
        {
            if (disposed) return;
            var bindings = dom;
            if (bindings is null) return;
            scheduler.Post(() => bindings.OnBackgroundFontFaceSettled(handle));
        }
    }

    /// <summary>QueueTask without blocking on the gate (scrolling
    /// programme, Report 2): false when the gate is held elsewhere or
    /// the engine is disposed. The snapshot-paint path completes its
    /// layout gate-free and must not wait out a running script just
    /// to post the layout-observer notification.</summary>
    public bool TryQueueTask(Action task)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (!System.Threading.Monitor.TryEnter(gate, 0)) return false;
        try
        {
            if (disposed) return false;
            scheduler.Post(task);
            return true;
        }
        finally { System.Threading.Monitor.Exit(gate); }
    }

    /// <summary>RunTasks without blocking on the gate (scrolling
    /// programme, Report 2): false when the gate is held elsewhere.
    /// The shell's UI-thread pump uses this under snapshot painting
    /// so a long evaluation cannot park the UI thread inside the
    /// pump's gate acquisition; the next 100ms tick retries.</summary>
    public bool TryRunTasks(int maxTasks, out int ran)
    {
        ran = 0;
        if (OwnerRefusesExecution())
        {
            if (WheelTrace.Enabled) WheelTrace.Log("engine TryRunTasks refused: settled owner mode, caller is not the owner");
            return false;
        }
        if (!System.Threading.Monitor.TryEnter(gate, 0))
        {
            // Report 4: a skipped pump is itself trace evidence —
            // the gate is held elsewhere (a long evaluation or a
            // blocking RunTasks on another thread), and without this
            // line flag-on holds through the TryRunTasks path were
            // invisible in the trace (the Report-3 timer-variant
            // finding). Mirrors the RunTasks span below.
            if (WheelTrace.Enabled) WheelTrace.Log("engine TryRunTasks gate-held skip");
            return false;
        }
        try
        {
            if (disposed) return false;
            var holdWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
            ran = scheduler.RunDue(maxTasks, RunMicrotaskCheckpointCore);
            RecordTaskRun(ran);
            if (WheelTrace.Enabled) WheelTrace.Log($"engine TryRunTasks wait=0ms hold={holdWatch!.ElapsedMilliseconds}ms ran={ran}");
            return true;
        }
        finally { System.Threading.Monitor.Exit(gate); }
    }

    public int RunTasks(int maxTasks = 32)
    {
        var waitWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        lock (gate)
        {
            if (disposed) return 0;
            if (OwnerRefusesExecution())
            {
                if (WheelTrace.Enabled) WheelTrace.Log("engine RunTasks refused: settled owner mode, caller is not the owner");
                return 0;
            }
            var waited = waitWatch?.ElapsedMilliseconds ?? 0;
            var holdWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
            var ran = scheduler.RunDue(maxTasks, RunMicrotaskCheckpointCore);
            RecordTaskRun(ran);
            if (WheelTrace.Enabled) WheelTrace.Log($"engine RunTasks wait={waited}ms hold={holdWatch!.ElapsedMilliseconds}ms ran={ran}");
            return ran;
        }
    }

    // ---- document-execution ownership (scrolling programme,
    // Report 5, WS1) ----
    // When the view enables owner mode for a page (NCT_OWNER_PUMP=1),
    // a per-context JsExecutionOwner thread becomes the ONLY thread
    // allowed to run the task queue once it has claimed ownership at
    // the navigation->settled transfer. Before the claim, navigation-
    // time processing (the pipeline's script stage and module settle
    // loop) pumps as today — the claim is the transfer point: atomic
    // under the gate, so there is no overlap and no gap (work queued
    // before the claim simply waits in the scheduler for the owner).
    // After the claim, RunTasks/TryRunTasks from any other thread
    // refuse (return 0/false) instead of executing page callbacks;
    // host APIs (Evaluate, QueueTask) are unaffected — QueueTask only
    // posts and signals, Evaluate is a host-initiated synchronous
    // evaluation serialized by the same gate, as before.
    private bool ownerMode;
    private int ownerThreadId;
    private long tasksRunByOwner;
    private long tasksRunOffOwner;

    /// <summary>Arms owner mode. Idempotent; called by the owner
    /// object when it starts, before any claim.</summary>
    public void EnableOwnerMode() { lock (gate) ownerMode = true; }

    public bool OwnerModeEnabled { get { lock (gate) return ownerMode; } }

    /// <summary>The managed thread id that claimed settled ownership,
    /// or 0 while unclaimed (navigation-time processing).</summary>
    public int OwnerThreadId => System.Threading.Volatile.Read(ref ownerThreadId);

    /// <summary>True once the settled owner has claimed.</summary>
    public bool OwnershipClaimed => ownerMode && OwnerThreadId != 0;

    /// <summary>Claims settled ownership for the calling thread.
    /// False when disposed or already claimed by another thread.</summary>
    public bool TryClaimOwnership()
    {
        lock (gate)
        {
            if (disposed) return false;
            var me = Environment.CurrentManagedThreadId;
            if (ownerThreadId == 0) { ownerThreadId = me; return true; }
            return ownerThreadId == me;
        }
    }

    /// <summary>Releases the calling thread's claim, if it holds it.</summary>
    public void ReleaseOwnership()
    {
        lock (gate)
        {
            if (ownerThreadId == Environment.CurrentManagedThreadId) ownerThreadId = 0;
        }
    }

    private bool OwnerRefusesExecution() =>
        ownerMode && ownerThreadId != 0 && ownerThreadId != Environment.CurrentManagedThreadId;

    private void RecordTaskRun(int ran)
    {
        if (ran <= 0) return;
        if (ownerThreadId != 0 && ownerThreadId == Environment.CurrentManagedThreadId)
            System.Threading.Interlocked.Add(ref tasksRunByOwner, ran);
        else
            System.Threading.Interlocked.Add(ref tasksRunOffOwner, ran);
    }

    /// <summary>Tasks executed by the claimed owner thread since the
    /// claim (diagnostics / acceptance evidence).</summary>
    public long TasksRunByOwner => System.Threading.Interlocked.Read(ref tasksRunByOwner);

    /// <summary>Tasks executed by any non-owner thread. In settled
    /// owner mode this must stay at its pre-claim value — the
    /// exactly-once / exclusive-ownership evidence.</summary>
    public long TasksRunOffOwner => System.Threading.Interlocked.Read(ref tasksRunOffOwner);

    /// <summary>The owner's wake-up hook: forwarded to the
    /// scheduler's work-added signal. Set once by the owner object;
    /// the hook only signals, never runs work.</summary>
    public Action? WorkAddedHook
    {
        get => scheduler.OnWorkAdded;
        set => scheduler.OnWorkAdded = value;
    }

    /// <summary>Time until the next queued task or timer is due
    /// (zero when work is already due, null when the queue is
    /// empty) — the owner's event-driven wait interval.</summary>
    public TimeSpan? NextWorkDueIn()
    {
        lock (gate) return disposed ? null : scheduler.NextDueIn;
    }

    /// <summary>Runs due tasks as the claimed owner. Throws when the
    /// caller is not the owner thread — a programming error, unlike
    /// the pump paths which refuse quietly.</summary>
    public int RunTasksOwned(int maxTasks = 32)
    {
        lock (gate)
        {
            if (disposed) return 0;
            if (ownerThreadId == 0 || ownerThreadId != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("RunTasksOwned called by a thread that does not hold settled ownership.");
            var ran = scheduler.RunDue(maxTasks, RunMicrotaskCheckpointCore);
            RecordTaskRun(ran);
            if (WheelTrace.Enabled) WheelTrace.Log($"engine RunTasksOwned ran={ran} thread={Environment.CurrentManagedThreadId}");
            return ran;
        }
    }

    /// <summary>Runs host work ON the owner thread, under the gate
    /// (scrolling programme, Report 7, WS2): the execution-owner
    /// contract's input lane. The document owner drains queued
    /// document input through this method; each work item performs
    /// target resolution, listener dispatch and default actions
    /// against the live document with the same task/checkpoint
    /// semantics as any owner task - JavaScriptCore drains its
    /// promise-job queue whenever the JS stack empties, so a
    /// handler's promise reactions complete before the next item
    /// runs, exactly as between tasks. Throws when the caller is not
    /// the claimed owner thread, like RunTasksOwned: input processed
    /// anywhere else would be the Report 6 defect (page JS executing
    /// on the UI thread under a gate wait) in a new costume.</summary>
    public void RunOwnedHostWork(Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (gate)
        {
            if (disposed) return;
            if (ownerThreadId == 0 || ownerThreadId != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("RunOwnedHostWork called by a thread that does not hold settled ownership.");
            work();
        }
    }

    public void RunMicrotaskCheckpoint()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            RunMicrotaskCheckpointCore();
        }
    }

    /// <summary>JavaScriptCore drains its promise-job (microtask) queue
    /// whenever the JS stack empties — after every JSEvaluateScript and every
    /// native callback return — so at any point where managed code holds the
    /// lock, the queue is already drained and there is nothing to do. This
    /// was verified empirically against the WinCairo build: a promise
    /// continuation scheduled by one Evaluate has run by the next. The
    /// checkpoint is therefore structural here; an engine without that
    /// behavior would drain its queue in this method.</summary>
    private void RunMicrotaskCheckpointCore() { }

    public int PendingWorkCount
    {
        get { lock (gate) return scheduler.PendingCount; }
    }

    /// <summary>Errors thrown by tasks and timer callbacks, in order. A task
    /// error never stops the pump; it lands here (and the page keeps going).</summary>
    public IReadOnlyList<string> TaskErrors
    {
        get { lock (gate) return scheduler.Errors.ToArray(); }
    }

    private object? Convert(IntPtr value)
    {
        if (value == IntPtr.Zero) return null;
        return JSValueGetType(context, value) switch
        {
            1 or 0 => null,                                     // null, undefined
            2 => JSValueToBoolean(context, value),              // boolean
            3 => JSValueToNumber(context, value, out _),        // number
            4 => ValueToString(value),                          // string
            _ => ValueToString(value)                           // object/symbol/bigint: string form in v1
        };
    }

    private string ValueToString(IntPtr value)
    {
        var copy = JSValueToStringCopy(context, value, out _);
        if (copy == IntPtr.Zero) return "";
        try
        {
            // UTF-16 units, read directly: the UTF-8 read drops
            // lone surrogates (see DomBindings), which IDL strings
            // must round-trip (F3).
            var length = (int)JSStringGetLength(copy);
            if (length == 0) return "";
            var chars = new char[length];
            System.Runtime.InteropServices.Marshal.Copy(JSStringGetCharactersPtr(copy), chars, 0, length);
            return new string(chars);
        }
        finally { JSStringRelease(copy); }
    }

    public void Dispose()
    {
        // Teardown must stay bounded: a page task batch can outlive the
        // owner's bounded stop (one long script evaluation holds the gate
        // for minutes — Apple home page, front-info T1). Parking teardown
        // on the gate forever is worse than leaking one context on the way
        // out, so take the gate with a bound and abandon the release when
        // a batch refuses to yield. The OS reclaims everything on process
        // exit; an interactive tab-close with a runaway script leaks its
        // context instead of hanging (runaway-script termination is tracked
        // separately). Managed parts are left undisposed on this path too:
        // the still-running batch may be using them.
        if (!System.Threading.Monitor.TryEnter(gate, TimeSpan.FromSeconds(10)))
        {
            disposed = true;
            TraceMtE("engine dispose abandoned: gate held past bound; native release skipped");
            return;
        }
        try
        {
            if (disposed) return;
            disposed = true;
            dom?.Dispose();
            dom = null;
            scheduler.Clear();
            if (context != IntPtr.Zero)
            {
                lock (moduleGate) enginesByContext.Remove(context);
                foreach (var pending in moduleCompletions.Values)
                    pending.TrySetResult("the page's script context was disposed");
                moduleCompletions.Clear();
            }
            if (context != IntPtr.Zero) { TraceMtE("context releasing"); JSGlobalContextRelease(context); }
            if (group != IntPtr.Zero) JSContextGroupRelease(group);
            context = group = IntPtr.Zero;
        }
        finally { System.Threading.Monitor.Exit(gate); }
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGroupCreate();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSContextGroupRelease(IntPtr group);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr NCTJSCCreateRealmContext(IntPtr group, out IntPtr globalThis, out IntPtr windowPrototype, out IntPtr eventTargetPrototype);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSGlobalContextRelease(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringCreateWithUTF8CString([MarshalAs(UnmanagedType.LPUTF8Str)] string str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSStringRelease(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetUTF8CString(IntPtr str, byte[] buffer, nuint size);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetMaximumUTF8CStringSize(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetLength(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringGetCharactersPtr(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSEvaluateScript(IntPtr ctx, IntPtr script, IntPtr thisObject, IntPtr sourceURL, int startingLineNumber, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern uint JSValueGetType(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueToBoolean(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueToStringCopy(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGetGlobalObject(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeFunctionWithCallback(IntPtr ctx, IntPtr name, ModuleSettleCallback callAsFunction);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSObjectSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, uint attributes, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeUndefined(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueProtect(IntPtr ctx, IntPtr value);
    [DllImport("ucrtbase.dll", EntryPoint = "malloc", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr Malloc(nuint size);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ModuleFetchCallback(IntPtr host, IntPtr ctx, IntPtr key, IntPtr referrer);

    private delegate IntPtr ModuleResolveCallback(IntPtr host, IntPtr ctx, IntPtr specifier, IntPtr referrer);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr ModuleSettleCallback(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint argumentCount, IntPtr arguments, out IntPtr exception);

    private delegate void SetModuleFetchCallbackNative(IntPtr callback, IntPtr host);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void UncaughtExceptionCallback(IntPtr host, IntPtr ctx, IntPtr value);

    private delegate void SetUncaughtExceptionCallbackNative(IntPtr callback, IntPtr host);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PromiseRejectionCallback(IntPtr host, IntPtr ctx, IntPtr promise, IntPtr reason, int operation);

    private delegate void SetPromiseRejectionCallbackNative(IntPtr callback, IntPtr host);
}

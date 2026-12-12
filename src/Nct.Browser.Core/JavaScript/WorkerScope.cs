using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;

namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// A dedicated Web Worker script realm (workers pilot): one JavaScriptCore
/// engine — its own context group — on its own thread, with its own task
/// queue. The host (the page view) starts it, feeds it the fetched script
/// source, posts messages into its cross-thread inbox, and tears it down
/// with <see cref="Terminate"/> (page lifetime) or worker-side
/// <c>close()</c>.
///
/// The global surface is a deliberate subset, and every boundary fails
/// closed. Common: timers, queueMicrotask, structuredClone, MessageChannel
/// / MessagePort, addEventListener / removeEventListener,
/// navigator.userAgent, performance.now, location (the worker script's
/// URL). Dedicated adds: self, postMessage, close,
/// onmessage/onmessageerror/onerror.
/// Message payloads cross realms as surface-3 envelopes (structured-clone
/// semantics + MessagePort transfer): the full clone table round-trips;
/// functions, symbols and unlisted host objects are a DataCloneError at
/// the sending postMessage, and ArrayBuffer transfer is a DataCloneError
/// (the binding cannot detach).
///
/// Worker-initiated fetch/Request/Response/Headers ride the host's
/// SkipServiceWorkers bridge (surface 5): the worker thread snapshots
/// the call, the bridge completion re-enters through the inbox, and a
/// torn-down realm never settles. The value shapes follow the Fetch
/// Standard and the fetch-api reference (guards, method normalisation,
/// iteration); bodies stay whole byte[] and AbortSignal, Request clone
/// and Response statics are named remainders.
/// `importScripts` (surface 6) blocks the worker thread on the host's
/// fetch `Task` directly (Option B): per URL in argument order, resolve
/// against the worker script URL, fetch via the host delegate, evaluate
/// on this thread; the per-scope import CTS (cancelled by Close/Dispose)
/// releases a parked import on terminate. Refusals surface as the decided
/// `TypeError` (user ruling 2026-12-09), not the spec's `NetworkError`.
/// Not implemented: worker-side Blob/File (a page-sent Blob surfaces as
/// messageerror), SharedArrayBuffer, and worker-to-worker nesting.
/// </summary>
public sealed class WorkerScope : IDisposable
{
    private const string Lib = "JavaScriptCore";

    private JavaScriptCoreEngine? engine;
    private readonly JsTaskScheduler scheduler = new();
    private IntPtr ctx;
    private readonly string scriptUrl;
    private readonly string pageOrigin;
    private readonly bool serviceWorker;
    private readonly IPageNetworkBridge? network;
    /// <summary>The calling version's registry hooks (skipWaiting, the
    /// claim gate, Clients queries). Null only for dedicated workers,
    /// whose global never exposes the Clients surface.</summary>
    private readonly ServiceWorkerRealmHooks? serviceHooks;
    /// <summary>The host's synchronous-bridge script fetch (surface 6):
    /// resolves an absolute worker-relative URL to its source text through
    /// the checked transport. Null only on the bridgeless ctor, where
    /// `importScripts` keeps the explicit-error row.</summary>
    private readonly Func<Uri, CancellationToken, Task<string>>? importFetch;
    /// <summary>Per-scope import CTS (surface 6): cancelled by
    /// <see cref="Close"/> before it takes the worker gate, so a worker
    /// thread parked in a synchronous import fetch releases promptly on
    /// terminate instead of holding the gate until the fetch settles.
    /// Never disposed (Close/Dispose may race; Cancel is idempotent).</summary>
    private readonly CancellationTokenSource importCts = new();
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private volatile bool closed;
    private volatile bool disposed;

    private readonly record struct ListenerEntry(IntPtr Function, bool Once);
    private readonly Dictionary<string, List<ListenerEntry>> listeners = new(StringComparer.Ordinal);
    private IntPtr onmessage = IntPtr.Zero;
    private IntPtr onmessageerror = IntPtr.Zero;
    private IntPtr onerror = IntPtr.Zero;
    private IntPtr onfetch = IntPtr.Zero;
    private IntPtr oninstall = IntPtr.Zero;
    private IntPtr onactivate = IntPtr.Zero;

    private sealed class HostFunction(WorkerScope scope, string name)
    {
        public WorkerScope Scope = scope;
        public object? State;
        public string Name = name;
    }

    /// <summary>A worker-to-host message: the surface-3 envelope payload
    /// (an opaque string; null carries an undefined value) and the page origin.</summary>
    public event Action<string?, string>? MessageToHost;

    /// <summary>An uncaught worker error (listener, timer or microtask):
    /// the exception's string form. The host routes it to the page's
    /// Worker object as an error event.</summary>
    public event Action<string>? ErrorToHost;

    /// <summary>Errors thrown by worker tasks and timer callbacks, in order
    /// (diagnostics; the page-visible path is <see cref="ErrorToHost"/>).</summary>
    public List<string> Errors { get; } = [];

    public bool IsClosed => closed || disposed;
    public string ScriptUrl => scriptUrl;

    // ---- own thread ------------------------------------------------------

    /// <summary>MessagePort wrappers by endpoint id (surface 3): every
    /// wrapper a host hook adopts or registers is protected here until
    /// its endpoint closes or this scope is disposed.</summary>
    private readonly Dictionary<string, IntPtr> portWrappers = new(StringComparer.Ordinal);

    private readonly Thread workerThread;
    private readonly AutoResetEvent wakeup = new(false);
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool teardownDone;

    public WorkerScope(string scriptUrl, string pageOrigin)
        : this(scriptUrl, pageOrigin, serviceWorker: false, network: null, cacheStore: null, importFetch: null)
    {
    }

    /// <summary>Creates a dedicated-worker realm with worker-initiated
    /// fetch: same dedicated global as the bridgeless ctor, but fetch()
    /// and Request/Response/Headers ride the host's SkipServiceWorkers
    /// bridge (a worker's own fetch reaches the checked transport
    /// directly, never re-entering a service-worker registration).</summary>
    public static WorkerScope CreateDedicatedWorker(string scriptUrl, string pageOrigin, IPageNetworkBridge network, Func<Uri, CancellationToken, Task<string>>? importFetch = null)
    {
        ArgumentNullException.ThrowIfNull(network);
        return new WorkerScope(scriptUrl, pageOrigin, serviceWorker: false, network: network, cacheStore: null, importFetch: importFetch);
    }

    /// <summary>Creates a service-worker realm: same own-thread machinery,
    /// but the service-worker global (install/activate/fetch lifecycle,
    /// Request/Response/Headers, unintercepted fetch, Cache Storage)
    /// instead of the dedicated surface. The network bridge must bypass
    /// service-worker interception (a worker's own fetch reaches the
    /// checked transport directly, never re-entering the registration it
    /// belongs to). The cache store is the registry-owned origin map the
    /// realm's caches global binds against. The hooks bind the realm to
    /// its own version (skipWaiting, claim gate, Clients queries).</summary>
    public static WorkerScope CreateServiceWorker(string scriptUrl, string pageOrigin, IPageNetworkBridge network, CacheStore cacheStore, ServiceWorkerRealmHooks? hooks = null, Func<Uri, CancellationToken, Task<string>>? importFetch = null)
    {
        ArgumentNullException.ThrowIfNull(network);
        ArgumentNullException.ThrowIfNull(cacheStore);
        return new WorkerScope(scriptUrl, pageOrigin, serviceWorker: true, network: network, cacheStore: cacheStore, hooks: hooks, importFetch: importFetch);
    }

    private WorkerScope(string scriptUrl, string pageOrigin, bool serviceWorker, IPageNetworkBridge? network, CacheStore? cacheStore, ServiceWorkerRealmHooks? hooks = null, Func<Uri, CancellationToken, Task<string>>? importFetch = null)
    {
        this.scriptUrl = scriptUrl;
        this.pageOrigin = pageOrigin;
        this.serviceWorker = serviceWorker;
        this.network = network;
        this.cacheStore = cacheStore;
        this.serviceHooks = hooks;
        this.importFetch = importFetch;
        workerThread = new Thread(ThreadProc) { IsBackground = true, Name = (serviceWorker ? "NctServiceWorker:" : "NctWorker:") + scriptUrl };
        workerThread.Start();
        // Engine creation happens on the worker thread; surface a broken
        // realm synchronously so the host reports it as an error event.
        ready.Task.GetAwaiter().GetResult();
        if (engine is null || ctx == IntPtr.Zero)
            throw new InvalidOperationException("The worker's script context could not be created.");
    }

    private void ThreadProc()
    {
        JavaScriptCoreEngine created;
        try
        {
            created = new JavaScriptCoreEngine();
        }
        catch (Exception ex)
        {
            ready.TrySetException(ex);
            return;
        }
        IntPtr createdCtx;
        try
        {
            createdCtx = created.ContextHandle;
            if (createdCtx == IntPtr.Zero) throw new InvalidOperationException("The worker's script context could not be created.");
        }
        catch (Exception ex)
        {
            try { created.Dispose(); } catch { /* best-effort */ }
            ready.TrySetException(ex);
            return;
        }
        engine = created;
        ctx = createdCtx;
        // Both realms own fetch value types whose callbacks resolve
        // their scope through this map (the dedicated global shares
        // the same machinery).
        lock (scopeGate) scopeContexts[ctx] = new WeakReference<WorkerScope>(this);
        try
        {
            hostFunctionClass = CreateHostFunctionClass();
            if (functionPrototype == IntPtr.Zero) functionPrototype = EvaluateFunction("(Function.prototype)");
            InstallGlobals();
        }
        catch (Exception ex)
        {
            // The realm never became usable: fail construction on the
            // calling thread instead of dying on this one (an unhandled
            // worker-thread exception would take the host down with it).
            try { created.Dispose(); } catch { /* best-effort */ }
            engine = null;
            ctx = IntPtr.Zero;
            ready.TrySetException(ex);
            return;
        }
        ready.TrySetResult();
        try
        {
            PumpLoop(created);
        }
        finally
        {
            Teardown(created, createdCtx);
        }
    }

    private void PumpLoop(JavaScriptCoreEngine created)
    {
        while (true)
        {
            TimeSpan wait = Timeout.InfiniteTimeSpan;
            lock (created.SyncRoot)
            {
                if (closed || disposed) return;
                while (inbox.TryDequeue(out var pending)) scheduler.Post(pending);
                try { scheduler.RunDue(64, static () => { }); }
                catch { /* scheduler records its own errors; the loop survives */ }
                if (closed || disposed) return;
                wait = scheduler.NextDueIn ?? Timeout.InfiniteTimeSpan;
            }
            if (wait == Timeout.InfiniteTimeSpan) wakeup.WaitOne();
            else if (wait > TimeSpan.Zero) wakeup.WaitOne(wait);
        }
    }

    private void Signal() { try { wakeup.Set(); } catch { /* shutdown race */ } }

    // ---- host API (any thread) --------------------------------------------

    /// <summary>Evaluates the worker's script source, in order with every
    /// other queued worker task. Parse or evaluation failures route to
    /// <see cref="ErrorToHost"/>; nothing throws here once constructed.</summary>
    public void EvaluateScript(string source)
    {
        ObjectDisposedException.ThrowIf(closed || disposed, this);
        var captured = source;
        inbox.Enqueue(() =>
        {
            try { engine!.Evaluate(captured); }
            catch (JavaScriptException ex) { ReportError(ex.Message); }
            catch (Exception ex) { ReportError("Error: Worker evaluation failed: " + ex.Message); }
        });
        Signal();
    }

    /// <summary>Queues a page-to-worker message (a surface-3 envelope) for
    /// the worker's task queue. Dropped when the worker is closed.</summary>
    public void PostMessageToWorker(string? dataJson)
    {
        if (closed || disposed) return;
        var captured = dataJson;
        inbox.Enqueue(() => DispatchMessageEvent(captured));
        Signal();
    }

    /// <summary>Whether the realm has a listener (or on-handler) for the type.</summary>
    public bool HasListener(string type)
    {
        var created = engine;
        if (created is null || ctx == IntPtr.Zero) return false;
        lock (created.SyncRoot)
        {
            if (listeners.TryGetValue(type, out var list) && list.Count > 0) return true;
            return type switch
            {
                "message" => onmessage != IntPtr.Zero,
                "messageerror" => onmessageerror != IntPtr.Zero,
                "error" => onerror != IntPtr.Zero,
                "fetch" => onfetch != IntPtr.Zero,
                "install" => oninstall != IntPtr.Zero,
                "activate" => onactivate != IntPtr.Zero,
                _ => false,
            };
        }
    }

    /// <summary>Terminates the worker: pending tasks and timers are dropped,
    /// the thread stops, and no further message or error event fires. The
    /// engine itself is released by <see cref="Dispose"/> on the worker
    /// thread; safe to call from any thread, including the worker's own
    /// (via <c>close()</c>).</summary>
    public void Close()
    {
        // Surface 6: cancel the import CTS BEFORE taking the worker gate.
        // A worker thread parked in a synchronous import fetch holds the
        // gate while blocked, so a cancel issued under the gate could
        // never release it; cancelling first lets the parked GetResult
        // throw, unwind the task, and free the gate for the section below.
        try { importCts.Cancel(); } catch { /* teardown stays best-effort */ }
        var created = engine;
        if (created is null) { closed = true; Signal(); return; }
        lock (created.SyncRoot)
        {
            if (closed || disposed) return;
            closed = true;
            scheduler.Clear();
        }
        while (inbox.TryDequeue(out _)) { /* close() discards queued tasks */ }
        Signal();
    }

    public void Dispose()
    {
        if (disposed) return;
        Close();
        if (Thread.CurrentThread != workerThread)
        {
            try { if (!workerThread.Join(TimeSpan.FromSeconds(5))) closed = true; }
            catch { /* teardown stays best-effort */ }
        }
        var created = engine;
        if (!teardownDone && created is not null && ctx != IntPtr.Zero)
        {
            // The worker thread is gone without running teardown (it never
            // started its loop): release on this thread instead.
            try
            {
                lock (created.SyncRoot) ReleaseRealm(created);
            }
            catch { /* teardown stays best-effort */ }
            try { created.Dispose(); } catch { /* best-effort */ }
            teardownDone = true;
        }
        try { wakeup.Dispose(); } catch { /* best-effort */ }
        disposed = true;
    }

    private void Teardown(JavaScriptCoreEngine created, IntPtr createdCtx)
    {
        try
        {
            lock (created.SyncRoot) ReleaseRealm(created);
        }
        catch { /* teardown stays best-effort */ }
        try { created.Dispose(); } catch { /* best-effort */ }
        teardownDone = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>Cross-thread inbox: host posts land here lock-free from any
    /// thread and are moved onto the task queue under the engine gate by the
    /// worker thread's pump loop. One lock order everywhere: the worker gate
    /// only — host reporting (MessageToHost/ErrorToHost) never takes the
    /// page gate, the host re-posts to the page queue itself.</summary>
    private readonly ConcurrentQueue<Action> inbox = new();

    /// <summary>Delivers a page-to-worker message: the payload is a
    /// surface-3 envelope, rebuilt in this realm (adopting any transferred
    /// ports). A rebuild failure fires messageerror instead of message
    /// (spec §9.4.4). Dropped when the worker is closed.</summary>
    private void DispatchMessageEvent(string? envelope)
    {
        if (closed || disposed) return;
        var evt = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        if (envelope is not null && TransportDecode(envelope, out var value, out var ports))
        {
            SetProp(evt, "type", MakeString("message"));
            SetProp(evt, "data", value);
            SetProp(evt, "origin", MakeString(pageOrigin));
            SetProp(evt, "source", JSValueMakeNull(ctx));
            SetProp(evt, "ports", ports);
            Deliver("message", evt);
        }
        else
        {
            SetProp(evt, "type", MakeString("messageerror"));
            SetProp(evt, "data", JSValueMakeUndefined(ctx));
            SetProp(evt, "origin", MakeString(pageOrigin));
            SetProp(evt, "source", JSValueMakeNull(ctx));
            SetProp(evt, "ports", JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _));
            Deliver("messageerror", evt);
        }
    }

    private void Deliver(string type, IntPtr evt)
    {
        List<ListenerEntry> snapshot = listeners.TryGetValue(type, out var list) ? [.. list] : [];
        var handler = type switch
        {
            "message" => onmessage,
            "messageerror" => onmessageerror,
            "error" => onerror,
            "fetch" => onfetch,
            "install" => oninstall,
            "activate" => onactivate,
            _ => IntPtr.Zero,
        };
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, evt);
            var global = JSContextGetGlobalObject(ctx);
            foreach (var entry in snapshot)
            {
                if (entry.Once) RemoveListener(type, entry.Function);
                JSObjectCallAsFunction(ctx, entry.Function, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) ReportError(ToManagedString(ex));
            }
            if (handler != IntPtr.Zero)
            {
                JSObjectCallAsFunction(ctx, handler, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) ReportError(ToManagedString(ex));
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void ReportError(string message)
    {
        if (closed || disposed) return;
        Errors.Add(message);
        try { ErrorToHost?.Invoke(message); }
        catch { /* a host reporting failure must not break the pump */ }
    }

    private void AddListener(string type, IntPtr function, bool once)
    {
        if (!listeners.TryGetValue(type, out var list)) listeners[type] = list = [];
        if (list.Any(e => e.Function == function)) return;
        JSValueProtect(ctx, function);
        list.Add(new ListenerEntry(function, once));
    }

    private void RemoveListener(string type, IntPtr function)
    {
        if (!listeners.TryGetValue(type, out var list)) return;
        var index = list.FindIndex(e => e.Function == function);
        if (index < 0) return;
        list.RemoveAt(index);
        JSValueUnprotect(ctx, function);
    }

    // ---- globals --------------------------------------------------------------

    private IntPtr hostFunctionClass;
    private IntPtr functionPrototype;
    private readonly List<IntPtr> hostFunctionObjects = [];
    private readonly List<IntPtr> allocations = [];

    private void InstallGlobals()
    {
        var global = JSContextGetGlobalObject(ctx);
        SetGlobal("self", global);
        SetGlobal("setTimeout", MakeHostFunction("setTimeout"));
        SetGlobal("clearTimeout", MakeHostFunction("clearTimeout"));
        SetGlobal("setInterval", MakeHostFunction("setInterval"));
        SetGlobal("clearInterval", MakeHostFunction("clearInterval"));
        SetGlobal("queueMicrotask", MakeHostFunction("queueMicrotask"));
        SetGlobal("addEventListener", MakeHostFunction("addEventListener"));
        SetGlobal("removeEventListener", MakeHostFunction("removeEventListener"));
        SetGlobal("structuredClone", EvaluateFunction(StructuredCloneSource));
        SetGlobal("__nctHostClone", MakeHostFunction("cloneHostValue"));
        InstallMessageTransport();
        if (!serviceWorker)
        {
            SetGlobal("postMessage", MakeHostFunction("postMessage"));
            SetGlobal("close", MakeHostFunction("close"));
            DefineAccessor("onmessage", "onmessage");
            DefineAccessor("onmessageerror", "onmessageerror");
            DefineAccessor("onerror", "onerror");
        }
        else
        {
            SetGlobal("skipWaiting", MakeHostFunction("skipWaiting"));
            var clients = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
            SetProp(clients, "claim", MakeHostFunction("clientsClaim"));
            SetProp(clients, "matchAll", MakeHostFunction("clientsMatchAll"));
            SetProp(clients, "get", MakeHostFunction("clientsGet"));
            SetGlobal("clients", clients);
            DefineAccessor("onfetch", "onfetch");
            DefineAccessor("oninstall", "oninstall");
            DefineAccessor("onactivate", "onactivate");
        }
        SetGlobal("importScripts", MakeHostFunction("importScripts"));
        var navigator = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(navigator, "userAgent", MakeString("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NCTBrowser/1.0"));
        SetProp(navigator, "platform", MakeString("Win32"));
        SetProp(navigator, "onLine", JSValueMakeBoolean(ctx, true));
        SetProp(navigator, "hardwareConcurrency", JSValueMakeNumber(ctx, 4));
        SetGlobal("navigator", navigator);
        var performance = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(performance, "now", MakeHostFunction("performanceNow"));
        SetProp(performance, "timeOrigin", JSValueMakeNumber(ctx, 0));
        SetGlobal("performance", performance);
        var location = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        Uri? uri = Uri.TryCreate(scriptUrl, UriKind.Absolute, out var parsed) ? parsed : null;
        SetProp(location, "href", MakeString(scriptUrl));
        SetProp(location, "origin", MakeString(uri is not null && uri.Scheme is "http" or "https" ? $"{uri.Scheme}://{uri.Authority}" : "null"));
        SetProp(location, "protocol", MakeString(uri is null ? "" : uri.Scheme + ":"));
        SetProp(location, "host", MakeString(uri?.Authority ?? ""));
        SetProp(location, "pathname", MakeString(uri?.AbsolutePath ?? ""));
        SetProp(location, "search", MakeString(uri?.Query ?? ""));
        SetProp(location, "hash", MakeString(uri?.Fragment ?? ""));
        SetGlobal("location", location);
        // Worker-realm fetch (surface 5): BOTH realms install fetch +
        // Request/Response/Headers over the same value-type machinery,
        // aligned to the Fetch Standard and the fetch-api reference
        // shapes (guards, method normalisation, iteration). The cache
        // classes stay service-worker-only.
        responseClass = CreateClass("NctWorkerResponse",
            [("status", GetResponseStatus, null, 2), ("statusText", GetResponseStatusText, null, 2),
             ("ok", GetResponseOk, null, 2), ("url", GetResponseUrl, null, 2),
             ("type", GetResponseType, null, 2), ("redirected", GetResponseRedirected, null, 2),
             ("headers", GetResponseHeaders, null, 2), ("bodyUsed", GetResponseBodyUsed, null, 2)],
            [("text", CallResponseText, 0), ("json", CallResponseJson, 0)]);
        requestClass = CreateClass("NctWorkerRequest",
            [("url", GetRequestUrl, null, 2), ("method", GetRequestMethod, null, 2),
             ("headers", GetRequestHeaders, null, 2), ("mode", GetRequestMode, null, 2)],
            []);
        headersClass = CreateClass("NctWorkerHeaders", [],
            [("get", CallHeadersGet, 0), ("has", CallHeadersHas, 0),
             ("set", CallHeadersSet, 0), ("append", CallHeadersAppend, 0),
             ("delete", CallHeadersDelete, 0), ("keys", CallHeadersKeys, 0),
             ("values", CallHeadersValues, 0), ("entries", CallHeadersEntries, 0),
             ("forEach", CallHeadersForEach, 0), ("getSetCookie", CallHeadersGetSetCookie, 0)]);
        var responseCtor = JSObjectMakeConstructor(ctx, responseClass, ConstructResponse);
        TrackConstructor(responseCtor);
        SetGlobal("Response", responseCtor);
        var requestCtor = JSObjectMakeConstructor(ctx, requestClass, ConstructRequest);
        TrackConstructor(requestCtor);
        SetGlobal("Request", requestCtor);
        var headersCtor = JSObjectMakeConstructor(ctx, headersClass, ConstructHeaders);
        TrackConstructor(headersCtor);
        SetGlobal("Headers", headersCtor);
        TagIterable(headersCtor, "entries");
        SetGlobal("fetch", MakeHostFunction("fetch"));
        if (serviceWorker && cacheStore is not null) InstallCaches();

        void TrackConstructor(IntPtr ctor)
        {
            constructorObjects.Add(ctor);
            lock (constructorGate) constructorScopes[ctor] = this;
        }
    }

    private IntPtr responseClass;
    private IntPtr requestClass;
    private IntPtr headersClass;
    private IntPtr cacheClass;
    private IntPtr cacheStorageClass;
    private IntPtr cachesObject = IntPtr.Zero;
    private readonly CacheStore? cacheStore;
    private readonly List<ScopeCacheAdd> cacheAdds = [];

    private static readonly Dictionary<IntPtr, WorkerScope> constructorScopes = new();
    private static readonly object constructorGate = new();

    private static readonly Dictionary<IntPtr, WeakReference<WorkerScope>> scopeContexts = new();
    private static readonly object scopeGate = new();

    private static WorkerScope WorkerScopeFor(IntPtr ctx)
    {
        lock (scopeGate)
        {
            if (scopeContexts.TryGetValue(ctx, out var weak) && weak.TryGetTarget(out var scope)) return scope;
            throw new InvalidOperationException("No service worker scope owns this context.");
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetPropertyCallback(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool SetPropertyCallback(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception);
    private delegate IntPtr CallAsConstructorCallback(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception);

    private IntPtr CreateClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(name),
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private IntPtr BuildStaticValues((string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values)
    {
        if (values.Length == 0) return IntPtr.Zero;
        var size = Marshal.SizeOf<JSStaticValue>();
        var block = Marshal.AllocHGlobal(size * (values.Length + 1));
        allocations.Add(block);
        for (var i = 0; i < values.Length; i++)
        {
            var entry = new JSStaticValue
            {
                name = AllocUtf8(values[i].Item1),
                getProperty = values[i].Item2 is { } get ? Marshal.GetFunctionPointerForDelegate(get) : IntPtr.Zero,
                setProperty = values[i].Item3 is { } set ? Marshal.GetFunctionPointerForDelegate(set) : IntPtr.Zero,
                attributes = values[i].Item4,
            };
            Marshal.StructureToPtr(entry, block + i * size, false);
        }
        Marshal.StructureToPtr(new JSStaticValue(), block + values.Length * size, false);
        return block;
    }

    private IntPtr BuildStaticFunctions((string, CallAsFunctionCallback, uint)[] functions)
    {
        if (functions.Length == 0) return IntPtr.Zero;
        var size = Marshal.SizeOf<JSStaticFunction>();
        var block = Marshal.AllocHGlobal(size * (functions.Length + 1));
        allocations.Add(block);
        for (var i = 0; i < functions.Length; i++)
        {
            var entry = new JSStaticFunction
            {
                name = AllocUtf8(functions[i].Item1),
                callAsFunction = Marshal.GetFunctionPointerForDelegate(functions[i].Item2),
                attributes = functions[i].Item3,
            };
            Marshal.StructureToPtr(entry, block + i * size, false);
        }
        Marshal.StructureToPtr(new JSStaticFunction(), block + functions.Length * size, false);
        return block;
    }

    // ---- service-worker fetch value types ---------------------------------------

    private sealed class ScopeHeadersState(WorkerScope scope) : ICloneReject
    {
        public WorkerScope Scope = scope;
        /// <summary>The Fetch guard: "none" for standalone Headers,
        /// "request" on Request headers (forbidden names drop),
        /// "response" on Response headers (set-cookie drops),
        /// "immutable" on fetch() results (mutation throws).</summary>
        public string Guard = "none";
        public readonly List<KeyValuePair<string, string>> Entries = [];
    }

    private sealed class ScopeResponseState(WorkerScope scope) : ICloneReject
    {
        public WorkerScope Scope = scope;
        public int Status = 200;
        public string StatusText = "";
        public ScopeHeadersState Headers = new(scope);
        public IntPtr HeadersWrapper;
        public byte[] Body = [];
        public string Url = "";
        public bool BodyUsed;
        /// <summary>The Fetch response type ("basic"/"cors"/...) and
        /// redirect flag, mapped from the transport result on fetch().</summary>
        public string Type = "basic";
        public bool Redirected;
    }

    /// <summary>A service worker response, shaped for the host: the
    /// interception result carries this instead of the realm's private
    /// response state.</summary>
    public sealed record WorkerResponseSnapshot(int Status, string StatusText, string Url, byte[] Body, IReadOnlyList<KeyValuePair<string, string>> Headers);

    /// <summary>The outcome of one intercepted fetch: the service worker's
    /// response snapshot (null when it rejected or resolved to a
    /// non-Response), whether respondWith was called at all (false falls
    /// through to the network), and the failure text when a response was
    /// promised but bad.</summary>
    public sealed record WorkerFetchInterception(WorkerResponseSnapshot? Response, bool Responded, string? Failure);

    private sealed class ScopeRequestState(WorkerScope scope) : ICloneReject
    {
        public WorkerScope Scope = scope;
        public string Url = "";
        public string Method = "GET";
        public string Mode = "cors";
        public ScopeHeadersState Headers = new(scope);
        public IntPtr HeadersWrapper;
        public byte[]? Body;
    }

    private sealed class ScopeFetchCall(WorkerScope scope)
    {
        public WorkerScope Scope = scope;
        public IntPtr Resolve;
        public IntPtr Reject;
        public bool Settled;
    }

    private static ScopeHeadersState? HeadersOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as ScopeHeadersState;
    }

    private static ScopeResponseState? ResponseOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as ScopeResponseState;
    }

    private static ScopeRequestState? RequestOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as ScopeRequestState;
    }

    private static WorkerScope? ScopeOfConstructor(IntPtr constructor)
    {
        lock (constructorGate)
            return constructorScopes.TryGetValue(constructor, out var scope) ? scope : null;
    }

    private static IntPtr ConstructHeaders(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ScopeOfConstructor(constructor) is not { } scope || scope.disposed || scope.closed) return JSValueMakeUndefined(ctx);
        return scope.NewHeaders(args: count == 0 ? [] : ReadArgs(arguments, (int)count), out exception);
    }

    private static IntPtr ConstructRequest(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ScopeOfConstructor(constructor) is not { } scope || scope.disposed || scope.closed) return JSValueMakeUndefined(ctx);
        return scope.NewRequest(count == 0 ? [] : ReadArgs(arguments, (int)count), out exception);
    }

    private static IntPtr ConstructResponse(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ScopeOfConstructor(constructor) is not { } scope || scope.disposed || scope.closed) return JSValueMakeUndefined(ctx);
        return scope.NewResponse(count == 0 ? [] : ReadArgs(arguments, (int)count), out exception);
    }

    private static IntPtr[] ReadArgs(IntPtr arguments, int count)
    {
        var args = new IntPtr[count];
        for (var i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, i * IntPtr.Size);
        return args;
    }

    private IntPtr WrapHeaders(ScopeHeadersState state)
    {
        var obj = JSObjectMake(ctx, headersClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        hostObjects.Add(obj);
        return obj;
    }

    private IntPtr NewHeaders(IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = new ScopeHeadersState(this);
        if (args.Length >= 1)
        {
            var init = args[0];
            if (init == IntPtr.Zero || JSValueIsNull(ctx, init))
            { exception = MakeNamedError("TypeError", "Headers requires an object, a sequence, or a Headers instance."); return JSValueMakeUndefined(ctx); }
            if (!JSValueIsUndefined(ctx, init) && FillHeadersInit(state, init) is { } error)
            { exception = MakeNamedError("TypeError", error); return JSValueMakeUndefined(ctx); }
        }
        return WrapHeaders(state);
    }

    /// <summary>Fills a Headers list from a HeadersInit: a Headers
    /// instance (copied through the sorted-and-combined pairs so the
    /// target guard filters each entry), a sequence of [name, value]
    /// pairs, or a record. Values stringify as the standard prescribes.
    /// Null means done; a string is the TypeError message.</summary>
    private string? FillHeadersInit(ScopeHeadersState state, IntPtr init)
    {
        if (HeadersOf(init) is { } other)
        {
            foreach (var entry in WorkerFetchRules.SortAndCombine(other.Entries))
                if (AppendHeader(state, entry.Key, entry.Value) is { } error) return error;
            return null;
        }
        if (!JSValueIsObject(ctx, init)) return "Headers requires an object, a sequence, or a Headers instance.";
        if (IsSequenceInit(init, out var length))
        {
            for (var i = 0; i < length; i++)
            {
                var pair = JSObjectGetPropertyAtIndex(ctx, init, (uint)i, out _);
                if (!JSValueIsObject(ctx, pair)) return "Headers sequence items must be [name, value] pairs.";
                var pairLength = GetProp(pair, "length");
                if (!JSValueIsNumber(ctx, pairLength) || (int)JSValueToNumber(ctx, pairLength, out _) != 2)
                    return "Headers sequence items must be [name, value] pairs.";
                if (AppendHeader(state, ToManagedString(JSObjectGetPropertyAtIndex(ctx, pair, 0, out _)), ToManagedString(JSObjectGetPropertyAtIndex(ctx, pair, 1, out _))) is { } error) return error;
            }
            return null;
        }
        string[]? keys = ObjectKeys(init);
        if (keys is null) return "Headers requires an object, a sequence, or a Headers instance.";
        foreach (var key in keys)
            if (AppendHeader(state, key, ToManagedString(GetProp(init, key))) is { } error) return error;
        return null;
    }

    private bool IsSequenceInit(IntPtr init, out int length)
    {
        length = 0;
        var lengthProp = GetProp(init, "length");
        if (!JSValueIsNumber(ctx, lengthProp)) return false;
        length = (int)JSValueToNumber(ctx, lengthProp, out _);
        return true;
    }

    /// <summary>Fetch "append a header": normalize the value,
    /// validate, apply the guard (immutable throws, forbidden names
    /// drop silently), append. Null means done; a string is the
    /// TypeError message.</summary>
    private static string? AppendHeader(ScopeHeadersState state, string name, string value)
    {
        var normalized = WorkerFetchRules.NormalizeHeaderValue(value);
        if (!WorkerFetchRules.IsHeaderName(name)) return "The header name is invalid.";
        if (!WorkerFetchRules.IsHeaderValue(normalized)) return "The header value is invalid.";
        if (state.Guard == "immutable") return "This Headers list is immutable.";
        if (state.Guard == "request" && WorkerFetchRules.IsForbiddenRequestHeader(name, normalized)) return null;
        if (state.Guard == "response" && WorkerFetchRules.IsForbiddenResponseHeaderName(name.ToLowerInvariant())) return null;
        state.Entries.Add(new KeyValuePair<string, string>(name.ToLowerInvariant(), normalized));
        return null;
    }

    /// <summary>Fetch "set a header": normalize, validate, apply the
    /// guard, replace-first-and-remove-rest. Null means done; a string
    /// is the TypeError message.</summary>
    private static string? SetHeader(ScopeHeadersState state, string name, string value)
    {
        var normalized = WorkerFetchRules.NormalizeHeaderValue(value);
        if (!WorkerFetchRules.IsHeaderName(name)) return "The header name is invalid.";
        if (!WorkerFetchRules.IsHeaderValue(normalized)) return "The header value is invalid.";
        if (state.Guard == "immutable") return "This Headers list is immutable.";
        var lower = name.ToLowerInvariant();
        if (state.Guard == "request" && WorkerFetchRules.IsForbiddenRequestHeader(name, normalized)) return null;
        if (state.Guard == "response" && WorkerFetchRules.IsForbiddenResponseHeaderName(lower)) return null;
        state.Entries.RemoveAll(h => h.Key == lower);
        state.Entries.Add(new KeyValuePair<string, string>(lower, normalized));
        return null;
    }

    private IntPtr NewRequest(IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // A missing input is a TypeError (the reference's G2 row),
        // not an indexing crash: the old code read args[0] blind.
        if (args.Length == 0)
        { exception = MakeNamedError("TypeError", "Request requires an input URL or Request."); return JSValueMakeUndefined(ctx); }
        string url;
        string method = "GET";
        string mode = "cors";
        var headers = new ScopeHeadersState(this) { Guard = "request" };
        byte[]? body = null;
        if (RequestOf(args[0]) is { } source)
        {
            url = source.Url; method = source.Method; body = source.Body; mode = source.Mode;
            headers.Entries.AddRange(source.Headers.Entries);
        }
        else url = ToManagedString(args[0]);
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var init = args[1];
            var m = GetProp(init, "method");
            if (!JSValueIsUndefined(ctx, m) && !JSValueIsNull(ctx, m))
            {
                method = WorkerFetchRules.NormalizeFetchMethod(ToManagedString(m));
                if (!WorkerFetchRules.IsHeaderName(method) || WorkerFetchRules.IsForbiddenMethod(method))
                { exception = MakeNamedError("TypeError", $"Request method '{method}' is forbidden."); return JSValueMakeUndefined(ctx); }
            }
            var h = GetProp(init, "headers");
            if (!JSValueIsUndefined(ctx, h) && !JSValueIsNull(ctx, h))
            {
                headers = new ScopeHeadersState(this) { Guard = "request" };
                if (FillHeadersInit(headers, h) is { } headersError)
                { exception = MakeNamedError("TypeError", headersError); return JSValueMakeUndefined(ctx); }
            }
            var b = GetProp(init, "body");
            if (!JSValueIsUndefined(ctx, b) && !JSValueIsNull(ctx, b))
            {
                if (!JSValueIsString(ctx, b)) { exception = MakeNamedError("TypeError", "Request bodies in this subset are strings."); return JSValueMakeUndefined(ctx); }
                body = Encoding.UTF8.GetBytes(ToManagedString(b));
            }
        }
        // The body's implied content type lives on the headers, as
        // the standard's fill prescribes (an explicit header wins).
        if (body is not null && !headers.Entries.Any(h => h.Key == "content-type"))
            headers.Entries.Add(new("content-type", "text/plain;charset=UTF-8"));
        if (method is "GET" or "HEAD" && body is not null)
        { exception = MakeNamedError("TypeError", $"Request method '{method}' cannot carry a body."); return JSValueMakeUndefined(ctx); }
        if (!Uri.TryCreate(scriptUrl, UriKind.Absolute, out var baseUri) || !Uri.TryCreate(baseUri, url, out var resolved))
        { exception = MakeNamedError("TypeError", "Request URL does not resolve."); return JSValueMakeUndefined(ctx); }
        if (resolved.UserInfo.Length > 0)
        { exception = MakeNamedError("TypeError", "Request input URL includes credentials."); return JSValueMakeUndefined(ctx); }
        var state = new ScopeRequestState(this) { Url = resolved.AbsoluteUri, Method = method, Body = body, Mode = mode };
        state.Headers = headers;
        state.HeadersWrapper = WrapHeaders(state.Headers);
        var obj = JSObjectMake(ctx, requestClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        hostObjects.Add(obj);
        return obj;
    }

    private IntPtr NewResponse(IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        byte[] body = [];
        var hasBody = false;
        var state = new ScopeResponseState(this) { Url = scriptUrl };
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            hasBody = true;
            if (ResponseOf(args[0]) is { } source) { body = source.Body; }
            else if (JSValueIsString(ctx, args[0])) body = Encoding.UTF8.GetBytes(ToManagedString(args[0]));
            else { exception = MakeNamedError("TypeError", "Response bodies in this subset are strings."); return JSValueMakeUndefined(ctx); }
        }
        state.Body = body;
        var headers = new ScopeHeadersState(this) { Guard = "response" };
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var init = args[1];
            var status = GetProp(init, "status");
            if (!JSValueIsUndefined(ctx, status)) state.Status = (int)JSValueToNumber(ctx, status, out _);
            if (state.Status is < 200 or > 599)
            { exception = MakeNamedError("RangeError", "Response status must be in the range 200 to 599 in this subset."); return JSValueMakeUndefined(ctx); }
            var statusText = GetProp(init, "statusText");
            if (!JSValueIsUndefined(ctx, statusText)) state.StatusText = ToManagedString(statusText);
            var headersProp = GetProp(init, "headers");
            if (!JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp))
            {
                if (FillHeadersInit(headers, headersProp) is { } headersError)
                { exception = MakeNamedError("TypeError", headersError); return JSValueMakeUndefined(ctx); }
            }
        }
        if (WorkerFetchRules.IsNullBodyStatus(state.Status) && hasBody)
        { exception = MakeNamedError("TypeError", "A null-body status cannot carry a body."); return JSValueMakeUndefined(ctx); }
        if (!headers.Entries.Any(h => h.Key == "content-type") && hasBody)
            headers.Entries.Add(new("content-type", "text/plain;charset=UTF-8"));
        state.Headers = headers;
        state.HeadersWrapper = WrapHeaders(state.Headers);
        var obj = JSObjectMake(ctx, responseClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        hostObjects.Add(obj);
        return obj;
    }

    private static readonly GetPropertyCallback GetResponseStatus = GetResponseStatusImpl;
    private static IntPtr GetResponseStatusImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return JSValueMakeNumber(ctx, ResponseOf(obj)?.Status ?? 0); }

    private static readonly GetPropertyCallback GetResponseStatusText = GetResponseStatusTextImpl;
    private static IntPtr GetResponseStatusTextImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return ResponseOf(obj) is { } s ? WorkerScopeFor(ctx).MakeString(s.StatusText) : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetResponseOk = GetResponseOkImpl;
    private static IntPtr GetResponseOkImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, ResponseOf(obj) is { } s && s.Status is >= 200 and <= 299); }

    private static readonly GetPropertyCallback GetResponseUrl = GetResponseUrlImpl;
    private static IntPtr GetResponseUrlImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return ResponseOf(obj) is { } s ? WorkerScopeFor(ctx).MakeString(s.Url) : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetResponseType = GetResponseTypeImpl;
    private static IntPtr GetResponseTypeImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return ResponseOf(obj) is { } s ? WorkerScopeFor(ctx).MakeString(s.Type) : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetResponseRedirected = GetResponseRedirectedImpl;
    private static IntPtr GetResponseRedirectedImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, ResponseOf(obj)?.Redirected ?? false); }

    private static readonly GetPropertyCallback GetResponseHeaders = GetResponseHeadersImpl;
    private static IntPtr GetResponseHeadersImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return ResponseOf(obj) is { } s && s.HeadersWrapper != IntPtr.Zero ? s.HeadersWrapper : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetResponseBodyUsed = GetResponseBodyUsedImpl;
    private static IntPtr GetResponseBodyUsedImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return JSValueMakeBoolean(ctx, ResponseOf(obj)?.BodyUsed ?? false); }

    private static readonly CallAsFunctionCallback CallResponseText = CallResponseTextImpl;
    private static IntPtr CallResponseTextImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ResponseOf(thisObject) is not { } state)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Response."), resolve: false);
        if (state.BodyUsed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The body has already been consumed."), resolve: false);
        state.BodyUsed = true;
        return scope.SettledPromise(scope.MakeString(Encoding.UTF8.GetString(state.Body)), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallResponseJson = CallResponseJsonImpl;
    private static IntPtr CallResponseJsonImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ResponseOf(thisObject) is not { } state)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Response."), resolve: false);
        if (state.BodyUsed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The body has already been consumed."), resolve: false);
        state.BodyUsed = true;
        var text = Encoding.UTF8.GetString(state.Body);
        var jsonObject = scope.GetGlobalProp("JSON");
        var parse = scope.GetProp(jsonObject, "parse");
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        IntPtr parsed;
        IntPtr parseError;
        try
        {
            Marshal.WriteIntPtr(args, scope.MakeString(text));
            parsed = JSObjectCallAsFunction(scope.ctx, parse, jsonObject, 1, args, out parseError);
        }
        finally { Marshal.FreeHGlobal(args); }
        if (parseError != IntPtr.Zero || parsed == IntPtr.Zero)
            return scope.SettledPromise(parseError != IntPtr.Zero ? parseError : scope.MakeNamedError("SyntaxError", "The response body is not valid JSON."), resolve: false);
        return scope.SettledPromise(parsed, resolve: true);
    }

    private static readonly GetPropertyCallback GetRequestUrl = GetRequestUrlImpl;
    private static IntPtr GetRequestUrlImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return RequestOf(obj) is { } s ? WorkerScopeFor(ctx).MakeString(s.Url) : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetRequestMethod = GetRequestMethodImpl;
    private static IntPtr GetRequestMethodImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return RequestOf(obj) is { } s ? WorkerScopeFor(ctx).MakeString(s.Method) : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetRequestHeaders = GetRequestHeadersImpl;
    private static IntPtr GetRequestHeadersImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    { exception = IntPtr.Zero; return RequestOf(obj) is { } s && s.HeadersWrapper != IntPtr.Zero ? s.HeadersWrapper : JSValueMakeUndefined(ctx); }

    private static readonly GetPropertyCallback GetRequestMode = GetRequestModeImpl;
    private static IntPtr GetRequestModeImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    // Constructed requests default to cors; intercepted requests retain
    // the mode supplied by the service-worker dispatch path.
    { exception = IntPtr.Zero; return RequestOf(obj) is { } s ? WorkerScopeFor(ctx).MakeString(s.Mode) : JSValueMakeUndefined(ctx); }

    private static readonly CallAsFunctionCallback CallHeadersGet = CallHeadersGetImpl;
    private static IntPtr CallHeadersGetImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeNull(ctx);
        var name = scope.ToManagedString(ReadArg(arguments, 0));
        if (!WorkerFetchRules.IsHeaderName(name)) { exception = scope.MakeNamedError("TypeError", "The header name is invalid."); return JSValueMakeNull(ctx); }
        var match = state.Entries.Where(e => e.Key == name.ToLowerInvariant()).Select(e => e.Value).ToArray();
        return match.Length == 0 ? JSValueMakeNull(ctx) : scope.MakeString(string.Join(", ", match));
    }

    private static readonly CallAsFunctionCallback CallHeadersHas = CallHeadersHasImpl;
    private static IntPtr CallHeadersHasImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = scope.ToManagedString(ReadArg(arguments, 0));
        if (!WorkerFetchRules.IsHeaderName(name)) { exception = scope.MakeNamedError("TypeError", "The header name is invalid."); return JSValueMakeBoolean(ctx, false); }
        return JSValueMakeBoolean(ctx, state.Entries.Any(e => e.Key == name.ToLowerInvariant()));
    }

    private static readonly CallAsFunctionCallback CallHeadersSet = CallHeadersSetImpl;
    private static IntPtr CallHeadersSetImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state || count < 2) return JSValueMakeUndefined(ctx);
        if (SetHeader(state, scope.ToManagedString(ReadArg(arguments, 0)), scope.ToManagedString(ReadArg(arguments, 1))) is { } error)
        { exception = scope.MakeNamedError("TypeError", error); return JSValueMakeUndefined(ctx); }
        return JSValueMakeUndefined(ctx);
    }

    private static readonly CallAsFunctionCallback CallHeadersAppend = CallHeadersAppendImpl;
    private static IntPtr CallHeadersAppendImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state || count < 2) return JSValueMakeUndefined(ctx);
        if (AppendHeader(state, scope.ToManagedString(ReadArg(arguments, 0)), scope.ToManagedString(ReadArg(arguments, 1))) is { } error)
        { exception = scope.MakeNamedError("TypeError", error); return JSValueMakeUndefined(ctx); }
        return JSValueMakeUndefined(ctx);
    }

    private static readonly CallAsFunctionCallback CallHeadersDelete = CallHeadersDeleteImpl;
    private static IntPtr CallHeadersDeleteImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeUndefined(ctx);
        var name = scope.ToManagedString(ReadArg(arguments, 0));
        if (!WorkerFetchRules.IsHeaderName(name)) { exception = scope.MakeNamedError("TypeError", "The header name is invalid."); return JSValueMakeUndefined(ctx); }
        if (state.Guard == "immutable") { exception = scope.MakeNamedError("TypeError", "This Headers list is immutable."); return JSValueMakeUndefined(ctx); }
        var lower = name.ToLowerInvariant();
        if (state.Guard == "request" && WorkerFetchRules.IsForbiddenRequestHeader(name, "")) return JSValueMakeUndefined(ctx);
        if (state.Guard == "response" && WorkerFetchRules.IsForbiddenResponseHeaderName(lower)) return JSValueMakeUndefined(ctx);
        state.Entries.RemoveAll(h => h.Key == lower);
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Headers iteration rides the realm's own Array
    /// iterator: the methods build a sorted-and-combined snapshot
    /// array and return its values() iterator, so for..of, spread,
    /// .next() and the prototype chain are the engine's own.</summary>
    private static IntPtr HeadersIteratorOf(WorkerScope scope, IntPtr ctx, ScopeHeadersState state, Func<KeyValuePair<string, string>, IntPtr> project)
    {
        var array = scope.MakeValueArray([.. WorkerFetchRules.SortAndCombine(state.Entries).Select(project)]);
        var values = scope.GetProp(array, "values");
        if (values == IntPtr.Zero || !JSObjectIsFunction(ctx, values)) return JSValueMakeUndefined(ctx);
        return JSObjectCallAsFunction(ctx, values, array, 0, IntPtr.Zero, out _);
    }

    private static readonly CallAsFunctionCallback CallHeadersKeys = CallHeadersKeysImpl;
    private static IntPtr CallHeadersKeysImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        return HeadersOf(thisObject) is not { } state ? JSValueMakeUndefined(ctx) : HeadersIteratorOf(scope, ctx, state, e => scope.MakeString(e.Key));
    }

    private static readonly CallAsFunctionCallback CallHeadersValues = CallHeadersValuesImpl;
    private static IntPtr CallHeadersValuesImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        return HeadersOf(thisObject) is not { } state ? JSValueMakeUndefined(ctx) : HeadersIteratorOf(scope, ctx, state, e => scope.MakeString(e.Value));
    }

    private static readonly CallAsFunctionCallback CallHeadersEntries = CallHeadersEntriesImpl;
    private static IntPtr CallHeadersEntriesImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state) return JSValueMakeUndefined(ctx);
        return HeadersIteratorOf(scope, ctx, state, e =>
        {
            var pair = new IntPtr[2];
            pair[0] = scope.MakeString(e.Key);
            pair[1] = scope.MakeString(e.Value);
            return scope.MakeValueArray(pair);
        });
    }

    private static readonly CallAsFunctionCallback CallHeadersForEach = CallHeadersForEachImpl;
    private static IntPtr CallHeadersForEachImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state || count < 1 || !JSObjectIsFunction(ctx, ReadArg(arguments, 0))) return JSValueMakeUndefined(ctx);
        var callback = ReadArg(arguments, 0);
        var thisArg = count >= 2 ? ReadArg(arguments, 1) : JSValueMakeUndefined(ctx);
        foreach (var entry in WorkerFetchRules.SortAndCombine(state.Entries))
        {
            var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
            try
            {
                Marshal.Copy([scope.MakeString(entry.Value), scope.MakeString(entry.Key), thisObject], 0, args, 3);
                JSObjectCallAsFunction(ctx, callback, thisArg, 3, args, out var callException);
                if (callException != IntPtr.Zero) { exception = callException; break; }
            }
            finally { Marshal.FreeHGlobal(args); }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static readonly CallAsFunctionCallback CallHeadersGetSetCookie = CallHeadersGetSetCookieImpl;
    private static IntPtr CallHeadersGetSetCookieImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (HeadersOf(thisObject) is not { } state) return scope.MakeValueArray([]);
        return scope.MakeStringArray([.. state.Entries.Where(h => h.Key == "set-cookie").Select(h => h.Value)]);
    }

    private static IntPtr ReadArg(IntPtr arguments, int index) => Marshal.ReadIntPtr(arguments, index * IntPtr.Size);

    private string[]? ObjectKeys(IntPtr obj)
    {
        var names = new List<string>();
        var objectCtor = GetGlobalProp("Object");
        var keysFn = GetProp(objectCtor, "keys");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, obj);
            var result = JSObjectCallAsFunction(ctx, keysFn, objectCtor, 1, buffer, out var ex);
            if (ex != IntPtr.Zero || result == IntPtr.Zero) return null;
            var length = (int)JSValueToNumber(ctx, GetProp(result, "length"), out _);
            for (uint i = 0; i < length; i++)
                names.Add(ToManagedString(JSObjectGetPropertyAtIndex(ctx, result, i, out _)));
        }
        finally { Marshal.FreeHGlobal(buffer); }
        return [.. names];
    }

    /// <summary>Tags a constructor's prototype with Symbol.iterator
    /// (the P/Invoke surface has no symbol keys, so the tag is applied
    /// from script, as the fetch-api reference does): Headers iterates
    /// its entries; each iterator returns itself.</summary>
    private void TagIterable(IntPtr ctor, string method)
    {
        var tag = EvaluateFunction("((function(){ return function(o, m){ o[Symbol.iterator] = function(){ return this[m](); }; }; })())");
        if (tag == IntPtr.Zero) return;
        var proto = GetProp(ctor, "prototype");
        if (proto == IntPtr.Zero) return;
        var args = Marshal.AllocHGlobal(IntPtr.Size * 2);
        try
        {
            Marshal.WriteIntPtr(args, 0, proto);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(method));
            JSObjectCallAsFunction(ctx, tag, JSContextGetGlobalObject(ctx), 2, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void DefineAccessor(string name, string kind)
    {
        var descriptor = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("onHandlerGet", kind));
        SetProp(descriptor, "set", MakeHostFunction("onHandlerSet", kind));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(ctx, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(ctx, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetProp(objectCtor, "defineProperty");
        var global = JSContextGetGlobalObject(ctx);
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, global);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(name));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(ctx, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void ReleaseRealm(JavaScriptCoreEngine created)
    {
        MessagePortHost.UnregisterRealm(this);
        foreach (var wrapper in portWrappers.Values) { try { JSValueUnprotect(ctx, wrapper); } catch { } }
        portWrappers.Clear();
        foreach (var list in listeners.Values) foreach (var entry in list) JSValueUnprotect(ctx, entry.Function);
        listeners.Clear();
        if (onmessage != IntPtr.Zero) JSValueUnprotect(ctx, onmessage);
        if (onmessageerror != IntPtr.Zero) JSValueUnprotect(ctx, onmessageerror);
        if (onerror != IntPtr.Zero) JSValueUnprotect(ctx, onerror);
        if (onfetch != IntPtr.Zero) JSValueUnprotect(ctx, onfetch);
        if (oninstall != IntPtr.Zero) JSValueUnprotect(ctx, oninstall);
        if (onactivate != IntPtr.Zero) JSValueUnprotect(ctx, onactivate);
        onmessage = onmessageerror = onerror = onfetch = oninstall = onactivate = IntPtr.Zero;
        foreach (var call in fetchCalls)
        {
            if (call.Resolve != IntPtr.Zero) JSValueUnprotect(ctx, call.Resolve);
            if (call.Reject != IntPtr.Zero) JSValueUnprotect(ctx, call.Reject);
        }
        fetchCalls.Clear();
        foreach (var obj in hostObjects) JSValueUnprotect(ctx, obj);
        hostObjects.Clear();
        hostFunctionObjects.Clear();
        foreach (var state in timerCallbacks.Keys.ToArray()) ReleaseTimerCallback(state);
        if (hostFunctionClass != IntPtr.Zero) JSClassRelease(hostFunctionClass);
        hostFunctionClass = IntPtr.Zero;
        foreach (var ptr in allocations) Marshal.FreeHGlobal(ptr);
        allocations.Clear();
        // Both realms own fetch value types now (the dedicated global
        // shares the machinery); the cache classes stay service-worker-only.
        lock (constructorGate) foreach (var ctor in constructorObjects) constructorScopes.Remove(ctor);
        constructorObjects.Clear();
        lock (scopeGate) scopeContexts.Remove(ctx);
        if (responseClass != IntPtr.Zero) JSClassRelease(responseClass);
        if (requestClass != IntPtr.Zero) JSClassRelease(requestClass);
        if (headersClass != IntPtr.Zero) JSClassRelease(headersClass);
        if (cacheClass != IntPtr.Zero) JSClassRelease(cacheClass);
        if (cacheStorageClass != IntPtr.Zero) JSClassRelease(cacheStorageClass);
        responseClass = requestClass = headersClass = IntPtr.Zero;
        cacheClass = cacheStorageClass = IntPtr.Zero;
        cachesObject = IntPtr.Zero;
        foreach (var add in cacheAdds)
        {
            if (add.Call is { } call)
            {
                if (call.Resolve != IntPtr.Zero) JSValueUnprotect(ctx, call.Resolve);
                if (call.Reject != IntPtr.Zero) JSValueUnprotect(ctx, call.Reject);
            }
        }
        cacheAdds.Clear();
        _ = created;
    }

    private readonly List<IntPtr> hostObjects = [];
    private readonly List<IntPtr> constructorObjects = [];

    private void SetGlobal(string name, IntPtr value)
    {
        var global = JSContextGetGlobalObject(ctx);
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(ctx, global, jsName, value, 0, out _);
        JSStringRelease(jsName);
    }

    private void SetProp(IntPtr obj, string name, IntPtr value)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(ctx, obj, jsName, value, 0, out _);
        JSStringRelease(jsName);
    }

    private IntPtr GetGlobalProp(string name)
    {
        var global = JSContextGetGlobalObject(ctx);
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, global, jsName, out _);
        JSStringRelease(jsName);
        return value;
    }

    private IntPtr GetProp(IntPtr obj, string name)
    {
        var jsName = JSStringCreateWithUTF8CString(name);
        var value = JSObjectGetProperty(ctx, obj, jsName, out _);
        JSStringRelease(jsName);
        return value;
    }

    private IntPtr MakeHostFunction(string name, object? state = null)
    {
        var handle = GCHandle.Alloc(new HostFunction(this, name) { State = state });
        var obj = JSObjectMake(ctx, hostFunctionClass, GCHandle.ToIntPtr(handle));
        if (functionPrototype != IntPtr.Zero) JSObjectSetPrototype(ctx, obj, functionPrototype);
        JSValueProtect(ctx, obj);
        hostFunctionObjects.Add(obj);
        return obj;
    }

    private IntPtr CreateHostFunctionClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("NctWorkerHostFunction"),
            callAsFunction = Marshal.GetFunctionPointerForDelegate(callHostFunction),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
    }

    private static IntPtr AllocUtf8(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return ptr;
    }

    // ---- host functions --------------------------------------------------------

    private static readonly CallAsFunctionCallback callHostFunction = CallHostFunction;
    private static readonly FinalizeCallback finalizeCallback = OnFinalize;

    private static void OnFinalize(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return;
        var handle = GCHandle.FromIntPtr(priv);
        if (handle.IsAllocated) handle.Free();
    }

    private static IntPtr CallHostFunction(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(function);
        if (priv == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var host = (HostFunction)GCHandle.FromIntPtr(priv).Target!;
        var scope = host.Scope;
        if (scope.disposed || scope.closed) return JSValueMakeUndefined(ctx);
        var args = new IntPtr[count];
        for (nuint i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, (int)i * IntPtr.Size);
        var result = host.Name switch
        {
            "setTimeout" => scope.StartTimer(args, interval: false, out exception),
            "setInterval" => scope.StartTimer(args, interval: true, out exception),
            "clearTimeout" or "clearInterval" => scope.StopTimer(args),
            "queueMicrotask" => scope.EnqueueMicrotask(args, out exception),
            "addEventListener" => scope.AddEventListenerFn(args),
            "removeEventListener" => scope.RemoveEventListenerFn(args),
            "postMessage" => scope.WorkerPostMessage(args, out exception),
            "close" => scope.WorkerClose(),
            "importScripts" => scope.ImportScripts(args, out exception),
            "skipWaiting" => scope.RequestSkipWaiting(),
            "clientsClaim" => scope.ClaimClients(),
            "clientsMatchAll" => scope.MatchAllClients(args),
            "clientsGet" => scope.GetClient(args),
            "fetch" => scope.StartFetch(args),
            "fetchExecutor" => scope.FetchExecutor(host, args),
            "fetchRespondWith" => scope.FetchRespondWith(host, args),
            "fetchFulfill" => scope.FetchFulfill(host, args),
            "fetchReject" => scope.FetchReject(host, args),
            "lifecycleWaitUntil" => scope.LifecycleWaitUntil(host, args),
            "lifecycleFulfill" => scope.LifecycleFulfill(host),
            "lifecycleReject" => scope.LifecycleReject(host, args),
            "performanceNow" => JSValueMakeNumber(ctx, scope.clock.Elapsed.TotalMilliseconds),
            "onHandlerGet" => scope.OnHandlerGet(host.State as string ?? ""),
            "onHandlerSet" => scope.OnHandlerSet(host.State as string ?? "", args),
            "cloneHostValue" => scope.CloneHostValue(args),
            "transportHostEncode" => scope.TransportHostEncode(args),
            "transportHostDecode" => scope.TransportHostDecode(args),
            "portCreatePair" => scope.PortCreatePair(),
            "portTarget" => scope.PortTarget(args),
            "portPost" => scope.PortPost(args),
            "portTransferPrepare" => scope.PortTransferPrepare(args),
            "portAdopt" => scope.PortAdopt(args),
            "portRegister" => scope.PortRegister(args),
            "portStart" => scope.PortStart(args),
            "portClose" => scope.PortClose(args),
            "postTask" => scope.PostTask(args),
            _ => JSValueMakeUndefined(ctx),
        };
        if (scope.pendingHostException != IntPtr.Zero)
        {
            exception = scope.pendingHostException;
            scope.pendingHostException = IntPtr.Zero;
            return JSValueMakeUndefined(ctx);
        }
        return result;
    }

    private IntPtr pendingHostException = IntPtr.Zero;

    private IntPtr AddEventListenerFn(IntPtr[] args)
    {
        if (args.Length >= 2 && JSObjectIsFunction(ctx, args[1]))
        {
            var once = args.Length >= 3 && JSValueIsObject(ctx, args[2]) && JSValueToBoolean(ctx, GetProp(args[2], "once"));
            AddListener(ToManagedString(args[0]), args[1], once);
        }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr RemoveEventListenerFn(IntPtr[] args)
    {
        if (args.Length >= 2) RemoveListener(ToManagedString(args[0]), args[1]);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr OnHandlerGet(string kind)
    {
        var handler = kind switch
        {
            "onmessage" => onmessage,
            "onmessageerror" => onmessageerror,
            "onerror" => onerror,
            "onfetch" => onfetch,
            "oninstall" => oninstall,
            "onactivate" => onactivate,
            _ => IntPtr.Zero,
        };
        return handler == IntPtr.Zero ? JSValueMakeUndefined(ctx) : handler;
    }

    private IntPtr OnHandlerSet(string kind, IntPtr[] args)
    {
        if (kind is not ("onmessage" or "onmessageerror" or "onerror" or "onfetch" or "oninstall" or "onactivate"))
            return JSValueMakeUndefined(ctx);
        var value = args.Length >= 1 && JSObjectIsFunction(ctx, args[0]) ? args[0] : IntPtr.Zero;
        switch (kind)
        {
            case "onmessage": SwapHandler(ref onmessage, value); break;
            case "onmessageerror": SwapHandler(ref onmessageerror, value); break;
            case "onerror": SwapHandler(ref onerror, value); break;
            case "onfetch": SwapHandler(ref onfetch, value); break;
            case "oninstall": SwapHandler(ref oninstall, value); break;
            case "onactivate": SwapHandler(ref onactivate, value); break;
        }
        return JSValueMakeUndefined(ctx);
    }

    private void SwapHandler(ref IntPtr slot, IntPtr value)
    {
        if (slot != IntPtr.Zero) JSValueUnprotect(ctx, slot);
        slot = value;
        if (slot != IntPtr.Zero) JSValueProtect(ctx, slot);
    }

    private IntPtr WorkerPostMessage(IntPtr[] args, out IntPtr exception)
    {
        // Surface 3: the payload serialises through the messaging codec
        // (structured-clone semantics + MessagePort transfer), replacing the
        // JSON subset's role on this path. The host event still carries an
        // opaque string; only producer/consumer semantics change.
        exception = IntPtr.Zero;
        var options = args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1])
            ? args[1]
            : JSValueMakeUndefined(ctx);
        var envelope = TransportEncode(args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx), options, out var serError);
        if (serError != IntPtr.Zero) { exception = serError; return JSValueMakeUndefined(ctx); }
        try { MessageToHost?.Invoke(envelope, pageOrigin); }
        catch { /* host reporting failures stay local */ }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WorkerClose()
    {
        Close();
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Synchronous classic-script import (surface 6, Option B):
    /// per URL in argument order, resolve against the worker script URL,
    /// fetch via the host delegate (blocking this worker thread on the
    /// fetch `Task`), and evaluate on this thread. Earlier scripts'
    /// effects stand; the failing call throws; later URLs never fetch.
    /// A cancelled fetch (Close/Dispose tore the scope down mid-import)
    /// abandons the import without evaluating, like a cleared queue.</summary>
    private IntPtr ImportScripts(IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var fetch = importFetch;
        if (fetch is null)
        {
            exception = MakeNamedError("Error", "importScripts is not supported in this slice: worker scripts must be self-contained.");
            return JSValueMakeUndefined(ctx);
        }
        // An empty call imports nothing (spec §10.3.1: if urls is empty, return).
        if (args.Length == 0) return JSValueMakeUndefined(ctx);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(importCts.Token);
        for (var i = 0; i < args.Length; i++)
        {
            if (closed || disposed) return JSValueMakeUndefined(ctx);
            var text = ToManagedString(args[i]);
            if (!Uri.TryCreate(scriptUrl, UriKind.Absolute, out var baseUri)
                || !Uri.TryCreate(baseUri, text, out var resolved))
            {
                exception = MakeNamedError("SyntaxError", "importScripts URL does not resolve: '" + text + "'.");
                return JSValueMakeUndefined(ctx);
            }
            string source;
            try
            {
                source = fetch(resolved, linked.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                // Terminate during import: the import CTS (or the host's
                // linked page token) fired. Abandon without evaluating.
                return JSValueMakeUndefined(ctx);
            }
            catch (WorkerImportException ex)
            {
                // The decided TypeError mapping (user ruling 2026-12-09):
                // the host preserves the main-load refusal name; the
                // message already carries the importing URL (there is no
                // error-event filename channel for imports).
                exception = MakeNamedError(ex.ErrorName, ex.Message);
                return JSValueMakeUndefined(ctx);
            }
            catch (Exception ex)
            {
                exception = MakeNamedError("Error", "importScripts failed: " + ex.Message);
                return JSValueMakeUndefined(ctx);
            }
            if (closed || disposed) return JSValueMakeUndefined(ctx);
            EvaluateImportedScript(source, resolved.AbsoluteUri, out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Evaluates one fetched import on the worker thread, with
    /// the resolved URL as the source URL. An evaluation failure assigns
    /// the original thrown JS value to the host function's `exception`
    /// out-param — never re-wrapped — so the call throws exactly what
    /// the imported script threw (spec §10.3.1 rethrow).</summary>
    private void EvaluateImportedScript(string source, string sourceUrl, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var sourceRef = JSStringCreateWithUTF8CString(source);
        var urlRef = JSStringCreateWithUTF8CString(sourceUrl);
        try
        {
            JSEvaluateScript(ctx, sourceRef, IntPtr.Zero, urlRef, 1, out var ex);
            if (ex != IntPtr.Zero) exception = ex;
        }
        finally
        {
            JSStringRelease(sourceRef);
            JSStringRelease(urlRef);
        }
    }

    private IntPtr EnqueueMicrotask(IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0]))
        {
            exception = MakeNamedError("TypeError", "queueMicrotask requires a function argument.");
            return JSValueMakeUndefined(ctx);
        }
        var function = args[0];
        JSValueProtect(ctx, function);
        scheduler.Post(() =>
        {
            try { JSObjectCallAsFunction(ctx, function, JSContextGetGlobalObject(ctx), 0, IntPtr.Zero, out var ex); if (ex != IntPtr.Zero) ReportError(ToManagedString(ex)); }
            finally { JSValueUnprotect(ctx, function); }
        });
        Signal();
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr CloneHostValue(IntPtr[] args)
    {
        if (args.Length == 0 || !JSValueIsObject(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var priv = JSObjectGetPrivate(args[0]);
        if (priv == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        object? target;
        try { target = GCHandle.FromIntPtr(priv).Target; }
        catch (Exception) { return JSValueMakeUndefined(ctx); }
        if (target is ICloneReject) return MakeNamedError("DataCloneError", "The value cannot be cloned in this slice.");
        return JSValueMakeUndefined(ctx);
    }

    private interface ICloneReject;

    // ---- structured-clone messaging transport (surface 3) -------------------
    //
    // Same envelope codec as the page realm (StructuredCloneCodec): the
    // worker serialises worker-to-page payloads and deserialises
    // page-to-worker (and port) payloads with it. Host leaves differ: this
    // realm has no Blob/File surface, so Blob/File nodes are a
    // DataCloneError here (surfaced as messageerror at delivery), and any
    // other private-data host object is likewise uncloneable.

    private void InstallMessageTransport()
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
        SetGlobal("__nctPostTask", MakeHostFunction("postTask"));
        EvaluateFunction(StructuredCloneCodec.CodecSource);
        EvaluateFunction(StructuredCloneCodec.PortsSource);
        MessagePortHost.RegisterRealm(this,
            task =>
            {
                if (closed || disposed) return;
                inbox.Enqueue(() =>
                {
                    try { if (!closed && !disposed) task(); }
                    catch { /* a dead worker never receives the message */ }
                });
                Signal();
            },
            (endpointId, envelope) => DeliverPortMessage(endpointId, envelope));
    }

    private IntPtr TransportHostEncode(IntPtr[] args)
    {
        if (args.Length == 0 || !JSValueIsObject(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var priv = JSObjectGetPrivate(args[0]);
        if (priv == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        return MakeNamedError("DataCloneError", "The value cannot be cloned in this slice.");
    }

    private IntPtr TransportHostDecode(IntPtr[] args)
    {
        // No Blob/File surface exists in this realm: a Blob/File node can
        // only arrive here from the page, and rebuilding it would invent a
        // worker-side Blob API this surface does not commission.
        return MakeNamedError("DataCloneError", "Blobs cannot be received in a worker in this slice.");
    }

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
            var global = JSContextGetGlobalObject(ctx);
            var result = JSObjectCallAsFunction(ctx, encode, global, 2, buffer, out var ex);
            if (ex != IntPtr.Zero) { exception = ex; return null; }
            return ToManagedString(result);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private bool TransportDecode(string envelope, out IntPtr value, out IntPtr ports)
    {
        value = IntPtr.Zero;
        ports = IntPtr.Zero;
        var decode = GetGlobalProp("__nctDecode");
        if (decode == IntPtr.Zero) return false;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, 0, MakeString(envelope));
            var global = JSContextGetGlobalObject(ctx);
            var result = JSObjectCallAsFunction(ctx, decode, global, 1, buffer, out var ex);
            if (ex != IntPtr.Zero || result == IntPtr.Zero) return false;
            value = GetProp(result, "v");
            ports = GetProp(result, "p");
            return value != IntPtr.Zero && ports != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void DeliverPortMessage(string endpointId, string envelope)
    {
        if (closed || disposed || !portWrappers.TryGetValue(endpointId, out var wrapper) || wrapper == IntPtr.Zero) return;
        if (TransportDecode(envelope, out var value, out var ports))
        {
            var evt = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
            SetProp(evt, "type", MakeString("message"));
            SetProp(evt, "data", value);
            SetProp(evt, "origin", MakeString(""));
            SetProp(evt, "source", JSValueMakeNull(ctx));
            SetProp(evt, "ports", ports);
            DispatchToPort(wrapper, evt);
        }
        else
        {
            var evt = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
            SetProp(evt, "type", MakeString("messageerror"));
            SetProp(evt, "data", JSValueMakeUndefined(ctx));
            SetProp(evt, "origin", MakeString(""));
            SetProp(evt, "source", JSValueMakeNull(ctx));
            SetProp(evt, "ports", JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _));
            DispatchToPort(wrapper, evt);
        }
    }

    private void DispatchToPort(IntPtr wrapper, IntPtr evt)
    {
        if (closed || disposed) return;
        var dispatch = GetProp(wrapper, "_dispatch");
        if (dispatch == IntPtr.Zero || !JSObjectIsFunction(ctx, dispatch)) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, evt);
            JSObjectCallAsFunction(ctx, dispatch, wrapper, 1, buffer, out var ex);
            if (ex != IntPtr.Zero) Errors.Add("port dispatch: " + ToManagedString(ex));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private IntPtr PostTask(IntPtr[] args)
    {
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeUndefined(ctx);
        var function = args[0];
        JSValueProtect(ctx, function);
        inbox.Enqueue(() =>
        {
            try
            {
                if (closed || disposed) return;
                JSObjectCallAsFunction(ctx, function, JSContextGetGlobalObject(ctx), 0, IntPtr.Zero, out var ex);
                if (ex != IntPtr.Zero) Errors.Add("host task: " + ToManagedString(ex));
            }
            finally { JSValueUnprotect(ctx, function); }
        });
        Signal();
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr PortCreatePair()
    {
        var (a, b) = MessagePortHost.CreatePair(this);
        return MakeValueArray([MakeString(a), MakeString(b)]);
    }

    private IntPtr PortTarget(IntPtr[] args)
    {
        if (args.Length == 0) return JSValueMakeNull(ctx);
        return MessagePortHost.TargetOf(ToManagedString(args[0])) is { } target ? MakeString(target) : JSValueMakeNull(ctx);
    }

    private IntPtr PortPost(IntPtr[] args)
    {
        if (args.Length >= 2)
            MessagePortHost.Post(ToManagedString(args[0]), ToManagedString(args[1]));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr PortTransferPrepare(IntPtr[] args)
    {
        var srcIds = new List<string>();
        if (args.Length >= 1 && JSValueIsObject(ctx, args[0]))
        {
            var lengthProp = GetProp(args[0], "length");
            var length = lengthProp == IntPtr.Zero ? 0 : (int)JSValueToNumber(ctx, lengthProp, out _);
            for (var i = 0; i < length; i++)
            {
                var item = JSObjectGetPropertyAtIndex(ctx, args[0], (uint)i, out _);
                if (item != IntPtr.Zero) srcIds.Add(ToManagedString(item));
            }
        }
        if (MessagePortHost.PrepareTransfer(srcIds) is null)
            return MakeNamedError("DataCloneError", "A detached port cannot be transferred.");
        return MakeValueArray(srcIds.Select(MakeString).ToArray());
    }

    private IntPtr PortAdopt(IntPtr[] args)
    {
        if (args.Length < 2) return MakeNamedError("DataCloneError", "The port cannot be adopted here.");
        var srcId = ToManagedString(args[0]);
        var wrapper = args[1];
        if (MessagePortHost.Adopt(srcId, this) is not { } freshId)
            return MakeNamedError("DataCloneError", "The port was never transferred here.");
        JSValueProtect(ctx, wrapper);
        portWrappers[freshId] = wrapper;
        return MakeString(freshId);
    }

    private IntPtr PortRegister(IntPtr[] args)
    {
        if (args.Length < 2) return MakeNamedError("DataCloneError", "The port cannot be registered here.");
        var id = ToManagedString(args[0]);
        var wrapper = args[1];
        if (!MessagePortHost.Contains(id))
            return MakeNamedError("DataCloneError", "The port cannot be registered here.");
        JSValueProtect(ctx, wrapper);
        portWrappers[id] = wrapper;
        return wrapper;
    }

    private IntPtr PortStart(IntPtr[] args)
    {
        if (args.Length >= 1) MessagePortHost.Start(ToManagedString(args[0]));
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr PortClose(IntPtr[] args)
    {
        if (args.Length >= 1)
        {
            var id = ToManagedString(args[0]);
            MessagePortHost.Close(id);
            if (portWrappers.TryGetValue(id, out var wrapper) && wrapper != IntPtr.Zero)
                JSValueUnprotect(ctx, wrapper);
            portWrappers.Remove(id);
        }
        return JSValueMakeUndefined(ctx);
    }

    // ---- timers -----------------------------------------------------------------

    private readonly Dictionary<int, IntPtr> timerCallbacks = new();
    private readonly Dictionary<int, IntPtr[]> timerExtraArgs = new();

    private IntPtr StartTimer(IntPtr[] args, bool interval, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeNumber(ctx, 0);
        var function = args[0];
        var ms = TimerDelayMs(args);
        var extra = new IntPtr[Math.Max(0, args.Length - 2)];
        for (var i = 0; i < extra.Length; i++) { extra[i] = args[i + 2]; JSValueProtect(ctx, extra[i]); }
        JSValueProtect(ctx, function);
        var id = 0;
        var action = () =>
        {
            try
            {
                var argv = timerExtraArgs.TryGetValue(id, out var captured) ? captured : [];
                var buffer = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(1, argv.Length));
                try
                {
                    for (var i = 0; i < argv.Length; i++) Marshal.WriteIntPtr(buffer, i * IntPtr.Size, argv[i]);
                    JSObjectCallAsFunction(ctx, function, JSContextGetGlobalObject(ctx), (nuint)argv.Length, argv.Length == 0 ? IntPtr.Zero : buffer, out var ex);
                    if (ex != IntPtr.Zero) { var text = ToManagedString(ex); Errors.Add($"timer {id}: {text}"); ReportError(text); }
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally
            {
                if (!interval) ReleaseTimerCallback(id);
            }
        };
        var created = engine;
        if (created is null) { ReleaseTimerCallback(id); return JSValueMakeNumber(ctx, 0); }
        lock (created.SyncRoot)
        {
            if (closed || disposed) { ReleaseTimerCallback(id); return JSValueMakeNumber(ctx, 0); }
            id = scheduler.Schedule(action, TimeSpan.FromMilliseconds(ms), interval ? TimeSpan.FromMilliseconds(ms) : null);
            timerCallbacks[id] = function;
            timerExtraArgs[id] = extra;
        }
        Signal();
        return JSValueMakeNumber(ctx, id);
    }

    private IntPtr StopTimer(IntPtr[] args)
    {
        if (args.Length >= 1)
        {
            var id = (int)JSValueToNumber(ctx, args[0], out _);
            var created = engine;
            if (created is not null)
            {
                lock (created.SyncRoot)
                {
                    scheduler.Cancel(id);
                    ReleaseTimerCallback(id);
                }
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private void ReleaseTimerCallback(int id)
    {
        if (timerCallbacks.Remove(id, out var function)) JSValueUnprotect(ctx, function);
        if (timerExtraArgs.Remove(id, out var extra)) foreach (var value in extra) JSValueUnprotect(ctx, value);
    }

    private int TimerDelayMs(IntPtr[] args)
    {
        if (args.Length < 2 || JSValueIsUndefined(ctx, args[1])) return 0;
        return ToInt32(JSValueToNumber(ctx, args[1], out _));
    }

    private static int ToInt32(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value == 0) return 0;
        var truncated = Math.Truncate(value) % 4294967296.0;
        if (truncated < 0) truncated += 4294967296.0;
        if (truncated >= 2147483648.0) truncated -= 4294967296.0;
        return (int)truncated;
    }

    private string ToManagedString(IntPtr value)
    {
        var copy = JSValueToStringCopy(ctx, value, out _);
        if (copy == IntPtr.Zero) return "";
        try { return Utf8FromJsString(copy); }
        finally { JSStringRelease(copy); }
    }

    private static string Utf8FromJsString(IntPtr jsString)
    {
        var size = JSStringGetMaximumUTF8CStringSize(jsString);
        if (size == 0) return "";
        var buffer = new byte[size];
        var length = JSStringGetUTF8CString(jsString, buffer, (nuint)buffer.Length);
        return length == 0 ? "" : Encoding.UTF8.GetString(buffer, 0, (int)length - 1);
    }

    private IntPtr MakeString(string value)
    {
        var jsString = JSStringCreateWithUTF8CString(value);
        var result = JSValueMakeString(ctx, jsString);
        JSStringRelease(jsString);
        return result;
    }

    private IntPtr MakeNamedError(string name, string message)
    {
        var source = JSStringCreateWithUTF8CString("new Error('" + message.Replace("'", "") + "')");
        try
        {
            var error = JSEvaluateScript(ctx, source, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero || error == IntPtr.Zero) return MakeString(name + ": " + message);
            SetProp(error, "name", MakeString(name));
            return error;
        }
        finally { JSStringRelease(source); }
    }

    private IntPtr EvaluateFunction(string sourceText)
    {
        var source = JSStringCreateWithUTF8CString(sourceText);
        try
        {
            var result = JSEvaluateScript(ctx, source, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            return ex != IntPtr.Zero || result == IntPtr.Zero ? IntPtr.Zero : result;
        }
        finally { JSStringRelease(source); }
    }

    // ---- scope fetch ------------------------------------------------------------

    private readonly List<ScopeFetchCall> fetchCalls = [];

    private IntPtr StartFetch(IntPtr[] args)
    {
        if (network is null) return RejectedFetchPromise("fetch is unavailable: the realm has no network bridge.");
        string url;
        string method = "GET";
        string mode = "cors";
        List<KeyValuePair<string, string>> headers = [];
        byte[]? body = null;
        string? contentType = null;
        if (args.Length == 0) { pendingHostException = MakeNamedError("TypeError", "fetch requires a URL."); return JSValueMakeUndefined(ctx); }
        if (RequestOf(args[0]) is { } source)
        {
            url = source.Url; method = source.Method; mode = source.Mode;
            headers.AddRange(source.Headers.Entries); body = source.Body;
        }
        else url = ToManagedString(args[0]);
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var init = args[1];
            var m = GetProp(init, "method");
            if (!JSValueIsUndefined(ctx, m) && !JSValueIsNull(ctx, m))
            {
                method = WorkerFetchRules.NormalizeFetchMethod(ToManagedString(m));
                if (!WorkerFetchRules.IsHeaderName(method) || WorkerFetchRules.IsForbiddenMethod(method))
                { pendingHostException = MakeNamedError("TypeError", $"Request method '{method}' is forbidden."); return JSValueMakeUndefined(ctx); }
            }
            var h = GetProp(init, "headers");
            if (!JSValueIsUndefined(ctx, h) && !JSValueIsNull(ctx, h))
            {
                var hs = new ScopeHeadersState(this) { Guard = "request" };
                if (FillHeadersInit(hs, h) is { } headersError)
                { pendingHostException = MakeNamedError("TypeError", headersError); return JSValueMakeUndefined(ctx); }
                headers.AddRange(hs.Entries);
            }
            var b = GetProp(init, "body");
            if (!JSValueIsUndefined(ctx, b) && !JSValueIsNull(ctx, b))
            {
                if (!JSValueIsString(ctx, b)) { pendingHostException = MakeNamedError("TypeError", "fetch bodies in this subset are strings."); return JSValueMakeUndefined(ctx); }
                body = Encoding.UTF8.GetBytes(ToManagedString(b));
                contentType = "text/plain;charset=UTF-8";
            }
        }
        if (method is "GET" or "HEAD" && body is not null)
        { pendingHostException = MakeNamedError("TypeError", $"Request method '{method}' cannot carry a body."); return JSValueMakeUndefined(ctx); }
        if (!Uri.TryCreate(scriptUrl, UriKind.Absolute, out var baseUri) || !Uri.TryCreate(baseUri, url, out var resolved))
        { pendingHostException = MakeNamedError("TypeError", "fetch URL does not resolve."); return JSValueMakeUndefined(ctx); }
        if (resolved.UserInfo.Length > 0)
        { pendingHostException = MakeNamedError("TypeError", "Request input URL includes credentials."); return JSValueMakeUndefined(ctx); }
        var call = new ScopeFetchCall(this);
        fetchCalls.Add(call);
        var executor = MakeHostFunction("fetchExecutor", call);
        var promise = NewPromise(executor);
        if (promise == IntPtr.Zero) { fetchCalls.Remove(call); return JSValueMakeUndefined(ctx); }
        network.Fetch(new PageFetchRequest(resolved.AbsoluteUri, method, headers, body, contentType, "same-origin", mode),
            (result, failure) =>
            {
                // The bridge invokes this on the page engine's queue: enqueue
                // lock-free and let the worker thread move it onto the task
                // queue under the worker gate (worker-then-page lock order).
                if (closed || disposed) return;
                inbox.Enqueue(() => CompleteFetch(call, result, failure));
                Signal();
            });
        return promise;
    }

    private IntPtr RejectedFetchPromise(string message)
    {
        var call = new ScopeFetchCall(this);
        fetchCalls.Add(call);
        var executor = MakeHostFunction("fetchExecutor", call);
        var promise = NewPromise(executor);
        if (promise == IntPtr.Zero) { fetchCalls.Remove(call); return JSValueMakeUndefined(ctx); }
        scheduler.Post(() => CompleteFetch(call, null, new PageFetchFailure(message)));
        Signal();
        return promise;
    }

    // ---- Cache Storage (Workers Remainder surface 1) ---------------------------
    //
    // Realm bindings over the registry-owned CacheStore: a caches
    // CacheStorage instance on the service-worker global plus Cache /
    // CacheStorage classes (direct construction throws TypeError). Pure
    // store ops settle synchronously on the worker thread via the same
    // executor-capture machinery as the fetch path; add/addAll fetch
    // through the realm's SkipServiceWorkers bridge and commit gated.

    private sealed class ScopeCacheStorageState(WorkerScope scope)
    {
        public WorkerScope Scope = scope;
        public CacheStore Store = null!;
        public string Origin = "";
    }

    private sealed class ScopeCacheState(WorkerScope scope)
    {
        public WorkerScope Scope = scope;
        public CacheStore Store = null!;
        public CacheStore.CacheHandle Handle = null!;
    }

    private sealed class ScopeCacheAdd(ScopeCacheState cache)
    {
        public ScopeCacheState Cache = cache;
        public ScopeFetchCall? Call;
        public int Remaining;
        public bool Failed;
        public readonly List<(CacheStore.RequestSnapshot Request, CacheStore.ResponseSnapshot Response)> Pairs = [];
    }

    private void InstallCaches()
    {
        cacheClass = CreateClass("NctWorkerCache",
            [],
            [("match", CallCacheMatch, 0), ("matchAll", CallCacheMatchAll, 0),
             ("add", CallCacheAdd, 0), ("addAll", CallCacheAddAll, 0),
             ("put", CallCachePut, 0), ("delete", CallCacheDelete, 0),
             ("keys", CallCacheKeys, 0)]);
        cacheStorageClass = CreateClass("NctWorkerCacheStorage",
            [],
            [("open", CallCacheStorageOpen, 0), ("has", CallCacheStorageHas, 0),
             ("delete", CallCacheStorageDelete, 0), ("keys", CallCacheStorageKeys, 0),
             ("match", CallCacheStorageMatch, 0)]);
        var cacheCtor = JSObjectMakeConstructor(ctx, cacheClass, ConstructCache);
        constructorObjects.Add(cacheCtor);
        lock (constructorGate) constructorScopes[cacheCtor] = this;
        SetGlobal("Cache", cacheCtor);
        var storageCtor = JSObjectMakeConstructor(ctx, cacheStorageClass, ConstructCacheStorage);
        constructorObjects.Add(storageCtor);
        lock (constructorGate) constructorScopes[storageCtor] = this;
        SetGlobal("CacheStorage", storageCtor);
        var state = new ScopeCacheStorageState(this) { Store = cacheStore!, Origin = pageOrigin };
        cachesObject = JSObjectMake(ctx, cacheStorageClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, cachesObject);
        hostObjects.Add(cachesObject);
        SetGlobal("caches", cachesObject);
    }

    private static IntPtr ConstructCache(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ScopeOfConstructor(constructor) is not { } scope || scope.disposed || scope.closed) return JSValueMakeUndefined(ctx);
        exception = scope.MakeNamedError("TypeError", "Illegal constructor.");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr ConstructCacheStorage(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (ScopeOfConstructor(constructor) is not { } scope || scope.disposed || scope.closed) return JSValueMakeUndefined(ctx);
        exception = scope.MakeNamedError("TypeError", "Illegal constructor.");
        return JSValueMakeUndefined(ctx);
    }

    private static ScopeCacheState? ScopeCacheOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as ScopeCacheState;
    }

    private static ScopeCacheStorageState? ScopeCacheStorageOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as ScopeCacheStorageState;
    }

    private static readonly CallAsFunctionCallback CallCacheStorageOpen = CallCacheStorageOpenImpl;
    private static IntPtr CallCacheStorageOpenImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheStorageOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The cache storage is unavailable."), resolve: false);
        if (count < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "CacheStorage.open requires a cache name."), resolve: false);
        var name = scope.ToManagedString(ReadArg(arguments, 0));
        return scope.SettledPromise(scope.WrapCache(state.Store.OpenCache(state.Origin, name)), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheStorageHas = CallCacheStorageHasImpl;
    private static IntPtr CallCacheStorageHasImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheStorageOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The cache storage is unavailable."), resolve: false);
        if (count < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "CacheStorage.has requires a cache name."), resolve: false);
        return scope.SettledPromise(JSValueMakeBoolean(ctx, state.Store.HasCache(state.Origin, scope.ToManagedString(ReadArg(arguments, 0)))), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheStorageDelete = CallCacheStorageDeleteImpl;
    private static IntPtr CallCacheStorageDeleteImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheStorageOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The cache storage is unavailable."), resolve: false);
        if (count < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "CacheStorage.delete requires a cache name."), resolve: false);
        return scope.SettledPromise(JSValueMakeBoolean(ctx, state.Store.DeleteCache(state.Origin, scope.ToManagedString(ReadArg(arguments, 0)))), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheStorageKeys = CallCacheStorageKeysImpl;
    private static IntPtr CallCacheStorageKeysImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheStorageOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The cache storage is unavailable."), resolve: false);
        return scope.SettledPromise(scope.MakeStringArray(state.Store.CacheKeys(state.Origin)), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheStorageMatch = CallCacheStorageMatchImpl;
    private static IntPtr CallCacheStorageMatchImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheStorageOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The cache storage is unavailable."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        if (args.Length < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "CacheStorage.match requires a request."), resolve: false);
        if (!scope.TryCacheRequest(args[0], out var query, out var requestError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", requestError), resolve: false);
        if (!scope.TryReadCacheOptions(args, 1, allowCacheName: true, out var options, out var optionsError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", optionsError), resolve: false);
        var hit = state.Store.MatchAcrossCaches(state.Origin, query, options);
        return scope.SettledPromise(hit is null ? JSValueMakeUndefined(ctx) : scope.NewCacheResponse(hit), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheMatch = CallCacheMatchImpl;
    private static IntPtr CallCacheMatchImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        if (args.Length < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "Cache.match requires a request."), resolve: false);
        if (!scope.TryCacheRequest(args[0], out var query, out var requestError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", requestError), resolve: false);
        if (!scope.TryReadCacheOptions(args, 1, allowCacheName: false, out var options, out var optionsError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", optionsError), resolve: false);
        var hit = state.Store.MatchFirst(state.Handle, query, options);
        return scope.SettledPromise(hit is null ? JSValueMakeUndefined(ctx) : scope.NewCacheResponse(hit), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheMatchAll = CallCacheMatchAllImpl;
    private static IntPtr CallCacheMatchAllImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        CacheStore.RequestSnapshot? query = null;
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            if (!scope.TryCacheRequest(args[0], out var parsed, out var requestError))
                return scope.SettledPromise(scope.MakeNamedError("TypeError", requestError), resolve: false);
            query = parsed;
        }
        if (!scope.TryReadCacheOptions(args, query is null ? 0 : 1, allowCacheName: false, out var options, out var optionsError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", optionsError), resolve: false);
        var hits = state.Store.MatchResponses(state.Handle, query, options);
        var values = new IntPtr[hits.Count];
        for (var i = 0; i < hits.Count; i++) values[i] = scope.NewCacheResponse(hits[i]);
        return scope.SettledPromise(scope.MakeValueArray(values), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheKeys = CallCacheKeysImpl;
    private static IntPtr CallCacheKeysImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        CacheStore.RequestSnapshot? query = null;
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            if (!scope.TryCacheRequest(args[0], out var parsed, out var requestError))
                return scope.SettledPromise(scope.MakeNamedError("TypeError", requestError), resolve: false);
            query = parsed;
        }
        if (!scope.TryReadCacheOptions(args, query is null ? 0 : 1, allowCacheName: false, out var options, out var optionsError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", optionsError), resolve: false);
        var hits = state.Store.MatchRequests(state.Handle, query, options);
        var values = new IntPtr[hits.Count];
        for (var i = 0; i < hits.Count; i++) values[i] = scope.NewCacheRequest(hits[i]);
        return scope.SettledPromise(scope.MakeValueArray(values), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheDelete = CallCacheDeleteImpl;
    private static IntPtr CallCacheDeleteImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        if (args.Length < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "Cache.delete requires a request."), resolve: false);
        if (!scope.TryCacheRequest(args[0], out var query, out var requestError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", requestError), resolve: false);
        if (!scope.TryReadCacheOptions(args, 1, allowCacheName: false, out var options, out var optionsError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", optionsError), resolve: false);
        return scope.SettledPromise(JSValueMakeBoolean(ctx, state.Store.DeleteEntries(state.Handle, query, options)), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCachePut = CallCachePutImpl;
    private static IntPtr CallCachePutImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        if (args.Length < 2)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "Cache.put requires a request and a response."), resolve: false);
        if (!scope.TryCacheRequest(args[0], out var query, out var requestError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", requestError), resolve: false);
        if (!scope.TryCacheResponse(args[1], out var response, out var responseError))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", responseError), resolve: false);
        try
        {
            state.Store.Put(state.Handle, query, response);
        }
        catch (CacheStore.CacheStoreException ex)
        {
            return scope.SettledPromise(scope.MakeNamedError(ex.ErrorName, ex.Message), resolve: false);
        }
        return scope.SettledPromise(JSValueMakeUndefined(ctx), resolve: true);
    }

    private static readonly CallAsFunctionCallback CallCacheAdd = CallCacheAddImpl;
    private static IntPtr CallCacheAddImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        if (args.Length < 1)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "Cache.add requires a request."), resolve: false);
        return scope.StartCacheAdd(state, [args[0]]);
    }

    private static readonly CallAsFunctionCallback CallCacheAddAll = CallCacheAddAllImpl;
    private static IntPtr CallCacheAddAllImpl(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var scope = WorkerScopeFor(ctx);
        if (ScopeCacheOf(thisObject) is not { } state || scope.disposed || scope.closed)
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "The receiver is not a Cache."), resolve: false);
        var args = ReadArgs(arguments, (int)count);
        if (args.Length < 1 || JSValueIsUndefined(ctx, args[0]) || JSValueIsNull(ctx, args[0]))
            return scope.SettledPromise(scope.MakeNamedError("TypeError", "Cache.addAll requires a request list."), resolve: false);
        return scope.StartCacheAdd(state, scope.ReadCacheSequence(args[0]));
    }

    // Validates every input before any fetch runs: one bad URL rejects the
    // whole add with nothing stored (atomicity starts here; the gated
    // commit finishes it). Each leg rides the realm's SkipServiceWorkers
    // bridge exactly like the worker fetch, and the gated commit lands on
    // the worker thread via inbox + Signal, in worker-then-page order.
    private IntPtr StartCacheAdd(ScopeCacheState cache, List<IntPtr> inputs)
    {
        if (network is null)
            return SettledPromise(MakeNamedError("TypeError", "Cache fetch is unavailable: the realm has no network bridge."), resolve: false);
        if (inputs.Count == 0)
            return SettledPromise(JSValueMakeUndefined(ctx), resolve: true);
        var requests = new List<CacheStore.RequestSnapshot>(inputs.Count);
        foreach (var input in inputs)
        {
            if (!TryCacheRequest(input, out var snapshot, out var error))
                return SettledPromise(MakeNamedError("TypeError", error), resolve: false);
            if (snapshot.Method != "GET")
                return SettledPromise(MakeNamedError("TypeError", "Cache requests must use GET."), resolve: false);
            if (!Uri.TryCreate(snapshot.Url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return SettledPromise(MakeNamedError("TypeError", "Cache request URL must be an http(s) URL."), resolve: false);
            requests.Add(snapshot);
        }
        var add = new ScopeCacheAdd(cache) { Remaining = requests.Count };
        for (var i = 0; i < requests.Count; i++) add.Pairs.Add((requests[i], null!));
        var call = new ScopeFetchCall(this);
        cacheAdds.Add(add);
        add.Call = call;
        var promise = NewPromise(MakeHostFunction("fetchExecutor", call));
        if (promise == IntPtr.Zero)
        {
            cacheAdds.Remove(add);
            return SettledPromise(MakeNamedError("TypeError", "Cache.add could not start."), resolve: false);
        }
        for (var i = 0; i < requests.Count; i++)
        {
            var index = i;
            var url = requests[i].Url;
            network.Fetch(new PageFetchRequest(url, "GET", [], null, null, "same-origin", "cors"),
                (result, failure) =>
                {
                    // Same lock-free handoff as the fetch path: the bridge
                    // invokes this on the page engine's queue; the worker
                    // thread moves it onto its task queue (worker-then-page).
                    if (closed || disposed) return;
                    inbox.Enqueue(() => CompleteCacheAddFetch(add, index, result, failure));
                    Signal();
                });
        }
        return promise;
    }

    private void CompleteCacheAddFetch(ScopeCacheAdd add, int index, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (add.Failed || closed || disposed || add.Call is not { } call || call.Settled) return;
        if (result is null)
        {
            FailCacheAdd(add, "Cache fetch failed: " + (failure?.Message ?? "network error"));
            return;
        }
        // Transport supremacy: only ok-status, non-206, Vary:-free
        // responses enter the commit. (206 is non-ok, so the ok-status
        // gate covers it; the explicit read keeps the intent visible.)
        if (result.Status is < 200 or > 299 || result.Status == 206)
        {
            FailCacheAdd(add, "Cache add refused an uncacheable response (status " + result.Status + ").");
            return;
        }
        if (HasVaryStar(result.Headers))
        {
            FailCacheAdd(add, "Cache add refused a response varying on all headers ('Vary: *').");
            return;
        }
        var headers = new List<KeyValuePair<string, string>>();
        if (result.Headers is { } resultHeaders)
            foreach (var header in resultHeaders)
                headers.Add(new KeyValuePair<string, string>(header.Key.ToLowerInvariant(), header.Value));
        add.Pairs[index] = (add.Pairs[index].Request, new CacheStore.ResponseSnapshot(
            result.Status, result.StatusText, headers, result.Bytes, result.FinalUrl));
        if (--add.Remaining > 0) return;
        try
        {
            add.Cache.Store.CommitAdd(add.Cache.Handle, add.Pairs);
        }
        catch (CacheStore.CacheStoreException ex)
        {
            FailCacheAdd(add, ex.ErrorName, ex.Message);
            return;
        }
        cacheAdds.Remove(add);
        if (call.Settled || closed || disposed) return;
        call.Settled = true;
        CallWithOneArg(call.Resolve, JSValueMakeUndefined(ctx));
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(ctx, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(ctx, call.Reject);
    }

    private void FailCacheAdd(ScopeCacheAdd add, string message) =>
        FailCacheAdd(add, "TypeError", message);

    private void FailCacheAdd(ScopeCacheAdd add, string errorName, string message)
    {
        // First failure settles immediately; sibling one-shot bridge
        // completions arrive later and are ignored by the Failed guard.
        if (add.Failed) return;
        add.Failed = true;
        cacheAdds.Remove(add);
        if (add.Call is not { } call || call.Settled || closed || disposed) return;
        call.Settled = true;
        CallWithOneArg(call.Reject, MakeNamedError(errorName, message));
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(ctx, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(ctx, call.Reject);
    }

    private static bool HasVaryStar(IReadOnlyList<KeyValuePair<string, string>>? headers)
    {
        if (headers is null) return false;
        foreach (var header in headers)
        {
            if (header.Key != "vary" && !string.Equals(header.Key, "vary", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var field in header.Value.Split(','))
                if (field.Trim().ToLowerInvariant() == "*") return true;
        }
        return false;
    }

    // Reads a cache addAll sequence: a bare string, realm Request, or
    // fetch-event plain object is one item; anything array-like expands by
    // length; anything else is a single item that normalization rejects.
    private List<IntPtr> ReadCacheSequence(IntPtr value)
    {
        if (JSValueIsString(ctx, value) || RequestOf(value) is not null) return [value];
        if (!JSValueIsObject(ctx, value)) return [value];
        if (JSValueIsUndefined(ctx, GetProp(value, "length"))) return [value];
        var length = JSValueToNumber(ctx, GetProp(value, "length"), out _);
        if (double.IsNaN(length) || length <= 0) return [];
        var items = new List<IntPtr>((int)length);
        for (uint i = 0; i < (uint)length; i++)
            items.Add(JSObjectGetPropertyAtIndex(ctx, value, i, out _));
        return items;
    }

    // RequestInfo normalization: realm Request instance, URL string, or the
    // fetch-event plain-object shape ({url, method, headers-as-record} —
    // the interception request shape, a recorded base-stack property).
    // Snapshots carry absolute URLs (relative inputs resolve against the
    // realm's script URL) so the store always compares absolutes.
    private bool TryCacheRequest(IntPtr value, out CacheStore.RequestSnapshot snapshot, out string error)
    {
        snapshot = null!;
        error = "";
        if (RequestOf(value) is { } source)
        {
            if (!TryResolveCacheUrl(source.Url, out var absolute, out error)) return false;
            snapshot = new CacheStore.RequestSnapshot(absolute, source.Method,
                new List<KeyValuePair<string, string>>(source.Headers.Entries));
            return true;
        }
        if (JSValueIsString(ctx, value))
        {
            if (!TryResolveCacheUrl(ToManagedString(value), out var absolute, out error)) return false;
            snapshot = new CacheStore.RequestSnapshot(absolute, "GET", []);
            return true;
        }
        if (JSValueIsObject(ctx, value))
        {
            var urlProp = GetProp(value, "url");
            var raw = urlProp == IntPtr.Zero || JSValueIsUndefined(ctx, urlProp) || JSValueIsNull(ctx, urlProp)
                ? "" : ToManagedString(urlProp);
            if (!TryResolveCacheUrl(raw, out var absolute, out error)) return false;
            var methodProp = GetProp(value, "method");
            var method = methodProp == IntPtr.Zero || JSValueIsUndefined(ctx, methodProp) || JSValueIsNull(ctx, methodProp)
                ? "GET" : ToManagedString(methodProp).ToUpperInvariant();
            if (method.Length == 0) method = "GET";
            var headers = new List<KeyValuePair<string, string>>();
            var headersProp = GetProp(value, "headers");
            if (headersProp != IntPtr.Zero && !JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp))
            {
                if (HeadersOf(headersProp) is { } hs)
                    headers.AddRange(hs.Entries);
                else if (JSValueIsObject(ctx, headersProp) && ObjectKeys(headersProp) is { } keys)
                    foreach (var key in keys)
                        headers.Add(new KeyValuePair<string, string>(key.ToLowerInvariant(), ToManagedString(GetProp(headersProp, key))));
            }
            snapshot = new CacheStore.RequestSnapshot(absolute, method, headers);
            return true;
        }
        error = "The request is not a Request, URL string, or fetch-event request.";
        return false;
    }

    private bool TryResolveCacheUrl(string input, out string absolute, out string error)
    {
        absolute = "";
        error = "";
        if (Uri.TryCreate(scriptUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(baseUri, input, out var resolved)
            && resolved.IsAbsoluteUri)
        {
            absolute = resolved.AbsoluteUri;
            return true;
        }
        error = "Request URL does not resolve.";
        return false;
    }

    // Snapshots the realm Response state directly — never through the
    // Response-from-Response constructor path, which shares Body and drops
    // headers (recorded base-stack property). The store clones on the way
    // in, so the live array is safe to hand over.
    private bool TryCacheResponse(IntPtr value, out CacheStore.ResponseSnapshot snapshot, out string error)
    {
        snapshot = null!;
        error = "";
        if (ResponseOf(value) is not { } source)
        {
            error = "The response is not a Response.";
            return false;
        }
        snapshot = new CacheStore.ResponseSnapshot(source.Status, source.StatusText,
            new List<KeyValuePair<string, string>>(source.Headers.Entries), source.Body, source.Url);
        return true;
    }

    private bool TryReadCacheOptions(IntPtr[] args, int index, bool allowCacheName, out CacheStore.CacheMatchOptions options, out string error)
    {
        options = CacheStore.CacheMatchOptions.None;
        error = "";
        if (args.Length <= index) return true;
        var value = args[index];
        if (JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return true;
        if (!JSValueIsObject(ctx, value))
        {
            error = "Cache options must be an object.";
            return false;
        }
        string? cacheName = null;
        if (allowCacheName)
        {
            var nameProp = GetProp(value, "cacheName");
            if (nameProp != IntPtr.Zero && !JSValueIsUndefined(ctx, nameProp) && !JSValueIsNull(ctx, nameProp))
                cacheName = ToManagedString(nameProp);
        }
        options = new CacheStore.CacheMatchOptions(
            JSValueToBoolean(ctx, GetProp(value, "ignoreSearch")),
            JSValueToBoolean(ctx, GetProp(value, "ignoreMethod")),
            JSValueToBoolean(ctx, GetProp(value, "ignoreVary")),
            cacheName);
        return true;
    }

    private IntPtr WrapCache(CacheStore.CacheHandle handle)
    {
        var state = new ScopeCacheState(this) { Store = cacheStore!, Handle = handle };
        var obj = JSObjectMake(ctx, cacheClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        hostObjects.Add(obj);
        return obj;
    }

    // Mints a fresh Response (+ fresh Headers) from a store snapshot:
    // every match returns copies, never a shared reference. State is
    // built directly — never via the Response-from-Response constructor.
    private IntPtr NewCacheResponse(CacheStore.ResponseSnapshot snap)
    {
        var state = new ScopeResponseState(this)
        {
            Status = snap.Status,
            StatusText = snap.StatusText,
            Body = (byte[])snap.Body.Clone(),
            Url = snap.ResponseUrl,
        };
        state.Headers.Entries.AddRange(snap.Headers);
        state.HeadersWrapper = WrapHeaders(state.Headers);
        var obj = JSObjectMake(ctx, responseClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        hostObjects.Add(obj);
        return obj;
    }

    private IntPtr NewCacheRequest(CacheStore.RequestSnapshot snap)
    {
        var state = new ScopeRequestState(this) { Url = snap.Url, Method = snap.Method };
        state.Headers.Entries.AddRange(snap.Headers);
        state.HeadersWrapper = WrapHeaders(state.Headers);
        var obj = JSObjectMake(ctx, requestClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, obj);
        hostObjects.Add(obj);
        return obj;
    }

    private IntPtr MakeStringArray(IReadOnlyList<string> items)
    {
        var values = new IntPtr[items.Count];
        for (var i = 0; i < items.Count; i++) values[i] = MakeString(items[i]);
        return MakeValueArray(values);
    }

    private IntPtr MakeValueArray(IntPtr[] values)
    {
        if (values.Length == 0) return JSObjectMakeArray(ctx, 0, IntPtr.Zero, out _);
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * values.Length);
        try
        {
            Marshal.Copy(values, 0, buffer, values.Length);
            return JSObjectMakeArray(ctx, (nuint)values.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // Builds an already-settled promise with the same NewPromise plus
    // fetchExecutor machinery the worker fetch path uses: the executor runs
    // synchronously inside the Promise constructor, so resolve and reject
    // are captured before NewPromise returns and are settled here at once.
    // Settling now is still asynchronous to script: reactions run as
    // microtasks. Used by the Response body readers.
    private IntPtr SettledPromise(IntPtr value, bool resolve)
    {
        var call = new ScopeFetchCall(this);
        fetchCalls.Add(call);
        var executor = MakeHostFunction("fetchExecutor", call);
        var promise = NewPromise(executor);
        fetchCalls.Remove(call);
        if (promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        if (call.Resolve != IntPtr.Zero && call.Reject != IntPtr.Zero)
        {
            CallWithOneArg(resolve ? call.Resolve : call.Reject, value);
            JSValueUnprotect(ctx, call.Resolve);
            JSValueUnprotect(ctx, call.Reject);
        }
        return promise;
    }

    private IntPtr NewPromise(IntPtr executor)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, executor);
            var promise = JSObjectCallAsConstructor(ctx, GetGlobalProp("Promise"), 1, buffer, out var ex);
            return ex != IntPtr.Zero || promise == IntPtr.Zero ? IntPtr.Zero : promise;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private IntPtr FetchExecutor(HostFunction host, IntPtr[] args)
    {
        if (host.State is ScopeFetchCall call && args.Length >= 2)
        {
            call.Resolve = args[0];
            call.Reject = args[1];
            JSValueProtect(ctx, call.Resolve);
            JSValueProtect(ctx, call.Reject);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void CompleteFetch(ScopeFetchCall call, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (call.Settled || closed || disposed) return;
        call.Settled = true;
        fetchCalls.Remove(call);
        if (result is null)
            CallWithOneArg(call.Reject, MakeNamedError("TypeError", "fetch failed: " + (failure?.Message ?? "network error")));
        else
        {
            var state = new ScopeResponseState(this)
            {
                Status = result.Status,
                StatusText = result.StatusText,
                Body = result.Bytes,
                Url = result.FinalUrl,
                Type = result.Type,
                Redirected = result.Redirected,
            };
            state.Headers.Guard = "immutable";
            if (result.Headers is { } hs) state.Headers.Entries.AddRange(hs.Select(h => new KeyValuePair<string, string>(h.Key.ToLowerInvariant(), h.Value)));
            state.HeadersWrapper = WrapHeaders(state.Headers);
            var obj = JSObjectMake(ctx, responseClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
            JSValueProtect(ctx, obj);
            hostObjects.Add(obj);
            CallWithOneArg(call.Resolve, obj);
        }
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(ctx, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(ctx, call.Reject);
    }

    private void CallWithOneArg(IntPtr function, IntPtr arg)
    {
        if (function == IntPtr.Zero) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, arg);
            JSObjectCallAsFunction(ctx, function, JSContextGetGlobalObject(ctx), 1, buffer, out var ex);
            if (ex != IntPtr.Zero) ReportError(ToManagedString(ex));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static WorkerResponseSnapshot SnapshotOf(ScopeResponseState state) =>
        new(state.Status, state.StatusText, state.Url, state.Body, state.Headers.Entries.ToArray());

    private IntPtr FetchRespondWith(HostFunction host, IntPtr[] args)
    {
        if (host.State is FetchEventRecord record && args.Length >= 1 && !record.Responded)
        {
            record.Responded = true;
            if (ResponseOf(args[0]) is { } state && ReferenceEquals(state.Scope, this))
            {
                record.Completion.TrySetResult(state);
            }
            else if (JSValueIsObject(ctx, args[0]) && GetProp(args[0], "then") is { } then && JSObjectIsFunction(ctx, then))
            {
                // The promise is protected across the synchronous hookup
                // window; fulfill/reject release it on settle.
                record.Promise = args[0];
                JSValueProtect(ctx, record.Promise);
                var fulfill = MakeHostFunction("fetchFulfill", record);
                var reject = MakeHostFunction("fetchReject", record);
                var callArgs = Marshal.AllocHGlobal(IntPtr.Size * 2);
                try
                {
                    Marshal.WriteIntPtr(callArgs, 0, fulfill);
                    Marshal.WriteIntPtr(callArgs, IntPtr.Size, reject);
                    JSObjectCallAsFunction(ctx, then, args[0], 2, callArgs, out var ex);
                    if (ex != IntPtr.Zero)
                    {
                        record.Failure = ToManagedString(ex);
                        record.Completion.TrySetResult(null);
                        ReleaseFetchPromise(record);
                    }
                }
                finally { Marshal.FreeHGlobal(callArgs); }
            }
            else
            {
                record.Failure = "respondWith requires a Response or a Promise resolving to one.";
                record.Completion.TrySetResult(null);
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private void ReleaseFetchPromise(FetchEventRecord record)
    {
        if (record.Promise != IntPtr.Zero) JSValueUnprotect(ctx, record.Promise);
        record.Promise = IntPtr.Zero;
    }

    private IntPtr FetchFulfill(HostFunction host, IntPtr[] args)
    {
        if (host.State is FetchEventRecord record && args.Length >= 1)
        {
            try
            {
                if (ResponseOf(args[0]) is { } state && ReferenceEquals(state.Scope, this))
                    record.Completion.TrySetResult(state);
                else
                {
                    record.Failure = "The service worker's response promise resolved to a non-Response value.";
                    record.Completion.TrySetResult(null);
                }
            }
            finally { ReleaseFetchPromise(record); }
        }
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr FetchReject(HostFunction host, IntPtr[] args)
    {
        if (host.State is FetchEventRecord record)
        {
            try
            {
                record.Failure = args.Length >= 1 ? ToManagedString(args[0]) : "The service worker's response promise rejected.";
                record.Completion.TrySetResult(null);
            }
            finally { ReleaseFetchPromise(record); }
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Spec skipWaiting: sets the calling version's
    /// skip-waiting flag and tries to activate, then resolves with
    /// undefined (an already-resolved promise: reactions run as
    /// microtasks, the observable shape of "queue a task to resolve").
    /// A call with nothing waiting only sets a flag nobody reads.</summary>
    private IntPtr RequestSkipWaiting()
    {
        try { serviceHooks?.SkipWaiting?.Invoke(); }
        catch { /* a host reporting failure must not break the worker */ }
        return SettledPromise(JSValueMakeUndefined(ctx), resolve: true);
    }

    /// <summary>Spec clients.claim: control already attaches through
    /// the live controller model, so the active worker resolves
    /// undefined; a non-active caller rejects InvalidStateError.</summary>
    private IntPtr ClaimClients()
    {
        var active = true;
        try { if (serviceHooks?.IsActiveVersion is { } isActive) active = isActive(); }
        catch { active = true; }
        return active
            ? SettledPromise(JSValueMakeUndefined(ctx), resolve: true)
            : SettledPromise(MakeNamedError("InvalidStateError", "clients.claim() called from a worker that is not active."), resolve: false);
    }

    /// <summary>Spec Clients.matchAll, over the registry's client
    /// snapshot. Unknown option types reject TypeError (WebIDL enum).</summary>
    private IntPtr MatchAllClients(IntPtr[] args)
    {
        var includeUncontrolled = false;
        var type = "window";
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            if (!JSValueIsObject(ctx, args[0]))
            {
                pendingHostException = MakeNamedError("TypeError", "clients.matchAll options must be an object.");
                return JSValueMakeUndefined(ctx);
            }
            var inc = GetProp(args[0], "includeUncontrolled");
            if (inc != IntPtr.Zero) includeUncontrolled = JSValueToBoolean(ctx, inc);
            var typeValue = GetProp(args[0], "type");
            if (typeValue != IntPtr.Zero && !JSValueIsUndefined(ctx, typeValue) && !JSValueIsNull(ctx, typeValue))
            {
                type = ToManagedString(typeValue);
                if (type is not ("window" or "worker" or "sharedworker" or "all"))
                {
                    pendingHostException = MakeNamedError("TypeError", "clients.matchAll type must be 'window', 'worker', 'sharedworker' or 'all'.");
                    return JSValueMakeUndefined(ctx);
                }
            }
        }
        IReadOnlyList<ServiceWorkerClientInfo> clients = [];
        try { clients = serviceHooks?.MatchAll?.Invoke(includeUncontrolled, type) ?? []; }
        catch { clients = []; }
        var values = new IntPtr[clients.Count];
        for (var i = 0; i < clients.Count; i++) values[i] = NewClientObject(clients[i]);
        return SettledPromise(MakeValueArray(values), resolve: true);
    }

    /// <summary>Spec Clients.get: by id with no control requirement;
    /// unknown ids resolve undefined.</summary>
    private IntPtr GetClient(IntPtr[] args)
    {
        var id = args.Length >= 1 ? ToManagedString(args[0]) : "";
        ServiceWorkerClientInfo? client = null;
        try { client = serviceHooks?.GetClient?.Invoke(id); }
        catch { client = null; }
        return SettledPromise(client is null ? JSValueMakeUndefined(ctx) : NewClientObject(client), resolve: true);
    }

    private IntPtr NewClientObject(ServiceWorkerClientInfo client)
    {
        var obj = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(obj, "url", MakeString(client.Url));
        SetProp(obj, "id", MakeString(client.Id));
        SetProp(obj, "type", MakeString(client.Type));
        if (client.Type == "window")
        {
            SetProp(obj, "frameType", MakeString(client.FrameType));
            SetProp(obj, "visibilityState", MakeString(client.VisibilityState));
            SetProp(obj, "focused", JSValueMakeBoolean(ctx, client.Focused));
        }
        return obj;
    }

    private IntPtr LifecycleWaitUntil(HostFunction host, IntPtr[] args)
    {
        if (host.State is LifecycleGate gate && args.Length >= 1)
        {
            // Spec add-lifetime-promise: the event is active while its
            // dispatch runs or its pending set is unsettled. A call
            // past full settle throws InvalidStateError.
            if (gate.Closed || (gate.DispatchComplete && gate.Pending.Count == 0))
            {
                pendingHostException = MakeNamedError("InvalidStateError", "The event has already finished; waitUntil() accepts no more promises.");
                return JSValueMakeUndefined(ctx);
            }
            var target = args[0];
            if (!(JSValueIsObject(ctx, target) && GetProp(target, "then") is { } then && JSObjectIsFunction(ctx, then)))
            {
                // Promise.resolve semantics: a non-promise value is an
                // already-resolved extension (still extends the event
                // across its settlement microtask).
                target = SettledPromise(args[0], resolve: true);
                if (target == IntPtr.Zero) return JSValueMakeUndefined(ctx);
                then = GetProp(target, "then");
                if (then == IntPtr.Zero || !JSObjectIsFunction(ctx, then)) return JSValueMakeUndefined(ctx);
            }
            var extension = new LifetimePromise(gate, target);
            JSValueProtect(ctx, target);
            gate.Pending.Add(target);
            var fulfill = MakeHostFunction("lifecycleFulfill", extension);
            var reject = MakeHostFunction("lifecycleReject", extension);
            var callArgs = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(callArgs, 0, fulfill);
                Marshal.WriteIntPtr(callArgs, IntPtr.Size, reject);
                JSObjectCallAsFunction(ctx, then, target, 2, callArgs, out var ex);
                if (ex != IntPtr.Zero) PromiseSettled(extension, failed: true);
            }
            finally { Marshal.FreeHGlobal(callArgs); }
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>One extended lifetime promise: settles its gate when it
    /// settles (the worker thread runs every hookup and reaction).</summary>
    private sealed class LifetimePromise(LifecycleGate Gate, IntPtr Promise)
    {
        public LifecycleGate Gate = Gate;
        public IntPtr Promise = Promise;
    }

    private void PromiseSettled(LifetimePromise extension, bool failed)
    {
        var gate = extension.Gate;
        if (extension.Promise != IntPtr.Zero)
        {
            gate.Pending.Remove(extension.Promise);
            JSValueUnprotect(ctx, extension.Promise);
            extension.Promise = IntPtr.Zero;
        }
        if (gate.Closed || gate.Failed) return;
        if (failed)
        {
            gate.Failed = true;
            gate.Completion.TrySetResult(false);
        }
        else if (gate.DispatchComplete && gate.Pending.Count == 0)
        {
            gate.Completion.TrySetResult(true);
        }
    }

    private void CloseGate(LifecycleGate gate)
    {
        gate.Closed = true;
        foreach (var pending in gate.Pending)
            JSValueUnprotect(ctx, pending);
        gate.Pending.Clear();
    }

    private void ReleaseGatePromise(LifecycleGate gate) => CloseGate(gate);

    private IntPtr LifecycleFulfill(HostFunction host)
    {
        if (host.State is LifetimePromise extension) PromiseSettled(extension, failed: false);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr LifecycleReject(HostFunction host, IntPtr[] args)
    {
        if (host.State is LifetimePromise extension) PromiseSettled(extension, failed: true);
        return JSValueMakeUndefined(ctx);
    }

    // ---- service-worker lifecycle and fetch interception --------------------------

    private sealed class FetchEventRecord
    {
        public TaskCompletionSource<ScopeResponseState?> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Responded;
        public string? Failure;
        /// <summary>The respondWith promise while it is pending: protected
        /// across the synchronous dispatch window, released on settle.</summary>
        public IntPtr Promise = IntPtr.Zero;
    }

    /// <summary>One lifecycle step's waitUntil tracking: the extended
    /// promise SET (each protected until it settles) and the step's
    /// completion. The event is active while dispatch runs or the set
    /// is unsettled (spec ExtendableEvent); CloseGate ends it.</summary>
    private sealed class LifecycleGate(WorkerScope scope)
    {
        public WorkerScope Scope = scope;
        public TaskCompletionSource<bool> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<IntPtr> Pending = [];
        public bool DispatchComplete;
        public bool Closed;
        public bool Failed;
    }

    /// <summary>Evaluates the worker's script source, in order with every
    /// other queued worker task. Completes with null on success or the
    /// error text on parse/evaluation failure (also routed to
    /// <see cref="ErrorToHost"/>). Throws on timeout.</summary>
    public Task<string?> EvaluateScriptAsync(string source, TimeSpan budget, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(closed || disposed, this);
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var captured = source;
        inbox.Enqueue(() =>
        {
            try { engine!.Evaluate(captured); tcs.TrySetResult(null); }
            catch (JavaScriptException ex) { ReportError(ex.Message); tcs.TrySetResult(ex.Message); }
            catch (Exception ex)
            {
                var message = "Error: Worker evaluation failed: " + ex.Message;
                ReportError(message);
                tcs.TrySetResult(message);
            }
        });
        Signal();
        return tcs.Task.WaitAsync(budget, cancellationToken);
    }

    /// <summary>Dispatches an install or activate lifecycle event on the
    /// worker thread and awaits its extended promise set (bounded): the
    /// set holds every waitUntil promise added while the event is
    /// active (during dispatch, and afterwards while the set is
    /// unsettled). No waitUntil call settles immediately. Returns
    /// whether the step settled successfully.</summary>
    public async Task<bool> RunLifecycleEventAsync(string type, TimeSpan budget, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(closed || disposed, this);
        var gate = new LifecycleGate(this);
        inbox.Enqueue(() =>
        {
            try
            {
                var evt = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
                SetProp(evt, "type", MakeString(type));
                SetProp(evt, "waitUntil", MakeHostFunction("lifecycleWaitUntil", gate));
                Deliver(type, evt);
                // Dispatch is done: each waitUntil already hooked its
                // own fulfill/reject at call time, so settle at once
                // only when nothing was extended.
                gate.DispatchComplete = true;
                if (!gate.Failed && gate.Pending.Count == 0)
                    gate.Completion.TrySetResult(true);
            }
            catch (Exception) { gate.Completion.TrySetResult(false); }
        });
        Signal();
        using var timeout = new CancellationTokenSource(budget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            return await gate.Completion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            // End the event on the worker thread whatever the outcome
            // (success, rejection, budget timeout, caller cancel): later
            // waitUntil calls throw, and pending settles only release.
            inbox.Enqueue(() => CloseGate(gate));
            Signal();
        }
    }

    /// <summary>Runs the fetch event for an intercepted request on the
    /// worker thread. Bounded: a handler that never responds (or a timeout)
    /// reports Responded=false and the host falls through to the network; a
    /// rejection or non-Response fulfillment reports Responded=true with a
    /// null response and the host fails the page fetch.</summary>
    public async Task<WorkerFetchInterception> InterceptFetchAsync(string url, string method, IReadOnlyList<KeyValuePair<string, string>> headers, CancellationToken cancellationToken = default)
    {
        FetchEventRecord record;
        var created = engine;
        if (created is null) return new WorkerFetchInterception(null, false, null);
        lock (created.SyncRoot)
        {
            if (closed || disposed || !HasListener("fetch")) return new WorkerFetchInterception(null, false, null);
            record = new FetchEventRecord();
            inbox.Enqueue(() => DispatchFetchEvent(record, url, method, headers));
        }
        Signal();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var settled = await record.Completion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            return new WorkerFetchInterception(settled is { } state ? SnapshotOf(state) : null, true, record.Failure);
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested) throw;
            return new WorkerFetchInterception(null, record.Responded, record.Responded ? "The service worker did not respond within the interception budget." : null);
        }
    }

    private void DispatchFetchEvent(FetchEventRecord record, string url, string method, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        if (closed || disposed) return;
        var state = new ScopeRequestState(this) { Url = url, Method = method, Mode = "same-origin" };
        state.Headers.Entries.AddRange(headers.Select(h => new KeyValuePair<string, string>(h.Key.ToLowerInvariant(), h.Value)));
        state.HeadersWrapper = WrapHeaders(state.Headers);
        var request = JSObjectMake(ctx, requestClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(ctx, request);
        hostObjects.Add(request);
        var evt = JSObjectMake(ctx, IntPtr.Zero, IntPtr.Zero);
        SetProp(evt, "type", MakeString("fetch"));
        SetProp(evt, "request", request);
        SetProp(evt, "respondWith", MakeHostFunction("fetchRespondWith", record));
        // Fetch waitUntil extends the event lifetime only; this pilot never
        // awaits it, so capture for shape and release after dispatch.
        var fetchWaitUntil = new LifecycleGate(this);
        SetProp(evt, "waitUntil", MakeHostFunction("lifecycleWaitUntil", fetchWaitUntil));
        Deliver("fetch", evt);
        ReleaseGatePromise(fetchWaitUntil);
    }

    private const string StructuredCloneSource = @"(function structuredClone(value) {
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
    if (Array.isArray(v)) { out = new Array(v.length); seen.set(v, out); copyOwn(v, out); return out; }
    if (t === 'object') {
      var proto = Object.getPrototypeOf(v);
      if (proto === Object.prototype || proto === null) {
        out = (proto === null) ? Object.create(null) : {};
        seen.set(v, out); copyOwn(v, out); return out;
      }
      if (v instanceof Error) {
        var message = ('message' in v) ? v.message : '';
        try { out = new v.constructor(message); }
        catch (ignored) { out = new Error(message); }
        seen.set(v, out); return out;
      }
      out = {}; seen.set(v, out); copyOwn(v, out); return out;
    }
    throw dataCloneError('The value cannot be cloned in this slice.');
  }
  return clone(value);
})";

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
    private delegate IntPtr CallAsFunctionCallback(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FinalizeCallback(IntPtr obj);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSClassCreate(ref JSClassDefinition definition);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSClassRelease(IntPtr jsClass);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMake(IntPtr ctx, IntPtr jsClass, IntPtr data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSObjectSetPrototype(IntPtr ctx, IntPtr obj, IntPtr prototype);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPrivate(IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSContextGetGlobalObject(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSObjectSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, uint attributes, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPropertyAtIndex(IntPtr ctx, IntPtr obj, uint index, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectCallAsFunction(IntPtr ctx, IntPtr obj, IntPtr thisObject, nuint argumentCount, IntPtr arguments, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeArray(IntPtr ctx, nuint argumentCount, IntPtr arguments, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSStringCreateWithUTF8CString([MarshalAs(UnmanagedType.LPUTF8Str)] string str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSStringRelease(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetUTF8CString(IntPtr str, byte[] buffer, nuint size);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern nuint JSStringGetMaximumUTF8CStringSize(IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueToStringCopy(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeString(IntPtr ctx, IntPtr str);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeBoolean(IntPtr ctx, [MarshalAs(UnmanagedType.I1)] bool value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueToBoolean(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNumber(IntPtr ctx, double number);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNull(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeUndefined(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueProtect(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueUnprotect(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsUndefined(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNull(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsObject(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSObjectIsFunction(IntPtr ctx, IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSEvaluateScript(IntPtr ctx, IntPtr script, IntPtr thisObject, IntPtr sourceURL, int startingLineNumber, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectCallAsConstructor(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeConstructor(IntPtr ctx, IntPtr jsClass, CallAsConstructorCallback constructor);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsString(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNumber(IntPtr ctx, IntPtr value);
}

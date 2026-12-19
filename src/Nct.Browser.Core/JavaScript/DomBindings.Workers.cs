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

    // ---- Dedicated workers (workers pilot) -----------------------------------

    private static WorkerInstanceState? WorkerInstanceOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as WorkerInstanceState;
    }

    private void InstallWorkers()
    {
        if (workerBridge is null) return;
        // Worker instances carry no class values: on this JavaScriptCore
        // build, static value callbacks do not fire on objects made
        // by a JSObjectMakeConstructor class (measured: the onmessage
        // setter never ran while postMessage, a static function,
        // worked). The onmessage/onerror/onmessageerror handlers are
        // installed per instance with Object.defineProperty instead —
        // the same accessor mechanism as window.location.
        workerInstanceClass = CreateConstructibleClass("NctWorker", [],
            [("postMessage", callWorkerPostMessage, 0),
             ("terminate", callWorkerTerminate, 0),
             ("addEventListener", callWorkerAddListener, 0),
             ("removeEventListener", callWorkerRemoveListener, 0)],
            ConstructWorker);
        // Evaluated factory (Event/Blob shape): JSObjectMakeConstructor
        // objects report typeof 'object' on this build (section 83).
        // The MakeConstructor object below only donates its .prototype.
        workerCtorObject = JSObjectMakeConstructor(context, workerInstanceClass, ConstructWorker);
        var workerFunc = EvaluateFunction("(function Worker(scriptURL, options = undefined) { if (!new.target) throw new TypeError(\"Constructor Worker requires 'new' operator.\"); var o = __nctMakeWorker(scriptURL, options); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeWorker", MakeHostFunction("makeCtor.Worker", new CtorTarget(workerFunc, ConstructWorker)));
        MigrateCtorToFactory(ref workerCtorObject, workerFunc, "Worker", []);
        InstallServiceWorkers();
        InstallCaches();
    }

    // ---- Cache Storage (Workers Remainder surface 1) ---------------------------

    private static CacheStorageState? CacheStorageOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as CacheStorageState;
    }

    private static CacheState? CacheOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as CacheState;
    }

    private void InstallCaches()
    {
        if (cacheStore is null || cacheOrigin is null) return;
        if (!IsCacheOriginTrustworthy()) return;
        cacheClass = CreateConstructibleClass("NctCache",
            [],
            [("match", callCacheMatch, 0), ("matchAll", callCacheMatchAll, 0),
             ("add", callCacheAdd, 0), ("addAll", callCacheAddAll, 0),
             ("put", callCachePut, 0), ("delete", callCacheDelete, 0),
             ("keys", callCacheKeys, 0)],
            constructCache);
        // Evaluated factories (Event/Blob shape): JSObjectMakeConstructor
        // objects report typeof 'object' on this build (section 83).
        cacheCtorObject = JSObjectMakeConstructor(context, cacheClass, constructCache);
        var cacheFunc = EvaluateFunction("(function Cache() { if (!new.target) throw new TypeError(\"Constructor Cache requires 'new' operator.\"); var o = __nctMakeCache(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeCache", MakeHostFunction("makeCtor.Cache", new CtorTarget(cacheFunc, constructCache)));
        MigrateCtorToFactory(ref cacheCtorObject, cacheFunc, "Cache", []);
        cacheStorageClass = CreateConstructibleClass("NctCacheStorage",
            [],
            [("open", callCacheStorageOpen, 0), ("has", callCacheStorageHas, 0),
             ("delete", callCacheStorageDelete, 0), ("keys", callCacheStorageKeys, 0),
             ("match", callCacheStorageMatch, 0)],
            constructCacheStorage);
        cacheStorageCtorObject = JSObjectMakeConstructor(context, cacheStorageClass, constructCacheStorage);
        var cacheStorageFunc = EvaluateFunction("(function CacheStorage() { if (!new.target) throw new TypeError(\"Constructor CacheStorage requires 'new' operator.\"); var o = __nctMakeCacheStorage(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeCacheStorage", MakeHostFunction("makeCtor.CacheStorage", new CtorTarget(cacheStorageFunc, constructCacheStorage)));
        MigrateCtorToFactory(ref cacheStorageCtorObject, cacheStorageFunc, "CacheStorage", []);
        var state = new CacheStorageState(this) { Store = cacheStore, Origin = cacheOrigin };
        cacheStorageObject = JSObjectMake(context, cacheStorageClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        state.Wrapper = cacheStorageObject;
        JSValueProtect(context, cacheStorageObject);
        fetchObjectWrappers.Add(cacheStorageObject);
        SetGlobal("caches", cacheStorageObject);
    }

    // Secure-context gating at BindDocument time (ruling O1): the window
    // exposes caches only for a trustworthy bound URL, mirroring the
    // registration rule (https or loopback). Bindings are per-document,
    // so a cross-origin navigation rebuilds them and re-evaluates this.
    private bool IsCacheOriginTrustworthy()
    {
        if (navigation?.CurrentUrl is not { } current) return false;
        if (!Uri.TryCreate(current, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback;
    }

    private static IntPtr ConstructCache(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        exception = bindings.MakeNamedError("TypeError", "Illegal constructor.");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr ConstructCacheStorage(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        exception = bindings.MakeNamedError("TypeError", "Illegal constructor.");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallCacheStorageOpen(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheStorageOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The cache storage is unavailable."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "CacheStorage.open requires a cache name."));
        return ResolvePromiseWith(ctx, state.Bindings.WrapCache(state.Store.OpenCache(state.Origin, ToManagedString(ctx, args[0]))));
    }

    private static IntPtr CallCacheStorageHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheStorageOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The cache storage is unavailable."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "CacheStorage.has requires a cache name."));
        return ResolvePromiseWith(ctx, JSValueMakeBoolean(ctx, state.Store.HasCache(state.Origin, ToManagedString(ctx, args[0]))));
    }

    private static IntPtr CallCacheStorageDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheStorageOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The cache storage is unavailable."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "CacheStorage.delete requires a cache name."));
        return ResolvePromiseWith(ctx, JSValueMakeBoolean(ctx, state.Store.DeleteCache(state.Origin, ToManagedString(ctx, args[0]))));
    }

    private static IntPtr CallCacheStorageKeys(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (CacheStorageOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The cache storage is unavailable."));
        return ResolvePromiseWith(ctx, state.Bindings.MakeStringArray(state.Store.CacheKeys(state.Origin)));
    }

    private static IntPtr CallCacheStorageMatch(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheStorageOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The cache storage is unavailable."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "CacheStorage.match requires a request."));
        var bindings = state.Bindings;
        if (!bindings.TryCacheRequest(ctx, args[0], out var query, out var requestError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", requestError));
        if (!bindings.TryReadCacheOptions(ctx, args, 1, allowCacheName: true, out var options, out var optionsError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", optionsError));
        var hit = state.Store.MatchAcrossCaches(state.Origin, query, options);
        return ResolvePromiseWith(ctx, hit is null ? JSValueMakeUndefined(ctx) : bindings.MakeCacheResponse(hit));
    }

    private static IntPtr CallCacheMatch(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "Cache.match requires a request."));
        var bindings = state.Bindings;
        if (!bindings.TryCacheRequest(ctx, args[0], out var query, out var requestError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", requestError));
        if (!bindings.TryReadCacheOptions(ctx, args, 1, allowCacheName: false, out var options, out var optionsError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", optionsError));
        var hit = state.Store.MatchFirst(state.Handle, query, options);
        return ResolvePromiseWith(ctx, hit is null ? JSValueMakeUndefined(ctx) : bindings.MakeCacheResponse(hit));
    }

    private static IntPtr CallCacheMatchAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        var bindings = state.Bindings;
        CacheStore.RequestSnapshot? query = null;
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            if (!bindings.TryCacheRequest(ctx, args[0], out var parsed, out var requestError))
                return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", requestError));
            query = parsed;
        }
        if (!bindings.TryReadCacheOptions(ctx, args, query is null ? 0 : 1, allowCacheName: false, out var options, out var optionsError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", optionsError));
        var hits = state.Store.MatchResponses(state.Handle, query, options);
        var values = new IntPtr[hits.Count];
        for (var i = 0; i < hits.Count; i++) values[i] = bindings.MakeCacheResponse(hits[i]);
        return ResolvePromiseWith(ctx, bindings.MakeValueArray(values));
    }

    private static IntPtr CallCacheKeys(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        var bindings = state.Bindings;
        CacheStore.RequestSnapshot? query = null;
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            if (!bindings.TryCacheRequest(ctx, args[0], out var parsed, out var requestError))
                return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", requestError));
            query = parsed;
        }
        if (!bindings.TryReadCacheOptions(ctx, args, query is null ? 0 : 1, allowCacheName: false, out var options, out var optionsError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", optionsError));
        var hits = state.Store.MatchRequests(state.Handle, query, options);
        var values = new IntPtr[hits.Count];
        for (var i = 0; i < hits.Count; i++) values[i] = bindings.MakeCacheRequest(hits[i]);
        return ResolvePromiseWith(ctx, bindings.MakeValueArray(values));
    }

    private static IntPtr CallCacheDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "Cache.delete requires a request."));
        var bindings = state.Bindings;
        if (!bindings.TryCacheRequest(ctx, args[0], out var query, out var requestError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", requestError));
        if (!bindings.TryReadCacheOptions(ctx, args, 1, allowCacheName: false, out var options, out var optionsError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", optionsError));
        return ResolvePromiseWith(ctx, JSValueMakeBoolean(ctx, state.Store.DeleteEntries(state.Handle, query, options)));
    }

    private static IntPtr CallCachePut(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        if (args.Length < 2)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "Cache.put requires a request and a response."));
        var bindings = state.Bindings;
        if (!bindings.TryCacheRequest(ctx, args[0], out var query, out var requestError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", requestError));
        if (!bindings.TryCacheResponse(ctx, args[1], out var response, out var responseError))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", responseError));
        try
        {
            state.Store.Put(state.Handle, query, response);
        }
        catch (CacheStore.CacheStoreException ex)
        {
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, ex.ErrorName, ex.Message));
        }
        return ResolvePromiseWith(ctx, JSValueMakeUndefined(ctx));
    }

    private static IntPtr CallCacheAdd(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        if (args.Length < 1)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "Cache.add requires a request."));
        return state.Bindings.StartCacheAdd(ctx, state, [args[0]]);
    }

    private static IntPtr CallCacheAddAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var args = ReadArgs(arguments, (int)count);
        if (CacheOf(thisObject) is not { } state || state.Bindings.disposed)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "The receiver is not a Cache."));
        if (args.Length < 1 || JSValueIsUndefined(ctx, args[0]) || JSValueIsNull(ctx, args[0]))
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "TypeError", "Cache.addAll requires a request list."));
        return state.Bindings.StartCacheAdd(ctx, state, state.Bindings.ReadCacheSequence(ctx, args[0]));
    }

    // RequestInfo normalization: realm Request instance, URL string, or the
    // fetch-event plain-object shape (tolerated on the window too, so both
    // realms share one rule). Snapshots carry absolute URLs (relative
    // inputs resolve against the page URL) so the store compares absolutes.
    private bool TryCacheRequest(IntPtr ctx, IntPtr value, out CacheStore.RequestSnapshot snapshot, out string error)
    {
        snapshot = null!;
        error = "";
        if (RequestOf(value) is { } source)
        {
            snapshot = new CacheStore.RequestSnapshot(source.Url, source.Method,
                new List<KeyValuePair<string, string>>(source.Headers.Entries));
            return true;
        }
        if (JSValueIsString(ctx, value))
        {
            if (ResolveRequestUrl(ToManagedString(ctx, value)) is not { } absolute)
            {
                error = "Request URL does not resolve against the page URL.";
                return false;
            }
            snapshot = new CacheStore.RequestSnapshot(absolute, "GET", []);
            return true;
        }
        if (JSValueIsObject(ctx, value))
        {
            var urlProp = GetNamedProp(ctx, value, "url");
            var raw = urlProp == IntPtr.Zero || JSValueIsUndefined(ctx, urlProp) || JSValueIsNull(ctx, urlProp)
                ? "" : ToManagedString(ctx, urlProp);
            if (ResolveRequestUrl(raw) is not { } absolute)
            {
                error = "Request URL does not resolve against the page URL.";
                return false;
            }
            var methodProp = GetNamedProp(ctx, value, "method");
            var method = methodProp == IntPtr.Zero || JSValueIsUndefined(ctx, methodProp) || JSValueIsNull(ctx, methodProp)
                ? "GET" : NormalizeFetchMethod(ToManagedString(ctx, methodProp));
            var headers = new List<KeyValuePair<string, string>>();
            var headersProp = GetNamedProp(ctx, value, "headers");
            if (headersProp != IntPtr.Zero && !JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp))
            {
                if (HeadersOf(headersProp) is { } hs)
                    headers.AddRange(hs.Entries);
                else if (JSValueIsObject(ctx, headersProp))
                {
                    var fresh = new HeadersState("none");
                    if (FillHeaders(ctx, headersProp, fresh) is { } headersError)
                    {
                        error = headersError;
                        return false;
                    }
                    headers.AddRange(fresh.Entries);
                }
            }
            snapshot = new CacheStore.RequestSnapshot(absolute, method, headers);
            return true;
        }
        error = "The request is not a Request, URL string, or fetch-event request.";
        return false;
    }

    // Snapshots the realm Response state directly — never through the
    // Response-from-Response constructor path, which shares Body and drops
    // headers (recorded base-stack property). The store clones on the way
    // in, so the live array is safe to hand over.
    private bool TryCacheResponse(IntPtr ctx, IntPtr value, out CacheStore.ResponseSnapshot snapshot, out string error)
    {
        snapshot = null!;
        error = "";
        if (ResponseOf(value) is not { } source)
        {
            error = "The response is not a Response.";
            return false;
        }
        snapshot = new CacheStore.ResponseSnapshot(source.Status, source.StatusText,
            new List<KeyValuePair<string, string>>(source.Headers.Entries), source.Body.Bytes, source.Url);
        return true;
    }

    private bool TryReadCacheOptions(IntPtr ctx, IntPtr[] args, int index, bool allowCacheName, out CacheStore.CacheMatchOptions options, out string error)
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
            var nameProp = GetNamedProp(ctx, value, "cacheName");
            if (nameProp != IntPtr.Zero && !JSValueIsUndefined(ctx, nameProp) && !JSValueIsNull(ctx, nameProp))
                cacheName = ToManagedString(ctx, nameProp);
        }
        options = new CacheStore.CacheMatchOptions(
            JSValueToBoolean(ctx, GetNamedProp(ctx, value, "ignoreSearch")),
            JSValueToBoolean(ctx, GetNamedProp(ctx, value, "ignoreMethod")),
            JSValueToBoolean(ctx, GetNamedProp(ctx, value, "ignoreVary")),
            cacheName);
        return true;
    }

    private IntPtr WrapCache(CacheStore.CacheHandle handle)
    {
        var state = new CacheState(this) { Store = cacheStore!, Handle = handle };
        var obj = JSObjectMake(context, cacheClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        state.Wrapper = obj;
        JSValueProtect(context, obj);
        fetchObjectWrappers.Add(obj);
        return obj;
    }

    // Mints a fresh Response (+ fresh Headers) from a store snapshot:
    // every match returns copies, never a shared reference. State is
    // built directly — never via the Response-from-Response constructor.
    private IntPtr MakeCacheResponse(CacheStore.ResponseSnapshot snap)
    {
        var headers = new HeadersState("response");
        headers.Entries.AddRange(snap.Headers);
        var contentType = headers.Entries.FirstOrDefault(h => h.Key == "content-type").Value ?? "";
        var state = new ResponseState(this)
        {
            Status = snap.Status,
            StatusText = snap.StatusText,
            Url = snap.ResponseUrl,
            Body = new BodyState((byte[])snap.Body.Clone(), contentType, "utf-8"),
        };
        state.Headers = headers;
        return MakeResponseObject(state);
    }

    // Mints a fresh Request (+ fresh Headers). The subset's Request
    // invariant (no Fetch forbidden headers — constructor-enforced)
    // applies to minted wrappers too, so the display copy filters them;
    // the store keeps the full lists matching always consults.
    private IntPtr MakeCacheRequest(CacheStore.RequestSnapshot snap)
    {
        var headers = new HeadersState("request");
        foreach (var header in snap.Headers)
            if (!FetchHeaderRules.IsForbiddenRequestHeader(header.Key, header.Value))
                headers.Entries.Add(header);
        var state = new RequestState(this) { Url = snap.Url, Method = snap.Method };
        state.Headers = headers;
        return MakeRequestObject(state);
    }

    private IntPtr MakeStringArray(IReadOnlyList<string> items)
    {
        var values = new IntPtr[items.Count];
        for (var i = 0; i < items.Count; i++) values[i] = MakeString(context, items[i]);
        return MakeValueArray(values);
    }

    private IntPtr MakeValueArray(IntPtr[] values)
    {
        if (values.Length == 0) return JSObjectMakeArray(context, 0, IntPtr.Zero, out _);
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * values.Length);
        try
        {
            Marshal.Copy(values, 0, buffer, values.Length);
            return JSObjectMakeArray(context, (nuint)values.Length, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // Validates every input before any fetch runs: one bad URL rejects the
    // whole add with nothing stored. Each leg rides a SkipServiceWorkers
    // bridge for this context (service-workers mode none), falling back
    // to the page bridge when none was threaded in; the gated commit then
    // settles on the page queue, like the page fetch path.
    private IntPtr StartCacheAdd(IntPtr ctx, CacheState cache, List<IntPtr> inputs)
    {
        var bridge = cacheNetwork ?? network;
        if (bridge is null)
            return RejectPromiseWith(ctx, MakeNamedError("TypeError", "Cache fetch is unavailable: the realm has no network bridge."));
        if (inputs.Count == 0)
            return ResolvePromiseWith(ctx, JSValueMakeUndefined(ctx));
        var requests = new List<CacheStore.RequestSnapshot>(inputs.Count);
        foreach (var input in inputs)
        {
            if (!TryCacheRequest(ctx, input, out var snapshot, out var error))
                return RejectPromiseWith(ctx, MakeNamedError("TypeError", error));
            if (snapshot.Method != "GET")
                return RejectPromiseWith(ctx, MakeNamedError("TypeError", "Cache requests must use GET."));
            if (!Uri.TryCreate(snapshot.Url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return RejectPromiseWith(ctx, MakeNamedError("TypeError", "Cache request URL must be an http(s) URL."));
            requests.Add(snapshot);
        }
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var call = new CacheAddCall(this) { Cache = cache, Resolve = resolve, Reject = reject, Remaining = requests.Count };
        JSValueProtect(context, resolve);
        JSValueProtect(context, reject);
        cacheAddCalls.Add(call);
        for (var i = 0; i < requests.Count; i++)
        {
            var index = i;
            call.Pairs.Add((requests[i], null!));
            bridge.Fetch(new PageFetchRequest(requests[i].Url, "GET", [], null, null, "same-origin", "cors"),
                (result, failure) => CompleteCacheAddFetch(call, index, result, failure));
        }
        return promise;
    }

    private void CompleteCacheAddFetch(CacheAddCall call, int index, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (call.Failed || call.Settled || disposed) return;
        if (call.Cache is not { } cache || cache.Store is null)
        {
            FailCacheAdd(call, "The cache is unavailable.");
            return;
        }
        if (result is null)
        {
            FailCacheAdd(call, "Cache fetch failed: " + (failure?.Message ?? "network error"));
            return;
        }
        // Transport supremacy: only ok-status, non-206, Vary:-free
        // responses enter the commit.
        if (result.Status is < 200 or > 299 || result.Status == 206)
        {
            FailCacheAdd(call, "Cache add refused an uncacheable response (status " + result.Status + ").");
            return;
        }
        if (HasVaryStar(result.Headers))
        {
            FailCacheAdd(call, "Cache add refused a response varying on all headers ('Vary: *').");
            return;
        }
        var headers = new List<KeyValuePair<string, string>>();
        if (result.Headers is { } resultHeaders)
            foreach (var header in resultHeaders)
                headers.Add(new KeyValuePair<string, string>(header.Key.ToLowerInvariant(), header.Value));
        call.Pairs[index] = (call.Pairs[index].Request, new CacheStore.ResponseSnapshot(
            result.Status, result.StatusText, headers, result.Bytes, result.FinalUrl));
        if (--call.Remaining > 0) return;
        try
        {
            cache.Store.CommitAdd(cache.Handle, call.Pairs);
        }
        catch (CacheStore.CacheStoreException ex)
        {
            FailCacheAdd(call, ex.ErrorName, ex.Message);
            return;
        }
        cacheAddCalls.Remove(call);
        if (call.Settled || disposed) return;
        call.Settled = true;
        CallWithOneArg(call.Resolve, JSValueMakeUndefined(context));
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
    }

    private void FailCacheAdd(CacheAddCall call, string message) =>
        FailCacheAdd(call, "TypeError", message);

    private void FailCacheAdd(CacheAddCall call, string errorName, string message)
    {
        // First failure settles immediately; sibling one-shot bridge
        // completions arrive later and are ignored by the Failed guard.
        if (call.Failed) return;
        call.Failed = true;
        cacheAddCalls.Remove(call);
        if (call.Settled || disposed) return;
        call.Settled = true;
        CallWithOneArg(call.Reject, MakeNamedError(errorName, message));
        if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
        if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
    }

    private static bool HasVaryStar(IReadOnlyList<KeyValuePair<string, string>>? headers)
    {
        if (headers is null) return false;
        foreach (var header in headers)
        {
            if (!string.Equals(header.Key, "vary", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var field in header.Value.Split(','))
                if (field.Trim().ToLowerInvariant() == "*") return true;
        }
        return false;
    }

    // Reads a cache addAll sequence: a bare string or realm Request is one
    // item; anything array-like expands by length; anything else is a
    // single item that normalization rejects.
    private List<IntPtr> ReadCacheSequence(IntPtr ctx, IntPtr value)
    {
        if (JSValueIsString(ctx, value) || RequestOf(value) is not null) return [value];
        if (!JSValueIsObject(ctx, value)) return [value];
        var lengthProp = GetNamedProp(ctx, value, "length");
        if (lengthProp == IntPtr.Zero || JSValueIsUndefined(ctx, lengthProp)) return [value];
        var length = JSValueToNumber(ctx, lengthProp, out _);
        if (double.IsNaN(length) || length <= 0) return [];
        var items = new List<IntPtr>((int)length);
        for (uint i = 0; i < (uint)length; i++)
            items.Add(JSObjectGetPropertyAtIndex(ctx, value, i, out _));
        return items;
    }

    // ---- Service workers (service-workers pilot) --------------------------------

    private static SwContainerState? SwContainerOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as SwContainerState;
    }

    private static SwRegistrationState? SwRegistrationOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as SwRegistrationState;
    }

    private void InstallServiceWorkers()
    {
        if (serviceWorkerBridge is null) return;
        swContainerClass = CreateClass("NctServiceWorkerContainer",
            [("controller", getSwContainerController, null, 2), ("ready", getSwContainerReady, null, 2)],
            [("register", callSwRegister, 0),
             ("getRegistration", callSwGetRegistration, 0),
             ("getRegistrations", callSwGetRegistrations, 0),
             ("addEventListener", callSwContainerAddListener, 0),
             ("removeEventListener", callSwContainerRemoveListener, 0)]);
        var state = new SwContainerState(this);
        swContainerObject = JSObjectMake(context, swContainerClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(context, swContainerObject);
        state.Wrapper = swContainerObject;
        DefineSwProp(swContainerObject, state, "oncontrollerchange");
        swRegistrationClass = CreateClass("NctServiceWorkerRegistration",
            [("scope", getSwRegistrationScope, null, 2),
             ("installing", getSwRegistrationInstalling, null, 2),
             ("waiting", getSwRegistrationWaiting, null, 2),
             ("active", getSwRegistrationActive, null, 2)],
            [("update", callSwRegistrationUpdate, 0),
             ("unregister", callSwRegistrationUnregister, 0),
             ("addEventListener", callSwRegistrationAddListener, 0),
             ("removeEventListener", callSwRegistrationRemoveListener, 0)]);
        swWorkerClass = CreateClass("NctServiceWorker",
            [("scriptURL", getSwHandleScriptUrl, null, 2), ("state", getSwHandleState, null, 2)], []);
        lastControllerScope = CurrentControllerKey();
    }

    /// <summary>The view-driven activation poke (waiting phase): a
    /// worker swap happened outside any page call, so recompute.</summary>
    internal void NoteServiceWorkerControllerChanged() => NoteControllerChanged();

    private string? CurrentControllerScope()
    {
        var pageUrl = navigation?.CurrentUrl;
        if (pageUrl is null || serviceWorkerBridge is null) return null;
        try { return serviceWorkerBridge.ControllerFor(pageUrl)?.Scope; }
        catch { return null; }
    }

    private string? CurrentControllerKey()
    {
        var pageUrl = navigation?.CurrentUrl;
        if (pageUrl is null || serviceWorkerBridge is null) return null;
        try
        {
            var info = serviceWorkerBridge.ControllerFor(pageUrl);
            return info is null ? null : info.Scope + "#" + info.Version;
        }
        catch { return null; }
    }

    /// <summary>Recomputes the page's controller after a registration
    /// settles; when it changed since the last observation, the
    /// controllerchange event is queued as a task (spec ordering). The
    /// key is scope + active version: a same-scope worker swap (waiting
    /// activation) changes the controller too.</summary>
    private void NoteControllerChanged()
    {
        if (disposed || serviceWorkerBridge is null || swContainerObject == IntPtr.Zero) return;
        string? key;
        try { key = CurrentControllerKey(); }
        catch { return; }
        CheckSwReady();
        if (string.Equals(key, lastControllerScope, StringComparison.Ordinal)) return;
        lastControllerScope = key;
        scheduler.Post(() =>
        {
            if (disposed || swContainerObject == IntPtr.Zero) return;
            var evt = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(evt, "type", MakeString(context, "controllerchange"));
            DeliverSwContainerEvent("controllerchange", evt);
        });
    }

    private void DeliverSwContainerEvent(string type, IntPtr evt)
    {
        List<ListenerEntry> snapshot = listeners.TryGetValue("sw:container", out var byType) && byType.TryGetValue(type, out var list) ? [.. list] : [];
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, evt);
            foreach (var entry in snapshot)
            {
                if (entry.Once) RemoveListener("sw:container", type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, swContainerObject, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (disposed) return;
            }
            if (SwContainerOf(swContainerObject) is { } state && state.OnControllerChange != IntPtr.Zero && type == "controllerchange")
            {
                JSObjectCallAsFunction(context, state.OnControllerChange, swContainerObject, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            }
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void FireUpdateFound(string scope)
    {
        foreach (var wrapper in swRegistrationWrappers.ToArray())
        {
            if (SwRegistrationOf(wrapper) is not { } state || !string.Equals(state.Scope, scope, StringComparison.Ordinal)) continue;
            var evt = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
            SetProp(evt, "type", MakeString(context, "updatefound"));
            SetProp(evt, "target", wrapper);
            List<ListenerEntry> snapshot = listeners.TryGetValue("swreg:" + scope, out var byType) && byType.TryGetValue("updatefound", out var list) ? [.. list] : [];
            var argv = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(argv, evt);
                foreach (var entry in snapshot)
                {
                    if (entry.Once) RemoveListener("swreg:" + scope, "updatefound", entry.Function, entry.Capture);
                    JSObjectCallAsFunction(context, entry.Function, wrapper, 1, argv, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                    if (disposed) return;
                }
                if (state.OnUpdateFound != IntPtr.Zero)
                {
                    JSObjectCallAsFunction(context, state.OnUpdateFound, wrapper, 1, argv, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                }
            }
            finally { Marshal.FreeHGlobal(argv); }
        }
    }

    private void DefineSwProp(IntPtr wrapper, object target, string name)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("swOnPropGet", new SwPropKey(target, name)));
        SetProp(descriptor, "set", MakeHostFunction("swOnPropSet", new SwPropKey(target, name)));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, wrapper);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr SwOnPropGet(HostFunction host, IntPtr[] args)
    {
        if (!disposed && host.State is SwPropKey key)
        {
            var slot = key switch
            {
                { Target: SwContainerState c, Kind: "oncontrollerchange" } => c.OnControllerChange,
                { Target: SwRegistrationState r, Kind: "onupdatefound" } => r.OnUpdateFound,
                _ => IntPtr.Zero,
            };
            return slot == IntPtr.Zero ? JSValueMakeUndefined(context) : slot;
        }
        return JSValueMakeUndefined(context);
    }

    private IntPtr SwOnPropSet(HostFunction host, IntPtr[] args)
    {
        if (!disposed && host.State is SwPropKey key && args.Length >= 1)
        {
            var value = JSObjectIsFunction(context, args[0]) ? args[0] : IntPtr.Zero;
            switch (key)
            {
                case { Target: SwContainerState c, Kind: "oncontrollerchange" }: SetSwHandler(ref c.OnControllerChange, value); break;
                case { Target: SwRegistrationState r, Kind: "onupdatefound" }: SetSwHandler(ref r.OnUpdateFound, value); break;
            }
        }
        return JSValueMakeUndefined(context);
    }

    private void SetSwHandler(ref IntPtr slot, IntPtr value)
    {
        if (slot != IntPtr.Zero) JSValueUnprotect(context, slot);
        slot = value;
        if (slot != IntPtr.Zero) JSValueProtect(context, slot);
    }

    private static IntPtr GetNavigatorServiceWorkerImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfObject(obj) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        // The bindings own no service-worker object without the host
        // bridge: the worker pilot's engine still exposes its own
        // dedicated Worker, but the namespace stays absent.
        if (bindings.serviceWorkerBridge is null || bindings.swContainerObject == IntPtr.Zero)
            return JSValueMakeUndefined(ctx);
        return bindings.swContainerObject;
    }

    private static IntPtr GetSwContainerControllerImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(obj) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var pageUrl = state.Bindings.navigation?.CurrentUrl;
        if (pageUrl is null || state.Bindings.serviceWorkerBridge is null) return JSValueMakeUndefined(ctx);
        WorkerRegistrationInfo? controller;
        try { controller = state.Bindings.serviceWorkerBridge.ControllerFor(pageUrl); }
        catch { return JSValueMakeUndefined(ctx); }
        if (controller is null) return JSValueMakeUndefined(ctx);
        state.Bindings.NoteControllerChanged();
        return state.Bindings.NewSwHandle(controller, "activated");
    }

    private static IntPtr GetSwContainerReadyImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(obj) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (bindings.swReadyCalls is { } existing) return existing.Promise;
        var promise = bindings.NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) { exception = bindings.MakeNamedError("TypeError", "The ready promise could not be created."); return JSValueMakeUndefined(ctx); }
        bindings.swReadyCalls = calls;
        JSValueProtect(ctx, promise);
        JSValueProtect(ctx, calls.Resolve);
        bindings.CheckSwReady();
        return promise;
    }

    private void CheckSwReady()
    {
        if (disposed || swReadyCalls is not { Settled: false } calls) return;
        var pageUrl = navigation?.CurrentUrl;
        if (pageUrl is null || serviceWorkerBridge is null) return;
        WorkerRegistrationInfo? registration;
        try { registration = serviceWorkerBridge.ControllerFor(pageUrl); }
        catch { return; }
        if (registration is null) return;
        ResolvePromise(calls, NewRegistrationWrapper(registration));
        JSValueUnprotect(context, calls.Resolve);
    }

    private static IntPtr CallSwRegister(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (bindings.serviceWorkerBridge is null) return bindings.RejectedPromise("InvalidStateError", "Service workers are unavailable in this context.");
        var args = count == 0 ? [] : ReadArgs(arguments, (int)count);
        var baseUrl = bindings.navigation?.CurrentUrl;
        if (args.Length == 0 || JSValueIsUndefined(ctx, args[0]) || JSValueIsNull(ctx, args[0]) || baseUrl is null
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
            return bindings.RejectedPromise("TypeError", "register requires a script URL and a page URL.");
        var url = ToManagedString(ctx, args[0]);
        if (!Uri.TryCreate(baseUri, url, out var target) || target.Scheme is not ("http" or "https"))
            return bindings.RejectedPromise("TypeError", "Service worker script URL does not resolve to an http(s) URL.");
        var scope = target.AbsoluteUri[..(target.AbsoluteUri.LastIndexOf('/') + 1)];
        if (args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]))
        {
            if (!JSValueIsObject(ctx, args[1])) return bindings.RejectedPromise("TypeError", "Service worker options must be an object.");
            var scopeValue = GetNamedProp(ctx, args[0 + 1], "scope");
            if (scopeValue != IntPtr.Zero && !JSValueIsUndefined(ctx, scopeValue) && !JSValueIsNull(ctx, scopeValue))
            {
                var scopeText = ToManagedString(ctx, scopeValue);
                if (!Uri.TryCreate(baseUri, scopeText, out var scopeUri) || scopeUri.Scheme is not ("http" or "https"))
                    return bindings.RejectedPromise("TypeError", "Service worker scope does not resolve to an http(s) URL.");
                scope = scopeUri.AbsoluteUri;
            }
        }
        var promise = bindings.NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) { exception = bindings.MakeNamedError("TypeError", "The register promise could not be created."); return JSValueMakeUndefined(ctx); }
        var bridge = bindings.serviceWorkerBridge;
        try
        {
            bridge.Register(target.AbsoluteUri, scope, (info, failure) =>
            {
                if (bindings.disposed) { bindings.RejectPromise(calls, "AbortError", "The page is gone."); return; }
                if (failure is not null || info is null) bindings.RejectPromise(calls, failure?.Name ?? "TypeError", failure?.Message ?? "Registration failed.");
                else
                {
                    bindings.NoteControllerChanged();
                    bindings.ResolvePromise(calls, bindings.NewRegistrationWrapper(info));
                }
            });
        }
        catch (Exception ex) { bindings.RejectPromise(calls, "TypeError", ex.Message); }
        return promise;
    }

    private static IntPtr CallSwGetRegistration(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (bindings.serviceWorkerBridge is null) return bindings.RejectedPromise("InvalidStateError", "Service workers are unavailable in this context.");
        var args = count == 0 ? [] : ReadArgs(arguments, (int)count);
        string? key = null;
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]) && !JSValueIsNull(ctx, args[0]))
        {
            var text = ToManagedString(ctx, args[0]);
            var baseUrl = bindings.navigation?.CurrentUrl;
            if (baseUrl is not null && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) && Uri.TryCreate(baseUri, text, out var resolved)) key = resolved.AbsoluteUri;
        }
        key ??= bindings.CurrentControllerScope();
        WorkerRegistrationInfo? info = null;
        try
        {
            if (key is not null)
            {
                info = bindings.serviceWorkerBridge.LookupRegistration(key);
                if (info is null)
                {
                    // A client URL resolves to its longest covering
                    // registration, not only to an exact scope.
                    foreach (var candidate in bindings.serviceWorkerBridge.ListRegistrations())
                    {
                        if (!ScopeCoversUrl(candidate.Scope, key)) continue;
                        if (info is null || candidate.Scope.Length > info.Scope.Length) info = candidate;
                    }
                }
            }
        }
        catch { /* a host reporting failure resolves undefined below */ }
        var promise = bindings.NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) { exception = bindings.MakeNamedError("TypeError", "The getRegistration promise could not be created."); return JSValueMakeUndefined(ctx); }
        if (info is not null) bindings.ResolvePromise(calls, bindings.NewRegistrationWrapper(info));
        else bindings.ResolvePromise(calls, JSValueMakeUndefined(ctx));
        return promise;
    }

    private static IntPtr CallSwGetRegistrations(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (bindings.serviceWorkerBridge is null) return bindings.RejectedPromise("InvalidStateError", "Service workers are unavailable in this context.");
        List<IntPtr> wrappers = [];
        try
        {
            foreach (var info in bindings.serviceWorkerBridge.ListRegistrations())
                wrappers.Add(bindings.NewRegistrationWrapper(info));
        }
        catch { /* a host reporting failure resolves an empty list below */ }
        var promise = bindings.NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) { exception = bindings.MakeNamedError("TypeError", "The getRegistrations promise could not be created."); return JSValueMakeUndefined(ctx); }
        bindings.ResolvePromise(calls, bindings.MakeArray(wrappers.ToArray()));
        return promise;
    }

    private static IntPtr CallSwContainerAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(thisObject) is { } state && count >= 2)
        {
            var (capture, once) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            state.Bindings.AddListener("sw:container", ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture, once);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSwContainerRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwContainerOf(thisObject) is { } state && count >= 2)
        {
            var (capture, _) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            state.Bindings.RemoveListener("sw:container", ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture);
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Creates a pending promise and captures its resolve/reject
    /// through the synchronous executor call. The calls object rides on
    /// the executor host function's state (freed with the function), so no
    /// separate handle outlives the promise.</summary>
    private IntPtr NewPromise(out SwPromiseCalls? calls)
    {
        calls = null;
        var pending = new SwPromiseCalls(this);
        var executor = MakeHostFunction("swPromiseExecutor", pending);
        if (executor == IntPtr.Zero) return IntPtr.Zero;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, executor);
            var promise = JSObjectCallAsConstructor(context, GetGlobalProp("Promise"), 1, buffer, out var ex);
            if (ex != IntPtr.Zero || promise == IntPtr.Zero || !pending.Captured) return IntPtr.Zero;
            pending.Promise = promise;
            calls = pending;
            return promise;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static IntPtr CallSwPromiseExecutor(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(function);
        if (priv != IntPtr.Zero && GCHandle.FromIntPtr(priv).Target is HostFunction host
            && host.State is SwPromiseCalls calls && count >= 2)
        {
            calls.Resolve = ReadArg(arguments, 0);
            calls.Reject = ReadArg(arguments, 1);
            calls.Captured = true;
        }
        return JSValueMakeUndefined(ctx);
    }

    private void ResolvePromise(SwPromiseCalls? calls, IntPtr value)
    {
        if (calls is null || calls.Settled || disposed || calls.Resolve == IntPtr.Zero) return;
        calls.Settled = true;
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, value);
            JSObjectCallAsFunction(context, calls.Resolve, JSContextGetGlobalObject(context), 1, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private void RejectPromise(SwPromiseCalls? calls, string name, string message)
    {
        if (calls is null || calls.Settled || disposed || calls.Reject == IntPtr.Zero) return;
        calls.Settled = true;
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, MakeNamedError(name, message));
            JSObjectCallAsFunction(context, calls.Reject, JSContextGetGlobalObject(context), 1, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr RejectedPromise(string name, string message)
    {
        var promise = NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) return JSValueMakeUndefined(context);
        RejectPromise(calls, name, message);
        return promise;
    }

    private IntPtr NewRegistrationWrapper(WorkerRegistrationInfo info)
    {
        var state = new SwRegistrationState(this, info.Scope);
        var wrapper = JSObjectMake(context, swRegistrationClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(context, wrapper);
        state.Wrapper = wrapper;
        DefineSwProp(wrapper, state, "onupdatefound");
        swRegistrationWrappers.Add(wrapper);
        return wrapper;
    }

    private static IntPtr GetSwRegistrationScopeImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(obj) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, state.Scope);
    }

    private static IntPtr GetSwRegistrationInstallingImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(obj) is not { } state || state.Bindings.disposed || state.Bindings.serviceWorkerBridge is null) return JSValueMakeUndefined(ctx);
        string? registrationState;
        try { registrationState = state.Bindings.serviceWorkerBridge.RegistrationState(state.Scope); }
        catch { return JSValueMakeUndefined(ctx); }
        return registrationState == "installing" ? state.Bindings.NewSwHandle(new WorkerRegistrationInfo(state.Scope, "", "installing"), "installing") : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetSwRegistrationWaitingImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        // Waiting phase (lifecycle remainders): an update whose active
        // worker still controls a client installs into waiting; the
        // handle reports the spec "installed" state.
        exception = IntPtr.Zero;
        if (SwRegistrationOf(obj) is not { } state || state.Bindings.disposed || state.Bindings.serviceWorkerBridge is null) return JSValueMakeNull(ctx);
        try
        {
            var waiting = state.Bindings.serviceWorkerBridge.WaitingFor(state.Scope);
            return waiting is not null ? state.Bindings.NewSwHandle(waiting, "installed") : JSValueMakeNull(ctx);
        }
        catch { return JSValueMakeNull(ctx); }
    }

    private static IntPtr GetSwRegistrationActiveImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(obj) is not { } state || state.Bindings.disposed || state.Bindings.serviceWorkerBridge is null) return JSValueMakeUndefined(ctx);
        try
        {
            // Active means activated: a version still installing exposes no
            // active handle (it is visible through installing instead).
            if (state.Bindings.serviceWorkerBridge.RegistrationState(state.Scope) != "activated") return JSValueMakeUndefined(ctx);
            var info = state.Bindings.serviceWorkerBridge.LookupRegistration(state.Scope);
            return info is not null ? state.Bindings.NewSwHandle(info, "activated") : JSValueMakeUndefined(ctx);
        }
        catch { return JSValueMakeUndefined(ctx); }
    }

    private static IntPtr CallSwRegistrationUpdate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (bindings.serviceWorkerBridge is null) return bindings.RejectedPromise("InvalidStateError", "Service workers are unavailable in this context.");
        var promise = bindings.NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) { exception = bindings.MakeNamedError("TypeError", "The update promise could not be created."); return JSValueMakeUndefined(ctx); }
        var scope = state.Scope;
        try
        {
            bindings.serviceWorkerBridge.Update(scope, (info, failure, changed) =>
            {
                if (bindings.disposed) { bindings.RejectPromise(calls, "AbortError", "The page is gone."); return; }
                if (failure is not null || info is null) bindings.RejectPromise(calls, failure?.Name ?? "TypeError", failure?.Message ?? "Update failed.");
                else
                {
                    if (changed) bindings.FireUpdateFound(scope);
                    bindings.NoteControllerChanged();
                    bindings.ResolvePromise(calls, bindings.NewRegistrationWrapper(info));
                }
            });
        }
        catch (Exception ex) { bindings.RejectPromise(calls, "TypeError", ex.Message); }
        return promise;
    }

    private static IntPtr CallSwRegistrationUnregister(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(thisObject) is not { } state || state.Bindings.disposed) return JSValueMakeUndefined(ctx);
        var bindings = state.Bindings;
        if (bindings.serviceWorkerBridge is null) return bindings.RejectedPromise("InvalidStateError", "Service workers are unavailable in this context.");
        var promise = bindings.NewPromise(out var calls);
        if (promise == IntPtr.Zero || calls is null) { exception = bindings.MakeNamedError("TypeError", "The unregister promise could not be created."); return JSValueMakeUndefined(ctx); }
        var scope = state.Scope;
        try
        {
            bindings.serviceWorkerBridge.Unregister(scope, (removed, failure) =>
            {
                if (bindings.disposed) { bindings.RejectPromise(calls, "AbortError", "The page is gone."); return; }
                if (failure is not null) bindings.RejectPromise(calls, failure.Name, failure.Message);
                else
                {
                    bindings.NoteControllerChanged();
                    bindings.ResolvePromise(calls, JSValueMakeBoolean(ctx, removed));
                }
            });
        }
        catch (Exception ex) { bindings.RejectPromise(calls, "TypeError", ex.Message); }
        return promise;
    }

    private static IntPtr CallSwRegistrationAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(thisObject) is { } state && count >= 2)
        {
            var (capture, once) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            state.Bindings.AddListener("swreg:" + state.Scope, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture, once);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSwRegistrationRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SwRegistrationOf(thisObject) is { } state && count >= 2)
        {
            var (capture, _) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            state.Bindings.RemoveListener("swreg:" + state.Scope, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture);
        }
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Whether the registration scope covers the URL: the scope
    /// itself or a path beneath its directory. Mirrors the host's
    /// scope rule so client-URL lookups agree with interception.</summary>
    private static bool ScopeCoversUrl(string scope, string url)
    {
        if (url == scope) return true;
        var dir = scope.EndsWith('/') ? scope : scope + "/";
        return url.StartsWith(dir, StringComparison.Ordinal);
    }

    private IntPtr NewSwHandle(WorkerRegistrationInfo info, string state)
    {
        var obj = JSObjectMake(context, swWorkerClass, GCHandle.ToIntPtr(GCHandle.Alloc(new SwHandleState(info.ScriptUrl, state))));
        JSValueProtect(context, obj);
        return obj;
    }

    private static SwHandleState? SwHandleOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as SwHandleState;
    }

    private static IntPtr GetSwHandleScriptUrlImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SwHandleOf(obj) is { } state ? MakeString(ctx, state.ScriptUrl) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetSwHandleStateImpl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SwHandleOf(obj) is { } state ? MakeString(ctx, state.State) : JSValueMakeUndefined(ctx);
    }

    private static bool SameOriginUrls(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
        && a.Port == b.Port;

    // Whether a blob: worker URL may construct: the inner URL (after
    // "blob:") must be absolute and establish the page's origin. Exact
    // store membership is decided at load (then a revoked-but-wellformed
    // URL fails with an error event, per Chrome); only the origin answer
    // is synchronous here.
    private static bool IsSameOriginBlobUrl(Uri baseUri, Uri target)
    {
        const string prefix = "blob:";
        var original = target.OriginalString;
        if (!original.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return Uri.TryCreate(original[prefix.Length..], UriKind.Absolute, out var inner)
            && SameOriginUrls(baseUri, inner);
    }

    private static IntPtr ConstructWorker(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfRegisteredConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        return bindings.NewWorker(count == 0 ? [] : ReadArgs(arguments, (int)count), out exception);
    }

    private IntPtr NewWorker(IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (workerBridge is null) { exception = MakeNamedError("TypeError", "Worker is unavailable in this context."); return JSValueMakeUndefined(context); }
        if (args.Length == 0 || JSValueIsUndefined(context, args[0]) || JSValueIsNull(context, args[0]))
        { exception = MakeNamedError("TypeError", "Worker requires a script URL."); return JSValueMakeUndefined(context); }
        var url = ToManagedString(context, args[0]);
        var baseUrl = navigation?.CurrentUrl;
        if (baseUrl is null) { exception = MakeNamedError("TypeError", "Worker requires a page URL."); return JSValueMakeUndefined(context); }
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) || !Uri.TryCreate(baseUri, url, out var target))
        { exception = MakeNamedError("SyntaxError", "Worker script URL does not resolve against the page URL."); return JSValueMakeUndefined(context); }
        if (target.Scheme == "blob")
        {
            // Blob workers resolve against this page's own blob store
            // (the same store behind URL.createObjectURL): a URL whose
            // inner URL establishes this page's origin constructs, and
            // the load resolves the bytes or fails with an error event
            // (a revoked URL behaves like Chrome's: it constructs, then
            // errors). Any other blob: URL (cross-origin, opaque or
            // malformed inner) fails closed here like a cross-origin
            // http(s) script. The load-time membership check lives with
            // the bridge, next to script fetch's identical rule.
            if (!IsSameOriginBlobUrl(baseUri, target))
            { exception = MakeNamedError("SecurityError", "Worker script '" + target.AbsoluteUri + "' cannot be accessed from this page's origin."); return JSValueMakeUndefined(context); }
        }
        else if (target.Scheme == "data")
        {
            // Data: workers carry their source in the URL itself; the
            // load decodes it, failing with an error event when the URL
            // is malformed (per Chrome). No origin check applies: the
            // page authored the bytes.
        }
        else if (target.Scheme is not ("http" or "https"))
        { exception = MakeNamedError("TypeError", "Only http(s), blob: and data: worker scripts are supported in this subset."); return JSValueMakeUndefined(context); }
        else if (!SameOriginUrls(baseUri, target))
        { exception = MakeNamedError("SecurityError", "Worker script '" + target.AbsoluteUri + "' is cross-origin with the page."); return JSValueMakeUndefined(context); }
        if (args.Length >= 2 && !JSValueIsUndefined(context, args[1]) && !JSValueIsNull(context, args[1]))
        {
            if (!JSValueIsObject(context, args[1]))
            { exception = MakeNamedError("TypeError", "Worker options must be an object."); return JSValueMakeUndefined(context); }
            var type = GetNamedProp(context, args[1], "type");
            if (type != IntPtr.Zero && !JSValueIsUndefined(context, type) && ToManagedString(context, type) != "classic")
            { exception = MakeNamedError("NotSupportedError", "Module workers are not supported in this pilot."); return JSValueMakeUndefined(context); }
        }
        string id;
        try { id = workerBridge.CreateWorker(target.AbsoluteUri); }
        catch (Exception ex) { exception = MakeNamedError("TypeError", "Worker could not be created: " + ex.Message); return JSValueMakeUndefined(context); }
        var state = new WorkerInstanceState(this, id, workerBridge);
        var wrapper = JSObjectMake(context, workerInstanceClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(context, wrapper);
        state.Wrapper = wrapper;
        DefineWorkerHandler(wrapper, state, "onmessage");
        DefineWorkerHandler(wrapper, state, "onerror");
        DefineWorkerHandler(wrapper, state, "onmessageerror");
        workerStates[id] = state;
        workerWrappers.Add(wrapper);
        return wrapper;
    }

    private void DefineWorkerHandler(IntPtr wrapper, WorkerInstanceState state, string name)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("workerOnPropGet", new WorkerPropKey(state, name)));
        SetProp(descriptor, "set", MakeHostFunction("workerOnPropSet", new WorkerPropKey(state, name)));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, wrapper);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private IntPtr WorkerOnPropGet(HostFunction host, IntPtr[] args)
    {
        if (!disposed && host.State is WorkerPropKey key)
        {
            var slot = key.Kind switch
            {
                "onmessage" => key.State.OnMessage,
                "onerror" => key.State.OnError,
                "onmessageerror" => key.State.OnMessageError,
                _ => IntPtr.Zero,
            };
            return slot == IntPtr.Zero ? JSValueMakeUndefined(context) : slot;
        }
        return JSValueMakeUndefined(context);
    }

    private IntPtr WorkerOnPropSet(HostFunction host, IntPtr[] args)
    {
        if (!disposed && host.State is WorkerPropKey key && args.Length >= 1)
        {
            switch (key.Kind)
            {
                case "onmessage": SetWorkerHandler(ref key.State.OnMessage, args[0]); break;
                case "onerror": SetWorkerHandler(ref key.State.OnError, args[0]); break;
                case "onmessageerror": SetWorkerHandler(ref key.State.OnMessageError, args[0]); break;
            }
        }
        return JSValueMakeUndefined(context);
    }

    private static IntPtr CallWorkerPostMessage(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        // Surface 3: the payload serialises through the messaging codec
        // (structured-clone semantics + MessagePort transfer), replacing
        // the JSON subset's role on this path. The bridge still carries an
        // opaque string; only producer/consumer semantics change.
        exception = IntPtr.Zero;
        if (WorkerInstanceOf(thisObject) is not { } state || state.Closed) return JSValueMakeUndefined(ctx);
        var args = count == 0 ? [] : ReadArgs(arguments, (int)count);
        var options = args.Length >= 2 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]) ? args[1] : JSValueMakeUndefined(ctx);
        var envelope = state.Bindings.TransportEncode(args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx), options, out var serError);
        if (serError != IntPtr.Zero) { exception = serError; return JSValueMakeUndefined(ctx); }
        try { state.Bridge.PostToWorker(state.Id, envelope); }
        catch (Exception ex) { state.Bindings.scheduler.Errors.Add("worker postMessage: " + ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallWorkerTerminate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (WorkerInstanceOf(thisObject) is { } state && !state.Closed)
        {
            state.Closed = true;
            try { state.Bridge.TerminateWorker(state.Id); }
            catch (Exception ex) { state.Bindings.scheduler.Errors.Add("worker terminate: " + ex.Message); }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallWorkerAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (WorkerInstanceOf(thisObject) is { } state && count >= 2)
        {
            var (capture, once) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            state.Bindings.AddListener("worker:" + state.Id, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture, once);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallWorkerRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (WorkerInstanceOf(thisObject) is { } state && count >= 2)
        {
            var (capture, _) = ParseListenerOptions(ctx, count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero);
            state.Bindings.RemoveListener("worker:" + state.Id, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1), capture);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void SetWorkerHandler(ref IntPtr slot, IntPtr value)
    {
        var function = JSObjectIsFunction(context, value) ? value : IntPtr.Zero;
        if (slot != IntPtr.Zero) JSValueUnprotect(context, slot);
        slot = function;
        if (slot != IntPtr.Zero) JSValueProtect(context, slot);
    }

    /// <summary>Delivers a worker-to-page message to the Worker object with
    /// the given id. Dropped when the worker is gone or terminated. The
    /// payload is a surface-3 envelope; a rebuild failure fires
    /// messageerror instead of message (spec §9.4.4).</summary>
    internal void DispatchWorkerMessage(string workerId, string? envelope, string origin)
    {
        if (disposed || !workerStates.TryGetValue(workerId, out var state) || state.Closed || state.Wrapper == IntPtr.Zero) return;
        var evt = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        if (envelope is not null && TransportDecode(envelope, out var value, out var ports, out _))
        {
            SetProp(evt, "type", MakeString(context, "message"));
            SetProp(evt, "data", value);
            SetProp(evt, "ports", ports);
            SetProp(evt, "origin", MakeString(context, origin));
            SetProp(evt, "source", state.Wrapper);
            DeliverToWorkerListeners(state.Wrapper, "worker:" + workerId, "message", evt, state.OnMessage);
        }
        else
        {
            SetProp(evt, "type", MakeString(context, "messageerror"));
            SetProp(evt, "data", JSValueMakeUndefined(context));
            SetProp(evt, "origin", MakeString(context, origin));
            SetProp(evt, "source", state.Wrapper);
            SetProp(evt, "ports", MakeArray([]));
            DeliverToWorkerListeners(state.Wrapper, "worker:" + workerId, "messageerror", evt, state.OnMessageError);
        }
    }

    /// <summary>Delivers a worker error to the Worker object with the given
    /// id. An onerror handler returning true suppresses the report; an
    /// otherwise unhandled error is recorded in DispatchErrors.</summary>
    internal void DispatchWorkerError(string workerId, string message, string filename, int lineno, int colno)
    {
        if (disposed || !workerStates.TryGetValue(workerId, out var state) || state.Closed || state.Wrapper == IntPtr.Zero) return;
        var evt = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(evt, "type", MakeString(context, "error"));
        SetProp(evt, "message", MakeString(context, message));
        SetProp(evt, "filename", MakeString(context, filename));
        SetProp(evt, "lineno", JSValueMakeNumber(context, lineno));
        SetProp(evt, "colno", JSValueMakeNumber(context, colno));
        SetProp(evt, "error", JSValueMakeNull(context));
        var hasListeners = listeners.TryGetValue("worker:" + workerId, out var byType) && byType.TryGetValue("error", out var list) && list.Count > 0;
        var handled = DeliverToWorkerListeners(state.Wrapper, "worker:" + workerId, "error", evt, state.OnError);
        if (!handled && !hasListeners && state.OnError == IntPtr.Zero)
            DispatchErrors.Add(message);
    }

    private bool DeliverToWorkerListeners(IntPtr wrapper, string bucket, string type, IntPtr evt, IntPtr handler)
    {
        List<ListenerEntry> snapshot = listeners.TryGetValue(bucket, out var byType) && byType.TryGetValue(type, out var list) ? [.. list] : [];
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        var handled = false;
        try
        {
            Marshal.WriteIntPtr(args, evt);
            foreach (var entry in snapshot)
            {
                if (entry.Once) RemoveListener(bucket, type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, wrapper, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (disposed) return handled;
            }
            if (handler != IntPtr.Zero)
            {
                var result = JSObjectCallAsFunction(context, handler, wrapper, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                else if (type == "error" && result != IntPtr.Zero && JSValueToBoolean(context, result))
                    handled = true;
            }
        }
        finally { Marshal.FreeHGlobal(args); }
        return handled;
    }
}

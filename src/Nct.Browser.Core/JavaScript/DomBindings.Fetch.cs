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
        state.OnAbort = IsFunctionValue(ctx, value) ? value : IntPtr.Zero;
        if (state.OnAbort != IntPtr.Zero) JSValueProtect(ctx, state.OnAbort);
        return true;
    }

    private static IntPtr CallSignalAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = SignalOf(thisObject);
        if (state is null || count < 2) return JSValueMakeUndefined(ctx);
        var args = ReadArgs(arguments, (int)count);
        if (ToManagedString(ctx, args[0]) != "abort" || !IsFunctionValue(ctx, args[1])) return JSValueMakeUndefined(ctx);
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
    /// as a generic Error with the name overwritten.</summary>
    private static bool IsErrorConstructorName(string name) =>
        name is "Error" or "TypeError" or "RangeError" or "SyntaxError" or "ReferenceError" or "URIError" or "EvalError";

    /// <summary>True for the DOMException legacy and modern names:
    /// those construct through the realm's DOMException constructor
    /// (a page testing e instanceof DOMException must see one, with
    /// the legacy code, per Web IDL). SyntaxError stays on the JS
    /// path above: the engine's existing SyntaxError surface is the
    /// genuine JS constructor.</summary>
    private static bool IsDOMExceptionName(string name) =>
        name is "IndexSizeError" or "DOMStringSizeError" or "HierarchyRequestError" or "WrongDocumentError"
            or "InvalidCharacterError" or "NoDataAllowedError" or "NoModificationAllowedError" or "NotFoundError"
            or "NotSupportedError" or "InUseAttributeError" or "InvalidStateError" or "InvalidModificationError"
            or "NamespaceError" or "InvalidAccessError" or "ValidationError" or "TypeMismatchError" or "SecurityError"
            or "NetworkError" or "AbortError" or "URLMismatchError" or "QuotaExceededError" or "TimeoutError"
            or "InvalidNodeTypeError" or "DataCloneError" or "NotAllowedError" or "NotReadableError"
            or "ConstraintError" or "DataError" or "TransactionInactiveError" or "UnknownError";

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
        if (IsDOMExceptionName(name))
        {
            var domCtor = GetGlobalProp("DOMException");
            if (domCtor != IntPtr.Zero && JSValueIsObject(context, domCtor))
            {
                var args = Marshal.AllocHGlobal(IntPtr.Size * 2);
                try
                {
                    Marshal.WriteIntPtr(args, MakeString(context, message));
                    Marshal.WriteIntPtr(args + IntPtr.Size, MakeString(context, name));
                    var err = JSObjectCallAsConstructor(context, domCtor, 2, args, out var ctorEx);
                    if (ctorEx == IntPtr.Zero && err != IntPtr.Zero) return err;
                }
                finally { Marshal.FreeHGlobal(args); }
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
        if (network is null) return JSValueMakeUndefined(ctx);
        var call = new FetchCall(this);
        fetchCalls.Add(call);
        // Workstream C: the promise is a native deferred promise
        // (JSObjectMakeDeferredPromise) — the realm's intrinsic
        // %Promise% by construction, never the page-replaceable
        // global constructor. Its resolving functions are the
        // executor-captured pair, protected until settlement.
        // Fetch §5.6 makes the promise first, then runs Request
        // construction over (input, init): a construction failure
        // rejects it.
        var promise = JSObjectMakeDeferredPromise(ctx, out var fetchResolve, out var fetchReject, out var promiseEx);
        if (promiseEx != IntPtr.Zero || promise == IntPtr.Zero) { fetchCalls.Remove(call); return JSValueMakeUndefined(ctx); }
        call.Resolve = fetchResolve;
        call.Reject = fetchReject;
        JSValueProtect(ctx, call.Resolve);
        JSValueProtect(ctx, call.Reject);
        // Seed the plan through the shared Request-construction spine
        // (SeedRequestState + ApplyRequestInit — row G1), so fetch()
        // and new Request() accept and reject exactly the same
        // inputs. The legacy {url} object shape predates Request and
        // is kept (checklist row S2-R1).
        string? unsupported = null;
        var plan = new RequestState(this);
        var inputWasRequest = false;
        if (args.Length == 0)
            unsupported = "fetch requires an input URL or Request.";
        else if (RequestOf(args[0]) is null && JSValueIsObject(ctx, args[0]))
            plan.Url = GetStringProp(ctx, args[0], "url") ?? "";
        else if (SeedRequestState(this, ctx, args[0], plan, out inputWasRequest) is { } seedError)
            unsupported = seedError;
        var init = IntPtr.Zero;
        if (args.Length > 0 && RequestOf(args[0]) is null && JSValueIsObject(ctx, args[0])) init = args[0];
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1])) init = args[1];
        if (unsupported is null && init != IntPtr.Zero)
            unsupported = ApplyRequestInit(ctx, init, plan, inputWasRequest);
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
        // wins over the body's implied type. An empty type (a
        // typeless Blob, or an explicitly emptied header) normalises
        // to null: the transport parses the value as a media type
        // and cannot represent empty.
        var headers = plan.Headers.Entries.Where(h => h.Key != "content-type").ToList();
        var contentType = plan.Headers.Entries.FirstOrDefault(h => h.Key == "content-type").Value ?? plan.Body?.ContentType;
        if (string.IsNullOrEmpty(contentType)) contentType = null;
        network.Fetch(new PageFetchRequest(plan.Url, plan.Method, headers, plan.Body?.Bytes, contentType, plan.Credentials, plan.Mode, plan.Redirect, plan.ReferrerPolicy),
            (result, failure) => CompleteFetch(call, result, failure));
        return promise;
    }

    /// <summary>Fetch §2.2.1 normalization: exactly
    /// DELETE/GET/HEAD/OPTIONS/POST/PUT uppercase; every other method —
    /// including PATCH — keeps its case. (Surface 2 owned row: the
    /// bridge used to uppercase PATCH; the spec lists six.)</summary>
    private static string NormalizeFetchMethod(string method) =>
        method.ToUpperInvariant() is { } upper && upper is "DELETE" or "GET" or "HEAD" or "OPTIONS" or "POST" or "PUT"
            ? upper : method;

    private IntPtr FetchAbort(IntPtr ctx, HostFunction host)
    {
        if (host.State is FetchAbortHook hook) CompleteFetchAborted(hook.Call, hook.Signal);
        return JSValueMakeUndefined(ctx);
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
            ("referrerPolicy", getRequestReferrerPolicy, null, 2),
            ("destination", getRequestDestination, null, 2),
            ("isReloadNavigation", getRequestIsReloadNavigation, null, 2),
            ("isHistoryNavigation", getRequestIsHistoryNavigation, null, 2),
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
            ("bytes", callBodyBytes, 0),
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
            ("bytes", callBodyBytes, 0),
            ("blob", callBodyBlob, 0),
            ("json", callBodyJson, 0),
            ("formData", callBodyFormData, 0),
            ("clone", callResponseClone, 0),
        ], constructResponse);
        // Constructor functions are evaluated factories (the
        // Event/Blob shape): JSObjectMakeConstructor objects report
        // typeof 'object' on this build (section 83), which breaks
        // Function.prototype.toString and the isNative helpers
        // transpiled bundles rely on. The MakeConstructor objects
        // below only donate their .prototype linkage (and carry
        // statics until the migration moves them).
        headersCtorObject = JSObjectMakeConstructor(context, headersClass, constructHeaders);
        requestCtorObject = JSObjectMakeConstructor(context, requestClass, constructRequest);
        responseCtorObject = JSObjectMakeConstructor(context, responseClass, constructResponse);
        SetProp(responseCtorObject, "error", MakeHostFunction("responseStaticError"));
        SetProp(responseCtorObject, "redirect", MakeHostFunction("responseStaticRedirect"));
        SetProp(responseCtorObject, "json", MakeHostFunction("responseStaticJson"));
        var headersFunc = EvaluateFunction("(function Headers(init = undefined) { if (!new.target) throw new TypeError(\"Constructor Headers requires 'new' operator.\"); var o = __nctMakeHeaders(init); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var requestFunc = EvaluateFunction("(function Request(input, init = undefined) { if (!new.target) throw new TypeError(\"Constructor Request requires 'new' operator.\"); var o = __nctMakeRequest(input, init); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var responseFunc = EvaluateFunction("(function Response(body = undefined, init = undefined) { if (!new.target) throw new TypeError(\"Constructor Response requires 'new' operator.\"); var o = __nctMakeResponse(body, init); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeHeaders", MakeHostFunction("makeCtor.Headers", new CtorTarget(headersFunc, constructHeaders)));
        SetGlobal("__nctMakeRequest", MakeHostFunction("makeCtor.Request", new CtorTarget(requestFunc, constructRequest)));
        SetGlobal("__nctMakeResponse", MakeHostFunction("makeCtor.Response", new CtorTarget(responseFunc, constructResponse)));
        MigrateCtorToFactory(ref headersCtorObject, headersFunc, "Headers", []);
        MigrateCtorToFactory(ref requestCtorObject, requestFunc, "Request", []);
        MigrateCtorToFactory(ref responseCtorObject, responseFunc, "Response", ["error", "redirect", "json"]);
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

    /// <summary>Fetch "append a header" over the state's list. Null
    /// means done or silently ignored; a string is the TypeError
    /// message. The decision lives in FetchHeaderRules.</summary>
    private static string? AppendHeader(HeadersState state, string name, string value) =>
        FetchHeaderRules.TryAppend(state.Guard, state.Entries, name, value) switch
        {
            FetchHeaderRules.HeaderMutation.InvalidName => $"headers: '{name}' is not a valid header name.",
            FetchHeaderRules.HeaderMutation.InvalidValue => "headers: value contains a forbidden byte.",
            FetchHeaderRules.HeaderMutation.Immutable => "headers: this Headers list is immutable.",
            _ => null,
        };

    /// <summary>Fills a Headers list from a HeadersInit: a Headers
    /// instance (copied verbatim), a sequence of [name, value]
    /// pairs, or a record. Values stringify as the standard
    /// prescribes (null becomes "null"). The guard filters as the
    /// list is filled.</summary>
    private static string? FillHeaders(IntPtr ctx, IntPtr init, HeadersState state)
    {
        if (HeadersOf(init) is { } source)
        {
            // A Headers init fills through iteration (the sorted and
            // combined pairs), so the target guard filters each entry.
            foreach (var entry in FetchHeaderRules.SortAndCombine(source.Entries))
                if (AppendHeader(state, entry.Key, entry.Value) is { } error) return error;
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
                var pairLength = GetNamedProp(ctx, pair, "length");
                if (!JSValueIsNumber(ctx, pairLength) || (int)JSValueToNumber(ctx, pairLength, out _) != 2)
                    return "headers (sequence items must be [name, value] pairs).";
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

    /// <summary>The Fetch sorted-and-combined view over the state's
    /// list (set-cookie stays one entry per value). Rules live in
    /// FetchHeaderRules.</summary>
    private static List<KeyValuePair<string, string>> SortedHeaders(HeadersState state) =>
        FetchHeaderRules.SortAndCombine(state.Entries);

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
        if (IsDOMExceptionName(name))
        {
            var domCtor = GetGlobalPropStatic(ctx, "DOMException");
            if (domCtor != IntPtr.Zero && JSValueIsObject(ctx, domCtor))
            {
                var args = Marshal.AllocHGlobal(IntPtr.Size * 2);
                try
                {
                    Marshal.WriteIntPtr(args, MakeString(ctx, message));
                    Marshal.WriteIntPtr(args + IntPtr.Size, MakeString(ctx, name));
                    var err = JSObjectCallAsConstructor(ctx, domCtor, 2, args, out var ctorEx);
                    if (ctorEx == IntPtr.Zero && err != IntPtr.Zero) return err;
                }
                finally { Marshal.FreeHGlobal(args); }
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

    /// <summary>Fetch delete: validate (name, "") -- an invalid name
    /// throws -- then apply the guard: request/response guards keep
    /// their forbidden names, request-no-cors keeps names outside its
    /// safelist and privilege sets.</summary>
    private static IntPtr CallHeadersDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is { } state && count >= 1)
        {
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            switch (FetchHeaderRules.TryDelete(state.Guard, state.Entries, name))
            {
                case FetchHeaderRules.HeaderMutation.InvalidName:
                    exception = MakeNamedErrorStatic(ctx, "TypeError", $"headers: '{name}' is not a valid header name.");
                    break;
                case FetchHeaderRules.HeaderMutation.Immutable:
                    exception = MakeNamedErrorStatic(ctx, "TypeError", "headers: this Headers list is immutable.");
                    break;
            }
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHeadersGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        if (!FetchHeaderRules.IsHeaderName(name))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", $"headers: '{name}' is not a valid header name.");
            return JSValueMakeUndefined(ctx);
        }
        return FetchHeaderRules.GetCombined(state.Entries, name) is { } combined
            ? MakeString(ctx, combined) : JSValueMakeNull(ctx);
    }

    private static IntPtr CallHeadersHas(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is not { } state || count < 1) return JSValueMakeBoolean(ctx, false);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        if (!FetchHeaderRules.IsHeaderName(name))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", $"headers: '{name}' is not a valid header name.");
            return JSValueMakeUndefined(ctx);
        }
        return JSValueMakeBoolean(ctx, state.Entries.Any(h => h.Key == name.ToLowerInvariant()));
    }

    /// <summary>Fetch set: normalize, validate, apply the guard
    /// (request-no-cors tests the pair), then replace-first.</summary>
    private static IntPtr CallHeadersSet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (HeadersOf(thisObject) is { } state && count >= 2)
        {
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            var value = ToManagedString(ctx, ReadArg(arguments, 1));
            switch (FetchHeaderRules.TrySet(state.Guard, state.Entries, name, value))
            {
                case FetchHeaderRules.HeaderMutation.InvalidName:
                case FetchHeaderRules.HeaderMutation.InvalidValue:
                    exception = MakeNamedErrorStatic(ctx, "TypeError", "headers: invalid name or value.");
                    break;
                case FetchHeaderRules.HeaderMutation.Immutable:
                    exception = MakeNamedErrorStatic(ctx, "TypeError", "headers: this Headers list is immutable.");
                    break;
            }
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
        if (values == IntPtr.Zero || !IsFunctionValue(ctx, values)) return JSValueMakeUndefined(ctx);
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

    /// <summary>The body to consume for a Body-mixin call, with its
    /// live header list for MIME typing. A holder without a body
    /// consumes an empty body (Fetch §5.3: null body resolves with
    /// empty bytes); a non-holder yields null.</summary>
    private static BodyState? BodyOfThis(IntPtr thisObject, out DomBindings? bindings, out HeadersState? headers)
    {
        bindings = null;
        headers = null;
        if (RequestOf(thisObject) is { } request) { bindings = request.Bindings; headers = request.Headers; return request.Body ?? new BodyState([], "", "utf-8"); }
        if (ResponseOf(thisObject) is { } response) { bindings = response.Bindings; headers = response.Headers; return response.Body; }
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
        if (BodyOfThis(thisObject, out var bindings, out _) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, MakeString(ctx, TextDecoding.DecodeBytes(body.Bytes, body.Charset)));
    }

    private static IntPtr CallBodyArrayBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings, out _) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, bindings.MakeArrayBufferFromBytes(ctx, body.Bytes));
    }

    /// <summary>Fetch §5.3 bytes(): the body's bytes as a Uint8Array.</summary>
    private static IntPtr CallBodyBytes(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings, out _) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, bindings.MakeUint8Array(ctx, body.Bytes));
    }

    /// <summary>Fetch §5.3 blob(): the type comes from the live headers
    /// ("get the MIME type"), essence-lowercased — not from the
    /// extraction-time Content-Type, which an explicit init header may
    /// have overridden.</summary>
    private static IntPtr CallBodyBlob(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings, out var headers) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
        var reject = DisturbBody(ctx, body, out var ok);
        if (!ok) return reject;
        return ResolvePromiseWith(ctx, bindings.MakeBlobJsObject(body.Bytes, BlobTypeOf(headers)));
    }

    /// <summary>The live-headers MIME type for blob(): the Content-Type
    /// essence lowercased with parameters kept verbatim, or "" when
    /// absent (extraction failure reads as null).</summary>
    private static string BlobTypeOf(HeadersState? headers)
    {
        var raw = headers?.Entries.FirstOrDefault(h => h.Key == "content-type").Value;
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var cut = raw.IndexOf(';');
        return cut < 0 ? raw.Trim().ToLowerInvariant() : raw[..cut].Trim().ToLowerInvariant() + raw[cut..];
    }

    private static IntPtr CallBodyJson(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BodyOfThis(thisObject, out var bindings, out _) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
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
        if (BodyOfThis(thisObject, out var bindings, out _) is not { } body || bindings is null) return JSValueMakeUndefined(ctx);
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

    /// <summary>Copies every request field from a Request input (Fetch
    /// §5.4 "Set request to a new request with ..."). The header list
    /// is a copy; the body bytes are copied (whole-buffer bodies tee
    /// as a plain copy without streams).</summary>
    private static void CopyRequestState(RequestState state, RequestState source)
    {
        state.Url = source.Url;
        state.Method = source.Method;
        state.Headers.Entries.AddRange(source.Headers.Entries);
        state.Body = source.Body is { } sourceBody ? new BodyState(sourceBody.Bytes, sourceBody.ContentType, sourceBody.Charset) : null;
        state.Mode = source.Mode;
        state.Credentials = source.Credentials;
        state.Redirect = source.Redirect;
        state.Cache = source.Cache;
        state.Referrer = source.Referrer;
        state.ReferrerPolicy = source.ReferrerPolicy;
        state.Integrity = source.Integrity;
        state.Keepalive = source.Keepalive;
        state.Duplex = source.Duplex;
        state.Signal = source.Signal;
    }

    /// <summary>Seeds a request state from constructor/fetch input:
    /// a Request object (copied; disturbed bodies throw) or a URL
    /// string (resolved; credentials-bearing URLs throw per §5.4).
    /// Shared by the Request constructor and fetch() (row G1) so the
    /// two never diverge. Null means seeded; a string is the
    /// TypeError message.</summary>
    private static string? SeedRequestState(DomBindings bindings, IntPtr ctx, IntPtr input, RequestState state, out bool inputWasRequest)
    {
        inputWasRequest = false;
        if (RequestOf(input) is { } source)
        {
            if (source.Body?.Used == true) return "Request input body has already been consumed.";
            CopyRequestState(state, source);
            // Fetch §5.4: the copied guard follows the copied mode.
            if (state.Mode == "no-cors")
            {
                if (!FetchHeaderRules.IsCorsSafelistedMethod(state.Method))
                    return $"method '{state.Method}' is not allowed in mode 'no-cors'.";
                state.Headers.Guard = "request-no-cors";
            }
            inputWasRequest = true;
            return null;
        }
        var raw = ToManagedString(ctx, input);
        if (bindings.ResolveRequestUrl(raw) is not { } resolved)
            return "Request input URL does not resolve against the page URL.";
        if (UrlHasCredentials(resolved)) return "Request input URL includes credentials.";
        state.Url = resolved;
        return null;
    }

    private static bool UrlHasCredentials(string absoluteUrl) =>
        Uri.TryCreate(absoluteUrl, UriKind.Absolute, out var uri) && uri.UserInfo.Length > 0;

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
        // The evaluated factory always forwards its formals, so a
        // missing input arrives as undefined rather than count < 1
        // (explicit undefined did the same before the migration);
        // either way the standard rejects it with a TypeError, and
        // the Of() helpers below must never see a non-object.
        if (input == IntPtr.Zero || JSValueIsUndefined(ctx, input) || JSValueIsNull(ctx, input))
        {
            exception = bindings.MakeNamedError("TypeError", "Request requires an input URL or Request.");
            return JSValueMakeUndefined(ctx);
        }
        if (SeedRequestState(bindings, ctx, input, state, out var inputWasRequest) is { } seedError)
        {
            exception = bindings.MakeNamedError("TypeError", seedError);
            return JSValueMakeUndefined(ctx);
        }
        var init = count >= 2 ? ReadArg(arguments, 1) : IntPtr.Zero;
        if (init != IntPtr.Zero && !JSValueIsUndefined(ctx, init) && !JSValueIsNull(ctx, init)
            && bindings.ApplyRequestInit(ctx, init, state, inputWasRequest) is { } error)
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

    /// <summary>Fetch §5.5 "initialize a response": parses a
    /// ResponseInit into status, statusText and a filled
    /// response-guard header list. Null means done; a string is the
    /// failure message, with rangeError selecting RangeError over
    /// TypeError. Shared by the constructor and Response.json().</summary>
    private static string? ParseResponseInit(IntPtr ctx, DomBindings bindings, IntPtr init, HeadersState headers, out int status, out string statusText, out bool rangeError)
    {
        status = 200;
        statusText = "";
        rangeError = false;
        if (init == IntPtr.Zero || JSValueIsUndefined(ctx, init) || JSValueIsNull(ctx, init)) return null;
        if (!JSValueIsObject(ctx, init)) return "Response init must be an object.";
        var statusProp = GetNamedProp(ctx, init, "status");
        if (statusProp != IntPtr.Zero && !JSValueIsUndefined(ctx, statusProp) && !JSValueIsNull(ctx, statusProp))
            status = (int)JSValueToNumber(ctx, statusProp, out _);
        var statusTextProp = GetNamedProp(ctx, init, "statusText");
        if (statusTextProp != IntPtr.Zero && !JSValueIsUndefined(ctx, statusTextProp) && !JSValueIsNull(ctx, statusTextProp))
            statusText = ToManagedString(ctx, statusTextProp);
        var headersProp = GetNamedProp(ctx, init, "headers");
        if (headersProp != IntPtr.Zero && !JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp)
            && FillHeaders(ctx, headersProp, headers) is { } headersError)
            return headersError;
        if (status is < 200 or > 599)
        {
            rangeError = true;
            return "Response status must be in the range 200 to 599.";
        }
        // Reason-phrase = HTAB / SP / VCHAR / obs-text: only CTLs
        // other than HTAB, DEL, and chars above U+00FF throw
        // (surface 2 row F2; the bridge used to reject obs-text and
        // redundantly DEL).
        if (statusText.Any(c => c is < ' ' and not '\t' || c is '\x7f' || c > 'ÿ'))
            return "Response statusText is not a valid reason phrase.";
        return null;
    }

    /// <summary>Fetch §5.5 Response.json(data, init): the realm's
    /// JSON.stringify serializes data (its throw propagates
    /// synchronously; an undefined result is a TypeError per Infra
    /// serialize), the UTF-8 bytes become the body, init applies as
    /// usual, and Content-Type defaults to application/json. A
    /// null-body status with this always-present body throws.</summary>
    private IntPtr ResponseStaticJson(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        var data = args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx);
        var json = GetGlobalPropStatic(ctx, "JSON");
        var stringify = GetNamedProp(ctx, json, "stringify");
        IntPtr text;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, data);
            text = JSObjectCallAsFunction(ctx, stringify, json, 1, buffer, out var stringifyEx);
            if (stringifyEx != IntPtr.Zero)
            {
                pendingHostException = stringifyEx;
                return JSValueMakeUndefined(ctx);
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        if (text == IntPtr.Zero || JSValueIsUndefined(ctx, text))
        {
            pendingHostException = MakeNamedError("TypeError", "Response.json data cannot be serialized to JSON.");
            return JSValueMakeUndefined(ctx);
        }
        var init = args.Length >= 2 ? args[1] : IntPtr.Zero;
        var headers = new HeadersState("response");
        if (ParseResponseInit(ctx, this, init, headers, out var status, out var statusText, out var rangeError) is { } initError)
        {
            pendingHostException = MakeNamedError(rangeError ? "RangeError" : "TypeError", initError);
            return JSValueMakeUndefined(ctx);
        }
        if (status is 101 or 103 or 204 or 205 or 304)
        {
            pendingHostException = MakeNamedError("TypeError", "A null-body status cannot carry a body.");
            return JSValueMakeUndefined(ctx);
        }
        var state = new ResponseState(this)
        {
            Status = status,
            StatusText = statusText,
            Body = new BodyState(System.Text.Encoding.UTF8.GetBytes(ToManagedString(ctx, text)), "application/json"),
        };
        if (!headers.Entries.Any(h => h.Key == "content-type"))
            headers.Entries.Add(new("content-type", "application/json"));
        state.Headers = headers;
        return MakeResponseObject(state);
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
        var headers = new HeadersState("response");
        if (ParseResponseInit(ctx, bindings, init, headers, out var status, out var statusText, out var rangeError) is { } initError)
        {
            exception = bindings.MakeNamedError(rangeError ? "RangeError" : "TypeError", initError);
            return JSValueMakeUndefined(ctx);
        }
        if (status is 101 or 103 or 204 or 205 or 304 && hasBody)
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

    /// <summary>Fetch §5.4 referrer getter: "no-referrer" reads as
    /// the empty string, "client" as "about:client", otherwise the
    /// stored (same-origin) URL serialized.</summary>
    private static IntPtr GetRequestReferrer(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req) return MakeString(ctx, req.Referrer is "no-referrer" ? "" : req.Referrer is "client" ? "about:client" : req.Referrer);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRequestReferrerPolicy(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "referrerPolicy", out exception, r => r.ReferrerPolicy, _ => "");

    private static IntPtr GetRequestDestination(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // Script-created requests are never navigation-driven; the
        // destination stays the default empty string (surface 4 owns
        // subresource destinations).
        if (RequestOf(obj) is not null) return MakeString(ctx, "");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRequestIsReloadNavigation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is not null) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRequestIsHistoryNavigation(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is not null) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetRequestIntegrity(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        PropString(ctx, obj, "integrity", out exception, r => r.Integrity, _ => "");

    private static IntPtr GetRequestKeepalive(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is { } req) return JSValueMakeBoolean(ctx, req.Keepalive);
        return JSValueMakeBoolean(ctx, false);
    }

    /// <summary>Fetch §5.4: the duplex getter unconditionally
    /// returns "half".</summary>
    private static IntPtr GetRequestDuplex(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (RequestOf(obj) is not null) return MakeString(ctx, "half");
        return JSValueMakeUndefined(ctx);
    }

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
            ReferrerPolicy = source.ReferrerPolicy,
            Integrity = source.Integrity,
            Keepalive = source.Keepalive,
            Duplex = source.Duplex,
            Signal = source.Signal,
        };
        copy.Headers.Guard = source.Headers.Guard;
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
        copy.Headers.Guard = source.Headers.Guard;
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
        // Fetch §5.5 creates the redirect response with the immutable
        // guard (surface 2 row F5): the Location is readable but the
        // list is not script-mutable. The direct list add below is
        // construction, not a Headers-method mutation.
        state.Headers = new HeadersState("immutable");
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

    /// <summary>Fetch §5.4 referrer processing: "" → "no-referrer";
    /// "about:client" or a cross-origin URL → "client"; a same-origin
    /// URL (against the page URL) is stored serialized; parse
    /// failure → null (the caller throws a TypeError).</summary>
    private string? ProcessReferrer(string referrer)
    {
        if (referrer == "") return "no-referrer";
        if (referrer == "about:client") return "client";
        if (ResolveRequestUrl(referrer) is not { } resolved) return null;
        if (navigation?.CurrentUrl is { } baseUrl
            && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri)
            && Uri.TryCreate(resolved, UriKind.Absolute, out var parsed)
            && parsed.Scheme.Equals(baseUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && parsed.Host.Equals(baseUri.Host, StringComparison.OrdinalIgnoreCase)
            && parsed.Port == baseUri.Port)
            return parsed.AbsoluteUri;
        return "client";
    }

    /// <summary>Applies a RequestInit dictionary onto a request
    /// state (a fresh construction or a fetch() override). Returns
    /// the failure message, if any. Accepted-but-unimplemented
    /// members (cache, keepalive, duplex) are recorded and ignored —
    /// the transport behind them is a plain network fetch with no
    /// cache, no referrer emission and no streaming. Referrer and
    /// referrer policy ARE processed per §5.4 (observable through
    /// the getters) though nothing is emitted on the wire. Rejected
    /// members fail closed: a non-empty integrity (nothing verifies
    /// it) and window (must be null). A no-cors mode constrains the
    /// method to CORS-safelisted and the guard to request-no-cors
    /// (surface 3).</summary>
    private string? ApplyRequestInit(IntPtr ctx, IntPtr init, RequestState state, bool inputWasRequest)
    {
        // Fetch §5.4: a non-empty init on a Request input resets the
        // referrer to "client" and the policy to "" unconditionally,
        // before the init members below override them individually
        // (service-worker redirect sanitising; origin/URL-list
        // have no bridge observable and stay).
        var initNonEmpty = new[] { "method", "headers", "body", "referrer", "referrerPolicy", "mode",
            "credentials", "cache", "redirect", "integrity", "keepalive", "signal", "duplex", "priority", "window" }
            .Any(n => GetNamedProp(ctx, init, n) is { } p && p != IntPtr.Zero && !JSValueIsUndefined(ctx, p));
        if (inputWasRequest && initNonEmpty)
        {
            state.Referrer = "client";
            state.ReferrerPolicy = "";
        }
        var methodProp = GetNamedProp(ctx, init, "method");
        if (methodProp != IntPtr.Zero && !JSValueIsUndefined(ctx, methodProp) && !JSValueIsNull(ctx, methodProp))
        {
            var method = NormalizeFetchMethod(ToManagedString(ctx, methodProp));
            if (!FetchHeaderRules.IsHeaderName(method) || FetchHeaderRules.IsForbiddenMethod(method))
                return $"method '{method}' is forbidden.";
            state.Method = method;
        }
        var headersProp = GetNamedProp(ctx, init, "headers");
        if (headersProp != IntPtr.Zero && !JSValueIsUndefined(ctx, headersProp) && !JSValueIsNull(ctx, headersProp))
        {
            if (HeadersOf(headersProp) is { } source)
            {
                // A Headers init fills through the target guard, as the
                // standard's fill prescribes (forbidden names drop out).
                state.Headers.Entries.Clear();
                foreach (var entry in FetchHeaderRules.SortAndCombine(source.Entries))
                    if (AppendHeader(state.Headers, entry.Key, entry.Value) is { } copyError) return copyError;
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
        // Fetch §5.4: a missing, null or undefined init body keeps any
        // copied input body — no init shape clears it (the old code
        // cleared on any missing member, since a missing property
        // still reads as a non-zero undefined value). The GET/HEAD
        // bar covers init AND copied bodies alike.
        if (state.Body is not null && state.Method is "GET" or "HEAD")
            return $"method '{state.Method}' cannot carry a body.";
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
        if (state.Cache == "only-if-cached" && state.Mode != "same-origin")
            return "cache 'only-if-cached' requires mode 'same-origin'.";
        var referrerProp = GetNamedProp(ctx, init, "referrer");
        if (referrerProp != IntPtr.Zero && !JSValueIsUndefined(ctx, referrerProp) && !JSValueIsNull(ctx, referrerProp))
        {
            if (ProcessReferrer(ToManagedString(ctx, referrerProp)) is not { } referrer)
                return "referrer (does not resolve against the page URL).";
            state.Referrer = referrer;
        }
        var referrerPolicyProp = GetNamedProp(ctx, init, "referrerPolicy");
        if (referrerPolicyProp != IntPtr.Zero && !JSValueIsUndefined(ctx, referrerPolicyProp) && !JSValueIsNull(ctx, referrerPolicyProp))
        {
            var policy = ToManagedString(ctx, referrerPolicyProp);
            if (Array.IndexOf(ValidReferrerPolicies, policy) < 0) return $"referrerPolicy '{policy}'.";
            state.ReferrerPolicy = policy;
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
        // Fetch §5.4: a no-cors request keeps a CORS-safelisted
        // method and request-no-cors headers only. The guard
        // switches, and a non-empty init re-fills the copied headers
        // through it (each pair re-tested, as the standard's fill
        // prescribes); with an empty init the copied entries stand
        // as previously sanitised.
        if (state.Mode == "no-cors")
        {
            if (!FetchHeaderRules.IsCorsSafelistedMethod(state.Method))
                return $"method '{state.Method}' is not allowed in mode 'no-cors'.";
            state.Headers.Guard = "request-no-cors";
            if (initNonEmpty)
            {
                var copied = state.Headers.Entries.ToList();
                state.Headers.Entries.Clear();
                foreach (var entry in copied)
                    if (AppendHeader(state.Headers, entry.Key, entry.Value) is { } sanitizeError) return sanitizeError;
            }
        }
        return null;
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
            ("delete", callFormDataDelete, 0),
            ("entries", callFormDataEntries, 0),
            ("keys", callFormDataKeys, 0),
            ("values", callFormDataValues, 0)
        ]);
        SetGlobal("__nctMakeXhr", MakeHostFunction("makeXhr"));
        SetGlobal("__nctMakeFormData", MakeHostFunction("makeFormData"));
        var xhrCtor = EvaluateFunction("(function XMLHttpRequest() { return __nctMakeXhr(); })");
        SetXhrConstants(xhrCtor);
        SetGlobal("XMLHttpRequest", xhrCtor);
        var formDataCtor = EvaluateFunction("(function FormData(form, submitter) { var o = __nctMakeFormData(form, submitter); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var formDataProto = ClassProtoOf(formDataClass);
        SetProp(formDataCtor, "prototype", formDataProto);
        SetProp(formDataProto, "constructor", formDataCtor);
        SetGlobal("FormData", formDataCtor);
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

    private IntPtr MakeFormDataObject(IntPtr ctx) => MakeFormDataObject(new FormDataState());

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
        if (IsFunctionValue(ctx, value)) { JSValueProtect(ctx, value); state.Handlers[key] = value; }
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
        if (!JSValueIsObject(ctx, fn)) return JSValueMakeUndefined(ctx);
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
        var url = ToManagedString(ctx, ReadArg(arguments, 1));
        // F1: open() parses the URL against the document URL and
        // throws SyntaxError when it fails (the failure.html XHR
        // class), matching the Fetch Request constructor's gate.
        if (UrlState.TryParse(url, state.Bindings.navigation?.CurrentUrl) is null)
        {
            // A DOMException, not the JS SyntaxError constructor:
            // assert_throws_dom requires the code (SYNTAX_ERR).
            exception = MakeCssomDOMException(ctx, "SyntaxError", $"XHR open requires a valid URL: {url}.");
            return JSValueMakeUndefined(ctx);
        }
        state.Url = url;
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
        // Forbidden request-headers are silently ignored, as with the
        // Fetch request guard (name and value).
        if (FetchHeaderRules.IsForbiddenRequestHeader(name, FetchHeaderRules.NormalizeHeaderValue(value))) return JSValueMakeUndefined(ctx);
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
        // XHR serializes the Fetch sort-and-combined list, minus the
        // forbidden response-header names.
        var text = string.Concat(FetchHeaderRules.SortAndCombine(state.ResponseHeaders)
            .Where(h => !FetchHeaderRules.IsForbiddenResponseHeaderName(h.Key))
            .Select(h => $"{h.Key}: {h.Value}\r\n"));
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
        if (IsFunctionValue(ctx, value)) { JSValueProtect(ctx, value); state.UploadHandlers[key] = value; }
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
        if (!JSValueIsObject(ctx, fn)) return JSValueMakeUndefined(ctx);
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
                if (toString != IntPtr.Zero && IsFunctionValue(context, toString))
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

    private static void FormDataAdd(FormDataHolder holder, IntPtr ctx, IntPtr nameValue, IntPtr valueValue, IntPtr fileNameValue, bool replace, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var blob = BlobOf(ctx, valueValue);
        // G6: the filename option is Blob-only (append/set with
        // a string or other platform object plus a filename
        // throws TypeError; the entry is not added).
        if (blob is null && fileNameValue != IntPtr.Zero && !JSValueIsUndefined(ctx, fileNameValue))
        {
            exception = holder.Bindings.MakeNamedError("TypeError", "The filename option can only be used with a Blob value.");
            return;
        }
        var state = holder.State;
        var name = ToManagedString(ctx, nameValue);
        if (replace) state.Entries.RemoveAll(e => e.Name == name);
        var entry = new FormDataEntry { Name = name };
        if (blob is not null)
        {
            entry.Blob = blob;
            // An omitted filename defaults to the File's own name,
            // else "blob" (F3: the punctuation file's quoted/CR
            // filenames must survive append into multipart).
            entry.FileName = fileNameValue != IntPtr.Zero && !JSValueIsUndefined(ctx, fileNameValue) ? ToManagedString(ctx, fileNameValue) : blob.Name ?? "blob";
        }
        else entry.Text = ToManagedString(ctx, valueValue);
        state.Entries.Add(entry);
    }

    private static IntPtr CallFormDataAppend(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is { } holder && count >= 2)
            FormDataAdd(holder, ctx, ReadArg(arguments, 0), ReadArg(arguments, 1), count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero, replace: false, out exception);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFormDataSet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is { } holder && count >= 2)
            FormDataAdd(holder, ctx, ReadArg(arguments, 0), ReadArg(arguments, 1), count >= 3 ? ReadArg(arguments, 2) : IntPtr.Zero, replace: true, out exception);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallFormDataGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var entry = holder.State.Entries.FirstOrDefault(e => e.Name == name);
        if (entry is null) return JSValueMakeNull(ctx);
        return holder.Bindings.EntryValueToJs(ctx, entry);
    }

    private static IntPtr CallFormDataGetAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (FormDataHolderOf(thisObject) is not { } holder || count < 1) return JSValueMakeUndefined(ctx);
        var name = ToManagedString(ctx, ReadArg(arguments, 0));
        var values = holder.State.Entries.Where(e => e.Name == name)
            .Select(e => holder.Bindings.EntryValueToJs(ctx, e))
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
    /// parts as form fields, Blob parts as file fields (F3: names
    /// and filenames escape CR, LF, and DQUOTE per the multipart
    /// rules; text values normalize line breaks to CRLF).</summary>
    private static string EscapeMultipartName(string value) =>
        value.Replace("\r", "%0D").Replace("\n", "%0A").Replace("\"", "%22");

    private static string NormalizeMultipartValue(string value)
    {
        if (value.AsSpan().IndexOfAny(['\r', '\n']) < 0) return value;
        var out_ = new System.Text.StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\r') { out_.Append("\r\n"); if (i + 1 < value.Length && value[i + 1] == '\n') i++; }
            else if (c == '\n') out_.Append("\r\n");
            else out_.Append(c);
        }
        return out_.ToString();
    }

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
                Write($"Content-Disposition: form-data; name=\"{EscapeMultipartName(entry.Name)}\"; filename=\"{EscapeMultipartName(entry.FileName ?? "blob")}\"\r\n");
                Write($"Content-Type: {(blob.Type.Length > 0 ? blob.Type : "application/octet-stream")}\r\n\r\n");
                ms.Write(blob.Data, 0, blob.Data.Length);
                Write("\r\n");
            }
            else
            {
                Write($"Content-Disposition: form-data; name=\"{EscapeMultipartName(entry.Name)}\"\r\n\r\n{NormalizeMultipartValue(entry.Text ?? "")}\r\n");
            }
        }
        Write($"--{boundary}--\r\n");
        return (ms.ToArray(), $"multipart/form-data; boundary={boundary}");
    }
}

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

    // ---- Font Loading API (FontFace + document.fonts, section 110) ----

    private static FontFaceState? FontFaceOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : (GCHandle.FromIntPtr(priv).Target as FontFaceHolder)?.State;
    }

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
        // Evaluated factory (Event/Blob shape): JSObjectMakeConstructor
        // objects report typeof 'object' on this build (section 83).
        // The MakeConstructor object below only donates its .prototype.
        fontFaceCtorObject = JSObjectMakeConstructor(context, fontFaceClass, constructFontFace);
        var fontFaceFunc = EvaluateFunction("(function FontFace(family, source, descriptors = undefined) { if (!new.target) throw new TypeError(\"Constructor FontFace requires 'new' operator.\"); var o = __nctMakeFontFace(family, source, descriptors); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        SetGlobal("__nctMakeFontFace", MakeHostFunction("makeCtor.FontFace", new CtorTarget(fontFaceFunc, constructFontFace)));
        MigrateCtorToFactory(ref fontFaceCtorObject, fontFaceFunc, "FontFace", []);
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
        if (values == IntPtr.Zero || !IsFunctionValue(context, values)) return JSValueMakeUndefined(context);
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
}

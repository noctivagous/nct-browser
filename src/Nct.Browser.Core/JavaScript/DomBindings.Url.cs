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
        // MSE 3.15.1: MediaSource object URLs mint from the media registry.
        if (args.Length >= 1 && MediaStateOf(args[0]) is MediaSourceState)
        {
            var minted = MediaCreateObjectUrl(ctx, args, out _);
            if (minted != IntPtr.Zero) return minted;
        }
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
        if (args.Length >= 1 && ToManagedString(ctx, args[0]) is { } url)
        {
            MediaRevokeObjectUrl(url);
            blobUrls?.Revoke(url);
        }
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
}

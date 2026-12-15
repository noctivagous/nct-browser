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

    // ---- Web Storage (localStorage / sessionStorage) --------------------

    private static StorageHolder? StorageHolderOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return null;
        // The class prototype object of a callback class carries
        // non-handle bits in its private slot on this
        // JavaScriptCore build: resolving them as a GCHandle
        // throws, and an exception escaping a JSC callback is
        // process-fatal (measured: reading the Storage prototype
        // length getter with the class prototype as receiver
        // killed the host). The lookup therefore fails soft to
        // "not a storage object" -- the same fail-soft the
        // codebase's Of() call sites apply around their lookups.
        try { return GCHandle.FromIntPtr(priv).Target as StorageHolder; }
        catch (Exception) { return null; }
    }

    private void InstallStorage()
    {
        if (storage is null && sessionStorage is null) return;
        if (storageClass == IntPtr.Zero) storageClass = CreateStorageClass();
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
        InstallOnStorageHandler();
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
        var state = new EventState
        {
            Type = "storage", Kind = "StorageEvent", TargetNode = document.DocumentNode, CurrentNode = document.DocumentNode, Bindings = this,
            StorageKey = mutation.Key, StorageOldValue = mutation.OldValue, StorageNewValue = mutation.NewValue, StorageUrl = url,
            StorageAreaValue = isSession ? sessionStorageObject : localStorageObject,
        };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, storageEventClass, GCHandle.ToIntPtr(handle));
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

    /// <summary>Section 280: the CSSStyleDeclaration interface
    /// object. Until this section there was no such global at
    /// all: element.style objects worked (the NctStyle class
    /// serves the method surface through its property callback),
    /// but window.CSSStyleDeclaration was undefined, so any page
    /// reading CSSStyleDeclaration.prototype -- feature probes,
    /// and Tom's Hardware's integrity check, whose failure
    /// replaced that page's whole document with an error-report
    /// iframe -- threw or failed its check. The install follows
    /// the Storage pattern (MakeInterface + AdoptClassPrototype):
    /// the style class's own prototype becomes
    /// CSSStyleDeclaration.prototype, carrying the five methods
    /// as the same cached shim functions the class callback
    /// serves (identity holds across both reads) and the four
    /// structural accessors, brand-checked like Storage.length.
    /// Chrome 158's prototype own-names: cssText, length,
    /// parentRule, cssFloat, getPropertyPriority,
    /// getPropertyValue, item, removeProperty, setProperty,
    /// constructor.</summary>
    private void InstallCssStyleDeclarationInterface()
    {
        if (styleClass == IntPtr.Zero) styleClass = CreateStyleClass();
        var objectProto = EvaluateFunction("(Object.prototype)");
        MakeInterface("CSSStyleDeclaration", IntPtr.Zero, InterfaceKind.Illegal);
        var declarationPrototype = AdoptClassPrototype(styleClass, "CSSStyleDeclaration", objectProto);
        DefineSymbolProperty(declarationPrototype, "Symbol.toStringTag", MakeString(context, "CSSStyleDeclaration"), writable: false, enumerable: false);
        foreach (var methodName in new[] { "getPropertyValue", "getPropertyPriority", "setProperty", "removeProperty", "item" })
            DefinePrototypeValue(declarationPrototype, methodName, GetStyleMethodFn(methodName));
        DefinePrototypeAccessor(declarationPrototype, "cssText", MakeHostFunction("styleCssTextGet"), MakeHostFunction("styleCssTextSet"));
        DefinePrototypeAccessor(declarationPrototype, "length", MakeHostFunction("styleLengthGet"));
        DefinePrototypeAccessor(declarationPrototype, "parentRule", MakeHostFunction("styleParentRuleGet"));
        DefinePrototypeAccessor(declarationPrototype, "cssFloat", MakeHostFunction("styleCssFloatGet"), MakeHostFunction("styleCssFloatSet"));
    }

    private Target? StyleTargetOf(IntPtr thisObject, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // T1 brand gate: TargetOf on a class-prototype receiver reads
        // non-GCHandle private bits and terminates the process before
        // any null check can run; identity first, TypeError after.
        var target = StyleWrapperTargetOf(thisObject);
        if (target is null) exception = MakeNamedError("TypeError", "Illegal invocation");
        return target;
    }

    private IntPtr StyleCssTextGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var target = StyleTargetOf(thisObject, out exception);
        return target is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, target.Node.GetAttribute("style") ?? "");
    }

    private IntPtr StyleCssTextSet(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        var target = StyleTargetOf(thisObject, out exception);
        if (target is null) return JSValueMakeUndefined(ctx);
        var text = args.Length > 0 ? ToManagedString(ctx, args[0]) : "";
        target.Bindings.DocOf(target).SetAttribute(target.Node, "style", text);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr StyleLengthGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var target = StyleTargetOf(thisObject, out exception);
        return target is null ? JSValueMakeUndefined(ctx) : JSValueMakeNumber(ctx, ParseDeclarations(target.Node.GetAttribute("style")).Count);
    }

    private IntPtr StyleParentRuleGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var target = StyleTargetOf(thisObject, out exception);
        return target is null ? JSValueMakeUndefined(ctx) : JSValueMakeNull(ctx);
    }

    private IntPtr StyleCssFloatGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        var target = StyleTargetOf(thisObject, out exception);
        if (target is null) return JSValueMakeUndefined(ctx);
        var (declarations, index) = StyleDeclarationOf(target, "float");
        return MakeString(ctx, index >= 0 ? StripImportant(declarations[index].Value) : "");
    }

    private IntPtr StyleCssFloatSet(IntPtr ctx, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        var target = StyleTargetOf(thisObject, out exception);
        if (target is null) return JSValueMakeUndefined(ctx);
        var text = args.Length > 0 ? ToManagedString(ctx, args[0]).Trim() : "";
        var (declarations, index) = StyleDeclarationOf(target, "float");
        if (index >= 0) declarations.RemoveAt(index);
        if (text.Length > 0) declarations.Add(("float", text));
        WriteStyleDeclarations(target, declarations);
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Section 272: the Storage interface object. Until
    /// this section the two storage objects were bare class
    /// instances: no window.Storage global existed (feature
    /// detection threw ReferenceError), instanceof failed, and
    /// Object.prototype.toString read the JSC class name
    /// ("[object NctStorage]"). The install follows the house
    /// pattern (MakeInterface + AdoptClassPrototype, the
    /// CSSStyleSheet shape): the constructor is the
    /// illegal-constructor shell, and the storage class's own
    /// prototype becomes Storage.prototype, carrying the five
    /// operations (the same cached function objects the class
    /// callback serves, so identity holds across both reads), the
    /// length accessor (brand-checked: reading it on the prototype
    /// itself is an illegal invocation, as Chrome measures) and
    /// the @@toStringTag.</summary>
    private void InstallStorageInterface()
    {
        if (storageClass == IntPtr.Zero) storageClass = CreateStorageClass();
        var objectProto = EvaluateFunction("(Object.prototype)");
        MakeInterface("Storage", IntPtr.Zero, InterfaceKind.Illegal);
        storagePrototype = AdoptClassPrototype(storageClass, "Storage", objectProto);
        DefineSymbolProperty(storagePrototype, "Symbol.toStringTag", MakeString(context, "Storage"), writable: false, enumerable: false);
        foreach (var methodName in new[] { "getItem", "setItem", "removeItem", "clear", "key" })
            DefinePrototypeValue(storagePrototype, methodName, StorageMethod(methodName));
        DefinePrototypeAccessor(storagePrototype, "length", MakeHostFunction("storageLengthGet"));
    }

    /// <summary>window.onstorage as a global accessor backed by
    /// the window handler registry (the onunhandledrejection
    /// pattern): the setter registers into the same listener list
    /// DispatchStorageEvent delivers to, so the handler property
    /// and addEventListener fire together, in registration
    /// order.</summary>
    private void InstallOnStorageHandler()
    {
        if (GetGlobalProp("__nctGetWindowHandler") == IntPtr.Zero)
        {
            SetGlobal("__nctGetWindowHandler", MakeHostFunction("windowHandlerGet"));
            SetGlobal("__nctSetWindowHandler", MakeHostFunction("windowHandlerSet"));
        }
        var source = JSStringCreateWithUTF8CString(
            "Object.defineProperty(globalThis, 'onstorage', { get: function () { return __nctGetWindowHandler('storage'); }, set: function (f) { __nctSetWindowHandler('storage', f); }, configurable: true, enumerable: true })");
        try { JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out _); }
        finally { JSStringRelease(source); }
    }

    /// <summary>Defines a WebIDL-shaped data property (writable,
    /// enumerable, configurable) on an interface prototype, via a
    /// descriptor object and Object.defineProperty (the canvas
    /// style accessor's construction, generalized).</summary>
    private void DefinePrototypeValue(IntPtr obj, string name, IntPtr value)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "value", value);
        SetProp(descriptor, "writable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        CallDefineProperty(obj, name, descriptor);
    }

    /// <summary>Defines a WebIDL-shaped accessor property (get
    /// only, enumerable, configurable) on an interface
    /// prototype.</summary>
    private void DefinePrototypeAccessor(IntPtr obj, string name, IntPtr getter)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", getter);
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        CallDefineProperty(obj, name, descriptor);
    }

    /// <summary>The get+set form of DefinePrototypeAccessor
    /// (CSSStyleDeclaration's cssText and cssFloat, section
    /// 280).</summary>
    private void DefinePrototypeAccessor(IntPtr obj, string name, IntPtr getter, IntPtr setter)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", getter);
        SetProp(descriptor, "set", setter);
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        CallDefineProperty(obj, name, descriptor);
    }

    private void CallDefineProperty(IntPtr obj, string name, IntPtr descriptor)
    {
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, obj);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    /// <summary>The Storage.prototype length getter: the receiver
    /// is branded (a read on the prototype itself, or any foreign
    /// receiver, is an illegal invocation), then the count of the
    /// receiver's own document's area.</summary>
    private IntPtr StorageLengthGet(IntPtr ctx, IntPtr thisObject, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // Callback-class prototypes can have non-GCHandle private bits.
        // Check identity before reading that slot; dereferencing arbitrary
        // bits as a GCHandle can terminate the process, not throw.
        if (thisObject != localStorageObject && thisObject != sessionStorageObject)
        { exception = MakeNamedError("TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        var holder = StorageHolderOf(thisObject);
        if (holder is null) { exception = MakeNamedError("TypeError", "Illegal invocation"); return JSValueMakeUndefined(ctx); }
        if (StorageOrigin(holder.Bindings) is not { } origin) { exception = MakeStorageError("SecurityError", "storage is not available for this document's origin."); return JSValueMakeUndefined(ctx); }
        return JSValueMakeNumber(ctx, holder.Store.Count(origin));
    }

    /// <summary>Builds a storage error as a real DOMException
    /// (name, legacy code and instanceof all as Chrome measures:
    /// SecurityError 18, QuotaExceededError 22), through the
    /// realm's DOMException constructor; falls back to the
    /// Error-plus-name shape if the constructor is somehow
    /// absent. Storage is the measured exception to the house
    /// MakeNamedError convention: the census (section 272) found
    /// pages can observe the difference, and the DOMException
    /// machinery already exists in the realm.</summary>
    private IntPtr MakeStorageError(string name, string message)
    {
        var ctor = GetGlobalProp("DOMException");
        if (ctor != IntPtr.Zero && JSValueIsObject(context, ctor))
        {
            var buffer = Marshal.AllocHGlobal(IntPtr.Size * 2);
            try
            {
                Marshal.WriteIntPtr(buffer, 0, MakeString(context, message));
                Marshal.WriteIntPtr(buffer, IntPtr.Size, MakeString(context, name));
                var err = JSObjectCallAsConstructor(context, ctor, 2, buffer, out var ctorEx);
                if (ctorEx == IntPtr.Zero && err != IntPtr.Zero) return err;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return MakeNamedError(name, message);
    }

    private IntPtr StorageArityError(string method, int required, int present) =>
        MakeNamedError("TypeError", $"Failed to execute '{method}' on 'Storage': {required} argument{(required == 1 ? "" : "s")} required, but only {present} present.");

    private bool IsSymbolValue(IntPtr ctx, IntPtr value)
    {
        if (symbolCheckHelper == IntPtr.Zero)
            symbolCheckHelper = EvaluateFunction("((function (v) { return typeof v === 'symbol'; }))");
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, value);
            var result = JSObjectCallAsFunction(ctx, symbolCheckHelper, JSContextGetGlobalObject(ctx), 1, buffer, out _);
            return result != IntPtr.Zero && JSValueToBoolean(ctx, result);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>The WebIDL DOMString conversion for a Storage
    /// argument: a Symbol is a TypeError (Chrome's message), any
    /// other value converts with the usual ToString, and a
    /// throwing toString propagates exactly. Returns null with
    /// exception set on failure.</summary>
    private string? StorageConvertArg(IntPtr ctx, IntPtr value, string method, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (IsSymbolValue(ctx, value))
        {
            exception = MakeNamedError("TypeError", $"Failed to execute '{method}' on 'Storage': Cannot convert a Symbol value to a string");
            return null;
        }
        var converted = ToManagedStringEx(ctx, value, out exception);
        return exception != IntPtr.Zero ? null : converted;
    }

    private static string? InitNullableString(IntPtr ctx, IntPtr init, string name)
    {
        var value = GetNamedProp(ctx, init, name);
        return value == IntPtr.Zero || JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value) ? null : ToManagedString(ctx, value);
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] StorageEventValues() =>
    [
        .. EventValues(),
        ("key", getStorageEventKey, null, 2),
        ("oldValue", getStorageEventOldValue, null, 2),
        ("newValue", getStorageEventNewValue, null, 2),
        ("url", getStorageEventUrl, null, 2),
        ("storageArea", getStorageEventStorageArea, null, 2),
    ];

    private static IntPtr GetStorageEventKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return EventStateOf(obj)?.StorageKey is { } v ? MakeString(ctx, v) : JSValueMakeNull(ctx); }

    private static IntPtr GetStorageEventOldValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return EventStateOf(obj)?.StorageOldValue is { } v ? MakeString(ctx, v) : JSValueMakeNull(ctx); }

    private static IntPtr GetStorageEventNewValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return EventStateOf(obj)?.StorageNewValue is { } v ? MakeString(ctx, v) : JSValueMakeNull(ctx); }

    private static IntPtr GetStorageEventUrl(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; return MakeString(ctx, EventStateOf(obj)?.StorageUrl ?? ""); }

    private static IntPtr GetStorageEventStorageArea(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) { exception = IntPtr.Zero; var area = EventStateOf(obj)?.StorageAreaValue ?? IntPtr.Zero; return area == IntPtr.Zero ? JSValueMakeNull(ctx) : area; }

    private IntPtr CreateStorageClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8("Storage"),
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
            if (StorageOrigin(bindings) is not { } origin) { exception = bindings.MakeStorageError("SecurityError", "storage is not available for this document's origin."); return JSValueMakeUndefined(ctx); }
            return JSValueMakeNumber(ctx, holder.Store.Count(origin));
        }
        if (IsStorageMethod(name)) return bindings.StorageMethod(name);
        if (StorageOrigin(bindings) is not { } o) return JSValueMakeUndefined(ctx);
        if (holder.Store.GetItem(o, name) is { } value) return MakeString(ctx, value);
        // Not a stored key: return no value and let the prototype
        // chain answer (constructor, and Object.prototype's
        // members) -- the chain now reaches Storage.prototype,
        // adopted by the storage class in InstallStorageInterface.
        return IntPtr.Zero;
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
        if (StorageOrigin(bindings) is not { } origin) { exception = bindings.MakeStorageError("SecurityError", "storage is not available for this document's origin."); return true; }
        var name = FromName(propertyName);
        // 'length' is the interface's readonly attribute: an
        // assignment to it stores nothing (Chrome's measured
        // behaviour, with or without a 'length' key in the area).
        if (name == "length") return true;
        var converted = bindings.StorageConvertArg(ctx, value, "setItem", out var convertEx);
        if (convertEx != IntPtr.Zero) { exception = convertEx; return true; }
        try { holder.Store.SetItem(origin, name, converted!, bindings); }
        catch (WebStorageQuotaException) { exception = bindings.MakeStorageError("QuotaExceededError", $"Failed to execute 'setItem' on 'Storage': Setting the value of '{name}' exceeded the quota."); }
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
            // A 'length' key is hidden from own-property
            // enumeration: the attribute shadows it (Chrome's
            // measured behaviour; keys named for the operations
            // do enumerate).
            if (key == "length") continue;
            var jsKey = JSStringCreateWithUTF8CString(key);
            JSPropertyNameAccumulatorAddName(propertyNames, jsKey);
            JSStringRelease(jsKey);
        }
    }

    private IntPtr StorageDispatch(IntPtr ctx, string name, IntPtr thisObject, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // The method functions are shared between the two storage
        // objects; the store is the one the method was called ON.
        // The receiver is branded (section 272): an unbound or
        // foreign-receiver call is an illegal invocation, as
        // Chrome measures, not a fallback to the local store. The
        // area is the receiver's own document's origin; the
        // mutation source (for the storage-event echo skip) stays
        // the executing document.
        var holder = StorageHolderOf(thisObject);
        if (holder is null)
        {
            exception = MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        var store = holder.Store;
        if (StorageOrigin(holder.Bindings) is not { } origin)
        {
            exception = MakeStorageError("SecurityError", "storage is not available for this document's origin.");
            return JSValueMakeUndefined(ctx);
        }
        switch (name)
        {
            case "storage.getItem":
                if (args.Length == 0) { exception = StorageArityError("getItem", 1, 0); return JSValueMakeUndefined(ctx); }
                var getKey = StorageConvertArg(ctx, args[0], "getItem", out var getEx);
                if (getEx != IntPtr.Zero) { exception = getEx; return JSValueMakeUndefined(ctx); }
                return store.GetItem(origin, getKey!) is { } value ? MakeString(ctx, value) : JSValueMakeNull(ctx);
            case "storage.setItem":
                if (args.Length < 2) { exception = StorageArityError("setItem", 2, args.Length); return JSValueMakeUndefined(ctx); }
                var setKey = StorageConvertArg(ctx, args[0], "setItem", out var setKeyEx);
                if (setKeyEx != IntPtr.Zero) { exception = setKeyEx; return JSValueMakeUndefined(ctx); }
                var setValue = StorageConvertArg(ctx, args[1], "setItem", out var setValueEx);
                if (setValueEx != IntPtr.Zero) { exception = setValueEx; return JSValueMakeUndefined(ctx); }
                try { store.SetItem(origin, setKey!, setValue!, this); }
                catch (WebStorageQuotaException) { exception = MakeStorageError("QuotaExceededError", $"Failed to execute 'setItem' on 'Storage': Setting the value of '{setKey}' exceeded the quota."); }
                return JSValueMakeUndefined(ctx);
            case "storage.removeItem":
                if (args.Length == 0) { exception = StorageArityError("removeItem", 1, 0); return JSValueMakeUndefined(ctx); }
                var removeKey = StorageConvertArg(ctx, args[0], "removeItem", out var removeEx);
                if (removeEx != IntPtr.Zero) { exception = removeEx; return JSValueMakeUndefined(ctx); }
                store.RemoveItem(origin, removeKey!, this);
                return JSValueMakeUndefined(ctx);
            case "storage.clear":
                store.Clear(origin, this);
                return JSValueMakeUndefined(ctx);
            case "storage.key":
                if (args.Length == 0) { exception = StorageArityError("key", 1, 0); return JSValueMakeUndefined(ctx); }
                // The WebIDL unsigned long conversion: NaN is 0,
                // the number truncates toward zero and wraps
                // modulo 2^32 (key(2^32 + 1) is key(1), as Chrome
                // measures; a raw (int) cast overflowed to null).
                var number = JSValueToNumber(ctx, args[0], out _);
                var truncated = double.IsNaN(number) ? 0 : Math.Truncate(number);
                var modulo = truncated % 4294967296.0;
                if (modulo < 0) modulo += 4294967296.0;
                if (modulo > int.MaxValue) return JSValueMakeNull(ctx);
                return store.Key(origin, (int)modulo) is { } keyName ? MakeString(ctx, keyName) : JSValueMakeNull(ctx);
            default: return JSValueMakeUndefined(ctx);
        }
    }
}

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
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
    private readonly BrowserDocument document;
    private readonly Dictionary<string, IntPtr> wrappers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BrowserDocument.Node> seenNodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> classLists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> liveCollections = new(StringComparer.Ordinal);
    private IntPtr liveCollectionClass;
    private readonly Dictionary<string, IntPtr> datasets = new(StringComparer.Ordinal);
    private IntPtr datasetClass;
    private readonly HashSet<string> fragmentIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, List<IntPtr>>> listeners = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> dialogReturnValues = new(StringComparer.Ordinal);
    private IntPtr classListClass;
    private IntPtr eventClass;
    private readonly List<IntPtr> allocations = [];
    private readonly JsTaskScheduler scheduler;
    private readonly IControlBridge? controls;
    private readonly IElementLayoutBridge? layout;
    private IntPtr hostFunctionClass;
    private IntPtr queueMicrotaskFunction;
    private readonly List<IntPtr> hostFunctionObjects = [];
    private readonly Dictionary<int, IntPtr> timerCallbacks = new();

    // Native callback delegates, rooted for the process lifetime: JSC calls
    // through these function pointers whenever script touches a wrapper.
    private static readonly GetPropertyCallback getTagName = GetTagName;
    private static readonly GetPropertyCallback getId = GetId;
    private static readonly SetPropertyCallback setId = SetId;
    private static readonly GetPropertyCallback getSrc = GetSrc;
    private static readonly SetPropertyCallback setSrc = SetSrc;
    private static readonly GetPropertyCallback getTextContent = GetTextContent;
    private static readonly SetPropertyCallback setTextContent = SetTextContent;
    private static readonly GetPropertyCallback getInnerHTML = GetInnerHTML;
    private static readonly SetPropertyCallback setInnerHTML = SetInnerHTML;
    private static readonly CallAsFunctionCallback callGetAttribute = CallGetAttribute;
    private static readonly CallAsFunctionCallback callGetBBox = CallGetBBox;
    private static readonly CallAsFunctionCallback callSetAttribute = CallSetAttribute;
    private static readonly CallAsFunctionCallback callRemoveAttribute = CallRemoveAttribute;
    private static readonly CallAsFunctionCallback callHasAttribute = CallHasAttribute;
    private static readonly CallAsFunctionCallback callAppendChild = CallAppendChild;
    private static readonly CallAsFunctionCallback callRemove = CallRemove;
    private static readonly GetPropertyCallback getDocumentElement = GetDocumentElement;
    private static readonly GetPropertyCallback getBody = GetBody;
    private static readonly CallAsFunctionCallback callGetElementById = CallGetElementById;
    private static readonly CallAsFunctionCallback callCreateElement = CallCreateElement;
    private static readonly CallAsFunctionCallback callCreateElementNS = CallCreateElementNS;
    private static readonly CallAsFunctionCallback callCreateTextNode = CallCreateTextNode;
    private static readonly FinalizeCallback finalizeCallback = OnFinalize;
    private static readonly CallAsFunctionCallback callQuerySelector = CallQuerySelector;
    private static readonly CallAsFunctionCallback callQuerySelectorAll = CallQuerySelectorAll;
    private static readonly CallAsFunctionCallback callGetElementsByTagName = CallGetElementsByTagName;
    private static readonly CallAsFunctionCallback callGetElementsByClassName = CallGetElementsByClassName;
    private static readonly GetPropertyCallback getCollectionProperty = CollectionGetProperty;
    private static readonly HasPropertyCallback hasCollectionProperty = CollectionHasProperty;
    private static readonly GetPropertyCallback getNodeType = GetNodeType;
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
    private static readonly GetPropertyCallback getLabelControl = GetLabelControl;
    private static readonly GetPropertyCallback getLabels = GetLabels;
    private static readonly GetPropertyCallback getClassList = GetClassList;
    private static readonly CallAsFunctionCallback callAddEventListener = CallAddEventListener;
    private static readonly CallAsFunctionCallback callRemoveEventListener = CallRemoveEventListener;
    private static readonly CallAsFunctionCallback callClassListAdd = CallClassListAdd;
    private static readonly CallAsFunctionCallback callClassListRemove = CallClassListRemove;
    private static readonly CallAsFunctionCallback callClassListContains = CallClassListContains;
    private static readonly CallAsFunctionCallback callClassListToggle = CallClassListToggle;
    private static readonly CallAsFunctionCallback callInsertAdjacentHTML = CallInsertAdjacentHTML;
    private static readonly CallAsFunctionCallback callHostFunction = CallHostFunction;
    private static readonly CallAsFunctionCallback callPrepend = CallPrepend;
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
    private static readonly GetPropertyCallback getStyle = GetStyle;
    private static readonly HasPropertyCallback styleHasProperty = StyleHasProperty;
    private static readonly GetPropertyCallback styleGetProperty = StyleGetProperty;
    private static readonly SetPropertyCallback styleSetProperty = StyleSetProperty;
    private static readonly GetPropertyCallback getEventType = GetEventType;
    private static readonly GetPropertyCallback getEventTarget = GetEventTarget;
    private static readonly GetPropertyCallback getEventCurrentTarget = GetEventCurrentTarget;
    private static readonly CallAsFunctionCallback callPreventDefault = CallPreventDefault;
    private static readonly CallAsFunctionCallback callStopPropagation = CallStopPropagation;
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
    private readonly List<UrlSearchParamsState> urlParamsStates = [];
    private readonly IPageNetworkBridge? network;
    private readonly INavigationBridge? navigation;
    private readonly CookieJar? cookies;
    private readonly WebStorage? storage;
    private IntPtr storageClass;
    private readonly Dictionary<string, IntPtr> storageMethods = new(StringComparer.Ordinal);
    private IntPtr locationClass;
    private IntPtr performanceClass;
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly double timeOriginMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly List<AbortSignalState> abortSignals = [];
    private readonly List<FetchCall> fetchCalls = [];
    private bool disposed;

    public DomBindings(IntPtr context, BrowserDocument document, JsTaskScheduler scheduler, IControlBridge? controls = null, IElementLayoutBridge? layout = null, IPageNetworkBridge? network = null, INavigationBridge? navigation = null, CookieJar? cookies = null, WebStorage? storage = null)
    {
        this.context = context;
        this.document = document;
        this.scheduler = scheduler;
        this.controls = controls;
        this.layout = layout;
        this.network = network;
        this.navigation = navigation;
        this.cookies = cookies;
        this.storage = storage;
        elementClass = CreateClass("NctElement", ElementValues(), ElementFunctions());
        styleClass = CreateStyleClass();
        documentClass = CreateClass("NctDocument", DocumentValues(), DocumentFunctions());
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
        classListClass = CreateClass("NctClassList", [], ClassListFunctions());
        liveCollectionClass = CreateLiveCollectionClass();
        datasetClass = CreateDatasetClass();
        eventClass = CreateClass("NctEvent", EventValues(), EventFunctions());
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
        hostFunctionClass = CreateHostFunctionClass();
        SetGlobal("addEventListener", MakeHostFunction("windowAddEventListener"));
        SetGlobal("removeEventListener", MakeHostFunction("windowRemoveEventListener"));
        SetGlobal("setTimeout", MakeHostFunction("setTimeout"));
        SetGlobal("clearTimeout", MakeHostFunction("clearTimeout"));
        SetGlobal("setInterval", MakeHostFunction("setInterval"));
        SetGlobal("clearInterval", MakeHostFunction("clearInterval"));
        SetGlobal("getSelection", MakeHostFunction("getSelection"));
        queueMicrotaskFunction = CreateQueueMicrotaskFunction();
        if (queueMicrotaskFunction != IntPtr.Zero) SetGlobal("queueMicrotask", queueMicrotaskFunction);
        InstallAbortAndFetch();
        InstallPerformanceAndLocation();
        InstallUrlAndImage();
        InstallStorage();
    }

    private void SetGlobal(string name, IntPtr value)
    {
        var global = JSContextGetGlobalObject(context);
        var jsName = JSStringCreateWithUTF8CString(name);
        JSObjectSetProperty(context, global, jsName, value, 0, out _);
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
        var handle = GCHandle.Alloc(new HostFunction(this, name) { State = state });
        var obj = JSObjectMake(context, hostFunctionClass, GCHandle.ToIntPtr(handle));
        JSValueProtect(context, obj);
        hostFunctionObjects.Add(obj);
        return obj;
    }

    private static IntPtr CallHostFunction(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var priv = JSObjectGetPrivate(function);
        if (priv == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        var host = (HostFunction)GCHandle.FromIntPtr(priv).Target!;
        var bindings = host.Bindings;
        if (bindings.disposed) return JSValueMakeUndefined(ctx);
        var args = new IntPtr[count];
        for (nuint i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, (int)i * IntPtr.Size);
        if (host.Name.StartsWith("storage.", StringComparison.Ordinal)) return bindings.StorageDispatch(ctx, host.Name, args, out exception);
        return host.Name switch
        {
            "windowAddEventListener" => bindings.WindowAddListener(ctx, args),
            "windowRemoveEventListener" => bindings.WindowRemoveListener(ctx, args),
            "setTimeout" => bindings.StartTimer(ctx, args, interval: false),
            "setInterval" => bindings.StartTimer(ctx, args, interval: true),
            "clearTimeout" or "clearInterval" => bindings.StopTimer(ctx, args),
            "AbortSignal.abort" => bindings.AbortSignalStatic(ctx, args),
            "AbortSignal.timeout" => bindings.AbortSignalTimeout(ctx, args),
            "performanceNow" => JSValueMakeNumber(ctx, bindings.clock.Elapsed.TotalMilliseconds),
            "getSelection" => bindings.MakeSelectionObject(),
            "fetch" => bindings.StartFetch(ctx, args),
            "fetchExecutor" => bindings.FetchExecutor(ctx, host, args),
            "responseText" => bindings.ResponseText(ctx, host),
            "headersGet" => bindings.HeadersGet(ctx, host, args),
            "collectionItem" => bindings.CollectionItemCall(ctx, host, args),
            "collectionNamedItem" => bindings.CollectionNamedItemCall(ctx, host, args),
            _ => JSValueMakeUndefined(ctx),
        };
    }

    private IntPtr StartTimer(IntPtr ctx, IntPtr[] args, bool interval)
    {
        if (args.Length == 0 || !JSObjectIsFunction(ctx, args[0])) return JSValueMakeNumber(ctx, 0);
        var function = args[0];
        var ms = args.Length > 1 ? JSValueToNumber(ctx, args[1], out _) : 0;
        if (double.IsNaN(ms) || ms < 0) ms = 0;
        JSValueProtect(context, function);
        var id = 0;
        var action = () =>
        {
            try
            {
                JSObjectCallAsFunction(context, function, JSContextGetGlobalObject(context), 0, IntPtr.Zero, out var ex);
                if (ex != IntPtr.Zero) scheduler.Errors.Add($"timer {id}: {ToManagedString(context, ex)}");
            }
            finally { if (!interval) ReleaseTimerCallback(id); }
        };
        id = scheduler.Schedule(action, TimeSpan.FromMilliseconds(ms), interval ? TimeSpan.FromMilliseconds(ms) : null);
        timerCallbacks[id] = function;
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
    }

    /// <summary>queueMicrotask is a Web API, not ECMAScript: define it on the
    /// platform's own microtask queue — a resolved promise's then — so its
    /// ordering against promise continuations is the platform's, not ours.</summary>
    private IntPtr CreateQueueMicrotaskFunction()
    {
        var source = JSStringCreateWithUTF8CString("(function (fn) { Promise.resolve().then(fn); })");
        try
        {
            var fn = JSEvaluateScript(context, source, IntPtr.Zero, IntPtr.Zero, 1, out var ex);
            if (ex != IntPtr.Zero || fn == IntPtr.Zero) return IntPtr.Zero;
            JSValueProtect(context, fn);
            return fn;
        }
        finally { JSStringRelease(source); }
    }


    // ---- AbortController / AbortSignal and fetch() -------------------------
    //
    // The Web IDL pilot family (see plans/web-idl-bindings.md). The IDL
    // subset exercised: constructors, a readonly attribute (signal,
    // aborted, reason), methods with an optional argument (abort),
    // statics (AbortSignal.abort / .timeout), an event-handler attribute
    // (onabort) and addEventListener/removeEventListener for one event
    // type. DOMException is not modelled: the default reasons are Error
    // objects renamed AbortError / TimeoutError. fetch() is a
    // GET-only slice: a URL (or an object with a url property) plus
    // an init object whose supported members are mode: "cors" and
    // credentials: "same-origin" (the defaults). Anything beyond
    // that — a non-GET method, author headers, a body, another
    // mode or credentials value, a signal — REJECTS with a
    // TypeError rather than being silently ignored (cors-design.md
    // §6: unsupported options fail closed). Cross-origin responses
    // are CORS-evaluated by the host bridge; no AbortSignal
    // integration.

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

    private sealed class ResponseState(DomBindings bindings, PageFetchResult result)
    {
        public DomBindings Bindings = bindings;
        public PageFetchResult Result = result;
    }

    private static readonly CallAsConstructorCallback constructAbortController = ConstructAbortController;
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
        SetGlobal("location", location);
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
        var signalCtor = JSObjectMake(context, abortSignalClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        SetProp(signalCtor, "abort", MakeHostFunction("AbortSignal.abort"));
        SetProp(signalCtor, "timeout", MakeHostFunction("AbortSignal.timeout"));
        SetGlobal("AbortSignal", signalCtor);
        var controllerCtor = JSObjectMake(context, abortControllerClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        SetGlobal("AbortController", controllerCtor);
        if (network is not null) SetGlobal("fetch", MakeHostFunction("fetch"));
    }

    private IntPtr CreateConstructibleClass(string name, (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] values, (string, CallAsFunctionCallback, uint)[] functions, CallAsConstructorCallback constructor)
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(name),
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            callAsConstructor = Marshal.GetFunctionPointerForDelegate(constructor),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback),
        };
        return JSClassCreate(ref definition);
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
        if (BindingsOfConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        var state = new AbortControllerState(bindings, bindings.NewAbortSignal());
        return JSObjectMake(ctx, bindings.abortControllerClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
    }

    private static IntPtr ConstructAbortSignal(IntPtr ctx, IntPtr constructor, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (BindingsOfConstructor(constructor) is not { } bindings || bindings.disposed) return JSValueMakeUndefined(ctx);
        return bindings.NewAbortSignal().Wrapper;
    }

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
            constructUrlSearchParams);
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
            constructUrl);
        urlCtorObject = JSObjectMakeConstructor(context, urlClass, constructUrl);
        constructorBindings[urlCtorObject] = this;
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
    // Dispose. (AbortController/AbortSignal still use class objects
    // as constructors; their instanceof is false for the same
    // reason — a recorded follow-on, not changed here.)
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
        parsed.Bindings = bindings;
        return JSObjectMake(ctx, bindings.urlClass, GCHandle.ToIntPtr(GCHandle.Alloc(parsed)));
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
            "search" => MakeString(ctx, url.QueryPresent || url.Params.Pairs.Count > 0 ? "?" + url.Params.Serialize() : ""),
            "hash" => MakeString(ctx, url.Fragment is null ? "" : "#" + url.Fragment),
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
                if (text.Length == 0) url.Port = null;
                else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port <= 65535)
                    url.Port = port == UrlState.DefaultPort(url.Scheme) ? null : port;
                return true;
            case "pathname":
                if (url.Host is not null) url.Path = text.StartsWith('/') ? text : "/" + text;
                return true;
            case "search":
                url.Params.ReplaceWith(text.StartsWith('?') ? text[1..] : text);
                url.QueryPresent = true;
                return true;
            case "hash":
                url.Fragment = text.StartsWith('#') ? text[1..] : text;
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

    private IntPtr MakeNamedError(string name, string message)
    {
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
        string url;
        string? unsupported = null;
        if (JSValueIsObject(ctx, args[0]))
        {
            url = GetStringProp(ctx, args[0], "url") ?? "";
            unsupported = UnsupportedFetchOption(ctx, args[0]);
        }
        else url = ToManagedString(ctx, args[0]);
        if (unsupported is null && args.Length >= 2 && JSValueIsObject(ctx, args[1]))
            unsupported = UnsupportedFetchOption(ctx, args[1]);
        var call = new FetchCall(this);
        fetchCalls.Add(call);
        var executor = MakeHostFunction("fetchExecutor", call);
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        IntPtr promise;
        try
        {
            Marshal.WriteIntPtr(buffer, executor);
            promise = JSObjectCallAsConstructor(ctx, GetGlobalProp("Promise"), 1, buffer, out var ex);
            if (ex != IntPtr.Zero || promise == IntPtr.Zero) { fetchCalls.Remove(call); return JSValueMakeUndefined(ctx); }
        }
        finally { Marshal.FreeHGlobal(buffer); }
        if (unsupported is not null)
        {
            CompleteFetch(call, null, new PageFetchFailure($"fetch option not supported in this subset: {unsupported}"));
            return promise;
        }
        network.Fetch(url, (result, failure) => CompleteFetch(call, result, failure));
        return promise;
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

    /// <summary>Names the first fetch option outside the supported
    /// subset (cors-design.md §6), or null when the object — a
    /// Request or an init dictionary — stays within it.</summary>
    private string? UnsupportedFetchOption(IntPtr ctx, IntPtr options)
    {
        if (GetStringProp(ctx, options, "method") is { } method && !method.Equals("GET", StringComparison.OrdinalIgnoreCase))
            return $"method '{method}' (GET only)";
        if (HasFetchProp(ctx, options, "headers")) return "headers (no author headers)";
        if (HasFetchProp(ctx, options, "body")) return "body (no request body)";
        if (GetStringProp(ctx, options, "mode") is { } mode && mode != "cors") return $"mode '{mode}'";
        if (GetStringProp(ctx, options, "credentials") is { } credentials && credentials != "same-origin") return $"credentials '{credentials}'";
        if (HasFetchProp(ctx, options, "signal")) return "signal (AbortSignal is not wired to fetch)";
        return null;
    }

    private IntPtr FetchExecutor(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is FetchCall call && args.Length >= 2)
        {
            call.Resolve = args[0];
            call.Reject = args[1];
            JSValueProtect(ctx, call.Resolve);
            JSValueProtect(ctx, call.Reject);
        }
        return JSValueMakeUndefined(ctx);
    }

    private void CompleteFetch(FetchCall call, PageFetchResult? result, PageFetchFailure? failure)
    {
        if (call.Settled || disposed) return;
        call.Settled = true;
        fetchCalls.Remove(call);
        if (result is null)
            CallWithOneArg(call.Reject, MakeNamedError("TypeError", "fetch failed: " + (failure?.Message ?? "network error")));
        else
            CallWithOneArg(call.Resolve, BuildResponse(result));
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

    private IntPtr BuildResponse(PageFetchResult result)
    {
        var state = new ResponseState(this, result);
        var response = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(response, "status", JSValueMakeNumber(context, result.Status));
        SetProp(response, "ok", JSValueMakeBoolean(context, result.Status is >= 200 and <= 299));
        SetProp(response, "url", MakeString(context, result.FinalUrl));
        var headers = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(headers, "get", MakeHostFunction("headersGet", state));
        SetProp(response, "headers", headers);
        SetProp(response, "text", MakeHostFunction("responseText", state));
        return response;
    }

    private IntPtr ResponseText(IntPtr ctx, HostFunction host)
    {
        if (host.State is not ResponseState state) return JSValueMakeUndefined(ctx);
        var text = TextDecoding.DecodeBytes(state.Result.Bytes, state.Result.CharacterSet);
        var promiseCtor = GetGlobalProp("Promise");
        var resolveName = JSStringCreateWithUTF8CString("resolve");
        var resolve = JSObjectGetProperty(ctx, promiseCtor, resolveName, out _);
        JSStringRelease(resolveName);
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, MakeString(ctx, text));
            return JSObjectCallAsFunction(ctx, resolve, promiseCtor, 1, buffer, out _);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private IntPtr HeadersGet(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        if (host.State is not ResponseState state || args.Length == 0) return JSValueMakeNull(ctx);
        var name = ToManagedString(ctx, args[0]).ToLowerInvariant();
        // The host supplies only script-visible headers (all of
        // them same-origin, the CORS-exposed set cross-origin), so
        // a plain lookup is the whole policy here. Duplicate values
        // combine with ", " as the Headers class specifies.
        if (state.Result.Headers is { } headers)
        {
            var values = headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).ToList();
            if (values.Count > 0) return MakeString(ctx, string.Join(", ", values));
            if (name != "content-type") return JSValueMakeNull(ctx);
        }
        if (name == "content-type" && state.Result.ContentType is { } contentType)
            return MakeString(ctx, state.Result.CharacterSet is { Length: > 0 } cs && !contentType.Contains("charset", StringComparison.OrdinalIgnoreCase)
                ? contentType + "; charset=" + cs : contentType);
        return JSValueMakeNull(ctx);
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
        return MakeString(ctx, PageFetcher.UserAgentString);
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
        wrappers[node.Id] = obj;
        return obj;
    }

    internal IntPtr WrapElement(BrowserDocument.Node node) => MakeWrapper(elementClass, node);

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
                getProperty = entries[i].Get is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(entries[i].Get),
                setProperty = entries[i].Set is null ? IntPtr.Zero : Marshal.GetFunctionPointerForDelegate(entries[i].Set),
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
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            className = AllocUtf8(name),
            staticValues = BuildStaticValues(values),
            staticFunctions = BuildStaticFunctions(functions),
            finalize = Marshal.GetFunctionPointerForDelegate(finalizeCallback)
        };
        return JSClassCreate(ref definition);
    }

    private static void OnFinalize(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero) return;
        var handle = GCHandle.FromIntPtr(priv);
        if (handle.IsAllocated) handle.Free();
    }

    // ---- element surface ------------------------------------------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] ElementValues() =>
    [
        ("tagName", getTagName, null, 2),
        ("id", getId, setId, 0),
        ("src", getSrc, setSrc, 0),
        ("textContent", getTextContent, setTextContent, 0),
        ("innerHTML", getInnerHTML, setInnerHTML, 0),
        ("parentElement", getParentElement, null, 2),
        ("children", getChildren, null, 2),
        ("nodeType", getNodeType, null, 2),
        ("firstChild", getFirstChild, null, 2),
        ("lastChild", getLastChild, null, 2),
        ("childNodes", getChildNodes, null, 2),
        ("parentNode", getParentNode, null, 2),
        ("nextSibling", getNextSibling, null, 2),
        ("previousSibling", getPreviousSibling, null, 2),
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
        ("style", getStyle, null, 2)
    ];

    private (string, CallAsFunctionCallback, uint)[] ElementFunctions() =>
    [
        ("getAttribute", callGetAttribute, 0),
        ("getBBox", callGetBBox, 0),
        ("setAttribute", callSetAttribute, 0),
        ("removeAttribute", callRemoveAttribute, 0),
        ("hasAttribute", callHasAttribute, 0),
        ("appendChild", callAppendChild, 0),
        ("remove", callRemove, 0),
        ("cloneNode", callCloneNode, 0),
        ("insertBefore", callInsertBefore, 0),
        ("removeChild", callRemoveChild, 0),
        ("querySelector", callQuerySelector, 0),
        ("querySelectorAll", callQuerySelectorAll, 0),
        ("getElementsByTagName", callGetElementsByTagName, 0),
        ("getElementsByClassName", callGetElementsByClassName, 0),
        ("addEventListener", callAddEventListener, 0),
        ("removeEventListener", callRemoveEventListener, 0),
        ("insertAdjacentHTML", callInsertAdjacentHTML, 0),
        ("prepend", callPrepend, 0),
        ("focus", callFocus, 0),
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
        return MakeString(ctx, target?.Node.Name ?? "");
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
        if (name == "cssText") return MakeString(ctx, target.Node.GetAttribute("style") ?? "");
        var kebab = CamelToKebab(name);
        foreach (var (declName, declValue) in ParseDeclarations(target.Node.GetAttribute("style")))
            if (declName == kebab) return MakeString(ctx, declValue);
        return MakeString(ctx, "");
    }

    private static bool StyleSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return false;
        var name = FromName(propertyName);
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

    private static IntPtr CallFocus(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && IsFormControl(target.Node)) target.Bindings.controls?.FocusControl(target.Node.Id);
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
        foreach (var child in target.Node.Children) SerializeNode(builder, child);
        return MakeString(ctx, builder.ToString());
    }

    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
        { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr" };

    private static void SerializeNode(StringBuilder builder, BrowserDocument.Node node)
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
                    foreach (var child in node.Children) SerializeNode(builder, child);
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
            foreach (var child in node.Children) document.Remove(node, child);
            var html = ToManagedString(ctx, value);
            if (html.Length > 0)
                InsertFragment(document, node, 0, node, html, "innerHTML");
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
            Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node,
                ToManagedString(ctx, ReadArg(arguments, 0)), ToManagedString(ctx, ReadArg(arguments, 1))));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRemoveAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && count >= 1)
            Guard(ctx, ref exception, () => target.Bindings.document.RemoveAttribute(target.Node,
                ToManagedString(ctx, ReadArg(arguments, 0))));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallHasAttribute(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, target.Node.GetAttribute(ToManagedString(ctx, ReadArg(arguments, 0))) is not null);
    }

    /// <summary>Inserts a node into a parent at an optional index,
    /// splicing a document fragment's children in its place (the
    /// fragment is left empty), as the DOM insertion algorithm
    /// requires. Fragments are facade elements named
    /// #document-fragment whose ids the bindings track.</summary>
    private static void InsertChild(BrowserDocument document, BrowserDocument.Node parent, BrowserDocument.Node child, int? index, DomBindings bindings)
    {
        if (bindings.fragmentIds.Contains(child.Id))
        {
            int at = index ?? parent.Children.Count;
            foreach (var grand in child.Children.ToArray())
            {
                document.Insert(parent, grand, at < parent.Children.Count ? at : null);
                at++;
            }
            return;
        }
        if (index is { } i && i < parent.Children.Count) document.Insert(parent, child, i);
        else document.Insert(parent, child);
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
            foreach (var child in node.Children) document.Insert(clone, CloneNodeTree(document, child, true));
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
            if (target.Bindings.fragmentIds.Contains(target.Node.Id)) target.Bindings.fragmentIds.Add(clone.Id);
        });
        return clone is null ? JSValueMakeNull(ctx) : target.Bindings.WrapNode(clone);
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
            InsertFragment(document, parent, index, contextNode, html, "insertAdjacentHTML");
        });
        return JSValueMakeUndefined(ctx);
    }

    /// <summary>Parses an HTML fragment in the context node's context,
    /// imports it into the document and inserts the roots at the index.
    /// Shared by insertAdjacentHTML and the innerHTML setter.</summary>
    private static void InsertFragment(BrowserDocument document, BrowserDocument.Node parent, int index, BrowserDocument.Node contextNode, string html, string logTag)
    {
        var parsed = new LexborHtmlParser().ParseFragment(html, contextNode.Name ?? "body");
        var diagnostics = new List<string>(parsed.Diagnostics);
        int at = index;
        foreach (var root in parsed.Nodes)
        {
            var created = HtmlImport.ImportSubtree(document, root, diagnostics);
            if (created is null) continue;
            if (at >= parent.Children.Count) document.Insert(parent, created);
            else document.Insert(parent, created, at);
            at++;
        }
        foreach (var diagnostic in diagnostics) BrowserDebugLog.Log("dom", $"{logTag}: {diagnostic}");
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

    // ---- document surface -----------------------------------------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] DocumentValues() =>
    [
        ("nodeType", getNodeType, null, 2),
        ("URL", getDocumentURL, null, 2),
        ("location", getDocumentLocation, setDocumentLocation, 0),
        ("documentElement", getDocumentElement, null, 2),
        ("body", getBody, null, 2),
        ("activeElement", getActiveElement, null, 2),
        ("cookie", getDocumentCookie, setDocumentCookie, 0)
    ];

    private (string, CallAsFunctionCallback, uint)[] DocumentFunctions() =>
    [
        ("getElementById", callGetElementById, 0),
        ("createElement", callCreateElement, 0),
        ("createDocumentFragment", callCreateDocumentFragment, 0),
        ("createElementNS", callCreateElementNS, 0),
        ("createTextNode", callCreateTextNode, 0),
        ("querySelector", callQuerySelector, 0),
        ("querySelectorAll", callQuerySelectorAll, 0),
        ("getElementsByTagName", callGetElementsByTagName, 0),
        ("getElementsByClassName", callGetElementsByClassName, 0),
        ("addEventListener", callAddEventListener, 0),
        ("removeEventListener", callRemoveEventListener, 0),
        ("getSelection", callDocumentGetSelection, 0)
    ];

    private static IntPtr GetDocumentElement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null) return JSValueMakeNull(ctx);
        var root = target.Bindings.document.DocumentNode.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
        return root is null ? JSValueMakeNull(ctx) : target.Bindings.WrapElement(root);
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

    private static IntPtr CallGetElementById(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeNull(ctx);
        var found = target.Bindings.document.GetElementById(ToManagedString(ctx, ReadArg(arguments, 0)));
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

    private IntPtr WrapNode(BrowserDocument.Node node) =>
        ReferenceEquals(node, document.DocumentNode) && wrappers.TryGetValue(node.Id, out var doc) ? doc : WrapElement(node);

    private static BrowserDocument.Node? ScopeOf(IntPtr thisObject) => TargetOf(thisObject)?.Node;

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
        return target.Bindings.MakeArray(found.Select(n => target.Bindings.WrapNode(n)).ToArray());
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
            className = AllocUtf8("NctHTMLCollection"),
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
        var elements = target.Node.Children.Where(c => c.Kind == BrowserNodeKind.Element).Select(c => target.Bindings.WrapNode(c)).ToArray();
        return target.Bindings.MakeArray(elements);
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
        return target.Bindings.MakeArray(target.Node.Children.Select(c => target.Bindings.WrapNode(c)).ToArray());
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

    // ---- Web Storage (localStorage) -------------------------------------
    //
    // One Storage object per document, backed by the session's
    // WebStorage store. The area is chosen by the document's CURRENT
    // origin at each access (the document.cookie pattern), serialized
    // the way location.origin serializes it. A document with no
    // http(s) origin has no area: every operation throws a
    // SecurityError-named error (the design record in
    // docs/page-network-access.md explains the operation-level
    // throw). Named properties are the stored keys, dataset-style;
    // the API members (length, getItem, setItem, removeItem, clear,
    // key) win over a key of the same name on reads, as in browsers,
    // and the method functions are cached so their identity is
    // stable across reads.

    private void InstallStorage()
    {
        if (storage is null) return;
        storageClass = CreateStorageClass();
        var obj = JSObjectMake(context, storageClass, GCHandle.ToIntPtr(GCHandle.Alloc(new BindingsHolder(this))));
        SetGlobal("localStorage", obj);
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
        var bindings = BindingsOfObject(obj);
        if (bindings?.storage is null) return JSValueMakeUndefined(ctx);
        var name = FromName(propertyName);
        if (name == "length")
        {
            if (StorageOrigin(bindings) is not { } origin) { exception = bindings.MakeNamedError("SecurityError", "localStorage is not available for this document's origin."); return JSValueMakeUndefined(ctx); }
            return JSValueMakeNumber(ctx, bindings.storage.Count(origin));
        }
        if (IsStorageMethod(name)) return bindings.StorageMethod(name);
        if (StorageOrigin(bindings) is { } o && bindings.storage.GetItem(o, name) is { } value) return MakeString(ctx, value);
        return JSValueMakeUndefined(ctx);
    }

    private static bool StorageHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName)
    {
        var bindings = BindingsOfObject(obj);
        if (bindings?.storage is null) return false;
        var name = FromName(propertyName);
        if (name == "length" || IsStorageMethod(name)) return true;
        return StorageOrigin(bindings) is { } o && bindings.storage.GetItem(o, name) is not null;
    }

    private static bool StorageSetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings?.storage is null) return false;
        if (StorageOrigin(bindings) is not { } origin) { exception = bindings.MakeNamedError("SecurityError", "localStorage is not available for this document's origin."); return true; }
        try { bindings.storage.SetItem(origin, FromName(propertyName), ToManagedString(ctx, value) ?? ""); }
        catch (WebStorageQuotaException) { exception = bindings.MakeNamedError("QuotaExceededError", "The storage quota for this origin has been exceeded."); }
        return true;
    }

    private static bool StorageDeleteProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsOfObject(obj);
        if (bindings?.storage is null) return false;
        var name = FromName(propertyName);
        if (name == "length" || IsStorageMethod(name)) return false;
        if (StorageOrigin(bindings) is { } origin) bindings.storage.RemoveItem(origin, name);
        return true;
    }

    private static void StorageGetPropertyNames(IntPtr ctx, IntPtr obj, IntPtr propertyNames)
    {
        var bindings = BindingsOfObject(obj);
        if (bindings?.storage is null || StorageOrigin(bindings) is not { } origin) return;
        foreach (var key in bindings.storage.Keys(origin))
        {
            var jsKey = JSStringCreateWithUTF8CString(key);
            JSPropertyNameAccumulatorAddName(propertyNames, jsKey);
            JSStringRelease(jsKey);
        }
    }

    private IntPtr StorageDispatch(IntPtr ctx, string name, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (storage is null) return JSValueMakeUndefined(ctx);
        if (StorageOrigin(this) is not { } origin)
        {
            exception = MakeNamedError("SecurityError", "localStorage is not available for this document's origin.");
            return JSValueMakeUndefined(ctx);
        }
        string? Key(int index) => args.Length > index ? ToManagedString(ctx, args[index]) : null;
        switch (name)
        {
            case "storage.getItem":
                if (Key(0) is not { } getKey) { exception = MakeNamedError("TypeError", "getItem requires a key argument."); return JSValueMakeUndefined(ctx); }
                return storage.GetItem(origin, getKey) is { } value ? MakeString(ctx, value) : JSValueMakeNull(ctx);
            case "storage.setItem":
                if (Key(0) is not { } setKey || Key(1) is not { } setValue) { exception = MakeNamedError("TypeError", "setItem requires key and value arguments."); return JSValueMakeUndefined(ctx); }
                try { storage.SetItem(origin, setKey, setValue); }
                catch (WebStorageQuotaException) { exception = MakeNamedError("QuotaExceededError", "The storage quota for this origin has been exceeded."); }
                return JSValueMakeUndefined(ctx);
            case "storage.removeItem":
                if (Key(0) is { } removeKey) storage.RemoveItem(origin, removeKey);
                return JSValueMakeUndefined(ctx);
            case "storage.clear":
                storage.Clear(origin);
                return JSValueMakeUndefined(ctx);
            case "storage.key":
                if (args.Length == 0) { exception = MakeNamedError("TypeError", "key requires an index argument."); return JSValueMakeUndefined(ctx); }
                var index = (int)JSValueToNumber(ctx, args[0], out _);
                return storage.Key(origin, index) is { } keyName ? MakeString(ctx, keyName) : JSValueMakeNull(ctx);
            default: return JSValueMakeUndefined(ctx);
        }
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

    private sealed class ClassListTarget(Target element) { public Target Element = element; }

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

    private (string, CallAsFunctionCallback, uint)[] ClassListFunctions() =>
    [
        ("add", callClassListAdd, 0),
        ("remove", callClassListRemove, 0),
        ("contains", callClassListContains, 0),
        ("toggle", callClassListToggle, 0)
    ];

    private static List<string> ClassesOf(BrowserDocument.Node node) =>
        (node.GetAttribute("class") ?? "").Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).ToList();

    private static void SetClasses(DomBindings bindings, BrowserDocument.Node node, List<string> classes)
    {
        if (classes.Count == 0) bindings.document.RemoveAttribute(node, "class");
        else bindings.document.SetAttribute(node, "class", string.Join(" ", classes));
    }

    private static IntPtr CallClassListAdd(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(thisObject);
        if (target is not null && count >= 1) Guard(ctx, ref exception, () =>
        {
            var classes = ClassesOf(target.Element.Node);
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            if (!classes.Contains(name)) { classes.Add(name); SetClasses(target.Element.Bindings, target.Element.Node, classes); }
        });
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallClassListRemove(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(thisObject);
        if (target is not null && count >= 1) Guard(ctx, ref exception, () =>
        {
            var classes = ClassesOf(target.Element.Node);
            if (classes.Remove(ToManagedString(ctx, ReadArg(arguments, 0)))) SetClasses(target.Element.Bindings, target.Element.Node, classes);
        });
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallClassListContains(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        return JSValueMakeBoolean(ctx, ClassesOf(target.Element.Node).Contains(ToManagedString(ctx, ReadArg(arguments, 0))));
    }

    private static IntPtr CallClassListToggle(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = ClassListTargetOf(thisObject);
        if (target is null || count < 1) return JSValueMakeBoolean(ctx, false);
        bool present = false;
        Guard(ctx, ref exception, () =>
        {
            var classes = ClassesOf(target.Element.Node);
            var name = ToManagedString(ctx, ReadArg(arguments, 0));
            if (classes.Remove(name)) present = false;
            else { classes.Add(name); present = true; }
            SetClasses(target.Element.Bindings, target.Element.Node, classes);
        });
        return JSValueMakeBoolean(ctx, present);
    }

    // ---- events -----------------------------------------------------------------

    private sealed class EventState
    {
        public DomBindings? Bindings;
        public string Type = "";
        public BrowserDocument.Node? TargetNode;
        public BrowserDocument.Node? CurrentNode;
        public bool Prevented;
        public bool Stopped;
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
        ("currentTarget", getEventCurrentTarget, null, 2)
    ];

    private (string, CallAsFunctionCallback, uint)[] EventFunctions() =>
    [
        ("preventDefault", callPreventDefault, 0),
        ("stopPropagation", callStopPropagation, 0)
    ];

    private static IntPtr GetEventType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MakeString(ctx, EventStateOf(obj)?.Type ?? "");
    }

    private static IntPtr GetEventTarget(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        if (state?.TargetNode is null) return JSValueMakeNull(ctx);
        // The bindings instance is reachable through any wrapper's target; event
        // objects are only created by DispatchEvent, which stores it on the state.
        return state.Bindings!.WrapNode(state.TargetNode);
    }

    private static IntPtr GetEventCurrentTarget(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var state = EventStateOf(obj);
        if (state?.CurrentNode is null) return JSValueMakeNull(ctx);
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

    private static IntPtr CallAddEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && count >= 2)
            target.Bindings.AddListener(target.Node.Id, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallRemoveEventListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is not null && count >= 2)
            target.Bindings.RemoveListener(target.Node.Id, ToManagedString(ctx, ReadArg(arguments, 0)), ReadArg(arguments, 1));
        return JSValueMakeUndefined(ctx);
    }

    // Window listeners live in their own bucket: the window is the
    // global object, not a node, so TargetOf(this) is null for it and
    // node-keyed registration cannot see it. Node events do not bubble
    // to the window in this subset; the page pipeline fires the window
    // lifecycle events (DOMContentLoaded's window step, load) through
    // DispatchWindowEvent.
    private const string WindowListenerKey = "#window";

    private IntPtr WindowAddListener(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length >= 2) AddListener(WindowListenerKey, ToManagedString(ctx, args[0]), args[1]);
        return JSValueMakeUndefined(ctx);
    }

    private IntPtr WindowRemoveListener(IntPtr ctx, IntPtr[] args)
    {
        if (args.Length >= 2) RemoveListener(WindowListenerKey, ToManagedString(ctx, args[0]), args[1]);
        return JSValueMakeUndefined(ctx);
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
            foreach (var function in list.ToArray())
            {
                JSObjectCallAsFunction(context, function, global, 1, args, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                if (state.Stopped) break;
            }
        }
        finally { Marshal.FreeHGlobal(args); }
        return state.Prevented;
    }

    private void AddListener(string nodeId, string type, IntPtr function)
    {
        if (!listeners.TryGetValue(nodeId, out var byType)) listeners[nodeId] = byType = new(StringComparer.Ordinal);
        if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
        if (list.Contains(function)) return;
        JSValueProtect(context, function);
        list.Add(function);
    }

    private void RemoveListener(string nodeId, string type, IntPtr function)
    {
        if (listeners.TryGetValue(nodeId, out var byType) && byType.TryGetValue(type, out var list) && list.Remove(function))
            JSValueUnprotect(context, function);
    }

    /// <summary>Dispatches a bubbling event from the target up through its
    /// ancestors (document last). Returns true when a listener called
    /// preventDefault. Listener exceptions are collected into DispatchErrors.</summary>
    public List<string> DispatchErrors { get; } = [];

    internal bool DispatchEvent(BrowserDocument.Node target, string type)
    {
        var state = new EventState { Type = type, TargetNode = target, Bindings = this };
        var handle = GCHandle.Alloc(state);
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(handle));
        var args = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(args, eventObject);
            for (var current = target; current is not null; current = current.Parent)
            {
                state.CurrentNode = current;
                if (listeners.TryGetValue(current.Id, out var byType) && byType.TryGetValue(type, out var list))
                {
                    foreach (var function in list.ToArray())
                    {
                        JSObjectCallAsFunction(context, function, WrapNode(current), 1, args, out var ex);
                        if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                        if (state.Stopped) break;
                    }
                }
                if (state.Stopped) break;
            }
        }
        finally { Marshal.FreeHGlobal(args); }
        return state.Prevented;
    }

    // ---- helpers ----------------------------------------------------------------

    private static IntPtr ReadArg(IntPtr arguments, int index) => Marshal.ReadIntPtr(arguments, index * IntPtr.Size);

    private static bool Guard(IntPtr ctx, ref IntPtr exception, Action action)
    {
        try { action(); return true; }
        catch (Exception ex) { exception = MakeString(ctx, ex.Message); return false; }
    }

    private static IntPtr MakeString(IntPtr ctx, string value)
    {
        var jsString = JSStringCreateWithUTF8CString(value);
        var result = JSValueMakeString(ctx, jsString);
        JSStringRelease(jsString);
        return result;
    }

    private static string ToManagedString(IntPtr ctx, IntPtr value)
    {
        var copy = JSValueToStringCopy(ctx, value, out _);
        if (copy == IntPtr.Zero) return "";
        try { return Utf8FromJsString(copy); }
        finally { JSStringRelease(copy); }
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
        disposed = true;
        foreach (var obj in wrappers.Values) JSValueUnprotect(context, obj);
        wrappers.Clear();
        foreach (var obj in classLists.Values) JSValueUnprotect(context, obj);
        classLists.Clear();
        foreach (var obj in liveCollections.Values) JSValueUnprotect(context, obj);
        liveCollections.Clear();
        foreach (var obj in datasets.Values) JSValueUnprotect(context, obj);
        datasets.Clear();
        foreach (var state in urlParamsStates) if (state.Wrapper != IntPtr.Zero) JSValueUnprotect(context, state.Wrapper);
        urlParamsStates.Clear();
        constructorBindings.Remove(urlCtorObject);
        constructorBindings.Remove(urlParamsCtorObject);
        constructorBindings.Remove(imageCtorObject);
        foreach (var byType in listeners.Values) foreach (var list in byType.Values) foreach (var fn in list) JSValueUnprotect(context, fn);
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
        foreach (var call in fetchCalls)
        {
            if (call.Resolve != IntPtr.Zero) JSValueUnprotect(context, call.Resolve);
            if (call.Reject != IntPtr.Zero) JSValueUnprotect(context, call.Reject);
        }
        fetchCalls.Clear();
        if (queueMicrotaskFunction != IntPtr.Zero) { JSValueUnprotect(context, queueMicrotaskFunction); queueMicrotaskFunction = IntPtr.Zero; }
        if (hostFunctionClass != IntPtr.Zero) JSClassRelease(hostFunctionClass);
        if (elementClass != IntPtr.Zero) JSClassRelease(elementClass);
        if (documentClass != IntPtr.Zero) JSClassRelease(documentClass);
        if (navigatorClass != IntPtr.Zero) JSClassRelease(navigatorClass);
        if (classListClass != IntPtr.Zero) JSClassRelease(classListClass);
        if (eventClass != IntPtr.Zero) JSClassRelease(eventClass);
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
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMake(IntPtr ctx, IntPtr jsClass, IntPtr data);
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
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectGetPropertyAtIndex(IntPtr ctx, IntPtr obj, uint index, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSObjectMakeConstructor(IntPtr ctx, IntPtr jsClass, CallAsConstructorCallback constructor);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNumber(IntPtr ctx, IntPtr value);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsObject(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsString(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsUndefined(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool JSValueIsNull(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNumber(IntPtr ctx, double number);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern double JSValueToNumber(IntPtr ctx, IntPtr value, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern bool JSObjectIsFunction(IntPtr ctx, IntPtr obj);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSEvaluateScript(IntPtr ctx, IntPtr script, IntPtr thisObject, IntPtr sourceURL, int startingLineNumber, out IntPtr exception);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeNull(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr JSValueMakeUndefined(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueProtect(IntPtr ctx, IntPtr value);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] private static extern void JSValueUnprotect(IntPtr ctx, IntPtr value);
}

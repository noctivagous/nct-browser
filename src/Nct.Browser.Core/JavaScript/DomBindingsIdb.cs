// IndexedDB 3 (W3C) — JS bindings (DomBindings partial).
//
// The object model lives here as thin wrappers over the engine in
// IndexedDb/ (IdbEngine + SqliteIdbStore behind IIdbStore): every
// wrapper's private data is an IdbTarget carrying the engine
// handle and the listener-bucket key, so addEventListener /
// removeEventListener / dispatchEvent resolve through the same
// migrated EventTarget operations as every other target (a new
// ResolveEventTargetReceiver branch, below the EventTarget one).
// onxxx handler properties ride the shared listener registry as
// single handler-prop slots, on the XHR pattern.
//
// Values cross the boundary as tagged JSON (see the script
// preamble): __nctIdbEncode structuredClones first — so uncloneable
// values throw DataCloneError exactly like the platform — then
// walks the clone to a JSON-safe tree; __nctIdbDecode rebuilds the
// live value. This is the structured-clone mechanism's first
// consumer (LED-119): the same §98 walker classification, with
// the host question answered by CloneHostValue plus a Blob branch
// the bindings resolve. File values have no clone branch and keep
// throwing DataCloneError (named, not approximated).
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Nct.Browser.Core.IndexedDb;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    private IdbDatabaseManager idbDatabases = new();
    public IdbDatabaseManager IdbDatabases
    {
        get => idbDatabases;
        set
        {
            idbDatabases = value ?? new IdbDatabaseManager();
            if (idbEngine is not null) idbEngine.Manager = idbDatabases;
        }
    }

    private IdbEngine? idbEngine;
    private readonly Dictionary<Guid, IdbOpenState> idbOpens = new();
    private readonly Dictionary<Guid, IdbTarget> idbCursors = new();
    private readonly Dictionary<IdbRequestState, IdbTarget> idbRequestTargets = new();
    private IntPtr idbFactoryClass, idbRequestClass, idbOpenRequestClass, idbDatabaseClass;
    private IntPtr idbTransactionClass, idbStoreClass, idbIndexClass, idbKeyRangeClass;
    private IntPtr idbCursorClass, idbCursorWithValueClass, idbRecordClass, idbStringListClass;
    private IntPtr idbEncodeFn, idbDecodeFn, idbToKeyFn, idbKeyToValueFn;
    private IntPtr idbExtractKeyFn, idbExtractIndexKeysFn, idbInjectKeyFn, idbTakeBlobFn;
    private IntPtr idbVersionChangeEventClass;

    private sealed class IdbTarget(DomBindings bindings, string key)
    {
        public DomBindings Bindings = bindings;
        public string Key = key;
        public IntPtr Object;
        public object? State;
        public readonly Dictionary<string, IntPtr> HandlerProps = new(StringComparer.Ordinal);
    }

    private sealed class IdbRequestState
    {
        public IdbRequestHandle? Handle;
        public IdbTransactionState? Tx;
        public string? OpKind;
        public object? Source;
        public bool IsOpenRequest;
        public Guid OpenId;
        public IdbTarget? OpenConnectionTarget;
        public bool Done;
        public string? ErrorName;
        public string? ErrorMessage;
        public string? ValueJson;
        public string? KeyJson;
        public string? PrimaryJson;
        public long? Count;
        public Guid? CursorId;
        public bool CursorExhausted;
        public readonly Dictionary<string, IntPtr> DecodedCache = new(StringComparer.Ordinal);
    }

    private sealed class IdbTransactionState
    {
        public required IdbTransaction Tx;
        public required IdbConnectionState Conn;
        public IdbTarget? Target;
        public bool CompletionFired;
    }

    private sealed class IdbConnectionState
    {
        public required IdbConnection Conn;
        public required string Origin;
        public required string DbName;
        public required ulong Version;
        public IdbTarget? Target;
        public bool Closed;
    }

    private sealed class IdbStoreState
    {
        public required IdbTransactionState Tx;
        public required string StoreName;
    }

    private sealed class IdbIndexState
    {
        public required IdbTransactionState Tx;
        public required string StoreName;
        public required string IndexName;
    }

    private sealed class IdbCursorState
    {
        public required IdbTransactionState Tx;
        public required IndexedDb.IdbCursorState Cursor;
        public required IdbRequestState Request;
        public object? Source;
        public bool WithValue;
    }

    private sealed class IdbKeyRangeState
    {
        public required IdbRange Range;
    }

    private sealed class IdbOpenState
    {
        public required IdbRequestState Request;
        public IdbConnectionState? Connection;
        public IdbTarget? ConnectionTarget;
        public IdbTransactionState? UpgradeTx;
        public IdbTarget? UpgradeTxTarget;
        public IdbTarget? UpgradeDbTarget;
        public bool FinishedFired;
        public bool Aborted;
        public ulong OldVersion;
        public ulong? NewVersion;
        public bool IsDelete;
    }

    /// <summary>Resolves an IDB wrapper to its target. Never call
    /// JSObjectGetPrivate on an arbitrary JS value: primitives (a
    /// numeric key, a detached-method receiver) are not objects and
    /// the native read faults the process. The object check first
    /// turns those into a clean null (Illegal invocation / not-a-range
    /// at the call sites).</summary>
    private static IdbTarget? IdbTargetOf(IntPtr ctx, IntPtr obj)
    {
        try
        {
            if (!JSValueIsObject(ctx, obj)) return null;
            var priv = JSObjectGetPrivate(obj);
            if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
            return GCHandle.FromIntPtr(priv).Target as IdbTarget;
        }
        catch (InvalidCastException) { return null; }
    }

    private IdbTarget NewIdbTarget(object state, IntPtr cls)
    {
        var target = new IdbTarget(this, "#idb-" + Guid.NewGuid().ToString("N")) { State = state };
        var obj = JSObjectMake(context, cls, GCHandle.ToIntPtr(GCHandle.Alloc(target)));
        target.Object = obj;
        JSValueProtect(context, obj);
        return target;
    }

    private void ForgetIdbTarget(IdbTarget target)
    {
        foreach (var value in target.HandlerProps.Values) JSValueUnprotect(context, value);
        target.HandlerProps.Clear();
        if (target.State is IdbRequestState request)
        {
            foreach (var value in request.DecodedCache.Values) JSValueUnprotect(context, value);
            request.DecodedCache.Clear();
        }
        JSValueUnprotect(context, target.Object);
    }

    private void InstallIndexedDb()
    {
        idbEngine = new IdbEngine(IdbDatabases, task => scheduler.Post(task));
        idbEngine.ExtractKey = (valueJson, keyPathJson) => IdbScriptExtractKey(valueJson, keyPathJson);
        idbEngine.ExtractIndexKeys = (valueJson, keyPathJson, multiEntry) => IdbScriptExtractIndexKeys(valueJson, keyPathJson, multiEntry);
        idbEngine.InjectKey = (valueJson, keyPathJson, keyJson) => IdbScriptInjectKey(valueJson, keyPathJson, keyJson);
        idbEngine.EngineEvent += OnIdbEngineEvent;
        idbEngine.VersionChangeNeeded += OnIdbVersionChangeNeeded;
        idbEngine.OpenBlocked += open => IdbFireOpenEvent(open.Id, "blocked", isError: false);
        idbEngine.UpgradeNeeded += OnIdbUpgradeNeeded;
        idbEngine.OpenFinished += OnIdbOpenFinished;

        idbFactoryClass = CreateClass("IDBFactory",
            [],
            [("open", CallIdbOpen, 2), ("deleteDatabase", CallIdbDeleteDatabase, 1), ("databases", CallIdbDatabases, 0), ("cmp", CallIdbCmp, 2)],
            eventTargetClass);
        idbRequestClass = CreateClass("IDBRequest",
            [("result", GetIdbRequestResult, null, 2), ("error", GetIdbRequestError, null, 2), ("source", GetIdbRequestSource, null, 2), ("transaction", GetIdbRequestTransaction, null, 2), ("readyState", GetIdbRequestReadyState, null, 2), ("onsuccess", GetIdbHandler, SetIdbHandler, 0), ("onerror", GetIdbHandler, SetIdbHandler, 0)],
            [],
            eventTargetClass);
        idbOpenRequestClass = CreateClass("IDBOpenDBRequest",
            [("onblocked", GetIdbHandler, SetIdbHandler, 0), ("onupgradeneeded", GetIdbHandler, SetIdbHandler, 0)],
            [], idbRequestClass);
        idbDatabaseClass = CreateClass("IDBDatabase",
            [("name", GetIdbDatabaseName, null, 2), ("version", GetIdbDatabaseVersion, null, 2), ("objectStoreNames", GetIdbDatabaseStoreNames, null, 2), ("onabort", GetIdbHandler, SetIdbHandler, 0), ("onclose", GetIdbHandler, SetIdbHandler, 0), ("onerror", GetIdbHandler, SetIdbHandler, 0), ("onversionchange", GetIdbHandler, SetIdbHandler, 0)],
            [("transaction", CallIdbTransaction, 3), ("close", CallIdbClose, 0), ("createObjectStore", CallIdbCreateObjectStore, 2), ("deleteObjectStore", CallIdbDeleteObjectStore, 1)],
            eventTargetClass);
        idbTransactionClass = CreateClass("IDBTransaction",
            [("objectStoreNames", GetIdbTransactionStoreNames, null, 2), ("mode", GetIdbTransactionMode, null, 2), ("durability", GetIdbTransactionDurability, null, 2), ("db", GetIdbTransactionDb, null, 2), ("error", GetIdbTransactionError, null, 2), ("onabort", GetIdbHandler, SetIdbHandler, 0), ("oncomplete", GetIdbHandler, SetIdbHandler, 0), ("onerror", GetIdbHandler, SetIdbHandler, 0)],
            [("objectStore", CallIdbObjectStore, 1), ("commit", CallIdbCommit, 0), ("abort", CallIdbAbort, 0)],
            eventTargetClass);
        idbStoreClass = CreateClass("IDBObjectStore",
            [("name", GetIdbStoreName, SetIdbStoreName, 0), ("keyPath", GetIdbStoreKeyPath, null, 2), ("indexNames", GetIdbStoreIndexNames, null, 2), ("transaction", GetIdbStoreTransaction, null, 2), ("autoIncrement", GetIdbStoreAutoIncrement, null, 2)],
            [("put", CallIdbPut, 2), ("add", CallIdbAdd, 2), ("delete", CallIdbDelete, 1), ("clear", CallIdbClear, 0), ("get", CallIdbGet, 1), ("getKey", CallIdbGetKey, 1), ("getAll", CallIdbGetAll, 2), ("getAllKeys", CallIdbGetAllKeys, 2), ("getAllRecords", CallIdbGetAllRecords, 1), ("count", CallIdbCount, 1), ("openCursor", CallIdbOpenCursor, 2), ("openKeyCursor", CallIdbOpenKeyCursor, 2), ("index", CallIdbIndex, 1), ("createIndex", CallIdbCreateIndex, 3), ("deleteIndex", CallIdbDeleteIndex, 1)],
            eventTargetClass);
        idbIndexClass = CreateClass("IDBIndex",
            [("name", GetIdbIndexName, SetIdbIndexName, 0), ("objectStore", GetIdbIndexStore, null, 2), ("keyPath", GetIdbIndexKeyPath, null, 2), ("multiEntry", GetIdbIndexMultiEntry, null, 2), ("unique", GetIdbIndexUnique, null, 2)],
            [("get", CallIdbGet, 1), ("getKey", CallIdbGetKey, 1), ("getAll", CallIdbGetAll, 2), ("getAllKeys", CallIdbGetAllKeys, 2), ("getAllRecords", CallIdbGetAllRecords, 1), ("count", CallIdbCount, 1), ("openCursor", CallIdbOpenCursor, 2), ("openKeyCursor", CallIdbOpenKeyCursor, 2)],
            eventTargetClass);
        idbKeyRangeClass = CreateClass("IDBKeyRange",
            [("lower", GetIdbKeyRangeLower, null, 2), ("upper", GetIdbKeyRangeUpper, null, 2), ("lowerOpen", GetIdbKeyRangeLowerOpen, null, 2), ("upperOpen", GetIdbKeyRangeUpperOpen, null, 2)],
            [("includes", CallIdbKeyRangeIncludes, 1)]);
        idbCursorClass = CreateClass("IDBCursor",
            [("source", GetIdbCursorSource, null, 2), ("direction", GetIdbCursorDirection, null, 2), ("key", GetIdbCursorKey, null, 2), ("primaryKey", GetIdbCursorPrimaryKey, null, 2), ("request", GetIdbCursorRequest, null, 2)],
            [("advance", CallIdbCursorAdvance, 1), ("continue", CallIdbCursorContinue, 1), ("continuePrimaryKey", CallIdbCursorContinuePrimaryKey, 2), ("update", CallIdbCursorUpdate, 1), ("delete", CallIdbCursorDelete, 0)],
            eventTargetClass);
        idbCursorWithValueClass = CreateClass("IDBCursorWithValue",
            [("value", GetIdbCursorValue, null, 2)],
            [], idbCursorClass);
        idbRecordClass = CreateClass("IDBRecord",
            [("key", GetIdbRecordKey, null, 2), ("primaryKey", GetIdbRecordPrimaryKey, null, 2), ("value", GetIdbRecordValue, null, 2)],
            []);
        idbStringListClass = CreateIdbStringListClass();
        idbVersionChangeEventClass = CreateClass("NctIDBVersionChangeEvent",
            [],
            [],
            eventClass);

        InstallIdbInterface("IDBFactory", idbFactoryClass);
        InstallIdbInterface("IDBRequest", idbRequestClass);
        InstallIdbInterface("IDBOpenDBRequest", idbOpenRequestClass);
        InstallIdbInterface("IDBDatabase", idbDatabaseClass);
        InstallIdbInterface("IDBTransaction", idbTransactionClass);
        InstallIdbInterface("IDBObjectStore", idbStoreClass);
        InstallIdbInterface("IDBIndex", idbIndexClass);
        InstallIdbInterface("IDBKeyRange", idbKeyRangeClass, new (string Name, IntPtr Fn)?[] { ("only", MakeHostFunction("idb.keyRangeOnly")), ("lowerBound", MakeHostFunction("idb.keyRangeLowerBound")), ("upperBound", MakeHostFunction("idb.keyRangeUpperBound")), ("bound", MakeHostFunction("idb.keyRangeBound")) });
        InstallIdbInterface("IDBCursor", idbCursorClass);
        InstallIdbInterface("IDBCursorWithValue", idbCursorWithValueClass);
        InstallIdbInterface("IDBRecord", idbRecordClass);
        InstallIdbInterface("IDBVersionChangeEvent", idbVersionChangeEventClass);

        var factory = JSObjectMake(context, idbFactoryClass, GCHandle.ToIntPtr(GCHandle.Alloc(new IdbTarget(this, "#idb-factory"))));
        SetGlobal("indexedDB", factory);

        var bridgeSource = JSStringCreateWithUTF8CString(IdbBridgeScriptSource);
        try
        {
            var bridge = JSEvaluateScript(context, bridgeSource, IntPtr.Zero, IntPtr.Zero, 1, out var bridgeEx);
            if (bridgeEx != IntPtr.Zero || bridge == IntPtr.Zero)
                throw new InvalidOperationException("IndexedDB bridge failed to install: " + (bridgeEx != IntPtr.Zero ? ToManagedString(context, bridgeEx) : "empty result"));
            SetGlobal("__nctIdbBridge", bridge);
        }
        finally { JSStringRelease(bridgeSource); }

        idbEncodeFn = EvaluateFunction("(function (value) { return __nctIdbBridge.encode(value); })");
        idbDecodeFn = EvaluateFunction("(function (json) { return __nctIdbBridge.decode(json); })");
        idbToKeyFn = EvaluateFunction("(function (value) { return __nctIdbBridge.toKey(value); })");
        idbKeyToValueFn = EvaluateFunction("(function (json) { return __nctIdbBridge.keyToValue(json); })");
        // Extractors decode the tagged tree first: key paths address
        // the live value, not the {t,props} envelope (extracting from
        // the envelope silently yields no key and drops multiEntry).
        idbExtractKeyFn = EvaluateFunction("(function (json, keyPathJson) { return __nctIdbBridge.extractKey(__nctIdbBridge.decode(json), keyPathJson); })");
        idbExtractIndexKeysFn = EvaluateFunction("(function (json, keyPathJson, multiEntry) { return __nctIdbBridge.extractIndexKeys(__nctIdbBridge.decode(json), keyPathJson, multiEntry); })");
        // Inject re-encodes (tagged): a plain stringify would store an
        // untagged value the decoder later rejects.
        idbInjectKeyFn = EvaluateFunction("(function (json, keyPathJson, keyJson) { return __nctIdbBridge.encode(__nctIdbBridge.injectKey(__nctIdbBridge.decode(json), keyPathJson, keyJson)); })");
        idbTakeBlobFn = EvaluateFunction("(function (id) { return __nctIdbBridge.takeBlob(id); })");
        idbCheckKeyPathFn = EvaluateFunction("(function (kp) { return __nctIdbBridge.checkKeyPath(kp); })");
    }

    private IntPtr idbCheckKeyPathFn;

    private void InstallIdbInterface(string name, IntPtr cls, (string Name, IntPtr Fn)?[]? statics = null)
    {
        var probe = JSObjectMake(context, cls, IntPtr.Zero);
        var proto = JSObjectGetPrototype(context, probe);
        var ctor = EvaluateFunction($"(function {name}() {{ throw new TypeError('Illegal constructor'); }})");
        interfaceNames[ctor] = name;
        SetProp(ctor, "prototype", proto);
        InstallInterfaceIdentity(ctor, proto);
        DefineSymbolProperty(proto, "Symbol.toStringTag", MakeString(context, name), writable: false, enumerable: false);
        if (statics is not null)
            foreach (var entry in statics)
                if (entry is { } e) SetProp(ctor, e.Name, e.Fn);
        SetGlobal(name, ctor);
        InstallHasInstance(name);
    }

    private const string IdbBridgeScriptSource = """
(function () {
  function dataCloneError(message) {
    var e = new Error(message);
    e.name = 'DataCloneError';
    return e;
  }
  function dataError(message) {
    var e = new Error(message);
    e.name = 'DataError';
    return e;
  }
  function syntaxError(message) {
    var e = new Error(message);
    e.name = 'SyntaxError';
    return e;
  }
  var blobSeq = 0;
  var blobReg = new Map();
  function bytesToB64(bytes) {
    var s = '';
    var CH = 8192;
    for (var i = 0; i < bytes.length; i += CH) s += String.fromCharCode.apply(null, bytes.subarray(i, i + CH));
    if (typeof btoa === 'function') return btoa(s);
    var t = '';
    for (var j = 0; j < s.length; j++) t += ('0' + s.charCodeAt(j).toString(16)).slice(-2);
    return t;
  }
  function b64ToBytes(b64) {
    var s = (typeof atob === 'function') ? atob(b64) : '';
    var out = new Uint8Array(s.length);
    for (var i = 0; i < s.length; i++) out[i] = s.charCodeAt(i) & 255;
    return out;
  }
  // The tagged walk mirrors InstallStructuredClone's classification
  // exactly (typeof/instanceof order), so encode accepts exactly
  // what structuredClone accepts. Host wrappers: only Blob rides
  // (by registry reference); File and every other wrapper throws
  // DataCloneError, like CloneHostValue.
  function encodeWalk(v, seen) {
    if (v === null || v === undefined) return v === null ? null : { t: 'undef' };
    var t = typeof v;
    if (t === 'boolean' || t === 'string') return v;
    if (t === 'number') {
      if (v !== v) throw dataCloneError('NaN cannot be cloned.');
      if (v === 0) return (1 / v < 0) ? { t: 'n0' } : 0;
      if (v === Infinity) return { t: 'inf', s: 1 };
      if (v === -Infinity) return { t: 'inf', s: -1 };
      return v;
    }
    if (t === 'bigint') return { t: 'big', v: v.toString() };
    if (t === 'function' || t === 'symbol') throw dataCloneError('The value cannot be cloned.');
    if (v instanceof Blob) {
      if (typeof File === 'function' && v instanceof File) throw dataCloneError('A File cannot be stored in this slice.');
      var id = ++blobSeq;
      blobReg.set(id, v);
      return { t: 'blobref', id: id };
    }
    if (seen.has(v)) return { t: 'ref', id: seen.get(v) };
    var id2 = seen.size + 1;
    seen.set(v, id2);
    var out;
    if (v instanceof Date) return { t: 'date', v: v.getTime(), i: id2 };
    if (v instanceof RegExp) { out = { t: 're', s: v.source, f: v.flags, i: id2 }; seen.set(v, id2); return out; }
    if (v instanceof ArrayBuffer) {
      if (v.resizable || v.growable) throw dataCloneError('A resizable ArrayBuffer cannot be cloned in this slice.');
      return { t: 'buf', v: bytesToB64(new Uint8Array(v)), i: id2 };
    }
    if (typeof SharedArrayBuffer === 'function' && v instanceof SharedArrayBuffer) throw dataCloneError('A SharedArrayBuffer cannot be cloned in this slice.');
    if (typeof ArrayBuffer === 'function' && ArrayBuffer.isView(v)) {
      var b = (v.buffer instanceof ArrayBuffer) ? v.buffer : v.buffer.slice(0);
      var tag = (v instanceof DataView) ? 'dv' : v.constructor.name;
      return { t: 'view', k: tag, v: bytesToB64(new Uint8Array(b)), o: v.byteOffset, l: (v instanceof DataView) ? v.byteLength : v.length, i: id2 };
    }
    if (v instanceof Map) {
      out = { t: 'map', v: [], i: id2 };
      v.forEach(function (val, key) { out.v.push([encodeWalk(key, seen), encodeWalk(val, seen)]); });
      return out;
    }
    if (v instanceof Set) {
      out = { t: 'set', v: [], i: id2 };
      v.forEach(function (val) { out.v.push(encodeWalk(val, seen)); });
      return out;
    }
    if (Array.isArray(v)) {
      out = { t: 'arr', len: v.length, items: {}, extra: [], sym: [], i: id2 };
      for (var i = 0; i < v.length; i++) if (i in v) out.items[i] = encodeWalk(v[i], seen);
      copyOwn(v, out, seen, true);
      return out;
    }
    if (t === 'object') {
      var proto = Object.getPrototypeOf(v);
      if (proto === Object.prototype || proto === null) {
        out = { t: 'obj', nul: proto === null, props: [], sym: [], i: id2 };
        copyOwn(v, out, seen, false);
        return out;
      }
      if (v instanceof Boolean || v instanceof Number || v instanceof String || (typeof BigInt === 'function' && v instanceof BigInt)) {
        out = { t: 'box', k: (v instanceof Boolean) ? 'b' : (v instanceof Number) ? 'n' : (v instanceof String) ? 's' : 'bi', v: encodeWalk(v.valueOf(), seen), i: id2 };
        seen.set(v, id2);
        return out;
      }
      if (v instanceof Error) {
        var m = ('message' in v) ? v.message : '';
        out = { t: 'err', n: v.constructor && v.constructor.name ? v.constructor.name : 'Error', m: m, i: id2 };
        seen.set(v, id2);
        if (v.cause !== undefined) { try { out.c = encodeWalk(v.cause, seen); } catch (ignored) {} }
        return out;
      }
      if ((typeof Promise === 'function' && v instanceof Promise) ||
          (typeof WeakMap === 'function' && v instanceof WeakMap) ||
          (typeof WeakSet === 'function' && v instanceof WeakSet) ||
          (typeof WeakRef === 'function' && v instanceof WeakRef) ||
          (typeof FinalizationRegistry === 'function' && v instanceof FinalizationRegistry))
        throw dataCloneError('The value cannot be cloned.');
      out = { t: 'obj', nul: false, props: [], sym: [], i: id2 };
      copyOwn(v, out, seen, false);
      return out;
    }
    throw dataCloneError('The value cannot be cloned in this slice.');
  }
  function copyOwn(from, to, seen, isArr) {
    var keys = Object.keys(from);
    for (var i = 0; i < keys.length; i++) {
      if (isArr && String(Math.floor(Number(keys[i]))) === keys[i] && Number(keys[i]) < from.length) continue;
      (to.props || to.extra).push([keys[i], encodeWalk(from[keys[i]], seen)]);
    }
    if (typeof Object.getOwnPropertySymbols === 'function') {
      var syms = Object.getOwnPropertySymbols(from);
      for (var j = 0; j < syms.length; j++) {
        if (Object.prototype.propertyIsEnumerable.call(from, syms[j]))
          to.sym.push([String(syms[j].description), encodeWalk(from[syms[j]], seen)]);
      }
    }
  }
  function __nctIdbEncode(value) {
    var clone = structuredClone(value);
    blobSeq = 0;
    blobReg = new Map();
    var tree = encodeWalk(clone, new Map());
    var blobs = [];
    blobReg.forEach(function (b, id) { blobs.push({ id: id, type: b.type }); });
    return { json: JSON.stringify(tree), blobs: blobs };
  }
  function decodeWalk(n, made) {
    if (n === null || typeof n === 'boolean' || typeof n === 'string') return n;
    if (typeof n === 'number') return n;
    if (n.t === 'undef') return undefined;
    if (n.t === 'n0') return -0;
    if (n.t === 'inf') return n.s > 0 ? Infinity : -Infinity;
    if (n.t === 'nan') return NaN;
    if (n.t === 'big') return BigInt(n.v);
    if (n.t === 'date') return new Date(n.v);
    if (n.t === 're') return new RegExp(n.s, n.f);
    if (n.t === 'buf') return b64ToBytes(n.v).buffer;
    if (n.t === 'view') {
      var raw = b64ToBytes(n.v);
      if (n.k === 'dv') return new DataView(raw.buffer, n.o, n.l);
      var C = self[n.k] || Uint8Array;
      return new C(raw.buffer, n.o, n.l);
    }
    if (n.t === 'blob') return new Blob([b64ToBytes(n.v)], { type: n.type || '' });
    if (n.t === 'ref') return made.get(n.id);
    var out, i;
    if (n.t === 'map') { out = new Map(); made.set(n.i, out); for (i = 0; i < n.v.length; i++) out.set(decodeWalk(n.v[i][0], made), decodeWalk(n.v[i][1], made)); return out; }
    if (n.t === 'set') { out = new Set(); made.set(n.i, out); for (i = 0; i < n.v.length; i++) out.add(decodeWalk(n.v[i], made)); return out; }
    if (n.t === 'arr') {
      out = new Array(n.len); made.set(n.i, out);
      for (var k in n.items) out[k] = decodeWalk(n.items[k], made);
      for (i = 0; i < n.extra.length; i++) out[n.extra[i][0]] = decodeWalk(n.extra[i][1], made);
      for (i = 0; i < n.sym.length; i++) out[Symbol(n.sym[i][0])] = decodeWalk(n.sym[i][1], made);
      return out;
    }
    if (n.t === 'obj') {
      out = n.nul ? Object.create(null) : {}; made.set(n.i, out);
      for (i = 0; i < n.props.length; i++) out[n.props[i][0]] = decodeWalk(n.props[i][1], made);
      for (i = 0; i < n.sym.length; i++) out[Symbol(n.sym[i][0])] = decodeWalk(n.sym[i][1], made);
      return out;
    }
    if (n.t === 'err') {
      var Cc = self[n.n] || Error;
      try { out = new Cc(n.m); } catch (e2) { out = new Error(n.m); }
      try { out.name = n.n; } catch (e3) {}
      made.set(n.i, out);
      if ('c' in n) { try { out.cause = decodeWalk(n.c, made); } catch (e4) {} }
      return out;
    }
    if (n.t === 'box') {
      var inner = decodeWalk(n.v, made);
      out = n.k === 'b' ? Object(inner === true) : n.k === 'n' ? Object(inner + 0) : n.k === 's' ? Object(String(inner)) : Object(BigInt(inner));
      made.set(n.i, out);
      return out;
    }
    throw dataCloneError('Bad tagged value.');
  }
  function __nctIdbDecode(json) { return decodeWalk(JSON.parse(json), new Map()); }
  function keyNode(kind, v) { return JSON.stringify({ t: kind, v: v }); }
  function toKeyWalk(v, stack) {
    if (typeof v === 'number') {
      if (v !== v) throw dataError('NaN is not a valid key.');
      if (v === Infinity) return '{"t":"ni","s":1}';
      if (v === -Infinity) return '{"t":"ni","s":-1}';
      return keyNode('n', v === 0 ? 0 : v);
    }
    if (typeof v === 'string') return keyNode('s', v);
    if (typeof v === 'bigint') throw dataError('A bigint is not a valid key.');
    if (typeof v === 'object' && v !== null) {
      if (v instanceof Date) {
        var ms = v.getTime();
        if (ms !== ms) throw dataError('An invalid Date is not a valid key.');
        return keyNode('d', ms);
      }
      if (v instanceof ArrayBuffer) {
        if (v.resizable || v.growable) throw dataError('A resizable ArrayBuffer is not a valid key.');
        return keyNode('b', bytesToB64(new Uint8Array(v)));
      }
      if (typeof ArrayBuffer === 'function' && ArrayBuffer.isView(v)) {
        var bb = v.buffer.slice(v.byteOffset, v.byteOffset + v.byteLength);
        return keyNode('b', bytesToB64(new Uint8Array(bb)));
      }
      if (Array.isArray(v)) {
        if (stack.indexOf(v) >= 0) throw dataError('A key must not contain itself.');
        stack.push(v);
        var parts = [];
        for (var i = 0; i < v.length; i++) {
          if (!(i in v)) { stack.pop(); throw dataError('A key array must have no holes.'); }
          parts.push(toKeyWalk(v[i], stack));
        }
        stack.pop();
        return '{"t":"a","v":[' + parts.join(',') + ']}';
      }
    }
    throw dataError('The value is not a valid key.');
  }
  function __nctIdbToKey(value) { return toKeyWalk(value, []); }
  function __nctIdbKeyToValue(json) {
    var n = JSON.parse(json);
    if (n.t === 'n' || n.t === 'ni') return n.t === 'n' ? n.v : (n.s > 0 ? Infinity : -Infinity);
    if (n.t === 'd' || n.t === 'di') return new Date(n.t === 'd' ? n.v : (n.s > 0 ? Infinity : -Infinity));
    if (n.t === 's') return n.v;
    if (n.t === 'b') return b64ToBytes(n.v).buffer;
    if (n.t === 'a') return n.v.map(function (p) { return __nctIdbKeyToValue(JSON.stringify(p)); });
    throw dataError('Bad canonical key.');
  }
  function splitPath(p) { return p.split('.'); }
  function __nctIdbCheckKeyPath(kp) {
    function one(p) {
      if (typeof p !== 'string') throw syntaxError('A key path must be a string or a list of strings.');
      if (p === '') return;
      try {
        new Function('x', 'return x.' + p + ';');
      } catch (e) {
        throw syntaxError('The key path is invalid.');
      }
    }
    if (typeof kp === 'string') { one(kp); return JSON.stringify(kp); }
    if (Array.isArray(kp)) {
      if (kp.length === 0) throw syntaxError('A key path list must not be empty.');
      for (var i = 0; i < kp.length; i++) one(kp[i]);
      return JSON.stringify(kp);
    }
    throw syntaxError('A key path must be a string or a list of strings.');
  }
  function getStep(obj, seg) {
    if (obj === null || obj === undefined) return undefined;
    if (typeof obj !== 'object' && typeof obj !== 'function') return undefined;
    return obj[seg];
  }
  function extractSteps(value, segs) {
    var cur = value;
    for (var i = 0; i < segs.length; i++) {
      if (cur === undefined) return undefined;
      cur = getStep(cur, segs[i]);
    }
    return cur;
  }
  function __nctIdbExtractKey(value, keyPathJson) {
    var kp = JSON.parse(keyPathJson);
    if (typeof kp === 'string') {
      if (kp === '') return __nctIdbToKey(value);
      var got = extractSteps(value, splitPath(kp));
      if (got === undefined) return null;
      return __nctIdbToKey(got);
    }
    var parts = [];
    for (var i = 0; i < kp.length; i++) {
      var one = extractSteps(value, splitPath(kp[i]));
      if (one === undefined) return null;
      parts.push(__nctIdbToKey(one));
    }
    return '{"t":"a","v":[' + parts.join(',') + ']}';
  }
  function __nctIdbExtractIndexKeys(value, keyPathJson, multiEntry) {
    var kp = JSON.parse(keyPathJson);
    var raws = (typeof kp === 'string') ? [extractSteps(value, splitPath(kp))] : kp.map(function (p) { return extractSteps(value, splitPath(p)); });
    for (var i = 0; i < raws.length; i++) if (raws[i] === undefined) return [];
    var out = [];
    for (var j = 0; j < raws.length; j++) {
      if (multiEntry && Array.isArray(raws[j])) {
        for (var k = 0; k < raws[j].length; k++) {
          if (!(k in raws[j])) continue;
          try { out.push(__nctIdbToKey(raws[j][k])); } catch (e) { }
        }
      } else {
        try { out.push(__nctIdbToKey(raws[j])); } catch (e) { return []; }
      }
    }
    return out;
  }
  function __nctIdbInjectKey(value, keyPathJson, keyJson) {
    var kp = JSON.parse(keyPathJson);
    if (typeof kp !== 'string' || kp === '') throw dataCloneError('A generated key cannot be injected here.');
    var key = __nctIdbKeyToValue(keyJson);
    var segs = splitPath(kp);
    var cur = value;
    for (var i = 0; i < segs.length - 1; i++) {
      var nx = getStep(cur, segs[i]);
      if (nx === null || (typeof nx !== 'object' && typeof nx !== 'function')) throw dataCloneError('The key path collides with a scalar.');
      cur = nx;
    }
    cur[segs[segs.length - 1]] = key;
    return value;
  }
  function __nctIdbTakeBlob(id) {
    var b = blobReg.get(id);
    blobReg.delete(id);
    return b;
  }
  return {
    encode: __nctIdbEncode,
    decode: __nctIdbDecode,
    toKey: __nctIdbToKey,
    keyToValue: __nctIdbKeyToValue,
    extractKey: __nctIdbExtractKey,
    extractIndexKeys: __nctIdbExtractIndexKeys,
    injectKey: __nctIdbInjectKey,
    takeBlob: __nctIdbTakeBlob,
    checkKeyPath: __nctIdbCheckKeyPath
  };
})();
""";

    // ---- C# -> script bridge calls (engine callbacks) ----

    private IntPtr CallIdbFunction(IntPtr fn, params IntPtr[] argv)
    {
        var global = JSContextGetGlobalObject(context);
        IntPtr argBlock = IntPtr.Zero;
        if (argv.Length > 0)
        {
            argBlock = Marshal.AllocHGlobal(IntPtr.Size * argv.Length);
            for (int i = 0; i < argv.Length; i++) Marshal.WriteIntPtr(argBlock, i * IntPtr.Size, argv[i]);
        }
        try
        {
            var result = JSObjectCallAsFunction(context, fn, global, (nuint)argv.Length, argBlock, out var ex);
            if (ex != IntPtr.Zero) throw IdbJsError(ex);
            return result;
        }
        finally { if (argBlock != IntPtr.Zero) Marshal.FreeHGlobal(argBlock); }
    }

    private IdbJsException IdbJsError(IntPtr thrown)
    {
        string name = "UnknownError", message = "";
        try
        {
            if (JSValueIsObject(context, thrown))
            {
                var nameValue = GetNamedProp(context, thrown, "name");
                if (nameValue != IntPtr.Zero && !JSValueIsUndefined(context, nameValue) && !JSValueIsNull(context, nameValue))
                    name = ToManagedString(context, nameValue);
                var messageValue = GetNamedProp(context, thrown, "message");
                if (messageValue != IntPtr.Zero && !JSValueIsUndefined(context, messageValue) && !JSValueIsNull(context, messageValue))
                    message = ToManagedString(context, messageValue);
            }
            else message = ToManagedString(context, thrown);
        }
        catch { }
        return new IdbJsException(name, message);
    }

    private string IdbEncodeValue(IntPtr value) => IdbFinalizeEncodedObject(CallIdbFunction(idbEncodeFn, value));

    /// <summary>Drains an encode() {json, blobs} result into storable
    /// tagged JSON, resolving blob references inline.</summary>
    private string IdbFinalizeEncodedObject(IntPtr result)
    {
        var jsonValue = GetNamedProp(context, result, "json");
        string json = ToManagedString(context, jsonValue);
        var blobsValue = GetNamedProp(context, result, "blobs");
        var lengthValue = GetNamedProp(context, blobsValue, "length");
        int count = (int)JSValueToNumber(context, lengthValue, out _);
        for (int i = 0; i < count; i++)
        {
            var entry = GetNamedProp(context, blobsValue, i.ToString());
            var idValue = GetNamedProp(context, entry, "id");
            int id = (int)JSValueToNumber(context, idValue, out _);
            var blobValue = CallIdbFunction(idbTakeBlobFn, JSValueMakeNumber(context, id));
            var priv = JSObjectGetPrivate(blobValue);
            object? target = priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target;
            if (target is not BlobHolder holder)
                throw new IdbJsException("DataCloneError", "A stored Blob vanished before it could be read.");
            var typeText = JsonEncodedText(holder.State.Type ?? "");
            var node = "{\"t\":\"blob\",\"type\":" + typeText + ",\"v\":\"" + Convert.ToBase64String(holder.State.Data) + "\"}";
            json = json.Replace("{\"t\":\"blobref\",\"id\":" + id + "}", node, StringComparison.Ordinal);
        }
        return json;
    }

    private static string JsonEncodedText(string value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) writer.WriteStringValue(value);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private IntPtr IdbDecodeValue(string json)
    {
        var jsonValue = MakeString(context, json);
        return CallIdbFunction(idbDecodeFn, jsonValue);
    }

    private string IdbToKey(IntPtr value) => ToManagedString(context, CallIdbFunction(idbToKeyFn, value));

    private IntPtr IdbKeyToValue(string canonicalJson)
    {
        var jsonValue = MakeString(context, canonicalJson);
        return CallIdbFunction(idbKeyToValueFn, jsonValue);
    }

    private string? IdbScriptExtractKey(string valueJson, string keyPathJson)
    {
        // The shim parses and decodes the tagged text itself: pass it
        // raw (pre-parsing here would stringify back to
        // "[object Object]").
        var value = MakeString(context, valueJson);
        var keyPath = MakeString(context, keyPathJson);
        var result = CallIdbFunction(idbExtractKeyFn, value, keyPath);
        return JSValueIsNull(context, result) || JSValueIsUndefined(context, result)
            ? null : ToManagedString(context, result);
    }

    private IReadOnlyList<string> IdbScriptExtractIndexKeys(string valueJson, string keyPathJson, bool multiEntry)
    {
        // Same raw-text rule as IdbScriptExtractKey: the shim parses.
        var value = MakeString(context, valueJson);
        var keyPath = MakeString(context, keyPathJson);
        var multi = JSValueMakeBoolean(context, multiEntry);
        var result = CallIdbFunction(idbExtractIndexKeysFn, value, keyPath, multi);
        var lengthValue = GetNamedProp(context, result, "length");
        int count = (int)JSValueToNumber(context, lengthValue, out _);
        var keys = new List<string>(count);
        for (int i = 0; i < count; i++)
            keys.Add(ToManagedString(context, GetNamedProp(context, result, i.ToString())));
        return keys;
    }

    private string IdbScriptInjectKey(string valueJson, string keyPathJson, string keyJson)
    {
        var value = MakeString(context, valueJson);
        var keyPath = MakeString(context, keyPathJson);
        var key = MakeString(context, keyJson);
        var result = CallIdbFunction(idbInjectKeyFn, value, keyPath, key);
        return IdbFinalizeEncodedObject(result);
    }

    private string IdbCheckKeyPath(IntPtr keyPathValue)
    {
        var result = CallIdbFunction(idbCheckKeyPathFn, keyPathValue);
        return ToManagedString(context, result);
    }

    // ---- event plumbing ----

    private static IntPtr GetIdbHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = IdbTargetOf(ctx, obj);
        var name = Utf8FromJsString(propertyName);
        if (target is not null && name.StartsWith("on", StringComparison.Ordinal)
            && target.HandlerProps.TryGetValue(name[2..], out var fn)) return fn;
        return JSValueMakeNull(ctx);
    }

    private static bool SetIdbHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = IdbTargetOf(ctx, obj);
        var name = Utf8FromJsString(propertyName);
        if (target is null || !name.StartsWith("on", StringComparison.Ordinal)) return true;
        var bindings = target.Bindings;
        var type = name[2..];
        if (!bindings.listeners.TryGetValue(target.Key, out var byType))
            bindings.listeners[target.Key] = byType = new(StringComparer.Ordinal);
        if (!byType.TryGetValue(type, out var list)) byType[type] = list = [];
        var old = list.FindIndex(e => e.IsHandlerProp);
        if (old >= 0)
        {
            JSValueUnprotect(bindings.context, list[old].Function);
            list.RemoveAt(old);
        }
        target.HandlerProps.Remove(type);
        if (JSValueIsObject(ctx, value) && IsFunctionValue(ctx, value))
        {
            JSValueProtect(bindings.context, value);
            list.Add(new ListenerEntry(value, false, false, true));
            target.HandlerProps[type] = value;
        }
        return true;
    }

    private static readonly GetPropertyCallback getIdbHandler = GetIdbHandler;
    private static readonly SetPropertyCallback setIdbHandler = SetIdbHandler;

    /// <summary>Fires a plain event at an IDB wrapper: at-target
    /// listeners in registration order, handler props included
    /// (they ride the same registry slot). Returns whether the
    /// default was prevented and whether a listener threw (with
    /// the first error's name/message).</summary>
    private bool IdbDispatch(IdbTarget target, string type, IntPtr eventObject, out bool listenerThrew, out string throwName, out string throwMessage)
    {
        listenerThrew = false;
        throwName = "";
        throwMessage = "";
        if (!listeners.TryGetValue(target.Key, out var byType) || !byType.TryGetValue(type, out var list) || list.Count == 0)
            return false;
        var state = new EventState { Type = type, TargetObject = target.Object, CurrentObject = target.Object, Bindings = this, Phase = 2 };
        var callArgs = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(callArgs, eventObject);
            foreach (var entry in list.ToArray())
            {
                if (entry.Once) RemoveListener(target.Key, type, entry.Function, entry.Capture);
                JSObjectCallAsFunction(context, entry.Function, target.Object, 1, callArgs, out var ex);
                if (ex != IntPtr.Zero)
                {
                    listenerThrew = true;
                    try
                    {
                        var err = IdbJsError(ex);
                        throwName = err.Name;
                        throwMessage = err.Message;
                    }
                    catch { throwName = "UnknownError"; }
                    DispatchErrors.Add(ToManagedString(context, ex));
                    break;
                }
                if (state.StoppedImmediate) break;
            }
        }
        finally { Marshal.FreeHGlobal(callArgs); state.Phase = 0; state.CurrentObject = IntPtr.Zero; }
        return state.Prevented;
    }

    private IntPtr IdbPlainEvent(string type, IntPtr targetObject)
    {
        var state = new EventState { Type = type, TargetObject = targetObject, CurrentObject = targetObject, Bindings = this, Phase = 2 };
        return JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
    }

    private IntPtr IdbVersionChangeEvent(IdbTarget target, ulong oldVersion, ulong? newVersion)
    {
        var state = new EventState { Type = "versionchange", Kind = "IDBVersionChangeEvent", Bindings = this, Phase = 2 };
        var obj = JSObjectMake(context, idbVersionChangeEventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        state.TargetObject = target.Object;
        state.CurrentObject = target.Object;
        SetProp(obj, "oldVersion", JSValueMakeNumber(context, oldVersion));
        if (newVersion is { } v) SetProp(obj, "newVersion", JSValueMakeNumber(context, v));
        else SetProp(obj, "newVersion", JSValueMakeNull(context));
        return obj;
    }

    // ---- target resolvers (brand checks) ----

    private static DomBindings? IdbBindingsFor(IntPtr ctx, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null || bindings.idbEngine is null)
        {
            exception = MakeNamedErrorStatic(ctx, "UnknownError", "IndexedDB is not available in this context.");
            return null;
        }
        return bindings;
    }

    private static IntPtr IdbIllegal(IntPtr ctx, out IntPtr exception)
    {
        exception = MakeNamedErrorStatic(ctx, "TypeError", "Illegal invocation");
        return JSValueMakeUndefined(ctx);
    }

    private IdbTarget? IdbThisTarget(IntPtr thisObject, object? stateKind, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = IdbTargetOf(context, thisObject);
        if (target is null || target.Bindings != this)
        {
            exception = MakeNamedError("TypeError", "Illegal invocation");
            return null;
        }
        if (stateKind is not null)
        {
            bool ok = stateKind switch
            {
                "request" => target.State is IdbRequestState,
                "database" => target.State is IdbConnectionState,
                "transaction" => target.State is IdbTransactionState,
                "store" => target.State is IdbStoreState,
                "index" => target.State is IdbIndexState,
                "cursor" => target.State is IdbCursorState,
                "keyrange" => target.State is IdbKeyRangeState,
                "record" => target.State is IdbRecordView,
                "stringlist" => target.State is IdbStringListState,
                "factory" => target.State is null,
                _ => false,
            };
            if (!ok)
            {
                exception = MakeNamedError("TypeError", "Illegal invocation");
                return null;
            }
        }
        return target;
    }

    private static IntPtr IdbArg(IntPtr arguments, nuint count, int index, IntPtr ctx)
        => index < (int)count ? Marshal.ReadIntPtr(arguments, index * IntPtr.Size) : JSValueMakeUndefined(ctx);

    private static string IdbString(IntPtr ctx, IntPtr value) => ToManagedString(ctx, value);

    private static ulong? IdbVersionArg(IntPtr ctx, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (JSValueIsUndefined(ctx, value) || JSValueIsNull(ctx, value)) return null;
        double d = JSValueToNumber(ctx, value, out var numberEx);
        if (numberEx != IntPtr.Zero)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "The version must be an unsigned integer.");
            return null;
        }
        if (double.IsNaN(d) || double.IsInfinity(d) || d < 0 || d > 18446744073709551615.0)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "The version is out of range.");
            return null;
        }
        return (ulong)Math.Truncate(d);
    }

    // ---- IDBFactory ----

    private static readonly CallAsFunctionCallback callIdbOpen = CallIdbOpen;
    private static readonly CallAsFunctionCallback callIdbDeleteDatabase = CallIdbDeleteDatabase;
    private static readonly CallAsFunctionCallback callIdbDatabases = CallIdbDatabases;
    private static readonly CallAsFunctionCallback callIdbCmp = CallIdbCmp;

    private static IntPtr CallIdbOpen(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = IdbBindingsFor(ctx, out exception);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        if (bindings.IdbThisTarget(thisObject, "factory", out exception) is null) return JSValueMakeUndefined(ctx);
        return bindings.IdbOpenImpl(ctx, IdbArg(arguments, count, 0, ctx), IdbArg(arguments, count, 1, ctx), out exception);
    }

    private IntPtr IdbOpenImpl(IntPtr ctx, IntPtr nameValue, IntPtr versionValue, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        string origin = SerializedOrigin();
        if (origin == "null")
        {
            exception = MakeNamedError("SecurityError", "IndexedDB is not available for an opaque origin.");
            return JSValueMakeUndefined(ctx);
        }
        string name = IdbString(ctx, nameValue);
        ulong? version = IdbVersionArg(ctx, versionValue, out exception);
        if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
        if (version == 0)
        {
            exception = MakeNamedError("TypeError", "The version must not be 0.");
            return JSValueMakeUndefined(ctx);
        }
        var requestTarget = NewIdbTarget(new IdbRequestState { IsOpenRequest = true, OpKind = "open" }, idbOpenRequestClass);
        var state = (IdbRequestState)requestTarget.State!;
        var openState = new IdbOpenState { Request = state, IsDelete = false, OldVersion = 0, NewVersion = version };
        var open = idbEngine!.BeginOpen(origin, name, version);
        state.OpenId = open.Id;
        idbOpens[open.Id] = openState;
        idbRequestTargets[state] = requestTarget;
        return requestTarget.Object;
    }

    private static IntPtr CallIdbDeleteDatabase(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = IdbBindingsFor(ctx, out exception);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        if (bindings.IdbThisTarget(thisObject, "factory", out exception) is null) return JSValueMakeUndefined(ctx);
        string origin = bindings.SerializedOrigin();
        if (origin == "null")
        {
            exception = bindings.MakeNamedError("SecurityError", "IndexedDB is not available for an opaque origin.");
            return JSValueMakeUndefined(ctx);
        }
        string name = IdbString(ctx, IdbArg(arguments, count, 0, ctx));
        var requestTarget = bindings.NewIdbTarget(new IdbRequestState { IsOpenRequest = true, OpKind = "delete" }, bindings.idbOpenRequestClass);
        var state = (IdbRequestState)requestTarget.State!;
        var open = bindings.idbEngine!.BeginDelete(origin, name);
        state.OpenId = open.Id;
        bindings.idbOpens[open.Id] = new IdbOpenState { Request = state, IsDelete = true };
        bindings.idbRequestTargets[state] = requestTarget;
        return requestTarget.Object;
    }

    private static IntPtr CallIdbDatabases(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = IdbBindingsFor(ctx, out exception);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        if (bindings.IdbThisTarget(thisObject, "factory", out exception) is null) return JSValueMakeUndefined(ctx);
        string origin = bindings.SerializedOrigin();
        if (origin == "null")
        {
            exception = bindings.MakeNamedError("SecurityError", "IndexedDB is not available for an opaque origin.");
            return JSValueMakeUndefined(ctx);
        }
        var store = bindings.IdbDatabases.GetStore(origin);
        var entries = store.ListDatabases();
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var (dbName, version) in entries)
            {
                writer.WriteStartObject();
                writer.WriteString("name", dbName);
                writer.WriteNumber("version", version);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        string json = Encoding.UTF8.GetString(stream.ToArray());
        var parse = bindings.EvaluateFunction("((function (s) { return Promise.resolve(JSON.parse(s)); }))");
        var argBlock = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(argBlock, MakeString(bindings.context, json));
            var result = JSObjectCallAsFunction(bindings.context, parse, JSContextGetGlobalObject(bindings.context), 1, argBlock, out exception);
            return result;
        }
        finally { Marshal.FreeHGlobal(argBlock); }
    }

    private static IntPtr CallIdbCmp(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = IdbBindingsFor(ctx, out exception);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        if (bindings.IdbThisTarget(thisObject, "factory", out exception) is null) return JSValueMakeUndefined(ctx);
        if (count < 2)
        {
            exception = bindings.MakeNamedError("TypeError", "cmp requires two arguments.");
            return JSValueMakeUndefined(ctx);
        }
        try
        {
            var first = IdbKey.ParseCanonicalJson(bindings.IdbToKey(IdbArg(arguments, count, 0, ctx)));
            var second = IdbKey.ParseCanonicalJson(bindings.IdbToKey(IdbArg(arguments, count, 1, ctx)));
            return JSValueMakeNumber(ctx, IdbKey.Compare(first, second));
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    // ---- IDBRequest getters ----

    private static readonly GetPropertyCallback getIdbRequestResult = GetIdbRequestResult;
    private static readonly GetPropertyCallback getIdbRequestError = GetIdbRequestError;
    private static readonly GetPropertyCallback getIdbRequestSource = GetIdbRequestSource;
    private static readonly GetPropertyCallback getIdbRequestTransaction = GetIdbRequestTransaction;
    private static readonly GetPropertyCallback getIdbRequestReadyState = GetIdbRequestReadyState;

    private static IdbRequestState? IdbRequestOf(IntPtr obj, DomBindings bindings, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = bindings.IdbThisTarget(obj, "request", out exception);
        if (target is null) return null;
        var request = (IdbRequestState)target.State!;
        if (request.IsOpenRequest && request.Handle is null && !request.Done)
        {
            // An open request before its operation finishes.
            return request;
        }
        return request;
    }

    private static IntPtr GetIdbRequestResult(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null || IdbRequestOf(obj, bindings, out exception) is not { } request) return JSValueMakeUndefined(ctx);
        if (!request.Done)
        {
            // An open request exposes the upgrade connection while
            // upgradeneeded runs (readyState stays pending until
            // success or error). A positioned cursor request also
            // stays pending across positions: its result is the live
            // cursor (or undefined once exhausted). Every other
            // pending request throws.
            if (request.IsOpenRequest && bindings.idbOpens.TryGetValue(request.OpenId, out var live) && live.UpgradeDbTarget is { } upgrade)
                return upgrade.Object;
            if (request.OpKind == "cursor")
            {
                try { return bindings.IdbRequestResultValue(request); }
                catch (IdbJsException ex)
                {
                    exception = bindings.MakeNamedError(ex.Name, ex.Message);
                    return JSValueMakeUndefined(ctx);
                }
            }
            exception = bindings.MakeNamedError("InvalidStateError", "The request is still pending.");
            return JSValueMakeUndefined(ctx);
        }
        // A request that cannot be honored must fail, never escape
        // through the native boundary: an unexpected managed error
        // becomes UnknownError rather than killing the process.
        try { return bindings.IdbRequestResultValue(request); }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (Exception ex)
        {
            exception = bindings.MakeNamedError("UnknownError", ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr IdbRequestResultValue(IdbRequestState request)
    {
        if (request.IsOpenRequest)
        {
            if (request.OpenConnectionTarget is { } settled) return settled.Object;
            if (!idbOpens.TryGetValue(request.OpenId, out var open) || open.ConnectionTarget is null)
                return JSValueMakeUndefined(context);
            return open.ConnectionTarget.Object;
        }
        if (request.OpKind == "cursor")
        {
            if (request.CursorExhausted || request.CursorId is not { } cursorId || !idbCursors.TryGetValue(cursorId, out var cursor))
                return JSValueMakeUndefined(context);
            return cursor.Object;
        }
        if (request.OpKind == "getAllRecords") return CachedRecords(request);
        return request.OpKind switch
        {
            "put" or "add" or "getKey" or "cursorWrite" => CachedDecode(request, "result", request.KeyJson ?? "null", key: true),
            "count" => JSValueMakeNumber(context, request.Count ?? 0),
            // A missing key decodes to undefined, not null: the
            // store reports absence as C# null, while a stored null
            // arrives as the JSON text "null".
            "get" => request.ValueJson is null
                ? JSValueMakeUndefined(context)
                : CachedDecode(request, "result", request.ValueJson, key: false),
            "getAll" => CachedDecodeArray(request, "result", request.ValueJson ?? "[]", key: false),
            "getAllKeys" => CachedDecodeArray(request, "result", request.ValueJson ?? "[]", key: true),
            _ => JSValueMakeUndefined(context),
        };
    }

    /// <summary>Decodes a getAll/getAllKeys envelope (a JSON array of
    /// tagged nodes) element by element: the untagged array itself is
    /// not a value, only its items are.</summary>
    private IntPtr CachedDecodeArray(IdbRequestState request, string slot, string json, bool key)
    {
        if (request.DecodedCache.TryGetValue(slot, out var cached)) return cached;
        var items = new List<IntPtr>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
                foreach (var element in document.RootElement.EnumerateArray())
                    items.Add(key ? IdbKeyToValue(element.GetRawText()) : IdbDecodeValue(element.GetRawText()));
        }
        catch (JsonException ex)
        {
            throw new IdbJsException("UnknownError", "A stored value failed to decode: " + ex.Message);
        }
        var block = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(items.Count, 1));
        try
        {
            for (int i = 0; i < items.Count; i++) Marshal.WriteIntPtr(block, i * IntPtr.Size, items[i]);
            var array = JSObjectMakeArray(context, (nuint)items.Count, block, out var arrayEx);
            if (arrayEx != IntPtr.Zero) throw IdbJsError(arrayEx);
            JSValueProtect(context, array);
            request.DecodedCache[slot] = array;
            return array;
        }
        finally { Marshal.FreeHGlobal(block); }
    }

    private IntPtr CachedDecode(IdbRequestState request, string slot, string json, bool key)
    {
        if (request.DecodedCache.TryGetValue(slot, out var cached)) return cached;
        IntPtr value = key ? IdbKeyToValue(json) : IdbDecodeValue(json);
        JSValueProtect(context, value);
        request.DecodedCache[slot] = value;
        return value;
    }

    private IntPtr CachedRecords(IdbRequestState request)
    {
        if (request.DecodedCache.TryGetValue("result", out var cached)) return cached;
        var wrappers = new List<IntPtr>();
        try
        {
            using var document = JsonDocument.Parse(request.ValueJson ?? "[]");
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in document.RootElement.EnumerateArray())
                {
                    var view = new IdbRecordView
                    {
                        KeyJson = element.GetProperty("key").GetRawText(),
                        PrimaryJson = element.GetProperty("primaryKey").GetRawText(),
                        ValueJson = element.GetProperty("value").GetRawText(),
                    };
                    wrappers.Add(NewIdbTarget(view, idbRecordClass).Object);
                }
            }
        }
        catch (JsonException ex)
        {
            throw new IdbJsException("UnknownError", "A stored record failed to decode: " + ex.Message);
        }
        var block = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(wrappers.Count, 1));
        try
        {
            for (int i = 0; i < wrappers.Count; i++) Marshal.WriteIntPtr(block, i * IntPtr.Size, wrappers[i]);
            var array = JSObjectMakeArray(context, (nuint)wrappers.Count, block, out var arrayEx);
            if (arrayEx != IntPtr.Zero) throw IdbJsError(arrayEx);
            JSValueProtect(context, array);
            request.DecodedCache["result"] = array;
            return array;
        }
        finally { Marshal.FreeHGlobal(block); }
    }

    private static IntPtr GetIdbRequestError(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null || IdbRequestOf(obj, bindings, out exception) is not { } request) return JSValueMakeUndefined(ctx);
        if (!request.Done)
        {
            exception = bindings.MakeNamedError("InvalidStateError", "The request is still pending.");
            return JSValueMakeUndefined(ctx);
        }
        if (request.ErrorName is null) return JSValueMakeNull(ctx);
        if (request.DecodedCache.TryGetValue("error", out var cached)) return cached;
        var error = bindings.MakeNamedError(request.ErrorName, request.ErrorMessage ?? "");
        JSValueProtect(bindings.context, error);
        request.DecodedCache["error"] = error;
        return error;
    }

    private static IntPtr GetIdbRequestSource(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null || IdbRequestOf(obj, bindings, out exception) is not { } request) return JSValueMakeUndefined(ctx);
        return SourceObject(request) ?? JSValueMakeNull(ctx);
    }

    private static IntPtr? SourceObject(IdbRequestState request) => request.Source switch
    {
        IdbTarget target => target.Object,
        IntPtr ptr when ptr != IntPtr.Zero => ptr,
        _ => null,
    };

    private static IntPtr GetIdbRequestTransaction(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null || IdbRequestOf(obj, bindings, out exception) is not { } request) return JSValueMakeUndefined(ctx);
        if (request.IsOpenRequest)
        {
            if (bindings.idbOpens.TryGetValue(request.OpenId, out var open) && open.UpgradeTxTarget is { } upgradeTx)
                return upgradeTx.Object;
            return JSValueMakeNull(ctx);
        }
        return request.Tx is { } finished && finished.Target is { } target ? target.Object : JSValueMakeNull(ctx);
    }

    private static IntPtr GetIdbRequestReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null || IdbRequestOf(obj, bindings, out exception) is not { } request) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, request.Done ? "done" : "pending");
    }

    // ---- IDBDatabase ----

    private static readonly GetPropertyCallback getIdbDatabaseName = GetIdbDatabaseName;
    private static readonly GetPropertyCallback getIdbDatabaseVersion = GetIdbDatabaseVersion;
    private static readonly GetPropertyCallback getIdbDatabaseStoreNames = GetIdbDatabaseStoreNames;
    private static readonly CallAsFunctionCallback callIdbTransaction = CallIdbTransaction;
    private static readonly CallAsFunctionCallback callIdbClose = CallIdbClose;
    private static readonly CallAsFunctionCallback callIdbCreateObjectStore = CallIdbCreateObjectStore;
    private static readonly CallAsFunctionCallback callIdbDeleteObjectStore = CallIdbDeleteObjectStore;

    private static IdbConnectionState? IdbConnOf(IntPtr obj, DomBindings bindings, out IntPtr exception)
    {
        var target = bindings.IdbThisTarget(obj, "database", out exception);
        return target is null ? null : (IdbConnectionState)target.State!;
    }

    private static IntPtr GetIdbDatabaseName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(obj, bindings, out exception);
        return state is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, state.DbName);
    }

    private static IntPtr GetIdbDatabaseVersion(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(obj, bindings, out exception);
        return state is null ? JSValueMakeUndefined(ctx) : JSValueMakeNumber(ctx, state.Version);
    }

    private static IntPtr GetIdbDatabaseStoreNames(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(obj, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        var local = state;
        return bindings!.NewIdbStringList(() => bindings.IdbDatabases.GetStore(local.Origin).ListStores(local.DbName).Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal).ToList());
    }

    private static IntPtr CallIdbTransaction(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        try { return bindings!.IdbTransactionImpl(state, IdbArg(arguments, count, 0, ctx), IdbArg(arguments, count, 1, ctx), IdbArg(arguments, count, 2, ctx)); }
        catch (IdbRequestException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr IdbTransactionImpl(IdbConnectionState state, IntPtr namesValue, IntPtr modeValue, IntPtr optionsValue)
    {
        if (state.Closed || state.Conn.Closed)
            throw new IdbRequestException("InvalidStateError", "The connection is closed.");
        var names = new List<string>();
        if (JSValueIsUndefined(context, namesValue))
            throw new IdbRequestException("TypeError", "A store name or list of names is required.");
        if (JSValueIsObject(context, namesValue) && !IsStringObject(namesValue))
        {
            var lengthValue = GetNamedProp(context, namesValue, "length");
            int length = JSValueIsUndefined(context, lengthValue) ? -1 : (int)JSValueToNumber(context, lengthValue, out _);
            if (length < 0) throw new IdbRequestException("TypeError", "The store names must be a string or a list.");
            for (int i = 0; i < length; i++)
                names.Add(ToManagedString(context, JSObjectGetPropertyAtIndex(context, namesValue, (uint)i, out _)));
        }
        else names.Add(ToManagedString(context, namesValue));
        if (names.Count == 0)
            throw new IdbRequestException("InvalidAccessError", "The transaction scope must not be empty.");
        var known = IdbDatabases.GetStore(state.Origin).ListStores(state.DbName).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in names)
            if (!known.Contains(name))
                throw new IdbRequestException("NotFoundError", $"No object store named '{name}'.");
        string modeText = JSValueIsUndefined(context, modeValue) ? "readonly" : ToManagedString(context, modeValue);
        var mode = modeText switch
        {
            "readonly" => IdbTransactionMode.ReadOnly,
            "readwrite" => IdbTransactionMode.ReadWrite,
            "versionchange" => throw new IdbRequestException("TypeError", "A versionchange transaction cannot be created directly."),
            _ => throw new IdbRequestException("TypeError", "The mode must be readonly or readwrite."),
        };
        string durability = "default";
        if (!JSValueIsUndefined(context, optionsValue) && !JSValueIsNull(context, optionsValue))
        {
            if (!JSValueIsObject(context, optionsValue))
                throw new IdbRequestException("TypeError", "The options must be an object.");
            var durabilityValue = GetNamedProp(context, optionsValue, "durability");
            if (!JSValueIsUndefined(context, durabilityValue))
            {
                durability = ToManagedString(context, durabilityValue);
                if (durability is not ("default" or "strict" or "relaxed"))
                    throw new IdbRequestException("TypeError", "The durability must be default, strict or relaxed.");
            }
        }
        var tx = idbEngine!.BeginTransaction(state.Conn, names, mode);
        var txState = new IdbTransactionState { Tx = tx, Conn = state };
        var target = NewIdbTarget(txState, idbTransactionClass);
        txState.Target = target;
        idbTxByTx[tx] = txState;
        SetProp(target.Object, "_idbDurability", MakeString(context, durability));
        return target.Object;
    }

    private bool IsStringObject(IntPtr value)
    {
        var tag = EvaluateFunction("((function (v) { return Object.prototype.toString.call(v); }))");
        var result = CallIdbFunction(tag, value);
        return ToManagedString(context, result) == "[object String]";
    }

    private static IntPtr CallIdbClose(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (!state.Closed)
        {
            state.Closed = true;
            bindings!.idbEngine!.CloseConnection(state.Conn);
        }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIdbCreateObjectStore(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        try { return bindings!.IdbCreateObjectStoreImpl(state, IdbArg(arguments, count, 0, ctx), IdbArg(arguments, count, 1, ctx)); }
        catch (IdbRequestException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr IdbCreateObjectStoreImpl(IdbConnectionState state, IntPtr nameValue, IntPtr optionsValue)
    {
        var tx = CurrentUpgradeTransaction(state);
        string name = ToManagedString(context, nameValue);
        string? keyPathJson = null;
        bool autoIncrement = false;
        if (!JSValueIsUndefined(context, optionsValue) && !JSValueIsNull(context, optionsValue))
        {
            if (!JSValueIsObject(context, optionsValue))
                throw new IdbRequestException("TypeError", "The options must be an object.");
            var keyPathValue = GetNamedProp(context, optionsValue, "keyPath");
            if (!JSValueIsUndefined(context, keyPathValue) && !JSValueIsNull(context, keyPathValue))
                keyPathJson = IdbCheckKeyPath(keyPathValue);
            var autoValue = GetNamedProp(context, optionsValue, "autoIncrement");
            if (!JSValueIsUndefined(context, autoValue) && !JSValueIsNull(context, autoValue))
                autoIncrement = JSValueToBoolean(context, autoValue);
        }
        idbEngine!.ExecuteSchema(tx.Tx, new IdbCreateStoreOp(name, keyPathJson, autoIncrement));
        return NewIdbStoreHandle(tx, name).Object;
    }

    private IdbTransactionState CurrentUpgradeTransaction(IdbConnectionState state)
    {
        foreach (var open in idbOpens.Values)
            if (open.UpgradeTx is { } tx && !tx.Tx.Finished && ReferenceEquals(tx.Conn, state))
                return tx;
        throw new IdbRequestException("InvalidStateError", "Schema changes are only allowed in an upgrade transaction.");
    }

    private static IntPtr CallIdbDeleteObjectStore(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbConnOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        try
        {
            var tx = bindings!.CurrentUpgradeTransaction(state);
            string name = ToManagedString(ctx, IdbArg(arguments, count, 0, ctx));
            bindings.idbEngine!.ExecuteSchema(tx.Tx, new IdbDeleteStoreOp(name));
        }
        catch (IdbRequestException ex) { exception = bindings!.MakeNamedError(ex.Name, ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    // ---- IDBTransaction ----

    private static readonly GetPropertyCallback getIdbTransactionStoreNames = GetIdbTransactionStoreNames;
    private static readonly GetPropertyCallback getIdbTransactionMode = GetIdbTransactionMode;
    private static readonly GetPropertyCallback getIdbTransactionDurability = GetIdbTransactionDurability;
    private static readonly GetPropertyCallback getIdbTransactionDb = GetIdbTransactionDb;
    private static readonly GetPropertyCallback getIdbTransactionError = GetIdbTransactionError;
    private static readonly CallAsFunctionCallback callIdbObjectStore = CallIdbObjectStore;
    private static readonly CallAsFunctionCallback callIdbCommit = CallIdbCommit;
    private static readonly CallAsFunctionCallback callIdbAbort = CallIdbAbort;

    private static IdbTransactionState? IdbTxOf(IntPtr obj, DomBindings bindings, out IntPtr exception)
    {
        var target = bindings.IdbThisTarget(obj, "transaction", out exception);
        return target is null ? null : (IdbTransactionState)target.State!;
    }

    private static IntPtr GetIdbTransactionStoreNames(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(obj, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        IReadOnlyList<string> names = state.Tx.Mode == IdbTransactionMode.VersionChange
            ? bindings!.IdbDatabases.GetStore(state.Conn.Origin).ListStores(state.Conn.DbName).Select(s => s.Name).OrderBy(n => n, StringComparer.Ordinal).ToList()
            : state.Tx.Scope.OrderBy(n => n, StringComparer.Ordinal).ToList();
        return bindings!.NewIdbStringList(() => names);
    }

    private static IntPtr GetIdbTransactionMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(obj, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, state.Tx.Mode switch
        {
            IdbTransactionMode.ReadOnly => "readonly",
            IdbTransactionMode.ReadWrite => "readwrite",
            _ => "versionchange",
        });
    }

    private static IntPtr GetIdbTransactionDurability(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(obj, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        var holder = IdbTargetOf(ctx, obj)!;
        var stored = GetNamedProp(ctx, holder.Object, "_idbDurability");
        return JSValueIsUndefined(ctx, stored) ? MakeString(ctx, "default") : stored;
    }

    private static IntPtr GetIdbTransactionDb(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(obj, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        return state.Conn.Target?.Object ?? JSValueMakeNull(ctx);
    }

    private static IntPtr GetIdbTransactionError(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(obj, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (!state.Tx.Aborted || state.Tx.AbortName is null) return JSValueMakeNull(ctx);
        return bindings!.MakeNamedError(state.Tx.AbortName, state.Tx.AbortMessage ?? "");
    }

    private static IntPtr CallIdbObjectStore(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.Tx.Finished || state.Tx.Aborted)
        {
            exception = bindings!.MakeNamedError("InvalidStateError", "The transaction is finished.");
            return JSValueMakeUndefined(ctx);
        }
        string name = ToManagedString(ctx, IdbArg(arguments, count, 0, ctx));
        if (state.Tx.Mode != IdbTransactionMode.VersionChange && !state.Tx.Scope.Contains(name))
        {
            exception = bindings!.MakeNamedError("NotFoundError", $"No object store named '{name}'.");
            return JSValueMakeUndefined(ctx);
        }
        var known = bindings!.IdbDatabases.GetStore(state.Conn.Origin).ListStores(state.Conn.DbName).Any(s => s.Name == name);
        if (!known)
        {
            exception = bindings.MakeNamedError("NotFoundError", $"No object store named '{name}'.");
            return JSValueMakeUndefined(ctx);
        }
        return bindings.NewIdbStoreHandle(state, name).Object;
    }

    private IdbTarget NewIdbStoreHandle(IdbTransactionState tx, string name)
    {
        var target = NewIdbTarget(new IdbStoreState { Tx = tx, StoreName = name }, idbStoreClass);
        return target;
    }

    private long IdbStoreId(IdbTransactionState tx, string name)
    {
        var info = IdbDatabases.GetStore(tx.Conn.Origin).ListStores(tx.Conn.DbName).FirstOrDefault(s => s.Name == name);
        if (info is null) throw new IdbRequestException("NotFoundError", $"No object store named '{name}'.");
        return info.Id;
    }

    private static IntPtr CallIdbCommit(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        try { bindings!.idbEngine!.Commit(state.Tx); }
        catch (IdbRequestException ex) { exception = bindings!.MakeNamedError(ex.Name, ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIdbAbort(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var state = bindings is null ? null : IdbTxOf(thisObject, bindings, out exception);
        if (state is null) return JSValueMakeUndefined(ctx);
        if (state.Tx.Finished || state.Tx.Aborted)
        {
            exception = bindings!.MakeNamedError("InvalidStateError", "The transaction is finished.");
            return JSValueMakeUndefined(ctx);
        }
        bindings!.idbEngine!.AbortTransaction(state.Tx, "AbortError", "The transaction was aborted.");
        return JSValueMakeUndefined(ctx);
    }

    // ---- IDBObjectStore / IDBIndex ----

    private static readonly GetPropertyCallback getIdbStoreName = GetIdbStoreName;
    private static readonly SetPropertyCallback setIdbStoreName = SetIdbStoreName;
    private static readonly GetPropertyCallback getIdbStoreKeyPath = GetIdbStoreKeyPath;
    private static readonly GetPropertyCallback getIdbStoreIndexNames = GetIdbStoreIndexNames;
    private static readonly GetPropertyCallback getIdbStoreTransaction = GetIdbStoreTransaction;
    private static readonly GetPropertyCallback getIdbStoreAutoIncrement = GetIdbStoreAutoIncrement;
    private static readonly CallAsFunctionCallback callIdbPut = CallIdbPut;
    private static readonly CallAsFunctionCallback callIdbAdd = CallIdbAdd;
    private static readonly CallAsFunctionCallback callIdbDelete = CallIdbDelete;
    private static readonly CallAsFunctionCallback callIdbClear = CallIdbClear;
    private static readonly CallAsFunctionCallback callIdbGet = CallIdbGet;
    private static readonly CallAsFunctionCallback callIdbGetKey = CallIdbGetKey;
    private static readonly CallAsFunctionCallback callIdbGetAll = CallIdbGetAll;
    private static readonly CallAsFunctionCallback callIdbGetAllKeys = CallIdbGetAllKeys;
    private static readonly CallAsFunctionCallback callIdbGetAllRecords = CallIdbGetAllRecords;
    private static readonly CallAsFunctionCallback callIdbCount = CallIdbCount;
    private static readonly CallAsFunctionCallback callIdbOpenCursor = CallIdbOpenCursor;
    private static readonly CallAsFunctionCallback callIdbOpenKeyCursor = CallIdbOpenKeyCursor;
    private static readonly CallAsFunctionCallback callIdbIndex = CallIdbIndex;
    private static readonly CallAsFunctionCallback callIdbCreateIndex = CallIdbCreateIndex;
    private static readonly CallAsFunctionCallback callIdbDeleteIndex = CallIdbDeleteIndex;
    private static readonly GetPropertyCallback getIdbIndexName = GetIdbIndexName;
    private static readonly SetPropertyCallback setIdbIndexName = SetIdbIndexName;
    private static readonly GetPropertyCallback getIdbIndexStore = GetIdbIndexStore;
    private static readonly GetPropertyCallback getIdbIndexKeyPath = GetIdbIndexKeyPath;
    private static readonly GetPropertyCallback getIdbIndexMultiEntry = GetIdbIndexMultiEntry;
    private static readonly GetPropertyCallback getIdbIndexUnique = GetIdbIndexUnique;

    private static (IdbStoreState State, IdbTarget Target)? IdbStoreOf(IntPtr obj, DomBindings bindings, out IntPtr exception)
    {
        var target = bindings.IdbThisTarget(obj, "store", out exception);
        return target is null ? null : ((IdbStoreState)target.State!, target);
    }

    private static (IdbIndexState State, IdbTarget Target)? IdbIndexOf(IntPtr obj, DomBindings bindings, out IntPtr exception)
    {
        var target = bindings.IdbThisTarget(obj, "index", out exception);
        return target is null ? null : ((IdbIndexState)target.State!, target);
    }

    private static IntPtr GetIdbStoreName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(obj, bindings, out exception);
        return found is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, found.Value.State.StoreName);
    }

    private static bool SetIdbStoreName(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(obj, bindings, out exception);
        if (found is null) return true;
        try
        {
            var (state, _) = found.Value;
            var tx = bindings!.IdbUpgradeTxOf(state.Tx);
            string next = ToManagedString(ctx, value);
            bindings.idbEngine!.ExecuteSchema(tx.Tx, new IdbRenameStoreOp(state.StoreName, next));
            state.StoreName = next;
        }
        catch (IdbRequestException ex) { exception = bindings!.MakeNamedError(ex.Name, ex.Message); }
        return true;
    }

    private IdbTransactionState IdbUpgradeTxOf(IdbTransactionState tx)
    {
        if (tx.Tx.Mode != IdbTransactionMode.VersionChange || tx.Tx.Finished || tx.Tx.Aborted)
            throw new IdbRequestException("InvalidStateError", "Schema changes are only allowed in an upgrade transaction.");
        return tx;
    }

    private static IntPtr GetIdbStoreKeyPath(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        var info = bindings!.IdbDatabases.GetStore(state.Tx.Conn.Origin).ListStores(state.Tx.Conn.DbName).FirstOrDefault(s => s.Name == state.StoreName);
        if (info?.KeyPathJson is null) return JSValueMakeNull(ctx);
        return bindings.JsonParse(bindings.context, info.KeyPathJson);
    }

    private static IntPtr GetIdbStoreIndexNames(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        var local = state;
        return bindings!.NewIdbStringList(() =>
        {
            var id = bindings.IdbDatabases.GetStore(local.Tx.Conn.Origin).ListStores(local.Tx.Conn.DbName).FirstOrDefault(s => s.Name == local.StoreName)?.Id;
            return id is null ? [] : bindings.IdbDatabases.GetStore(local.Tx.Conn.Origin).ListIndexes(id.Value).Select(i => i.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        });
    }

    private static IntPtr GetIdbStoreTransaction(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(obj, bindings, out exception);
        return found?.State.Tx.Target?.Object ?? JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetIdbStoreAutoIncrement(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        var info = bindings!.IdbDatabases.GetStore(state.Tx.Conn.Origin).ListStores(state.Tx.Conn.DbName).FirstOrDefault(s => s.Name == state.StoreName);
        return JSValueMakeBoolean(ctx, info?.AutoIncrement ?? false);
    }

    private IntPtr IdbNewRequest(IdbTransactionState tx, IdbOperation operation, string opKind, object? source)
    {
        var handle = idbEngine!.Execute(tx.Tx, operation);
        var state = new IdbRequestState { Handle = handle, Tx = tx, OpKind = opKind, Source = source };
        handle.Source = state;
        var target = NewIdbTarget(state, idbRequestClass);
        idbRequestTargets[state] = target;
        idbHandleToRequest[handle] = state;
        return target.Object;
    }

    private (long StoreId, long? IndexId) IdbSourceIds(object? sourceOwner, IdbTransactionState tx)
    {
        if (sourceOwner is IdbStoreState store) return (IdbStoreId(tx, store.StoreName), null);
        if (sourceOwner is IdbIndexState index)
        {
            long storeId = IdbStoreId(tx, index.StoreName);
            var indexInfo = IdbDatabases.GetStore(tx.Conn.Origin).ListIndexes(storeId).FirstOrDefault(i => i.Name == index.IndexName)
                ?? throw new IdbRequestException("NotFoundError", $"No index named '{index.IndexName}'.");
            return (storeId, indexInfo.Id);
        }
        throw new IdbRequestException("InvalidStateError", "The source handle is no longer valid.");
    }

    private IdbRange? IdbParseQuery(IntPtr queryValue, bool optional)
    {
        if (JSValueIsUndefined(context, queryValue) || JSValueIsNull(context, queryValue))
        {
            if (optional) return null;
            throw new IdbJsException("DataError", "A key or key range is required.");
        }
        var target = IdbTargetOf(context, queryValue);
        if (target?.State is IdbKeyRangeState rangeState)
        {
            var range = rangeState.Range;
            return new IdbRange
            {
                LowerBlob = range.LowerBlob is null ? null : (byte[])range.LowerBlob.Clone(),
                LowerJson = range.LowerJson,
                LowerOpen = range.LowerOpen,
                UpperBlob = range.UpperBlob is null ? null : (byte[])range.UpperBlob.Clone(),
                UpperJson = range.UpperJson,
                UpperOpen = range.UpperOpen,
            };
        }
        string canonical = IdbToKey(queryValue);
        var key = IdbKey.ParseCanonicalJson(canonical);
        var blob = IdbKey.ToSortBlob(key);
        return new IdbRange { LowerBlob = blob, LowerJson = canonical, LowerOpen = false, UpperBlob = blob, UpperJson = canonical, UpperOpen = false };
    }

    private static string IdbDirectionArg(IntPtr ctx, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        string text = JSValueIsUndefined(ctx, value) ? "next" : ToManagedString(ctx, value);
        if (text is not ("next" or "nextunique" or "prev" or "prevunique"))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "The direction must be next, nextunique, prev or prevunique.");
            return "next";
        }
        return text;
    }

    private (IdbRange? Range, long Limit) IdbGetAllArgs(IntPtr queryValue, IntPtr countValue)
    {
        var range = IdbParseQuery(queryValue, optional: true);
        if (range is { LowerBlob: null, UpperBlob: null })
        {
            var single = IdbParseSingleKey(queryValue);
            if (single is not null) range = new IdbRange { LowerBlob = single, LowerOpen = false, UpperBlob = single, UpperOpen = false };
        }
        long limit = long.MaxValue;
        if (!JSValueIsUndefined(context, countValue) && !JSValueIsNull(context, countValue))
        {
            double d = JSValueToNumber(context, countValue, out var numberEx);
            if (numberEx != IntPtr.Zero || double.IsNaN(d) || double.IsInfinity(d) || d < 0 || d > 4294967295.0)
                throw new IdbJsException("TypeError", "The count must be an unsigned long.");
            limit = (long)Math.Truncate(d);
        }
        return (range, limit);
    }

    private byte[]? IdbParseSingleKey(IntPtr queryValue)
    {
        if (JSValueIsUndefined(context, queryValue) || JSValueIsNull(context, queryValue)) return null;
        if (IdbTargetOf(context, queryValue)?.State is IdbKeyRangeState) return null;
        return IdbKey.ToSortBlob(IdbKey.ParseCanonicalJson(IdbToKey(queryValue)));
    }

    private static IntPtr CallIdbPut(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbWriteImpl(ctx, thisObject, arguments, count, overwrite: true, out exception);

    private static IntPtr CallIdbAdd(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbWriteImpl(ctx, thisObject, arguments, count, overwrite: false, out exception);

    private static IntPtr IdbWriteImpl(IntPtr ctx, IntPtr thisObject, IntPtr arguments, nuint count, bool overwrite, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var owner = bindings.IdbThisTarget(thisObject, null, out exception);
        if (owner is null) return JSValueMakeUndefined(ctx);
        if (owner.State is not IdbStoreState && owner.State is not IdbIndexState)
        {
            exception = bindings.MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        if (owner.State is IdbIndexState)
        {
            exception = bindings.MakeNamedError("InvalidAccessError", "Values cannot be written through an index.");
            return JSValueMakeUndefined(ctx);
        }
        var storeState = (IdbStoreState)owner.State;
        try
        {
            var valueArg = IdbArg(arguments, count, 0, ctx);
            var keyArg = IdbArg(arguments, count, 1, ctx);
            IdbKey? explicitKey = null;
            if (!JSValueIsUndefined(ctx, keyArg) && !JSValueIsNull(ctx, keyArg))
                explicitKey = IdbKey.ParseCanonicalJson(bindings.IdbToKey(keyArg));
            string valueJson = bindings.IdbEncodeValue(valueArg);
            long storeId = bindings.IdbStoreId(storeState.Tx, storeState.StoreName);
            var op = new IdbPutOp(storeId, valueJson, explicitKey, overwrite);
            return bindings.IdbNewRequest(storeState.Tx, op, overwrite ? "put" : "add", owner);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr IdbReadImpl(IntPtr ctx, IntPtr thisObject, IntPtr arguments, nuint count, string opKind, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var owner = bindings.IdbThisTarget(thisObject, null, out exception);
        if (owner is null) return JSValueMakeUndefined(ctx);
        if (owner.State is not IdbStoreState && owner.State is not IdbIndexState)
        {
            exception = bindings.MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        var tx = owner.State is IdbStoreState store ? store.Tx : ((IdbIndexState)owner.State).Tx;
        try
        {
            var (storeId, indexId) = bindings.IdbSourceIds(owner.State, tx);
            var queryArg = IdbArg(arguments, count, 0, ctx);
            var countArg = IdbArg(arguments, count, 1, ctx);
            IdbOperation op = opKind switch
            {
                "get" => new IdbGetOp(storeId, indexId, IdbKey.ParseCanonicalJson(bindings.IdbToKey(queryArg))),
                "getKey" => new IdbGetOp(storeId, indexId, IdbKey.ParseCanonicalJson(bindings.IdbToKey(queryArg))),
                "getAll" or "getAllKeys" or "getAllRecords" => bindings.IdbGetAllOpFor(storeId, indexId, queryArg, countArg, opKind),
                "count" => new IdbCountOp(storeId, indexId, bindings.IdbParseQuery(queryArg, optional: true)),
                _ => throw new IdbRequestException("UnknownError", "Unknown read."),
            };
            if (op is IdbGetOp get && queryArg is { } && JSValueIsUndefined(ctx, queryArg))
                throw new IdbJsException("DataError", "A key is required.");
            return bindings.IdbNewRequest(tx, op, opKind, owner);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IdbGetAllOp IdbGetAllOpFor(long storeId, long? indexId, IntPtr queryValue, IntPtr countValue, string opKind)
    {
        IntPtr effectiveQuery = queryValue;
        IntPtr effectiveCount = countValue;
        bool descending = false;
        if (IsPlainOptionsObject(queryValue))
        {
            var queryMember = GetNamedProp(context, queryValue, "query");
            var countMember = GetNamedProp(context, queryValue, "count");
            var directionMember = GetNamedProp(context, queryValue, "direction");
            if (!JSValueIsUndefined(context, queryMember)) effectiveQuery = queryMember;
            else effectiveQuery = JSValueMakeUndefined(context);
            if (!JSValueIsUndefined(context, countMember) && !JSValueIsNull(context, countMember)) effectiveCount = countMember;
            if (!JSValueIsUndefined(context, directionMember) && !JSValueIsNull(context, directionMember))
            {
                string directionText = ToManagedString(context, directionMember);
                if (directionText is not ("next" or "nextunique" or "prev" or "prevunique"))
                    throw new IdbJsException("TypeError", "The direction must be next, nextunique, prev or prevunique.");
                descending = directionText is "prev" or "prevunique";
            }
        }
        var (range, limit) = IdbGetAllArgs(effectiveQuery, effectiveCount);
        return new IdbGetAllOp(storeId, indexId, range, KeysOnly: opKind == "getAllKeys", Records: opKind == "getAllRecords", limit, descending);
    }

    private bool IsPlainOptionsObject(IntPtr value)
    {
        if (!JSValueIsObject(context, value)) return false;
        if (DomBindings.IdbTargetOf(context, value)?.State is IdbKeyRangeState) return false;
        var isArray = CallIdbFunction(EvaluateFunction("((function (v) { return Array.isArray(v); }))"), value);
        if (JSValueToBoolean(context, isArray)) return false;
        var tag = CallIdbFunction(EvaluateFunction("((function (v) { return Object.prototype.toString.call(v); }))"), value);
        string tagText = ToManagedString(context, tag);
        return tagText is "[object Object]";
    }

    private static IntPtr CallIdbGet(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbReadImpl(ctx, thisObject, arguments, count, "get", out exception);

    private static IntPtr CallIdbGetKey(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbReadImpl(ctx, thisObject, arguments, count, "getKey", out exception);

    private static IntPtr CallIdbGetAll(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbReadImpl(ctx, thisObject, arguments, count, "getAll", out exception);

    private static IntPtr CallIdbGetAllKeys(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbReadImpl(ctx, thisObject, arguments, count, "getAllKeys", out exception);

    private static IntPtr CallIdbGetAllRecords(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbReadImpl(ctx, thisObject, arguments, count, "getAllRecords", out exception);

    private static IntPtr CallIdbCount(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbReadImpl(ctx, thisObject, arguments, count, "count", out exception);

    private static IntPtr CallIdbDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var owner = bindings.IdbThisTarget(thisObject, null, out exception);
        if (owner is null) return JSValueMakeUndefined(ctx);
        if (owner.State is not IdbStoreState storeState)
        {
            exception = bindings.MakeNamedError(owner.State is IdbIndexState ? "InvalidAccessError" : "TypeError", owner.State is IdbIndexState ? "Records cannot be deleted through an index." : "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        try
        {
            var queryArg = IdbArg(arguments, count, 0, ctx);
            if (JSValueIsUndefined(ctx, queryArg) || JSValueIsNull(ctx, queryArg))
                throw new IdbJsException("DataError", "A key or key range is required.");
            long storeId = bindings.IdbStoreId(storeState.Tx, storeState.StoreName);
            IdbOperation op;
            if (IdbTargetOf(ctx, queryArg)?.State is IdbKeyRangeState)
                op = new IdbDeleteRangeOp(storeId, bindings.IdbParseQuery(queryArg, optional: false));
            else
                op = new IdbDeleteOp(storeId, IdbKey.ParseCanonicalJson(bindings.IdbToKey(queryArg)));
            return bindings.IdbNewRequest(storeState.Tx, op, "delete", owner);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr CallIdbClear(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var owner = bindings.IdbThisTarget(thisObject, null, out exception);
        if (owner is null) return JSValueMakeUndefined(ctx);
        if (owner.State is not IdbStoreState storeState)
        {
            exception = bindings.MakeNamedError(owner.State is IdbIndexState ? "InvalidAccessError" : "TypeError", owner.State is IdbIndexState ? "A store cannot be cleared through an index." : "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        try
        {
            long storeId = bindings.IdbStoreId(storeState.Tx, storeState.StoreName);
            return bindings.IdbNewRequest(storeState.Tx, new IdbClearOp(storeId), "clear", owner);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr IdbCursorImpl(IntPtr ctx, IntPtr thisObject, IntPtr arguments, nuint count, bool keyOnly, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var owner = bindings.IdbThisTarget(thisObject, null, out exception);
        if (owner is null) return JSValueMakeUndefined(ctx);
        if (owner.State is not IdbStoreState && owner.State is not IdbIndexState)
        {
            exception = bindings.MakeNamedError("TypeError", "Illegal invocation");
            return JSValueMakeUndefined(ctx);
        }
        var tx = owner.State is IdbStoreState store ? store.Tx : ((IdbIndexState)owner.State).Tx;
        try
        {
            var (storeId, indexId) = bindings.IdbSourceIds(owner.State, tx);
            var range = bindings.IdbParseQuery(IdbArg(arguments, count, 0, ctx), optional: true);
            string direction = IdbDirectionArg(ctx, IdbArg(arguments, count, 1, ctx), out exception);
            if (exception != IntPtr.Zero) return JSValueMakeUndefined(ctx);
            var op = new IdbOpenCursorOp(storeId, indexId, range, direction, keyOnly);
            return bindings.IdbNewRequest(tx, op, "cursor", owner);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr CallIdbOpenCursor(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbCursorImpl(ctx, thisObject, arguments, count, keyOnly: false, out exception);

    private static IntPtr CallIdbOpenKeyCursor(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception) =>
        IdbCursorImpl(ctx, thisObject, arguments, count, keyOnly: true, out exception);

    private static IntPtr CallIdbIndex(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        var found = IdbStoreOf(thisObject, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        string name = ToManagedString(ctx, IdbArg(arguments, count, 0, ctx));
        long storeId;
        try { storeId = bindings.IdbStoreId(state.Tx, state.StoreName); }
        catch (IdbRequestException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        var known = bindings.IdbDatabases.GetStore(state.Tx.Conn.Origin).ListIndexes(storeId).Any(i => i.Name == name);
        if (!known)
        {
            exception = bindings.MakeNamedError("NotFoundError", $"No index named '{name}'.");
            return JSValueMakeUndefined(ctx);
        }
        var target = bindings.NewIdbTarget(new IdbIndexState { Tx = state.Tx, StoreName = state.StoreName, IndexName = name }, bindings.idbIndexClass);
        return target.Object;
    }

    private static IntPtr CallIdbCreateIndex(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(thisObject, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        try
        {
            var tx = bindings!.IdbUpgradeTxOf(state.Tx);
            string name = ToManagedString(ctx, IdbArg(arguments, count, 0, ctx));
            var keyPathValue = IdbArg(arguments, count, 1, ctx);
            if (JSValueIsUndefined(ctx, keyPathValue))
                throw new IdbRequestException("TypeError", "A key path is required.");
            string keyPathJson = bindings.IdbCheckKeyPath(keyPathValue);
            bool unique = false, multiEntry = false;
            var optionsValue = IdbArg(arguments, count, 2, ctx);
            if (!JSValueIsUndefined(ctx, optionsValue) && !JSValueIsNull(ctx, optionsValue))
            {
                if (!JSValueIsObject(ctx, optionsValue))
                    throw new IdbRequestException("TypeError", "The options must be an object.");
                var uniqueValue = GetNamedProp(ctx, optionsValue, "unique");
                if (!JSValueIsUndefined(ctx, uniqueValue) && !JSValueIsNull(ctx, uniqueValue)) unique = JSValueToBoolean(ctx, uniqueValue);
                var multiValue = GetNamedProp(ctx, optionsValue, "multiEntry");
                if (!JSValueIsUndefined(ctx, multiValue) && !JSValueIsNull(ctx, multiValue)) multiEntry = JSValueToBoolean(ctx, multiValue);
            }
            long storeId = bindings.IdbStoreId(tx, state.StoreName);
            bindings.idbEngine!.ExecuteSchema(tx.Tx, new IdbCreateIndexOp(storeId, name, keyPathJson, unique, multiEntry));
            var target = bindings.NewIdbTarget(new IdbIndexState { Tx = tx, StoreName = state.StoreName, IndexName = name }, bindings.idbIndexClass);
            return target.Object;
        }
        catch (IdbRequestException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr CallIdbDeleteIndex(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbStoreOf(thisObject, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        try
        {
            var tx = bindings!.IdbUpgradeTxOf(state.Tx);
            string name = ToManagedString(ctx, IdbArg(arguments, count, 0, ctx));
            long storeId = bindings.IdbStoreId(tx, state.StoreName);
            bindings.idbEngine!.ExecuteSchema(tx.Tx, new IdbDeleteIndexOp(storeId, name));
        }
        catch (IdbRequestException ex) { exception = bindings!.MakeNamedError(ex.Name, ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    // ---- IDBIndex getters / setters ----

    private static IntPtr GetIdbIndexName(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbIndexOf(obj, bindings, out exception);
        return found is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, found.Value.State.IndexName);
    }

    private static bool SetIdbIndexName(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbIndexOf(obj, bindings, out exception);
        if (found is null) return true;
        try
        {
            var (state, _) = found.Value;
            var tx = bindings!.IdbUpgradeTxOf(state.Tx);
            string next = ToManagedString(ctx, value);
            long storeId = bindings.IdbStoreId(tx, state.StoreName);
            bindings.idbEngine!.ExecuteSchema(tx.Tx, new IdbRenameIndexOp(storeId, state.IndexName, next));
            state.IndexName = next;
        }
        catch (IdbRequestException ex) { exception = bindings!.MakeNamedError(ex.Name, ex.Message); }
        return true;
    }

    private static IntPtr GetIdbIndexStore(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbIndexOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        return bindings!.NewIdbStoreHandle(state.Tx, state.StoreName).Object;
    }

    private static IntPtr GetIdbIndexKeyPath(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbIndexOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        long storeId;
        try { storeId = bindings!.IdbStoreId(state.Tx, state.StoreName); }
        catch (IdbRequestException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        var info = bindings.IdbDatabases.GetStore(state.Tx.Conn.Origin).ListIndexes(storeId).FirstOrDefault(i => i.Name == state.IndexName);
        return info is null ? JSValueMakeNull(ctx) : bindings.JsonParse(bindings.context, info.KeyPathJson);
    }

    private static IntPtr GetIdbIndexMultiEntry(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbIndexOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, bindings!.IdbIndexFlag(found.Value.State, multiEntry: true));
    }

    private static IntPtr GetIdbIndexUnique(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbIndexOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, bindings!.IdbIndexFlag(found.Value.State, multiEntry: false));
    }

    private bool IdbIndexFlag(IdbIndexState state, bool multiEntry)
    {
        try
        {
            long storeId = IdbStoreId(state.Tx, state.StoreName);
            var info = IdbDatabases.GetStore(state.Tx.Conn.Origin).ListIndexes(storeId).FirstOrDefault(i => i.Name == state.IndexName);
            return info is not null && (multiEntry ? info.MultiEntry : info.Unique);
        }
        catch (IdbRequestException) { return false; }
    }

    // ---- IDBKeyRange ----

    private sealed class IdbGetAllOptionsState;

    private static readonly GetPropertyCallback getIdbKeyRangeLower = GetIdbKeyRangeLower;
    private static readonly GetPropertyCallback getIdbKeyRangeUpper = GetIdbKeyRangeUpper;
    private static readonly GetPropertyCallback getIdbKeyRangeLowerOpen = GetIdbKeyRangeLowerOpen;
    private static readonly GetPropertyCallback getIdbKeyRangeUpperOpen = GetIdbKeyRangeUpperOpen;
    private static readonly CallAsFunctionCallback callIdbKeyRangeIncludes = CallIdbKeyRangeIncludes;

    private IdbTarget NewIdbKeyRange(IdbRange range)
    {
        return NewIdbTarget(new IdbKeyRangeState { Range = range }, idbKeyRangeClass);
    }

    private static IntPtr GetIdbKeyRangeLower(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var target = bindings?.IdbThisTarget(obj, "keyrange", out exception);
        var state = target?.State as IdbKeyRangeState;
        if (state is null || bindings is null) return JSValueMakeUndefined(ctx);
        return state.Range.LowerBlob is null || state.Range.LowerJson is null ? JSValueMakeUndefined(ctx) : bindings.IdbKeyToValue(state.Range.LowerJson);
    }

    private static IntPtr GetIdbKeyRangeUpper(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var target = bindings?.IdbThisTarget(obj, "keyrange", out exception);
        var state = target?.State as IdbKeyRangeState;
        if (state is null || bindings is null) return JSValueMakeUndefined(ctx);
        return state.Range.UpperBlob is null || state.Range.UpperJson is null ? JSValueMakeUndefined(ctx) : bindings.IdbKeyToValue(state.Range.UpperJson);
    }

    private static IntPtr GetIdbKeyRangeLowerOpen(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var target = bindings?.IdbThisTarget(obj, "keyrange", out exception);
        var state = target?.State as IdbKeyRangeState;
        return state is null || bindings is null ? JSValueMakeUndefined(ctx) : JSValueMakeBoolean(ctx, state.Range.LowerOpen);
    }

    private static IntPtr GetIdbKeyRangeUpperOpen(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var target = bindings?.IdbThisTarget(obj, "keyrange", out exception);
        var state = target?.State as IdbKeyRangeState;
        return state is null || bindings is null ? JSValueMakeUndefined(ctx) : JSValueMakeBoolean(ctx, state.Range.UpperOpen);
    }

    private static IntPtr CallIdbKeyRangeIncludes(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var target = bindings?.IdbThisTarget(thisObject, "keyrange", out exception);
        var state = target?.State as IdbKeyRangeState;
        if (state is null || bindings is null) return JSValueMakeUndefined(ctx);
        try
        {
            var key = IdbKey.ParseCanonicalJson(bindings.IdbToKey(IdbArg(arguments, count, 0, ctx)));
            bool inside = (state.Range.LowerJson is null || CompareWith(key, state.Range.LowerJson) is var lo && (lo > 0 || (lo == 0 && !state.Range.LowerOpen)))
                && (state.Range.UpperJson is null || CompareWith(key, state.Range.UpperJson) is var hi && (hi < 0 || (hi == 0 && !state.Range.UpperOpen)));
            return JSValueMakeBoolean(ctx, inside);
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static int CompareWith(IdbKey key, string canonicalJson)
        => IdbKey.Compare(key, IdbKey.ParseCanonicalJson(canonicalJson));

    private static IntPtr IdbSwitchArg(IntPtr[] args, int index, IntPtr ctx)
        => index < args.Length ? args[index] : JSValueMakeUndefined(ctx);

    private IntPtr IdbKeyRangeOnly(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        try
        {
            var key = IdbKey.ParseCanonicalJson(IdbToKey(IdbSwitchArg(args, 0, ctx)));
            var blob = IdbKey.ToSortBlob(key);
            var canonical = key.ToCanonicalJson();
            return NewIdbKeyRange(new IdbRange { LowerBlob = blob, LowerJson = canonical, LowerOpen = false, UpperBlob = blob, UpperJson = canonical, UpperOpen = false }).Object;
        }
        catch (IdbJsException ex)
        {
            exception = MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr IdbKeyRangeLowerBound(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        try
        {
            var key = IdbKey.ParseCanonicalJson(IdbToKey(IdbSwitchArg(args, 0, ctx)));
            bool open = args.Length > 1 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]) && JSValueToBoolean(ctx, args[1]);
            return NewIdbKeyRange(new IdbRange { LowerBlob = IdbKey.ToSortBlob(key), LowerJson = key.ToCanonicalJson(), LowerOpen = open }).Object;
        }
        catch (IdbJsException ex)
        {
            exception = MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr IdbKeyRangeUpperBound(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        try
        {
            var key = IdbKey.ParseCanonicalJson(IdbToKey(IdbSwitchArg(args, 0, ctx)));
            bool open = args.Length > 1 && !JSValueIsUndefined(ctx, args[1]) && !JSValueIsNull(ctx, args[1]) && JSValueToBoolean(ctx, args[1]);
            return NewIdbKeyRange(new IdbRange { UpperBlob = IdbKey.ToSortBlob(key), UpperJson = key.ToCanonicalJson(), UpperOpen = open }).Object;
        }
        catch (IdbJsException ex)
        {
            exception = MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private IntPtr IdbKeyRangeBound(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        try
        {
            var lower = IdbKey.ParseCanonicalJson(IdbToKey(IdbSwitchArg(args, 0, ctx)));
            var upper = IdbKey.ParseCanonicalJson(IdbToKey(IdbSwitchArg(args, 1, ctx)));
            if (IdbKey.Compare(lower, upper) > 0)
                throw new IdbJsException("DataError", "The lower key must not be greater than the upper key.");
            bool lowerOpen = args.Length > 2 && !JSValueIsUndefined(ctx, args[2]) && !JSValueIsNull(ctx, args[2]) && JSValueToBoolean(ctx, args[2]);
            bool upperOpen = args.Length > 3 && !JSValueIsUndefined(ctx, args[3]) && !JSValueIsNull(ctx, args[3]) && JSValueToBoolean(ctx, args[3]);
            return NewIdbKeyRange(new IdbRange { LowerBlob = IdbKey.ToSortBlob(lower), LowerJson = lower.ToCanonicalJson(), LowerOpen = lowerOpen, UpperBlob = IdbKey.ToSortBlob(upper), UpperJson = upper.ToCanonicalJson(), UpperOpen = upperOpen }).Object;
        }
        catch (IdbJsException ex)
        {
            exception = MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    // ---- IDBCursor / IDBCursorWithValue / IDBRecord ----

    private static readonly GetPropertyCallback getIdbCursorSource = GetIdbCursorSource;
    private static readonly GetPropertyCallback getIdbCursorDirection = GetIdbCursorDirection;
    private static readonly GetPropertyCallback getIdbCursorKey = GetIdbCursorKey;
    private static readonly GetPropertyCallback getIdbCursorPrimaryKey = GetIdbCursorPrimaryKey;
    private static readonly GetPropertyCallback getIdbCursorRequest = GetIdbCursorRequest;
    private static readonly GetPropertyCallback getIdbCursorValue = GetIdbCursorValue;
    private static readonly CallAsFunctionCallback callIdbCursorAdvance = CallIdbCursorAdvance;
    private static readonly CallAsFunctionCallback callIdbCursorContinue = CallIdbCursorContinue;
    private static readonly CallAsFunctionCallback callIdbCursorContinuePrimaryKey = CallIdbCursorContinuePrimaryKey;
    private static readonly CallAsFunctionCallback callIdbCursorUpdate = CallIdbCursorUpdate;
    private static readonly CallAsFunctionCallback callIdbCursorDelete = CallIdbCursorDelete;
    private static readonly GetPropertyCallback getIdbRecordKey = GetIdbRecordKey;
    private static readonly GetPropertyCallback getIdbRecordPrimaryKey = GetIdbRecordPrimaryKey;
    private static readonly GetPropertyCallback getIdbRecordValue = GetIdbRecordValue;

    private sealed class IdbCursorView
    {
        public string? IndexJson;
        public string? PrimaryJson;
        public string? ValueJson;
        public bool Exhausted;
    }

    private sealed class IdbRecordView
    {
        public required string KeyJson;
        public required string PrimaryJson;
        public required string ValueJson;
    }

    private static (IdbCursorState State, IdbTarget Target)? IdbCursorOf(IntPtr obj, DomBindings bindings, out IntPtr exception)
    {
        var target = bindings.IdbThisTarget(obj, "cursor", out exception);
        return target is null ? null : ((IdbCursorState)target.State!, target);
    }

    private static IdbCursorView IdbCursorViewOf(IdbCursorState state)
    {
        if (state.Tx.Tx.Cursors.TryGetValue(state.Cursor.Id, out var engine))
        {
            if (engine.Exhausted) return new IdbCursorView { Exhausted = true };
            return new IdbCursorView
            {
                IndexJson = engine.CurrentIndexJson,
                PrimaryJson = engine.CurrentPrimaryJson,
                ValueJson = engine.CurrentValueJson,
            };
        }
        return new IdbCursorView { Exhausted = true };
    }

    private static IntPtr GetIdbCursorSource(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(obj, bindings, out exception);
        return found is null ? JSValueMakeUndefined(ctx) : SourceObject(found.Value.State.Request) ?? JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetIdbCursorDirection(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(obj, bindings, out exception);
        return found is null ? JSValueMakeUndefined(ctx) : MakeString(ctx, found.Value.State.Cursor.Direction);
    }

    private static IntPtr GetIdbCursorKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var view = IdbCursorViewOf(found.Value.State);
        if (view.Exhausted || view.IndexJson is null)
        {
            exception = bindings!.MakeNamedError("InvalidStateError", "The cursor is not positioned at a record.");
            return JSValueMakeUndefined(ctx);
        }
        try { return bindings!.IdbKeyToValue(view.IndexJson); }
        catch (IdbJsException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetIdbCursorPrimaryKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var view = IdbCursorViewOf(found.Value.State);
        if (view.Exhausted || view.PrimaryJson is null)
        {
            exception = bindings!.MakeNamedError("InvalidStateError", "The cursor is not positioned at a record.");
            return JSValueMakeUndefined(ctx);
        }
        try { return bindings!.IdbKeyToValue(view.PrimaryJson); }
        catch (IdbJsException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetIdbCursorRequest(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(obj, bindings, out exception);
        if (found is null || bindings is null) return JSValueMakeUndefined(ctx);
        var request = found.Value.State.Request;
        var target = bindings.idbRequestTargets.TryGetValue(request, out var wrapper) ? wrapper : null;
        return target?.Object ?? JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetIdbCursorValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(obj, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var view = IdbCursorViewOf(found.Value.State);
        if (view.Exhausted || view.ValueJson is null)
        {
            exception = bindings!.MakeNamedError("InvalidStateError", "The cursor is not positioned at a record.");
            return JSValueMakeUndefined(ctx);
        }
        try { return bindings!.IdbDecodeValue(view.ValueJson); }
        catch (IdbJsException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr IdbCursorStepImpl(IntPtr ctx, IntPtr thisObject, IdbKey? jumpKey, IdbKey? jumpPrimary, long? advanceCount, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(thisObject, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, _) = found.Value;
        if (state.Request.Tx is not { } txState || txState.Tx.Finished || txState.Tx.Aborted)
        {
            exception = bindings!.MakeNamedError("TransactionInactiveError", "The transaction is finished.");
            return JSValueMakeUndefined(ctx);
        }
        try
        {
            // Steps reuse the cursor's original request: the step
            // handle maps back to it, so success fires there and
            // request.result keeps returning the same cursor.
            var stepHandle = bindings!.idbEngine!.Execute(state.Tx.Tx, new IdbCursorStepOp(state.Cursor.Id, advanceCount, jumpKey, jumpPrimary));
            stepHandle.Source = state.Request;
            bindings.idbHandleToRequest[stepHandle] = state.Request;
        }
        catch (IdbRequestException ex) { exception = bindings!.MakeNamedError(ex.Name, ex.Message); }
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallIdbCursorAdvance(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        var countValue = IdbArg(arguments, count, 0, ctx);
        double d = 1;
        IntPtr numberEx = IntPtr.Zero;
        if (!JSValueIsUndefined(ctx, countValue)) d = JSValueToNumber(ctx, countValue, out numberEx);
        if (numberEx != IntPtr.Zero || double.IsNaN(d) || double.IsInfinity(d) || d < 0 || d > 4294967295.0)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "The count must be an unsigned long.");
            return JSValueMakeUndefined(ctx);
        }
        return IdbCursorStepImpl(ctx, thisObject, null, null, (long)Math.Truncate(d), out exception);
    }

    private static IntPtr CallIdbCursorContinue(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        IdbKey? key = null;
        try
        {
            var keyArg = IdbArg(arguments, count, 0, ctx);
            if (!JSValueIsUndefined(ctx, keyArg) && !JSValueIsNull(ctx, keyArg))
                key = IdbKey.ParseCanonicalJson(bindings.IdbToKey(keyArg));
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        return IdbCursorStepImpl(ctx, thisObject, key, null, null, out exception);
    }

    private static IntPtr CallIdbCursorContinuePrimaryKey(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        if (bindings is null) return JSValueMakeUndefined(ctx);
        try
        {
            var keyArg = IdbArg(arguments, count, 0, ctx);
            var primaryArg = IdbArg(arguments, count, 1, ctx);
            if (JSValueIsUndefined(ctx, keyArg) || JSValueIsUndefined(ctx, primaryArg))
                throw new IdbJsException("TypeError", "continuePrimaryKey requires a key and a primary key.");
            var key = IdbKey.ParseCanonicalJson(bindings.IdbToKey(keyArg));
            var primary = IdbKey.ParseCanonicalJson(bindings.IdbToKey(primaryArg));
            return IdbCursorStepImpl(ctx, thisObject, key, primary, null, out exception);
        }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr CallIdbCursorUpdate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(thisObject, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, owner) = found.Value;
        try
        {
            var view = IdbCursorViewOf(state);
            if (view.Exhausted || view.PrimaryJson is null)
                throw new IdbRequestException("InvalidStateError", "The cursor is not positioned at a record.");
            string valueJson = bindings!.IdbEncodeValue(IdbArg(arguments, count, 0, ctx));
            return bindings.IdbNewRequest(state.Tx, new IdbCursorWriteOp(state.Cursor.Id, valueJson), "cursorWrite", state.Source);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
        catch (IdbJsException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr CallIdbCursorDelete(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var found = bindings is null ? null : IdbCursorOf(thisObject, bindings, out exception);
        if (found is null) return JSValueMakeUndefined(ctx);
        var (state, owner) = found.Value;
        try
        {
            var view = IdbCursorViewOf(state);
            if (view.Exhausted || view.PrimaryJson is null)
                throw new IdbRequestException("InvalidStateError", "The cursor is not positioned at a record.");
            return bindings!.IdbNewRequest(state.Tx, new IdbCursorWriteOp(state.Cursor.Id, null), "cursorWrite", state.Source);
        }
        catch (IdbRequestException ex)
        {
            exception = bindings!.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetIdbRecordKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var view = bindings?.IdbThisTarget(obj, "record", out exception)?.State as IdbRecordView;
        if (view is null || bindings is null) return JSValueMakeUndefined(ctx);
        try { return bindings.IdbKeyToValue(view.KeyJson); }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetIdbRecordPrimaryKey(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var view = bindings?.IdbThisTarget(obj, "record", out exception)?.State as IdbRecordView;
        if (view is null || bindings is null) return JSValueMakeUndefined(ctx);
        try { return bindings.IdbKeyToValue(view.PrimaryJson); }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    private static IntPtr GetIdbRecordValue(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var view = bindings?.IdbThisTarget(obj, "record", out exception)?.State as IdbRecordView;
        if (view is null || bindings is null) return JSValueMakeUndefined(ctx);
        try { return bindings.IdbDecodeValue(view.ValueJson); }
        catch (IdbJsException ex)
        {
            exception = bindings.MakeNamedError(ex.Name, ex.Message);
            return JSValueMakeUndefined(ctx);
        }
    }

    // ---- DOMStringList (live names view) ----

    private sealed class IdbStringListState
    {
        public required Func<IReadOnlyList<string>> GetNames;
        public IntPtr ItemFunction;
        public IntPtr ContainsFunction;
    }

    private IntPtr NewIdbStringList(Func<IReadOnlyList<string>> getNames)
    {
        var state = new IdbStringListState { GetNames = getNames };
        var target = NewIdbTarget(state, idbStringListClass);
        state.ItemFunction = JSObjectMake(context, hostFunctionClass, GCHandle.ToIntPtr(GCHandle.Alloc(new HostFunction(this, "idb.stringListItem") { State = target })));
        state.ContainsFunction = JSObjectMake(context, hostFunctionClass, GCHandle.ToIntPtr(GCHandle.Alloc(new HostFunction(this, "idb.stringListContains") { State = target })));
        JSValueProtect(context, state.ItemFunction);
        JSValueProtect(context, state.ContainsFunction);
        return target.Object;
    }

    private IntPtr CreateIdbStringListClass()
    {
        var definition = new JSClassDefinition
        {
            version = 0,
            attributes = 0,
            className = AllocUtf8("DOMStringList"),
            parentClass = IntPtr.Zero,
            staticValues = IntPtr.Zero,
            staticFunctions = IntPtr.Zero,
            initialize = IntPtr.Zero,
            finalize = Marshal.GetFunctionPointerForDelegate<FinalizeCallback>(IdbStringListFinalize),
            hasProperty = Marshal.GetFunctionPointerForDelegate<HasPropertyCallback>(IdbStringListHasProperty),
            getProperty = Marshal.GetFunctionPointerForDelegate<GetPropertyCallback>(IdbStringListGetProperty),
        };
        return JSClassCreate(ref definition);
    }

    private static void IdbStringListFinalize(IntPtr obj)
    {
        try
        {
            var priv = JSObjectGetPrivate(obj);
            if (priv == IntPtr.Zero) return;
            if (GCHandle.FromIntPtr(priv).Target is IdbTarget target && target.Bindings is { } bindings)
            {
                var state = (IdbStringListState)target.State!;
                if (state.ItemFunction != IntPtr.Zero) JSValueUnprotect(bindings.context, state.ItemFunction);
                if (state.ContainsFunction != IntPtr.Zero) JSValueUnprotect(bindings.context, state.ContainsFunction);
            }
        }
        catch { }
    }

    private static bool IdbStringListHasProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName)
    {
        var names = IdbStringListNames(obj);
        if (names is null) return false;
        string name = Utf8FromJsString(propertyName);
        return name is "length" or "item" or "contains" || (IsCanonicalIndex(name, out uint index) && index < (uint)names.Count);
    }

    private static IntPtr IdbStringListGetProperty(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var bindings = BindingsForContext(ctx);
        var target = bindings?.IdbThisTarget(obj, "stringlist", out _);
        var state = target?.State as IdbStringListState;
        if (state is null || bindings is null) return IntPtr.Zero;
        string name = Utf8FromJsString(propertyName);
        if (name == "length") return JSValueMakeNumber(ctx, state.GetNames().Count);
        if (name == "item") return state.ItemFunction;
        if (name == "contains") return state.ContainsFunction;
        if (IsCanonicalIndex(name, out uint index))
        {
            var names = state.GetNames();
            if (index < (uint)names.Count) return MakeString(ctx, names[(int)index]);
        }
        return IntPtr.Zero;
    }

    private static IReadOnlyList<string>? IdbStringListNames(IntPtr obj)
    {
        try
        {
            var priv = JSObjectGetPrivate(obj);
            if (priv == IntPtr.Zero) return null;
            if (GCHandle.FromIntPtr(priv).Target is not IdbTarget target) return null;
            return (target.State as IdbStringListState)?.GetNames();
        }
        catch { return null; }
    }

    private static IntPtr IdbStringListItemCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        var names = ((IdbStringListState)((IdbTarget)host.State!).State!).GetNames();
        var bindings = host.Bindings;
        int index = args.Length > 0 && !JSValueIsUndefined(ctx, args[0]) ? (int)JSValueToNumber(ctx, args[0], out _) : -1;
        if (index < 0 || index >= names.Count) return JSValueMakeNull(ctx);
        return MakeString(ctx, names[index]);
    }

    private static IntPtr IdbStringListContainsCall(IntPtr ctx, HostFunction host, IntPtr[] args)
    {
        var names = ((IdbStringListState)((IdbTarget)host.State!).State!).GetNames();
        var bindings = host.Bindings;
        string needle = args.Length > 0 ? ToManagedString(ctx, args[0]) : "";
        return JSValueMakeBoolean(ctx, names.Contains(needle, StringComparer.Ordinal));
    }

    // ---- engine event handlers (completions, lifecycle, opens) ----

    private static readonly object IdbOwnerGate = new();
    private static readonly Dictionary<Guid, (DomBindings Bindings, IdbConnectionState Conn)> IdbConnectionOwners = new();

    private readonly Dictionary<IdbRequestHandle, IdbRequestState> idbHandleToRequest = new();
    private readonly Dictionary<IdbTransaction, IdbTransactionState> idbTxByTx = new();
    private readonly Dictionary<Guid, int> idbRoundPending = new();
    private readonly object idbRoundGate = new();

    private static void IdbRegisterOwner(IdbConnectionState state, DomBindings bindings)
    {
        lock (IdbOwnerGate) IdbConnectionOwners[state.Conn.Record.Id] = (bindings, state);
    }

    private static void IdbUnregisterOwner(Guid recordId)
    {
        lock (IdbOwnerGate) IdbConnectionOwners.Remove(recordId);
    }

    private void IdbDispose()
    {
        lock (IdbOwnerGate)
        {
            foreach (var id in IdbConnectionOwners.Where(kv => ReferenceEquals(kv.Value.Bindings, this)).Select(kv => kv.Key).ToList())
                IdbConnectionOwners.Remove(id);
        }
        foreach (var open in idbOpens.Values) open.FinishedFired = true;
        idbOpens.Clear();
        idbCursors.Clear();
        idbRequestTargets.Clear();
        idbHandleToRequest.Clear();
        idbTxByTx.Clear();
    }

    private void OnIdbEngineEvent(IdbEngineEvent ev)
    {
        switch (ev)
        {
            case IdbCompletionEvent completion: OnIdbCompletion(completion.Completion); break;
            case IdbTransactionCompleteEvent complete: OnIdbTransactionComplete(complete.Transaction); break;
            case IdbTransactionAbortEvent abort: OnIdbTransactionAbort(abort.Transaction); break;
        }
    }

    private void OnIdbCompletion(IdbCompletion completion)
    {
        if (!idbHandleToRequest.TryGetValue(completion.Request, out var state))
            state = completion.Request.Source as IdbRequestState;
        if (state is null) return;
        if (idbRequestTargets.TryGetValue(state, out var wrapper))
        {
            if (completion.IsSuccess && completion.Result is { } result)
            {
                state.ValueJson = result.ValueJson;
                state.KeyJson = result.KeyJson;
                state.PrimaryJson = result.PrimaryKeyJson;
                state.Count = result.Count;
                if (state.OpKind == "cursor" && result.CursorId is { } cursorId)
                {
                    state.CursorId = cursorId;
                    state.CursorExhausted = result.CursorExhausted;
                    if (!result.CursorExhausted && state.Tx is { } txState && txState.Tx.Cursors.TryGetValue(cursorId, out var engineCursor))
                    {
                        bool withValue = !((IdbOpenCursorOp?)state.Handle?.Operation is { } openOp && openOp.KeyOnly);
                        var cursorState = new IdbCursorState
                        {
                            Tx = txState,
                            Cursor = state.Tx.Tx.Cursors[cursorId],
                            Request = state,
                            Source = state.Source,
                            WithValue = withValue,
                        };
                        var cursorTarget = NewIdbTarget(cursorState, withValue ? idbCursorWithValueClass : idbCursorClass);
                        idbCursors[cursorId] = cursorTarget;
                    }
                    state.DecodedCache.Remove("result");
                }
                state.Done = completion.Request.Done;
                var eventObject = IdbPlainEvent("success", wrapper.Object);
                bool prevented = IdbDispatch(wrapper, "success", eventObject, out _, out _, out _);
                _ = prevented;
            }
            else if (!completion.IsSuccess)
            {
                state.ErrorName = completion.ErrorName;
                state.ErrorMessage = completion.ErrorMessage;
                state.Done = true;
                var eventObject = IdbPlainEvent("error", wrapper.Object);
                bool prevented = IdbDispatch(wrapper, "error", eventObject, out _, out _, out _);
                completion.EventPrevented = prevented;
            }
        }
        idbEngine!.Acknowledge(completion);
    }

    private void OnIdbTransactionComplete(IdbTransaction transaction)
    {
        if (!idbTxByTx.TryGetValue(transaction, out var state) || state.Target is null || state.CompletionFired) return;
        state.CompletionFired = true;
        var eventObject = IdbPlainEvent("complete", state.Target.Object);
        IdbDispatch(state.Target, "complete", eventObject, out _, out _, out _);
    }

    private void OnIdbTransactionAbort(IdbTransaction transaction)
    {
        if (!idbTxByTx.TryGetValue(transaction, out var state) || state.Target is null) return;
        var open = idbOpens.Values.FirstOrDefault(o => o.UpgradeTx is not null && ReferenceEquals(o.UpgradeTx.Tx, transaction));
        if (open is not null)
        {
            var abortEvent = IdbPlainEvent("abort", state.Target.Object);
            IdbDispatch(state.Target, "abort", abortEvent, out _, out _, out _);
            idbEngine!.CompleteUpgrade(open.Request.OpenId, abort: true, transaction.AbortName ?? "AbortError", transaction.AbortMessage ?? "");
            return;
        }
        var eventObject = IdbPlainEvent("abort", state.Target.Object);
        IdbDispatch(state.Target, "abort", eventObject, out _, out _, out _);
    }

    private void OnIdbVersionChangeNeeded(IdbOpenOperation open, IReadOnlyList<IdbConnectionRecord> records, ulong oldVersion, ulong? newVersion)
    {
        lock (idbRoundGate) idbRoundPending[open.Id] = records.Count;
        if (records.Count == 0)
        {
            idbEngine!.ReportVersionChangeRound(open.Id);
            return;
        }
        foreach (var record in records)
        {
            (DomBindings Bindings, IdbConnectionState Conn)? owner;
            lock (IdbOwnerGate) owner = IdbConnectionOwners.TryGetValue(record.Id, out var found) ? found : null;
            if (owner is null)
            {
                IdbCountVersionRound(open.Id);
                continue;
            }
            if (ReferenceEquals(owner.Value.Bindings, this))
            {
                FireIdbVersionChange(owner.Value.Conn, oldVersion, newVersion);
                IdbCountVersionRound(open.Id);
            }
            else
            {
                var other = owner.Value.Bindings;
                var conn = owner.Value.Conn;
                other.scheduler.Post(() =>
                {
                    other.FireIdbVersionChange(conn, oldVersion, newVersion);
                    IdbCountVersionRound(open.Id);
                });
            }
        }
    }

    private void FireIdbVersionChange(IdbConnectionState conn, ulong oldVersion, ulong? newVersion)
    {
        if (conn.Target is null || conn.Closed) return;
        var eventObject = IdbVersionChangeEvent(conn.Target, oldVersion, newVersion);
        IdbDispatch(conn.Target, "versionchange", eventObject, out _, out _, out _);
    }

    private void IdbCountVersionRound(Guid openId)
    {
        bool done = false;
        lock (idbRoundGate)
        {
            if (idbRoundPending.TryGetValue(openId, out var remaining))
            {
                remaining--;
                if (remaining <= 0) { idbRoundPending.Remove(openId); done = true; }
                else idbRoundPending[openId] = remaining;
            }
        }
        if (done) idbEngine!.ReportVersionChangeRound(openId);
    }

    private void OnIdbUpgradeNeeded(IdbOpenOperation open, IdbTransaction transaction, ulong oldVersion, ulong newVersion)
    {
        if (!idbOpens.TryGetValue(open.Id, out var state)) return;
        var upgradeConn = new IdbConnectionState
        {
            Conn = transaction.Connection,
            Origin = open.Origin,
            DbName = open.DbName,
            Version = newVersion,
        };
        var upgradeDbTarget = NewIdbTarget(upgradeConn, idbDatabaseClass);
        upgradeConn.Target = upgradeDbTarget;
        IdbRegisterOwner(upgradeConn, this);
        var txState = new IdbTransactionState { Tx = transaction, Conn = upgradeConn };
        var txTarget = NewIdbTarget(txState, idbTransactionClass);
        txState.Target = txTarget;
        idbTxByTx[transaction] = txState;
        state.UpgradeTx = txState;
        state.UpgradeTxTarget = txTarget;
        state.UpgradeDbTarget = upgradeDbTarget;
        state.ConnectionTarget = upgradeDbTarget;
        state.OldVersion = oldVersion;
        state.NewVersion = newVersion;
        if (!idbRequestTargets.TryGetValue(state.Request, out var wrapper)) return;
        bool abort = false;
        string errorName = "AbortError";
        string errorMessage = "The upgrade transaction was aborted.";
        var eventObject = IdbVersionChangeEvent(wrapper, oldVersion, newVersion);
        IdbDispatch(wrapper, "upgradeneeded", eventObject, out bool listenerThrew, out string throwName, out string throwMessage);
        if (listenerThrew) { abort = true; errorName = "AbortError"; errorMessage = throwMessage; }
        if (transaction.Aborted) { abort = true; errorName = transaction.AbortName ?? "AbortError"; errorMessage = transaction.AbortMessage ?? errorMessage; }
        _ = throwName;
        idbEngine!.CompleteUpgrade(open.Id, abort, errorName, errorMessage);
    }

    private void IdbFireOpenEvent(Guid openId, string type, bool isError)
    {
        if (!idbOpens.TryGetValue(openId, out var state)) return;
        if (!idbRequestTargets.TryGetValue(state.Request, out var wrapper)) return;
        if (type == "blocked")
        {
            var eventObject = IdbVersionChangeEvent(wrapper, state.OldVersion, state.NewVersion);
            IdbDispatch(wrapper, "blocked", eventObject, out _, out _, out _);
        }
    }

    private void OnIdbOpenFinished(IdbOpenOperation open, IdbConnection? connection, string? errorName, string? errorMessage)
    {
        if (!idbOpens.TryGetValue(open.Id, out var state)) return;
        idbOpens.Remove(open.Id);
        if (state.FinishedFired) return;
        state.FinishedFired = true;
        // Settle the result on the request itself: the registry entry
        // below is removed before dispatch, but late result reads
        // (after success returns) must still see the connection.
        if (!idbRequestTargets.TryGetValue(state.Request, out var wrapper)) return;
        state.Request.Done = true;
        if (state.UpgradeDbTarget is { } upgradeTarget && upgradeTarget.State is IdbConnectionState upgradeConn)
        {
            upgradeConn.Closed = true;
            IdbUnregisterOwner(upgradeConn.Conn.Record.Id);
        }
        if (errorName is not null)
        {
            state.Request.ErrorName = errorName;
            state.Request.ErrorMessage = errorMessage;
            var eventObject = IdbPlainEvent("error", wrapper.Object);
            bool prevented = IdbDispatch(wrapper, "error", eventObject, out _, out _, out _);
            _ = prevented;
            return;
        }
        if (!open.IsDelete && connection is { } conn)
        {
            var connState = new IdbConnectionState
            {
                Conn = conn,
                Origin = open.Origin,
                DbName = open.DbName,
                Version = (ulong)IdbDatabases.GetStore(open.Origin).GetDatabaseVersion(open.DbName),
            };
            var connTarget = NewIdbTarget(connState, idbDatabaseClass);
            connState.Target = connTarget;
            IdbRegisterOwner(connState, this);
            state.Connection = connState;
            state.ConnectionTarget = connTarget;
            state.Request.OpenConnectionTarget = connTarget;
        }
        else if (open.IsDelete)
        {
            state.ConnectionTarget = null;
        }
        var successEvent = IdbPlainEvent("success", wrapper.Object);
        IdbDispatch(wrapper, "success", successEvent, out _, out _, out _);
    }
}

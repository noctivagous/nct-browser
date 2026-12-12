// The realm-agnostic half of the messaging serialiser (surface 3): the
// envelope codec both realms evaluate. __nctEncode walks a value with the
// page structuredClone() acceptance set and the §2.7.8 transfer rules and
// returns an envelope JSON string; __nctDecode rebuilds {v, p} (value plus
// adopted ports in transfer-list order). Realm leaves — Blob/File bytes
// and port adoption — go through __nctHostEncode / __nctHostDecode /
// __nctPortAdopt, which each realm installs for itself.
namespace Nct.Browser.Core.JavaScript;

internal static class StructuredCloneCodec
{
    internal const string CodecSource = @"(function () {
  function DCE(message) {
    var e = new Error(message);
    e.name = 'DataCloneError';
    return e;
  }
  var B64A = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  var B64R = {};
  (function () {
    for (var i = 0; i < 64; i++) B64R[B64A.charAt(i)] = i;
  })();
  function bytesToB64(bytes) {
    var s = '';
    var i = 0;
    for (i = 0; i + 2 < bytes.length; i += 3) {
      var n = (bytes[i] << 16) | (bytes[i + 1] << 8) | bytes[i + 2];
      s += B64A[(n >> 18) & 63] + B64A[(n >> 12) & 63] + B64A[(n >> 6) & 63] + B64A[n & 63];
    }
    var rem = bytes.length - i;
    if (rem === 1) {
      var n1 = bytes[i] << 16;
      s += B64A[(n1 >> 18) & 63] + B64A[(n1 >> 12) & 63] + '==';
    } else if (rem === 2) {
      var n2 = (bytes[i] << 16) | (bytes[i + 1] << 8);
      s += B64A[(n2 >> 18) & 63] + B64A[(n2 >> 12) & 63] + B64A[(n2 >> 6) & 63] + '=';
    }
    return s;
  }
  function b64ToBytes(b64) {
    var s = String(b64);
    var len = s.length;
    if (len % 4 !== 0) throw DCE('The value cannot be deserialized.');
    var pad = 0;
    if (len > 0 && s.charAt(len - 1) === '=') pad++;
    if (len > 1 && s.charAt(len - 2) === '=') pad++;
    var out = new Uint8Array((len / 4) * 3 - pad);
    var p = 0;
    for (var i = 0; i < len; i += 4) {
      var a = B64R[s.charAt(i)];
      var b = B64R[s.charAt(i + 1)];
      var c = s.charAt(i + 2) === '=' ? 0 : B64R[s.charAt(i + 2)];
      var d = s.charAt(i + 3) === '=' ? 0 : B64R[s.charAt(i + 3)];
      if (a === undefined || b === undefined || c === undefined || d === undefined) throw DCE('The value cannot be deserialized.');
      var n = (a << 18) | (b << 12) | (c << 6) | d;
      out[p++] = (n >> 16) & 255;
      if (p < out.length) out[p++] = (n >> 8) & 255;
      if (p < out.length) out[p++] = n & 255;
    }
    return out;
  }
  function transferOf(options) {
    if (options === undefined || options === null) return [];
    if (Array.isArray(options)) return Array.prototype.slice.call(options);
    if (typeof options !== 'object' && typeof options !== 'function') return [];
    var t = options.transfer;
    if (t === undefined || t === null) return [];
    if (typeof t === 'string' || ((typeof t !== 'object' && typeof t !== 'function') || typeof t.length !== 'number')) throw new TypeError('transfer must be a sequence.');
    return Array.prototype.slice.call(t);
  }
  globalThis.__nctTransferOf = transferOf;
  function viewName(v) {
    var tag = Object.prototype.toString.call(v);
    if (tag === '[object DataView]') return 'DataView';
    return tag.slice(8, -1);
  }
  function globalCtor(name) {
    try {
      var c = globalThis[name];
      return (typeof c === 'function') ? c : null;
    } catch (ignored) { return null; }
  }
  var STDERRS = ['Error', 'EvalError', 'RangeError', 'ReferenceError', 'SyntaxError', 'TypeError', 'URIError'];
  globalThis.__nctEncode = function (value, options) {
    var transfer = transferOf(options);
    var listedPorts = [];
    var i;
    var j;
    for (i = 0; i < transfer.length; i++) {
      var tr = transfer[i];
      var trPort = tr !== null && (typeof tr === 'object' || typeof tr === 'function') && typeof tr.__nctPortId === 'string';
      var trBuf = typeof ArrayBuffer === 'function' && (tr instanceof ArrayBuffer);
      if (!trPort && !trBuf) throw DCE('Transfer entries must be MessagePorts or ArrayBuffers.');
      if (trBuf) throw DCE('ArrayBuffer transfer needs detach, which this binding cannot represent.');
      for (j = 0; j < i; j++) if (transfer[j] === tr) throw DCE('A transferable appears twice in the transfer list.');
      if (tr.__nctPortDetached) throw DCE('A detached port cannot be transferred.');
      listedPorts.push(tr.__nctPortId);
    }
    var nodes = [];
    var seen = new Map();
    function push(n) { nodes.push(n); return nodes.length - 1; }
    function fillProps(v, idx) {
      var keys = Object.keys(v);
      for (var q = 0; q < keys.length; q++) nodes[idx].p.push([keys[q], enc(v[keys[q]])]);
      if (typeof Object.getOwnPropertySymbols === 'function') {
        var syms = Object.getOwnPropertySymbols(v);
        for (var w = 0; w < syms.length; w++) {
          if (Object.prototype.propertyIsEnumerable.call(v, syms[w])) {
            var d = syms[w].description;
            nodes[idx].s.push([(d === undefined) ? null : String(d), enc(v[syms[w]])]);
          }
        }
      }
    }
    function enc(v) {
      if (v === null) return push({t:'v', v:null});
      var t = typeof v;
      if (t === 'undefined') return push({t:'u'});
      if (t === 'boolean' || t === 'string') return push({t:'v', v:v});
      if (t === 'number') {
        if (v !== v) return push({t:'nan'});
        if (v === Infinity) return push({t:'inf'});
        if (v === -Infinity) return push({t:'ninf'});
        if (v === 0 && 1 / v === -Infinity) return push({t:'neg0'});
        return push({t:'v', v:v});
      }
      if (t === 'bigint') return push({t:'bi', v:String(v)});
      if (t === 'function' || t === 'symbol') throw DCE('The value cannot be cloned.');
      if (seen.has(v)) return push({t:'r', r: seen.get(v)});
      var hosted = __nctHostEncode(v);
      if (hosted !== undefined) {
        if (hosted instanceof Error) throw hosted;
        var hi = push(hosted);
        seen.set(v, hi);
        return hi;
      }
      if ((t === 'object' || t === 'function') && typeof v.__nctPortId === 'string') {
        var k;
        for (k = 0; k < transfer.length; k++) {
          if (transfer[k] === v) {
            var pi = push({t:'port', id: v.__nctPortId});
            seen.set(v, pi);
            return pi;
          }
        }
        throw DCE('A MessagePort must be transferred, not cloned.');
      }
      var idx;
      var e;
      if (v instanceof Date) {
        var ms = v.getTime();
        idx = (ms !== ms) ? push({t:'dateBad'}) : push({t:'date', v:ms});
        seen.set(v, idx);
        return idx;
      }
      if (v instanceof RegExp) {
        idx = push({t:'re', s:v.source, f:v.flags});
        seen.set(v, idx);
        return idx;
      }
      if (typeof ArrayBuffer === 'function' && v instanceof ArrayBuffer) {
        if (v.resizable || v.growable) throw DCE('A resizable ArrayBuffer cannot be cloned here.');
        var cp;
        try { cp = v.slice(0); } catch (sliced) { throw DCE('The ArrayBuffer cannot be cloned.'); }
        idx = push({t:'buf', b: bytesToB64(new Uint8Array(cp))});
        seen.set(v, idx);
        return idx;
      }
      if (typeof SharedArrayBuffer === 'function' && v instanceof SharedArrayBuffer) throw DCE('A SharedArrayBuffer cannot be cloned here.');
      if (typeof ArrayBuffer === 'function' && ArrayBuffer.isView(v)) {
        var bnode = enc(v.buffer);
        if (v instanceof DataView) idx = push({t:'dview', b:bnode, off:v.byteOffset, len:v.byteLength});
        else idx = push({t:'view', c:viewName(v), b:bnode, off:v.byteOffset, len:v.length});
        seen.set(v, idx);
        return idx;
      }
      if (v instanceof Map) {
        idx = push({t:'map', e:[]});
        seen.set(v, idx);
        v.forEach(function (val, key) { nodes[idx].e.push([enc(key), enc(val)]); });
        return idx;
      }
      if (v instanceof Set) {
        idx = push({t:'set', e:[]});
        seen.set(v, idx);
        v.forEach(function (val) { nodes[idx].e.push(enc(val)); });
        return idx;
      }
      if (Array.isArray(v)) {
        idx = push({t:'arr', len:v.length, e:[]});
        seen.set(v, idx);
        for (e = 0; e < v.length; e++) nodes[idx].e.push((e in v) ? enc(v[e]) : push({t:'hole'}));
        return idx;
      }
      if (t === 'object') {
        var proto = Object.getPrototypeOf(v);
        if (proto === Object.prototype || proto === null) {
          idx = push({t:'obj', np: proto === null, p:[], s:[]});
          seen.set(v, idx);
          fillProps(v, idx);
          return idx;
        }
        if (v instanceof Boolean || v instanceof Number || v instanceof String || v instanceof BigInt) {
          var prim = v.valueOf();
          var kind = (prim === null || prim === undefined) ? '' : typeof prim;
          var kk = (kind === 'boolean') ? 'b' : (kind === 'number') ? 'n' : (kind === 'string') ? 's' : (kind === 'bigint') ? 'g' : '';
          if (kk === '') throw DCE('The value cannot be cloned.');
          idx = push({t:'box', k:kk, v:-1});
          seen.set(v, idx);
          nodes[idx].v = enc(prim);
          return idx;
        }
        if (v instanceof Error) {
          idx = push({t:'err', c:'Error', m:'', cu:-1});
          seen.set(v, idx);
          var nm = ('name' in v) ? v.name : 'Error';
          var mraw = ('message' in v) ? v.message : '';
          var std = (typeof nm === 'string' && STDERRS.indexOf(nm) >= 0) ? nm : 'Error';
          nodes[idx].c = std;
          nodes[idx].m = (mraw === undefined) ? '' : String(mraw);
          try {
            if (v.cause !== undefined) nodes[idx].cu = enc(v.cause);
          } catch (ignoredCause) { nodes[idx].cu = -1; }
          return idx;
        }
        if (typeof Promise === 'function' && v instanceof Promise) throw DCE('A Promise cannot be cloned.');
        if (typeof WeakMap === 'function' && v instanceof WeakMap) throw DCE('A WeakMap cannot be cloned.');
        if (typeof WeakSet === 'function' && v instanceof WeakSet) throw DCE('A WeakSet cannot be cloned.');
        if (typeof WeakRef === 'function' && v instanceof WeakRef) throw DCE('A WeakRef cannot be cloned.');
        if (typeof FinalizationRegistry === 'function' && v instanceof FinalizationRegistry) throw DCE('A FinalizationRegistry cannot be cloned.');
        idx = push({t:'obj', np:false, p:[], s:[]});
        seen.set(v, idx);
        fillProps(v, idx);
        return idx;
      }
      throw DCE('The value cannot be cloned here.');
    }
    var root = enc(value);
    var prep = __nctPortTransferPrepare(listedPorts);
    if (prep instanceof Error) throw prep;
    var tids = listedPorts.slice();
    for (var di = 0; di < transfer.length; di++) transfer[di].__nctPortDetached = true;
    return JSON.stringify({nodes:nodes, root:root, tids:tids});
  };
  function makeErr(n) {
    var C = globalCtor(n.c);
    var e;
    try { e = C ? new C(n.m) : new Error(n.m); }
    catch (ignoredNew) { e = new Error(n.m); }
    if (e.name !== n.c) { try { e.name = n.c; } catch (ignoredName) {} }
    return e;
  }
  globalThis.__nctDecode = function (json) {
    var env = JSON.parse(json);
    var nodes = env.nodes;
    var out = new Array(nodes.length);
    var adopted = {};
    var i;
    var j;
    function attach(id) {
      if (adopted[id] === undefined) {
        if (typeof globalThis.__nctWrapPort !== 'function') throw DCE('A transferred port cannot be received here.');
        adopted[id] = globalThis.__nctWrapPort(id, true);
      }
      return adopted[id];
    }
    for (i = 0; i < nodes.length; i++) {
      var n = nodes[i];
      switch (n.t) {
        case 'v': out[i] = n.v; break;
        case 'u': out[i] = undefined; break;
        case 'nan': out[i] = NaN; break;
        case 'inf': out[i] = Infinity; break;
        case 'ninf': out[i] = -Infinity; break;
        case 'neg0': out[i] = -0; break;
        case 'bi': out[i] = BigInt(n.v); break;
        case 'date': out[i] = new Date(n.v); break;
        case 'dateBad': out[i] = new Date(NaN); break;
        case 're': out[i] = new RegExp(n.s, n.f); break;
        case 'buf': out[i] = b64ToBytes(n.b).buffer; break;
        case 'map': out[i] = new Map(); break;
        case 'set': out[i] = new Set(); break;
        case 'arr': out[i] = new Array(n.len); break;
        case 'obj': out[i] = n.np ? Object.create(null) : {}; break;
        case 'port': out[i] = attach(n.id); break;
        case 'blob':
        case 'file': {
          var hd = __nctHostDecode(n);
          if (hd instanceof Error) throw hd;
          out[i] = hd;
          break;
        }
        case 'err':
        case 'box':
        case 'view':
        case 'dview':
        case 'r':
        case 'hole': out[i] = null; break;
        default: throw DCE('The value cannot be deserialized.');
      }
    }
    for (i = 0; i < nodes.length; i++) {
      var m = nodes[i];
      if (m.t === 'box') {
        var inner = out[m.v];
        out[i] = m.k === 'b' ? new Boolean(inner) : m.k === 'n' ? new Number(inner) : m.k === 's' ? new String(inner) : Object(inner);
      } else if (m.t === 'view') {
        var VC = globalCtor(m.c);
        if (!VC) throw DCE('The value cannot be deserialized.');
        out[i] = new VC(res(m.b), m.off, m.len);
      } else if (m.t === 'dview') {
        out[i] = new DataView(res(m.b), m.off, m.len);
      } else if (m.t === 'err') {
        out[i] = makeErr(m);
      }
    }
    function res(idx) {
      var t = nodes[idx].t;
      while (t === 'r') { idx = nodes[idx].r; t = nodes[idx].t; }
      return out[idx];
    }
    for (i = 0; i < nodes.length; i++) {
      var u = nodes[i];
      if (u.t === 'arr') {
        for (j = 0; j < u.e.length; j++) {
          var ei = u.e[j];
          if (nodes[ei].t !== 'hole') out[i][j] = res(ei);
        }
      } else if (u.t === 'obj') {
        for (j = 0; j < u.p.length; j++) out[i][u.p[j][0]] = res(u.p[j][1]);
        for (j = 0; j < u.s.length; j++) {
          var dn = u.s[j][0];
          out[i][(dn === null) ? Symbol() : Symbol(dn)] = res(u.s[j][1]);
        }
      } else if (u.t === 'map') {
        for (j = 0; j < u.e.length; j++) out[i].set(res(u.e[j][0]), res(u.e[j][1]));
      } else if (u.t === 'set') {
        for (j = 0; j < u.e.length; j++) out[i].add(res(u.e[j]));
      }
    }
    for (i = 0; i < nodes.length; i++) {
      var q = nodes[i];
      if (q.t === 'err' && q.cu !== -1 && q.cu !== undefined && q.cu !== null) {
        try { out[i].cause = res(q.cu); } catch (ignoredC) {}
      }
    }
    var ports = [];
    var tids = env.tids || [];
    for (i = 0; i < tids.length; i++) ports.push(attach(tids[i]));
    return {v: out[env.root], p: ports};
  };
})();";

    /// <summary>Host-backed MessagePort/MessageChannel (surface 3). Every
    /// wrapper carries a non-enumerable __nctPortId bound to a
    /// MessagePortHost endpoint; the port message queue lives on the
    /// endpoint (host), so early messages survive until start() and
    /// transfer can move entanglement across realms. Same-realm §125
    /// behaviour is preserved through the same machinery.</summary>
    internal const string PortsSource = @"(function () {
  function DCEPort(message) {
    var e = new Error(message);
    e.name = 'DataCloneError';
    return e;
  }
  function MessagePort() {
    this._closed = true;
    this._pid = null;
    this._listeners = [];
    this._mListeners = [];
    this._onmessage = null;
    this._onmessageerror = null;
    Object.defineProperty(this, '__nctPortId', { value: null, writable: true, enumerable: false, configurable: false });
    Object.defineProperty(this, '__nctPortDetached', { value: false, writable: true, enumerable: false, configurable: false });
  }
  function wrapPort(id, adopted) {
    var p = Object.create(MessagePort.prototype);
    p._closed = false;
    p._pid = null;
    p._listeners = [];
    p._mListeners = [];
    p._onmessage = null;
    p._onmessageerror = null;
    var realId = adopted ? __nctPortAdopt(id, p) : (__nctPortRegister(id, p), id);
    if (realId instanceof Error) throw realId;
    p._pid = realId;
    Object.defineProperty(p, '__nctPortId', { value: realId, writable: false, enumerable: false, configurable: false });
    Object.defineProperty(p, '__nctPortDetached', { value: false, writable: true, enumerable: false, configurable: false });
    __nctPortWrappers[realId] = p;
    return p;
  }
  globalThis.__nctWrapPort = wrapPort;
  MessagePort.prototype.postMessage = function (data, options) {
    var transfer = __nctTransferOf(options);
    var si;
    for (si = 0; si < transfer.length; si++) {
      if (transfer[si] === this) throw DCEPort('A port cannot transfer itself.');
    }
    var envelope = __nctEncode(data, transfer);
    if (this._closed || this._pid === null || this.__nctPortDetached) return;
    var target = __nctPortTarget(this._pid);
    if (target === null || target === undefined) return;
    var tw = __nctPortWrappers[target];
    if (tw !== undefined) {
      for (si = 0; si < transfer.length; si++) {
        if (transfer[si] === tw) return;
      }
    }
    __nctPortPost(this._pid, envelope);
  };
  MessagePort.prototype._dispatch = function (evt) {
    if (this._closed) return;
    var i;
    if (evt.type === 'messageerror') {
      if (typeof this._onmessageerror === 'function') this._onmessageerror.call(this, evt);
      var m = this._mListeners.slice();
      for (i = 0; i < m.length; i++) m[i].call(this, evt);
    } else {
      if (typeof this._onmessage === 'function') this._onmessage.call(this, evt);
      var l = this._listeners.slice();
      for (i = 0; i < l.length; i++) l[i].call(this, evt);
    }
  };
  MessagePort.prototype.start = function () {
    if (this._closed || this._pid === null) return;
    __nctPortStart(this._pid);
  };
  MessagePort.prototype.close = function () {
    if (this._closed && this._pid === null) return;
    this._closed = true;
    if (this._pid !== null) {
      delete __nctPortWrappers[this._pid];
      __nctPortClose(this._pid);
      this._pid = null;
    }
  };
  MessagePort.prototype.addEventListener = function (type, listener) {
    if (typeof listener !== 'function') return;
    if (type === 'message') this._listeners.push(listener);
    else if (type === 'messageerror') this._mListeners.push(listener);
  };
  MessagePort.prototype.removeEventListener = function (type, listener) {
    var list = type === 'message' ? this._listeners : type === 'messageerror' ? this._mListeners : null;
    if (list === null) return;
    var i = list.indexOf(listener);
    if (i >= 0) list.splice(i, 1);
  };
  MessagePort.prototype.dispatchEvent = function () { return true; };
  Object.defineProperty(MessagePort.prototype, 'onmessage', {
    get: function () { return this._onmessage; },
    set: function (fn) {
      this._onmessage = (typeof fn === 'function') ? fn : null;
      if (this._onmessage) this.start();
    },
    enumerable: true, configurable: true
  });
  Object.defineProperty(MessagePort.prototype, 'onmessageerror', {
    get: function () { return this._onmessageerror; },
    set: function (fn) {
      this._onmessageerror = (typeof fn === 'function') ? fn : null;
      if (this._onmessageerror) this.start();
    },
    enumerable: true, configurable: true
  });
  function MessageChannel() {
    var pair = __nctPortCreatePair();
    this.port1 = wrapPort(pair[0], false);
    this.port2 = wrapPort(pair[1], false);
  }
  globalThis.__nctPortWrappers = {};
  globalThis.MessagePort = MessagePort;
  globalThis.MessageChannel = MessageChannel;
})();";
}

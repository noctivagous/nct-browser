using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Security.Cryptography;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.IndexedDb;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Scheduling;
using Nct.Browser.Rendering;
using Nct.Browser.Rendering.Isolation;
using Nct.Layout.Browser;
using SkiaSharp;

/// <summary>Section 283's fetcher: a bare page on any https host —
/// the IDB surface is origin-scoped, so every view navigates to an
/// https URL of the origin under test.</summary>
sealed class IdbFetcher : PageFetcher
{
    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default) =>
        Task.FromResult(new FetchedPage(uri, 200, "text/html", "utf-8", Encoding.UTF8.GetBytes("<html><body>idb</body></html>")));
}

internal partial class Program
{

    // ---- 306. IndexedDB 3 (W3C), pinned index.bs f9f83f1: first the
    internal static async Task Section306()
    {
// ---- 306. IndexedDB 3 (W3C), pinned index.bs f9f83f1: first the
// storage foundation on its own (key ordering, the SQLite store;
// unguarded so it runs everywhere SQLite loads), then the script
// surface (factory, open/versionchange, transactions, records,
// cursors, key ranges). The full enumeration lives in
// plans/indexeddb-checklist.md; this section pins the behavior.
if (Winsqlite.IsAvailable)
{
    Check(IdbKey.Compare(IdbKey.FromNumber(1), IdbKey.FromNumber(2)) < 0, "306: numbers order numerically");
    Check(IdbKey.Compare(IdbKey.FromNumber(double.NegativeInfinity), IdbKey.FromDate(0)) < 0, "306: every number orders below every date");
    Check(IdbKey.Compare(IdbKey.FromString("a"), IdbKey.FromBinary(new byte[] { 0 })) < 0, "306: every string orders below every binary key");
    Check(IdbKey.Compare(IdbKey.FromArray([]), IdbKey.FromString("z")) > 0, "306: every array orders above every string");
    Check(IdbKey.Compare(IdbKey.FromNumber(-0.0), IdbKey.FromNumber(0.0)) == 0, "306: -0 and +0 compare equal (one encoding serves both)");
    Check(IdbKey.Compare(IdbKey.FromString("a"), IdbKey.FromString("aa")) < 0, "306: a string prefix orders first");
    Check(IdbKey.Compare(IdbKey.FromArray([IdbKey.FromNumber(1)]), IdbKey.FromArray([IdbKey.FromNumber(1), IdbKey.FromNumber(2)])) < 0, "306: an array prefix orders first");
    var order301 = new List<IdbKey> { IdbKey.FromString("a"), IdbKey.FromNumber(2), IdbKey.FromDate(1000), IdbKey.FromNumber(double.NegativeInfinity), IdbKey.FromBinary([0x61]), IdbKey.FromArray([]) }
        .OrderBy(k => k, Comparer<IdbKey>.Create(static (a, b) => IdbKey.Compare(a, b))).ToList();
    var blobs301 = order301.Select(IdbKey.ToSortBlob).ToList();
    bool blobsOrdered301 = true;
    for (int i = 1; i < blobs301.Count; i++)
        if (blobs301[i - 1].AsSpan().SequenceCompareTo(blobs301[i].AsSpan()) > 0) blobsOrdered301 = false;
    Check(blobsOrdered301, "306: the sort blob orders exactly as Compare orders (the layer's key-ordering answer)");
    using (var mem283 = new SqliteIdbStore(":memory:"))
    {
        mem283.CreateDatabase("db1", 1);
        var store283 = mem283.CreateStore("db1", "s", null, false);
        var key283 = IdbKey.FromString("k");
        mem283.PutRecord(store283.Id, IdbKey.ToSortBlob(key283), key283.ToCanonicalJson(), "{}");
        Check(mem283.CountRange(store283.Id, null, false, null, false) == 1, "306: the memory store round-trips one record");
    }
    Console.WriteLine("Browser IndexedDB foundation checks passed");
}
else Console.WriteLine("skip: no SQLite library - IndexedDB foundation checks not run");

if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    var idbFetch = new IdbFetcher();
    using var view283 = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), idbFetch), idbFetch, networkGrant);
    await view283.NavigateAsync(new Uri("https://idb.test/"));
    string S283(string s) => view283.Evaluate(s) as string ?? "";
    bool B283(string s) => S283(s) == "yes";
    async Task<string> Wait283(string probe, int tries = 120)
    {
        for (int i = 0; i < tries; i++)
        {
            var got = S283(probe);
            if (got != "pending") return got;
            view283.PumpScriptTasks();
            await Task.Delay(10);
        }
        return "timeout";
    }
    Check(B283("(function(){return (typeof indexedDB === 'object' && indexedDB !== null && indexedDB.constructor.name === 'IDBFactory' && indexedDB instanceof IDBFactory && typeof indexedDB.open === 'function' && typeof indexedDB.deleteDatabase === 'function' && typeof indexedDB.databases === 'function' && typeof indexedDB.cmp === 'function')?'yes':'no';})()"),
        "306: indexedDB is an IDBFactory with open/deleteDatabase/databases/cmp");
    Check(B283("(function(){return (typeof IDBRequest === 'function' && typeof IDBOpenDBRequest === 'function' && typeof IDBDatabase === 'function' && typeof IDBTransaction === 'function' && typeof IDBObjectStore === 'function' && typeof IDBIndex === 'function' && typeof IDBKeyRange === 'function' && typeof IDBCursor === 'function' && typeof IDBCursorWithValue === 'function' && typeof IDBRecord === 'function')?'yes':'no';})()"),
        "306: every IDB interface constructor exists");
    Check(B283("(function(){try{IDBRequest(); return 'no';}catch(e){return (e instanceof TypeError && e.message === 'Illegal constructor')?'yes':'no';}})()"),
        "306: IDB constructors throw Illegal constructor");
    view283.Evaluate("""
        window.__log283 = [];
        (function(){
          var rq = indexedDB.open('db1', 1);
          window.__rq283 = rq;
          rq.onupgradeneeded = function(e){
            __log283.push('up:' + e.oldVersion + '->' + e.newVersion + ':' + (e.target === rq) + ':' + (e instanceof IDBVersionChangeEvent));
            var db = rq.result;
            var s = db.createObjectStore('items', { keyPath: 'id' });
            s.createIndex('byName', 'name', { unique: true });
            __log283.push('stores:' + db.objectStoreNames.length + ':' + db.objectStoreNames[0]);
          };
          rq.onsuccess = function(){ __log283.push('ok:' + rq.result.version + ':' + rq.readyState + ':' + (rq.result instanceof IDBDatabase)); };
          rq.onerror = function(e){ __log283.push('err:' + (e.target.error ? e.target.error.name : '?')); };
        })();
        """);
    Check(await Wait283("window.__log283.join('|').indexOf('ok:') >= 0 ? window.__log283.join('|') : 'pending'") == "up:0->1:true:true|stores:1:items|ok:1:done:true",
        "306: open(1) fires upgradeneeded (0->1) then success; the store and unique index are created in upgrade");
    view283.Evaluate("""
        window.__logB = [];
        function reqDoneB(rq, tag, fmt) {
          return new Promise((resolve) => {
            rq.onsuccess = function(){ var v; try { v = fmt(rq); } catch (e) { v = 'FMTTHREW:' + e.name; } __logB.push(tag + ':ok:' + v); resolve(0); };
            rq.onerror = function(e){ __logB.push(tag + ':err:' + (e.target.error ? e.target.error.name : '?')); resolve(0); };
          });
        }
        window.__runB = async function(){
          try {
            var openRq = indexedDB.open('dbB', 1);
            openRq.onupgradeneeded = function(){ openRq.result.createObjectStore('s', { keyPath: 'id', autoIncrement: true }); };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            await reqDoneB(db.transaction('s', 'readwrite').objectStore('s').put({ id: 1, name: 'a' }), 'put1', r => r.result);
            await reqDoneB(db.transaction('s', 'readonly').objectStore('s').get(1), 'get1', r => r.result.name + ':' + r.result.id);
            await reqDoneB(db.transaction('s', 'readwrite').objectStore('s').add({ id: 1, name: 'dup' }), 'addDup', r => '?');
            await reqDoneB(db.transaction('s', 'readwrite').objectStore('s').add({ name: 'auto' }), 'addAuto', r => r.result);
            await reqDoneB(db.transaction('s', 'readonly').objectStore('s').count(), 'count', r => r.result);
            await reqDoneB(db.transaction('s', 'readonly').objectStore('s').getAll(), 'getAll', r => r.result.length + ':' + r.result.map(x => x.name).join(','));
            var tx5 = db.transaction('s', 'readwrite');
            await reqDoneB(tx5.objectStore('s').delete(1), 'del', r => String(r.result));
            await reqDoneB(tx5.objectStore('s').get(1), 'getGone', r => String(r.result));
            await reqDoneB(db.transaction('s', 'readwrite').objectStore('s').put({ id: {}, name: 'bad' }), 'badKey', r => '?');
            await reqDoneB(db.transaction('s', 'readwrite').objectStore('s').put({ id: 1, name: 'back' }), 'putBack', r => r.result);
            await reqDoneB(db.transaction('s', 'readonly').objectStore('s').getAllKeys(), 'getAllKeys', r => r.result.join(','));
            await reqDoneB(db.transaction('s', 'readonly').objectStore('s').getKey(2), 'getKey', r => r.result);
            __logB.push('done');
          } catch (ex) { __logB.push('bthrew:' + ex.name + ':' + ex.message); }
        };
        window.__runB();
        """);
    Check(await Wait283("window.__logB.indexOf('done') >= 0 ? window.__logB.join('|') : 'pending'", 200) == "put1:ok:1|get1:ok:a:1|addDup:err:ConstraintError|addAuto:ok:2|count:ok:2|getAll:ok:2:a,auto|del:ok:undefined|getGone:ok:undefined|badKey:err:DataError|putBack:ok:1|getAllKeys:ok:1,2|getKey:ok:2|done",
        "306: records: put/get/add/duplicate-ConstraintError/autoIncrement/count/getAll/delete/get-missing-undefined/bad-key-DataError/getAllKeys/getKey");
    view283.Evaluate("""
        window.__logC = [];
        function reqDoneC(rq, tag, fmt) {
          return new Promise((resolve) => {
            rq.onsuccess = function(){ var v; try { v = fmt(rq); } catch (e) { v = 'FMTTHREW:' + e.name; } __logC.push(tag + ':ok:' + v); resolve(0); };
            rq.onerror = function(e){ __logC.push(tag + ':err:' + (e.target.error ? e.target.error.name : '?')); resolve(0); };
          });
        }
        window.__runC = async function(){
          try {
            var openRq = indexedDB.open('dbC', 1);
            openRq.onupgradeneeded = function(){
              var s = openRq.result.createObjectStore('s', { keyPath: 'id' });
              s.createIndex('byName', 'name', { unique: true });
              s.createIndex('byTag', 'tags', { unique: false, multiEntry: true });
            };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            var tx = db.transaction('s', 'readwrite');
            var so = tx.objectStore('s');
            var q1 = so.put({ id: 1, name: 'a', tags: ['x', 'y'] });
            var q2 = so.put({ id: 2, name: 'b', tags: ['y', 'z'] });
            await reqDoneC(q1, 'p1', r => r.result);
            await reqDoneC(q2, 'p2', r => r.result);
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            await reqDoneC(db.transaction('s', 'readwrite').objectStore('s').put({ id: 3, name: 'a', tags: [] }), 'pDup', r => '?');
            var idx = db.transaction('s', 'readonly').objectStore('s').index('byName');
            await reqDoneC(idx.get('b'), 'ixGet', r => r.result.id);
            await reqDoneC(idx.get('zzz'), 'ixMiss', r => String(r.result));
            var idx2 = db.transaction('s', 'readonly').objectStore('s').index('byTag');
            await reqDoneC(idx2.getAll('y'), 'meGetAll', r => r.result.map(v => v.id).join(','));
            await reqDoneC(idx2.count('y'), 'meCount', r => r.result);
            await new Promise((resolve) => {
              var seen = [];
              var rq = db.transaction('s', 'readonly').objectStore('s').openCursor();
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logC.push('cursor:ok:' + seen.join(',')); resolve(0); return; }
                seen.push(c.key + '=' + c.value.name);
                c.continue();
              };
              rq.onerror = function(e){ __logC.push('cursor:err:' + e.target.error.name); resolve(0); };
            });
            var txw = db.transaction('s', 'readwrite');
            await new Promise((resolve) => {
              var rq = txw.objectStore('s').openCursor(IDBKeyRange.only(1));
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logC.push('cu:ok:done'); resolve(0); return; }
                var upd = c.update({ id: 1, name: 'a2', tags: ['x'] });
                upd.onsuccess = function(){ c.continue(); };
                upd.onerror = function(e){ __logC.push('cu:err:' + e.target.error.name); resolve(0); };
              };
              rq.onerror = function(e){ __logC.push('cu:err:' + e.target.error.name); resolve(0); };
            });
            await reqDoneC(db.transaction('s', 'readonly').objectStore('s').get(1), 'afterUpd', r => r.result.name);
            __logC.push('done');
          } catch (ex) { __logC.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runC();
        """);
    Check(await Wait283("window.__logC.indexOf('done') >= 0 ? window.__logC.join('|') : 'pending'", 200) == "p1:ok:1|p2:ok:2|pDup:err:ConstraintError|ixGet:ok:2|ixMiss:ok:undefined|meGetAll:ok:1,2|meCount:ok:2|cursor:ok:1=a,2=b|cu:ok:done|afterUpd:ok:a2|done",
        "306: indexes and cursors: unique-enforcement, index get/miss, multiEntry getAll/count, store cursor walk, cursor update");
    view283.Evaluate("""
        window.__logD = [];
        function reqDoneD(rq, tag, fmt) {
          return new Promise((resolve) => {
            rq.onsuccess = function(){ var v; try { v = fmt(rq); } catch (e) { v = 'FMTTHREW:' + e.name; } __logD.push(tag + ':ok:' + v); resolve(0); };
            rq.onerror = function(e){ __logD.push(tag + ':err:' + (e.target.error ? e.target.error.name : '?')); resolve(0); };
          });
        }
        window.__runD = async function(){
          try {
            var openRq = indexedDB.open('dbD', 1);
            openRq.onupgradeneeded = function(){ openRq.result.createObjectStore('s'); };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            var tx = db.transaction('s', 'readwrite');
            var so = tx.objectStore('s');
            var all = [so.put({ v: 'n1' }, 1), so.put({ v: 'n2' }, 2), so.put({ v: 'n3' }, 3), so.put({ v: 's' }, 'a'), so.put({ v: 'arr' }, [1, 2]), so.put({ v: 'date' }, new Date(1000))];
            for (var i = 0; i < all.length; i++) await reqDoneD(all[i], 'w' + i, r => (r.result instanceof Date) ? 'isdate' : String(r.result));
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            function ro() { return db.transaction('s', 'readonly').objectStore('s'); }
            await reqDoneD(ro().getAll(IDBKeyRange.bound(1, 2)), 'bound', r => r.result.length);
            await reqDoneD(ro().getAll(IDBKeyRange.bound(1, 2, true, true)), 'boundOpen', r => r.result.length);
            await reqDoneD(ro().getAll(IDBKeyRange.lowerBound(2)), 'lower', r => r.result.length);
            await reqDoneD(ro().getAll(IDBKeyRange.upperBound(2, true)), 'upperOpen', r => r.result.length);
            await reqDoneD(ro().getAll(IDBKeyRange.only('a')), 'only', r => r.result.length + ':' + r.result[0].v);
            await reqDoneD(ro().getAll(), 'all', r => r.result.length);
            await reqDoneD(ro().count(IDBKeyRange.bound(1, 3)), 'countR', r => r.result);
            __logD.push('cmp1:' + indexedDB.cmp(1, 2));
            __logD.push('cmp2:' + indexedDB.cmp(2, 1));
            __logD.push('cmp3:' + indexedDB.cmp(1, 1));
            __logD.push('cmp4:' + indexedDB.cmp('a', 1));
            __logD.push('cmp5:' + indexedDB.cmp(new Date(0), 1));
            __logD.push('cmp6:' + indexedDB.cmp([1], [1, 2]));
            try { indexedDB.cmp(1, {}); __logD.push('cmpBad:no'); } catch (e) { __logD.push('cmpBad:' + e.name); }
            try { IDBKeyRange.only(undefined); __logD.push('rangeBad:no'); } catch (e) { __logD.push('rangeBad:' + e.name); }
            try { IDBKeyRange.bound(2, 1); __logD.push('rangeInv:no'); } catch (e) { __logD.push('rangeInv:' + e.name); }
            try { db.transaction('s', 'readwrite').objectStore('s').put({ v: 1 }, NaN); __logD.push('nanKey:no'); } catch (e) { __logD.push('nanKey:' + e.name); }
            try { db.transaction('s', 'readwrite').objectStore('s').put({ v: 1 }, [1, , 3]); __logD.push('holeKey:no'); } catch (e) { __logD.push('holeKey:' + e.name); }
            try { db.transaction('s', 'readonly').objectStore('s').put({ v: 1 }, 99); __logD.push('roWrite:no'); } catch (e) { __logD.push('roWrite:' + e.name); }
            try { db.transaction('nope', 'readonly'); __logD.push('noStore:no'); } catch (e) { __logD.push('noStore:' + e.name); }
            __logD.push('done');
          } catch (ex) { __logD.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runD();
        """);
    Check(await Wait283("window.__logD.indexOf('done') >= 0 ? window.__logD.join('|') : 'pending'", 200) == "w0:ok:1|w1:ok:2|w2:ok:3|w3:ok:a|w4:ok:1,2|w5:ok:isdate|bound:ok:2|boundOpen:ok:0|lower:ok:5|upperOpen:ok:1|only:ok:1:s|all:ok:6|countR:ok:3|cmp1:-1|cmp2:1|cmp3:0|cmp4:1|cmp5:1|cmp6:-1|cmpBad:DataError|rangeBad:DataError|rangeInv:DataError|nanKey:DataError|holeKey:DataError|roWrite:ReadOnlyError|noStore:NotFoundError|done",
        "306: key ranges and comparison: bound/open/lower/upper/only/getAll/count, cross-type cmp order, invalid key/range/readonly/missing-store errors");
    view283.Evaluate("""
        window.__logE = [];
        window.__runE = async function(){
          try {
            var o1 = indexedDB.open('dbE', 1);
            o1.onupgradeneeded = function(){ o1.result.createObjectStore('s'); };
            await new Promise((res, rej) => { o1.onsuccess = function(){ res(0); }; o1.onerror = function(e){ rej(e); }; });
            var db1 = o1.result;
            __logE.push('v1:' + db1.version);
            var events = [];
            db1.onversionchange = function(e){ events.push('vc:' + e.oldVersion + '->' + e.newVersion); db1.close(); };
            var o2 = indexedDB.open('dbE', 2);
            o2.onupgradeneeded = function(e){ events.push('up:' + e.oldVersion + '->' + e.newVersion); };
            o2.onblocked = function(){ events.push('blocked'); };
            await new Promise((res, rej) => { o2.onsuccess = function(){ res(0); }; o2.onerror = function(e){ rej(e); }; });
            __logE.push('ev:' + events.join(','));
            __logE.push('v2:' + o2.result.version);
            o2.result.close();
            var dbs = await indexedDB.databases();
            __logE.push('dbs:' + dbs.filter(d => d.name === 'dbE').map(d => d.name + '@' + d.version).join(','));
            var db2o = indexedDB.open('dbE', 2);
            await new Promise((res, rej) => { db2o.onsuccess = function(){ res(0); }; db2o.onerror = function(e){ rej(e); }; });
            var db2 = db2o.result;
            var txa = db2.transaction('s', 'readwrite');
            var pa = txa.objectStore('s').put({ v: 'tmp' }, 'k1');
            await new Promise((resolve) => { pa.onsuccess = function(){ resolve(0); }; pa.onerror = function(){ resolve(0); }; });
            txa.abort();
            await new Promise((resolve) => { txa.oncomplete = function(){ resolve(0); }; txa.onabort = function(){ resolve(0); }; });
            var got = await new Promise((resolve) => {
              var rq = db2.transaction('s', 'readonly').objectStore('s').get('k1');
              rq.onsuccess = function(){ resolve(String(rq.result)); };
              rq.onerror = function(){ resolve('err'); };
            });
            __logE.push('aborted:' + got);
            var txc = db2.transaction('s', 'readwrite');
            txc.objectStore('s').put({ v: 'cc' }, 'k2');
            txc.commit();
            await new Promise((resolve) => { txc.oncomplete = function(){ resolve(0); }; txc.onabort = function(){ resolve(0); }; });
            var got2 = await new Promise((resolve) => {
              var rq = db2.transaction('s', 'readonly').objectStore('s').get('k2');
              rq.onsuccess = function(){ resolve(rq.result.v); };
              rq.onerror = function(){ resolve('err'); };
            });
            __logE.push('committed:' + got2);
            db2.close();
            await new Promise((resolve) => {
              var rq = indexedDB.deleteDatabase('dbE');
              rq.onsuccess = function(){ resolve(0); };
              rq.onerror = function(){ resolve(0); };
            });
            var dbs2 = await indexedDB.databases();
            __logE.push('afterDel:' + dbs2.filter(d => d.name === 'dbE').length);
            __logE.push('done');
          } catch (ex) { __logE.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runE();
        """);
    Check(await Wait283("window.__logE.indexOf('done') >= 0 ? window.__logE.join('|') : 'pending'", 200) == "v1:1|ev:vc:1->2,up:1->2|v2:2|dbs:dbE@2|aborted:undefined|committed:cc|afterDel:0|done",
        "306: lifecycle: versionchange-then-upgrade with sync close (no blocked), databases(), abort rolls back, explicit commit, deleteDatabase");
    view283.Evaluate("""
        window.__logF = [];
        function reqDoneF(rq, tag, fmt) {
          return new Promise((resolve) => {
            rq.onsuccess = function(){ var v; try { v = fmt(rq); } catch (e) { v = 'FMTTHREW:' + e.name; } __logF.push(tag + ':ok:' + v); resolve(0); };
            rq.onerror = function(e){ __logF.push(tag + ':err:' + (e.target.error ? e.target.error.name : '?')); resolve(0); };
          });
        }
        window.__runF = async function(){
          try {
            var openRq = indexedDB.open('dbF', 1);
            openRq.onupgradeneeded = function(){ openRq.result.createObjectStore('s'); };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            var tx = db.transaction('s', 'readwrite');
            var so = tx.objectStore('s');
            var vals = [
              ['d', new Date(123456789)],
              ['n0', -0],
              ['inf', Infinity],
              ['ninf', -Infinity],
              ['u', undefined],
              ['nul', null],
              ['nest', { a: [1, { b: 'x' }], c: { d: true } }],
              ['buf', new Uint8Array([1, 2, 250]).buffer],
              ['view', new Uint16Array([1000, 2000])],
              ['dv', new DataView(new Uint8Array([9, 8]).buffer)],
              ['bi', 10n],
              ['re', /ab+c/gi],
              ['blob', new Blob(['hello'], { type: 'text/plain' })],
            ];
            for (var i = 0; i < vals.length; i++) await reqDoneF(so.put(vals[i][1], vals[i][0]), 'w_' + vals[i][0], r => 'stored');
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            function ro() { return db.transaction('s', 'readonly').objectStore('s'); }
            await reqDoneF(ro().get('d'), 'r_d', r => (r.result instanceof Date) + ':' + r.result.getTime());
            await reqDoneF(ro().get('n0'), 'r_n0', r => (1 / r.result < 0) + ':' + (r.result === 0));
            await reqDoneF(ro().get('inf'), 'r_inf', r => r.result === Infinity);
            await reqDoneF(ro().get('ninf'), 'r_ninf', r => r.result === -Infinity);
            await reqDoneF(ro().get('u'), 'r_u', r => String(r.result));
            await reqDoneF(ro().get('nul'), 'r_nul', r => String(r.result));
            await reqDoneF(ro().get('nest'), 'r_nest', r => JSON.stringify(r.result));
            await reqDoneF(ro().get('buf'), 'r_buf', r => Array.from(new Uint8Array(r.result)).join(','));
            await reqDoneF(ro().get('view'), 'r_view', r => (r.result instanceof Uint16Array) + ':' + Array.from(r.result).join(','));
            await reqDoneF(ro().get('dv'), 'r_dv', r => (r.result instanceof DataView) + ':' + r.result.getUint8(0) + ',' + r.result.getUint8(1));
            await reqDoneF(ro().get('bi'), 'r_bi', r => (typeof r.result) + ':' + r.result);
            await reqDoneF(ro().get('re'), 'r_re', r => (r.result instanceof RegExp) + ':' + r.result.source + ':' + r.result.flags);
            await reqDoneF(ro().get('blob'), 'r_blob', r => 'blob:' + (r.result instanceof Blob) + ':' + r.result.size + ':' + r.result.type);
            try { db.transaction('s', 'readwrite').objectStore('s').put(function(){}, 'fn'); __logF.push('fn:no'); } catch (e) { __logF.push('fn:' + e.name); }
            try { db.transaction('s', 'readwrite').objectStore('s').put(Symbol('s'), 'sym'); __logF.push('sym:no'); } catch (e) { __logF.push('sym:' + e.name); }
            await reqDoneF(ro().getAllRecords(IDBKeyRange.bound('d', 'd')), 'recs', r => (r.result.length) + ':' + (r.result[0] instanceof IDBRecord) + ':' + r.result[0].key + ':' + (r.result[0].value instanceof Date));
            await new Promise((resolve) => {
              var seen = [];
              var rq = ro().openKeyCursor();
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logF.push('kc:ok:' + seen.join(',')); resolve(0); return; }
                seen.push(c.key + ':' + c.primaryKey);
                c.continue();
              };
              rq.onerror = function(e){ __logF.push('kc:err:' + e.target.error.name); resolve(0); };
            });
            __logF.push('done');
          } catch (ex) { __logF.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runF();
        """);
    Check(await Wait283("window.__logF.indexOf('done') >= 0 ? window.__logF.join('|') : 'pending'", 240) == "w_d:ok:stored|w_n0:ok:stored|w_inf:ok:stored|w_ninf:ok:stored|w_u:ok:stored|w_nul:ok:stored|w_nest:ok:stored|w_buf:ok:stored|w_view:ok:stored|w_dv:ok:stored|w_bi:ok:stored|w_re:ok:stored|w_blob:ok:stored|r_d:ok:true:123456789|r_n0:ok:true:true|r_inf:ok:true|r_ninf:ok:true|r_u:ok:undefined|r_nul:ok:null|r_nest:ok:{\"a\":[1,{\"b\":\"x\"}],\"c\":{\"d\":true}}|r_buf:ok:1,2,250|r_view:ok:true:1000,2000|r_dv:ok:true:9,8|r_bi:ok:bigint:10|r_re:ok:true:ab+c:gi|r_blob:ok:blob:true:5:text/plain|fn:DataCloneError|sym:DataCloneError|recs:ok:1:true:d:true|kc:ok:bi:bi,blob:blob,buf:buf,d:d,dv:dv,inf:inf,n0:n0,nest:nest,ninf:ninf,nul:nul,re:re,u:u,view:view|done",
        "306: structured clone: Date/-0/Infinity/undefined/null/nested/buffers/views/BigInt/RegExp/Blob round-trip, function+symbol DataCloneError, IDBRecord shape, key cursor order");
    view283.Evaluate("""
        window.__logG = [];
        window.__runG = async function(){
          try {
            var openRq = indexedDB.open('dbG', 1);
            openRq.onupgradeneeded = function(){ openRq.result.createObjectStore('s'); };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            var tx = db.transaction('s', 'readwrite');
            var so = tx.objectStore('s');
            var ws = [so.put({v:1}, 1), so.put({v:2}, 2), so.put({v:3}, 3), so.put({v:4}, 4)];
            for (var i = 0; i < ws.length; i++) await new Promise((res) => { ws[i].onsuccess = function(){ res(0); }; ws[i].onerror = function(){ res(0); }; });
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            function ro() { return db.transaction('s', 'readonly').objectStore('s'); }
            async function walk(tag, store, range, dir) {
              await new Promise((resolve) => {
                var seen = [];
                var rq = store.openCursor(range, dir);
                rq.onsuccess = function(){
                  var c = rq.result;
                  if (!c) { __logG.push(tag + ':ok:' + seen.join(',')); resolve(0); return; }
                  seen.push(c.key);
                  c.continue();
                };
                rq.onerror = function(e){ __logG.push(tag + ':err:' + e.target.error.name); resolve(0); };
              });
            }
            await walk('fwd', ro(), undefined, 'next');
            await walk('rev', ro(), undefined, 'prev');
            await new Promise((resolve) => {
              var rq = ro().openCursor();
              var first = true;
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logG.push('adv:ok:exhausted'); resolve(0); return; }
                if (first) { first = false; c.advance(2); return; }
                __logG.push('adv:ok:' + c.key);
                resolve(0);
              };
              rq.onerror = function(e){ __logG.push('adv:err:' + e.target.error.name); resolve(0); };
            });
            await new Promise((resolve) => {
              var rq = ro().openCursor();
              var first = true;
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logG.push('ck:ok:exhausted'); resolve(0); return; }
                if (first) { first = false; c.continue(3); return; }
                __logG.push('ck:ok:' + c.key);
                resolve(0);
              };
              rq.onerror = function(e){ __logG.push('ck:err:' + e.target.error.name); resolve(0); };
            });
            var txd = db.transaction('s', 'readwrite');
            await new Promise((resolve) => {
              var rq = txd.objectStore('s').openCursor(IDBKeyRange.only(2));
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logG.push('cdel:ok:done'); resolve(0); return; }
                var dr = c.delete();
                dr.onsuccess = function(){ c.continue(); };
                dr.onerror = function(e){ __logG.push('cdel:err:' + e.target.error.name); resolve(0); };
              };
              rq.onerror = function(e){ __logG.push('cdel:err:' + e.target.error.name); resolve(0); };
            });
            await new Promise((resolve) => {
              var rq = ro().get(2);
              rq.onsuccess = function(){ __logG.push('gone:ok:' + String(rq.result)); resolve(0); };
              rq.onerror = function(e){ __logG.push('gone:err:' + e.target.error.name); resolve(0); };
            });
            var evts = [];
            db.onversionchange = function(e){ evts.push('vc'); };
            var delRq = indexedDB.deleteDatabase('dbG');
            delRq.onblocked = function(){ evts.push('blocked'); db.close(); };
            await new Promise((resolve) => { delRq.onsuccess = function(){ resolve(0); }; delRq.onerror = function(){ resolve(0); }; });
            __logG.push('del:ok:' + evts.join(','));
            var o2 = indexedDB.open('dbG2', 1);
            o2.onupgradeneeded = function(){ o2.result.createObjectStore('s'); };
            await new Promise((res, rej) => { o2.onsuccess = function(){ res(0); }; o2.onerror = function(e){ rej(e); }; });
            var db2 = o2.result;
            var txf = db2.transaction('s', 'readwrite');
            txf.objectStore('s').put({v:1}, 'a');
            await new Promise((resolve) => { txf.oncomplete = function(){ resolve(0); }; txf.onabort = function(){ resolve(0); }; });
            try { txf.objectStore('s').put({v:2}, 'b'); __logG.push('stale:no'); } catch (e) { __logG.push('stale:' + e.name); }
            try { txf.abort(); __logG.push('abortDone:no'); } catch (e) { __logG.push('abortDone:' + e.name); }
            try { txf.commit(); __logG.push('commitDone:no'); } catch (e) { __logG.push('commitDone:' + e.name); }
            try { db2.transaction('s', 'bogus'); __logG.push('mode:no'); } catch (e) { __logG.push('mode:' + e.name); }
            try { db2.createObjectStore('late'); __logG.push('late:no'); } catch (e) { __logG.push('late:' + e.name); }
            __logG.push('done');
          } catch (ex) { __logG.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runG();
        """);
    Check(await Wait283("window.__logG.indexOf('done') >= 0 ? window.__logG.join('|') : 'pending'", 240) == "fwd:ok:1,2,3,4|rev:ok:4,3,2,1|adv:ok:3|ck:ok:3|cdel:ok:done|gone:ok:undefined|del:ok:vc,blocked|stale:InvalidStateError|abortDone:InvalidStateError|commitDone:TransactionInactiveError|mode:TypeError|late:InvalidStateError|done",
        "306: cursor movement and errors: forward/reverse walk, advance, continue(key), cursor delete, delete-blocked with open connection, finished-tx/abort/commit/mode/schema errors");
    view283.Evaluate("""
        window.__logH = [];
        function reqDoneH(rq, tag, fmt) {
          return new Promise((resolve) => {
            rq.onsuccess = function(){ var v; try { v = fmt(rq); } catch (e) { v = 'FMTTHREW:' + e.name; } __logH.push(tag + ':ok:' + v); resolve(0); };
            rq.onerror = function(e){ __logH.push(tag + ':err:' + (e.target.error ? e.target.error.name : '?')); resolve(0); };
          });
        }
        window.__runH = async function(){
          try {
            var openRq = indexedDB.open('dbH', 1);
            openRq.onupgradeneeded = function(){
              var db = openRq.result;
              var s = db.createObjectStore('s', { keyPath: 'id' });
              __logH.push('stores:' + Array.from(db.objectStoreNames).join(','));
              var ix = s.createIndex('byName', 'name');
              __logH.push('indexes:' + Array.from(s.indexNames).join(','));
              __logH.push('kp:' + s.keyPath + ':' + s.autoIncrement);
              __logH.push('ixkp:' + ix.keyPath + ':' + ix.unique + ':' + ix.multiEntry);
              try { s.createIndex('byName', 'other'); __logH.push('dupIx:no'); } catch (e) { __logH.push('dupIx:' + e.name); }
              try { s.createIndex('bad', 'a..b'); __logH.push('badKp:no'); } catch (e) { __logH.push('badKp:' + e.name); }
              try { s.deleteIndex('missing'); __logH.push('delMiss:no'); } catch (e) { __logH.push('delMiss:' + e.name); }
              s.deleteIndex('byName');
              __logH.push('afterDel:' + Array.from(s.indexNames).join(','));
              s.createIndex('byVal', 'v');
              try { db.createObjectStore('s'); __logH.push('dupStore:no'); } catch (e) { __logH.push('dupStore:' + e.name); }
              try { db.deleteObjectStore('missing'); __logH.push('delStoreMiss:no'); } catch (e) { __logH.push('delStoreMiss:' + e.name); }
            };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            __logH.push('finalStores:' + Array.from(db.objectStoreNames).join(','));
            var tx = db.transaction('s', 'readwrite');
            var so = tx.objectStore('s');
            var ws = [so.put({ id: 1, v: 'a' }), so.put({ id: 2, v: 'b' }), so.put({ id: 3, v: 'c' })];
            for (var i = 0; i < ws.length; i++) await new Promise((res) => { ws[i].onsuccess = function(){ res(0); }; ws[i].onerror = function(){ res(0); }; });
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            function ro() { return db.transaction('s', 'readonly').objectStore('s'); }
            await reqDoneH(ro().index('byVal').getAll(), 'ixAll', r => r.result.map(x => x.id).join(','));
            await reqDoneH(ro().getAll(null, 2), 'limit', r => r.result.length);
            await reqDoneH(ro().index('byVal').getAllRecords(), 'ixRecs', r => r.result.map(x => x.primaryKey + '=' + x.value.v).join(','));
            await reqDoneH(ro().index('byVal').getAllKeys(), 'ixKeys', r => r.result.join(','));
            await new Promise((resolve) => {
              var seen = [];
              var rq = ro().index('byVal').openCursor(null, 'prev');
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logH.push('ixcur:ok:' + seen.join(',')); resolve(0); return; }
                seen.push(c.primaryKey + ':' + c.key);
                c.continue();
              };
              rq.onerror = function(e){ __logH.push('ixcur:err:' + e.target.error.name); resolve(0); };
            });
            try { ro().openCursor(null, 'sideways'); __logH.push('dir:no'); } catch (e) { __logH.push('dir:' + e.name); }
            __logH.push('done');
          } catch (ex) { __logH.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runH();
        """);
    Check(await Wait283("window.__logH.indexOf('done') >= 0 ? window.__logH.join('|') : 'pending'", 240) == "stores:s|indexes:byName|kp:id:false|ixkp:name:false:false|dupIx:ConstraintError|badKp:SyntaxError|delMiss:NotFoundError|afterDel:|dupStore:ConstraintError|delStoreMiss:NotFoundError|finalStores:s|ixAll:ok:1,2,3|limit:ok:2|ixRecs:ok:1=a,2=b,3=c|ixKeys:ok:1,2,3|ixcur:ok:3:c,2:b,1:a|dir:TypeError|done",
        "306: schema surface: store/index names, keyPath flags, dup/bad-keypath/missing schema errors, index delete/recreate, index reads incl. records and reverse index cursor, getAll limit, bad direction");
    view283.Evaluate("""
        window.__logI = [];
        window.__runI = async function(){
          try {
            __logI.push('inc1:' + IDBKeyRange.only(1).includes(1));
            __logI.push('inc2:' + IDBKeyRange.only(1).includes(2));
            __logI.push('inc3:' + IDBKeyRange.bound(1, 3, true, false).includes(1));
            __logI.push('inc4:' + IDBKeyRange.bound(1, 3, true, false).includes(3));
            try { IDBKeyRange.only(1).includes({}); __logI.push('incBad:no'); } catch (e) { __logI.push('incBad:' + e.name); }
            var o1 = indexedDB.open('dbV', 2);
            o1.onupgradeneeded = function(){};
            await new Promise((res, rej) => { o1.onsuccess = function(){ res(0); }; o1.onerror = function(e){ rej(e); }; });
            __logI.push('v:' + o1.result.version);
            o1.result.close();
            var oLow = indexedDB.open('dbV', 1);
            await new Promise((resolve) => {
              oLow.onsuccess = function(){ __logI.push('low:no'); resolve(0); };
              oLow.onerror = function(e){ __logI.push('low:' + e.target.error.name); resolve(0); };
            });
            try { indexedDB.open('dbV', 0); __logI.push('zero:no'); } catch (e) { __logI.push('zero:' + e.name); }
            var o2 = indexedDB.open('dbJ', 1);
            o2.onupgradeneeded = function(){
              var s = o2.result.createObjectStore('s', { keyPath: 'id' });
              s.createIndex('byV', 'v');
            };
            await new Promise((res, rej) => { o2.onsuccess = function(){ res(0); }; o2.onerror = function(e){ rej(e); }; });
            var db2 = o2.result;
            var tx = db2.transaction('s', 'readwrite');
            var ws = [tx.objectStore('s').put({ id: 1, v: 'a' }), tx.objectStore('s').put({ id: 2, v: 'a' }), tx.objectStore('s').put({ id: 3, v: 'b' })];
            for (var i = 0; i < ws.length; i++) await new Promise((res) => { ws[i].onsuccess = function(){ res(0); }; ws[i].onerror = function(){ res(0); }; });
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            await new Promise((resolve) => {
              var seen = [];
              var rq = db2.transaction('s', 'readonly').objectStore('s').index('byV').openCursor();
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logI.push('cpk:ok:' + seen.join(',')); resolve(0); return; }
                seen.push(c.primaryKey);
                if (seen.length === 1) { c.continuePrimaryKey('a', 2); return; }
                c.continue();
              };
              rq.onerror = function(e){ __logI.push('cpk:err:' + e.target.error.name); resolve(0); };
            });
            __logI.push('done');
          } catch (ex) { __logI.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runI();
        """);
    Check(await Wait283("window.__logI.indexOf('done') >= 0 ? window.__logI.join('|') : 'pending'", 240) == "inc1:true|inc2:false|inc3:false|inc4:true|incBad:DataError|v:2|low:VersionError|zero:TypeError|cpk:ok:1,2,3|done",
        "306: key range includes, lower-version VersionError, version-0 sync TypeError, continuePrimaryKey over duplicate index keys");
    view283.Evaluate("""
        window.__logJ = [];
        function reqDoneJ(rq, tag, fmt) {
          return new Promise((resolve) => {
            rq.onsuccess = function(){ var v; try { v = fmt(rq); } catch (e) { v = 'FMTTHREW:' + e.name; } __logJ.push(tag + ':ok:' + v); resolve(0); };
            rq.onerror = function(e){ __logJ.push(tag + ':err:' + (e.target.error ? e.target.error.name : '?')); resolve(0); };
          });
        }
        window.__runJ = async function(){
          try {
            var openRq = indexedDB.open('dbJ2', 1);
            openRq.onupgradeneeded = function(){
              var s = openRq.result.createObjectStore('s', { keyPath: 'id' });
              s.createIndex('byVal', 'v');
              s.createIndex('byTag', 'tags', { multiEntry: true });
            };
            await new Promise((res, rej) => { openRq.onsuccess = function(){ res(0); }; openRq.onerror = function(e){ rej(e); }; });
            var db = openRq.result;
            var tx = db.transaction('s', 'readwrite');
            var so = tx.objectStore('s');
            var ws = [so.put({ id: 1, v: 'b', tags: ['x', 'y'] }), so.put({ id: 2, v: 'a', tags: 'solo' }), so.put({ id: 3, v: 'b', tags: [1, [2], 3] }), so.put({ id: 4, v: 'c', tags: {} }), so.put({ id: 5, v: 'd' })];
            for (var i = 0; i < ws.length; i++) await new Promise((res) => { ws[i].onsuccess = function(){ res(0); }; ws[i].onerror = function(e){ res(0); }; });
            await new Promise((resolve) => { tx.oncomplete = function(){ resolve(0); }; tx.onabort = function(){ resolve(0); }; });
            var ro = function(){ return db.transaction('s', 'readonly').objectStore('s'); };
            await reqDoneJ(ro().index('byVal').getAllKeys(), 'ixKeys', r => r.result.join(','));
            await reqDoneJ(ro().index('byVal').getKey('b'), 'ixGetKey', r => r.result);
            await reqDoneJ(ro().index('byVal').get('b'), 'ixGet', r => r.result.id);
            await reqDoneJ(ro().index('byTag').getAllKeys(), 'meKeys', r => r.result.join(','));
            var symRec = { id: 6, v: 'e' }; symRec[Symbol('s')] = 2;
            await reqDoneJ(db.transaction('s', 'readwrite').objectStore('s').put(symRec), 'symPut', r => r.result);
            await reqDoneJ(ro().get(6), 'symGet', r => Object.keys(r.result).join(','));
            await new Promise((resolve) => {
              var seen = [];
              var tx2 = db.transaction('s', 'readwrite');
              var rq = tx2.objectStore('s').openCursor();
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logJ.push('mut:ok:' + seen.join(',')); resolve(0); return; }
                seen.push(c.key);
                if (c.key === 1) { try { tx2.objectStore('s').put({ id: 7, v: 'z' }); } catch (_) {} }
                c.continue();
              };
              rq.onerror = function(e){ __logJ.push('mut:err:' + e.target.error.name); resolve(0); };
            });
            await new Promise((resolve) => {
              var rq = ro().openKeyCursor();
              rq.onsuccess = function(){
                var c = rq.result;
                if (!c) { __logJ.push('kc:ok:done'); resolve(0); return; }
                __logJ.push('kc:val:' + String(c.value));
                resolve(0);
              };
              rq.onerror = function(e){ __logJ.push('kc:err:' + e.target.error.name); resolve(0); };
            });
            __logJ.push('done');
          } catch (ex) { __logJ.push('threw:' + ex.name + ':' + ex.message); }
        };
        window.__runJ();
        """);
    Check(await Wait283("window.__logJ.indexOf('done') >= 0 ? window.__logJ.join('|') : 'pending'", 240) == "ixKeys:ok:2,1,3,4,5|ixGetKey:ok:1|ixGet:ok:1|meKeys:ok:3,3,2,1,1,3|symPut:ok:6|symGet:ok:id,v|mut:ok:1,2,3,4,5,6,7|kc:val:undefined|done",
        "306: Chrome-158 deltas: index getAllKeys/getKey yield primary keys, multiEntry scalar/nested/invalid leniency, symbol-keyed props dropped, concurrent-add cursor visit, key-cursor value undefined");
    Console.WriteLine("Browser IndexedDB smoke checks passed");
}
else Console.WriteLine("skip: lexbor/JSC unavailable - IndexedDB script checks not run");


// A fetch event's Request must remain usable as input to worker fetch.
// Exercise the subresource and first-navigation paths independently of
// the worker's registration page after navigation has disposed it.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var directServer = new MiniHttpServer(path => path switch
    {
        "/direct-sw.js" => (200, "Content-Type: application/javascript", "onfetch = function(e) { if (e.request.url.indexOf('/direct/resource') >= 0 && (e.request.mode !== 'same-origin' || e.request.headers.get('x-probe') !== 'preserved')) e.respondWith(new Response('bad-request')); else if (e.request.url.indexOf('/direct/') >= 0) e.respondWith(fetch(e.request)); };"),
        "/direct/resource" => (200, "Content-Type: text/plain", "direct-resource"),
        "/direct/navigation" => (200, "Content-Type: text/html", "<title>direct-navigation</title>"),
        _ => (200, "Content-Type: text/html", "<title>registration</title>"),
    });
    var directFetcher = new PageFetcher();
    using var directView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), directFetcher), directFetcher, networkGrant);
    var directBase = $"http://127.0.0.1:{directServer.Port}";
    await directView.NavigateAsync(new Uri(directBase + "/direct/start"));
    directView.Evaluate("window.__direct = 'pending'; navigator.serviceWorker.register('/direct-sw.js', {scope:'/direct/'}).then(function() { return fetch('/direct/resource', {headers: {'X-Probe': 'preserved'}}); }).then(function(r) { return r.text(); }).then(function(t) { window.__direct = t; }, function(e) { window.__direct = 'error:' + e.name; });");
    for (var i = 0; i < 480 && (directView.Evaluate("window.__direct") as string) == "pending"; i++)
    {
        directView.PumpScriptTasks();
        await Task.Delay(25);
    }
    Check((directView.Evaluate("window.__direct") as string) == "direct-resource" && directServer.Requests.Any(r => r.Path == "/direct/resource" && r.Headers.TryGetValue("X-Probe", out var value) && value == "preserved"),
        "300: fetch(event.request) preserves the subresource URL, mode and header");
    await directView.NavigateAsync(new Uri(directBase + "/direct/navigation"));
    Check((directView.Evaluate("document.title") as string) == "direct-navigation" && directServer.Requests.Any(r => r.Path == "/direct/navigation"),
        "300: fetch(event.request) forwards a navigation to its original URL");
}
    }
}

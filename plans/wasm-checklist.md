# WebAssembly spec sweep: checklist + census (Phase 1)

Status: PROPOSAL. No product code. Phase 1 analysis only.
Worktree: C:\dev\nct-wasm, branch candidate/wasm.
Source of record: the living spec texts (fetched 2026-12-10, both
dated "Editor's Draft, 8 December 2026"):

- JS: https://webassembly.github.io/spec/js-api/ (JS API)
- WEB: https://webassembly.github.io/spec/web-api/ (Web API)
- CORE: https://webassembly.github.io/spec/core/ (Core, embedding
  appendix only; the validation/execution machinery lives inside
  JavaScriptCore and is not re-enumerated here)

Dated TR snapshots (wasm-core-2, wasm-js-api-2, wasm-web-api-2)
are not the source of record. Both living texts fetched cleanly,
so no fallback copy was used.

## Conformance position (up front, honest)

The official spec testsuite is TEXT-FORMAT cases: .wast files of
module texts and assertions, not browser-run JS/HTML. The Checks
harness has no .wast driver, so executed = 0 / skipped = all.
Running any of it would require a new harness artefact: a .wast
driver that parses the script format, instantiates its modules
through the same machinery the JS API uses, and checks its
assertions. That driver does not exist. The fraction plausibly
runnable today is none. Conformance evidence in this sweep is the
exercised probe below, not WPT and not hand-picked demos beyond
the minimal hand-assembled modules the probe needed.

## The probe (what the census rests on)

Determination: WORLD 1 with one load-bearing gap. The namespace
is present and the synchronous surface works; the async
compile/instantiate promises never settle under current pumping.

- Vehicle: Nct.Browser.Cli `jseval` (Debug build of this
  worktree) plus a scratch pump host at
  C:\dev\wasm-probe-scratch\probesettle. Both drive
  `new JavaScriptCoreEngine()`, i.e. the production realm path
  (`NCTJSCCreateRealmContext`); no product code was changed.
- typeof WebAssembly in a fresh NCT realm: "object".
  Own property names (17): CompileError, Exception, Global,
  Instance, JSTag, LinkError, Memory, Module, RuntimeError,
  SuspendError, Suspending, Table, Tag, compile, instantiate,
  promising, validate.
- Binary evidence: JavaScriptCore.dll carries the full
  JSWebAssembly* class family (Module, Instance, Memory,
  Table, Global, Tag, Exception, StreamingContext, ...).
- Sync surface verified with hand-assembled modules (empty
  module; add(i32,i32)->i32 with export and custom section;
  importer of env.f exercised with a JS function; unreachable
  trap module): Module/Instance construction, exports/imports/
  customSections statics, exported calls, JS import round-trip
  (run(21) = 42), frozen exports, Memory/Table/Global semantics
  incl. shared memory, Tag/Exception, error names and
  instanceof. Full verbatim outputs are in stop-report.md.
- Async gap: WebAssembly.compile/instantiate return genuine
  promises (instanceof Promise) that stayed pending through a
  15 s pump loop (RunTasks + RunMicrotaskCheckpoint + fresh
  Evaluate each 20 ms). Control: Promise.resolve(5).then(...)
  settled at t=4ms in the same loop. So microtask draining
  works and the gap is specific to wasm plan-completion
  delivery, not to compilation itself (the sync Module
  constructor compiles the same bytes fine). compileStreaming
  and instantiateStreaming are absent (typeof undefined).
- Full commands and verbatim outputs: see stop-report.md.

## Census

States: BUILT (exercised, behaves), PARTIAL (present but
misbehaves, or exercised only in part), ABSENT (missing, or
never exercised). Every non-ABSENT mark names its evidence;
every ABSENT mark names the probe or search it rests on.

### JS API section 5: the WebAssembly namespace

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J1 | Namespace object, JS API 5 | BUILT | probe1: typeof "object", toString "[object WebAssembly]", 17 own properties |
| J2 | validate(bytes[, options]), JS API 5 | BUILT | probe1: true on empty module, false on bad bytes; probe4: resizable-ArrayBuffer source accepted |
| J3 | compile(bytes[, options]), JS API 5 | PARTIAL | probe1/2: genuine Promise, but never settles (15 s pump; control settles 4 ms); see S2 |
| J4 | instantiate(bytes[, importObject[, options]]), JS API 5 | PARTIAL | same as J3 (probesettle: both overloads pending) |
| J5 | instantiate(moduleObject[, importObject]), JS API 5 | PARTIAL | same machinery as J4; sync Instance ctor (J18) is the working counterpart |
| J6 | JSTag attribute, JS API 5 | BUILT | probe1: typeof object; probe4: proto is Tag.prototype |
| J7 | WebAssemblyInstantiatedSource, JS API 5 (IDL) | ABSENT | unobservable: J4/J5 promises never settle, so no result shape was ever produced |
| J8 | WebAssemblyCompileOptions (builtins, importedStringConstants), JS API 5 (IDL) | ABSENT | never passed: async options path blocked behind J3/J4; no tree code names these keys (case-insensitive grep "webassembly": zero hits) |

### JS API 5.1: Modules

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J9 | Module constructor, JS API 5.1 | BUILT | probe3: sync construct ok; bad bytes throw CompileError with instanceof true |
| J10 | Module.exports, JS API 5.1 | BUILT | probe3: [{"name":"add","kind":"function"}]; fresh array per call (probe4) |
| J11 | Module.imports, JS API 5.1 | BUILT | probe3: [{"module":"env","name":"f","kind":"function"}] |
| J12 | Module.customSections, JS API 5.1 | BUILT | probe3: section bytes preserved (len 3); miss returns empty |
| J13 | ModuleExportDescriptor, JS API 5.1 (IDL) | BUILT | J10 output shape {name, kind} |
| J14 | ModuleImportDescriptor, JS API 5.1 (IDL) | BUILT | J11 output shape {module, name, kind} |
| J15 | ImportExportKind, JS API 5.1 (IDL) | PARTIAL | only "function" observed (J10/J11); table/memory/global/tag kinds never exercised |
| J16 | AddressType / AddressValue, JS API 5.1 (IDL) | ABSENT | AddressValue numbers accepted everywhere (see J17+), but the i32/i64 AddressType selector was never passed |
| J17 | AddressValue use (lengths, deltas), JS API 5.1/5.3/5.4 | BUILT | lengths, grow args and return values are plain numbers throughout probes 1-5 |

### JS API 5.2: Instances

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J18 | Instance constructor, JS API 5.2 | BUILT | probe3: sync construct; JS import round-trip run(21) = 42; missing import throws TypeError (spec-correct read-the-imports step) |
| J19 | exports attribute (frozen), JS API 5.2 | BUILT | probe3: Object.isFrozen true; same object across accesses (probe4) |

### JS API 5.3: Memories

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J20 | Memory constructor, JS API 5.3 | BUILT | probes 1-5: {initial}, {initial, maximum}, shared variants construct |
| J21 | buffer attribute, JS API 5.3 | BUILT | probe1/5: ArrayBuffer normally, SharedArrayBuffer iff shared:true; shared requires maximum (else TypeError) |
| J22 | grow(delta), JS API 5.3 | BUILT | probe1: returns old size 1, detaches old non-shared view (new Uint8Array on it throws TypeError), new length 131072; probe5: shared grow returns 1, new length correct |
| J23 | toFixedLengthBuffer(), JS API 5.3 | BUILT | probe4: function, returns 65536-byte buffer |
| J24 | toResizableBuffer(), JS API 5.3 | PARTIAL | probe4: present as function; never called, behavior unexercised |
| J25 | MemoryDescriptor, JS API 5.3 (IDL) | BUILT | initial/maximum/shared honored (probe5); address (i64) selector never passed, see J16 |

### JS API 5.4: Tables

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J26 | Table constructor, JS API 5.4 | BUILT | probe1: anyfunc initial 1; probe3: externref, funcref with maximum; 'extern' rejected with engine TypeError naming funcref/externref |
| J27 | length attribute, JS API 5.4 | BUILT | probe1/3: 1, then 2 after grow |
| J28 | get(index), JS API 5.4 | BUILT | probe1: null init; probe3: extern object identity round-trips |
| J29 | set(index, value), JS API 5.4 | BUILT | probe1/3: null and object stores succeed |
| J30 | grow(delta[, value]), JS API 5.4 | BUILT | probe1: returns old size 1; the optional fill value was never passed |
| J31 | TableDescriptor, JS API 5.4 (IDL) | BUILT | element/initial/maximum honored (probe1/3) |
| J32 | TableKind, JS API 5.4 (IDL) | BUILT | text values externref and anyfunc accepted; funcref accepted (engine message); 'extern' rejected |

### JS API 5.5: Globals

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J33 | Global constructor, JS API 5.5 | BUILT | probe1: i32 mutable 7; probe3: i64 with 5n, f64 immutable |
| J34 | value attribute, JS API 5.5 | BUILT | probe1: 7 then 42 after set; immutable set throws TypeError |
| J35 | valueOf(), JS API 5.5 | BUILT | probe4: returns the primitive 7 |
| J36 | GlobalDescriptor, JS API 5.5 (IDL) | BUILT | value/mutable honored (probe1/3) |
| J37 | ValueType, JS API 5.5 (IDL) | PARTIAL | i32/i64/f64 exercised; v128/externref/anyfunc never passed |

### JS API 5.6: Exported functions; object caches (4.2)

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J38 | Exported Function call behavior, JS API 5.6 | BUILT | probe3: add(2,3) = 5; probe4: instanceof Function true |
| J39 | JS object caches (identity), JS API 4.2 | BUILT | probe4: same function object and same exports object across accesses; Module.exports builds a fresh array per call |

### JS API 5.7-5.9: Tags, GC objects, Exceptions

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J40 | Tag constructor + TagType, JS API 5.7 | BUILT | probe2/3: new Tag({parameters:['i32']}) instanceof Tag |
| J41 | Struct/Array exotic objects, JS API 5.8 | ABSENT | no namespace surface by design; not exercised (no GC-module execution attempted) |
| J42 | Exception constructor, JS API 5.9 | BUILT | probe2: new Exception(tag, [7]) |
| J43 | is(tag) / getArg(tag, index), JS API 5.9 | BUILT | probe2: is true, getArg 7; is(JSTag) false |
| J44 | stack attribute, JS API 5.9 | BUILT | probe4: present, value undefined (the text's initial value) |
| J45 | JSTag / JS exceptions, JS API 5.9.1 | BUILT | probe2: JSTag instanceof Tag true |

### JS API 5.10: Error objects

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J46 | CompileError, JS API 5.10 | BUILT | probe1: name correct, instanceof Error; probe2/3: thrown for bad bytes with instanceof CompileError |
| J47 | LinkError, JS API 5.10 | PARTIAL | probe1: present as function with correct name; never observed as a thrown value (link failures surfaced as TypeError/CompileError in the probes) |
| J48 | RuntimeError, JS API 5.10 | BUILT | probe2: unreachable trap throws RuntimeError with instanceof true |

### JS API 6-8: Builtins, error mappings, limits

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| J49 | Builtin sets via compile options (incl. 6.1 js-string: cast, test, fromCharCodeArray, intoCharCodeArray, fromCharCode, fromCodePoint, charCodeAt, codePointAt, length, concat, substring, equals, compare), JS API 6 | ABSENT | options path blocked behind J3/J4; no tree code names builtins keys |
| J50 | Stack overflow mapping, JS API 7.1 | ABSENT | not exercised; no probe attempted deep-recursion/trap-exhaustion mapping |
| J51 | Out of memory mapping, JS API 7.2 | ABSENT | not exercised |
| J52 | Implementation-defined limits, JS API 8 | ABSENT | no limits statement exists in the tree; nothing to exercise per-row; the build phase must state them |

### Web API 2: Streaming compilation

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| W53 | compileStreaming(source[, options]), WEB API 2 | ABSENT | probe2: typeof WebAssembly.compileStreaming undefined; no Response/fetch wiring exists in tree |
| W54 | instantiateStreaming(source[, importObject[, options]]), WEB API 2 | ABSENT | probe2: typeof undefined; same as W53 |
| W55 | MIME refusal (non-application/wasm rejects TypeError), WEB API 2 | ABSENT | no streaming path exists to refuse in; the checked transport has no wasm MIME rule (zero "webassembly" hits tree-wide) |
| W56 | CORS-same-origin / ok-status refusal, WEB API 2 | ABSENT | same as W55 |

### Web API 3-6: Serialization, display, media type, security

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| W57 | Module structured serialization / postMessage, WEB API 3 | ABSENT | postMessage transfer explicitly unsupported (WorkerScope.cs:602-604, 831-834, DataCloneError); no Module serial wiring in tree |
| W58 | forStorage DataCloneError / agent-cluster check, WEB API 3 | ABSENT | same substrate gap as W57; workers substrate is Checks section 289 with structured clone PARTIAL (LED-119 remainder, see S3) |
| W59 | Developer-facing display conventions (non-normative), WEB API 4 | ABSENT | non-normative; the wasm-function:pc stack format was not exercised |
| W60 | application/wasm media type in transport, WEB API 5 | ABSENT | no wasm MIME rule in the checked transport; streaming refusal (W55) is the consumer |
| W61 | Memory / shared-memory postMessage transfer, HTML structured clone of SAB | ABSENT | transfer unsupported (same WorkerScope.cs evidence); SharedArrayBuffer constructor absent from realms (probe4 ReferenceError); cross-origin-isolation gating unbuilt |
| W62 | CSP gating (wasm-unsafe-eval), WEB API 6 pointer | ABSENT | CSP work unbuilt: case-insensitive "content-security|ContentSecurityPolicy|wasm-unsafe-eval" grep is empty tree-wide; sync compilation currently ungated |

### Core embedding (appendix, depth the build needs)

| ID | Row (spec cite) | State | Evidence |
|----|-----------------|-------|----------|
| C63 | module_decode / module_validate / module_instantiate reachable through the JS surface, CORE appendix embedding | BUILT | J9/J18/J48: decode+validate+instantiate succeed synchronously and traps surface as RuntimeError; the machinery lives inside JavaScriptCore |

Totals: 63 rows: 38 BUILT, 7 PARTIAL, 18 ABSENT.
PARTIAL = J3, J4, J5 (async trio), J15 (ImportExportKind
coverage: only "function" observed), J24 (toResizableBuffer
present, never called), J37 (ValueType coverage: only
i32/i64/f64 passed), J47 (LinkError present, never observed
thrown). ABSENT = J7, J8, J16, J41, J49, J50, J51, J52,
W53-W62. 38 + 7 + 18 = 63.

## Build order the checklist establishes

1. S2 async settlement first: it gates J3/J4/J5 and unblocks
   J7/J8/J49. Nothing promise-shaped can be verified until
   the settle path is serviced.
2. With settlement working: J15/J37/J47 remainder coverage,
   J24 call, J50/J51 mappings, J52 limits statement.
3. S1 streaming (W53-W56, W60): rides the checked transport.
4. S3 structured clone (W57/W58/W61): against the workers
   substrate remainder.
5. S4 CSP gating (W62): after a CSP position exists.
6. J41 GC objects and the .wast driver: separate harness
   artefact, not a build-phase checklist item.

## Seams (named boundaries; design is not this session's work)

- S1: Streaming compilation against the checked transport.
  compileStreaming/instantiateStreaming ride the page's
  checked fetch path, and instantiateStreaming refuses a
  non-application/wasm MIME per WEB API 2. Where that refusal
  is enforced and how the stream reaches the compiler are
  build-phase questions.
- S2: Promise integration with the realm task model. compile /
  instantiate / instantiateStreaming return promises that must
  settle on the realm's task and microtask machinery. The probe
  sharpens this seam: plain-promise microtasks drain (control
  settled at 4 ms) but wasm plan completion never reaches the
  VM queue under bare-engine pumping over 15 s. What services
  that delivery path, and in which order against page tasks,
  are build-phase questions.
- S3: Structured clone of Module / Memory against the workers
  substrate. Dedicated workers landed as Checks section 289;
  the full structured-clone algorithm stays PARTIAL (LED-119),
  postMessage transfer is explicitly unsupported
  (WorkerScope.cs), and Module/Memory transfer is one of its
  named remainders. Recorded against that substrate, not
  designed here.
- S4: CSP / wasm-unsafe-eval. Compiling Wasm is gated by the
  wasm-unsafe-eval source expression per WEB API 6's pointer
  into CSP; NCT CSP work is unbuilt (empty grep). The
  dependency is named as a dependency; no CSP position is
  improvised here.


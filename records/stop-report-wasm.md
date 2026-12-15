# Stop report: MC Spec Sweep on WebAssembly, Phase 1

Session: probe + checklist + census + named boundaries.
Branch: candidate/wasm. No product code written. Nothing
committed, nothing pushed.

## Baseline (confirmed at start, 2026-12-10)

- Browser HEAD: 7cce68d6c7ac1d1d2cbe2803f76d713cd6a99d48
  (section 291 landing), branch candidate/wasm.
- Engine: external/nct-layout-engine at
  653892b292be04fd1f257e56060b7bcfb9493363 (checked out in
  this worktree; no separate engine worktree exists for
  this phase and none was created).
- Natives: worktree's
  src/Nct.Browser.Core/JavaScript/native/win-x64/
  JavaScriptCore.dll hashes to
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  (SHA-256), matching the certified hash in the dispatch.
  No DLL was copied from any other checkout.
- Tree cleanliness: `git status --short` empty at start and
  at end (build outputs under bin/obj are gitignored).
- Spec texts (both fetched 2026-12-10, no fallback needed):
  JS API living text, Editor's Draft 8 December 2026;
  Web API living text, Editor's Draft 8 December 2026.
- Phase 1 changes no code, so no final Checks gate was run.
  One Debug build of Nct.Browser.Cli was compiled as the
  probe vehicle (0 errors); no snapshot refresh was run
  (tools/refresh-shortcuts.ps1 is not this session's to run).

## 1. The three-worlds determination: WORLD 1, with a gap

WORLD 1: WebAssembly exists and works in NCT realms today,
for the whole synchronous surface. It is not a binding gap
(World 2) and not an engine-provisioning gap (World 3).

Evidence, in the brief's order:

(a) typeof in a realm NCT creates. Vehicle: the CLI's
`jseval` (new JavaScriptCoreEngine, which builds its realm
through NCTJSCCreateRealmContext -- the production realm
path, verified by reading JavaScriptCoreEngine.cs:531-551)
plus a scratch pump host driving the same engine class.
Verbatim first result:

  jseval 'typeof WebAssembly'  =>  object (String)

(b) Namespace exercised (probe1, single Evaluate, verbatim):

PROBE:{"typeofNS":"object","nsKeys":"CompileError,Exception,Global,Instance,JSTag,LinkError,Memory,Module,RuntimeError,SuspendError,Suspending,Table,Tag,compile,instantiate,promising,validate","validateGood":true,"validateBad":false,"typeof_Module":"function","typeof_Instance":"function","typeof_Memory":"function","typeof_Table":"function","typeof_Global":"function","typeof_Tag":"function","typeof_Exception":"function","typeof_CompileError":"function","typeof_LinkError":"function","typeof_RuntimeError":"function","compileType":"function","instantiateType":"function","validateType":"function","asyncRan":false,"memBufferBefore":true,"growRet":1,"bufferIdentity":false,"detachedLen":"threw:TypeError","newLen":131072,"tableLen0":1,"growT":1,"tableLen1":2,"tableGet":"null","globalVal0":7,"globalVal1":42,"compileErrName":"CompileError","linkErrName":"LinkError","rtErrName":"RuntimeError","ceInstanceof":true,"rtInstanceof":true,"jstag":"object"}

Sync exercise (probe3, corrected hand-assembly; probe2's two
hand-assembled modules had size-byte errors of mine --
"Custom section of size 9 would overflow" and "parsing ended
before the end of Type section" -- fixed by recounting, the
engine's diagnostics were correct in both cases), verbatim:

PROBE3:{"modCtor":true,"exports":"[{\"name\":\"add\",\"kind\":\"function\"}]","imports":"[]","custom":"3","customMiss":0,"instCtor":true,"callAdd":5,"frozen":true,"expKeys":"add","imports2":"[{\"module\":\"env\",\"name\":\"f\",\"kind\":\"function\"}]","run21":42,"missingImport":"TypeError","externRound":true,"externLen":1,"funcrefOk":0,"exTagType":"undefined","f64val":1.5}

Identity/caches/buffers (probe4, verbatim):

PROBE4:{"sameExportFn":true,"sameExportsObj":true,"freshDesc":false,"expIsFunc":true,"instProto":true,"modProto":true,"nsProto":{},"nsToString":"[object WebAssembly]","valueOf":7,"gProto":true,"toFixed":"function","toResiz":"function","mProto":true,"fixedLen":65536,"rabValidate":true,"sabValidate":"threw:ReferenceError","memBufToString":"[object ArrayBuffer]","exProto":true,"exStack":"undefined","isWrongTag":false,"jstagProto":true}

Shared-memory rule disambiguation (probe5, verbatim):

PROBE5:{"noMax":"[object ArrayBuffer]","maxNoShared":"[object ArrayBuffer]","maxShared":"[object SharedArrayBuffer]","noMaxShared":"threw:TypeError","sharedGrowRet":1,"sharedSameBuf":false,"sharedNewLen":131072}

Reading notes on the above (all recorded as observed, none
smoothed over): freshDesc=false means the two exports() calls
returned DIFFERENT arrays (fresh per call, spec-correct);
ex.tag is undefined because the text's Exception interface has
no tag attribute (ctor/is/getArg/stack only); SharedArrayBuffer
the constructor is absent from realms (ReferenceError) while
shared-memory buffers still report [object SharedArrayBuffer];
shared:true is honored and requires maximum; after shared grow
the buffer view is replaced (identity false) with the grown
length. The 'extern' Table element is rejected with an engine
TypeError naming 'funcref'/'externref'; 'anyfunc' still works.

(c) Binding-gap vs build-gap is settled at the binary, so no
World 2/3 ambiguity remains. The certified DLL contains the
full machinery: JSWebAssembly (133 string hits),
JSWebAssemblyModule/Instance/Memory/Table/Global/Tag/
Exception/StreamingContext/Struct/Array/SuspendingWrapper
(distinct class names read from the binary). The build record
(tools/javascriptcore/README.md: JSCOnly port, WebKit main
e037ae1, module shim + Workstreams A/B) names no feature flag
that would disable Wasm, and the realm path
(NCTJSCCreateRealmContext in module-shim.patch) replicates the
stock NULL-class creation with the NCT method table -- it
touches no global-object feature installation, so nothing in
the realm path strips the namespace either. World 3 is ruled
out by the binary contents; World 2 is ruled out by the
typeof result. No remedy design was undertaken.

The load-bearing gap inside World 1 (async settlement).
WebAssembly.compile/instantiate return genuine promises that
never settle under current pumping. Scratch pump host
(C:\dev\wasm-probe-scratch\probesettle, same engine class and
realm path), 15 s loop of RunTasks(32) +
RunMicrotaskCheckpoint + a fresh Evaluate every 20 ms,
verbatim tail:

  kick: pending
  t=4ms pending|undefined|undefined|settled:5
  final: pending|undefined|undefined|true|true

The fourth column is the control (Promise.resolve(5).then):
settled at 4 ms, so microtask draining works structurally and
the gap is specific to wasm plan-completion delivery, not to
compilation (the sync Module constructor compiles the same
bytes inline, J9) and not to promises in general. Census rows
J3/J4/J5 are PARTIAL on exactly this evidence; J7/J8/J49 are
ABSENT as blocked behind it. What services the wasm
completion queue is the sharpest build-phase question (S2).

## 2. Checklist totals and build order

plans/wasm-checklist.md: 63 rows: 38 BUILT, 7 PARTIAL,
18 ABSENT. PARTIAL = J3, J4, J5 (async trio), J15
(ImportExportKind coverage), J24 (toResizableBuffer uncalled),
J37 (ValueType coverage), J47 (LinkError never thrown).
ABSENT = J7, J8, J16, J41, J49-J52, W53-W62.
Build order established by the checklist: (1) S2 async
settlement, gating J3/J4/J5 and unblocking J7/J8/J49;
(2) remainder coverage with settlement working; (3) S1
streaming; (4) S3 structured clone; (5) S4 CSP gating;
(6) J41 plus the .wast driver as a separate harness artefact.

## 3. Census evidence summary

Searched both repos / read for the census:

- Case-insensitive grep "webassembly" over the whole browser
  tree: zero hits (confirms the dispatch fact; the certified
  DLL is gitignored and out of that grep's scope).
- Realm path: JavaScriptCoreEngine.cs:531-559 (ctor via
  NCTJSCCreateRealmContext), :987-1033 (Evaluate), :1096-1299
  (TryRunTasks/RunTasks/RunMicrotaskCheckpoint; the Core
  checkpoint is an intentional structural no-op -- drain
  happens when the JS stack empties, per IJsEngine.cs).
- Shim: tools/javascriptcore/module-shim.patch
  (NCTJSCCreateRealmContext replicates stock NULL-class
  creation; no feature-installation surface).
- Build record: tools/javascriptcore/README.md (pin, recipe,
  Workstreams A/B), plans/javascriptcore-custom-build.md.
- Binary: JSWebAssembly* class-name scan of the certified
  DLL (see section 1c).
- Adjacent machinery: DomBindings.cs microtask wiring
  (native queueMicrotask path); JsTaskScheduler.cs (host
  pump); WorkerScope.cs:28,460-462,600-604,831-834
  (postMessage transfer explicitly unsupported,
  DataCloneError); IJsEngine.cs (checkpoint contract).
- CSP: case-insensitive grep for
  content-security|ContentSecurityPolicy|wasm-unsafe-eval:
  empty tree-wide (S4 dependency confirmed unbuilt).
- Workers substrate: dedicated workers are Checks section
  289; structured clone stays PARTIAL per LED-119 (S3).

## 4. Seams as named questions for the programme

- S1: Where is the non-application/wasm MIME refusal
  enforced, and how does the response stream reach the
  compiler through the checked transport?
- S2: What services wasm plan-completion delivery into the
  VM (the 15 s no-settle evidence), and in what order do
  those settlements run against page tasks and microtasks?
- S3: Against the LED-119 structured-clone remainder, how do
  Module (WEB API 3 agent-cluster rule) and Memory/shared
  memory transfer land, given transfer is currently refused?
- S4: What is NCT's CSP position, and from which point does
  wasm-unsafe-eval gate compilation (sync Module
  construction is currently ungated)?
- Rote ended at one further point, recorded not designed:
  the shared-grow buffer-view replacement (probe5
  sharedSameBuf=false) and the absent SharedArrayBuffer
  constructor beside present shared memories are recorded
  verbatim; whether either needs build-phase attention is a
  question, not a finding.

## 5. Conformance position

Executed = 0 / skipped = all. The Checks harness has no
.wast driver; the fraction plausibly runnable today is none.
What running any of it would require: a .wast driver that
parses the script format, instantiates modules through the
same machinery the JS API uses, and checks assertions -- a
harness artefact that does not exist. See the checklist's
conformance section.

## 6. ASCII verification

Byte scan (bytes > 127) over both authored files:

- plans/wasm-checklist.md: 0 non-ASCII bytes.
- stop-report.md: 0 non-ASCII bytes.

Both files are ASCII-clean.

## 7. Files written; what was not done

- Written and left uncommitted in the working tree:
  plans/wasm-checklist.md (the censused checklist, seams
  included) and stop-report.md (this file).
- Scratch probes (not product, never committed) at
  C:\dev\wasm-probe-scratch: probe1.js, probe1q.js,
  probe2q.js, probe3q.js, probe4q.js, probe5q.js,
  probesettle/ (pump host source + build).
- No product code written. No Checks section owned or added.
  Nothing committed, nothing pushed. No Debug snapshot
  refresh run. No other worktree or checkout touched.
  Kavi verifies, commits and pushes candidate/wasm.

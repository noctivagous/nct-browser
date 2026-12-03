# JavaScriptCore capability inventory: microtasks and promise rejection tracking

Date: 2026-12-03. Prepared for the two permanent fwcdn workstreams:
(A) a native microtask enqueue for the host, and (B) promise rejection
reporting (PromiseRejectionEvent, unhandledrejection, rejectionhandled).
All source citations are to the pinned tree on the rig,
`C:\dev\jsc-build\webkit`, read directly.

## 1. Revision and custom changes

- Pin: WebKit main @ `e037ae114683216e720af2f82f08b27a4bd2e516`
  (2026-11-26T23:47:13Z), the documented fallback pin for Playwright
  WebKit roll 2403 (the roll has no public source mapping; see
  `tools/javascriptcore/README.md`).
- Port JSCOnly, Release, clang-cl, ICU 77.1 via vcpkg.
- Custom changes on top of the pin: exactly one file,
  `Source/JavaScriptCore/API/JSAPIGlobalObject.cpp`, via
  `tools/javascriptcore/module-shim.patch` (+200/-4): the module loader
  method-table slots plus the `NCTJSCSetModuleFetchCallback` /
  `NCTJSCSetModuleResolveCallback` exports. Nothing else in the tree
  differs from the pin.
- Current production DLL: 34,813,440 bytes, SHA-256
  CAB2C1604E47D3D9E054D94A1658EBF5F5CE809877621CCEC4769A1946D5AAFE.

## 2. Job representation and realm ownership

At this revision JSC's microtask machinery is the 2025 redesign in
`runtime/MicrotaskQueue.h`, `MicrotaskQueueInlines.h`,
`MicrotaskQueue.cpp`, `runtime/Microtask.h`, `runtime/JSMicrotask.h`:

- A queued job is a `QueuedTask` (MicrotaskQueue.h:97, at most 32
  bytes): a dispatcher cell pointer plus a type/payload pair, and up
  to `maxMicrotaskArguments` = 3 JSValue arguments (Microtask.h:101).
- Two shapes:
  - Internal jobs: the dispatcher slot holds the owning
    `JSGlobalObject*`, the job is an `InternalMicrotask` enum value
    (Microtask.h:94; e.g. PromiseReactionJob,
    PromiseResolveWithoutHandlerJob, PromiseResolveThenableJobFast,
    AsyncFunctionResume), the payload byte carries per-job data (for
    promise reactions, the JSPromise::Status). Executed by
    `runInternalMicrotask` (JSMicrotask.h:39).
  - Dispatcher tasks: the dispatcher slot holds a
    `JSMicrotaskDispatcher` JSCell (runtime/JSMicrotaskDispatcher.h:35)
    wrapping a `Ref<MicrotaskDispatcher>`, a plain C++ object with
    virtual `run(QueuedTask&)` and `isRunnable()` (MicrotaskQueue.h:56).
    This is the vehicle for embedder-defined jobs (WebCore's
    queueMicrotask rides it). There is no generic "call this JS
    function" internal job; a page callback must use this shape.
- Realm ownership: every task names its global object
  (`QueuedTask::globalObject()`, MicrotaskQueueInlines.h:44). Promise
  reactions are enqueued against the promise's realm
  (JSPromise.cpp:365, 401).
- The queue itself is per-VM in practice: `JSGlobalObject`'s
  constructor takes `vm.defaultMicrotaskQueue()` (JSGlobalObject.cpp:880),
  so all global objects in a VM share one FIFO queue unless an
  embedder installs a per-global queue via `setMicrotaskQueue`
  (JSGlobalObject.h:1290). NCT never does, so one page context = one
  queue, shared by promise jobs, module jobs and (proposed) host jobs,
  in strict enqueue order.

## 3. Native enqueue functions

- `JSGlobalObject::queueMicrotask(VM&, QueuedTask&&)` and
  `JSGlobalObject::queueMicrotask(VM&, InternalMicrotask, uint8_t,
  JSValue, JSValue, JSValue)` (JSGlobalObject.h:1225-1226; inline fast
  paths in MicrotaskQueueInlines.h:82-98, slow paths in
  JSGlobalObject.cpp around line 3700).
- `MicrotaskQueue::enqueue(QueuedTask&&)` (MicrotaskQueueInlines.h:66)
  appends to the queue's marked deque and calls the virtual
  `scheduleToRunIfNeeded()` when the queue was unscheduled; the base
  implementation only sets a flag, because in this embedding the drain
  is driven by the API lock (section 4), not by a run loop.
- `JSMicrotaskDispatcher::create(VM&, Ref<MicrotaskDispatcher>&&,
  JSGlobalObject*)` is `JS_EXPORT_PRIVATE` (JSMicrotaskDispatcher.h:53).
- There is no C API for any of this (same situation as modules). A
  shim export compiled into the DLL is required; it has full access
  to the internal API because JSAPIGlobalObject.cpp is part of the
  JavaScriptCore target.

## 4. Checkpoint ownership: who drains, and when

- `VM::drainMicrotasks()` (VM.cpp:1493) runs the default queue's
  `performMicrotaskCheckpoint` and then `didExhaustMicrotaskQueue()`,
  looping until the queue is empty.
- The trigger in the plain-C embedding is the API lock:
  `JSLock` drop (JSLock.cpp:314-315) calls `drainMicrotasks()` when
  the last lock on the VM is released. Every top-level C API call
  (JSEvaluateScript, JSObjectCallAsFunction, host-callback returns)
  therefore ends with a checkpoint. This is the mechanism behind the
  long-standing NCT observation that "JSC drains microtasks whenever
  the JS stack empties"; NCT's empty
  `JavaScriptCoreEngine.RunMicrotaskCheckpointCore` is correct to be
  empty and stays empty.
- `performMicrotaskCheckpoint` (MicrotaskQueueInlines.h:101) loops
  until its queue is empty, so jobs enqueued by jobs run in the same
  checkpoint, in FIFO order - the HTML checkpoint semantics. Tasks
  whose global object reports non-Executed runnability are set aside
  into a keep list and restored at the end (MicrotaskQueue.cpp:185-189,
  MicrotaskQueueInlines.h:137); NCT's global always reports Executed.
- A host can defer draining with `VM::DrainMicrotaskDelayScope`
  (VM.h:1039). NCT does not use it and the proposal does not need it.
- Consequence for workstream A: a natively enqueued callback runs at
  the first lock drop after enqueue, interleaved with promise
  reaction jobs in true FIFO order. No scheduler or pump changes are
  needed anywhere in the browser.

## 5. How a job exception is reported (never a rejected promise)

- Internal jobs: `runMicrotask` (MicrotaskQueue.cpp:58-68) runs the
  job under a top exception scope; a surviving exception is passed to
  `globalObjectMethodTable()->reportUncaughtExceptionAtEventLoop(
  globalObject, exception)` and cleared. It cannot become a rejected
  promise: no promise is involved in the path.
- Dispatcher tasks: `drainImpl` (MicrotaskQueue.cpp:201-231) calls
  the dispatcher's `run(task)`; the dispatcher owns exception
  handling inside `run` (the in-tree example,
  `DebuggableMicrotaskDispatcher::run`, MicrotaskQueue.cpp:93,
  routes through `runMicrotaskWithDebugger` and its own exception
  scope). After `run`, the drain only checks for a pending
  *termination* exception.
- The reporting hook itself: the method table slot
  `reportUncaughtExceptionAtEventLoop(JSGlobalObject*, Exception*)`
  (GlobalObjectMethodTable.h:76) is already wired in the API global's
  table (JSAPIGlobalObject.cpp:104) to
  `JSAPIGlobalObject::reportUncaughtExceptionAtEventLoop`
  (JSAPIGlobalObject.cpp:263), which forwards to
  `JSGlobalObject::reportUncaughtExceptionAtEventLoop` - an empty
  no-op (JSGlobalObject.cpp:3743). So today, uncaught exceptions from
  native jobs in NCT are silently discarded at this hook. Workstream
  A extends the JSAPIGlobalObject override to also forward the
  exception value to a host-registered callback, which is how a
  queueMicrotask callback's exception reaches NCT's existing error
  reporting (window error dispatch). The same forwarding also
  surfaces uncaught internal-job exceptions that are discarded
  today; that is the hook's purpose and is intended.

## 6. GC rooting of queued callbacks

- The queue is a `MarkedMicrotaskDeque` with
  `DECLARE_VISIT_AGGREGATE` (MicrotaskQueue.h:151, 204); its visitor
  appends every queued task's dispatcher cell and all 3 argument
  values (MicrotaskQueue.cpp:162-166). The VM visits its queues
  during GC. A callback stored as a QueuedTask argument is therefore
  rooted by the queue itself for exactly its queued lifetime - no
  JSValueProtect is needed for the queued interval, and nothing can
  repeat the Location failure mode (an unprotected value reachable
  only through a path the GC does not scan).
- During execution, `drainImpl` holds the dispatcher in an
  `EnsureStillAliveScope` and the dequeued task copy on the stack
  (MicrotaskQueue.cpp:208-214), so the callback is also rooted while
  it runs.
- The VM's rejected-promise list likewise holds `Strong<JSPromise>`
  roots (VM.cpp:1490).

## 7. Thread affinity and VM locking

- All queue operations assume the caller holds the VM's API lock,
  like every other JSC entry point. The drain runs on whichever
  thread drops the last lock.
- NCT serializes all engine access for a page through its engine
  gate, and every shim callback to date (module fetch/resolve) runs
  under that discipline. The new exports will be called only from
  DomBindings code that already runs inside engine calls, and will
  take a `JSLockHolder` exactly as the existing shim functions do.
  No new threading surface is introduced.

## 8. Rejection-tracking hooks (workstream B)

- Method table slot (GlobalObjectMethodTable.h:75):
  `void (*promiseRejectionTracker)(JSGlobalObject*, JSPromise*,
  JSPromiseRejectionOperation)` with operations `Reject` ("a promise
  is rejected without any handlers") and `Handle` ("a handler is
  added to a rejected promise for the first time")
  (GlobalObjectMethodTable.h:53-56).
- Call sites in JSPromise.cpp, all synchronous:
  - `Reject`: at settle time, when the promise is rejected and not
    handled (JSPromise.cpp:515-516).
  - `Handle`: when a reaction is attached to an already-rejected
    unhandled promise (JSPromise.cpp:362-363 and 399-400).
- The API global's table already wires the slot (JSAPIGlobalObject.cpp:103)
  to the base implementation `JSGlobalObject::promiseRejectionTracker`
  (JSGlobalObject.cpp:3730): `Reject` appends the promise (Strong-rooted)
  to the VM's `m_aboutToBeNotifiedRejectedPromises`; `Handle` is a
  no-op there.
- Delayed notification is built into the VM: after each checkpoint,
  `VM::didExhaustMicrotaskQueue()` (VM.cpp:1473) walks the collected
  promises, skips any that have since become handled, and calls
  `VM::callPromiseRejectionCallback` (VM.cpp:1454), which invokes the
  realm's `unhandledRejectionCallback` - a JSObject stored on the
  global object (`m_unhandledRejectionCallback`, JSGlobalObject.h:468,
  with an inline setter at JSGlobalObject.h:1097 and GC visitation at
  JSGlobalObject.cpp:3099) - with arguments (promise, reason) and
  this = null, clearing any exception the callback throws. The loop
  repeats if callbacks reject new promises. This is precisely the
  HTML "notify about a rejected promise" timing: after the microtask
  checkpoint, only for promises still unhandled at that moment.
- So workstream B needs no new JSC hook. It needs (a) a shim export
  to install a host function as a context's unhandled-rejection
  callback, (b) a shim override of the tracker slot that preserves
  the base behavior and additionally forwards the `Handle` operation
  (and the promise identity) to the host, for rejectionhandled, and
  (c) the page-visible PromiseRejectionEvent machinery in
  DomBindings. Details in section 10.

## 9. Shim exports, ABI and build requirements

- Existing ABI pattern (module shim): plain `extern "C"` exports
  from JSAPIGlobalObject.cpp, UTF-16 strings with malloc ownership
  for fetch results, host callbacks registered per context group /
  context. The new exports follow the same pattern; no .def or
  header changes outside the one patched file are needed, because
  everything the new code uses (MicrotaskQueue, JSMicrotaskDispatcher,
  JSGlobalObject inline setters) is reachable from that translation
  unit inside the JavaScriptCore target.
- New exports proposed (section 10): `NCTJSCEnqueueMicrotask`,
  `NCTJSCSetUnhandledRejectionCallback`,
  `NCTJSCSetPromiseRejectionCallback`. All versionless, additive;
  the browser already treats a missing shim export as "capability
  unavailable" (the module precedent), which is the rollback story.
- Any shim change requires a JavaScriptCore.dll rebuild via the
  documented recipe (tools/javascriptcore/README.md): incremental
  rebuild of the JavaScriptCore target on the rig (measured ~2
  minutes), copy of the DLL into
  `src/Nct.Browser.Core/JavaScript/native/win-x64/` (gitignored),
  and regeneration of the patch file so the committed patch remains
  the source of truth. The DLL itself is never committed.
- Redistribution: the browser ships the DLL from that folder; a
  clean-machine packaging verification of the custom build remains
  an open item from the build track and is unaffected by these
  changes.

## 10. Concrete proposals

### A. Native microtask enqueue

Shim (JSAPIGlobalObject.cpp, all inside the existing patched file):

1. A file-local `MicrotaskDispatcher` subclass (type `None`) whose
   `run(QueuedTask&)`:
   - takes the callback from `task.arguments()[0]`,
   - calls it with the global object as this, no arguments, under a
     top exception scope,
   - on exception, forwards it through the global's
     `reportUncaughtExceptionAtEventLoop` method-table entry (the
     same path internal jobs use), and returns Executed;
   - `isRunnable()` returns true.
   One shared instance suffices: the dispatcher is stateless, all
   per-job state lives in the QueuedTask arguments.
2. `NCTJSCEnqueueMicrotask(JSGlobalContextRef, JSValueRef) -> bool`:
   validates the value is callable (returns false otherwise, so the
   host can throw the spec TypeError), wraps the shared dispatcher
   in `JSMicrotaskDispatcher::create`, and enqueues
   `QueuedTask{dispatcher, InternalMicrotask::Opaque, 0,
   globalObject, callback, undefined, undefined}` via
   `globalObject->queueMicrotask(vm, ...)`.
3. Extend `JSAPIGlobalObject::reportUncaughtExceptionAtEventLoop`
   to forward the exception (as a JSValue) to a host-registered
   callback `NCTJSCSetUncaughtExceptionCallback` when one is set,
   in addition to the base call. (Third small export; needed so
   queueMicrotask exceptions are reported, per spec, instead of
   discarded by the current no-op.)

Browser side:

4. `DomBindings.CreateQueueMicrotaskFunction`'s native body calls
   the P/Invoke; non-callable argument -> TypeError thrown by the
   host function itself. The Promise-based body and the diagnostic
   `NCT_QM_NATIVE` variant are deleted.
5. `QueueMutationDelivery` (MutationObserver) enqueues through the
   same native path, so observer delivery inherits the fix.
6. Lifecycle: tasks live in the VM's queue and die with the context;
   a navigated-away page's context is disposed whole, so no stale
   callback can fire into a new page. A Checks case pins this.

Expected source changes: `tools/javascriptcore/module-shim.patch`
(regenerated, still one file), `tools/javascriptcore/README.md`
(new section), `src/Nct.Browser.Core/JavaScript/DomBindings.cs`,
one new P/Invoke declaration in the engine bindings, Checks
additions (section 93), this document.

### B. Promise rejection reporting

Shim:

1. Override the tracker in JSAPIGlobalObject: a static
   `promiseRejectionTracker` that first calls
   `JSGlobalObject::promiseRejectionTracker` (preserving the VM's
   notification list - required, or the delayed callback in step 2
   never fires) and then, if the host registered a rejection
   callback for the context, invokes it with (promise, reason,
   operation). Reason is `promise->result()`; at both call sites
   the promise is settled-rejected, so the reason is available.
   Export: `NCTJSCSetPromiseRejectionCallback`.
2. `NCTJSCSetUnhandledRejectionCallback(JSGlobalContextRef,
   JSObjectRef)`: forwards to the global's
   `setUnhandledRejectionCallback`. The VM invokes it at checkpoint
   exhaustion with (promise, reason) for promises still unhandled
   at that moment.

Browser side:

3. At context setup, DomBindings creates one host function (the
   unhandled-rejection handler) and installs it via export 2; the
   tracker callback (export 1) is registered for the `Handle`
   operation.
4. The unhandled-rejection handler constructs a real
   `PromiseRejectionEvent` (constructor + prototype installed on
   the global, instances carrying `promise` and `reason`) and
   dispatches a cancellable `unhandledrejection` event on window;
   it records the promise in a per-context fired set (protecting
   the promise reference while it is in the set).
5. On a tracker `Handle` for a promise in the fired set: dispatch
   `rejectionhandled` with a PromiseRejectionEvent for that
   promise and remove it from the set. A `Handle` for a promise not
   in the set does nothing (it was handled before ever being
   reported - no event, per spec).
6. Context teardown clears the fired set and unprotects its
   promises.

Timing properties obtained by construction: unhandledrejection
fires after the microtask checkpoint in which the rejection
settled (or a later one, if the promise is created and rejected
inside a checkpoint), never synchronously at reject; a handler
attached before the checkpoint suppresses it; rejectionhandled
fires synchronously at the attach that the tracker reports.

### Regression strategy (both workstreams)

- Fixture B becomes a permanent Checks section (93): patch-only
  replacement, native channels deliver, in order, with the exact
  log compared.
- New combined control fixture (global replacement AND prototype
  patch together) added to the same section.
- Ordering cases: host queueMicrotask vs native promise jobs
  interleaved FIFO; nested queueMicrotask; queueMicrotask from
  inside a promise reaction; exception in a queueMicrotask callback
  (reported, queue continues); non-callable argument (TypeError);
  enqueue-then-navigate (nothing fires).
- Rejection cases: the advisor's seven (unhandled fires once with
  the exact reason; handled-before-checkpoint stays silent; handled
  after firing produces rejectionhandled; handler exception does not
  corrupt the queue; module and host-created promise rejections
  behave the same; identity stable across both events).
- Full Checks + ParityChecks, then the four-configuration matrix
  and the wrapper/freyr replay, per the standing sequence.

## 11. Bounded freyr spin trace (evidence preservation)

Run 2026-12-03, exactly one run, 60-second watchdog. Method: a
diagnostic-only, env-gated patch to the rig build tree
(`VM::drainMicrotasks`: enter/exit traces with a depth counter and
checkpoint-iteration count; `MicrotaskQueue::drainImpl`: a counter
of jobs dequeued for execution, sampled at milestones), JavaScriptCore
rebuilt incrementally (ninja exit 0), the diagnostic DLL swapped
into the probe's bin only, and the full Tom's Hardware pass run in
the known spinning configuration (NCT_QM_NATIVE=1, NCT_SPIN_TRACE=1,
NCT_JOB_TRACE=1). Afterwards the patch was reverted (tree back to
the shim file only) and the production DLL restored and verified
(SHA-256 CAB2C160...). Raw trace: `C:\dev\fwn-jobtrace.txt` on the
rig (1,154 lines). No thread stack was captured: the rig has no
dump/debugger tooling (procdump, cdb, dotnet-dump all absent); the
trace below localizes the spin by construction instead.

Findings:

- The page's earlier traffic is unremarkable: 533 drains enter and
  exit, most with an empty queue.
- Exactly one drain never exits: drain number 534, entered with
  queue size 1, at depth 1 (no nested checkpoint at any point).
- Inside that drain, jobs execute continuously: the executed-job
  counter passes 10,000 within the first second of the drain and
  reaches 3,600,000 by process-CPU 34.4 s (roughly 100,000 jobs per
  second), still running when the watchdog killed the probe at
  60 s.
- At every sampled instant, the queue behind the job being dequeued
  is empty (queue=0 at dequeue time). The pattern is a
  one-for-one self-perpetuating chain: each job enqueues its
  successor before finishing, so the queue never grows and the
  checkpoint's empty test never fires.
- The browser's own spin trace for this run shows the evaluation in
  progress throughout: script 38, freyr.js (script 35, the wrapper,
  completed in 2,036 ms immediately before).

What this rules out: a single job whose body never returns (jobs
keep completing); a synchronous loop in the script body (the body
finished - the drain was entered); checkpoint recursion (depth
stays 1); a growing backlog (the queue never exceeds a job or two).

What it does not identify: which job or function self-perpetuates,
or whether the chain runs through freyr's own promise machinery,
the wrapper's replacement Promise, or the core-js engine's internal
scheduling. Per the standing sequence, that question is answered by
the replay under corrected scheduling (native enqueue), before
rejection reporting: if the chain persists there, it is isolated
against the corrected baseline as its own defect.

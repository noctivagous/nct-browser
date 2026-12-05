# NCT Browser — investigations (live questions and negative evidence)

Open causal questions, and the hypotheses already eliminated so they are
not re-investigated. A failed hypothesis is engineering knowledge.

**Maintainer rule:** update an entry when a hypothesis is established,
refuted, blocked or resolved — not per attempt. When an investigation
closes, the entry shrinks to a one-line outcome plus a reference to the
detailed ledger record; the diagnostic narrative stays in the ledger
(`tasks-lists/youtube-capability-programme.md`), not here.

Format per entry: Subject / Status / Established / Eliminated /
Remaining candidates / Next discriminating evidence / Evidence
reference. Closed entries keep only Subject / Status / Outcome /
Evidence reference.

---

## (a) Base WIZ bootstrap — the base build never starts

- **Status:** Capture-blocked.
- **Established:** On the base YouTube build, the application bundle
  and config evaluate cleanly — zero throws, zero unhandled rejections,
  zero network activity afterwards — yet the base loader **never
  reaches its first dynamic script insertion**. The DS2 dynamic-script
  pipeline provably works in the real base realm (a manual insertion
  produced a preparation, a checked fetch, and a delivered error
  event), so the stall is upstream of insertion, inside the WIZ
  initialization gate: the deferred the boot chain waits on resolves
  only from the module manager's initialization callback.
- **Eliminated:**
  - The polyfill gate (the web-components polyfill completes; it is
    not what the boot chain waits on).
  - Initial-script completion (`load`) events as the demonstrated boot
    cause — see (b); static analysis of the boot chain found no
    consumer of that signal (RMb consumes load events only for late
    chunks).
  - DS2 / the dynamic-script coordinator as the cause — refuted by the
    manual-insertion measurement above.
- **Remaining candidates:**
  - **S1** — the initialization callback throws while first building
    the script loader (`IW1`); a CSS-flag path inside `IW1` is the
    named example. The throw skips the deferred's resolve.
  - **S2** — the `v_1` facade's `"{base}"` check fails, so the
    initialization path is never taken.
  - **S3** — `loadMultiple` stalls before creating an element.
- **Next discriminating evidence:** a traced replay of a **verified
  base capture**. The replay harness (`bb-replay`) is built and
  validated against a kevlar capture, with the bootstrap patch points
  recorded in the ledger. No base capture exists yet: YouTube served
  the kevlar build in all 40 rounds of the capture loop (~200
  consecutive kevlar servings). No capture loop is left running.
- **Evidence reference:** base-boot diagnosis tranche in
  `tasks-lists/youtube-capability-programme.md` (2026-12-05); browser
  main `0ba940c` at diagnosis time.

## (b) Initial-script `load` events — a platform gap, not a boot cause

- **Status:** Open (platform gap, independent of the base-boot
  diagnosis).
- **Established:** The navigation pass fires **no per-script `load`
  events** for parser-inserted classic scripts (it evaluates and marks
  executed; fetch failures only add diagnostics). Fixture-confirmed:
  a parser script's own document-capture load listener recorded
  nothing for an external parser script, while its DOMContentLoaded
  and window-load listeners fired. Chrome fires `load` for
  parser-inserted classic scripts. DS2 delivers load events for
  dynamically inserted scripts only.
- **Eliminated:** consumption of an initial-script completion signal
  anywhere on the YouTube base boot path (static chain analysis) — so
  this gap is **not established as a boot cause**, and no speculative
  fix was made for the diagnosis.
- **Remaining candidates:** none — the gap itself is the finding.
- **Next discriminating evidence:** none required for the gap; the fix
  belongs to independent lifecycle work (parser-script completion
  signalling, ordered against DOMContentLoaded), not to the base-boot
  diagnosis.
- **Evidence reference:** base-boot diagnosis tranche, item 1, in
  `tasks-lists/youtube-capability-programme.md` (2026-12-05).

## (c) Microtask loss / duplicate finalizers

- **Status:** CLOSED.
- **Outcome:** The loss was JSC's documented finalize-at-every-class-
  level contract: `OnFinalize` had been registered on every class, so
  handles were retired multiple times; a stale finalize freed a live
  object's handle, its slot was reallocated, and a page's
  `queueMicrotask` dispatched into `AbortSignal.abort`'s handler.
  Fixed by chain-root-only finalize registration plus the live
  allocation record (validate-before-dereference) — commit `749da70`.
- **Evidence reference:** §136; facts.md §5.

## (d) Prototype rooting (kevlar)

- **Status:** CLOSED.
- **Outcome:** The spliced prototype level was not surviving in the
  real app realm — the unrooted objects were the JavaScriptCore-
  generated class prototypes carrying the splice to the interface
  prototypes, and they were collected under real-app GC pressure
  while a test realm kept them; the interface prototypes themselves
  survived through the global constructors. Fixed in `feea755`; the
  standing rule is recorded: every modified native class prototype
  has an explicit lifetime owner. (Terminology corrected on the
  advisor's review, 2026-12-05: the lifetime rule applies
  specifically to the modified class prototype objects.)
- **Evidence reference:** §144; facts.md §5.

## (e) Kevlar querySelector rejection

- **Status:** CLOSED.
- **Outcome:** The brand check was correct. The receiver was the
  global Window because the chain's first query returned null and the
  polyfill stored it; the second query then rejected on the Window
  receiver. Resolved upstream by Node constants + `Element.matches`
  (commit `58c3105`); querySelector rejections went to zero.
- **Evidence reference:** §145; the querySelector diagnosis record
  (NCT_QS_TRACE instrumentation retained in `13f6482`).

## (f) Native slot distribution as a YouTube blocker

- **Status:** Not established.
- **Established:** The stage-9 "slot distribution is the leading
  candidate" framing came from a **base-build run**; under the
  two-build discovery (YouTube serves kevlar and base per request
  under the same pinned UA), that candidacy was **never exercised**
  by the evidence that produced it. On the kevlar path, YouTube
  force-enables ShadyDOM, so distribution there is performed by the
  polyfill in JavaScript.
- **Eliminated:** slot distribution as a *demonstrated* current
  YouTube blocker (either build).
- **Remaining candidates:** native distribution correctness itself —
  untested as a causal factor, not exonerated as an implementation.
- **Next discriminating evidence:** exercise distribution directly
  when the slot tranche (B1) begins, on the B0 design (facts.md §9).
- **Evidence reference:** two-build discovery, programme record
  2026-12-04; B0 slot architecture record in the ledger.

## (g) §9 Signature B crash (0xE0434352)

- **Status:** Open — mechanism unresolved.
- **Established:** A second death population in the Checks §9 runs,
  distinct from the §7 deaths (those were the microtask loss, (c)).
  Signature B presents as `0xE0434352` with **no managed record**; a
  dump is preserved. It is correlated with construction. The pristine
  tree passes both regimes under repetition.
- **Eliminated:** the owner-disposal hypothesis — tested, **not
  supported**.
- **Remaining candidates:** not narrowed beyond the construction
  correlation.
- **Next discriminating evidence:** not yet recorded as an adopted
  plan. The advisor's suggested entry, recorded 2026-12-05 for when
  this investigation next becomes active: analyze the preserved
  crash dump with managed and native stack inspection against the
  exact originating binaries and runtime; establish the exception
  origin and construction-stage call stack before selecting another
  implementation hypothesis. (Its accompanying caution: the
  exception code alone does not establish a purely native failure
  mechanism, and the absence of a managed diagnostic record is an
  observation, not a classification of the crash.)
- **Evidence reference:** stage-4 diagnosis record in the ledger
  (2026-12-04).

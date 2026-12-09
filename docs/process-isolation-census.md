# Process isolation — design verification + boundary census

Status: Phase 1 verification (Deliverable 1) + decision package (Deliverable 2).
Base: browser `e96a857` (main), engine pin `cc44153`. Branch:
`candidate/process-isolation`. Worktree tree verified clean at write
time; the only non-tracked inputs are git-ignored native binaries
provisioned for test runs (see Gates).

Staleness expectation (confirmed by brief): the 2026-12-02 design
predates the scheduler pilot, the owner-thread prototype, snapshot
paint, the iframe pilot, SameSite/script-navigation gating, module
scripts with DS4 obligations, and the ten layout-bridge geometry
entry points. Stale/wrong verdicts below are the expected output.

Scope guard (confirmed by brief): the policy layer — checked
transport, private-network gate, same-origin fetch, debug-server
token boundary — is out of scope and stands as built. OS-level
restriction is a later phase. No document under this brief claims
sandboxing: the split alone is a crash boundary, not a sandbox.

## 1. Design audit, clause by clause

References are to `docs/process-isolation-design.md` ("the design")
and the current tree. Verdicts: accurate / stale / wrong / unbuilt.

1. "One process hosts everything: MAUI shell, BrowserPageView +
   PageContext pipeline, JSC realm per page context, cookie jar,
   storage, debug server." **Accurate.** Page scripts still run in
   the shell's process with the shell's privileges.
2. "A page's script runs with the shell's privileges; mitigations
   are policy checks inside that process." **Accurate**, now with
   more policy than the design saw: script-navigation gating
   (Checks §66), SameSite (§67), CORS slice, private-network gate.
3. Shell owns window/navigation UI, history, debug server, session
   state (history, storage, cookie jar), policy inputs; never parses
   page content. **Stale in one place:** history currently lives in
   the VIEW (`HistoryLengthFor`, `PushHistoryState`,
   `TraverseHistoryFrom` on `BrowserPageView`, consumed by the page
   navigation bridge). The shell/history split the design assumes
   does not exist yet; history must move shell-side. Otherwise
   accurate as a direction.
4. Renderer owns one `BrowserPageView` pipeline: contexts and
   generations, JS realm, layout, paint into a surface; no UI, no
   history, no persistence. **Accurate as a target; unbuilt.**
   `PageContext` already matches this shape (document, resources,
   JS context, layout snapshot, generation + cancellation token).
5. "Phase 1 is ONE renderer per window." **Decided — not re-opened.**
6. IPC transport: named pipe, length-prefixed, versioned schema,
   reject-unknown-versions. **Unbuilt** (no pipe exists). No
   evidence against the choice; kept as decided.
7. Message shapes (navigate/input/viewport/find/suspend vs frame
   published/title/URL/status/crash notifications). **Accurate as a
   contract; unbuilt.** Every shape has an in-process precedent
   (see census §2).
8. "Renderer gets no filesystem access by its own code paths."
   **Accurate as design, unbuilt.** Page pipeline reads fetched
   bytes + bundled assets; the CLI's file reads are a separate
   trusted-invoker path that must stay shell-side.
9. "Phase 1 keeps the checked transport in the renderer; the shell
   owns the policy INPUTS." **Stale in placement, accurate in
   direction:** policy inputs currently live view-side
   (`PageCapabilities` on the context, gates in
   `FetchCheckedForContextAsync`). The per-navigation handoff
   (grants + overrides shell→renderer) is the seam to build.
10. "The debug server stays in the shell and talks to the renderer
    through the same IPC state reports." **Accurate direction,
    unbuilt seam:** `DebugBridge` reads the live view directly
    today; every `/state`, `/dom`, `/styles`, `/fragments`,
    `/diagnostics`, `/lines`, `/controls`, `/screenshot.png`
    read becomes a state report, and `/eval`, `/navigate`,
    `/click` become shell→renderer messages.
11. Lifetime/crash: shell spawns per window; renderer exit never
    takes the shell down; crashed-page state; one automatic
    re-navigate then wait-for-user; diagnostics preserved
    shell-side; generation discipline drops stale frames.
    **Half-present:** generation discipline exists in-process
    (`NavigateCoreAsync` generations, supersede/cancel rules).
    Crash behavior is not applicable to a single process; the
    restart policy and shell-side diagnostics retention are
    unbuilt. No evidence against the policy.
12. Limits: job-object memory/CPU caps from P5 baselines; existing
    budgets carry over (fetch fan-out, image decode caps, redirect
    limit). **Accurate; values unmeasured.** The responsiveness
    programme's limit items (RSP) are still open, which the limits
    step depends on.
13. Phasing (design → in-process IPC seam → split → OS
    restriction → per-site). **Step 1 done (as a document);
    steps 2–5 not started.** No thinner path was found; the order
    stands.

## 2. Boundary census

Classification: CLEAN crosses the boundary as data with no new
mechanism; SHAPED needs the IPC form named; INTERNAL stays
renderer-side by construction (no traffic, but the boundary must
not split it); MOVED must change owners.

### Shell → renderer (CLEAN)

- Navigate (URL + initiator kind). User vs script initiation is
  already separated (`NavigateAsync` plain transport vs
  `NavigateScriptInitiatedAsync` checked transport). A message
  with the same two fields is the whole seam.
- Viewport/scroll/size. `SetViewport`/`SetScrollOffset` take plain
  doubles; `Relayout(w, h)` is already viewport-parameterized.
- Input (pointer/keyboard/scroll, page coordinates). The queued-
  input prototype is the precedent: the UI thread posts target
  coordinates + document identity and returns immediately, never
  waiting for the engine gate (`OwnerInputEnabled`,
  `DispatchClickWasQueued`). IPC input is this shape across a
  process line.
- Stop/shutdown/kill. The navigation token cancels between
  stages today; process kill is RSP-18's escape in its minimal
  form (see §4).

### Renderer → shell (CLEAN or SHAPED)

- Frame published (surface id + content size + generation).
  The snapshot-paint bundle (`SnapshotPaintState`: context,
  layout, styles, transforms, background, legend gaps) is nearly
  the payload shape already; the generation discipline that drops
  stale frames exists. SHAPED only in serialization: the fragment
  tree must cross the line (shared surface vs copied pixels is
  decision 3).
- Title/URL/status/progress/events. All exist as events
  (`PagePublished`, `ContentChanged`, navigation progress
  reports); they become messages. CLEAN.
- Debug state reports (DOM, styles, fragments, diagnostics,
  lines, controls, screenshot). Today read off the live view via
  `DebugBridge`; each becomes a request/response over the pipe.
  SHAPED (per-endpoint report shapes), mechanical.

### Stays renderer-INTERNAL (no traffic)

- Script execution: `RunScriptsAsync`, `PumpScriptTasks`,
  `RunTasks`, the engine gate (`SyncRoot` Monitor, re-entrant
  for bindings that trigger layout mid-evaluation),
  `LayoutGate` per context, the scheduler. None of this crosses;
  the boundary must enclose the engine WITH its document,
  scheduler, and gates as one unit. Lifecycle control only:
  start/stop/kill from the shell.
- Geometry sync reads (ten entry points over four
  `IElementLayoutBridge` getters on `context.Layout.Fragments`).
  Renderer-local under this design — see the fence answer (§5).
- Iframe pilot: same-origin child documents fetched through the
  parent context, no script in children. Renderer-internal under
  one-renderer-per-window. A future per-site step re-opens this.
- Canvas (`CanvasStore`), controls state, animations, fonts:
  all context-owned. INTERNAL.

### Must MOVE owners (MIGRATION work, decision 5)

- History: view-held → shell (design: shell owns history).
- Cookie jar: shared in-process → working copy in renderer +
  shell persistence via state reports (decision 2).
- Policy inputs: view-held capabilities → per-navigation
  shell→renderer handoff (grants + private-network override).
- Control paint snapshot (`committedControlPaint`) is already
  snapshot-shaped; it rides the frame report.

### Host census (every `BrowserPageView` embedder)

Repo hosts, all kept on the in-process path, gated (decision 5):
app shell (`MainPage.xaml.cs`: invalidate-first paint, 100 ms
script-pump timer, UI-thread marshaling), headless/capture
(`Program.cs` `RenderAsync`: navigate → `Relayout` →
`RecordPicture` → PNG/PDF/report/DOM/diagnostics),
layout-compare (`LayoutCompare.BuildNctDump`), CLI
(`Nct.Browser.Cli/Program.cs`), Checks harness.

Rig-local hosts (from `C:\dev`, named rig-local per brief):
`bb-replay/Program.cs` — the kevlar anchor replay host; drives
the view through `NavigateAsync` with NO `SetViewport` call
(the standing relayout-waste lesson), then `RunScriptsAsync`
and `Evaluate` polling over a stub fetcher. Same shape in
`bb-replay-base`, `bb-replay-dsc`, `bb-replay-int1`,
`bb-replay-int2`; `bb-replay-int3` DOES call
`SetViewport(1024, 768)` (the viewport variant);
`bb-verify`, `bb-capture`, `bb-fixture` (fixture/eval
variants); `a12-checks-dbg` (Checks-derived debug copy).
`box1-bbreplay` was checked and does not embed the view.

## 3. Crash and hang: today vs under the design

Today (single process, code-proven):

- A renderer-equivalent crash — any fault in the native stacks
  page scripts execute in-process (JavaScriptCore, Lexbor,
  SkiaSharp/HarfBuzz) — kills the shell. There is no boundary
  to survive it. (PRIVILEGE-BOUNDARY §3.)
- A renderer hang — a synchronous infinite loop in page script —
  blocks the engine's gate and, with it, the shell's script pump
  and click dispatch; the bundled JavaScriptCore exports no
  execution-time-limit/watchdog symbol (5,299-export inventory),
  so in-process interruption is impossible. Stop cancels the
  navigation token between stages and at resource boundaries
  only. (responsiveness.md; RSP-18.)
- Measured/proven, not inferred: Report 6's 8 s page callback
  held a click 14,907 ms end-to-end (6.5 s gate wait + 8 s
  handler on the UI thread) — the finding the queued-input
  prototype corrects in-process.

Under the design (must-hold acceptance):

- Renderer exit (crash OR kill) never takes the shell down: the
  page area shows crashed-page state with the last published
  URL; one automatic re-navigate; a second crash inside the
  window waits for the user; the renderer's debug-log tail and
  last generation trace are preserved shell-side.
- A renderer in an infinite script loop is terminable from the
  shell without killing it: process kill is RSP-18's escape in
  its minimal form. No watchdog symbol is needed.
- Stale frame reports from a dying renderer are dropped by
  navigation-id discipline, mirroring the in-process generation
  rules.

## 4. Register positions touched

- PTL-11 (renderer/shell isolation + IPC authority): PARTIAL,
  decision-owed — this package is the owed decision; the design
  doc stands subject to the verdicts in §1.
- PPR-10 (Priority 1 isolation designed, not implemented):
  PARTIAL — still true after this phase unless Phase 2 lands.
- RSP-18 (stop/navigation escape via this work): the kill path
  is specified here (§3) and proven in Phase 2 fixtures; the
  in-process Stop-token behavior is unchanged.

## 5. Fence answer: EnsureComplete across the boundary

Current code first: there is NO `EnsureComplete` today.
`IElementLayoutBridge` exposes four fragment readers
(`GetOffsetSize`, `GetClientSize`, `GetClientOffset`,
`GetBorderBoxRect` + `GetSvgBBox`/`GetViewportRect` defaults)
and the host `LayoutBridge` answers all of them straight off
`context.Layout.Fragments` — the last published snapshot, with
no layout forcing. The ten script entry points
(`getBoundingClientRect`, `getClientRects`, offset/client
sizes, `elementFromPoint`, `elementsFromPoint`) therefore read
whatever the snapshot holds; `getComputedStyle` does not
consume layout and `getBBox` bypasses it via the paint-layer
`SvgGeometry` service. The "four getters + ONE EnsureComplete"
shape is the Stage 3 fence-census proposal, not the code.

In-process safety the fence relies on: `JavaScriptCoreEngine`
`SyncRoot` is a Monitor whose doc comment names exactly this
case — "re-entrant for code already running under it
(bindings that trigger layout mid-evaluation)" — so a script-
thread `Relayout(current viewport)` cannot deadlock against
itself, and `PageContext.LayoutGate` (engine gate outer,
layout gate inner) orders layout against mutation.

The brief's question — EnsureComplete as an IPC round trip on
the script thread — contains an assumption the design as
written rejects: under the decided split the renderer owns the
page contexts, the JS realm, AND layout. EnsureComplete stays
a renderer-local synchronous call under the existing
re-entrant gates. It never touches the pipe. Therefore:

- (a) Script-visible timing/semantics: UNCHANGED, conditional
  on renderer-side layout ownership (decided by the design's
  split section). The revision-tuple cache keeps the no-op
  fast path; mutation-then-read on the script thread behaves
  exactly as today.
- (b) Deadlock shape: no new edge. Renderer script thread
  takes engine gate → layout gate, both renderer-local; the
  shell never takes either. Shell↔renderer traffic stays
  one-way fire-and-forget plus state-report replies, so there
  is no configuration in which the renderer blocks on the shell
  while the shell blocks on the renderer. The re-entrancy the
  Monitor gives today is preserved by keeping the call local.
- (c) The fence contract SURVIVES UNCHANGED, with the named
  condition above. No amendments needed.

If a later phase moves layout shell-side, this answer lapses
and Stage 3 needs a different shape: sync getters cannot block
on cross-process layout without reintroducing the exact
deadlock in (b), so the fence would have to become
asynchronous (layout request + version handshake, getters read
a versioned snapshot). That is explicitly NOT this phase.

No full census text was needed: the operative facts decided
every point above. Kavi's offer stands if Phase 2 wants it.

## 6. Decision package

Points the design decides are marked DECIDED and implemented,
not re-argued. Open points state options, costs, and a
recommendation.

1. Process granularity. DECIDED: one renderer per window;
   per-site renderers later, only with measurements justifying
   them. Implement as written.
2. IPC authority model. The renderer may: fetch through the
   checked transport (policy inputs handed per navigation),
   parse/style/layout/paint/script, hold the working cookie jar
   and control/animation/font state. It may not: reach the
   filesystem (code-path design now, OS restriction later),
   persist anything (no disk writes), drive navigation UI or
   history, or expose debug surfaces. Cookie jar placement was
   the one open sub-point. Options: (a) jar in shell with
   per-fetch IPC — simple authority, per-request latency and a
   shell round trip on every subresource; (b) working-copy jar
   in renderer, shell persists snapshots via state reports —
   no per-fetch IPC, merge-on-response complexity.
   RECOMMEND (b): it keeps the fetch path at today's shape
   (the checked transport already takes initiator + kind) and
   confines the new mechanism to the existing state-report
   channel. The merge rule (shell wins on conflict, renderer
   reports Set-Cookie with its navigation id) is specified in
   Phase 2, not improvised.
3. Paint transport. DECIDED direction: shared surface the shell
   presents (design § The split). The standing question was
   only sequencing. The snapshot-paint bundle
   (`SnapshotPaintState`) is already the copy unit, and
   `RenderPng`/`RecordPicture` give a working copied-pixels
   path TODAY. RECOMMEND: build the slice on the decided
   shared surface; keep copied pixels as the named fallback if
   the shared-surface spike fails, with the measured cost
   stated then (bytes/frame at capture size). Do not ship the
   fallback silently as the design.
4. Script/geometry synchrony. Answered in §5: fence survives
   unchanged conditional on renderer-side layout (decided).
   No separate decision.
5. Host migration order. RECOMMEND: IPC seam in-process first
   (view speaks message shapes, proving the contract);
   then the split behind the opt-in flag; hosts migrate in
   this order — Checks harness, headless/capture, bb-replay
   (contract party: its no-`SetViewport` drive is the
   viewport-absent case the seam must handle), layout-compare,
   CLI, app shell last (UI-thread marshaling is the hardest
   audience). Debug server stays shell-side throughout. Every
   host is run, not assumed, on the in-process path at each
   step.

## 7. Gates and provenance

- Base `main` (`e96a857`, engine `cc44153`): Checks and
  ParityChecks exit 0 per the commit record (3799/0). ON THIS
  RIG the base run needed one environment repair first: the
  provisioned `JavaScriptCore.dll` (12/3 set) lacks the
  `NCTJSCCreateRealmContext` export main's managed engine
  requires, so realm construction failed and script-gated
  sections timed out (first red at §4). A 12/4 binary carrying
  the export (SHA256
  `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`,
  sourced from the canvas-bridge checkout's ignored native
  dir) constructs realms; a scratch probe proved the full
  navigate→script→DCL→image-fetch chain on it. The candidate
  OFF-state run below uses that set; the tree itself is
  byte-identical to base (status clean).
- Candidate, flag OFF: Checks Release exit 0 — 3799 `ok:`
  lines, zero failures, run to the final section (§282,
  negative-leading baselines). Matches the base commit record
  (3799/0) exactly: the default path is unchanged on this
  branch. Log: `$env:TEMP/checks-baseline.log`.
- Candidate, flag ON (Phase 2): same old counts plus the new
  slice section (round trip, kill survival, loop termination).
  No gate may be weakened to pass.
- ParityChecks (engine `csharp/ParityChecks`, Release):
  exit 0 — region, host-detach, breakpoint/automation,
  pseudo-class, `var()`, and Google-homepage-repro groups all
  passed.

## 8. Disagreements between the 2025-era design and the code

1. History ownership (§1.3): design assumes shell-held; code
   holds it in the view.
2. No fence exists yet (§5): ten geometry entry points read
   the last snapshot; the design never mentions them.
3. Three default-on prototypes the design predates and the
   boundary must enclose, not split: owner-thread execution
   (`NCT_OWNER_PUMP`), queued input (`NCT_OWNER_INPUT`),
   snapshot paint (`NCT_SNAPSHOT_PAINT`, inverted default).
4. Policy surface grew (script-navigation gate, SameSite,
   CORS slice, DS4 obligations, module scripts); the design's
   "policy inputs" handoff must carry all of them, not just
   capabilities + override.
5. The queued-input prototype already proved the async input
   shape the design's input messages need; the crash/restart
   policy is the only lifetime piece with no in-process
   precedent.

# Stop-report -- MC: Spec Sweep on WebGPU, Phase 1

Session: Phase 1 (checklist + census + inventory + backend
evidence). Analysis only. No product code written, nothing
committed, nothing pushed. Kavi verifies, commits and pushes
candidate/webgpu after this report.

## 1. Baseline recorded at start

- Worktree C:\dev\nct-webgpu, branch candidate/webgpu,
  HEAD ee1af17bccb2ccca5b4b9413ba16b0d00f5df124 (browser
  main at dispatch). Stayed on base; main may have advanced.
- Engine submodule external/nct-layout-engine at
  653892b292be04fd1f257e56060b7bcfb9493363, checked out in
  this worktree. No separate engine worktree exists for this
  phase; the census needed none, so none was created.
- Natives: JavaScriptCore.dll under
  src/Nct.Browser.Core/JavaScript/native/win-x64/ hashes
  SHA-256
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52,
  matching the dispatch value. No stale native found; no DLL
  fetched from anywhere.
- Recorded baseline taken as dispatched (full Checks 7406
  ok / 0 failures, ParityChecks exit 0, kevlar anchor 0
  diagnostics). Phase 1 changes no code, so no final gate
  was owed and none was run.

## 2. Checklist totals and ordering

Deliverable: plans/webgpu-checklist.md (20 sections).

- Binding rows (groups A-J, L, W1-W6): 83 rows.
  BUILT 0, PARTIAL 0, ABSENT 83.
- Informative/no-binding records (K, W7): no state owed.
- Deferred design sections enumerated with questions named:
  D1 shader-compiler (Q-SC1..Q-SC3), D2 feature-negotiation
  (Q-FN1..Q-FN3). Neither answered in this session.
- Build order established (checklist section 20): (1) A +
  J from the start; (2) I canvas context with readback
  presentation; (3) F + W1-W5 gated on D1; (4) B, C, D;
  (5) E with the E2 validation boundary; (6) G then H;
  (7) L + W6 gated on D2. CTS stays 0 until a backend exists.

## 3. Census evidence summary

Searched (case-insensitive): src/Nct.Browser.* plus
external/nct-layout-engine (csharp, web) for webgpu,
navigator.gpu, GPUAdapter, dawn, wgpu, graphite. Zero source
hits for any WebGPU, Dawn, wgpu or Graphite symbol.

Adjacent machinery that exists, with evidence:

- Section 273 canvas bridge shape: neutral ICanvasBridge
  (src/Nct.Browser.Core/JavaScript/ICanvasBridge.cs) --
  renderer-neutral members only (doubles, strings, records,
  RGBA bytes); single Skia adapter CanvasStore
  (src/Nct.Browser.Rendering/CanvasStore.cs, SKBitmap /
  SKCanvas raster). Checks 273 pins the 2D surface on it.
- getContext today: CallCanvasGetContext
  (DomBindings.cs:11813-11823) returns a context only for
  kind "2d" (ordinal compare) and null for every other kind.
  Hence getContext("webgpu") returns null, on the same path
  the Checks pilot asserts getContext('webgl') === null.
  Evidence is static (code path unconditional); no harness
  run was needed and none was made.
- navigator.gpu today: absent. The NctNavigator class
  (DomBindings.cs:1684-1696) exposes exactly six props
  (language, languages, cookieEnabled, userAgent,
  appVersion, platform); there is no `gpu` member, so
  navigator.gpu evaluates undefined. Static evidence only.
- WebGL seam facts: this worktree holds only the ANGLE pair
  (libEGL.dll, libGLESv2.dll in the staged native set) and
  the null-return pilot rule above. The WebGL sweep's own
  checklist lives in the C:\dev\nct-webgl worktree, which
  this session did not touch per the commission.
- Paint-stage GPU presence: none. The engine (Nct.Layout,
  Nct.Layout.Maui, ParityChecks) is layout-only -- no Skia,
  canvas-paint or gpu reference found. All painting is the
  raster CanvasStore in Nct.Browser.Rendering. CanvasStore
  carries no GRContext / GRGl / CreateGl reference (only
  SKBitmap/SKCanvas/SKImage/SKMatrix mapping); Skia is used
  raster-only, as the WebGL inventory found.

## 4. Backend verdict and evidence

VERDICT: no in-tree WebGPU-capable backend exists.
Candidates (a) and (b) are both negative on evidence; the
build phase's backend deliverable is (c) deliberate
sourcing (vendoring Dawn or wgpu-native as a pinned
dependency). No scratch probe was run because there is no
loadable candidate to exercise; C:\dev\webgpu-probe-scratch
was not created and no probe output exists. An
evidence-backed negative is the outcome; nothing was
assumed in either direction.

Inventory as verified and extended:

- Staged native set: exactly one set, win-x64, 52 files
  (full list verified: the WinCairo-family WebKit bundle
  with the ANGLE pair and WebKit2.dll). No Dawn, wgpu or
  WebGPU artefact by name. No sibling staged sets: native/
  holds only win-x64/ plus README.md; exactly one copy each
  of JavaScriptCore.dll and libEGL.dll exists anywhere in
  the worktree. Staging entries (APPDATA, NUGET_PACKAGES,
  DOTNET_CLI_HOME, LOCALAPPDATA under the worktree) are
  untracked and were not committed.
- Snapshot payload (20261210-042903-d91be483, the section
  290 build; pointer file current-debug.txt, browser
  ff368c9c, engine 653892b): no Dawn or wgpu DLL present.
  libSkiaSharp.dll is 11,391,008 bytes, as dispatched.
- Byte scan of that libSkiaSharp.dll (naive exact-match
  scan, this rig): wgpu = 0, dawn = 0, Dawn = 0,
  Graphite = 0, graphite = 0, webgpu = 1, WebGPU = 0.
  Matches the dispatch counts exactly.
- The one `webgpu` string's context (offset 9393447,
  Latin-1 decode, non-printables dotted):
  "...ru.qu.webgpu.sksl_gpu.disabled-by-default-skia.gpu.ku.iu.hu..."
  It sits in a Skia flag/description string table next to
  an `sksl_gpu` disabled-by-default flag -- a SkSL GPU flag
  description, not a Dawn/Graphite surface. On its face the
  shipped Skia native binary carries no compiled
  Graphite/Dawn surface.
- Managed SkiaSharp.dll (490,040 bytes, same snapshot):
  full-byte scan finds GRContext x3 (P/Invoke surface for
  the GL direct-context path, incl. CreateGl x2,
  GetProcedureAddress x4, Angle x9) but ZERO occurrences of
  Graphite, graphite, Dawn, dawn, BackendTexture, Vulkan,
  Metal, Direct3D, D3D. The committed 3.119.1 binding
  exposes no Dawn/Graphite entry point at all, so
  candidate (b) fails at the managed layer regardless of
  native contents: there is nothing to call.
- NuGet caches: the user-profile cache holds skiasharp,
  skiasharp.harfbuzz, nativeassets (macos/win32/winui),
  views and harfbuzzsharp sets -- no dawn or wgpu package.
  The worktree NUGET_PACKAGES dir (.nuget-packages) does
  not exist yet (nothing restored in this worktree).

## 5. Conformance position

WebGPU CTS is browser-run JS/HTML; the Checks harness
executes none of it. Executed = 0, skipped = all, as
expected. Running any of it requires a CTS HTML-harness
document loader plus working WebGPU bindings; neither
exists. Recorded up front in checklist section 1.

## 6. Named boundaries and gaps returned

- Rote ended at WGSL compilation (F/W rows): Q-SC1
  placement of compilation/validation, Q-SC2 origin of
  compilation-info messages, Q-SC3 what the seam carries
  (source text, IR, or compiled module). Pending WebGL Q1.
- Rote ended at bind-group validation (E2, 8.1.2): where
  layout compatibility is checked (bindings vs backend).
- Rote ended at feature negotiation (L, W6): Q-FN1 which
  features to request/require, Q-FN2 adapter-selection
  policy, Q-FN3 what supportedFeatures/limits report before
  a backend exists (spec failure mode kept: null adapter,
  named rejections, no half-alive device). Pending WebGL Q2.
- No other boundary of the same class was met. Presentation
  readback (v1) vs GPU compositing (later optimisation) is
  recorded, not decided.

## 7. ASCII verification

Both authored files scanned for non-ASCII bytes: plans/
webgpu-checklist.md clean (0), stop-report.md clean (0).
(No C1/C2 control pictures were used; the scan covered
bytes 0x00-0x08, 0x0B, 0x0C, 0x0E-0x1F, 0x7F-0xFF.)

## 8. Files written; what was not done

- Written and left in the working tree: plans/
  webgpu-checklist.md (new), stop-report.md (new, worktree
  root). No scratch files in the repo; no probe scratch
  dir was needed (section 4).
- NOT done, per the commission: no product code (no
  bindings, bridge, or Checks section), no commit, no push,
  no Debug snapshot refresh (tools/refresh-shortcuts.ps1
  not run), no publishing, no other worktree touched, no
  branch created. Kavi verifies, commits and pushes
  candidate/webgpu after this report.

# NCT Browser — external component sourcing

Which external machinery NCT Browser takes in, which it deliberately
does not, and how adopted machinery would enter the architecture.
Records live in this directory (`proj-mgmt/components/`); the detailed
engineering record and work queue remain in `tasks-lists/`, and settled
architecture remains in `../facts.md`.

**Research basis:** the sourcing consultation of 2026-12-05 (advisor
research plus the programme record). Each record carries its own
research-review date. Where the research marked a claim unverified, the
record says so — nothing here is established by this directory alone.

## Standing policy

- NCT retains ownership of its defining browser architecture: the
  document model, the bindings, the guideline-based layout engine, the
  rendering architecture, execution ownership, the browsing-context
  model, and web-platform security semantics.
- Working components are retained. **JavaScriptCore remains the
  JavaScript engine.**
- Where mature external libraries provide substantial specialist
  machinery, NCT adopts them through **controlled integration
  boundaries** rather than reproducing their functionality — database
  storage, media processing, codecs, real-time communications,
  graphics acceleration, and other commodity capabilities.
- Adoption decisions rest on demonstrated capability fit, integration
  cost, licensing, maintenance, and security — not on which browser or
  organisation originally developed the component.
- External components must not introduce competing authoritative DOMs,
  execution paths, resource-policy systems, or rendering-state models
  without a deliberate architectural decision.
- Independence is measured by which architectural decisions,
  behavioural contracts, and implementation boundaries NCT controls —
  not by lines of code written in-house. JavaScriptCore is the model:
  NCT does not implement JS execution, but owns how JSC participates
  in realms, DOM identity, event delivery, task scheduling, resource
  policy, and document lifetimes.

## Record format

Every full record carries these fields. Three are **load-bearing** —
without them a record is a catalogue entry, not an implementation
resource:

- Capability
- Candidate
- Upstream (canonical source, documentation, releases)
- Licence (core licence and relevant dependency qualifications)
- Maintenance status (with dated upstream evidence)
- **Component adoption state** (see below)
- Existing NCT subsystem (actual source files, interfaces, owning
  layer)
- Proposed integration seam
- **API mapping** — NCT operations mapped to upstream types/functions
- **NCT-retained semantics** — what must still be implemented by us
- ABI and build route (C API, Rust shim, C++ shim, COM, or NuGet)
- Ownership and lifetime (handles, callbacks, threads, buffers,
  disposal)
- Policy and security (the NCT constraints the component must not
  bypass)
- **First implementation slice** — the smallest useful integration
- Acceptance fixtures (evidence required to establish integration)
- Version and pin (the actual version, when selected)
- Integration precedent (an external project implementing a comparable
  seam)
- Open questions
- References

## Component adoption states

Adoption state concerns **the dependency**, not platform conformance:
a component can be Adopted while the capability it underpins remains
partially implemented. Capability implementation state lives in the
capability ledger (`tasks-lists/`), not here.

- **Adopted** — already part of the working browser.
- **Preferred candidate** — strong evidence of fit; implementation not
  yet approved.
- **Investigate** — a specific feasibility question remains.
- **Deferred alternative** — a valid option, but the current
  implementation should remain.
- **Reference only** — a useful source of designs and algorithms.
- **Rejected** — evaluated and unsuitable, with a short reason.

## Maintenance rule

Records are maintained as a by-product of the capability's own work —
updated on research, selection, integration, or dependency change, by
whoever is doing that work. There is no periodic re-review of deferred
candidates; maintenance status, licence, version, and API surface are
revalidated **before actual adoption**, whatever the record's age.

## Full records

- `existing-components.md` — the adopted foundations (JavaScriptCore,
  lexbor, Skia, HarfBuzz, .NET networking, and NCT's own DOM/layout
  boundary). Component adoption state: **Adopted**.
- `sqlite-indexeddb.md` — SQLite beneath NCT's IndexedDB. Component
  adoption state: **Preferred candidate**.
- `gstreamer-media.md` — GStreamer (including its standalone MSE
  library) beneath NCT's media APIs. Component adoption state:
  **Preferred candidate** (first media spike).
- `structured-clone.md` — whether JSC's serialization machinery can be
  reused for structured clone. Component adoption state:
  **Investigate**.

## Candidate index

Concise entries only — no separate files exist for these, and none
should be created until independent adoption becomes realistic.

### Image codecs — Investigate

First action is an audit: establish what the existing SkiaSharp native
build actually decodes (static, animated, incremental, colour profiles,
HDR metadata, orientation) before adding anything. Candidates, adopted
only for a demonstrated missing capability: libjpeg-turbo, libpng,
libwebp, libavif, libjxl — feature-triggered. Any added decoder sits
behind the existing image-resource machinery and produces image data
for Skia; it does not control document mutation, resource selection, or
painting. Decoding one representative file is not evidence of complete
format support. Even a small decoder introduces security, packaging,
and update obligations — "commodity" means low architectural coupling,
not zero cost.

### WebRTC — Investigate / Compare

Mature RTC machinery (ICE/STUN/TURN/DTLS/SRTP/RTP, congestion control,
jitter buffering) is adopted, never written. Three candidates, decided
from exercised feature requirements rather than reputation: **Google
libwebrtc** (broadest browser-oriented implementation; considerable
build/integration burden; external packaging precedent exists);
**GStreamer webrtcbin** (particularly attractive if GStreamer is
adopted for media — evaluate it before committing to a separate
libwebrtc build); **libdatachannel** (public C/C++ interfaces, smaller —
possibly the cheapest seam for a narrow initial data-channel
capability). NCT retains permission decisions, JS promises/events,
media-track identity, peer-connection lifetimes, and privacy/security
policy under any candidate.

### ANGLE (WebGL) — Preferred-candidate-in-waiting

A strong prospective candidate for WebGL when that capability
activates: OpenGL ES / EGL over native backends including Direct3D,
BSD-3-Clause, already the WebGL backend in major browsers on Windows,
and its C-style EGL/GLES entry points suit P/Invoke. The seam is at the
existing canvas bridge (`ICanvasBridge.cs` / `CanvasStore.cs`).
ANGLE is not a complete WebGL implementation — NCT would still own
WebGL validation, JS objects, context-loss handling, canvas
integration, origin-clean rules, extension exposure, resource limits,
and asynchronous error behaviour. WebGL context ownership is designed
separately from Canvas 2D bitmap ownership; neither becomes an
alternative document renderer.

### Stylo — Deferred alternative

Firefox's CSS engine. Demonstrably separable: **Blitz** (the Dioxus
ecosystem's renderer) integrates Stylo into its own DOM abstraction
and layout architecture, implements Stylo's element traits, and pins a
specific Stylo revision — so Stylo does not require a Gecko host. But
the host contract is substantial (element identity/tree navigation,
attributes and states, stylesheet ownership, shadow-tree scoping,
invalidation, computed values → layout inputs, concurrency against
managed-document ownership), and **.NET integration is unverified**:
no maintained, production-ready .NET binding was established; NCT
would likely need a Rust adapter DLL exposing a narrow C ABI. Do not
replace NCT's cascade during geometry parity. When a Stylo record is
opened, it carries three distinct options: **reference implementation**
(usable immediately), **selective CSS primitive reuse** (investigate
when a relevant capability activates — Stylo's constituent crates may
couple more narrowly than the full engine), and **complete style
backend** (deferred architectural option, justified only if the CSS
backlog shows completing NCT's own cascade is disproportionately
expensive — and then measured by a representative spike, not by
isolated style-computation speed).

### WebRender — Deferred alternative

Mozilla/Servo's GPU renderer (Rust, MPL 2.0): meaningfully separable
(standalone tooling, Firefox/Servo integration experience), but **no
general-purpose stable C ABI suitable for direct P/Invoke was
established**, and its practicality in NCT's C#/.NET + WinUI host
remains unverified. An integration would need a Rust adapter covering
display-list translation, text/glyph resources, image lifetimes,
spatial hierarchy, effects, GPU surface ownership, threading,
presentation, NCT hit attribution, and retirement synchronised with
in-flight frames. Retain Skia. Before evaluating WebRender as a
replacement or additional backend, investigate whether Skia's own GPU
capabilities support the eventual compositor/presentation objectives.
Any new backend must consume the same committed state (including the
visual-effects plan) as the existing painters — never reconstruct
layout/effects from the live DOM. Recorded as a future alternative
rendering backend, not a parity dependency.

### Reference sources — Reference only

Engine projects consulted for designs, algorithms, and comparisons —
not library sources:

- **WebKit** — JavaScriptCore is taken (see
  `existing-components.md`). WebCore subsystems are design reference
  (e.g. its SQLite-backed IndexedDB backing store, its GStreamer media
  adapters); WebCore is not a practical library source — its major
  subsystems depend extensively on WebCore's own DOM, script
  execution, task, security, resource, and object-lifetime models.
  Source extraction, if ever proposed, needs file-level licence
  evaluation (WebKit is an LGPL/BSD mix).
- **Gecko** — not takeable in pieces, and no supported modern Windows
  desktop embedding was established (GeckoView is Android-oriented).
  Reference, not transplant. The reusable value in the Mozilla orbit is
  its independent libraries and the Servo ecosystem below.
- **Servo** — one of the best sources of architectural comparison: it
  demonstrates browser subsystems factored into separate crates and
  composed into an engine. Prefer a library's independent upstream
  repository and published interface over extracting it from Servo's
  larger integration.
- **Ladybird** — an independent-engine peer (LibWeb/LibJS, BSD-2
  source). Reference for browser semantics, reduced algorithms, and
  implementation comparisons; its permissive licence makes selective
  reuse potentially attractive, but no identified component currently
  justifies importing its library ecosystem.
- **NetSurf** — unusually deliberate library separation (its DOM, HTML
  parsing, and CSS libraries are separately maintained), retained as
  reference for narrow native library boundaries, low-resource
  execution, and simple host integration. Its capability level is below
  NCT's current lexbor-based stack; no NCT subsystem is replaced from
  it. (NetSurf's core licence is not the licence of its individual
  libraries; those would need separate inspection if adoption were ever
  proposed.)

### Specialist libraries — Investigate (feature-triggered)

Small, single-purpose components, each recorded here until its
capability activates: **dav1d** (AV1 decoding; BSD-2; genuine
embeddability evidenced by VLC), **mp4parse-rust** (MP4/container
metadata; MPL 2.0; explicit C API), **cubeb** (audio device I/O; C
API; Windows audio integration), **OTS** (OpenType Sanitizer —
investigate for untrusted downloadable fonts), **encoding_rs**
(alternative text encoding only if measured standards gaps justify
it), **Ada URL** (WHATWG URL parser used by Node.js — retained as an
alternative / differential-test reference; do not replace lexbor's URL
integration without evidence), **Dawn / wgpu** (WebGPU candidates, on
observed need). Security-support cadence and exact versions for these
are **not yet established**; that review happens when a record is
promoted toward adoption. Prefer the coherent framework dependency
over adding a specialist separately when the chosen framework already
incorporates an appropriate equivalent.

### Hosted browser engines — separate product decision

WebView2, CEF, and WinCairo are **not part of the current
implementation path** and are not component adoptions. Hosting a
complete engine is a product decision with its own terms, recorded
here only so the boundary is explicit: if a hosted mode were ever
introduced, it requires explicit user selection and **visible engine
identity** — no silent substitution, and no hosted-engine results in
NCT conformance/parity measurements. (WebView2 is the reasonable
Windows-first candidate if that day comes: Microsoft supports both an
evergreen runtime and a fixed-version distribution. That is a
strategic judgement, not a benchmark result.)

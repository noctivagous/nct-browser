# Existing components — the adopted foundations

- **Capability:** the browser's working foundation layer — JS
  execution, HTML/CSS parsing, painting, text shaping, networking.
- **Component adoption state:** **Adopted** (all entries).
- **Research reviewed:** 2026-12-05 (states as recorded in the
  programme record; per-component licence detail is recorded only as
  far as that record supports — gaps are marked *unrecorded* rather
  than filled in).

**The rule for this file:** these components are working. They are not
replaced without evidence of a deficiency — a replacement imposes
migration cost, reopens established behaviour, and adds moving parts.
Each entry names what the component does, where it enters (the seam),
and what NCT retains around it.

## JavaScriptCore (+ WTF, ICU)

- **Candidate/upstream:** JavaScriptCore, from WebKit (WinCairo
  lineage), compiled by NCT from source with the project's narrow
  module shim (`tools/javascriptcore/module-shim.patch`; the one JSC
  source change in the certified build adds
  `NCTJSCCreateRealmContext` — see `../source-map.md` §1).
  WTF and ICU come with it as required build dependencies.
- **Licence:** WebKit's LGPL/BSD mix applies to the JSC sources;
  file-level detail for the shipped configuration is *unrecorded* in
  the programme record and is revalidated before any distribution
  decision.
- **Maintenance status:** upstream WebKit; NCT tracks its own certified
  build, identified by SHA-256 (`EB2ABB0F…DB52` for the current
  certified DLL — see `../verification.md`). The DLL is git-ignored;
  the landed code requires the shim's export and fails loudly without
  it. Native certification gates (N1–N5) precede integrated gates.
- **Integration seam:** `JavaScriptCoreEngine.cs` behind the
  `IJsEngine` interface; realm construction through the shim entry
  point; NCT method-table hooks (module loader, promise-rejection
  tracker) on the `JSAPIGlobalObject`.
- **NCT-retained semantics:** everything about how JSC participates —
  realm construction and Window prototype establishment, wrapper/DOM
  identity, prototype descriptors and brand validation, the native
  lifetime rules (finalize on chain roots only, the live allocation
  record), task and microtask scheduling through the execution owner,
  resource policy, and document/generation lifetimes.
- **Named fallback:** SpiderMonkey is the designated fallback behind
  `IJsEngine` only; it is not an adopted component and no migration is
  planned. JSC has carried the programme and stays (user fixed point,
  2026-12-05).

## Lexbor

- **Candidate/upstream:** lexbor, bound via thin P/Invoke.
- **Licence:** *unrecorded* in the programme record (revalidate before
  adoption-sensitive decisions — it is already adopted, so this means:
  record it at the next licence pass).
- **Role:** HTML/CSS parsing, URL and encoding handling, and the
  selector machinery the bindings build on.
- **Integration seam:** the lexbor binding under the parsing layer;
  parsed output becomes the managed DOM data tree.
- **NCT-retained semantics:** the DOM itself (a data tree, never UI
  controls), cascade inputs, and all page-visible behaviour built over
  the parse.
- **Replacement note:** do **not** replace with html5ever — no evidence
  of deficiency; a Rust parser would add a toolchain and an FFI surface
  to duplicate a capability already supplied.

## Skia / SkiaSharp

- **Candidate/upstream:** Skia, via SkiaSharp.
- **Licence:** *unrecorded* in the programme record (same note as
  lexbor).
- **Role:** painting — laid-out boxes become pixels, including the
  visual-effects plan (filters, clips, masks).
- **Integration seam:** the browser rendering layer — the ordinary,
  snapshot, and indexed painters consume **committed generations**
  (never live document state) and draw through Skia.
- **NCT-retained semantics:** committed-state publication, the
  generation-bound effects plan, fragment indexing, hit attribution,
  and painter equivalence (an effect-bearing page renders bit-identical
  bitmaps from all three painters).
- **Replacement note:** do **not** replace with WebRender merely
  because another browser uses it — see the WebRender entry in
  `README.md` (Deferred alternative). Skia's own GPU capabilities are
  the first investigation for any future compositor/presentation need.
- **Open question recorded in `README.md`:** the exact image-format
  coverage of the current SkiaSharp native build has **not been
  audited** — that audit is the image-codecs index entry's first
  action.

## HarfBuzz / HarfBuzzSharp

- **Candidate/upstream:** HarfBuzz, via HarfBuzzSharp.
- **Licence:** *unrecorded* in the programme record (same note as
  lexbor).
- **Role:** text shaping and measurement.
- **Integration seam:** the text path feeding layout — measured text is
  a caller responsibility in the layout contract; HarfBuzz supplies
  the measurements.
- **NCT-retained semantics:** font selection and fallback policy,
  line-breaking decisions, and how measurements enter guideline layout.
- **Replacement note:** retain the existing path (FreeType / DirectWrite
  are alternatives only against a demonstrated gap in font
  functionality, per the sourcing research).

## .NET networking

- **Candidate/upstream:** .NET `SocketsHttpHandler`, under NCT's
  checked transport.
- **Licence:** .NET platform licensing (part of the SDK/runtime NCT
  already builds on).
- **Role:** fetching — HTTP, redirects, cookies, TLS.
- **Integration seam:** the checked transport —
  `FetchCheckedForContextAsync` → `PageFetcher.FetchCheckedAsync`,
  reached from the page only through `IPageNetworkBridge` (see
  `../source-map.md` §10).
- **NCT-retained semantics:** the entire policy layer — per-hop policy
  (capability ∧ scheme/mixed-content ∧ origin) re-run before every hop
  is sent, the private-network address gate, Subresource cookie
  handling, fail-closed denials delivered through the page task queue.
  This is a security boundary, not a transport detail.
- **Replacement note:** do **not** swap in another HTTP stack — the
  checked-transport behaviour is established and security-load-bearing.

## NCT's own: managed DOM + nct-layout-engine

Listed here so the boundary of "external" is explicit. These are not
components and have no adoption state:

- **Managed DOM** (`BrowserDocument`, the bindings in
  `DomBindings.cs`) — NCT's document model and WebIDL exposure.
- **nct-layout-engine** (submodule; cascade, box generation,
  guideline-based geometry) — NCT's layout engine. Engine changes land
  in the engine repo and are consumed through the submodule pin; the
  browser does not fork engine behaviour locally.

Everything else in this directory is measured against the line these
two draw: machinery beneath NCT's contracts may be adopted; the
contracts themselves are NCT's.

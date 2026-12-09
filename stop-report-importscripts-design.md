# Stop report — importScripts design (surface 4 of 5, DESIGN ONLY)

HEADs at stop: browser `8961dc5` / branch `candidate/workers-remainder`;
engine gitlink `52e6b15` / branch `candidate/workers-remainder`. No code
touched; two files written: `plans/importscripts-design.md` (the design) and
this report. No implementation, no Checks edits, no refresh, no publish.

## Recommendation in five lines

Block the worker thread on the fetch `Task` directly (option B):
`FetchWorkerScriptAsync` needs no special thread (§0 of the design proves
it), so no fetch thread or rendezvous is needed. Thread a host-provided
fetch delegate into `WorkerScope` at construction (dedicated realms have
`network: null` today) plus a per-scope import CTS cancelled by `Close()`.
Fetch→evaluate strictly per URL on the worker thread; propagate the
original thrown JS value; queue stall during import is spec-correct.

## Options killed and the axis that killed each

- C (pre-fetch/speculation): killed by the error-surface + coverage axes —
  arguments are runtime-computed so prefetch covers nothing in general, and
  caching changes fetch counts and risks module-style evaluate-once
  semantics. Admissible only as a later pinned optimisation, never the bridge.
- D (realm suspension): killed by the capability axis — the binding exposes
  only synchronous `JSEvaluateScript`; no suspend/resume exists in JSC C API
  or the custom shim, and the engine fence bars adding one.
- A (fetch thread + rendezvous) vs B: not dead, but strictly dominated —
  identical wait graphs and termination story with one extra thread hop and
  a rendezvous primitive to get wrong. B wins; A is the named fallback if a
  future transport ever completes onto the worker inbox (tripwire in §2).

## Defects found in the base stack (recorded, not fixed)

None blocking. Two observations: (1) `WorkerHostBridge.RunAsync`
(`BrowserPageView.cs:4451`) has no per-worker cancellation —
terminate-during-load abandons the fetch to `context.Token`; (2) `Close()`
blocks the page thread on the worker gate during long tasks — pre-existing
latency the §285 pins tolerate; the design's CTS keeps the new bridge from
lengthening it.

## Open question for the user

`TypeError` (pilot-uniform, recommended) vs spec's `NetworkError`
`DOMException` for import fetch refusals — one-line mapping change either
way; everything else is Kavi-settleable at implementation (MIME-parity
step check, SW-global wiring, load-path CTS unification).

# Web platform API compatibility programme

This is the inventory and implementation queue for browser APIs used by websites. It complements the [priority backlog](browser-priority-backlog.md), which sets the order across safety, responsiveness, rendering and platform work. Detailed module, scheduling and responsiveness work stays in [module scripts](javascript-module-scripts.md), [page work scheduler](page-work-scheduler.md) and [responsiveness](responsiveness.md). Unchecked tasks are not claims that a feature is absent.

Before each slice, inspect the current source, pinned engine, working trees, active JavaScriptCore rebuild and latest evidence. Record the implementation and its limits, the first causal site failure or controlled fixture, dependencies, lifecycle and security requirements, reference-browser behavior, regression results and remaining gaps. Mark capabilities present, partial or verified with supporting evidence. Preserve other ongoing changes.

## 0. Establish evidence and architecture

- [ ] Inventory existing JS bindings, DOM and event interfaces, host bridges, page lifecycle and native runtime capabilities. Record paths, supported behavior and gaps; reconcile older task lists with current code.
- [ ] Choose representative sites and controlled local applications; record source and build provenance, viewport, logs, first causal failures and resource conditions. Compare equivalent state with a reference browser.
- [ ] Define the ownership and lifetime of a page realm and its host services. Keep JavaScriptCore language and native module execution in the runtime; expose browser APIs through page-owned bindings in the same realm.
- [ ] Reconcile the existing event loop, scheduler and microtask checkpoints before adding APIs. Define ordering, cancellation, exception handling, navigation replacement and shutdown across callbacks.
- [ ] Record decisions that change boundaries, ownership or contracts in [architecture](../docs/ARCHITECTURE.md); identify whether each slice needs an architecture decision before implementation. Do not add a new subsystem without demonstrated need.

## 1. Window and basic utilities

- [ ] Investigate Tom's Hardware's observed `self`, `atob`, `Element`, `performance.mark` and secure-crypto failures in causal order. Reproduce each against the current build; distinguish primary failures from downstream exceptions.
- [ ] Implement and verify `window`, `self`, `globalThis` and related global identity and property behavior for a page realm.
- [ ] Implement and verify `atob` and `btoa`, including byte-string rules, invalid input and errors; audit text encoding and decoding needs separately.
- [ ] Provide `crypto.getRandomValues()` and `crypto.randomUUID()` through a secure operating-system random source, with type, size and secure-context behavior verified. Never substitute `Math.random()`.
- [ ] Extend `performance` with the timing and mark/measure operations needed by observed sites, including bounded entry storage and time origins.
- [ ] Audit timers, cancellation and `requestAnimationFrame` ordering and throttling against the existing scheduler, page visibility and navigation teardown.

## 2. DOM, interfaces and events

- [ ] Audit and implement the `EventTarget`, `Node`, `Element`, `HTMLElement`, `Document` and relevant event interface hierarchy. Preserve wrapper identity, prototype relationships, `instanceof` and cross-realm rules.
- [ ] Expand document and element creation, lookup, selectors, attributes, collections, tree mutations and common convenience methods based on reduced failures. Cover live versus snapshot collections and detached nodes.
- [ ] Verify event creation, propagation, capture and bubbling, listener options, cancellation, focus, input and exception behavior. Cover reentrancy and teardown.
- [ ] Reconcile MutationObserver behavior with the mutation journal and microtask ordering; cover records, subtree options, batching and disconnect.

## 3. Navigation, URLs and application state

- [ ] Audit location, URL and URLSearchParams behavior and implement demonstrated gaps, including encoding, relative resolution, fragments and origin rules.
- [ ] Implement page-visible history and session-history state: `pushState`, `replaceState`, back/forward, `popstate`, hash navigation and navigation replacement. Define browsing-context ownership and state cloning.
- [ ] Verify localStorage, sessionStorage and storage events across origins and views, including persistence, quota, privacy and page teardown.

## 4. Networking and data

- [ ] Audit Fetch, Request, Response, Headers, body consumption, credentials, CORS, redirects and AbortSignal against current code and controlled multi-origin cases. Verify each redirect hop and response exposure.
- [ ] Add demonstrated XMLHttpRequest behavior with event ordering, abort, response types, credentials and the same network policy boundaries.
- [ ] Stage Blob, File, FormData, ArrayBuffer and text encoding support needed by requests and responses; specify ownership, limits and conversion rules.
- [ ] Preserve private-network checks, origin isolation, cookie policy, resource limits and cancellation across all transports. Test allowed and denied cases without weakening existing gates.

## 5. Script lifecycle and scheduling

- [ ] Verify classic, async, defer and native module fetch/evaluation ordering, readiness events, dynamic insertion and errors. Track module graph and redirect work in [module scripts](javascript-module-scripts.md).
- [ ] Make long waits and active script execution observable and cancellable where supported; investigate interruption and renderer process isolation for non-cooperative scripts. Track observed stalls in [responsiveness](responsiveness.md).
- [ ] Verify task and microtask ordering across promises, timers, observers, networking and lifecycle events with navigation replacement and page teardown.

## 6. Layout-aware APIs

- [ ] Audit geometry, `getBoundingClientRect`, computed style, viewport, scrolling and `matchMedia` against coherent layout snapshots and observed application needs.
- [ ] Implement ResizeObserver and IntersectionObserver in measured slices, with correct delivery timing, invalidation, batching and teardown.
- [ ] Prevent uncontrolled repeated layout from API reads; define ownership, snapshot validity and safe fallback through the existing page work model.

## 7. Frames and messaging

- [ ] Reconcile the existing iframe pilot with browsing-context ownership, same-origin and cross-origin isolation, sandboxing, navigation, resource limits and teardown.
- [ ] Stage `frames`, `parent`, `contentWindow`, `contentDocument` and `postMessage` with origin checks, structured cloning and correct event delivery. Use controlled same-origin and cross-origin fixtures.
- [ ] Align frame authority and lifecycle with the renderer process-isolation design before exposing cross-origin access.

## 8. Components and background work

- [ ] Audit custom elements and Shadow DOM needs, then stage registration, upgrade, lifecycle, slots, style and event boundaries, focus and accessibility.
- [ ] Define and pilot dedicated workers with separate realms, origin policy, structured messaging, scheduling, termination and resource limits; stage module workers separately.

## 9. Rich content and offline applications

- [ ] Audit Canvas 2D and prioritize missing operations, backing-store lifetime, origin cleanliness and readback limits from real fixtures.
- [ ] Scope media playback, codecs and controls separately from streaming, Media Source Extensions and protected media.
- [ ] Prioritize WebSockets, IndexedDB, service workers and caching against site evidence; define origin, persistence, quota, permissions and lifecycle before exposing each capability.

## Per-slice completion

- [ ] Record the standard, source/build revisions, current support, causal failure and a reduced reproducible case.
- [ ] Define ownership, lifetime, cancellation, event ordering, security, limits and whether the change needs an architecture decision.
- [ ] Verify normal, failure and teardown behavior with focused regressions, relevant WPT where practical and a reference browser. Record commands, skipped cases and actual results.
- [ ] Re-run the affected site and report newly exposed failures without claiming full compatibility from a single page or screenshot. Update this inventory and relevant detailed lists.

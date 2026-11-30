# Web IDL binding plan

## Purpose

Reduce repetitive JavaScript binding work while retaining standards-defined behavior. Web IDL describes interfaces and binding rules; it does not implement API algorithms, security, scheduling, or platform capabilities. Use specification IDL as the source of truth and MDN as a discovery and documentation index.

## Architecture

Parse versioned Web IDL into an intermediate representation, then generate interface metadata and JavaScript-engine adapter stubs. Handwritten Web API implementations invoke host-neutral `Nct.Platform` capabilities and enforce web semantics. Keep JavaScriptCore-specific registration and lifetime management behind an engine adapter so other engines remain possible.

Generate constructor and prototype registration, member descriptors, argument conversion and overload dispatch, dictionaries and enums, exception translation, and promise/callback plumbing incrementally. Explicitly track unsupported IDL constructs; fail generation rather than silently producing incorrect bindings. Preserve wrapper identity and define garbage collection, reentrancy, realm ownership, and navigation teardown.

## Pilot

1. Inventory the actual JavaScriptCore bridge and DOM bindings in this repository, including tests and ownership.
2. Choose one narrowly scoped interface family, such as AbortController/AbortSignal or an EventTarget subset; confirm its dependencies and IDL features.
3. Implement a small IDL parser or integrate a maintained parser after evaluating licensing and compatibility. Pin sources and versions.
4. Generate registration and conversions for the pilot; implement its actual semantics manually over platform primitives.
5. Test JS-visible prototypes, descriptors, conversions, errors, wrapper identity, asynchronous scheduling and teardown. Add selected Web Platform Tests.
6. Expand only after the pilot establishes the API boundary and test harness.

## Coverage and policy

Maintain a catalog by interface and member: specification/IDL version, contexts exposed, required capability, status (not exposed, experimental, partial, tested), and tests. Do not expose generated stubs as implemented APIs. Check secure contexts, origins, permissions and user activation in the web-facing layer. DOM event propagation and browser event-loop semantics belong to that layer, not a generic event bus.

References: [Web IDL](https://webidl.spec.whatwg.org/), [Web Platform Tests](https://web-platform-tests.org/), [MDN Web APIs](https://developer.mozilla.org/en-US/docs/Web/API).

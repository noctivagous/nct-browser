# NCT platform package plan

## Goal

Create optional, reusable host-neutral capabilities for browsers, GUI applications, and other NCT software. Separate general capabilities from browser standards and security policy. This is a proposal, not a claim that the modules or Web APIs already exist.

## Proposed boundaries

- `Nct.Layout`: guideline geometry, scaffolds, and optional generic tree. Its existing browser formatting layer continues to serve the browser until an explicit extraction decision.
- `Nct.Platform`: optional contracts and implementations for events, scheduling, cancellation, networking, byte streams, storage, files, graphics, input and media. Host adapters provide platform-specific services.
- `Nct.WebPlatform`: browser-facing interfaces and behavior, Web IDL bindings, origin and permission policy, and event-loop semantics. It consumes Nct.Platform rather than putting web concepts in the geometry kernel.
- `nct-browser`: composition, navigation, native parser and JS bindings, shaping, paint and application shell.

Start with namespaces or local projects and separate packages or repositories when ownership and distribution justify it. Preserve the existing layout-engine submodule and avoid circular dependencies.

## Capability families

| General capability | Web-facing examples | Other consumers |
| --- | --- | --- |
| Event dispatch and cancellation | EventTarget, AbortSignal; DOM propagation requires separate rules | GUI controls and application services |
| Scheduler, clocks and cancellation | Timers, animation callbacks, task/microtask coordination | Animation and background work |
| HTTP and byte streams | Fetch and web streams, with browser policy | API clients and downloaders |
| Storage and files | localStorage, IndexedDB, File APIs | Settings and document editors |
| Graphics, text and input | Canvas, image and input APIs | GUI builder and design tools |
| Audio and media | Web Audio and media APIs | Audio and timeline applications |

These are not automatic one-to-one wrappers: IndexedDB transactions, Fetch security, DOM events and other standards require dedicated web behavior. Prefer maintained libraries behind adapters when their licenses and behavior are suitable.

## Order of work

1. Inventory nct-browser source and tests: JS bridge, event dispatch, fetch, resource loading, lifecycle, and native dependencies. Identify proven extraction candidates and reconcile documentation with code.
2. Define capability registration, host context, lifecycle, cancellation and explicit unavailable behavior.
3. Pilot generic events and cancellation plus one Web IDL-generated binding; verify ordering, errors, wrapper identity and disposal.
4. Add scheduling, task and microtask integration, then URL and byte-resource services.
5. Build Fetch and storage adapters with origin isolation and permissions before exposing them to untrusted pages.
6. Add graphics, input and media contracts based on actual host needs. Device APIs, workers, service workers, WebGPU and advanced media remain later work.

## Browser-wide requirements

The web layer owns execution contexts, origins, secure-context checks, user activation, permissions, DOM event propagation and cancellation at navigation. Do not treat `HttpClient` or a general event bus as implementing these rules. Define process isolation and untrusted-content resource limits separately from feature support.

Maintain an API coverage catalog by member with spec, context, host capability, support status and tests. Use focused .NET tests, JavaScript integration tests and selected Web Platform Tests. Consult [Web IDL](https://webidl.spec.whatwg.org/) and [Web Platform Tests](https://web-platform-tests.org/); see [the Web IDL plan](web-idl-bindings.md).

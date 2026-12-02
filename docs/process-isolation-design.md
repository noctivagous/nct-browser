# Process isolation — design

Status: DESIGN ONLY (P1, 2026-12-02). Nothing in this document is
implemented. The current build is a single process and must never
be described as sandboxed; docs/PRIVILEGE-BOUNDARY.md remains the
authority on what exists today. This design exists so that a later
split has its authority, lifetime, crash and limit contracts
decided before code moves — the backlog's condition for ever
claiming a sandbox.

## Current shape (what would move)

One process hosts everything: the MAUI shell (App, UI thread),
`BrowserPageView` and its `PageContext` pipeline (Rendering:
fetch → parse → style → layout → paint → script), the
JavaScriptCore realm per page context, the cookie jar and storage
(Core), and the opt-in debug server (App). A page's script runs in
the shell's process with the shell's privileges; the mitigations
that exist are policy checks inside that process (capabilities,
the private-network gate, CORS, SameSite), not isolation.

## The split

- **Shell process** — owns the window and navigation UI, history,
  the debug server, session state worth surviving a renderer
  (history stack, storage, the cookie jar), and all policy state
  (capabilities, overrides). It never parses page content.
- **Renderer process** — owns one `BrowserPageView` pipeline:
  page contexts and their generations, the JS realm, layout and
  paint into a shared surface the shell presents. It holds no UI,
  no history, no persistence of its own.

Phase 1 is ONE renderer per window. Per-site renderers are a
later, evidence-gated step (memory cost per process is real; site
isolation buys nothing until the basic boundary holds).

## IPC contract

Messages are data, never handles or delegates:

- Shell → renderer: navigate (URL, initiator kind), input events
  (pointer/keyboard/scroll, in page coordinates), viewport/size
  changes, find/select commands, shutdown.
- Renderer → shell: frame published (surface id + content size +
  generation), title/URL/status changes, script-initiated
  navigation REQUESTS (the shell applies the user/script policy
  distinction and the address gate verdict is enforced in the
  renderer transport as today — the shell's role is the
  navigation decision for target=_blank/window.open class
  requests), crashed/exited notifications with the last
  generation's diagnostics.

The transport is a named pipe with length-prefixed messages and a
versioned schema; either side rejects unknown versions by
refusing the connection, not by guessing.

## Authority

- The renderer gets no filesystem access by design of its own
  code paths (its pipeline reads only fetched bytes and bundled
  assets); OS-level restriction (a Windows job object with the
  renderer in a restricted token / AppContainer) is the phase-2
  hardening step and is called out as separate work — the process
  split alone is a crash boundary, not yet a security sandbox,
  and the documents must keep saying so until the OS restriction
  lands and is probe-verified.
- Network: phase 1 keeps the checked transport in the renderer
  (the policy code — gate, CORS, SameSite — is shared and already
  tested there); the shell owns the policy INPUTS (capability
  grants, the private-network override, which stays shell-logged).
  Brokered fetch through the shell is a phase-2 option, decided
  by whether the OS-restriction step needs it, not by taste.
- The debug server stays in the shell and talks to the renderer
  through the same IPC state reports; its loopback+token boundary
  is unchanged.

## Lifetime and crash behavior

- The shell spawns the renderer per window and owns its handle.
- Renderer exit (crash or kill) never takes the shell down: the
  page area shows a crashed-page state with the last published
  URL; one automatic restart re-navigates to that URL; a second
  crash within a short window stops the auto-restart and waits
  for the user. Diagnostics (the renderer's debug-log tail and
  the last generation's trace) are preserved shell-side for the
  Activity drawer.
- Navigation generations remain renderer-internal; the shell
  tracks only the current navigation id so stale frame reports
  from a dying renderer are dropped, mirroring the in-process
  generation discipline.

## Resource limits

- The renderer runs in a Windows job object: committed-memory
  cap and CPU rate cap, values to be set from the P5 baseline
  measurements rather than invented here.
- Existing in-process budgets carry over unchanged: scheduler
  fetch fan-out, image decode caps, redirect limits. A renderer
  that exceeds its memory cap is killed by the job object and
  handled as a crash (above).

## Phasing

1. This design.
2. An IPC seam behind the existing BrowserPageView surface, in
   process: the shell talks to the view only through the message
   shapes above, proving the contract without a process.
3. The process split (crash boundary), verified by kill tests.
4. OS-level restriction + probe verification; only after this
   step may any document call the renderer sandboxed.
5. Per-site renderers, only with measurements justifying them.

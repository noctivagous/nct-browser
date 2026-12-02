# Accessibility and platform proof (controls programme, slice 4)

What actually reaches the platform, measured on the rig
(2026-12-01), as opposed to what the internal snapshots hold.
Three parts: the Windows accessibility (UIA) audit, the OS file
picker end-to-end, and the IME candidate-window session.

## UIA audit — page content reaches nothing

Method: the running app (Debug build) was walked with
UIAutomation's ControlView while a page full of controls
(controls.html, 69 fragments) was displayed.

Findings:

- The app's own chrome is exposed normally: window controls
  (Minimize/Maximize/Close), the title, the toolbar buttons
  (Go/Debug/Activity/About named from their text), and the address
  entry (its UIA name is its current text, i.e. the URL).
- The Back and Forward buttons exposed their raw arrow glyphs as
  their UIA names. Fixed in this slice with semantic descriptions;
  a re-dump shows `Back` and `Forward`.
- **The web page surface is a single unnamed Pane with no
  children.** No role, name, value, state, focus or grouping of
  any page control reaches UIA. A screen reader sees the browser
  chrome and an opaque rectangle where the page is.
- The page's keyboard focus likewise has no UIA representation:
  the system focused element during the audit was not any page
  control.
- What exists but is not bridged: the host's control snapshot
  (`GetControls`, the debug server's `/controls`) already computes
  per-control role, accessible name (aria-labelledby > aria-label
  > associated labels > fallbacks), value, checked/selected state,
  disabled and focus, and fieldset grouping is derivable from the
  document (slice 3). None of it is wired to a UIA provider.
  Exposing it needs a real provider implementation for the drawn
  surface (fragment-based elements with patterns) — a project of
  its own, not attempted here; this audit is its evidence base.

## File picker — passed end to end, and it caught a real bug

Method: a page with a file input and a multipart form posting to
a recording server on the rig. The running app was driven with
real input: the file control was clicked (the shell's tap handler
opens the platform picker), the genuine Windows Open dialog was
filled with `C:\dev\pickme.bin` (288 bytes: a marker line, all
256 byte values, a trailer) and confirmed, then the form was
submitted.

- The control's value became `C:\fakepath\pickme.bin`, the
  standard masked path.
- The first submission attempt **failed**: the navigation log
  showed the POST dying in the HTTP layer — "The format of value
  'multipart/form-data; boundary=…' is invalid." The fetcher built
  the Content-Type with the `MediaTypeHeaderValue` constructor,
  which accepts a bare media type only, so **every multipart
  submission was broken** (urlencoded forms, which the automated
  checks exercise, were unaffected — that is why nothing had
  caught it). Fixed by parsing the header value, in all three
  construction sites.
- Checks §39 now covers the layer the fake fetcher cannot see: a
  multipart submission through the real fetcher to a loopback
  server, asserting the boundary header, the file name and the
  exact bytes in the received body.
- Re-run after the fix: the server received a 480-byte multipart
  body with the boundary header, the file name, and the chosen
  file's exact 288 bytes verbatim.

## IME candidate session — BLOCKED (rig has no candidate IME)

The slice calls for a real candidate-window session: composition
with candidate selection, commit, cancellation, and focus changes
mid-composition, against the shell's native IME host (the hidden
edit control the OS composes into).

The rig's installed input methods are exactly two keyboard
layouts — US English and Russian — neither of which has a
candidate window or composition UI. A candidate session cannot
be run, and per the slice's rule it is recorded as **blocked**,
not passed:

- Unblock: install a language with a candidate-window IME on the
  rig (for example Chinese (Simplified) with Microsoft Pinyin)
  in Windows Settings. That is a system change for the user to
  make or approve; it may need a sign-out to register fully.
- Once installed, the session to run is: focus a text input,
  compose a multi-candidate string, select a non-first candidate,
  commit; compose again and cancel with Escape; change focus
  mid-composition and record what commits. The host mechanics
  (composition text mirroring into the page control) exist from
  the earlier IME-host work; only the candidate-window behaviors
  are unproven.

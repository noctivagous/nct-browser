# Fix report 4e: the two stacked product defects behind section-286 statement 2

## HEADs

- HEAD before the fix: f3ceff0c1778567a0935904c0ea8335ab817cfdb (Fix Batch 4d).
- HEAD after the fix: one commit on top of f3ceff0 (post-commit hash
  recorded after the push; embedding it here would stale on amend).
- Worktree C:\dev\nct-fix-sw stayed detached for the whole batch; the
  branch candidate/service-workers was not checked out here and main was
  never touched. No rebase: the tree stays on the stacked base
  (candidate/workers-pilot at b7977dc, engine submodule at 52e6b15).

## The two defects (the only source changes)

Both fixes are confined to product code. No Checks pin moved: the
fixture and every expectation stand as they are.

### Defect 1: document.title not implemented for live Documents

File: src\Nct.Browser.Core\JavaScript\DomBindings.cs.

The live Document carried no title accessor anywhere: DocumentValues()
listed nodeType, fonts, doctype, compatMode, URL, location,
documentElement, body, head, scripts, all, readyState,
visibilityState, cookie, implementation, ownerDocument -- no title.
Only the detached-document class registered one
(DetachedDocumentValues(), ("title", getDetachedTitle,
setDetachedTitle, 0)).

Fix, mirroring the detached semantics on the live state:

- Callback fields getTitle/setTitle beside getHead (line ~896).
- Registration ("title", getTitle, setTitle, 0) in DocumentValues(),
  beside ("head", ...) -- where the surrounding live-Document
  accessors of its kind live.
- A LiveTitleElement helper resolving the live document's first
  title element under head (the live head lookup is the same
  Descendants(DocumentNode) search GetHead uses); the getter
  concatenates descendant text nodes and returns "" when there is
  no title element; the setter replaces the title text, creating
  and inserting a title element under head when absent, and is a
  no-op success when there is no head element, per spec. The
  setter needs no SetSubtreeDocumentKey call: that bookkeeping
  belongs to detached states, and no other live creation path
  (e.g. CallCreateElement) performs it.

### Defect 2: NavigateAsync bypasses service-worker navigation interception

File: src\Nct.Browser.Rendering\BrowserPageView.cs.

NavigateAsync fetched straight through the plain transport
(fetcher.FetchAsync) with no registry consult; ReloadAsync shared
the shape. Interception existed only on the script-initiated path
(FetchScriptNavigationAsync).

Fix:

- NavigateAsync now snapshots the current page context under the
  gate lock (the page being navigated away from) and fetches
  through a new FetchUserNavigationAsync stage.
- FetchUserNavigationAsync performs the same registry consult as
  the script path: the client URL is the current page's URL; with
  no current page (the initial navigation) there is no client URL
  and no consult happens; only http/https targets consult. On an
  interception result the FetchedPage is built from the snapshot
  exactly as FetchScriptNavigationAsync builds it (status, content
  type, character set, bytes). When no handler matches, or the
  handler does not respond, the navigation falls through to the
  PLAIN transport (fetcher.FetchAsync) unchanged -- the fall-through
  is NOT FetchCheckedAsync, and the checked-transport policy of
  the script path does not leak into this one, so the user
  navigation keeps its capability exemption by design.
- ReloadAsync shares the fetch stage: the current page's URL is
  both the client URL and the target (named here as required).

## Verification figures

- Checks build: exit 0, 0 errors. Natives: JavaScriptCore.dll SHA-256
  verified as
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  by direct hash of
  src\Nct.Browser.Core\JavaScript\native\win-x64\JavaScriptCore.dll.
  No native was copied or replaced.
- Checks run: 3,874 ok lines ("^ok: "), 1 CHECK FAILED (statement 7
  of the 17, below). No hazard signatures (no "Collection was
  modified", no early-suite stall, no storage-interop AV); the run
  reached section 286 and aborted at the failed assertion, so no
  re-run was warranted.
- Section 285: 29/29 green, EXECUTED (not skipped).
- Section 286: pins 1-22 green, statements 1-6 of the 17 green (see
  below). The run never reached statements 8-17.
- ParityChecks: build exit 0, run exit 0. Engine untouched; regression
  gate only.
- Kevlar: scratch copy at %TEMP%\bb-replay-4e of the canonical harness
  with project references rewritten to C:\dev\nct-fix-sw; the copy's
  Program.cs SHA-256 equals the canonical C:\dev\bb-replay\Program.cs
  (5129A42428F7ACAEC5AB486DBA3D00C647709D92257A3BBA02F35F1842EFFC62)
  and the canonical tree is unmodified. Build exit 0 (0 errors; only
  the pre-existing NU1510 CodePages notice), run exit 0, 0 diagnostics
  ("[replay] pass done, 0 diagnostics"; settled els 1315, the
  candidate-base count).

## Section-286 statements 2-17: 2-6 green, 7 as-found, 8-17 not executed

2. "navigation interception with a synthesised response" -- GREEN:
   after NavigateAsync to /nav/synth, document.title reads "sw-nav"
   (the intercepted, synthesised document). Both defects verified
   fixed by this pin.
3. "navigation fall-through: the unhandled navigation renders the
   network page" -- GREEN: document.title reads "real-nav".
4. "a cross-origin registration rejects with SecurityError before any
   fetch" -- GREEN.
5. "a broken worker script rejects registration" -- GREEN.
6. "a worker script refused by the MIME gate rejects registration and
   never executes" -- GREEN (saw:
   TypeError:Worker script MIME type 'text/plain' is not a JavaScript
   MIME type).
7. "a scope wider than the script directory rejects without a
   Service-Worker-Allowed header" -- FAILED AS FOUND: CHECK FAILED
   at Program.cs line 21013, expecting "SecurityError" from
   register('/a-sw.js', { scope: '/' }). The pin carries no saw-value
   interpolation, so the recorded actual is unrecorded beyond
   "not SecurityError". The suite aborted there; statements 8-17
   never executed. This failure is outside both defects' behaviour
   (see the stop-rule note below) and was NOT fixed by this batch.
8. "update with identical bytes resolves the same registration" --
   NOT EXECUTED.
9. "identical bytes install no new version (no updatefound)" --
   NOT EXECUTED.
10. "the first version intercepts with its own state" -- NOT EXECUTED.
11. "the stub script changes bytes (flip control)" -- NOT EXECUTED.
12. "update with changed bytes reinstalls and resolves" -- NOT EXECUTED.
13. "the new version fires updatefound on the registration" --
    NOT EXECUTED.
14. "the new version intercepts (old realm disposed)" -- NOT EXECUTED.
15. "unregister answers true once, then false" -- NOT EXECUTED.
16. "unregister stops interception (fall-through equality with the
    no-worker path)" -- NOT EXECUTED.
17. "five realms tracked (/a, /wait, /async, /nf, /nav; failed and
    replaced versions leave none)" -- NOT EXECUTED.

A fully green run would read 3,885 ok / 0 CHECK FAILED; this tree
stands at 3,874 ok / 1 CHECK FAILED. Section 286 does NOT yet run
green end-to-end, so the Workers Remainder Step 0 re-run is not yet
triggered and the service-workers integration precondition is not
yet cleared.

## Push

- Commit: src\Nct.Browser.Core\JavaScript\DomBindings.cs,
  src\Nct.Browser.Rendering\BrowserPageView.cs and fix-report-4e.md
  only, staged by name.
- Push: git push agent HEAD:candidate/service-workers.
- ls-remote after push: <value recorded in the session handoff after the push, Batch 4d precedent>.

## Document members noticed-but-unfixed

None. No other unimplemented Document member was encountered while
implementing or verifying the title accessor; per the brief no
further audit was undertaken.

## Stop-rule question produced

One, as found: statement 7 of the 17, "a scope wider than the
script directory rejects without a Service-Worker-Allowed header"
(Program.cs line 21013, expected "SecurityError"). Whether the
scope validation or the fixture expectation is at fault is NOT
established by this evidence; it needs its own diagnosis
(product vs fixture) before any further batch is scoped.

Why this stops at the boundary instead of counting as one of the
two defects' own behaviour: statement 7 exercises the registration
scope-validation path (ServiceWorkerRegistry.RegisterAsync via the
script bridge), which neither fix touches. The Defect 2 fix only
adds a consult to the NavigateAsync/ReloadAsync fetch stage, and
the single user navigation preceding statement 7 (NavigateAsync to
"/" with the /nav/real page current) matches no active handler
scope (/a/, /wait/, /async/, /nf/, /nav/ -- none covers "/"), so it
takes the unchanged plain transport and loads the identical page
the old code loaded. The Defect 1 fix only adds the title accessor
the register path never reads. The state entering statement 7 is
exactly the fixture-intended state (the statement-2/3 navigations
now behave as the fixture was written to expect). No other
question.

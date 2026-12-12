# Workers remainder integration

The net remainder `bb1edde..4a233ce` was ported onto `e78988f` and integrated with main `1a577063cdb91a7cf76b6788793fac1e95dc2289` (front-info and certified-native staging retained). The engine remains `0c24ae9b626dffeba23c0095b9c134428cee7820`. Historical candidate checklist numbers are local to that work; their integration mapping is:

| Candidate | Integration | Surface |
| --- | --- | --- |
| 287 | 301 | Cache Storage |
| 288 | 302 | Service-worker lifecycle |
| 289 | 303 | Message ports and structured clone |
| 290 | 304 | Worker-realm fetch |
| 291 | 305 | importScripts |

Existing section 289 worker checks were updated where the new clone and importScripts behavior supersedes earlier fail-closed expectations. The port retains the landed Fetch, CORS, media, iframe and blob integration. Worker request headers delegate to the shared value-aware Fetch rules.

## Navigation investigation

The isolated probe in `tools/service-worker-navigation-probe` registers a worker and exercises first navigation, direct request forwarding, and repeated navigation. On both the landed base and the port, the first navigation through a handler fetching `/upstream` succeeds, including a delayed response; synthetic navigation, subresource and cache-miss controls also succeeded. The repeat mode succeeds once and then exits with `0xE0434352` before the second upstream request. This is not the 30-second probe timeout.

A temporary diagnostic around `PageNetworkBridge.Fetch` established that the second fetch throws `ObjectDisposedException: The CancellationTokenSource has been disposed` at `PageContext.Token`: `CreateRealmAsync` captures the registration page's network bridge, the worker survives navigation, and the page's teardown disposes that cancellation source. The exception crosses the worker's native callback. The diagnostic was removed after recording the stack. `ImportScriptFetcher` also captures that page context, so service-worker network and import lifetimes require a dedicated follow-up; this integration does not claim to fix repeat navigation. The original base and port probe logs are retained under `C:\dev\nct-workers-evidence`; the diagnostic output is in its `final-integration` directory.

A separate defect caused `fetch(event.request)` to stringify a plain object as `[object Object]`. Fetch events now carry the worker Request wrapper with URL, method, mode and headers, allowing fetch and cache matching to recognize the input. The Request and its headers use the existing worker host-object lifetime. Section 300 adds independent subresource and first-navigation checks, including header and mode preservation. This does not resolve the disposed-page bridge issue above.

## Verification

- The full port at `b1a2710` built and passed Checks with 8,684 `ok:` lines, no `CHECK FAILED`, and section 301/302/303/304/305 counts 63/26/29/42/17. The renderer-process opt-in was skipped. That run predates the later request-forwarding correction and main merge.
- Engine ParityChecks exited 0. The final-source isolated direct navigation and subresource probes exited 0 and reached the original request URL.
- The canonical `bb-replay/Program.cs` SHA-256 was `5129A42428F7ACAEC5AB486DBA3D00C647709D92257A3BBA02F35F1842EFFC62`. Against `C:\dev\baseboot-capture\kevlar`, the final-source replay exited 0, produced zero diagnostics and settled at 1,318 elements, 40 scripts, 1024x768, matching the base replay. The earlier restricted-network replay settled at 1,317 elements and 0x0; it is retained but is not the matching comparison.
- One final-source Checks attempt aborted in an unrelated concurrent paint fixture with `InvalidOperationException` (collection modified) and process exit `0xC0000005`; its log is retained. A subsequent attempt passed that fixture but was interrupted before completion. A later run passed both new section 300 checks but failed the section 303 two-reply assertion: the helper could return on the first reply even though either reply may arrive first; the log did not capture the observed partial value, so a missing reply cannot be excluded. The assertion now waits for both independent replies before comparing their values. A further run deadlocked during section 302. A live process dump showed `TryGetHandler` holding the registry gate while waiting for the realm lock, while `skipWaiting` held the realm lock and waited for the registry gate. The process was terminated after the dump; fetch handler lookup now checks the realm outside the registry gate and revalidates the active version under the gate. This addresses the observed lock inversion; it is not a claim that every registry locking path has been audited. The first run after that fix stopped at a section 274 overflow-paint assertion, which had passed in the earlier runs; its log is retained. The final Checks run exited 0 with 8,686 `ok:` lines and no failures; sections 301/302/303/304/305 had 63/26/29/42/17 checks. The section 300 direct-request checks, the section 302 self-skip transition and the section 303 two-reply check passed. Renderer-process section 292 was skipped because its opt-in was off. Logs, exit codes and the hang dump are in `C:\dev\nct-workers-evidence\final-integration`.

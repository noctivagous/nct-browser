# Workers pilot — live-smoke fixture

Serve this directory over HTTP and load `smoke-page.html` in the
built browser (Debug snapshot via `tools/launch-debug.ps1` once a
`candidate/workers-pilot` build exists where native engines load).
The page constructs a dedicated worker from `/echo-worker.js`, posts
`smoke-hi`, and records the transformed reply.

Expected: `window.__smoke === 'echo:smoke-hi|message'` and the page
text becomes `echo:smoke-hi`. The worker is terminated by the page
after the reply; navigating away must drop the realm
(`ActiveWorkerCount` back to 0, as Checks §285 pins deterministically).

This fixture was NOT executed in the sandbox that built the pilot:
native engines (Lexbor/JavaScriptCore) are unavailable there, so §285
skips alongside every other native section. The executed end-to-end
evidence is the §285 stub-fetcher gate (same round-trip, ordering,
error, terminate and fetch-refusal pins through `MiniHttpServer`).

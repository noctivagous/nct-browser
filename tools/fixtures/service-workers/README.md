# Service workers pilot — live-smoke fixture

Serve this directory over HTTP and load `smoke-page.html` in the
built browser (Debug snapshot via `tools/launch-debug.ps1` once a
`candidate/service-workers` build exists where native engines load).
The page registers `/sw.js` at scope `/smoke/`, fetches `/smoke/data`,
and records the synthesised reply.

Expected: `window.__swsmoke === 'sw-smoke-ok|activated'` and the page
text becomes `sw-smoke-ok`.

This fixture was NOT executed in the sandbox that built the pilot:
native engines (Lexbor/JavaScriptCore) are unavailable there, so §286
skips alongside every other native section. The executed end-to-end
evidence is the §286 stub-fetcher gate (registration, lifecycle order
with waitUntil gating, navigation and page-fetch interception,
byte-compare update, unregister, POST bypass and refusal pins through
`MiniHttpServer`).

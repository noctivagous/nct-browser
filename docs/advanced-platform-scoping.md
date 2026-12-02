# Advanced platform scoping (Priority 8, 2026-12-02)

Scoping only — nothing in this document is implemented. Each
capability is scoped against a measured scenario, its
prerequisites in the earlier priorities, and the quotas,
permissions and lifecycle that must exist before it is exposed.
The priority programme's measured scenarios (Slashdot's script
chain, Tom's Hardware's cascade) were closed by P2/P4 work; no
scenario measured in this programme demands any capability
below, which is why this priority ends at scoping.

## Web Streams

**Scenario:** none measured yet. The trigger would be a page
whose behavior depends on incremental body delivery (a large
download rendered progressively, a streaming fetch consumer).

**Current shape:** fetch() responses are fully buffered —
FetchedPage carries one byte array, and the bridge completes
exactly once. A stream therefore needs a new transport contract,
not a binding tweak.

**Scope of a first slice:** a ReadableStream over the fetch
response body only. The bridge owns the transport read loop;
the bindings own the JS stream state. Delivery is pull-based:
the reader's pull() releases the next chunk from a bounded
queue (four chunks), which is the backpressure — the transport
does not read ahead of the queue. Cancellation flows from the
stream's cancel() and from the fetch AbortSignal (P3) to the
transport token. A transport error errors the stream; a
consumer error cancels the transport read. BYOB readers,
WritableStream and TransformStream are separate later slices.
Ownership/limits: one stream per response, owned by the page
context, torn down with it; the buffered path remains for
text()/json().

## Service workers and Cache APIs

**Scenario:** none measured. **Hard prerequisite:** the
dedicated-worker pilot (P7, defined but not built) — a service
worker is a worker realm with an install/activate/fetch
lifecycle, and there is no worker realm yet. Building service
workers before the worker pilot would invert the dependency.

**Scope when the prerequisite exists:** registration scoped to
an origin + path prefix; a persistent, origin-isolated
registration store (the WebStorage file pattern is the local
precedent); install/activate with atomic version swap and the
old worker draining before the new one controls pages; fetch
interception at the page-network bridge (the one seam every
page request already crosses); a Cache storage area per origin
under an explicit quota (a starting bound of 50 MB per origin,
LRU eviction, reported through diagnostics — never silent data
loss presented as success). Update checks on navigation, no
background periodic sync in the first slice. Permissions: none
beyond same-origin (service workers are an origin capability),
but the private-network gate and capability grants apply to
worker fetches exactly as to page fetches.

## Storage expansion (IndexedDB, OPFS)

**Scenario:** none measured. localStorage's 5M-character quota
and synchronous shape are the current ceiling.

**Scope:** IndexedDB is the named next step when a scenario
arrives: an origin-scoped store backed by a single file per
origin (SQLite via a maintained library is the candidate —
hand-rolling a B-tree store is exactly what the
solved-problem rule forbids), the same origin serialization as
WebStorage, a per-origin quota with the quota error surfaced
the way QuotaExceededError already is, and persistence beside
storage.json under the app's data directory. Eviction and
persistence guarantees must be designed before any
`navigator.storage.persist()` claim. OPFS follows IndexedDB,
not precedes it.

## Accessibility breadth

Scoped in the P6 record: page content has no platform
accessibility bridge. The first slice when prioritized is a
read-only UIA tree for the current page (roles and names from
the DOM and computed styles, focus tracking against the
existing control/focus state), verified with a real screen
reader before any interactive provider work.

## Graphics and media expansion

WebGL: the open question is host integration — a GL context
that shares the app's Skia surface without a second
compositor. No slice is scoped until that is answered on the
rig; WebGPU is out of scope entirely. Media: the P7 audit
stands (no codec pipeline); the prerequisite is a host media
adapter decision (OS media foundation vs a bundled library),
which is a product decision, not an engineering slice.

## Extraction evaluation

One extraction already exists and predates this programme: the
layout engine is its own repository and package, consumed by
the browser as a submodule — it had a second consumer (the
parity/shell-kit work) from the start. For everything else the
answer is no extraction now: the browser's Core and Rendering
layers have exactly one consumer (this browser), no
distribution requirement exists, and extracting them would add
package ceremony without an owner on the other side. The
trigger to revisit: a second consumer (another host embedding
the page pipeline) or a distribution requirement (shipping the
engine or pipeline separately from the app). Until then,
browser-local contracts stay browser-local, per the backlog's
placement rule.

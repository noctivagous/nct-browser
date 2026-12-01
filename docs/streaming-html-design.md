# Streaming HTML: design (not implemented)

Status: **design only.** This records how incremental fetch and
parsing would be added after the progressive-presentation contracts
(publication point, ownership, snapshot identity) — see
plans/progressive-presentation-and-ownership.md section 5. Nothing
here is built; the current pipeline still buffers the whole document
before parsing, so the earliest presentation point today is
"document fully received + styles", not "first chunk painted".

## Goal and non-goals

Goal: publish and paint a page from a prefix of its HTML while the
rest is still arriving, for the supported subset, with the same
generation/cancellation discipline as the rest of the pipeline.

Non-goals: full HTML5 tree-construction conformance, `document.write`,
incremental script execution interleaved at arbitrary byte
boundaries beyond the rules below, and any claim that a partial
frame is a conformance result.

## Fetch layer

`PageFetcher.FetchAsync` returns buffered bytes today. A streaming
variant returns the response stream (`HttpContent.ReadAsStreamAsync`)
after the same redirect handling: redirects are followed manually
per hop, and the checked transport's policy runs per hop before the
body streams — unchanged. The navigation's linked cancellation token
cancels the stream read; a read failure mid-stream is a
post-publication failure (below), not a navigation failure.

## Parser layer — the real gap

Lexbor itself supports chunked parsing
(`lxb_html_document_parse_chunk_begin` / `_process` / `_end`), but
our C shim exposes only whole-buffer parsing, and
`BrowserDocumentSlot.Load` imports the finished lexbor tree into a
`BrowserDocument` in one pass. Two import strategies were
considered:

1. **Re-import per chunk.** After each chunk, re-run the import over
   the grown tree. Simple, but node identity breaks: `BrowserDocument`
   node ids are assigned at import, and scripts, control states,
   collected resources and layout snapshots all key on those ids. A
   re-import would have to prove id stability (lexbor node pointers
   as the stable key, importing only new subtrees and re-parenting
   nothing already imported). This is the viable path, and the
   pointer-keyed incremental import is the piece of work that gates
   everything else.
2. **Import from a token stream of our own.** Bypasses lexbor's tree
   builder and its error recovery — rejected; tree construction is
   exactly the solved problem we port rather than rewrite.

Until (1) exists, "streaming" would be a fetch-side change with no
observable effect, so it is not worth doing alone.

## Rendering opportunities and the publication point

- A chunk boundary is a rendering opportunity only at a point where
  the partial tree is coherent (the parser's current insertion
  point is inside an open element — the partial document is still a
  valid tree, so any boundary works structurally).
- The initial presentation point stays "document prefix imported +
  the styles required by the initial-rendering policy". Stylesheets
  discovered in later chunks arrive after first paint and restyle
  through the existing StyleRevision mechanism — a visible restyle,
  accepted and documented for the subset (real browsers block first
  paint on head stylesheets; a streamed body sheet is the analogue
  of a late-discovered sheet).
- Publication uses the existing rule: only the latest generation
  publishes; a superseded stream is cancelled and its partial
  context disposed unpublished.

## Script and stylesheet ordering for the subset

- A classic external script is parser-blocking at its position:
  chunk processing pauses, the script is fetched (checked
  transport) and executed, then parsing resumes. Inline scripts
  execute when their end tag has been parsed. This matches the
  subset's current "scripts in document order" rule, moved earlier.
- Scripts therefore can observe a partial DOM. That is a deliberate,
  documented subset behaviour (it is also what real browsers do).
- `DOMContentLoaded` fires when the stream ends and parsing
  completes; `load` additionally follows the existing rule (it does
  not wait for images in this subset).

## Error handling

- Failure before the publication point: unchanged — the previous
  page stays displayed, the navigation throws.
- Failure after publication (stream reset, decode error): the
  partial page stays, a diagnostic is recorded, and the navigation
  completes as a partial load. This is a policy change from the
  buffered pipeline and must be surfaced in the status UI as such.
- Malformed HTML mid-stream: lexbor's recovery applies to the
  prefix as parsed; no additional policy.

## Fixtures required before implementation

Controlled streaming fixtures (the gated server extended to release
a document in chunks) that assert, per chunk: the observable DOM
prefix, script execution order relative to chunk boundaries, first
paint timing against the DSF-1 Chrome reference for the same gated
chunk schedule, and cancellation behaviour when a navigation is
replaced mid-stream. Document unsupported behaviour in the fixture
manifest rather than letting it fail silently.

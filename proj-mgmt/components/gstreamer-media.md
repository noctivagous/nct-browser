# GStreamer — media playback and MSE

- **Capability:** media playback machinery and Media Source Extensions
  beneath NCT's media APIs (HTMLMediaElement, MediaSource,
  SourceBuffer).
- **Candidate:** GStreamer, including its standalone MSE library.
- **Upstream:** https://gstreamer.freedesktop.org/ — canonical source,
  documentation, official Windows SDK binaries and deployment tooling.
- **Licence:** **LGPL core** — and a named trap: **individual
  plugins/dependencies carry their own licences**, which may differ
  from the core. The selected plugin set is part of the adoption
  decision, not an afterthought. (For contrast, FFmpeg's effective
  licence is likewise configuration-dependent — ordinary LGPL can
  become GPL with certain optional components enabled.)
- **Maintenance status:** active 1.x series (1.28 current per the
  research), documented long-standing 1.x API/ABI compatibility,
  official Windows support (research reviewed 2026-12-05).
- **Component adoption state:** **Preferred candidate** — first media
  spike.
- **Version and pin:** not selected; the exact compatible
  plugin/codec set is **not selected** either. Both are established at
  implementation opening.
- **Research reviewed:** 2026-12-05.

## Key research finding

From **GStreamer 1.24**, a **standalone MSE library** exists: its
`GstMseSrc` element connects media-source machinery to a playback
pipeline, letting an application implement Media Source Extensions
**without a complete browser engine**. WebKit's GStreamer ports are
extensive prior art for browser media objects, source buffers, track
handling, and the native pipeline. This is the finding that promotes
GStreamer to first-investigated media candidate: do not plan to write
NCT's own media buffering/decoding machinery until this library has
been evaluated.

**Unverified:** the GStreamer MSE library has **not** been built or
tested on the NCT Windows rig. Nothing in this record is rig evidence.

## Existing NCT subsystem

No media subsystem exists yet. The seam is designed against: the
checked transport (`../source-map.md` §10) for all resource supply;
the execution owner for delivery of playback notifications; committed
generations for any frame presentation into painting.

## Proposed integration seam

Between the GStreamer MSE implementation and NCT's managed browser
media objects. GStreamer runs the pipeline; NCT owns the web-facing
objects and every page-visible behaviour.

## API mapping

| NCT / media operation | GStreamer machinery |
|---|---|
| HTMLMediaElement playback | pipeline / playbin |
| Media data supplied by NCT | appsrc, or a controlled media-source adapter |
| Decoded video frames | appsink, or a compatible GPU-backed sink |
| Position | pipeline position queries |
| Duration / seeking | duration queries and seek operations |
| Track discovery | stream / caps information |
| MediaSource | GStreamer MSE media-source objects |
| SourceBuffer | GStreamer MSE source-buffer objects |
| Buffer append / remove | MSE library operations |
| Native playback notifications | bus messages, translated into generation-stamped browser tasks |

## Policy and security — the critical boundary

- **NCT fetches and authorizes every resource through its checked
  transport and supplies bytes or a controlled stream to the media
  backend.** GStreamer must **not** be handed an arbitrary
  page-supplied URL and left to fetch it with its internal network
  elements — that would bypass per-hop network policy, the
  private-network address gate, and origin handling.
- GStreamer threads must not invoke JSC or mutate the live DOM. Native
  notifications are translated into generation-stamped browser tasks
  delivered through the execution owner, so retired generations never
  receive them.
- Resource limits and input budgets for untrusted media are NCT's.

## NCT-retained semantics

The exposed MediaSource, SourceBuffer, and HTMLMediaElement objects;
event semantics; URL / object-URL handling; applicable load
obligations; generation retirement. A narrow P/Invoke boundary helps
ownership — it is **not** a security sandbox; native media parsing of
untrusted content is one of the drivers making longer-term
process-isolation design more important (recorded in the sourcing
research).

## ABI and build route

Established C API; official Windows SDK binaries. .NET route: the
existing C# bindings, or a thin P/Invoke adapter — open, decided at
the spike.

## First implementation slice

The first media spike: a minimal pipeline fed exclusively through
NCT's checked transport (appsrc path), one codec, play/pause/seek
against pipeline queries, bus notifications arriving as
generation-stamped tasks — then the MSE library seam
(MediaSource/SourceBuffer over `GstMseSrc`) as the second step. No
page URL is ever given to the pipeline.

## Acceptance fixtures (initial)

- Playback proceeds only for resources the checked transport supplied;
  a page-supplied URL reaches no GStreamer network element.
- Notifications from a retired generation are dropped, not delivered.
- Seek/position/duration agree with pipeline queries within the
  fixture's tolerance.
- The MSE seam: append/remove through the library is reflected in the
  managed SourceBuffer state.

## Alternatives — recorded here, not as separate files

Split these into their own records only if independent adoption
becomes realistic. **Do not integrate multiple media frameworks
simultaneously.**

- **FFmpeg** — demuxing/decoding alternative (C APIs). Licence is
  configuration-dependent (see above). FFmpeg alone does not solve
  browser media-element or MSE semantics.
- **Windows Media Foundation** — Windows-native alternative; its
  Source Reader supports decoded samples and hardware-accelerated
  decoding.
- **dav1d** — specialist AV1 decoder (BSD-2; VLC integration evidences
  embeddability).
- **mp4parse-rust** — specialist MP4/container metadata parsing
  (MPL 2.0; explicit C API, `mp4parse-capi`).
- **cubeb** — cross-platform audio device I/O (C API, Windows audio
  integration). Precise security-support cadence and release versions
  for mp4parse/cubeb are **not established**; that review happens at
  promotion toward adoption.

Investigate GStreamer first: it potentially covers more of the browser
media problem in one coherent library. If the chosen framework already
incorporates an appropriate decoder or audio backend, prefer the
coherent framework dependency over adding a specialist separately.

## Separate decision — protected media

**EME / DRM is not supplied by this adoption.** Content-decryption
modules, licensed decryption, codec patents, and platform security
requirements need distinct evaluation. Successful construction of
`ytd-player` is **not** evidence of successful video decoding, A/V
synchronisation, or protected-content playback.

## Open questions

- C# bindings vs thin P/Invoke adapter.
- The exact plugin/codec set (and its licence closure).
- GPU-backed sink vs appsink for frame presentation into the committed
  painting path.
- How MSE library state maps onto NCT's generation retirement in
  detail.

## References

Upstream links inline above; WebKit's GStreamer media implementation
is the standing design reference (see `README.md`, Reference sources).

# Media-surface checklist (spec-led)

Spec-first row list for the NCT Browser HTML media surface + MSE bridge.
Every row names the spec section it came from. Status values: `planned`
(not yet implemented), `real` (implemented per spec), `data`
(data-shaped placeholder), `named` (named placeholder only),
`deferred` (named in checklist, deliberately not built), `N/A`
(spec step unreachable behind the null backend).

Reference texts (fetched 2026-12-09, used instead of memory):
- WHATWG HTML Living Standard `multipage/media.html` (sections 4.8.8-4.8.11)
- W3C Media Source Extensions Editor's Draft 2026-11-09 (`w3c.github.io/media-source/`)

Sourcing-record note: the repo records do NOT name GStreamer + MSE as a
preferred candidate. `docs/advanced-platform-scoping.md` says the P7 audit
stands with no codec pipeline and the prerequisite is an open host-adapter
product decision (OS media foundation vs a bundled library). The brief's
demux-to-decode-to-sink stream/track shape is still used for the bridge's
naming, but the bridge stays neutral for either future adapter.

## 1. `HTMLVideoElement` (WHATWG 4.8.8)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `constructor()` | 4.8.8 IDL | `new HTMLVideoElement()` constructs element | planned |
| `width` / `height` reflect unsigned long | 4.8.8 IDL | content-attribute reflection | planned |
| `videoWidth` / `videoHeight` readonly | 4.8.8 IDL | always 0 (no decoded frames) | planned |
| `poster` ReflectURL | 4.8.8 IDL | content-attribute reflection; poster frame never renders; show-poster flag stays true | planned |
| `playsInline` reflect boolean | 4.8.8 IDL | content-attribute reflection | planned |

## 2. `HTMLAudioElement` + `Audio()` (WHATWG 4.8.9)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `constructor()` | 4.8.9 IDL | constructs element | planned |
| `LegacyFactoryFunction Audio(optional DOMString src)` | 4.8.9 IDL | `new Audio(src)` creates audio element, sets src, runs load algorithm | planned |
| audio element has no playback area | 4.8.9 prose | layout: generic replaced sizing (engine) | planned |

## 3. `HTMLTrackElement` (WHATWG 4.8.10)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `constructor()`, `kind/src/srclang/label/default`, consts NONE/LOADING/LOADED/ERROR, `readyState`, `track` | 4.8.10 IDL | deferred: no element JS bindings for `track`/`source` in this slice | deferred |
| kind keyword table (subtitles/captions/descriptions/chapters/metadata) | 4.8.10 | validated only inside `addTextTrack`/TextTrack kind strings | planned |

## 4. `HTMLMediaElement` IDL (WHATWG 4.8.11)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `error` readonly | 4.8.11 IDL | null until dedicated failure steps set MEDIA_ERR_SRC_NOT_SUPPORTED | planned |
| `src` ReflectURL; `srcObject`; `currentSrc`; `crossOrigin` | 4.8.11 IDL | src reflected/resolved; srcObject stays null (MediaProvider: only MediaSource attach via object URL; MediaStream/Blob out of scope); currentSrc set by selection; crossOrigin stored | planned |
| NETWORK_* consts 0-3; `networkState` | 4.8.11.4 | EMPTY->LOADING->NO_SOURCE for undecodable; EMPTY with no source | planned |
| `preload` DOMString | 4.8.11 IDL | stored; no fetch exists to defer, selection still runs to error path | planned |
| `buffered` TimeRanges | 4.8.11.14 + MSE 10.2 | empty until MSE attach; then intersection of active SourceBuffers | planned |
| `load()` | 4.8.11.5 | reset + resource selection from scratch | planned |
| `canPlayType(type)` | 4.8.11.3 | "" for every input (derived from backend: null backend knows nothing renderable) | planned |
| HAVE_* consts 0-4; `readyState` | 4.8.11.7 | stays HAVE_NOTHING (no metadata ever arrives) | planned |
| `seeking` | 4.8.11.9 | stays false (seek returns early at HAVE_NOTHING) | planned |
| `currentTime` get/set; `fastSeek(t)` | 4.8.11.6/4.8.11.9 | get returns official position (0); set at HAVE_NOTHING stores default playback start position, no events; fastSeek no-op before load | planned |
| `getStartDate()` | 4.8.11.6 | returns Date(NaN timeline offset) | planned |
| `duration` unrestricted double | 4.8.11.6 | NaN (no data); never fires durationchange on reset | planned |
| `paused` (initial true); `ended` | 4.8.11.8 | paused stays true; ended stays false | planned |
| `defaultPlaybackRate`; `playbackRate`; `preservesPitch` | 4.8.11.8 | stored; pitch default true | planned |
| `played`; `seekable` | 4.8.11.6/4.8.11.9 | empty TimeRanges; MSE attach: seekable per MSE 10.1 (NaN duration -> empty) | planned |
| `play()` Promise | 4.8.11.8 | rejects NotSupportedError after failure steps; pending-promise list taken/rejected | planned |
| `pause()` | 4.8.11.8 | internal pause steps; already-paused no-op | planned |
| `controls`; `volume`; `muted`; `defaultMuted`; `loading` | 4.8.11 IDL | controls/defaultMuted/loading reflected; volume clamped 0..1; muted stored | planned |
| `audioTracks`; `videoTracks`; `textTracks` SameObject | 4.8.11.10/4.8.11.11 | empty lists (null backend creates no tracks); textTracks gains addTextTrack entries | planned |
| `addTextTrack(kind,label,language)` | 4.8.11.11.5 | creates hidden-mode TextTrack, fires addtrack (TrackEvent) on textTracks | planned |

## 5. `MediaError` (WHATWG 4.8.11.1)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| consts ABORTED=1, NETWORK=2, DECODE=3, SRC_NOT_SUPPORTED=4; `code`; `message` | 4.8.11.1 IDL | code 4 via dedicated failure steps; others unreached (no fetch/decode) | planned |
| `error` null when no error | 4.8.11.1 | null until failure | planned |

## 6. Element wiring (WHATWG 4.8.11, attribute/children steps)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| src attribute set -> media element load algorithm; removal does not | 4.8.11 attr-change steps | same (load on set, nothing on remove) | planned |
| poster attr -> determine poster frame | 4.8.11 attr-change steps | surface only: flag stays, no fetch | planned |
| loading=lazy defers fetch/autoplay | 4.8.11 | stored; nothing to defer | planned |
| children-parsed: honor text-track prefs, populate pending text tracks, clear blocked-on-parser | 4.8.11 parsed steps | populate = no-op (no track children bound); flag cleared | planned |

## 7. MIME types / `canPlayType` (WHATWG 4.8.11.3)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| type-known-unrenderable -> ""; confident -> "probably"; else "maybe" | 4.8.11.3 | backend reports zero renderable types, so "" for all inputs incl. `application/octet-stream` (spec: octet-stream never "cannot render", but null backend is not confident about anything -> "maybe" would overclaim; decided: "" for everything, see disagreement D1) | planned |
| `source[type]` lets UA skip unfetchable resources | 4.8.11.3 | children-mode candidate skip uses same backend query | planned |
| test backend reporting one type flips answer | brief rule 2 | proves derivation (not in spec; harness-only) | planned |

## 8. Network states (WHATWG 4.8.11.4)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| NETWORK_EMPTY 0: not initialized | 4.8.11.4 | initial state; also after load() reset before selection | planned |
| NETWORK_IDLE 1: selected but not using network | 4.8.11.4 | unreached (nothing selectable succeeds) | N/A |
| NETWORK_LOADING 2: actively downloading | 4.8.11.4 | transient during selection (loadstart fires here) | planned |
| NETWORK_NO_SOURCE 3: selection active, no resource found | 4.8.11.4 | terminal state for every src-bearing load (undecodable) | planned |

## 9. Loading: `load()`, load algorithm, resource selection (WHATWG 4.8.11.5)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| load(): run lazy resumption, then load algorithm | 4.8.11.5 | same minus lazy mechanics | planned |
| load algorithm: abort running selection; resolve/reject pending play promises immediately; drop queued tasks | 4.8.11.5 steps 2-5 | same (AbortError reject for taken promises when paused==false path; resolve otherwise per steps) | planned |
| load algorithm: abort event if state was LOADING/IDLE; emptied if not EMPTY; stop fetch; detach MediaSource; forget tracks; readyState->NOTHING; paused=true (+AbortError reject); seeking=false; positions=0 (+timeupdate if changed); timeline NaN; duration NaN (no durationchange); error=null; can-autoplay=true | 4.8.11.5 steps 6-9 | same, synchronously observable; detach path closes MediaSource (sourceclose) | planned |
| then invoke resource selection; playback of previous resource stops | 4.8.11.5 steps 10-11 | same | planned |
| selection: networkState=NO_SOURCE; show-poster=true; await stable state | 4.8.11.5 sel 1-3 | same | planned |
| selection: mode = object (assigned media provider) / attribute (src) / children (source child) / else EMPTY + return | 4.8.11.5 sel 8-11 | same; object mode via MediaSource object URL only | planned |
| selection: networkState=LOADING, queue loadstart | 4.8.11.5 sel 12-13 | same; loadstart fires at LOADING | planned |
| object mode: currentSrc=""; run fetch with provider; on failure dedicated failure steps; wait; return | 4.8.11.5 object mode | provider = attached MediaSource: null backend never yields data; failure steps run (error path, not decode) | planned |
| attribute mode: empty src -> failed-with-attribute; parse URL; failure -> take promises + queue failure steps | 4.8.11.5 attr mode | same; every URL fails (no fetch/decode) | planned |
| children mode: process candidate (skip: no src, media mismatch, unparseable URL, known-unrenderable type); fire `error` at failed candidate; find-next loop; waiting: NO_SOURCE + poster + delaying-load=false; wait forever for new source | 4.8.11.5 children mode | same shape; type-skip via backend query; terminal NO_SOURCE when list exhausts | planned |
| dedicated failure steps: error=SRC_NOT_SUPPORTED; forget tracks; NO_SOURCE; poster; fire `error`; reject pending play promises NotSupportedError; delaying-load=false | 4.8.11.5 failure steps | exact error path every real page's `<video>` takes | planned |
| fetch response verification (200/206, origin) | 4.8.11.5 verify | N/A (no fetch) | N/A |

## 10. Offsets (WHATWG 4.8.11.6)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| media timeline, earliest possible position, current/official/default positions | 4.8.11.6 | positions pinned at 0; no timeline (NaN duration) | planned |
| currentTime get: default start position unless 0, else official position | 4.8.11.6 | returns stored value | planned |
| currentTime set at HAVE_NOTHING: set default start position, return (no seek) | 4.8.11.6 | exact: no seeking/seeked events | planned |
| currentTime set otherwise: set official position + seek | 4.8.11.6 + 4.8.11.9 | unreached (always HAVE_NOTHING) | N/A |
| duration: NaN no data; Infinity unbounded; durationchange on known-value change (not on reset) | 4.8.11.6 | NaN always; no durationchange ever | planned |
| timeline offset NaN; getStartDate() returns Date(offset) | 4.8.11.6 | Date(NaN) | planned |
| loop attribute: seek to earliest on end | 4.8.11.6 | stored; end never reached | planned |
| track-ended removetrack pruning | 4.8.11.6 | N/A (no tracks) | N/A |

## 11. Ready states (WHATWG 4.8.11.7)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| HAVE_NOTHING 0 .. HAVE_ENOUGH_DATA 4 definitions | 4.8.11.7 | pinned at 0; EMPTY implies NOTHING | planned |
| change steps: NOTHING->METADATA fires loadedmetadata | 4.8.11.7 | never (no metadata) | N/A |
| METADATA->CURRENT fires loadeddata (first time since load) | 4.8.11.7 | never | N/A |
| ->FUTURE fires canplay (+notify about playing if unpaused) | 4.8.11.7 | never | N/A |
| ->ENOUGH fires canplay + canplaythrough (+autoplay substeps) | 4.8.11.7 | never; autoplay flag stored but never acts | N/A |
| drop below FUTURE while potentially playing: timeupdate + waiting | 4.8.11.7 | never (never rises) | N/A |
| autoplay substeps (paused=false, poster off, play event, notify) | 4.8.11.7 | never run | N/A |

## 12. Playback (WHATWG 4.8.11.8)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `paused` initially true; blocked/potentially-playing definitions | 4.8.11.8 | paused true; element always blocked (HAVE_NOTHING) | planned |
| `ended` (forward end + no loop; backward earliest) | 4.8.11.8 | false always | planned |
| stopped-due-to-errors / paused-for-user-interaction / paused-for-in-band | 4.8.11.8 | never (no data) | N/A |
| end-of-resource steps (loop->seek earliest; else paused=true, pause event, AbortError reject, ended event; backward: timeupdate only) | 4.8.11.8 | never (position never advances) | N/A |
| play(): not-allowed -> NotAllowedError reject | 4.8.11.8 play | allowed-to-play always true here (no autoplay policy) | planned |
| play(): error==SRC_NOT_SUPPORTED -> NotSupportedError reject | 4.8.11.8 play | THE null-backend play() path | planned |
| play(): else push pending promise, internal play steps, return promise | 4.8.11.8 play | pending list real; internal steps queue play+waiting events, resolve never (notify-about-playing unreached) | planned |
| internal play: EMPTY -> run selection; ended-forward -> seek earliest; paused=true -> unpause + play event + (NOTHING/METADATA/CURRENT -> waiting, else notify playing); already-playing + FUTURE/ENOUGH -> take + queue resolve | 4.8.11.8 internal | EMPTY triggers selection; unpause+play event real; waiting queued; resolve unreached | planned |
| pause(): EMPTY -> run selection; internal pause steps | 4.8.11.8 pause | selection only if EMPTY; else internal pause | planned |
| internal pause: can-autoplay=false; if unpaused: paused=true, take promises, queue timeupdate, (paused||loop? per remaining steps) pause event, resolve promises | 4.8.11.8 internal | paused already true -> no-op (no events, promises untouched) | planned |
| take/resolve/reject pending play promises; notify-about-playing (playing event + resolve) | 4.8.11.8 | take/reject real; notify unreached | planned |

## 13. Seeking (WHATWG 4.8.11.9)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `seeking` initially false; `seekable` static normalized TimeRanges | 4.8.11.9 | seeking false; seekable empty | planned |
| seek at HAVE_NOTHING: return (step 2) | 4.8.11.9 seek | exact: currentTime set stores position silently | planned |
| seek steps 3-17 (abort superseded, seeking=true, clamp, nearest seekable, seeking event, position, wait-decode, seeking=false, time-marches, timeupdate, seeked) | 4.8.11.9 seek | unreached (HAVE_NOTHING always) | N/A |
| `fastSeek(t)` approximate-for-speed; no-op if not loaded | 4.8.11.9 | no-op | planned |
| earliest-possible-position change rule | 4.8.11.9 | N/A | N/A |

## 14. Multiple media tracks (WHATWG 4.8.11.10)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| AudioTrackList: length/index/getTrackById; onchange/onaddtrack/onremovetrack | 4.8.11.10.1 | empty list object, events never fire | planned |
| AudioTrack: id/kind/label/language/enabled | 4.8.11.10.1 | no instances | N/A |
| VideoTrackList: + selectedIndex | 4.8.11.10.1 | empty; selectedIndex -1 | planned |
| VideoTrack: id/kind/label/language/selected | 4.8.11.10.1 | no instances | N/A |
| declarative selection via source media/type | 4.8.11.10.2 | type-skip only (children mode) | planned |

## 15. Timed text tracks + TrackEvent (WHATWG 4.8.11.11, 4.8.11.15)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| TextTrackList: length/index/getTrackById; onchange/onaddtrack/onremovetrack | 4.8.11.11.5 | real list; addtrack fires via TrackEvent on addTextTrack | planned |
| TextTrackKind enum (subtitles/captions/descriptions/chapters/metadata) | 4.8.11.11.5 | addTextTrack validates kind (invalid -> TypeError per WebIDL enum) | planned |
| TextTrack: kind/label/language/id/inBandMetadataTrackDispatchType/mode/cues/activeCues/addCue/removeCue/oncuechange | 4.8.11.11.5 | kind/label/language stored; id "" (script-created); inBand ""; mode hidden initially; cues/activeCues null when disabled else live lists (data-shaped); addCue stores object, removeCue removes or NotFoundError; no rendering-rule validation beyond storing | planned |
| mode setter disabled/hidden/showing | 4.8.11.11.5 | stored; no rendering (no cues render) | planned |
| cues/activeCues same-object-each-time | 4.8.11.11.5 | cached per track | planned |
| TextTrackCueList: length/index/getCueById (empty-id -> null) | 4.8.11.11.5 | data-shaped list over stored cue objects; identifier read from cue.id prop | planned |
| TextTrackCue: track/id/startTime/endTime/pauseOnExit/onenter/onexit | 4.8.11.11.5 | abstract in spec; no VTTCue (WebVTT out of scope): cues accepted as opaque objects, no constructor shipped | data |
| in-band/out-of-band sourcing; cue-format guidelines; metadata-track best practices | 4.8.11.11.1-4,7 | N/A (no parser, no demux) | N/A |
| TrackEvent constructor + track; TrackEventInit | 4.8.11.15 | real constructor for addtrack/change/removetrack events | planned |
| track kind via URL fragment (4.8.11.12); user interface/show-poster (4.8.11.13 controls) | 4.8.11.12/13 | kind-from-URL: N/A; poster flag real, rendering engine-owned later | planned |

## 16. TimeRanges (WHATWG 4.8.11.14)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| length/start(i)/end(i); IndexSizeError out of range | 4.8.11.14 | real; MSE SourceBuffer buffered maps appended byte extents (see D3) | planned |
| normalized object (ordered, non-overlapping, folded) | 4.8.11.14 | appends merge into one range [0,totalBytes] | planned |
| buffered/seekable/played timelines = media timeline | 4.8.11.14 | media timeline absent; documented units | planned |

## 17. Media events summary (WHATWG 4.8.11.16, non-normative; preconditions normative)

| Event | Fired when | Precondition | Null-backend outcome | Status |
|---|---|---|---|---|
| loadstart | selection begins | networkState LOADING | fires per load | planned |
| progress | fetching data | LOADING | never (no fetch) | N/A |
| suspend | intentionally not fetching | IDLE | never | N/A |
| abort | stop fetch, not from error | error==ABORTED; EMPTY or IDLE | fires only via load-algorithm abort path when state was LOADING/IDLE | planned |
| error | fetch error or unsupported type | error NETWORK or higher; EMPTY or IDLE | fires per failed load (code 4); networkState NO_SOURCE (spec table says EMPTY/IDLE here but failure steps set NO_SOURCE; algorithm governs) | planned |
| emptied | was not EMPTY, now is | networkState EMPTY, IDL reset | fires on load() when previous state not EMPTY | planned |
| stalled | fetch unexpectedly dry | LOADING | never | N/A |
| loadedmetadata | duration/dimensions known, tracks ready | readyState newly >= METADATA first time | never | N/A |
| loadeddata | can render current position first time | newly >= CURRENT_DATA first time | never | N/A |
| canplay | can resume but may stall | newly >= FUTURE_DATA | never | N/A |
| canplaythrough | can play to end w/o stall | newly ENOUGH_DATA | never | N/A |
| playing | ready to start after pause/delay | newly >= FUTURE_DATA and unpaused | never (notify unreached) | N/A |
| waiting | potentially-playing stalls (readyState drop) | below FUTURE_DATA | fires from play() internal steps at HAVE_NOTHING (spec play path, not the drop path) | planned |
| seeking/seeked/timeupdate (seek flow) | seek steps | - | never (seek early-returns) | N/A |
| timeupdate | position changes discontinuously / end / pause | - | fires from load-algorithm reset when position changed; never from playback | planned |
| ended | playback reached end | - | never | N/A |
| durationchange | duration known-value change (not reset) | - | never | N/A |
| play | playback begins (unpause) | - | fires from play() internal steps | planned |
| pause | playback halts | - | fires only if element was unpaused (unreached: always paused) | N/A |
| ratechange | playbackRate/defaultPlaybackRate change | - | never (no playback rate effect); setter stores | planned |
| volumechange | volume/muted/defaultMuted change | - | fires on volume/muted set (real surface, no audible effect) | planned |

## 18. MSE `MediaSource` (MSE 3-3.13)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `constructor()`; readyState closed initially; duration NaN; [[live seekable range]] empty; [[has ever been attached]] false | MSE 3, 3.4, 3.5 | same | planned |
| `handle` (MediaSourceHandle) | MSE 3.1 | deferred: workers out of scope; no MediaSourceHandle shipped | deferred |
| `sourceBuffers` (empty while closed); `activeSourceBuffers` (selected/enabled/showing subset, same order) | MSE 3.2, 3.3 | real lists; active always empty (no tracks) | planned |
| `readyState` closed/open/ended | MSE 3.4, ReadyState enum | real; closed->open on attach, open->ended on endOfStream | planned |
| `duration` get (closed->NaN) / set (negative-or-NaN TypeError; not-open InvalidStateError; updating InvalidStateError; duration-change algo) | MSE 3.5, 3.15.6 | real; duration-change adjusts only against buffered byte extents | planned |
| `canConstructInDedicatedWorker` | MSE 3.6 | deferred with workers | deferred |
| `addSourceBuffer(type)`: empty TypeError; unsupported NotSupportedError; resource QuotaExceededError; not-open InvalidStateError; mode from generate-timestamps flag; queue addsourcebuffer | MSE 3.7 | DISAGREEMENT D2: null backend accepts any non-empty syntactic type (stores bytes, decodes nothing) instead of throwing NotSupportedError; mode defaults segments | planned |
| `removeSourceBuffer`: NotFoundError; updating->abort+updateend; track-list removetrack/change cascades; removesourcebuffer on both lists; destroy | MSE 3.8 | real minus track cascades (no tracks); lists fire removesourcebuffer | planned |
| `endOfStream(error?)`: not-open InvalidStateError; updating InvalidStateError; end-of-stream algo | MSE 3.9, 3.15.7 | real: readyState ended + sourceended; error==network/decode maps to HTML failure steps conservatively (network->failure steps; decode->failure steps); no-data duration adjust against byte extents | planned |
| `setLiveSeekableRange`/`clearLiveSeekableRange` | MSE 3.10/3.11 | stored; seekable per 10.1 stays empty (duration NaN) | planned |
| `isTypeSupported(type)` static: empty->false; bad MIME->false; unsupported type/codec/combo->false | MSE 3.12 | false for every input (derived from backend) | planned |
| events sourceopen/sourceended/sourceclose | MSE 3.13 | fire on attach/endOfStream/detach | planned |
| `ManagedMediaSource`/`ManagedSourceBuffer`/`BufferedChangeEvent`/`changeType` gen-flag branches | MSE 4,7,8,9 | deferred (workers + memory management out of scope) | deferred |

## 19. MSE attach/detach/seeking (MSE 3.15.1-3.15.3, 3.15.5)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| Window attach via MediaSource object URL in src/source-src | MSE 3.15.1 | real: URL.createObjectURL(MediaSource) mints URL; selection object-mode attaches | planned |
| worker-handle attach; worker object-URL attach MUST fail | MSE 3.15.1 | deferred (no handles/workers); only Window path exists | deferred |
| attach: already-open/reused checks; readyState open + sourceopen; local-mode fetch (no HTTP; appends are the download) | MSE 3.15.1 | real; element stays HAVE_NOTHING (appends never yield metadata) | planned |
| detach (on EMPTY transition / load()): readyState closed, duration NaN, clear lists + removesourcebuffer, sourceclose | MSE 3.15.2 | real | planned |
| MSE seeking (append-window/timestamp-offset interactions) | MSE 3.15.3 | N/A (seek early-returns) | N/A |
| SourceBuffer monitoring / track-state changes | MSE 3.15.4/3.15.5 | N/A (no parsed tracks) | N/A |

## 20. MSE `SourceBuffer` (MSE 5-5.5)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `mode` get/set (removed InvalidStateError; updating InvalidStateError; ended->reopen+sourceopen; generating-timestamps+segments TypeError; parsing-media-segment InvalidStateError; sequence sets group-start) | MSE 5.1 | real minus parser-state branches (parser never runs); gen-timestamps flag false always | planned |
| `updating` readonly | MSE 5.1 | real (true between appendBuffer and async completion) | planned |
| `buffered` (removed InvalidStateError; intersection of track ranges; text excluded; ended extends last range) | MSE 5.1 | real shape over ONE synthetic track whose ranges = appended byte extents; ended extends to highest end | planned |
| `timestampOffset` get/set (+ended->reopen; sequence sets group-start) | MSE 5.1 | stored; no sample effect (no parsing) | planned |
| `audioTracks`/`videoTracks`/`textTracks` (Window-only) | MSE 5.1 | empty lists | planned |
| `appendWindowStart`/`appendWindowEnd` validation | MSE 5.1 | stored + validated; no sample effect | planned |
| onupdatestart/onupdate/onupdateend/onerror/onabort | MSE 5.1 | settable handlers (generic event-handler wiring) | planned |
| `appendBuffer(data)`: prepare-append; input buffer; updating=true; queue updatestart; async buffer-append | MSE 5.2 | real through queue+updatestart; buffer-append stores bytes, extends extents, then update+updateend (decode-dependent branches skipped) | planned |
| prepare-append: removed/updating InvalidStateError; element-error InvalidStateError; ended->reopen; eviction; buffer-full QuotaExceededError | MSE 5.5.4 | real minus eviction (unbounded surface store, documented cap TBD) | planned |
| buffer-append / segment-parser-loop / init-segment-received / coded-frame processing | MSE 5.5.5/5.5.1/5.5.7 | N/A by design: bytes stored unparsed (the future GStreamer adapter plugs here) | N/A |
| append error algorithm | MSE 5.5.3 | decode-error branch unreached; endOfStream(decode) maps conservatively (see 18) | N/A |
| `abort()`: removed/!open/updating branches; abort+updateend events; reset parser; windows reset | MSE 5.2 | real: clears queued append, updating=false, abort+updateend; windows reset | planned |
| `remove(start,end)`: removed/updating InvalidStateError; NaN-duration TypeError; range TypeErrors; ended->reopen; range-removal algo | MSE 5.2 | real validation; range-removal trims byte extents (no frames to remove) | planned |
| `changeType(type)` | MSE 5.2 | deferred (tied to parser; no types validated in this slice, see D2) | deferred |
| events updatestart/update/updateend/error/abort | MSE 5.4 | update-series real; error fires only on endOfStream(decode)-driven failure | planned |
| range-removal / coded-frame-eviction / track buffers | MSE 5.5.x | extents-trim only; eviction N/A | data |

## 21. MSE `SourceBufferList` + element extensions (MSE 6, 10-12)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| SourceBufferList: length/indexer/undefined-oob; onaddsourcebuffer/onremovesourcebuffer; addsourcebuffer/removesourcebuffer events | MSE 6-6.3 | real | planned |
| element seekable override (MSE 10.1) | MSE 10.1 | NaN duration -> empty (live-range stored but unused) | planned |
| element buffered override = active intersection, ended extension (MSE 10.2) | MSE 10.2 | active always empty -> element buffered stays empty while attached | planned |
| srcObject MediaSourceHandle assignment (MSE 10.3) | MSE 10.3 | deferred (no handles); srcObject stays null | deferred |
| AudioTrack/VideoTrack sourceBuffer extension (MSE 11, 12) | MSE 11/12 | N/A (no track instances) | N/A |

## 22. URL wiring (File API + MSE 3.15.1)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| `URL.createObjectURL(MediaSource)` mints MediaSource object URL | MSE 3.15.1 + File API | real: registry maps blob: URL -> MediaSource; element src resolves it to attach | planned |
| `URL.revokeObjectURL` | File API | revokes mapping; attached source keeps playing state (spec: revocation does not detach) | planned |

## 23. Bridge interface (brief rule 1; shaped by sourcing direction, not by any native header)

| Item | Spec section | Null-backend behaviour | Status |
|---|---|---|---|
| renderer-neutral `IMediaPipelineBackend`: capability query (mime+codecs), open-session factory; NO GStreamer/native types at or above the interface | brief rule 1 | `NullMediaBackend` (zero capabilities) + harness `TestMediaBackend` (scripted capabilities) | planned |
| stream/track model: media streams, track descriptors, decode sinks, clock | brief deliverable 3 | types exist; null session yields no tracks, clock pinned at 0 | planned |
| GStreamer adapter | brief (future work) | NOT built (interface + null only) | deferred |

## Disagreements where the brief governs scope but the spec governs behaviour

- D1 (canPlayType octet-stream): spec 4.8.11.3 says `application/octet-stream` is never "cannot render". The brief demands "" for every container/codec string with the null backend. A "maybe" for octet-stream would steer sites to a path that can never play, against the brief's honesty rule. Decided: "" for all inputs; flagged here.
- D2 (addSourceBuffer unsupported): spec MSE 3.7 step 2 throws NotSupportedError when the type is unsupported. The brief requires appended data to be accepted with the null backend so attach+append+buffered-ranges are exercisable. Decided: accept any non-empty syntactic type into the byte store; capability honesty lives in canPlayType/isTypeSupported, which stay negative. A real backend restores the throw by reporting support. Flagged here.
- D3 (buffered units): spec TimeRanges are seconds on the media timeline. With no demux there is no media time, so buffered ranges report appended byte extents ([0,totalBytes] merged) as documented surface bookkeeping until a real backend maps media time. Flagged here.
- D4 (sourcing direction): the brief says sourcing records prefer GStreamer + MSE; the records actually leave the adapter open (OS media foundation vs bundled library). The bridge is adapter-neutral; the demux->decode->sink naming is the brief's shape only. Flagged here.
- No other spec-required capability claim was found that the null backend cannot honestly back: every other negative is the spec's own failure step (dedicated failure steps, HAVE_NOTHING seek early-return, play() NotSupportedError).

## Completion diff (2026-12-09, candidate/media-surface)

Implemented (`real`): every row in sections 1, 2, 4-9, 10 (HAVE_NOTHING subset),
11 (pinned table + never-rise), 12 (pending-promise machinery + play/pause
paths that the null backend reaches; the unreached resolve/notify arms are
coded but unreachable), 13 (early-return + fastSeek no-op), 14 (empty lists),
15 (TextTrackList/TextTrack/addTextTrack/TrackEvent; cue storage opaque),
16 (extents-backed TimeRanges), 17 (loadstart/abort/emptied/error/play/
waiting/timeupdate/volumechange/ratechange/mode-change/addtrack/change/
removetrack/sourceopen/sourceended/sourceclose/updatestart/update/updateend/
abort fired; the data-needing events never fire), 18 (minus `handle`),
19 (Window attach/detach; duration/EOS rules projected), 20 (minus
`changeType` body and parser branches), 21 (SourceBufferList; 10.1/10.2
empty-active projection; 10.3/11/12 deferred), 22, 23.
Data-shaped (`data`): cue contents, buffered byte extents, activeCues (empty).
Named placeholders (`named`): none shipped beyond the deferred list below.
Deferred (`deferred`, missing by name): HTMLTrackElement/HTMLSourceElement
element bindings; MediaSourceHandle + srcObject assignment;
ManagedMediaSource/changeType bodies; workers; in-band track parsing;
WebVTT/VTTCue; EME/DRM (no surface at all, per brief). N/A rows hold.
New disagreement found during implementation: D5 —
`MediaSource.canConstructInDedicatedWorker` returns false (spec text says
true) because Dedicated workers are pilot-not-built; claiming true would
advertise a capability the null backend cannot back.
Gate: Checks 1675 ok (53 new in section 113), ParityChecks 10 passed lines,
both exit 0 with the null backend active.




using Nct.Browser.Core.JavaScript;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>
/// One navigation's whole world: the document it imported, the URL it came
/// from, its generation, its cancellation lifetime, the stylesheets, images
/// and svg roots collected for it, its JavaScript context, and its layout
/// snapshot. A page is built entirely inside its own context; only when the
/// context is complete does BrowserPageView publish it as the current page,
/// replacing (and disposing) the previous one. Until then the previously
/// displayed page stays live and untouched — a slow or failed navigation
/// never blanks or half-overwrites what the user is looking at.
///
/// This is the boundary the architecture discussion points at:
/// document → rendering (the context owns the document and its derived
/// snapshot, identified by generation + document version + viewport);
/// shell → content (the context is where an origin and its permitted
/// capabilities will attach — it is not itself a security sandbox);
/// JavaScript → asynchronous work (callbacks and future event-loop tasks
/// belong to a context and die with its cancellation token).
/// </summary>
public sealed class ChildFrame
{
    public required Uri Uri;
    public required BrowserDocument Document;
    public required List<CssStylesheet> Sheets;
    public IReadOnlyDictionary<string, ComputedStyle>? Styles;
    public LayoutResult? Layout;
    /// <summary>The iframe's content box in parent coordinates —
    /// the child's viewport and paint placement.</summary>
    public Nct.Layout.Rect ContentRect;
}

public sealed class PageContext : IDisposable, IBlobUrlRegistry
{
    public PageContext(int generation, Uri? requestedUri, PageCapabilities? capabilities = null)
    {
        Generation = generation;
        RequestedUri = requestedUri;
        BrowsingContexts = new BrowsingContextBridge(this);
        Capabilities = capabilities ?? PageCapabilities.None;
        Trace = new PipelineTrace(generation);
        TraceRoot = Trace.Start("Navigation");
    }

    /// <summary>Monotonic navigation generation within the owning view. A
    /// context may publish only while its generation is the latest started.</summary>
    public int Generation { get; }
    public PipelineTrace Trace { get; }
    internal int TraceRoot { get; }
    internal Dictionary<string, int> TraceStages { get; } = new();

    /// <summary>Wall clock for this navigation, started at context
    /// creation. Stage timings in the debug log are elapsed readings
    /// from it (progressive-presentation baseline instrumentation):
    /// the fetch stage's delta is mostly I/O wait, parse and layout
    /// are CPU, and publication/first-paint readings name when the
    /// page became visible.</summary>
    internal System.Diagnostics.Stopwatch Clock { get; } = System.Diagnostics.Stopwatch.StartNew();

    /// <summary>Navigation timing milestones for
    /// performance.timing, stamped by the view at its stage
    /// boundaries against Clock.</summary>
    internal NavigationTimingState Timing { get; } = new();

    /// <summary>The pending one-shot animation-frame callback
    /// for this context (registered through IAnimationBridge),
    /// fired and cleared by the view's presentation pulse.</summary>
    internal Action? FrameCallback { get; set; }

    /// <summary>Guards the image dictionaries: resource collection
    /// completes on background tasks while layout and paint read
    /// intrinsic sizes and bitmaps on the caller's thread.</summary>
    internal object ResourceGate { get; } = new();

    /// <summary>The layout serializer (scrolling programme, Report 7,
    /// WS1): the one lock that orders every layout operation against
    /// this context. The engine gate serializes layout against SCRIPT
    /// mutation of the document, but it is resolved from whichever
    /// engine the view's current context happens to have - and in the
    /// window between publication and engine creation there is no
    /// engine and therefore no gate at all, which is how two layouts
    /// of one page used to interleave and corrupt the control-state
    /// dictionary below (the Report 6 lifecycle defect; the same
    /// exception signature recurs in the debug log across months).
    /// This gate belongs to the context itself: it exists from
    /// construction, is never replaced, and every layout of this
    /// context runs under it, whatever thread calls and whatever the
    /// engine state. Where both are taken, the lock order is engine
    /// gate outer, LayoutGate inner.</summary>
    internal object LayoutGate { get; } = new();

    private int activeLayouts;
    private int maxConcurrentLayouts;

    /// <summary>Layouts of this context executing right now (Report 7
    /// WS1 diagnostics). The ownership invariant is that this never
    /// exceeds 1; MaxConcurrentLayouts is the high-water mark the
    /// regression asserts on - the mechanism made observable, not
    /// merely the absence of an exception.</summary>
    public int ActiveLayouts => System.Threading.Volatile.Read(ref activeLayouts);
    public int MaxConcurrentLayouts => System.Threading.Volatile.Read(ref maxConcurrentLayouts);

    internal void NoteLayoutEntered()
    {
        var now = System.Threading.Interlocked.Increment(ref activeLayouts);
        int observed;
        while (now > (observed = System.Threading.Volatile.Read(ref maxConcurrentLayouts)))
            System.Threading.Interlocked.CompareExchange(ref maxConcurrentLayouts, now, observed);
    }

    internal void NoteLayoutExited() => System.Threading.Interlocked.Decrement(ref activeLayouts);

    /// <summary>The URI the navigation was started for.</summary>
    public Uri? RequestedUri { get; }

    /// <summary>Host grants attached to this navigation, enforced for
    /// page subresources, form submissions and script fetch (see
    /// PageNetworkPolicy); top-level navigation is host-initiated
    /// and not gated. See the privilege-boundary documentation.</summary>
    public PageCapabilities Capabilities { get; }

    /// <summary>The final URI after redirects (set when the fetch lands).</summary>
    public Uri? Uri { get; internal set; }

    /// <summary>The imported document (set when import completes; null while
    /// the fetch is still in flight — a building context is never visible to
    /// painting, hit testing or script callers, so they never see this null).</summary>
    public BrowserDocument? Document { get; internal set; }

    /// <summary>Cancelled when a newer navigation starts (while building) or
    /// when the context is replaced/disposed. Every asynchronous stage of the
    /// pipeline observes it and re-checks the generation before writing.</summary>
    public CancellationTokenSource Cancellation { get; } = new();

    public CancellationToken Token => Cancellation.Token;

    // ---- Collected resources (this navigation's own) ----

    internal List<CssStylesheet> AuthorSheets { get; } = [];
    /// <summary>The element node id that produced each
    /// AuthorSheets entry (parallel list, same order): the
    /// dynamic-stylesheet path addresses sheets by their element
    /// -- replace at the element's existing slot on an href or
    /// text change, retract on removal -- and computes a new
    /// sheet's cascade position from the elements' document
    /// order. Maintained by every collection and by the dynamic
    /// path's applies and retractions.</summary>
    internal List<string> AuthorSheetOrigins { get; } = [];
    /// <summary>The source text of each AuthorSheets entry
    /// (parallel list): @keyframes live in the sheet texts (the
    /// engine parser skips them), so the animation state's
    /// keyframes are recomputed from these whenever the sheet
    /// set changes.</summary>
    internal List<string> AuthorSheetTexts { get; } = [];

    /// <summary>Each AuthorSheets entry's text as keyframes
    /// segments (parallel list): the sheet's @imported texts,
    /// deepest first, each paired with the composed @import
    /// context it was fetched under, then the sheet's own text
    /// with a null context (section 197). The keyframes pass
    /// parses segments under their contexts, so an animation
    /// defined in a sheet imported under a failing condition
    /// does not resolve -- where AuthorSheetTexts' flattened
    /// join would have lost the conditions entirely. Dynamic
    /// sheets, which do not expand imports, carry their own
    /// text as a single null-context segment.</summary>
    internal List<List<(string Text, CssImportRule? Context)>> AuthorSheetKeyframeSegments { get; } = [];

    /// <summary>One adopted stylesheet converted for the cascade
    /// (Stage 3 CSSOM lane, queue 8.2): the engine sheet parsed from
    /// the constructed sheet's serialized rules, the sheet-level
    /// media queries and disabled flag (filtered at assembly, so a
    /// resize re-evaluates them against the live viewport), and the
    /// serialized text (the keyframes and font passes read it the
    /// way they read author sheet texts).</summary>
    internal sealed record AdoptedSheet(CssStylesheet Sheet, string[] MediaQueries, bool Disabled, string Text);

    /// <summary>Script-mutated document sheets (G2): element id to
    /// the serialized override text a CSSOM mutation pushed. The
    /// collection and the dynamic path read the override in place
    /// of the element's text; a text edit clears it (the new text
    /// supersedes script edits), as does the element's retraction.
    /// Main-document style elements only.</summary>
    internal Dictionary<string, string> DocumentSheetOverrides { get; } = new(StringComparer.Ordinal);

    /// <summary>The document's adopted stylesheets, in adoption
    /// order: they join the cascade after AuthorSheets (ED CSSOM-1
    /// 6.2), refreshed from the bindings on every adoption change.</summary>
    internal List<AdoptedSheet> AdoptedDocSheets { get; } = [];

    /// <summary>Each shadow root's adopted stylesheets by shadow
    /// node id, in adoption order: they join that root's cascade
    /// after its style-element sheets (ED CSSOM-1 6.2).</summary>
    internal Dictionary<string, List<AdoptedSheet>> AdoptedShadowSheets { get; } = new(StringComparer.Ordinal);

    /// <summary>One stylesheet element's dynamic-path state:
    /// the href a fetch is in flight for (links only) and the
    /// key -- href for a link, text for a &lt;style&gt; -- whose
    /// sheet the cascade currently holds for the element.
    /// Collections sync AppliedKey for every sheet they apply;
    /// the dynamic path keeps it from there.</summary>
    internal sealed class DynamicSheetState
    {
        public string? FetchingHref;
        public string? AppliedKey;
        // A <style> import-expansion cycle in flight (G2): the
        // effective text being expanded; guards a second cycle
        // while the first resolves.
        public string? FetchingStyleText;
    }

    internal Dictionary<string, DynamicSheetState> DynamicSheets { get; } = new(StringComparer.Ordinal);

    /// <summary>One stylesheet element's fetched-and-parsed product
    /// (section 248), shared by the collection passes and the
    /// dynamic-stylesheet path: the sheet, its texts and import
    /// segments, and the response facts a consumer's own policy
    /// needs (the collection applies any completed response; the
    /// dynamic path treats a non-2xx as an error). Parsed is false
    /// only for a resource the dynamic path fetched and did not
    /// parse (a non-2xx body): the collection parses OwnText into
    /// the resource on demand. SheetKey is the element occurrence
    /// the parse is keyed under (sections 197/198).</summary>
    internal sealed class SheetResource
    {
        public CssStylesheet? Sheet;
        public string? TransportError;
        public int StatusCode;
        public Uri? FinalUri;
        public string OwnText = "";
        public string? FullText;
        public List<(string Text, CssImportRule? Context)> ImportedSegments = [];
        public bool Parsed;
        public string SheetKey = "";
    }

    /// <summary>Sheet resources by collection key (section 248): the element
    /// occurrence, the resolved target and the collection base. The value
    /// is the fetch task itself, so consumers racing one sheet share the
    /// flight. Lives and dies with the context (one navigation).</summary>
    internal Dictionary<string, Task<SheetResource>> SheetResources { get; } = new(StringComparer.Ordinal);

    private int pendingDynamicStylesheets;

    /// <summary>Dynamic stylesheet fetches currently in flight
    /// for this page: like a dynamic script's obligation (DS4),
    /// a stylesheet a page inserted before the window load event
    /// delays that event in a browser (Chrome-measured: a link
    /// inserted at DOMContentLoaded held load until the sheet
    /// landed), so the navigation pass consults this counter at
    /// the same single lifecycle firing point.</summary>
    public int PendingDynamicStylesheets => System.Threading.Volatile.Read(ref pendingDynamicStylesheets);

    internal void NoteDynamicStylesheetStarted() => System.Threading.Interlocked.Increment(ref pendingDynamicStylesheets);

    internal void NoteDynamicStylesheetSettled() => System.Threading.Interlocked.Decrement(ref pendingDynamicStylesheets);
    /// <summary>@font-face rules already fetched for this context
    /// (identity: family + sources + weight range + style), so the
    /// post-script style re-collection does not refetch them.</summary>
    internal HashSet<string> FontFacesFetched { get; } = new(StringComparer.Ordinal);
    /// <summary>The context's Font Loading API set: one entry per
    /// @font-face rule (seeded at style collection, settled by the
    /// background fetch) plus script-constructed faces. Dies with
    /// the context; typefaces stay owned by the FontResolver
    /// registration, never by the entries.</summary>
    internal FontFaceSet Fonts { get; } = new();
    /// <summary>The page's canvas backing stores (Canvas 2D
    /// pilot), drawn through the canvas bridge and painted
    /// through the image lookup; disposed with the context.</summary>
    internal CanvasStore CanvasStore { get; } = new();
    /// <summary>The page's WebGL backend: the vendored ANGLE pair
    /// behind IGlBridge, one pbuffer surface per canvas context.
    /// Created eagerly like the canvas store; loading the DLLs is
    /// lazy, so pages without WebGL pay nothing. Disposed with the
    /// context.</summary>
    internal AngleGlBridge GlBridge { get; } = new();
    internal Dictionary<string, SKImage> Images { get; } = new(StringComparer.Ordinal);
    /// <summary>Live video frames by element node id (Tranche 2,
    /// slice C): the newest decoded RGBA frame, presented through
    /// the same lookup the painter uses. Supersedes the poster in
    /// Images while present; disposed on replace and with the
    /// context. Guarded by ResourceGate like Images.</summary>
    internal Dictionary<string, SKImage> VideoFrames { get; } = new(StringComparer.Ordinal);
    /// <summary>One-shot frame demand per element node id: set by the
    /// painter's image lookup while a replaced box paints, consumed
    /// by the playback tick before each pull. Entries for nodes no
    /// tick ever asks about sit idle until the context is disposed;
    /// only media-element ids are ever consumed, so image lookups
    /// can never arm a spurious pull. Guarded by ResourceGate like
    /// VideoFrames.</summary>
    internal HashSet<string> VideoFrameDemand { get; } = new(StringComparer.Ordinal);

    // ---- Blob URLs (FileAPI, page-scoped) ----

    /// <summary>Blob URLs minted by this page's scripts
    /// (URL.createObjectURL), keyed by the exact minted string.
    /// Page-scoped: revoking removes one, disposing the context
    /// clears them all, and the script fetch bridge resolves them
    /// against this same store. Guarded by ResourceGate like the
    /// image dictionaries.</summary>
    private readonly Dictionary<string, (byte[] Data, string Type)> blobUrls = new(StringComparer.Ordinal);

    /// <summary>How many blob URLs are live on this page (tests).</summary>
    public int BlobUrlCount { get { lock (ResourceGate) return blobUrls.Count; } }

    string IBlobUrlRegistry.Create(byte[] data, string type, string origin)
    {
        lock (ResourceGate)
        {
            var url = "blob:" + origin + "/" + Guid.NewGuid().ToString("D");
            blobUrls[url] = (data, type);
            return url;
        }
    }

    bool IBlobUrlRegistry.Revoke(string url)
    {
        lock (ResourceGate) return blobUrls.Remove(url);
    }

    bool IBlobUrlRegistry.TryGet(string url, out byte[] data, out string type)
    {
        lock (ResourceGate)
        {
            if (blobUrls.TryGetValue(url, out var entry))
            {
                data = entry.Data;
                type = entry.Type;
                return true;
            }
        }
        data = [];
        type = "";
        return false;
    }
    /// <summary>The source each node's current image was collected
    /// from (the snapshot's src string). A later collection pass
    /// re-fetches a node whose source has changed — an img whose
    /// src a script rewrote — and skips one whose has not.</summary>
    internal Dictionary<string, string> ImageSources { get; } = new(StringComparer.Ordinal);
    /// <summary>Images replaced by a source change: retired from
    /// the dictionaries (a paint may still hold a reference taken
    /// under the gate) and disposed with the context.</summary>
    internal List<SKImage> RetiredImages { get; } = [];
    internal Dictionary<string, (double Width, double Height)> ImageSizes { get; } = new(StringComparer.Ordinal);
    /// <summary>Nodes whose current-source load settled (T2a): a
    /// load or an error event was (or will be, once the scheduler
    /// delivers it) fired. Success is implied by Images; this set
    /// additionally records failures, so complete stays true for
    /// broken images per spec. Entries die with the context.</summary>
    internal HashSet<string> ImageSettled { get; } = new(StringComparer.Ordinal);
    /// <summary>Decoded variants shared by source and size (G3):
    /// keyed by the collected src string and the variant's ACTUAL
    /// pixel size (a codec subsample can overshoot the bucket).
    /// Nodes point at variants through Images; a variant with no
    /// pointing node is dropped from this map and retired. The
    /// natural (full-decode) size per src lives alongside, so a
    /// later layout can bucket without re-decoding the header.</summary>
    internal Dictionary<(string Url, int Width, int Height), SKImage> SharedImages { get; } = new();
    internal Dictionary<string, (int Width, int Height)> SharedImageNatural { get; } = new(StringComparer.Ordinal);
    /// <summary>Nodes whose current image has an intrinsic ratio
    /// but no intrinsic size (a viewBox-only SVG image): the size
    /// in ImageSizes is the rasterizer's fitted default, not a
    /// natural size, and the engine's ratio-only default sizing
    /// applies to the node.</summary>
    internal HashSet<string> RatioOnlyImages { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, BrowserDocument.Node> SvgRoots { get; } = new(StringComparer.Ordinal);

    // ---- Form controls (this navigation's own) ----

    /// <summary>Control states by source node id, created when box
    /// generation takes a control's metrics and kept for the page's
    /// life: values and carets survive relayouts, and die with the page.</summary>
    internal Dictionary<string, ControlState> Controls { get; } = new(StringComparer.Ordinal);

    /// <summary>The open control popup, if any (a select's drop-down
    /// or a color palette). One at a time, owned by the page.</summary>
    internal PopupState? Popup { get; set; }

    /// <summary>The focused control's source node id, if any. Focus is
    /// per-page state: navigation replaces it with the new page's (none).</summary>
    internal string? FocusedControlId { get; set; }

    /// <summary>Keyboard focus held by a non-control element — in
    /// this slice, a &lt;summary&gt;. Control focus
    /// (FocusedControlId) wins wherever both could apply; the two
    /// are kept mutually exclusive by the focus setters.</summary>
    internal string? FocusedElementId { get; set; }

    /// <summary>The page-level text selection (never a control's
    /// internal selection). DOM-anchored, so it survives relayout;
    /// validated lazily — an endpoint whose node has left the
    /// document collapses it.</summary>
    internal PageSelectionState? PageSelection { get; set; }

    /// <summary>Find-in-page match ranges on this context, set by the
    /// shell. DOM-anchored like the selection; validated lazily at
    /// paint. Never reported as a selection and never copied.</summary>
    internal List<(string NodeId, int Start, int End)>? FindMatches { get; set; }
    internal int FindActiveIndex { get; set; } = -1;
    /// <summary>Bumped whenever the find state above changes, so the
    /// compositor's retained layers repaint (its damage key covers
    /// this revision like the canvas and image revisions).</summary>
    internal int FindRevision { get; set; }

    /// <summary>The element under the pointer and the element being
    /// pressed, if any: the hover/active halves of the interaction
    /// state dynamic pseudo-classes match against. Set by the view's
    /// pointer entry points; a change invalidates the layout snapshot
    /// through LaidOutInteraction.</summary>
    internal string? HoveredNodeId { get; set; }
    internal string? ActiveNodeId { get; set; }

    /// <summary>The interaction snapshot the current layout was built
    /// with; Relayout recomputes styles when it differs.</summary>
    internal Nct.Layout.Browser.InteractionState? LaidOutInteraction { get; set; }

    /// <summary>The live-checked input id set the last interaction
    /// snapshot carried (render-fixes tranche 2026-12-13, cluster F):
    /// rebuilt per layout from Controls + attributes, but the SAME
    /// instance is reused while its contents are unchanged, so the
    /// record equality of InteractionState (which compares the set
    /// by reference) only invalidates the layout when checkedness
    /// actually changed.</summary>
    internal HashSet<string>? LiveCheckedIdsCache { get; set; }
    internal List<string> StyleDiagnostics { get; } = [];
    internal List<string> ImageDiagnostics { get; } = [];

    /// <summary>Serializes image collection passes for this context:
    /// the initial pass starts at publication on a background task,
    /// and the post-script pass queues behind it, fetching only what
    /// is not already collected.</summary>
    internal SemaphoreSlim ImageGate { get; } = new(1, 1);

    /// <summary>The latest image collection pass started for this
    /// context (diagnostics/tests may observe it; the pipeline never
    /// awaits it — publication does not wait for images).</summary>
    internal Task? ImagesTask { get; set; }
    /// <summary>The latest post-layout downsample batch (G3):
    /// null when the last pass needed no shrink. Tests await it
    /// the way they await ImagesTask.</summary>
    internal Task? ImageDownsampleTask { get; set; }
    internal long ImageDiscoveryVersion { get; set; } = -1;

    /// <summary>WebGL readback presentations served by the G4 hook
    /// (diagnostics/tests read this; the GPU sharing path, when it
    /// lands, serves presents without incrementing it).</summary>
    internal long WebGLPresentReadbacks { get; set; }

    /// <summary>The latest background font collection started for
    /// this context (publication does not wait for fonts; see
    /// BrowserPageView.StartFontCollection).</summary>
    internal Task? FontsTask { get; set; }

    /// <summary>Resource collection revisions: bumped each time the
    /// stylesheet or image collection for this context completes, so
    /// a layout snapshot can name the resource state it was built
    /// from (part of PageSnapshot's input identity).</summary>
    /// <summary>True once this context's scripts have run (the pipeline
    /// runs them at publication; RunScriptsAsync is a no-op afterwards).</summary>
    public bool ScriptsRun { get; set; }

    internal int StyleRevision { get; set; }
    internal int ImageRevision { get; set; }

    /// <summary>The resource revisions the current layout snapshot
    /// was built from. Relayout recomputes when either has moved —
    /// an image arrival or a post-script stylesheet pass must change
    /// the geometry even though the document version is untouched.</summary>
    internal int LaidOutStyleRevision { get; set; } = -1;
    internal int LaidOutImageRevision { get; set; } = -1;

    // ---- Child frames (iframe pilot) ----

    /// <summary>Loaded same-origin child frames by iframe node id.
    /// A child's styles and layout are computed during the parent's
    /// Relayout (its viewport is the iframe's content box) and it
    /// paints composited into the parent's paint.</summary>
    internal Dictionary<string, ChildFrame> ChildFrames { get; } = new(StringComparer.Ordinal);
    internal List<string> FrameDiagnostics { get; } = [];
    internal Task? FramesTask { get; set; }
    internal int FrameRevision { get; set; }
    internal int LaidOutFrameRevision { get; set; } = -1;

    /// <summary>The child-context bridge for this page: the pilot
    /// backend over the ChildFrames records above. The surface
    /// reaches children only through here; the bridge owns the
    /// navigation policy, the record lifecycle, and the refusal
    /// diagnostics. Dies with the page (see Teardown).</summary>
    internal IBrowsingContextBridge BrowsingContexts { get; }

    // ---- Script state ----

    internal JavaScriptCoreEngine? JsEngine { get; set; }

    // ---- CSS animations/transitions (Tier-3 rendering slice) ----

    /// <summary>The page's animation state: collected @keyframes
    /// rules, running CSS animations and transitions, and the previous
    /// style snapshot transitions trigger against. Advanced by the
    /// view with the page's animation clock at every style pass; dies
    /// with the page.</summary>
    internal PageAnimationState Animations { get; } = new();

    /// <summary>The animation revision the current layout snapshot was
    /// built from. Bumped when the animation state's records change or
    /// the resampled overlay differs geometrically from the laid-out
    /// one — a merely advancing clock on paint-only animations no
    /// longer invalidates the snapshot (T1b-i quantization).</summary>
    internal long LaidOutAnimationRevision { get; set; } = -1;
    internal long AnimationRevision { get; set; }
    /// <summary>The animation clock the laid-out overlay was sampled
    /// at, with the overlay itself and the record-table version then
    /// current. A pass whose clock, version, and geometric overlay all
    /// match serves the committed layout without recomputing.</summary>
    internal TimeSpan LaidOutAnimationTime { get; set; } = TimeSpan.MinValue;
    internal long LaidOutAnimationMutationVersion { get; set; } = -1;
    internal Dictionary<string, Dictionary<string, string>>? LaidOutAnimationOverlay { get; set; }
    /// <summary>The cascade output the committed generation was
    /// merged from, elements and pseudos separately: Update takes
    /// the elements (pseudo-element animations stay out of the
    /// animation state, exactly like the full path), and the
    /// refresh re-merges pseudos before the overlay. A paint-path
    /// refresh re-samples the animation state against this base
    /// when only the clock advanced (no cascade, no layout), so a
    /// paint-only overlay advance republishes fresh committed
    /// styles instead of painting the stale generation (314).
    /// Valid only while the revisions and epoch it was captured
    /// with still hold — the refresh runs solely on the cache-hit
    /// path, and a paint-only style write falls back to the full
    /// path instead (the base below would predate the write).</summary>
    internal IReadOnlyDictionary<string, ComputedStyle>? LaidOutElementStyles { get; set; }
    internal IReadOnlyDictionary<string, ComputedStyle>? LaidOutPseudoStyles { get; set; }
    /// <summary>Attribute names appearing in attribute selectors
    /// anywhere in the live sheets, lowercased. A mutation writing
    /// data-*/aria-*/role/tabindex is layout-relevant only when its
    /// name is selected here; anything else in that family leaves
    /// boxes identical, so the committed layout stays current
    /// (T1b-i quantization, write side). Rebuilt whenever the style
    /// revision moves.</summary>
    internal int SelectorAttributeCacheRevision { get; set; } = -1;
    internal HashSet<string>? SelectorAttributeNames { get; set; }
    /// <summary>The document-execution owner (scrolling programme
    /// Report 5, WS1): created by the view when owner mode is on,
    /// once this context's engine exists; stopped at disposal so no
    /// retired-document work executes after the context dies.</summary>
    public JsExecutionOwner? ExecutionOwner { get; internal set; }

    // ---- Owner lifecycle state machine (Report 8, WS2) ----
    // The state lives HERE, per context, not in the view and not
    // only in the owner: the defect this fixes was a settle that ran
    // before the owner existed and was silently forgotten. The
    // context remembers a settle from the moment it happens, in
    // every state, so a late-created owner can replay it.
    private readonly object ownerGate = new();
    private int ownerState = (int)OwnerLifecycleState.Uncreated;
    private bool ownerSettleRequested;

    /// <summary>The context's owner lifecycle state.</summary>
    public OwnerLifecycleState OwnerState
    {
        get { lock (ownerGate) return (OwnerLifecycleState)ownerState; }
    }

    /// <summary>True once the pipeline's settle ran for this context,
    /// whether or not an owner existed at the time.</summary>
    public bool OwnerSettleRequested
    {
        get { lock (ownerGate) return ownerSettleRequested; }
    }

    /// <summary>Claims the single creation slot: Uncreated (or a
    /// Retired previous lifecycle) -&gt; Creating. Returns false when a
    /// creation is already in flight or an owner is live, so
    /// concurrent / repeated creation attempts never produce a
    /// duplicate owner. A Retired -&gt; Creating transition clears the
    /// settle flag: recreation is a fresh lifecycle, no state leaks
    /// from the retired owner.</summary>
    internal bool TryBeginOwnerCreation()
    {
        lock (ownerGate)
        {
            var cur = (OwnerLifecycleState)ownerState;
            if (cur is not (OwnerLifecycleState.Uncreated or OwnerLifecycleState.PendingTransfer or OwnerLifecycleState.Retired)) return false;
            // PendingTransfer with a live owner is the claim
            // window, not an empty slot: creating here would
            // replace the owner's signal hook and this reference
            // with a second owner that can never claim, and the
            // claimed owner would sleep unsignalled while work
            // queued behind it. The no-owner settle replay is
            // the case above with ExecutionOwner still null.
            if (cur == OwnerLifecycleState.PendingTransfer && ExecutionOwner is not null) return false;
            if (cur == OwnerLifecycleState.Retired) ownerSettleRequested = false;
            ownerState = (int)OwnerLifecycleState.Creating;
            return true;
        }
    }

    /// <summary>Creation failed before an owner existed: release the
    /// slot so a later attempt may retry.</summary>
    internal void AbandonOwnerCreation()
    {
        lock (ownerGate)
        {
            if ((OwnerLifecycleState)ownerState == OwnerLifecycleState.Creating)
                ownerState = (int)(ownerSettleRequested ? OwnerLifecycleState.PendingTransfer : OwnerLifecycleState.Uncreated);
        }
    }

    /// <summary>Records the pipeline's settle. NEVER reports the
    /// settle complete for a context whose owner does not exist yet:
    /// with no owner (or one still being created) it records
    /// PendingTransfer instead. Idempotent: repeated settles in
    /// Claimed / Retiring / Retired change nothing beyond the flag.
    /// Returns true when an owner exists to receive the transfer.</summary>
    internal bool RecordSettleOwnership()
    {
        lock (ownerGate)
        {
            ownerSettleRequested = true;
            var cur = (OwnerLifecycleState)ownerState;
            if (cur is OwnerLifecycleState.Uncreated or OwnerLifecycleState.Creating)
                ownerState = (int)OwnerLifecycleState.PendingTransfer;
            return ExecutionOwner is not null;
        }
    }

    /// <summary>Called once a newly created owner has started.
    /// Returns true when a settle is already on record, in which
    /// case the caller MUST replay the transfer to the new owner
    /// (the Report 7 late-creation gap).</summary>
    internal bool OnOwnerCreated()
    {
        lock (ownerGate)
        {
            if (ownerSettleRequested)
            {
                if ((OwnerLifecycleState)ownerState != OwnerLifecycleState.Retired)
                    ownerState = (int)OwnerLifecycleState.PendingTransfer;
                return true;
            }
            return false;
        }
    }

    /// <summary>The owner thread claimed the engine: PendingTransfer
    /// (or Creating) -&gt; Claimed. No-op in Retiring / Retired.</summary>
    internal void OnOwnerClaimed()
    {
        lock (ownerGate)
        {
            var cur = (OwnerLifecycleState)ownerState;
            if (cur is OwnerLifecycleState.PendingTransfer or OwnerLifecycleState.Creating)
                ownerState = (int)OwnerLifecycleState.Claimed;
        }
    }

    /// <summary>Disposal began: -&gt; Retiring (sticky towards Retired).</summary>
    internal void BeginOwnerRetire()
    {
        lock (ownerGate)
        {
            if ((OwnerLifecycleState)ownerState != OwnerLifecycleState.Retired)
                ownerState = (int)OwnerLifecycleState.Retiring;
        }
    }

    /// <summary>The owner was disposed during teardown: -&gt; Retired.</summary>
    internal void CompleteOwnerRetire()
    {
        lock (ownerGate) ownerState = (int)OwnerLifecycleState.Retired;
    }

    // ---- Layout snapshot ----

    internal int SourceByteLength { get; set; }
    internal IReadOnlyDictionary<string, ComputedStyle>? Styles { get; set; }
    internal LayoutResult? Layout { get; set; }
    internal long LaidOutVersion { get; set; } = -1;
    internal long LaidOutLayoutEpoch { get; set; } = -1;
    internal double LaidOutWidth { get; set; }
    internal double LaidOutHeight { get; set; }

    // A prefix is a paint-only product, never a LayoutResult. Keeping
    // the fragments and styles together prevents cross-generation paint.
    // Stage 4 Step 4: a boundary script's fenced geometry reads a
    // full layout of its frontier tree, cached apart from Layout so
    // the complete checkpoint still publishes exactly once and the
    // 307 preamble keeps its shape. FrontierLayoutComplete names the
    // tuple; ImportComplete still requires EOF and the lifecycle.
    internal sealed record FrontierLayoutState(
        LayoutResult Layout,
        long LayoutEpoch,
        int StyleRevision,
        int ImageRevision,
        int FrameRevision,
        long AnimationRevision,
        InteractionState Interaction,
        double ViewportWidth,
        double ViewportHeight);

    internal FrontierLayoutState? Frontier { get; set; }

    internal sealed record ProvisionalState(
        IReadOnlyList<Fragment> Fragments,
        IReadOnlyDictionary<string, ComputedStyle> Styles,
        GeneratedBoxes Boxes,
        long LayoutEpoch,
        int StyleRevision,
        int ImageRevision,
        int FrameRevision,
        long AnimationRevision,
        InteractionState Interaction,
        double ViewportWidth,
        double ViewportHeight,
        int FragmentCount,
        double StopY,
        string? LastCompletedBlockId,
        string Reason,
        TaskCompletionSource<bool> Painted);

    private volatile ProvisionalState? provisional;
    internal ProvisionalState? Provisional { get => provisional; set => provisional = value; }
    internal void DiscardProvisional(ProvisionalState state) => Interlocked.CompareExchange(ref provisional, null, state);
    internal readonly record struct PrefixAttemptKey(long LayoutEpoch, int StyleRevision, int ImageRevision,
        int FrameRevision, long AnimationRevision, InteractionState Interaction, double Width, double Height);
    internal PrefixAttemptKey? PrefixAttempt { get; set; }

    // ---- Committed paint state (scrolling programme, Report 2) ----
    // Captured under the engine gate at the end of every full layout:
    // the (layout, styles) pair plus the derivations the painter
    // otherwise computes by walking the live document on every paint
    // (transform composition, page background, fieldset legend gaps).
    // A gate-free snapshot paint reads only these fields plus the
    // ResourceGate-guarded image lookup, so it can proceed while page
    // script holds the engine gate. The revision counters above remain
    // the pending-invalidation record: the next gated paint relayouts
    // if anything moved while the gate was held.
    /// <summary>The committed rendering state as ONE immutable bundle
    /// (scrolling programme, Report 7, WS1): the layout, the styles
    /// and every derivation a gate-free snapshot paint reads (the
    /// composed transform map, the page background, the fieldset
    /// legend gaps, and the band index over the committed layout -
    /// Report 5, WS2: built in the same capture, belonging to the
    /// committed generation, replaced with it - and, since the
    /// Tier-3 reconciliation, the visual-effects plan (slice E),
    /// built from the same locals so gate-free paints render the
    /// committed generation's filters, clips and masks). Before Report 7 these
    /// were six separate fields assigned one by one during the layout
    /// operation, so a gate-free paint could observe a torn mixture
    /// (a new layout read with the previous layout's transforms) and
    /// a layout that failed mid-capture left a partially published
    /// state behind. The bundle is constructed whole at the layout's
    /// single publication point and swapped in with one reference
    /// assignment; a reader takes the bundle reference once and reads
    /// a consistent generation from it.</summary>
    public sealed record CommittedState(
        LayoutResult Layout,
        IReadOnlyDictionary<string, ComputedStyle> Styles,
        IReadOnlyDictionary<string, SKMatrix>? Transforms,
        SKColor Background,
        IReadOnlyDictionary<string, Nct.Layout.Rect>? LegendGaps,
        FragmentBandIndex? FragmentIndex,
        CssVisualEffects.Plan? Effects,
        IReadOnlyDictionary<int, SKPicture>? SvgPictures,
        IReadOnlyDictionary<int, ComputedStyle>? TextDecorations);

    private volatile CommittedState? committed;

    /// <summary>The latest committed rendering state, or null before
    /// the first successful layout publishes one.</summary>
    public CommittedState? Committed { get => committed; internal set => committed = value; }

    // ---- Gate-free paint leases ----
    // A snapshot paint holds no engine gate, so Publish() can dispose
    // this context underneath it. A lease defers the resource teardown
    // (engine, images, canvas store) until the last lease releases;
    // IsDisposed is still set immediately, so no new work starts.
    private readonly object leaseGate = new();
    private int paintLeases;
    private bool disposeDeferred;

    /// <summary>Take a paint lease, or null when the context is
    /// already disposed. Dispose the lease when the paint ends.</summary>
    public IDisposable? AcquirePaintLease()
    {
        lock (leaseGate)
        {
            if (IsDisposed) return null;
            paintLeases++;
            return new PaintLease(this);
        }
    }

    private void ReleasePaintLease()
    {
        bool teardown;
        lock (leaseGate)
        {
            paintLeases--;
            teardown = disposeDeferred && paintLeases == 0;
            if (teardown) disposeDeferred = false;
        }
        if (teardown) Teardown();
    }

    private sealed class PaintLease(PageContext owner) : IDisposable
    {
        private PageContext? owner = owner;
        public void Dispose() => System.Threading.Interlocked.Exchange(ref owner, null)?.ReleasePaintLease();
    }

    /// <summary>Identifies the current layout snapshot: which navigation
    /// produced it, from which document version, at which viewport. Hit
    /// testing and painting only ever read the published context's snapshot,
    /// so geometry from another page or a stale layout is unreachable.</summary>
    public string LayoutSnapshotInfo => Layout is null
        ? $"gen {Generation}: no layout"
        : $"gen {Generation}, doc v{LaidOutVersion}, viewport {LaidOutWidth:0}x{LaidOutHeight:0}";

    public bool IsDisposed { get; private set; }

    /// <summary>Cancels pending work without releasing resources yet — a
    /// superseded pipeline may still be unwinding through its stages. Safe
    /// to call on a disposed context (a failed navigation disposes itself
    /// while still registered as building; the next BeginContext must not
    /// trip over it).</summary>
    public void Cancel()
    {
        if (IsDisposed) return;
        Trace.CancelRunning();
        try { Cancellation.Cancel(); }
        catch (ObjectDisposedException) { /* raced with Dispose */ }
    }

    public void Dispose()
    {
        BeginOwnerRetire();
        // Stop the execution owner first: it must not be mid-batch
        // against the engine while teardown proceeds, and after this
        // it accepts no further retired-document work (Report 5 WS1).
        ExecutionOwner?.Stop();
        bool teardown;
        lock (leaseGate)
        {
            if (IsDisposed) return;
            Trace.CancelRunning();
            IsDisposed = true;
            try { Cancellation.Cancel(); }
            catch (ObjectDisposedException) { /* raced with teardown */ }
            teardown = paintLeases == 0;
            if (!teardown) disposeDeferred = true;
        }
        if (teardown) Teardown();
    }

    /// <summary>The resource teardown, run by Dispose() directly or
    /// deferred until the last gate-free paint lease drains.</summary>
    private void Teardown()
    {
        ExecutionOwner?.Dispose();
        ExecutionOwner = null;
        CompleteOwnerRetire();
        JsEngine?.Dispose();
        JsEngine = null;
        CanvasStore.Dispose();
        GlBridge.Dispose();
        BrowsingContexts.DiscardChildren();
        FontResolver.UnregisterWebFonts(this);
        lock (ResourceGate)
        {
            // Variants are shared between nodes (G3): dispose each
            // distinct instance once.
            var disposed = new HashSet<SKImage>(ReferenceEqualityComparer.Instance);
            foreach (var image in Images.Values) if (disposed.Add(image)) image.Dispose();
            Images.Clear();
            foreach (var image in VideoFrames.Values) if (disposed.Add(image)) image.Dispose();
            VideoFrames.Clear();
            VideoFrameDemand.Clear();
            foreach (var image in RetiredImages) if (disposed.Add(image)) image.Dispose();
            RetiredImages.Clear();
            ImageSources.Clear();
            // Shared variants are owned through Images (live) and
            // RetiredImages (dropped): both lists are disposed
            // above, each distinct instance once, so the map
            // itself is only cleared here.
            SharedImages.Clear();
            SharedImageNatural.Clear();
            blobUrls.Clear();
        }
        Cancellation.Dispose();
    }
}

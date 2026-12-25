using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Scheduling;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>One navigation progress report (responsiveness
/// programme): the stage the pipeline is in, a human-readable
/// detail (what is being fetched or run — a host or a file name,
/// never credentials or page content), and the navigation's
/// elapsed time. Raised at every stage boundary and as counted
/// sub-work completes (stylesheets, fonts, scripts), so a shell
/// can keep a truthful status line current while the page is
/// busy, and can tell a stall (no report for a while, stage
/// unchanged) from progress. Raised on pipeline threads;
/// handlers marshal to their own thread and must be cheap.</summary>
public sealed record NavigationProgressInfo(int Generation, string Stage, string Detail, long ElapsedMs);

/// <summary>Serializable navigation entries for a single browsing context.</summary>
public sealed record SessionHistoryItem(string Url, string? StateJson);
public sealed record SessionHistorySnapshot(IReadOnlyList<SessionHistoryItem> Entries, int Index);
public sealed record LinkHit(string Url, bool Download, string? SuggestedFileName);

/// <summary>
/// The page-view a shell hosts. It owns the sequence of PageContexts: each
/// navigation builds its page inside a fresh context (fetch → import →
/// stylesheet, image and svg collection, every stage re-checking that its
/// generation is still the latest), and only a complete context is
/// published as the current page. Publishing disposes the previous context
/// — cancelling its token and releasing its JS engine and images — at the
/// replacement point.
///
/// Replacement and failure policy (decided with the PageContext slice):
/// the last displayed page stays live until the new one is ready to
/// publish. A failed or superseded navigation never clears, blanks or
/// half-overwrites the displayed page; the failure surfaces through the
/// navigation exception and LastNavigationError. Painting, layout, hit
/// testing and script dispatch all read the published context only, so
/// they can never touch another page's document or stale geometry.
/// </summary>
public sealed class BrowserPageView : IDisposable, IImageInfoProvider, IControlInfoProvider, ISvgGeometryProvider
{
    private readonly BrowserSession session;
    private readonly Nct.Browser.Core.Resources.IResourceFetcher fetcher;
    /// <summary>The view's sessionStorage store: one per view (the
    /// tab equivalent), in-memory only, shared by every page
    /// context the view creates and gone when the view is. The
    /// localStorage store, by contrast, belongs to the fetcher and
    /// outlives any one view.</summary>
    private readonly WebStorage sessionStorageStore = new();

    /// <summary>Clears this tab's in-memory session storage.</summary>
    public void ClearSessionStorage() => sessionStorageStore.ClearAll();
    public void ClearSessionStorage(string origin) => sessionStorageStore.ClearOrigin(origin);
    public int SessionStorageCount(string origin) => sessionStorageStore.Count(origin);
    private readonly PageCapabilities pageCapabilities;
    private readonly HarfBuzzTextMeasurer measurer = new();
    private readonly IcuBidiResolver? bidiResolver = IcuBidiResolver.IsAvailable ? new IcuBidiResolver() : null;
    private readonly object gate = new();

    /// <summary>Test seam (Checks): replaces the system DNS resolver
    /// in every private-network gate this view builds, so gate
    /// behaviour is deterministic without real DNS. Null in
    /// production — gates resolve through the host resolver.</summary>
    private Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? addressResolverOverride;

    internal void SetAddressResolverOverride(Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? resolver)
        => addressResolverOverride = resolver;

    /// <summary>The page's animation clock (CSS animations and
    /// transitions sample it; script-observed currentTime/startTime
    /// read it). System time in production; a Checks seam replaces it
    /// with a ManualClock so animation checks never wait on real time.
    /// The animation clock is deliberately separate from the script
    /// scheduler's injectable clock — the two advance together in
    /// checks (advance both, then pump) and independently in
    /// production (the shell pumps tasks on its timer).</summary>
    private TimeProvider animationClock = TimeProvider.System;
    private long animationClockOrigin = TimeProvider.System.GetTimestamp();

    internal void SetAnimationClock(TimeProvider clock)
    {
        animationClock = clock ?? TimeProvider.System;
        animationClockOrigin = animationClock.GetTimestamp();
    }

    internal TimeSpan AnimationNow =>
        animationClock.GetElapsedTime(animationClockOrigin, animationClock.GetTimestamp());

    private Func<Uri, CancellationToken, Task<System.Net.IPAddress[]>> AddressGateFor(Uri? pageUri)
        => PrivateNetworkGate.ForPage(pageUri, addressResolverOverride);
    private PageContext? current;
    private PageContext? building;
    private int latestGeneration;

    /// <summary>The retained-layer compositor (G2). Owned per view and
    /// reset on context change; the §311 pins read its repaint counters.
    /// PaintCanvas routes the non-snapshot main path through it.</summary>
    internal Compositor Layers { get; } = new();
    private PageContext? compositorContext;

    // Session history for this browsing context, owned by the view
    // because it outlives every document realm: cross-document
    // entries are appended at publish, pushState adds entries that
    // share the current context's generation, and traversal either
    // settles in place (same generation) or reloads the target
    // entry's document and restores it (state + popstate after the
    // new document's scripts). Reload replaces the current entry in
    // place (no new entry, no popstate, state kept). The shell reads
    // this model for its back/forward buttons instead of keeping a
    // list of its own.
    private sealed class SessionHistoryEntry
    {
        public required Uri Url;
        public string? StateJson;
        public int Generation;
    }

    private readonly List<SessionHistoryEntry> sessionHistory = [];
    private int sessionIndex = -1;
    private int pendingHistoryRestore = -1;
    private int pendingRestoreSerial;
    private int pendingReloadReplace = -1;
    private int pendingReloadSerial;
    private int publishSerial;
    private (string? StateJson, Uri FromUrl, Uri ToUrl, int Generation)? pendingPopState;

    /// <summary>Raised when session history changes: a publish, a
    /// pushState/replaceState, or a traversal.</summary>
    public event Action? HistoryChanged;

    public int SessionHistoryIndex { get { lock (gate) return sessionIndex; } }
    public int SessionHistoryCount { get { lock (gate) return sessionHistory.Count; } }

    public SessionHistorySnapshot CaptureSessionHistory()
    {
        lock (gate)
            return new SessionHistorySnapshot(sessionHistory.Select(e => new SessionHistoryItem(e.Url.AbsoluteUri, e.StateJson)).ToArray(), sessionIndex);
    }

    /// <summary>Restores a snapshot into a fresh view and loads its current entry.</summary>
    public async Task RestoreSessionHistoryAsync(SessionHistorySnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Entries is null || snapshot.Entries.Count == 0 || snapshot.Index < 0 || snapshot.Index >= snapshot.Entries.Count)
            throw new ArgumentException("A session snapshot must have a current entry.", nameof(snapshot));
        var entries = snapshot.Entries.Select(item => new SessionHistoryEntry
        {
            Url = new Uri(item.Url, UriKind.Absolute), StateJson = item.StateJson, Generation = -1
        }).ToArray();
        lock (gate)
        {
            if (current is not null || building is not null || sessionHistory.Count != 0)
                throw new InvalidOperationException("Session history can only be restored into a fresh view.");
            sessionHistory.AddRange(entries);
            pendingHistoryRestore = snapshot.Index;
            pendingRestoreSerial = publishSerial + 1;
        }
        try { await NavigateAsync(entries[snapshot.Index].Url, cancellationToken); }
        catch
        {
            lock (gate)
            {
                if (current is null) { sessionHistory.Clear(); sessionIndex = -1; }
                pendingHistoryRestore = -1;
            }
            throw;
        }
    }

    /// <summary>The view's work scheduler (page work programme,
    /// pilot: image fetch and decode). One per view, so its total
    /// budgets span the displayed page and a building one. The
    /// per-page queue bound is sized for image passes, which
    /// enqueue one fetch per unique URI: 512 covers image-heavy
    /// pages, and a rejection surfaces as an image diagnostic
    /// rather than dropping the image silently. Everything else
    /// takes the contracts doc's defaults.</summary>
    private readonly BrowserWorkScheduler workScheduler;
    private readonly Dictionary<int, PageContext> traceContexts = new();
    private readonly Dictionary<int, PipelineTraceWorkSink> traceSinks = new();

    /// <summary>Routes scheduler trace events to the pipeline
    /// trace of the context whose generation they carry; events
    /// for a context that has been disposed are dropped (its
    /// trace is gone with it).</summary>
    private sealed class GenerationRoutingSink(BrowserPageView view) : IWorkTraceSink
    {
        public void OnWorkEvent(WorkTraceEvent e)
        {
            PipelineTraceWorkSink? sink;
            lock (view.traceContexts)
            {
                if (!view.traceContexts.TryGetValue(e.Generation, out var context)) return;
                if (!view.traceSinks.TryGetValue(e.Generation, out sink))
                {
                    sink = new PipelineTraceWorkSink(context);
                    view.traceSinks[e.Generation] = sink;
                }
            }
            sink.OnWorkEvent(e);
        }
    }

    private static readonly List<string> EmptyDiagnostics = [];

    private readonly WorkBudget schedulerBudget;

    private readonly object viewportGate = new();
    private (double Width, double Height) requestedViewport;

    /// <summary>Reports the host's actual layout viewport before navigation or paint.</summary>
    public void SetViewport(double width, double height = 768)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        lock (viewportGate) requestedViewport = (width, height);
    }

    private (double Width, double Height) RequestedViewport()
    {
        lock (viewportGate)
            return requestedViewport.Width > 0 ? requestedViewport :
                (LastViewportWidth > 0 ? LastViewportWidth : 1024,
                 LastViewportHeight > 0 ? LastViewportHeight : 768);
    }



    private readonly ConcurrentDictionary<string, WorkerRecord> workers = new();
    private int workerSeq;
    /// <summary>Outbox for worker-to-page completions (worker messages and
    /// errors, surface 6 lock-ordering fix): a worker thread reports while
    /// holding the worker gate, and the page thread can hold the page gate
    /// while waiting for that same worker gate (terminate() from page
    /// script → Close). Posting the report through QueueTask there would
    /// ABBA-deadlock, so reports go through TryQueueTask and, when the page
    /// gate is momentarily held, park here for the page pump to re-post.
    /// The handoff never blocks the worker thread. Per-worker order holds:
    /// older outboxed items always post before newer direct ones.</summary>
    private readonly ConcurrentQueue<(PageContext context, JavaScriptCoreEngine engine, Action task)> workerCompletions = new();
    private int workerCompletionDrain;
    private readonly ServiceWorkerRegistry serviceWorkerRegistry;
    private readonly ServiceWorkerBridgeImpl serviceWorkerBridge;

    /// <summary>One dedicated worker owned by a page context: the host
    /// fetches its script, evaluates it in a separate script realm on its
    /// own thread, and terminates the realm with the page. A null scope
    /// means the worker is still loading (or failed to load); messages to
    /// it are dropped or buffered while loading.</summary>
    private sealed class WorkerRecord
    {
        public required string Id;
        public required PageContext Context;
        public required string ScriptUrl;
        public WorkerScope? Scope;
        /// <summary>Messages posted while the script is still loading;
        /// flushed in order once the realm exists (dropped on failure).</summary>
        public readonly List<string?> Pending = [];
        public bool Failed;
    }

    public BrowserPageView(BrowserSession session, Nct.Browser.Core.Resources.IResourceFetcher? fetcher = null, PageCapabilities? pageCapabilities = null, WorkBudgetCoordinator? workCoordinator = null, WorkBudget? workBudget = null)
    {
        this.session = session;
        if (AppContext.GetData("Nct.Browser.InitialViewport") is ValueTuple<double, double> initialViewport)
            SetViewport(initialViewport.Item1, initialViewport.Item2);
        this.fetcher = fetcher ?? session.ResourceFetcher;
        this.pageCapabilities = pageCapabilities ?? PageCapabilities.None;
        serviceWorkerRegistry = new ServiceWorkerRegistry(this);
        serviceWorkerBridge = new ServiceWorkerBridgeImpl(this);
        // The scheduler's TOTAL limits are process-wide: the
        // coordinator is shared across views (the static default),
        // so two views cannot each consume the full budget. The
        // per-page limits stay with this view's scheduler.
        schedulerBudget = workBudget ?? new WorkBudget(MaxQueuedPerPage: 512);
        workScheduler = new BrowserWorkScheduler(
            schedulerBudget,
            trace: new GenerationRoutingSink(this),
            coordinator: workCoordinator);
    }

    /// <summary>How many fetch handles one image pass may have
    /// outstanding (queued or running) at once. Incremental
    /// admission (lifecycle fix 5): a pass admits more fetches as
    /// earlier ones settle, so a page of any size is collected —
    /// the scheduler's queue bound is a safety valve, not a page
    /// size limit. Sized off the queue bound with margin for the
    /// decodes the admitted fetches produce (queued fetches plus
    /// queued decodes stay well under the bound).</summary>
    private int AdmissionWindow => Math.Clamp(schedulerBudget.MaxQueuedPerPage / 4, 2, 32);

    /// <summary>The viewport of the most recent layout (0 until the first).</summary>
    private double scrollX;
    private double scrollY;

    /// <summary>The shell's scroll offset, in CSS pixels. The view
    /// does not own scrolling (the shell's ScrollViewer does), but
    /// script-visible geometry (getBoundingClientRect, the layout
    /// observers, window.scrollX/Y) is defined against it, so the
    /// shell reports it here. A change queues a layout-observer
    /// notification on the page's task queue.</summary>
    public void SetScrollOffset(double x, double y)
    {
        if (Math.Abs(scrollX - x) < 0.5 && Math.Abs(scrollY - y) < 0.5) return;
        scrollX = x;
        scrollY = y;
        // Under snapshot painting the notification must not park the
        // UI thread on the gate: SetScrollOffset is called from the
        // shell's Scrolled handler, on the scroll path itself.
        if (SnapshotPaintEnabled) QueueLayoutNotificationUngated();
        else QueueLayoutNotification();
    }

    public (double X, double Y) ScrollOffset => (scrollX, scrollY);

    /// <summary>Complete a provisional layout before host scroll input.</summary>
    public bool CompleteProvisionalForInput()
    {
        if (current?.Provisional is null) return false;
        var viewport = RequestedViewport();
        Relayout(viewport.Width, viewport.Height);
        return true;
    }

    private void QueueLayoutNotification()
    {
        if (current?.JsEngine is { } engine)
            engine.QueueTask(() => engine.NotifyLayoutChanged());
    }

    /// <summary>The layout-observer notification without ever
    /// blocking the caller on the engine gate: posted immediately
    /// when the gate is free, otherwise handed to a threadpool waiter
    /// that posts it when the gate releases.</summary>
    private void QueueLayoutNotificationUngated()
    {
        if (current?.JsEngine is { } engine)
        {
            Action notification = () => engine.NotifyLayoutChanged();
            if (!engine.TryQueueTask(notification))
                _ = Task.Run(() => engine.QueueTask(notification));
        }
    }

    public double LastViewportWidth { get; private set; }

    public double LastViewportHeight { get; private set; }

    /// <summary>Author stylesheets collected for the current page (debug surface).</summary>
    public int AuthorSheetCount => current?.AuthorSheets.Count ?? 0;

    /// <summary>The animated computed value of a kebab-case property
    /// for the element in the given context's snapshot (cascade plus
    /// the animation/transition overlay), or null when unknown. Backs
    /// getComputedStyle(); Checks read it through the same path.</summary>
    internal string? GetAnimatedProperty(string nodeId, string property)
        => current is { } c ? GetAnimatedPropertyFor(c, nodeId, property) : null;

    /// <summary>The cascaded declaration count behind
    /// IAnimationBridge.GetComputedPropertyCount (same snapshot,
    /// same fence, so the count and the value reads agree).</summary>
    internal int? GetComputedPropertyCountFor(PageContext context, string nodeId)
    {
        if (!ReferenceEquals(current, context) && context.Layout is null)
            EnsureFrontierLayout(context);
        if (context.Styles is not { } styles) return null;
        return styles.TryGetValue(nodeId, out var style) ? style.Values.Count : null;
    }

    internal string? GetAnimatedPropertyFor(PageContext context, string nodeId, string property)
    {
        if (context.Styles is not { } styles) return null;
        var key = property.Trim().ToLowerInvariant();
        if (styles.TryGetValue(nodeId, out var style) && style.Get(key) is { } value) return value;
        // The overlay cache covers sampled records between style
        // passes; the snapshot above covers everything laid out.
        if (context.Animations.GetAnimatedValue(nodeId, key) is { } animated) return animated;
        // Fallen through to the base: surface the CSS initial value.
        // Only opacity's initial is modelled (the animation fill
        // pins need the base showing through); every other
        // property keeps the established unknown-means-null read.
        if (key == "opacity") return "1";
        return null;
    }

    /// <summary>Running animations for script and Checks: the
    /// element's own (plus descendants when <paramref name="subtree"/>
    /// is set), or the whole page when <paramref name="nodeId"/> is
    /// null. Transitions first, then CSS animations.</summary>
    internal IReadOnlyList<AnimationSnapshot> GetPageAnimations(string? nodeId, bool subtree)
    {
        if (current is null) return [];
        IEnumerable<string>? descendants = null;
        if (nodeId is not null && subtree && current.Document is { } document)
        {
            var root = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId);
            if (root is not null)
                descendants = document.Descendants(root).Select(n => n.Id).ToHashSet();
        }
        return current.Animations.GetAnimations(nodeId, AnimationNow, subtree,
            _ => descendants ?? Enumerable.Empty<string>());
    }

    internal bool PausePageAnimation(string id) => current is not null && current.Animations.Pause(id, AnimationNow);
    internal bool PlayPageAnimation(string id) => current is not null && current.Animations.Play(id, AnimationNow);
    internal bool GetPageAnimationPending(string id) =>
        current is not null && current.Animations.GetPending(id);
    internal bool CancelPageAnimation(string id) => current is not null && current.Animations.Cancel(id);
    internal bool SeekPageAnimation(string id, double milliseconds) => current is not null && current.Animations.SetCurrentTime(id, milliseconds, AnimationNow);

    internal string CreateScriptPageAnimation(ScriptAnimationData data) =>
        current is not null ? current.Animations.CreateScriptAnimation(data, AnimationNow)
        : throw new InvalidOperationException("No page is loaded.");

    internal bool UpdateScriptPageTiming(string id, ScriptTimingData timing, out string? error)
    {
        error = null;
        return current is not null && current.Animations.UpdateScriptTiming(id, timing, out error);
    }

    internal bool SetScriptPageKeyframes(string id, List<ScriptKeyframeData> keyframes, out string? error)
    {
        error = null;
        return current is not null && current.Animations.SetScriptKeyframes(id, keyframes, out error);
    }

    internal bool SetScriptPageEffect(string id, ScriptEffectData effect, out string? error)
    {
        error = null;
        return current is not null && current.Animations.SetScriptEffect(id, effect, out error);
    }

    internal IReadOnlyList<ScriptKeyframeSnapshot> GetScriptPageKeyframes(string id) =>
        current is not null ? current.Animations.GetScriptKeyframes(id) : [];

    internal ScriptTimingSnapshot? GetScriptPageTiming(string id) =>
        current is not null ? current.Animations.GetScriptTiming(id) : null;

    internal ComputedTimingSnapshot? GetComputedScriptPageTiming(string id) =>
        current is not null ? current.Animations.GetComputedScriptTiming(id, AnimationNow) : null;

    internal bool SetScriptPageRate(string id, double rate) =>
        current is not null && current.Animations.SetScriptPlaybackRate(id, rate, AnimationNow);

    internal bool SetScriptPageStartTime(string id, double startMs) =>
        current is not null && current.Animations.SetScriptStartTime(id, startMs, AnimationNow);

    internal double? GetScriptPageStartTime(string id) =>
        current is not null ? current.Animations.GetScriptStartTime(id, AnimationNow) : null;

    internal bool SetScriptPageTarget(string id, string? nodeId, bool hasEffect) =>
        current is not null && current.Animations.SetScriptTarget(id, nodeId, hasEffect);

    internal bool SetScriptPageTimeline(string id, double originMs, bool nullTimeline) =>
        current is not null && current.Animations.SetScriptTimeline(id, originMs, nullTimeline);

    internal bool SetScriptPagePersisted(string id) =>
        current is not null && current.Animations.SetScriptPersisted(id);

    internal bool SetScriptPageId(string id, string scriptId) =>
        current is not null && current.Animations.SetScriptId(id, scriptId);

    internal bool FinishScriptPageAnimation(string id, out string? error)
    {
        error = null;
        return current is not null && current.Animations.FinishScriptAnimation(id, AnimationNow, out error);
    }

    internal bool FinishCssPageAnimation(string id, out string? error)
    {
        error = null;
        return current is not null && current.Animations.FinishCssAnimation(id, AnimationNow, out error);
    }

    internal IAnimationBridge.CssEffectSnapshot? GetCssPageEffect(string id) =>
        current?.Animations.GetCssEffect(id);

    internal (string Id, long Generation)? GetCssPageRecordIdentity(string id) =>
        current?.Animations.CssRecordIdentity(id);

    internal bool SetCssPageEffect(string id, List<ScriptKeyframeData> keyframes, ScriptTimingData timing, out string? error)
    {
        error = null;
        return current is not null && current.Animations.SetCssEffect(id, keyframes, timing, out error);
    }

    internal bool ClearCssPageEffect(string id) =>
        current is not null && current.Animations.ClearCssEffect(id);

    internal bool SetCssPageEffectTarget(string id, string? nodeId) =>
        current is not null && current.Animations.SetCssEffectTarget(id, nodeId);

    internal ComputedTimingSnapshot? GetComputedCssPageTiming(string id) =>
        current is not null ? current.Animations.GetComputedCssTiming(id, AnimationNow) : null;

    internal IReadOnlyList<ScriptKeyframeSnapshot> ResolvePageKeyframes(List<ScriptKeyframeData> keyframes) =>
        current is not null ? current.Animations.ResolveKeyframes(keyframes) : [];

    internal double GetGroupPageAutoMs(ScriptEffectData effect) =>
        current is not null ? current.Animations.GroupAutoDurationMs(effect) : 0;

    internal bool ReverseScriptPageAnimation(string id) =>
        current is not null && current.Animations.ReverseScriptAnimation(id, AnimationNow);

    /// <summary>commitStyles for a script animation: samples the
    /// record now and merges the values into the target's inline
    /// style (existing declarations for other properties stay).</summary>
    internal bool CommitScriptPageAnimationStyles(string id)
    {
        if (current?.Document is not { } document) return false;
        var tree = current.Animations.SampleScriptTreeNow(id, AnimationNow);
        if (tree is not null)
        {
            bool merged = false;
            foreach (var (node, nodeValues) in tree) merged |= MergePageStyle(document, node, nodeValues);
            return merged;
        }
        var values = current.Animations.SampleScriptNow(id, AnimationNow);
        if (values is null) return false;
        var target = current.Animations.ScriptTargetNode(id);
        if (target is null) return false;
        return MergePageStyle(document, target, values);
    }

    internal bool CommitCssPageAnimationStyles(string id)
    {
        if (current?.Document is not { } document) return false;
        var values = current.Animations.SampleCssNow(id, AnimationNow);
        string? nodeId = values is null ? null : FindCssAnimationNode(id);
        if (values is null)
        {
            // Transitions commit their running value the same way.
            values = current.Animations.SampleTransitionNow(id, AnimationNow);
            nodeId = values is null ? null : current.Animations.TransitionNode(id);
        }
        if (values is null || nodeId is null) return false;
        return MergePageStyle(document, nodeId, values);
    }

    private string? FindCssAnimationNode(string id)
    {
        // CSS record ids carry their node and index ("css:{node}:{index}").
        if (!id.StartsWith("css:", StringComparison.Ordinal)) return null;
        var rest = id["css:".Length..];
        var colon = rest.LastIndexOf(':');
        return colon <= 0 ? null : rest[..colon];
    }

    private static bool MergePageStyle(BrowserDocument document, string target, Dictionary<string, string> values)
    {
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == target);
        if (node is null) return false;
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (node.GetAttribute("style") ?? "").Split(';'))
        {
            var decl = part.Trim();
            if (decl.Length == 0) continue;
            var colon = decl.IndexOf(':');
            if (colon <= 0) continue;
            merged[decl[..colon].Trim()] = decl[(colon + 1)..].Trim();
        }
        foreach (var (property, value) in values) merged[property] = value;
        document.SetAttribute(node, "style", string.Join("; ", merged.Select(kv => $"{kv.Key}: {kv.Value}")));
        return true;
    }

    /// <summary>Images decoded for the current page (debug surface).</summary>
    public int ImageCount
    {
        get
        {
            var context = current;
            if (context is null) return 0;
            lock (context.ResourceGate) return context.Images.Count;
        }
    }

    /// <summary>Inline &lt;svg&gt; roots collected for the current page (debug surface).</summary>
    public int SvgCount => current?.SvgRoots.Count ?? 0;

    /// <summary>Diagnostics from the most recent RunScriptsAsync (debug surface).</summary>
    public IReadOnlyList<string> ScriptDiagnostics { get; private set; } = [];

    /// <summary>The published page context's generation (0 before any page).</summary>
    public int CurrentGeneration => current?.Generation ?? 0;
    public int LatestNavigationGeneration { get { lock (gate) return latestGeneration; } }

    /// <summary>Identifies the published layout snapshot (debug surface).</summary>
    public string LayoutSnapshotInfo => current?.LayoutSnapshotInfo ?? "no page";

    /// <summary>The message of the most recent failed navigation, if it was
    /// the latest one; a failed navigation leaves the displayed page live.</summary>
    public string? LastNavigationError { get; private set; }

    /// <summary>The typed snapshot of the currently published
    /// layout, or null before the first layout. See PageSnapshot
    /// for the contract and coordinate spaces.</summary>
    public PageSnapshot? GetSnapshot()
    {
        var context = current;
        if (context?.Layout is not { } layout) return null;
        var diagnostics = new List<string>();
        diagnostics.AddRange(context.StyleDiagnostics);
        diagnostics.AddRange(context.ImageDiagnostics);
        diagnostics.AddRange(layout.Diagnostics);
        return new PageSnapshot(
            context.Generation,
            context.Uri?.OriginalString,
            context.LaidOutVersion,
            context.StyleRevision,
            context.ImageRevision,
            context.LaidOutWidth,
            context.LaidOutHeight,
            layout.ContentHeight,
            layout.Fragments.Count,
            layout.Lines.Count,
            diagnostics);
    }

    public Uri? CurrentUri => current?.Uri;
    public BrowserDocument? Document => current?.Document;
    public LayoutResult? Layout => current?.Layout;
    public bool HasProvisionalLayout => current?.Provisional is not null;
    public bool ProvisionalContainsSourceForChecks(string sourceNodeId) =>
        current?.Provisional?.Fragments.Any(fragment => fragment.SourceNodeId == sourceNodeId) == true;

    // Checks can exercise the fence while a previous complete generation
    // remains published. Production enters this path at the checkpoint.
    public bool PublishProvisionalForChecks()
    {
        var context = current;
        if (context is null) return false;
        void Publish(bool engineGateHeld)
        {
            lock (context.LayoutGate)
            {
                var viewport = RequestedViewport();
                RelayoutCore(context, viewport.Width, viewport.Height, ungated: !engineGateHeld, prefixOnly: true);
            }
        }
        if (context.JsEngine?.SyncRoot is { } sync) { lock (sync) Publish(true); }
        else Publish(false);
        return context.Provisional is not null;
    }

    // Stage 4 Step 3 Unit 3: prefix publication for the importing
    // context of a streaming navigation. Same path as the
    // Checks-callable provisional above, but the importing context is
    // never current mid-import, so it takes the context explicitly.
    // The revision tuple (generation, frontier, document, style)
    // still labels the result FrontierLayoutComplete, never final.
    public bool PublishFrontierPrefixForChecks(PageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Document is null) return false;
        lock (context.LayoutGate)
        {
            var viewport = RequestedViewport();
            RelayoutCore(context, viewport.Width, viewport.Height, ungated: false, prefixOnly: true, importing: true);
        }
        return context.Provisional is not null;
    }

    /// <summary>Stage 4 Step 4: fences a boundary script's geometry
    /// read to a full layout of its frontier tree, cached apart
    /// from Layout. Skips the work when the cached tuple already
    /// describes the current tree and revisions.</summary>
    internal void EnsureFrontierLayout(PageContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Document is null) return;
        lock (context.LayoutGate)
        {
            if (context.Layout is not null) return;
            var viewport = RequestedViewport();
            var interaction = new InteractionState(context.HoveredNodeId, context.FocusedControlId, context.ActiveNodeId,
                context.Uri is { Fragment.Length: > 1 } uri ? Uri.UnescapeDataString(uri.Fragment[1..]) : null,
                LiveCheckedIdsOf(context, context.Document));
            if (context.Frontier is { } cached
                && cached.LayoutEpoch == context.Document.LayoutEpoch
                && cached.StyleRevision == context.StyleRevision && cached.ImageRevision == context.ImageRevision
                && cached.FrameRevision == context.FrameRevision && cached.AnimationRevision == context.AnimationRevision
                && cached.Interaction == interaction
                && Math.Abs(cached.ViewportWidth - viewport.Width) < 0.5 && Math.Abs(cached.ViewportHeight - viewport.Height) < 0.5)
                return;
            RelayoutCore(context, viewport.Width, viewport.Height, ungated: false, prefixOnly: false, importing: true, storeFrontier: true);
        }
    }

    /// <summary>Stage 4 Step 3 Unit 3: the streaming import's record,
    /// for Checks. Empty on the one-shot path.</summary>
    public IReadOnlyList<long> LastStreamingPresentationsForChecks { get; private set; } = [];
    public bool LastStreamingInvalidatedForChecks { get; private set; }
    public long LastStreamingFirstPresentationMsForChecks { get; private set; } = -1;
    public long LastStreamingImportEndMsForChecks { get; private set; } = -1;
    public long LastStreamingFeedUsForChecks { get; private set; }
    public long LastStreamingSyncUsForChecks { get; private set; }
    public long LastStreamingScriptUsForChecks { get; private set; }
    public int LastStreamingBoundariesForChecks { get; private set; }

    /// <summary>P1 parse-split instrument (pipeline visibility goal):
    /// flag-gated nav-log line carrying the streaming import's internal
    /// split (feed / sync / boundary scripts) that the parse stage
    /// otherwise conflates. Off = no recording: zero new log lines, no
    /// behaviour or timing change. On (NCT_PARSE_SPLIT=1) = one extra
    /// "nav parse-split" line per navigation, read from the same
    /// already-stored LastStreaming*ForChecks fields (0 on the
    /// non-streaming path). Measurement only.</summary>
    public static readonly bool ParseSplitEnabled =
        Environment.GetEnvironmentVariable("NCT_PARSE_SPLIT") == "1";

    /// <summary>Stage 4 Step 4: the host side of document.write and
    /// writeln during a streaming import. Routes to the active
    /// import driver when one owns the context; otherwise records
    /// a host diagnostic and ignores the write (there is no
    /// implicit document.open in this subset).</summary>
    internal sealed class ParserInsertionBridge(BrowserPageView view, PageContext context) : Nct.Browser.Core.JavaScript.IParserInsertionBridge
    {
        public void Write(string html) => view.WriteAtInsertionPoint(context, html);
    }

    StreamingPrefixDriver? activeDriver;
    PageContext? activeDriverContext;

    /// <summary>Stage 4 Step 4: creates the script pass for a
    /// streaming import, ensuring the engine against the importing
    /// mirror document. The caller runs boundaries through the pass
    /// during the import and finishes it after EOF.</summary>
    internal ScriptPass CreateImportScriptPass(PageContext context, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        var engine = EnsureEngine(context, context.Document ?? throw new InvalidOperationException("No importing document."));
        return new ScriptPass(this, context, engine, token, midImport: true);
    }

    internal void TrackImportDriver(PageContext context, StreamingPrefixDriver? driver)
    {
        lock (importDriverGate)
        {
            if (driver is not null) { activeDriver = driver; activeDriverContext = context; }
            else if (ReferenceEquals(activeDriverContext, context)) { activeDriver = null; activeDriverContext = null; }
        }
    }

    readonly object importDriverGate = new();

    void WriteAtInsertionPoint(PageContext context, string html)
    {
        StreamingPrefixDriver? driver;
        lock (importDriverGate)
            driver = ReferenceEquals(activeDriverContext, context) && context is { IsDisposed: false } ? activeDriver : null;
        if (driver is null)
        {
            BrowserDebugLog.Log("script", $"document.write outside an active import ignored (gen={context.Generation})");
            return;
        }
        driver.Write(html);
    }

    /// <summary>Stage 4 Step 3 Unit 3: paint an importing context's
    /// provisional prefix, for Checks. Mirrors the current-page
    /// provisional paint without the currency check; returns false
    /// when no provisional is present or it went stale.</summary>
    public bool PaintImportingPrefixForChecks(PageContext context, SKCanvas canvas, double viewportWidth, SKRect? visibleRect = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(canvas);
        if (context.Document is not { } document || context.Provisional is not { } prefix) return false;
        using var lease = context.AcquirePaintLease();
        if (lease is null) return false;
        if (!Monitor.TryEnter(context.LayoutGate, 0)) return false;
        try
        {
            if (!ReferenceEquals(context.Provisional, prefix)) return false;
            var viewport = RequestedViewport();
            var interaction = new InteractionState(context.HoveredNodeId, context.FocusedControlId, context.ActiveNodeId,
                context.Uri is { Fragment.Length: > 1 } uri ? Uri.UnescapeDataString(uri.Fragment[1..]) : null,
                LiveCheckedIdsOf(context, document));
            if (document.LayoutEpoch != prefix.LayoutEpoch
                || context.StyleRevision != prefix.StyleRevision || context.ImageRevision != prefix.ImageRevision
                || context.FrameRevision != prefix.FrameRevision || context.AnimationRevision != prefix.AnimationRevision
                || interaction != prefix.Interaction || Math.Abs(viewportWidth - prefix.ViewportWidth) >= 0.5
                || Math.Abs(viewport.Height - prefix.ViewportHeight) >= 0.5)
            {
                context.DiscardProvisional(prefix);
                BrowserDebugLog.Log("layout", $"prefix discarded gen={context.Generation} reason=stale");
                return false;
            }
            if (visibleRect is { } rect && (rect.Bottom <= 0 || rect.Top >= prefix.StopY)) return false;
            if (!OverflowClip.OnlyEmptyRules(document, prefix.Boxes, prefix.Styles))
            {
                context.DiscardProvisional(prefix);
                BrowserDebugLog.Log("layout", $"prefix discarded gen={context.Generation} reason=overflow-proof");
                return false;
            }
            if (!FragmentPainter.PaintProvisional(canvas, context, prefix, ImageLookupFor(context),
                PageBackgroundFor(context, prefix.Styles), context.SvgRoots, document, nodeId => ControlPaintOf(context, nodeId),
                visibleRect, FragmentPainter.ComputeShadowNodes(prefix.Styles), ImageLookupFor(context)))
            {
                context.DiscardProvisional(prefix);
                return false;
            }
            prefix.Painted.TrySetResult(true);
            return true;
        }
        finally { Monitor.Exit(context.LayoutGate); }
    }

    /// <summary>One coherent layout-capture generation for headless
    /// tooling (the layout-compare flags): the current context's
    /// document, its committed bundle (layout + styles + composed
    /// transforms as ONE immutable unit, published by a single
    /// reference swap) and the document version that layout was
    /// computed from. Null when no page is published or no layout
    /// has committed yet. The caller brackets its walk with
    /// Document.Version reads: if the version moves during the
    /// walk, or differs from the returned layout version, the
    /// capture is not one generation and must be discarded, never
    /// compared - reading Document and Layout as separate
    /// properties can pair a mutating document with a layout from
    /// a different version (the owner architecture mutates the
    /// document on its own thread).</summary>
    public (BrowserDocument Document, PageContext.CommittedState Committed, long LayoutDocumentVersion, long LayoutEpoch)? LayoutCaptureSnapshot
    {
        get
        {
            var context = current;
            if (context?.Document is not { } document || context.Committed is not { } committed) return null;
            return (document, committed, context.LaidOutVersion, context.LaidOutLayoutEpoch);
        }
    }
    /// <summary>Runs `work` while holding the current context's
    /// engine gate -- the same serializer Relayout and Paint hold
    /// while they read the live document -- or runs it directly
    /// when the context has no engine (a scriptless page, or no
    /// page yet). The context is captured once, as in Relayout:
    /// the work runs under this context's gate, whatever
    /// navigation does meanwhile. For out-of-view walks of the
    /// live document -- the headless layout capture
    /// (LayoutCompare.BuildNctDump): the page's script thread
    /// mutates the document under this gate, so a walk that
    /// enumerates it ungated can meet a collection mid-mutation
    /// (the layout-compare exception family, register LC-69).
    /// Holding the gate holds the script thread off for the
    /// walk's whole duration; on a WHATWG-class document that is
    /// minutes, which is acceptable on the capture path -- the
    /// shell never calls this -- and is the price of a coherent
    /// dump.</summary>
    public T WithEngineGate<T>(Func<T> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        var context = current;
        if (context?.JsEngine?.SyncRoot is { } sync) { lock (sync) return work(); }
        return work();
    }

    /// <summary>True when `exception` is one of the raw signatures
    /// of a live-document walk that raced a script-thread mutation
    /// (the LC-69 family): the enumerator's "Collection was
    /// modified", the concurrent-dictionary corruption message, or
    /// the document store's "Node is not active in this document"
    /// for a wrapper whose node a mutation removed mid-walk. The
    /// capture's generation bracket converts mutations that
    /// complete between enumerations into a coherent-capture
    /// failure; these are the ones that land mid-enumeration
    /// instead. The headless capture's retry treats them like
    /// that failure -- a bounded retry, never a silent swallow: a
    /// persistent race still ends the capture incomplete.</summary>
    public static bool IsDocumentWalkRace(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is InvalidOperationException invalid)
            return invalid.Message.StartsWith("Collection was modified", StringComparison.Ordinal)
                || invalid.Message.StartsWith("Operations that change non-concurrent collections", StringComparison.Ordinal);
        return exception is ArgumentException argument
            && argument.Message == "Node is not active in this document.";
    }

    /// <summary>True while resource collection for the current
    /// page (images, fonts, child frames) is still in flight on
    /// its background tasks. A capture that must represent a
    /// settled page (the headless layout compare) polls this:
    /// arriving resources change layout, so a page with
    /// collection in flight is not settled however quiet its
    /// script queue looks.</summary>
    public bool ResourcesPending
    {
        get
        {
            var context = current;
            if (context is null) return false;
            static bool Pending(Task? task) => task is { IsCompleted: false };
            return Pending(context.ImagesTask) || Pending(context.FontsTask) || Pending(context.FramesTask);
        }
    }

    public IReadOnlyDictionary<string, ComputedStyle>? Styles => current?.Styles;
    /// <summary>Diagnostics from the current page's stylesheet collection.</summary>
    public List<string> StyleDiagnostics => current?.StyleDiagnostics ?? EmptyDiagnostics;

    /// <summary>Diagnostics from the current page's image collection.</summary>
    public List<string> ImageDiagnostics => current?.ImageDiagnostics ?? EmptyDiagnostics;

    /// <summary>Raised when a new page context is published — the
    /// page became paintable (document and styles ready; images may
    /// still be arriving). Raised on the publishing thread; handlers
    /// marshal to their own thread.</summary>
    public event Action? PagePublished;

    /// <summary>Raised when the current page's collected resources
    /// change after publication (an image arrived and was accepted).
    /// Raised on the collecting thread; handlers marshal.</summary>
    public event Action? ContentChanged;

    /// <summary>Navigation progress reports for the building or
    /// running navigation (see NavigationProgressInfo). Reports
    /// continue after publication while the published page's
    /// scripts, fonts and images finish.</summary>
    public event Action<NavigationProgressInfo>? NavigationProgress;

    private void ReportProgress(PageContext context, string stage, string detail)
    {
        var handler = NavigationProgress;
        if (handler is null) return;
        try { handler(new NavigationProgressInfo(context.Generation, stage, detail, context.Clock.ElapsedMilliseconds)); }
        catch { /* a progress handler must never break the pipeline */ }
    }
    private PipelineTrace? latestTrace;
    public TraceSnapshot? GetPipelineTrace() => latestTrace?.Snapshot();

    // ---- Navigation ----

    /// <summary>User-initiated navigation (the shell path): the one
    /// navigation pipeline, but its fetch first consults the
    /// service-worker registry, with the current page's URL as the
    /// client URL -- the same consult the script-initiated path
    /// performs. With no current page (the initial navigation)
    /// there is no client URL and no consult happens. A handler
    /// that responds supplies the synthesised page; otherwise the
    /// navigation falls through to the PLAIN transport, keeping
    /// the user navigation's capability exemption by design.</summary>
    public Task<IReadOnlyList<string>> NavigateAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        PageContext? client;
        lock (gate) client = current;
        return NavigateCoreAsync(uri, token => FetchUserNavigationAsync(client, uri, token), cancellationToken);
    }

    /// <summary>Reloads the current page through the one navigation
    /// pipeline (the shell's reload: the plain, capability-exempt
    /// transport, like NavigateAsync). The reloaded document replaces
    /// the current entry in place — no new entry is appended, no
    /// popstate fires, and the entry's history state is kept. A
    /// concurrent newer navigation wins: its publish consumes the
    /// replace marker first and the reload then publishes as an
    /// ordinary entry (or unwinds cancelled). With no page loaded
    /// the call is a no-op.</summary>
    public Task<IReadOnlyList<string>> ReloadAsync(CancellationToken cancellationToken = default)
    {
        Uri? target;
        PageContext? client;
        lock (gate)
        {
            if (current is null) return Task.FromResult<IReadOnlyList<string>>([]);
            target = current.Uri;
            client = current;
            pendingReloadReplace = sessionIndex;
            pendingReloadSerial = publishSerial + 1;
        }
        if (target is null)
        {
            lock (gate) pendingReloadReplace = -1;
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
        return NavigateCoreAsync(target, token => FetchUserNavigationAsync(client, target, token), cancellationToken);
    }

    /// <summary>The user navigation's fetch stage: the registry
    /// consult shared with the script-initiated path (the current
    /// page's URL is the client URL), with fall-through to the
    /// PLAIN transport -- never the checked transport, so the
    /// user navigation keeps its capability exemption by design.
    /// On reload the current page's URL is both the client URL
    /// and the target.</summary>
    private async Task<FetchedPage> FetchUserNavigationAsync(PageContext? client, Uri target, CancellationToken cancellationToken)
    {
        if (client is not null && client.Uri is not null && target.Scheme is ("http" or "https")
            && serviceWorkerRegistry.TryGetHandler(client.Uri, target, out var swNavigation))
        {
            var (swResult, swFailure) = await serviceWorkerRegistry.InterceptAsync(client, swNavigation, target, [], cancellationToken).ConfigureAwait(false);
            if (swFailure is not null)
                throw new InvalidOperationException(swFailure);
            if (swResult is not null)
            {
                return new FetchedPage(
                    target,
                    swResult.Status,
                    swResult.ContentType,
                    swResult.CharacterSet,
                    swResult.Bytes);
            }
        }
        return await fetcher.FetchAsync(target, cancellationToken);
    }

    /// <summary>Script-initiated navigation (the location bridge):
    /// the one navigation pipeline, but its fetch rides the CHECKED
    /// transport — per-hop PageNetworkPolicy.CheckNavigation
    /// (capability + scheme; no mixed-content rule, so an https page
    /// may still navigate to an http target) composed with the
    /// private-network address gate keyed on the NAVIGATING page.
    /// A public page's script therefore cannot navigate the browser
    /// to a private/loopback/link-local target: the gate denies the
    /// hop before any request is sent, the navigation fails, and the
    /// current page stays. User-initiated navigation (NavigateAsync)
    /// keeps the plain transport and its exemption by design.</summary>
    internal async Task<IReadOnlyList<string>> NavigateScriptInitiatedAsync(PageContext fromContext, Uri target)
    {
        // The checked fetch (policy + address gate) runs BEFORE the
        // new generation begins: a denied target fails without
        // superseding the page that is still importing (section 66:
        // a boundary script's denied navigation must leave the
        // importing page to publish). An allowed target supersedes
        // on entry to the core as before, aborting the old parse.
        FetchedPage prefetched;
        try { prefetched = await FetchScriptNavigationAsync(fromContext, target, fromContext.Token).ConfigureAwait(false); }
        catch (Exception ex)
        {
            // Denied before any generation began: record it the way
            // a failed navigation would (section 93b polls it),
            // under the pipeline's own latest-generation guard.
            if (IsLatest(fromContext)) LastNavigationError = ex.Message;
            throw;
        }
        return await NavigateCoreAsync(target, _ => Task.FromResult(prefetched)).ConfigureAwait(false);
    }

    private async Task<FetchedPage> FetchScriptNavigationAsync(PageContext fromContext, Uri target, CancellationToken cancellationToken)
    {
        // Service-worker navigation interception (service-workers pilot):
        // a GET navigation whose target falls under an active registration
        // with a fetch handler runs the handler first. Only navigations
        // from an established page URL consult (the initial navigation has
        // no client URL to match); the synthesised response is the spec's
        // own transport bypass, everything else rides the checked
        // transport below.
        if (fromContext.Uri is not null && target.Scheme is ("http" or "https")
            && serviceWorkerRegistry.TryGetHandler(fromContext.Uri, target, out var swNavigation))
        {
            var (swResult, swFailure) = await serviceWorkerRegistry.InterceptAsync(fromContext, swNavigation, target, [], cancellationToken).ConfigureAwait(false);
            if (swFailure is not null)
                throw new InvalidOperationException(swFailure);
            if (swResult is not null)
            {
                return new FetchedPage(
                    target,
                    swResult.Status,
                    swResult.ContentType,
                    swResult.CharacterSet,
                    swResult.Bytes);
            }
        }
        using var gateScope = Nct.Browser.Core.PageFetcher.BeginAddressGate(AddressGateFor(fromContext.Uri));
        return await fetcher.FetchCheckedAsync(target, uri => PageNetworkPolicy.CheckNavigation(fromContext, uri), cancellationToken,
            cookieInitiator: fromContext.Uri, cookieKind: CookieJar.RequestKind.TopLevel);
    }

    /// <summary>One navigation stage boundary in the debug log, timed
    /// from the context's clock (see PageContext.Clock). Stage starts
    /// also raise a NavigationProgress report under the stage's
    /// user-facing name, so the shell's status line names the work
    /// actually in flight.</summary>
    /// <summary>P5/P6 per-stage retained memory (pipeline visibility
    /// goal): flag-gated whole-process memory line at every navigation
    /// stage boundary, tagged with the stage name so the sweep can carry
    /// a memory column per stage instead of one DomComplete line. Off =
    /// no recording: zero new log lines, no behaviour or timing change.
    /// On (NCT_STAGE_MEMORY=1) = one extra "memory" line per Stage() call
    /// in the same shape as LogNavigationMemory. Whole-process numbers
    /// (not per-allocation attribution); fetch included under the same
    /// scheme, which is P6's whole job. Measurement only.</summary>
    public static readonly bool StageMemoryEnabled =
        Environment.GetEnvironmentVariable("NCT_STAGE_MEMORY") == "1";

    /// <summary>C1 zero-dirty settle skip (cascade-round2): when the
    /// incremental cascade rematches nothing, boxes and geometry would
    /// reproduce the laid-out state exactly, so the settle pass skips
    /// them and publishes only the revision record. Off = the full
    /// recompute, no behaviour change. On = skip with a "settle-skip"
    /// log line; the dual-run equivalence oracle proves computed
    /// styles and fragments unchanged.</summary>
    public static readonly bool C1SettleSkipEnabled =
        Environment.GetEnvironmentVariable("NCT_C1_SETTLE_SKIP") == "1";

    private void Stage(PageContext context, string stage)
    {
        BrowserDebugLog.Log("nav", $"stage {stage} gen={context.Generation} elapsed={context.Clock.ElapsedMilliseconds}ms");
        if (StageMemoryEnabled) BrowserDebugLog.Log("memory", $"stage-mem stage={stage} gen={context.Generation} elapsed={context.Clock.ElapsedMilliseconds}ms managed={System.GC.GetTotalMemory(false)} working={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64}");
        lock (context.TraceStages)
        {
            if (stage.EndsWith("-start", StringComparison.Ordinal))
            {
                var key = stage[..^6];
                context.TraceStages[key] = context.Trace.Start(key, context.TraceRoot);
            }
            else if (context.TraceStages.Remove(stage, out var id)) context.Trace.End(id);
            else { var marker = context.Trace.Start(stage, context.TraceRoot); context.Trace.End(marker); }
        }
        var friendly = stage switch
        {
            "fetch-start" => ("Downloading", context.RequestedUri?.Host ?? ""),
            "parse-start" => ("Parsing", ""),
            "styles-start" => ("Loading styles and fonts", ""),
            "images-start" => ("Loading images", ""),
            "scripts-start" => ("Running scripts", ""),
            "published" => ("Laying out", ""),
            "scripts" => ("Complete", ""),
            _ => (null, ""),
        };
        if (friendly.Item1 is not null) ReportProgress(context, friendly.Item1, friendly.Item2);
    }

    /// <summary>Capture-pipeline boundary marker (Tranche P
    /// instrument): records a navigation stage boundary for the
    /// current context, timed from its clock. Measurement only:
    /// the same log + trace + progress path every other stage
    /// uses; no fetch, layout, paint or settle behaviour change.
    /// Public because the headless capture host (App) calls it;
    /// there is no InternalsVisibleTo grant.</summary>
    public void LogCaptureStage(string stage)
    {
        var context = current;
        if (context is not null) Stage(context, stage);
    }

    /// <summary>A checked fetch for a page context: the per-hop
    /// policy check (capability, scheme, mixed content) composed
    /// with the private-network address gate, whose vetted address
    /// set the transport pins for the connection. Every
    /// page-initiated checked request — images, stylesheets,
    /// scripts, form submissions, script fetch — goes through here
    /// so no resource type bypasses the address policy.</summary>
    private async Task<FetchedPage> FetchCheckedForContextAsync(PageContext context, Uri target, CancellationToken cancellationToken)
    {
        using var gateScope = Nct.Browser.Core.PageFetcher.BeginAddressGate(AddressGateFor(context.Uri));
        return await fetcher.FetchCheckedAsync(target, uri => PageNetworkPolicy.Check(context, uri), cancellationToken,
            cookieInitiator: context.Uri, cookieKind: CookieJar.RequestKind.Subresource);
    }

    private async Task<FetchedPage> FetchCheckedForContextAsync(PageContext context, Uri target, string method, byte[]? body, string? contentType, CancellationToken cancellationToken)
    {
        using var gateScope = Nct.Browser.Core.PageFetcher.BeginAddressGate(AddressGateFor(context.Uri));
        // A form submission is a top-level request for cookie
        // purposes: SameSite's Lax exception can apply to its GET
        // form, and its POST form gets no Lax cookies cross-site.
        return await fetcher.FetchCheckedAsync(target, method, body, contentType, uri => PageNetworkPolicy.Check(context, uri), cancellationToken,
            cookieInitiator: context.Uri, cookieKind: CookieJar.RequestKind.TopLevel);
    }

    /// <summary>A module-script fetch: module scripts always load in
    /// CORS mode (surface 4), through the shared CORS configuration
    /// path (FetchCorsModeSubresourceAsync) with the credentials
    /// rule the element's crossorigin attribute names (absent or
    /// anonymous: same-origin; use-credentials: include, with the
    /// credentialed grant test) -- a cross-origin module's
    /// response must carry a CORS grant for the page origin
    /// before its source is used. A dynamic import() carries no
    /// element, so it fetches with the default (same-origin).</summary>
    private Task<FetchedPage> FetchModuleAsync(PageContext context, Uri target, PageScriptCorsMode corsMode, CancellationToken cancellationToken) =>
        FetchCorsModeSubresourceAsync(context, context.Uri, target,
            corsMode == PageScriptCorsMode.UseCredentials ? ScriptCredentials.Include : ScriptCredentials.SameOrigin,
            credentialedGrant: corsMode == PageScriptCorsMode.UseCredentials,
            resourceNoun: "module script", useNoun: "module", cancellationToken);

    /// <summary>The one CORS-mode script configuration path (DS4):
    /// every CORS-mode classic-script fetch -- dynamic scripts
    /// carrying a crossorigin mode -- resolves its request
    /// configuration here. Kept delegating to the shared
    /// subresource path so the two never diverge.</summary>
    private Task<FetchedPage> FetchCorsModeScriptAsync(PageContext context, Uri target, ScriptCredentials credentials, bool credentialedGrant, CancellationToken cancellationToken) =>
        FetchCorsModeSubresourceAsync(context, context.Uri, target, credentials, credentialedGrant, "script", "source", cancellationToken);

    /// <summary>One subresource fetch through its spec mode (surface
    /// 4): no CORS mode is the ordinary checked fetch (no-cors
    /// semantics -- load and consume whatever arrives, with
    /// include-shaped subresource cookies); a CORS mode rides the
    /// shared CORS-mode path (Origin on cross-origin hops, the
    /// mode's credentials rule, and the grant test on a
    /// cross-origin final). Every named loader -- stylesheets,
    /// images, fonts -- branches here and nowhere else.</summary>
    private Task<FetchedPage> FetchSubresourceAsync(PageContext context, Uri? pageUri, Uri target, PageScriptCorsMode corsMode, string resourceNoun, string useNoun, CancellationToken cancellationToken) =>
        corsMode == PageScriptCorsMode.None
            ? FetchCheckedForContextAsync(context, target, cancellationToken)
            : FetchCorsModeSubresourceAsync(context, pageUri, target,
                corsMode == PageScriptCorsMode.UseCredentials ? ScriptCredentials.Include : ScriptCredentials.SameOrigin,
                credentialedGrant: corsMode == PageScriptCorsMode.UseCredentials,
                resourceNoun, useNoun, cancellationToken);

    /// <summary>The one CORS-mode subresource configuration path
    /// (surface 4): every CORS-mode subresource fetch -- module
    /// scripts, classic scripts, stylesheets, images and fonts
    /// carrying a crossorigin mode (fonts always) -- resolves its
    /// request configuration here, so there is no second,
    /// per-loader request path. The request rides the script
    /// transport: the Origin header on cross-origin hops, the
    /// caller's credentials rule (omit: never credentialed;
    /// same-origin: credentialed only while the redirect chain never
    /// left same-origin (Fetch §4.6 tainting rule); include:
    /// credentialed on every hop, SameSite-filtered against the page
    /// initiator), the per-hop policy check and the private-network
    /// address gate. A cross-origin final
    /// response must then carry a CORS grant for the page origin
    /// (an exact-origin grant, plus Access-Control-Allow-
    /// Credentials when the request was credentialed) before its
    /// bytes are used; a missing or invalid grant throws, which
    /// every caller surfaces through the loader's existing error
    /// path. The same-origin credentials rule takes the transport's
    /// legacy entry point, which is that rule's specialization (a
    /// plain GET, same-origin credentials) -- stub transports built
    /// on the legacy entry keep serving it. The page origin is the
    /// document's (the child document's for iframe sheets); a page
    /// with no establishable origin fails closed, as the script
    /// path always has.</summary>
    private async Task<FetchedPage> FetchCorsModeSubresourceAsync(PageContext context, Uri? pageUri, Uri target, ScriptCredentials credentials, bool credentialedGrant, string resourceNoun, string useNoun, CancellationToken cancellationToken)
    {
        if (PageOrigin.Of(pageUri) is null)
            throw new InvalidOperationException($"CORS-mode {resourceNoun} fetch is unavailable: the page has no establishable origin.");
        var serializedOrigin = PageOrigin.Serialize(pageUri)!;
        FetchedPage fetched;
        using (Nct.Browser.Core.PageFetcher.BeginAddressGate(AddressGateFor(context.Uri)))
        {
            fetched = credentials == ScriptCredentials.SameOrigin
                ? await fetcher.FetchForScriptAsync(target,
                    hop => !PageOrigin.SameOrigin(pageUri, hop),
                    serializedOrigin,
                    uri => PageNetworkPolicy.Check(context, uri), cancellationToken)
                : await fetcher.FetchForScriptRequestAsync(
                    new ScriptFetchRequest(target, "GET", [], null, null, credentials, context.Uri,
                        "cors", serializedOrigin, "",
                        (headers, method, unsafeNames, credentialed) =>
                            CorsPolicy.EvaluatePreflight(headers, serializedOrigin, method, unsafeNames, credentialed)),
                    hop => !PageOrigin.SameOrigin(pageUri, hop),
                    serializedOrigin,
                    uri => PageNetworkPolicy.Check(context, uri), cancellationToken);
        }
        if (!PageOrigin.SameOrigin(pageUri, fetched.FinalUri) && !CorsPolicy.Allows(fetched.Headers, serializedOrigin, credentialedGrant))
            throw new InvalidOperationException($"CORS: the cross-origin {resourceNoun} response carries no Access-Control-Allow-Origin grant for this origin; the {useNoun} is not used.");
        return fetched;
    }

    /// <summary>The settled dynamic-import driver (scrolling
    /// programme, Report 6, WS1): serves one module the discovered
    /// graph did not register, through the same checked CORS-mode
    /// transport navigation-time discovery uses (FetchModuleAsync).
    /// The native loader's fetch callback is synchronous, so the
    /// fetch completes on the evaluating thread - the document
    /// owner in owner mode, the settled pump otherwise; the async
    /// transport itself runs on a pool thread, so no continuation
    /// can demand the evaluating thread back. Any failure
    /// (transport error, non-2xx status, non-JavaScript MIME, CORS
    /// refusal, the page replaced mid-fetch) returns null and the
    /// import rejects - the browser outcome for a failed module
    /// fetch. The honest cost, recorded: in the non-owner
    /// configuration the evaluating thread can be the shell's pump
    /// thread, so a slow module fetch stalls that pump for the
    /// fetch duration; in owner mode only the page's own event
    /// loop waits, as it waits for any long task.</summary>
    private JavaScriptCoreEngine.ModuleFetchResult? FetchModuleSourceOnDemand(PageContext context, string key)
    {
        if (context.IsDisposed || !ReferenceEquals(current, context)) return null;
        if (!Uri.TryCreate(key, UriKind.Absolute, out var target)) return null;
        FetchedPage fetched;
        try
        {
            fetched = Task.Run(() => FetchModuleAsync(context, target, PageScriptCorsMode.None, context.Cancellation.Token)).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            BrowserDebugLog.Log("module", $"on-demand fetch failed for {key}: {ex.Message}");
            return null;
        }
        if (fetched.StatusCode is < 200 or > 299)
        {
            BrowserDebugLog.Log("module", $"on-demand fetch for {key}: HTTP {fetched.StatusCode}; the import rejects");
            return null;
        }
        if (fetched.ContentType is { } contentType && !IsJavaScriptMime(contentType))
        {
            BrowserDebugLog.Log("module", $"on-demand fetch for {key}: MIME '{contentType}' is not JavaScript; the import rejects");
            return null;
        }
        if (context.IsDisposed || !ReferenceEquals(current, context)) return null;
        return new JavaScriptCoreEngine.ModuleFetchResult(Decode(fetched), fetched.FinalUri.AbsoluteUri);
    }

    private static bool IsJavaScriptMime(string contentType) =>
        contentType.Trim().ToLowerInvariant() is
            "text/javascript" or "application/javascript" or
            "text/ecmascript" or "application/ecmascript" or
            "text/jscript" or "application/x-javascript" or
            "text/x-javascript" or "application/x-ecmascript" or
            "text/x-ecmascript";

    /// <summary>The navigation pipeline with the fetch supplied by the
    /// caller: a plain GET for NavigateAsync, a method+body fetch for
    /// form submission. Everything else — generation gating, parsing,
    /// collection, publishing — is the one path.</summary>
    /// <summary>Stage 4 Step 3 Unit 2: the production import path is the
    /// streaming chunk session; the probe keeps the one-shot path so its
    /// scoping measurements stay comparable, and NCT_ONE_SHOT_IMPORT=1
    /// forces the legacy path for diagnosis.</summary>
    private static HtmlImportResult ImportPage(IHtmlByteParser parser, ReadOnlyMemory<byte> bytes, string? charset)
    {
        return StreamingHtmlImport.Parse(parser, bytes, charset);
    }

    private async Task<IReadOnlyList<string>> NavigateCoreAsync(Uri uri, Func<CancellationToken, Task<FetchedPage>> fetch, CancellationToken cancellationToken = default)
    {
        var context = BeginContext(uri);
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, context.Token);
            Stage(context, "fetch-start");
            context.Timing.FetchStartMs = context.Clock.ElapsedMilliseconds;
            BrowserDebugLog.Log("nav", $"fetch {uri} (gen {context.Generation})");
            var page = await fetch(linked.Token);
            ThrowIfSuperseded(context);
            Stage(context, "fetch");
            context.Timing.ResponseEndMs = context.Clock.ElapsedMilliseconds;
            Stage(context, "parse-start");
            context.Timing.DomLoadingMs = context.Clock.ElapsedMilliseconds;
            var measuredParser = ImportProbe.Enabled ? new ImportProbe.TimedParser(session.Parser) : null;
            var importStart = ImportProbe.Enabled ? ImportProbe.Capture() : default;
            HtmlImportResult result;
            ScriptPass? importPass = null;
            bool importAborted = false;
            // The document's URL is known (the fetch landed) before
            // parsing begins, per HTML; boundary scripts resolve
            // subresources and observe document.URL against it.
            // (Streaming imports used to see a null base URI here,
            // so every external boundary script was skipped.)
            context.Uri = page.FinalUri;
            if (StreamingPrefixDriver.CanRun(session.Parser))
            {
                var driver = new StreamingPrefixDriver(this);
                TrackImportDriver(context, driver);
                StreamingPrefixDriver.Result streamed;
                try { streamed = await driver.ImportAsync(context, page.Bytes, page.CharacterSet, page.FinalUri, allowPrefix: true, linked.Token); }
                finally { TrackImportDriver(context, null); }
                result = streamed.Import;
                LastStreamingPresentationsForChecks = streamed.PresentedFrontiers;
                LastStreamingInvalidatedForChecks = streamed.Invalidated;
                LastStreamingFirstPresentationMsForChecks = streamed.FirstPresentationMs;
                LastStreamingImportEndMsForChecks = streamed.ImportEndMs;
                LastStreamingFeedUsForChecks = streamed.FeedUs;
                LastStreamingSyncUsForChecks = streamed.SyncUs;
                LastStreamingScriptUsForChecks = streamed.ScriptUs;
                LastStreamingBoundariesForChecks = streamed.Boundaries;
                importPass = driver.CompletedPass;
                importAborted = driver.AbortedImport;
            }
            else
            {
                result = ImportPage((IHtmlByteParser?)measuredParser ?? session.Parser, page.Bytes, page.CharacterSet);
                LastStreamingPresentationsForChecks = [];
                LastStreamingInvalidatedForChecks = false;
                LastStreamingFirstPresentationMsForChecks = -1;
                LastStreamingImportEndMsForChecks = -1;
                LastStreamingFeedUsForChecks = 0;
                LastStreamingSyncUsForChecks = 0;
                LastStreamingScriptUsForChecks = 0;
                LastStreamingBoundariesForChecks = 0;
            }
            var importEnd = ImportProbe.Enabled ? ImportProbe.Capture() : default;
            if (measuredParser is not null)
            {
                ImportProbe.Write("slot-load-total", importStart, importEnd);
                ImportProbe.Write("dom-construction-and-slot", measuredParser.End, importEnd);
            }
            context.Document = result.Document;
            context.SourceByteLength = page.Bytes.Length;
            context.Uri = page.FinalUri;
            Stage(context, "parse");
            if (ParseSplitEnabled) BrowserDebugLog.Log("nav", $"parse-split gen={context.Generation} feedUs={LastStreamingFeedUsForChecks} syncUs={LastStreamingSyncUsForChecks} scriptUs={LastStreamingScriptUsForChecks} boundaries={LastStreamingBoundariesForChecks}");
            context.Timing.DomInteractiveMs = context.Clock.ElapsedMilliseconds;
            BrowserDebugLog.Log("nav", $"loaded {page.FinalUri} status={page.StatusCode} bytes={page.Bytes.Length} charset={page.CharacterSet ?? "-"} diagnostics={result.Diagnostics.Count}");
            foreach (var diagnostic in result.Diagnostics) BrowserDebugLog.Log("import", diagnostic);
            Stage(context, "styles-start");
            var collectStart = ImportProbe.Enabled ? ImportProbe.Capture() : default;
            if (ImportProbe.Enabled) ImportProbe.Write("post-import-bookkeeping", importEnd, collectStart);
            await CollectAuthorStylesAsync(context, page.FinalUri, linked.Token, includeFonts: false);
            var collectEnd = ImportProbe.Enabled ? ImportProbe.Capture() : default;
            if (ImportProbe.Enabled) ImportProbe.Write("author-style-collection", collectStart, collectEnd);
            ThrowIfSuperseded(context);
            Stage(context, "styles");
            CollectSvgRoots(context);
            // Initial presentation point (progressive presentation):
            // the document and its styles are ready, so the page
            // publishes and becomes paintable now. Images continue
            // in the background and update the published page as
            // they land; a failure before this point leaves the
            // previous page displayed, as before.
            var publishStart = ImportProbe.Enabled ? ImportProbe.Capture() : default;
            Publish(context);
            if (ImportProbe.Enabled)
            {
                var published = ImportProbe.Capture();
                ImportProbe.Write("svg-and-prepublish-bookkeeping", collectEnd, publishStart);
                ImportProbe.Write("publish", publishStart, published);
            }
            Stage(context, "images-start");
            StartImageCollection(context, page.FinalUri, trigger: "initial");
            StartFontCollection(context);
            StartFrameCollection(context);
            LastNavigationError = null;
            // The published page's scripts run here, in the pipeline,
            // so EVERY navigation (shell, form submission, location)
            // executes them exactly once in the page's own context.
            // Script failures are diagnostics, never navigation failures.
            // Streaming imports already ran parser-blocking scripts at
            // their frontier; the finish runs the checkpoint, the
            // deferred queue and the lifecycle, or the legacy walk
            // when no boundary was recorded.
            Stage(context, "scripts-start");
            await FinishStreamingImportAsync(importPass, importAborted, context, context.Token);
            SettleOwnership(context);
            Stage(context, "scripts");
            context.Timing.DomCompleteMs = context.Clock.ElapsedMilliseconds;
            context.Timing.LoadEventStartMs = context.Clock.ElapsedMilliseconds;
            context.Timing.LoadEventEndMs = context.Clock.ElapsedMilliseconds;
            LogNavigationMemory(context);
            context.Trace.End(context.TraceRoot);
            return result.Diagnostics;
        }
        catch (DownloadStartedException)
        {
            lock (context.TraceStages) foreach (var pending in context.TraceStages.Values) context.Trace.End(pending);
            context.Trace.End(context.TraceRoot);
            AbandonContext(context);
            throw;
        }
        catch (Exception ex)
        {
            lock (context.TraceStages) foreach (var pending in context.TraceStages.Values) context.Trace.End(pending, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message);
            context.Trace.End(context.TraceRoot, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message);
            BrowserDebugLog.Log("nav", $"navigation gen={context.Generation} failed after {context.Clock.ElapsedMilliseconds}ms: {ex.Message}");
            AbandonContext(context);
            if (ex is OperationCanceledException)
            {
                BrowserDebugLog.Log("nav", $"navigation gen={context.Generation} aborted (superseded or cancelled)");
                throw;
            }
            if (IsLatest(context)) LastNavigationError = ex.Message;
            throw;
        }
    }

    /// <summary>Loads a page from bytes (files, tests): style elements apply;
    /// linked sheets and external scripts need a base URI and are diagnosed.
    /// Same publish policy as a network navigation.</summary>
    public async Task<IReadOnlyList<string>> LoadBytesAsync(byte[] bytes, string? encodingOverride = null)
    {
        var context = BeginContext(null);
        try
        {
            Stage(context, "parse-start");
            context.Timing.FetchStartMs = context.Clock.ElapsedMilliseconds;
            context.Timing.ResponseEndMs = context.Clock.ElapsedMilliseconds;
            context.Timing.DomLoadingMs = context.Clock.ElapsedMilliseconds;
            HtmlImportResult result;
            ScriptPass? importPass = null;
            bool importAborted = false;
            if (StreamingPrefixDriver.CanRun(session.Parser))
            {
                var driver = new StreamingPrefixDriver(this);
                TrackImportDriver(context, driver);
                StreamingPrefixDriver.Result streamed;
                try { streamed = await driver.ImportAsync(context, bytes, encodingOverride, null, allowPrefix: true, context.Token); }
                finally { TrackImportDriver(context, null); }
                result = streamed.Import;
                LastStreamingPresentationsForChecks = streamed.PresentedFrontiers;
                LastStreamingInvalidatedForChecks = streamed.Invalidated;
                LastStreamingFirstPresentationMsForChecks = streamed.FirstPresentationMs;
                LastStreamingImportEndMsForChecks = streamed.ImportEndMs;
                LastStreamingFeedUsForChecks = streamed.FeedUs;
                LastStreamingSyncUsForChecks = streamed.SyncUs;
                LastStreamingScriptUsForChecks = streamed.ScriptUs;
                LastStreamingBoundariesForChecks = streamed.Boundaries;
                importPass = driver.CompletedPass;
                importAborted = driver.AbortedImport;
            }
            else
            {
                result = ImportPage(session.Parser, bytes, encodingOverride);
                LastStreamingPresentationsForChecks = [];
                LastStreamingInvalidatedForChecks = false;
                LastStreamingFirstPresentationMsForChecks = -1;
                LastStreamingImportEndMsForChecks = -1;
                LastStreamingFeedUsForChecks = 0;
                LastStreamingSyncUsForChecks = 0;
                LastStreamingScriptUsForChecks = 0;
                LastStreamingBoundariesForChecks = 0;
            }
            context.Document = result.Document;
            context.SourceByteLength = bytes.Length;
            Stage(context, "parse");
            if (ParseSplitEnabled) BrowserDebugLog.Log("nav", $"parse-split gen={context.Generation} feedUs={LastStreamingFeedUsForChecks} syncUs={LastStreamingSyncUsForChecks} scriptUs={LastStreamingScriptUsForChecks} boundaries={LastStreamingBoundariesForChecks}");
            context.Timing.DomInteractiveMs = context.Clock.ElapsedMilliseconds;
            Stage(context, "styles-start");
            await CollectAuthorStylesAsync(context, null, context.Token, includeFonts: false);
            ThrowIfSuperseded(context);
            Stage(context, "styles");
            CollectSvgRoots(context);
            Publish(context);
            Stage(context, "images-start");
            StartImageCollection(context, null, trigger: "initial");
            StartFontCollection(context);
            LastNavigationError = null;
            // The published page's scripts run here, in the pipeline,
            // so EVERY navigation (shell, form submission, location)
            // executes them exactly once in the page's own context.
            // Script failures are diagnostics, never navigation failures.
            // Streaming imports already ran parser-blocking scripts at
            // their frontier; the finish runs the checkpoint, the
            // deferred queue and the lifecycle, or the legacy walk
            // when no boundary was recorded.
            Stage(context, "scripts-start");
            await FinishStreamingImportAsync(importPass, importAborted, context, context.Token);
            SettleOwnership(context);
            Stage(context, "scripts");
            context.Timing.DomCompleteMs = context.Clock.ElapsedMilliseconds;
            context.Timing.LoadEventStartMs = context.Clock.ElapsedMilliseconds;
            context.Timing.LoadEventEndMs = context.Clock.ElapsedMilliseconds;
            LogNavigationMemory(context);
            context.Trace.End(context.TraceRoot);
            return result.Diagnostics;
        }
        catch (Exception ex)
        {
            lock (context.TraceStages) foreach (var pending in context.TraceStages.Values) context.Trace.End(pending, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message);
            context.Trace.End(context.TraceRoot, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message);
            AbandonContext(context);
            if (ex is not OperationCanceledException && IsLatest(context)) LastNavigationError = ex.Message;
            throw;
        }
    }

    /// <summary>Unregisters and disposes a context whose pipeline failed or
    /// was superseded, so the next BeginContext never sees it as building.</summary>
    private void AbandonContext(PageContext context)
    {
        lock (gate)
        {
            if (ReferenceEquals(building, context)) building = null;
        }
        TerminateWorkersFor(context);
        UnregisterTraceContext(context);
        context.Dispose();
    }

    private void UnregisterTraceContext(PageContext context)
    {
        lock (traceContexts)
        {
            traceContexts.Remove(context.Generation);
            traceSinks.Remove(context.Generation);
        }
    }

    /// <summary>Starts a navigation: a fresh context with the next
    /// generation. The previously building context (if any) is cancelled so
    /// its fetches abort promptly; the displayed page is not touched.</summary>
    private PageContext BeginContext(Uri? uri)
    {
        PageContext? previous;
        PageContext context;
        lock (gate)
        {
            context = new PageContext(++latestGeneration, uri, pageCapabilities);
            context.CanvasStore.ImageBytesProvider = nodeId => CanvasPngFor(context, nodeId);
            latestTrace = context.Trace;
            previous = building;
            building = context;
            lock (traceContexts) traceContexts[context.Generation] = context;
        }
        previous?.Cancel();
        return context;
    }

    private bool IsLatest(PageContext context)
    {
        lock (gate) return context.Generation == latestGeneration;
    }

    private void ThrowIfSuperseded(PageContext context)
    {
        if (!IsLatest(context) || context.Token.IsCancellationRequested)
            throw new OperationCanceledException("Navigation was superseded by a newer one.");
    }

    /// <summary>The replacement point: the complete context becomes the
    /// current page, and the previous page's context is disposed (its token
    /// cancelled, its JS engine and images released).</summary>
    private void Publish(PageContext context)
    {
        PageContext? old;
        lock (gate)
        {
            if (context.Generation != latestGeneration)
                throw new OperationCanceledException("Navigation was superseded by a newer one.");
            old = current;
            current = context;
            lock (committedControlPaintGate) committedControlPaint.Clear();
            if (ReferenceEquals(building, context)) building = null;
        }
        BrowserDebugLog.Log("nav", $"published page context gen={context.Generation} uri={context.Uri}");
        RecordHistoryOnPublish(context);
        Stage(context, "published");
        if (old is not null) { TerminateWorkersFor(old); UnregisterTraceContext(old); old.Dispose(); }
        // The client set can only have shrunk here (the old page is
        // gone): waiting service workers whose last user went away are
        // tried for activation (the unload analogue).
        serviceWorkerRegistry.OnClientSetChanged();
        PagePublished?.Invoke();
        if (ImagePassTraceEnabled && context.Document is { } publishedDoc)
        {
            mutationLogAtMs = Environment.TickCount64;
            Action<BrowserMutation>? mutationHandler = null;
            mutationHandler = mutation =>
            {
                if (!ReferenceEquals(current, context)) { try { publishedDoc.Mutated -= mutationHandler!; } catch { /* already gone */ } return; }
                mutationCounts.AddOrUpdate((mutation.Kind, mutation.Attribute), 1, (_, n) => n + 1);
                var now = Environment.TickCount64;
                var start = System.Threading.Volatile.Read(ref mutationLogAtMs);
                if (now - start > 5000 && System.Threading.Interlocked.CompareExchange(ref mutationLogAtMs, now, start) == start)
                {
                    var top = mutationCounts.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key.Kind}:{kv.Key.Attribute}={kv.Value}");
                    BrowserDebugLog.Log("image", $"mutations/5s gen={context.Generation} " + string.Join(" ", top));
                    mutationCounts.Clear();
                }
            };
            publishedDoc.Mutated += mutationHandler;
        }
    }

    /// <summary>The current page's URL, or null when no live page has
    /// one. The registry reads this to decide whether a registration is
    /// still used by a client.</summary>
    internal string? CurrentPageUrl
    {
        get
        {
            lock (gate)
            {
                var context = current;
                if (context is null || context.IsDisposed || context.Uri is null) return null;
                return context.Uri.AbsoluteUri;
            }
        }
    }

    /// <summary>The view's service-worker client snapshot: the current
    /// committed page, if any. The id is minted per page context
    /// ("client-" + generation): stable for the page's lifetime, gone
    /// with it. The building context is not yet a client.</summary>
    internal (string Id, string Url)? GetServiceWorkerClient()
    {
        lock (gate)
        {
            var context = current;
            if (context is null || context.IsDisposed || context.Uri is null) return null;
            return ("client-" + context.Generation, context.Uri.AbsoluteUri);
        }
    }

    /// <summary>Best-effort controller refresh on the current page after
    /// a service-worker activation (e.g. skipWaiting with the client
    /// open): its controller may have swapped versions under the same
    /// scope, which the bindings report as controllerchange.</summary>
    internal void NoteServiceWorkerActivation(string scope)
    {
        PageContext? context;
        lock (gate) { context = current; }
        if (context is null || context.IsDisposed) return;
        QueueSwCompletion(context, () =>
        {
            try { context.JsEngine?.NoteServiceWorkerControllerChanged(); }
            catch { /* a reporting failure never breaks activation */ }
        });
    }

    private void RecordHistoryOnPublish(PageContext context)
    {
        lock (gate)
        {
            publishSerial++;
            if (pendingHistoryRestore >= 0 && pendingRestoreSerial == publishSerial
                && pendingHistoryRestore < sessionHistory.Count)
            {
                var entry = sessionHistory[pendingHistoryRestore];
                sessionIndex = pendingHistoryRestore;
                entry.Generation = context.Generation;
                if (context.Uri is { } finalUri) entry.Url = finalUri;
                pendingPopState = (entry.StateJson, traversalFromUrl ?? entry.Url, entry.Url, context.Generation);
            }
            else if (pendingReloadReplace >= 0 && pendingReloadSerial == publishSerial
                && pendingReloadReplace < sessionHistory.Count)
            {
                var entry = sessionHistory[pendingReloadReplace];
                sessionIndex = pendingReloadReplace;
                entry.Generation = context.Generation;
                if (context.Uri is { } finalUri) entry.Url = finalUri;
                // No popstate: a reload is not a traversal. The
                // entry keeps its state by construction.
            }
            else
            {
                if (sessionIndex < sessionHistory.Count - 1)
                    sessionHistory.RemoveRange(sessionIndex + 1, sessionHistory.Count - sessionIndex - 1);
                sessionHistory.Add(new SessionHistoryEntry { Url = context.Uri ?? new Uri("about:blank"), Generation = context.Generation });
                sessionIndex = sessionHistory.Count - 1;
            }
            pendingHistoryRestore = -1;
            pendingReloadReplace = -1;
        }
        HistoryChanged?.Invoke();
    }

    private Uri? traversalFromUrl;

    /// <summary>Completes a cross-document traversal once the
    /// restored document's scripts and lifecycle events have run:
    /// popstate with the entry's state, and hashchange when the
    /// fragment moved. Called at the end of the script stage.</summary>
    private void CompleteHistoryRestore(PageContext context)
    {
        (string? StateJson, Uri FromUrl, Uri ToUrl, int Generation)? pending;
        lock (gate)
        {
            pending = pendingPopState;
            if (pending is { } p && p.Generation == context.Generation) pendingPopState = null;
            else pending = null;
        }
        if (pending is not { } pop || context.JsEngine is not { } engine) return;
        engine.DispatchPopState(pop.StateJson);
        if (pop.FromUrl.Fragment != pop.ToUrl.Fragment)
            engine.DispatchHashChange(pop.FromUrl.ToString(), pop.ToUrl.ToString());
    }

    internal int HistoryLengthFor(PageContext context)
    {
        lock (gate) return ReferenceEquals(current, context) || ReferenceEquals(building, context) ? sessionHistory.Count : 0;
    }

    internal string? HistoryStateFor(PageContext context)
    {
        lock (gate)
        {
            if (!ReferenceEquals(current, context) || sessionIndex < 0) return null;
            var entry = sessionHistory[sessionIndex];
            return entry.Generation == context.Generation ? entry.StateJson : null;
        }
    }

    internal void PushHistoryState(PageContext context, string? stateJson, string? url)
    {
        if (!ReferenceEquals(current, context) && !ReferenceEquals(building, context)) return;
        lock (gate)
        {
            var target = ResolveHistoryUrl(context, url);
            if (sessionIndex < sessionHistory.Count - 1)
                sessionHistory.RemoveRange(sessionIndex + 1, sessionHistory.Count - sessionIndex - 1);
            sessionHistory.Add(new SessionHistoryEntry { Url = target, StateJson = stateJson, Generation = context.Generation });
            sessionIndex = sessionHistory.Count - 1;
            context.Uri = target;
        }
        HistoryChanged?.Invoke();
    }

    internal void ReplaceHistoryState(PageContext context, string? stateJson, string? url)
    {
        if (!ReferenceEquals(current, context) && !ReferenceEquals(building, context)) return;
        lock (gate)
        {
            if (sessionIndex < 0) return;
            var target = ResolveHistoryUrl(context, url);
            var entry = sessionHistory[sessionIndex];
            entry.Url = target;
            entry.StateJson = stateJson;
            context.Uri = target;
        }
        HistoryChanged?.Invoke();
    }

    private Uri ResolveHistoryUrl(PageContext context, string? url)
    {
        var baseUri = (sessionIndex >= 0 ? sessionHistory[sessionIndex].Url : context.Uri)
            ?? throw new HistoryBridgeException("SecurityError", "History state requires a current URL.");
        if (url is null) return baseUri;
        if (!Uri.TryCreate(baseUri, url, out var target) || !SameOrigin(baseUri, target))
            throw new HistoryBridgeException("SecurityError", $"Cannot create a history entry for '{url}': the URL must be same-origin with the current entry.");
        return target;
    }

    private static bool SameOrigin(Uri a, Uri b) =>
        a.Scheme == b.Scheme && a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

    internal void TraverseHistoryFrom(PageContext context, int delta)
    {
        if (!ReferenceEquals(current, context)) return;
        _ = TraverseHistoryAsync(delta);
    }

    /// <summary>Moves through session history. Same-generation
    /// targets settle in place (URL update, popstate queued on the
    /// page's task queue, hashchange when the fragment moved);
    /// other targets reload through the navigation pipeline and
    /// are restored at publish. Out-of-range deltas are no-ops.</summary>
    public async Task TraverseHistoryAsync(int delta)
    {
        SessionHistoryEntry target;
        PageContext context;
        bool inPlace;
        lock (gate)
        {
            var t = sessionIndex + delta;
            if (delta == 0 || t < 0 || t >= sessionHistory.Count || current is null) return;
            target = sessionHistory[t];
            context = current;
            traversalFromUrl = sessionHistory[sessionIndex].Url;
            inPlace = target.Generation == context.Generation;
            if (inPlace)
            {
                sessionIndex = t;
                context.Uri = target.Url;
            }
            else
            {
                pendingHistoryRestore = t;
                pendingRestoreSerial = publishSerial + 1;
            }
        }
        HistoryChanged?.Invoke();
        if (inPlace)
        {
            var fromUrl = traversalFromUrl!;
            var stateJson = target.StateJson;
            var toUrl = target.Url;
            context.JsEngine?.QueueTask(() =>
            {
                if (context.IsDisposed || context.JsEngine is not { } engine) return;
                engine.DispatchPopState(stateJson);
                if (fromUrl.Fragment != toUrl.Fragment)
                    engine.DispatchHashChange(fromUrl.ToString(), toUrl.ToString());
            });
            ContentChanged?.Invoke();
            return;
        }
        try { await NavigateAsync(target.Url); }
        catch { lock (gate) { if (pendingHistoryRestore >= 0) pendingHistoryRestore = -1; } }
    }

    // ---- Resource collection (into the navigation's own context) ----

    /// <summary>Collects the inline &lt;svg&gt; elements the painter can paint
    /// into their replaced boxes, keyed by node id. Runs again after scripts,
    /// which may have inserted the svg (example.com's logo arrives that way).</summary>
    private static void CollectSvgRoots(PageContext context)
    {
        context.SvgRoots.Clear();
        var document = context.Document;
        if (document is null) return;
        // Shadow trees too (archive.org's icons are inline SVG in
        // shadow roots): Descendants never reaches them, and an
        // uncollected root never paints.
        foreach (var element in document.DescendantsIncludingShadows(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
            if (string.Equals(element.Name, "svg", StringComparison.OrdinalIgnoreCase))
                context.SvgRoots[element.Id] = element;
        if (context.SvgRoots.Count > 0) BrowserDebugLog.Log("paint", $"collected {context.SvgRoots.Count} inline svg root(s)");
    }

    // Record the same SVG draw operations while the document is protected.
    // A snapshot paint cannot walk the live DOM while another thread holds
    // the engine gate. Pictures belong to the immutable committed generation;
    // their Skia handles remain alive while any snapshot retains that bundle.
    private static IReadOnlyDictionary<int, SKPicture>? CaptureSvgPictures(
        PageContext context, BrowserDocument document, LayoutResult layout,
        IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        if (context.SvgRoots.Count == 0) return null;
        Dictionary<int, SKPicture>? pictures = null;
        try
        {
            for (int i = 0; i < layout.Fragments.Count; i++)
            {
                var fragment = layout.Fragments[i];
                if (fragment.Text is not null || fragment.SourceNodeId is not { } id ||
                    !context.SvgRoots.TryGetValue(id, out var svg)) continue;
                var r = fragment.ContentBox;
                if (r.Width <= 0 || r.Height <= 0) continue;
                var bounds = new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height));
                using var recorder = new SKPictureRecorder();
                SvgPainter.Paint(recorder.BeginRecording(bounds), svg, document, styles, bounds);
                (pictures ??= []).Add(i, recorder.EndRecording());
            }
            return pictures;
        }
        catch
        {
            if (pictures is not null) foreach (var picture in pictures.Values) picture.Dispose();
            throw;
        }
    }

    /// <summary>The image elements of the context's document, captured
    /// on the caller's thread as (node id, src) pairs. Collection runs
    /// on background tasks while scripts may mutate the document, so
    /// the enumeration never happens on a worker thread.</summary>
    private List<(string NodeId, string Src, PageScriptCorsMode Cors, int DisplayW, int DisplayH)> SnapshotImageTargets(PageContext context)
    {
        var targets = new List<(string, string, PageScriptCorsMode, int, int)>();
        var document = context.Document;
        if (document is null) return targets;
        var displays = DisplaySizesFor(context);
        double viewportWidth = LastViewportWidth > 0 ? LastViewportWidth : 1024;
        double viewportHeight = LastViewportHeight > 0 ? LastViewportHeight : 768;
        foreach (var element in document.DescendantsIncludingShadows(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
        {
            bool isInputImage = string.Equals(element.Name, "input", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(element.GetAttribute("type"), "image", StringComparison.OrdinalIgnoreCase);
            bool isImage = isInputImage || string.Equals(element.Name, "img", StringComparison.OrdinalIgnoreCase);
            if (!isImage) continue;
            // An <img>'s loadable source is the picture/srcset
            // selection, not necessarily its src; an image input
            // keeps the plain src rule.
            var src = isInputImage
                ? element.GetAttribute("src")
                : ImageSelection.SelectImageUrl(element, new CssMediaContext(viewportWidth, viewportHeight));
            // Surface 4: only an <img> carries a CORS settings
            // attribute (an image input, like a CSS image, never
            // does) -- snapshotted with the URL (the DS4 rule).
            var cors = isInputImage ? PageScriptCorsMode.None
                : Nct.Browser.Core.JavaScript.SubresourceCorsMode.FromCrossoriginAttribute(element.GetAttribute("crossorigin"));
            if (src is { Length: > 0 })
            {
                displays.TryGetValue(element.Id, out var imgBox);
                targets.Add((element.Id, src, cors, imgBox.W, imgBox.H));
            }
        }
        // Background layer images are collection targets too, keyed
        // by layer (BackgroundPaint.BackgroundKey): this same pass
        // fetches and decodes them into the same store, and the
        // painter looks them up by key. The styles are the context's
        // current computed set -- publication has run by the time a
        // collection pass starts, and the post-script passes
        // re-snapshot against the refreshed set. No CORS settings
        // attribute exists for style images (surface 4): always the
        // no-CORS-mode fetch.
        if (context.Styles is { } styles)
        {
            foreach (var element in document.DescendantsIncludingShadows(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
            {
                if (!styles.TryGetValue(element.Id, out var style)) continue;
                var backgroundImage = style.Get("background-image");
                if (backgroundImage is null) continue;
                var layers = BackgroundPaint.SplitLayers(backgroundImage);
                for (int layerIndex = 0; layerIndex < layers.Count; layerIndex++)
                    if (BackgroundPaint.ExtractUrl(layers[layerIndex]) is { Length: > 0 } url)
                    {
                        displays.TryGetValue(element.Id, out var bgBox);
                        targets.Add((BackgroundPaint.BackgroundKey(element.Id, layerIndex), url, PageScriptCorsMode.None, bgBox.W, bgBox.H));
                    }
            }
        }
        // Mask layer images likewise: the first mask layer's url()
        // is a target under the node's mask key (the painter's
        // effect plan resolves it at push time).
        if (context.Styles is { } maskStyles)
        {
            foreach (var element in document.DescendantsIncludingShadows(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
            {
                if (!maskStyles.TryGetValue(element.Id, out var style)) continue;
                var maskImage = style.Get("mask-image") ?? style.Get("-webkit-mask-image");
                if (maskImage is null) continue;
                var maskLayers = BackgroundPaint.SplitLayers(maskImage);
                if (maskLayers.Count > 0 && BackgroundPaint.ExtractUrl(maskLayers[0]) is { Length: > 0 } maskUrl)
                {
                    displays.TryGetValue(element.Id, out var maskBox);
                    targets.Add((BackgroundPaint.MaskKey(element.Id), maskUrl, PageScriptCorsMode.None, maskBox.W, maskBox.H));
                }
            }
        }
        return targets;
    }

    /// <summary>First content-box size per node id from the latest
    /// published layout (G3): the layout-intended display size each
    /// collection target decodes toward. Empty when no layout is
    /// published yet — those targets decode full, today's
    /// behavior. Replaced elements never split, so first-wins is
    /// the node's box.</summary>
    private static Dictionary<string, (int W, int H)> DisplaySizesFor(PageContext context)
    {
        var sizes = new Dictionary<string, (int W, int H)>(StringComparer.Ordinal);
        var layout = context.Layout;
        if (layout is null) return sizes;
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.SourceNodeId is not { } id) continue;
            if (sizes.ContainsKey(id)) continue;
            var w = (int)Math.Ceiling(fragment.ContentBox.Width);
            var h = (int)Math.Ceiling(fragment.ContentBox.Height);
            if (w > 0 && h > 0) sizes[id] = (w, h);
        }
        return sizes;
    }

    /// <summary>The element behind a collected-image key: img (and
    /// image-input) targets are node ids; background and mask layer
    /// targets suffix the element id after a separator.</summary>
    private static string ElementIdForImageKey(string nodeId)
    {
        var cut = nodeId.IndexOf('\u0001');
        return cut < 0 ? nodeId : nodeId[..cut];
    }

    /// <summary>Starts (or queues) an image collection pass for the
    /// context on a background task. Passes are serialized per context
    /// and fetch only what is not already collected, so the post-script
    /// pass picks up script-inserted images. A result is accepted only
    /// while its context is alive; the shell is notified only while
    /// the context is current — a late result from a replaced page
    /// lands in its own (disposed) context or nowhere, never in the
    /// page now displayed.</summary>
    /// <summary>Section 5's A/B switch: NCT_WORK_SCHEDULER=0 runs
    /// image collection on the pre-pilot path (per-pass semaphore,
    /// unbounded decode) so the two can be measured against each
    /// other on identical fixtures; anything else uses the
    /// scheduler. Read per pass, so a host can flip it live.</summary>
    internal static bool WorkSchedulerEnabled =>
        Environment.GetEnvironmentVariable("NCT_WORK_SCHEDULER") != "0";

    /// <summary>Section 5's single priority experiment:
    /// NCT_WORK_SCHEDULER_PRIORITY=1 fetches the post-script pass's
    /// images at Background urgency, so script-inserted images
    /// yield fetch slots to the initial pass and to a newer page.
    /// Off by default; measured in docs/page-work-evaluation.md.</summary>
    internal static bool WorkSchedulerPriorityExperiment =>
        Environment.GetEnvironmentVariable("NCT_WORK_SCHEDULER_PRIORITY") == "1";

    /// <summary>Tranche-L measurement (locgov-python goal): per
    /// image-pass start/end lines naming the trigger, the
    /// document/discovery versions, and the pass outcome counts
    /// (targets, skipped, fetched, accepted, deduped, failed;
    /// per-fetch start/end lines name the URL). Off = no
    /// recording, no behaviour change: one branch around the log
    /// calls, the counters live in pass-locals either way.</summary>
    internal static readonly bool ImagePassTraceEnabled =
        Environment.GetEnvironmentVariable("NCT_IMAGE_PASS_TRACE") == "1";

    /// <summary>Tranche-L mutation attribution (diagnostic,
    /// flag-gated): per-5s (kind, attribute) mutation counts on
    /// the published document, so the settle-window churn names
    /// itself. No subscription when off: zero cost, zero
    /// behaviour change.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Kind, string? Attribute), long> mutationCounts = new();
    private long mutationLogAtMs;

    /// <summary>Child frames loaded for the current page (debug surface).</summary>
    public int ChildFrameCount => current?.ChildFrames.Count ?? 0;

    /// <summary>Diagnostics from child-frame loading (debug surface).</summary>
    public IReadOnlyList<string> FrameDiagnostics => current?.FrameDiagnostics ?? [];

    /// <summary>Starts the iframe pilot's collection pass. What loads
    /// is decided by the page's browsing-context bridge
    /// (PermitsNavigation owns the same-origin/self-URL policy);
    /// each permitted child is fetched through the parent context's
    /// checked transport -- a refused child is diagnosed and left
    /// empty -- parsed and styled, ready for Relayout to size and
    /// paint. An iframe with srcdoc (which wins over src) parses
    /// the attribute bytes inline. Child scripts do not run in the
    /// pilot, and the child's realm is not exposed to the parent
    /// (each engine owns a separate JavaScript context group, so no
    /// live object can cross; contentWindow reads as null while
    /// contentDocument returns the loaded child document).</summary>
    private void StartFrameCollection(PageContext context)
    {
        if (context.Uri is not { } baseUri || context.Document is not { } document) return;
        var targets = document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "iframe", StringComparison.OrdinalIgnoreCase)
                && (n.GetAttribute("src") is { Length: > 0 } || n.GetAttribute("srcdoc") is not null))
            .Select(n => (NodeId: n.Id, Src: n.GetAttribute("src"), Srcdoc: n.GetAttribute("srcdoc")))
            .ToArray();
        if (targets.Length == 0) return;
        context.FramesTask = Task.Run(async () =>
        {
            foreach (var (nodeId, src, srcdoc) in targets)
            {
                if (context.Token.IsCancellationRequested) return;
                try
                {
                    // srcdoc takes priority when both are specified
                    // (process the iframe attributes, steps 1-2).
                    if (srcdoc is not null)
                    {
                        var child = ImportPage(session.Parser, Encoding.UTF8.GetBytes(srcdoc), "utf-8");
                        var srcdocSheets = await CollectChildSheetsAsync(context, child.Document, baseUri);
                        if (context.Token.IsCancellationRequested) return;
                        context.BrowsingContexts.StoreChild(nodeId, baseUri, child.Document, srcdocSheets);
                        if (ReferenceEquals(current, context)) ContentChanged?.Invoke();
                        continue;
                    }
                    var target = new Uri(baseUri, src!);
                    if (!context.BrowsingContexts.PermitsNavigation(baseUri, target, out var refusal))
                    {
                        context.BrowsingContexts.Diagnose(refusal!);
                        continue;
                    }
                    FetchedPage fetched;
                    using (Nct.Browser.Core.PageFetcher.BeginAddressGate(AddressGateFor(context.Uri)))
                    {
                        fetched = await fetcher.FetchCheckedAsync(target, hop =>
                        {
                            PageNetworkPolicy.Check(context, hop);
                            if (!PageOrigin.SameOrigin(baseUri, hop))
                                throw new UnauthorizedAccessException("Cross-origin iframe redirects are outside the same-origin pilot.");
                        }, context.Token, cookieInitiator: context.Uri, cookieKind: CookieJar.RequestKind.Subresource);
                    }
                    var srcChild = ImportPage(session.Parser, fetched.Bytes, fetched.CharacterSet);
                    var sheets = await CollectChildSheetsAsync(context, srcChild.Document, fetched.FinalUri);
                    if (context.Token.IsCancellationRequested) return;
                    context.BrowsingContexts.StoreChild(nodeId, fetched.FinalUri, srcChild.Document, sheets);
                    if (ReferenceEquals(current, context)) ContentChanged?.Invoke();
                }
                catch (Exception ex)
                {
                    context.BrowsingContexts.Diagnose($"iframe load failed ({src ?? "srcdoc"}): {ex.Message}");
                }
            }
        });
    }

    /// <summary>A child frame's author sheets: its style elements
    /// and linked stylesheets (fetched through the parent's checked
    /// transport against the child's URL), in document order.</summary>
    private async Task<List<CssStylesheet>> CollectChildSheetsAsync(PageContext context, BrowserDocument childDocument, Uri childUri)
    {
        var sheets = new List<CssStylesheet>();
        foreach (var node in childDocument.Descendants(childDocument.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            if (string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase))
                sheets.Add(await ParseSheetExpandingImportsAsync(context, TextOf(node), null, childUri, null,
                    new HashSet<string>(StringComparer.Ordinal), new List<(string Text, CssImportRule? Context)>(), "frame/" + node.Id, context.Token));
            else if (string.Equals(node.Name, "link", StringComparison.OrdinalIgnoreCase)
                && string.Equals(node.GetAttribute("rel"), "stylesheet", StringComparison.OrdinalIgnoreCase)
                && node.GetAttribute("href") is { Length: > 0 } href)
            {
                try
                {
                    var target = new Uri(childUri, href);
                    // Surface 4 (checklist D7): the child's link
                    // crossorigin state under the child's own origin
                    // (the pilot's children are same-origin, so the
                    // outcomes coincide; the rule stays total).
                    var fetched = await FetchSubresourceAsync(context, childUri, target,
                        Nct.Browser.Core.JavaScript.SubresourceCorsMode.FromCrossoriginAttribute(node.GetAttribute("crossorigin")),
                        "stylesheet", "stylesheet", context.Token);
                    sheets.Add(await ParseSheetExpandingImportsAsync(context, Decode(fetched), fetched.FinalUri, childUri, null,
                        new HashSet<string>(StringComparer.Ordinal) { target.AbsoluteUri }, new List<(string Text, CssImportRule? Context)>(), "frame/" + node.Id, context.Token));
                }
                catch (Exception ex)
                {
                    lock (context.ResourceGate) context.FrameDiagnostics.Add($"iframe stylesheet failed ({href}): {ex.Message}");
                }
            }
        }
        return sheets;
    }

    /// <summary>Sizes every loaded child frame into its iframe's
    /// content box: the child's cascade runs against a media
    /// context of the content box (a frame's viewport is its own
    /// box), then its layout is computed at that size. Called from
    /// Relayout with the parent's fresh layout in place.</summary>
    /// <summary>The source node id of a document's body element,
    /// for layout's quirks-mode root-chain margin rule (section
    /// 258): the first body element in document order, or null
    /// when the document has none (the rule then stays inert).</summary>
    private static string? BodySourceNodeId(BrowserDocument document) =>
        document.Descendants(document.DocumentNode).FirstOrDefault(n =>
            n.Kind == BrowserNodeKind.Element
            && string.Equals(n.Name, "body", StringComparison.OrdinalIgnoreCase))?.Id;

    private void LayoutChildFrames(PageContext context, LayoutResult parentLayout, bool onlyChanged = false)
    {
        List<KeyValuePair<string, ChildFrame>> frames;
        lock (context.ResourceGate) frames = context.ChildFrames.ToList();
        foreach (var (nodeId, frame) in frames)
        {
            var fragment = parentLayout.Fragments.FirstOrDefault(f => f.SourceNodeId == nodeId && f.Text is null);
            if (fragment is null) { frame.Layout = null; continue; }
            var rect = fragment.ContentBox;
            // A frame-only revision leaves existing child documents and their
            // parent-provided viewports unchanged; lay out only new children.
            if (onlyChanged && frame.Layout is not null && frame.Styles is not null && frame.ContentRect == rect) continue;
            frame.ContentRect = rect;
            try
            {
                var sheets = new List<CssStylesheet> { CssStylesheet.CreateUserAgent() };
                sheets.AddRange(frame.Sheets);
                var (elementStyles, pseudoStyles) = Cascade.ComputeWithPseudos(frame.Document, sheets, new CssMediaContext(rect.Width, rect.Height));
                var styles = new Dictionary<string, ComputedStyle>(elementStyles, StringComparer.Ordinal);
                foreach (var (key, value) in pseudoStyles) styles[key] = value;
                var boxes = BoxGeneration.Generate(frame.Document, elementStyles, null, null, pseudoStyles);
                var childLayout = DocumentLayout.Layout(boxes, styles, rect.Width, rect.Height, measurer, bidiResolver,
                    frame.Document.CompatMode == HtmlCompatMode.Quirks, BodySourceNodeId(frame.Document));
                // The child's state publishes as a pair (Report 7,
                // WS1): styles and layout swap together, only once
                // both have computed.
                frame.Styles = styles;
                frame.Layout = childLayout;
            }
            catch (Exception ex)
            {
                frame.Layout = null;
                lock (context.ResourceGate) context.FrameDiagnostics.Add($"iframe layout failed ({frame.Uri}): {ex.Message}");
            }
        }
    }

    /// <summary>Paints the loaded child frames into the parent's
    /// canvas, each clipped to and translated into its iframe's
    /// content box. Child images and child canvases are not
    /// collected in the pilot, so their lookups come back empty.</summary>
    private void PaintChildFrames(SKCanvas canvas, PageContext context, SKRect? visibleRect = null)
    {
        List<ChildFrame> frames;
        lock (context.ResourceGate) frames = context.ChildFrames.Values.ToList();
        foreach (var frame in frames)
        {
            if (frame.Layout is null || frame.Styles is null) continue;
            var rect = frame.ContentRect;
            if (visibleRect is { } visible && !new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height)).IntersectsWith(visible)) continue;
            canvas.Save();
            canvas.ClipRect(new SKRect((float)rect.X, (float)rect.Y, (float)(rect.X + rect.Width), (float)(rect.Y + rect.Height)));
            canvas.Translate((float)rect.X, (float)rect.Y);
            FragmentPainter.Paint(canvas, frame.Layout, frame.Styles, images: _ => null, document: frame.Document);
            canvas.Restore();
        }
    }

    /// <summary>Whether two image-target snapshots name the same
    /// work: same nodes, sources, modes and layout-intended
    /// sizes in the same order. A restart matching the last
    /// started pass collects nothing new (every node either
    /// resolves from the store or re-fetches an identical
    /// target), so the caller skips it.</summary>
    private static bool ImageTargetsEqual(
        List<(string NodeId, string Src, PageScriptCorsMode Cors, int DisplayW, int DisplayH)> a,
        List<(string NodeId, string Src, PageScriptCorsMode Cors, int DisplayW, int DisplayH)> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var x = a[i]; var y = b[i];
            if (!string.Equals(x.NodeId, y.NodeId, StringComparison.Ordinal)
                || !string.Equals(x.Src, y.Src, StringComparison.Ordinal)
                || x.Cors != y.Cors || x.DisplayW != y.DisplayW || x.DisplayH != y.DisplayH)
                return false;
        }
        return true;
    }

    private void StartImageCollection(PageContext context, Uri? baseUri, bool postScript = false, string trigger = "pump")
    {
        var targets = SnapshotImageTargets(context);
        long docVersion = -1;
        var sawDiscovery = context.ImageDiscoveryVersion;
        if (context.Document is { } document) { docVersion = document.Version; context.ImageDiscoveryVersion = docVersion; }
        if (context.LastImagePassTargets is { } last && context.LastImagePassClean && ImageTargetsEqual(last, targets))
        {
            if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"pass skip trigger={trigger} gen={context.Generation} docVersion={docVersion} targets={targets.Count}");
            return;
        }
        context.LastImagePassTargets = targets;
        context.LastImagePassClean = false;
        if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"pass start trigger={trigger} gen={context.Generation} docVersion={docVersion} discoveryWas={sawDiscovery} targets={targets.Count}");
        context.ImagesTask = Task.Run(async () =>
        {
            await context.ImageGate.WaitAsync();
            try { await CollectImagesAsync(context, targets, baseUri, context.Token, postScript, trigger); }
            catch (Exception ex) { BrowserDebugLog.Log("image", $"image collection failed: {ex.Message}"); }
            finally { context.ImageGate.Release(); }
        });
    }

    private async Task CollectImagesAsync(PageContext context, IReadOnlyList<(string NodeId, string Src, PageScriptCorsMode Cors, int DisplayW, int DisplayH)> targets, Uri? baseUri, CancellationToken cancellationToken, bool postScript = false, string trigger = "pump")
    {
        if (!WorkSchedulerEnabled)
        {
            await CollectImagesLegacyAsync(context, targets, baseUri, cancellationToken, trigger);
            return;
        }
        var passWatch = ImagePassTraceEnabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        int skipped = 0, dataUri = 0, noBase = 0, fetchFailed = 0, decodeFailed = 0, notDecoded = 0, accepted = 0, deduped = 0;
        // Pilot integration for the page work scheduler (task list
        // section 4): fetches and decodes are scheduler work items
        // — fetches as AsyncIo (bounded 4 per page / 8 total,
        // replacing this pass's hand-rolled semaphore), decodes as
        // IsolatedCpu (bounded 2 per page / 4 total; previously
        // unbounded). Everything else about the path is unchanged:
        // fetches are shared per (absolute URI, CORS mode) within
        // the pass (two elements naming the same resource under the
        // same mode fetch it once and decode their own copies; a
        // CORS-mode element never shares a no-CORS-mode fetch),
        // network policy is still checked per request inside the
        // fetch, and acceptance stays serialized per image under
        // the resource gate on this owner flow, so completion order
        // never matters.
        var byUri = new Dictionary<(string Uri, PageScriptCorsMode Cors), WorkHandle<FetchedPage>>();
        var pending = new List<Task>();
        // Decodes are the pass's second queue consumer: an accept
        // enqueues one per completed fetch. They take the same
        // admission discipline (a pass-local gate sized like the
        // fetch window), so queued fetches + queued decodes stay
        // well under the scheduler's queue bound together.
        var decodeGate = new SemaphoreSlim(AdmissionWindow);

        WorkHandle<FetchedPage> FetchShared(Uri target, PageScriptCorsMode corsMode) =>
            workScheduler.Enqueue(new WorkRequest<FetchedPage>
            {
                Name = $"Image request: {target}",
                PageKey = context,
                Generation = context.Generation,
                Execution = WorkExecution.AsyncIo,
                // The priority experiment: script-inserted images
                // (the post-script pass) yield to everything else.
                Urgency = postScript && WorkSchedulerPriorityExperiment ? WorkUrgency.Background : WorkUrgency.Normal,
                Cancellation = cancellationToken,
                Run = async token =>
                {
                    var trace = context.Trace.Start($"Image request: {target}", context.TraceRoot);
                    if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"fetch start {target}");
                    try { var result = await FetchSubresourceAsync(context, context.Uri, target, corsMode, "image", "image", token); context.Trace.End(trace, detail: $"HTTP {result.StatusCode}"); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"fetch end {target} HTTP {result.StatusCode}"); return result; }
                    catch (Exception ex) { context.Trace.End(trace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"fetch end {target} FAIL {ex.GetType().Name}: {ex.Message}"); throw; }
                },
            });

        async Task AcceptAsync(string nodeId, string src, WorkHandle<FetchedPage> fetchHandle, int displayW, int displayH)
        {
            try
            {
                var fetched = await fetchHandle.Result;
                if (context.Token.IsCancellationRequested) return;
                if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"accept proceed {nodeId} {src}");
                await decodeGate.WaitAsync(cancellationToken);
                var decode = workScheduler.Enqueue(new WorkRequest<(SKImage? Image, (int W, int H)? Natural)>
                {
                    Name = $"Decode image: {src}",
                    PageKey = context,
                    Generation = context.Generation,
                    Execution = WorkExecution.IsolatedCpu,
                    Cancellation = cancellationToken,
                    // The token check inside Run covers a decode
                    // that notices cancellation itself; a cancel
                    // landing AFTER that check, before the
                    // scheduler accepts the result, settles the
                    // item Cancelled and the result is not
                    // delivered — the discard path owns the native
                    // image then, so it is disposed, never dropped.
                    DiscardResult = decoded => decoded.Image?.Dispose(),
                    Run = token =>
                    {
                        var decodeTrace = context.Trace.Start($"Decode image: {src}", context.TraceRoot);
                        var decodeWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                        var traceWatch = ImagePassTraceEnabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                        if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"decode start {src}");
                        (SKImage? Image, (int W, int H)? Natural) decoded;
                        try { decoded = ImageDecoding.DecodeSized(fetched, displayW, displayH); }
                        catch (Exception ex) { context.Trace.End(decodeTrace, TraceState.Failed, ex.Message); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"decode end {src} FAIL {ex.GetType().Name} elapsedMs={traceWatch?.ElapsedMilliseconds}"); throw; }
                        if (decoded.Image is null) { context.Trace.End(decodeTrace, TraceState.Failed, "Image decoder returned no image"); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"decode end {src} null elapsedMs={traceWatch?.ElapsedMilliseconds}"); return Task.FromResult<(SKImage?, (int, int)?)>((null, decoded.Natural)); }
                        var image = decoded.Image;
                        if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"decode end {src} {image.Width}x{image.Height} elapsedMs={traceWatch?.ElapsedMilliseconds}");
                        // A decode that finishes after cancellation
                        // disposes its own result: the scheduler
                        // drops a cancelled item's result, and an
                        // SKImage is a native resource.
                        if (token.IsCancellationRequested) { image.Dispose(); throw new OperationCanceledException(token); }
                        context.Trace.End(decodeTrace, detail: $"{image.Width} × {image.Height}, {(long)image.Width * image.Height * 4} bytes");
                        if (decodeWatch is not null) { decodeWatch.Stop(); BrowserDebugLog.Log("decode", $"src={src} {image.Width}x{image.Height} {(long)image.Width * image.Height * 4}B {decodeWatch.ElapsedMilliseconds}ms"); }
                        return Task.FromResult<(SKImage?, (int, int)?)>(decoded);
                    },
                });
                (SKImage? Image, (int W, int H)? Natural) decoded;
                try { decoded = await decode.Result; if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"accept decoded {nodeId} {src}"); }
                catch (OperationCanceledException)
                {
                    if (decode.CancelReason == "queue full")
                        AddImageDiagnostic(context, $"image decode not scheduled (queue full): {src}");
                    System.Threading.Interlocked.Increment(ref decodeFailed);
                    throw;
                }
                finally { decodeGate.Release(); }
                if (decoded.Image is null) { AddImageDiagnostic(context, $"image did not decode: {src}"); System.Threading.Interlocked.Increment(ref notDecoded); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"accept done {nodeId} notDecoded"); SettleImage(context, nodeId, src, success: false); return; }
                if (AcceptDecodedResult(context, nodeId, src, decoded.Image, decoded.Natural, SvgImageRasterizer.IsRatioOnly(fetched)))
                { System.Threading.Interlocked.Increment(ref accepted); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"accept done {nodeId} accepted"); SettleImage(context, nodeId, src, success: true); }
                else { System.Threading.Interlocked.Increment(ref deduped); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"accept done {nodeId} deduped"); }
            }
            catch (OperationCanceledException) { /* superseded or cancelled: stay silent */ }
            catch (Exception ex) { AddImageDiagnostic(context, $"image fetch failed ({src}): {ex.Message}"); System.Threading.Interlocked.Increment(ref fetchFailed); SettleImage(context, nodeId, src, success: false); }
        }

        var outstanding = new List<WorkHandle<FetchedPage>>();
        foreach (var (nodeId, src, cors, displayW, displayH) in targets)
        {
            if (context.Token.IsCancellationRequested) break;
            if (ResolveCollected(context, nodeId, src, displayW, displayH)) { skipped++; continue; }
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) { AcceptDataUriImage(context, nodeId, src); dataUri++; continue; }
            if (baseUri is null) { AddImageDiagnostic(context, $"image not fetched (no base URI): {src}"); noBase++; SettleImage(context, nodeId, src, success: false); continue; }
            var target = new Uri(baseUri, src);
            ResetImageLoadForTarget(context, nodeId, src);
            if (!byUri.TryGetValue((target.AbsoluteUri, cors), out var fetchHandle))
            {
                // Incremental admission: wait until an earlier
                // fetch settles before enqueueing the next one, so
                // the pass's queue footprint stays within the
                // admission window no matter how many images the
                // page has. (Enqueueing the whole pass at once
                // made the queue bound a page-size limit: images
                // past it were rejected and lost.)
                while (!context.Token.IsCancellationRequested)
                {
                    outstanding.RemoveAll(h => h.Completion.IsCompleted);
                    if (outstanding.Count < AdmissionWindow) break;
                    await Task.WhenAny(outstanding.Select(h => h.Completion));
                }
                if (context.Token.IsCancellationRequested) break;
                fetchHandle = FetchShared(target, cors);
                byUri[(target.AbsoluteUri, cors)] = fetchHandle;
                outstanding.Add(fetchHandle);
            }
            pending.Add(AcceptAsync(nodeId, src, fetchHandle, displayW, displayH));
        }
        await Task.WhenAll(pending);
        BrowserDebugLog.Log("image", $"collected {context.Images.Count} image(s), {context.ImageDiagnostics.Count} diagnostic(s)");
        context.LastImagePassClean = fetchFailed == 0 && decodeFailed == 0 && notDecoded == 0 && !cancellationToken.IsCancellationRequested;
        if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"pass end trigger={trigger} gen={context.Generation} elapsedMs={passWatch?.ElapsedMilliseconds} targets={targets.Count} skipped={skipped} dataUri={dataUri} noBase={noBase} fetches={byUri.Count} accepted={accepted} deduped={deduped} notDecoded={notDecoded} fetchFailed={fetchFailed} decodeFailed={decodeFailed} clean={context.LastImagePassClean}");
        foreach (var diagnostic in context.ImageDiagnostics) BrowserDebugLog.Log("image", diagnostic);
        Stage(context, "images");
    }

    /// <summary>The pre-pilot image path, retained as section 5's
    /// A/B baseline and fallback (NCT_WORK_SCHEDULER=0): fetches
    /// bounded by a per-pass semaphore (4), shared per (URI, CORS
    /// mode), decode inline on the accept continuation (unbounded).
    /// Acceptance, diagnostics and the pass tail are identical to
    /// the scheduler path's.</summary>
    private async Task CollectImagesLegacyAsync(PageContext context, IReadOnlyList<(string NodeId, string Src, PageScriptCorsMode Cors, int DisplayW, int DisplayH)> targets, Uri? baseUri, CancellationToken cancellationToken, string trigger = "pump")
    {
        var passWatch = ImagePassTraceEnabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        int skipped = 0, dataUri = 0, noBase = 0, fetchFailed = 0, decodeFailed = 0, notDecoded = 0, accepted = 0, deduped = 0;
        var fetchGate = new SemaphoreSlim(4);
        var byUri = new Dictionary<(string Uri, PageScriptCorsMode Cors), Task<FetchedPage>>();
        var pending = new List<Task>();

        async Task<FetchedPage> FetchSharedAsync(Uri target, PageScriptCorsMode corsMode)
        {
            var trace = context.Trace.Start($"Image request: {target}", context.TraceRoot);
            if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"fetch start {target}");
            try
            {
                await fetchGate.WaitAsync(cancellationToken);
                try { var result = await FetchSubresourceAsync(context, context.Uri, target, corsMode, "image", "image", cancellationToken); context.Trace.End(trace, detail: $"HTTP {result.StatusCode}"); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"fetch end {target} HTTP {result.StatusCode}"); return result; }
                finally { fetchGate.Release(); }
            }
            catch (Exception ex) { context.Trace.End(trace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"fetch end {target} FAIL {ex.GetType().Name}: {ex.Message}"); throw; }
        }

        async Task AcceptAsync(string nodeId, string src, Task<FetchedPage> fetchTask, int displayW, int displayH)
        {
            try
            {
                var fetched = await fetchTask;
                if (context.Token.IsCancellationRequested) return;
                var decodeTrace = context.Trace.Start($"Decode image: {src}", context.TraceRoot);
                var decodeWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
                (SKImage? Image, (int W, int H)? Natural) decoded;
                try { decoded = ImageDecoding.DecodeSized(fetched, displayW, displayH); }
                catch (Exception ex) { context.Trace.End(decodeTrace, TraceState.Failed, ex.Message); System.Threading.Interlocked.Increment(ref decodeFailed); throw; }
                if (decoded.Image is null) { context.Trace.End(decodeTrace, TraceState.Failed, "Image decoder returned no image"); AddImageDiagnostic(context, $"image did not decode: {src}"); System.Threading.Interlocked.Increment(ref notDecoded); SettleImage(context, nodeId, src, success: false); return; }
                var image = decoded.Image;
                context.Trace.End(decodeTrace, detail: $"{image.Width} × {image.Height}, {(long)image.Width * image.Height * 4} bytes");
                // Dims are read before the accept: a concurrent
                // same-bucket decode shares the first stored
                // variant and disposes this one (dedup).
                var acceptedW = image.Width;
                var acceptedH = image.Height;
                var wasAccepted = AcceptDecodedResult(context, nodeId, src, image, decoded.Natural, SvgImageRasterizer.IsRatioOnly(fetched));
                if (wasAccepted) { System.Threading.Interlocked.Increment(ref accepted); SettleImage(context, nodeId, src, success: true); }
                else System.Threading.Interlocked.Increment(ref deduped);
                if (decodeWatch is not null && wasAccepted) { decodeWatch.Stop(); BrowserDebugLog.Log("decode", $"src={src} {acceptedW}x{acceptedH} {(long)acceptedW * acceptedH * 4}B {decodeWatch.ElapsedMilliseconds}ms"); }
            }
            catch (OperationCanceledException) { /* superseded or cancelled: stay silent */ }
            catch (Exception ex) { AddImageDiagnostic(context, $"image fetch failed ({src}): {ex.Message}"); System.Threading.Interlocked.Increment(ref fetchFailed); SettleImage(context, nodeId, src, success: false); }
        }

        foreach (var (nodeId, src, cors, displayW, displayH) in targets)
        {
            if (context.Token.IsCancellationRequested) break;
            if (ResolveCollected(context, nodeId, src, displayW, displayH)) { skipped++; continue; }
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) { AcceptDataUriImage(context, nodeId, src); dataUri++; continue; }
            if (baseUri is null) { AddImageDiagnostic(context, $"image not fetched (no base URI): {src}"); noBase++; SettleImage(context, nodeId, src, success: false); continue; }
            var target = new Uri(baseUri, src);
            ResetImageLoadForTarget(context, nodeId, src);
            if (!byUri.TryGetValue((target.AbsoluteUri, cors), out var fetchTask))
            {
                fetchTask = FetchSharedAsync(target, cors);
                byUri[(target.AbsoluteUri, cors)] = fetchTask;
            }
            pending.Add(AcceptAsync(nodeId, src, fetchTask, displayW, displayH));
        }
        await Task.WhenAll(pending);
        BrowserDebugLog.Log("image", $"collected {context.Images.Count} image(s), {context.ImageDiagnostics.Count} diagnostic(s)");
        context.LastImagePassClean = fetchFailed == 0 && decodeFailed == 0 && notDecoded == 0 && !cancellationToken.IsCancellationRequested;
        if (ImagePassTraceEnabled) BrowserDebugLog.Log("image", $"pass end trigger={trigger} gen={context.Generation} elapsedMs={passWatch?.ElapsedMilliseconds} targets={targets.Count} skipped={skipped} dataUri={dataUri} noBase={noBase} fetches={byUri.Count} accepted={accepted} deduped={deduped} notDecoded={notDecoded} fetchFailed={fetchFailed} decodeFailed={decodeFailed} clean={context.LastImagePassClean}");
        foreach (var diagnostic in context.ImageDiagnostics) BrowserDebugLog.Log("image", diagnostic);
        Stage(context, "images");
    }

    private static void AddImageDiagnostic(PageContext context, string diagnostic)
    {
        lock (context.ResourceGate) context.ImageDiagnostics.Add(diagnostic);
    }

    /// <summary>Decodes a data: URL image locally — no network
    /// request is made (the checked transport rightly refuses
    /// non-HTTP(S) page requests; a data: URL is not a request).
    /// The payload is size-capped before decoding, and diagnostics
    /// name only the URL's metadata, never its payload. A repeated
    /// data: URL shares one decoded variant like any other src
    /// (G3): the bytes are identical, so the image is too.</summary>
    private void AcceptDataUriImage(PageContext context, string nodeId, string src)
    {
        ResetImageLoadForTarget(context, nodeId, src);
        var comma = src.IndexOf(',');
        var label = comma >= 0 ? src[..comma] : "data:";
        if (comma < 0) { AddImageDiagnostic(context, $"image did not decode ({label}): malformed data: URL"); return; }
        var meta = src[5..comma];
        var payload = src[(comma + 1)..];
        byte[] bytes;
        try
        {
            if (meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
            {
                if (payload.Length > 64_000_000) { AddImageDiagnostic(context, $"image not decoded ({label}): data: URL exceeds the size limit"); SettleImage(context, nodeId, src, success: false); return; }
                bytes = Convert.FromBase64String(payload);
            }
            else bytes = Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
        }
        catch (Exception ex) { AddImageDiagnostic(context, $"image did not decode ({label}): {ex.Message}"); SettleImage(context, nodeId, src, success: false); return; }
        var mediaType = meta.Split(';')[0];
        var fetched = new FetchedPage(new Uri("about:blank"), 200, mediaType.Length > 0 ? mediaType : null, null, bytes);
        var displays = DisplaySizesFor(context);
        displays.TryGetValue(ElementIdForImageKey(nodeId), out var display);
        var decodeWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        (SKImage? Image, (int W, int H)? Natural) decoded;
        try { decoded = ImageDecoding.DecodeSized(fetched, display.W, display.H); }
        catch (Exception ex) { AddImageDiagnostic(context, $"image did not decode ({label}): {ex.Message}"); SettleImage(context, nodeId, src, success: false); return; }
        if (decoded.Image is null) { AddImageDiagnostic(context, $"image did not decode ({label})"); SettleImage(context, nodeId, src, success: false); return; }
        var dataImage = decoded.Image;
        // Data-URL decodes log like worker decodes (G3): they were
        // previously invisible to the decoded-bytes figures, which
        // would undercount every inline image.
        if (decodeWatch is not null) { decodeWatch.Stop(); BrowserDebugLog.Log("decode", $"src={src} {dataImage.Width}x{dataImage.Height} {(long)dataImage.Width * dataImage.Height * 4}B {decodeWatch.ElapsedMilliseconds}ms"); }
        if (AcceptDecodedResult(context, nodeId, src, dataImage, decoded.Natural, SvgImageRasterizer.IsRatioOnly(fetched)))
            SettleImage(context, nodeId, src, success: true);
    }

    /// <summary>G0 baseline: managed + native memory at navigation
    /// completion (DomComplete). Milestone-frequency, unconditional
    /// like the neighbouring nav lines; the harness reads the
    /// "memory" category for the peak-memory table.</summary>
    private static void LogNavigationMemory(PageContext context) =>
        BrowserDebugLog.Log("memory", $"gen={context.Generation} managed={System.GC.GetTotalMemory(false)} working={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64}");

    /// <summary>Whether the node's collected image already comes
    /// from this source. Callers hold the resource gate.</summary>
    private static bool ImageSourceMatches(PageContext context, string nodeId, string src) =>
        context.ImageSources.TryGetValue(nodeId, out var have) && string.Equals(have, src, StringComparison.Ordinal);

    /// <summary>The painter's image lookup for a context: the
    /// collected resource images first, then the page's canvas
    /// backing stores (a canvas paints its bitmap through the
    /// same replaced-element path as an img).</summary>
    private static Func<string, SKImage?> ImageLookupFor(PageContext context) => nodeId =>
    {
        lock (context.ResourceGate) { if (context.Images.TryGetValue(nodeId, out var image)) return image; }
        return context.CanvasStore.Snapshot(nodeId) ?? WebGLPresentFor(context, nodeId);
    };

    /// <summary>WebGL presentation hook (G4): a canvas that holds a
    /// GL context has no CanvasStore entry of its own, so the paint
    /// presents the drawing buffer through the v1 readback path the
    /// bridge documents (ReadPixels into the store bitmap, then the
    /// ordinary snapshot). The node id doubles as the bridge
    /// context id. Null when the node holds no GL context or the
    /// readback fails, and the canvas then paints nothing. The GPU
    /// rung replaces this per-paint readback with sharing (or keeps
    /// it under the recorded partial-stop).</summary>
    private static SKImage? WebGLPresentFor(PageContext context, string nodeId)
    {
        if (context.IsDisposed) return null;
        var gl = context.GlBridge;
        if (!gl.TryGetContextSize(nodeId, out var width, out var height)) return null;
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096) return null;
        var rgba = gl.ReadPixels(nodeId, 0, 0, width, height);
        if (rgba is null || rgba.Length != 4 * width * height) return null;
        if (!context.CanvasStore.EnsureStore(nodeId, width, height)) return null;
        context.CanvasStore.PutPixels(nodeId, rgba, width, height, 0, 0, 0, 0, width, height);
        context.WebGLPresentReadbacks++;
        BrowserDebugLog.Log("webgl", $"present {nodeId} {width}x{height} readback");
        return context.CanvasStore.Snapshot(nodeId);
    }

    /// <summary>The GPU rung's image lookup (G3, canvas G4):
    /// collected images resolve to their surface-resident texture
    /// (uploaded on first use, then resident), falling back to the
    /// CPU image when the surface cannot reside it. Canvas elements
    /// resolve to their epoch-versioned surface texture (uploaded
    /// on first paint and per mutation, else resident), falling
    /// back to the CPU snapshot. The resolve and the upload hold
    /// the gate together: teardown frees shared variants under the
    /// same gate, so an upload can never read pixels a navigation
    /// just freed (a use-after-free there corrupts the native heap
    /// and crashes far from the cause).</summary>
    private static Func<string, SKImage?> GpuImageLookupFor(PageContext context, GpuSurface gpu) => nodeId =>
    {
        lock (context.ResourceGate)
        {
            if (context.Images.TryGetValue(nodeId, out var cpu) && cpu is not null)
                return gpu.TextureFor(cpu) ?? cpu;
        }
        // Canvas elements resolve to their surface-resident texture
        // (G4): uploaded on first paint and on every per-canvas
        // mutation-epoch change, resident otherwise. The CPU
        // snapshot stays the fallback, exactly as on the CPU rung.
        // A WebGL canvas whose context joined the page's share
        // group presents with no readback (the probe path); every
        // other canvas falls to the readback hook below. The epoch
        // reads after the present hook: a readback present creates
        // and fills the entry, and the texture must key on the
        // post-present epoch.
        var gl = context.GlBridge;
        if (gl.TryPresentSharedTexture(nodeId, out var sharedTexture, out var sharedWidth, out var sharedHeight) && sharedTexture != 0)
        {
            var wrapped = gpu.WrapSharedTexture(nodeId, sharedTexture, sharedWidth, sharedHeight);
            if (wrapped is not null)
            {
                BrowserDebugLog.Log("gpu", $"present webgl {nodeId} noreadback");
                return wrapped;
            }
        }
        var snap = context.CanvasStore.Snapshot(nodeId) ?? WebGLPresentFor(context, nodeId);
        var epoch = context.CanvasStore.EpochFor(nodeId);
        if (snap is not null)
        {
            var resident = gpu.TextureForCanvas(nodeId, epoch, snap);
            if (resident is not null) return resident;
        }
        return snap;
    };

    /// <summary>Publishes a decoded image for a node, retiring any
    /// image it replaces (disposed with the context, since a paint
    /// may still hold the reference) and recording the source it
    /// came from. Callers hold the resource gate.</summary>
    /// <summary>PNG bytes for a collected image, for canvas
    /// drawImage/patterns (lazily decoded image cache in the
    /// store). Callers do not hold the resource gate.</summary>
    private static byte[]? CanvasPngFor(PageContext context, string nodeId)
    {
        SKImage image;
        SKImage? inflated = null;
        lock (context.ResourceGate)
        {
            if (context.IsDisposed || !context.Images.TryGetValue(nodeId, out var found) || found is null) return null;
            image = found;
            // A bucket-sized variant is smaller than the intrinsic
            // size drawImage addressing assumes (G3): inflate back
            // to the recorded natural size so default source
            // rectangles span the whole image, as with a full
            // decode. Pixels interpolate; geometry is exact.
            if (context.ImageSizes.TryGetValue(nodeId, out var natural)
                && ((int)natural.Width != image.Width || (int)natural.Height != image.Height))
                image = inflated = ImageDecoding.ResampleExact(image, (int)natural.Width, (int)natural.Height) ?? image;
        }
        try
        {
            using var data = image.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        catch { return null; }
        finally { inflated?.Dispose(); }
    }

    /// <summary>Publishes a decoded variant for a node through the
    /// URL+size shared cache (G3): the cache holds one instance
    /// per (src, actual pixel size); the node's Images entry
    /// points at it. A concurrent duplicate decode of the same
    /// variant is disposed and shares the first instance. The
    /// recorded intrinsic size is the NATURAL size, never the
    /// decoded one. A replaced variant with no remaining pointing
    /// node is retired (disposed with the context, since a paint
    /// may still hold the reference). Callers hold the gate.</summary>
    private static void AcceptDecoded(PageContext context, string nodeId, string src, SKImage image, (int W, int H)? natural, bool ratioOnly = false)
    {
        var size = natural ?? (image.Width, image.Height);
        context.SharedImageNatural[src] = size;
        var key = (src, image.Width, image.Height);
        SKImage variant;
        if (context.SharedImages.TryGetValue(key, out var existing) && existing is not null)
        {
            if (!ReferenceEquals(existing, image)) image.Dispose();
            variant = existing;
        }
        else
        {
            context.SharedImages[key] = image;
            variant = image;
        }
        context.Images.TryGetValue(nodeId, out var replaced);
        context.CanvasStore.DropImageCache(nodeId);
        context.Images[nodeId] = variant;
        if (replaced is not null) RetireIfUnshared(context, replaced);
        context.ImageSources[nodeId] = src;
        context.ImageSizes[nodeId] = (size.W, size.H);
        if (ratioOnly) context.RatioOnlyImages.Add(nodeId); else context.RatioOnlyImages.Remove(nodeId);
        context.ImageRevision++;
    }

    /// <summary>Retires a replaced variant that no node points at
    /// any more: dropped from the shared map (so later lookups
    /// cannot resurrect it) and disposed with the context. A
    /// variant still pointed at — shared with a sibling node —
    /// stays live. Callers hold the gate.</summary>
    private static void RetireIfUnshared(PageContext context, SKImage old)
    {
        foreach (var current in context.Images.Values)
            if (ReferenceEquals(current, old)) return;
        foreach (var key in context.SharedImages.Where(kv => ReferenceEquals(kv.Value, old)).Select(kv => kv.Key).ToList())
            context.SharedImages.Remove(key);
        context.RetiredImages.Add(old);
    }

    /// <summary>The layout-intended bucket for a source (G3): the
    /// display size rounded up to the bucket grid, capped at the
    /// natural size. Unknown display decodes full. Callers hold
    /// the resource gate.</summary>
    private static (int W, int H) BucketFor(PageContext context, string src, SKImage stored, int displayW, int displayH)
    {
        var natural = context.SharedImageNatural.TryGetValue(src, out var known) ? known : (stored.Width, stored.Height);
        return (ImageDecoding.Bucketize(displayW, natural.Width), ImageDecoding.Bucketize(displayH, natural.Height));
    }

    /// <summary>The smallest retained variant at or above the
    /// bucket, if any (G3): best-fit keeps growth sharp without
    /// re-decoding. Callers hold the resource gate.</summary>
    private static SKImage? LargestSatisfying(PageContext context, string src, int bucketW, int bucketH)
    {
        SKImage? best = null;
        foreach (var kv in context.SharedImages)
        {
            if (!string.Equals(kv.Key.Url, src, StringComparison.Ordinal)) continue;
            if (kv.Value.Width < bucketW || kv.Value.Height < bucketH) continue;
            if (best is null || (long)kv.Value.Width * kv.Value.Height < (long)best.Width * best.Height
                || ((long)kv.Value.Width * kv.Value.Height == (long)best.Width * best.Height && kv.Value.Width < best.Width))
                best = kv.Value;
        }
        return best;
    }

    /// <summary>Accepts a freshly decoded image, or disposes it
    /// when the node no longer needs it (a concurrent pass won
    /// the race, or the stored variant already satisfies the
    /// size): returns whether the store changed, and repaints
    /// when it did. Owns the image on every path.</summary>
    private bool AcceptDecodedResult(PageContext context, string nodeId, string src, SKImage image, (int W, int H)? natural, bool ratioOnly)
    {
        bool accepted;
        lock (context.ResourceGate)
        {
            accepted = !context.IsDisposed && !TrySatisfyFromCache(context, nodeId, src, 0, 0, out _, image);
            if (accepted) AcceptDecoded(context, nodeId, src, image, natural, ratioOnly);
        }
        if (!accepted) { image.Dispose(); return false; }
        if (ReferenceEquals(current, context)) ContentChanged?.Invoke();
        return true;
    }

    /// <summary>The target loop's skip-or-swap (G3): true when no
    /// decode is needed — the stored variant already satisfies the
    /// layout-intended bucket, or a retained larger variant was
    /// swapped in — repainting when a swap changed the store. The
    /// optional incoming image lets a just-finished decode
    /// re-validate against a concurrent winner instead of
    /// comparing only the stored variant. Callers hold the gate;
    /// the swapped flag reports a store change.</summary>
    private static bool TrySatisfyFromCache(PageContext context, string nodeId, string src, int displayW, int displayH, out bool swapped, SKImage? incoming = null)
    {
        swapped = false;
        if (!ImageSourceMatches(context, nodeId, src)) return false;
        if (!context.Images.TryGetValue(nodeId, out var stored) || stored is null) return false;
        int needW, needH;
        if (incoming is not null)
        {
            // A fresh decode re-checks against its own size: it
            // wins unless the stored variant already covers it.
            needW = incoming.Width; needH = incoming.Height;
        }
        else
        {
            var bucket = BucketFor(context, src, stored, displayW, displayH);
            needW = bucket.W; needH = bucket.H;
        }
        if (stored.Width >= needW && stored.Height >= needH) return true;
        if (incoming is not null) return false;
        if (LargestSatisfying(context, src, needW, needH) is { } better && !ReferenceEquals(better, stored))
        {
            context.CanvasStore.DropImageCache(nodeId);
            context.Images[nodeId] = better;
            RetireIfUnshared(context, stored);
            context.ImageRevision++;
            swapped = true;
        }
        return swapped;
    }

    /// <summary>The post-layout right-sizing pass (G3): after a
    /// full layout publishes, every stored variant much larger
    /// than its node's new bucket shrinks — first to a retained
    /// smaller variant that still satisfies the bucket (a sibling
    /// node's bucket, synchronous), otherwise to a background
    /// downscale from the largest retained variant (the fetched
    /// bytes are gone by now). Growth never upscales here: a
    /// stored variant below its bucket stays until a later
    /// collection re-decodes it (interpolated meanwhile, as
    /// before). Only full layouts reach this pass — prefix
    /// layouts return before publication.</summary>
    private void DownsampleOversizedImages(PageContext context, LayoutResult layout)
    {
        Dictionary<string, (int W, int H)>? displays = null;
        var swaps = 0;
        var shrunk = new List<(string Src, int FromW, int FromH, int ToW, int ToH)>();
        var jobs = new List<Task>();
        lock (context.ResourceGate)
        {
            if (context.IsDisposed || context.Images.Count == 0) return;
            foreach (var kv in context.Images)
            {
                var nodeId = kv.Key;
                var stored = kv.Value;
                if (stored is null) continue;
                if (!context.ImageSources.TryGetValue(nodeId, out var src)) continue;
                displays ??= DisplaySizesForLayout(layout);
                if (!displays.TryGetValue(ElementIdForImageKey(nodeId), out var display) || display.W <= 0 || display.H <= 0) continue;
                var bucket = BucketFor(context, src, stored, display.W, display.H);
                if (stored.Width < bucket.W || stored.Height < bucket.H) continue;
                if (LargestSatisfying(context, src, bucket.W, bucket.H) is { } smaller && !ReferenceEquals(smaller, stored)
                    && smaller.Width < stored.Width && smaller.Height < stored.Height)
                {
                    context.CanvasStore.DropImageCache(nodeId);
                    context.Images[nodeId] = smaller;
                    RetireIfUnshared(context, stored);
                    context.ImageRevision++;
                    swaps++;
                    shrunk.Add((src, stored.Width, stored.Height, smaller.Width, smaller.Height));
                    continue;
                }
                if (stored.Width < 2 * bucket.W || stored.Height < 2 * bucket.H) continue;
                var expected = stored;
                jobs.Add(DownsampleForNeedAsync(context, nodeId, src, expected, bucket.W, bucket.H));
            }
        }
        if (swaps > 0 && ReferenceEquals(current, context)) ContentChanged?.Invoke();
        // Shrink installs log like decodes (G3): the variant a
        // layout pass settles on is as much a figure as the
        // transient full decode that preceded it.
        foreach (var s in shrunk) BrowserDebugLog.Log("shrink", $"src={s.Src} {s.FromW}x{s.FromH}->{s.ToW}x{s.ToH}");
        context.ImageDownsampleTask = jobs.Count > 0 ? Task.WhenAll(jobs) : null;
    }

    private static Dictionary<string, (int W, int H)> DisplaySizesForLayout(LayoutResult layout)
    {
        var sizes = new Dictionary<string, (int W, int H)>(StringComparer.Ordinal);
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.SourceNodeId is not { } id) continue;
            if (sizes.ContainsKey(id)) continue;
            var w = (int)Math.Ceiling(fragment.ContentBox.Width);
            var h = (int)Math.Ceiling(fragment.ContentBox.Height);
            if (w > 0 && h > 0) sizes[id] = (w, h);
        }
        return sizes;
    }

    /// <summary>One shrink job: re-validates against the CURRENT
    /// layout (it may have moved on), downscales the largest
    /// retained variant to the bucket on a worker, and accepts it
    /// only while the node still holds the expected instance —
    /// anything else means a concurrent accept won, and the
    /// result is dropped.</summary>
    private async Task DownsampleForNeedAsync(PageContext context, string nodeId, string src, SKImage expected, int needW, int needH)
    {
        try
        {
            if (context.Token.IsCancellationRequested) return;
            SKBitmap? sourceCopy;
            bool ratioOnly;
            (int W, int H)? natural;
            var swapped = false;
            lock (context.ResourceGate)
            {
                if (context.IsDisposed) return;
                if (!context.Images.TryGetValue(nodeId, out var now) || !ReferenceEquals(now, expected)) return;
                // Re-validate against the current layout: it may
                // have moved on since the pass ran.
                if (context.Layout is { } currentLayout
                    && DisplaySizesForLayout(currentLayout).TryGetValue(ElementIdForImageKey(nodeId), out var display)
                    && display.W > 0 && display.H > 0)
                {
                    var again = BucketFor(context, src, now, display.W, display.H);
                    needW = again.W; needH = again.H;
                }
                if (now.Width < needW || now.Height < needH) return;
                if (now.Width < 2 * needW || now.Height < 2 * needH)
                {
                    // The threshold lapsed (the layout grew): take a
                    // smaller retained fit if one exists, else leave
                    // the variant for the next pass.
                    if (LargestSatisfying(context, src, needW, needH) is { } fit && !ReferenceEquals(fit, now)
                        && fit.Width < now.Width && fit.Height < now.Height)
                    {
                        context.CanvasStore.DropImageCache(nodeId);
                        context.Images[nodeId] = fit;
                        RetireIfUnshared(context, now);
                        context.ImageRevision++;
                        swapped = true;
                    }
                    return;
                }
                SKImage? largest = null;
                foreach (var kv in context.SharedImages)
                {
                    if (!string.Equals(kv.Key.Url, src, StringComparison.Ordinal)) continue;
                    if (largest is null || (long)kv.Value.Width * kv.Value.Height > (long)largest.Width * largest.Height) largest = kv.Value;
                }
                if (largest is null || (largest.Width <= needW && largest.Height <= needH)) return;
                // The worker runs without the gate while teardown
                // may free every shared variant: copy the pixels
                // under the gate, so the job owns its source and a
                // navigation can never pull it out from under the
                // downscale (a use-after-free here corrupts the
                // native heap and crashes far from the cause).
                try { sourceCopy = SKBitmap.FromImage(largest); }
                catch { sourceCopy = null; }
                if (sourceCopy is null) return;
                ratioOnly = context.RatioOnlyImages.Contains(nodeId);
                natural = context.SharedImageNatural.TryGetValue(src, out var nat) ? nat : null;
            }
            if (swapped && ReferenceEquals(current, context)) ContentChanged?.Invoke();
            // Native dims are read here, under the gate: after the
            // await below, teardown may have freed the expected
            // variant, and touching its Width would fault inside
            // Skia (the managed wrapper outlives the native pixels).
            var expectedW = expected.Width;
            var expectedH = expected.Height;
            SKImage? smaller;
            using (sourceCopy)
            {
                using var sourceImage = SKImage.FromBitmap(sourceCopy);
                if (sourceImage is null) return;
                if (WorkSchedulerEnabled)
                {
                    var job = workScheduler.Enqueue(new WorkRequest<SKImage?>
                    {
                        Name = $"Downsample image: {src}",
                        PageKey = context,
                        Generation = context.Generation,
                        Execution = WorkExecution.IsolatedCpu,
                        Cancellation = context.Token,
                        DiscardResult = downsampled => downsampled?.Dispose(),
                        Run = _ => Task.FromResult(ImageDecoding.Downsample(sourceImage, needW, needH)),
                    });
                    try { smaller = await job.Result; }
                    catch (OperationCanceledException) { return; }
                }
                else
                {
                    smaller = await Task.Run(() => ImageDecoding.Downsample(sourceImage, needW, needH), context.Token);
                }
            }
            if (smaller is null) return;
            // Dims are read before AcceptDecoded: a concurrent same-
            // bucket downscale shares the first stored variant and
            // disposes this one (dedup), so touching it after the
            // accept below would fault inside Skia.
            var smallerW = smaller.Width;
            var smallerH = smaller.Height;
            lock (context.ResourceGate)
            {
                if (context.IsDisposed || !ImageSourceMatches(context, nodeId, src)) { smaller.Dispose(); return; }
                if (!context.Images.TryGetValue(nodeId, out var now) || !ReferenceEquals(now, expected)) { smaller.Dispose(); return; }
                AcceptDecoded(context, nodeId, src, smaller, natural ?? (smallerW, smallerH), ratioOnly);
            }
            BrowserDebugLog.Log("shrink", $"src={src} {expectedW}x{expectedH}->{smallerW}x{smallerH}");
            if (ReferenceEquals(current, context)) ContentChanged?.Invoke();
        }
        catch (OperationCanceledException) { /* superseded: stay silent */ }
        catch (Exception ex) { AddImageDiagnostic(context, $"image downsample failed ({src}): {ex.Message}"); }
    }

    /// <summary>Whether the node's current collection already
    /// satisfies the target: same source and a stored variant at
    /// or above the bucket, swapping in a retained larger variant
    /// when the stored one falls short. Repaints on a swap.</summary>
    private bool ResolveCollected(PageContext context, string nodeId, string src, int displayW, int displayH)
    {
        bool swapped;
        lock (context.ResourceGate)
        {
            if (!TrySatisfyFromCache(context, nodeId, src, displayW, displayH, out swapped)) return false;
        }
        if (swapped && ReferenceEquals(current, context)) ContentChanged?.Invoke();
        return true;
    }

    public (double Width, double Height)? GetIntrinsicSize(string sourceNodeId)
    {
        var context = current;
        if (context is null) return null;
        lock (context.ResourceGate)
            return context.ImageSizes.TryGetValue(sourceNodeId, out var size) ? size : null;
    }

    /// <summary>Whether the node's collected image has an
    /// intrinsic ratio but no intrinsic size (a viewBox-only SVG
    /// image), for the engine's ratio-only default sizing: the
    /// recorded size is the rasterizer's fitted default, not a
    /// natural size.</summary>
    public bool IsRatioOnly(string sourceNodeId)
    {
        var context = current;
        if (context is null) return false;
        lock (context.ResourceGate)
            return context.RatioOnlyImages.Contains(sourceNodeId);
    }

    // ---- The SVG geometry contract, host side ----

    /// <summary>The engine's SVG geometry provider: an element's own
    /// geometry bounds in its local space, evaluated by the same
    /// geometry service the paint layer and the getBBox surface use
    /// (SvgGeometry), in its box-generation variant -- visibility
    /// does not suppress a box, as in a browser.</summary>
    public Nct.Layout.Rect? GetLocalBounds(BrowserDocument document, BrowserDocument.Node node, IReadOnlyDictionary<string, ComputedStyle> styles)
    {
        var bounds = SvgGeometry.LocalBBoxForBoxes(node, document, styles);
        return bounds is { } b ? new Nct.Layout.Rect(b.X, b.Y, b.W, b.H) : null;
    }

    // ---- The control host contract, host side ----

    /// <summary>Intrinsic size for a control, from the engine's control
    /// contract. Also CREATES the control's state on first sight (value
    /// from the attribute, label from the element) — states live in the
    /// page context, so a relayout reuses them and navigation drops them.</summary>
    public ControlMetrics? GetControlMetrics(string sourceNodeId, ControlKind kind, double fontSize, FontFace face, double? lineHeightPx)
    {
        var context = current;
        if (context?.Document is not { } document) return null;
        var node = document.FindNodeById(sourceNodeId);
        if (node is null) return null;
        var state = GetOrCreateControlState(context, document, node, kind);
        state.FontSize = fontSize;
        state.Face = face;
        var agMeasure = measurer.Measure("Ag", fontSize, face);
        // The font's natural line height (Blink-rounded ascent +
        // descent + gap): the unit every control height below is
        // built from, calibrated against Chrome for Testing. The UA
        // sheet carries the matching padding/border/box-sizing, so
        // content-box kinds return their content size and border-box
        // kinds (button, select, color, checkbox, radio) their total.
        double textHeight = agMeasure.Size.Height;
        // The control's used line height: where the control's own
        // line-height is a definite value, the text-entry kinds size
        // their line from it, not from the natural height (Chrome:
        // a text field with line-height:1.5 stands 1.5em tall in its
        // content box; buttons and selects do not follow it -- their
        // heights are theme sizes). lineHeightPx is null when the
        // computed value is normal.
        double lineHeight = lineHeightPx ?? textHeight;
        double lhRaw;
        {
            var primary = FontResolver.Resolve(face);
            using var skFont = new SKFont(primary, (float)fontSize);
            var fm = skFont.Metrics;
            lhRaw = -fm.Ascent + fm.Descent + fm.Leading;
        }
        // The baseline a control aligns on (offset from its content-box
        // top): single-line text controls centre their text line in the
        // content box, as browsers render them; a textarea's first line
        // sits at the top. Controls without text return null and fall
        // back to the bottom edge.
        double CenteredBaseline(double contentHeight) => (contentHeight - agMeasure.FragmentHeight) / 2 + agMeasure.Baseline;
        double CharWidth()
        {
            double w = measurer.Measure("0", fontSize, face).Size.Width;
            return w > 0 ? w : fontSize * 0.6;
        }
        // Chrome sizes a text field at size x ceil(advance of "x")
        // plus an allowance of ceil(fontSize + the raw line height)
        // for proportional fonts (an "x" advance for monospace) --
        // fitted across Arial, Times New Roman, Consolas and Courier
        // New at 12-24px; see the metrics probes of 2026-12-01. The
        // per-unit rounding is a ceiling, not a round: at 13px the
        // "x" advance is 6.5 and Chrome's unit is 7 (the size sweep
        // 5/20/40 differs by exactly 7 per unit, section 261). The
        // allowance itself reads 1px lower than the ceiling model
        // at a few sizes (11, 14, 15px) -- Chrome's platform font
        // metrics are integers there; that residue stands.
        double XWidth() => measurer.Measure("x", fontSize, face).Size.Width;
        bool Monospace() => Math.Abs(measurer.Measure("i", fontSize, face).Size.Width
            - measurer.Measure("m", fontSize, face).Size.Width) < 0.01;
        int AttrInt(string attribute, int fallback)
            => node.GetAttribute(attribute) is { } raw && int.TryParse(raw, out var parsed) ? Math.Clamp(parsed, 1, 512) : fallback;
        switch (kind)
        {
            case ControlKind.Checkbox:
            case ControlKind.Radio:
                return new ControlMetrics(13, 13, BorderBox: true);
            case ControlKind.Hidden:
                return new ControlMetrics(0, 0);
            case ControlKind.Range:
                // Chrome's range track box is a fixed UA size,
                // independent of the control font.
                return new ControlMetrics(129, 16, BorderBox: true);
            case ControlKind.Progress:
                // Chrome: a 10em × 1em replaced box, purely
                // font-relative (measured at 16px and 32px).
                return new ControlMetrics(10 * fontSize, fontSize);
            case ControlKind.Meter:
                // Chrome: 5em × 1em.
                return new ControlMetrics(5 * fontSize, fontSize);
            case ControlKind.Color:
                // Likewise fixed: a 50×27 border box at any font.
                // The baseline centres on the content box (27 minus
                // the UA padding+border of 4), as for buttons — a
                // bottom-edge baseline would grow the line by the
                // strut's descent, which Chrome's does not.
                return new ControlMetrics(50, 27, CenteredBaseline(23), BorderBox: true);
            case ControlKind.File:
            {
                // A standard button ("Choose File", label + 16) plus
                // the filename text plus a wide allowance Chrome
                // leaves after it (~6.1em, fitted at two font sizes).
                // The +6 is the inner button's own chrome, inside
                // the content box; a definite line-height on the
                // control replaces the whole line (one probe point:
                // line-height:2 measures the line height exactly).
                double buttonWidth = measurer.Measure("Choose File", fontSize, face).Size.Width + 16;
                string shown = state.FileName.Length > 0 ? state.FileName : "No file chosen";
                double h = lineHeightPx ?? (textHeight + 6);
                return new ControlMetrics(buttonWidth + measurer.Measure(shown, fontSize, face).Size.Width + Math.Round(6.1 * fontSize), h, CenteredBaseline(h));
            }
            case ControlKind.ImageButton:
                lock (context.ResourceGate)
                    return context.ImageSizes.TryGetValue(sourceNodeId, out var imgSize)
                        ? new ControlMetrics(imgSize.Width, imgSize.Height)
                        : new ControlMetrics(24, 24);
            case ControlKind.TextInput:
            {
                // Date/time family: Chrome gives these field controls
                // their own widths (fields + a picker affordance).
                // Affine fits from Chrome at 13.3333px and 20px for
                // date/time; week/month/datetime-local measured at
                // the default size and scaled. The host has no field
                // editor for them yet — this is intrinsic size only.
                switch ((node.GetAttribute("type") ?? "").ToLowerInvariant())
                {
                    case "date": return new ControlMetrics(7.6 * fontSize + 7.0, lineHeight, CenteredBaseline(lineHeight));
                    case "time": return new ControlMetrics(5.4 * fontSize + 18.0, lineHeight + 3, CenteredBaseline(lineHeight + 3));
                    case "week": return new ControlMetrics(128.33 * fontSize / 13.3333, lineHeight, CenteredBaseline(lineHeight));
                    case "month": return new ControlMetrics(136.33 * fontSize / 13.3333, lineHeight, CenteredBaseline(lineHeight));
                    case "datetime-local": return new ControlMetrics(180.33 * fontSize / 13.3333, lineHeight, CenteredBaseline(lineHeight));
                }
                double h = lineHeight;
                // The per-character unit (section 261): a
                // proportional face's unit is the ceiling of the x
                // advance (at 13px the 6.5 advance sizes as 7, as
                // Chrome's sweep shows); a monospace face's unit is
                // the exact advance (20 x 7.15 + 7 = 150 at 13px --
                // a ceiling there overshoots by the size count).
                bool mono = Monospace();
                double allowance = mono ? Math.Round(XWidth()) : Math.Ceiling(fontSize + lhRaw);
                return new ControlMetrics(AttrInt("size", 20) * (mono ? XWidth() : Math.Ceiling(XWidth())) + allowance, h, CenteredBaseline(h));
            }
            case ControlKind.TextArea:
                // Width: cols advances plus a constant 15px scroll
                // reserve -- Chrome's addend measures 21 in total
                // (15 reserve + 6 UA edges) at every size swept
                // (10-24px, cols 10/20/40); it is not a line height,
                // which the old textHeight term mimicked only near
                // the default size. A monospace face's advance is
                // quantized the way Chrome's platform metrics return
                // it: lifted to the next integer when its fraction
                // exceeds a half (the hinted-advance class; 28 of 28
                // swept sizes). A proportional face keeps the raw
                // advance -- Chrome's average-width term there is a
                // separate residual. Rows lines tall, a line being
                // the used line height. No baseline: Chrome aligns a
                // textarea on its bottom edge, so the line grows by
                // the strut's descent below it.
                double advance = CharWidth();
                if (Monospace() && advance - Math.Floor(advance) > 0.5)
                    advance = Math.Ceiling(advance);
                return new ControlMetrics(Math.Ceiling(AttrInt("cols", 20) * advance + 15), AttrInt("rows", 2) * lineHeight);
            case ControlKind.Select:
            {
                double widest = 0;
                foreach (var option in SelectOptions(document, node))
                    widest = Math.Max(widest, measurer.Measure(option.Label, fontSize, face).Size.Width);
                double h = textHeight + 4;
                return new ControlMetrics(Math.Max(24, widest + 23), h, CenteredBaseline(textHeight + 2), BorderBox: true);
            }
            default:
                // Buttons (border-box): the label plus the UA padding
                // (1px 6px) and border (2px) the sheet carries.
                double labelWidth = state.Label.Length > 0 ? measurer.Measure(state.Label, fontSize, face).Size.Width : 0;
                if (state.Label.Length == 0 && string.Equals(node.Name, "button", StringComparison.OrdinalIgnoreCase))
                {
                    // A childless <button> has no content line: Chrome
                    // sizes it at its padding and border alone. The
                    // zero intrinsic lets layout's padding floor and
                    // button-grow rebuild that total from the computed
                    // (author-aware) padding and border instead of the
                    // UA +6 below, which only fits the UA sheet. An
                    // empty <input> button keeps one text line in
                    // Chrome, so it stays on the line-height path.
                    // No text, no baseline: the bottom-edge fallback.
                    return new ControlMetrics(0, 0, BorderBox: true);
                }
                double bh = textHeight + 6;
                return new ControlMetrics(Math.Max(24, labelWidth + 16), bh, CenteredBaseline(textHeight), BorderBox: true);
        }
    }

    private static string LabelOf(BrowserDocument.Node node)
    {
        if (string.Equals(node.Name, "input", StringComparison.OrdinalIgnoreCase))
        {
            if (node.GetAttribute("value") is { } value) return value;
            return (node.GetAttribute("type") ?? "").ToLowerInvariant() switch { "submit" => "Submit", "reset" => "Reset", _ => "" };
        }
        var parts = new List<string>();
        void Walk(BrowserDocument.Node n)
        {
            if (n.Kind == BrowserNodeKind.Text && n.Text is { } t) parts.Add(t);
            foreach (var child in n.Children) Walk(child);
        }
        Walk(node);
        return string.Join(" ", string.Join("", parts).Split([' ', '\t', '\r', '\n', '\f'], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>(Re)sets a control's state from the document: the
    /// initial values at creation, and the defaults a form reset
    /// restores. Custom validity and the chosen file survive a reset
    /// only where a browser keeps them — the file does not.</summary>
    /// <summary>The one state-creation path: an existing state is
    /// reused; a missing one is created and initialized from the
    /// element's attributes and content.</summary>
    private static ControlState GetOrCreateControlState(PageContext context, BrowserDocument document, BrowserDocument.Node node, ControlKind kind, string? key = null)
    {
        // The control-state dictionary is layout-owned state
        // (scrolling programme, Report 7, WS1): it is created here,
        // only here, and always under the context's LayoutGate -
        // the discipline whose absence let two concurrent layouts
        // corrupt it (Dictionary set_Item racing TryGetValue inside
        // box generation). Callers inside a layout already hold the
        // gate (Monitor is re-entrant); callers on the form and
        // dispatch paths take it here, so the dictionary's
        // structural mutation has one owner discipline on every
        // path.
        lock (context.LayoutGate)
        {
            key ??= node.Id;
            if (context.Controls.TryGetValue(key, out var state)) return state;
            state = new ControlState { NodeId = key, Kind = kind };
            InitializeState(context, state, document, node);
            // F2: a boundary script may have set checkedness before
            // any layout materialized the state -- apply that
            // liveness over the attribute defaults, consuming it
            // exactly once. A materializing radio also runs the
            // normal group path and supersedes older same-group
            // pendings, so pre-layout script order settles
            // deterministically in document order.
            // F3: a boundary script may have set a text-entry value
            // before any layout materialized the state -- apply it
            // over the attribute default, consuming it exactly once.
            if (state.Kind is ControlKind.TextInput or ControlKind.TextArea or ControlKind.Hidden
                && context.JsEngine?.TakePendingValue(key) is { } pendingValue)
                state.Value = pendingValue;
            if (state.Kind is ControlKind.Checkbox or ControlKind.Radio
                && context.JsEngine?.TakePendingChecked(key) is { } pending)
            {
                state.Checked = pending.On;
                if (state.Kind == ControlKind.Radio && pending.On
                    && node.GetAttribute("name") is { Length: > 0 } name)
                {
                    CheckRadio(context, state);
                    foreach (var sib in document.Descendants(document.DocumentNode))
                    {
                        if (sib.Kind != BrowserNodeKind.Element || sib.Id == node.Id) continue;
                        if (!string.Equals(sib.Name, "input", StringComparison.OrdinalIgnoreCase)) continue;
                        var sibType = sib.GetAttribute("type") ?? "text";
                        if (!sibType.Equals("checkbox", StringComparison.OrdinalIgnoreCase)
                            && !sibType.Equals("radio", StringComparison.OrdinalIgnoreCase)) continue;
                        if (sib.GetAttribute("name") != name) continue;
                        context.JsEngine?.ClearPendingCheckedOlderThan(sib.Id, pending.Seq);
                    }
                }
            }
            context.Controls[key] = state;
            return state;
        }
    }

    /// <summary>The document's live-checked input ids, for the
    /// interaction snapshot's :checked answers (render-fixes tranche
    /// 2026-12-13, cluster F): a checkbox/radio counts when its
    /// control state says checked, or -- with no state yet (never
    /// laid out or touched) -- when the engine holds script-set
    /// liveness for it (F2: a boundary script predating layout),
    /// else when it carries the checked attribute. That is the
    /// bridge-then-pending-then-attribute rule the script getter
    /// applies, so :checked and el.checked always agree. The
    /// cached instance is returned while the contents hold, keeping
    /// InteractionState's record equality (which compares the set
    /// by reference) from invalidating the layout on every pass.</summary>
    internal static IReadOnlySet<string> LiveCheckedIdsOf(PageContext context, BrowserDocument document)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            if (BoxGeneration.ClassifyControlNode(node) is not { } kind || kind is not (ControlKind.Checkbox or ControlKind.Radio)) continue;
            bool live = context.Controls.TryGetValue(node.Id, out var state) ? state.Checked
                : (context.JsEngine?.PeekPendingChecked(node.Id)?.On ?? node.GetAttribute("checked") is not null);
            if (live) set.Add(node.Id);
        }
        if (context.LiveCheckedIdsCache is { } cache && cache.SetEquals(set)) return cache;
        context.LiveCheckedIdsCache = set;
        return set;
    }

    private static void InitializeState(PageContext context, ControlState state, BrowserDocument document, BrowserDocument.Node node)
    {
        var kind = state.Kind;
        state.Value = kind == ControlKind.TextArea ? RawTextOf(node) : node.GetAttribute("value") ?? "";
        state.Placeholder = node.GetAttribute("placeholder");
        state.Label = LabelOf(node);
        state.Checked = node.GetAttribute("checked") is not null;
        state.Disabled = ControlDisablement.IsDisabled(node);
        state.FileName = "";
        state.FileBytes = null;
        if (kind == ControlKind.Range)
        {
            double min = AttrDouble(node, "min", 0), max = AttrDouble(node, "max", 100);
            state.Value = node.GetAttribute("value") is { } rv && double.TryParse(rv, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
                ? rv : FormatNumber((min + max) / 2);
        }
        if (kind == ControlKind.Color)
            state.Value = NormalizeColor(node.GetAttribute("value"));
        state.Caret = state.Value.Length;
        state.SelectionAnchor = state.Caret;
        if (kind == ControlKind.Select)
        {
            var options = SelectOptions(document, node);
            int selected = options.FindIndex(o => o.Selected);
            state.SelectedIndex = selected >= 0 ? selected : options.Count > 0 ? 0 : -1;
        }
    }

    internal static double AttrDouble(BrowserDocument.Node node, string attribute, double fallback)
        => node.GetAttribute(attribute) is { } raw && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

    internal static string FormatNumber(double value) => value.ToString("0.################", CultureInfo.InvariantCulture);

    /// <summary>A color control's value: a valid #rrggbb, lowercased;
    /// anything else is the default #000000, as in a browser.</summary>
    internal static string NormalizeColor(string? raw)
    {
        if (raw is { Length: 7 } && raw[0] == '#' && raw.Skip(1).All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F'))
            return raw.ToLowerInvariant();
        return "#000000";
    }

    /// <summary>An element's raw descendant text, uncollapsed — a
    /// textarea's initial value.</summary>
    private static string RawTextOf(BrowserDocument.Node node)
    {
        var parts = new List<string>();
        void Walk(BrowserDocument.Node n)
        {
            if (n.Kind == BrowserNodeKind.Text && n.Text is { } t) parts.Add(t);
            foreach (var child in n.Children) Walk(child);
        }
        Walk(node);
        return string.Join("", parts);
    }

    /// <summary>One select option as the host sees it: its submitted
    /// value (the value attribute, else its label), its painted label,
    /// and whether the source marks it selected.</summary>
    internal sealed record SelectOption(string Value, string Label, bool Selected);

    /// <summary>A select's options, read live from the document: the
    /// option set is document data and can change under the state, so
    /// only the selected INDEX lives in the control state.</summary>
    internal static List<SelectOption> SelectOptions(BrowserDocument document, BrowserDocument.Node select)
    {
        var options = new List<SelectOption>();
        foreach (var node in document.Descendants(select))
        {
            if (node.Kind != BrowserNodeKind.Element || !string.Equals(node.Name, "option", StringComparison.OrdinalIgnoreCase)) continue;
            var label = LabelOf(node);
            options.Add(new SelectOption(node.GetAttribute("value") ?? label, label, node.GetAttribute("selected") is not null));
        }
        return options;
    }

    private static ControlPaintInfo? ControlPaintOf(PageContext context, string nodeId)
    {
        if (!context.Controls.TryGetValue(nodeId, out var state)) return null;
        string label = state.Label;
        if (state.Kind == ControlKind.Button && context.Document is { } buttonDoc
            && buttonDoc.Descendants(buttonDoc.DocumentNode).FirstOrDefault(n => n.Id == nodeId) is { } buttonNode
            && string.Equals(buttonNode.Name, "button", StringComparison.OrdinalIgnoreCase))
        {
            // A <button> element's content is real layout now: box
            // generation walks it, it paints itself, and the control
            // pass must not also paint the label over it. (A button
            // with no content at all has an empty label anyway.)
            // <input> buttons keep their host-painted label: an
            // input has no element content.
            label = "";
        }
        if (state.Kind == ControlKind.Select && context.Document is { } document
            && document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId) is { } select)
        {
            var options = SelectOptions(document, select);
            label = state.SelectedIndex >= 0 && state.SelectedIndex < options.Count ? options[state.SelectedIndex].Label : "";
        }
        double rangeMin = 0, rangeMax = 100;
        if (state.Kind == ControlKind.Range && context.Document is { } rangeDoc
            && rangeDoc.Descendants(rangeDoc.DocumentNode).FirstOrDefault(n => n.Id == nodeId) is { } rangeNode)
        {
            rangeMin = AttrDouble(rangeNode, "min", 0);
            rangeMax = AttrDouble(rangeNode, "max", 100);
        }
        double? barFraction = null;
        string? barTone = null;
        if (state.Kind is ControlKind.Progress or ControlKind.Meter && context.Document is { } gaugeDoc
            && gaugeDoc.Descendants(gaugeDoc.DocumentNode).FirstOrDefault(n => n.Id == nodeId) is { } gaugeNode)
        {
            if (state.Kind == ControlKind.Progress)
            {
                var (_, _, position) = GaugeValues.Progress(gaugeNode);
                barFraction = position;
                barTone = position is null ? "indeterminate" : "progress";
            }
            else
            {
                barFraction = GaugeValues.MeterFraction(gaugeNode);
                barTone = GaugeValues.MeterTone(gaugeNode);
            }
        }
        return new ControlPaintInfo(state.Kind, state.Value, state.Placeholder, label, context.FocusedControlId == nodeId, state.Caret, state.FontSize, state.Face, state.Checked, state.Disabled, state.SelectionAnchor, state.FileName, rangeMin, rangeMax, state.ComposingText, state.CompositionStart, state.CompositionEnd, barFraction, barTone);
    }

    /// <summary>The current page's focused control, if any.</summary>
    public string? FocusedControlId => current?.FocusedControlId;

    /// <summary>Whether the focused control is text-editable — a text
    /// input or a textarea (the shell routes character input
    /// differently for editable controls and buttons).</summary>
    public bool FocusedIsTextInput =>
        current?.FocusedControlId is { } id && current.Controls.TryGetValue(id, out var state) && state.Kind is ControlKind.TextInput or ControlKind.TextArea;

    public bool FocusControl(string nodeId)
    {
        var context = current;
        if (context is null || !context.Controls.TryGetValue(nodeId, out var state) || state.Disabled || state.Kind == ControlKind.Hidden) return false;
        // The gauge elements are labelable but not focusable (as in
        // Chrome): clicks and labels reach them, focus does not.
        if (state.Kind is ControlKind.Progress or ControlKind.Meter) return false;
        context.FocusedControlId = nodeId;
        return true;
    }

    /// <summary>Sets a file control's chosen file by name — the path
    /// a native file picker (shell) or the debug endpoint reports. The
    /// host holds the name only, never the contents.</summary>
    public bool SetControlFile(string nodeId, string fileName, byte[]? contents = null, string? contentType = null)
    {
        var context = current;
        if (context is null || !context.Controls.TryGetValue(nodeId, out var state) || state.Kind != ControlKind.File || state.Disabled) return false;
        state.FileName = fileName;
        state.FileBytes = contents;
        if (contentType is not null) state.FileContentType = contentType;
        DispatchControlEvent(context, nodeId, "input");
        DispatchControlEvent(context, nodeId, "change");
        return true;
    }

    private long filePickerRequests;
    private long filePickerResultsProcessed;
    private long filePickerResultsDiscarded;

    /// <summary>File-picker intents recorded on the owner thread
    /// (Gate C diagnostics).</summary>
    public long FilePickerRequests => System.Threading.Interlocked.Read(ref filePickerRequests);

    /// <summary>Picker results delivered back and applied on the
    /// owner thread (Gate C diagnostics).</summary>
    public long FilePickerResultsProcessed => System.Threading.Interlocked.Read(ref filePickerResultsProcessed);

    /// <summary>Picker results discarded because their document
    /// retired before delivery (Gate C diagnostics).</summary>
    public long FilePickerResultsDiscarded => System.Threading.Interlocked.Read(ref filePickerResultsDiscarded);

    /// <summary>The thread that applied the most recent picker
    /// result - the acceptance evidence that the result's input /
    /// change events ran on the owner thread, not the UI thread.</summary>
    public int LastFilePickerResultThreadId { get; private set; }

    /// <summary>A queued (owner-thread) click focused a file
    /// control: the picker intent, recorded on the owner thread.
    /// The argument is the control's node id. The shell marshals
    /// this to the UI thread and shows the native picker there;
    /// the owner does not wait for it.</summary>
    public event Action<string>? FilePickerRequested;

    /// <summary>Delivers a native picker's result (Gate C,
    /// Report 9). In owner-input mode the caller (the shell, on
    /// the UI thread, after the picker closes) does NOT touch the
    /// control or fire its events itself: the result is posted to
    /// the document's owner as host work and applied there by
    /// SetControlFile, so the input/change dispatch runs on the
    /// owner thread under the engine gate, in click -> input ->
    /// change order. The post never waits, so there is no circular
    /// wait in either direction (owner -> UI is the non-blocking
    /// FilePickerRequested event; UI -> owner is this post). A
    /// result whose document retired in the meantime is discarded
    /// by identity. Outside owner-input mode this is exactly
    /// SetControlFile, synchronously - the pre-Gate-C behaviour.</summary>
    public bool SetControlFileFromPicker(string nodeId, string fileName, byte[]? contents = null, string? contentType = null)
    {
        var context = current;
        if (OwnerInputEnabled && OwnerPumpEnabled && context is not null
            && context.ExecutionOwner is { HasClaimed: true } owner
            && context.JsEngine is { } deliveryEngine && deliveryEngine.OwnerThreadId != Environment.CurrentManagedThreadId)
        {
            owner.PostHostWork(() =>
            {
                if (context.IsDisposed || !ReferenceEquals(current, context))
                {
                    System.Threading.Interlocked.Increment(ref filePickerResultsDiscarded);
                    BrowserDebugLog.Log("input", $"file-picker result discarded (retired document) node={nodeId} gen={context.Generation} thread={Environment.CurrentManagedThreadId}");
                    return;
                }
                LastFilePickerResultThreadId = Environment.CurrentManagedThreadId;
                if (SetControlFile(nodeId, fileName, contents, contentType))
                    System.Threading.Interlocked.Increment(ref filePickerResultsProcessed);
                BrowserDebugLog.Log("input", $"file-picker result applied node={nodeId} name={fileName} thread={Environment.CurrentManagedThreadId}");
            });
            return true;
        }
        return SetControlFile(nodeId, fileName, contents, contentType);
    }

    /// <summary>Text mirrored from the shell's native edit host (the
    /// platform IME surface): the value, caret and anchor take the
    /// host's text and caret, and an input event fires. The host
    /// owns text entry while it is focused; this is its commit path
    /// back into the page.</summary>
    public bool SyncTextFromHost(string nodeId, string text, int caret)
    {
        var context = current;
        if (context is null || !context.Controls.TryGetValue(nodeId, out var state)
            || state.Kind is not (ControlKind.TextInput or ControlKind.TextArea) || state.Disabled) return false;
        if (state.ComposingText is not null) EndComposition(commit: true);
        state.Value = text;
        state.Caret = state.SelectionAnchor = Math.Clamp(caret, 0, text.Length);
        DispatchControlEvent(context, nodeId, "input");
        return true;
    }

    /// <summary>The page's controls as outside consumers see them (debug
    /// tools; the same records an accessibility tree would expose).</summary>
    public IReadOnlyList<ControlInfo> GetControls()
    {
        var context = current;
        if (context?.Document is not { } document) return [];
        // Refresh + enumeration under the layout gate, over a
        // snapshot (Report 7, WS1): the control-state dictionary is
        // layout-owned, and this host-sync read must not enumerate
        // it while a layout is mutating it.
        List<ControlState> states;
        lock (context.LayoutGate)
        {
            RefreshDisabledStates(context, document);
            states = [.. context.Controls.Values];
        }
        var result = new List<ControlInfo>();
        foreach (var state in states)
        {
            var node = document.GetById(state.NodeId);
            var box = context.Layout?.Fragments.FirstOrDefault(f => f.SourceNodeId == state.NodeId)?.BorderBox;
            string name = AccessibleNameOf(document, node, state);
            string role = state.Kind switch
            {
                ControlKind.TextInput or ControlKind.TextArea => "textbox",
                ControlKind.Checkbox => "checkbox",
                ControlKind.Radio => "radio",
                ControlKind.Select => "combobox",
                ControlKind.Range => "slider",
                ControlKind.Progress => "progressbar",
                ControlKind.Meter => "meter",
                ControlKind.Hidden => "none",
                _ => "button",
            };
            string value = state.Value;
            if (state.Kind == ControlKind.Select && node is not null)
            {
                var options = SelectOptions(document, node);
                value = state.SelectedIndex >= 0 && state.SelectedIndex < options.Count ? options[state.SelectedIndex].Value : "";
            }
            if (state.Kind == ControlKind.Progress && node is not null)
            {
                // The snapshot reports the progress POSITION (value / max),
                // matching the pinned section 40 semantics and the paint path's
                // barFraction below -- not the raw clamped value. The
                // IDL reflection sweep's ReflectPositive no-op for
                // progress max leaves max="100" in place (spec-correct),
                // so the clamped value here would read 100 while the
                // position stays 1.
                var (_, _, position) = GaugeValues.Progress(node);
                value = position is { } pos ? pos.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
            }
            if (state.Kind == ControlKind.Meter && node is not null)
            {
                var (mValue, _, _, _, _, _) = GaugeValues.Meter(node);
                value = mValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            if (state.Kind == ControlKind.File) value = state.FileName.Length > 0 ? "C:\\fakepath\\" + state.FileName : "";
            result.Add(new ControlInfo(state.NodeId, state.Kind.ToString(), role, name, value, context.FocusedControlId == state.NodeId, box,
                state.Kind is ControlKind.Checkbox or ControlKind.Radio ? state.Checked : null,
                state.Kind == ControlKind.Select ? state.SelectedIndex : null,
                state.Disabled,
                state.Kind is ControlKind.TextInput or ControlKind.TextArea ? state.Caret : -1));
        }
        return result;
    }

    /// <summary>
    /// The control's accessibility-facing name — the internal snapshot
    /// behind /controls; platform accessibility is a separate layer.
    /// Precedence, following the accessible-name computation:
    /// aria-labelledby (the referenced elements' text, in order),
    /// then aria-label, then the text of the control's associated
    /// &lt;label&gt; elements (the control's own subtree excluded),
    /// then the historical fallbacks: a button's content, the name
    /// attribute, the placeholder.
    /// </summary>
    private static string AccessibleNameOf(BrowserDocument document, BrowserDocument.Node? node, ControlState state)
    {
        if (node is not null)
        {
            if (node.GetAttribute("aria-labelledby") is { } refs)
            {
                var parts = new List<string>();
                foreach (var id in refs.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    var referenced = document.Descendants(document.DocumentNode)
                        .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == id);
                    if (referenced is not null) parts.Add(LabelAssociation.Normalize(LabelAssociation.TextOf(referenced, exclude: null)));
                }
                var joined = string.Join(" ", parts.Where(part => part.Length > 0));
                if (joined.Length > 0) return joined;
            }
            if (node.GetAttribute("aria-label") is { } ariaLabel) return ariaLabel;
            var labels = LabelAssociation.LabelsFor(document, node);
            if (labels.Count > 0)
            {
                var joined = string.Join(" ", labels
                    .Select(label => LabelAssociation.Normalize(LabelAssociation.TextOf(label, node)))
                    .Where(text => text.Length > 0));
                if (joined.Length > 0) return joined;
            }
        }
        return state.Kind == ControlKind.Button ? state.Label : node?.GetAttribute("name") ?? node?.GetAttribute("placeholder") ?? "";
    }

    /// <summary>Inserts text at the focused text input's caret and fires
    /// the input event, as typing and paste do.</summary>
    // ---- IME composition (page side) ----
    // The composition state machine a platform IME drives: begin on
    // the focused text control (the current selection is the range
    // the composition will replace), updates replace the composing
    // string without touching the value, end commits (an input event
    // fires) or cancels. compositionstart/update/end events fire at
    // each step; the events carry no data payload in this slice. The
    // platform hookup (a native edit host for the candidate window)
    // is shell work and is not claimed here.

    public bool BeginComposition()
    {
        var context = current;
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state)
            || state.Kind is not (ControlKind.TextInput or ControlKind.TextArea) || state.ComposingText is not null) return false;
        state.CompositionStart = Math.Min(state.SelectionAnchor, state.Caret);
        state.CompositionEnd = Math.Max(state.SelectionAnchor, state.Caret);
        state.ComposingText = "";
        DispatchControlEvent(context, id, "compositionstart");
        return true;
    }

    public bool UpdateComposition(string text)
    {
        var context = current;
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state) || state.ComposingText is null) return false;
        state.ComposingText = text;
        DispatchControlEvent(context, id, "compositionupdate");
        return true;
    }

    public bool EndComposition(bool commit = true)
    {
        var context = current;
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state) || state.ComposingText is not { } composing) return false;
        state.ComposingText = null;
        if (commit)
        {
            int start = Math.Clamp(state.CompositionStart, 0, state.Value.Length);
            int end = Math.Clamp(state.CompositionEnd, start, state.Value.Length);
            state.Value = state.Value[..start] + composing + state.Value[end..];
            state.Caret = state.SelectionAnchor = start + composing.Length;
            DispatchControlEvent(context, id, "input");
        }
        DispatchControlEvent(context, id, "compositionend");
        return true;
    }

    /// <summary>Whether the focused control has an active IME
    /// composition (the shell's key routing consults it).</summary>
    public bool IsComposing => current is { } context && context.FocusedControlId is { } id
        && context.Controls.TryGetValue(id, out var state) && state.ComposingText is not null;

    public bool InsertText(string text)
    {
        var context = current;
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state) || state.Kind is not (ControlKind.TextInput or ControlKind.TextArea)) return false;
        if (state.ComposingText is not null) return false; // the IME owns text entry during a composition
        // Typing replaces the selection, if there is one.
        int lo = Math.Min(state.SelectionAnchor, state.Caret), hi = Math.Max(state.SelectionAnchor, state.Caret);
        state.Value = state.Value[..lo] + text + state.Value[hi..];
        state.Caret = state.SelectionAnchor = lo + text.Length;
        DispatchControlEvent(context, id, "input");
        // Typing in a datalist-bound input opens its suggestions
        // (or leaves the open popup to re-filter itself, which it
        // does — its options are computed live).
        if (state.Kind == ControlKind.TextInput && context.Popup is null && PopupFormOf(context, state) == "suggestions")
            OpenPopup(context, state);
        return true;
    }

    /// <summary>One key against the focused control. Text inputs take
    /// editing keys (Backspace, Delete, arrows, Home, End) and single
    /// characters; a focused button takes Enter or Space as activation
    /// (its click event). Returns true when the key was consumed.</summary>
    public bool SendKey(string key)
    {
        var context = current;
        // A focused summary activates by keyboard like a button.
        if (context?.FocusedElementId is { } elementId && context.Document is { } keyDocument
            && keyDocument.Descendants(keyDocument.DocumentNode).FirstOrDefault(n => n.Id == elementId) is { } focusedElement
            && IsSummary(focusedElement))
        {
            if (key is "Enter" or " ") return ActivateSummary(context, focusedElement);
            return false;
        }
        // Page selection keys: Shift+arrows extend the focus end,
        // plain arrows collapse to an end. They belong to the page
        // selection unless a text control owns the keyboard (its
        // own selection machinery) or a popup is open.
        if (context is not null && context.Popup is null
            && !(context.FocusedControlId is { } fcId && context.Controls.TryGetValue(fcId, out var fcState)
                 && fcState.Kind is ControlKind.TextInput or ControlKind.TextArea)
            && ValidSelection(context) is { } pageSelection && context.Layout is { } keyLayout && context.Document is { } selDocument)
        {
            var order = SelectionGeometry.NodeOrder(selDocument);
            switch (key)
            {
                case "Shift+ArrowRight":
                    pageSelection.Focus = SelectionGeometry.Step(keyLayout, selDocument, pageSelection.Focus, +1);
                    FireSelectionChange(context); return true;
                case "Shift+ArrowLeft":
                    pageSelection.Focus = SelectionGeometry.Step(keyLayout, selDocument, pageSelection.Focus, -1);
                    FireSelectionChange(context); return true;
                case "Shift+Home":
                    pageSelection.Focus = SelectionGeometry.LineExtent(keyLayout, pageSelection.Focus).Start;
                    FireSelectionChange(context); return true;
                case "Shift+End":
                    pageSelection.Focus = SelectionGeometry.LineExtent(keyLayout, pageSelection.Focus).End;
                    FireSelectionChange(context); return true;
                case "ArrowRight" when !pageSelection.Collapsed:
                    pageSelection.Anchor = pageSelection.Focus = SelectionGeometry.Ordered(pageSelection, order).End;
                    FireSelectionChange(context); return true;
                case "ArrowLeft" when !pageSelection.Collapsed:
                    pageSelection.Anchor = pageSelection.Focus = SelectionGeometry.Ordered(pageSelection, order).Start;
                    FireSelectionChange(context); return true;
            }
        }
        if (context?.FocusedControlId is not { } id || !context.Controls.TryGetValue(id, out var state)) return false;
        if (state.ComposingText is not null)
        {
            // During a composition the IME owns the keyboard; Escape
            // cancels the composition.
            if (key == "Escape") return EndComposition(commit: false);
            return false;
        }
        // An open popup takes the keys: arrows move the highlight
        // (a palette moves by rows and columns), Enter/Space choose,
        // Escape dismisses.
        if (context.Popup is { } popup && popup.NodeId == id)
        {
            if (key == "Escape") { context.Popup = null; return true; }
            if (popup.Form is "calendar" or "week" && DateOnly.TryParseExact(popup.Cursor ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                var moved = key switch
                {
                    "ArrowLeft" => day.AddDays(-1),
                    "ArrowRight" => day.AddDays(1),
                    "ArrowUp" => day.AddDays(-7),
                    "ArrowDown" => day.AddDays(7),
                    "PageUp" => day.AddMonths(-1),
                    "PageDown" => day.AddMonths(1),
                    _ => (DateOnly?)null,
                };
                if (moved is { } newDay) { context.Popup = popup with { Cursor = newDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }; return true; }
                if (key is "Enter" or " ")
                {
                    context.Popup = null;
                    if (popup.Form == "week") PopupApplyWeek(context, popup, day); else PopupApplyDate(context, popup, day);
                    return true;
                }
                return false;
            }
            if (popup.Form == "month" && popup.Cursor is { Length: 7 } mc
                && int.TryParse(mc.AsSpan(0, 4), out var mYear) && int.TryParse(mc.AsSpan(5, 2), out var mMonth))
            {
                var first = new DateOnly(mYear, mMonth, 1);
                var moved = key switch
                {
                    "ArrowLeft" => first.AddMonths(-1),
                    "ArrowRight" => first.AddMonths(1),
                    "ArrowUp" => first.AddMonths(-4),
                    "ArrowDown" => first.AddMonths(4),
                    _ => (DateOnly?)null,
                };
                if (moved is { } newMonth) { context.Popup = popup with { Cursor = newMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture) }; return true; }
                if (key is "Enter" or " ") { context.Popup = null; PopupApplyMonth(context, popup, popup.Cursor); return true; }
                return false;
            }
            var options = PopupOptions(context, popup);
            int count = options.Count;
            int highlight = popup.Highlight;
            switch (key)
            {
                case "ArrowDown": highlight = Math.Min(count - 1, highlight + (popup.Kind == ControlKind.Color ? 4 : 1)); break;
                case "ArrowUp": highlight = Math.Max(0, highlight - (popup.Kind == ControlKind.Color ? 4 : 1)); break;
                case "ArrowRight" when popup.Kind == ControlKind.Color: highlight = Math.Min(count - 1, highlight + 1); break;
                case "ArrowLeft" when popup.Kind == ControlKind.Color: highlight = Math.Min(count - 1, highlight - 1); break;
                case "Enter" or " ":
                    context.Popup = null;
                    if (highlight >= 0 && highlight < count) PopupApply(context, popup, highlight);
                    return true;
                default: return false;
            }
            int offset = popup.Offset;
            if (highlight < offset) offset = highlight;
            if (highlight >= offset + FragmentPainter.MaxVisibleRows) offset = highlight - FragmentPainter.MaxVisibleRows + 1;
            context.Popup = popup with { Highlight = highlight, Offset = offset };
            return true;
        }
        if (state.Kind == ControlKind.Button)
        {
            if (key is "Enter" or " " && context.JsEngine is { } engine
                && NodeOf(context, id) is { } node)
                return engine.DispatchClick(node);
            return false;
        }
        if (state.Kind == ControlKind.Checkbox)
        {
            if (key != " ") return false;
            state.Checked = !state.Checked;
            DispatchControlEvent(context, id, "click");
            DispatchControlEvent(context, id, "input");
            DispatchControlEvent(context, id, "change");
            return true;
        }
        if (state.Kind == ControlKind.Radio)
        {
            if (key != " " || state.Checked) return false;
            CheckRadio(context, state);
            DispatchControlEvent(context, id, "click");
            DispatchControlEvent(context, id, "input");
            DispatchControlEvent(context, id, "change");
            return true;
        }
        if (state.Kind == ControlKind.Select)
        {
            if (context.Document is not { } selectDoc
                || selectDoc.Descendants(selectDoc.DocumentNode).FirstOrDefault(n => n.Id == id) is not { } selectNode) return false;
            var options = SelectOptions(selectDoc, selectNode);
            if (options.Count == 0) return false;
            if (key == " ") { OpenPopup(context, state); return true; }
            int next = key switch
            {
                "ArrowDown" => Math.Min(options.Count - 1, state.SelectedIndex + 1),
                "ArrowUp" => Math.Max(0, state.SelectedIndex - 1),
                _ => -1,
            };
            if (next < 0 || next == state.SelectedIndex) return false;
            state.SelectedIndex = next;
            DispatchControlEvent(context, id, "input");
            DispatchControlEvent(context, id, "change");
            return true;
        }
        if (state.Kind == ControlKind.TextArea && key == "Enter")
        {
            state.Value = state.Value[..state.Caret] + "\n" + state.Value[state.Caret..];
            state.Caret++;
            DispatchControlEvent(context, id, "input");
            return true;
        }
        if (state.Kind == ControlKind.Color)
        {
            if (key is " " or "Enter") { OpenPopup(context, state); return true; }
            return false;
        }
        if (state.Kind == ControlKind.Range)
        {
            var rangeNode = NodeOf(context, id);
            double step = rangeNode is null ? 1 : AttrDouble(rangeNode, "step", 1);
            if (step <= 0) step = 1;
            double min = rangeNode is null ? 0 : AttrDouble(rangeNode, "min", 0);
            double max = rangeNode is null ? 100 : AttrDouble(rangeNode, "max", 100);
            double current = RangeValueOf(state, (min + max) / 2);
            double next = key switch
            {
                "ArrowRight" or "ArrowUp" => current + step,
                "ArrowLeft" or "ArrowDown" => current - step,
                "Home" => min,
                "End" => max,
                _ => current,
            };
            if (next == current) return false;
            SetRangeValue(context, state, next);
            DispatchControlEvent(context, id, "input");
            DispatchControlEvent(context, id, "change");
            return true;
        }
        if (state.Kind != ControlKind.TextInput && state.Kind != ControlKind.TextArea) return false;
        switch (key)
        {
            case "Enter":
                // Implicit submission (a textarea's Enter is handled
                // before this switch and inserts a newline instead).
                return state.Kind == ControlKind.TextInput && NodeOf(context, id) is { } enterNode && FormOf(context, enterNode) is { } enterForm
                    && ImplicitSubmit(context, enterForm);
            case "Backspace":
            {
                int lo = Math.Min(state.SelectionAnchor, state.Caret), hi = Math.Max(state.SelectionAnchor, state.Caret);
                if (lo != hi) { state.Value = state.Value[..lo] + state.Value[hi..]; state.Caret = state.SelectionAnchor = lo; break; }
                if (state.Caret == 0) return false;
                state.Value = state.Value[..(state.Caret - 1)] + state.Value[state.Caret..];
                state.Caret--;
                state.SelectionAnchor = state.Caret;
                break;
            }
            case "Delete":
            {
                int lo = Math.Min(state.SelectionAnchor, state.Caret), hi = Math.Max(state.SelectionAnchor, state.Caret);
                if (lo != hi) { state.Value = state.Value[..lo] + state.Value[hi..]; state.Caret = state.SelectionAnchor = lo; break; }
                if (state.Caret >= state.Value.Length) return false;
                state.Value = state.Value[..state.Caret] + state.Value[(state.Caret + 1)..];
                state.SelectionAnchor = state.Caret;
                break;
            }
            // Caret motion: a plain arrow collapses a selection to its
            // near edge instead of moving; the Shift forms extend the
            // selection (the caret moves, the anchor stays). Home/End
            // are line-aware in a textarea, value-wide in an input.
            case "ArrowLeft":
                if (state.SelectionAnchor != state.Caret) state.Caret = Math.Min(state.SelectionAnchor, state.Caret);
                else state.Caret = Math.Max(0, state.Caret - 1);
                state.SelectionAnchor = state.Caret;
                return true;
            case "ArrowRight":
                if (state.SelectionAnchor != state.Caret) state.Caret = Math.Max(state.SelectionAnchor, state.Caret);
                else state.Caret = Math.Min(state.Value.Length, state.Caret + 1);
                state.SelectionAnchor = state.Caret;
                return true;
            case "Shift+ArrowLeft": state.Caret = Math.Max(0, state.Caret - 1); return true;
            case "Shift+ArrowRight": state.Caret = Math.Min(state.Value.Length, state.Caret + 1); return true;
            case "Home": state.Caret = state.SelectionAnchor = LineStartOf(state); return true;
            case "End": state.Caret = state.SelectionAnchor = LineEndOf(state); return true;
            case "Shift+Home": state.Caret = LineStartOf(state); return true;
            case "Shift+End": state.Caret = LineEndOf(state); return true;
            default:
                if (key.Length == 1) return InsertText(key);
                return false;
        }
        DispatchControlEvent(context, id, "input");
        return true;
    }

    private static int LineStartOf(ControlState state)
    {
        if (state.Kind != ControlKind.TextArea) return 0;
        return state.Value.LastIndexOf('\n', Math.Max(0, state.Caret - 1)) + 1;
    }

    private static int LineEndOf(ControlState state)
    {
        if (state.Kind != ControlKind.TextArea) return state.Value.Length;
        int next = state.Value.IndexOf('\n', state.Caret);
        return next < 0 ? state.Value.Length : next;
    }

    private static BrowserDocument.Node? NodeOf(PageContext context, string nodeId) =>
        // Id-keyed lookup, not the light-DOM Descendants walk: controls
        // inside shadow roots (web-component search boxes, buttons)
        // are invisible to Descendants, so keys, clicks and submits
        // aimed at them silently vanished.
        context.Document?.GetById(nodeId);

    /// <summary>Sets a range control's value the way every path does:
    /// clamped to [min, max] and snapped to step (from the min), in the
    /// invariant string form the state carries.</summary>
    private static void SetRangeValue(PageContext context, ControlState state, double value)
    {
        var node = NodeOf(context, state.NodeId);
        double min = node is null ? 0 : AttrDouble(node, "min", 0);
        double max = node is null ? 100 : AttrDouble(node, "max", 100);
        double step = node is null ? 1 : AttrDouble(node, "step", 1);
        if (step <= 0) step = 1;
        value = Math.Clamp(value, min, max);
        value = min + Math.Round((value - min) / step) * step;
        state.Value = FormatNumber(Math.Clamp(value, min, max));
    }

    private static double RangeValueOf(ControlState state, double fallback) =>
        double.TryParse(state.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;

    /// <summary>Checks a radio and unchecks its group: the other
    /// radios in the page with the same non-empty name. Peers get no
    /// events — only the newly checked radio fires input/change.</summary>
    private static void CheckRadio(PageContext context, ControlState state)
    {
        state.Checked = true;
        if (context.Document is not { } document) return;
        var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == state.NodeId);
        if (node?.GetAttribute("name") is not { Length: > 0 } name) return;
        foreach (var peer in context.Controls.Values)
        {
            if (peer.Kind != ControlKind.Radio || peer.NodeId == state.NodeId || !peer.Checked) continue;
            var peerNode = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == peer.NodeId);
            if (peerNode?.GetAttribute("name") == name) peer.Checked = false;
        }
    }

    private static void DispatchControlEvent(PageContext context, string nodeId, string type)
    {
        if (context.JsEngine is not { } engine || context.Document is not { } document) return;
        // Id-keyed lookup, not the light-DOM Descendants walk: most
        // controls live inside shadow roots (web-component search
        // boxes included), which Descendants never visits, so
        // input/change/click on those controls silently vanished.
        // Interaction events cross shadow boundaries in browsers
        // (input/change/click/composition are all composed), so
        // host containers hear them; invalid/toggle stay
        // non-composed per spec.
        var node = document.GetById(nodeId);
        if (node is not null) engine.DispatchEvent(node, type, composed: type is "input" or "change" or "click"
            or "compositionstart" or "compositionupdate" or "compositionend");
    }

    // ---- img load/error settle (T2a) -----------------------------------
    // Records the settle (drives complete) and asks the engine to
    // deliver the element's load/error on the page scheduler. Silent
    // when the context is gone: the engine call is disposal-quiet
    // and the record dies with the context. A source change opens a
    // new load cycle first (ResetImageLoadForTarget), so an
    // A-to-B-to-A round trip fires again while a same-src
    // recollection keeps deduping in the bindings.
    private void SettleImage(PageContext context, string nodeId, string src, bool success)
    {
        lock (context.ResourceGate) context.ImageSettled.Add(nodeId);
        if (context.Document is not { } document || context.JsEngine is not { } engine) return;
        var node = document.GetById(nodeId);
        if (node is not null) engine.NotifyImageSettled(node, src, success);
    }

    private void ResetImageLoadForTarget(PageContext context, string nodeId, string src)
    {
        lock (context.ResourceGate)
        {
            if (ImageSourceMatches(context, nodeId, src)) return;
        }
        if (context.Document?.GetById(nodeId) is not { } node) return;
        context.JsEngine?.ResetImageLoad(node, src);
    }

    /// <summary>Parses one stylesheet the host collected,
    /// expanding its @import rules (CSS Cascading 5): the text
    /// is probe-parsed for its valid imports; each import is
    /// fetched (see ExpandImportAsync) and parsed under the
    /// import's own layer / supports / media conditions; a
    /// second parse then splices the imported sheets in at
    /// their imports' positions, so cascade order, layer order
    /// and font-face provenance are exactly the flattened
    /// sheet's. A sheet without imports costs the one parse.
    /// Imported texts are collected into importedSegments
    /// (deepest first), each with the composed @import context
    /// it was fetched under, so the keyframes pass sees
    /// @keyframes the imported sheets declare WITH their
    /// conditions (section 197) instead of as bare text.
    /// sheetUri is the sheet's
    /// own URL (null for an inline &lt;style&gt;, whose imports
    /// resolve against documentBase); chain holds the URLs of
    /// the sheets currently being expanded above this one --
    /// the cycle cut.</summary>
    private async Task<CssStylesheet> ParseSheetExpandingImportsAsync(
        PageContext context, string cssText, Uri? sheetUri, Uri? documentBase, CssImportRule? under,
        HashSet<string> chain, List<(string Text, CssImportRule? Context)> importedSegments, string sheetKey, CancellationToken cancellationToken)
    {
        // sheetKey identifies this sheet's occurrence for
        // anonymous-layer minting (section 198): the same key on
        // the probe and expansion parses (and on every re-parse
        // of the same element) keeps the minted names consistent,
        // and distinct occurrences never share a name. An
        // imported sheet's key extends its importer's with the
        // import's position, so the same URL imported from two
        // places is two occurrences.
        // The sheet's own base is its final URI, or the document
        // base for an inline style (documentBase): the @font-face
        // identity (section 199) and relative-URL resolution must
        // match the frontier and dynamic parses of the same
        // element, or one rule seeds twice (section 119).
        var sheetBase = sheetUri ?? documentBase;
        var probe = under is null
            ? CssStylesheetParser.Parse(cssText, sheetBase, null, sheetKey)
            : CssStylesheetParser.ParseImported(cssText, sheetBase, under, null, sheetKey);
        if (probe.Imports.Count == 0) return probe;
        var expanded = new List<CssStylesheet?>();
        for (var importIndex = 0; importIndex < probe.Imports.Count; importIndex++)
            expanded.Add(await ExpandImportAsync(context, probe.Imports[importIndex], sheetBase, chain, importedSegments, sheetKey + "/" + importIndex, cancellationToken));
        var queue = new Queue<CssStylesheet?>(expanded);
        CssStylesheet? Next(CssImportRule _) => queue.Count > 0 ? queue.Dequeue() : null;
        return under is null
            ? CssStylesheetParser.Parse(cssText, sheetBase, Next, sheetKey)
            : CssStylesheetParser.ParseImported(cssText, sheetBase, under, Next, sheetKey);
    }

    /// <summary>Fetches and expands one @import: the URL
    /// resolves against the importing sheet's base (its own
    /// URL, or the document's for an inline style); a URL
    /// already on the chain is a cycle and is cut; a fetch
    /// failure or a non-2xx answer splices nothing. The
    /// parser records the outcome on the importing sheet (a
    /// null return here is its "not loaded" diagnostic);
    /// the specific reason goes to the debug log.</summary>
    private async Task<CssStylesheet?> ExpandImportAsync(
        PageContext context, CssImportRule import, Uri? importingBase,
        HashSet<string> chain, List<(string Text, CssImportRule? Context)> importedSegments, string childKey, CancellationToken cancellationToken)
    {
        if (importingBase is null)
        {
            BrowserDebugLog.Log("style", $"@import '{import.Url}' not fetched: the importing sheet has no base URL");
            return null;
        }
        Uri target;
        try { target = new Uri(importingBase, import.Url); }
        catch (UriFormatException)
        {
            BrowserDebugLog.Log("style", $"@import '{import.Url}' not fetched: unresolvable against {importingBase}");
            return null;
        }
        if (!chain.Add(target.AbsoluteUri))
        {
            BrowserDebugLog.Log("style", $"@import cycle cut at {target}");
            return null;
        }
        // data: imports decode locally (G2): no transport, no CORS
        // protocol -- a data: URL is not a request. Undecodable or
        // non-CSS payloads splice nothing, like a failed fetch.
        if (string.Equals(target.Scheme, "data", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryDecodeDataStylesheet(target.OriginalString, out var dataCss))
            {
                BrowserDebugLog.Log("style", $"@import {target} failed: undecodable data: URL");
                return null;
            }
            var dataSheet = await ParseSheetExpandingImportsAsync(context, dataCss, null, importingBase, import, chain, importedSegments, childKey, cancellationToken);
            importedSegments.Add((dataCss, import));
            return dataSheet;
        }
        try
        {
            // Surface 4 (checklist A5): @import applies no CORS protocol
            // (css-cascade-5 privacy §) -- always the no-CORS-mode
            // fetch, named explicitly so the branch stays total.
            var fetched = await FetchSubresourceAsync(context, context.Uri, target, PageScriptCorsMode.None, "stylesheet", "stylesheet", cancellationToken);
            if (fetched.StatusCode is < 200 or >= 300)
            {
                BrowserDebugLog.Log("style", $"@import {target} answered HTTP {fetched.StatusCode}; nothing spliced");
                return null;
            }
            var text = Decode(fetched);
            var sheet = await ParseSheetExpandingImportsAsync(context, text, fetched.FinalUri, null, import, chain, importedSegments, childKey, cancellationToken);
            importedSegments.Add((text, import));
            return sheet;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            BrowserDebugLog.Log("style", $"@import {target} failed: {ex.Message}");
            return null;
        }
        finally { chain.Remove(target.AbsoluteUri); }
    }

    // Decodes a data: stylesheet payload (G2): percent-decoded,
    // or base64-decoded with a ;base64 marker. Accepts an empty
    // or CSS-ish mediatype; anything else is not a stylesheet.
    private static bool TryDecodeDataStylesheet(string url, out string css)
    {
        css = "";
        int comma = url.IndexOf(',');
        if (comma < 0 || !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
        var meta = url[5..comma].Trim();
        var data = url[(comma + 1)..];
        bool base64 = meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase);
        var mediatype = base64 ? meta[..^7].Trim() : meta;
        if (mediatype.Length > 0 && !mediatype.Contains("css", StringComparison.OrdinalIgnoreCase)
            && !mediatype.StartsWith("text/", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            css = base64
                ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(data))
                : Uri.UnescapeDataString(data);
            return true;
        }
        catch { return false; }
    }

    private async Task CollectAuthorStylesAsync(PageContext context, Uri? baseUri, CancellationToken cancellationToken, bool includeFonts = true)
    {
        var previousSheets = SheetCollectionIdentity(context);
        context.AuthorSheets.Clear();
        context.AuthorSheetOrigins.Clear();
        context.AuthorSheetTexts.Clear();
        context.AuthorSheetKeyframeSegments.Clear();
        // The apply loop below re-syncs each applied element's
        // dynamic-state key; until it does, no state may claim a
        // sheet the cascade no longer holds.
        foreach (var dynamicState in context.DynamicSheets.Values) dynamicState.AppliedKey = null;
        // Surface 4: font diagnostics outlive a sheet recollection.
        // The font pass is not re-run (FontFacesFetched dedup), so a
        // recollection that dropped them would erase failures the
        // page still has; the sheet diagnostics below are re-derived
        // from the re-fetched sheets, while the font entries are
        // owned by the font pass and restored verbatim.
        var fontDiagnostics = context.StyleDiagnostics.Where(d => d.StartsWith("@font-face ", StringComparison.Ordinal)).ToList();
        context.StyleDiagnostics.Clear();
        context.StyleDiagnostics.AddRange(fontDiagnostics);
        var document = context.Document;
        if (document is null) return;
        // Linked sheets are fetched concurrently (bounded), but
        // applied strictly in document order: cascade order must never
        // depend on fetch completion order. Each slot carries its own
        // result or error; the apply loop awaits slots in order.
        // Scheduler integration (after the lifecycle fixes): fetches
        // are AsyncIo work items sharing the page's I/O budget with
        // images; parsing stays on this flow and application stays in
        // document order. NCT_WORK_SCHEDULER=0 keeps the pre-scheduler
        // semaphore path, as with images.
        var fetchGate = new SemaphoreSlim(4);
        // A slot's FullText is its own text with its @imported
        // sheets' texts spliced ahead of it (deepest first):
        // what the stored sheet text and the keyframes pass
        // see, so imported @keyframes survive. CssText stays
        // the element's own text (the dynamic state's key).
        var slots = new List<Task<(CssStylesheet? Sheet, string? Error, string? CssText, string? FullText, List<(string Text, CssImportRule? Context)> Segments)>>();
        // Parallel to slots: the link element each slot fetched for
        // (null for <style> slots), so the apply loop can settle the
        // element's load/error event with the fetch's outcome.
        var slotLinks = new List<(BrowserDocument.Node Element, string Href)?>();
        // Parallel to slots: the element each slot belongs to,
        // recorded as the sheet's cascade origin (see PageContext).
        var slotOrigins = new List<string>();
        var outstanding = new List<WorkHandle<FetchedPage>>();

        async Task<PageContext.SheetResource> FetchSheetResourceLegacyAsync(Uri target, string sheetKey, PageScriptCorsMode corsMode)
        {
            var trace = context.Trace.Start($"Stylesheet: {target}", context.TraceRoot);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await fetchGate.WaitAsync(cancellationToken);
                try
                {
                    var fetched = await FetchSubresourceAsync(context, context.Uri, target, corsMode, "stylesheet", "stylesheet", cancellationToken);
                    var fetchMs = watch.ElapsedMilliseconds;
                    var resource = await BuildSheetResourceAsync(context, fetched, target, baseUri, sheetKey, cancellationToken);
                    BrowserDebugLog.Log("style", $"stylesheet {target.GetLeftPart(UriPartial.Path)} fetch={fetchMs}ms parse={watch.ElapsedMilliseconds - fetchMs}ms rules={resource.Sheet?.Rules.Count ?? 0}");
                    context.Trace.End(trace, detail: $"HTTP {fetched.StatusCode}; {resource.Sheet?.Diagnostics.Count ?? 0} diagnostics");
                    return resource;
                }
                finally { fetchGate.Release(); }
            }
            catch (Exception ex) { context.Trace.End(trace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); return new PageContext.SheetResource { TransportError = ex.Message, SheetKey = sheetKey }; }
        }

        async Task<(CssStylesheet?, string?, string?, string?, List<(string Text, CssImportRule? Context)>)> SlotFromResourceAsync(Task<PageContext.SheetResource> resourceTask, string href, Uri? target)
        {
            // A shared sheet task can fault outright (a dynamic fetch
            // started mid-import for the same element faults the
            // task the collection later awaits): like a transport
            // error, that settles the element with an error, never
            // the navigation. The apply loop below turns the error
            // into the element's error event and a diagnostic.
            PageContext.SheetResource resource;
            try { resource = await resourceTask; }
            catch (Exception ex) { return (null, $"stylesheet fetch failed ({href}): {ex.Message}", null, null, []); }
            if (resource.TransportError is { } transportError) return (null, $"stylesheet fetch failed ({href}): {transportError}", null, null, []);
            if (!resource.Parsed)
            {
                // The dynamic path fetched this sheet first and,
                // the answer being a non-2xx, never parsed the
                // body (its measured rule). The collection parses
                // any completed response, so the parse happens
                // here, once, into the shared resource.
                var importedSegments = new List<(string Text, CssImportRule? Context)>();
                resource.Sheet = await ParseSheetExpandingImportsAsync(context, resource.OwnText, resource.FinalUri, baseUri, null,
                    target is null ? new HashSet<string>(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal) { target.AbsoluteUri },
                    importedSegments, resource.SheetKey, cancellationToken);
                resource.ImportedSegments = importedSegments;
                resource.FullText = importedSegments.Count == 0 ? null
                    : string.Join("\n", importedSegments.Select(s => s.Text)) + "\n" + resource.OwnText;
                resource.Parsed = true;
            }
            return (resource.Sheet, null, resource.OwnText, resource.FullText, resource.ImportedSegments);
        }

        async Task<PageContext.SheetResource> FetchSheetResourceScheduledAsync(Uri target, string sheetKey, PageScriptCorsMode corsMode)
        {
            var trace = context.Trace.Start($"Stylesheet: {target}", context.TraceRoot);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var handle = workScheduler.Enqueue(new WorkRequest<FetchedPage>
            {
                Name = $"Stylesheet: {target}",
                PageKey = context,
                Generation = context.Generation,
                Execution = WorkExecution.AsyncIo,
                Cancellation = cancellationToken,
                Run = token => FetchSubresourceAsync(context, context.Uri, target, corsMode, "stylesheet", "stylesheet", token),
            });
            outstanding.Add(handle);
            try
            {
                var fetched = await handle.Result;
                var fetchMs = watch.ElapsedMilliseconds;
                var resource = await BuildSheetResourceAsync(context, fetched, target, baseUri, sheetKey, cancellationToken);
                BrowserDebugLog.Log("style", $"stylesheet {target.GetLeftPart(UriPartial.Path)} fetch={fetchMs}ms parse={watch.ElapsedMilliseconds - fetchMs}ms rules={resource.Sheet?.Rules.Count ?? 0}");
                context.Trace.End(trace, detail: $"HTTP {fetched.StatusCode}; {resource.Sheet?.Diagnostics.Count ?? 0} diagnostics");
                return resource;
            }
            catch (Exception ex) { context.Trace.End(trace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); return new PageContext.SheetResource { TransportError = ex.Message, SheetKey = sheetKey }; }
        }

        async Task<PageContext.SheetResource> BuildStyleResourceAsync(string text, string sheetKey)
        {
            // An inline sheet's imports resolve against the
            // document (the collection's baseUri): the sheet
            // itself has no URL of its own.
            var importedSegments = new List<(string Text, CssImportRule? Context)>();
            var sheet = await ParseSheetExpandingImportsAsync(context, text, null, baseUri, null,
                new HashSet<string>(StringComparer.Ordinal), importedSegments, sheetKey, cancellationToken);
            return new PageContext.SheetResource
            {
                Sheet = sheet,
                StatusCode = 200,
                OwnText = text,
                FullText = importedSegments.Count == 0 ? null
                    : string.Join("\n", importedSegments.Select(s => s.Text)) + "\n" + text,
                ImportedSegments = importedSegments,
                Parsed = true,
                SheetKey = sheetKey,
            };
        }

        foreach (var element in document.Descendants(document.DocumentNode).Where(n => n.Kind == BrowserNodeKind.Element))
        {
            if (string.Equals(element.Name, "style", StringComparison.OrdinalIgnoreCase))
            {
                // A style element whose media list does not match
                // the screen contributes no rules (same shape as a
                // non-matching link above, minus the load event).
                if (!LinkMediaApplies(element.GetAttribute("media"), MediaContextNow())) continue;
                // A script override (G2) replaces the element's
                // text for this collection pass.
                var cssText = context.DocumentSheetOverrides.TryGetValue(element.Id, out var overridden) ? overridden : TextOf(element);
                slots.Add(SlotFromResourceAsync(
                    GetSheetResourceAsync(context, SheetResourceKey(element.Id, null, baseUri, cssText), () => BuildStyleResourceAsync(cssText, element.Id)),
                    cssText, null));
                slotLinks.Add(null);
                slotOrigins.Add(element.Id);
            }
            else if (string.Equals(element.Name, "link", StringComparison.OrdinalIgnoreCase)
                     && (element.GetAttribute("rel")?.Contains("stylesheet", StringComparison.OrdinalIgnoreCase) ?? false)
                     && element.GetAttribute("href") is { Length: > 0 } href)
            {
                // Link media: a sheet whose media list does not
                // match the screen never applies (a print sheet hid
                // OSM's sidebar). Skip the fetch, but settle the
                // link's load so pages gating work on it do not
                // stall (browsers fire load for non-matching media
                // links; the sheet is intentionally not downloaded).
                if (!LinkMediaApplies(element.GetAttribute("media"), MediaContextNow()))
                {
                    context.JsEngine?.NotifyLinkSettled(element, href, true);
                    continue;
                }
                if (baseUri is null) { context.StyleDiagnostics.Add($"linked stylesheet not fetched (no base URI): {href}"); continue; }
                var target = new Uri(baseUri, href);
                // Surface 4: the link's crossorigin state, snapshotted
                // with the URL (the DS4 rule); a shared resource keeps
                // its first fetch's mode (the key is per element, whose
                // attribute is read once here).
                var corsMode = Nct.Browser.Core.JavaScript.SubresourceCorsMode.FromCrossoriginAttribute(element.GetAttribute("crossorigin"));
                if (!WorkSchedulerEnabled) { slots.Add(SlotFromResourceAsync(GetSheetResourceAsync(context, SheetResourceKey(element.Id, target, baseUri, null), () => FetchSheetResourceLegacyAsync(target, element.Id, corsMode)), href, target)); slotLinks.Add((element, href)); slotOrigins.Add(element.Id); continue; }
                var resourceKey = SheetResourceKey(element.Id, target, baseUri, null);
                bool resourceCached;
                lock (context.SheetResources) resourceCached = context.SheetResources.ContainsKey(resourceKey);
                if (!resourceCached)
                {
                    // Incremental admission, as in the image pass: a
                    // page with more sheets than the queue bound is
                    // still collected in full. A cached resource
                    // starts no fetch, so it needs no admission.
                    while (!context.Token.IsCancellationRequested)
                    {
                        outstanding.RemoveAll(h => h.Completion.IsCompleted);
                        if (outstanding.Count < AdmissionWindow) break;
                        await Task.WhenAny(outstanding.Select(h => h.Completion));
                    }
                    if (context.Token.IsCancellationRequested) return;
                }
                slots.Add(SlotFromResourceAsync(GetSheetResourceAsync(context, resourceKey, () => FetchSheetResourceScheduledAsync(target, element.Id, corsMode)), href, target));
                slotLinks.Add((element, href));
                slotOrigins.Add(element.Id);
            }
        }
        var applied = 0;
        var keyframesSegments = new List<(string Text, CssImportRule? Context)>();
        for (var slotIndex = 0; slotIndex < slots.Count; slotIndex++)
        {
            var slot = slots[slotIndex];
            if (context.Token.IsCancellationRequested) return;
            var (sheet, error, cssText, fullText, segments) = await slot;
            applied++;
            ReportProgress(context, "Loading styles and fonts", $"stylesheet {applied} of {slots.Count}");
            // Settle the link element's load/error with the fetch's
            // outcome (the bindings deliver it on the page scheduler,
            // once per element+href). Pages gate real work on this
            // event -- kevlar's player bootstrap waits on the
            // player-css link's load before creating the player.
            if (slotIndex < slotLinks.Count && slotLinks[slotIndex] is { } settledLink)
                context.JsEngine?.NotifyLinkSettled(settledLink.Element, settledLink.Href, sheet is not null);
            if (error is not null) { context.StyleDiagnostics.Add(error); continue; }
            if (sheet is not null)
            {
                context.AuthorSheets.Add(sheet);
                context.AuthorSheetOrigins.Add(slotOrigins[slotIndex]);
                context.AuthorSheetTexts.Add(fullText ?? cssText ?? "");
                var sheetSegments = new List<(string Text, CssImportRule? Context)>(segments);
                if (cssText is not null) sheetSegments.Add((cssText, null));
                context.AuthorSheetKeyframeSegments.Add(sheetSegments);
                // Sync the dynamic path's per-element state to
                // what the collection applied: the key is the href
                // for a link slot, the text for a style slot.
                GetOrCreateDynamicSheetState(context, slotOrigins[slotIndex]).AppliedKey =
                    slotLinks[slotIndex] is { } appliedLink ? appliedLink.Href : cssText;
            }
            if (cssText is not null) { keyframesSegments.AddRange(segments); keyframesSegments.Add((cssText, null)); }
        }
        // @keyframes live in the same text the engine parses (which
        // skips them with a diagnostic): collect them host-side so the
        // animation state names resolve against every sheet. Each
        // segment carries the composed @import context it was
        // fetched under (section 197), so keyframes from a sheet
        // imported under a failing condition do not resolve.
        context.Animations.SetKeyframes(keyframesSegments.SelectMany(seg => KeyframesParser.Parse(seg.Text, seg.Context, MediaContextNow())));
        foreach (var sheet in context.AuthorSheets) context.StyleDiagnostics.AddRange(sheet.Diagnostics);
        SeedFontFaces(context);
        if (includeFonts) await CollectFontFacesAsync(context, cancellationToken);
        BrowserDebugLog.Log("style", $"collected {context.AuthorSheets.Count} author sheet(s), {context.AuthorSheets.Sum(sh => sh.Rules.Count)} rule(s), {context.StyleDiagnostics.Count} diagnostic(s)");
        foreach (var diagnostic in context.StyleDiagnostics) BrowserDebugLog.Log("style", diagnostic);
        if (!previousSheets.SequenceEqual(SheetCollectionIdentity(context)))
            context.StyleRevision++;
    }

    // Include ordered origins, text, base URLs and import contexts: identical
    // source text under a different base or import condition is not identical CSS.
    private static string[] SheetCollectionIdentity(PageContext context) =>
        context.AuthorSheets.Select((sheet, i) => string.Join("\u001f",
            context.AuthorSheetOrigins[i], context.AuthorSheetTexts[i], sheet.BaseUri?.ToString() ?? "",
            string.Join("\u001e", context.AuthorSheetKeyframeSegments[i].Select(segment =>
                segment.Text + "\u001d" + segment.Context)))).ToArray();

    // ---- Post-pass dynamic stylesheets -------------------------
    //
    // The host's half of the dynamic-stylesheet path (the
    // bindings' candidate collector is the other half). The pass
    // collects stylesheets only while it runs; this path
    // reconciles ONE element at a time, at any page time, the way
    // a collection would treat that element: a connected
    // stylesheet link is fetched through the checked transport,
    // its sheet enters the cascade at the element's document
    // position, and the element settles through the engine; a
    // <style> element's sheet is its text, applied synchronously;
    // an element that leaves the document, or stops being a
    // stylesheet link while idle, retracts its sheet. The
    // lifecycle semantics are Chrome-measured (CfT 158, this
    // tranche's probe record in the capability ledger): removal
    // mid-flight makes the completion inert (no apply, no
    // event); an href change opens a new cycle at once -- the
    // old sheet stays applied while the new fetch is in flight,
    // a success replaces it, a failure leaves the element with
    // no sheet; a rel change mid-flight does NOT disturb the
    // cycle (the completion revalidates connectedness and href,
    // never rel). @import inside a dynamic LINK sheet is
    // expanded exactly as in a collected one (its fetch path
    // expands before applying); inside a dynamic <style>
    // element it is not -- the element's sheet is its text,
    // applied synchronously, so the parser records the import
    // and diagnoses it unresolved. A collected <style> does
    // expand its imports, during the collection.

    internal static PageContext.DynamicSheetState GetOrCreateDynamicSheetState(PageContext context, string nodeId)
    {
        if (!context.DynamicSheets.TryGetValue(nodeId, out var state))
            context.DynamicSheets[nodeId] = state = new PageContext.DynamicSheetState();
        return state;
    }

    private static bool IsInMainDocument(BrowserDocument document, BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (current.Id == document.DocumentNode.Id) return true;
        return false;
    }

    /// <summary>Reconciles one stylesheet-bearing element
    /// against the document's current state (the network
    /// bridge's entry point for the bindings' candidates).</summary>
    /// <summary>Builds the shared sheet resource (section 248) from one fetched
    /// response: decode, then parse with imports expanded. Section 199: the
    /// sheet's base is its FINAL response URI (after redirects), not the
    /// request URI -- imports and url()s resolve against where the sheet
    /// actually came from (Chrome: a 302'd sheet's relative import reads 222
    /// from the target directory where the request directory's file reads
    /// 111). documentBase is the fallback base for a sheet with no final URI
    /// of its own.</summary>
    private async Task<PageContext.SheetResource> BuildSheetResourceAsync(PageContext context, FetchedPage fetched, Uri target, Uri? documentBase, string sheetKey, CancellationToken cancellationToken)
    {
        var cssText = Decode(fetched);
        var importedSegments = new List<(string Text, CssImportRule? Context)>();
        var sheet = await ParseSheetExpandingImportsAsync(context, cssText, fetched.FinalUri, documentBase, null,
            new HashSet<string>(StringComparer.Ordinal) { target.AbsoluteUri }, importedSegments, sheetKey, cancellationToken);
        return new PageContext.SheetResource
        {
            Sheet = sheet,
            StatusCode = fetched.StatusCode,
            FinalUri = fetched.FinalUri,
            OwnText = cssText,
            FullText = importedSegments.Count == 0 ? null
                : string.Join("\n", importedSegments.Select(s => s.Text)) + "\n" + cssText,
            ImportedSegments = importedSegments,
            Parsed = true,
            SheetKey = sheetKey,
        };
    }

    /// <summary>The dynamic path's sheet fetch (section 248): fetches through
    /// the checked transport and, the answer being a 2xx, parses it into the
    /// shared resource. A non-2xx body is stored unparsed: the dynamic path's
    /// measured rule is that such a sheet is an error and applies nothing,
    /// while the collection parses any completed response -- it parses the
    /// stored text on demand if it reaches this resource first-hand.</summary>
    private async Task<PageContext.SheetResource> FetchSheetResourceDirectAsync(PageContext context, Uri target, string sheetKey, PageScriptCorsMode corsMode, CancellationToken cancellationToken)
    {
        var fetched = await FetchSubresourceAsync(context, context.Uri, target, corsMode, "stylesheet", "stylesheet", cancellationToken);
        if (fetched.StatusCode is < 200 or >= 300)
            return new PageContext.SheetResource { StatusCode = fetched.StatusCode, FinalUri = fetched.FinalUri, OwnText = Decode(fetched), SheetKey = sheetKey };
        return await BuildSheetResourceAsync(context, fetched, target, null, sheetKey, cancellationToken);
    }

    /// <summary>The one fetch-and-parse a stylesheet element gets per
    /// navigation (section 248): the first consumer to need the element's
    /// sheet starts it; every later consumer -- the post-script
    /// recollection, the dynamic-stylesheet path -- awaits the same task.
    /// The stored value is the task itself, so consumers racing one sheet
    /// share the one flight.</summary>
    private static Task<PageContext.SheetResource> GetSheetResourceAsync(PageContext context, string key, Func<Task<PageContext.SheetResource>> factory)
    {
        lock (context.SheetResources)
        {
            if (context.SheetResources.TryGetValue(key, out var existing)) return existing;
            var created = factory();
            context.SheetResources[key] = created;
            return created;
        }
    }

    /// <summary>Drops an element's shared sheet resources (section 248):
    /// called when the dynamic path retracts the element's sheet, which
    /// ends its fetch cycle.</summary>
    private static void EvictSheetResources(PageContext context, string elementId)
    {
        lock (context.SheetResources)
        {
            var prefix = elementId + "\n";
            foreach (var key in context.SheetResources.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                context.SheetResources.Remove(key);
        }
    }

    /// <summary>The sheet-resource key (section 248): the element occurrence,
    /// what it points at and the base it was resolved against. The element
    /// id keeps two elements pointing at one URL distinct -- their sheets
    /// hold separate cascade slots and separate section 197/198 parse
    /// contexts -- and a changed href or changed style text is a different
    /// key, so a script's edit fetches afresh while an unchanged sheet
    /// never does.</summary>
    private static string SheetResourceKey(string elementId, Uri? target, Uri? baseUri, string? styleText) =>
        styleText is not null
            ? elementId + "\n<style>\n" + (baseUri?.AbsoluteUri ?? "") + "\n" + styleText
            : elementId + "\n" + (target?.AbsoluteUri ?? "") + "\n" + (baseUri?.AbsoluteUri ?? "");

    private void ReconcileStylesheetElement(PageContext context, string nodeId)
    {
        if (context.IsDisposed || context.Token.IsCancellationRequested) return;
        var document = context.Document;
        if (document is null) return;
        var node = document.GetById(nodeId);
        if (node is null)
        {
            // Released from the store: retract by id, drop state.
            RetractDynamicSheet(context, nodeId);
            context.DynamicSheets.Remove(nodeId);
            return;
        }
        var isLink = node.Kind == BrowserNodeKind.Element && string.Equals(node.Name, "link", StringComparison.OrdinalIgnoreCase);
        var isStyle = node.Kind == BrowserNodeKind.Element && string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase);
        if (!isLink && !isStyle) { RetractDynamicSheet(context, nodeId); return; }
        context.DynamicSheets.TryGetValue(nodeId, out var state);
        if (!IsInMainDocument(document, node))
        {
            // Disconnected -- or in a shadow tree or template,
            // whose sheets are not the document cascade's:
            // retract any applied sheet and abandon interest in
            // a flight (its completion revalidates, lands inert).
            RetractDynamicSheet(context, nodeId);
            if (state is not null) { state.FetchingHref = null; state.AppliedKey = null; }
            return;
        }
        if (isStyle)
        {
            // The effective text is the script override (G2) when
            // one is active, else the element's text.
            var effective = context.DocumentSheetOverrides.TryGetValue(nodeId, out var overridden) ? overridden : TextOf(node);
            if (state is not null && state.AppliedKey == effective && context.AuthorSheetOrigins.Contains(nodeId)) return;
            if (state?.FetchingStyleText == effective) return;
            var probe = CssStylesheetParser.Parse(effective, context.Uri, null, node.Id);
            // The engine probe drops imports with an invalid
            // layer() production (diagnosed, not recorded); the
            // CSSOM keeps them (measured), and the element still
            // settles -- so a CSSOM-kept import opens the cycle
            // even when the engine probe is empty.
            if (probe.Imports.Count == 0 && !DomBindings.CssomTextHasImport(effective))
            {
                // The inline sheet's base is the document base,
                // matching the collection and frontier parses
                // (section 119).
                InsertDynamicSheet(context, document, node, probe, effective);
                GetOrCreateDynamicSheetState(context, nodeId).AppliedKey = effective;
                return;
            }
            // @import: open an expansion cycle (the link fetch's
            // shape) -- the element settles load/error when its
            // imports resolve.
            state ??= GetOrCreateDynamicSheetState(context, nodeId);
            state.FetchingStyleText = effective;
            context.NoteDynamicStylesheetStarted();
            context.JsEngine?.ResetStyleLoad(node, effective);
            _ = RunStyleImportAsync();
            return;

            async Task RunStyleImportAsync()
            {
                CssStylesheet? sheet = null;
                string? error = null;
                List<(string Text, CssImportRule? Context)>? segments = null;
                try
                {
                    var importedSegments = new List<(string Text, CssImportRule? Context)>();
                    sheet = await ParseSheetExpandingImportsAsync(context, effective, null, context.Uri, null,
                        new HashSet<string>(StringComparer.Ordinal), importedSegments,
                        SheetResourceKey(node.Id, null, context.Uri, effective), context.Token);
                    segments = importedSegments;
                }
                catch (Exception ex) { error = ex.Message; }
                QueueStyleCompletion(context, nodeId, effective, sheet, error, segments);
            }
        }
        // A stylesheet link: the desired state is its href under
        // a stylesheet rel (the collection's own test).
        var href = node.GetAttribute("href");
        var relIsStylesheet = node.GetAttribute("rel")?.Contains("stylesheet", StringComparison.OrdinalIgnoreCase) ?? false;
        if (!relIsStylesheet)
        {
            // Rel leaving "stylesheet" retracts an applied, idle
            // sheet at once; a fetch already in flight completes
            // undisturbed.
            if (state?.FetchingHref is null)
            {
                RetractDynamicSheet(context, nodeId);
                if (state is not null) state.AppliedKey = null;
            }
            return;
        }
        if (string.IsNullOrEmpty(href))
        {
            RetractDynamicSheet(context, nodeId);
            if (state is not null) { state.AppliedKey = null; state.FetchingHref = null; }
            return;
        }
        state ??= GetOrCreateDynamicSheetState(context, nodeId);
        if (state.FetchingHref == href) return;
        if (state.AppliedKey == href && context.AuthorSheetOrigins.Contains(nodeId)) return;
        StartDynamicSheetFetch(context, node, href, state);
    }

    private void StartDynamicSheetFetch(PageContext context, BrowserDocument.Node node, string href, PageContext.DynamicSheetState state)
    {
        if (context.Uri is not { } baseUri)
        {
            // The collection's answer for the same case: a
            // diagnostic and no fetch (a LoadBytes page has no
            // base to resolve against).
            context.StyleDiagnostics.Add($"linked stylesheet not fetched (no base URI): {href}");
            return;
        }
        if (!Uri.TryCreate(baseUri, href, out var target))
        {
            context.StyleDiagnostics.Add($"linked stylesheet not fetched (unresolvable href): {href}");
            return;
        }
        state.FetchingHref = href;
        context.NoteDynamicStylesheetStarted();
        // A new load cycle opens for (element, href): an earlier
        // delivery for the same pair must not suppress this
        // cycle's event.
        context.JsEngine?.ResetLinkLoad(node, href);
        _ = RunAsync();
        async Task RunAsync()
        {
            CssStylesheet? sheet = null;
            string? cssText = null;
            string? error = null;
            List<(string Text, CssImportRule? Context)>? segments = null;
            try
            {
                // Section 248: the fetch and parse are the
                // navigation's shared sheet resource for this
                // element -- a sheet the collection already
                // fetched is not fetched again here, and one
                // fetched here is not fetched again by the
                // post-script recollection.
                var resource = await GetSheetResourceAsync(context, SheetResourceKey(node.Id, target, context.Uri, null),
                    () => FetchSheetResourceDirectAsync(context, target, node.Id,
                        Nct.Browser.Core.JavaScript.SubresourceCorsMode.FromCrossoriginAttribute(node.GetAttribute("crossorigin")),
                        context.Token));
                if (resource.TransportError is { } transportError) error = transportError;
                else if (resource.StatusCode is < 200 or >= 300) error = $"HTTP {resource.StatusCode}";
                else
                {
                    sheet = resource.Sheet;
                    cssText = resource.FullText ?? resource.OwnText;
                    segments = new List<(string Text, CssImportRule? Context)>(resource.ImportedSegments) { (resource.OwnText, null) };
                }
            }
            catch (Exception ex) { error = ex.Message; }
            QueueStylesheetCompletion(context, node.Id, href, sheet, cssText, error, segments);
        }
    }

    /// <summary>Delivers a dynamic stylesheet fetch's outcome
    /// onto the page's task queue (the QueueScriptFetchCompletion
    /// rule: never on the transport's continuation thread; a
    /// disposed page never receives it -- its obligation counter
    /// dies with its context, and every drop path settles the
    /// counter exactly once).</summary>
    private void QueueStylesheetCompletion(PageContext context, string nodeId, string href, CssStylesheet? sheet, string? cssText, string? error, List<(string Text, CssImportRule? Context)>? segments = null)
    {
        if (context.IsDisposed || context.JsEngine is null) { context.NoteDynamicStylesheetSettled(); return; }
        try
        {
            context.JsEngine.QueueTask(() =>
            {
                if (context.IsDisposed) { context.NoteDynamicStylesheetSettled(); return; }
                ApplyDynamicSheet(context, nodeId, href, sheet, cssText, error, segments);
            });
        }
        catch (ObjectDisposedException) { context.NoteDynamicStylesheetSettled(); }
    }

    private void ApplyDynamicSheet(PageContext context, string nodeId, string href, CssStylesheet? sheet, string? cssText, string? error, List<(string Text, CssImportRule? Context)>? segments = null)
    {
        context.NoteDynamicStylesheetSettled();
        if (context.IsDisposed || context.Token.IsCancellationRequested) return;
        var document = context.Document;
        if (document is null) return;
        if (!context.DynamicSheets.TryGetValue(nodeId, out var state)) return;
        if (state.FetchingHref != href) return; // superseded or retracted while in flight
        state.FetchingHref = null;
        var node = document.GetById(nodeId);
        // Completion revalidation, Chrome-measured: the element
        // must still be in the document (removal mid-flight
        // makes the completion inert -- no apply, no event) and
        // its href must still be the fetched one (an href change
        // opened a newer cycle; this one is abandoned silently).
        if (node is null || !IsInMainDocument(document, node)) return;
        if (!string.Equals(node.GetAttribute("href"), href, StringComparison.Ordinal)) return;
        if (error is not null || sheet is null)
        {
            // A failed cycle leaves the element with no sheet:
            // the old sheet, which stayed applied during the
            // flight, is retracted now.
            RetractDynamicSheet(context, nodeId);
            state.AppliedKey = null;
            context.StyleDiagnostics.Add($"stylesheet fetch failed ({href}): {error}");
            context.JsEngine?.NotifyLinkSettled(node, href, success: false);
            return;
        }
        InsertDynamicSheet(context, document, node, sheet, cssText ?? "", segments);
        state.AppliedKey = href;
        context.JsEngine?.NotifyLinkSettled(node, href, success: true);
    }

    /// <summary>Delivers a dynamic style element's import
    /// expansion onto the page's task queue (G2: the link
    /// completion's rule -- never on the transport's
    /// continuation thread; a disposed page never receives it).</summary>
    private void QueueStyleCompletion(PageContext context, string nodeId, string text, CssStylesheet? sheet, string? error, List<(string Text, CssImportRule? Context)>? segments = null)
    {
        if (context.IsDisposed || context.JsEngine is null) { context.NoteDynamicStylesheetSettled(); return; }
        try
        {
            context.JsEngine.QueueTask(() =>
            {
                if (context.IsDisposed) { context.NoteDynamicStylesheetSettled(); return; }
                ApplyStyleSheet(context, nodeId, text, sheet, error, segments);
            });
        }
        catch (ObjectDisposedException) { context.NoteDynamicStylesheetSettled(); }
    }

    private void ApplyStyleSheet(PageContext context, string nodeId, string text, CssStylesheet? sheet, string? error, List<(string Text, CssImportRule? Context)>? segments)
    {
        context.NoteDynamicStylesheetSettled();
        if (context.IsDisposed || context.Token.IsCancellationRequested) return;
        if (!context.DynamicSheets.TryGetValue(nodeId, out var state)) return;
        if (state.FetchingStyleText != text) return;
        state.FetchingStyleText = null;
        var document = context.Document;
        var node = document?.GetById(nodeId);
        // Completion revalidation, Chrome-measured (the link
        // shape): the element must still be in the document and
        // its effective text still the expanded one -- a removal
        // or edit mid-flight lands inert (no apply, no event).
        if (node is null || document is null || !IsInMainDocument(document, node)) return;
        var current = context.DocumentSheetOverrides.TryGetValue(nodeId, out var overridden) ? overridden : TextOf(node);
        if (!string.Equals(current, text, StringComparison.Ordinal)) return;
        var ok = error is null && sheet is not null;
        InsertDynamicSheet(context, document, node,
            ok ? sheet! : CssStylesheetParser.Parse(text, context.Uri, null, nodeId), text, ok ? segments : null);
        state.AppliedKey = text;
        context.JsEngine?.NotifyStyleSettled(node, text, ok);
    }

    /// <summary>Applies a script-mutated document sheet's override
    /// (G2): stores the serialized text and swaps it into the
    /// cascade inputs synchronously; the computed snapshot
    /// observes the mutation after the next style pass (checks
    /// relayout between the mutation and the read, as in 275).
    /// A null text clears the override and reconciles the
    /// element's live text. Runs on the script thread under
    /// the engine gate, like the adopted-sheet sync it
    /// mirrors.</summary>
    internal void SetDocumentSheetOverride(PageContext context, string nodeId, string? cssText)
    {
        if (context.IsDisposed) return;
        if (cssText is null)
        {
            context.DocumentSheetOverrides.Remove(nodeId);
            ReconcileStylesheetElement(context, nodeId);
            return;
        }
        context.DocumentSheetOverrides[nodeId] = cssText;
        var document = context.Document;
        var node = document?.GetById(nodeId);
        if (document is null || node is null || !IsInMainDocument(document, node)) return;
        InsertDynamicSheet(context, document, node, CssStylesheetParser.Parse(cssText, context.Uri, null, "override/" + nodeId), cssText);
        GetOrCreateDynamicSheetState(context, nodeId).AppliedKey = cssText;
    }

    /// <summary>Places a dynamically obtained sheet in the
    /// cascade: at the element's existing slot when it already
    /// has one (an href or text change never moves it -- its
    /// position is its element's), else at the element's
    /// document position among the sheet-bearing elements, so a
    /// later collection rebuild finds the same order and a
    /// dynamic sheet is never simply appended after the
    /// pass-collected ones.</summary>
    internal void InsertDynamicSheet(PageContext context, BrowserDocument document, BrowserDocument.Node node, CssStylesheet sheet, string cssText, List<(string Text, CssImportRule? Context)>? segments = null)
    {
        var existing = context.AuthorSheetOrigins.IndexOf(node.Id);
        if (existing >= 0)
        {
            context.AuthorSheets[existing] = sheet;
            context.AuthorSheetTexts[existing] = cssText;
            context.AuthorSheetKeyframeSegments[existing] = segments ?? [(cssText, null)];
        }
        else
        {
            var at = ComputeSheetInsertIndex(context, document, node);
            context.AuthorSheets.Insert(at, sheet);
            context.AuthorSheetOrigins.Insert(at, node.Id);
            context.AuthorSheetTexts.Insert(at, cssText);
            context.AuthorSheetKeyframeSegments.Insert(at, segments ?? [(cssText, null)]);
        }
        RefreshSheetDerived(context, sheet);
    }

    /// <summary>Removes an element's sheet from the cascade, if
    /// it has one (by origin id; collection-applied sheets
    /// retract exactly as dynamic ones do).</summary>
    private void RetractDynamicSheet(PageContext context, string nodeId)
    {
        // A retraction ends the element's script-override and any
        // import cycle: a reinserted element starts from its text.
        context.DocumentSheetOverrides.Remove(nodeId);
        if (context.DynamicSheets.TryGetValue(nodeId, out var dynamicState)) dynamicState.FetchingStyleText = null;
        var at = context.AuthorSheetOrigins.IndexOf(nodeId);
        if (at < 0) return;
        context.AuthorSheets.RemoveAt(at);
        context.AuthorSheetOrigins.RemoveAt(at);
        context.AuthorSheetTexts.RemoveAt(at);
        context.AuthorSheetKeyframeSegments.RemoveAt(at);
        // Section 248: the retraction ends the element's fetch
        // cycle -- if the element becomes a stylesheet again it
        // fetches afresh (section 155's measured rel-toggle
        // behaviour), so its shared sheet resources go with the
        // retracted sheet.
        EvictSheetResources(context, nodeId);
        RefreshSheetDerived(context, null);
    }

    private static int ComputeSheetInsertIndex(PageContext context, BrowserDocument document, BrowserDocument.Node node)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        var i = 0;
        foreach (var n in document.Descendants(document.DocumentNode)) order[n.Id] = i++;
        if (!order.TryGetValue(node.Id, out var mine)) return context.AuthorSheets.Count;
        var at = 0;
        foreach (var origin in context.AuthorSheetOrigins)
            if (order.TryGetValue(origin, out var position) && position < mine) at++;
        return at;
    }

    /// <summary>Recomputes what derives from the sheet set
    /// after a dynamic apply or retract: @keyframes (rebuilt
    /// from the sheet texts, as a collection rebuilds them),
    /// @font-face seeding (plus a background font collection
    /// when the new sheet declares faces), the style revision
    /// the layout cache keys on, and the content-change
    /// signal.</summary>
    private void RefreshSheetDerived(PageContext context, CssStylesheet? addedSheet)
    {
        var adoptedKeyframes = context.AdoptedDocSheets
            .Where(a => !a.Disabled && AdoptedMediaMatches(a.MediaQueries, MediaContextNow()))
            .Select(a => (Text: a.Text, Context: (CssImportRule?)null));
        context.Animations.SetKeyframes(context.AuthorSheetKeyframeSegments.SelectMany(sheetSegments => sheetSegments).SelectMany(seg => KeyframesParser.Parse(seg.Text, seg.Context, MediaContextNow()))
            .Concat(adoptedKeyframes.SelectMany(seg => KeyframesParser.Parse(seg.Text, seg.Context, MediaContextNow()))));
        SeedFontFaces(context);
        context.StyleRevision++;
        if (addedSheet is { FontFaces.Count: > 0 }) StartFontCollection(context);
        if (ReferenceEquals(current, context)) ContentChanged?.Invoke();
    }

    /// <summary>Re-reads the page's adopted stylesheets from the
    /// bindings and refreshes the cascade's derived state (Stage 3
    /// CSSOM lane, queue 8.2). Runs on the script thread under the
    /// engine gate, like the dynamic-sheet applies it mirrors: the
    /// converted sheets land on the context, then the shared
    /// derived refresh recomputes keyframes, fonts and the style
    /// revision the layout cache keys on.</summary>
    private void SyncAdoptedSheets(PageContext context)
    {
        if (context.IsDisposed || context.Document is null) return;
        List<AdoptedSheetData> doc = new();
        Dictionary<string, List<AdoptedSheetData>> shadows = new();
        if (context.JsEngine is JavaScriptCoreEngine jsc)
        {
            try { (doc, shadows) = jsc.ReadAdoptedSnapshots(); }
            catch { return; }
        }
        context.AdoptedDocSheets.Clear();
        for (var i = 0; i < doc.Count; i++) context.AdoptedDocSheets.Add(ConvertAdoptedSheet(doc[i], "adopted:d:" + i));
        context.AdoptedShadowSheets.Clear();
        foreach (var (key, list) in shadows)
        {
            var converted = new List<PageContext.AdoptedSheet>(list.Count);
            for (var i = 0; i < list.Count; i++) converted.Add(ConvertAdoptedSheet(list[i], "adopted:s:" + key + ":" + i));
            context.AdoptedShadowSheets[key] = converted;
        }
        CssStylesheet? withFaces = null;
        foreach (var adopted in context.AdoptedDocSheets)
            if (adopted.Sheet.FontFaces.Count > 0) { withFaces ??= adopted.Sheet; }
        RefreshSheetDerived(context, withFaces);
    }

    private static PageContext.AdoptedSheet ConvertAdoptedSheet(AdoptedSheetData data, string key) =>
        new(CssStylesheetParser.Parse(data.Text, null, null, key), data.MediaQueries, data.Disabled, data.Text);

    /// <summary>Whether an adopted sheet's sheet-level media admits
    /// the given viewport (ED CSSOM-1 6.1: the MediaList built from
    /// the constructor init; empty means all). Unparseable queries
    /// arrive normalized as "not all" and never match.</summary>
    private static bool AdoptedMediaMatches(string[] queries, CssMediaContext mediaContext)
    {
        if (queries.Length == 0) return true;
        foreach (var query in queries)
        {
            var condition = CssStylesheetParser.TryParseMediaCondition(query);
            if (condition is not null && mediaContext.Matches(condition)) return true;
        }
        return false;
    }

    /// <summary>Whether a link/style media attribute applies to the
    /// screen: absent or blank means all; otherwise any matching
    /// comma-separated query applies (an unparseable query never
    /// matches, as `not all`).</summary>
    private static bool LinkMediaApplies(string? media, CssMediaContext mediaContext)
    {
        if (string.IsNullOrWhiteSpace(media)) return true;
        foreach (var part in media.Split(','))
        {
            var query = part.Trim();
            if (query.Length == 0) continue;
            var condition = CssStylesheetParser.TryParseMediaCondition(query);
            if (condition is not null && mediaContext.Matches(condition)) return true;
        }
        return false;
    }

    /// <summary>Fetches and registers the context's @font-face faces.
    /// Each rule tries its sources in declaration order until one
    /// downloads (through the same checked fetch as every page
    /// resource) and decodes as a typeface; the winner registers
    /// with the font resolver under this context's ownership, so
    /// measurement and painting pick it up and disposal removes it.
    /// A rule whose sources all fail is diagnosed once per context.</summary>
    /// <summary>Seeds the context's Font Loading set from the
    /// collected @font-face rules: one entry per rule, status
    /// Loading (the background fetch is imminent — every collection
    /// flow starts one right after). Idempotent across the
    /// pre-publish and post-script collections, so document.fonts
    /// and ready() observe pending faces before scripts run.</summary>
    private static void SeedFontFaces(PageContext context)
    {
        foreach (var sheet in context.AuthorSheets)
            foreach (var face in sheet.FontFaces)
                context.Fonts.GetOrAddRule(face);
        // 8.2: adopted document sheets carry their own @font-face
        // rules into the Font Loading set, like author sheets.
        foreach (var adopted in context.AdoptedDocSheets)
            foreach (var face in adopted.Sheet.FontFaces)
                context.Fonts.GetOrAddRule(face);
    }

    /// <summary>The media context @keyframes and @font-face
    /// conditions evaluate against (section 197): the view's
    /// current viewport, with the standing 1024x768 fallback
    /// before the first layout (the image pass's convention).</summary>
    private CssMediaContext MediaContextNow() => new(
        LastViewportWidth > 0 ? LastViewportWidth : 1024,
        LastViewportHeight > 0 ? LastViewportHeight : 768);

    private async Task<bool> CollectFontFacesAsync(PageContext context, CancellationToken cancellationToken)
    {
        if (context.Uri is null)
        {
            // No base URI (LoadBytesAsync pages): nothing can fetch,
            // so seeded entries fail instead of pending forever
            // (ready would never settle). Silent — no new diagnostic.
            context.Fonts.MarkAllLoadingAsError("the page has no base URL to resolve the font source against");
            return false;
        }
        // Faces are gathered in declaration order, fetched
        // CONCURRENTLY (bounded, like stylesheets — the serial
        // loop this replaces made a many-face page pay one network
        // round trip per face before it could publish), and
        // registered in declaration order once their fetches
        // settle, so registration never depends on completion
        // order. Each face keeps its own source fallback order.
        var faces = new List<(CssStylesheet Sheet, CssFontFaceRule Rule, PageFontFace Entry)>();
        // Section 197: a face whose conditional context (its
        // declaring sheet's composed import conditions and / or an
        // enclosing @media / @supports block, stamped on the rule
        // at parse) does not admit it on this page is never
        // fetched. The filter runs BEFORE the fetch dedup, so an
        // unconditioned twin rule for the same face still fetches;
        // a blocked rule whose entry no fetchable twin shares is
        // settled back to unloaded below (seeding marks entries
        // loading in anticipation of this pass).
        var blocked = new List<CssFontFaceRule>();
        var mediaContext = MediaContextNow();
        // 8.2: adopted document sheets join the font collection
        // exactly as author sheets do (same conditions, same dedup).
        foreach (var sheet in context.AuthorSheets.Concat(context.AdoptedDocSheets.Select(a => a.Sheet)))
        {
            foreach (var face in sheet.FontFaces)
            {
                if (face.Supports is { Satisfied: false }
                    || face.Media is { } blockedMedia && !mediaContext.Matches(blockedMedia))
                {
                    blocked.Add(face);
                    continue;
                }
                // Section 199: the dedup key carries the
                // stylesheet base (the rule's stamped BaseUri):
                // the same family declared with the same relative
                // source under two different bases is two faces,
                // not one -- each resolves against its own base.
                var key = PageFontFace.RuleKey(face.Family, face.Sources.Select(s => s.Url), face.WeightMin, face.WeightMax, face.Style, face.BaseUri);
                if (!context.FontFacesFetched.Add(key)) continue;
                faces.Add((sheet, face, context.Fonts.GetOrAddRule(face)));
            }
        }
        foreach (var face in blocked)
        {
            var first = face.Sources.FirstOrDefault().Url;
            var shared = faces.Any(f => f.Entry.Source == first
                && f.Entry.BaseUri == face.BaseUri
                && string.Equals(f.Entry.Family, face.Family, StringComparison.OrdinalIgnoreCase)
                && f.Entry.WeightMin == face.WeightMin && f.Entry.WeightMax == face.WeightMax
                && string.Equals(f.Entry.Style, face.Style, StringComparison.OrdinalIgnoreCase));
            if (!shared) context.Fonts.MarkUnloaded(context.Fonts.GetOrAddRule(face));
        }
        if (faces.Count == 0) return false;
        var gate = new SemaphoreSlim(4);
        var done = 0;
        async Task<(CssFontFaceRule Face, PageFontFace Entry, SKTypeface? Typeface, string? UsedUrl, string? Error, long Ms)> FetchFaceAsync((CssStylesheet Sheet, CssFontFaceRule Face, PageFontFace Entry) item)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            await gate.WaitAsync(cancellationToken);
            try
            {
                var (face, entry) = (item.Face, item.Entry);
                SKTypeface? typeface = null;
                string? usedUrl = null;
                string? lastError = null;
                // Sources are tried in declaration order (the CSS
                // Fonts rule: the first source that loads wins).
                // WOFF2 and WOFF1 bytes are converted to sfnt by
                // WebFontDecode - this Skia build's FromData
                // decodes neither, which is why every @font-face
                // fetch on youtube.com failed "did not decode" in
                // the phase-5 evidence (Roboto, YouTube Sans).
                foreach (var (url, _) in face.Sources)
                {
                    try
                    {
                        // A @font-face source resolves against
                        // the stylesheet that declared it, not
                        // the document: the rule carries its
                        // declaring sheet's URL (a face spliced
                        // in from an @imported sheet keeps that
                        // sheet's URL), the sheet's own BaseUri
                        // stands behind it, and inline sheets
                        // fall back to the document URL). Surface 4
                        // (checklist A8): fonts always fetch CORS
                        // (css-fonts-4 §4.8.2) with same-origin
                        // credentials -- cross-origin finals need
                        // the grant or the source fails here and
                        // the next source is tried.
                        var fetched = await FetchSubresourceAsync(context, context.Uri,
                            new Uri(item.Face.BaseUri ?? item.Sheet.BaseUri ?? context.Uri, url),
                            PageScriptCorsMode.Anonymous, "font", "font", cancellationToken);
                        if (fetched.StatusCode != 200) { lastError = $"HTTP {fetched.StatusCode}"; continue; }
                        typeface = WebFontDecode.TypefaceFromBytes(fetched.Bytes);
                        if (typeface is null) { lastError = "the font data did not decode"; continue; }
                        usedUrl = url;
                        break;
                    }
                    catch (Exception ex) { lastError = ex.Message; }
                }
                return (face, entry, typeface, usedUrl, lastError, watch.ElapsedMilliseconds);
            }
            finally
            {
                gate.Release();
                var n = Interlocked.Increment(ref done);
                ReportProgress(context, "Loading styles and fonts", $"font {n} of {faces.Count}");
            }
        }
        var results = await Task.WhenAll(faces.Select(FetchFaceAsync));
        bool registered = false;
        foreach (var (face, entry, typeface, usedUrl, error, ms) in results)
        {
            if (typeface is not null)
            {
                registered = true;
                FontResolver.RegisterWebFont(context, face.Family, face.WeightMin, face.WeightMax, face.Style, typeface, face.UnicodeRange);
                context.Fonts.MarkLoaded(entry, typeface);
                BrowserDebugLog.Log("font", $"registered @font-face '{face.Family}' ({face.Style} {face.WeightMin}-{face.WeightMax}) from {usedUrl} in {ms}ms");
            }
            else
            {
                context.Fonts.MarkError(entry, error ?? "no source could be loaded");
                BrowserDebugLog.Log("font", $"@font-face '{face.Family}' ({face.Style} {face.WeightMin}-{face.WeightMax}) failed in {ms}ms: {error}");
                context.StyleDiagnostics.Add($"@font-face '{face.Family}': no source could be loaded ({error})");
            }
            // The same completion settles document.fonts: the ready
            // promise (and the face's loaded promise, when script
            // has wrapped it) resolves on the engine task queue.
            context.JsEngine?.NotifyFontFaceSettled(entry);
        }
        return registered;
    }

    /// <summary>Starts font collection for a published context in
    /// the background (the image pass's pattern): the page
    /// publishes and paints with fallback faces first, and when
    /// the web fonts land the style revision moves and content
    /// change is raised, so the next paint relayouts with the
    /// real faces — font-display: swap behaviour, and the reason
    /// a many-font page no longer waits on its slowest font
    /// before first paint. Safe to call again after scripts
    /// (faces already fetched are skipped by identity).</summary>
    private void StartFontCollection(PageContext context)
    {
        context.FontsTask = Task.Run(async () =>
        {
            try
            {
                var registered = await CollectFontFacesAsync(context, context.Token);
                if (context.IsDisposed || context.Token.IsCancellationRequested) return;
                if (registered) context.StyleRevision++;
                BrowserDebugLog.Log("font", $"font collection complete for gen={context.Generation} at {context.Clock.ElapsedMilliseconds}ms");
                if (registered && ReferenceEquals(current, context)) ContentChanged?.Invoke();
            }
            catch (Exception ex) { BrowserDebugLog.Log("font", $"font collection failed: {ex.Message}"); }
        });
    }

    // ---- Scripts ----

    /// <summary>
    /// Executes the current page's scripts against the DOM bindings:
    /// inline script text, and src scripts fetched relative to the
    /// page URI. Eligibility follows the HTML rules: only classic
    /// JavaScript types execute — a non-JS type (a template, JSON, an
    /// import map) is data and is never fed to the parser. Module
    /// scripts execute natively (the custom JavaScriptCore build's
    /// module shim): their graph is discovered by scanning static
    /// specifiers, fetched in CORS mode through the checked
    /// transport, registered with the engine, and each entry runs
    /// once with the engine's own module semantics (cycles, live
    /// bindings, top-level await). Ordering in this architecture:
    /// everything runs after parsing. Parser-blocking classic
    /// scripts execute in document order during the pass; module
    /// scripts and classic defer scripts form one deferred queue,
    /// evaluated in document order among themselves once the
    /// in-order pass completes -- HTML's deferral (Checks section
    /// 250) -- at readyState "interactive", ahead of the
    /// DOMContentLoaded firing; a module's graph discovery begins
    /// when its element is reached, chained in document order so
    /// the registration order is unchanged, and only its
    /// evaluation waits. Async scripts execute as
    /// soon as their fetch completes — ahead of later in-order
    /// scripts when already available, the rest in completion order
    /// at the end of the pass, behind the deferred queue. (True
    /// parser-blocking timing for classic scripts is an
    /// architecture limit, unchanged.) A
    /// failing script is diagnosed and the rest still run. The run
    /// belongs to the context that was current when it started:
    /// if a newer navigation publishes meanwhile, the run's remaining work
    /// and its re-collection are discarded rather than written anywhere.
    /// </summary>
    private static bool IsExecutableScriptType(BrowserDocument.Node script, out bool isModule)
    {
        isModule = false;
        var type = script.GetAttribute("type")?.Trim();
        if (string.IsNullOrEmpty(type)) return true;
        if (string.Equals(type, "module", StringComparison.OrdinalIgnoreCase)) { isModule = true; return false; }
        return type.ToLowerInvariant() is "text/javascript" or "application/javascript" or "text/ecmascript" or "application/ecmascript" or "text/jscript";
    }

    // Stage 4 Step 4: the pre-script layout checkpoint as a method so
    // both the one-shot walk and the streaming finish run it. Timed
    // separately from script execution; fires the provisional for a
    // live paint before the complete pass.
    async Task RunPreScriptCheckpointAsync(PageContext context, CancellationToken ct)
    {
        if (ReferenceEquals(current, context))
        {
            // The pre-script layout checkpoint, timed separately
            // from script execution (responsiveness §2): on heavy
            // pages this checkpoint — not any script — is where
            // the scripts stage's time goes, and the stage log
            // alone cannot tell the two apart.
            var checkpointWatch = System.Diagnostics.Stopwatch.StartNew();
            ReportProgress(context, "Laying out", "before scripts");
            // Let a live paint consume the prefix before the ordinary
            // checkpoint reacquires the gates for a complete pass.
            void PrefixUnderLayoutGate(bool engineGateHeld)
            {
                lock (context.LayoutGate)
                {
                    var viewport = RequestedViewport();
                    if (context.Provisional is null)
                        RelayoutCore(context, viewport.Width, viewport.Height, ungated: !engineGateHeld, prefixOnly: true);
                }
            }
            if (ContentChanged is not null && context.Layout is null)
            {
                if (context.JsEngine?.SyncRoot is { } prefixSync)
                {
                    lock (prefixSync) PrefixUnderLayoutGate(true);
                }
                else PrefixUnderLayoutGate(false);
                if (context.Provisional is { } prefix && ReferenceEquals(current, context))
                {
                    ContentChanged?.Invoke();
                    await Task.WhenAny(prefix.Painted.Task, Task.Delay(250, ct)).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                }
            }
            // A reported viewport is recorded before its layout starts;
            // the layout gate therefore waits for that work and reuses it.
            // A host that has reported none need not wait for a frame loop:
            // use the last layout size or the ordinary default instead.
            // Select again inside the gate and retry if a report races it.
            void CheckpointUnderLayoutGate(bool engineGateHeld)
            {
                lock (context.LayoutGate)
                {
                    while (true)
                    {
                        context.Token.ThrowIfCancellationRequested();
                        var viewport = RequestedViewport();
                        // A snapshot, not a frame: callbacks a
                        // boundary script registered wait for a real
                        // frame (section 245).
                        RelayoutCore(context, viewport.Width, viewport.Height, ungated: !engineGateHeld, pulseFrame: false);
                        if (RequestedViewport() == viewport) break;
                    }
                }
            }
            if (context.JsEngine?.SyncRoot is { } sync)
            {
                lock (sync) CheckpointUnderLayoutGate(true);
            }
            else CheckpointUnderLayoutGate(false);
            BrowserDebugLog.Log("script", $"pre-script layout checkpoint: {checkpointWatch.ElapsedMilliseconds}ms (gen={context.Generation})");
        }
    }

    public async Task<IReadOnlyList<string>> RunScriptsAsync(CancellationToken cancellationToken = default)
    {
        var diagnostics = new List<string>();
        var context = current;
        if (context?.Document is not { } document) return diagnostics;
        if (context.ScriptsRun) return ScriptDiagnostics;
        context.ScriptsRun = true;
        // A published page holds a layout snapshot even when no
        // script will ever read one: for a scriptless page the
        // paint path used to be the only layout trigger, so a
        // window that never presented (an unattended session, a
        // debug-driven run) left the page unlaid-out indefinitely —
        // the mechanism behind the follow-on programme's 0/25
        // suite run. The guarantee is unconditional and sits ahead
        // of the script machinery (and of the JSC-availability
        // branch: a scriptless page on a JSC-less build deserves
        // its layout too).
        await RunPreScriptCheckpointAsync(context, cancellationToken);
        if (!JavaScriptCoreEngine.IsAvailable)
        {
            diagnostics.Add("JavaScriptCore is not present in this build; scripts skipped.");
            ScriptDiagnostics = diagnostics;
            BrowserDebugLog.Log("script", diagnostics[^1]);
            var unavailable = context.Trace.Start("JavaScriptCore", context.TraceRoot);
            context.Trace.End(unavailable, TraceState.Skipped, diagnostics[^1]);
            return diagnostics;
        }
        var scripts = document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "script", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        // Zero scripts is the empty case of this same pass, not an
        // exit. The lifecycle firing at the tail of the pass
        // (interactive, DOMContentLoaded, the DS4 obligation wait,
        // complete, window load) belongs to the document, not to
        // the scripts, and a scriptless document is owed it exactly
        // as a scripted one is: Chrome completes the lifecycle for
        // scriptless pages. An early return here used to skip the
        // firing point entirely, so a scriptless page's readyState
        // never left "loading" and no lifecycle event ever fired
        // for one (the state-qualified settle's stage 1 found it:
        // the settle marker was observable while readyState stayed
        // "loading" for 30s; the identical page plus one empty
        // script settled fully). The engine is ensured on the same
        // reasoning: the firing and the readyState surface live on
        // it, and a document with no scripts still has a realm in
        // a browser. The post-script recollection below re-runs
        // over an unmutated document in this case -- both
        // pipelines already collected the parsed document before
        // publication -- which is the same thing the one-empty-
        // script control page has always done.
        var engine = EnsureEngine(context, document);
        // Scripts may read layout (offsetWidth and friends): the
        // snapshot guarantee at the head of this method has already
        // run. Script mutations bump the document version, so the
        // next paint relayouts from the mutated document as usual.
        BrowserDebugLog.Log("script", $"running {scripts.Length} script(s) in page context gen={context.Generation}");

        var pass = new ScriptPass(this, context, engine, cancellationToken);
        int passIndex = 0;
        foreach (var script in scripts)
        {
            passIndex++;
            ReportProgress(context, "Running scripts", $"script {passIndex} of {scripts.Length}");
            if (!await pass.ExecuteBoundaryAsync(script, passIndex, scripts.Length)) return pass.Diagnostics;
        }
        return await pass.FinishAsync();
    }

    // Stage 4 Step 4: finishes a streaming import's script pass after
    // publication. Boundaries already ran at their frontier during
    // the import; the pre-script checkpoint, the deferred queue, the
    // async drain, the recollection and the lifecycle run here, in
    // the one-shot order. A pass that never recorded a boundary
    // takes the legacy walk (identical code for a scriptless page).
    // A degraded import (a boundary declined to continue) skips the
    // deferred phase and lifecycle and publishes the pass
    // diagnostics instead, like the one-shot degraded pass.
    async Task FinishStreamingImportAsync(ScriptPass? pass, bool aborted, PageContext context, CancellationToken token)
    {
        try
        {
            if (pass is null) await RunScriptsAsync(token);
            else if (!aborted)
            {
                await RunPreScriptCheckpointAsync(context, token);
                var scriptDiagnostics = await pass.FinishAsync();
                if (ReferenceEquals(current, context)) ScriptDiagnostics = scriptDiagnostics;
            }
            else if (ReferenceEquals(current, context)) ScriptDiagnostics = pass.Diagnostics;
        }
        catch (Exception ex) { if (ReferenceEquals(current, context)) ScriptDiagnostics = [$"Script execution failed: {ex.Message}"]; BrowserDebugLog.Log("script", $"script run after publication failed: {ex.Message}"); BrowserDebugLog.Log("script", $"script failure detail: {ex}"); }
        context.ScriptsRun = true;
    }

    // Stage 4 Step 4: the script pass as an object, so a streaming
    // import can execute parser-blocking scripts at their frontier
    // instead of collecting them for a post-import walk. One pass
    // per navigation: the one-shot path walks its collected scripts
    // in order, the streaming path feeds one boundary at a time,
    // and both finish through the same deferred phase and
    // lifecycle below.
    internal sealed class ScriptPass
    {
        readonly BrowserPageView view;
        readonly PageContext context;
        readonly JavaScriptCoreEngine engine;
        readonly CancellationToken cancellationToken;
        // True while the pass runs at parser boundaries ahead of
        // publication (currency tripwires off; supersede and
        // disposal unwind through the token and the engine
        // instead). Cleared when the deferred phase begins in
        // FinishAsync (both callers run it post-publication): EOF
        // precedes publication (styles collection sits between),
        // so clearing at EOF stranded modules whose fetch
        // completed in that window. The legacy post-publish walk
        // leaves this false throughout.
        bool midImport;
        internal bool MidImport
        {
            get => midImport;
            set => midImport = value;
        }
        readonly List<string> diagnostics = [];

        public ScriptPass(BrowserPageView view, PageContext context, JavaScriptCoreEngine engine, CancellationToken cancellationToken, bool midImport = false)
        {
            this.view = view;
            this.context = context;
            this.engine = engine;
            this.cancellationToken = cancellationToken;
            this.midImport = midImport;
        }

        bool Superseded() => !midImport && !ReferenceEquals(view.current, context);

        public IReadOnlyList<string> Diagnostics => diagnostics;

        /// <summary>Stage 4 Step 4: true while a script the pass has
        /// seen is still queued to run (an async fetch outstanding,
        /// a deferred entry waiting for EOF). Blocking scripts
        /// execute synchronously at their boundary, so they never
        /// show up here; the prefix gate reads this to decide
        /// whether the frontier is settled.</summary>
        public bool HasUnsettledScripts => pendingAsync.Count > 0 || deferred.Count > 0;
        // Script-ownership banking: while a boundary script runs,
        // the mirror is importing, so its mutations record (like
        // post-import mutations) and bank tombstones the next sync
        // must not revert. Save/restore discipline: nested writes
        // nest, and parser/sync operations outside evaluation keep
        // the flag as they found it (plain loads never set it, so
        // they stay silent with the journal base pinned).
        void WithScriptBanking(Action body)
        {
            var doc = context.Document;
            if (doc is null) { body(); return; }
            using (doc.BankScriptMutations()) body();
        }
        async Task<T> WithScriptBankingAsync<T>(Func<Task<T>> body)
        {
            var doc = context.Document;
            if (doc is null) return await body();
            using (doc.BankScriptMutations()) return await body();
        }
        // Executes one fetched/inline source. Returns false when the
        // run must stop (the page's context was disposed mid-flight).
        bool ExecuteSource(BrowserDocument.Node scriptNode, int idx, string source, string label = "inline", string? sourceUrl = null)
        {
            var scriptTrace = context.Trace.Start($"Script {idx}", context.TraceRoot);
            if (string.IsNullOrWhiteSpace(source)) { context.Trace.End(scriptTrace, TraceState.Skipped, "Empty script"); return true; }
            var executeTrace = context.Trace.Start("Execute", scriptTrace);
            var evalWatch = System.Diagnostics.Stopwatch.StartNew();
            if (Environment.GetEnvironmentVariable("NCT_SPIN_TRACE") == "1")
                BrowserDebugLog.Log("spin", $"script {idx} ({label}) evaluate start");
            // DS1: the pass's classic executions carry the
            // coordinator's currentScript association, and each
            // executed element is marked on the script state
            // record (a later clone inherits already-started). A
            // throw still counts as executed: the script ran.
            engine.PushCurrentScript(scriptNode);
            try { WithScriptBanking(() => engine.Evaluate(source, sourceUrl)); engine.MarkScriptExecuted(scriptNode); context.Trace.End(executeTrace); context.Trace.End(scriptTrace); if (evalWatch.ElapsedMilliseconds >= 50) BrowserDebugLog.Log("script", $"script {idx} ({label}) evaluated in {evalWatch.ElapsedMilliseconds}ms"); return true; }
            catch (JavaScriptException ex) { engine.MarkScriptExecuted(scriptNode); context.Trace.End(executeTrace, TraceState.Failed, ex.Message); context.Trace.End(scriptTrace, TraceState.Failed, ex.Message); diagnostics.Add($"script {idx}: {ex.Message}"); BrowserDebugLog.Log("script", $"script {idx} threw: {ex.Message}"); return true; }
            catch (ObjectDisposedException) { context.Trace.End(executeTrace, TraceState.Cancelled, "Page disposed"); context.Trace.End(scriptTrace, TraceState.Cancelled, "Page disposed"); diagnostics.Add($"script {idx}: the page's script context was disposed (page replaced)"); return false; }
            finally { engine.PopCurrentScript(); }
        }

        // Module scripts (native — the custom JavaScriptCore
        // build's module shim): the graph is discovered ahead of
        // evaluation by scanning each fetched module's static
        // specifiers, every module is fetched once through the
        // checked transport (CORS mode) and registered with the
        // engine, and each entry is then kicked as a native dynamic
        // import. The engine's loader resolves and links the graph
        // itself — cycles, live bindings, top-level await and
        // import.meta are the engine's real semantics. A module the
        // discovery did not reach (a runtime dynamic import outside
        // the graph) is fetched on demand through the same checked
        // transport (the engine's ModuleSourceProvider, Report 6
        // WS1) and rejects only when that fetch fails.
        //
        // Module identity is the FINAL response URL (the HTML rule:
        // a module script's base URL is its response URL): sources
        // are registered under FetchedPage.FinalUri, dependencies
        // resolve against it, and every requested URL that a
        // redirect moved is recorded in moduleAliases, which the
        // engine's resolve step canonicalizes through — so two
        // requested URLs landing on one final URL are one module,
        // and import.meta.url reports the final URL.
        readonly Dictionary<string, string> moduleSources = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> moduleFailures = new(StringComparer.Ordinal);
        readonly HashSet<string> moduleDiscovered = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> moduleAliases = new(StringComparer.Ordinal);

        async Task<bool> DiscoverModuleAsync(string key, Uri baseUri, string? inlineSource, Uri? fetchUri, PageScriptCorsMode corsMode)
        {
            // Returns false only when the page was replaced mid-walk.
            // `key` is the REQUESTED URL; a fetched module registers
            // under its final URL (finalKey below).
            if (moduleFailures.ContainsKey(key)) return true;
            if (!moduleDiscovered.Add(key)) return true; // a cycle back-edge: the ancestor's walk owns it
            string source;
            var finalKey = key;
            var moduleBase = baseUri;
            if (inlineSource is not null) source = inlineSource;
            else
            {
                FetchedPage fetched;
                try { fetched = await view.FetchModuleAsync(context, fetchUri!, corsMode, cancellationToken); }
                catch (Exception ex) { moduleFailures[key] = $"fetch failed: {ex.Message}"; return true; }
                if (Superseded()) return false;
                if (fetched.ContentType is { } contentType && !IsJavaScriptMime(contentType))
                {
                    moduleFailures[key] = $"the response MIME type '{contentType}' is not a JavaScript MIME type; the module was not executed";
                    return true;
                }
                source = Decode(fetched);
                finalKey = fetched.FinalUri.AbsoluteUri;
                moduleBase = fetched.FinalUri;
                if (!string.Equals(finalKey, key, StringComparison.Ordinal)) moduleAliases[key] = finalKey;
                if (moduleSources.ContainsKey(finalKey)) return true; // another request already brought this module in
            }
            moduleSources[finalKey] = source;
            foreach (var specifier in Nct.Browser.Core.JavaScript.ModuleGraphScanner.Specifiers(source))
            {
                // Without an import map (not supported), a bare
                // specifier cannot resolve — it must fail, not
                // silently resolve as a relative path.
                if (!Uri.TryCreate(specifier, UriKind.Absolute, out _) && !specifier.StartsWith('/') && !specifier.StartsWith("./", StringComparison.Ordinal) && !specifier.StartsWith("../", StringComparison.Ordinal))
                {
                    moduleFailures[key] = $"the bare specifier '{specifier}' needs an import map, which is not supported; the module was not executed";
                    moduleSources.Remove(finalKey);
                    return true;
                }
                Uri depUri;
                try { depUri = new Uri(moduleBase, specifier); }
                catch (Exception ex) { moduleFailures[key] = $"the specifier '{specifier}' does not resolve: {ex.Message}"; moduleSources.Remove(finalKey); return true; }
                if (!await DiscoverModuleAsync(depUri.AbsoluteUri, depUri, null, depUri, corsMode)) return false;
                if (moduleFailures.TryGetValue(depUri.AbsoluteUri, out var depFailure))
                {
                    moduleFailures[key] = $"dependency {depUri.AbsoluteUri} failed ({depFailure}); the module was not executed";
                    moduleSources.Remove(finalKey);
                    return true;
                }
            }
            return true;
        }

        // A module element's preparation, computed when the walk
        // reaches the element: its registry key, its base, its
        // inline source or fetch target, and its CORS mode (surface
        // 4: the element's crossorigin attribute, snapshotted as the
        // classic path snapshots it). Null when the element
        // cannot be prepared -- the diagnostic is recorded here,
        // exactly where the fused path recorded it, and the
        // element never joins the deferred queue.
        (string Key, Uri BaseUri, string? InlineSource, Uri? FetchUri, PageScriptCorsMode CorsMode)? PrepareModuleElement(BrowserDocument.Node script, int idx)
        {
            if (script.GetAttribute("src") is { Length: > 0 } src)
            {
                if (context.Uri is null) { diagnostics.Add($"script {idx}: module src not fetched (no base URI): {src}"); return null; }
                var fetchUri = new Uri(context.Uri, src);
                return (fetchUri.AbsoluteUri, fetchUri, null, fetchUri, Nct.Browser.Core.JavaScript.SubresourceCorsMode.FromCrossoriginAttribute(script.GetAttribute("crossorigin")));
            }
            if (context.Uri is null) { diagnostics.Add($"script {idx}: inline module has no base URI"); return null; }
            return (context.Uri.AbsoluteUri + "#module-" + idx, context.Uri, TextOf(script), null, PageScriptCorsMode.None);
        }

        // A queued module's evaluation, in the deferred phase:
        // await the element's chained discovery (false only when
        // the page was replaced mid-discovery -- the pass stops,
        // as the fused path stopped), then the fused path's own
        // remainder, unchanged.
        async Task<bool> EvaluateModuleElementAsync(BrowserDocument.Node script, int idx, (string Key, Uri BaseUri, string? InlineSource, Uri? FetchUri, PageScriptCorsMode CorsMode) prep, Task<bool> discovery, TaskCompletionSource<bool> registered)
        {
            var key = prep.Key;
            if (!await discovery) return false;
            if (Superseded()) return false;
            if (moduleFailures.TryGetValue(key, out var failure))
            {
                diagnostics.Add($"module {key}: {failure}");
                registered.TrySetResult(true);
                return true;
            }
            engine.SetModuleSources(moduleSources);
            engine.SetModuleAliases(moduleAliases);
            // The shared dictionaries are with the engine; the
            // next module's discovery may start now (it can still
            // overlap this evaluation's settle loop, which touches
            // only engine state and locals).
            registered.TrySetResult(true);
            var moduleTrace = context.Trace.Start($"Module {key}", context.TraceRoot);
            string? error;
            using var moduleTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            moduleTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            BrowserDebugLog.Log("script", $"module {idx} evaluation started: {key}");
            try
            {
                error = await WithScriptBankingAsync(async () =>
                {
                    var evaluation = engine.EvaluateModuleEntryAsync(key, context.Uri!.AbsoluteUri, moduleTimeout.Token);
                    // Turn the page's task queue while the module settles:
                    // a top-level await on a timer, a fetch completion or
                    // a posted task can only resolve if the queue is
                    // pumped, and during the script stage nothing else
                    // pumps it (the shell's pump timer does not run the
                    // stage). Without this, such a module could never
                    // settle and the 15-second limit was the only exit —
                    // the fwcdn module on Tom's Hardware hit exactly that.
                    while (!evaluation.IsCompleted && !moduleTimeout.Token.IsCancellationRequested)
                    {
                        try { context.JsEngine?.RunTasks(32); } catch (ObjectDisposedException) { break; }
                        await Task.WhenAny(evaluation, Task.Delay(5, moduleTimeout.Token)).ConfigureAwait(false);
                    }
                    return await evaluation;
                });
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                var message = $"module {key}: evaluation did not settle within 15 seconds; remaining scripts stopped";
                diagnostics.Add(message);
                if (ReferenceEquals(view.current, context)) view.ScriptDiagnostics = diagnostics.ToArray();
                BrowserDebugLog.Log("script", message);
                context.Trace.End(moduleTrace, TraceState.Failed, message);
                return false;
            }
            catch (OperationCanceledException) { context.Trace.End(moduleTrace, TraceState.Cancelled, "navigation stopped"); return false; }
            catch (ObjectDisposedException) { context.Trace.End(moduleTrace, TraceState.Cancelled, "Page disposed"); return false; }
            // DS1: an evaluated module element is started on the
            // state record too (success or evaluation error --
            // the element ran; cancellation and disposal return
            // above without marking).
            engine.MarkScriptExecuted(script);
            if (error is not null)
            {
                context.Trace.End(moduleTrace, TraceState.Failed, error);
                diagnostics.Add($"module {key}: {error}");
                BrowserDebugLog.Log("script", $"module {key} failed: {error}");
                return true;
            }
            context.Trace.End(moduleTrace);
            return true;
        }

        // async scripts: fetches start when the element is reached and
        // the script executes as soon as its fetch completes — before
        // the next in-order script whenever it is already available,
        // while an in-order fetch is outstanding (the parser-blocking
        // window, in this architecture), and in completion order at
        // the end of the pass.
        readonly List<Task<(int Index, string Src, string? Source, string? Error, BrowserDocument.Node Node)>> pendingAsync = [];
        // A parser-inserted classic fetch (surface 4): the element's
        // crossorigin state, snapshotted when its fetch starts (the
        // DS4 rule). No CORS mode is the ordinary checked fetch --
        // no-cors semantics: load and execute whatever arrives. A
        // CORS mode rides the shared CORS-mode subresource path, so
        // a cross-origin response without a grant fails here and the
        // script never executes.
        Task<FetchedPage> FetchClassicSourceAsync(BrowserDocument.Node node, Uri target, CancellationToken ct)
        {
            var corsMode = Nct.Browser.Core.JavaScript.SubresourceCorsMode.FromCrossoriginAttribute(node.GetAttribute("crossorigin"));
            return corsMode == PageScriptCorsMode.None
                ? view.FetchCheckedForContextAsync(context, target, ct)
                : view.FetchCorsModeSubresourceAsync(context, context.Uri, target,
                    corsMode == PageScriptCorsMode.UseCredentials ? ScriptCredentials.Include : ScriptCredentials.SameOrigin,
                    credentialedGrant: corsMode == PageScriptCorsMode.UseCredentials,
                    resourceNoun: "script", useNoun: "source", ct);
        }
        async Task<(int, string, string?, string?, BrowserDocument.Node)> FetchAsyncScript(BrowserDocument.Node script, int idx, string src)
        {
            try { var target = new Uri(context.Uri!, src); return (idx, src, Decode(await FetchClassicSourceAsync(script, target, cancellationToken)), null, script); }
            catch (Exception ex) { return (idx, src, null, ex.Message, script); }
        }
        async Task<bool> DrainAsync(bool waitForAll)
        {
            while (pendingAsync.Count > 0)
            {
                var completed = pendingAsync.Where(t => t.IsCompleted).ToArray();
                if (completed.Length == 0)
                {
                    if (!waitForAll) return true;
                    completed = [await Task.WhenAny(pendingAsync)];
                }
                foreach (var t in completed) pendingAsync.Remove(t);
                foreach (var t in completed)
                {
                    var (idx, src, source, error, node) = await t;
                    if (Superseded()) { diagnostics.Add("page was replaced while scripts ran; remaining scripts and results discarded"); return false; }
                    if (error is not null) { diagnostics.Add($"script {idx}: fetch failed ({src}): {error}"); continue; }
                    if (!ExecuteSource(node, idx, source!, src, context.Uri is null ? null : new Uri(context.Uri, src).AbsoluteUri)) return false;
                }
            }
            return true;
        }

        // The in-order path: fetch (when external), then execute.
        // While the fetch is outstanding, completed async scripts run
        // first — a slow classic script does not hold back an async
        // script that has already arrived.
        async Task<bool> FetchAndExecuteInOrder(BrowserDocument.Node script, int idx)
        {
            string source;
            string? sourceUrl = context.Uri?.AbsoluteUri;
            if (script.GetAttribute("src") is { Length: > 0 } src)
            {
                if (context.Uri is null) { diagnostics.Add($"script {idx}: src not fetched (no base URI): {src}"); return true; }
                var scriptTrace = context.Trace.Start($"Script {idx}", context.TraceRoot);
                var fetchTrace = context.Trace.Start($"Fetch: {src}", scriptTrace);
                try
                {
                    var target = new Uri(context.Uri, src);
                    sourceUrl = target.AbsoluteUri;
                    var fetchTask = FetchClassicSourceAsync(script, target, cancellationToken);
                    while (!fetchTask.IsCompleted && pendingAsync.Count > 0)
                    {
                        var winner = await Task.WhenAny(fetchTask, Task.WhenAny(pendingAsync));
                        if (winner == fetchTask) break;
                        if (!await DrainAsync(waitForAll: false)) { context.Trace.End(fetchTrace, TraceState.Cancelled, "page replaced"); context.Trace.End(scriptTrace, TraceState.Cancelled, "page replaced"); return false; }
                    }
                    source = Decode(await fetchTask);
                    context.Trace.End(fetchTrace); context.Trace.End(scriptTrace);
                }
                catch (Exception ex) { diagnostics.Add($"script {idx}: fetch failed ({src}): {ex.Message}"); context.Trace.End(fetchTrace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); context.Trace.End(scriptTrace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); return true; }
                if (Superseded())
                {
                    diagnostics.Add("page was replaced while scripts ran; remaining scripts and results discarded");
                    return false;
                }
            }
            else source = TextOf(script);
            return ExecuteSource(script, idx, source, script.GetAttribute("src") ?? "inline", sourceUrl);
        }

        // The deferred queue (Checks section 250): module scripts
        // and classic defer scripts, in document order, evaluated
        // after the in-order walk -- HTML's list of scripts that
        // execute when the document has finished parsing. Each
        // entry is a closure over its element and its document
        // index (and, for a module, its preparation and its
        // discovery task).
        readonly List<Func<Task<bool>>> deferred = [];
        // Module discoveries chain in document order: a module's
        // graph fetch begins when its element is reached, but
        // behind the previous module's discovery, so the shared
        // registry dictionaries are written by one discovery at a
        // time and first-registration order stays document order.
        Task<bool> discoveryChain = Task.FromResult(true);
        // The registration barrier: the next discovery waits not
        // only for the previous discovery but for the previous
        // module's evaluation to hand the shared dictionaries to
        // the engine (the two Set calls in
        // EvaluateModuleElementAsync). A discovery's completion
        // releases its evaluation and the next discovery together,
        // so without the barrier the next discovery could add to
        // moduleSources while the engine enumerates it for the
        // previous module's registration -- the fused path could
        // not race, being sequential; the deferred path must
        // re-impose the order. (Checks section 194A caught exactly
        // this: an enumeration-modified exception at the first
        // discovery boundary.)
        Task registrationBarrier = Task.FromResult(true);
        async Task<bool> DiscoverAfter(Task<bool> previous, Task registration, (string Key, Uri BaseUri, string? InlineSource, Uri? FetchUri, PageScriptCorsMode CorsMode) prep)
        {
            if (!await previous) return false;
            await registration;
            return await DiscoverModuleAsync(prep.Key, prep.BaseUri, prep.InlineSource, prep.FetchUri, prep.CorsMode);
        }

        public async Task<bool> ExecuteBoundaryAsync(BrowserDocument.Node script, int idx, int total)
        {
            if (!IsExecutableScriptType(script, out var isModule))
            {
                if (isModule)
                {
                    // Modules are deferred in HTML (Checks section
                    // 250): the element joins the deferred queue
                    // and is evaluated in the deferred phase, in
                    // document order among the queue's entries.
                    // Its graph discovery starts now -- the fetch
                    // is not deferred, only the evaluation is --
                    // chained behind the previous module's.
                    if (!await DrainAsync(waitForAll: false)) return false;
                    if (PrepareModuleElement(script, idx) is { } modulePrep)
                    {
                        var moduleRegistered = new TaskCompletionSource<bool>();
                        var moduleDiscovery = DiscoverAfter(discoveryChain, registrationBarrier, modulePrep);
                        discoveryChain = moduleDiscovery;
                        registrationBarrier = moduleRegistered.Task;
                        var moduleIndex = idx;
                        deferred.Add(async () =>
                        {
                            view.ReportProgress(context, "Running scripts", $"script {moduleIndex} of {total}");
                            try
                            {
                                return await EvaluateModuleElementAsync(script, moduleIndex, modulePrep, moduleDiscovery, moduleRegistered);
                            }
                            finally
                            {
                                // The abort exits (a failed
                                // discovery, a replaced page, an
                                // evaluation that never settled)
                                // release the next discovery too:
                                // the pass is ending anyway, and a
                                // barrier left unreleased would
                                // strand it.
                                moduleRegistered.TrySetResult(true);
                            }
                        });
                    }
                    return true;
                }
                // Non-JavaScript script elements (templates, JSON,
                // import maps) are data, never code — browsers do not
                // execute them, and feeding one to the JS parser
                // produces phantom syntax errors (Slashdot's two
                // handlebars templates read as private-name errors).
                var skipTrace = context.Trace.Start($"Script {idx}", context.TraceRoot);
                context.Trace.End(skipTrace, TraceState.Skipped, $"script type '{script.GetAttribute("type")}' is not JavaScript");
                return true;
            }
            if (script.GetAttribute("src") is { Length: > 0 } asyncSrc && script.GetAttribute("async") is not null)
            {
                if (context.Uri is null) { diagnostics.Add($"script {idx}: src not fetched (no base URI): {asyncSrc}"); return true; }
                pendingAsync.Add(FetchAsyncScript(script, idx, asyncSrc));
                return true;
            }
            if (script.GetAttribute("src") is { Length: > 0 } && script.GetAttribute("defer") is not null)
            {
                // A classic defer script joins the deferred queue
                // with the modules (Checks section 250): HTML's
                // list of scripts that execute when the document
                // has finished parsing is one list, ordered by
                // document position across both kinds. (Defer is
                // defined for external scripts only -- an inline
                // defer script has no defer effect and falls
                // through to the in-order path.)
                if (!await DrainAsync(waitForAll: false)) return false;
                var deferIndex = idx;
                deferred.Add(async () =>
                {
                    view.ReportProgress(context, "Running scripts", $"script {deferIndex} of {total}");
                    return await FetchAndExecuteInOrder(script, deferIndex);
                });
                return true;
            }
            if (!await DrainAsync(waitForAll: false)) return false;
            if (!await FetchAndExecuteInOrder(script, idx)) return false;
            return true;
        }

        // The synchronous nested path for document.write drains
        // (contract section 4): runs inside a boundary's Evaluate
        // on the import thread, so nothing may await — the writer
        // is suspended until this returns. Async-script arrival
        // still precedes the blocking script that waited for it:
        // completed async fetches drain before and after the
        // blocking wait, the same net order as the async path.
        // Deferred and module entries queue exactly as in the
        // async path (only the pre-drain is synchronous); a module
        // discovery chains behind its predecessors without
        // blocking on the post-EOF registration barrier, which a
        // nested wait could never observe mid-import.
        bool DrainNestedCompleted()
        {
            while (pendingAsync.Count > 0)
            {
                var completed = pendingAsync.Where(t => t.IsCompleted).ToArray();
                if (completed.Length == 0) return true;
                foreach (var t in completed) pendingAsync.Remove(t);
                foreach (var t in completed)
                {
                    var (idx, src, source, error, node) = t.GetAwaiter().GetResult();
                    if (Superseded()) { diagnostics.Add("page was replaced while scripts ran; remaining scripts and results discarded"); return false; }
                    if (error is not null) { diagnostics.Add($"script {idx}: fetch failed ({src}): {error}"); continue; }
                    if (!ExecuteSource(node, idx, source!, src, context.Uri is null ? null : new Uri(context.Uri, src).AbsoluteUri)) return false;
                }
            }
            return true;
        }

        // The nested in-order path: fetch (when external), then
        // execute. The blocking fetch waits synchronously on the
        // import thread — the transport never needs this thread,
        // and the Checks stubs complete inline — so the writer's
        // continuation still observes the executed script.
        bool FetchAndExecuteNestedInOrder(BrowserDocument.Node script, int idx)
        {
            string source;
            string? sourceUrl = context.Uri?.AbsoluteUri;
            if (script.GetAttribute("src") is { Length: > 0 } src)
            {
                if (context.Uri is null) { diagnostics.Add($"script {idx}: src not fetched (no base URI): {src}"); return true; }
                var scriptTrace = context.Trace.Start($"Script {idx}", context.TraceRoot);
                var fetchTrace = context.Trace.Start($"Fetch: {src}", scriptTrace);
                try
                {
                    var target = new Uri(context.Uri, src);
                    sourceUrl = target.AbsoluteUri;
                    var fetchTask = FetchClassicSourceAsync(script, target, cancellationToken);
                    if (!DrainNestedCompleted()) { context.Trace.End(fetchTrace, TraceState.Cancelled, "page replaced"); context.Trace.End(scriptTrace, TraceState.Cancelled, "page replaced"); return false; }
                    source = Decode(fetchTask.GetAwaiter().GetResult());
                    if (!DrainNestedCompleted()) { context.Trace.End(fetchTrace, TraceState.Cancelled, "page replaced"); context.Trace.End(scriptTrace, TraceState.Cancelled, "page replaced"); return false; }
                    context.Trace.End(fetchTrace); context.Trace.End(scriptTrace);
                }
                catch (Exception ex) { diagnostics.Add($"script {idx}: fetch failed ({src}): {ex.Message}"); context.Trace.End(fetchTrace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); context.Trace.End(scriptTrace, ex is OperationCanceledException ? TraceState.Cancelled : TraceState.Failed, ex.Message); return true; }
                if (Superseded())
                {
                    diagnostics.Add("page was replaced while scripts ran; remaining scripts and results discarded");
                    return false;
                }
            }
            else source = TextOf(script);
            return ExecuteSource(script, idx, source, script.GetAttribute("src") ?? "inline", sourceUrl);
        }

        public bool ExecuteNestedBoundarySync(BrowserDocument.Node script, int idx, int total)
        {
            // No currency check at entry: the async boundary path
            // has none either (the importing context is not yet
            // current mid-import). Page replacement still unwinds
            // through the completed-async drain, the external fetch
            // path, and disposal surfacing from ExecuteSource —
            // the same tripwires the async walk relies on.
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsExecutableScriptType(script, out var isModule))
            {
                if (isModule)
                {
                    if (!DrainNestedCompleted()) return false;
                    if (PrepareModuleElement(script, idx) is { } modulePrep)
                    {
                        var moduleRegistered = new TaskCompletionSource<bool>();
                        var moduleDiscovery = DiscoverAfter(discoveryChain, registrationBarrier, modulePrep);
                        discoveryChain = moduleDiscovery;
                        registrationBarrier = moduleRegistered.Task;
                        var moduleIndex = idx;
                        deferred.Add(async () =>
                        {
                            view.ReportProgress(context, "Running scripts", $"script {moduleIndex} of {total}");
                            try
                            {
                                return await EvaluateModuleElementAsync(script, moduleIndex, modulePrep, moduleDiscovery, moduleRegistered);
                            }
                            finally
                            {
                                moduleRegistered.TrySetResult(true);
                            }
                        });
                    }
                    return true;
                }
                var skipTrace = context.Trace.Start($"Script {idx}", context.TraceRoot);
                context.Trace.End(skipTrace, TraceState.Skipped, $"script type '{script.GetAttribute("type")}' is not JavaScript");
                return true;
            }
            if (script.GetAttribute("src") is { Length: > 0 } asyncSrc && script.GetAttribute("async") is not null)
            {
                if (context.Uri is null) { diagnostics.Add($"script {idx}: src not fetched (no base URI): {asyncSrc}"); return true; }
                pendingAsync.Add(FetchAsyncScript(script, idx, asyncSrc));
                return true;
            }
            if (script.GetAttribute("src") is { Length: > 0 } && script.GetAttribute("defer") is not null)
            {
                if (!DrainNestedCompleted()) return false;
                var deferIndex = idx;
                deferred.Add(async () =>
                {
                    view.ReportProgress(context, "Running scripts", $"script {deferIndex} of {total}");
                    return await FetchAndExecuteInOrder(script, deferIndex);
                });
                return true;
            }
            if (!DrainNestedCompleted()) return false;
            return FetchAndExecuteNestedInOrder(script, idx);
        }

        public async Task<IReadOnlyList<string>> FinishAsync()
        {
        // The import is over and the page is published by the time
        // the deferred phase runs (both callers — the post-publish
        // legacy walk and the streaming finish — run it after
        // Publish): the mid-import currency exemption ends here, so
        // late discovery continuations can no longer mistake the
        // pre-publication window for a page replacement. Flipping at
        // EOF instead stranded modules whose fetch won the race with
        // publication (archive.org's main bundle routinely did).
        midImport = false;
        if (!ReferenceEquals(view.current, context))
        {
            diagnostics.Add("page was replaced while scripts ran; results discarded");
            return diagnostics;
        }
        // The deferred phase (Checks section 250): the in-order
        // walk is complete, so the document's readiness moves to
        // interactive -- the state Chrome's deferred scripts
        // observe -- and the queue evaluates in document order,
        // ahead of the DOMContentLoaded firing below. An entry
        // that returns false stops the pass, as an in-order
        // failure stopped it in the walk. The async drain moves
        // behind the queue: an async script still outstanding at
        // the walk's end executes after the deferred entries
        // (section 54's pin), in completion order as before.
        engine.SetDocumentReadyState("interactive");
        foreach (var deferredEntry in deferred)
        {
            if (!await deferredEntry()) return diagnostics;
        }
        if (!await DrainAsync(waitForAll: true)) return diagnostics;
        if (!ReferenceEquals(view.current, context))
        {
            diagnostics.Add("page was replaced while scripts ran; results discarded");
            return diagnostics;
        }
        // Scripts may have inserted <style> or <img> elements (example.com's
        // script inserts its logo/paragraph styling exactly this way), so
        // both collections run again over the mutated document, into the
        // same context; the document version has moved, so the next
        // relayout recomputes the cascade. Styles are awaited (they gate
        // the cascade); images are queued as another background pass —
        // in this subset the lifecycle events below do not wait for
        // images to arrive.
        await view.CollectAuthorStylesAsync(context, context.Uri, cancellationToken, includeFonts: false);
        view.StartFontCollection(context);
        view.StartImageCollection(context, context.Uri, postScript: true, trigger: "post-script");
        CollectSvgRoots(context);
        // Lifecycle events, in the order pages expect them: the document's
        // DOMContentLoaded, which reaches window listeners as its
        // final bubble step through the propagation path (G3: the
        // separate window dispatch is retired -- the path delivers
        // it, capture-first for capture listeners, bubble-last
        // otherwise), then the window's load. Handlers mutate the
        // document through the bindings, so the version moves and
        // the next paint relayouts as usual.
        try
        {
            engine.DispatchEvent(context.Document!.DocumentNode, "DOMContentLoaded");
            // DS4: the load-delay consultation, at this single
            // firing point only. A dynamic script inserted before
            // this moment -- during initial execution, or by a
            // DOMContentLoaded handler just now -- holds an
            // obligation with the coordinator until its terminal
            // disposition, and the window load event waits for
            // those obligations as it waited for the pass's own
            // scripts. An insertion after this point cannot
            // contribute: the lifecycle events never re-fire.
            // The five boundaries stay distinct -- this wait is
            // the pending-script obligation only; it is not the
            // document's readiness (the readyState transitions
            // bracket it), not any application bootstrap gate,
            // and not a settle or layout condition. (The
            // dynamic-stylesheet tranche extends the wait to
            // stylesheet obligations at the same firing point:
            // Chrome delays load for a sheet inserted before it
            // fires, so the obligation kind widened, not the
            // firing point.)
            await view.WaitForDynamicScriptObligationsAsync(context, engine, cancellationToken);
            if (!ReferenceEquals(view.current, context) || context.IsDisposed)
            {
                diagnostics.Add("the page was replaced while dynamic scripts were pending; its load event is discarded with it");
                return diagnostics;
            }
            engine.SetDocumentReadyState("complete");
            engine.DispatchWindowEvent("load");
        }

        catch (ObjectDisposedException) { diagnostics.Add("the page's script context was disposed during lifecycle events (page replaced)"); return diagnostics; }
        if (ReferenceEquals(view.current, context) && context.Document!.Version != context.ImageDiscoveryVersion)
            view.StartImageCollection(context, context.Uri, postScript: true, trigger: "lifecycle");
        if (ReferenceEquals(view.current, context)) view.CompleteHistoryRestore(context);
        view.ScriptDiagnostics = diagnostics;
        return diagnostics;
        }
    }

    /// <summary>DS4's load-delay wait: holds the navigation pass
    /// at its lifecycle firing point while the coordinator's
    /// dynamic-script obligations are outstanding. The dynamic-
    /// stylesheet path's obligations consult the same wait (a
    /// stylesheet inserted before load delays it in Chrome,
    /// measured at DOMContentLoaded and at a post-DCL timer --
    /// the sheet's landing, not the image's, set the load time);
    /// the boundaries stay distinct in kind -- each counter is
    /// its own resource's obligation, held from its fetch's
    /// start to its terminal disposition. The wait
    /// pumps the page's task queue on this thread -- the pass
    /// runs under navigation control (the settled owner does not
    /// exist yet; the module settle loop in this same pass is
    /// the precedent), so fetch completions and their terminal
    /// deliveries process while the pass waits, and the queue's
    /// other due work (timers above all) turns over as it does
    /// in a browser whose load event is delayed. The wait ends
    /// when the obligations drain, or when the navigation is
    /// superseded or cancelled (the caller then discards the
    /// firing with the page); a completion the context's
    /// disposal dropped belongs to a bindings instance that
    /// died with its context, so it can never hold a
    /// replacement page's lifecycle.</summary>
    private async Task WaitForDynamicScriptObligationsAsync(PageContext context, JavaScriptCoreEngine engine, CancellationToken cancellationToken)
    {
        var waited = false;
        while (engine.PendingDynamicScriptObligations > 0 || context.PendingDynamicStylesheets > 0)
        {
            if (cancellationToken.IsCancellationRequested || context.IsDisposed || !ReferenceEquals(current, context)) return;
            if (engine.RunTasks(64) == 0)
                await Task.Delay(10, cancellationToken);
            waited = true;
        }
        if (waited) BrowserDebugLog.Log("script", $"the load event waited for dynamic obligations (gen={context.Generation})");
    }

    /// <summary>P3 settle evidence (pipeline visibility goal): whether
    /// this view's pump currently runs in owner mode (signals, never
    /// executes) as opposed to direct execution. The settle loop reports
    /// it in the pump-mode bit so a vacuous pumped==0 conjunct reads as
    /// owner-mode rather than an idle queue.</summary>
    public bool IsOwnerPumpActive => OwnerPumpEnabled && current?.ExecutionOwner is not null;

    /// <summary>Pumps the current page's script task queue (due timers and
    /// posted tasks, a microtask checkpoint after each) — the shell calls
    /// this on its own timer. Returns how many tasks ran.</summary>
    public int PumpScriptTasks(int maxTasks = 64)
    {
        var context = current;
        if (context is null) return 0;
        // Owner mode (Report 5, WS1): the pump posts/signals, never
        // executes. The owner thread runs the queue; this call only
        // wakes it and does the view-level image-discovery tail.
        if (OwnerPumpEnabled && context.ExecutionOwner is { } owner)
        {
            PulseFrameIfRequested(context);
            DrainWorkerCompletions();
            owner.Signal();
            if (ReferenceEquals(current, context) && !context.IsDisposed && context.Document is { } ownerDoc && ownerDoc.Version != context.ImageDiscoveryVersion)
            {
                // The owner can mutate the document as soon as it is
                // signalled. Skip this tail when its gate is busy and
                // let the next pump retry the discovery snapshot.
                var sync = context.JsEngine?.SyncRoot;
                if (sync is null) StartImageCollection(context, context.Uri, postScript: true, trigger: "pump-owner");
                else if (Monitor.TryEnter(sync, 0))
                {
                    try { StartImageCollection(context, context.Uri, postScript: true, trigger: "pump-owner"); }
                    finally { Monitor.Exit(sync); }
                }
            }
            return 0;
        }
        var pumpWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        PulseFrameIfRequested(context);
        DrainWorkerCompletions();
        var count = context.JsEngine?.RunTasks(maxTasks) ?? 0;
        if (pumpWatch is not null) WheelTrace.Log($"pump ran {count} task(s) in {pumpWatch.ElapsedMilliseconds}ms");
        if (ReferenceEquals(current, context) && !context.IsDisposed && context.Document is { } document && document.Version != context.ImageDiscoveryVersion)
            StartImageCollection(context, context.Uri, postScript: true, trigger: "pump");
        return count;
    }

    /// <summary>Snapshot-prototype pump: like PumpScriptTasks but
    /// never blocks the caller on the engine gate — while page script
    /// is mid-evaluation the cycle is skipped and the next timer tick
    /// retries. Used by the shell's UI-thread timer when snapshot
    /// painting is enabled, so a long evaluation can no longer park
    /// the UI thread inside the pump (Report 2, mechanism M1b).</summary>
    public int PumpScriptTasksNonBlocking(int maxTasks = 64)
    {
        var context = current;
        if (context is null) return 0;
        if (OwnerPumpEnabled && context.ExecutionOwner is { } ownerSignal)
        {
            PulseFrameIfRequested(context);
            DrainWorkerCompletions();
            ownerSignal.Signal();
            return 0;
        }
        if (context.JsEngine is not { } engine) return 0;
        PulseFrameIfRequested(context);
        DrainWorkerCompletions();
        if (!engine.TryRunTasks(maxTasks, out var count))
        {
            WheelTrace.Log("pump skipped: gate busy");
            return 0;
        }
        if (ReferenceEquals(current, context) && !context.IsDisposed && context.Document is { } document && document.Version != context.ImageDiscoveryVersion)
            StartImageCollection(context, context.Uri, postScript: true, trigger: "pump-nb");
        return count;
    }

    /// <summary>Measures text with the view's measurer — the same numbers
    /// layout used. Exposed for the debug/comparison tooling.</summary>
    public TextMeasure MeasureText(string text, double fontSize, FontFace face) => measurer.Measure(text, fontSize, face);

    /// <summary>Errors thrown by the current page's tasks and timer callbacks.</summary>
    public IReadOnlyList<string> ScriptTaskErrors => current?.JsEngine?.TaskErrors ?? [];

    /// <summary>Errors thrown by event listeners during dispatch
    /// (swallowed per DOM spec; surfaced here for diagnostics).</summary>
    public IReadOnlyList<string> ListenerErrors => current?.JsEngine?.DispatchErrors ?? [];

    private JavaScriptCoreEngine EnsureEngine(PageContext context, BrowserDocument document)
    {
        if (context.JsEngine is null)
        {
            context.JsEngine = new JavaScriptCoreEngine();
            // Settled dynamic-import driver (Report 6, WS1): module
            // fetches the navigation-time graph cannot answer are
            // served on demand through the same checked transport,
            // on the evaluating thread (the document owner, in
            // owner mode; the settled pump otherwise).
            context.JsEngine.ModuleSourceProvider = key => FetchModuleSourceOnDemand(context, key);
            BrowserDebugLog.Log("script", $"JavaScriptCore engine created for page context gen={context.Generation}");
        }
        // Owner prototype (Report 5, WS1): the owner starts with the
        // engine, in its pre-transfer phase — navigation-time
        // processing still executes; the claim happens at
        // SettleOwnership, after the script stage completes.
        // (Report 8, WS2: the state machine replaces the old
        // ReferenceEquals(current, context) + null-check guard. The
        // context claims the single creation slot atomically, so
        // navigation-time creation, late creation after the settle,
        // recreation after disposal, and a navigation racing the
        // creation all funnel through here with no duplicate owner
        // and no synchronous wait: creation is a thread start, the
        // claim itself happens on the owner thread.)
        if (OwnerPumpEnabled && !context.IsDisposed && context.TryBeginOwnerCreation())
        {
            try
            {
                var newOwner = new JsExecutionOwner(context.JsEngine, () => context.IsDisposed, context.OnOwnerClaimed);
                // The owner thread is the only executor after the
                // transfer, and a saturated owner starves the
                // shell pump's gate-guarded discovery tail exactly
                // while the document mutates fastest (tile grids
                // stamping image sources minutes after the
                // post-script pass). Run the same tail on the owner
                // thread, where no gate is needed: the version
                // check keeps idle iterations to a long compare.
                newOwner.BatchCompletedHook = () =>
                {
                    if (!ReferenceEquals(current, context) || context.IsDisposed || context.Document is not { } ownerDoc) return;
                    if (ownerDoc.Version != context.ImageDiscoveryVersion)
                        StartImageCollection(context, context.Uri, postScript: true, trigger: "owner");
                };
                context.ExecutionOwner = newOwner;
                newOwner.Start();
                // Transfer replay: if this context's pipeline already
                // settled before the owner existed, the recorded
                // settle replays now and the owner will claim.
                if (context.OnOwnerCreated())
                {
                    newOwner.TransferToSettled();
                    BrowserDebugLog.Log("owner", $"ownership transfer replayed to late-created owner (gen={context.Generation})");
                }
            }
            catch { context.AbandonOwnerCreation(); context.ExecutionOwner = null; throw; }
        }
        context.JsEngine.BindDocument(document, new ControlBridge(this, context), new LayoutBridge(this, context), new PageNetworkBridge(this, context), new PageNavigationBridge(this, context), (fetcher as PageFetcher)?.Cookies, (fetcher as PageFetcher)?.Storage, sessionStorageStore, context.CanvasStore, context, new AnimationBridge(this, context), new PageFontBridge(context), workers: new WorkerHostBridge(this, context), browsingContexts: context.BrowsingContexts, serviceWorkers: serviceWorkerBridge, cacheStore: serviceWorkerRegistry.CacheStore, cacheOrigin: PageOrigin.Serialize(context.Uri), cacheNetwork: WorkerNetworkBridge(context), idb: (fetcher as PageFetcher)?.IdbDatabases, gl: context.GlBridge, parserInsertion: new ParserInsertionBridge(this, context), images: new ImageBridge(this, context));
        return context.JsEngine;
    }

    // ---- Dedicated workers (workers pilot) ----------------------------------
    //
    // Dedicated workers are owned by their page context: the host fetches the
    // script through the checked transport, evaluates it in a WorkerScope
    // (a separate script realm with its own thread and task queue), and
    // terminates the realm when the page is replaced, abandoned or disposed.
    // Worker-to-page messages are re-posted onto the page engine's queue;
    // nothing from a dead page ever runs.

    /// <summary>A worker script load the host refused, in page-visible terms
    /// (the DOMException name the bindings raise).</summary>
    internal sealed class WorkerScriptException(string errorName, string message) : Exception(message)
    {
        public string ErrorName { get; } = errorName;
    }

    /// <summary>Fetches a worker script through the checked transport with
    /// the context's policy, enforcing a JavaScript MIME type and decoding
    /// the bytes. Throws WorkerScriptException (surfaced as an error event)
    /// on failure — the script never executes.</summary>
    /// <summary>Whether a worker script URL may load: http(s) needs the
    /// page's origin (as before); blob: resolves against the page's own
    /// store (membership is same-origin by construction, otherwise the
    /// inner URL must establish the page's origin); data: carries its
    /// source in the URL. Mirrors the constructor's gate in DomBindings.
    /// Anything else fails closed.</summary>
    private static bool WorkerUrlAllowed(PageContext context, Uri target)
    {
        if (target.Scheme is ("http" or "https"))
            return PageOrigin.SameOrigin(context.Uri, target);
        if (target.Scheme == "blob")
        {
            if (((IBlobUrlRegistry)context).TryGet(target.OriginalString, out _, out _))
                return true;
            const string prefix = "blob:";
            var original = target.OriginalString;
            return original.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(original[prefix.Length..], UriKind.Absolute, out var inner)
                && PageOrigin.SameOrigin(context.Uri, inner);
        }
        return target.Scheme == "data";
    }

    /// <summary>Decodes a data: URL's bytes per RFC 2397 (percent-decoding
    /// plus the ;base64 branch, strict alphabet). The mediatype is
    /// intentionally NOT gated: Chrome runs data: workers of any mediatype
    /// (measured: text/javascript, text/plain and empty all execute).</summary>
    private static bool TryDecodeDataUrl(string url, out byte[] bytes, out string? charset)
    {
        bytes = [];
        charset = null;
        var comma = url.IndexOf(',');
        if (comma < 0) return false;
        var meta = url.Substring("data:".Length, comma - "data:".Length);
        var body = url[(comma + 1)..];
        var parts = meta.Split(';');
        var isBase64 = parts.Length > 1 && parts[^1].Equals("base64", StringComparison.OrdinalIgnoreCase);
        var typeParts = isBase64 ? parts[..^1] : parts;
        foreach (var part in typeParts)
        {
            if (part.StartsWith("charset=", StringComparison.OrdinalIgnoreCase) && part.Length > "charset=".Length)
                charset = part["charset=".Length..];
        }
        string text;
        try { text = Uri.UnescapeDataString(body); }
        catch { return false; }
        if (!isBase64)
        {
            bytes = Encoding.UTF8.GetBytes(text);
            return true;
        }
        try { bytes = Convert.FromBase64String(text); }
        catch (FormatException) { return false; }
        return true;
    }

    internal async Task<string> FetchWorkerScriptAsync(PageContext context, Uri target, CancellationToken cancellationToken)
    {
        // Blob: and data: sources resolve without the checked transport
        // (no MIME gate either: Chrome runs blob:/data: workers of any
        // mediatype — measured plain blob, text/plain and empty data:).
        if (target.Scheme == "blob")
        {
            if (!((IBlobUrlRegistry)context).TryGet(target.OriginalString, out var blobData, out _))
                throw new WorkerScriptException("TypeError", "Worker script fetch failed: the blob URL is not known to this page (unknown or revoked).");
            return TextDecoding.DecodeBytes(blobData, null);
        }
        if (target.Scheme == "data")
        {
            if (!TryDecodeDataUrl(target.OriginalString, out var dataBytes, out var dataCharset))
                throw new WorkerScriptException("TypeError", "Worker script fetch failed: the data: URL is malformed.");
            return TextDecoding.DecodeBytes(dataBytes, dataCharset);
        }
        FetchedPage fetched;
        try
        {
            fetched = await FetchCheckedForContextAsync(context, target, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            throw new WorkerScriptException("TypeError", "Worker script fetch failed: " + ex.Message);
        }
        if (fetched.ContentType is { } contentType && !IsJavaScriptMime(contentType.Split(';')[0].Trim()))
            throw new WorkerScriptException("TypeError", "Worker script MIME type '" + contentType + "' is not a JavaScript MIME type.");
        if (fetched.StatusCode is < 200 or > 299)
            throw new WorkerScriptException("TypeError", "Worker script fetch failed: HTTP " + fetched.StatusCode + ".");
        return TextDecoding.DecodeBytes(fetched.Bytes, fetched.CharacterSet);
    }

    /// <summary>The surface-6 importScripts fetch capability for one page
    /// context: the same checked `FetchWorkerScriptAsync` the initial
    /// load uses, bound so the worker thread can block on it directly
    /// (Option B). The page context token joins the scope's import CTS so
    /// page teardown abandons a parked import exactly like terminate does.
    /// A host refusal crosses the Core boundary as
    /// <see cref="WorkerImportException"/> with the main-load refusal name
    /// preserved (the decided `TypeError`, user ruling 2026-12-09); the
    /// importing URL joins the message because imports have no
    /// error-event filename channel to carry it.</summary>
    internal Func<Uri, CancellationToken, Task<string>> ImportScriptFetcher(PageContext context) => async (Uri target, CancellationToken importToken) =>
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(context.Token, importToken);
        try
        {
            return await FetchWorkerScriptAsync(context, target, linked.Token).ConfigureAwait(false);
        }
        catch (WorkerScriptException ex)
        {
            throw new WorkerImportException(ex.ErrorName, ex.Message + " (importing '" + target.AbsoluteUri + "').");
        }
    };

    private static string SerializePageOrigin(PageContext context) =>
        PageOrigin.Serialize(context.Uri) ?? "null";

    /// <summary>Posts a worker-to-page completion (a message or an error
    /// report) onto the page engine's queue without ever blocking the
    /// caller on the page gate. The caller is a worker thread holding its
    /// worker gate; the page thread may hold the page gate while blocked
    /// on that same worker gate (terminate → Close), so a blocking post
    /// here would ABBA-deadlock (surface-6 terminate-during-import hang).
    /// The fast path posts directly when the page gate is free (today's
    /// timing); otherwise the completion parks in the lock-free outbox for
    /// the page pump to re-post. Never throws; a torn-down page drops.</summary>
    private void PostWorkerCompletion(PageContext context, JavaScriptCoreEngine engine, Action task)
    {
        DrainWorkerCompletions();
        if (engine.TryQueueTask(task)) return;
        if (context.IsDisposed) return;
        workerCompletions.Enqueue((context, engine, task));
        DrainWorkerCompletions();
    }

    /// <summary>Re-posts parked worker completions in order, without ever
    /// blocking on the page gate: stops at the first completion whose gate
    /// is still held (it stays parked for a later pump) and drops
    /// completions whose page is gone. Single drainer (atomic flag); safe
    /// from any thread, including a worker thread holding its worker gate.</summary>
    private void DrainWorkerCompletions()
    {
        if (workerCompletions.IsEmpty) return;
        if (Interlocked.Exchange(ref workerCompletionDrain, 1) != 0) return;
        try
        {
            while (workerCompletions.TryPeek(out var pending))
            {
                if (pending.context.IsDisposed) { workerCompletions.TryDequeue(out _); continue; }
                if (!pending.engine.TryQueueTask(pending.task)) break;
                workerCompletions.TryDequeue(out _);
            }
        }
        finally { Interlocked.Exchange(ref workerCompletionDrain, 0); }
    }

    private void OnWorkerMessage(PageContext context, string id, string? dataJson, string origin)
    {
        if (context.IsDisposed) return;
        var engine = context.JsEngine;
        if (engine is null) return;
        PostWorkerCompletion(context, engine, () =>
        {
            if (context.IsDisposed) return;
            try { engine.DispatchWorkerMessage(id, dataJson, origin); }
            catch { /* a dead page never receives the message */ }
        });
    }

    private void FireWorkerError(PageContext context, string id, string message, string filename)
    {
        if (context.IsDisposed) return;
        var engine = context.JsEngine;
        if (engine is null) return;
        PostWorkerCompletion(context, engine, () =>
        {
            if (context.IsDisposed) return;
            try { engine.DispatchWorkerError(id, message, filename, 0, 0); }
            catch { /* a dead page never receives the error */ }
        });
    }

    private void TerminateWorkersFor(PageContext context)
    {
        foreach (var pair in workers.ToArray())
        {
            if (!ReferenceEquals(pair.Value.Context, context)) continue;
            if (workers.TryRemove(pair.Key, out var record))
            {
                try { record.Scope?.Close(); }
                catch { /* teardown stays best-effort */ }
                try { record.Scope?.Dispose(); }
                catch { /* teardown stays best-effort */ }
            }
        }
    }

    /// <summary>Test seam (Checks): how many dedicated worker realms this
    /// view currently tracks. Proves termination and page-lifetime cleanup
    /// deterministically.</summary>
    internal int ActiveWorkerCount => workers.Count;

    /// <summary>Test seam (Checks): how many service-worker registrations
    /// this view currently tracks. Proves unregister and view teardown
    /// deterministically.</summary>
    internal int ActiveServiceWorkerCount => serviceWorkerRegistry.Count;

    private void TerminateAllWorkers()
    {
        foreach (var pair in workers.ToArray())
        {
            if (workers.TryRemove(pair.Key, out var record))
            {
                try { record.Scope?.Close(); }
                catch { /* teardown stays best-effort */ }
                try { record.Scope?.Dispose(); }
                catch { /* teardown stays best-effort */ }
            }
        }
    }

    private sealed class WorkerHostBridge(BrowserPageView view, PageContext context) : IWorkerBridge
    {
        public string CreateWorker(string scriptUrl)
        {
            var id = "w" + Interlocked.Increment(ref view.workerSeq);
            var record = new WorkerRecord
            {
                Id = id,
                Context = context,
                ScriptUrl = scriptUrl,
            };
            view.workers[id] = record;
            if (!Uri.TryCreate(scriptUrl, UriKind.Absolute, out var target)
                || !WorkerUrlAllowed(context, target))
            {
                // The constructor already validated this (fail-closed
                // re-check): the failure surfaces as an error event, and the
                // record stays until termination so it is delivered.
                record.Failed = true;
                view.FireWorkerError(context, id, "SecurityError: Worker script '" + scriptUrl + "' is cross-origin with the page.", scriptUrl);
                return id;
            }
            record.ScriptUrl = target.AbsoluteUri;
            _ = RunAsync(target, id);
            return id;

            async Task RunAsync(Uri scriptTarget, string workerId)
            {
                string source;
                try
                {
                    source = await view.FetchWorkerScriptAsync(context, scriptTarget, context.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { view.workers.TryRemove(workerId, out _); return; }
                catch (WorkerScriptException ex)
                {
                    Fail(workerId, ex.ErrorName + ": " + ex.Message);
                    return;
                }
                catch (Exception ex)
                {
                    Fail(workerId, "TypeError: Worker script load failed: " + ex.Message);
                    return;
                }
                WorkerScope scope;
                try
                {
                    // Dedicated-worker fetch (surface 5): the realm rides
                    // the host's SkipServiceWorkers bridge — a worker's
                    // own fetch reaches the checked transport directly.
                    // Surface 6 threads the synchronous importScripts
                    // fetch beside it: the same checked worker-script
                    // load the initial fetch uses, bound to this page
                    // context (one host function serves both globals).
                    scope = WorkerScope.CreateDedicatedWorker(scriptTarget.AbsoluteUri, SerializePageOrigin(context), view.WorkerRealmNetworkBridge(context), view.ImportScriptFetcher(context));
                }
                catch (Exception ex)
                {
                    Fail(workerId, "TypeError: The worker context could not be created: " + ex.Message);
                    return;
                }
                scope.MessageToHost += (json, _) => view.OnWorkerMessage(context, workerId, json, SerializePageOrigin(context));
                scope.ErrorToHost += message => view.FireWorkerError(context, workerId, message, scriptTarget.AbsoluteUri);
                if (!view.workers.TryGetValue(workerId, out var loaded) || context.IsDisposed)
                {
                    try { scope.Dispose(); }
                    catch { /* teardown stays best-effort */ }
                    return;
                }
                // The realm is published before its script runs so the
                // load itself cannot race termination; messages posted
                // while loading flush only AFTER evaluation, when the
                // worker's onmessage handler exists to receive them.
                loaded.Scope = scope;

                void Fail(string failedId, string message)
                {
                    if (view.workers.TryGetValue(failedId, out var failed)) failed.Failed = true;
                    view.FireWorkerError(context, failedId, message, scriptTarget.AbsoluteUri);
                }
                try
                {
                    scope.EvaluateScript(source);
                }
                catch (Exception ex)
                {
                    view.FireWorkerError(context, workerId, "Error: Worker evaluation failed: " + ex.Message, scriptTarget.AbsoluteUri);
                }
                // The script has run (its onmessage handler, if any, is
                // installed): flush what arrived while it was loading.
                if (view.workers.TryGetValue(workerId, out var evaluated) && !evaluated.Failed && !context.IsDisposed)
                {
                    foreach (var pending in evaluated.Pending)
                    {
                        try { scope.PostMessageToWorker(pending); }
                        catch { /* delivery to a torn-down worker is dropped */ }
                    }
                    evaluated.Pending.Clear();
                }
            }
        }

        public void PostToWorker(string workerId, string? dataJson)
        {
            try
            {
                if (view.workers.TryGetValue(workerId, out var record) && !record.Failed && !record.Context.IsDisposed)
                {
                    if (record.Scope is { } scope) scope.PostMessageToWorker(dataJson);
                    else record.Pending.Add(dataJson);
                }
            }
            catch { /* delivery to a torn-down worker is dropped */ }
        }

        public void TerminateWorker(string workerId)
        {
            try
            {
                if (view.workers.TryRemove(workerId, out var record))
                {
                    try { record.Scope?.Close(); }
                    catch { /* teardown stays best-effort */ }
                    try { record.Scope?.Dispose(); }
                    catch { /* teardown stays best-effort */ }
                }
            }
            catch { /* teardown stays best-effort */ }
        }
    }

    // ---- Service workers (service-workers pilot) -------------------------------
    //
    // Service-worker registrations are view-wide (scoped, not page-bound):
    // the registry fetches each script through the checked transport,
    // evaluates it in an own-thread WorkerScope service realm, and runs
    // install then activate (each gated by its waitUntil promise) before
    // the registration controls pages. Worker-to-page promise completions
    // ride the page engine's queue; nothing from a dead page ever runs.

    /// <summary>A network bridge for service-worker realms: script fetches
    /// from a worker bypass service-worker interception (a worker's own
    /// fetch must reach the transport directly, never re-enter the
    /// registration it belongs to), while keeping the context's
    /// capability, origin and redirect policy.</summary>
    internal IPageNetworkBridge WorkerNetworkBridge(PageContext context)
    {
        return new PageNetworkBridge(this, context) { SkipServiceWorkers = true };
    }

    // WorkerScope's completion callback only enqueues work to the worker's
    // own inbox. It must not depend on the page's pump: navigation can be
    // waiting for a worker fetch while that pump is not running. Page Cache
    // Storage still uses WorkerNetworkBridge and the page's task queue.
    internal IPageNetworkBridge WorkerRealmNetworkBridge(PageContext context)
    {
        return new PageNetworkBridge(this, context) { SkipServiceWorkers = true, DirectWorkerCompletion = true };
    }

    private void QueueSwCompletion(PageContext context, Action completion)
    {
        if (context.IsDisposed) return;
        try { context.JsEngine?.QueueTask(() => { if (!context.IsDisposed) completion(); }); }
        catch (ObjectDisposedException) { /* the page is gone; its promise never settles */ }
    }

    private sealed class ServiceWorkerBridgeImpl(BrowserPageView view) : IServiceWorkerBridge
    {
        public void Register(string scriptUrl, string scope, Action<WorkerRegistrationInfo?, WorkerBridgeFailure?> completion)
        {
            var context = view.current;
            if (context is null || context.IsDisposed)
            {
                completion(null, new WorkerBridgeFailure("InvalidStateError", "No page is loaded."));
                return;
            }
            _ = RunAsync(context);

            async Task RunAsync(PageContext registrationContext)
            {
                WorkerRegistrationInfo info;
                try
                {
                    (info, _) = await view.serviceWorkerRegistry.RegisterAsync(registrationContext, scriptUrl, scope, registrationContext.Token).ConfigureAwait(false);
                }
                catch (WorkerRegistrationException ex)
                {
                    view.QueueSwCompletion(registrationContext, () => completion(null, new WorkerBridgeFailure(ex.ErrorName, ex.Message)));
                    return;
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    view.QueueSwCompletion(registrationContext, () => completion(null, new WorkerBridgeFailure("TypeError", ex.Message)));
                    return;
                }
                view.QueueSwCompletion(registrationContext, () => completion(info, null));
            }
        }

        public void Update(string scope, Action<WorkerRegistrationInfo?, WorkerBridgeFailure?, bool> completion)
        {
            var context = view.current;
            if (context is null || context.IsDisposed)
            {
                completion(null, new WorkerBridgeFailure("InvalidStateError", "No page is loaded."), false);
                return;
            }
            _ = RunAsync(context);

            async Task RunAsync(PageContext updateContext)
            {
                WorkerRegistrationInfo info;
                bool changed;
                try
                {
                    (info, changed) = await view.serviceWorkerRegistry.UpdateAsync(updateContext, scope, updateContext.Token).ConfigureAwait(false);
                }
                catch (WorkerRegistrationException ex)
                {
                    view.QueueSwCompletion(updateContext, () => completion(null, new WorkerBridgeFailure(ex.ErrorName, ex.Message), false));
                    return;
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    view.QueueSwCompletion(updateContext, () => completion(null, new WorkerBridgeFailure("TypeError", ex.Message), false));
                    return;
                }
                view.QueueSwCompletion(updateContext, () => completion(info, null, changed));
            }
        }

        public void Unregister(string scope, Action<bool, WorkerBridgeFailure?> completion)
        {
            var context = view.current;
            bool removed;
            try
            {
                removed = view.serviceWorkerRegistry.Unregister(scope);
            }
            catch (Exception ex)
            {
                if (context is not null) view.QueueSwCompletion(context, () => completion(false, new WorkerBridgeFailure("TypeError", ex.Message)));
                else completion(false, new WorkerBridgeFailure("TypeError", ex.Message));
                return;
            }
            if (context is not null) view.QueueSwCompletion(context, () => completion(removed, null));
            else completion(removed, null);
        }

        public WorkerRegistrationInfo? ControllerFor(string pageUrl)
        {
            try { return view.serviceWorkerRegistry.ControllerFor(pageUrl); }
            catch { return null; }
        }

        public string? RegistrationState(string scope)
        {
            try { return view.serviceWorkerRegistry.RegistrationState(scope); }
            catch { return null; }
        }

        public WorkerRegistrationInfo? LookupRegistration(string scope)
        {
            try { return view.serviceWorkerRegistry.LookupRegistration(scope); }
            catch { return null; }
        }

        public WorkerRegistrationInfo? WaitingFor(string scope)
        {
            try { return view.serviceWorkerRegistry.WaitingFor(scope); }
            catch { return null; }
        }

        public IReadOnlyList<WorkerRegistrationInfo> ListRegistrations()
        {
            try { return view.serviceWorkerRegistry.ListRegistrations(); }
            catch { return []; }
        }
    }

    /// <summary>The script bindings' path back to this context's control
    /// states: element.value, element.focus() and document.activeElement
    /// all read and write the same states the painter and the shell use.</summary>
    // ---- Forms: association, constraint validation, submission ----

    /// <summary>The task of the most recent form-submission navigation,
    /// for shells and tests that need to observe it. A submission that
    /// fails validation or is prevented never sets this.</summary>
    public Task<IReadOnlyList<string>>? LastSubmissionTask { get; private set; }

    private static bool IsFormNode(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && string.Equals(node.Name, "form", StringComparison.OrdinalIgnoreCase);

    /// <summary>A control's form owner: the form element its form
    /// attribute names (by id), else its nearest form ancestor.</summary>
    private static BrowserDocument.Node? FormOf(PageContext context, BrowserDocument.Node node)
    {
        if (context.Document is { } document && node.GetAttribute("form") is { Length: > 0 } formId
            && document.GetElementById(formId) is { } associated && IsFormNode(associated))
            return associated;
        var parent = node.Parent;
        while (parent is not null)
        {
            if (IsFormNode(parent)) return parent;
            parent = parent.Parent;
        }
        return null;
    }

    /// <summary>The form's controls in document order, as (node, state)
    /// pairs. Only controls box generation has seen have state; every
    /// interactive path implies a layout, so this is complete in
    /// practice.</summary>
    private static List<(BrowserDocument.Node Node, ControlState State)> FormControls(PageContext context, BrowserDocument.Node form)
    {
        var result = new List<(BrowserDocument.Node, ControlState)>();
        if (context.Document is not { } document) return result;
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            // Submission and validation must see every control, even
            // one no layout has classified yet (a script can submit a
            // form before the first paint): create missing states from
            // the shared classification rather than skipping them.
            if (!context.Controls.TryGetValue(node.Id, out var state))
            {
                if (BoxGeneration.ClassifyControlNode(node) is not { } kind) continue;
                state = GetOrCreateControlState(context, document, node, kind);
            }
            if (FormOf(context, node) is { } owner && owner.Id == form.Id)
                result.Add((node, state));
        }
        return result;
    }

    private static bool IsSubmitButton(BrowserDocument.Node node, ControlState state)
    {
        if (state.Kind == ControlKind.ImageButton) return true;
        if (state.Kind != ControlKind.Button) return false;
        string type = (node.GetAttribute("type") ?? "").ToLowerInvariant();
        if (string.Equals(node.Name, "button", StringComparison.OrdinalIgnoreCase))
            return type is "" or "submit";
        return type == "submit";
    }

    private static bool IsResetButton(BrowserDocument.Node node, ControlState state) =>
        state.Kind == ControlKind.Button && string.Equals(node.GetAttribute("type"), "reset", StringComparison.OrdinalIgnoreCase);

    private bool RadioGroupChecked(PageContext context, BrowserDocument.Node node)
    {
        string name = node.GetAttribute("name") ?? "";
        if (context.Document is not { } document) return false;
        foreach (var candidate in document.Descendants(document.DocumentNode))
            if (context.Controls.TryGetValue(candidate.Id, out var peer) && peer.Kind == ControlKind.Radio && peer.Checked
                && string.Equals(candidate.GetAttribute("name") ?? "", name, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static bool TypeValueValid(string type, string value) => type switch
    {
        "email" => System.Text.RegularExpressions.Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"),
        "url" => Uri.TryCreate(value, UriKind.Absolute, out _),
        "number" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        "date" => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        "time" => TimeOnly.TryParseExact(value, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        "month" => System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{4}-(0[1-9]|1[0-2])$"),
        "week" => System.Text.RegularExpressions.Regex.IsMatch(value, @"^\d{4}-W(0[1-9]|[1-4][0-9]|5[0-3])$"),
        "datetime-local" => value.Split('T') is [{ } d, { } t]
            && DateOnly.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && TimeOnly.TryParseExact(t, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        _ => true,
    };

    /// <summary>One control's constraint-validation state, computed
    /// from its state and the document's validation attributes.
    /// Disabled controls are barred from validation (always valid).</summary>
    private ControlValidityState ComputeValidity(PageContext context, BrowserDocument.Node node, ControlState state)
    {
        if (state.Disabled) return ControlValidityState.AllValid;
        string type = (node.GetAttribute("type") ?? "text").ToLowerInvariant();
        string value = state.Kind switch
        {
            ControlKind.Select => SelectValueOf(context, node, state),
            ControlKind.File => state.FileName,
            _ => state.Value,
        };
        bool valueMissing = false;
        if (node.GetAttribute("required") is not null)
        {
            valueMissing = state.Kind switch
            {
                ControlKind.Checkbox => !state.Checked,
                ControlKind.Radio => !RadioGroupChecked(context, node),
                ControlKind.Select or ControlKind.File => value.Length == 0,
                ControlKind.TextInput or ControlKind.TextArea => state.Value.Length == 0,
                _ => false,
            };
        }
        bool typeMismatch = value.Length > 0 && state.Kind == ControlKind.TextInput && !TypeValueValid(type, value);
        bool patternMismatch = false;
        if (value.Length > 0 && node.GetAttribute("pattern") is { } pattern)
        {
            try { patternMismatch = !System.Text.RegularExpressions.Regex.IsMatch(value, "^(?:" + pattern + ")$"); }
            catch (System.Text.RegularExpressions.RegexParseException) { /* an unparseable pattern is no constraint */ }
        }
        bool tooLong = false, tooShort = false;
        if (state.Kind is ControlKind.TextInput or ControlKind.TextArea)
        {
            if (node.GetAttribute("maxlength") is { } maxRaw && int.TryParse(maxRaw, out var maxLen)) tooLong = state.Value.Length > maxLen;
            if (node.GetAttribute("minlength") is { } minRaw && int.TryParse(minRaw, out var minLen)) tooShort = state.Value.Length > 0 && state.Value.Length < minLen;
        }
        bool under = false, over = false, stepMismatch = false;
        if ((state.Kind == ControlKind.Range || type == "number") && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            double? min = node.GetAttribute("min") is { } minRaw && double.TryParse(minRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var mn) ? mn : null;
            double? max = node.GetAttribute("max") is { } maxRaw && double.TryParse(maxRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) ? mx : null;
            under = min is { } mnv && number < mnv;
            over = max is { } mxv && number > mxv;
            string stepRaw = node.GetAttribute("step") ?? "1";
            if (stepRaw != "any" && double.TryParse(stepRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var step) && step > 0)
            {
                double steps = (number - (min ?? 0)) / step;
                stepMismatch = Math.Abs(steps - Math.Round(steps)) > 1e-9;
            }
        }
        bool custom = state.CustomValidity.Length > 0;
        string message =
            custom ? state.CustomValidity :
            valueMissing ? "Please fill out this field." :
            typeMismatch ? "Please enter a valid value." :
            patternMismatch ? "Please match the requested format." :
            tooLong ? "Please shorten this text." :
            tooShort ? "Please lengthen this text." :
            under ? "Value is below the minimum." :
            over ? "Value is above the maximum." :
            stepMismatch ? "Please enter a value that matches the step." : "";
        return new ControlValidityState(valueMissing, typeMismatch, patternMismatch, tooLong, tooShort, under, over, stepMismatch, custom, message);
    }

    private static string SelectValueOf(PageContext context, BrowserDocument.Node node, ControlState state)
    {
        if (context.Document is not { } document) return "";
        var options = SelectOptions(document, node);
        return state.SelectedIndex >= 0 && state.SelectedIndex < options.Count ? options[state.SelectedIndex].Value : "";
    }

    internal bool CheckValidity(PageContext context, string nodeId, bool focusFirst)
    {
        if (NodeOf(context, nodeId) is not { } node) return true;
        if (IsFormNode(node))
        {
            bool allValid = true;
            string? firstInvalid = null;
            foreach (var (controlNode, state) in FormControls(context, node))
            {
                if (!ComputeValidity(context, controlNode, state).Valid)
                {
                    allValid = false;
                    firstInvalid ??= controlNode.Id;
                    DispatchControlEvent(context, controlNode.Id, "invalid");
                }
            }
            if (!allValid && focusFirst && firstInvalid is not null) context.FocusedControlId = firstInvalid;
            return allValid;
        }
        if (!context.Controls.TryGetValue(nodeId, out var controlState)) return true;
        bool valid = ComputeValidity(context, node, controlState).Valid;
        if (!valid)
        {
            DispatchControlEvent(context, nodeId, "invalid");
            if (focusFirst) context.FocusedControlId = nodeId;
        }
        return valid;
    }

    /// <summary>Interactive validation for a submission: invalid
    /// events on every failing control, focus to the first. Returns
    /// whether the form may proceed.</summary>
    private bool ValidateForSubmit(PageContext context, BrowserDocument.Node form)
    {
        bool allValid = true;
        string? firstInvalid = null;
        foreach (var (node, state) in FormControls(context, form))
        {
            if (!ComputeValidity(context, node, state).Valid)
            {
                allValid = false;
                firstInvalid ??= node.Id;
                DispatchControlEvent(context, node.Id, "invalid");
            }
        }
        if (!allValid && firstInvalid is not null) context.FocusedControlId = firstInvalid;
        return allValid;
    }

    private static string FormEncode(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var builder = new StringBuilder();
        foreach (var b in bytes)
        {
            char c = (char)b;
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '*' or '-' or '.' or '_') builder.Append(c);
            else if (c == ' ') builder.Append('+');
            else builder.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return builder.ToString();
    }

    /// <summary>Runs a form submission: interactive validation (unless
    /// suppressed), the cancelable submit event, the successful-control
    /// data set, then navigation — GET mutates the action URL's query,
    /// POST sends the encoded body. The navigation runs on the normal
    /// pipeline and lands in LastSubmissionTask.</summary>
    private void SubmitForm(PageContext context, BrowserDocument.Node form, BrowserDocument.Node? submitter, (int X, int Y)? imageClick, bool interactive = true)
    {
        if (interactive)
        {
            bool noValidate = form.GetAttribute("novalidate") is not null || submitter?.GetAttribute("formnovalidate") is not null;
            if (!noValidate && !ValidateForSubmit(context, form)) return;
            if (context.JsEngine is { } engine && engine.DispatchEvent(form, "submit")) return; // prevented
        }
        if (!context.Capabilities.Allows(PageCapability.Network) || context.Token.IsCancellationRequested)
        {
            LastSubmissionTask = Task.FromException<IReadOnlyList<string>>(new UnauthorizedAccessException("Page network capability is unavailable."));
            return;
        }

        var pairs = new List<(string Name, string Value, string? FileName, ControlState? FileState)>();
        foreach (var (node, state) in FormControls(context, form))
        {
            if (state.Disabled) continue;
            string name = node.GetAttribute("name") ?? "";
            bool isSubmitter = submitter is not null && node.Id == submitter.Id;
            switch (state.Kind)
            {
                case ControlKind.TextInput or ControlKind.TextArea or ControlKind.Range or ControlKind.Color or ControlKind.Hidden:
                    if (name.Length > 0) pairs.Add((name, state.Value, null, null));
                    break;
                case ControlKind.Checkbox or ControlKind.Radio:
                    if (name.Length > 0 && state.Checked) pairs.Add((name, node.GetAttribute("value") ?? "on", null, null));
                    break;
                case ControlKind.Select:
                    if (name.Length > 0) pairs.Add((name, SelectValueOf(context, node, state), null, null));
                    break;
                case ControlKind.File:
                    if (name.Length > 0) pairs.Add((name, state.FileName, state.FileName, state));
                    break;
                case ControlKind.Button:
                    if (isSubmitter && name.Length > 0) pairs.Add((name, node.GetAttribute("value") ?? "", null, null));
                    break;
                case ControlKind.ImageButton:
                    if (isSubmitter && imageClick is { } xy)
                    {
                        if (name.Length > 0) { pairs.Add((name + ".x", xy.X.ToString(CultureInfo.InvariantCulture), null, null)); pairs.Add((name + ".y", xy.Y.ToString(CultureInfo.InvariantCulture), null, null)); }
                        else { pairs.Add(("x", xy.X.ToString(CultureInfo.InvariantCulture), null, null)); pairs.Add(("y", xy.Y.ToString(CultureInfo.InvariantCulture), null, null)); }
                    }
                    break;
            }
        }
        // T2c: form-associated custom elements join the dataset
        // after the listed controls, with their stored value under
        // their name attribute.
        if (context.JsEngine is { } submitEngine && context.Document is { } submitDocument)
        {
            foreach (var (hostId, formValue) in submitEngine.GetFormAssociatedValues(form.Id))
            {
                var host = submitDocument.GetById(hostId);
                var hostName = host?.GetAttribute("name");
                if (host is not null && !string.IsNullOrEmpty(hostName) && host.GetAttribute("disabled") is null)
                    pairs.Add((hostName, formValue, null, null));
            }
        }
        string Normalize(string value) => value.Replace("\r\n", "\n").Replace("\n", "\r\n");
        string encoded = string.Join("&", pairs.Select(p => FormEncode(p.Name) + "=" + FormEncode(Normalize(p.Value))));

        string actionRaw = form.GetAttribute("action") ?? "";
        Uri? action = null;
        if (context.Uri is not null) action = new Uri(context.Uri, actionRaw.Length > 0 ? actionRaw : context.Uri.OriginalString);
        else if (Uri.TryCreate(actionRaw, UriKind.Absolute, out var absolute)) action = absolute;
        if (action is null) { LastNavigationError = "form submission: the action does not resolve against the page URL"; return; }

        bool post = string.Equals(form.GetAttribute("method") ?? "get", "post", StringComparison.OrdinalIgnoreCase);
        if (post)
        {
            // The enctype chooses the POST body (GET always uses the
            // urlencoded query). A file entry's part carries its
            // chosen name and, when the shell supplied them, its
            // contents.
            string enctype = (form.GetAttribute("enctype") ?? "").ToLowerInvariant();
            byte[] body; string contentType;
            if (enctype == "multipart/form-data")
            {
                string boundary = "----NctBrowserBoundary" + Guid.NewGuid().ToString("N")[..12];
                using var stream = new System.IO.MemoryStream();
                void WriteText(string text) { var b = Encoding.UTF8.GetBytes(text); stream.Write(b, 0, b.Length); }
                foreach (var (name, value, fileName, fileState) in pairs)
                {
                    WriteText("--" + boundary + "\r\nContent-Disposition: form-data; name=\"" + name + '"');
                    if (fileName is not null)
                        WriteText("; filename=\"" + fileName + "\"\r\nContent-Type: " + (fileState?.FileContentType ?? "application/octet-stream"));
                    WriteText("\r\n\r\n");
                    if (fileName is null) WriteText(Normalize(value));
                    else if (fileState?.FileBytes is { } bytes) stream.Write(bytes, 0, bytes.Length);
                    WriteText("\r\n");
                }
                WriteText("--" + boundary + "--\r\n");
                body = stream.ToArray();
                contentType = "multipart/form-data; boundary=" + boundary;
            }
            else if (enctype == "text/plain")
            {
                body = Encoding.UTF8.GetBytes(string.Join("\r\n", pairs.Select(p => p.Name + "=" + Normalize(p.Value))) + "\r\n");
                contentType = "text/plain";
            }
            else
            {
                body = Encoding.UTF8.GetBytes(encoded);
                contentType = "application/x-www-form-urlencoded";
            }
            LastSubmissionTask = NavigateCoreAsync(action, token => FetchCheckedForContextAsync(context, action, "POST", body, contentType, token));
        }
        else
        {
            var url = new UriBuilder(action) { Query = encoded }.Uri;
            LastSubmissionTask = NavigateCoreAsync(url, token => FetchCheckedForContextAsync(context, url, token));
        }
        _ = LastSubmissionTask.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        BrowserDebugLog.Log("form", $"submitted {(post ? "POST" : "GET")} {action} ({pairs.Count} field(s))");
    }


    /// <summary>Resets a form: the cancelable reset event, then every
    /// control's state returns to its document defaults.</summary>
    private void ResetForm(PageContext context, BrowserDocument.Node form)
    {
        if (context.JsEngine is { } engine && engine.DispatchEvent(form, "reset")) return;
        if (context.Document is not { } document) return;
        foreach (var (node, state) in FormControls(context, form)) InitializeState(context, state, document, node);
    }

    /// <summary>Enter in a text control: activate the form's default
    /// button if it has one; otherwise submit directly when the form
    /// has a single text control. Returns whether submission ran.</summary>
    private bool ImplicitSubmit(PageContext context, BrowserDocument.Node form)
    {
        var controls = FormControls(context, form);
        var defaultButton = controls.FirstOrDefault(c => !c.State.Disabled && IsSubmitButton(c.Node, c.State));
        if (defaultButton.Node is not null)
        {
            bool prevented = context.JsEngine is { } engine && engine.DispatchClick(defaultButton.Node);
            if (!prevented) SubmitForm(context, form, defaultButton.Node, null);
            return true;
        }
        if (controls.Count(c => c.State.Kind is ControlKind.TextInput or ControlKind.TextArea && !c.State.Disabled) == 1)
        {
            SubmitForm(context, form, null, null);
            return true;
        }
        return false;
    }

    /// <summary>The page's fetch() surface for one context: URL
    /// resolution against the page URL, the checked transport (the
    /// capability grant and per-redirect policy apply exactly as for
    /// subresources), and completion marshalled onto the context's
    /// engine task queue. A torn-down context never completes.</summary>
    /// <summary>Script-initiated navigation (window.location): resolves
    /// relative URLs against the context's final URL and starts the
    /// view's one navigation pipeline. Requests from a context that is
    /// no longer current or building are ignored, so a torn-down page
    /// cannot navigate its replacement.</summary>
    private sealed class PageNavigationBridge(BrowserPageView view, PageContext context) : INavigationBridge
    {
        public string? CurrentUrl => context.Uri?.ToString();

        public int HistoryLength => view.HistoryLengthFor(context);

        public string? HistoryStateJson => view.HistoryStateFor(context);

        public void PushHistoryState(string? stateJson, string? url) => view.PushHistoryState(context, stateJson, url);

        public void ReplaceHistoryState(string? stateJson, string? url) => view.ReplaceHistoryState(context, stateJson, url);

        public void TraverseHistory(int delta) => view.TraverseHistoryFrom(context, delta);

        public NavigationTimingSnapshot? Timing
        {
            get
            {
                var t = context.Timing;
                long Abs(long offset) => offset < 0 ? 0 : t.NavigationStartEpochMs + offset;
                return new NavigationTimingSnapshot(
                    t.NavigationStartEpochMs, 0, 0, 0, 0,
                    Abs(t.FetchStartMs), 0, 0, 0, 0, 0, 0, 0,
                    Abs(t.ResponseEndMs), Abs(t.DomLoadingMs), Abs(t.DomInteractiveMs),
                    Abs(t.DomInteractiveMs), Abs(t.DomCompleteMs), Abs(t.DomCompleteMs),
                    Abs(t.LoadEventStartMs), Abs(t.LoadEventEndMs));
            }
        }

        public void Navigate(string url)
        {
            if (!ReferenceEquals(view.current, context) && !ReferenceEquals(view.building, context)) return;
            if (context.Uri is null || !Uri.TryCreate(context.Uri, url, out var target)) return;
            var navigation = view.NavigateScriptInitiatedAsync(context, target);
            _ = navigation.ContinueWith(t =>
            {
                if (t.Exception is { } ex && ex.GetBaseException() is not DownloadStartedException) BrowserDebugLog.Log("location", $"navigation to {target} failed: {ex.GetBaseException().Message}");
            }, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private sealed class PageNetworkBridge(BrowserPageView view, PageContext context) : IPageNetworkBridge
    {
        /// <summary>A stylesheet-bearing element may have
        /// changed (the bindings' candidate drain): forward to
        /// the view's reconcile, which owns the fetch, the
        /// cascade position and the settle for sheets the pass
        /// never collected.</summary>
        public void ReconcileStylesheetElement(string nodeId) => view.ReconcileStylesheetElement(context, nodeId);

        /// <summary>Pushes a script-mutated document sheet's
        /// serialized text (G2): the view stores it as the
        /// element's override and applies it to the cascade
        /// synchronously; a null text clears the override.</summary>
        public void SetDocumentSheetOverride(string nodeId, string? cssText) => view.SetDocumentSheetOverride(context, nodeId, cssText);

        /// <summary>The page's adopted stylesheets changed (Stage 3
        /// CSSOM lane, queue 8.2): forward to the view's adopted
        /// sync, which re-reads the bindings lists, converts them
        /// to engine sheets and refreshes the derived cascade
        /// state, like any other sheet-set change.</summary>
        public void AdoptedStyleSheetsChanged() => view.SyncAdoptedSheets(context);

        /// <summary>Worker realms fetch through this bridge with
        /// interception disabled: a service worker's own fetch (and a
        /// dedicated worker's, were it to fetch) must reach the transport
        /// directly rather than re-entering the registration that may
        /// cover it.</summary>
        internal bool SkipServiceWorkers;
        internal bool DirectWorkerCompletion;

        private void Complete(Action<PageFetchResult?, PageFetchFailure?> completion, PageFetchResult? result, PageFetchFailure? failure)
        {
            if (DirectWorkerCompletion)
            {
                // WorkerScope performs the only JS work later on its own
                // thread; its callback is a thread-safe inbox handoff.
                if (!context.IsDisposed) completion(result, failure);
            }
            else view.QueueFetchCompletion(context, completion, result, failure);
        }

        public void Fetch(PageFetchRequest request, Action<PageFetchResult?, PageFetchFailure?> completion)
        {
            if (context.Token.IsCancellationRequested) return;
            if (context.Uri is not { } baseUri || !Uri.TryCreate(baseUri, request.Url, out var target))
            {
                Complete(completion, null, new PageFetchFailure("the URL does not resolve against the page URL"));
                return;
            }
            // Blob URLs resolve against this page's own store (fetch()
            // and XHR ride the same lifetimes as createObjectURL):
            // same-context by construction, revoked or foreign ones
            // fail closed with a TypeError at the bindings.
            if (target.Scheme == "blob")
            {
                if (((IBlobUrlRegistry)context).TryGet(target.OriginalString, out var blobData, out var blobType))
                {
                    var headers = blobType.Length > 0
                        ? (IReadOnlyList<KeyValuePair<string, string>>)[new KeyValuePair<string, string>("Content-Type", blobType)]
                        : [];
                    Complete(completion,
                        new PageFetchResult(200, target.OriginalString, blobType.Length > 0 ? blobType : null, null, blobData, headers), null);
                }
                else
                {
                    Complete(completion, null,
                        new PageFetchFailure("the blob URL is not known to this page (unknown or revoked)."));
                }
                return;
            }
            // Fail closed before any request: a page without an
            // establishable origin gets no script fetch at all.
            if (PageOrigin.Of(context.Uri) is null)
            {
                Complete(completion, null, new PageFetchFailure("Script fetch is unavailable: the page has no establishable origin."));
                return;
            }
            _ = RunAsync();
            async Task RunAsync()
            {
                try
                {
                    // Service-worker interception (service-workers pilot):
                    // a same-origin GET covered by an active registration
                    // with a fetch handler runs the handler first. Only GET
                    // is intercepted, and worker realms bypass (their own
                    // fetch must reach the checked transport directly, never
                    // re-enter the registration that may cover it). A
                    // response (or a handler failure) settles here; no
                    // response falls through to the checked transport below
                    // unchanged — every network access stays authoritative
                    // to the transport.
                    if (!SkipServiceWorkers
                        && string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase)
                        && PageOrigin.SameOrigin(context.Uri, target)
                        && view.serviceWorkerRegistry.TryGetHandler(context.Uri, target, out var swRegistration))
                    {
                        PageFetchResult? swResult;
                        string? swFailure;
                        try
                        {
                            (swResult, swFailure) = await view.serviceWorkerRegistry.InterceptAsync(context, swRegistration, target, request.Headers, context.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            Complete(completion, null, new PageFetchFailure("The service worker fetch dispatch failed: " + ex.Message));
                            return;
                        }
                        if (swFailure is not null)
                        {
                            Complete(completion, null, new PageFetchFailure(swFailure));
                            return;
                        }
                        if (swResult is not null)
                        {
                            Complete(completion, swResult, null);
                            return;
                        }
                    }
                    // Script fetch (the CORS protocol, surface 3): the
                    // capability/mixed-content check and the
                    // private-network gate run per hop BEFORE each
                    // request is sent. The transport carries the
                    // sticky tainting (basic while the chain never
                    // left same-origin): an unsafe cors-mode hop is
                    // preceded by a preflight (cache-consulted) whose
                    // response must grant the method and the unsafe
                    // headers. The final evaluation keys on whether
                    // the chain ever left — a same-origin chain is
                    // basic under every mode (headers minus
                    // set-cookie), a no-cors chain that left is
                    // opaque, and a cors-mode chain that left is
                    // CORS-evaluated in the credentials mode it was
                    // fetched under (exposed headers only, and a
                    // result with no valid grant is discarded here:
                    // received but never exposed). Subresources and
                    // navigation do not use this path; they take
                    // PageNetworkPolicy and the address gate alone.
                    var serializedOrigin = PageOrigin.Serialize(context.Uri)!;
                    // The request carries the bridge's referrer policy
                    // (for the non-cors Origin degradation); the host
                    // attaches its own origin and preflight evaluator.
                    request = request with { SerializedOrigin = serializedOrigin };
                    var credentials = request.Credentials switch
                    {
                        "omit" => ScriptCredentials.Omit,
                        "include" => ScriptCredentials.Include,
                        _ => ScriptCredentials.SameOrigin,
                    };
                    var crossOrigin = !PageOrigin.SameOrigin(context.Uri, target);
                    if (request.Mode == "same-origin" && crossOrigin)
                    {
                        Complete(completion, null, new PageFetchFailure("fetch mode 'same-origin' forbids a cross-origin request; no request was sent."));
                        return;
                    }
                    // Fetch §4.1: a no-cors request with a redirect
                    // mode other than follow is a network error.
                    if (request.Mode == "no-cors" && request.Redirect != "follow")
                    {
                        Complete(completion, null, new PageFetchFailure("fetch mode 'no-cors' forbids the redirect mode '" + request.Redirect + "'."));
                        return;
                    }
                    // The sticky tainting mirror (Fetch §4.1): basic
                    // while every hop so far was same-origin with the
                    // page, cors/opaque once the chain leaves. The
                    // transport decides per hop; this closure sees the
                    // same hops through the shared check and records
                    // whether the chain ever left, which is what the
                    // final evaluation keys on.
                    var crossedOrigin = false;
                    void CheckScriptHop(Uri hop)
                    {
                        PageNetworkPolicy.Check(context, hop);
                        if (request.Mode == "same-origin" && !PageOrigin.SameOrigin(context.Uri, hop))
                            throw new UnauthorizedAccessException("fetch mode 'same-origin' forbids a cross-origin redirect.");
                        if (!PageOrigin.SameOrigin(context.Uri, hop)) crossedOrigin = true;
                    }
                    // The host's preflight-response evaluator, closed
                    // over the page origin (the transport sends each
                    // OPTIONS itself and consults this per unsafe hop).
                    EvaluatePreflightResponse evaluatePreflight = (headers, method, unsafeNames, credentialed) =>
                        CorsPolicy.EvaluatePreflight(headers, serializedOrigin, method, unsafeNames, credentialed);
                    request = request with { EvaluatePreflight = evaluatePreflight };
                    FetchedPage fetched;
                    using (Nct.Browser.Core.PageFetcher.BeginAddressGate(view.AddressGateFor(context.Uri)))
                    {
                        // The legacy entry point serves exactly the
                        // original subset (plain GET, no author
                        // headers, no body, same-origin credentials,
                        // cors/same-origin mode); stub transports
                        // override only it. Everything richer —
                        // including every no-cors request, whose
                        // tainting the legacy loop cannot name — takes
                        // the full request transport.
                        var legacySubset = request.Method == "GET" && request.Headers.Count == 0 && request.Body is null
                            && credentials == ScriptCredentials.SameOrigin && request.Mode != "no-cors";
                        fetched = legacySubset
                            ? await view.fetcher.FetchForScriptAsync(target,
                                hop => !PageOrigin.SameOrigin(context.Uri, hop),
                                serializedOrigin,
                                CheckScriptHop, context.Token)
                            : await view.fetcher.FetchForScriptRequestAsync(
                                new ScriptFetchRequest(target, request.Method, request.Headers, request.Body, request.ContentType, credentials, context.Uri,
                                    request.Mode, request.SerializedOrigin, request.ReferrerPolicy, request.EvaluatePreflight),
                                hop => !PageOrigin.SameOrigin(context.Uri, hop),
                                serializedOrigin,
                                CheckScriptHop, context.Token);
                    }
                    // Redirect modes (Tier-2 slice): the checked
                    // transport always follows the chain (same-origin
                    // hops only — CheckScriptHop denies a
                    // cross-origin hop before it is sent), and the
                    // mode decides what script sees. "error" rejects
                    // when the final URL differs from the requested
                    // one; "manual" answers with the
                    // opaque-redirect response (status 0, empty body
                    // and headers) instead of the target.
                    var redirected = !SameRequestTarget(target, fetched.FinalUri);
                    if (request.Redirect == "error" && redirected)
                    {
                        Complete(completion, null, new PageFetchFailure("redirect mode 'error' forbids following a redirect."));
                        return;
                    }
                    if (request.Redirect == "manual" && redirected)
                    {
                        Complete(completion, new PageFetchResult(0, "", null, null, [], [], "", "opaqueredirect", true), null);
                        return;
                    }
                    // The final evaluation keys on the sticky
                    // tainting (Fetch §4.1): a chain that never left
                    // same-origin is basic under every mode —
                    // including no-cors (main-fetch branch 1); a
                    // no-cors chain that left is opaque; a cors-mode
                    // chain that left is CORS-checked. (A same-origin
                    // mode chain cannot have left: the hop check
                    // denies it before sending.)
                    if (!crossedOrigin)
                    {
                        Complete(completion, new PageFetchResult(fetched.StatusCode, fetched.FinalUri.OriginalString, fetched.ContentType, fetched.CharacterSet, fetched.Bytes, CorsPolicy.ScriptVisibleHeaders(fetched.Headers), fetched.StatusText, "basic", redirected), null);
                        return;
                    }
                    if (request.Mode == "no-cors")
                    {
                        Complete(completion, new PageFetchResult(0, "", null, null, [], [], "", "opaque", false), null);
                        return;
                    }
                    var credentialed = credentials == ScriptCredentials.Include;
                    if (!CorsPolicy.Allows(fetched.Headers, serializedOrigin, credentialed))
                    {
                        Complete(completion, null, new PageFetchFailure("CORS: the cross-origin response carries no Access-Control-Allow-Origin grant for this origin; the body is not exposed."));
                        return;
                    }
                    Complete(completion, new PageFetchResult(fetched.StatusCode, fetched.FinalUri.OriginalString, fetched.ContentType, fetched.CharacterSet, fetched.Bytes, CorsPolicy.ExposedHeaders(fetched.Headers, credentialed), fetched.StatusText, "cors", redirected), null);
                }
                catch (Exception ex)
                {
                    Complete(completion, null, new PageFetchFailure(ex.Message));
                }
            }
        }

        /// <summary>A dynamic classic script fetch (DS2,
        /// configuration DS4): the request configuration the
        /// coordinator resolved is honored through the one
        /// configuration path. With no CORS mode it is the
        /// checked transport alone - the per-hop policy check
        /// and the private-network address gate with subresource
        /// cookies, composed by FetchCheckedForContextAsync -
        /// and no CORS evaluation, so the final status, URL and
        /// bytes are delivered as they arrived and the bindings
        /// decide resource success from the status. With a CORS
        /// mode it resolves through FetchCorsModeScriptAsync,
        /// the configuration path the module transport uses:
        /// anonymous takes the same-origin credentials rule
        /// (credentialed on same-origin hops, bare cross-origin
        /// -- the DS follow-up (A) correction; the rule the
        /// module transport has always used) with the
        /// uncredentialed grant test, use-credentials takes the
        /// include rule with the credentialed grant test, and a
        /// grant failure arrives here as an exception and is
        /// delivered as a resource failure. The completion
        /// rides the engine's task queue through the view's
        /// queue helper, never inline and never on the
        /// transport's continuation thread.</summary>
        public void FetchClassicScript(PageClassicScriptRequest request, Action<PageScriptFetchResult?, PageFetchFailure?> completion)
        {
            if (context.Token.IsCancellationRequested) return;
            if (context.Uri is not { } baseUri || !Uri.TryCreate(baseUri, request.Url, out var target))
            {
                view.QueueScriptFetchCompletion(context, completion, null, new PageFetchFailure("the URL does not resolve against the page URL"));
                return;
            }
            _ = RunAsync();
            async Task RunAsync()
            {
                try
                {
                    var fetched = request.CorsMode == PageScriptCorsMode.None
                        ? await view.FetchCheckedForContextAsync(context, target, context.Token)
                        : await view.FetchCorsModeScriptAsync(context, target,
                            request.CorsMode == PageScriptCorsMode.UseCredentials ? ScriptCredentials.Include : ScriptCredentials.SameOrigin,
                            credentialedGrant: request.CorsMode == PageScriptCorsMode.UseCredentials,
                            context.Token);
                    view.QueueScriptFetchCompletion(context, completion,
                        new PageScriptFetchResult(fetched.StatusCode, fetched.FinalUri.OriginalString, fetched.Bytes, fetched.CharacterSet, fetched.ContentType), null);
                }
                catch (Exception ex)
                {
                    view.QueueScriptFetchCompletion(context, completion, null, new PageFetchFailure(ex.Message));
                }
            }
        }

        /// <summary>A dynamic module script fetch (DS3): the
        /// module transport itself -- FetchModuleAsync, the
        /// checked transport in CORS mode that the navigation
        /// pass's graph discovery uses (per-hop policy, the
        /// private-network address gate, and a cross-origin
        /// response refused before its source is used when it
        /// carries no CORS grant for the page origin). The
        /// status, final URL, bytes and content type are
        /// delivered as they arrived; the bindings decide
        /// resource success, as the pass's discovery does. The
        /// completion rides the engine's task queue through the
        /// view's queue helper, never inline and never on the
        /// transport's continuation thread.</summary>
        public void FetchModuleScript(string url, Action<PageModuleFetchResult?, PageFetchFailure?> completion)
        {
            if (context.Token.IsCancellationRequested) return;
            if (context.Uri is not { } baseUri || !Uri.TryCreate(baseUri, url, out var target))
            {
                view.QueueModuleFetchCompletion(context, completion, null, new PageFetchFailure("the URL does not resolve against the page URL"));
                return;
            }
            _ = RunAsync();
            async Task RunAsync()
            {
                try
                {
                    var fetched = await view.FetchModuleAsync(context, target, PageScriptCorsMode.None, context.Token);
                    view.QueueModuleFetchCompletion(context, completion,
                        new PageModuleFetchResult(fetched.StatusCode, fetched.FinalUri.OriginalString, fetched.Bytes, fetched.CharacterSet, fetched.ContentType), null);
                }
                catch (Exception ex)
                {
                    view.QueueModuleFetchCompletion(context, completion, null, new PageFetchFailure(ex.Message));
                }
            }
        }

        /// <summary>Whether the transport's final URL is the
        /// requested target: scheme, authority, path and query must
        /// match. The fragment is ignored — fetch strips it before
        /// sending, so the final URL never carries the request's.</summary>
        private static bool SameRequestTarget(Uri requested, Uri final) =>
            string.Equals(requested.GetLeftPart(UriPartial.Query), final.GetLeftPart(UriPartial.Query), StringComparison.Ordinal);
    }

    private void QueueFetchCompletion(PageContext context, Action<PageFetchResult?, PageFetchFailure?> completion, PageFetchResult? result, PageFetchFailure? failure)
    {
        // A disposed (replaced or torn-down) page never receives a
        // late result: the check is explicit here rather than relying
        // on the engine refusing the task after disposal.
        if (context.IsDisposed) return;
        try { context.JsEngine?.QueueTask(() => { if (!context.IsDisposed) completion(result, failure); }); }
        catch (ObjectDisposedException) { /* the page is gone; its promise never settles */ }
    }

    /// <summary>The classic-script sibling of
    /// QueueFetchCompletion (DS2): the same delivery rule - a
    /// disposed (replaced or torn-down) page never receives a
    /// late result, and the completion runs as a task on the
    /// page's engine queue, never on the transport's continuation
    /// thread, so a fetch completion can never evaluate anything
    /// from an arbitrary thread.</summary>
    private void QueueScriptFetchCompletion(PageContext context, Action<PageScriptFetchResult?, PageFetchFailure?> completion, PageScriptFetchResult? result, PageFetchFailure? failure)
    {
        if (context.IsDisposed) return;
        try { context.JsEngine?.QueueTask(() => { if (!context.IsDisposed) completion(result, failure); }); }
        catch (ObjectDisposedException) { /* the page is gone; the script simply never completes */ }
    }

    /// <summary>The module-script sibling of
    /// QueueScriptFetchCompletion (DS3): the same delivery rule
    /// -- a disposed (replaced or torn-down) page never receives
    /// a late result, and the completion runs as a task on the
    /// page's engine queue, never on the transport's
    /// continuation thread, so a module fetch completion can
    /// never evaluate anything from an arbitrary thread.</summary>
    private void QueueModuleFetchCompletion(PageContext context, Action<PageModuleFetchResult?, PageFetchFailure?> completion, PageModuleFetchResult? result, PageFetchFailure? failure)
    {
        if (context.IsDisposed) return;
        try { context.JsEngine?.QueueTask(() => { if (!context.IsDisposed) completion(result, failure); }); }
        catch (ObjectDisposedException) { /* the page is gone; the script simply never completes */ }
    }

    private sealed class ControlBridge(BrowserPageView owner, PageContext context) : IControlBridge
    {
        /// <summary>State for a control key, creating child-store
        /// control state on first script touch (iframes block-out):
        /// child controls are never walked by the page's lazy
        /// creation, so without this their sets silently no-op and
        /// their gets read the bare attribute. Creation takes the
        /// LayoutGate like the page path. Page keys keep the
        /// existing no-create semantics.</summary>
        private ControlState? StateFor(string nodeId)
        {
            if (context.Controls.TryGetValue(nodeId, out var state)) return state;
            int cut = nodeId.IndexOf('\0');
            if (cut < 0) return null;
            if (!context.BrowsingContexts.TryGetChildDocument(nodeId.Substring(0, cut), out var child) || child is null) return null;
            var node = child.Descendants(child.DocumentNode).FirstOrDefault(n => n.Id == nodeId.Substring(cut + 1));
            if (node is null || BoxGeneration.ClassifyControlNode(node) is not { } kind) return null;
            return GetOrCreateControlState(context, child, node, kind, nodeId);
        }

        /// <summary>State for a script write: a boundary script runs
        /// before any layout, so the control may have no state yet.
        /// When the key names a plain top-level node that classifies
        /// as a control, create its state on demand (initialized from
        /// the synced mirror exactly as layout would); otherwise keep
        /// the silent drop. Reads keep their attribute fallback.</summary>
        private ControlState? StateForWriting(string nodeId)
        {
            if (StateFor(nodeId) is { } state) return state;
            if (nodeId.IndexOf('\0') >= 0) return null;
            if (context.Document is not { } document) return null;
            var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId);
            if (node is null || BoxGeneration.ClassifyControlNode(node) is not { } kind) return null;
            return GetOrCreateControlState(context, document, node, kind, nodeId);
        }

        public string? GetControlValue(string nodeId)
        {
            if (StateFor(nodeId) is not { } state) return null;
            if (state.Kind == ControlKind.File) return state.FileName.Length > 0 ? "C:\\fakepath\\" + state.FileName : "";
            if (state.Kind == ControlKind.Select && context.Document is { } document
                && document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId) is { } select)
            {
                var options = SelectOptions(document, select);
                return state.SelectedIndex >= 0 && state.SelectedIndex < options.Count ? options[state.SelectedIndex].Value : "";
            }
            return state.Value;
        }

        public void SetControlValue(string nodeId, string value)
        {
            if (StateForWriting(nodeId) is not { } state) return;
            if (state.Kind == ControlKind.Select && context.Document is { } document
                && document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId) is { } select)
            {
                // A select's value names an option; an unknown value
                // selects nothing (index -1), as in a browser.
                state.SelectedIndex = SelectOptions(document, select).FindIndex(o => o.Value == value);
                return;
            }
            if (state.Kind == ControlKind.Range)
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) SetRangeValue(context, state, parsed);
                return;
            }
            if (state.Kind == ControlKind.Color) { state.Value = NormalizeColor(value); return; }
            if (state.Kind == ControlKind.File)
            {
                // A file control's value cannot be set from script,
                // except to empty it.
                if (value.Length == 0) state.FileName = "";
                return;
            }
            state.Value = value;
            state.Caret = Math.Min(state.Caret, value.Length);
            state.SelectionAnchor = Math.Min(state.SelectionAnchor, value.Length);
        }

        public bool? GetControlChecked(string nodeId) =>
            StateFor(nodeId) is { } state && state.Kind is ControlKind.Checkbox or ControlKind.Radio ? state.Checked : null;

        public IReadOnlySet<string>? GetLiveCheckedIds(BrowserDocument document) =>
            context.Document is { } own && ReferenceEquals(own, document) ? LiveCheckedIdsOf(context, document) : null;

        public void SetControlChecked(string nodeId, bool value)
        {
            if (StateForWriting(nodeId) is not { } state) return;
            if (state.Kind == ControlKind.Radio && value) CheckRadio(context, state);
            else state.Checked = value;
        }

        public int? GetControlSelectedIndex(string nodeId) =>
            StateFor(nodeId) is { } state && state.Kind == ControlKind.Select ? state.SelectedIndex : null;

        public void SetControlSelectedIndex(string nodeId, int index)
        {
            if (StateForWriting(nodeId) is { } state && state.Kind == ControlKind.Select)
                state.SelectedIndex = index;
        }

        public ControlValidityState? GetValidity(string nodeId)
        {
            if (NodeOf(context, nodeId) is not { } node || !context.Controls.TryGetValue(nodeId, out var state)) return null;
            return owner.ComputeValidity(context, node, state);
        }

        public bool CheckValidity(string nodeId) => owner.CheckValidity(context, nodeId, focusFirst: false);

        public bool ReportValidity(string nodeId) => owner.CheckValidity(context, nodeId, focusFirst: true);

        public string? GetValidationMessage(string nodeId)
            => GetValidity(nodeId) is { } validity ? validity.Message : null;

        public void SetCustomValidity(string nodeId, string message)
        {
            if (context.Controls.TryGetValue(nodeId, out var state)) state.CustomValidity = message;
        }

        public void RequestSubmit(string nodeId)
        {
            if (NodeOf(context, nodeId) is { } form && IsFormNode(form)) owner.SubmitForm(context, form, null, null);
        }

        public void SubmitForm(string nodeId)
        {
            // form.submit(): no validation, no submit event.
            if (NodeOf(context, nodeId) is { } form && IsFormNode(form)) owner.SubmitForm(context, form, null, null, interactive: false);
        }

        public (int Anchor, int Caret)? GetSelection(string nodeId)
        {
            if (!context.Controls.TryGetValue(nodeId, out var state) || state.Kind is not (ControlKind.TextInput or ControlKind.TextArea)) return null;
            return (state.SelectionAnchor, state.Caret);
        }

        public void SetSelection(string nodeId, int anchor, int caret)
        {
            if (!context.Controls.TryGetValue(nodeId, out var state) || state.Kind is not (ControlKind.TextInput or ControlKind.TextArea)) return;
            state.SelectionAnchor = Math.Clamp(anchor, 0, state.Value.Length);
            state.Caret = Math.Clamp(caret, 0, state.Value.Length);
        }

        public string? FocusedControlId => context.FocusedControlId ?? context.FocusedElementId;

        public void FocusControl(string nodeId)
        {
            if (context.Controls.TryGetValue(nodeId, out var state) && !state.Disabled && state.Kind != ControlKind.Hidden
                && state.Kind is not (ControlKind.Progress or ControlKind.Meter))
            {
                context.FocusedControlId = nodeId;
                context.FocusedElementId = null;
                context.PageSelection = null;
            }
            else if (NodeOf(context, nodeId) is { } node && IsSummary(node))
            {
                // A summary is focusable without being a control.
                context.FocusedElementId = nodeId;
                context.FocusedControlId = null;
            }
        }

        public void BlurControl(string nodeId)
        {
            // A3.3: element.blur() -- clears whichever focus slot
            // names this node; the other slot is untouched, and a
            // node that does not hold the focus changes nothing.
            if (context.FocusedControlId == nodeId) context.FocusedControlId = null;
            if (context.FocusedElementId == nodeId) context.FocusedElementId = null;
        }

        public PageSelectionInfo? GetPageSelection()
        {
            if (context.PageSelection is not { } selection || context.Document is not { } document || context.Layout is not { } layout) return null;
            var nodes = document.Descendants(document.DocumentNode).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
            if (!nodes.Contains(selection.Anchor.NodeId) || !nodes.Contains(selection.Focus.NodeId)) return null;
            return new PageSelectionInfo(selection.Anchor.NodeId, selection.Anchor.Offset,
                selection.Focus.NodeId, selection.Focus.Offset, selection.Collapsed,
                SelectionGeometry.SelectedText(layout, document, selection));
        }

        public void ClearPageSelection() => context.PageSelection = null;
    }

    /// <summary>The layout bridge script reads offset sizes through:
    /// the union of the element's fragments in this context's current
    /// layout snapshot.</summary>
    private sealed class LayoutBridge(BrowserPageView view, PageContext context) : IElementLayoutBridge
    {
        public bool IsProvisionalEngaged => context.Provisional is not null;

        public void EnsureComplete()
        {
            // A boundary script reads the importing context, which is
            // never current: fence to its frontier layout instead of
            // laying out the current page. Once complete, reads use
            // the published layout as before.
            if (!ReferenceEquals(view.current, context) && context.Layout is null)
            {
                view.EnsureFrontierLayout(context);
                return;
            }
            view.Relayout(
                view.LastViewportWidth > 0 ? view.LastViewportWidth : 1024,
                view.LastViewportHeight > 0 ? view.LastViewportHeight : 768);
        }

        LayoutResult? ActiveLayout() => context.Layout ?? context.Frontier?.Layout;

        public (double Width, double Height)? GetOffsetSize(string nodeId)
        {
            EnsureComplete();
            return BorderBoxRect(nodeId) is { } rect ? (rect.Width, rect.Height) : null;
        }

        public (double Width, double Height)? GetClientSize(string nodeId)
        {
            EnsureComplete();
            if (ActiveLayout() is not { } layout) return null;
            double left = double.PositiveInfinity, top = double.PositiveInfinity;
            double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
            foreach (var fragment in layout.Fragments)
            {
                if (fragment.SourceNodeId != nodeId || fragment.PaddingBox is not { } pad) continue;
                left = Math.Min(left, pad.X); top = Math.Min(top, pad.Y);
                right = Math.Max(right, pad.X + pad.Width); bottom = Math.Max(bottom, pad.Y + pad.Height);
            }
            // Fragments that carry no padding box (table structure,
            // inline unions) leave the element unanswered here; the
            // offset size is the standing fallback for those.
            if (double.IsFinite(left)) return (right - left, bottom - top);
            return BorderBoxRect(nodeId) is { } rect ? (rect.Width, rect.Height) : null;
        }

        public (double X, double Y) GetClientOffset(string nodeId)
        {
            EnsureComplete();
            if (ActiveLayout() is not { } layout) return (0, 0);
            foreach (var fragment in layout.Fragments)
            {
                if (fragment.SourceNodeId != nodeId || fragment.PaddingBox is not { } pad) continue;
                return (pad.X - fragment.BorderBox.X, pad.Y - fragment.BorderBox.Y);
            }
            return (0, 0);
        }

        public (double X, double Y, double Width, double Height)? GetBorderBoxRect(string nodeId)
        {
            EnsureComplete();
            return BorderBoxRect(nodeId);
        }

        // Call only after a public geometry getter has fenced the read.
        private (double X, double Y, double Width, double Height)? BorderBoxRect(string nodeId)
        {
            if (ActiveLayout() is not { } layout) return null;
            double left = double.PositiveInfinity, top = double.PositiveInfinity;
            double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
            foreach (var fragment in layout.Fragments)
            {
                // A block hoisted out of a split inline (CSS 2.1
                // 9.2.1.1) also counts into each split ancestor's
                // rect: the broken inline's reported box spans its
                // pieces and the block between them.
                bool counts = fragment.SourceNodeId == nodeId
                    || (fragment.SplitUnionFor is { } splitTargets && ContainsId(splitTargets, nodeId));
                if (!counts) continue;
                var box = fragment.BorderBox;
                left = Math.Min(left, box.X); top = Math.Min(top, box.Y);
                right = Math.Max(right, box.X + box.Width); bottom = Math.Max(bottom, box.Y + box.Height);
            }
            return double.IsFinite(left) ? (left, top, right - left, bottom - top) : null;
        }

        private static bool ContainsId(IReadOnlyList<string> ids, string nodeId)
        {
            for (int i = 0; i < ids.Count; i++) if (ids[i] == nodeId) return true;
            return false;
        }

        public (double X, double Y, double Width, double Height)? GetTransformedBorderBoxRect(string nodeId)
        {
            EnsureComplete();
            if (ActiveLayout() is not { } layout) return null;
            var transforms = context.Committed?.Transforms;
            double left = double.PositiveInfinity, top = double.PositiveInfinity;
            double right = double.NegativeInfinity, bottom = double.NegativeInfinity;
            foreach (var fragment in layout.Fragments)
            {
                if (fragment.SourceNodeId is not { } ownId) continue;
                // List markers are not part of the border box:
                // Chrome's getBoundingClientRect excludes them, so
                // marker fragments stay out of the union (the same
                // rule the compare's client boxes use).
                if (fragment.MarkerText is not null || fragment.MarkerGlyph != ListMarkerGlyph.None) continue;
                bool counts = ownId == nodeId
                    || (fragment.SplitUnionFor is { } splitTargets && ContainsId(splitTargets, nodeId));
                if (!counts) continue;
                var box = fragment.BorderBox;
                // Each fragment maps through the measured node's
                // own matrix (its own, or the split ancestor's),
                // exactly as the compare's client boxes do.
                double cl = box.X, ct = box.Y, cr = box.X + box.Width, cb = box.Y + box.Height;
                if (transforms is not null && transforms.TryGetValue(nodeId, out var matrix))
                {
                    var mapped = matrix.MapRect(new SKRect((float)box.X, (float)box.Y, (float)(box.X + box.Width), (float)(box.Y + box.Height)));
                    cl = mapped.Left; ct = mapped.Top; cr = mapped.Right; cb = mapped.Bottom;
                }
                left = Math.Min(left, cl); top = Math.Min(top, ct);
                right = Math.Max(right, cr); bottom = Math.Max(bottom, cb);
            }
            return double.IsFinite(left) ? (left, top, right - left, bottom - top) : null;
        }

        public (double X, double Y, double Width, double Height) GetViewportRect()
        {
            var (x, y) = view.ScrollOffset;
            return (x, y,
                view.LastViewportWidth > 0 ? view.LastViewportWidth : 1024,
                view.LastViewportHeight > 0 ? view.LastViewportHeight : 768);
        }

        /// <summary>SVG-internal geometry comes from the paint layer's
        /// geometry service (GEOMETRY-CONTRACT class 2), never from
        /// fragments: an element answers only when it is, or lives
        /// inside, an &lt;svg&gt;.</summary>
        public (double X, double Y, double Width, double Height)? GetSvgBBox(string nodeId)
        {
            if (context.Document is not { } document || context.Styles is not { } styles) return null;
            var node = document.Descendants(document.DocumentNode).FirstOrDefault(n => n.Id == nodeId);
            if (node is null) return null;
            for (var n = node; n is not null; n = n.Parent)
                if ((n.Name?.ToLowerInvariant() ?? "") == "svg")
                    return SvgGeometry.LocalBBox(node, document, styles);
            return null;
        }
    }

    /// <summary>The animation bridge script reads computed styles and
    /// animations through: the current snapshot's animated values and
    /// the page animation state's live records.</summary>
    /// <summary>Fires (and clears) the context's pending
    /// animation-frame callback. The presentation pulse: called
    /// from the layout path at every animation sampling, and
    /// directly by checks through PulseAnimationFrame.</summary>
    private static void PulseFrameCallback(PageContext context)
    {
        var callback = context.FrameCallback;
        context.FrameCallback = null;
        callback?.Invoke();
    }

    /// <summary>Drives one animation frame for the current page
    /// (the headless/capture driving hook for the presentation
    /// pulse; production frames pulse through the layout path).</summary>
    internal void PulseAnimationFrame()
    {
        if (current is { } context) PulseFrameCallback(context);
    }

    /// <summary>The live frame pump switch. Default off: serve,
    /// headless capture, and production Checks runs keep
    /// explicit/harness driving (pulses, settle, manual clock) so
    /// captures stay deterministic. The interactive shell turns it
    /// on; only then does PumpAnimationFrame do work. The §383/§384
    /// harness pages enable it on their own views to pin the live
    /// composition; no other section may.</summary>
    public bool LiveFramePumpEnabled { get; set; }

    /// <summary>Cheap pending-work query for the live driver: a
    /// queued rAF callback, live animation records, completion
    /// events owed from the last sample pass, or cascade inputs
    /// newer than the last laid-out pass (an unreconciled style
    /// change that may birth a transition — see
    /// FrameReconcileNeeded). Over-approximates
    /// (finished-but-filling records keep HasRunning true); the
    /// turn itself reports exact idleness by returning 0 with a
    /// stable overlay, and the shell stops the cadence then.</summary>
    public bool HasPendingFrameWork
    {
        get
        {
            var context = current;
            if (context is null || context.IsDisposed) return false;
            if (context.FrameCallback is not null
                || context.Animations.HasRunning
                || context.Animations.HasOwedCompletionEvents) return true;
            return FrameReconcileNeeded(context);
        }
    }

    /// <summary>Whether the cascade inputs moved since the last
    /// laid-out pass (style/image/frame revisions, or any connected
    /// document mutation): a pump turn must re-run the reconcile so
    /// a frame-delivered style change births its transition
    /// records. Paint-only writes count — an opacity-only change
    /// births an opacity transition. Layout-cleanliness is NOT
    /// required here (contrast LayoutEpochClean, which lets paint
    /// skip boxes): the question is whether Update must run, not
    /// whether boxes moved. A page that never laid out answers
    /// false: the pipeline owns first layout, and a queued rAF or
    /// record already reports pending through the other
    /// disjuncts.</summary>
    private bool FrameReconcileNeeded(PageContext context)
    {
        if (context.Layout is null || context.Document is not { } document) return false;
        if (context.StyleRevision != context.LaidOutStyleRevision) return true;
        if (context.ImageRevision != context.LaidOutImageRevision) return true;
        if (context.FrameRevision != context.LaidOutFrameRevision) return true;
        return document.LayoutEpoch != context.LaidOutLayoutEpoch;
    }

    /// <summary>Reconciles the cascade inside a live frame turn (the
    /// paint path's own operation, at the last requested viewport),
    /// so frame-delivered style changes birth their transition
    /// records under the shell cadence alone. Never blocks: when a
    /// gate is held elsewhere the dirt persists and the next turn
    /// retries (HasPendingFrameWork stays true meanwhile). Returns
    /// whether animation records changed (born, retargeted, or
    /// retired) — a pure re-cascade with no record change is not
    /// work.</summary>
    private bool TryFrameReconcile(PageContext context)
    {
        if (!FrameReconcileNeeded(context)) return false;
        var mutationBefore = context.Animations.MutationVersion;
        if (context.JsEngine?.SyncRoot is { } sync)
        {
            if (!Monitor.TryEnter(sync, 0)) return false;
            try
            {
                if (!Monitor.TryEnter(context.LayoutGate, 0)) return false;
                try
                {
                    var (vw, vh) = RequestedViewport();
                    RelayoutCore(context, vw, vh, ungated: false, refreshCommittedAnimation: true);
                }
                finally { Monitor.Exit(context.LayoutGate); }
            }
            finally { Monitor.Exit(sync); }
        }
        else
        {
            if (!Monitor.TryEnter(context.LayoutGate, 0)) return false;
            try
            {
                var (vw, vh) = RequestedViewport();
                RelayoutCore(context, vw, vh, ungated: true, refreshCommittedAnimation: true);
            }
            finally { Monitor.Exit(context.LayoutGate); }
        }
        return context.Animations.MutationVersion != mutationBefore;
    }

    /// <summary>One live animation-frame turn (interactive shell
    /// only; gated by LiveFramePumpEnabled). Fires a pending rAF,
    /// reconciles the cascade when its inputs moved (so a
    /// frame-delivered style change births its transition records
    /// here instead of waiting on a paint relayout), resamples the
    /// animation state at the animation clock, drains newly
    /// finished transitions/animations into posted DOM completion
    /// events, and reports work: rAF delivered, records changed by
    /// the reconcile, completions posted, or the overlay moved at
    /// all (paint-only included — opacity-only advances must
    /// repaint). Returns 0 when nothing changed; the shell stops
    /// the cadence on a quiet turn. Completion dispatches are
    /// posted, never run inline, so a turn cannot reenter
    /// script.</summary>
    public int PumpAnimationFrame()
    {
        if (!LiveFramePumpEnabled) return 0;
        var context = current;
        if (context is null || context.IsDisposed) return 0;
        int work = 0;
        bool hadFrame = context.FrameCallback is not null;
        PulseFrameIfRequested(context);
        if (hadFrame && context.FrameCallback is null) work++;
        if (TryFrameReconcile(context)) work++;
        var before = context.Animations.SampledOverlay;
        var fresh = context.Animations.Resample(AnimationNow);
        if (OverlayGeometryDiffers(before, fresh, includePaintOnly: true)) work++;
        var owed = context.Animations.TakeFinishedAnimationEvents();
        if (owed.Count > 0)
        {
            var bindings = context.JsEngine?.BoundBindings;
            if (bindings is not null)
            {
                foreach (var e in owed)
                {
                    var node = NodeOf(context, e.NodeId);
                    if (node is null) continue;
                    if (e.Type == "transitionend") bindings.PostTransitionEnd(node, e.NameOrProperty, e.ElapsedSeconds);
                    else bindings.PostAnimationEnd(node, e.NameOrProperty, e.ElapsedSeconds);
                    work++;
                }
            }
        }
        return work;
    }

    /// <summary>The presentation pulse, turned by the task pump:
    /// when the page has requested an animation frame (the bindings
    /// hold a one-shot frame callback on the context), a pump turn
    /// fires it - the pulse only POSTS the callback delivery to the
    /// page scheduler, so delivery itself remains a page task on
    /// the execution owner. Before this, the pulse fired only from
    /// inside a layout run (and from explicit host pulses): a page
    /// whose document was clean - no layout invalidation, no
    /// resources in flight - never received frames at all in
    /// headless operation, so frame-scheduled work (the kevlar
    /// app's post-boot initialization is the measured case) starved
    /// while timers and observers ran normally. The pulse rides the
    /// host's existing pump cadence (the settle loop, the shell
    /// timer); it creates no new clock, and the one-shot slot makes
    /// pump pulses and layout pulses compose without double
    /// delivery. (YouTube parity programme, kevlar construction
    /// diagnosis.)</summary>
    private void PulseFrameIfRequested(PageContext context)
    {
        if (context.FrameCallback is not null && ReferenceEquals(current, context) && !context.IsDisposed)
            PulseFrameCallback(context);
    }

    private sealed class ImageBridge(BrowserPageView view, PageContext context) : IImageBridge
    {
        public ImageState? GetImageState(string nodeId)
        {
            lock (context.ResourceGate)
            {
                if (context.IsDisposed) return null;
                var has = context.Images.ContainsKey(nodeId);
                var settled = has || context.ImageSettled.Contains(nodeId);
                if (!settled) return null;
                context.Images.TryGetValue(nodeId, out var image);
                context.ImageSizes.TryGetValue(nodeId, out var size);
                context.ImageSources.TryGetValue(nodeId, out var source);
                return new ImageState(image is not null, settled, (int)size.Width, (int)size.Height, source);
            }
        }
    }

    private sealed class AnimationBridge(BrowserPageView view, PageContext context) : IAnimationBridge
    {
        public double NowMilliseconds => view.AnimationNow.TotalMilliseconds;

        public void RequestFrame(Action callback) => context.FrameCallback = callback;

        public int? GetComputedPropertyCount(string nodeId) => view.GetComputedPropertyCountFor(context, nodeId);

        public string? GetComputedProperty(string nodeId, string property)
        {
            // A boundary script reads the importing context, which is
            // never current mid-import: fence its frontier styles
            // exactly like a geometry read, so getComputedStyle
            // observes the frontier instead of a null snapshot. Once
            // published, Layout exists and the fence is a no-op, so
            // post-publish reads behave exactly as before.
            if (!ReferenceEquals(view.current, context) && context.Layout is null)
                view.EnsureFrontierLayout(context);
            return view.GetAnimatedPropertyFor(context, nodeId, property);
        }

        public IReadOnlyList<AnimationSnapshot> GetAnimations(string? nodeId, bool subtree) =>
            view.GetPageAnimations(nodeId, subtree);

        public bool PauseAnimation(string animationId) => view.PausePageAnimation(animationId);

        public bool PlayAnimation(string animationId) => view.PlayPageAnimation(animationId);

        public bool GetAnimationPending(string animationId) => view.GetPageAnimationPending(animationId);

        public bool CancelAnimation(string animationId) => view.CancelPageAnimation(animationId);

        public bool SetAnimationCurrentTime(string animationId, double milliseconds) =>
            view.SeekPageAnimation(animationId, milliseconds);

        public string CreateScriptAnimation(ScriptAnimationData data) => view.CreateScriptPageAnimation(data);

        public bool UpdateScriptTiming(string animationId, ScriptTimingData timing, out string? error) =>
            view.UpdateScriptPageTiming(animationId, timing, out error);

        public bool SetScriptKeyframes(string animationId, List<ScriptKeyframeData> keyframes, out string? error) =>
            view.SetScriptPageKeyframes(animationId, keyframes, out error);

        public bool SetScriptEffect(string animationId, ScriptEffectData effect, out string? error) =>
            view.SetScriptPageEffect(animationId, effect, out error);

        public IReadOnlyList<ScriptKeyframeSnapshot> GetScriptKeyframes(string animationId) =>
            view.GetScriptPageKeyframes(animationId);

        public ScriptTimingSnapshot? GetScriptTiming(string animationId) => view.GetScriptPageTiming(animationId);

        public ComputedTimingSnapshot? GetComputedScriptTiming(string animationId) =>
            view.GetComputedScriptPageTiming(animationId);

        public bool SetScriptPlaybackRate(string animationId, double rate) => view.SetScriptPageRate(animationId, rate);

        public bool SetScriptStartTime(string animationId, double startTimeMs) =>
            view.SetScriptPageStartTime(animationId, startTimeMs);

        public double? GetScriptStartTime(string animationId) => view.GetScriptPageStartTime(animationId);

        public bool SetScriptTarget(string animationId, string? nodeId, bool hasEffect) =>
            view.SetScriptPageTarget(animationId, nodeId, hasEffect);

        public bool SetScriptTimeline(string animationId, double originMs, bool nullTimeline) =>
            view.SetScriptPageTimeline(animationId, originMs, nullTimeline);

        public bool SetScriptPersisted(string animationId) => view.SetScriptPagePersisted(animationId);

        public bool SetScriptId(string animationId, string scriptId) => view.SetScriptPageId(animationId, scriptId);

        public bool FinishScriptAnimation(string animationId, out string? error) =>
            view.FinishScriptPageAnimation(animationId, out error);

        public bool FinishCssAnimation(string animationId, out string? error) =>
            view.FinishCssPageAnimation(animationId, out error);

        public bool CommitCssAnimationStyles(string animationId) =>
            view.CommitCssPageAnimationStyles(animationId);

        public IAnimationBridge.CssEffectSnapshot? GetCssEffect(string animationId) =>
            view.GetCssPageEffect(animationId);

        public (string Id, long Generation)? CssRecordIdentity(string animationId) =>
            view.GetCssPageRecordIdentity(animationId);

        public bool SetCssEffect(string animationId, List<ScriptKeyframeData> keyframes, ScriptTimingData timing, out string? error) =>
            view.SetCssPageEffect(animationId, keyframes, timing, out error);

        public bool ClearCssEffect(string animationId) => view.ClearCssPageEffect(animationId);

        public bool SetCssEffectTarget(string animationId, string? nodeId) =>
            view.SetCssPageEffectTarget(animationId, nodeId);

        public ComputedTimingSnapshot? GetComputedCssTiming(string animationId) =>
            view.GetComputedCssPageTiming(animationId);

        public IReadOnlyList<ScriptKeyframeSnapshot> ResolveKeyframes(List<ScriptKeyframeData> keyframes) =>
            view.ResolvePageKeyframes(keyframes);

        public double GetGroupAutoDurationMs(ScriptEffectData effect) =>
            view.GetGroupPageAutoMs(effect);

        public bool ReverseScriptAnimation(string animationId) => view.ReverseScriptPageAnimation(animationId);

        public bool CommitScriptAnimationStyles(string animationId) =>
            view.CommitScriptPageAnimationStyles(animationId);
    }

    /// <summary>Evaluates a script in the current page's engine (debug
    /// tooling). Returns the result's managed form, like IJsEngine.Evaluate.</summary>
    public object? Evaluate(string script)
    {
        var context = current ?? throw new InvalidOperationException("No page is loaded.");
        var document = context.Document ?? throw new InvalidOperationException("No page is loaded.");
        if (!JavaScriptCoreEngine.IsAvailable) throw new NotSupportedException("JavaScriptCore is not present in this build.");
        return EnsureEngine(context, document).Evaluate(script);
    }

    // ---- Layout, paint, interaction (published context only) ----

    /// <summary>Runs the pipeline if the document, width or height changed since
    /// the last layout. Returns the current layout, or null when no page is loaded.</summary>
    /// <summary>Disablement is resolved against the live document at
    /// every read point: a control's own disabled attribute, or the
    /// fieldset rule (an ancestor fieldset's disabled attribute, with
    /// the first-legend exception — ControlDisablement). Toggling a
    /// fieldset's attribute or moving a legend therefore takes
    /// effect everywhere state is consumed (focus, activation,
    /// validation, submission, painting) with no bookkeeping at the
    /// mutation sites.</summary>
    private static void RefreshDisabledStates(PageContext context, BrowserDocument document)
    {
        if (context.Controls.Count == 0) return;
        var byId = new Dictionary<string, BrowserDocument.Node>();
        foreach (var node in document.Descendants(document.DocumentNode)) byId[node.Id] = node;
        foreach (var state in context.Controls.Values)
            if (byId.TryGetValue(state.NodeId, out var node))
                state.Disabled = ControlDisablement.IsDisabled(node);
    }

    // ---- Latest-wins viewport requests: REMOVED (scrolling
    // programme, Report 4). Report 3 implemented consumption of the
    // newest noted paint viewport at layout entry; the drag
    // experiments showed the platform already coalesces queued
    // paints to first+final sizes, and the Report-4 gate-hold-
    // release experiment showed the substitution path engaging
    // (2 substitutions) yet producing MORE post-hold layouts than
    // the pre-latest-wins build (4 vs 3) at identical convergence.
    // No measurable benefit on any producer the rig can generate;
    // removed per the advisor's disposition, null result preserved
    // in the programme record.

    /// <summary>Relayout at the given width keeping the current viewport
    /// height (or 768 when no viewport was ever set). A width-only
    /// relayout must not reset the height to the 768 default: on a page
    /// laid out at another height that shrink is a media-changed full
    /// re-cascade (observed: a settled 1280x800 WHATWG capture paid a
    /// second ~95 s full pass at 1280x768 from RecordPictureCore).
    /// Callers that mean an explicit size keep using Relayout.</summary>
    public LayoutResult? RelayoutPreserveHeight(double viewportWidth, bool refreshCommittedAnimation = false)
        => Relayout(viewportWidth, LastViewportHeight > 0 ? LastViewportHeight : 768, refreshCommittedAnimation);

    public LayoutResult? Relayout(double viewportWidth, double viewportHeight = 768, bool refreshCommittedAnimation = false)
    {
        SetViewport(viewportWidth, viewportHeight);
        // Layout ownership (scrolling programme, Report 7, WS1).
        // Two serializers, two distinct jobs, always taken in this
        // order:
        //   1. The engine gate, when the context has an engine:
        //      layout reads the live document and styles; scripts
        //      mutate both under this gate, so a layout holds it to
        //      never enumerate a collection mid-mutation (observed
        //      live on slashdot.org: a paint-time relayout racing
        //      the script stage corrupted a child list and latched
        //      the surface).
        //   2. The context's own LayoutGate: the per-context layout
        //      serializer. It exists from the context's
        //      construction - crucially, also in the window between
        //      publication and engine creation, and for scriptless
        //      pages, where serializer 1 does not exist at all.
        //      Before Report 7 that window is where two layouts of
        //      one page interleaved and corrupted the control-state
        //      dictionary (the Report 6 lifecycle defect).
        // The context is captured ONCE: the layout below is of this
        // context, under this context's gates, whatever navigation
        // does meanwhile. Before Report 7 the gate was resolved from
        // the view's mutable current at entry and the context
        // re-resolved inside the operation, so a caller could lay
        // out one page while holding another page's gate - or none.
        var context = current;
        if (context is null) return null;
        if (context.JsEngine?.SyncRoot is { } sync)
        {
            if (WheelTrace.Enabled)
            {
                var waitWatch = System.Diagnostics.Stopwatch.StartNew();
                lock (sync)
                {
                    var waited = waitWatch.ElapsedMilliseconds;
                    var result = RelayoutLocked(context, viewportWidth, viewportHeight, engineGateHeld: true, refreshCommittedAnimation: refreshCommittedAnimation);
                    WheelTrace.Log($"relayout gateWait={waited}ms total={waitWatch.ElapsedMilliseconds}ms");
                    return result;
                }
            }
            lock (sync) return RelayoutLocked(context, viewportWidth, viewportHeight, engineGateHeld: true, refreshCommittedAnimation: refreshCommittedAnimation);
        }
        return RelayoutLocked(context, viewportWidth, viewportHeight, engineGateHeld: false, refreshCommittedAnimation: refreshCommittedAnimation);
    }

    /// <summary>Runs the layout operation under the context's
    /// LayoutGate. The single funnel every blocking layout path uses
    /// (Relayout above; the paint path's TryPaintRelayout performs
    /// the same discipline with TryEnter semantics instead).</summary>
    private LayoutResult? RelayoutLocked(PageContext context, double viewportWidth, double viewportHeight, bool engineGateHeld, bool refreshCommittedAnimation = false)
    {
        lock (context.LayoutGate) return RelayoutCore(context, viewportWidth, viewportHeight, ungated: !engineGateHeld, refreshCommittedAnimation: refreshCommittedAnimation);
    }

    // This is a proof gate, not a list of features that layout supports.
    // A prefix must not be published when later boxes can alter its pixels.
    public static int PrefixMinimumBytes = 65536;
    private static string? PrefixBailReason(BrowserDocument document, GeneratedBoxes boxes, IReadOnlyDictionary<string, ComputedStyle> styles,
        out Dictionary<string, string> regionBails)
    {
        regionBails = new Dictionary<string, string>(StringComparer.Ordinal);
        // Generated-content diagnostics have an origin. Fence its containing
        // formatting block, including everything before the stop boundary;
        // never infer a location for any other diagnostic. Inline content is
        // consumed as a run, so fence an enclosing box entered by LayoutBox.
        var scopedSources = boxes.ScopedDiagnosticSources;
        if (boxes.Diagnostics.Count != (scopedSources?.Count ?? 0)) return "box-diagnostics";
        if (scopedSources is { Count: > 0 })
        {
            var sources = scopedSources.ToHashSet(StringComparer.Ordinal);
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var sourceBox in boxes.All)
            {
                if (sourceBox.Value.SourceNodeId is not { } id || !sources.Contains(id)) continue;
                found.Add(id);
                var block = sourceBox;
                while (block is not null && block.Value.Kind is not (BoxKind.Block or BoxKind.InlineBlock or BoxKind.Flex or BoxKind.Grid or BoxKind.Table))
                    block = block.Parent;
                if (block is null) return "box-diagnostics";
                regionBails[block.Id] = "generated-content";
            }
            if (found.Count != sources.Count) return "box-diagnostics";
        }
        if (CssVisualEffects.UsesEffects(styles)) return "visual-effects";
        if (!OverflowClip.OnlyEmptyRules(document, boxes, styles)) return "overflow-clipping";
        // An omitted box can cast a shadow back into the viewport.
        if (FragmentPainter.ComputeShadowNodes(styles).Count != 0) return "box-shadow";
        foreach (var box in boxes.All)
        {
            if (box.Value.Kind is BoxKind.Flex or BoxKind.Grid) regionBails[box.Id] = "flex-or-grid";
            if (box.Value.Kind is BoxKind.Table or BoxKind.TableRowGroup or BoxKind.TableRow or BoxKind.TableCell
                or BoxKind.TableColumnGroup or BoxKind.TableColumn or BoxKind.TableCaption) regionBails[box.Id] = "table";
            if (box.Value.SourceNodeId is not { } id || !styles.TryGetValue(id, out var style)) continue;
            static bool IsSet(ComputedStyle s, string name, params string[] defaults)
            {
                var value = s.Get(name)?.Trim();
                return !string.IsNullOrEmpty(value) && !defaults.Contains(value, StringComparer.OrdinalIgnoreCase);
            }
            if (IsSet(style, "float", "none")) return "float";
            if (IsSet(style, "position", "static")) return "positioned";
            if (IsSet(style, "outline", "none") || IsSet(style, "outline-style", "none")) return "outline";
            if (IsSet(style, "transform", "none") || IsSet(style, "translate", "none")
                || IsSet(style, "rotate", "none") || IsSet(style, "scale", "none")) return "transform";
            if (IsSet(style, "column-count", "auto") || IsSet(style, "column-width", "auto")
                || IsSet(style, "columns", "auto")) regionBails[box.Id] = "multicol";
            if (IsSet(style, "break-before", "auto") || IsSet(style, "break-after", "auto")
                || IsSet(style, "break-inside", "auto") || IsSet(style, "page-break-before", "auto")
                || IsSet(style, "page-break-after", "auto") || IsSet(style, "page-break-inside", "auto")) regionBails[box.Id] = "fragmentation";
            if (IsSet(style, "background-image", "none") || IsSet(style, "border-radius", "0", "0px")
                || IsSet(style, "border-top-left-radius", "0", "0px") || IsSet(style, "border-top-right-radius", "0", "0px")
                || IsSet(style, "border-bottom-left-radius", "0", "0px") || IsSet(style, "border-bottom-right-radius", "0", "0px"))
                regionBails[box.Id] = "size-dependent-paint";
            // Section 284 initials are the unset default: an unspecified
            // transition-property computes to its spec initial "all" (main
            // section 219 pins it), which must not read as specified. A
            // specified transition still bails: any non-none shorthand,
            // or an active longhand duration even when property is the initial all.
            if (IsSet(style, "animation-name", "none") || IsSet(style, "animation", "none")
                || IsSet(style, "transition-property", "none", "all") || IsSet(style, "transition", "none")
                || IsSet(style, "transition-duration", "0s", "0ms")) return "animation";
            foreach (var name in new[] { "margin", "margin-top", "margin-bottom", "margin-block", "margin-block-start", "margin-block-end" })
            {
                var value = style.Get(name);
                if (value is not null && (value.Contains('-') || value.Contains("calc(", StringComparison.OrdinalIgnoreCase)))
                    return "unprovable-margin";
            }
        }
        return null;
    }

    /// <summary>The layout operation itself. The caller holds the
    /// context's LayoutGate (and the engine gate too, when the
    /// context has an engine and the caller took it) - see Relayout,
    /// RelayoutLocked and TryPaintRelayout, the only callers.
    /// Everything is computed into locals and published at one point
    /// near the end; a failure anywhere before that point publishes
    /// nothing. `ungated` records that the caller does NOT hold the
    /// engine gate, so the tail notification must use the
    /// non-blocking post (a caller holding no engine gate must never
    /// block on one while holding the LayoutGate).</summary>
    /// <summary>Properties that never move layout boxes: a resampled
    /// animation overlay differing from the laid-out one ONLY in
    /// these leaves every box identical, and so does a style
    /// attribute whose changed declarations are all in this set --
    /// so the committed layout stays current without a recompute
    /// (T1b-i quantization). Deliberately tight: anything that can
    /// shift boxes, create a containing block, or skip layout
    /// (filter, perspective, contain, content-visibility, overflow,
    /// font/text metrics, geometry shorthands) is absent and always
    /// recomputes. Pinned by Checks section 335a.</summary>
    private static readonly HashSet<string> PaintOnlyProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "opacity", "transform", "translate", "rotate", "scale",
        "color", "background-color", "background-position", "background-size", "background-clip",
        "background-origin", "background-attachment", "background-repeat", "background-blend-mode",
        "background",
        "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "border-block-start-color", "border-block-end-color", "border-inline-start-color", "border-inline-end-color",
        "outline-color", "outline-style", "outline-width", "outline-offset", "outline",
        "text-decoration-color", "text-decoration-line", "text-decoration-style", "text-decoration-thickness",
        "text-underline-offset", "text-decoration",
        "caret-color", "accent-color",
        "fill", "stroke", "stop-color", "stop-opacity", "flood-color", "flood-opacity", "lighting-color",
        "clip-rule", "visibility", "z-index", "cursor", "pointer-events",
        "mix-blend-mode", "isolation", "will-change", "text-shadow", "box-shadow",
        "transition", "animation",
    };

    /// <summary>Whether the animation state genuinely invalidates the
    /// committed layout: records changed outside the style pipeline
    /// (script API calls, retirements), or the clock moved AND the
    /// resampled overlay differs geometrically from the laid-out one.
    /// A merely advancing clock over paint-only animations answers
    /// false -- the overlay is resampled (so script readers stay
    /// fresh) but no cascade runs. Misses are always safe (a full
    /// pass); only provably box-neutral advances hit.</summary>
    private bool AnimationInvalidates(PageContext context)
    {
        if (context.LaidOutAnimationMutationVersion != context.Animations.MutationVersion) return true;
        if (context.LaidOutAnimationTime == AnimationNow) return false;
        var fresh = context.Animations.Resample(AnimationNow);
        return OverlayGeometryDiffers(context.LaidOutAnimationOverlay, fresh);
    }

    private static bool OverlayGeometryDiffers(
        Dictionary<string, Dictionary<string, string>>? laid,
        Dictionary<string, Dictionary<string, string>> fresh,
        bool includePaintOnly = false)
    {
        if (laid is null) return fresh.Count != 0;
        foreach (var (nodeId, props) in fresh)
        {
            laid.TryGetValue(nodeId, out var oldProps);
            foreach (var (property, value) in props)
            {
                if (!includePaintOnly && PaintOnlyProperties.Contains(property)) continue;
                if (oldProps is null || !oldProps.TryGetValue(property, out var old) || old != value) return true;
            }
        }
        foreach (var (nodeId, props) in laid)
        {
            if (!fresh.TryGetValue(nodeId, out var newProps)) newProps = null;
            foreach (var (property, value) in props)
            {
                if (!includePaintOnly && PaintOnlyProperties.Contains(property)) continue;
                if (newProps is null || !newProps.TryGetValue(property, out var freshValue) || freshValue != value) return true;
            }
        }
        return false;
    }

    /// <summary>Re-derives the paint generation on the cache-hit path
    /// (Tier B): a paint-only style write re-cascades, a bare clock
    /// advance re-samples the animation state
    /// against the laid-out base styles (no boxes, no geometry) and,
    /// when the overlay differs at all — including paint-only
    /// properties the layout quantizer skips — rebuilds the
    /// committed styles, transforms, and effects plan in place.
    /// Without this, a cache-hit paint after an animation-only
    /// advance paints the stale committed generation (frozen
    /// animation frames, 314): the layout is current so nothing
    /// re-runs, but the sampled values the painter consumes never
    /// move. A paint-only style write takes the same path with a
    /// fresh cascade (the cached base predates the write, 311).</summary>
    private void RefreshCommittedPaint(PageContext context, BrowserDocument document,
        double viewportWidth, double viewportHeight, InteractionState interaction, bool forPaint)
    {
        if (context.Layout is not { } layout) return;
        if (context.Committed is not { } committed || !ReferenceEquals(committed.Layout, layout)) return;
        var tierVersion = document.Version;
        var tierEpoch = document.LayoutEpoch;
        context.Animations.Resample(AnimationNow);
        if (PaintOnlyStyleWriteSince(context, document))
        {
            var sheets = new List<CssStylesheet> { CssStylesheet.CreateUserAgent() };
            sheets.AddRange(context.AuthorSheets);
            var mediaContext = new CssMediaContext(viewportWidth, viewportHeight);
            foreach (var adopted in context.AdoptedDocSheets)
            {
                if (adopted.Disabled) continue;
                if (!AdoptedMediaMatches(adopted.MediaQueries, mediaContext)) continue;
                sheets.Add(adopted.Sheet);
            }
            var (elements, pseudos) = Cascade.ComputeWithPseudos(document, sheets, mediaContext, interaction: interaction);
            if (Cascade.LastInlineDiagnostics is { Count: > 0 } inlineDrops)
                BrowserDebugLog.Log("style", $"cascade dropped {inlineDrops.Count} malformed inline declaration(s): {string.Join(" | ", inlineDrops.Take(5))}");
            var styles = new Dictionary<string, ComputedStyle>(elements, StringComparer.Ordinal);
            foreach (var (key, value) in pseudos) styles[key] = value;
            foreach (var shadowRoot in document.ShadowRoots)
            {
                var host = document.HostOf(shadowRoot);
                if (host is null || !styles.TryGetValue(host.Id, out var hostStyle)) continue;
                var shadowSheets = new List<CssStylesheet> { sheets[0] };
                foreach (var styleElement in shadowRoot.Children)
                {
                    if (styleElement.Kind != BrowserNodeKind.Element
                        || !string.Equals(styleElement.Name, "style", StringComparison.OrdinalIgnoreCase)) continue;
                    shadowSheets.Add(CssStylesheetParser.Parse(TextOf(styleElement), null, null, host.Id + "/shadow/" + styleElement.Id));
                }
                if (context.AdoptedShadowSheets.TryGetValue(shadowRoot.Id, out var adoptedShadow))
                {
                    foreach (var adopted in adoptedShadow)
                    {
                        if (adopted.Disabled) continue;
                        if (!AdoptedMediaMatches(adopted.MediaQueries, mediaContext)) continue;
                        shadowSheets.Add(adopted.Sheet);
                    }
                }
                var shadowStyles = Cascade.ComputeShadowSubtree(document, shadowSheets,
                    mediaContext, shadowRoot, hostStyle, interaction: interaction, outerStyles: styles);
                if (Cascade.LastScopeDetail is { } scopeDetail) BrowserDebugLog.Log("layout", $"{scopeDetail} gen={context.Generation}");
                foreach (var (id, shadowStyle) in shadowStyles) styles[id] = shadowStyle;
            }
            var overlay = context.Animations.Update(elements, AnimationNow);
            PublishRefreshedCommitted(context, document, layout, styles, overlay);
            context.LaidOutElementStyles = elements;
            context.LaidOutPseudoStyles = pseudos;
            context.LaidOutVersion = tierVersion;
            context.LaidOutLayoutEpoch = tierEpoch;
            return;
        }
        if (!forPaint) return;
        if (context.LaidOutElementStyles is not { } laidElements) return;
        if (context.LaidOutPseudoStyles is not { } laidPseudos) return;
        if (context.LaidOutAnimationTime == AnimationNow) return;
        var clockOverlay = context.Animations.Update(laidElements, AnimationNow);
        if (!OverlayGeometryDiffers(context.LaidOutAnimationOverlay, clockOverlay, includePaintOnly: true))
        {
            context.LaidOutAnimationTime = AnimationNow;
            context.LaidOutVersion = tierVersion;
            context.LaidOutLayoutEpoch = tierEpoch;
            return;
        }
        var clockStyles = new Dictionary<string, ComputedStyle>(laidElements, StringComparer.Ordinal);
        foreach (var (key, value) in laidPseudos) clockStyles[key] = value;
        foreach (var (nodeId, animated) in clockOverlay)
        {
            if (!clockStyles.TryGetValue(nodeId, out var baseStyle)) continue;
            var merged = baseStyle.ToEffectiveDictionary();
            foreach (var (property, value) in animated) merged[property] = value;
            clockStyles[nodeId] = new ComputedStyle(merged, baseStyle.MarginTopFromUserAgent, baseStyle.MarginBottomFromUserAgent);
        }
        PublishRefreshedCommitted(context, document, layout, clockStyles, clockOverlay);
        context.LaidOutVersion = tierVersion;
        context.LaidOutLayoutEpoch = tierEpoch;
    }

    /// <summary>Rebuilds the committed paint state from already-derived
    /// styles (Tier B publish tail): transforms, background, effects
    /// plan and captures, published as one bundle with the overlay
    /// and animation watermarks. Layout, revisions, and epoch
    /// watermarks stay with the caller.</summary>
    private void PublishRefreshedCommitted(PageContext context, BrowserDocument document,
        LayoutResult layout, Dictionary<string, ComputedStyle> styles, Dictionary<string, Dictionary<string, string>> overlay)
    {
        var transforms = CssTransform.ComposeMap(document, styles, layout);
        var background = PageBackgroundFor(context, styles);
        var legendGaps = SnapshotPaintEnabled ? FragmentPainter.ComputeLegendGaps(layout, document) : null;
        FragmentBandIndex? index = null;
        if (FragmentIndexEnabled && layout.Fragments.Count >= FragmentIndexMinFragments)
            index = FragmentBandIndex.Build(layout, styles, transforms, ShadowNodesFor(context, layout));
        var effects = CssVisualEffects.UsesEffects(styles)
            ? CssVisualEffects.BuildPlan(document, styles, layout, transforms)
            : null;
        var svg = CaptureSvgPictures(context, document, layout, styles);
        var decorations = FragmentPainter.CaptureTextDecorations(layout, document, styles);
        context.Styles = styles;
        context.Committed = new PageContext.CommittedState(layout, styles, transforms,
            background, legendGaps, index, effects, svg, decorations);
        context.LaidOutAnimationTime = AnimationNow;
        context.LaidOutAnimationMutationVersion = context.Animations.MutationVersion;
        context.LaidOutAnimationOverlay = overlay;
    }

    /// <summary>Whether the document's layout epoch moved for a
    /// layout-relevant reason since the committed layout was built.
    /// The engine bumps its epoch on every connected mutation, but
    /// three families leave every box identical: attribute writes in
    /// the data-*/aria-*/role/tabindex family no live selector
    /// names, writes that changed nothing (idempotent re-walks), and
    /// style writes whose changed declarations are all paint-only.
    /// Those pass through; everything else counts as dirty. Always
    /// safe toward a full pass.</summary>
    private bool LayoutEpochClean(PageContext context, BrowserDocument document)
    {
        if (context.LaidOutLayoutEpoch == document.LayoutEpoch) return true;
        var mutations = document.Mutations;
        for (var i = mutations.Count - 1; i >= 0; i--)
        {
            var mutation = mutations[i];
            if (mutation.Version <= context.LaidOutVersion) break;
            if (MutationAffectsLayout(context, document, mutation)) return false;
        }
        return true;
    }

    private bool MutationAffectsLayout(PageContext context, BrowserDocument document, BrowserMutation mutation) => mutation.Kind switch
    {
        "attribute" => AttributeWriteAffectsLayout(context, document, mutation),
        // Text (even whitespace-only) can move boxes; structural
        // kinds always can. Conservative: everything else counts.
        _ => true,
    };

    private bool AttributeWriteAffectsLayout(PageContext context, BrowserDocument document, BrowserMutation mutation)
    {
        var name = mutation.Attribute;
        if (string.IsNullOrEmpty(name)) return true;
        // A write that changed nothing (idempotent re-walks set the
        // same value again) leaves every box identical: the engine
        // records unconditionally, but the snapshot never saw a
        // different document. Single-threaded gate, so the current
        // value is exactly the post-write one.
        if (string.Equals(document.FindNodeById(mutation.NodeId)?.GetAttribute(name), mutation.OldValue, StringComparison.Ordinal)) return false;
        // A style write whose changed declarations are all
        // paint-only cannot move boxes either (same property set
        // the animation overlay uses).
        if (name.Equals("style", StringComparison.OrdinalIgnoreCase)
            && StyleDeclarationsOf(mutation.OldValue) is { } oldProps
            && StyleDeclarationsOf(document.FindNodeById(mutation.NodeId)?.GetAttribute(name)) is { } newProps
            && StyleDiffIsPaintOnly(oldProps, newProps)) return false;
        if (name.Equals("class", StringComparison.OrdinalIgnoreCase)
            || name.Equals("style", StringComparison.OrdinalIgnoreCase)
            || name.Equals("id", StringComparison.OrdinalIgnoreCase)) return true;
        if (!(name.StartsWith("data-", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("aria-", StringComparison.OrdinalIgnoreCase)
            || name.Equals("role", StringComparison.OrdinalIgnoreCase)
            || name.Equals("tabindex", StringComparison.OrdinalIgnoreCase))) return true;
        // Boring family, but a stylesheet selecting it by attribute
        // (e.g. [aria-hidden="true"] { display: none }) still owns
        // the style: relevant only then.
        return SelectorAttributeNames(context).Contains(name.ToLowerInvariant());
    }

    private static bool StyleDiffIsPaintOnly(
        Dictionary<string, string> oldProps, Dictionary<string, string> newProps)
    {
        foreach (var (property, value) in newProps)
        {
            if (PaintOnlyProperties.Contains(property)) continue;
            if (!oldProps.TryGetValue(property, out var old) || old != value) return false;
        }
        foreach (var (property, value) in oldProps)
        {
            if (PaintOnlyProperties.Contains(property)) continue;
            if (!newProps.TryGetValue(property, out var fresh) || fresh != value) return false;
        }
        return true;
    }

    /// <summary>Whether a banked mutation since the laid-out version
    /// changed style in a layout-clean way (a paint-only inline
    /// style write): the boxes are current, but the committed
    /// styles predate the write. No-op writes and style-irrelevant
    /// writes leave the styles identical and answer false.</summary>
    private static bool PaintOnlyStyleWriteSince(PageContext context, BrowserDocument document)
    {
        var mutations = document.Mutations;
        for (var i = mutations.Count - 1; i >= 0; i--)
        {
            var mutation = mutations[i];
            if (mutation.Version <= context.LaidOutVersion) break;
            if (!string.Equals(mutation.Kind, "attribute", StringComparison.Ordinal)) continue;
            var name = mutation.Attribute;
            if (string.IsNullOrEmpty(name) || !name.Equals("style", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(document.FindNodeById(mutation.NodeId)?.GetAttribute(name), mutation.OldValue, StringComparison.Ordinal)) continue;
            if (StyleDeclarationsOf(mutation.OldValue) is { } oldProps
                && StyleDeclarationsOf(document.FindNodeById(mutation.NodeId)?.GetAttribute(name)) is { } newProps
                && StyleDiffIsPaintOnly(oldProps, newProps)) return true;
        }
        return false;
    }

    private static Dictionary<string, string>? StyleDeclarationsOf(string? style)
    {
        if (style is null) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var depth = 0;
        var start = 0;
        for (var i = 0; i <= style.Length; i++)
        {
            var c = i < style.Length ? style[i] : ';';
            if (c == '(') depth++;
            else if (c == ')') depth--;
            if (depth < 0) return null;
            if ((c == ';' && depth == 0) || i == style.Length)
            {
                var decl = style.Substring(start, i - start).Trim();
                start = i + 1;
                if (decl.Length == 0) continue;
                var colon = decl.IndexOf(':');
                if (colon <= 0) return null;
                props[decl.Substring(0, colon).Trim().ToLowerInvariant()] = decl.Substring(colon + 1).Trim();
            }
        }
        return depth == 0 ? props : null;
    }

    private HashSet<string> SelectorAttributeNames(PageContext context)
    {
        if (context.SelectorAttributeNames is not null
            && context.SelectorAttributeCacheRevision == context.StyleRevision)
            return context.SelectorAttributeNames;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var text in context.AuthorSheetTexts) CollectAttributeSelectorNames(text, names);
        foreach (var adopted in context.AdoptedDocSheets)
            if (!adopted.Disabled) CollectAttributeSelectorNames(adopted.Text, names);
        foreach (var shadowSheets in context.AdoptedShadowSheets.Values)
            foreach (var adopted in shadowSheets)
                if (!adopted.Disabled) CollectAttributeSelectorNames(adopted.Text, names);
        context.SelectorAttributeNames = names;
        context.SelectorAttributeCacheRevision = context.StyleRevision;
        return names;
    }

    private static void CollectAttributeSelectorNames(string text, HashSet<string> into)
    {
        // Hand scan, not the selector parser: false positives (a [
        // in a comment or string) merely cost a pass, but a missed
        // real attribute selector would serve stale boxes. Covers
        // [name], [name op value], whitespace, and ns|name / *|name.
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '[') continue;
            var j = i + 1;
            while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
            if (j < text.Length && text[j] == '*'
                && j + 1 < text.Length && text[j + 1] == '|') j += 2;
            var k = j;
            while (k < text.Length
                && (char.IsLetterOrDigit(text[k]) || text[k] == '_' || text[k] == '-')) k++;
            if (k < text.Length && text[k] == '|' && k + 1 < text.Length && text[k + 1] != '=')
            {
                j = k + 1;
                while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
                k = j;
                while (k < text.Length
                    && (char.IsLetterOrDigit(text[k]) || text[k] == '_' || text[k] == '-')) k++;
            }
            if (k > j) into.Add(text.Substring(j, k - j).ToLowerInvariant());
        }
    }

    private LayoutResult? RelayoutCore(PageContext context, double viewportWidth, double viewportHeight = 768, bool ungated = false, bool prefixOnly = false, bool importing = false, bool storeFrontier = false, bool pulseFrame = true, bool refreshCommittedAnimation = false)
    {
        var rcWatch = WheelTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        WheelTrace.Log($"relayoutcore enter gen={context?.Generation} width={viewportWidth:F0}");
        if (context?.Document is not { } document) return null;
        if (prefixOnly && context.SourceByteLength < PrefixMinimumBytes)
        {
            BrowserDebugLog.Log("layout", $"prefix bail-up-front gen={context.Generation} reason=below-threshold bytes={context.SourceByteLength} threshold={PrefixMinimumBytes}");
            return null;
        }
        if (prefixOnly && context.Animations.HasRunning)
        {
            BrowserDebugLog.Log("layout", $"prefix bail-up-front gen={context.Generation} reason=running-animation");
            return null;
        }
        if (prefixOnly && (Math.Abs(scrollX) >= 0.5 || Math.Abs(scrollY) >= 0.5))
        {
            BrowserDebugLog.Log("layout", $"prefix bail-up-front gen={context.Generation} reason=scroll-offset");
            return null;
        }
        // Live animations and transitions advance with the page's
        // animation clock, not the document: the revision moves only
        // when the state genuinely invalidates the snapshot (record
        // changes, or a geometrically different overlay). A merely
        // advancing clock over paint-only animations keeps the
        // committed layout current -- the early return below then
        // serves repeated geometry reads without recomputing
        // (T1b-i: a DCL measurement sweep otherwise pays a full
        // cascade per read and never finishes the load).
        if (context.Animations.HasRunning && AnimationInvalidates(context)) context.AnimationRevision++;
        RefreshDisabledStates(context, document);
        // Dynamic pseudo-classes answer from the live interaction
        // snapshot; a change to it (hover moved, press started or
        // ended, focus moved, fragment changed) re-runs the cascade
        // even though the document itself is untouched.
        var interaction = new InteractionState(context.HoveredNodeId, context.FocusedControlId, context.ActiveNodeId,
            context.Uri is { Fragment.Length: > 1 } uri ? Uri.UnescapeDataString(uri.Fragment[1..]) : null,
            LiveCheckedIdsOf(context, document));
        bool parentCurrent = context.Layout is not null && LayoutEpochClean(context, document)
            && context.LaidOutStyleRevision == context.StyleRevision && context.LaidOutImageRevision == context.ImageRevision
            && context.LaidOutAnimationRevision == context.AnimationRevision
            && Math.Abs(context.LaidOutWidth - viewportWidth) < 0.5 && Math.Abs(context.LaidOutHeight - viewportHeight) < 0.5
            && context.LaidOutInteraction == interaction;
        if (parentCurrent)
        {
            int frameRevision;
            lock (context.ResourceGate) frameRevision = context.FrameRevision;
            if (context.LaidOutFrameRevision != frameRevision)
            {
                // Capture before enumerating: a child arriving during this work
                // must leave a revision mismatch for the next paint.
                var watch = System.Diagnostics.Stopwatch.StartNew();
                LayoutChildFrames(context, context.Layout!, onlyChanged: true);
                context.LaidOutFrameRevision = frameRevision;
                WheelTrace.Log($"relayout frame-only gen={context.Generation} frameRevision={frameRevision} ms={watch.ElapsedMilliseconds}");
            }
            else WheelTrace.Log("relayout cache-hit");
            // Tier B: the boxes are current, but the committed paint
            // generation may predate a paint-only change — a style
            // write whose diff is paint-only, or an advanced
            // animation clock. Re-derive the paint inputs without
            // boxes, geometry, or the layout hook, so paints and
            // style reads stay fresh while measurement sweeps keep
            // the free hit.
            RefreshCommittedPaint(context, document, viewportWidth, viewportHeight, interaction, refreshCommittedAnimation);
            return context.Layout;
        }
        if (WheelTrace.Enabled)
        {
            var reasons = new List<string>();
            if (context.Layout is null) reasons.Add("no-layout");
            if (context.LaidOutLayoutEpoch != document.LayoutEpoch) reasons.Add("layout-epoch");
            if (context.LaidOutStyleRevision != context.StyleRevision) reasons.Add("style-revision");
            if (context.LaidOutImageRevision != context.ImageRevision) reasons.Add("image-revision");
            if (context.LaidOutFrameRevision != context.FrameRevision) reasons.Add("frame-revision");
            if (context.LaidOutAnimationRevision != context.AnimationRevision) reasons.Add("animation-revision");
            if (Math.Abs(context.LaidOutWidth - viewportWidth) >= 0.5) reasons.Add("viewport-width");
            if (Math.Abs(context.LaidOutHeight - viewportHeight) >= 0.5) reasons.Add("viewport-height");
            if (context.LaidOutInteraction != interaction) reasons.Add("interaction");
            WheelTrace.Log($"relayout cache-miss gen={context.Generation} width={viewportWidth:F0} reasons={string.Join(",", reasons)}");
        }
        // (The Report-1 latest-wins stale-width path was removed in
        // Report 2: it never engaged — the size signal and the paints
        // share the same UI thread — and the snapshot design
        // supersedes its intent. See the programme record. The
        // animation-revision condition above is the animations
        // slice's guard, kept through the reconciliation: a running
        // animation must never be frozen by a cached layout.)
        // Capture the revisions this layout actually builds from,
        // BEFORE the work: an image accepted (or a style landing)
        // while this layout runs must not be recorded as laid out —
        // the boxes below never saw it, and recording the newer
        // revision would pin this stale geometry as current.
        var laidVersion = document.Version;
        var laidLayoutEpoch = document.LayoutEpoch;
        var laidStyleRevision = context.StyleRevision;
        var laidImageRevision = context.ImageRevision;
        var laidFrameRevision = context.FrameRevision;
        var laidAnimationRevision = context.AnimationRevision;
        if (prefixOnly)
        {
            var key = new PageContext.PrefixAttemptKey(laidLayoutEpoch, laidStyleRevision, laidImageRevision,
                laidFrameRevision, laidAnimationRevision, interaction, viewportWidth, viewportHeight);
            // Only a completed provisional memoizes its key: a bailed
            // attempt (currency, missing boundary) must not suppress
            // the retry once inputs settle. The write lives beside
            // the Provisional assignment below.
            if (context.PrefixAttempt == key) return null;
        }
        var sheets = new List<CssStylesheet> { CssStylesheet.CreateUserAgent() };
        sheets.AddRange(context.AuthorSheets);
        // 8.2: adopted document sheets join the cascade after the
        // document's own sheets, in adoption order (ED CSSOM-1 6.2);
        // disabled and media-mismatched sheets stay out.
        var mediaContext = new CssMediaContext(viewportWidth, viewportHeight);
        foreach (var adopted in context.AdoptedDocSheets)
        {
            if (adopted.Disabled) continue;
            if (!AdoptedMediaMatches(adopted.MediaQueries, mediaContext)) continue;
            sheets.Add(adopted.Sheet);
        }
        var layoutTrace = context.Trace.Start("Layout", context.TraceRoot);
        var layoutWatch = System.Diagnostics.Stopwatch.StartNew();
        context.NoteLayoutEntered();
        // The pass counter instruments full (non-importing) layouts:
        // frontier and prefix layouts run apart from Layout (§129
        // fence vocabulary) and must not read as relayout waste.
        // Production timing (NoteLayoutEntered) is unaffected.
        if (!importing) RelayoutEnteredHook?.Invoke(context.Generation);
        try
        {
        var cascadeTrace = context.Trace.Start("Resolve styles", layoutTrace);
        var probeStyleStart = ImportProbe.Enabled ? ImportProbe.Capture() : default;
        var (elementStyles, pseudoStyles) = Cascade.ComputeWithPseudos(document, sheets, mediaContext, interaction: interaction);
        if (Cascade.LastScopeDetail is { } docScopeDetail) BrowserDebugLog.Log("layout", $"{docScopeDetail} gen={context.Generation}");
        if (ImportProbe.Enabled) ImportProbe.Write(prefixOnly ? "cascade-prefix" : "cascade-full", probeStyleStart, ImportProbe.Capture());
        if (Cascade.LastInlineDiagnostics is { Count: > 0 } inlineDrops)
            BrowserDebugLog.Log("style", $"cascade dropped {inlineDrops.Count} malformed inline declaration(s): {string.Join(" | ", inlineDrops.Take(5))}");
        context.Trace.End(cascadeTrace);
        var cascadeMs = layoutWatch.ElapsedMilliseconds;
        // Layout and painting resolve styles by source id; pseudo boxes
        // carry their pseudo key (origin id + "::before"/"::after") as
        // their source id, so one merged dictionary serves both. The
        // merged styles stay LOCAL until the publication point below
        // (Report 7, WS1): nothing on the context is written while
        // the operation is still computing.
        var styles = new Dictionary<string, ComputedStyle>(elementStyles, StringComparer.Ordinal);
        foreach (var (key, value) in pseudoStyles) styles[key] = value;
        // CSS animations and transitions apply as an overlay on the
        // cascaded element styles (pseudo-element animations are out
        // of scope: their keys never enter the animation state).
        var animationOverlay = prefixOnly ? null : context.Animations.Update(elementStyles, AnimationNow);
        // No frame pulse from an importing (frontier/prefix) layout:
        // frames belong to painted output, and a mid-import pulse
        // would deliver rAF callbacks before the first pump turn
        // (section 151). The pre-script checkpoint is a snapshot,
        // not a frame: boundary-registered callbacks wait for a
        // real frame (section 245). Other publication layouts
        // pulse as before.
        if (!prefixOnly && !importing && pulseFrame) PulseFrameCallback(context);
        foreach (var (nodeId, animated) in animationOverlay ?? [])
        {
            if (!styles.TryGetValue(nodeId, out var baseStyle)) continue;
            var merged = baseStyle.ToEffectiveDictionary();
            foreach (var (property, value) in animated) merged[property] = value;
            styles[nodeId] = new ComputedStyle(merged, baseStyle.MarginTopFromUserAgent, baseStyle.MarginBottomFromUserAgent);
        }
        // Shadow DOM (slice 109): each shadow root cascades its own
        // <style> children (direct children only) over its subtree,
        // seeded with the host's computed style for inheritance, and
        // merges into the same per-node-id style map layout reads.
        // Document author sheets never enter a shadow cascade, and
        // shadow sheets never enter the document cascade.
        var boxStyles = new Dictionary<string, ComputedStyle>(elementStyles, StringComparer.Ordinal);
        // Parents-first: a nested overlay reads the enclosing
        // scope's stashed match lists, so an outer scope must be
        // computed before any scope nested in it (a child read
        // against a stale or missing stash degrades to the
        // seed-overwrite instead of the true outer cascade).
        foreach (var shadowRoot in document.ShadowRoots.OrderBy(r => Cascade.ScopeDepth(document, r)))
        {
            var host = document.HostOf(shadowRoot);
            if (host is null || !styles.TryGetValue(host.Id, out var hostStyle))
            {
                BrowserDebugLog.Log("layout", $"shadow-cascade SKIP root={shadowRoot.Id} host={(host is null ? "null" : host.Id + ":" + host.Name)} gen={context.Generation}");
                continue;
            }
            var shadowSheets = new List<CssStylesheet> { sheets[0] };
            foreach (var styleElement in shadowRoot.Children)
            {
                if (styleElement.Kind != BrowserNodeKind.Element
                    || !string.Equals(styleElement.Name, "style", StringComparison.OrdinalIgnoreCase)) continue;
                shadowSheets.Add(CssStylesheetParser.Parse(TextOf(styleElement), null, null, host.Id + "/shadow/" + styleElement.Id));
            }
            // 8.2: a shadow root's adopted sheets join its cascade
            // after its style-element sheets, in adoption order
            // (ED CSSOM-1 6.2); document sheets never enter here.
            if (context.AdoptedShadowSheets.TryGetValue(shadowRoot.Id, out var adoptedShadow))
            {
                foreach (var adopted in adoptedShadow)
                {
                    if (adopted.Disabled) continue;
                    if (!AdoptedMediaMatches(adopted.MediaQueries, mediaContext)) continue;
                    shadowSheets.Add(adopted.Sheet);
                }
            }
            var shadowStyles = Cascade.ComputeShadowSubtree(document, shadowSheets,
                mediaContext, shadowRoot, hostStyle, interaction: interaction, outerStyles: styles);
            if (Cascade.LastScopeDetail is { } scopeDetail) BrowserDebugLog.Log("layout", $"{scopeDetail} gen={context.Generation}");
            foreach (var (id, shadowStyle) in shadowStyles) { styles[id] = shadowStyle; boxStyles[id] = shadowStyle; }
        }
        // C1 zero-dirty settle skip: the incremental cascade just proved
        // the dirty set empty (WasIncremental, nothing rematched), so the
        // styles below equal the laid-out ones. Boxes and geometry would
        // reproduce the laid-out state exactly unless a non-style input
        // moved: viewport, interaction, animations (overlay or revision),
        // child frames, or the document under the pass (mid-pass
        // mutation pins stale revisions — the currency guard below).
        // Image arrivals are the open input (intrinsic sizes); v1 does
        // not special-case them — the dual-run oracle rules on that.
        var c1ci = Cascade.LastIncremental;
        if (C1SettleSkipEnabled && !prefixOnly && !importing && context.Layout is not null
            && context.LaidOutWidth == viewportWidth && context.LaidOutHeight == viewportHeight
            && context.LaidOutInteraction == interaction
            && c1ci.WasIncremental && c1ci.DirtyElements == 0
            && (animationOverlay is null || animationOverlay.Count == 0)
            && (context.LaidOutAnimationOverlay is null || context.LaidOutAnimationOverlay.Count == 0)
            && context.LaidOutAnimationRevision == laidAnimationRevision
            && document.Version == laidVersion && document.LayoutEpoch == laidLayoutEpoch
            && context.FrameRevision == laidFrameRevision)
        {
            var skipWatch = System.Diagnostics.Stopwatch.StartNew();
            context.LaidOutVersion = laidVersion;
            context.LaidOutLayoutEpoch = laidLayoutEpoch;
            context.LaidOutStyleRevision = laidStyleRevision;
            context.LaidOutImageRevision = laidImageRevision;
            context.LaidOutFrameRevision = laidFrameRevision;
            context.LaidOutAnimationRevision = context.AnimationRevision;
            context.LaidOutAnimationTime = AnimationNow;
            context.LaidOutAnimationMutationVersion = context.Animations.MutationVersion;
            context.LaidOutAnimationOverlay = animationOverlay;
            context.LaidOutWidth = viewportWidth;
            context.LaidOutHeight = viewportHeight;
            context.LaidOutInteraction = interaction;
            skipWatch.Stop();
            BrowserDebugLog.Log("layout", $"settle-skip gen={context.Generation} ms={skipWatch.ElapsedMilliseconds} cascadeMs={cascadeMs}");
            context.Trace.End(layoutTrace);
            return context.Layout;
        }
        var boxesTrace = context.Trace.Start("Generate boxes", layoutTrace);
        var boxes = BoxGeneration.Generate(document, boxStyles, this, this, pseudoStyles, this);
        context.Trace.End(boxesTrace, detail: $"{boxes.Diagnostics.Count} diagnostics");
        var boxesMs = layoutWatch.ElapsedMilliseconds - cascadeMs;
        if (prefixOnly)
        {
            var reason = PrefixBailReason(document, boxes, styles, out var regionBails);
            if (reason is not null)
            {
                BrowserDebugLog.Log("layout", $"prefix bail-up-front gen={context.Generation} reason={reason} boxes={boxes.All.Count}");
                context.Trace.End(layoutTrace);
                return null;
            }
            DocumentLayout.PrefixResult? prefix;
            try
            {
                prefix = DocumentLayout.LayoutPrefix(boxes, styles, viewportWidth, viewportHeight, viewportHeight * 2,
                    measurer, bidiResolver, document.CompatMode == HtmlCompatMode.Quirks, BodySourceNodeId(document), regionBails);
            }
            catch (DocumentLayout.PrefixBailException ex)
            {
                BrowserDebugLog.Log("layout", $"prefix bail-mid gen={context.Generation} reason={ex.Message} box={ex.BoxId} y={ex.Y:F1}");
                context.Trace.End(layoutTrace);
                return null;
            }
            if (prefix is null)
            {
                BrowserDebugLog.Log("layout", $"prefix bail-mid gen={context.Generation} reason=no-boundary");
                context.Trace.End(layoutTrace);
                return null;
            }
            foreach (var fragment in prefix.Fragments)
                if (regionBails.TryGetValue(fragment.BoxId, out var fragmentReason))
                {
                    BrowserDebugLog.Log("layout", $"prefix bail-mid gen={context.Generation} reason={fragmentReason} box={fragment.BoxId} y={fragment.BorderBox.Y:F1}");
                    context.Trace.End(layoutTrace);
                    return null;
                }
            // The currency disjunct does not apply to the importing
            // context of a streaming navigation: it is never current
            // mid-import by construction, and its provisional is
            // painted explicitly (never through the current-page
            // path) or withdrawn at import end when stale. The
            // revision disjuncts still guard tree-vs-layout drift.
            if ((!importing && !ReferenceEquals(current, context)) || document.LayoutEpoch != laidLayoutEpoch
                || context.StyleRevision != laidStyleRevision || context.ImageRevision != laidImageRevision
                || context.FrameRevision != laidFrameRevision || context.AnimationRevision != laidAnimationRevision)
            {
                BrowserDebugLog.Log("layout", $"prefix bail-mid gen={context.Generation} reason=revision-changed");
                context.Trace.End(layoutTrace);
                return null;
            }
            context.PrefixAttempt = new PageContext.PrefixAttemptKey(laidLayoutEpoch, laidStyleRevision, laidImageRevision,
                laidFrameRevision, laidAnimationRevision, interaction, viewportWidth, viewportHeight);
            context.Provisional = new PageContext.ProvisionalState(prefix.Fragments, styles, boxes, laidLayoutEpoch,
                laidStyleRevision, laidImageRevision, laidFrameRevision, laidAnimationRevision, interaction,
                viewportWidth, viewportHeight, prefix.Fragments.Count, prefix.StopY, prefix.LastCompletedBlockId, "engaged",
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
            BrowserDebugLog.Log("layout", $"prefix engaged gen={context.Generation} bytes={context.SourceByteLength} threshold={PrefixMinimumBytes} boxes={boxes.All.Count} fragments={prefix.Fragments.Count} stopY={prefix.StopY:F1} ms={layoutWatch.ElapsedMilliseconds}");
            context.Trace.End(layoutTrace);
            return null;
        }
        var textCacheBefore = measurer.CacheStatistics;
        var geometryTrace = context.Trace.Start("Compute geometry", layoutTrace);
        var layout = DocumentLayout.Layout(boxes, styles, viewportWidth, viewportHeight, measurer, bidiResolver,
            document.CompatMode == HtmlCompatMode.Quirks, BodySourceNodeId(document));
        context.Trace.End(geometryTrace, detail: $"{layout.Fragments.Count} fragments; {layout.Diagnostics.Count} diagnostics");
        var geometryMs = layoutWatch.ElapsedMilliseconds - cascadeMs - boxesMs;
        if (Environment.GetEnvironmentVariable("NCT_TEXT_CACHE_STATS") == "1")
        {
            var cs = measurer.CacheStatistics;
            BrowserDebugLog.Log("layout", $"text-cache gen={context.Generation} lookups={cs.Lookups - textCacheBefore.Lookups} hits={cs.Hits - textCacheBefore.Hits} evictions={cs.Evictions - textCacheBefore.Evictions} excluded={cs.Excluded - textCacheBefore.Excluded} computations={cs.Computations - textCacheBefore.Computations} size={cs.Count} totalLookups={cs.Lookups} totalHits={cs.Hits} totalEvictions={cs.Evictions}");
        }
        if (layoutWatch.ElapsedMilliseconds >= 100)
        {
            var ct = Cascade.LastTimings;
            var ci = Cascade.LastIncremental;
            var incr = ci.WasIncremental ? $" incr=1 dirty={ci.Item3} rematched={ci.Item4} affect=[{ci.Item5}]" : $" incr=0 fallback={ci.FallbackReason}";
            var profile = Cascade.ProfileEnabled ? $" hints={ct.HintsMs}ms parent={ct.ParentMs}ms publish={ct.PublishMs}ms pseudo={ct.PseudoMs}ms pseudoEl={ct.PseudoElements} pseudoEvals={ct.PseudoRuleEvals} pseudoAny={ct.PseudoAny} content=[absent={ct.PseudoContentAbsent} normal={ct.PseudoContentNormal} none={ct.PseudoContentNone} other={ct.PseudoContentOther}] index={ct.IndexMs}ms host={ct.HostMs}ms ruleTop=[{Cascade.LastRuleTop}]" : "";
            BrowserDebugLog.Log("layout", $"phase timings gen={context.Generation}: cascade={cascadeMs}ms (match={ct.MatchMs}ms elementLoop={ct.ElementMs}ms offer={ct.OfferMs}ms resolveStyle={ct.ResolveMs}ms{profile} rules={ct.Rules} fallbackRules={ct.FallbackRules} elements={ct.Elements} distinctSelectors={ct.DistinctSelectors} memoHits={ct.MemoHits}{incr}) boxes={boxesMs}ms geometry={geometryMs}ms total={layoutWatch.ElapsedMilliseconds}ms fragments={layout.Fragments.Count}");
        }
        var childFramesWatch = LayoutProfile.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        LayoutChildFrames(context, layout);
        var childFramesMs = childFramesWatch?.ElapsedMilliseconds;
        context.Trace.End(layoutTrace);
        // ---- Publication (scrolling programme, Report 7, WS1) ----
        // Everything above computed into locals; nothing on the
        // context has been written yet. The new state becomes
        // visible exactly here, in one block, under the layout
        // gate: styles, layout, the revision record and the
        // interaction snapshot swap together, and the committed
        // bundle - built whole from the same locals below -
        // replaces the previous generation. A failure anywhere
        // above publishes NOTHING: the previous layout and
        // committed bundle remain the page's state, and the stale
        // revision record makes the next caller retry the layout.
        // (Before Report 7, Styles was assigned before geometry and
        // Layout before the committed capture, so a failure - or a
        // racing second layout - left a torn mixture published.)
        RelayoutPublishingHook?.Invoke(context.Generation);
        // A frontier fence caches apart from the publication: the
        // complete checkpoint still publishes exactly once, and any
        // presented prefix stays installed for its paint.
        if (!storeFrontier) context.Provisional = null;
        context.Styles = styles;
        context.LaidOutElementStyles = elementStyles;
        context.LaidOutPseudoStyles = pseudoStyles;
        if (storeFrontier)
            context.Frontier = new PageContext.FrontierLayoutState(layout, laidLayoutEpoch, laidStyleRevision,
                laidImageRevision, laidFrameRevision, laidAnimationRevision, interaction, viewportWidth, viewportHeight);
        else context.Layout = layout;
        context.LaidOutVersion = laidVersion;
        context.LaidOutLayoutEpoch = laidLayoutEpoch;
        context.LaidOutStyleRevision = laidStyleRevision;
        context.LaidOutImageRevision = laidImageRevision;
        context.LaidOutFrameRevision = laidFrameRevision;
        context.LaidOutAnimationRevision = context.AnimationRevision;
        context.LaidOutAnimationTime = AnimationNow;
        context.LaidOutAnimationMutationVersion = context.Animations.MutationVersion;
        context.LaidOutAnimationOverlay = animationOverlay;
        context.LaidOutWidth = viewportWidth;
        context.LaidOutHeight = viewportHeight;
        context.LaidOutInteraction = interaction;
        // Committed paint state for gate-free snapshot paints: the
        // derivations the painter otherwise walks the live document
        // for (Report 2 prototype), built from the same locals and
        // published as one bundle with the rest of the state above.
        var committedWatch = LayoutProfile.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        if (ReferenceEquals(current, context))
        {
            var composeWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
            var composeAlloc0 = PaintTrace.Enabled ? GC.GetAllocatedBytesForCurrentThread() : 0;
            var committedTransforms = CssTransform.ComposeMap(document, styles, layout);
            if (composeWatch is not null)
                BrowserDebugLog.Log("painttrace", $"compose-at-layout gen={context.Generation} ms={composeWatch.ElapsedMilliseconds} entries={committedTransforms?.Count ?? 0} allocBytes={GC.GetAllocatedBytesForCurrentThread() - composeAlloc0} fragments={layout.Fragments.Count}");
            var committedBackground = PageBackgroundFor(context, styles);
            // Legend gaps are consumed ONLY by gate-free snapshot
            // paints; computing them on the production path pays a
            // whole-document derivation per layout for data nothing
            // reads (Report 3). The transform map, by contrast, is
            // consumed by production paints and stays unconditional.
            var committedLegendGaps = SnapshotPaintEnabled
                ? FragmentPainter.ComputeLegendGaps(layout, document)
                : null;
            // Band index (Report 5, WS2): built with the committed
            // capture, gated to where traversal costs more than the
            // index (below the threshold the O(N) walk is already
            // cheap) and to the prototype flag. Construction is one
            // O(N) pass; its measured cost is logged per layout.
            FragmentBandIndex? committedIndex = null;
            if (FragmentIndexEnabled && layout.Fragments.Count >= FragmentIndexMinFragments)
            {
                var indexWatch = System.Diagnostics.Stopwatch.StartNew();
                committedIndex = FragmentBandIndex.Build(layout, styles, committedTransforms, ShadowNodesFor(context, layout));
                indexWatch.Stop();
                BrowserDebugLog.Log("painttrace", $"band-index gen={context.Generation} buildMs={indexWatch.ElapsedMilliseconds} fragments={layout.Fragments.Count} entries={committedIndex.IndexedEntries} always={committedIndex.AlwaysCount} bands={committedIndex.BandCount}");
            }
            // Visual-effects plan (Tier-3 slice E, Checks section
            // 121), generation-bound like the band index: built
            // from the same locals and published in the same
            // bundle, so a gate-free snapshot paint renders the
            // committed generation's filters, clips and masks
            // instead of skipping them (the Tier-3 branch's
            // recorded divergence, closed by this reconciliation).
            var committedEffects = CssVisualEffects.UsesEffects(styles)
                ? CssVisualEffects.BuildPlan(document, styles, layout, committedTransforms)
                : null;
            var committedSvg = CaptureSvgPictures(context, document, layout, styles);
            var committedDecorations = FragmentPainter.CaptureTextDecorations(layout, document, styles);
            context.Committed = new PageContext.CommittedState(layout, styles, committedTransforms, committedBackground, committedLegendGaps, committedIndex, committedEffects, committedSvg, committedDecorations);
            // Image right-sizing (G3): the freshly published boxes
            // are the display sizes the next paint needs.
            DownsampleOversizedImages(context, layout);        }
        if (LayoutProfile.Enabled)
        {
            // Relayout decomposition (Report 7, WS4): the engine's
            // per-Layout reports (the parent's first, then any child
            // frames'), plus this operation's own tail segments. The
            // cascade/boxes/geometry split is the phase-timings line
            // above; publication itself is the assignment block -
            // measured as part of neither, and negligible by
            // construction (a handful of reference writes).
            foreach (var profileReport in LayoutProfile.DrainReports())
                BrowserDebugLog.Log("layout", profileReport);
            BrowserDebugLog.Log("layout", $"profile segments gen={context.Generation}: childFramesMs={childFramesMs} committedPrepMs={committedWatch?.ElapsedMilliseconds}");
        }
        LastViewportWidth = viewportWidth;
        LastViewportHeight = viewportHeight;
        BrowserDebugLog.Log("layout", $"viewport {viewportWidth}x{viewportHeight} gen={context.Generation} docVersion={document.Version} fragments={layout.Fragments.Count} contentHeight={layout.ContentHeight:F1}");
        // The tail notification posts through the engine's gated
        // QueueTask: a layout that ran gate-free (snapshot path) must
        // not block on it while a script holds the gate — the
        // notification is deferred to a threadpool waiter instead
        // (layout observers are asynchronous by design).
        if (ungated) QueueLayoutNotificationUngated();
        else QueueLayoutNotification();
        foreach (var diagnostic in boxes.Diagnostics) BrowserDebugLog.Log("layout", $"box: {diagnostic}");
        foreach (var diagnostic in layout.Diagnostics) BrowserDebugLog.Log("layout", diagnostic);
        WheelTrace.Log($"relayoutcore full exit gen={context.Generation} ms={rcWatch?.ElapsedMilliseconds}");
        return layout;
        }
        catch (Exception ex)
        {
            WheelTrace.Log($"relayoutcore threw gen={context.Generation} ms={rcWatch?.ElapsedMilliseconds}: {ex.GetType().Name}");
            context.Trace.FailRunningChildren(layoutTrace, ex.Message);
            context.Trace.End(layoutTrace, TraceState.Failed, ex.Message);
            throw;
        }
        finally { context.NoteLayoutExited(); }
    }

    /// <summary>Dispatches a click at a layout point: hit-tests the published
    /// context's snapshot, fires the listeners (bubbling) through that same
    /// context's script engine, and returns true when a listener prevented
    /// the default action. Layout and engine always come from one context,
    /// so a click can never land on another page's geometry or script.</summary>
    // ---- Control popups (select drop-down, color palette) ----

    /// <summary>The half-hour entries a time popup offers.</summary>
    private static readonly IReadOnlyList<string> TimeOptions =
        [.. Enumerable.Range(0, 48).Select(i => $"{i / 2:D2}:{i % 2 * 30:D2}")];

    /// <summary>Which popup a control opens: a select a list, a
    /// color control the palette, a date/datetime-local input the
    /// calendar, a month input the month grid, a time input the
    /// time list; anything else none.</summary>
    private string PopupFormOf(PageContext context, ControlState state)
    {
        if (state.Kind == ControlKind.Select) return "list";
        if (state.Kind == ControlKind.Color) return "palette";
        if (state.Kind == ControlKind.TextInput && NodeOf(context, state.NodeId) is { } node)
        {
            string form = (node.GetAttribute("type") ?? "text").ToLowerInvariant() switch
            {
                "date" or "datetime-local" => "calendar",
                "week" => "week",
                "month" => "month",
                "time" => "time",
                _ => "",
            };
            // A text input bound to a datalist gets the suggestion
            // popup on the same infrastructure.
            if (form.Length == 0 && DatalistOptions(context, node).Count > 0) return "suggestions";
            return form;
        }
        return "";
    }

    /// <summary>The effective values of the options of the datalist
    /// an input names with its list attribute (empty when the
    /// attribute is absent or names no datalist).</summary>
    private static IReadOnlyList<string> DatalistOptions(PageContext context, BrowserDocument.Node input)
    {
        if (input.GetAttribute("list") is not { } listId || context.Document is not { } document) return [];
        var datalist = document.Descendants(document.DocumentNode).FirstOrDefault(n =>
            n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "datalist", StringComparison.OrdinalIgnoreCase)
            && string.Equals(n.GetAttribute("id"), listId, StringComparison.Ordinal));
        if (datalist is null) return [];
        return SelectOptions(document, datalist).Select(o => o.Value).ToArray();
    }

    private void OpenPopup(PageContext context, ControlState state)
    {
        string form = PopupFormOf(context, state);
        int highlight = 0;
        string? cursor = null;
        if (form == "list") highlight = Math.Max(0, state.SelectedIndex);
        if (form == "palette")
            for (int i = 0; i < ColorPalette.Basic16.Count; i++)
                if (ColorPalette.Basic16[i] == state.Value) { highlight = i; break; }
        if (form == "time")
        {
            highlight = 0;
            if (TimeOnly.TryParseExact(state.Value, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                highlight = Math.Clamp((int)Math.Round((time.Hour * 60 + time.Minute) / 30.0), 0, 47);
        }
        if (form == "calendar")
        {
            string datePart = state.Value.Split('T')[0];
            cursor = DateOnly.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        if (form == "week")
        {
            cursor = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var weekMatch = System.Text.RegularExpressions.Regex.Match(state.Value, @"^(\d{4})-W(\d{2})$");
            if (weekMatch.Success && int.TryParse(weekMatch.Groups[1].Value, out var isoYear) && int.TryParse(weekMatch.Groups[2].Value, out var isoWeek)
                && isoWeek >= 1 && isoWeek <= 53)
            {
                try { cursor = DateOnly.FromDateTime(ISOWeek.ToDateTime(isoYear, isoWeek, DayOfWeek.Wednesday)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
                catch (ArgumentOutOfRangeException) { /* keep today */ }
            }
        }
        if (form == "month")
        {
            cursor = System.Text.RegularExpressions.Regex.IsMatch(state.Value, @"^\d{4}-(0[1-9]|1[0-2])$")
                ? state.Value
                : DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }
        int offset = Math.Max(0, highlight - FragmentPainter.MaxVisibleRows + 1);
        context.Popup = new PopupState(state.NodeId, state.Kind, highlight, offset, form, cursor);
        context.FocusedControlId = state.NodeId;
    }

    private IReadOnlyList<string> PopupOptions(PageContext context, PopupState popup)
    {
        if (popup.Form == "palette") return ColorPalette.Basic16;
        if (popup.Form == "time") return TimeOptions;
        if (popup.Form == "suggestions" && NodeOf(context, popup.NodeId) is { } inputNode)
        {
            // Chrome filters the suggestions against the input's
            // current text (a case-insensitive substring match);
            // the list is computed live, so typing re-filters it.
            string typed = context.Controls.TryGetValue(popup.NodeId, out var inputState) ? inputState.Value : "";
            return DatalistOptions(context, inputNode)
                .Where(v => typed.Length == 0 || v.Contains(typed, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        if (popup.Form == "list" && NodeOf(context, popup.NodeId) is { } node && context.Document is { } document)
            return SelectOptions(document, node).Select(o => o.Label).ToArray();
        return [];
    }

    private PopupPaintInfo? PopupPaintOf(PageContext context)
    {
        if (context.Popup is not { } popup || context.Layout is not { } layout) return null;
        if (!context.Controls.TryGetValue(popup.NodeId, out var state)) return null;
        var fragment = layout.Fragments.FirstOrDefault(f => f.SourceNodeId == popup.NodeId && f.Text is null);
        if (fragment is null) return null;
        string form = popup.Form.Length > 0 ? popup.Form : popup.Kind == ControlKind.Color ? "palette" : "list";
        return new PopupPaintInfo(popup.NodeId, popup.Kind, fragment.BorderBox, PopupOptions(context, popup), popup.Highlight, state.SelectedIndex, state.FontSize, state.Face, popup.Offset, form, LastViewportHeight, popup.Cursor);
    }

    /// <summary>The open popup as debug consumers see it.</summary>
    public PopupInfo? GetPopup()
    {
        var context = current;
        if (context?.Popup is not { } popup) return null;
        return new PopupInfo(popup.NodeId, popup.Kind.ToString(), popup.Highlight, PopupOptions(context, popup), popup.Cursor, popup.Form);
    }

    /// <summary>Applies a popup choice: the selection (or color)
    /// changes and input/change fire, as a control activation does.
    /// Choosing the current value fires nothing.</summary>
    private void PopupApply(PageContext context, PopupState popup, int index)
    {
        if (!context.Controls.TryGetValue(popup.NodeId, out var state)) return;
        if (popup.Kind == ControlKind.Select && index != state.SelectedIndex)
        {
            state.SelectedIndex = index;
            DispatchControlEvent(context, popup.NodeId, "input");
            DispatchControlEvent(context, popup.NodeId, "change");
        }
        else if (popup.Kind == ControlKind.Color && ColorPalette.Basic16[index] != state.Value)
        {
            state.Value = ColorPalette.Basic16[index];
            DispatchControlEvent(context, popup.NodeId, "input");
            DispatchControlEvent(context, popup.NodeId, "change");
        }
        else if (popup.Form == "time" && TimeOptions[index] != state.Value)
        {
            state.Value = TimeOptions[index];
            DispatchControlEvent(context, popup.NodeId, "input");
            DispatchControlEvent(context, popup.NodeId, "change");
        }
        else if (popup.Form == "suggestions")
        {
            var options = PopupOptions(context, popup);
            if (index >= 0 && index < options.Count && options[index] != state.Value)
            {
                state.Value = options[index];
                state.Caret = state.SelectionAnchor = state.Value.Length;
                DispatchControlEvent(context, popup.NodeId, "input");
                DispatchControlEvent(context, popup.NodeId, "change");
            }
        }
    }

    /// <summary>Applies a calendar choice: the date (for a
    /// datetime-local control, its time part is preserved).</summary>
    private void PopupApplyDate(PageContext context, PopupState popup, DateOnly date)
    {
        if (!context.Controls.TryGetValue(popup.NodeId, out var state)) return;
        string dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string next = dateText;
        if (NodeOf(context, popup.NodeId) is { } node && string.Equals(node.GetAttribute("type"), "datetime-local", StringComparison.OrdinalIgnoreCase))
            next = dateText + "T" + (state.Value.Split('T') is [_ , { Length: > 0 } timePart] ? timePart : "00:00");
        if (next == state.Value) return;
        state.Value = next;
        DispatchControlEvent(context, popup.NodeId, "input");
        DispatchControlEvent(context, popup.NodeId, "change");
    }

    /// <summary>Applies a week choice: the ISO week (yyyy-Www)
    /// containing the given day.</summary>
    private void PopupApplyWeek(PageContext context, PopupState popup, DateOnly date)
    {
        if (!context.Controls.TryGetValue(popup.NodeId, out var state)) return;
        var dateTime = date.ToDateTime(TimeOnly.MinValue);
        string next = $"{ISOWeek.GetYear(dateTime)}-W{ISOWeek.GetWeekOfYear(dateTime):D2}";
        if (next == state.Value) return;
        state.Value = next;
        DispatchControlEvent(context, popup.NodeId, "input");
        DispatchControlEvent(context, popup.NodeId, "change");
    }

    /// <summary>Applies a month-grid choice (yyyy-MM).</summary>
    private void PopupApplyMonth(PageContext context, PopupState popup, string yearMonth)
    {
        if (!context.Controls.TryGetValue(popup.NodeId, out var state) || yearMonth == state.Value) return;
        state.Value = yearMonth;
        DispatchControlEvent(context, popup.NodeId, "input");
        DispatchControlEvent(context, popup.NodeId, "change");
    }

    /// <summary>A click while a popup is open: inside the popup it
    /// chooses the entry under the point; anywhere else it dismisses
    /// the popup. Either way the click is consumed by the popup.</summary>
    private bool PopupClick(PageContext context, PopupState popup, double x, double y)
    {
        var paint = PopupPaintOf(context);
        if (paint is null) { context.Popup = null; return false; }
        var (rect, unit) = FragmentPainter.PopupGeometry(paint);
        if (x < rect.X || x >= rect.X + rect.Width || y < rect.Y || y >= rect.Y + rect.Height) { context.Popup = null; return false; }

        if (paint.Form is "calendar" or "week" && DateOnly.TryParseExact(popup.Cursor ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var cursor))
        {
            var m = FragmentPainter.CalendarMetrics();
            double headerTop = rect.Y + m.Pad;
            if (y < headerTop + m.Header)
            {
                // The header's edge zones page months; the popup stays open.
                if (x < rect.X + 30) context.Popup = popup with { Cursor = cursor.AddMonths(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                else if (x > rect.X + rect.Width - 30) context.Popup = popup with { Cursor = cursor.AddMonths(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                return false;
            }
            double gridTop = headerTop + m.Header + m.Weekday;
            if (y < gridTop) return false; // the weekday row
            int col = (int)((x - rect.X - m.Pad) / m.Cell), row = (int)((y - gridTop) / m.Row);
            if (col is < 0 or > 6 || row is < 0 or > 5) return false;
            context.Popup = null;
            var chosen = FragmentPainter.CalendarFirstCell(cursor).AddDays(row * 7 + col);
            if (paint.Form == "week") PopupApplyWeek(context, popup, chosen); else PopupApplyDate(context, popup, chosen);
            return false;
        }
        if (paint.Form == "month" && popup.Cursor is { Length: 7 } monthCursor
            && int.TryParse(monthCursor.AsSpan(0, 4), out var year) && int.TryParse(monthCursor.AsSpan(5, 2), out var month))
        {
            var m = FragmentPainter.MonthMetrics();
            double headerTop = rect.Y + m.Pad;
            if (y < headerTop + m.Header)
            {
                if (x < rect.X + 30) context.Popup = popup with { Cursor = $"{year - 1:D4}-{month:D2}" };
                else if (x > rect.X + rect.Width - 30) context.Popup = popup with { Cursor = $"{year + 1:D4}-{month:D2}" };
                return false;
            }
            int col = (int)((x - rect.X - m.Pad) / m.Cell), row = (int)((y - headerTop - m.Header) / m.Row);
            if (col is < 0 or > 3 || row is < 0 or > 2) return false;
            context.Popup = null;
            PopupApplyMonth(context, popup, $"{year:D4}-{row * 4 + col + 1:D2}");
            return false;
        }

        context.Popup = null;
        int index;
        if (popup.Kind == ControlKind.Color)
        {
            double pad = 6, cell = 24;
            int col = (int)((x - rect.X - pad) / unit), row = (int)((y - rect.Y - pad) / unit);
            if (col is < 0 or > 3 || row is < 0 or > 3) return false;
            if (x > rect.X + pad + col * unit + cell || y > rect.Y + pad + row * unit + cell) return false; // the gap between cells
            index = row * 4 + col;
        }
        else index = popup.Offset + (int)((y - rect.Y) / unit);
        if (index >= 0 && index < paint.Options.Count) PopupApply(context, popup, index);
        return false;
    }

    // ---- Pointer state for dynamic pseudo-classes ----

    /// <summary>The fragment a page point hits. When the page uses
    /// CSS transforms, the point is inverse-mapped through each
    /// candidate fragment's composed transform before the box test —
    /// the painted geometry is the hit geometry. Falls back to the
    /// layout's own hit test when nothing is transformed.</summary>
    private Fragment? HitFragment(LayoutResult layout, double x, double y)
    {
        var context = current;
        if (context?.Document is not { } document || context.Styles is not { } styles) return layout.HitTest(x, y);
        IReadOnlyDictionary<string, SKMatrix> map;
        if (transformHitCache is { } cache && ReferenceEquals(cache.Layout, layout)) map = cache.Map;
        else
        {
            map = CssTransform.ComposeMap(document, styles, layout);
            transformHitCache = (layout, map);
        }
        // CSS visual effects (slice E, §112): content-visibility skips
        // and clip-path/mask exclusions apply here, on the page point
        // (each clip owner maps through its own transform). Without
        // effects this walk is the layout hit test with the same box
        // rule; without a document or styles it is the layout test.
        var effects = new CssVisualEffects.HitContext(document, styles, layout,
            map.Count == 0 ? null : map);
        for (int i = layout.Fragments.Count - 1; i >= 0; i--)
        {
            var fragment = layout.Fragments[i];
            if (fragment.HitTestTransparent) continue;
            double px = x, py = y;
            if (map.Count > 0 && fragment.SourceNodeId is { } id && map.TryGetValue(id, out var matrix))
            {
                if (!matrix.TryInvert(out var inverse)) continue;
                var point = inverse.MapPoint(new SKPoint((float)x, (float)y));
                px = point.X; py = point.Y;
            }
            var r = fragment.BorderBox;
            if (px >= r.X && px < r.X + r.Width && py >= r.Y && py < r.Y + r.Height
                && CssVisualEffects.HitKept(effects, fragment, x, y)) return fragment;
        }
        return null;
    }

    private (LayoutResult Layout, IReadOnlyDictionary<string, SKMatrix> Map)? transformHitCache;

    /// <summary>The node a page point hits, by the same fragment
    /// hit-test clicks use (structure boxes and SVG internals resolve
    /// to the elements that own fragments at the point).</summary>
    private string? HitNodeId(double x, double y)
    {
        var context = current;
        if (context?.Layout is not { } layout) return null;
        return HitFragment(layout, x, y)?.SourceNodeId;
    }

    private bool SetHovered(string? nodeId)
    {
        var context = current;
        if (context is null || context.HoveredNodeId == nodeId) return false;
        context.HoveredNodeId = nodeId;
        return true;
    }

    /// <summary>Pointer moved over the page: updates :hover state,
    /// and extends a dragging page selection. Returns true when
    /// anything changed — the shell repaints, and Relayout re-runs
    /// the cascade for the new state.</summary>
    public bool PointerMoved(double x, double y)
    {
        var changed = SetHovered(HitNodeId(x, y));
        var context = current;
        if (context?.PageSelection is { Dragging: true } selection && context.Layout is { } layout
            && SelectionGeometry.PositionAtPoint(layout, x, y) is { } position && position != selection.Focus)
        {
            selection.Focus = position;
            changed = true;
        }
        return changed;
    }

    /// <summary>Headless/test entry: reconcile one stylesheet-bearing
    /// element's live text into the cascade at its element position.
    /// Production reaches the same reconcile through the bindings'
    /// candidate drain; a headless host has no bindings, so it calls
    /// this directly after editing the element's text.</summary>
    public void ReconcileStylesheetElement(string nodeId)
    {
        var context = current;
        if (context is null) return;
        ReconcileStylesheetElement(context, nodeId);
    }

    /// <summary>Pointer pressed: the pressed element gains :active
    /// (and :hover, being under the pointer). A press on text
    /// starts a page selection there (a press on a control or on
    /// empty space clears any page selection instead).</summary>
    public bool PointerPressed(double x, double y)
    {
        var context = current;
        if (context is null) return false;
        var nodeId = HitNodeId(x, y);
        var changed = SetHovered(nodeId);
        if (context.ActiveNodeId != nodeId) { context.ActiveNodeId = nodeId; changed = true; }
        bool onControl = nodeId is not null && context.Controls.ContainsKey(nodeId);
        if (!onControl && context.Layout is { } layout && SelectionGeometry.PositionAtPoint(layout, x, y) is { } position)
        {
            context.PageSelection = new PageSelectionState { Anchor = position, Focus = position, Dragging = true };
            changed = true;
        }
        else if (context.PageSelection is not null)
        {
            context.PageSelection = null;
            changed = true;
        }
        return changed;
    }

    /// <summary>Pointer released: :active clears, and a selection
    /// drag ends (firing selectionchange when it selected
    /// something).</summary>
    public bool PointerReleased()
    {
        var context = current;
        if (context is null) return false;
        bool changed = false;
        if (context.ActiveNodeId is not null) { context.ActiveNodeId = null; changed = true; }
        if (context.PageSelection is { Dragging: true } selection)
        {
            selection.Dragging = false;
            changed = true;
            if (!selection.Collapsed) FireSelectionChange(context);
        }
        return changed;
    }

    private static void FireSelectionChange(PageContext context)
    {
        // Dispatched on the document node itself (the id-based
        // control-event helper only resolves descendants).
        if (context.Document is { } document && context.JsEngine is { } engine)
            engine.DispatchEvent(document.DocumentNode, "selectionchange");
    }

    /// <summary>The current page selection, validated against the
    /// document: an endpoint whose text node has been removed
    /// collapses the whole selection (the mutation rule).</summary>
    internal PageSelectionState? ValidSelection(PageContext context)
    {
        if (context.PageSelection is not { } selection) return null;
        if (context.Document is not { } document) { context.PageSelection = null; return null; }
        var nodes = document.Descendants(document.DocumentNode).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        if (!nodes.Contains(selection.Anchor.NodeId) || !nodes.Contains(selection.Focus.NodeId))
        {
            context.PageSelection = null;
            return null;
        }
        return selection;
    }

    /// <summary>Find-in-page highlights for the current context.
    /// Ranges are DOM-anchored and validated lazily at paint: ranges
    /// whose node has left the document are dropped, offsets are
    /// clamped to the node's text, and empties never paint. At most
    /// 2000 ranges are kept; the rest are ignored. The active index
    /// is -1 for none, else a position in the kept list.</summary>
    public void SetFindHighlights(IReadOnlyList<(string NodeId, int Start, int End)> matches, int activeIndex)
    {
        ArgumentNullException.ThrowIfNull(matches);
        var context = current;
        if (context is null) return;
        if (activeIndex < -1 || activeIndex >= matches.Count) throw new ArgumentOutOfRangeException(nameof(activeIndex));
        var kept = new List<(string NodeId, int Start, int End)>();
        foreach (var (nodeId, start, end) in matches)
        {
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Find ranges need a node id.", nameof(matches));
            if (start < 0 || end < 0) throw new ArgumentOutOfRangeException(nameof(matches));
            if (kept.Count >= 2000) break;
            kept.Add((nodeId, start, end));
        }
        context.FindMatches = kept;
        context.FindActiveIndex = kept.Count == 0 ? -1 : activeIndex > kept.Count - 1 ? kept.Count - 1 : activeIndex;
        context.FindRevision++;
    }

    public void ClearFindHighlights()
    {
        if (current is { } context) { context.FindMatches = null; context.FindActiveIndex = -1; context.FindRevision++; }
    }

    /// <summary>The current find ranges, validated against the
    /// document: ranges whose text node is gone are dropped,
    /// offsets are clamped to the node's text, and empties paint
    /// nothing. The active index follows its range.</summary>
    internal (List<(string NodeId, int Start, int End)> Matches, int Active)? ValidFindHighlights(PageContext context)
    {
        if (context.FindMatches is not { } matches || matches.Count == 0) return null;
        if (context.Document is not { } document) { context.FindMatches = null; context.FindActiveIndex = -1; context.FindRevision++; return null; }
        var texts = document.Descendants(document.DocumentNode)
            .Where(n => n.Kind == BrowserNodeKind.Text && n.Id is not null)
            .ToDictionary(n => n.Id!, n => n.Text?.Length ?? 0, StringComparer.Ordinal);
        var kept = new List<(string NodeId, int Start, int End)>();
        var active = -1;
        for (int i = 0; i < matches.Count; i++)
        {
            var (nodeId, start, end) = matches[i];
            if (!texts.TryGetValue(nodeId, out var length)) continue;
            if (start > end) (start, end) = (end, start);
            start = Math.Min(start, length);
            end = Math.Min(end, length);
            if (start == end) continue;
            if (i == context.FindActiveIndex) active = kept.Count;
            kept.Add((nodeId, start, end));
        }
        if (kept.Count == 0) { context.FindMatches = null; context.FindActiveIndex = -1; context.FindRevision++; return null; }
        return (kept, active);
    }

    /// <summary>The selected page text ("" when nothing is
    /// selected), extracted from the current layout snapshot.</summary>
    public string GetSelectedText()
    {
        var context = current;
        if (context is null || context.Layout is not { } layout || context.Document is not { } document
            || ValidSelection(context) is not { } selection) return "";
        return SelectionGeometry.SelectedText(layout, document, selection);
    }

    /// <summary>The selection's script-facing snapshot (the
    /// bridge's answer for getSelection()).</summary>
    internal PageSelectionInfo? SelectionSnapshot()
    {
        var context = current;
        if (context is null || context.Document is not { } document || ValidSelection(context) is not { } selection) return null;
        return new PageSelectionInfo(selection.Anchor.NodeId, selection.Anchor.Offset,
            selection.Focus.NodeId, selection.Focus.Offset, selection.Collapsed, GetSelectedText());
    }

    /// <summary>Pointer left the page surface: :hover and :active clear.</summary>
    public bool PointerExited() => PointerReleased() | SetHovered(null);

    public bool DispatchClick(double x, double y)
    {
        var context = current;
        if (context is null) return false;
        if (OwnerInputEnabled && OwnerPumpEnabled
            && context.ExecutionOwner is { HasClaimed: true } owner
            && context.JsEngine is { } queueEngine && queueEngine.OwnerThreadId != Environment.CurrentManagedThreadId)
        {
            // Queue, never wait (Report 7, WS2). The return value
            // cannot carry the handler's preventDefault verdict - it
            // has not run yet - so queued mode returns false and the
            // shell reads DispatchClickWasQueued and waits for the
            // events instead of deciding anything synchronously.
            DispatchClickWasQueued = true;
            var queuedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            owner.PostHostWork(() => ProcessQueuedClick(context, x, y, queuedAt));
            BrowserDebugLog.Log("input", $"click queued for owner processing gen={context.Generation} at=({x:F0},{y:F0}) thread={Environment.CurrentManagedThreadId}");
            return false;
        }
        DispatchClickWasQueued = false;
        return DispatchClickCore(context, x, y);
    }

    /// <summary>Processes one queued click on the document's owner
    /// thread, under the engine gate (the owner's RunOwnedHostWork).
    /// Retired-document input is discarded by identity: the context
    /// captured at queue time must still be the view's live one.</summary>
    private void ProcessQueuedClick(PageContext context, double x, double y, long queuedAt)
    {
        if (context.IsDisposed || !ReferenceEquals(current, context))
        {
            System.Threading.Interlocked.Increment(ref queuedInputsDiscarded);
            BrowserDebugLog.Log("input", $"queued click discarded (retired document) gen={context.Generation} thread={Environment.CurrentManagedThreadId}");
            return;
        }
        LastQueuedInputThreadId = Environment.CurrentManagedThreadId;
        var prevented = DispatchClickCore(context, x, y);
        BrowserDebugLog.Log("input", $"queued click processed gen={context.Generation} prevented={prevented} queueWaitMs={System.Diagnostics.Stopwatch.GetElapsedTime(queuedAt).TotalMilliseconds:F1} thread={Environment.CurrentManagedThreadId}");
        // The link default action is decided HERE, after the page's
        // handlers ran - the ordering the synchronous path gets for
        // free, reconstructed for the queued path. The events fire
        // BEFORE the processed counter moves, so an observer waiting
        // on the counter sees the click's full outcome, never a
        // half-published one.
        if (!prevented && HitTestLink(context, x, y) is { } link)
            LinkNavigationRequested?.Invoke(link);
        // File activation (Gate C, Report 9): a queued click that
        // focused a file control records the picker INTENT here, on
        // the owner thread, and returns - the owner never shows and
        // never waits for the native picker. The shell marshals the
        // intent to the UI thread (FilePickerRequested), shows the
        // picker there, and posts the result back as host work
        // (SetControlFileFromPicker). Raised before the processed
        // event, like the link event above, so an observer waiting
        // on that event sees the intent already recorded.
        if (!prevented && context.FocusedControlId is { } pickerNodeId
            && context.Controls.TryGetValue(pickerNodeId, out var pickerState)
            && pickerState.Kind == ControlKind.File)
        {
            System.Threading.Interlocked.Increment(ref filePickerRequests);
            BrowserDebugLog.Log("input", $"queued click recorded file-picker intent node={pickerNodeId} gen={context.Generation} thread={Environment.CurrentManagedThreadId}");
            FilePickerRequested?.Invoke(pickerNodeId);
        }
        QueuedInputProcessed?.Invoke();
        System.Threading.Interlocked.Increment(ref queuedInputsProcessed);
    }

    private bool DispatchClickCore(PageContext context, double x, double y)
    {
        if (context.Layout is not { } layout || context.Document is not { } document) return false;
        if (context.Popup is { } openPopup) return PopupClick(context, openPopup, x, y);
        var fragment = HitFragment(layout, x, y);
        if (fragment?.SourceNodeId is not { } nodeId) return false;
        var node = document.GetById(nodeId);
        if (node is null) return false;
        // A text hit resolves to its parent element, as event
        // targeting does in a browser.
        if (node.Kind == BrowserNodeKind.Text && node.Parent is { } parentElement) node = parentElement;
        // Control host: clicking a control focuses it (a text input's
        // caret goes to the end of its value); clicking anywhere else
        // moves focus off the controls. Activation state changes land
        // before the click event below, and form behaviour (submit,
        // reset) follows it. The control resolves by ANCESTRY from
        // the hit node: a button's content boxes now hit-test to the
        // content (its label text, an icon element), and the click
        // still belongs to the button -- as it did when the content
        // made no boxes and the hit landed on the button itself.
        var controlNode = node;
        while (controlNode is not null && !context.Controls.ContainsKey(controlNode.Id))
            controlNode = controlNode.Parent;
        if (controlNode is not null && context.Controls.TryGetValue(controlNode.Id, out var state))
        {
            if (state.Disabled || state.Kind == ControlKind.Hidden)
                return false; // a disabled control takes no focus and no activation
            return ActivateAndDispatch(context, controlNode, state, fragment, x, y, forwarded: false);
        }
        // Label activation: a click on a label's content fires the
        // click there first; unless it was prevented or landed on
        // interactive content inside the label, the label forwards
        // focus and activation to its labeled control, which receives
        // a click of its own (the HTML label activation behaviour).
        // Clicking the control itself never comes through here, so
        // activation is never duplicated.
        if (EnclosingSummary(node) is { } summary && !InteractiveBetween(node, summary))
            return ActivateSummary(context, summary);
        if (LabelAssociation.EnclosingLabel(node) is { } label
            && !InteractiveBetween(node, label)
            && LabelAssociation.LabeledControl(document, label) is { } target
            && context.Controls.TryGetValue(target.Id, out var targetState)
            && !targetState.Disabled && targetState.Kind != ControlKind.Hidden)
        {
            bool labelPrevented = context.JsEngine is { } labelEngine && labelEngine.DispatchClick(node);
            if (labelPrevented) return true;
            ActivateAndDispatch(context, target, targetState, fragment: null, 0, 0, forwarded: true);
            return false;
        }
        context.FocusedControlId = null;
        context.FocusedElementId = null;
        return context.JsEngine is { } engine && engine.DispatchClick(node);
    }

    private static bool IsSummary(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && string.Equals(node.Name, "summary", StringComparison.OrdinalIgnoreCase)
        && node.Parent is { } parent && string.Equals(parent.Name, "details", StringComparison.OrdinalIgnoreCase);

    private static BrowserDocument.Node? EnclosingSummary(BrowserDocument.Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (IsSummary(current)) return current;
        return null;
    }

    /// <summary>A summary's activation, shared by the pointer and
    /// the keyboard: the summary takes focus, its click fires, and
    /// unless the click was prevented the details' open attribute
    /// flips and a toggle event fires on the details. The attribute
    /// is the whole state — box generation re-runs per layout, so
    /// the content appears or vanishes on the next relayout.
    /// (Chrome additionally queues toggle for script-driven open
    /// changes; here it fires on activation only.)</summary>
    private bool ActivateSummary(PageContext context, BrowserDocument.Node summary)
    {
        var details = summary.Parent!;
        context.FocusedControlId = null;
        context.FocusedElementId = summary.Id;
        bool prevented = context.JsEngine is { } engine && engine.DispatchClick(summary);
        if (!prevented && context.Document is { } document)
        {
            if (details.GetAttribute("open") is not null) document.RemoveAttribute(details, "open");
            else document.SetAttribute(details, "open", "");
            DispatchControlEvent(context, details.Id, "toggle");
        }
        return true;
    }

    /// <summary>Interactive content between the click target and its
    /// label (a link) takes the click itself; the label does not
    /// forward. Controls never reach this test — they are handled by
    /// the direct path first.</summary>
    private static bool InteractiveBetween(BrowserDocument.Node node, BrowserDocument.Node label)
    {
        for (var current = node; current is not null && current.Id != label.Id; current = current.Parent)
            if (current.Kind == BrowserNodeKind.Element && string.Equals(current.Name, "a", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// Focus + activation state for a control, then its click event,
    /// input/change when the activation changed state, and form
    /// behaviour (reset / submit) when the click was not prevented.
    /// Activation state changes land BEFORE the click event is
    /// dispatched, so handlers observe the new state, as in a browser.
    /// A forwarded (label) activation focuses and fires like a direct
    /// click but never opens a select popup and never repositions a
    /// range from the label's coordinates.
    /// </summary>
    private bool ActivateAndDispatch(PageContext context, BrowserDocument.Node node, ControlState state, Fragment? fragment, double x, double y, bool forwarded)
    {
        // The gauge elements take the click but never the focus.
        if (state.Kind is not (ControlKind.Progress or ControlKind.Meter))
        {
            context.FocusedControlId = node.Id;
            context.FocusedElementId = null;
            context.PageSelection = null; // focus moved into a control; its own selection rules apply
        }
        bool activated = false;
        switch (state.Kind)
        {
            case ControlKind.TextInput:
            case ControlKind.TextArea:
                state.Caret = state.SelectionAnchor = state.Value.Length;
                if (!forwarded && state.Kind == ControlKind.TextInput && PopupFormOf(context, state).Length > 0) OpenPopup(context, state);
                break;
            case ControlKind.Checkbox:
                state.Checked = !state.Checked;
                activated = true;
                break;
            case ControlKind.Radio:
                if (!state.Checked) { CheckRadio(context, state); activated = true; }
                break;
            case ControlKind.Range:
                if (!forwarded && fragment is not null)
                {
                    double min = AttrDouble(node, "min", 0), max = AttrDouble(node, "max", 100);
                    double travel = Math.Max(1, fragment.ContentBox.Width - 14);
                    double fraction = Math.Clamp((x - (fragment.ContentBox.X + 7)) / travel, 0, 1);
                    SetRangeValue(context, state, min + fraction * (max - min));
                    activated = true;
                }
                break;
            case ControlKind.Select:
                if (!forwarded) OpenPopup(context, state);
                break;
            case ControlKind.Color:
                OpenPopup(context, state);
                break;
        }
        bool prevented = context.JsEngine is { } engine && engine.DispatchClick(node);
        if (activated)
        {
            DispatchControlEvent(context, node.Id, "input");
            DispatchControlEvent(context, node.Id, "change");
        }
        // Form behaviour follows activation: a reset button restores
        // the form's defaults; a submit button (or image button) runs
        // submission with itself as the submitter.
        if (!prevented && FormOf(context, node) is { } form)
        {
            if (IsResetButton(node, state)) ResetForm(context, form);
            else if (IsSubmitButton(node, state))
            {
                (int X, int Y)? imageClick = !forwarded && fragment is not null && state.Kind == ControlKind.ImageButton
                    ? ((int)(x - fragment.BorderBox.X), (int)(y - fragment.BorderBox.Y)) : null;
                SubmitForm(context, form, node, imageClick);
            }
        }
        return prevented;
    }

    /// <summary>The page's canvas background: the html element's computed
    /// background-color, propagated to the whole canvas per CSS (the body's
    /// when html has none), white when the page sets neither.</summary>
    public SKColor PageBackground() => PageBackgroundFor(current);

    private SKColor PageBackgroundFor(PageContext? context) => PageBackgroundFor(context, context?.Styles);

    private SKColor PageBackgroundFor(PageContext? context, IReadOnlyDictionary<string, ComputedStyle>? styles)
    {
        if (context?.Document is not { } document || styles is null) return SKColors.White;
        var root = document.DocumentNode.Children.FirstOrDefault(n => n.Kind == BrowserNodeKind.Element);
        if (root is not null && ColorOf(root) is { } rootColor) return rootColor;
        var body = document.Descendants(document.DocumentNode)
            .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && string.Equals(n.Name, "body", StringComparison.OrdinalIgnoreCase));
        return body is not null && ColorOf(body) is { } bodyColor ? bodyColor : SKColors.White;

        SKColor? ColorOf(BrowserDocument.Node element)
        {
            if (styles.TryGetValue(element.Id, out var style) && style.Get("background-color") is { } raw
                && CssColor.TryParse(raw, out var color) && color.A > 0)
                return new SKColor((byte)(color.R * 255), (byte)(color.G * 255), (byte)(color.B * 255), (byte)(color.A * 255));
            return null;
        }
    }

    private int firstPaintLoggedGeneration;

    // Per-(layout, styles) box-shadow node set for the painter's cull
    // fast path; recomputed only when either reference changes.
    private LayoutResult? shadowCacheLayout;
    private IReadOnlyDictionary<string, ComputedStyle>? shadowCacheStyles;
    private HashSet<string>? shadowCacheNodes;

    private IReadOnlySet<string> ShadowNodesFor(PageContext context, LayoutResult layout)
    {
        if (!ReferenceEquals(shadowCacheLayout, layout) || !ReferenceEquals(shadowCacheStyles, context.Styles))
        {
            shadowCacheLayout = layout;
            shadowCacheStyles = context.Styles;
            shadowCacheNodes = FragmentPainter.ComputeShadowNodes(context.Styles!);
        }
        return shadowCacheNodes!;
    }

    /// <summary>Paints at the given viewport width, relayouting first if needed.</summary>
    /// <summary>Prototype, scrolling programme Report 2: when the
    /// engine gate is unavailable, paint the last committed state
    /// gate-free instead of blocking the caller. Enabled by
    /// NCT_SNAPSHOT_PAINT=1. Public so the Checks harness can toggle
    /// it in-process.</summary>
    public static bool SnapshotPaintEnabled = Environment.GetEnvironmentVariable("NCT_SNAPSHOT_PAINT") != "0";

    /// <summary>Document-execution owner prototype (scrolling
    /// programme, Report 5, WS1): when enabled, a per-context owner
    /// thread executes the settled page's task queue and the shell's
    /// pump only signals it. Enabled by NCT_OWNER_PUMP=1. Public so
    /// the Checks harness can toggle it in-process.</summary>
    public static bool OwnerPumpEnabled = Environment.GetEnvironmentVariable("NCT_OWNER_PUMP") != "0";

    /// <summary>Owner-queue input dispatch (scrolling programme,
    /// Report 7, WS2 prototype; NCT_OWNER_INPUT=1, effective only
    /// together with the owner pump and a claimed owner): pointer
    /// input is ENQUEUED to the document's execution owner instead
    /// of being dispatched synchronously by the UI thread. The UI
    /// thread posts the input (target coordinates and the document's
    /// identity - its context) and returns immediately: it never
    /// waits for the engine gate and never executes page JS. The
    /// owner thread processes the item - target resolution, control
    /// activation, listener dispatch, default actions - under the
    /// engine gate with task/checkpoint semantics, and the outcomes
    /// the shell acts on (link navigation, focus follow-up) are
    /// raised as events for the shell to marshal back to the UI
    /// thread. Input whose document retired before processing is
    /// discarded by identity check, on the owner thread. This is the
    /// correction for the Report 6 measurement: a click during an
    /// 8 s page callback took 14,907 ms end-to-end because the UI
    /// thread waited ~6.5 s for the gate and then ran the handler
    /// itself for its own 8 s.</summary>
    public static bool OwnerInputEnabled = Environment.GetEnvironmentVariable("NCT_OWNER_INPUT") != "0";

    private long queuedInputsProcessed;
    private long queuedInputsDiscarded;

    /// <summary>Queued clicks the owner processed (Report 7, WS2
    /// diagnostics).</summary>
    public long QueuedInputsProcessed => System.Threading.Interlocked.Read(ref queuedInputsProcessed);

    /// <summary>Queued clicks discarded because their document had
    /// retired before the owner reached them.</summary>
    public long QueuedInputsDiscarded => System.Threading.Interlocked.Read(ref queuedInputsDiscarded);

    /// <summary>The thread that processed the most recent queued
    /// click - the acceptance evidence that page callbacks run on
    /// the owner thread, not the UI thread.</summary>
    public int LastQueuedInputThreadId { get; private set; }

    /// <summary>True when the most recent DispatchClick call queued
    /// instead of dispatching. Read by the shell immediately after
    /// the call, on the calling (UI) thread - the only thread that
    /// calls DispatchClick in queued mode (the debug endpoint
    /// marshals onto it), so the flag needs no synchronization of
    /// its own in this prototype.</summary>
    public bool DispatchClickWasQueued { get; private set; }

    /// <summary>A queued click's link default action, decided on the
    /// owner thread AFTER the page's handlers ran (so a prevented
    /// click raises nothing). The argument is the absolute target
    /// URI. Raised on the owner thread; the shell marshals.</summary>
    public event Action<string>? LinkNavigationRequested;

    /// <summary>A queued click finished processing on the owner
    /// thread (focus and control state are settled). Raised on the
    /// owner thread; the shell marshals its focus follow-up.</summary>
    public event Action? QueuedInputProcessed;

    /// <summary>Spatial fragment index (scrolling programme,
    /// Report 5, WS2; DEFAULT-ON activation Report 8, WS1): each
    /// committed layout of at least FragmentIndexMinFragments
    /// fragments gets a band index that paints pre-filter through.
    /// Enabled by default; NCT_FRAG_INDEX=0 is the diagnostic /
    /// rollback opt-out and NCT_FRAG_INDEX=1 an explicit on. Public
    /// so the Checks harness can toggle it in-process.</summary>
    public static bool FragmentIndexEnabled = Environment.GetEnvironmentVariable("NCT_FRAG_INDEX") != "0";

    /// <summary>Test seams for the layout-ownership regression
    /// (scrolling programme, Report 7, WS1): invoked inside every full
    /// layout - at entry, after the cache check, and at the
    /// publication point, just before the new state is published.
    /// Null in production; the Checks harness installs them to force
    /// the exact interleavings the Report 6 lifecycle run hit by
    /// chance, deterministically.</summary>
    public static Action<int>? RelayoutEnteredHook;
    public static Action<int>? RelayoutPublishingHook;

    /// <summary>The current page context (diagnostics/tests: the
    /// layout-ownership counters and the committed-state bundle).</summary>
    public PageContext? CurrentContext => current;

    /// <summary>Below this fragment count the traversal is already
    /// cheap and the index does not pay for its construction.</summary>
    public const int FragmentIndexMinFragments = 1000;

    /// <summary>The navigation -&gt; settled ownership transfer: called
    /// by the pipeline when a navigation's script stage completes.
    /// No-op when owner mode is off or the page never created an
    /// engine (only the JSC-unavailable configuration reaches the
    /// settle engineless: since the scriptless-lifecycle fix the
    /// pass ensures an engine for every document).</summary>
    private void SettleOwnership(PageContext context)
    {
        if (!OwnerPumpEnabled) return;
        // Record FIRST, on the context, unconditionally: a settle
        // for a context whose owner does not exist yet is NOT
        // complete - it is PendingTransfer, and the transfer replays
        // when the owner is created (Report 8, WS2). When an owner
        // does exist the transfer is delivered as before (and the
        // owner's own transition is idempotent).
        var hadOwner = context.RecordSettleOwnership();
        if (context.ExecutionOwner is { } owner) owner.TransferToSettled();
        else if (!hadOwner)
            BrowserDebugLog.Log("owner", $"settle recorded as PendingTransfer: no owner yet (gen={context.Generation})");
    }

    /// <summary>Control paint info captured during gated paints of the
    /// current context's committed layout; snapshot paints read it
    /// instead of walking the live document. Cleared on publish.</summary>
    private readonly Dictionary<string, ControlPaintInfo> committedControlPaint = new();
    private readonly object committedControlPaintGate = new();

    private sealed record SnapshotPaintState(
        PageContext Context,
        LayoutResult Layout,
        IReadOnlyDictionary<string, ComputedStyle> Styles,
        IReadOnlyDictionary<string, SKMatrix>? Transforms,
        SKColor Background,
        IReadOnlyDictionary<string, Nct.Layout.Rect>? LegendGaps,
        IReadOnlyDictionary<int, SKPicture>? SvgPictures,
        IReadOnlyDictionary<int, ComputedStyle>? TextDecorations);

    /// <summary>Paints into either rung (G1): the surface abstraction
    /// carries the canvas, and the submit happens in the finally so
    /// every painted path presents.</summary>
    public void Paint(IPageSurface surface, double viewportWidth, SKRect? visibleRect = null, double viewportHeight = 768)
    {
        ArgumentNullException.ThrowIfNull(surface);
        try { PaintCanvas(surface.Canvas, viewportWidth, visibleRect, surface, viewportHeight); }
        finally { surface.Flush(); }
    }

    public void Paint(SKCanvas canvas, double viewportWidth, SKRect? visibleRect = null, double viewportHeight = 768) =>
        Paint(new CpuSurface(canvas), viewportWidth, visibleRect, viewportHeight);

    private void PaintCanvas(SKCanvas canvas, double viewportWidth, SKRect? visibleRect = null, IPageSurface? surface = null, double viewportHeight = 768)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        SetViewport(viewportWidth, viewportHeight);
        // The GPU rung paints collected images from their
        // surface-resident texture (G3); every other path keeps
        // the CPU lookup.
        var images = surface is GpuSurface gpu && current is { } imageContext ? GpuImageLookupFor(imageContext, gpu) : null;
        // Painting walks the document (transform composition, child
        // frames) as well as the layout snapshot: the same gate as
        // Relayout, held across the whole paint.
        if (current?.JsEngine?.SyncRoot is { } sync)
        {
            if (SnapshotPaintEnabled)
            {
                if (!Monitor.TryEnter(sync, 0))
                {
                    WheelTrace.Log($"paint dispatch: gate busy at entry, snapshot path (gen={current?.Generation})");
                    PaintSnapshot(canvas, viewportWidth, visibleRect, images, viewportHeight);
                    return;
                }
                WheelTrace.Log($"paint dispatch: gate acquired at entry (gen={current?.Generation})");
                try { PaintCore(canvas, viewportWidth, visibleRect, null, images, viewportHeight); }
                finally { Monitor.Exit(sync); }
                return;
            }
            if (WheelTrace.Enabled)
            {
                var waitWatch = System.Diagnostics.Stopwatch.StartNew();
                lock (sync)
                {
                    var waited = waitWatch.ElapsedMilliseconds;
                    var coreWatch = System.Diagnostics.Stopwatch.StartNew();
                    PaintCore(canvas, viewportWidth, visibleRect, null, images, viewportHeight);
                    WheelTrace.Log($"paint gateWait={waited}ms core={coreWatch.ElapsedMilliseconds}ms width={viewportWidth:F0}");
                }
                return;
            }
            lock (sync) { PaintCore(canvas, viewportWidth, visibleRect, null, images, viewportHeight); }
            return;
        }
        PaintCore(canvas, viewportWidth, visibleRect, null, images, viewportHeight);
    }

    /// <summary>Gate-free paint of the committed state. Reads only the
    /// context's committed fields (captured under the gate at layout
    /// time), the ResourceGate-guarded image lookup and the control
    /// info cached by gated paints; holds a paint lease so a
    /// concurrent publish defers resource teardown until the paint
    /// finishes. Child frames, popups and the
    /// selection highlight are skipped for the frame (they walk the
    /// live document); the next gated paint repaints everything and is
    /// the recovery rendering.</summary>
    private void PaintSnapshot(SKCanvas canvas, double viewportWidth, SKRect? visibleRect, Func<string, SKImage?>? images = null, double viewportHeight = 768)
    {
        var context = current;
        WheelTrace.Log($"snapshot paint attempt gen={context?.Generation} committed={context?.Committed is not null}");
        if (context?.Committed is not { } committed) return;
        using var lease = context.AcquirePaintLease();
        if (lease is null) return;
        WheelTrace.Log($"snapshot paint gen={context.Generation}");
        var state = new SnapshotPaintState(context, committed.Layout, committed.Styles, committed.Transforms,
            committed.Background, committed.LegendGaps, committed.SvgPictures, committed.TextDecorations);
        PaintCore(canvas, viewportWidth, visibleRect, state, images, viewportHeight);    }

    public void PaintSnapshotForChecks(SKCanvas canvas, double viewportWidth, SKRect? visibleRect = null)
        => PaintSnapshot(canvas, viewportWidth, visibleRect);

    private ControlPaintInfo? ControlPaintFor(PageContext context, string nodeId, LayoutResult paintedLayout, SnapshotPaintState? snapshot)
    {
        if (snapshot is not null)
        {
            lock (committedControlPaintGate) return committedControlPaint.TryGetValue(nodeId, out var cached) ? cached : null;
        }
        var info = ControlPaintOf(context, nodeId);
        if (info is not null && ReferenceEquals(paintedLayout, context.Committed?.Layout))
            lock (committedControlPaintGate) committedControlPaint[nodeId] = info;
        return info;
    }

    /// <summary>The paint path's relayout under snapshot painting:
    /// false when the engine gate is held elsewhere, in which case
    /// the caller paints the committed state instead of blocking.
    /// (The blocking point is Relayout's gate acquisition, not Paint's
    /// entry: a first paint can enter while the engine does not exist
    /// yet and only meet the gate here.)</summary>
    private bool TryPaintRelayout(double viewportWidth, double viewportHeight, out LayoutResult? layout)
    {
        layout = null;
        var context = current;
        if (context is null) return false;
        if (context.JsEngine?.SyncRoot is { } sync)
        {
            if (!Monitor.TryEnter(sync, 0)) { WheelTrace.Log("paint relayout: gate busy, snapshot fallback"); return false; }
            try
            {
                if (!Monitor.TryEnter(context.LayoutGate, 0)) { WheelTrace.Log("paint relayout: layout in progress, snapshot fallback"); return false; }
                WheelTrace.Log("paint relayout: gate acquired");
                try { layout = RelayoutCore(context, viewportWidth, viewportHeight, ungated: false, refreshCommittedAnimation: true); }
                finally { Monitor.Exit(context.LayoutGate); }
            }
            finally { Monitor.Exit(sync); }
            return true;
        }
        // No engine yet (or a scriptless page): the LayoutGate is
        // the only serializer, and it is TRIED, never waited on. A
        // layout already in progress makes this paint fall back to
        // the committed state instead of running a second,
        // unserialized layout - the pre-Report-7 behaviour in this
        // branch was exactly the Report 6 defect's shape (two
        // layouts, no lock at all, one shared control dictionary).
        if (!Monitor.TryEnter(context.LayoutGate, 0)) { WheelTrace.Log("paint relayout: layout in progress, snapshot fallback"); return false; }
        WheelTrace.Log("paint relayout: no engine yet, layout gate acquired");
        try { layout = RelayoutCore(context, viewportWidth, viewportHeight, ungated: true, refreshCommittedAnimation: true); }
        finally { Monitor.Exit(context.LayoutGate); }
        return true;
    }

    /// <summary>G5 animation fast path: when the only change since
    /// the committed paint is the animation clock, resample the
    /// overlay and re-composite over retained layers — no cascade,
    /// no layout, no retained repaints for transform/opacity-only
    /// frames. Returns false the moment anything else changed (or
    /// could have), so the full path stays the default: an
    /// ineligible frame costs one overlay resample. The overlay gate
    /// (transform/opacity only) plus the clip/mask bail below are the
    /// whole contract; every other input is the committed
    /// generation's. A null band index on this path is deliberate:
    /// the committed index was built under the old transforms. The
    /// advanced styles, transforms, and bundle are republished, so
    /// style and snapshot readers never see a stale frame.</summary>
    private bool TryPaintAnimationFrame(SKCanvas canvas, double viewportWidth, SKRect? visibleRect, Func<string, SKImage?>? images)
    {
        var context = current;
        if (context is null || context.Document is not { } document) return false;
        if (context.Committed is not { } committed || committed.Layout is null) return false;
        if (!context.Animations.HasRunning) return false;
        if (context.ChildFrames.Count > 0) return false;
        if (context.StyleRevision != context.LaidOutStyleRevision
            || document.LayoutEpoch != context.LaidOutLayoutEpoch
            || context.ImageRevision != context.LaidOutImageRevision
            || context.FrameRevision != context.LaidOutFrameRevision) return false;
        // Mirrors Relayout's own call below (default 768 height):
        // a resized viewport needs the full path.
        if (Math.Abs(context.LaidOutWidth - viewportWidth) >= 0.5
            || Math.Abs(context.LaidOutHeight - 768) >= 0.5) return false;
        var interaction = new InteractionState(context.HoveredNodeId, context.FocusedControlId, context.ActiveNodeId,
            context.Uri is { Fragment.Length: > 1 } uri ? Uri.UnescapeDataString(uri.Fragment[1..]) : null);
        if (context.LaidOutInteraction != interaction) return false;
        var overlay = context.Animations.Resample(AnimationNow);
        foreach (var (_, props) in overlay)
            foreach (var (property, _) in props)
                if (!string.Equals(property, "transform", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(property, "opacity", StringComparison.OrdinalIgnoreCase))
                    return false;
        // Clip and mask ops bake the animated node's own transform
        // at paint time: a retained image would carry the old one.
        // An animated node with its own clip/mask op takes the full
        // path; every other node's matrices are unchanged, so the
        // committed effects plan stays exactly valid.
        if (committed.Effects is { } fx && overlay.Count > 0)
        {
            var animated = new HashSet<string>(overlay.Keys, StringComparer.Ordinal);
            var chains = fx.Chains;
            for (var i = 0; i < committed.Layout.Fragments.Count && i < chains.Length; i++)
            {
                if (committed.Layout.Fragments[i].SourceNodeId is not { } sid || !animated.Contains(sid)) continue;
                foreach (var op in chains[i])
                    if ((op.Kind == CssVisualEffects.EffectKind.Clip || op.Kind == CssVisualEffects.EffectKind.Mask)
                        && string.Equals(op.NodeId, sid, StringComparison.Ordinal))
                        return false;
            }
        }
        var styles = new Dictionary<string, ComputedStyle>(committed.Styles, StringComparer.Ordinal);
        foreach (var (nodeId, animated) in overlay)
        {
            if (!styles.TryGetValue(nodeId, out var baseStyle)) return false;
            var merged = baseStyle.ToEffectiveDictionary();
            foreach (var (property, value) in animated) merged[property] = value;
            styles[nodeId] = new ComputedStyle(merged, baseStyle.MarginTopFromUserAgent, baseStyle.MarginBottomFromUserAgent);
        }
        images ??= ImageLookupFor(context);
        var selectionRects = context.Document is { } paintDocument && ValidSelection(context) is { } paintSelection
            ? SelectionGeometry.SelectionRects(committed.Layout, paintDocument, paintSelection) : null;
        var animationFindRects = context.Document is { } findDocument && ValidFindHighlights(context) is { } animationFind
            ? SelectionGeometry.FindRects(committed.Layout, findDocument, animationFind.Matches, animationFind.Active) : null;
        if (!ReferenceEquals(compositorContext, context)) { Layers.Reset(); compositorContext = context; }
        var transforms = CssTransform.ComposeMap(document, styles, committed.Layout);
        Layers.Paint(document, committed.Layout, styles, fontFamily: null, images: images, background: committed.Background, svgRoots: context.SvgRoots, controls: nodeId => ControlPaintFor(context, nodeId, committed.Layout, null), popup: PopupPaintOf(context),
            selectionRect: fragment => selectionRects is not null && selectionRects.TryGetValue(fragment, out var r) ? r : null,
            findRects: fragment => animationFindRects is not null && animationFindRects.TryGetValue(fragment, out var list) ? list : null,
            shadowNodes: ShadowNodesFor(context, committed.Layout),
            composedTransforms: transforms, legendGaps: null,
            bandIndex: null, effectsPlan: committed.Effects,
            backgroundImages: images, viewportWidth, context.GlBridge, canvas, visibleRect,
            canvasEpoch: context.CanvasStore.MutationEpoch, imageRevision: context.ImageRevision, findRevision: context.FindRevision);
        // Republish the advanced generation (a paint failure keeps
        // the old one, like the layout publication point): style and
        // snapshot readers see the sampled values and transforms.
        // The band index is dropped (it was built under the old
        // transforms; snapshots fall back to the full walk); the
        // effects plan object is still exactly valid (animated nodes
        // carry no clip/mask ops, every other matrix is unchanged).
        context.Styles = styles;
        context.Committed = new PageContext.CommittedState(committed.Layout, styles, transforms,
            committed.Background, committed.LegendGaps, null, committed.Effects, committed.SvgPictures, committed.TextDecorations);
        WheelTrace.Log($"paintcore animation-fastpath gen={context.Generation} composite-only={Layers.LastCompositeOnly} repainted={Layers.LastRepaintedLayers}");
        return true;
    }

    private void PaintCore(SKCanvas canvas, double viewportWidth, SKRect? visibleRect = null, SnapshotPaintState? snapshot = null, Func<string, SKImage?>? images = null, double viewportHeight = 768)
    {
        if (snapshot is not null && !ReferenceEquals(current, snapshot.Context)) return;
        if (snapshot is null && TryPaintProvisional(canvas, viewportWidth, visibleRect, images)) return;
        if (snapshot is null && current is { Layout: null, Provisional: null } firstContext
            && Monitor.TryEnter(firstContext.LayoutGate, 0))
        {
            try
            {
                if (ReferenceEquals(current, firstContext) && firstContext.Layout is null && firstContext.Provisional is null)
                {
                    var firstViewport = RequestedViewport();
                    var firstSync = firstContext.JsEngine?.SyncRoot;
                    RelayoutCore(firstContext, firstViewport.Width, firstViewport.Height,
                        ungated: firstSync is null || !Monitor.IsEntered(firstSync), prefixOnly: true);
                    if (TryPaintProvisional(canvas, viewportWidth, visibleRect, images)) return;
                }
            }
            finally { Monitor.Exit(firstContext.LayoutGate); }
        }
        LayoutResult? laidOut;
        if (snapshot is not null) laidOut = snapshot.Layout;
        else if (SnapshotPaintEnabled)
        {
            if (!TryPaintRelayout(viewportWidth, viewportHeight, out var tryLayout))
            {
                PaintSnapshot(canvas, viewportWidth, visibleRect, images, viewportHeight);
                return;
            }
            laidOut = tryLayout;
        }
        else if (TryPaintAnimationFrame(canvas, viewportWidth, visibleRect, images)) return;
        else laidOut = Relayout(viewportWidth, viewportHeight, refreshCommittedAnimation: true);
        if (laidOut is not null && current is { } context && (snapshot?.Styles ?? context.Styles) is { } styles)
        {
            images ??= ImageLookupFor(context);
            WheelTrace.Log($"paintcore layout ready gen={context.Generation} fragments={laidOut.Fragments.Count}");
            var paintTrace = snapshot is null ? context.Trace.Start("Paint", context.TraceRoot) : -1;
            var paintWatch = snapshot is null && PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
            try
            {
                var selectionRects = snapshot is null && context.Document is { } paintDocument && ValidSelection(context) is { } paintSelection
                    ? SelectionGeometry.SelectionRects(laidOut, paintDocument, paintSelection) : null;
                var findRects = snapshot is null && context.Document is { } findDocument && ValidFindHighlights(context) is { } find
                    ? SelectionGeometry.FindRects(laidOut, findDocument, find.Matches, find.Active) : null;
                if (snapshot is null)
                {
                    if (!ReferenceEquals(compositorContext, context)) { Layers.Reset(); compositorContext = context; }
                    Layers.Paint(context.Document, laidOut, styles, fontFamily: null, images: images, background: PageBackground(), svgRoots: context.SvgRoots, controls: nodeId => ControlPaintFor(context, nodeId, laidOut, null), popup: PopupPaintOf(context),
                        selectionRect: fragment => selectionRects is not null && selectionRects.TryGetValue(fragment, out var r) ? r : null,
                        findRects: fragment => findRects is not null && findRects.TryGetValue(fragment, out var list) ? list : null,
                        shadowNodes: ShadowNodesFor(context, laidOut),
                        composedTransforms: context.Committed?.Transforms, legendGaps: null,
                        bandIndex: context.Committed is { } committedForPaint && ReferenceEquals(laidOut, committedForPaint.Layout) ? committedForPaint.FragmentIndex : null,
                        effectsPlan: context.Committed is { } committedForFx && ReferenceEquals(laidOut, committedForFx.Layout) ? committedForFx.Effects : null,
                        backgroundImages: images, viewportWidth, context.GlBridge, canvas, visibleRect,
                        canvasEpoch: context.CanvasStore.MutationEpoch, imageRevision: context.ImageRevision, findRevision: context.FindRevision);
                }
                else FragmentPainter.Paint(canvas, laidOut, styles, images: images, backgroundImages: images, background: snapshot?.Background ?? PageBackground(), svgRoots: snapshot is null ? context.SvgRoots : null, document: snapshot is null ? context.Document : null, controls: nodeId => ControlPaintFor(context, nodeId, laidOut, snapshot), popup: snapshot is null ? PopupPaintOf(context) : null,
                    selectionRect: fragment => selectionRects is not null && selectionRects.TryGetValue(fragment, out var r) ? r : null,
                    findRects: fragment => findRects is not null && findRects.TryGetValue(fragment, out var list) ? list : null,
                    cullRect: visibleRect, shadowNodes: snapshot is null ? ShadowNodesFor(context, laidOut) : null,
                    composedTransforms: snapshot?.Transforms ?? context.Committed?.Transforms, legendGaps: snapshot?.LegendGaps,
                    bandIndex: context.Committed is { } committedForPaint && ReferenceEquals(laidOut, committedForPaint.Layout) ? committedForPaint.FragmentIndex : null,
                    effectsPlan: context.Committed is { } committedForFx && ReferenceEquals(laidOut, committedForFx.Layout) ? committedForFx.Effects : null,
                    svgPictures: snapshot?.SvgPictures, textDecorations: snapshot?.TextDecorations);
                WheelTrace.Log("paintcore fragments painted");
                if (PaintTrace.Enabled)
                    BrowserDebugLog.Log("painttrace", $"gen={context.Generation} snapshot={snapshot is not null} visited={PaintTrace.Visited} drawn={PaintTrace.Drawn} culled={PaintTrace.Culled} textFrag={PaintTrace.TextFragments} segments={PaintTrace.Segments} glyphs={PaintTrace.Glyphs} textMs={PaintTrace.TextMs} shapeMs={PaintTrace.ShapeMs} drawMs={PaintTrace.DrawMs} composeMs={PaintTrace.ComposeMs} composeEntries={PaintTrace.ComposeEntries} composeAlloc={PaintTrace.ComposeAllocBytes} images={PaintTrace.Images} controls={PaintTrace.Controls}");
                if (snapshot is null)
                {
                    PaintChildFrames(canvas, context, visibleRect);
                    context.Trace.End(paintTrace, detail: $"fragments={laidOut.Fragments.Count}");
                    if (paintWatch is not null) { paintWatch.Stop(); BrowserDebugLog.Log("paint", $"gen={context.Generation} full={paintWatch.ElapsedMilliseconds}ms fragments={laidOut.Fragments.Count}"); }
                }
            }
            catch (Exception ex) { if (snapshot is null) context.Trace.End(paintTrace, TraceState.Failed, ex.Message); throw; }
            if (snapshot is null && firstPaintLoggedGeneration != context.Generation)
            {
                firstPaintLoggedGeneration = context.Generation;
                Stage(context, "firstpaint");
            }
        }
        else if (snapshot is null) canvas.Clear(SKColors.White);
    }

    private bool TryPaintProvisional(SKCanvas canvas, double viewportWidth, SKRect? visibleRect, Func<string, SKImage?>? images = null)
    {
        var context = current;
        if (context?.Document is not { } document || context.Provisional is not { } prefix) return false;
        images ??= ImageLookupFor(context);
        using var lease = context.AcquirePaintLease();
        if (lease is null) return false;
        if (!Monitor.TryEnter(context.LayoutGate, 0)) return false;
        try
        {
        if (!ReferenceEquals(context.Provisional, prefix)) return false;
        var viewport = RequestedViewport();
        var interaction = new InteractionState(context.HoveredNodeId, context.FocusedControlId, context.ActiveNodeId,
            context.Uri is { Fragment.Length: > 1 } uri ? Uri.UnescapeDataString(uri.Fragment[1..]) : null,
            LiveCheckedIdsOf(context, document));
        if (!ReferenceEquals(current, context) || document.LayoutEpoch != prefix.LayoutEpoch
            || context.StyleRevision != prefix.StyleRevision || context.ImageRevision != prefix.ImageRevision
            || context.FrameRevision != prefix.FrameRevision || context.AnimationRevision != prefix.AnimationRevision
            || interaction != prefix.Interaction || Math.Abs(viewportWidth - prefix.ViewportWidth) >= 0.5
            || Math.Abs(viewport.Height - prefix.ViewportHeight) >= 0.5)
        {
            context.DiscardProvisional(prefix);
            BrowserDebugLog.Log("layout", $"prefix discarded gen={context.Generation} reason=stale");
            return false;
        }
        if (visibleRect is { } rect && (rect.Bottom <= 0 || rect.Top >= prefix.StopY)) return false;
        if (!OverflowClip.OnlyEmptyRules(document, prefix.Boxes, prefix.Styles))
        {
            context.DiscardProvisional(prefix);
            BrowserDebugLog.Log("layout", $"prefix discarded gen={context.Generation} reason=overflow-proof");
            return false;
        }
        if (!FragmentPainter.PaintProvisional(canvas, context, prefix, images,
            PageBackgroundFor(context, prefix.Styles), context.SvgRoots, document, nodeId => ControlPaintOf(context, nodeId),
            visibleRect, FragmentPainter.ComputeShadowNodes(prefix.Styles), images))
        {
            context.DiscardProvisional(prefix);
            return false;
        }
        if (firstPaintLoggedGeneration != context.Generation)
        {
            firstPaintLoggedGeneration = context.Generation;
            Stage(context, "firstpaint");
        }
        prefix.Painted.TrySetResult(true);
        return true;
        }
        finally { Monitor.Exit(context.LayoutGate); }
    }

    /// <summary>Renders the current page to a PNG at the given width (export/tests).
    /// The bitmap is at least the last known viewport height tall, filled with
    /// the page background, so it compares against a browser viewport shot.</summary>
    public byte[] RenderPng(double viewportWidth)
    {
        // The export paint walks the live document (the painter's
        // Descendants reads), so it takes the engine gate like
        // Paint does -- the ungated form is the LC-69 firing
        // shape proven at RecordPicture below.
        return WithEngineGate(() => RenderPngCore(viewportWidth));
    }

    private byte[] RenderPngCore(double viewportWidth)
    {
        var currentLayout = RelayoutPreserveHeight(viewportWidth) ?? throw new InvalidOperationException("No page is loaded.");
        var context = current!;
        return FragmentPainter.RenderPng(currentLayout, context.Styles!, viewportWidth, images: ImageLookupFor(context), backgroundImages: ImageLookupFor(context),
            background: PageBackground(), minHeight: LastViewportHeight, svgRoots: context.SvgRoots, document: context.Document, controls: nodeId => ControlPaintOf(context, nodeId), popup: PopupPaintOf(context));
    }

    /// <summary>Record the page paint operations for replay or export. The caller owns the picture.
    /// A cull rect limits recording to intersecting fragments (an exact
    /// subset for replay clipped to that rect: box-shadow/filter
    /// fragments are never culled and paint order is unchanged); null
    /// records everything, as exporters need.</summary>
    public SKPicture RecordPicture(double viewportWidth, SKRect? cullRect = null)
    {
        // The recorded paint enumerates the live document (the
        // painter reads Descendants, e.g. for fieldset legends),
        // so it takes the engine gate like Paint does. Ungated,
        // a due timer firing mid-paint tears the enumeration:
        // the LC-69 field firings trace here (RecordPicture ->
        // FragmentPainter.Paint -> FieldsetLegendGap ->
        // BrowserDocument.Descendants, "Collection was
        // modified"), escaping the headless capture before the
        // compare walk is ever reached.
        return WithEngineGate(() => RecordPictureCore(viewportWidth, cullRect));
    }

    private SKPicture RecordPictureCore(double viewportWidth, SKRect? cullRect = null)
    {
        var layout = RelayoutPreserveHeight(viewportWidth) ?? throw new InvalidOperationException("No page is loaded.");
        var context = current!;
        var height = Math.Max(1, Math.Ceiling(Math.Max(layout.ContentHeight, LastViewportHeight)));
        var paintWatch = System.Diagnostics.Stopwatch.StartNew();
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(new SKRect(0, 0, (float)viewportWidth, (float)height));
        FragmentPainter.Paint(canvas, layout, context.Styles!, images: ImageLookupFor(context), backgroundImages: ImageLookupFor(context),
            background: PageBackground(), svgRoots: context.SvgRoots, document: context.Document,
            controls: nodeId => ControlPaintOf(context, nodeId), popup: PopupPaintOf(context), cullRect: cullRect);
        PaintChildFrames(canvas, context);
        var picture = recorder.EndRecording();
        paintWatch.Stop();
        BrowserDebugLog.Log("layout", $"[shot] stage paint elapsed={paintWatch.ElapsedMilliseconds}ms fragments={layout.Fragments.Count} height={height} culled={cullRect is not null}");
        return picture;
    }

    /// <summary>If the point hits a fragment whose node is inside an anchor with
    /// an href, returns the absolute target URI; otherwise null.</summary>
    public string? HitTestLink(double x, double y) => HitTestLinkInfo(x, y)?.Url;

    public LinkHit? HitTestLinkInfo(double x, double y)
    {
        var context = current;
        return context is null ? null : HitTestLinkInfo(context, x, y);
    }

    internal string? HitTestLink(PageContext context, double x, double y) => HitTestLinkInfo(context, x, y)?.Url;

    internal LinkHit? HitTestLinkInfo(PageContext context, double x, double y)
    {
        if (context.Layout is not { } layout || context.Document is not { } document) return null;
        var fragment = HitFragment(layout, x, y);
        if (fragment is null) return null;
        var node = document.GetById(fragment.SourceNodeId)
                   ?? (document.DocumentNode.Id == fragment.SourceNodeId ? document.DocumentNode : null);
        for (var node2 = node; node2 is not null; node2 = node2.Parent)
        {
            if (node2.Kind == BrowserNodeKind.Element
                && string.Equals(node2.Name, "a", StringComparison.OrdinalIgnoreCase)
                && node2.GetAttribute("href") is { Length: > 0 } href)
            {
                var download = node2.GetAttribute("download");
                return new LinkHit(context.Uri is null ? href : new Uri(context.Uri, href).ToString(), download is not null,
                    string.IsNullOrWhiteSpace(download) ? null : download);
            }
        }
        return null;
    }

    private static string TextOf(BrowserDocument.Node element)
    {
        var builder = new StringBuilder();
        foreach (var child in element.Children)
            if (child.Kind == BrowserNodeKind.Text) builder.Append(child.Text);
        return builder.ToString();
    }

    private static string Decode(FetchedPage page) => TextDecoding.DecodeBytes(page.Bytes, page.CharacterSet);

    public void Dispose()
    {
        lock (gate)
        {
            current?.Dispose();
            current = null;
            building?.Dispose();
            building = null;
        }
        TerminateAllWorkers();
        try { serviceWorkerRegistry.Dispose(); }
        catch { /* teardown stays best-effort */ }
        workScheduler.Dispose();
        measurer.Dispose();
    }
}
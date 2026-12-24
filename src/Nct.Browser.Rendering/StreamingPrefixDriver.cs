using System.Diagnostics;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

/// <summary>Stage 4 Step 4: streaming import with per-boundary script
/// execution and gated prefix presentation.
///
/// The driver feeds the native chunk session in boundary-preserving
/// segments and reconciles the live importing document after every
/// feed unit. Each unit ends at a script boundary (or a size cap),
/// so the recorded script boundaries execute against exactly their
/// parser frontier: later input is absent, earlier mutations and
/// writes are in. document.write pushes an input frame above the
/// suspended original frame; frames drain top-first, so nested
/// writes and scripts run synchronously inside the write call.
///
/// Prefixes present for the settled frontier: no unsettled external
/// stylesheet, no non-plain style, and no queued async/defer/module
/// script. Blocking scripts execute at their boundary and settle
/// the frontier; exactly one prefix presents per import at most,
/// and later bytes invalidate it (full-import fallback).</summary>
internal sealed class StreamingPrefixDriver
{
    /// <summary>Checks hook: fired synchronously after each prefix
    /// presentation, with the importing context and frontier bytes.</summary>
    public static Action<PageContext, long>? FrontierPresentedForChecks;

    readonly BrowserPageView view;
    readonly Stopwatch clock = Stopwatch.StartNew();

    sealed class Frame(byte[] bytes)
    {
        public readonly byte[] Bytes = bytes;
        public readonly List<(int Offset, int Length)> Segments = LexborStreamingParser.SplitSegments(bytes);
        public int SegmentIndex;
    }
    readonly Stack<Frame> frames = new();

    // Nested-drain state: the live import's session, mirror, pass
    // and coordinates, published while ImportAsync runs so a
    // document.write binding (executing inside a boundary's
    // Evaluate on the import thread) can synchronously drain its
    // own write frame — parse, sync, nested boundaries — before
    // the write call returns, per the contract's section 4. Null
    // outside an import: a write then has no insertion point and
    // is ignored (no implicit document.open in this subset).
    LexborStreamingParser.Session? activeSession;
    StreamingImport? activeMirror;
    LexborJournalTree? activeJournal;
    bool activeJournalEnabled;
    BrowserPageView.ScriptPass? activePass;
    PageContext? activeContext;
    Uri? activeBaseUri;
    CancellationToken activeToken;
    int nextBoundaryIndex;
    long feedUs, syncUs, scriptUs;
    internal bool NestedAbort { get; private set; }
    internal Exception? NestedError { get; private set; }

    public StreamingPrefixDriver(BrowserPageView view) => this.view = view;

    public sealed record Result(HtmlImportResult Import, List<long> PresentedFrontiers, bool Invalidated, long FirstPresentationMs, long ImportEndMs, long FeedUs, long SyncUs, long ScriptUs, int Boundaries);

    // Microsecond stopwatch for the WHATWG end-to-end split
    // (feed vs mirror reconciliation vs boundary scripts, Step 3
    // remainder): coarse segments only, negligible overhead.
    static long TimeUs(System.Action body)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        body();
        return watch.ElapsedTicks * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;
    }

    public static bool CanRun(IHtmlByteParser parser) =>
        StreamingHtmlImport.IsAvailable && !Nct.Browser.Core.Debug.ImportProbe.Enabled && parser is IStreamingHtmlParser;

    /// <summary>The pass that executed boundaries during the import,
    /// for the post-EOF deferred phase; null when no script boundary
    /// was ever recorded (or scripts cannot run in this build).</summary>
    internal BrowserPageView.ScriptPass? CompletedPass { get; private set; }

    /// <summary>True when boundary execution stopped early (a boundary
    /// declined to continue, e.g. a module that never settled): the
    /// import still completes its tree, but the deferred phase and
    /// lifecycle are skipped, as in the one-shot degraded pass.</summary>
    internal bool AbortedImport { get; private set; }

    /// <summary>Pushes written markup as an input frame above the
    /// suspended original frame, then drains it synchronously:
    /// the frame parses, syncs and runs its nested boundaries
    /// before this call returns, so the writer resumes against
    /// a re-synced mirror (contract section 4). Called from the
    /// document.write binding inside a boundary evaluation, on
    /// the import thread; the nested Evaluate re-enters the
    /// engine Monitor on this thread, as the Phase 0 probe
    /// proved. Feeds never run inside a native callback and no
    /// second thread is involved: the outer feed completed
    /// before the boundary executed.</summary>
    public void Write(string html)
    {
        if (string.IsNullOrEmpty(html)) return;
        if (activeSession is null || activeMirror is null || activePass is null || activeContext is null)
        {
            // No live import owns an insertion point (a write after
            // EOF, or from a script outside the importing pass):
            // ignored, as without a bridge in the one-shot path.
            return;
        }
        int depth = frames.Count;
        frames.Push(new Frame(System.Text.Encoding.UTF8.GetBytes(html)));
        DrainNestedToDepth(depth);
    }

    /// <summary>Synchronous nested segment loop for one write
    /// call: feeds the pushed frame's segments, syncs the
    /// mirror, and executes recorded nested boundaries through
    /// the pass's synchronous nested path. Stops at the entry
    /// depth so the outer loop resumes its own frame; deeper
    /// nested writes recurse with their own depth. Skips prefix
    /// presentation (the outer loop presents) and frontier
    /// accounting (written bytes are not original input).</summary>
    void DrainNestedToDepth(int depth)
    {
        var session = activeSession!;
        var mirror = activeMirror!;
        var pass = activePass!;
        var context = activeContext!;
        while (frames.Count > depth)
        {
            if (NestedAbort || NestedError is not null) return;
            activeToken.ThrowIfCancellationRequested();
            var frame = frames.Peek();
            if (frame.SegmentIndex >= frame.Segments.Count) { frames.Pop(); continue; }
            var (offset, length) = frame.Segments[frame.SegmentIndex++];
            feedUs += TimeUs(() => session.Feed(frame.Bytes, offset, length));
            var recorded = session.Recorded.ToList();
            session.ClearRecorded();
            syncUs += TimeUs(() => Reconcile(session, mirror));
            if (recorded.Count == 0) continue;
            ApplyFrontierStyles(context, mirror.Document, activeBaseUri);
            foreach (var nativeId in recorded)
            {
                activeToken.ThrowIfCancellationRequested();
                var node = mirror.TryGetNode(nativeId);
                if (node is null)
                {
                    // The outer loop aborts the generation on a
                    // missing mirror node; the binding's Guard
                    // would swallow a throw into a script
                    // exception, so the error rides out on the
                    // driver and the outer loop rethrows it.
                    NestedError = new InvalidOperationException("Boundary script has no mirrored node; aborting the generation.");
                    return;
                }
                // Template content stays inert in nested frames too.
                if (!mirror.Document.IsConnected(node)) continue;
                nextBoundaryIndex++;
                var nestedIndex = nextBoundaryIndex;
                bool nestedOk = true;
                scriptUs += TimeUs(() => { nestedOk = pass.ExecuteNestedBoundarySync(node, nestedIndex, nestedIndex); });
                if (!nestedOk) { NestedAbort = true; return; }
            }
        }
    }

    public async Task<Result> ImportAsync(PageContext context, byte[] bytes, string? charset, Uri? baseUri, bool allowPrefix, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] decoded = LexborStreamingParser.DecodeInput(bytes, charset);
        using var session = new LexborStreamingParser.Session();
        var mirror = new StreamingImport();
        try
        {
            // The initial document-only snapshot is a no-op for the mirror
            // and anchors the journal before any parser input is submitted.
            // A mismatched native library or unexpected baseline retains
            // the original full-snapshot path.
            var initial = session.Snapshot();
            try
            {
                activeJournal = new LexborJournalTree(initial);
                session.EnableJournal();
                activeJournalEnabled = true;
            }
            catch (Exception ex) when (ex is InvalidOperationException or EntryPointNotFoundException)
            {
                activeJournal = null;
                activeJournalEnabled = false;
            }
            if (activeJournalEnabled) { mirror.SyncCheckpoint(ToRecords(initial)); mirror.AnchorJournalDelta(initial[0].Id); }
            view.TrackImportDriver(context, this);
            context.Document = mirror.Document;
            var presented = new List<long>();
            long? presentedAt = null;
            long presentedVersion = 0;
            PageContext.ProvisionalState? presentedSpan = null;
            bool latched = false;
            bool scriptEncountered = false;
            bool degraded = false;
            long frontier = 0;
            long firstPresentationMs = -1;
            BrowserPageView.ScriptPass? pass = null;
            nextBoundaryIndex = 0;
            feedUs = 0;
            syncUs = 0;
            scriptUs = 0;
            NestedAbort = false;
            NestedError = null;
            activeSession = session;
            activeMirror = mirror;
            activeContext = context;
            activeBaseUri = baseUri;
            activeToken = token;
            frames.Push(new Frame(decoded));
            while (frames.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var frame = frames.Peek();
                if (frame.SegmentIndex >= frame.Segments.Count) { frames.Pop(); continue; }
                var (offset, length) = frame.Segments[frame.SegmentIndex++];
                feedUs += TimeUs(() => session.Feed(frame.Bytes, offset, length));
                var recorded = session.Recorded.ToList();
                session.ClearRecorded();
                if (ReferenceEquals(frame.Bytes, decoded)) frontier += length;
                syncUs += TimeUs(() => Reconcile(session, mirror));
                context.SourceByteLength = checked((int)frontier);
                if (recorded.Count > 0 && !degraded)
                {
                    scriptEncountered = true;
                    if (JavaScriptCoreEngine.IsAvailable)
                    {
                        pass ??= view.CreateImportScriptPass(context, token);
                        activePass = pass;
                        ApplyFrontierStyles(context, mirror.Document, baseUri);
                        foreach (var nativeId in recorded)
                        {
                            token.ThrowIfCancellationRequested();
                            var node = mirror.TryGetNode(nativeId);
                            if (node is null) throw new InvalidOperationException("Boundary script has no mirrored node; aborting the generation.");
                            // Template content is inert until cloned: a
                            // recorded script outside the main tree (a
                            // template's contents fragment) is not a
                            // parser-inserted boundary and never
                            // executes, exactly as the one-shot walk
                            // (which descends element children only)
                            // never reaches it.
                            if (!mirror.Document.IsConnected(node)) continue;
                            nextBoundaryIndex++;
                            var boundaryWatch = System.Diagnostics.Stopwatch.StartNew();
                            bool boundaryOk = await pass.ExecuteBoundaryAsync(node, nextBoundaryIndex, nextBoundaryIndex);
                            scriptUs += boundaryWatch.ElapsedTicks * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;
                            if (!boundaryOk) { degraded = true; break; }
                        }
                        // A nested write drain runs inside a boundary's
                        // Evaluate above: a fatal mirror miss rethrows
                        // here (aborting the generation exactly like
                        // the throw above), while a page replacement
                        // degrades like the boundary's own false.
                        if (NestedError is not null) throw NestedError;
                        if (NestedAbort) { degraded = true; break; }
                    }
                }
                if (!allowPrefix) continue;
                if (!latched && (UnsettledPrefixState(mirror.Document)
                    || (pass?.HasUnsettledScripts == true)
                    || (!JavaScriptCoreEngine.IsAvailable && scriptEncountered))) latched = true;
                if (latched || presentedAt.HasValue) continue;
                if (frontier < BrowserPageView.PrefixMinimumBytes) continue;
                ApplyFrontierStyles(context, mirror.Document, baseUri);
                if (view.PublishFrontierPrefixForChecks(context))
                {
                    presented.Add(frontier);
                    presentedAt = frontier;
                    presentedVersion = mirror.Document.Version;
                    presentedSpan = context.Provisional;
                    if (firstPresentationMs < 0) firstPresentationMs = clock.ElapsedMilliseconds;
                    FrontierPresentedForChecks?.Invoke(context, frontier);
                }
            }
            if (activeJournalEnabled) { session.DisableJournal(); activeJournalEnabled = false; }
            session.Finish();
            mirror.Sync(ToRecords(session.Snapshot()));
            mirror.SetCompatMode(session.CompatMode());
            // End-of-import invalidation: the presented provisional was
            // laid out from a mid-import tree. When later bytes (or
            // boundary scripts, or writes) moved the tree, the cascade
            // or the document version past the presented span, the span
            // is stale: withdraw it so the checkpoint preamble
            // recomputes a fresh provisional from the complete tree.
            if (presentedSpan is not null && (StaleSincePresented(context, mirror, presentedSpan) || mirror.Document.Version != presentedVersion))
                context.DiscardProvisional(presentedSpan);
            context.SourceByteLength = bytes.Length;
            // Boundary diagnostics stay on the pass: the post-EOF
            // deferred phase returns them (and publishes them on the
            // view), exactly like the one-shot pass; the degraded
            // path below publishes them directly instead.
            var diagnostics = mirror.Finish();
            CompletedPass = pass;
            // EOF: the mid-import exemption stays up until the
            // deferred phase (FinishAsync flips it; the finish runs
            // post-publication). Flipping here stranded modules
            // whose fetch completed between EOF and publication.
            AbortedImport = degraded;
            bool invalidated = presentedAt.HasValue && (frontier != presentedAt.Value || mirror.Document.Version != presentedVersion || latched);
            return new Result(new HtmlImportResult(mirror.Document, diagnostics), presented, invalidated, firstPresentationMs, clock.ElapsedMilliseconds, feedUs, syncUs, scriptUs, nextBoundaryIndex);
        }
        finally
        {
            activeSession = null;
            activeMirror = null;
            activeJournal = null;
            activeJournalEnabled = false;
            activePass = null;
            activeContext = null;
            view.TrackImportDriver(context, null);
            session.Dispose();
            mirror.Dispose();
        }
    }

    void Reconcile(LexborStreamingParser.Session session, StreamingImport mirror)
    {
        if (activeJournalEnabled)
        {
            var changes = session.DrainJournal();
            LexborJournalTree.Delta? delta = null;
            try { delta = activeJournal!.Apply(changes); }
            catch (InvalidOperationException ex)
            {
                Nct.Browser.Core.Debug.BrowserDebugLog.Log("import", $"journal shadow declined; using full snapshot: {ex.Message}");
            }
            if (delta is { AppendOnly: true }
                && mirror.TrySyncJournalAppend(activeJournal!.DocumentId, ToRecords(delta.Added), ToRecords(delta.TextChanged))) return;
            if (delta is { AppendOnly: false, ParentAppend: true }
                && mirror.TrySyncJournalParentAppend(activeJournal!.DocumentId, activeJournal!, ToRecords(delta.ParentAdded), ToRecords(delta.ParentTextChanged))) return;
            if (delta is not null
                && mirror.TrySyncJournalDelta(activeJournal!.DocumentId, activeJournal!, delta.Nodes)) return;
            Nct.Browser.Core.Debug.BrowserDebugLog.Log("import", "journal delta declined; using full snapshot without disabling the journal");
        }
        mirror.Sync(ToRecords(session.Snapshot()));
    }

    static List<SnapshotRecord> ToRecords(IEnumerable<LexborStreamingParser.SnapshotNode> nodes) =>
        nodes.Select(n => new SnapshotRecord(n.Id, n.Parent, n.Kind, n.Name, n.Text, n.Ns, n.Attrs.Select(a => (a.Name, a.Value)).ToList())).ToList();

    /// <summary>True when the tree or the cascade moved past the
    /// presented span since its presentation: the span no longer
    /// describes the document and must be withdrawn. The span's own
    /// recorded epoch and revisions are the oracle, exactly as the
    /// paint path reads them.</summary>
    static bool StaleSincePresented(PageContext context, StreamingImport mirror, PageContext.ProvisionalState presentedSpan) =>
        mirror.Document.LayoutEpoch != presentedSpan.LayoutEpoch
        || context.StyleRevision != presentedSpan.StyleRevision
        || context.ImageRevision != presentedSpan.ImageRevision
        || context.FrameRevision != presentedSpan.FrameRevision
        || context.AnimationRevision != presentedSpan.AnimationRevision;

    /// <summary>True when the mirror cannot support an eligible prefix:
    /// any unsettled external stylesheet link, or any style element
    /// the frontier fold cannot apply exactly (media/disabled/title).
    /// Scripts are handled by boundary execution: blocking scripts
    /// settle at their boundary, while queued async/defer/module
    /// scripts unsettle through the pass.</summary>
    static bool UnsettledPrefixState(BrowserDocument document)
    {
        foreach (var node in Walk(document, document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element || node.Name is null) continue;
            if (string.Equals(node.Name, "link", StringComparison.OrdinalIgnoreCase)
                && string.Equals(node.GetAttribute("rel"), "stylesheet", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase) && !IsPlainInlineStyle(node)) return true;
        }
        return false;
    }

    static bool IsPlainInlineStyle(BrowserDocument.Node node) =>
        node.GetAttribute("media") is null
        && node.GetAttribute("disabled") is null
        && node.GetAttribute("title") is null
        && node.GetAttribute("type") is null or "text/css";

    static IEnumerable<BrowserDocument.Node> Walk(BrowserDocument document, BrowserDocument.Node scope)
    {
        // Template content is inert until cloned, so the Children walk
        // (which excludes content fragments) is the applied tree.
        foreach (var child in scope.Children)
        {
            yield return child;
            foreach (var nested in Walk(document, child)) yield return nested;
        }
    }

    /// <summary>Frontier cascade: the prefix lays out with exactly the
    /// plain inline styles parsed so far, in document order. External
    /// sheets disqualify (never fetched here); the end-of-import
    /// collection re-resolves everything for the final publication.</summary>
    // Frontier cascade via the same insert the dynamic path uses:
    // position-aware, parallel sheet lists kept in sync, keyframes and
    // fonts refreshed, revision bumped. The end-of-import collection
    // clears and rebuilds everything, so the prefix entries never leak
    // into the final cascade.
    void ApplyFrontierStyles(PageContext context, BrowserDocument document, Uri? baseUri)
    {
        foreach (var node in Walk(document, document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element || node.Name is null) continue;
            if (!string.Equals(node.Name, "style", StringComparison.OrdinalIgnoreCase) || !IsPlainInlineStyle(node)) continue;
            var css = TextOf(document, node);
            if (string.IsNullOrWhiteSpace(css)) continue;
            view.InsertDynamicSheet(context, document, node, CssStylesheetParser.Parse(css, baseUri, null, "streaming-frontier"), css);
            BrowserPageView.GetOrCreateDynamicSheetState(context, node.Id).AppliedKey = css;
        }
    }

    static string TextOf(BrowserDocument document, BrowserDocument.Node scope)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var child in scope.Children)
        {
            if (child.Kind == BrowserNodeKind.Text) builder.Append(child.Text);
            else builder.Append(TextOf(document, child));
        }
        return builder.ToString();
    }
}

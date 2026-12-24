using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System;
using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;
using SkiaSharp;

namespace Nct.Browser.App;

/// <summary>
/// Headless layout comparison (--layout, --chrome-layout,
/// --layout-compare): the measurement foundation of the YouTube
/// rendering-parity programme. Both browsers report layout in the
/// AI Live Editor's schemaVersion-2 snapshot format, extended so
/// the comparison never mixes geometry categories or page states:
///
/// GEOMETRY. Every element carries TWO boxes. `rect` is the
/// transformed client bounds (Chrome: getBoundingClientRect in
/// document coordinates; here: the union of the element's
/// fragments mapped through the committed composed-transform
/// map). `layoutRect` is the untransformed layout border box
/// (here: the union of fragment BorderBoxes; Chrome: the
/// offsetParent-chain reconstruction in LayoutCapture.js). The
/// comparison reports both categories and takes its verdict from
/// the layout category when both sides measured it. Before this
/// revision the NCT dump's untransformed union was compared
/// directly against Chrome's transformed bounds.
///
/// IDENTITY. Elements join on stableId (element id, else a
/// cssPath of tag / tag:nth-of-type segments capped at 8 ancestry
/// levels), computed here in one pass with sibling positions
/// precomputed per parent. Correspondence is staged: a stableId
/// unique on both sides with agreeing tags is a STRONG match;
/// duplicated stableIds pair in document order and must agree on
/// tag AND parent to count as ORDER matches; anything else
/// duplicated is AMBIGUOUS - reported, never silently compared
/// and never counted as missing. The identity's design carries a
/// frame-scope component (see the `frames`/`coverage` fields in
/// each dump): this version captures the top document only, on
/// both sides, and says so in every report. Shadow content is in
/// neither capture (the document store never parents shadow
/// trees into the light tree; querySelectorAll does not pierce
/// them either), so the tree scope is "light-dom" on both sides.
///
/// SETTLE. Both captures are taken under one settle contract
/// (--settle): `load` = load milestone + network/task quiescence;
/// `stable` = the milestone plus geometry unchanged across a
/// bounded interval; `marker` = a caller-supplied completion
/// marker (a JS expression, or css:&lt;selector&gt;) plus the
/// stability check; `state` = the state-qualified settle: the
/// marker machinery restructured into explicit stages -
/// (1) document loaded, (2) the supplied application-state
/// predicate observed, (3) geometry stabilised afterwards,
/// (4) the capture committed from one generation (enforced by
/// the capture path itself). One timeout budget covers the
/// stages in order; a stage timeout is an INCOMPLETE result
/// whose settle record NAMES the unmet stage, never a parity
/// verdict.
///
/// VERDICTS. pass (exit 0) / mismatch, partial (exit 1) /
/// invalid, incomplete, incomparable (exit 2). Invalid covers
/// malformed captures, effective-viewport or DSF disagreement
/// and empty captures; incomparable covers captures whose
/// element sets barely overlap (different served states - a
/// consent page against the app shell is not a layout mismatch).
/// The parser is strict: a missing or non-numeric rect component
/// is a malformed record, never a silent zero.
///
/// COVERAGE (Stage 2, R7). Unpaired SVG-internal boxes are named
/// coverage classes, not layout divergence: text (text/tspan/
/// textpath, which NCT never boxes), use-shadow (use elements
/// whose referenced content NCT cannot evaluate), shape (svg/g
/// and geometry leaves left unpaired). They leave the
/// only-on-one-side lists, land in coverage.svg by class, and do
/// not count toward the mismatch verdict; paired boxes of any
/// tag still compare geometrically.
/// </summary>
public static class LayoutCompare
{
    public enum SettleMode { Load, Stable, Marker, State }

    public sealed record SettleOptions(SettleMode Mode, int TimeoutSeconds = 30, string? Marker = null)
    {
        public static SettleOptions From(string mode, int timeoutSeconds, string? marker) => new(
            mode switch { "stable" => SettleMode.Stable, "marker" => SettleMode.Marker, "state" => SettleMode.State, _ => SettleMode.Load },
            timeoutSeconds, marker);
    }

    public sealed record SettleInfo(string Mode, string Outcome, long ElapsedMs, string Detail, string Stage = "")
    {
        public static readonly SettleInfo NotRun = new("none", "not-run", 0, "");
        public object ToJson() => new { mode = Mode, outcome = Outcome, elapsedMs = ElapsedMs, detail = Detail, stage = Stage };
    }

    /// <summary>The document and the committed layout were not one
    /// generation at capture time. Callers retry a bounded number
    /// of times; a persistent failure is an incomplete capture,
    /// never a torn dump.</summary>
    public sealed class IncoherentCaptureException(string message) : InvalidOperationException(message);

    public sealed record CaptureRequest(int Width, int Height, string? ChromePath, string? UserAgent, SettleOptions Settle, int MaxElements);

    // ------------------------------------------------------------------
    // This browser's dump, in the ALE capture shape.
    // ------------------------------------------------------------------

    public static string BuildNctDump(BrowserPageView view, Uri url, int width, int height, SettleInfo? settle = null, int maxElements = 0)
    {
        // The walk enumerates the LIVE document (Descendants,
        // Children, the wrapper store) while the page's script
        // thread mutates it under the engine gate; ungated, a due
        // timer firing mid-enumeration corrupts the walk -- the
        // LC-69 exception family (see
        // BrowserPageView.IsDocumentWalkRace). The whole capture
        // therefore runs under the gate, the Relayout/Paint
        // discipline: the version bracket in the core still
        // guards the document/layout pairing, and the gate keeps
        // that bracket from being the only line of defence.
        return view.WithEngineGate(() => BuildNctDumpCore(view, url, width, height, settle, maxElements));
    }

    /// <summary>C1 dual-run oracle (cascade-round2): sorted per-element
    /// computed styles from the committed bundle. Two runs of the same
    /// page must produce byte-identical dumps (determinism), and the
    /// settle-skip run must match the full-recompute run (equivalence).
    /// Measurement only; written only when --dump-styles is passed.</summary>
    public static void BuildStyleDumpFile(BrowserPageView view, string path)
        => view.WithEngineGate(() =>
        {
            var snapshot = view.LayoutCaptureSnapshot
                ?? throw new InvalidOperationException("No page was laid out.");
            var (_, committed, _, _) = snapshot;
            // Streamed, never materialised: WHATWG scale is ~700 MB
            // (a single retained string that size OOMs the process).
            using var w = new System.IO.StreamWriter(path, false, System.Text.Encoding.UTF8);
            foreach (var nodeId in committed.Styles.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var dict = committed.Styles[nodeId].ToEffectiveDictionary();
                w.Write(nodeId);
                w.Write('\t');
                w.Write(dict.Count);
                w.Write('\n');
                foreach (var (prop, val) in dict.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    w.Write(prop);
                    w.Write('=');
                    w.Write(val);
                    w.Write('\n');
                }
            }
            return true;
        });

    private static string BuildNctDumpCore(BrowserPageView view, Uri url, int width, int height, SettleInfo? settle = null, int maxElements = 0)
    {
        // ONE coherent generation: the committed bundle (layout,
        // styles, composed transforms) is a single immutable unit
        // swapped in by one reference assignment; bracket the walk
        // with the document version it was computed from.
        var snapshot = view.LayoutCaptureSnapshot
            ?? throw new InvalidOperationException("No page was laid out.");
        var (document, committed, layoutVersion, layoutEpoch) = snapshot;
        var layout = committed.Layout;
        var transforms = committed.Transforms;
        long versionBefore = document.Version;
        if (document.LayoutEpoch != layoutEpoch)
            throw new IncoherentCaptureException(
                $"the document is at layout epoch {document.LayoutEpoch} but the committed layout was computed from epoch {layoutEpoch} (document version {layoutVersion}); the capture would pair two generations");

        var layoutBoxes = new Dictionary<string, (double Left, double Top, double Right, double Bottom)>(StringComparer.Ordinal);
        var clientBoxes = new Dictionary<string, (double Left, double Top, double Right, double Bottom)>(StringComparer.Ordinal);
        foreach (var fragment in layout.Fragments)
        {
            if (fragment.SourceNodeId is not { } nodeId) continue;
            // A list marker is not part of the item's border box:
            // Chrome's getBoundingClientRect (the other side of this
            // comparison) excludes it, so marker fragments stay out
            // of the union (section 241 follow-up).
            if (fragment.MarkerText is not null || fragment.MarkerGlyph != ListMarkerGlyph.None) continue;
            var r = fragment.BorderBox;
            Union(layoutBoxes, nodeId, r.X, r.Y, r.X + r.Width, r.Y + r.Height);
            double cl = r.X, ct = r.Y, cr = r.X + r.Width, cb = r.Y + r.Height;
            if (transforms is not null && transforms.TryGetValue(nodeId, out var matrix))
            {
                var mapped = matrix.MapRect(new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height)));
                cl = mapped.Left; ct = mapped.Top; cr = mapped.Right; cb = mapped.Bottom;
            }
            Union(clientBoxes, nodeId, cl, ct, cr, cb);
            // A block hoisted out of a split inline (CSS 2.1
            // 9.2.1.1) counts into each split ancestor's reported
            // box: Chrome's getBoundingClientRect for the broken
            // inline spans its pieces AND the block between them.
            if (fragment.SplitUnionFor is { } splitTargets)
            {
                foreach (var target in splitTargets)
                {
                    if (target == nodeId) continue;
                    Union(layoutBoxes, target, r.X, r.Y, r.X + r.Width, r.Y + r.Height);
                    double tl = r.X, tt = r.Y, tr = r.X + r.Width, tb = r.Y + r.Height;
                    if (transforms is not null && transforms.TryGetValue(target, out var targetMatrix))
                    {
                        var mapped = targetMatrix.MapRect(new SKRect((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height)));
                        tl = mapped.Left; tt = mapped.Top; tr = mapped.Right; tb = mapped.Bottom;
                    }
                    Union(clientBoxes, target, tl, tt, tr, tb);
                }
            }
        }

        var descendants = document.Descendants(document.DocumentNode);
        var allElements = descendants.Where(n => n.Kind == BrowserNodeKind.Element).ToList();
        var rootElement = allElements.FirstOrDefault();

        // StableIds with sibling positions precomputed in one pass
        // (the previous implementation re-enumerated same-tag
        // siblings for every element's path - quadratic on the
        // wide, shallow subtrees real app pages are made of).
        var segment = new Dictionary<string, string>(StringComparer.Ordinal);
        {
            var totals = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            foreach (var parent in allElements)
            {
                Dictionary<string, int>? counts = null;
                foreach (var child in parent.Children)
                {
                    if (child.Kind != BrowserNodeKind.Element) continue;
                    counts ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    counts[child.Name!] = counts.GetValueOrDefault(child.Name!) + 1;
                }
                if (counts is not null) totals[parent.Id] = counts;
            }
            var running = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            foreach (var node in allElements)
            {
                string tag = node.Name!.ToLowerInvariant();
                var parent = ParentElement(node);
                // nth-of-type counts EVERY same-tag sibling,
                // including ones that carry an id (their own
                // segment is the #id form, but they still occupy
                // a position in their siblings' numbering - the
                // Chrome capture's algorithm counts them, and the
                // two sides must agree exactly).
                int k = 0;
                if (parent is not null)
                {
                    if (!running.TryGetValue(parent.Id, out var run)) running[parent.Id] = run = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    k = run[node.Name!] = run.GetValueOrDefault(node.Name!) + 1;
                }
                if (NullIfEmpty(node.GetAttribute("id")) is { } id) { segment[node.Id] = "#" + id; continue; }
                if (parent is null || !totals.TryGetValue(parent.Id, out var parentTotals)) { segment[node.Id] = tag; continue; }
                segment[node.Id] = parentTotals[node.Name!] > 1 ? $"{tag}:nth-of-type({k})" : tag;
            }
        }
        var stableIdMemo = new Dictionary<string, string>(StringComparer.Ordinal);
        string StableIdOf(BrowserDocument.Node node)
        {
            if (stableIdMemo.TryGetValue(node.Id, out var memo)) return memo;
            string result;
            if (NullIfEmpty(node.GetAttribute("id")) is { } id) result = "id:" + id;
            else
            {
                var parts = new List<string>();
                BrowserDocument.Node? current = node;
                while (current is { Kind: BrowserNodeKind.Element } && parts.Count < 8)
                {
                    string seg = segment.TryGetValue(current.Id, out var s) ? s : current.Name!.ToLowerInvariant();
                    parts.Insert(0, seg);
                    if (seg.StartsWith('#')) break;
                    current = ParentElement(current);
                }
                result = "path:" + string.Join(">", parts);
            }
            stableIdMemo[node.Id] = result;
            return result;
        }

        var elements = new List<object>();
        var frames = new List<object>();
        int positiveArea = 0;
        string? title = null;
        foreach (var node in allElements)
        {
            if (title is null && string.Equals(node.Name, "title", StringComparison.OrdinalIgnoreCase))
                title = string.Concat(node.Children.Where(c => c.Kind == BrowserNodeKind.Text).Select(c => c.Text));
            if (ReferenceEquals(node, rootElement)) continue;
            if (!layoutBoxes.TryGetValue(node.Id, out var b)) continue;
            double w = b.Right - b.Left, h = b.Bottom - b.Top;
            if (w <= 0 || h <= 0) continue;
            positiveArea++;
            if (maxElements > 0 && elements.Count >= maxElements) continue;
            var cb = clientBoxes[node.Id];
            string stableId = StableIdOf(node);
            var parent = ParentElement(node);
            var classes = (node.GetAttribute("class") ?? "")
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(8).ToArray();
            elements.Add(new
            {
                tagName = node.Name!.ToUpperInvariant(),
                id = NullIfEmpty(node.GetAttribute("id")),
                classList = classes.Length > 0 ? classes : null,
                rect = RectJson(cb.Left, cb.Top, cb.Right - cb.Left, cb.Bottom - cb.Top),
                layoutRect = RectJson(b.Left, b.Top, w, h),
                stableId,
                parentStableId = parent is null ? null : StableIdOf(parent),
            });
            if (node.Name is "iframe" or "frame")
                frames.Add(new { element = stableId, src = node.GetAttribute("src"), internalsCaptured = false });
        }

        if (document.Version != versionBefore)
            throw new IncoherentCaptureException("the document mutated during the capture walk; the dump would be torn");

        var payload = new
        {
            ok = true,
            schemaVersion = 2,
            coordinateSpace = "document",
            page = new
            {
                url = url.AbsoluteUri,
                title = title ?? "",
                userAgent = PageFetcher.EffectiveUserAgent,
                viewport = new { width, height, devicePixelRatio = 1 },
                layoutViewport = new { width, height },
                scroll = new { x = 0, y = 0 },
            },
            computedStyleWhitelist = Array.Empty<string>(),
            treeScope = "light-dom",
            frames,
            coverage = new { documentsCaptured = 1, frameInternalsCaptured = false },
            settle = settle?.ToJson(),
            elements,
            truncated = maxElements > 0 && positiveArea > maxElements,
            via = "nct-headless",
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void Union(Dictionary<string, (double Left, double Top, double Right, double Bottom)> boxes,
        string nodeId, double l, double t, double r, double b)
    {
        if (boxes.TryGetValue(nodeId, out var u))
            boxes[nodeId] = (Math.Min(u.Left, l), Math.Min(u.Top, t), Math.Max(u.Right, r), Math.Max(u.Bottom, b));
        else boxes[nodeId] = (l, t, r, b);
    }

    private static object RectJson(double x, double y, double w, double h) => new
    {
        x, y, width = w, height = h, left = x, top = y, right = x + w, bottom = y + h,
    };

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static BrowserDocument.Node? ParentElement(BrowserDocument.Node node) =>
        node.Parent is { Kind: BrowserNodeKind.Element } parent ? parent : null;

    // ------------------------------------------------------------------
    // This browser's settle: the same contract the Chrome side
    // runs, over the headless host's own levers (the task pump and
    // document/layout stability). Navigation has already run the
    // pipeline; what remains is post-load activity - timers,
    // fetches, observers - which the interactive shell's pump
    // would turn but a headless process must turn itself.
    // ------------------------------------------------------------------

    /// <summary>P3 settle evidence (pipeline visibility goal): flag-gated
    /// pump-mode bit plus settle entry/exit memory lines. Off = no
    /// recording: zero new log lines, no Detail change, no behaviour or
    /// timing change. On (NCT_SETTLE_TRACE=1) the three Detail strings gain
    /// a " pump=owner|direct pumpedTotal=N" suffix and the log gains one
    /// "memory" line at settle entry plus one per exit. The memory lines
    /// reuse the LogNavigationMemory one-liner shape (whole-process
    /// managed + working set); per-stage attribution stays P5's job.
    /// Measurement only.</summary>
    private static readonly bool SettleTraceEnabled =
        Environment.GetEnvironmentVariable("NCT_SETTLE_TRACE") == "1";

    private static void LogSettleMemory(string mode, string outcome, long elapsedMs)
    {
        if (!SettleTraceEnabled) return;
        BrowserDebugLog.Log("memory", $"settle mode={mode} outcome={outcome} elapsedMs={elapsedMs} managed={GC.GetTotalMemory(false)} working={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64}");
    }

    public static async Task<SettleInfo> SettleNctAsync(BrowserPageView view, SettleOptions options, int width, int height)
    {
        string mode = options.Mode.ToString().ToLowerInvariant();
        var watch = Stopwatch.StartNew();
        long pumpedTotal = 0;
        string PumpNote() => SettleTraceEnabled ? $" pump={(view.IsOwnerPumpActive ? "owner" : "direct")} pumpedTotal={pumpedTotal}" : "";
        LogSettleMemory(mode, "entry", 0);
        var timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        long lastVersion = view.Document?.Version ?? -1;
        int quietMs = 0;
        bool markerMet = options.Mode != SettleMode.Marker && options.Mode != SettleMode.State;
        string? lastHash = null;
        int stableSeen = 0;
        bool sawResources = false;
        long lastStabilityProbeMs = 0;
        // State-qualified settle bookkeeping. The stages are
        // (1) document loaded, (2) application state (the
        // supplied predicate), (3) geometry stabilised; the
        // stability tail below only counts once stages 1 and 2
        // both hold. Stage 1 is verified by polling readyState,
        // not assumed from the navigation pipeline's return. In
        // the other modes both flags start satisfied and the
        // behaviour is exactly the pre-state contract.
        bool stateMode = options.Mode == SettleMode.State;
        bool docLoaded = !stateMode;
        long docLoadedMs = 0, markerMetMs = 0;
        while (watch.Elapsed < timeout)
        {
            int pumped = 0;
            try { pumped = view.PumpScriptTasks(512); } catch { /* the page was replaced mid-settle */ }
            if (SettleTraceEnabled) pumpedTotal += pumped;
            if (!docLoaded && DocumentLoaded(view)) { docLoaded = true; docLoadedMs = watch.ElapsedMilliseconds; }
            if (!markerMet && options.Marker is { } marker)
            {
                markerMet = EvaluateMarker(view, marker);
                if (markerMet) markerMetMs = watch.ElapsedMilliseconds;
            }
            // Resource quiescence: image/font/frame collection
            // runs on background tasks, invisible to the script
            // task queue. A page with resources in flight is not
            // settled however quiet its script queue looks - the
            // arriving resource changes layout. Relayout so the
            // arrivals land in the layout the probes hash.
            bool resourcesPending = false;
            try { resourcesPending = view.ResourcesPending; } catch { /* page replaced */ }
            if (resourcesPending)
            {
                sawResources = true;
                quietMs = 0; stableSeen = 0; lastHash = null;
                try { view.Relayout(width, height); } catch { /* page replaced */ }
                await Task.Delay(60);
                continue;
            }
            long version = view.Document?.Version ?? -1;
            bool quiet = pumped == 0 && version == lastVersion;
            lastVersion = version;
            quietMs = quiet ? quietMs + 60 : 0;
            if (options.Mode == SettleMode.Load)
            {
                if (quietMs >= 500)
                {
                    LogSettleMemory(mode, "settled", watch.ElapsedMilliseconds);
                    return new SettleInfo(mode, "settled", watch.ElapsedMilliseconds,
                        "task queue idle, no resource collection in flight, and document version unchanged for 500 ms after the navigation pipeline" + PumpNote());
                }
                // Visual-stability fallback (the perpetual-churn
                // shape: page timers or rAF loops rewriting
                // attributes that never change the laid-out boxes).
                // Version quiet is unachievable while such churn
                // runs, but the screenshot only needs visual
                // stability: no resources in flight (checked
                // above) and the layout hash unchanged across
                // probes. After 12 s without a quiet settle, probe
                // about once a second; three identical hashes
                // settle. Pages that quiet settle exactly as
                // before (this path never runs for them); pages
                // whose visuals genuinely move still time out as
                // before. Same hash the marker/state modes use.
                if (watch.ElapsedMilliseconds >= 12000 && watch.ElapsedMilliseconds - lastStabilityProbeMs >= 1000)
                {
                    lastStabilityProbeMs = watch.ElapsedMilliseconds;
                    try { view.Relayout(width, height); } catch { /* page replaced */ }
                    var hash = LayoutHash(view);
                    if (hash is not null && hash == lastHash)
                    {
                        if (++stableSeen >= 2)
                        {
                            LogSettleMemory(mode, "settled", watch.ElapsedMilliseconds);
                            return new SettleInfo(mode, "settled", watch.ElapsedMilliseconds,
                                "no resource collection in flight and the layout hash was stable across three probes after the navigation pipeline (the document version never quieted)" + PumpNote());
                        }
                    }
                    else { stableSeen = 0; lastHash = hash; }
                }
            }
            else if (markerMet && docLoaded && quietMs >= 300)
            {
                try { view.Relayout(width, height); } catch { /* page replaced */ }
                var hash = LayoutHash(view);
                if (hash is not null && hash == lastHash)
                {
                    if (++stableSeen >= 2)
                    {
                        LogSettleMemory(mode, "settled", watch.ElapsedMilliseconds);
                        return stateMode
                            ? new SettleInfo(mode, "settled", watch.ElapsedMilliseconds,
                                $"stage 1 document loaded at {docLoadedMs} ms; stage 2 application state observed at {markerMetMs} ms; stage 3 resources drained and layout hash stable across two probes; stage 4 capture is committed from one generation by the capture path" + PumpNote(),
                                "complete")
                            : new SettleInfo(mode, "settled", watch.ElapsedMilliseconds,
                                (options.Mode == SettleMode.Marker
                                    ? "completion marker observed; resources drained; layout hash stable across two probes"
                                    : "resources drained; layout hash stable across two probes after the load milestone") + PumpNote());
                    }
                }
                else { stableSeen = 0; lastHash = hash; }
            }
            await Task.Delay(60);
        }
        if (stateMode)
        {
            string stage = !docLoaded ? "document-loaded" : !markerMet ? "application-state" : "geometry-stable";
            LogSettleMemory(mode, "timeout", watch.ElapsedMilliseconds);
            return new SettleInfo(mode, "timeout", watch.ElapsedMilliseconds,
                $"state-qualified settle timed out at stage {stage} within {options.TimeoutSeconds}s " +
                $"(documentLoaded={(docLoaded ? docLoadedMs + "ms" : "never")}, applicationState={(markerMet ? markerMetMs + "ms" : "never")}, quietMs={quietMs}, resourcesPending={sawResources}); the capture is incomplete, not a parity verdict" + PumpNote(),
                stage);
        }
        LogSettleMemory(mode, "timeout", watch.ElapsedMilliseconds);
        return new SettleInfo(mode, "timeout", watch.ElapsedMilliseconds,
            $"no settle within {options.TimeoutSeconds}s (markerMet={markerMet}, quietMs={quietMs}, resourcesPending={sawResources}); the capture is incomplete, not a parity verdict" + PumpNote());
    }

    private static bool DocumentLoaded(BrowserPageView view)
    {
        try { return view.Evaluate("document.readyState") is string s && s == "complete"; }
        catch { return false; }
    }

    private static string? LayoutHash(BrowserPageView view)
    {
        var layout = view.Layout;
        if (layout is null) return null;
        double acc = layout.Fragments.Count * 2654435761.0;
        foreach (var f in layout.Fragments)
        {
            var r = f.BorderBox;
            acc += Math.Round(r.X * 3 + r.Y * 5 + r.Width * 7 + r.Height * 11);
        }
        return $"{layout.Fragments.Count}:{acc:0}";
    }

    private static bool EvaluateMarker(BrowserPageView view, string marker)
    {
        try
        {
            string expression = marker.StartsWith("css:", StringComparison.Ordinal)
                ? $"!!document.querySelector({JsonSerializer.Serialize(marker[4..])})"
                : marker.StartsWith("js:", StringComparison.Ordinal) ? marker[3..] : marker;
            return view.Evaluate(expression) switch
            {
                bool b => b,
                double d => d != 0,
                string s => s.Length > 0 && s != "false",
                null => false,
                _ => true,
            };
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------
    // Chrome's dump: headless Chrome for Testing + the ALE capture.
    // ------------------------------------------------------------------

    public static string? ResolveChromePath(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath)) return overridePath;
        var env = Environment.GetEnvironmentVariable("NCT_CHROME_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        const string root = @"C:\dev\chrome-for-testing";
        if (Directory.Exists(root))
        {
            foreach (var versionDir in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.Ordinal))
            {
                var candidate = Path.Combine(versionDir, "chrome-win64", "chrome.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        foreach (var candidate in new[]
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        })
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    // Windows Job Object plumbing: Chrome (and the grandchild workers it
    // spawns) must die with the capturing process, however the capture
    // ends. The harness kills the capture on its timeout; without a
    // kill-on-close job the orphaned Chrome tree survives that kill
    // holding the harness's pipes, so the harness's own timeout path
    // blocks on EOF forever (cascade round-2 WHATWG wedge). Best effort:
    // never throws, so a job failure degrades to the old behaviour.
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const int JobObjectInfoClassExtendedLimit = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long JobMemoryLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref JobObjectExtendedLimitInformation info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static void AssignKillOnCloseJob(Process process)
    {
        if (!OperatingSystem.IsWindows()) return;
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return;
        // On success the job must outlive this call: it closes only
        // when the capturing process exits, killing the tree then.
        // Every other path closes it here.
        var assigned = false;
        try
        {
            var info = new JobObjectExtendedLimitInformation();
            info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
            assigned = SetInformationJobObject(job, JobObjectInfoClassExtendedLimit, ref info,
                (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>())
                && AssignProcessToJobObject(job, process.Handle);
        }
        catch { /* best effort: the capture proceeds without the job */ }
        if (!assigned) CloseHandle(job);
    }

    public static async Task<(string Dump, SettleInfo Settle)> CaptureChromeDumpAsync(Uri pageUri, CaptureRequest request)
    {
        var exe = ResolveChromePath(request.ChromePath)
            ?? throw new FileNotFoundException(
                "No Chrome executable found for --chrome-layout/--layout-compare. " +
                "Pass --chrome-path <chrome.exe> or set NCT_CHROME_PATH.");
        int width = request.Width, height = request.Height;
        int port = FreePort();
        var profile = Path.Combine(Path.GetTempPath(), "nct-chrome-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // Detached from the harness's pipes: an orphaned Chrome must
            // never hold them open (the round-2 wedge), and the capture
            // never reads what Chrome writes, so both streams drain to
            // nowhere instead of blocking on a full pipe.
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[]
        {
            "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
            // Overlay scrollbars: a classic scrollbar reserves
            // layout space on Chrome's side only (1024 requested,
            // 1009 effective - every width on an overflowing page
            // off by the scrollbar's 15px). The comparison pins
            // the EFFECTIVE layout viewport equal on both sides
            // and verifies it from the dumps.
            "--hide-scrollbars",
            "--force-device-scale-factor=1", $"--remote-debugging-port={port}",
            $"--user-data-dir={profile}", $"--window-size={width},{height}", "about:blank",
        })
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start Chrome.");
        // Drain both redirected streams: nobody reads them, and a full
        // pipe would wedge Chrome instead of the harness.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        AssignKillOnCloseJob(process);
        int boundSeconds = request.Settle.TimeoutSeconds + 120;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(boundSeconds));
            var wsUrl = await PollVersionAsync(port, timeout.Token);
            await using var cdp = new CdpConnection();
            await cdp.ConnectAsync(new Uri(wsUrl), timeout.Token);

            var target = await cdp.CallAsync("Target.createTarget", new { url = "about:blank" }, null, timeout.Token);
            string targetId = target.GetProperty("targetId").GetString()!;
            var attach = await cdp.CallAsync("Target.attachToTarget", new { targetId, flatten = true }, null, timeout.Token);
            string session = attach.GetProperty("sessionId").GetString()!;

            // Equal viewports are the comparison's precondition:
            // pin Chrome's layout viewport to the same W x H at
            // scale factor 1 rather than trusting the window size.
            await cdp.CallAsync("Emulation.setDeviceMetricsOverride",
                new { width, height, deviceScaleFactor = 1, mobile = false }, session, timeout.Token);
            if (request.UserAgent is { } ua)
                await cdp.CallAsync("Emulation.setUserAgentOverride", new { userAgent = ua }, session, timeout.Token);
            await cdp.CallAsync("Page.enable", null, session, timeout.Token);
            await cdp.CallAsync("Network.enable", null, session, timeout.Token);

            var settleWatch = Stopwatch.StartNew();
            await cdp.CallAsync("Page.navigate", new { url = pageUri.AbsoluteUri }, session, timeout.Token);
            var settle = await SettleChromeAsync(cdp, session, request.Settle, settleWatch, timeout.Token);

            var script = LoadCaptureScript();
            var payload = JsonSerializer.Serialize(new
            {
                maxTotal = request.MaxElements > 0 ? request.MaxElements : 1000000,
                coordinateSpace = "document",
                includeComputedStyles = false,
                includeTextSnippets = false,
            });
            var value = await EvaluateAsync(cdp, session, $"({script})({payload})", timeout.Token);
            if (value.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"Chrome layout capture returned {value.ValueKind}, not an object.");
            var dump = JsonNode.Parse(value.GetRawText()) as JsonObject
                ?? throw new InvalidOperationException("Chrome layout capture was not a JSON object.");
            dump["settle"] = JsonNode.Parse(JsonSerializer.Serialize(settle.ToJson()));
            return (dump.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), settle);
        }
        catch (OperationCanceledException) when (boundSeconds > 0)
        {
            // The capture's own budget fired (the harness's outer
            // timeout kills this process instead). Named outcome: the
            // headless entry maps it to the incomplete verdict, exit 2.
            throw new TimeoutException(
                $"Chrome layout capture timed out after {boundSeconds} seconds with no usable dump.");
        }
        finally
        {
            try { process.Kill(entireProcessTree: true); } catch { /* already gone */ }
            try { Directory.Delete(profile, recursive: true); } catch { /* temp litter is acceptable */ }
        }
    }

    /// <summary>The Chrome side of the settle contract. Settle
    /// stage timeouts are SOFT: the capture proceeds and the
    /// outcome is recorded as a timeout, which the comparison
    /// turns into an incomplete verdict. Transport failures stay
    /// hard exceptions.</summary>
    private static async Task<SettleInfo> SettleChromeAsync(CdpConnection cdp, string session, SettleOptions options, Stopwatch watch, CancellationToken token)
    {
        string mode = options.Mode.ToString().ToLowerInvariant();
        bool stateMode = options.Mode == SettleMode.State;
        var deadline = TimeSpan.FromSeconds(options.TimeoutSeconds);
        bool PastDeadline() => watch.Elapsed >= deadline;

        bool loadFired = true;
        try { await cdp.WaitEventAsync("Page.loadEventFired", session, TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds)), token); }
        catch (TimeoutException) { loadFired = false; }
        bool readyComplete = false;
        while (!PastDeadline())
        {
            var state = await EvaluateAsync(cdp, session, "document.readyState", token);
            if (state.ValueKind == JsonValueKind.String && state.GetString() == "complete") { readyComplete = true; break; }
            await Task.Delay(200, token);
        }
        if (!loadFired || !readyComplete)
            return new SettleInfo(mode, "timeout", watch.ElapsedMilliseconds,
                stateMode
                    ? $"state-qualified settle timed out at stage document-loaded within {options.TimeoutSeconds}s (loadEventFired={loadFired}, readyStateComplete={readyComplete}); the capture is incomplete, not a parity verdict"
                    : $"load milestone not reached within {options.TimeoutSeconds}s (loadEventFired={loadFired}, readyStateComplete={readyComplete}); the capture is incomplete, not a parity verdict",
                stateMode ? "document-loaded" : "");

        if (options.Mode == SettleMode.Load)
        {
            // Network quiescence: no in-flight request for a
            // sustained 500 ms, tracked from Network domain events.
            int cursor = 0;
            var sent = new HashSet<string>(StringComparer.Ordinal);
            var finished = new HashSet<string>(StringComparer.Ordinal);
            var buffer = new List<JsonElement>();
            DateTime? quietSince = null;
            while (!PastDeadline())
            {
                cursor = cdp.DrainEvents(cursor, buffer);
                foreach (var e in buffer)
                {
                    if (!e.TryGetProperty("sessionId", out var sid) || sid.GetString() != session) continue;
                    if (!e.TryGetProperty("method", out var m) || !e.TryGetProperty("params", out var p)) continue;
                    if (!p.TryGetProperty("requestId", out var rid) || rid.ValueKind != JsonValueKind.String) continue;
                    string method = m.GetString() ?? "";
                    if (method == "Network.requestWillBeSent") sent.Add(rid.GetString()!);
                    else if (method is "Network.loadingFinished" or "Network.loadingFailed") finished.Add(rid.GetString()!);
                }
                buffer.Clear();
                int inFlight = sent.Count - finished.Count;
                if (inFlight <= 0)
                {
                    quietSince ??= DateTime.UtcNow;
                    if ((DateTime.UtcNow - quietSince.Value).TotalMilliseconds >= 500)
                        return new SettleInfo(mode, "settled", watch.ElapsedMilliseconds,
                            "loadEventFired + readyState complete + no in-flight network request for 500 ms");
                }
                else quietSince = null;
                await Task.Delay(100, token);
            }
            return new SettleInfo(mode, "timeout", watch.ElapsedMilliseconds,
                $"network did not quiesce within {options.TimeoutSeconds}s; the capture is incomplete, not a parity verdict");
        }

        // stable / marker / state: (predicate first, when asked)
        // then geometry stability across a bounded interval.
        if (options.Mode is SettleMode.Marker or SettleMode.State)
        {
            string marker = options.Marker ?? "";
            string expression = marker.StartsWith("css:", StringComparison.Ordinal)
                ? $"!!document.querySelector({JsonSerializer.Serialize(marker[4..])})"
                : marker.StartsWith("js:", StringComparison.Ordinal) ? marker[3..] : marker;
            bool met = false;
            while (!PastDeadline())
            {
                var value = await EvaluateAsync(cdp, session, expression, token);
                met = value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.Number => value.GetDouble() != 0,
                    JsonValueKind.String => value.GetString() is { Length: > 0 } s && s != "false",
                    _ => false,
                };
                if (met) break;
                await Task.Delay(200, token);
            }
            if (!met)
                return new SettleInfo(mode, "timeout", watch.ElapsedMilliseconds,
                    stateMode
                        ? $"state-qualified settle timed out at stage application-state within {options.TimeoutSeconds}s: the supplied predicate was not observed; the capture is incomplete, not a parity verdict"
                        : $"completion marker not observed within {options.TimeoutSeconds}s; the capture is incomplete, not a parity verdict",
                    stateMode ? "application-state" : "");
        }
        const string probe = "(() => { const els = document.querySelectorAll('*'); let h = els.length * 2654435761; " +
            "for (const el of els) { const r = el.getBoundingClientRect(); " +
            "h = (h ^ (((r.x * 4) | 0) + ((r.y * 7) | 0) * 131 + ((r.width * 3) | 0) * 137 + ((r.height) | 0) * 149)) >>> 0; } " +
            "return els.length + ':' + h; })()";
        string? lastProbe = null;
        var lastChange = watch.Elapsed;
        while (!PastDeadline())
        {
            var value = await EvaluateAsync(cdp, session, probe, token);
            string current = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
            if (current != lastProbe) { lastProbe = current; lastChange = watch.Elapsed; }
            else if ((watch.Elapsed - lastChange).TotalMilliseconds >= 600)
                return new SettleInfo(mode, "settled", watch.ElapsedMilliseconds,
                    stateMode
                        ? "stage 1 document loaded; stage 2 application state observed; stage 3 geometry probe unchanged for 600 ms; stage 4 capture is committed from one generation by the capture path"
                        : options.Mode == SettleMode.Marker
                            ? "completion marker observed; geometry probe unchanged for 600 ms"
                            : "load milestone reached; geometry probe unchanged for 600 ms",
                    stateMode ? "complete" : "");
            await Task.Delay(400, token);
        }
        return new SettleInfo(mode, "timeout", watch.ElapsedMilliseconds,
            stateMode
                ? $"state-qualified settle timed out at stage geometry-stable within {options.TimeoutSeconds}s: geometry did not stabilise after the earlier stages were reached; the capture is incomplete, not a parity verdict"
                : $"geometry did not stabilise within {options.TimeoutSeconds}s; the capture is incomplete, not a parity verdict",
            stateMode ? "geometry-stable" : "");
    }

    private static string LoadCaptureScript()
    {
        var assembly = typeof(LayoutCompare).Assembly;
        using var stream = assembly.GetManifestResourceStream("Nct.Browser.App.LayoutCapture.js")
            ?? throw new InvalidOperationException("The embedded LayoutCapture.js resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<string> PollVersionAsync(int port, CancellationToken token)
    {
        using var http = new HttpClient();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/version", token);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("webSocketDebuggerUrl", out var ws))
                    return ws.GetString()!;
            }
            catch (HttpRequestException) { /* not up yet */ }
            await Task.Delay(200, token);
        }
        throw new TimeoutException("Chrome's remote debugging endpoint did not come up within 20 seconds.");
    }

    private static async Task<JsonElement> EvaluateAsync(CdpConnection cdp, string session, string expression, CancellationToken token)
    {
        var result = await cdp.CallAsync("Runtime.evaluate",
            new { expression, returnByValue = true, awaitPromise = true }, session, token);
        if (result.TryGetProperty("exceptionDetails", out var exception))
        {
            string text = exception.TryGetProperty("text", out var t) ? t.GetString() ?? "evaluation failed" : "evaluation failed";
            string description = "";
            if (exception.TryGetProperty("exception", out var inner) && inner.TryGetProperty("description", out var d))
                description = d.GetString() ?? "";
            throw new InvalidOperationException($"Chrome evaluation failed: {text} {description}".Trim());
        }
        return result.GetProperty("result").GetProperty("value").Clone();
    }

    // ------------------------------------------------------------------
    // The comparison.
    // ------------------------------------------------------------------

    public sealed record CompareOutcome(string Json, int Compared, int Intersecting, int Disjoint, int Missing,
        int BeyondTolerance, string Verdict, int ExitCode)
    {
        public bool Clean => Verdict == "pass";
    }

    /// <summary>The report for a comparison that could not run at
    /// all (navigation failure, capture failure): an incomplete
    /// result, never a parity verdict.</summary>
    public static string FailureReport(string? url, Exception error)
    {
        var report = new
        {
            schemaVersion = 1,
            kind = "layout-compare",
            url = url ?? "",
            verdict = new
            {
                @class = "incomplete",
                exitCode = 2,
                reasons = new[] { $"the comparison could not run: {error.GetType().Name}: {error.Message}" },
            },
        };
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    }

    private sealed record RectD(double X, double Y, double W, double H)
    {
        public double Right => X + W;
        public double Bottom => Y + H;
    }

    private sealed record Box(string StableId, string? TagName, string? ParentStableId, RectD Client, RectD? Layout);

    private sealed class DumpData
    {
        public List<Box> Elements = new();
        public List<string> Malformed = new();
        public string? ParseError;
        public string Url = "", Title = "", UserAgent = "";
        public double ViewportW, ViewportH;
        public (double W, double H)? LayoutViewport;
        public double? Dpr;
        public bool Truncated;
        public string? SettleOutcome;
        public string? SettleStage;
        public bool FrameInternalsCaptured;
        public (double W, double H) EffectiveViewport => LayoutViewport ?? (ViewportW, ViewportH);
    }

    private static bool TryNum(JsonElement obj, string name, out double value)
    {
        value = 0;
        return obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(name, out var v)
            && v.ValueKind == JsonValueKind.Number
            && v.TryGetDouble(out value);
    }

    private static RectD? ParseRect(JsonElement element, string property, string stableId, bool required, List<string> malformed)
    {
        if (!element.TryGetProperty(property, out var rect) || rect.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            if (required) malformed.Add($"{stableId}: missing {property}");
            return null;
        }
        if (rect.ValueKind != JsonValueKind.Object
            || !TryNum(rect, "x", out var x) || !TryNum(rect, "y", out var y)
            || !TryNum(rect, "width", out var w) || !TryNum(rect, "height", out var h))
        {
            malformed.Add($"{stableId}: {property} is present but not a numeric rect");
            return null;
        }
        return new RectD(x, y, w, h);
    }

    private static DumpData ParseDump(string json, string side)
    {
        var data = new DumpData();
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (Exception ex) { data.ParseError = $"{side}: not valid JSON ({ex.Message})"; return data; }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { data.ParseError = $"{side}: dump is not a JSON object"; return data; }
            if (root.TryGetProperty("page", out var page))
            {
                if (page.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String) data.Url = u.GetString() ?? "";
                if (page.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String) data.Title = t.GetString() ?? "";
                if (page.TryGetProperty("userAgent", out var ua) && ua.ValueKind == JsonValueKind.String) data.UserAgent = ua.GetString() ?? "";
                if (page.TryGetProperty("viewport", out var viewport))
                {
                    // The capture's identity fields (viewport, DSF)
                    // decide whole verdict classes; a present but
                    // non-numeric value is a malformed dump, never
                    // a silent default.
                    if (viewport.TryGetProperty("width", out var vw) && vw.ValueKind != JsonValueKind.Number) data.Malformed.Add($"{side}: page.viewport.width is present but not numeric");
                    if (viewport.TryGetProperty("height", out var vh) && vh.ValueKind != JsonValueKind.Number) data.Malformed.Add($"{side}: page.viewport.height is present but not numeric");
                    if (viewport.TryGetProperty("devicePixelRatio", out var vd) && vd.ValueKind != JsonValueKind.Number) data.Malformed.Add($"{side}: page.viewport.devicePixelRatio is present but not numeric");
                    TryNum(viewport, "width", out data.ViewportW);
                    TryNum(viewport, "height", out data.ViewportH);
                    if (TryNum(viewport, "devicePixelRatio", out var dpr)) data.Dpr = dpr;
                }
                if (page.TryGetProperty("layoutViewport", out var lv)
                    && TryNum(lv, "width", out var lw) && TryNum(lv, "height", out var lh))
                    data.LayoutViewport = (lw, lh);
            }
            if (root.TryGetProperty("truncated", out var tr) && tr.ValueKind == JsonValueKind.True) data.Truncated = true;
            if (root.TryGetProperty("coverage", out var cov)
                && cov.TryGetProperty("frameInternalsCaptured", out var fic) && fic.ValueKind == JsonValueKind.True)
                data.FrameInternalsCaptured = true;
            if (root.TryGetProperty("settle", out var settle) && settle.ValueKind == JsonValueKind.Object
                && settle.TryGetProperty("outcome", out var outcome) && outcome.ValueKind == JsonValueKind.String)
            {
                data.SettleOutcome = outcome.GetString();
                if (settle.TryGetProperty("stage", out var stg) && stg.ValueKind == JsonValueKind.String)
                    data.SettleStage = stg.GetString();
            }
            if (!root.TryGetProperty("elements", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                data.ParseError = $"{side}: dump has no elements array";
                return data;
            }
            int index = 0;
            foreach (var element in list.EnumerateArray())
            {
                index++;
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("stableId", out var sid)
                    || sid.ValueKind != JsonValueKind.String
                    || string.IsNullOrEmpty(sid.GetString()))
                {
                    data.Malformed.Add($"{side} element #{index}: missing or non-string stableId");
                    continue;
                }
                string stableId = sid.GetString()!;
                var client = ParseRect(element, "rect", stableId, required: true, data.Malformed);
                if (client is null) continue;
                var layout = ParseRect(element, "layoutRect", stableId, required: false, data.Malformed);
                data.Elements.Add(new Box(
                    stableId,
                    element.TryGetProperty("tagName", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null,
                    element.TryGetProperty("parentStableId", out var parent) && parent.ValueKind == JsonValueKind.String ? parent.GetString() : null,
                    client, layout));
            }
        }
        return data;
    }

    private sealed record Pair(Box Nct, Box Chrome, string Confidence, bool ParentMismatch);

    private sealed record PairCat(RectD Nct, RectD Chrome, double Dx, double Dy, double Dw, double Dh, bool Hits, bool Within, double Iou);

    private sealed class CategoryResult
    {
        public int Compared, Intersecting, Disjoint, Within, Beyond, Unmeasured;
        public List<double> EdgeErrors = new();
        public List<double> Ious = new();
        public int VisibleCompared, VisibleBeyond, OffscreenCompared, OffscreenBeyond;
        public Dictionary<int, PairCat> ByPair = new();
    }

    private static CategoryResult ComputeCategory(List<Pair> pairs, bool layout, double tolerance, (double W, double H) viewport)
    {
        var result = new CategoryResult();
        for (int pairIndex = 0; pairIndex < pairs.Count; pairIndex++)
        {
            var pair = pairs[pairIndex];
            var ours = layout ? pair.Nct.Layout : pair.Nct.Client;
            var theirs = layout ? pair.Chrome.Layout : pair.Chrome.Client;
            if (ours is null || theirs is null) { result.Unmeasured++; continue; }
            result.Compared++;
            double overlapW = Math.Min(ours.Right, theirs.Right) - Math.Max(ours.X, theirs.X);
            double overlapH = Math.Min(ours.Bottom, theirs.Bottom) - Math.Max(ours.Y, theirs.Y);
            bool hits = overlapW > 0 && overlapH > 0;
            if (hits) result.Intersecting++;
            double dx = ours.X - theirs.X, dy = ours.Y - theirs.Y;
            double dw = ours.W - theirs.W, dh = ours.H - theirs.H;
            bool within = Math.Abs(dx) <= tolerance && Math.Abs(dy) <= tolerance
                && Math.Abs(dw) <= tolerance && Math.Abs(dh) <= tolerance;
            if (within) result.Within++; else result.Beyond++;
            double inter = hits ? overlapW * overlapH : 0;
            double union = ours.W * ours.H + theirs.W * theirs.H - inter;
            double iou = union > 0 ? inter / union : 0;
            result.Ious.Add(iou);
            result.EdgeErrors.Add(Math.Max(Math.Max(Math.Abs(dx), Math.Abs(dy)), Math.Max(Math.Abs(dw), Math.Abs(dh))));
            bool visible = ours.X < viewport.W && ours.Y < viewport.H && ours.Right > 0 && ours.Bottom > 0;
            if (visible) { result.VisibleCompared++; if (!within) result.VisibleBeyond++; }
            else { result.OffscreenCompared++; if (!within) result.OffscreenBeyond++; }
            result.ByPair[pairIndex] = new PairCat(ours, theirs, dx, dy, dw, dh, hits, within, iou);
        }
        result.Disjoint = result.Compared - result.Intersecting;
        return result;
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        int rank = (int)Math.Ceiling(p * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }

    private static object CategoryJson(CategoryResult c) => new
    {
        compared = c.Compared,
        intersecting = c.Intersecting,
        disjoint = c.Disjoint,
        withinTolerance = c.Within,
        beyondTolerance = c.Beyond,
        unmeasured = c.Unmeasured,
        edgeError = new
        {
            median = Round(Percentile(c.EdgeErrors.OrderBy(v => v).ToList(), 0.5)),
            p95 = Round(Percentile(c.EdgeErrors.OrderBy(v => v).ToList(), 0.95)),
            max = Round(c.EdgeErrors.Count > 0 ? c.EdgeErrors.Max() : 0),
        },
        iou = new
        {
            mean = Math.Round(c.Ious.Count > 0 ? c.Ious.Average() : 0, 4),
            belowHalf = c.Ious.Count(v => v < 0.5),
        },
        visible = new { compared = c.VisibleCompared, beyondTolerance = c.VisibleBeyond },
        offscreen = new { compared = c.OffscreenCompared, beyondTolerance = c.OffscreenBeyond },
    };

    public static CompareOutcome Compare(string nctJson, string chromeJson, double tolerance)
    {
        var nct = ParseDump(nctJson, "nct");
        var chrome = ParseDump(chromeJson, "chrome");
        var reasons = new List<string>();

        // ---- staged correspondence -----------------------------------
        static Dictionary<string, List<Box>> Group(List<Box> boxes)
        {
            var map = new Dictionary<string, List<Box>>(StringComparer.Ordinal);
            foreach (var box in boxes)
            {
                if (!map.TryGetValue(box.StableId, out var list)) map[box.StableId] = list = new List<Box>();
                list.Add(box);
            }
            return map;
        }
        static Dictionary<string, string?> FirstTag(List<Box> boxes)
        {
            var map = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var box in boxes) map.TryAdd(box.StableId, box.TagName);
            return map;
        }
        var nctTag = FirstTag(nct.Elements);
        var chromeTag = FirstTag(chrome.Elements);
        var nctById = Group(nct.Elements);
        var chromeById = Group(chrome.Elements);
        var pairs = new List<Pair>();
        var ambiguous = new List<object>();
        var onlyInNct = new List<string>();
        var onlyInChrome = new List<string>();
        int strong = 0, order = 0;
        foreach (var id in nctById.Keys.Union(chromeById.Keys))
        {
            var ours = nctById.TryGetValue(id, out var o) ? o : new List<Box>();
            var theirs = chromeById.TryGetValue(id, out var t) ? t : new List<Box>();
            if (ours.Count == 1 && theirs.Count == 1)
            {
                if (ours[0].TagName is { } a && theirs[0].TagName is { } b
                    && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                {
                    ambiguous.Add(new { stableId = id, reason = $"unique on both sides but tags differ ({a} vs {b})" });
                    continue;
                }
                pairs.Add(new Pair(ours[0], theirs[0], "strong",
                    ours[0].ParentStableId is { } pa && theirs[0].ParentStableId is { } pb && pa != pb));
                strong++;
                continue;
            }
            // Duplicated identity (or present on one side only). Raw
            // document-order pairing misaligns whenever one side's
            // capture contains an extra instance of a component the
            // other side lacks (YouTube reuses ids such as "button"
            // and "interaction" across component instances, and which
            // instances a capture contains varies with construction
            // state): every later occurrence shifts by one, and the
            // tag/parent verification then refuses the shifted
            // candidates. Pair structurally first: occurrences
            // sharing a tag AND a parent identity are the same
            // instance kind and pair in document order within that
            // subgroup. Leftovers pair in document order under the
            // same verification as before; a leftover candidate that
            // fails it cannot be verified from identity alone and
            // stays ambiguous, and unpaired excess stays
            // only-on-one-side.
            var usedOurs = new bool[ours.Count];
            var usedTheirs = new bool[theirs.Count];
            var consumedOurs = new bool[ours.Count];
            var consumedTheirs = new bool[theirs.Count];
            static string SubgroupKey(Box b) => (b.TagName ?? "").ToUpperInvariant() + "\u001f" + (b.ParentStableId ?? "");
            var theirsByKey = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
            for (int j = 0; j < theirs.Count; j++)
            {
                var key = SubgroupKey(theirs[j]);
                if (!theirsByKey.TryGetValue(key, out var q)) theirsByKey[key] = q = new Queue<int>();
                q.Enqueue(j);
            }
            for (int i = 0; i < ours.Count; i++)
            {
                if (theirsByKey.TryGetValue(SubgroupKey(ours[i]), out var q) && q.Count > 0)
                {
                    int j = q.Dequeue();
                    pairs.Add(new Pair(ours[i], theirs[j], "order", false));
                    order++;
                    usedOurs[i] = true; usedTheirs[j] = true;
                }
            }
            var leftOurs = new List<int>();
            var leftTheirs = new List<int>();
            for (int i = 0; i < ours.Count; i++) if (!usedOurs[i]) leftOurs.Add(i);
            for (int j = 0; j < theirs.Count; j++) if (!usedTheirs[j]) leftTheirs.Add(j);
            int pairable = Math.Min(leftOurs.Count, leftTheirs.Count);
            for (int k = 0; k < pairable; k++)
            {
                int i = leftOurs[k], j = leftTheirs[k];
                bool tagsAgree = ours[i].TagName is { } a2 && theirs[j].TagName is { } b2
                    ? string.Equals(a2, b2, StringComparison.OrdinalIgnoreCase)
                    : ours[i].TagName is null || theirs[j].TagName is null;
                bool parentsAgree = ours[i].ParentStableId is { } pa2 && theirs[j].ParentStableId is { } pb2
                    ? pa2 == pb2
                    : ours[i].ParentStableId is null || theirs[j].ParentStableId is null;
                if (tagsAgree && parentsAgree)
                {
                    pairs.Add(new Pair(ours[i], theirs[j], "order", false));
                    order++;
                    usedOurs[i] = true; usedTheirs[j] = true;
                }
                else
                {
                    ambiguous.Add(new { stableId = id, index = i, reason = "duplicated identity; document-order candidate failed tag/parent verification" });
                    consumedOurs[i] = true; consumedTheirs[j] = true;
                }
            }
            for (int i = 0; i < ours.Count; i++) if (!usedOurs[i] && !consumedOurs[i]) onlyInNct.Add(id);
            for (int j = 0; j < theirs.Count; j++) if (!usedTheirs[j] && !consumedTheirs[j]) onlyInChrome.Add(id);
        }
        // ---- SVG coverage (Stage 2, R7) --------------------------------
        // Unpaired SVG-internal boxes are named coverage classes
        // (text / use-shadow / shape), not layout divergence: route
        // them out of the only-on-one-side lists by tag, and run the
        // verdict on the divergence remainder only. Paired boxes are
        // untouched -- a class both sides box still compares
        // geometrically, whatever its tag.
        var svgCoverage = SvgCoverage.Partition(
            onlyInChrome.Select(id => (id, chromeTag.GetValueOrDefault(id))),
            onlyInNct.Select(id => (id, nctTag.GetValueOrDefault(id))));
        onlyInNct = svgCoverage.Nct.Divergence.ToList();
        onlyInChrome = svgCoverage.Chrome.Divergence.ToList();
        int missing = onlyInNct.Count + onlyInChrome.Count;

        // ---- categories ----------------------------------------------
        var viewport = nct.EffectiveViewport;
        var layoutCat = ComputeCategory(pairs, layout: true, tolerance, viewport);
        var clientCat = ComputeCategory(pairs, layout: false, tolerance, viewport);
        bool layoutPrimary = pairs.Count == 0 || layoutCat.Compared * 2 >= pairs.Count;
        var primary = layoutPrimary ? layoutCat : clientCat;
        if (!layoutPrimary) reasons.Add("the layout category was measured for fewer than half the matched pairs; the verdict is taken from the client category");

        // ---- divergent clusters (primary category) -------------------
        var nctParent = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var box in nct.Elements) nctParent.TryAdd(box.StableId, box.ParentStableId);
        var beyondIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < pairs.Count; i++)
            if (primary.ByPair.TryGetValue(i, out var pc) && !pc.Within) beyondIds.Add(pairs[i].Nct.StableId);
        var clusters = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            if (!beyondIds.Contains(pair.Nct.StableId)) continue;
            string? ancestor = pair.Nct.ParentStableId;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (ancestor is not null && beyondIds.Contains(ancestor) && seen.Add(ancestor))
                ancestor = nctParent.TryGetValue(ancestor, out var up) ? up : null;
            string clusterKey = ancestor ?? "(document root)";
            clusters[clusterKey] = clusters.GetValueOrDefault(clusterKey) + 1;
        }
        var topClusters = clusters.OrderByDescending(kv => kv.Value).Take(5)
            .Select(kv => new { ancestor = kv.Key, divergentBoxes = kv.Value }).ToList();

        // ---- verdict ---------------------------------------------------
        string verdict;
        int exitCode;
        var nv = nct.EffectiveViewport;
        var cv = chrome.EffectiveViewport;
        bool viewportMatch = Math.Abs(nv.W - cv.W) <= 0.5 && Math.Abs(nv.H - cv.H) <= 0.5;
        bool dprMatch = nct.Dpr is null || chrome.Dpr is null || Math.Abs(nct.Dpr.Value - chrome.Dpr.Value) <= 0.01;
        if (nct.LayoutViewport is null || chrome.LayoutViewport is null)
            reasons.Add("one side did not record its effective layout viewport; the requested viewport was compared instead (a pre-revision dump)");
        if (nct.ParseError is not null || chrome.ParseError is not null)
        {
            verdict = "invalid"; exitCode = 2;
            if (nct.ParseError is not null) reasons.Add(nct.ParseError);
            if (chrome.ParseError is not null) reasons.Add(chrome.ParseError);
        }
        else if (nct.Malformed.Count + chrome.Malformed.Count > 0)
        {
            verdict = "invalid"; exitCode = 2;
            reasons.Add($"{nct.Malformed.Count + chrome.Malformed.Count} malformed element record(s) across the two dumps; malformed captures cannot pass");
        }
        else if (!viewportMatch)
        {
            verdict = "invalid"; exitCode = 2;
            reasons.Add($"effective layout viewports differ (nct {nv.W}x{nv.H}, chrome {cv.W}x{cv.H}); geometry at different layout widths is not comparable");
        }
        else if (!dprMatch)
        {
            verdict = "invalid"; exitCode = 2;
            reasons.Add($"device pixel ratios differ (nct {nct.Dpr}, chrome {chrome.Dpr})");
        }
        else if (nct.SettleOutcome == "timeout" || chrome.SettleOutcome == "timeout")
        {
            verdict = "incomplete"; exitCode = 2;
            var unmet = new List<string>();
            if (nct.SettleOutcome == "timeout") unmet.Add(nct.SettleStage is { Length: > 0 } ns ? $"nct at stage {ns}" : "nct");
            if (chrome.SettleOutcome == "timeout") unmet.Add(chrome.SettleStage is { Length: > 0 } cs ? $"chrome at stage {cs}" : "chrome");
            reasons.Add($"a capture's settle timed out ({string.Join(", ", unmet)}); an unsettled page state yields no parity verdict");
        }
        else if (nct.Elements.Count == 0 || chrome.Elements.Count == 0)
        {
            verdict = "invalid"; exitCode = 2;
            reasons.Add($"an empty capture cannot pass (nct {nct.Elements.Count} elements, chrome {chrome.Elements.Count})");
        }
        else if (pairs.Count == 0)
        {
            verdict = "incomparable"; exitCode = 2;
            reasons.Add("the two captures share no corresponding elements; they are different page states, not a layout mismatch");
        }
        else if (pairs.Count < 0.5 * Math.Min(nct.Elements.Count, chrome.Elements.Count))
        {
            verdict = "incomparable"; exitCode = 2;
            reasons.Add($"only {pairs.Count} of {Math.Min(nct.Elements.Count, chrome.Elements.Count)} elements on the smaller side correspond; the captures are different page states, not a layout mismatch");
        }
        else if (nct.Truncated || chrome.Truncated)
        {
            verdict = "partial"; exitCode = 1;
            reasons.Add("a capture was truncated by the element cap; the verdict covers the compared subset only");
            if (primary.Disjoint > 0 || primary.Beyond > 0 || missing > 0)
                reasons.Add("the compared subset also has geometry differences");
        }
        else if (ambiguous.Count > 0)
        {
            verdict = "incomplete"; exitCode = 2;
            reasons.Add($"correspondence is incomplete: {ambiguous.Count} ambiguous identit(ies) could not be paired with confidence");
        }
        else if (primary.Disjoint > 0 || primary.Beyond > 0 || missing > 0)
        {
            verdict = "mismatch"; exitCode = 1;
        }
        else
        {
            verdict = "pass"; exitCode = 0;
        }

        // ---- rows ------------------------------------------------------
        var rows = new List<object>();
        for (int pairIndex = 0; pairIndex < pairs.Count; pairIndex++)
        {
            var pair = pairs[pairIndex];
            layoutCat.ByPair.TryGetValue(pairIndex, out var lp);
            clientCat.ByPair.TryGetValue(pairIndex, out var cp);
            var p = (layoutPrimary ? lp : cp) ?? lp ?? cp;
            if (p is null) continue;
            rows.Add(new
            {
                stableId = pair.Nct.StableId,
                tagName = pair.Nct.TagName,
                matchConfidence = pair.Confidence,
                parentMismatch = pair.ParentMismatch,
                intersects = p.Hits,
                intersectionArea = Math.Round(p.Hits ? Math.Max(0, (Math.Min(p.Nct.Right, p.Chrome.Right) - Math.Max(p.Nct.X, p.Chrome.X))) * Math.Max(0, (Math.Min(p.Nct.Bottom, p.Chrome.Bottom) - Math.Max(p.Nct.Y, p.Chrome.Y))) : 0, 2),
                withinTolerance = p.Within,
                iou = Math.Round(p.Iou, 4),
                delta = new { dx = Round(p.Dx), dy = Round(p.Dy), dw = Round(p.Dw), dh = Round(p.Dh) },
                layoutDelta = lp is not null ? new { dx = Round(lp.Dx), dy = Round(lp.Dy), dw = Round(lp.Dw), dh = Round(lp.Dh) } : null,
                clientDelta = cp is not null ? new { dx = Round(cp.Dx), dy = Round(cp.Dy), dw = Round(cp.Dw), dh = Round(cp.Dh) } : null,
                nct = new
                {
                    rect = pair.Nct.Client is { } nc ? RectJson(nc.X, nc.Y, nc.W, nc.H) : null,
                    layoutRect = pair.Nct.Layout is { } nl ? RectJson(nl.X, nl.Y, nl.W, nl.H) : null,
                },
                chrome = new
                {
                    rect = pair.Chrome.Client is { } cc ? RectJson(cc.X, cc.Y, cc.W, cc.H) : null,
                    layoutRect = pair.Chrome.Layout is { } cl2 ? RectJson(cl2.X, cl2.Y, cl2.W, cl2.H) : null,
                },
            });
        }

        var report = new
        {
            // Schema 2 (Stage 2, R7): adds coverage.svg (the named
            // SVG coverage classes) and the summary's
            // coverageOnlyInNct / coverageOnlyInChrome counts; the
            // top-level onlyInNct / onlyInChrome lists and counts
            // now carry divergence only.
            schemaVersion = 2,
            kind = "layout-compare",
            url = nct.Url,
            verdict = new { @class = verdict, exitCode, reasons },
            primaryCategory = layoutPrimary ? "layout" : "client",
            viewport = new { width = (int)nct.ViewportW, height = (int)nct.ViewportH },
            chromeViewport = new { width = (int)chrome.ViewportW, height = (int)chrome.ViewportH },
            viewportMatch,
            layoutViewport = new
            {
                nct = new { width = nv.W, height = nv.H },
                chrome = new { width = cv.W, height = cv.H },
                match = viewportMatch,
            },
            devicePixelRatio = new { nct = nct.Dpr, chrome = chrome.Dpr, match = dprMatch },
            pageStates = new
            {
                nct = new { url = nct.Url, title = nct.Title, userAgent = nct.UserAgent },
                chrome = new { url = chrome.Url, title = chrome.Title, userAgent = chrome.UserAgent },
                urlMismatch = nct.Url != chrome.Url && chrome.Url.Length > 0,
            },
            settle = new { nctOutcome = nct.SettleOutcome, chromeOutcome = chrome.SettleOutcome, nctStage = nct.SettleStage, chromeStage = chrome.SettleStage },
            coverage = new
            {
                documentsCaptured = 1,
                frameInternalsCaptured = nct.FrameInternalsCaptured && chrome.FrameInternalsCaptured,
                note = "element counts and all metrics cover the top document's light-DOM tree only; frame embedding elements are included, frame internals are not (both engines)",
                // Stage 2, R7: unpaired SVG-internal boxes by coverage
                // class (text / use-shadow / shape). These boxes left
                // the only-on-one-side lists above and do not count
                // as layout divergence; the per-class lists name every
                // box that left divergence.
                svg = new Dictionary<string, object>
                {
                    [SvgCoverage.Text] = new { onlyInChrome = svgCoverage.Chrome.Text, onlyInNct = svgCoverage.Nct.Text },
                    [SvgCoverage.UseShadow] = new { onlyInChrome = svgCoverage.Chrome.UseShadow, onlyInNct = svgCoverage.Nct.UseShadow },
                    [SvgCoverage.Shape] = new { onlyInChrome = svgCoverage.Chrome.Shape, onlyInNct = svgCoverage.Nct.Shape },
                },
            },
            matching = new { strong, order, ambiguous = ambiguous.Count },
            malformed = new { nct = nct.Malformed, chrome = chrome.Malformed },
            tolerance,
            summary = new
            {
                compared = primary.Compared,
                intersecting = primary.Intersecting,
                disjoint = primary.Disjoint,
                withinTolerance = primary.Within,
                beyondTolerance = primary.Beyond,
                onlyInNct = onlyInNct.Count,
                onlyInChrome = onlyInChrome.Count,
                coverageOnlyInNct = svgCoverage.Nct.Text.Count + svgCoverage.Nct.UseShadow.Count + svgCoverage.Nct.Shape.Count,
                coverageOnlyInChrome = svgCoverage.Chrome.Text.Count + svgCoverage.Chrome.UseShadow.Count + svgCoverage.Chrome.Shape.Count,
                ambiguous = ambiguous.Count,
                nctElements = nct.Elements.Count,
                chromeElements = chrome.Elements.Count,
                nctTruncated = nct.Truncated,
                chromeTruncated = chrome.Truncated,
            },
            categories = new { layout = CategoryJson(layoutCat), client = CategoryJson(clientCat) },
            firstDivergentAncestor = topClusters.Count > 0 ? topClusters[0].ancestor : null,
            divergentClusters = topClusters,
            elements = rows,
            onlyInNct,
            onlyInChrome,
            ambiguousIdentities = ambiguous,
        };
        return new CompareOutcome(
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }),
            primary.Compared, primary.Intersecting, primary.Disjoint, missing, primary.Beyond,
            verdict, exitCode);
    }

    private static double Round(double value) => Math.Round(value, 2);

    // ------------------------------------------------------------------
    // Minimal CDP client (browser-level websocket, flattened sessions).
    // ------------------------------------------------------------------

    private sealed class CdpConnection : IAsyncDisposable
    {
        private readonly ClientWebSocket socket = new();
        private readonly Dictionary<int, TaskCompletionSource<JsonElement>> pending = new();
        private readonly List<JsonElement> events = new();
        private readonly SemaphoreSlim eventSignal = new(0);
        private int nextId;
        private Task? reader;

        public async Task ConnectAsync(Uri wsUri, CancellationToken token)
        {
            await socket.ConnectAsync(wsUri, token);
            reader = Task.Run(() => ReadLoopAsync(token), token);
        }

        private async Task ReadLoopAsync(CancellationToken token)
        {
            var buffer = new byte[64 * 1024];
            var message = new MemoryStream();
            try
            {
                while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
                {
                    var result = await socket.ReceiveAsync(buffer, token);
                    if (result.MessageType == WebSocketMessageType.Close) break;
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    var text = Encoding.UTF8.GetString(message.ToArray());
                    message.SetLength(0);
                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("id", out var idElement))
                    {
                        int id = idElement.GetInt32();
                        TaskCompletionSource<JsonElement>? waiter;
                        lock (pending) { pending.Remove(id, out waiter); }
                        if (waiter is not null)
                        {
                            if (root.TryGetProperty("error", out var error))
                                waiter.TrySetException(new InvalidOperationException($"CDP error: {error.GetRawText()}"));
                            else if (root.TryGetProperty("result", out var value))
                                waiter.TrySetResult(value.Clone());
                            else
                                waiter.TrySetResult(default);
                        }
                    }
                    else if (root.TryGetProperty("method", out _))
                    {
                        lock (events) events.Add(root.Clone());
                        eventSignal.Release();
                    }
                }
            }
            catch (OperationCanceledException) { /* shutting down */ }
            catch (WebSocketException) { /* shutting down */ }
        }

        public async Task<JsonElement> CallAsync(string method, object? parameters, string? sessionId, CancellationToken token)
        {
            int id = Interlocked.Increment(ref nextId);
            var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (pending) pending[id] = waiter;
            var envelope = new Dictionary<string, object?> { ["id"] = id, ["method"] = method };
            if (sessionId is not null) envelope["sessionId"] = sessionId;
            if (parameters is not null) envelope["params"] = parameters;
            var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope));
            await socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, token);
            using var registration = token.Register(() => waiter.TrySetCanceled(token));
            return await waiter.Task;
        }

        public async Task WaitEventAsync(string method, string sessionId, TimeSpan timeout, CancellationToken token)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                lock (events)
                {
                    foreach (var e in events)
                    {
                        if (e.TryGetProperty("method", out var m) && m.GetString() == method &&
                            e.TryGetProperty("sessionId", out var s) && s.GetString() == sessionId)
                            return;
                    }
                }
                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException($"Chrome did not raise {method} within {timeout.TotalSeconds:0} seconds.");
                await eventSignal.WaitAsync(TimeSpan.FromMilliseconds(250), token);
            }
        }

        /// <summary>Incremental event read for polling loops (the
        /// settle contract's network accounting): appends events
        /// from `fromIndex` onward to `into` and returns the new
        /// total count, which the caller passes back as the next
        /// cursor.</summary>
        public int DrainEvents(int fromIndex, List<JsonElement> into)
        {
            lock (events)
            {
                for (int i = Math.Max(0, fromIndex); i < events.Count; i++) into.Add(events[i]);
                return events.Count;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (socket.State == WebSocketState.Open)
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
            }
            catch { /* best effort */ }
            socket.Dispose();
            if (reader is not null)
            {
                try { await reader; } catch { /* reader faults are teardown noise */ }
            }
        }
    }
}

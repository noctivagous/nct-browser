using System.Globalization;
using Nct.Browser.Core.JavaScript;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

/// <summary>
/// Per-page animation state: the collected @keyframes rules, the
/// running CSS animations and transitions, and the previous style
/// snapshot transitions trigger against. Owned by the PageContext;
/// advanced explicitly by the view with the page's animation clock
/// (TimeSpan on an injectable TimeProvider — never DateTime.UtcNow —
/// so checks drive it with a ManualClock and no real-time waits).
///
/// Cascade interplay: the browser applies these as an overlay AFTER
/// the engine cascade (Update takes the cascaded base styles and
/// returns winning animated values per element). Transitions trigger
/// on base-style changes; CSS animations override transitions for
/// the same property; both override the base declarations (the
/// !important interplay is a documented gap: the overlay always wins).
///
/// Revision note: the view bumps its animation revision whenever this
/// state holds live records, so style stays fresh while time advances
/// without any document change.
/// </summary>
internal sealed class PageAnimationState
{
    private readonly Dictionary<string, CssKeyframesRule> keyframes = new(StringComparer.Ordinal);
    private readonly Dictionary<(string NodeId, int Index), ActiveCssAnimation> animations = new();
    private readonly Dictionary<(string NodeId, string Property), ActiveTransition> transitions = new();
    private readonly Dictionary<string, Dictionary<string, string>> previousBase = new(StringComparer.Ordinal);
    private Dictionary<string, Dictionary<string, string>> overlay = new(StringComparer.Ordinal);
    private long transitionSeq;
    // CSS animations cancelled from script stay gone across style
    // passes (only a rename, or an explicit play(), brings one back),
    // while transitions never resurrect on their own: they restart
    // only on a fresh computed-style change.
    private readonly Dictionary<string, (string NodeId, int Index, string Name)> cancelled = new(StringComparer.Ordinal);

    // Script animations (Element.animate, played Animation objects):
    // the same kind of record, on the same clock, that
    // getAnimations() lists ΓÇö but with no style backing, so they
    // live in their own table keyed by unique record id and never
    // reconcile against the cascade.
    private readonly Dictionary<string, ActiveScriptAnimation> scripts = new(StringComparer.Ordinal);
    private long sequence;

    public bool HasRunning => transitions.Count > 0 || scripts.Count > 0 || animations.Values.Any(a => !a.FinishedNaturally);

    /// <summary>The overlay as of the last sample pass (Update or
    /// resample): the frame pump diffs its resample against this so
    /// consecutive quiet turns converge without touching the
    /// layout-committed overlay the paint paths own.</summary>
    internal Dictionary<string, Dictionary<string, string>> SampledOverlay => overlay;

    /// <summary>Completion events owed from the last sample pass:
    /// transitions and CSS animations that finished naturally
    /// (not cancelled, retargeted, or reconciled away). The view
    /// drains this after resampling and posts one DOM event per
    /// entry; the queue itself never dispatches.</summary>
    internal sealed record FinishedAnimationEvent(string NodeId, string Type, string NameOrProperty, double ElapsedSeconds);

    private readonly List<FinishedAnimationEvent> finished = [];

    internal List<FinishedAnimationEvent> TakeFinishedAnimationEvents()
    {
        if (finished.Count == 0) return [];
        var owed = finished.ToList();
        finished.Clear();
        return owed;
    }

    internal bool HasOwedCompletionEvents => finished.Count > 0;

    /// <summary>Structural clock for the record tables: advanced
    /// whenever a record is added, removed, retargeted, or has its
    /// sampling inputs changed outside a style pass (script API
    /// calls, retirements). Lets a layout pass tell a genuine
    /// animation change from the clock merely advancing on
    /// unchanged records — the T1b-i quantization.</summary>
    internal long MutationVersion { get; private set; }

    private void Touch() => MutationVersion++;

    public void SetKeyframes(IEnumerable<CssKeyframesRule> rules)
    {
        keyframes.Clear();
        foreach (var rule in rules) keyframes[rule.Name] = rule;
    }

    /// <summary>Advances all records to <paramref name="now"/> and
    /// returns the animated overlay (node id to property to winning
    /// value). Also refreshes the script-visible snapshot cache.</summary>
    public Dictionary<string, Dictionary<string, string>> Update(
        IReadOnlyDictionary<string, ComputedStyle> baseStyles, TimeSpan now)
    {
        var next = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        // The frame's pending tasks resolve here, after the rAF
        // callbacks ran (Chrome 158: pending still reads true in the
        // frame's own rAF, false from the next frame on). Flags
        // raised before this update clear; records created inside it
        // keep theirs until the next update.
        var pendingBefore = new HashSet<ActiveScriptAnimation>(scripts.Values.Where(r => r.PendingTask));
        var cssPendingBefore = new HashSet<ActiveCssAnimation>(animations.Values.Where(r => r.PendingTask));

        // CSS animations: reconcile records with the current specs,
        // then sample the survivors.
        var seen = new HashSet<(string, int)>();
        foreach (var (nodeId, style) in baseStyles)
        {
            var values = style.Values;
            if (!values.ContainsKey("animation") && !values.ContainsKey("animation-name")) continue;
            var specs = AnimationSpecParser.Parse(values);
            for (var index = 0; index < specs.Count; index++)
            {
                var spec = specs[index];
                if (string.Equals(spec.Name, "none", StringComparison.OrdinalIgnoreCase)) continue;
                if (!keyframes.TryGetValue(spec.Name, out var rule)) continue;
                var key = (nodeId, index);
                seen.Add(key);
                // A rename lifts a script cancellation; any other
                // cancelled name stays gone.
                foreach (var cancelId in cancelled.Keys.ToArray())
                    if (cancelled[cancelId] is var c && c.NodeId == nodeId && c.Index == index && !string.Equals(c.Name, spec.Name, StringComparison.Ordinal))
                        cancelled.Remove(cancelId);
                if (cancelled.Values.Any(c => c.NodeId == nodeId && c.Index == index && string.Equals(c.Name, spec.Name, StringComparison.Ordinal)))
                    continue;
                if (!animations.TryGetValue(key, out var record) || !string.Equals(record.Name, spec.Name, StringComparison.Ordinal))
                {
                    // A fresh CSS record auto-plays (Chrome 158: pending
                    // until the next frame, like a fresh animate()).
                    record = new ActiveCssAnimation(nodeId, index, spec.Name, now) { Generation = ++sequence, PendingTask = true };
                    animations[key] = record;
                    Touch();
                }
                record.Resync(spec, rule, now);
                if (record.NodeId is null) continue;
                if (record.KeyframesRule is not { } effectiveRule) continue;
                if (!record.FinishedNaturally && record.HasEndedNaturally(now))
                {
                    // Natural finish: the end event fires regardless
                    // of fill, once. A finished non-filling animation
                    // has no effect and, per the getAnimations
                    // contract, is no longer listed. It samples as
                    // phase None past the end, never After, so the
                    // retire pass tests the clock explicitly. The
                    // record stays in its slot (restart suppression,
                    // effect identity); the skip below releases only
                    // the non-filling ones — fills keep sampling.
                    record.MarkFinishedNaturally();
                    finished.Add(new FinishedAnimationEvent(record.NodeId!, "animationend", record.Name, record.ElapsedActive(now)));
                    Touch();
                }
                if (record.FinishedNaturally && record.FillSnapshot() == AnimationFillMode.None) continue;
                var local = record.Current(now);
                var sample = AnimationClock.Sample(record.TimingSnapshot(), local);
                if (sample.Phase == AnimationPhase.None) continue;
                var effectComposite = record.OverrideComposite;
                string? Underlying(string property) => BaseValue(baseStyles, record.NodeId!, property);
                foreach (var (property, value) in SampleKeyframes(
                    effectiveRule, sample.Progress, record.TimingSnapshot().Timing, effectComposite, Underlying))
                {
                    var target = record.NodeId;
                    if (!next.TryGetValue(target, out var props)) next[target] = props = new(StringComparer.OrdinalIgnoreCase);
                    props[property] = value;
                }
            }
        }
        foreach (var key in animations.Keys.Where(k => !seen.Contains(k)).ToArray())
        {
            animations.Remove(key);
            Touch();
        }

        // Transitions: start/retarget on base-style changes, then sample.
        TriggerTransitions(baseStyles, now);
        SampleTransitions(next, now);

        // Script animations: sample on the same clock. They apply
        // after the CSS records (a script effect wins its
        // properties over a CSS one).
        SampleScripts(next, baseStyles, now);

        // The previous snapshot for the next trigger pass.
        foreach (var (nodeId, style) in baseStyles)
            previousBase[nodeId] = new Dictionary<string, string>(style.Values, StringComparer.Ordinal);
        foreach (var nodeId in previousBase.Keys.Where(k => !baseStyles.ContainsKey(k)).ToArray())
            previousBase.Remove(nodeId);

        overlay = next;
        foreach (var record in pendingBefore) record.PendingTask = false;
        foreach (var record in cssPendingBefore) record.PendingTask = false;
        return next;
    }

    /// <summary>Re-samples the EXISTING records at
    /// <paramref name="now"/> without base-style reconciliation (G5
    /// animation fast path): no new records start, no transitions
    /// trigger, and the previous-base snapshot is untouched, so a
    /// pure clock advance never invents or kills anything. Records
    /// retire exactly like Update retires them. Only valid while no
    /// style, layout, image, or frame change has landed since the
    /// last Update — the view gates that, not this method.</summary>
    public Dictionary<string, Dictionary<string, string>> Resample(TimeSpan now)
    {
        var next = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var record in animations.Values
            .OrderBy(a => a.NodeId, StringComparer.Ordinal).ThenBy(a => a.Index).ToArray())
        {
            if (!keyframes.TryGetValue(record.Name, out var rule)) continue;
            if (!record.FinishedNaturally && record.HasEndedNaturally(now))
            {
                // Natural finish on the resample path: the end event
                // fires regardless of fill, once; the slot stays
                // held (see Update) and only non-filling records
                // stop sampling here.
                record.MarkFinishedNaturally();
                if (record.NodeId is not null)
                    finished.Add(new FinishedAnimationEvent(record.NodeId, "animationend", record.Name, record.ElapsedActive(now)));
                Touch();
            }
            if (record.FinishedNaturally && record.FillSnapshot() == AnimationFillMode.None) continue;
            var local = record.Current(now);
            var sample = AnimationClock.Sample(record.TimingSnapshot(), local);
            if (sample.Phase == AnimationPhase.None) continue;
            // G5 fast path: no base-style snapshot is available here,
            // so add/accumulate compositing falls back to the raw
            // keyframe value (null underlying), exactly the old
            // two-argument behavior; replace-composite records sample
            // identically to the full Update path.
            foreach (var (property, value) in SampleKeyframes(rule, sample.Progress,
                record.TimingSnapshot().Timing, record.OverrideComposite, _ => null))
            {
                if (!next.TryGetValue(record.NodeId, out var props)) next[record.NodeId] = props = new(StringComparer.OrdinalIgnoreCase);
                props[property] = value;
            }
        }
        SampleTransitions(next, now);
        overlay = next;
        return next;
    }

    /// <summary>Whether the animation currently has a pending play
    /// or pause task (Chrome 158: true from the scheduling call
    /// until the next frame update; transitions never pend --
    /// their pause/play are no-ops).</summary>
    public bool GetPending(string id)
    {
        if (scripts.TryGetValue(id, out var script)) return script.PendingTask;
        var css = animations.Values.FirstOrDefault(a => a.Id == id);
        if (css is not null) return css.PendingTask;
        return false;
    }

    public string? GetAnimatedValue(string nodeId, string property) =>
        overlay.TryGetValue(nodeId, out var props) && props.TryGetValue(property, out var value) ? value : null;

    /// <summary>The live script snapshot: transitions first, then CSS
    /// animations (the order the getAnimations WPT pins), each with
    /// its current play state and time.</summary>
    public List<AnimationSnapshot> GetAnimations(string? nodeId, TimeSpan now, bool subtree, Func<string, IEnumerable<string>>? descendants = null)
    {
        var result = new List<AnimationSnapshot>();
        bool Own(string? id) => nodeId is null || (subtree
            ? id == nodeId || descendants?.Invoke(nodeId)?.Contains(id) == true
            : id == nodeId);
        foreach (var record in transitions.Values.Where(t => Own(t.NodeId)).OrderBy(t => t.Sequence))
            result.Add(new(record.Id, "CSSTransition", record.Property,
                record.PlayState(now), (now - record.Start - record.Delay).TotalMilliseconds < 0 ? 0 : record.Current(now).TotalMilliseconds,
                record.Start.TotalMilliseconds, record.Generation, null));
        foreach (var record in animations.Values.Where(a => Own(a.NodeId)).OrderBy(a => a.NodeId, StringComparer.Ordinal).ThenBy(a => a.Index))
        {
            var local = record.Current(now);
            var sample = AnimationClock.Sample(record.TimingSnapshot(), local);
            if (sample.Phase == AnimationPhase.None) continue;
            if (sample.Phase == AnimationPhase.After && record.FillSnapshot() == AnimationFillMode.None) continue;
            result.Add(new(record.Id, "CSSAnimation", record.Name,
                record.ScriptPlayState(now), local.TotalMilliseconds, record.Start.TotalMilliseconds,
                record.Generation, null));
        }
        // Script animations sample on the same clock and list after
        // the CSS records (getAnimations order: transitions, CSS
        // animations, then script animations). A script animation
        // wins its properties over a CSS one (the replace stack:
        // later effects override earlier ones).
        foreach (var record in scripts.Values.Where(a => Own(a.NodeId)).OrderBy(a => a.Generation))
        {
            var tlNow = (now - record.TimelineOrigin).TotalMilliseconds;
            var localMs = record.LocalMs(tlNow);
            var playState = record.PlayState(tlNow);
            // Finished animations stay listed (Web Animations: a
            // finished animation is still associated with its target;
            // only cancelled or replaced records leave the listing).
            // Dropping them here hid finished wrappers from
            // LookupAnimation (idle/null reads on live objects).
            result.Add(new(record.Id, "Animation", "",
                playState, localMs, record.StartMs(tlNow), record.Generation, record.ScriptId));
        }
        return result;
    }

    public bool Pause(string id, TimeSpan now)
    {
        if (Find(id, now) is { } record && record.Pause(now)) { Touch(); return true; }
        return false;
    }

    public bool Play(string id, TimeSpan now)
    {
        if (Find(id, now) is { } record)
        {
            var resumed = record.Play(now);
            if (resumed) Touch();
            return resumed;
        }
        return Restart(id, now);
    }

    public bool Cancel(string id)
    {
        foreach (var key in animations.Keys.ToArray())
            if (animations[key].Id == id)
            {
                var record = animations[key];
                animations.Remove(key);
                cancelled[id] = (record.NodeId, record.Index, record.Name);
                Touch();
                return true;
            }
        foreach (var key in transitions.Keys.ToArray())
            if (transitions[key].Id == id) { transitions.Remove(key); Touch(); return true; }
        foreach (var key in scripts.Keys.ToArray())
            if (key == id) { scripts.Remove(key); Touch(); return true; }
        return false;
    }

    // ---- script animations (Element.animate, Animation objects) ----

    public string CreateScriptAnimation(ScriptAnimationData data, TimeSpan now)
    {
        var generation = ++sequence;
        var id = $"wa:{generation}";
        var origin = TimeSpan.FromMilliseconds(data.TimelineOriginMs);
        var record = new ActiveScriptAnimation(id, data.NodeId, generation, origin)
        {
            ScriptId = data.ScriptId,
            Rate = data.PlaybackRate,
            AnchorTlMs = (now - origin).TotalMilliseconds,
            // Element.animate() auto-plays: Chrome 158 reads pending
            // true until the first frame update resolves the task.
            PendingTask = true,
        };
        ApplyScriptTiming(record, data.Timing);
        record.Keyframes = ScriptKeyframeSampling.Resolve(data.Keyframes.Select(k =>
            new UnresolvedScriptKeyframe(k.Offset, k.Declarations, k.Easing, k.Composite)).ToList());
        scripts[id] = record;
        Touch();
        return id;
    }

    private static void ApplyScriptTiming(ActiveScriptAnimation record, ScriptTimingData timing)
    {
        record.DurationIsAuto = timing.DurationIsAuto;
        record.Duration = timing.DurationIsAuto ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Max(0, timing.DurationMs));
        record.Delay = TimeSpan.FromMilliseconds(timing.DelayMs);
        record.EndDelay = TimeSpan.FromMilliseconds(timing.EndDelayMs);
        record.FillText = timing.Fill;
        record.IterationStart = timing.IterationStart;
        record.Iterations = timing.InfiniteIterations ? double.PositiveInfinity : Math.Max(0, timing.Iterations);
        record.Direction = ParseDirection(timing.Direction);
        record.TimingText = timing.Easing;
        record.Timing = TimingFunction.TryParseEasing(timing.Easing, out var fn, out _) ? fn : TimingFunction.Identity;
        record.Composite = timing.Composite;
        record.IterationComposite = timing.IterationComposite;
    }

    private bool WithScript(string id, Func<ActiveScriptAnimation, bool> op)
    {
        if (!scripts.TryGetValue(id, out var record)) return false;
        var changed = op(record);
        if (changed) Touch();
        return changed;
    }

    private static AnimationDirection ParseDirection(string direction) => direction switch
    {
        "reverse" => AnimationDirection.Reverse,
        "alternate" => AnimationDirection.Alternate,
        "alternate-reverse" => AnimationDirection.AlternateReverse,
        _ => AnimationDirection.Normal,
    };

    private static AnimationFillMode ParseFill(string fill) => fill switch
    {
        "forwards" => AnimationFillMode.Forwards,
        "backwards" => AnimationFillMode.Backwards,
        "both" => AnimationFillMode.Both,
        _ => AnimationFillMode.None,
    };

    public bool UpdateScriptTiming(string id, ScriptTimingData timing, out string? error)
    {
        error = null;
        return WithScript(id, record => { ApplyScriptTiming(record, timing); return true; });
    }

    public bool SetScriptKeyframes(string id, List<ScriptKeyframeData> keyframes, out string? error)
    {
        error = null;
        return WithScript(id, record =>
        {
            record.Keyframes = ScriptKeyframeSampling.Resolve(keyframes.Select(k =>
                new UnresolvedScriptKeyframe(k.Offset, k.Declarations, k.Easing, k.Composite)).ToList());
            return true;
        });
    }

    /// <summary>Replaces a script record's whole effect (group /
    /// sequence assignment and effect-property writes on trees).
    /// A leaf clears any child tree and behaves like
    /// setKeyframes plus updateTiming; a group or sequence
    /// installs the child tree and its timing becomes the
    /// record (group) timing.</summary>
    public bool SetScriptEffect(string id, ScriptEffectData effect, out string? error)
    {
        error = null;
        return WithScript(id, record =>
        {
            record.GroupChildren.Clear();
            record.GroupIsSequence = false;
            if (effect.Kind is "group" or "sequence")
            {
                record.Keyframes = [];
                record.GroupChildren = effect.Children.Select(ScriptEffectNode.FromData).ToList();
                record.GroupIsSequence = effect.Kind == "sequence";
            }
            else
            {
                record.Keyframes = ScriptKeyframeSampling.Resolve(effect.Keyframes.Select(k =>
                    new UnresolvedScriptKeyframe(k.Offset, k.Declarations, k.Easing, k.Composite)).ToList());
            }
            ApplyScriptTiming(record, effect.Timing);
            return true;
        });
    }

    public IReadOnlyList<ScriptKeyframeSnapshot> GetScriptKeyframes(string id) =>
        scripts.TryGetValue(id, out var record)
            ? record.Keyframes.Select(k => new ScriptKeyframeSnapshot(
                k.SpecifiedOffset, k.Offset,
                new Dictionary<string, string>(k.Declarations, StringComparer.Ordinal),
                k.EasingText, k.Composite)).ToList()
            : [];

    public ScriptTimingSnapshot? GetScriptTiming(string id) =>
        scripts.TryGetValue(id, out var record) ? SnapshotTiming(record) : null;

    private static ScriptTimingSnapshot SnapshotTiming(ActiveScriptAnimation record) => new(
        record.DurationIsAuto, record.Duration.TotalMilliseconds,
        record.Delay.TotalMilliseconds, record.EndDelay.TotalMilliseconds,
        record.FillText, record.IterationStart,
        double.IsPositiveInfinity(record.Iterations) ? 0 : record.Iterations,
        double.IsPositiveInfinity(record.Iterations),
        record.Direction switch
        {
            AnimationDirection.Reverse => "reverse",
            AnimationDirection.Alternate => "alternate",
            AnimationDirection.AlternateReverse => "alternate-reverse",
            _ => "normal",
        },
        record.TimingText, record.Composite, record.IterationComposite);

    public ComputedTimingSnapshot? GetComputedScriptTiming(string id, TimeSpan now)
    {
        if (!scripts.TryGetValue(id, out var record)) return null;
        double tl = (now - record.TimelineOrigin).TotalMilliseconds;
        double endMs = record.EndMs();
        double activeMs = double.IsPositiveInfinity(endMs) ? double.PositiveInfinity
            : endMs - record.Delay.TotalMilliseconds - Math.Max(0, record.EndDelay.TotalMilliseconds);
        double? progress = null;
        double? iteration = null;
        double local = record.LocalMs(tl);
        var sample = AnimationClock.Sample(record.TimingSnapshot(), TimeSpan.FromMilliseconds(local));
        if (sample.Phase == AnimationPhase.Active)
        {
            // The current iteration and directed progress behind the
            // eased sample (Chrome 158: iterationStart 0.5 at local
            // 250 of 1000 reads iteration 0, progress 0.75).
            double duration = record.EffectiveDurationMs() / 1000;
            double shifted = duration > 0
                ? (local / 1000 - record.Delay.TotalSeconds) / duration + record.IterationStart
                : record.IterationStart;
            iteration = Math.Floor(shifted);
            double directed = Math.Clamp(shifted - iteration.Value, 0, 1);
            bool reversed = record.Direction switch
            {
                AnimationDirection.Reverse => true,
                AnimationDirection.Alternate => ((long)iteration.Value % 2) == 1,
                AnimationDirection.AlternateReverse => ((long)iteration.Value % 2) == 0,
                _ => false,
            };
            if (reversed) directed = 1 - directed;
            progress = record.Timing.Evaluate(directed);
        }
        return new(endMs, activeMs, local, progress, iteration, SnapshotTiming(record));
    }

    public bool SetScriptPlaybackRate(string id, double rate, TimeSpan now) =>
        WithScript(id, record => { record.SetRate(rate, now); return true; });

    public bool SetScriptStartTime(string id, double startMs, TimeSpan now) =>
        WithScript(id, record => { record.SetStartTime(startMs, now); return true; });

    public double? GetScriptStartTime(string id, TimeSpan now) =>
        scripts.TryGetValue(id, out var record)
            ? record.StartMs((now - record.TimelineOrigin).TotalMilliseconds)
            : null;

    /// <summary>A CSS record's live identity ignoring the listing's
    /// phase filter (a finished non-filling record leaves the
    /// getAnimations listing but keeps its record -- and its effect;
    /// null when the record is gone through cancel or rename).</summary>
    public (string Id, long Generation)? CssRecordIdentity(string id)
    {
        foreach (var record in animations.Values)
            if (record.Id == id) return (record.Id, record.Generation);
        return null;
    }

    public bool SetScriptTarget(string id, string? nodeId, bool hasEffect) =>
        WithScript(id, record =>
        {
            if (nodeId is not null) record.NodeId = nodeId;
            record.HasEffect = hasEffect;
            return true;
        });

    public bool SetScriptTimeline(string id, double originMs, bool nullTimeline) =>
        WithScript(id, record =>
        {
            record.TimelineOrigin = TimeSpan.FromMilliseconds(originMs);
            record.NullTimeline = nullTimeline;
            return true;
        });

    public bool SetScriptPersisted(string id) =>
        WithScript(id, record => { record.Persisted = true; return true; });

    public bool SetScriptId(string id, string scriptId) =>
        WithScript(id, record => { record.ScriptId = scriptId; return true; });

    public string? ScriptTargetNode(string id) =>
        scripts.TryGetValue(id, out var record) ? record.NodeId : null;

    public bool FinishScriptAnimation(string id, TimeSpan now, out string? error)
    {
        error = null;
        if (!scripts.TryGetValue(id, out var record)) return false;
        double active = record.EffectiveDurationMs() / 1000 * record.Iterations;
        if (double.IsNaN(active)) active = 0;
        if (double.IsPositiveInfinity(active) || double.IsPositiveInfinity(record.Rate)
            || double.IsNegativeInfinity(record.Rate))
        {
            error = "Cannot finish Animation with an infinite target effect end.";
            return false;
        }
        Touch();
        double tl = (now - record.TimelineOrigin).TotalMilliseconds;
        record.PositionMs = record.Rate < 0 ? 0 : record.EndMs();
        record.AnchorTlMs = tl;
        record.PendingTask = false;
        return true;
    }

    /// <summary>Jumps a CSS animation to its end. A transition
    /// finishes by completing now (it drops from the listing like
    /// a naturally ended one, per the ┬º116 contract).</summary>
    public bool FinishCssAnimation(string id, TimeSpan now, out string? error)
    {
        error = null;
        foreach (var key in transitions.Keys.ToArray())
            if (transitions[key].Id == id) { transitions.Remove(key); Touch(); return true; }
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        if (record is null) return false;
        Touch();
        double active = record.TimingSnapshot().Duration.TotalSeconds * record.TimingSnapshot().Iterations;
        if (double.IsNaN(active)) active = 0;
        if (double.IsPositiveInfinity(active))
        {
            error = "Cannot finish Animation with an infinite target effect end.";
            return false;
        }
        var spec = record.TimingSnapshot();
        record.PendingTask = false;
        return record.Seek(TimeSpan.FromSeconds(spec.Delay.TotalSeconds + active), now);
    }

    /// <summary>Samples one transition now for commitStyles.</summary>
    public Dictionary<string, string>? SampleTransitionNow(string id, TimeSpan now)
    {
        var record = transitions.Values.FirstOrDefault(t => t.Id == id);
        if (record is null) return null;
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [record.Property] = SampleTransitionValue(record, now),
        };
    }

    public string? TransitionNode(string id) =>
        transitions.Values.FirstOrDefault(t => t.Id == id)?.NodeId;

    /// <summary>Replaces a CSS record's effect (the CSS-side write
    /// path): keyframes resolve like script ones, timing maps onto
    /// an AnimationSpec. The record stays in its stylesheet slot
    /// under its stable id; the name and style-driven pause stay
    /// with the stylesheet.</summary>
    public bool SetCssEffect(string id, List<ScriptKeyframeData> keyframes, ScriptTimingData timing, out string? error)
    {
        error = null;
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        if (record is null) return false;
        record.RuleOverride = new CssKeyframesRule(record.Name, ScriptKeyframeSampling.Resolve(keyframes.Select(k =>
            new UnresolvedScriptKeyframe(k.Offset, k.Declarations, k.Easing, k.Composite)).ToList())
            .Select(k => new CssKeyframeStop(k.Offset,
                new Dictionary<string, string>(k.Declarations, StringComparer.Ordinal),
                k.EasingText, k.Composite)).ToList());
        record.TimingOverride = CssSpecFrom(timing, record.Name);
        record.OverrideComposite = timing.Composite == "auto" ? "replace" : timing.Composite;
        record.ApplyEffectiveTiming(record.TimingOverride);
        Touch();
        return true;
    }

    /// <summary>Clears a CSS record's effect overrides (setting
    /// effect null returns the record to the stylesheet).</summary>
    public bool ClearCssEffect(string id)
    {
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        if (record is null) return false;
        record.RuleOverride = null;
        record.TimingOverride = null;
        record.OverrideComposite = "replace";
        Touch();
        return true;
    }

    /// <summary>Retargets a CSS record (effect-target assignment).
    /// Null detaches: the record keeps its slot and timing but
    /// samples nowhere until retargeted.</summary>
    public bool SetCssEffectTarget(string id, string? nodeId)
    {
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        if (record is null) return false;
        record.NodeId = nodeId;
        Touch();
        return true;
    }

    public ComputedTimingSnapshot? GetComputedCssTiming(string id, TimeSpan now)
    {
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        return record?.ComputedTiming(now);
    }

    /// <summary>Reads a CSS record's synthesis data for the
    /// script-visible effect object (Chrome 158 shapes: the
    /// effect timing easing reads "linear"; the animation-level
    /// easing is distributed onto keyframes that declare none;
    /// per-keyframe composite has no CSS syntax and reads
    /// "auto"; the timing-function declaration itself is not a
    /// property and is stripped from the frames).</summary>
    public IAnimationBridge.CssEffectSnapshot? GetCssEffect(string id)
    {
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        if (record is null || record.KeyframesRule is null) return null;
        var spec = record.TimingSnapshot();
        return new(record.NodeId, record.KeyframesRule.Stops.Select(s =>
        {
            var decls = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (property, value) in s.Declarations)
                if (!string.Equals(property, "animation-timing-function", StringComparison.Ordinal))
                    decls[property] = value;
            return new ScriptKeyframeData(s.Offset, decls, s.Easing ?? spec.EasingText, s.Composite);
        }).ToList(), new ScriptTimingData(false,
            spec.Duration.TotalMilliseconds, spec.Delay.TotalMilliseconds, 0,
            FillText(spec.Fill), 0, spec.Iterations, double.IsPositiveInfinity(spec.Iterations),
            DirectionText(spec.Direction), "linear", "replace", "replace"));
    }

    private static string FillText(AnimationFillMode fill) => fill switch
    {
        AnimationFillMode.Forwards => "forwards",
        AnimationFillMode.Backwards => "backwards",
        AnimationFillMode.Both => "both",
        _ => "none",
    };

    private static string DirectionText(AnimationDirection direction) => direction switch
    {
        AnimationDirection.Reverse => "reverse",
        AnimationDirection.Alternate => "alternate",
        AnimationDirection.AlternateReverse => "alternate-reverse",
        _ => "normal",
    };

    private static AnimationSpec CssSpecFrom(ScriptTimingData timing, string name)
    {
        if (!TimingFunction.TryParseEasing(timing.Easing, out var fn, out var easingText))
        {
            fn = TimingFunction.Identity;
            easingText = "linear";
        }
        var direction = timing.Direction switch
        {
            "reverse" => AnimationDirection.Reverse,
            "alternate" => AnimationDirection.Alternate,
            "alternate-reverse" => AnimationDirection.AlternateReverse,
            _ => AnimationDirection.Normal,
        };
        var fill = timing.Fill switch
        {
            "forwards" => AnimationFillMode.Forwards,
            "backwards" => AnimationFillMode.Backwards,
            "both" => AnimationFillMode.Both,
            _ => AnimationFillMode.None,
        };
        return new(name,
            TimeSpan.FromMilliseconds(timing.DurationIsAuto ? 0 : Math.Max(0, timing.DurationMs)),
            TimeSpan.FromMilliseconds(timing.DelayMs),
            timing.InfiniteIterations ? double.PositiveInfinity : Math.Max(0, timing.Iterations),
            direction, fill, fn, false, TimeSpan.Zero, 0, easingText);
    }

    /// <summary>Samples one CSS animation now for commitStyles
    /// (the rule the record synced against is retained).</summary>
    public Dictionary<string, string>? SampleCssNow(string id, TimeSpan now)
    {
        var record = animations.Values.FirstOrDefault(a => a.Id == id);
        if (record is null || record.KeyframesRule is null || record.NodeId is null) return null;
        var spec = record.TimingSnapshot();
        var sample = AnimationClock.Sample(spec, record.Current(now));
        if (sample.Phase is AnimationPhase.None) return null;
        if (sample.Phase == AnimationPhase.After && record.FillSnapshot() == AnimationFillMode.None) return null;
        string? Underlying(string property) => PrevBaseValue(record.NodeId, property);
        return SampleKeyframes(record.KeyframesRule, sample.Progress, spec.Timing,
            record.OverrideComposite, Underlying);
    }

    /// <summary>Resolves script keyframes without a record (a
    /// never-played effect's getKeyframes).</summary>
    public IReadOnlyList<ScriptKeyframeSnapshot> ResolveKeyframes(List<ScriptKeyframeData> keyframes) =>
        ScriptKeyframeSampling.Resolve(keyframes.Select(k =>
            new UnresolvedScriptKeyframe(k.Offset, k.Declarations, k.Easing, k.Composite)).ToList())
        .Select(k => new ScriptKeyframeSnapshot(
            k.SpecifiedOffset, k.Offset,
            new Dictionary<string, string>(k.Declarations, StringComparer.Ordinal),
            k.EasingText, k.Composite)).ToList();

    /// <summary>Resolves an "auto" group/sequence duration from
    /// a bridge child tree (max child end for groups, their sum
    /// for sequences).</summary>
    public double GroupAutoDurationMs(ScriptEffectData effect)
    {
        var nodes = effect.Children.Select(ScriptEffectNode.FromData).ToList();
        return ScriptEffectNode.CompositeDurationMs(effect.Kind == "sequence", nodes);
    }

    public bool ReverseScriptAnimation(string id, TimeSpan now) =>
        WithScript(id, record => record.Reverse(now));

    /// <summary>Samples one script record now for commitStyles
    /// (the view merges the values into the inline style). Additive
    /// modes composite onto the last base style (the single-effect
    /// case matches the live stack; a lower CSS/script effect under
    /// this record is a named approximation -- commitStyles does
    /// not re-run the stack).</summary>
    public Dictionary<string, string>? SampleScriptNow(string id, TimeSpan now)
    {
        if (!scripts.TryGetValue(id, out var record) || !record.HasEffect) return null;
        double tl = (now - record.TimelineOrigin).TotalMilliseconds;
        var sample = AnimationClock.Sample(record.TimingSnapshot(), TimeSpan.FromMilliseconds(record.LocalMs(tl)));
        if (sample.Phase is AnimationPhase.None) return null;
        if (sample.Phase == AnimationPhase.After && record.FillBehavior() == AnimationFillMode.None) return null;
        string? Underlying(string property) =>
            PrevBaseValue(record.NodeId, property) ?? InitialUnderlying(property);
        return ScriptKeyframeSampling.Sample(record.Keyframes, sample.Progress,
            record.Composite, Underlying);
    }

    /// <summary>Samples a group/sequence record now for
    /// commitStyles, per leaf target (the view merges each
    /// node's values into its own inline style). Underlying
    /// values read the last base style, as the leaf commit path
    /// does. Null for keyframe records.</summary>
    public Dictionary<string, Dictionary<string, string>>? SampleScriptTreeNow(string id, TimeSpan now)
    {
        if (!scripts.TryGetValue(id, out var record) || !record.HasEffect) return null;
        if (record.GroupChildren.Count == 0) return null;
        double tl = (now - record.TimelineOrigin).TotalMilliseconds;
        double localMs = record.LocalMs(tl);
        var sample = AnimationClock.Sample(record.TimingSnapshot(), TimeSpan.FromMilliseconds(localMs));
        if (sample.Phase is AnimationPhase.None) return null;
        if (sample.Phase == AnimationPhase.After && record.FillBehavior() == AnimationFillMode.None) return null;
        var next = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        string? BaseUnderlying(string target, string property) =>
            PrevBaseValue(target, property) ?? InitialUnderlying(property);
        SampleEffectTree(record.GroupChildren, record.GroupIsSequence, localMs, record.NodeId, next, BaseUnderlying);
        return next;
    }

    /// <summary>Restarts a script-cancelled CSS animation from its
    /// current style (a cancelled play() in the getAnimations
    /// contract): the record is rebuilt now rather than waiting for
    /// the next style pass.</summary>
    public bool Restart(string id, TimeSpan now)
    {
        if (!cancelled.TryGetValue(id, out var c)) return false;
        if (!previousBase.TryGetValue(c.NodeId, out var baseStyle)) return false;
        var specs = AnimationSpecParser.Parse(baseStyle);
        if (c.Index >= specs.Count || !string.Equals(specs[c.Index].Name, c.Name, StringComparison.Ordinal)) return false;
        if (!keyframes.TryGetValue(c.Name, out var rule)) return false;
        var record = new ActiveCssAnimation(c.NodeId, c.Index, c.Name, now) { Generation = ++sequence, PendingTask = true };
        record.Resync(specs[c.Index], rule, now);
        animations[(c.NodeId, c.Index)] = record;
        cancelled.Remove(id);
        Touch();
        return true;
    }

    public bool SetCurrentTime(string id, double milliseconds, TimeSpan now)
    {
        var moved = Find(id, now) is { } record && record.Seek(TimeSpan.FromMilliseconds(milliseconds), now);
        if (moved) Touch();
        return moved;
    }

    private IAnimatable? Find(string id, TimeSpan now)
    {
        foreach (var record in animations.Values)
            if (record.Id == id) return record;
        foreach (var record in transitions.Values)
            if (record.Id == id) return record;
        if (scripts.TryGetValue(id, out var script)) return script;
        return null;
    }

    // ---- keyframe sampling -------------------------------------------

    private static Dictionary<string, string> SampleKeyframes(
        CssKeyframesRule rule, double progress, TimingFunction fallbackEasing,
        string effectComposite, Func<string, string?> underlying)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (rule.Stops.Count == 0) return result;
        var properties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var stop in rule.Stops)
            foreach (var (property, value) in stop.Declarations)
            {
                var expanded = ValueInterpolator.ExpandShorthand(property, value);
                properties.Add(expanded?.Key ?? property);
            }
        foreach (var property in properties)
        {
            if (!ValueInterpolator.IsAnimatable(property)) continue;
            // Nearest stops defining the property on each side (a stop
            // that omits the property holds its neighbor's value, a
            // standard simplification of the underlying-value rule).
            // The lower stop's own easing paces the segment (CSS: the
            // timing function in a keyframe applies from that
            // keyframe on); stops without one use the animation level.
            (string? Ease, double Offset, string Raw, string Composite)? lower = null, upper = null;
            foreach (var stop in rule.Stops)
            {
                string? raw = stop.Declarations.TryGetValue(property, out var direct) ? direct : null;
                if (raw is null)
                {
                    // Try the shorthand source (background -> background-color).
                    if (string.Equals(property, "background-color", StringComparison.OrdinalIgnoreCase)
                        && stop.Declarations.TryGetValue("background", out var bg)
                        && ValueInterpolator.ExpandShorthand("background", bg) is { } expanded)
                        raw = expanded.Value;
                }
                if (raw is null) continue;
                var composite = stop.Composite == "auto" ? effectComposite : stop.Composite;
                if (stop.Offset <= progress) lower = (stop.Easing, stop.Offset, raw, composite);
                if (stop.Offset >= progress && upper is null) upper = (stop.Easing, stop.Offset, raw, composite);
            }
            var under = underlying(property);
            // A missing 0% keyframe synthesizes from the underlying
            // value (and a missing 100% blends back to it): a to-only
            // rule ramps from the base instead of snapping to its
            // end value, and a from-only rule settles back. The
            // leading segment has no lower keyframe, so it uses the
            // animation-level easing; the trailing segment keeps the
            // lower stop's easing like every other segment.
            var loBase = under ?? InitialUnderlying(property);
            // A "none" transform endpoint ramps as the identity in
            // the other side's shape (unitless zeros adopt units
            // when interpolating); anything else interpolates
            // directly.
            string? RampSide(string? endpoint, string shape) =>
                endpoint is not null
                && string.Equals(property, "transform", StringComparison.OrdinalIgnoreCase)
                && endpoint.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? ValueInterpolator.TransformIdentityFor(shape) : endpoint;
            string? value = (lower, upper) switch
            {
                (null, null) => null,
                ({ } lo, null) when lo.Offset >= 1 => CompositeCss(lo.Composite, under, property, lo.Raw),
                ({ } lo, null) when RampSide(loBase, lo.Raw) is { } loEnd => ValueInterpolator.Interpolate(property,
                    CompositeCss(lo.Composite, under, property, lo.Raw),
                    CompositeCss(lo.Composite, under, property, loEnd),
                    EaseSegment((progress - lo.Offset) / (1 - lo.Offset), lo.Ease, fallbackEasing)),
                ({ } lo, null) => CompositeCss(lo.Composite, under, property, lo.Raw),
                (null, { } hi) when RampSide(loBase, hi.Raw) is { } loStart => ValueInterpolator.Interpolate(property,
                    loStart,
                    CompositeCss(hi.Composite, under, property, hi.Raw),
                    EaseSegment(progress / hi.Offset, null, fallbackEasing)),
                (null, { } hi) => CompositeCss(hi.Composite, under, property, hi.Raw),
                ({ } lo, { } hi) when lo.Offset == hi.Offset => CompositeCss(hi.Composite, under, property, hi.Raw),
                ({ } lo, { } hi) => ValueInterpolator.Interpolate(property,
                    CompositeCss(lo.Composite, under, property, lo.Raw),
                    CompositeCss(hi.Composite, under, property, hi.Raw),
                    EaseSegment((progress - lo.Offset) / (hi.Offset - lo.Offset), lo.Ease, fallbackEasing)),
            };
            if (value is not null) result[property] = value;
        }
        return result;
    }

    private static double EaseSegment(double fraction, string? stopEasing, TimingFunction fallback)
    {
        if (stopEasing is not null
            && TimingFunction.TryParseEasing(stopEasing, out var fn, out _))
            return fn.Evaluate(fraction);
        return fallback.Evaluate(fraction);
    }

    private static string CompositeCss(string composite, string? under, string property, string raw) =>
        (composite == "add" || composite == "accumulate") && under is not null
        && ValueInterpolator.AddValues(property, under, raw) is { } sum ? sum : raw;

    // ---- transitions ---------------------------------------------------

    private void TriggerTransitions(IReadOnlyDictionary<string, ComputedStyle> baseStyles, TimeSpan now)
    {
        var wanted = new HashSet<(string, string)>();
        foreach (var (nodeId, style) in baseStyles)
        {
            var values = style.Values;
            if (!values.ContainsKey("transition") && !values.ContainsKey("transition-property")) continue;
            var specs = TransitionSpecParser.Parse(values);
            if (specs.Count == 0) continue;
            if (!previousBase.TryGetValue(nodeId, out var before)) continue;
            // The changed animatable properties (before -> after), which
            // `transition-property: all` covers.
            var changed = new List<(string Property, string From, string To)>();
            foreach (var (property, after) in values)
            {
                if (!ValueInterpolator.IsAnimatable(property)) continue;
                if (string.Equals(property, "transition", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(property, "animation", StringComparison.OrdinalIgnoreCase)
                    || property.StartsWith("transition-", StringComparison.OrdinalIgnoreCase)
                    || property.StartsWith("animation-", StringComparison.OrdinalIgnoreCase)) continue;
                if (before.TryGetValue(property, out var old) && !string.Equals(old?.Trim(), after?.Trim(), StringComparison.Ordinal))
                    changed.Add((property, old!, after!));
            }
            if (changed.Count == 0) continue;
            // Last matching item wins per property.
            var choice = new Dictionary<string, (TransitionSpec Spec, string From, string To)>(StringComparer.OrdinalIgnoreCase);
            foreach (var spec in specs)
                foreach (var (property, from, to) in changed)
                    if (spec.Matches(property, animatable: true))
                        choice[property] = (spec, from, to);
            foreach (var (property, (spec, from, to)) in choice)
            {
                if (spec.Duration <= TimeSpan.Zero && spec.Delay <= TimeSpan.Zero) continue;
                var key = (nodeId, property.ToLowerInvariant());
                wanted.Add(key);
                // Chrome 158: a transition neither starts nor
                // retargets while a CSS or script animation is
                // applying to the property (verified for both).
                // Once started, a transition is never removed by a
                // later overlap -- it keeps running and listed.
                if (AnimationAppliesTo(nodeId, property, now)) continue;
                if (transitions.TryGetValue(key, out var running) && !running.Finished(now))
                {
                    // Retargeting: start from the current value. An
                    // exact reversal (the new target is the running
                    // transition's start) shortens the duration to the
                    // remaining fraction, per CSS; any other retarget
                    // keeps the full specified duration.
                    var current = SampleTransitionValue(running, now);
                    var duration = ScaleReversal(spec.Duration, running.From, running.To, current, to);
                    transitions[key] = running.Retarget(current, to, now, duration, spec.Timing, spec.Delay, ++transitionSeq, ++sequence);
                    Touch();
                }
                else
                {
                    transitions[key] = new ActiveTransition(nodeId, property.ToLowerInvariant(),
                        $"tr:{nodeId}:{property.ToLowerInvariant()}:{++transitionSeq}",
                        from, to, now, spec.Duration, spec.Delay, spec.Timing, transitionSeq, ++sequence);
                    Touch();
                }
            }
        }
        // A transition whose property left the transition list is
        // cancelled (the base value shows through again).
        foreach (var key in transitions.Keys.ToArray())
            if (!wanted.Contains(key) && transitions[key].Orphaned(baseStyles, now))
            {
                transitions.Remove(key);
                Touch();
            }
    }

    /// <summary>Whether a CSS or script animation is currently
    /// applying to a node's property (same Phase gating the
    /// samplers use). Drives transition-start suppression.</summary>
    private bool AnimationAppliesTo(string nodeId, string property, TimeSpan now)
    {
        foreach (var record in animations.Values)
        {
            if (!string.Equals(record.NodeId, nodeId, StringComparison.Ordinal)) continue;
            var phase = AnimationClock.Sample(record.TimingSnapshot(), record.Current(now)).Phase;
            if (phase == AnimationPhase.None) continue;
            if (phase == AnimationPhase.After && record.FillSnapshot() == AnimationFillMode.None) continue;
            if (CssCovers(record, property)) return true;
        }
        foreach (var record in scripts.Values)
        {
            if (!record.HasEffect) continue;
            if (!string.Equals(record.NodeId, nodeId, StringComparison.Ordinal)) continue;
            var tlNow = (now - record.TimelineOrigin).TotalMilliseconds;
            var phase = AnimationClock.Sample(
                record.TimingSnapshot(), TimeSpan.FromMilliseconds(record.LocalMs(tlNow))).Phase;
            if (phase == AnimationPhase.None) continue;
            if (phase == AnimationPhase.After && record.FillBehavior() == AnimationFillMode.None) continue;
            if (ScriptCovers(record, property)) return true;
        }
        return false;
    }

    private static bool CssCovers(ActiveCssAnimation record, string property)
    {
        var rule = record.KeyframesRule;
        if (rule is null) return false;
        foreach (var stop in rule.Stops)
            foreach (var (prop, value) in stop.Declarations)
            {
                var expanded = ValueInterpolator.ExpandShorthand(prop, value);
                var name = expanded?.Key ?? prop;
                if (ValueInterpolator.IsAnimatable(name)
                    && string.Equals(name, property, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        return false;
    }

    private static bool ScriptCovers(ActiveScriptAnimation record, string property)
    {
        foreach (var stop in record.Keyframes)
            foreach (var (prop, value) in stop.Declarations)
            {
                var expanded = ValueInterpolator.ExpandShorthand(prop, value);
                var name = expanded?.Key ?? prop;
                if (ValueInterpolator.IsAnimatable(name)
                    && string.Equals(name, property, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        return false;
    }

    private void SampleTransitions(Dictionary<string, Dictionary<string, string>> next, TimeSpan now)
    {
        foreach (var key in transitions.Keys.ToArray())
        {
            var record = transitions[key];
            if (record.Finished(now))
            {
                // Natural finish owes one transitionend carrying the
                // completed duration as its elapsed time.
                finished.Add(new FinishedAnimationEvent(record.NodeId, "transitionend", record.Property, Math.Max(0, record.Duration.TotalSeconds)));
                transitions.Remove(key);
                Touch();
                continue;
            }
            if (!next.TryGetValue(record.NodeId, out var props)) next[record.NodeId] = props = new(StringComparer.OrdinalIgnoreCase);
            // CSS animations sampled above win for the same property:
            // only fill when no animation claimed it.
            props.TryAdd(record.Property, SampleTransitionValue(record, now));
        }
    }

    private void SampleScripts(
        Dictionary<string, Dictionary<string, string>> next,
        IReadOnlyDictionary<string, ComputedStyle> baseStyles, TimeSpan now)
    {
        foreach (var record in scripts.Values.OrderBy(r => r.Generation))
        {
            var tlNow = (now - record.TimelineOrigin).TotalMilliseconds;
            if (!record.HasEffect) continue;
            var spec = record.TimingSnapshot();
            var local = TimeSpan.FromMilliseconds(record.LocalMs(tlNow));
            var sample = AnimationClock.Sample(spec, local);
            if (sample.Phase == AnimationPhase.None) continue;
            if (sample.Phase == AnimationPhase.After && record.FillBehavior() == AnimationFillMode.None) continue;
            if (record.GroupChildren.Count > 0)
            {
                // A group/sequence samples each child at its own
                // local time (sequence children offset by the
                // summed ends of earlier siblings); document order
                // wins ties, later leaves overwriting earlier ones.
                string? RunningUnderlying(string target, string property) =>
                    next.TryGetValue(target, out var rp) && rp.TryGetValue(property, out var running) ? running
                    : BaseValue(baseStyles, target, property)
                    ?? InitialUnderlying(property);
                SampleEffectTree(record.GroupChildren, record.GroupIsSequence,
                    record.LocalMs(tlNow), record.NodeId, next, RunningUnderlying);
                continue;
            }
            if (!next.TryGetValue(record.NodeId, out var props)) next[record.NodeId] = props = new(StringComparer.OrdinalIgnoreCase);
            // The replace stack: a script effect wins its properties
            // over CSS animations and transitions (composite order:
            // transitions, CSS, scripts by generation). Additive
            // modes composite onto the running value: whatever the
            // CSS records, transitions and lower scripts already
            // wrote, else the base style, else the CSS initial.
            string? Underlying(string property) =>
                props.TryGetValue(property, out var running) ? running
                : BaseValue(baseStyles, record.NodeId, property)
                ?? InitialUnderlying(property);
            foreach (var (property, value) in ScriptKeyframeSampling.Sample(
                record.Keyframes, sample.Progress, record.Composite, Underlying))
                props[property] = value;
        }
    }

    /// <summary>Samples one level of a group/sequence tree.
    /// Sequence children start at the summed ends of earlier
    /// siblings; group children all start at the group's local
    /// time. Each composite node gates its own subtree on its
    /// phase (None skips; the raw, possibly out-of-range local
    /// flows to the children so their own fills decide -- spec
    /// text); leaves sample and write their target's props.</summary>
    private void SampleEffectTree(List<ScriptEffectNode> children, bool isSequence, double localMs,
        string fallbackNode, Dictionary<string, Dictionary<string, string>> next,
        Func<string, string, string?> underlying)
    {
        double start = 0;
        foreach (var child in children)
        {
            double childLocal = isSequence ? localMs - start : localMs;
            if (isSequence) start += child.EndMs();
            if (child.IsComposite)
            {
                var gate = AnimationClock.Sample(child.Spec(), TimeSpan.FromMilliseconds(childLocal));
                if (gate.Phase is AnimationPhase.None) continue;
                if (gate.Phase == AnimationPhase.After && ParseFill(child.Timing.Fill) == AnimationFillMode.None) continue;
                SampleEffectTree(child.Children, child.IsSequence, childLocal,
                    child.TargetNodeId ?? fallbackNode, next, underlying);
                continue;
            }
            var sample = AnimationClock.Sample(child.Spec(), TimeSpan.FromMilliseconds(childLocal));
            if (sample.Phase is AnimationPhase.None) continue;
            if (sample.Phase == AnimationPhase.After && ParseFill(child.Timing.Fill) == AnimationFillMode.None) continue;
            var target = child.TargetNodeId ?? fallbackNode;
            if (!next.TryGetValue(target, out var props)) next[target] = props = new(StringComparer.OrdinalIgnoreCase);
            string? Underlying(string property) => underlying(target, property);
            foreach (var (property, value) in ScriptKeyframeSampling.Sample(
                child.Keyframes, sample.Progress, child.Timing.Composite, Underlying))
                props[property] = value;
        }
    }

    private static string? BaseValue(
        IReadOnlyDictionary<string, ComputedStyle> baseStyles, string nodeId, string property)
    {
        if (!baseStyles.TryGetValue(nodeId, out var style)) return null;
        foreach (var (key, value) in style.Values)
            if (string.Equals(key, property, StringComparison.OrdinalIgnoreCase))
                return value;
        return null;
    }

    private string? PrevBaseValue(string? nodeId, string property)
    {
        if (nodeId is null || !previousBase.TryGetValue(nodeId, out var style)) return null;
        foreach (var (key, value) in style)
            if (string.Equals(key, property, StringComparison.OrdinalIgnoreCase))
                return value;
        return null;
    }

    /// <summary>CSS initials used as the additive underlying when
    /// no base or lower-stack value exists (Chrome 158: opacity
    /// adds onto 1; properties without a usable initial fall back
    /// to replace).</summary>
    private static string? InitialUnderlying(string property) =>
        string.Equals(property, "opacity", StringComparison.OrdinalIgnoreCase) ? "1"
        : string.Equals(property, "transform", StringComparison.OrdinalIgnoreCase) ? "none" : null;

    private static string SampleTransitionValue(ActiveTransition record, TimeSpan now)
    {
        var elapsed = (now - record.Start - record.Delay).TotalSeconds;
        if (elapsed <= 0) return record.From;
        var duration = record.Duration.TotalSeconds;
        if (duration <= 0 || elapsed >= duration) return record.To;
        return ValueInterpolator.Interpolate(record.Property, record.From, record.To,
            record.Timing.Evaluate(elapsed / duration)) ?? record.To;
    }

    /// <summary>The CSS reversing shortening: when a running
    /// oldFrom-to-oldTo transition is retargeted back at its own
    /// start (newTo matches oldFrom), the new transition keeps the
    /// specified timing but runs only the remaining fraction —
    /// specified * |newTo - current| / |newTo - oldTo|. Any other
    /// retarget restarts at the full specified duration.</summary>
    private static TimeSpan ScaleReversal(TimeSpan specified, string oldFrom, string oldTo, string current, string newTo)
    {
        if (specified <= TimeSpan.Zero) return specified;
        if (!string.Equals(oldFrom.Trim(), newTo.Trim(), StringComparison.OrdinalIgnoreCase)) return specified;
        if (TryScalar(current, out var a) && TryScalar(oldTo, out var b) && TryScalar(newTo, out var c)
            && Math.Abs(c - b) > 1e-9)
            return TimeSpan.FromTicks((long)(specified.Ticks * Math.Clamp(Math.Abs(c - a) / Math.Abs(c - b), 0, 1)));
        return specified;
    }

    private static bool TryScalar(string value, out double scalar)
    {
        scalar = 0;
        var text = value.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out scalar)) return true;
        if (CssCalc.TryParse(text, out var calc)
            && calc.ResolveLength(new CssLengthContext(16, 16, null, 1024, 768)) is { } px)
        { scalar = px; return true; }
        if (CssColor.TryParse(text, out var color))
        { scalar = color.R + color.G + color.B + color.A; return true; }
        return false;
    }

    private interface IAnimatable
    {
        bool Pause(TimeSpan now);
        bool Play(TimeSpan now);
        bool Seek(TimeSpan position, TimeSpan now);
    }

    /// <summary>One script animation (Element.animate, a played
    /// Animation object): keyframes resolved once, timing in
    /// timeline-local terms, sampled by the shared AnimationClock.
    /// Local time is position-plus-rate integration from an anchor
    /// (timeline time of the last rate/position change), so rate 0
    /// holds and negative rates run backwards. Page-clock callers
    /// pass page time; the record subtracts its timeline origin
    /// itself. New Animation() objects that were never played have
    /// no record; effect null reads finished with current time 0
    /// and a null timeline holds its position (Chrome 158).</summary>
    /// <summary>One node of a group/sequence effect tree: a
    /// keyframe leaf (own target, keyframes, timing) or a nested
    /// group/sequence (own timing plus children). Durations
    /// follow the spec text: an "auto" group duration is the max
    /// child end, an "auto" sequence duration their sum (each end
    /// is delay plus active plus end delay).</summary>
    internal sealed class ScriptEffectNode
    {
        public string Kind = "keyframe";
        public string? TargetNodeId;
        public List<ResolvedScriptKeyframe> Keyframes = [];
        public ScriptTimingData Timing = new(false, 0, 0, 0, "auto", 0, 1, false, "normal", "linear", "replace", "replace");
        public TimingFunction EasingFn = TimingFunction.Identity;
        public List<ScriptEffectNode> Children = [];
        public bool IsComposite => Kind is "group" or "sequence";
        public bool IsSequence => Kind == "sequence";

        public static ScriptEffectNode FromData(ScriptEffectData data)
        {
            var node = new ScriptEffectNode { Kind = data.Kind, TargetNodeId = data.NodeId, Timing = data.Timing };
            node.EasingFn = TimingFunction.TryParseEasing(data.Timing.Easing, out var fn, out _) ? fn : TimingFunction.Identity;
            node.Keyframes = ScriptKeyframeSampling.Resolve(data.Keyframes.Select(k =>
                new UnresolvedScriptKeyframe(k.Offset, k.Declarations, k.Easing, k.Composite)).ToList());
            foreach (var child in data.Children) node.Children.Add(FromData(child));
            return node;
        }

        private double Iters() =>
            Timing.InfiniteIterations ? double.PositiveInfinity : Math.Max(0, Timing.Iterations);

        /// <summary>The resolved duration: explicit, or "auto"
        /// from the children (max for groups, sum for sequences;
        /// zero for leaves and empty trees).</summary>
        public double ResolvedDurationMs()
        {
            if (!Timing.DurationIsAuto) return Math.Max(0, Timing.DurationMs);
            if (!IsComposite) return 0;
            return CompositeDurationMs(IsSequence, Children);
        }

        public static double CompositeDurationMs(bool isSequence, List<ScriptEffectNode> children)
        {
            if (children.Count == 0) return 0;
            return isSequence ? children.Sum(c => c.EndMs()) : children.Max(c => c.EndMs());
        }

        public double ActiveMs()
        {
            double duration = IsComposite && Timing.DurationIsAuto
                ? CompositeDurationMs(IsSequence, Children)
                : Timing.DurationIsAuto ? 0 : Math.Max(0, Timing.DurationMs);
            double active = duration * Iters();
            return double.IsNaN(active) ? 0 : active;
        }

        public double EndMs()
        {
            double active = ActiveMs();
            double endDelay = double.IsPositiveInfinity(active) ? 0 : Math.Max(0, Timing.EndDelayMs);
            return Math.Max(0, Timing.DelayMs) + active + endDelay;
        }

        /// <summary>The child's own sampling spec (the group
        /// timing function paces the group, not the children:
        /// children share the group's raw local time -- spec
        /// text -- so the child's easing paces each child).</summary>
        public AnimationSpec Spec()
        {
            double durMs = ResolvedDurationMs();
            if (double.IsNaN(durMs)) durMs = 0;
            return new("",
                double.IsPositiveInfinity(durMs) ? TimeSpan.MaxValue : TimeSpan.FromMilliseconds(durMs),
                TimeSpan.FromMilliseconds(Math.Max(0, Timing.DelayMs)),
                Iters(),
                ParseDirection(Timing.Direction),
                ParseFill(Timing.Fill),
                EasingFn,
                false,
                TimeSpan.FromMilliseconds(double.IsPositiveInfinity(ActiveMs()) ? 0 : Math.Max(0, Timing.EndDelayMs)),
                Timing.IterationStart,
                Timing.Easing);
        }
    }

    private sealed class ActiveScriptAnimation(
        string id, string nodeId, long generation, TimeSpan timelineOrigin) : IAnimatable
    {
        public string Id { get; } = id;
        public long Generation { get; } = generation;
        public string NodeId { get; set; } = nodeId;
        public TimeSpan TimelineOrigin { get; set; } = timelineOrigin;
        public bool NullTimeline { get; set; }
        public bool HasEffect { get; set; } = true;
        public string ScriptId { get; set; } = "";
        public bool Persisted { get; set; }
        public List<ResolvedScriptKeyframe> Keyframes { get; set; } = [];
        /// <summary>The group/sequence child tree (empty for
        /// keyframe effects); the record's own timing is the
        /// group timing (explicit or "auto" from the children).</summary>
        public List<ScriptEffectNode> GroupChildren { get; set; } = [];
        public bool GroupIsSequence { get; set; }
        public TimeSpan Duration { get; set; }
        public bool DurationIsAuto { get; set; }
        public TimeSpan Delay { get; set; }
        public TimeSpan EndDelay { get; set; }
        public double Iterations { get; set; } = 1;
        public double IterationStart { get; set; }
        public AnimationDirection Direction { get; set; }
        public string FillText { get; set; } = "auto";
        public TimingFunction Timing { get; set; } = TimingFunction.Identity;
        public string TimingText { get; set; } = "linear";
        public string Composite { get; set; } = "replace";
        public string IterationComposite { get; set; } = "replace";
        public double Rate { get; set; } = 1;
        public double PositionMs { get; set; }
        public double AnchorTlMs { get; set; }
        /// <summary>A play or pause task is scheduled: the state
        /// change applied synchronously, the task resolving on the
        /// next frame update (Chrome 158).</summary>
        public bool PendingTask { get; set; }
        private bool frozen;
        private double hold;

        public double LocalMs(double tlNowMs)
        {
            if (!HasEffect) return 0;
            if (NullTimeline) return PositionMs;
            if (frozen) return hold;
            return PositionMs + (tlNowMs - AnchorTlMs) * Rate;
        }

        public double StartMs(double tlNowMs)
        {
            if (Rate == 0) return AnchorTlMs;
            return AnchorTlMs - PositionMs / Rate;
        }

        /// <summary>The effective duration in milliseconds:
        /// the specified one, or -- for a group/sequence with
        /// "auto" duration -- resolved from the children (max for
        /// groups, sum for sequences).</summary>
        public double EffectiveDurationMs()
        {
            if (GroupChildren.Count == 0 || !DurationIsAuto)
                return Duration.TotalMilliseconds;
            return ScriptEffectNode.CompositeDurationMs(GroupIsSequence, GroupChildren);
        }

        public double EndMs()
        {
            double active = EffectiveDurationMs() / 1000 * Iterations;
            if (double.IsNaN(active)) active = 0;
            double endDelay = EndDelay.TotalSeconds;
            if (endDelay < 0 || double.IsPositiveInfinity(active)) endDelay = 0;
            return (Delay.TotalSeconds + active + endDelay) * 1000;
        }

        public AnimationFillMode FillBehavior() => ParseFill(FillText);

        public AnimationSpec TimingSnapshot()
        {
            // An infinite "auto" group duration has no TimeSpan:
            // MaxValue keeps the sampler in the active phase with
            // ~zero progress, matching duration infinity.
            double ms = EffectiveDurationMs();
            if (double.IsNaN(ms)) ms = 0;
            return new("", double.IsPositiveInfinity(ms) ? TimeSpan.MaxValue : TimeSpan.FromMilliseconds(Math.Max(0, ms)),
                Delay, Iterations, Direction,
                FillBehavior(), Timing, false, EndDelay, IterationStart, TimingText);
        }

        public string PlayState(double tlNowMs)
        {
            if (!HasEffect) return "finished";
            if (frozen) return "paused";
            double local = LocalMs(tlNowMs);
            if (Rate < 0) return local <= 0 ? "finished" : "running";
            if (Rate == 0) return "running";
            double end = EndMs();
            if (!double.IsPositiveInfinity(end) && local >= end) return "finished";
            return "running";
        }

        public bool Pause(TimeSpan now)
        {
            hold = LocalMs((now - TimelineOrigin).TotalMilliseconds);
            frozen = true;
            PendingTask = true;
            return true;
        }

        public bool Play(TimeSpan now)
        {
            PendingTask = true;
            double tl = (now - TimelineOrigin).TotalMilliseconds;
            // Playing a finished animation restarts it (Chrome 158:
            // play() after finish() reads running from 0) ΓÇö whether
            // or not it was paused at the end.
            double local = frozen ? hold : LocalMs(tl);
            if (FinishedAt(local))
            {
                PositionMs = Rate < 0 ? EndMs() : 0;
                if (double.IsPositiveInfinity(PositionMs)) PositionMs = 0;
                AnchorTlMs = tl;
            }
            else if (frozen)
            {
                PositionMs = hold;
                AnchorTlMs = tl;
            }
            frozen = false;
            return true;
        }

        private bool FinishedAt(double local)
        {
            if (!HasEffect) return true;
            if (Rate < 0) return local <= 0;
            if (Rate == 0) return false;
            double end = EndMs();
            return !double.IsPositiveInfinity(end) && local >= end;
        }

        public bool Seek(TimeSpan position, TimeSpan now)
        {
            double ms = position.TotalMilliseconds;
            if (ms < 0) ms = 0;
            if (frozen) hold = ms;
            else { PositionMs = ms; AnchorTlMs = (now - TimelineOrigin).TotalMilliseconds; }
            return true;
        }

        public void SetRate(double rate, TimeSpan now)
        {
            double tl = (now - TimelineOrigin).TotalMilliseconds;
            PositionMs = LocalMs(tl);
            AnchorTlMs = tl;
            Rate = rate;
        }

        public void SetStartTime(double startMs, TimeSpan now)
        {
            double tl = (now - TimelineOrigin).TotalMilliseconds;
            PositionMs = (tl - startMs) * Rate;
            AnchorTlMs = tl;
            // A paused animation reads the hold time, so shifting the
            // start recomputes it (Chrome: hold = timeline - start;
            // startTime 200 at timeline 0 reads -200, at timeline 506
            // reads ~306).
            if (frozen) hold = PositionMs;
        }

        public bool Reverse(TimeSpan now)
        {
            double tl = (now - TimelineOrigin).TotalMilliseconds;
            double local = LocalMs(tl);
            double end = EndMs();
            double next = -Rate;
            if (next < 0 && local <= 0 && !double.IsPositiveInfinity(end)) local = end;
            else if (next > 0 && !double.IsPositiveInfinity(end) && local >= end) local = 0;
            Rate = next;
            PositionMs = local;
            AnchorTlMs = tl;
            return true;
        }
    }

    private sealed class ActiveCssAnimation(
        string nodeId, int index, string name, TimeSpan start) : IAnimatable
    {
        /// <summary>Stable across effect-target retargets (the
        /// record keeps its stylesheet slot -- the key stays).</summary>
        public string Id { get; } = $"css:{nodeId}:{index}";
        public long Generation { get; set; }
        /// <summary>Retargetable by effect-target assignment (the
        /// record keeps its stylesheet slot -- the key stays).
        /// Null detaches: the slot reconciles but nothing samples.</summary>
        public string? NodeId { get; set; } = nodeId;
        public int Index { get; } = index;
        public string Name { get; private set; } = name;
        public TimeSpan Start { get; private set; } = start;
        private TimeSpan duration;
        private TimeSpan delay;
        private double iterations = 1;
        private AnimationDirection direction;
        private AnimationFillMode fill;
        private TimingFunction timing = TimingFunction.Identity;
        private string easingText = "linear";
        private bool scriptPaused;
        private bool stylePaused;
        private bool frozen;
        private TimeSpan hold;
        private CssKeyframesRule? keyframes;
        /// <summary>A play or pause task is scheduled (same
        /// synchronous-apply, frame-resolve contract as the script
        /// records).</summary>
        public bool PendingTask { get; set; }
        /// <summary>Latched on the first pass that observes the
        /// natural end (Update or resample): the record stays in
        /// its stylesheet slot — keeping listing identity, the
        /// synthesised effect, and restart suppression — but
        /// samples nothing further. Cleared by an explicit seek
        /// back before the end.</summary>
        public bool FinishedNaturally { get; private set; }

        internal void MarkFinishedNaturally() => FinishedNaturally = true;

        /// <summary>Effect-assignment overrides (the CSS-side write
        /// path): when set, the stylesheet no longer resyncs that
        /// member -- the record is effect-driven. The name and the
        /// style-driven pause always stay with the stylesheet.</summary>
        public CssKeyframesRule? RuleOverride { get; set; }
        public AnimationSpec? TimingOverride { get; set; }
        /// <summary>The override's effect composite (AnimationSpec
        /// carries no composite text; "auto" normalises to
        /// "replace" on the way in).</summary>
        public string OverrideComposite { get; set; } = "replace";

        public CssKeyframesRule? KeyframesRule => RuleOverride ?? keyframes;

        /// <summary>Active time for the animationend elapsedTime:
        /// animation-clock time since effect start, never negative.</summary>
        public double ElapsedActive(TimeSpan now) =>
            Math.Max(0, (now - Start - delay).TotalSeconds);

        /// <summary>Copies the effective timing onto the sampling
        /// fields (called from Resync and from the effect write
        /// path, so overrides apply without waiting for the next
        /// stylesheet pass).</summary>
        public void ApplyEffectiveTiming(AnimationSpec effective)
        {
            duration = effective.Duration;
            delay = effective.Delay;
            iterations = effective.Iterations;
            direction = effective.Direction;
            fill = effective.Fill;
            timing = effective.Timing;
            easingText = effective.EasingText;
        }

        public void Resync(AnimationSpec spec, CssKeyframesRule rule, TimeSpan now)
        {
            Name = spec.Name;
            if (RuleOverride is null) keyframes = rule;
            ApplyEffectiveTiming(TimingOverride ?? spec);
            stylePaused = spec.Paused;
            bool wantFrozen = stylePaused || scriptPaused;
            if (wantFrozen && !frozen) hold = Current(now);
            if (!wantFrozen && frozen) Start = now - hold;
            frozen = wantFrozen;
        }

        public AnimationSpec TimingSnapshot() =>
            new(Name, duration, delay, iterations, direction, fill, timing, stylePaused || scriptPaused,
                TimeSpan.Zero, 0, easingText);

        public AnimationFillMode FillSnapshot() => fill;

        public TimeSpan Current(TimeSpan now) => frozen ? hold : now - Start;

        /// <summary>Whether the animation has run past its end on the
        /// animation clock: finite iterations with the local time
        /// at/past delay plus the active duration. A finished
        /// non-filling animation samples as phase None (no effect
        /// to apply), never After, so the retire pass tests this
        /// explicitly — phase testing alone never retires it, its
        /// completion never owes, and the record never leaves.</summary>
        public bool HasEndedNaturally(TimeSpan now)
        {
            double dur = duration.TotalSeconds;
            if (!(dur >= 0)) dur = 0;
            double it = iterations;
            if (!(it >= 0)) it = 0;
            double active = dur * it;
            if (double.IsNaN(active)) active = 0;
            if (double.IsPositiveInfinity(active)) return false;
            double dly = delay.TotalSeconds;
            if (!(dly >= 0)) dly = 0;
            return Current(now).TotalSeconds >= dly + active;
        }

        /// <summary>Live computed timing (the effect.getComputedTiming
        /// read): end/active from the effective timing, the local
        /// time with its directed eased progress and iteration when
        /// the record samples in the active phase (mirrors the
        /// script computed read; CSS has no endDelay or
        /// iterationStart).</summary>
        public ComputedTimingSnapshot ComputedTiming(TimeSpan now)
        {
            double local = Current(now).TotalMilliseconds;
            double dur = duration.TotalSeconds;
            double active = double.IsNaN(dur * iterations) ? 0 : dur * iterations;
            double end = (delay.TotalSeconds + active) * 1000;
            double? progress = null;
            double? iteration = null;
            var sample = AnimationClock.Sample(TimingSnapshot(), Current(now));
            if (sample.Phase == AnimationPhase.Active)
            {
                double shifted = dur > 0 ? (local / 1000 - delay.TotalSeconds) / dur : 0;
                iteration = Math.Floor(shifted);
                double directed = Math.Clamp(shifted - iteration.Value, 0, 1);
                bool reversed = direction switch
                {
                    AnimationDirection.Reverse => true,
                    AnimationDirection.Alternate => ((long)iteration.Value % 2) == 1,
                    AnimationDirection.AlternateReverse => ((long)iteration.Value % 2) == 0,
                    _ => false,
                };
                if (reversed) directed = 1 - directed;
                progress = timing.Evaluate(directed);
            }
            return new(end, double.IsPositiveInfinity(end) ? double.PositiveInfinity : end - delay.TotalMilliseconds,
                local, progress, iteration, new ScriptTimingSnapshot(
                    false, duration.TotalMilliseconds, delay.TotalMilliseconds, 0,
                    FillText(fill), 0, double.IsPositiveInfinity(iterations) ? 0 : iterations,
                    double.IsPositiveInfinity(iterations), DirectionText(direction),
                    easingText, "replace", "replace"));
        }

        public string ScriptPlayState(TimeSpan now)
        {
            if (frozen) return "paused";
            var spec = TimingSnapshot();
            if (spec.Duration > TimeSpan.Zero && spec.Iterations > 0)
            {
                double active = spec.Duration.TotalSeconds * (double.IsPositiveInfinity(spec.Iterations) ? double.PositiveInfinity : spec.Iterations);
                if (!double.IsPositiveInfinity(active) && Current(now).TotalSeconds >= spec.Delay.TotalSeconds + active)
                    return "finished";
            }
            else if (Current(now) >= spec.Delay)
            {
                return "finished";
            }
            return "running";
        }

        public bool Pause(TimeSpan now)
        {
            if (!frozen) hold = Current(now);
            scriptPaused = true;
            frozen = true;
            PendingTask = true;
            return true;
        }

        public bool Play(TimeSpan now)
        {
            PendingTask = true;
            scriptPaused = false;
            if (!stylePaused)
            {
                if (frozen) Start = now - hold;
                frozen = false;
            }
            return true;
        }

        public bool Seek(TimeSpan position, TimeSpan now)
        {
            if (position < TimeSpan.Zero) position = TimeSpan.Zero;
            hold = position;
            if (!frozen) Start = now - position;
            if (!HasEndedNaturally(now)) FinishedNaturally = false;
            return true;
        }
    }

    private sealed class ActiveTransition(
        string nodeId, string property, string id,
        string from, string to, TimeSpan start, TimeSpan duration, TimeSpan delay,
        TimingFunction timing, long sequence, long generation) : IAnimatable
    {
        public string Id { get; } = id;
        public long Generation { get; } = generation;
        public string NodeId { get; } = nodeId;
        public string Property { get; } = property;
        public string From { get; } = from;
        public string To { get; } = to;
        public TimeSpan Start { get; } = start;
        public TimeSpan Duration { get; } = duration;
        public TimeSpan Delay { get; } = delay;
        public TimingFunction Timing { get; } = timing;
        public long Sequence { get; } = sequence;

        public bool Finished(TimeSpan now) =>
            (now - Start - Delay).TotalSeconds >= Duration.TotalSeconds;

        public ActiveTransition Retarget(string from, string to, TimeSpan start, TimeSpan duration, TimingFunction timing, TimeSpan delay, long sequence, long generation) =>
            new(NodeId, Property, $"tr:{NodeId}:{Property}:{sequence}", from, to, start, duration, delay, timing, sequence, generation);

        /// <summary>A running transition whose property is no longer
        /// covered by the element's transition list is cancelled.</summary>
        public bool Orphaned(IReadOnlyDictionary<string, ComputedStyle> baseStyles, TimeSpan now)
        {
            if (Finished(now)) return true;
            if (!baseStyles.TryGetValue(NodeId, out var style)) return true;
            var specs = TransitionSpecParser.Parse(style.Values);
            return !specs.Any(s => s.Matches(Property, animatable: true));
        }

        public string PlayState(TimeSpan now) => Finished(now) ? "finished" : "running";

        public TimeSpan Current(TimeSpan now) =>
            now - Start < TimeSpan.Zero ? TimeSpan.Zero : now - Start;

        public bool Pause(TimeSpan now) => false; // transitions expose no pause in this slice
        public bool Play(TimeSpan now) => false;
        public bool Seek(TimeSpan position, TimeSpan now) => false;
    }
}

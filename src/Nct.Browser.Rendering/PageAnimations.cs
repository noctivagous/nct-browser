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

    public bool HasRunning => animations.Count > 0 || transitions.Count > 0;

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
                    record = new ActiveCssAnimation(nodeId, index, spec.Name, now);
                    animations[key] = record;
                }
                record.Resync(spec, rule, now);
                var local = record.Current(now);
                var sample = AnimationClock.Sample(record.TimingSnapshot(), local);
                if (sample.Phase == AnimationPhase.None) continue;
                if (sample.Phase == AnimationPhase.After && record.FillSnapshot() == AnimationFillMode.None)
                {
                    // Finished and non-filling: no effect and, per the
                    // getAnimations contract, no longer listed.
                    animations.Remove(key);
                    continue;
                }
                foreach (var (property, value) in SampleKeyframes(rule, sample.Progress))
                {
                    if (!next.TryGetValue(nodeId, out var props)) next[nodeId] = props = new(StringComparer.OrdinalIgnoreCase);
                    props[property] = value;
                }
            }
        }
        foreach (var key in animations.Keys.Where(k => !seen.Contains(k)).ToArray())
            animations.Remove(key);

        // Transitions: start/retarget on base-style changes, then sample.
        TriggerTransitions(baseStyles, now);
        SampleTransitions(next, now);

        // The previous snapshot for the next trigger pass.
        foreach (var (nodeId, style) in baseStyles)
            previousBase[nodeId] = new Dictionary<string, string>(style.Values, StringComparer.Ordinal);
        foreach (var nodeId in previousBase.Keys.Where(k => !baseStyles.ContainsKey(k)).ToArray())
            previousBase.Remove(nodeId);

        overlay = next;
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
            var local = record.Current(now);
            var sample = AnimationClock.Sample(record.TimingSnapshot(), local);
            if (sample.Phase == AnimationPhase.None) continue;
            if (sample.Phase == AnimationPhase.After && record.FillSnapshot() == AnimationFillMode.None)
            {
                animations.Remove((record.NodeId, record.Index));
                continue;
            }
            foreach (var (property, value) in SampleKeyframes(rule, sample.Progress))
            {
                if (!next.TryGetValue(record.NodeId, out var props)) next[record.NodeId] = props = new(StringComparer.OrdinalIgnoreCase);
                props[property] = value;
            }
        }
        SampleTransitions(next, now);
        overlay = next;
        return next;
    }

    public string? GetAnimatedValue(string nodeId, string property) =>
        overlay.TryGetValue(nodeId, out var props) && props.TryGetValue(property, out var value) ? value : null;

    /// <summary>The live script snapshot: transitions first, then CSS
    /// animations (the order the getAnimations WPT pins), each with
    /// its current play state and time.</summary>
    public List<AnimationSnapshot> GetAnimations(string? nodeId, TimeSpan now, bool subtree, Func<string, IEnumerable<string>>? descendants = null)
    {
        var result = new List<AnimationSnapshot>();
        bool Own(string id) => nodeId is null || (subtree
            ? id == nodeId || descendants?.Invoke(nodeId)?.Contains(id) == true
            : id == nodeId);
        foreach (var record in transitions.Values.Where(t => Own(t.NodeId)).OrderBy(t => t.Sequence))
            result.Add(new(record.Id, "CSSTransition", record.Property,
                record.PlayState(now), (now - record.Start - record.Delay).TotalMilliseconds < 0 ? 0 : record.Current(now).TotalMilliseconds,
                record.Start.TotalMilliseconds));
        foreach (var record in animations.Values.Where(a => Own(a.NodeId)).OrderBy(a => a.NodeId, StringComparer.Ordinal).ThenBy(a => a.Index))
        {
            var local = record.Current(now);
            var sample = AnimationClock.Sample(record.TimingSnapshot(), local);
            if (sample.Phase == AnimationPhase.None) continue;
            if (sample.Phase == AnimationPhase.After && record.FillSnapshot() == AnimationFillMode.None) continue;
            result.Add(new(record.Id, "CSSAnimation", record.Name,
                record.ScriptPlayState(now), local.TotalMilliseconds, record.Start.TotalMilliseconds));
        }
        return result;
    }

    public bool Pause(string id, TimeSpan now) =>
        Find(id, now) is { } record && record.Pause(now);

    public bool Play(string id, TimeSpan now)
    {
        if (Find(id, now) is { } record) return record.Play(now);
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
                return true;
            }
        foreach (var key in transitions.Keys.ToArray())
            if (transitions[key].Id == id) { transitions.Remove(key); return true; }
        return false;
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
        var record = new ActiveCssAnimation(c.NodeId, c.Index, c.Name, now);
        record.Resync(specs[c.Index], rule, now);
        animations[(c.NodeId, c.Index)] = record;
        cancelled.Remove(id);
        return true;
    }

    public bool SetCurrentTime(string id, double milliseconds, TimeSpan now) =>
        Find(id, now) is { } record && record.Seek(TimeSpan.FromMilliseconds(milliseconds), now);

    private IAnimatable? Find(string id, TimeSpan now)
    {
        foreach (var record in animations.Values)
            if (record.Id == id) return record;
        foreach (var record in transitions.Values)
            if (record.Id == id) return record;
        return null;
    }

    // ---- keyframe sampling -------------------------------------------

    private static Dictionary<string, string> SampleKeyframes(CssKeyframesRule rule, double progress)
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
            (double Offset, string Raw)? lower = null, upper = null;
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
                if (stop.Offset <= progress) lower = (stop.Offset, raw);
                if (stop.Offset >= progress && upper is null) upper = (stop.Offset, raw);
            }
            string? value = (lower, upper) switch
            {
                (null, null) => null,
                ({ } lo, null) => lo.Raw,
                (null, { } hi) => hi.Raw,
                ({ } lo, { } hi) when lo.Offset == hi.Offset => hi.Raw,
                ({ } lo, { } hi) => ValueInterpolator.Interpolate(property, lo.Raw, hi.Raw,
                    (progress - lo.Offset) / (hi.Offset - lo.Offset)),
            };
            if (value is not null) result[property] = value;
        }
        return result;
    }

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
                if (transitions.TryGetValue(key, out var running) && !running.Finished(now))
                {
                    // Retargeting: start from the current value. An
                    // exact reversal (the new target is the running
                    // transition's start) shortens the duration to the
                    // remaining fraction, per CSS; any other retarget
                    // keeps the full specified duration.
                    var current = SampleTransitionValue(running, now);
                    var duration = ScaleReversal(spec.Duration, running.From, running.To, current, to);
                    transitions[key] = running.Retarget(current, to, now, duration, spec.Timing, spec.Delay, ++transitionSeq);
                }
                else
                {
                    transitions[key] = new ActiveTransition(nodeId, property.ToLowerInvariant(),
                        $"tr:{nodeId}:{property.ToLowerInvariant()}:{++transitionSeq}",
                        from, to, now, spec.Duration, spec.Delay, spec.Timing, transitionSeq);
                }
            }
        }
        // A transition whose property left the transition list is
        // cancelled (the base value shows through again).
        foreach (var key in transitions.Keys.ToArray())
            if (!wanted.Contains(key) && transitions[key].Orphaned(baseStyles, now))
                transitions.Remove(key);
    }

    private void SampleTransitions(Dictionary<string, Dictionary<string, string>> next, TimeSpan now)
    {
        foreach (var key in transitions.Keys.ToArray())
        {
            var record = transitions[key];
            if (record.Finished(now)) { transitions.Remove(key); continue; }
            if (!next.TryGetValue(record.NodeId, out var props)) next[record.NodeId] = props = new(StringComparer.OrdinalIgnoreCase);
            // CSS animations sampled above win for the same property:
            // only fill when no animation claimed it.
            props.TryAdd(record.Property, SampleTransitionValue(record, now));
        }
    }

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

    private sealed class ActiveCssAnimation(
        string nodeId, int index, string name, TimeSpan start) : IAnimatable
    {
        public string Id => $"css:{NodeId}:{Index}";
        public string NodeId { get; } = nodeId;
        public int Index { get; } = index;
        public string Name { get; private set; } = name;
        public TimeSpan Start { get; private set; } = start;
        private TimeSpan duration;
        private TimeSpan delay;
        private double iterations = 1;
        private AnimationDirection direction;
        private AnimationFillMode fill;
        private TimingFunction timing = TimingFunction.Identity;
        private bool scriptPaused;
        private bool stylePaused;
        private bool frozen;
        private TimeSpan hold;

        public void Resync(AnimationSpec spec, CssKeyframesRule rule, TimeSpan now)
        {
            Name = spec.Name;
            duration = spec.Duration;
            delay = spec.Delay;
            iterations = spec.Iterations;
            direction = spec.Direction;
            fill = spec.Fill;
            timing = spec.Timing;
            stylePaused = spec.Paused;
            bool wantFrozen = stylePaused || scriptPaused;
            if (wantFrozen && !frozen) hold = Current(now);
            if (!wantFrozen && frozen) Start = now - hold;
            frozen = wantFrozen;
        }

        public AnimationSpec TimingSnapshot() =>
            new(Name, duration, delay, iterations, direction, fill, timing, stylePaused || scriptPaused);

        public AnimationFillMode FillSnapshot() => fill;

        public TimeSpan Current(TimeSpan now) => frozen ? hold : now - Start;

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
            return true;
        }

        public bool Play(TimeSpan now)
        {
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
            return true;
        }
    }

    private sealed class ActiveTransition(
        string nodeId, string property, string id,
        string from, string to, TimeSpan start, TimeSpan duration, TimeSpan delay,
        TimingFunction timing, long sequence) : IAnimatable
    {
        public string Id { get; } = id;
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

        public ActiveTransition Retarget(string from, string to, TimeSpan start, TimeSpan duration, TimingFunction timing, TimeSpan delay, long sequence) =>
            new(NodeId, Property, $"tr:{NodeId}:{Property}:{sequence}", from, to, start, duration, delay, timing, sequence);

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

namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// Animation answers for script, supplied by the host when it binds a
/// document: the animated computed value of a property (cascade plus
/// the animation/transition overlay) and the running animations for
/// getAnimations(), with pause/play/cancel/currentTime control.
///
/// Backs getComputedStyle(), element.getAnimations() and
/// document.getAnimations(). Without a bridge, getComputedStyle reads
/// the inline style only and getAnimations() is empty — the same shape
/// as the layout bridge's display:none answer. The host samples times
/// off its own injectable animation clock, so script-observed times
/// stay deterministic in checks.
/// </summary>
public interface IAnimationBridge
{
    /// <summary>The animated computed value of a kebab-case property
    /// for the element, or null when unknown (script reads "").</summary>
    string? GetComputedProperty(string nodeId, string property);

    /// <summary>The number of cascaded declarations in the
    /// element's snapshot style (backs computed length, which
    /// reads a number per CSSOM), or null when unknown (script
    /// reads 0, the numeric half of the "" absence contract).
    /// Animation-overlay-only keys are not counted.</summary>
    int? GetComputedPropertyCount(string nodeId);

    /// <summary>Running animations: the element's own when
    /// <paramref name="nodeId"/> names one (plus descendants when
    /// <paramref name="subtree"/> is set), all pages ones when null.
    /// Transitions come first, then CSS animations.</summary>
    IReadOnlyList<AnimationSnapshot> GetAnimations(string? nodeId, bool subtree);

    bool PauseAnimation(string animationId);
    bool PlayAnimation(string animationId);

    /// <summary>Whether the record has a pending play or pause
    /// task (scheduled by play()/pause(), resolved by the next
    /// frame update; false when the record is gone).</summary>
    bool GetAnimationPending(string animationId);
    bool CancelAnimation(string animationId);
    bool SetAnimationCurrentTime(string animationId, double milliseconds);

    /// <summary>Creates a script animation (Element.animate or a
    /// played Animation object) on the page clock and returns its
    /// record id. Keyframe offsets/timing arrive pre-validated;
    /// the host resolves offsets and samples on the shared
    /// machinery. The record is the same kind of object, on the
    /// same clock, that getAnimations() already lists.</summary>
    string CreateScriptAnimation(ScriptAnimationData data);

    /// <summary>Replaces a script record's effect timing
    /// (updateTiming / effect assignment). Returns false with an
    /// error when the record is gone.</summary>
    bool UpdateScriptTiming(string animationId, ScriptTimingData timing, out string? error);

    /// <summary>Replaces a script record's keyframes
    /// (setKeyframes / effect assignment).</summary>
    bool SetScriptKeyframes(string animationId, List<ScriptKeyframeData> keyframes, out string? error);

    /// <summary>Replaces a script record's whole effect: a leaf
    /// behaves like setKeyframes plus updateTiming, a group or
    /// sequence installs the child tree (each child carries its
    /// own target, keyframes and timing; "auto" durations resolve
    /// against the children -- max for groups, sum for
    /// sequences, per the spec text: Chrome 158 ships no
    /// GroupEffect/SequenceEffect to measure against).</summary>
    bool SetScriptEffect(string animationId, ScriptEffectData effect, out string? error);

    IReadOnlyList<ScriptKeyframeSnapshot> GetScriptKeyframes(string animationId);
    ScriptTimingSnapshot? GetScriptTiming(string animationId);
    ComputedTimingSnapshot? GetComputedScriptTiming(string animationId);

    /// <summary>Sets the playback rate, preserving the current
    /// time (NaN and infinities are rejected by the caller).</summary>
    bool SetScriptPlaybackRate(string animationId, double rate);

    bool SetScriptStartTime(string animationId, double startTimeMs);
    double? GetScriptStartTime(string animationId);

    /// <summary>Moves a script record to another target (effect
    /// target assignment) or marks its effect null.</summary>
    bool SetScriptTarget(string animationId, string? nodeId, bool hasEffect);

    /// <summary>Retargets a script record at another timeline
    /// (null detaches: the current time holds, per Chrome 158).</summary>
    bool SetScriptTimeline(string animationId, double originMs, bool nullTimeline);

    bool SetScriptPersisted(string animationId);
    bool SetScriptId(string animationId, string scriptId);

    /// <summary>Jumps a script record to its target end. Infinite
    /// active duration (or rate) cannot finish: false with an
    /// InvalidStateError message, per Chrome 158.</summary>
    bool FinishScriptAnimation(string animationId, out string? error);

    /// <summary>Jumps a CSS animation to its end (seek to
    /// delay plus active duration). Infinite animations cannot
    /// finish. A transition finishes by completing now (it drops
    /// from the listing like a naturally ended one).</summary>
    bool FinishCssAnimation(string animationId, out string? error);

    /// <summary>Writes a CSS animation's currently sampled
    /// values into its target's inline style (commitStyles).</summary>
    bool CommitCssAnimationStyles(string animationId);

    /// <summary>One CSS record's synthesised effect: the target
    /// node (null when detached), resolved keyframes (offsets
    /// always specified for CSS) and the effective timing (the
    /// serialised easing is "linear" -- Chrome 158 distributes
    /// the animation-level easing onto the keyframes).</summary>
    public sealed record CssEffectSnapshot(
        string? NodeId,
        List<ScriptKeyframeData> Keyframes,
        ScriptTimingData Timing);

    /// <summary>Reads a CSS record's synthesis data (null when the
    /// record is gone).</summary>
    CssEffectSnapshot? GetCssEffect(string animationId);

    /// <summary>A CSS record's live identity ignoring the listing's
    /// phase filter (a finished non-filling record leaves
    /// getAnimations but keeps its record -- and its effect; null
    /// when the record is gone through cancel or rename).</summary>
    (string Id, long Generation)? CssRecordIdentity(string animationId);

    /// <summary>Replaces a CSS record's effect (effect assignment
    /// and effect-property writes): resolved keyframes plus the
    /// mapped timing become that record's overrides.</summary>
    bool SetCssEffect(string animationId, List<ScriptKeyframeData> keyframes, ScriptTimingData timing, out string? error);

    /// <summary>Clears a CSS record's effect overrides (effect
    /// null returns the record to the stylesheet).</summary>
    bool ClearCssEffect(string animationId);

    /// <summary>Retargets a CSS record (effect-target assignment);
    /// null detaches it.</summary>
    bool SetCssEffectTarget(string animationId, string? nodeId);

    /// <summary>A CSS record's live computed timing (null when the
    /// record is gone).</summary>
    ComputedTimingSnapshot? GetComputedCssTiming(string animationId);

    /// <summary>Resolves script keyframes without a record (a
    /// never-played effect's getKeyframes).</summary>
    IReadOnlyList<ScriptKeyframeSnapshot> ResolveKeyframes(List<ScriptKeyframeData> keyframes);

    /// <summary>Resolves an "auto" group/sequence duration from
    /// the child tree (max child end for groups, their sum for
    /// sequences), in milliseconds -- the unplayed computed
    /// timing path, which has no record to ask.</summary>
    double GetGroupAutoDurationMs(ScriptEffectData effect);

    bool ReverseScriptAnimation(string animationId);

    /// <summary>Writes the script record's currently sampled
    /// values into the target's inline style (commitStyles).</summary>
    bool CommitScriptAnimationStyles(string animationId);

    /// <summary>The host animation clock's current time in
    /// milliseconds (the same clock CSS/WAAPI sampling reads).
    /// requestAnimationFrame timestamps come from here.</summary>
    double NowMilliseconds { get; }

    /// <summary>Registers a one-shot frame callback the host
    /// invokes at its next presentation pulse (the cadence that
    /// samples animations). The callback must only post work to
    /// the page's task queue, never run script itself.</summary>
    void RequestFrame(Action callback);
}

/// <summary>The script-visible snapshot of one running animation or
/// transition (see PageAnimationState in Rendering for the producer).
/// Times are milliseconds on the page's animation clock.</summary>
public sealed record AnimationSnapshot(
    string Id,
    string Kind,
    string Name,
    string PlayState,
    double CurrentTimeMs,
    double StartTimeMs,
    long Generation,
    string? ScriptId);

/// <summary>One script-authored keyframe crossing the bridge:
/// the offset may be null (the host resolves it), declarations
/// are kebab-case property to raw value, easing/composite are
/// validated serialised forms.</summary>
public sealed record ScriptKeyframeData(
    double? Offset,
    Dictionary<string, string> Declarations,
    string Easing,
    string Composite);

/// <summary>Script effect timing crossing the bridge, in Web
/// Animations member order. DurationIsAuto serialises as "auto"
/// (and computes as zero); Fill "auto" serialises as "auto"
/// (and behaves as none, per Chrome 158).</summary>
public sealed record ScriptTimingData(
    bool DurationIsAuto,
    double DurationMs,
    double DelayMs,
    double EndDelayMs,
    string Fill,
    double IterationStart,
    double Iterations,
    bool InfiniteIterations,
    string Direction,
    string Easing,
    string Composite,
    string IterationComposite);

/// <summary>Everything CreateScriptAnimation needs: the target,
/// keyframes, timing, rate, the timeline origin (page-clock
/// milliseconds subtracted to read that timeline), and the WAAPI
/// id attribute.</summary>
public sealed record ScriptAnimationData(
    string NodeId,
    List<ScriptKeyframeData> Keyframes,
    ScriptTimingData Timing,
    double PlaybackRate,
    double TimelineOriginMs,
    string ScriptId);

/// <summary>One script effect for group/sequence trees:
/// "keyframe" leaves carry a target, keyframes and timing;
/// "group" and "sequence" nodes carry children (targets live
/// on the leaves; a null leaf target reads the animation's).</summary>
public sealed record ScriptEffectData(
    string Kind,
    string? NodeId,
    List<ScriptKeyframeData> Keyframes,
    ScriptTimingData Timing,
    List<ScriptEffectData> Children);

/// <summary>One resolved script keyframe for getKeyframes():
/// the specified offset (null when the author gave none), the
/// computed offset, and the serialised easing/composite.</summary>
public sealed record ScriptKeyframeSnapshot(
    double? SpecifiedOffset,
    double ComputedOffset,
    Dictionary<string, string> Declarations,
    string Easing,
    string Composite);

/// <summary>Specified script timing for getTiming(): durations
/// in milliseconds, fill/direction/easing/composite serialised
/// exactly as the author-facing dictionary reads.</summary>
public sealed record ScriptTimingSnapshot(
    bool DurationIsAuto,
    double DurationMs,
    double DelayMs,
    double EndDelayMs,
    string Fill,
    double IterationStart,
    double Iterations,
    bool InfiniteIterations,
    string Direction,
    string Easing,
    string Composite,
    string IterationComposite);

/// <summary>Computed script timing for getComputedTiming():
/// end/active durations, the local time and the eased directed
/// progress with its iteration (null outside the active phase,
/// per Chrome 158), plus the specified timing echo.</summary>
public sealed record ComputedTimingSnapshot(
    double EndTimeMs,
    double ActiveDurationMs,
    double? LocalTimeMs,
    double? Progress,
    double? CurrentIteration,
    ScriptTimingSnapshot Timing);

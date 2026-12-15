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
    bool CancelAnimation(string animationId);
    bool SetAnimationCurrentTime(string animationId, double milliseconds);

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
    double StartTimeMs);

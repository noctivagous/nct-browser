namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// Image load state for script, supplied by the host when it binds a
/// document: whether the node's current image settled (load or
/// error) and is available, its natural size, and the collected
/// source string. Backs HTMLImageElement complete/naturalWidth/
/// naturalHeight/currentSrc/decode().
///
/// Without a bridge (or for a node the host never collected), every
/// read is absent: not settled, not available, size 0, no source —
/// the same shape as the getComputedStyle absence contract.
/// </summary>
public interface IImageBridge
{
    /// <summary>The node's current image state, or null when the
    /// host collected nothing for the node (script reads the
    /// absent shape).</summary>
    ImageState? GetImageState(string nodeId);
}

/// <summary>The script-visible snapshot of one img's load: whether
/// the current source settled (load OR error fired) and whether a
/// decoded image is available, with its natural size and the raw
/// collected source string (bindings resolve it against the
/// document URL for currentSrc, the GetSrc shape).</summary>
public sealed record ImageState(
    bool Available,
    bool Settled,
    int NaturalWidth,
    int NaturalHeight,
    string? Source);

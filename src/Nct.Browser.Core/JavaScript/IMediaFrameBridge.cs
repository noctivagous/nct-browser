namespace Nct.Browser.Core.JavaScript;

/// <summary>The host side of video frame presentation (Tranche 2,
/// slice C): the media element's playback session decodes RGBA
/// frames; the bindings hand the newest one to the host on paint
/// demand, which presents it in the element's replaced box through
/// the ordinary image-lookup paint path. Renderer-neutral (RGBA bytes
/// and sizes only); all Skia mapping lives in the single adapter.
/// Frames supersede the poster (same lookup); clearing drops the
/// frame so the poster (or nothing) shows again.</summary>
public interface IMediaFrameBridge
{
    /// <summary>Presents RGBA pixels for the element's box, replacing
    /// any previous frame. Ignored for empty or absurd sizes.</summary>
    void PublishVideoFrame(string nodeId, byte[] rgba, int width, int height);
    /// <summary>Drops the presented frame for the element.</summary>
    void ClearVideoFrame(string nodeId);
    /// <summary>Whether the element's box was painted since the last
    /// consumed demand (poster or frame), without consuming it. The
    /// playback tick pulls on a peek and consumes only when the pull
    /// succeeds, so a momentarily empty appsink (post-seek flush)
    /// never eats a paint's demand; a playing element nobody paints
    /// still costs no decode copies or encodes.</summary>
    bool PeekVideoFrameDemand(string nodeId);
    /// <summary>Consumes one paint's worth of frame demand for the
    /// element: true once per paint that observed the element's box
    /// (poster or frame), false otherwise. Consume only after a
    /// successful pull (see PeekVideoFrameDemand).</summary>
    bool TakeVideoFrameDemand(string nodeId);
}

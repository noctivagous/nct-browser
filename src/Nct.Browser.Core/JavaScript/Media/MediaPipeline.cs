namespace Nct.Browser.Core.JavaScript;

// ---- Media pipeline bridge (media-surface slice) ----------------------
//
// Renderer-neutral codec-pipeline bridge. The DOM/media-element surface
// talks only to these types; no native pipeline type appears at or
// above this interface. A future host adapter plugs in as a second
// IMediaPipelineBackend implementation (which adapter is an open
// decision, recorded in the media-surface checklist). The only
// implementation shipped in this slice is the null backend: zero
// capabilities, no tracks, a clock pinned at zero.
//
// Stream/track model (shaped by the sourcing direction:
// demux -> decode -> sink, without implementing any of it):
// a pipeline opens on a media resource and exposes the demuxed track
// descriptors plus a clock; decode sinks are where a real backend
// would deliver frames (the null backend has none).

/// <summary>Kind of a demuxed media track.</summary>
public enum MediaTrackKind { Audio, Video, Text }

/// <summary>A demuxed track descriptor: what the demux stage found,
/// before any decoding. The null backend never produces these.</summary>
public sealed record MediaTrackDescriptor(MediaTrackKind Kind, string Codec, string MimeType, string? Language);

/// <summary>The pipeline clock a media element reads playback
/// position from. The null backend's clock is pinned at zero.</summary>
public interface IMediaClock
{
    double NowSeconds { get; }
}

/// <summary>An opened pipeline: demuxed tracks plus the clock.
/// Disposing releases the (null) session.</summary>
public interface IMediaPipeline : IDisposable
{
    IReadOnlyList<MediaTrackDescriptor> Tracks { get; }
    IMediaClock Clock { get; }
}

/// <summary>A live playback session: a paced decode pipeline the
/// element drives. Position is the adapter's real clock (pipeline
/// position query), never a wall-clock estimate.</summary>
public interface IMediaPlaybackSession : IDisposable
{
    /// <summary>Proven presentation duration, seconds.</summary>
    double DurationSeconds { get; }
    /// <summary>Current pipeline position, seconds (-1 if unknown).</summary>
    double PositionSeconds { get; }
    /// <summary>Video branch clock, seconds (-1 when no video).</summary>
    double VideoPositionSeconds { get; }
    /// <summary>Audio branch clock, seconds (-1 when no audio).</summary>
    double AudioPositionSeconds { get; }
    /// <summary>Which audio sink is live ("wasapisink" or "fakesink").</summary>
    string AudioSink { get; }
    void SetPaused(bool paused);
    /// <summary>Flush-seek to seconds at rate; false when rejected.</summary>
    bool Seek(double seconds, double rate);
    /// <summary>Route the element volume/mute into the audio branch.</summary>
    void SetVolume(double volume, bool muted);
    /// <summary>Take the newest decoded video frame (RGBA), if any.
    /// Destructive: each pull hands out a new frame (newest-only
    /// queue), so every success is presentable.</summary>
    bool TryTakeVideoFrame(out byte[] rgba, out int width, out int height);
}

/// <summary>Codec-pipeline backend. Capability answers come from
/// here, so a real backend flips canPlayType/isTypeSupported by
/// reporting support instead of the DOM layer being edited.</summary>
public interface IMediaPipelineBackend
{
    string Name { get; }
    /// <summary>HTML canPlayType answer: "" | "maybe" | "probably".</summary>
    string CanPlayType(string mimeType);
    /// <summary>MSE isTypeSupported answer.</summary>
    bool IsTypeSupported(string mimeType);
    IMediaPipeline OpenPipeline(string mimeType);
    /// <summary>Open a paced playback session over container bytes,
    /// or null when this backend cannot play them. Slice-1 contract
    /// of OpenPipeline is unchanged. frameWidth/Height carry the
    /// proven video dims for frame validation (0 when no video).</summary>
    IMediaPlaybackSession? OpenPlayback(byte[] data, double durationSeconds, bool hasVideo, bool hasAudio, int frameWidth, int frameHeight);
}

internal sealed class NullMediaClock : IMediaClock
{
    public double NowSeconds => 0;
}

/// <summary>The null pipeline: no tracks, clock at zero.</summary>
public sealed class NullMediaPipeline : IMediaPipeline
{
    public IReadOnlyList<MediaTrackDescriptor> Tracks { get; } = [];
    public IMediaClock Clock { get; } = new NullMediaClock();
    public void Dispose() { }
}

/// <summary>The null backend: reports no renderable type, so
/// canPlayType answers "" for every input and isTypeSupported
/// answers false. Feature detection steers sites to fallbacks,
/// exactly as a browser with no codecs should.</summary>
public sealed class NullMediaBackend : IMediaPipelineBackend
{
    public string Name => "null";
    public string CanPlayType(string mimeType) => "";
    public bool IsTypeSupported(string mimeType) => false;
    public IMediaPipeline OpenPipeline(string mimeType) => new NullMediaPipeline();
    public IMediaPlaybackSession? OpenPlayback(byte[] data, double durationSeconds, bool hasVideo, bool hasAudio, int frameWidth, int frameHeight) => null;
}

/// <summary>Scripted backend for the Checks gate only: reports the
/// configured types as supported ("maybe"/true) and everything
/// else as unsupported. Proves the DOM layer derives capability
/// answers from the backend instead of hard-coding them.</summary>
public sealed class ScriptedMediaBackend : IMediaPipelineBackend
{
    private readonly HashSet<string> supported;
    public ScriptedMediaBackend(params string[] supportedTypes) =>
        supported = new(supportedTypes.Select(t => t.Trim().ToLowerInvariant()), StringComparer.Ordinal);
    public string Name => "scripted";
    public string CanPlayType(string mimeType) =>
        mimeType is not null && supported.Contains(mimeType.Trim().ToLowerInvariant()) ? "maybe" : "";
    public bool IsTypeSupported(string mimeType) =>
        mimeType is not null && supported.Contains(mimeType.Trim().ToLowerInvariant());
    public IMediaPipeline OpenPipeline(string mimeType) => new NullMediaPipeline();
    public IMediaPlaybackSession? OpenPlayback(byte[] data, double durationSeconds, bool hasVideo, bool hasAudio, int frameWidth, int frameHeight) => null;
}

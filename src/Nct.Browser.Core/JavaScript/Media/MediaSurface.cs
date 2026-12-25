using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

// ---- HTML media surface + MSE bridge (media-surface slice) --------------
//
// Spec-led surface for <video>/<audio> (WHATWG HTML 4.8.8-4.8.11),
// MediaSource/SourceBuffer (MSE 3-6, 10) and TextTracks (WHATWG
// 4.8.11.11), behind the renderer-neutral IMediaPipelineBackend
// bridge (MediaPipeline.cs). The null backend reports zero
// capabilities, so every capability answer stays negative and every
// resource selection ends on the spec's dedicated failure path.
//
// Section references below name the spec section each row of
// plans/media-surface-checklist.md came from.

internal sealed partial class DomBindings
{
    private IMediaPipelineBackend mediaBackend = new NullMediaBackend();

    // Element states, keyed by node id. Created for video/audio nodes
    // on first surface touch; selection runs only from the spec's
    // triggers (load(), src set, setAttribute, DOMContentLoaded scan).
    private readonly Dictionary<string, MediaElementState> mediaStates = new(StringComparer.Ordinal);
    // MediaSource object-URL registry: blob: URL -> source (File API
    // + MSE 3.15.1). Separate from IBlobUrlRegistry (byte blobs).
    private readonly Dictionary<string, MediaSourceState> mediaObjectUrls = new(StringComparer.Ordinal);
    // Every protected media wrapper, for Dispose unprotect.
    private readonly HashSet<IntPtr> mediaWrappers = [];
    // Opaque cue objects held by text tracks (protected while stored).
    private readonly HashSet<IntPtr> mediaCues = [];
    // Pending play (resolve, reject) pairs, protected while pending.
    private readonly List<(IntPtr Resolve, IntPtr Reject)> mediaPending = [];

    private sealed class MediaElementState
    {
        public required BrowserDocument.Node Node;
        public int NetworkState; // 4.8.11.4: 0 EMPTY 1 IDLE 2 LOADING 3 NO_SOURCE
        public int ReadyState; // 4.8.11.7: pinned at HAVE_NOTHING (0)
        public int? ErrorCode; // 4.8.11.1: null or 1..4
        public IntPtr ErrorWrapper;
        public bool Paused = true; // 4.8.11.8: initially true
        public bool Seeking; // 4.8.11.9: stays false (seek early-returns at NOTHING)
        public double Position; // 4.8.11.6: default start position while NOTHING
        public IMediaPlaybackSession? Playback; // live adapter session (slice A), else null
        public int PlaybackBytes = -1; // AppendedBytes length the session was opened on
        public bool PlaybackIsSrc; // session opened on src-path bytes (vs MSE bytes)
        public double LastFramePts = -1; // published video frame count (identity only)
        public int TickGen; // aborts superseded playback ticks
        public double LastTimeupdateWall; // wall seconds of the last timeupdate event
        public bool EverPlayed; // at least one session opened
        public double Volume = 1;
        public bool Muted;
        public double PlaybackRate = 1;
        public double DefaultPlaybackRate = 1;
        public bool PreservesPitch = true;
        public bool Autoplay;
        public bool Loop;
        public bool Controls;
        public bool DefaultMuted;
        public string Preload = "auto";
        public string Loading = "eager";
        public int Generation; // aborts superseded selections (4.8.11.5 step 2)
        public bool SelectionRun; // resource selection ran at least once
        public string CurrentSrc = "";
        public MediaSourceState? AttachedSource;
        public double ProvenDuration = double.NaN; // element duration from the src probe (slice B), else NaN
        public byte[]? SrcBytes; // src-path presentation bytes (slice B), else null
        public MediaDecodeProof? SrcProof; // the single probe behind the src duration
        public int SrcWidth; // video dims from the src probe, else 0
        public int SrcHeight;
        public readonly List<(IntPtr Resolve, IntPtr Reject)> PendingPlay = [];
        public readonly List<TextTrackState> TextTracks = [];
        public IntPtr AudioTracksWrapper;
        public IntPtr VideoTracksWrapper;
        public IntPtr TextTracksWrapper;
        public MediaListState? TextTracksList;
    }

    // Non-node media objects share one event-target helper plus an
    // interface tag for instanceof (cf. EventStateOf/InterfaceHasInstance).
    private interface IMediaObjectState
    {
        string MediaInterface { get; }
        DomBindings Bindings { get; }
        MediaEventTarget Events { get; }
        IntPtr Wrapper { get; set; }
    }

    private sealed class MediaEventTarget
    {
        public readonly Dictionary<string, List<IntPtr>> Listeners = new(StringComparer.Ordinal);
        public readonly Dictionary<string, IntPtr> OnSlots = new(StringComparer.Ordinal);
    }

    private sealed class MediaObjectRef(DomBindings bindings, string iface) : IMediaObjectState
    {
        public string MediaInterface { get; } = iface;
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
    }

    private sealed class MediaSourceState(DomBindings bindings) : IMediaObjectState
    {
        public string MediaInterface => "MediaSource";
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public string ReadyState = "closed"; // MSE 3.4
        public double Duration = double.NaN; // MSE 3.5
        public (double Start, double End)? LiveSeekableRange; // MSE 3.10/3.11
        public bool HasEverBeenAttached; // MSE [[has ever been attached]]
        public readonly List<SourceBufferState> SourceBuffers = [];
        public IntPtr SourceBuffersWrapper;
        public IntPtr ActiveSourceBuffersWrapper;
        public MediaListState? SourceBuffersList;
        public MediaListState? ActiveList;
    }

    private sealed class SourceBufferState(DomBindings bindings, MediaSourceState parent, string mime) : IMediaObjectState
    {
        public string MediaInterface => "SourceBuffer";
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public MediaSourceState Parent = parent;
        public string MimeType = mime;
        public string Mode = "segments"; // MSE 5.1 (generate-timestamps flag is always false)
        public bool Updating;
        public bool Removed;
        public bool AppendQueued; // an async buffer-append is outstanding
        public byte[] QueuedBytes = [];
        public byte[] AppendedBytes = []; // accumulated since last remove, for parse proofs
        public double ProvenDuration = double.NaN; // from a decode probe, else NaN
        public MediaDecodeProof? AppendProof; // the single probe behind the duration
        public int ProvenWidth; // video dims from the probe, else 0
        public int ProvenHeight;
        public int AppendGeneration;
        public readonly List<(double Start, double End)> Ranges = []; // appended byte extents (checklist D3)
        public double TimestampOffset;
        public double AppendWindowStart = 0; // presentation start time
        public double AppendWindowEnd = double.PositiveInfinity;
        public IntPtr AudioTracksWrapper;
        public IntPtr VideoTracksWrapper;
        public IntPtr TextTracksWrapper;
    }

    private sealed class MediaListState(DomBindings bindings, string iface) : IMediaObjectState
    {
        public string MediaInterface { get; } = iface;
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public MediaElementState? Element; // audio/video/text track lists
        public SourceBufferState? Source; // SourceBuffer track lists
        public MediaSourceState? MediaSource; // sourceBuffers / activeSourceBuffers
        public TextTrackState? CueOwner; // cue lists
        public bool Active; // activeSourceBuffers (always empty: no tracks)
        public readonly List<TextTrackState> Tracks = []; // text track entries
    }

    private sealed class TextTrackState(DomBindings bindings) : IMediaObjectState
    {
        public string MediaInterface => "TextTrack";
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public IntPtr CuesWrapper;
        public IntPtr ActiveCuesWrapper;
        public MediaElementState? Element;
        public string Kind = "metadata";
        public string Label = "";
        public string Language = "";
        public string Id = "";
        public string Mode = "hidden"; // 4.8.11.11.5: hidden on creation
        public readonly List<IntPtr> Cues = []; // opaque cue objects (protected)
    }

    private sealed class TimeRangesState(DomBindings bindings, List<(double Start, double End)> ranges) : IMediaObjectState
    {
        public string MediaInterface => "TimeRanges";
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public List<(double Start, double End)> Ranges = ranges;
    }

    private sealed class MediaErrorState(DomBindings bindings, int code) : IMediaObjectState
    {
        public string MediaInterface => "MediaError";
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public int Code = code;
    }

    private sealed class TrackEventState(DomBindings bindings, string type, IMediaObjectState? track) : IMediaObjectState
    {
        public string MediaInterface => "TrackEvent";
        public DomBindings Bindings { get; } = bindings;
        public MediaEventTarget Events { get; } = new();
        public IntPtr Wrapper { get; set; }
        public string Type = type;
        public IMediaObjectState? Track = track;
    }

    private static IMediaObjectState? MediaStateOf(IntPtr obj)
    {
        // B9a: a peer-less prototype receiver (e.g. Attr.prototype)
        // carries an unowned non-zero private slot; dereferencing it
        // as a handle kills the process. Validate the allocation
        // record first (T2 SafeTargetOf discipline).
        var priv = JSObjectGetPrivate(obj);
        if (priv == IntPtr.Zero || !IsLivePrivateData(obj, priv)) return null;
        return GCHandle.FromIntPtr(priv).Target as IMediaObjectState;
    }

    // ---- installation ----------------------------------------------------

    private IntPtr mediaSourceClass;
    private IntPtr sourceBufferClass;
    private IntPtr mediaTextTrackClass;
    private IntPtr timeRangesClass;
    private IntPtr mediaErrorClass;
    private IntPtr trackEventClass;

    private void InstallMedia(IntPtr htmlElementPrototype, IntPtr eventTargetPrototype, IntPtr eventPrototype)
    {
        mediaSourceClass = CreateClass("NctMediaSource", MediaSourceValues(), MediaSourceFunctions());
        sourceBufferClass = CreateClass("NctSourceBuffer", SourceBufferValues(), SourceBufferFunctions());
        mediaTextTrackClass = CreateClass("NctTextTrack", TextTrackValues(), TextTrackFunctions());
        timeRangesClass = CreateClass("NctTimeRanges", TimeRangesValues(), TimeRangesFunctions());
        mediaErrorClass = CreateClass("NctMediaError", MediaErrorValues(), []);
        trackEventClass = CreateClass("NctTrackEvent", TrackEventValues(), []);

        // The HTMLMediaElement / HTMLVideoElement / HTMLAudioElement
        // interfaces are installed by InstallElementInterfaces on
        // main (the video/audio constructors carry the media
        // construction kinds there); this slice installs only the
        // companion surface below. The nine WebIDL constants are
        // installed as value descriptors on the three interface
        // objects and their prototypes at the end of this method
        // (the InstallNodeConstants pattern).
        // HTMLTrackElement/HTMLSourceElement: deferred (checklist section 3).
        // MakeInterface returns the prototype; statics live on the
        // constructor behind its "constructor" property.
        var mediaSourceProto = MakeInterface("MediaSource", eventTargetPrototype, InterfaceKind.MediaSourceCtor);
        var mediaSourceCtor = GetNamedProp(context, mediaSourceProto, "constructor");
        SetProp(mediaSourceCtor, "isTypeSupported", MakeHostFunction("mediaIsTypeSupported"));
        SetProp(mediaSourceCtor, "canConstructInDedicatedWorker", JSValueMakeBoolean(context, false));
        MakeInterface("SourceBuffer", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("SourceBufferList", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("TextTrackList", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("TextTrack", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("TextTrackCueList", IntPtr.Zero, InterfaceKind.Illegal);
        MakeInterface("TimeRanges", IntPtr.Zero, InterfaceKind.Illegal);
        var mediaErrorProto = MakeInterface("MediaError", IntPtr.Zero, InterfaceKind.Illegal);
        var mediaErrorCtor = GetNamedProp(context, mediaErrorProto, "constructor");
        SetProp(mediaErrorCtor, "MEDIA_ERR_ABORTED", JSValueMakeNumber(context, 1));
        SetProp(mediaErrorCtor, "MEDIA_ERR_NETWORK", JSValueMakeNumber(context, 2));
        SetProp(mediaErrorCtor, "MEDIA_ERR_DECODE", JSValueMakeNumber(context, 3));
        SetProp(mediaErrorCtor, "MEDIA_ERR_SRC_NOT_SUPPORTED", JSValueMakeNumber(context, 4));
        MakeInterface("TrackEvent", eventPrototype, InterfaceKind.TrackEventCtor);
        MakeInterface("AudioTrackList", eventTargetPrototype, InterfaceKind.Illegal);
        MakeInterface("VideoTrackList", eventTargetPrototype, InterfaceKind.Illegal);

        // new Audio([src]): a real function returning the element
        // wrapper (unlike Image's constructor object, so typeof is
        // 'function'; the returned object wins the new expression).
        SetGlobal("Audio", EvaluateFunction("(function Audio(src) { return __nctConstructAudio(src); })"));

        SetGlobal("__nctConstructMediaElement", MakeHostFunction("mediaConstructElement"));
        SetGlobal("__nctConstructMediaSource", MakeHostFunction("mediaConstructSource"));
        SetGlobal("__nctConstructTrackEvent", MakeHostFunction("mediaConstructTrackEvent"));
        SetGlobal("__nctConstructAudio", MakeHostFunction("mediaConstructAudio"));

        RunScript("""
            (function () {
              var values = {
                NETWORK_EMPTY: 0, NETWORK_IDLE: 1, NETWORK_LOADING: 2, NETWORK_NO_SOURCE: 3,
                HAVE_NOTHING: 0, HAVE_METADATA: 1, HAVE_CURRENT_DATA: 2, HAVE_FUTURE_DATA: 3, HAVE_ENOUGH_DATA: 4
              };
              var descriptors = {};
              for (var name in values)
                descriptors[name] = { value: values[name], writable: false, enumerable: true, configurable: false };
              [HTMLMediaElement, HTMLVideoElement, HTMLAudioElement].forEach(function (iface) {
                Object.defineProperties(iface, descriptors);
                Object.defineProperties(iface.prototype, descriptors);
              });
            })()
            """);
    }

    // ---- element surface --------------------------------------------------
    // WHATWG 4.8.8-4.8.11. These members register on
    // HTMLMediaElement.prototype under the media brand (the
    // InstallMigratedMembers registration); each accessor also
    // gates on the tag, returning undefined for non-media nodes.

    private static bool IsMediaElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name &&
        (name.Equals("video", StringComparison.OrdinalIgnoreCase) || name.Equals("audio", StringComparison.OrdinalIgnoreCase));

    // Error events do not bubble (DOM fire-an-event defaults): a failed
    // <source> candidate must not trip the media element's own error
    // listener, or children-mode exhaustion would look like an element
    // error. The shared internal dispatch always bubbles, so candidates
    // go through this non-bubbling path instead.
    private void DispatchMediaCandidateError(BrowserDocument.Node node)
    {
        var state = new EventState { Type = "error", TargetNode = node, Bindings = this, Bubbles = false, Cancelable = true };
        var eventObject = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        DispatchEventObject(state, eventObject, honorBubbles: true);
    }

    private static bool IsVideoElement(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } name &&
        name.Equals("video", StringComparison.OrdinalIgnoreCase);

    private MediaElementState GetOrCreateMediaState(BrowserDocument.Node node)
    {
        if (mediaStates.TryGetValue(node.Id, out var existing)) return existing;
        var created = new MediaElementState { Node = node, DefaultMuted = node.GetAttribute("muted") is not null };
        created.Muted = created.DefaultMuted;
        var preload = node.GetAttribute("preload");
        if (preload is not null) created.Preload = NormalizePreload(preload);
        mediaStates[node.Id] = created;
        return created;
    }

    private static string NormalizePreload(string value) => value.Trim().ToLowerInvariant() switch
    {
        "none" or "metadata" or "auto" => value.Trim().ToLowerInvariant(),
        _ => "auto",
    };

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaElementValues() =>
    [
        ("error", getMediaError, null, 2),
        ("currentSrc", getMediaCurrentSrc, null, 0),
        ("crossOrigin", getMediaCrossOrigin, setMediaCrossOrigin, 0),
        ("networkState", getMediaNetworkState, null, 0),
        ("preload", getMediaPreload, setMediaPreload, 0),
        ("buffered", getMediaBuffered, null, 2),
        ("readyState", getMediaReadyState, null, 0),
        ("seeking", getMediaSeeking, null, 0),
        ("currentTime", getMediaCurrentTime, setMediaCurrentTime, 0),
        ("duration", getMediaDuration, null, 0),
        ("paused", getMediaPaused, null, 0),
        ("defaultPlaybackRate", getMediaDefaultPlaybackRate, setMediaDefaultPlaybackRate, 0),
        ("playbackRate", getMediaPlaybackRate, setMediaPlaybackRate, 0),
        ("preservesPitch", getMediaPreservesPitch, setMediaPreservesPitch, 0),
        ("played", getMediaPlayed, null, 2),
        ("seekable", getMediaSeekable, null, 2),
        ("ended", getMediaEnded, null, 0),
        ("autoplay", getMediaAutoplay, setMediaAutoplay, 0),
        ("loop", getMediaLoop, setMediaLoop, 0),
        ("controls", getMediaControls, setMediaControls, 0),
        ("volume", getMediaVolume, setMediaVolume, 0),
        ("muted", getMediaMuted, setMediaMuted, 0),
        ("defaultMuted", getMediaDefaultMuted, setMediaDefaultMuted, 0),
        ("loading", getMediaLoading, setMediaLoading, 0),
        ("audioTracks", getMediaAudioTracks, null, 2),
        ("videoTracks", getMediaVideoTracks, null, 2),
        ("textTracks", getMediaTextTracks, null, 2),
        ("videoWidth", getMediaVideoWidth, null, 0),
        ("videoHeight", getMediaVideoHeight, null, 0),
        ("poster", getMediaPoster, setMediaPoster, 0),
        ("playsInline", getMediaPlaysInline, setMediaPlaysInline, 0),
        ("width", getMediaWidth, setMediaWidth, 0),
        ("height", getMediaHeight, setMediaHeight, 0),
        ("srcObject", getMediaSrcObject, setMediaSrcObject, 0),
        ("NETWORK_EMPTY", getMediaConst, null, 2),
        ("NETWORK_IDLE", getMediaConst, null, 2),
        ("NETWORK_LOADING", getMediaConst, null, 2),
        ("NETWORK_NO_SOURCE", getMediaConst, null, 2),
        ("HAVE_NOTHING", getMediaConst, null, 2),
        ("HAVE_METADATA", getMediaConst, null, 2),
        ("HAVE_CURRENT_DATA", getMediaConst, null, 2),
        ("HAVE_FUTURE_DATA", getMediaConst, null, 2),
        ("HAVE_ENOUGH_DATA", getMediaConst, null, 2),
    ];

    private (string, CallAsFunctionCallback, uint)[] MediaElementFunctions() =>
    [
        ("load", callMediaLoad, 0),
        ("play", callMediaPlay, 0),
        ("pause", callMediaPause, 0),
        ("canPlayType", callMediaCanPlayType, 0),
        ("fastSeek", callMediaFastSeek, 0),
        ("getStartDate", callMediaGetStartDate, 0),
        ("addTextTrack", callMediaAddTextTrack, 0),
    ];

    private static readonly GetPropertyCallback getMediaError = GetMediaError;
    private static readonly GetPropertyCallback getMediaCurrentSrc = GetMediaCurrentSrc;
    private static readonly GetPropertyCallback getMediaCrossOrigin = GetMediaCrossOrigin;
    private static readonly SetPropertyCallback setMediaCrossOrigin = SetMediaCrossOrigin;
    private static readonly GetPropertyCallback getMediaNetworkState = GetMediaNetworkState;
    private static readonly GetPropertyCallback getMediaPreload = GetMediaPreload;
    private static readonly SetPropertyCallback setMediaPreload = SetMediaPreload;
    private static readonly GetPropertyCallback getMediaBuffered = GetMediaBuffered;
    private static readonly GetPropertyCallback getMediaReadyState = GetMediaReadyState;
    private static readonly GetPropertyCallback getMediaSeeking = GetMediaSeeking;
    private static readonly GetPropertyCallback getMediaCurrentTime = GetMediaCurrentTime;
    private static readonly SetPropertyCallback setMediaCurrentTime = SetMediaCurrentTime;
    private static readonly GetPropertyCallback getMediaDuration = GetMediaDuration;
    private static readonly GetPropertyCallback getMediaPaused = GetMediaPaused;
    private static readonly GetPropertyCallback getMediaDefaultPlaybackRate = GetMediaDefaultPlaybackRate;
    private static readonly SetPropertyCallback setMediaDefaultPlaybackRate = SetMediaDefaultPlaybackRate;
    private static readonly GetPropertyCallback getMediaPlaybackRate = GetMediaPlaybackRate;
    private static readonly SetPropertyCallback setMediaPlaybackRate = SetMediaPlaybackRate;
    private static readonly GetPropertyCallback getMediaPreservesPitch = GetMediaPreservesPitch;
    private static readonly SetPropertyCallback setMediaPreservesPitch = SetMediaPreservesPitch;
    private static readonly GetPropertyCallback getMediaPlayed = GetMediaPlayed;
    private static readonly GetPropertyCallback getMediaSeekable = GetMediaSeekable;
    private static readonly GetPropertyCallback getMediaEnded = GetMediaEnded;
    private static readonly GetPropertyCallback getMediaAutoplay = GetMediaAutoplay;
    private static readonly SetPropertyCallback setMediaAutoplay = SetMediaAutoplay;
    private static readonly GetPropertyCallback getMediaLoop = GetMediaLoop;
    private static readonly SetPropertyCallback setMediaLoop = SetMediaLoop;
    private static readonly GetPropertyCallback getMediaControls = GetMediaControls;
    private static readonly SetPropertyCallback setMediaControls = SetMediaControls;
    private static readonly GetPropertyCallback getMediaVolume = GetMediaVolume;
    private static readonly SetPropertyCallback setMediaVolume = SetMediaVolume;
    private static readonly GetPropertyCallback getMediaMuted = GetMediaMuted;
    private static readonly SetPropertyCallback setMediaMuted = SetMediaMuted;
    private static readonly GetPropertyCallback getMediaDefaultMuted = GetMediaDefaultMuted;
    private static readonly SetPropertyCallback setMediaDefaultMuted = SetMediaDefaultMuted;
    private static readonly GetPropertyCallback getMediaLoading = GetMediaLoading;
    private static readonly SetPropertyCallback setMediaLoading = SetMediaLoading;
    private static readonly GetPropertyCallback getMediaAudioTracks = GetMediaAudioTracks;
    private static readonly GetPropertyCallback getMediaVideoTracks = GetMediaVideoTracks;
    private static readonly GetPropertyCallback getMediaTextTracks = GetMediaTextTracks;
    private static readonly GetPropertyCallback getMediaVideoWidth = GetMediaVideoWidth;
    private static readonly GetPropertyCallback getMediaVideoHeight = GetMediaVideoHeight;
    private static readonly GetPropertyCallback getMediaPoster = GetMediaPoster;
    private static readonly SetPropertyCallback setMediaPoster = SetMediaPoster;
    private static readonly GetPropertyCallback getMediaPlaysInline = GetMediaPlaysInline;
    private static readonly SetPropertyCallback setMediaPlaysInline = SetMediaPlaysInline;
    private static readonly GetPropertyCallback getMediaWidth = GetMediaWidth;
    private static readonly SetPropertyCallback setMediaWidth = SetMediaWidth;
    private static readonly GetPropertyCallback getMediaHeight = GetMediaHeight;
    private static readonly SetPropertyCallback setMediaHeight = SetMediaHeight;
    private static readonly GetPropertyCallback getMediaSrcObject = GetMediaSrcObject;
    private static readonly SetPropertyCallback setMediaSrcObject = SetMediaSrcObject;
    /// <summary>The nine HTMLMediaElement WebIDL constants.
    /// InstallMedia installs them as value descriptors (the
    /// InstallNodeConstants pattern); the registered-member
    /// installation in InstallMigratedMembers excludes them
    /// from the accessor table by this list.</summary>
    internal static readonly string[] MediaConstantNames =
    [
        "NETWORK_EMPTY", "NETWORK_IDLE", "NETWORK_LOADING", "NETWORK_NO_SOURCE",
        "HAVE_NOTHING", "HAVE_METADATA", "HAVE_CURRENT_DATA", "HAVE_FUTURE_DATA", "HAVE_ENOUGH_DATA",
    ];

    private static readonly GetPropertyCallback getMediaConst = GetMediaConst;
    private static readonly CallAsFunctionCallback callMediaLoad = CallMediaLoad;
    private static readonly CallAsFunctionCallback callMediaPlay = CallMediaPlay;
    private static readonly CallAsFunctionCallback callMediaPause = CallMediaPause;
    private static readonly CallAsFunctionCallback callMediaCanPlayType = CallMediaCanPlayType;
    private static readonly CallAsFunctionCallback callMediaFastSeek = CallMediaFastSeek;
    private static readonly CallAsFunctionCallback callMediaGetStartDate = CallMediaGetStartDate;
    private static readonly CallAsFunctionCallback callMediaAddTextTrack = CallMediaAddTextTrack;

    private static MediaElementState? MediaTargetOf(IntPtr obj)
    {
        var target = TargetOf(obj);
        return target is not null && IsMediaElement(target.Node) ? target.Bindings.GetOrCreateMediaState(target.Node) : null;
    }

    // ---- element getters ---------------------------------------------------
    // WHATWG 4.8.11 IDL. Non-media tags get undefined (gated above).

    private static IntPtr GetMediaError(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return JSValueMakeUndefined(ctx);
        if (st.ErrorCode is not { } code) return JSValueMakeNull(ctx);
        if (st.ErrorWrapper == IntPtr.Zero) st.ErrorWrapper = st.Node is not null
            ? TargetOf(obj)!.Bindings.MakeMediaError(code) : JSValueMakeNull(ctx);
        return st.ErrorWrapper;
    }

    private static IntPtr GetMediaCurrentSrc(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? MakeString(ctx, st.CurrentSrc) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaCrossOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        // Canonical keyword reflection (section 288 integration; Chrome
        // 158 measured): a present-but-invalid value reads "anonymous".
        var rawCrossOrigin = target.Node.GetAttribute("crossorigin");
        if (rawCrossOrigin is null) return JSValueMakeNull(ctx);
        return MakeString(ctx, rawCrossOrigin.Equals("use-credentials", StringComparison.OrdinalIgnoreCase) ? "use-credentials" : "anonymous");
    }

    private static bool SetMediaCrossOrigin(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return false;
        if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
            return Guard(ctx, ref exception, () => target.Bindings.document.RemoveAttribute(target.Node, "crossorigin"));
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "crossorigin", ToManagedString(ctx, value)));
    }

    private static IntPtr GetMediaNetworkState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeNumber(ctx, st.NetworkState) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaPreload(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        // Chrome 158 (measured at the section 288 integration): a missing
        // or invalid preload reads "metadata", not "auto".
        var rawPreload = target.Node.GetAttribute("preload");
        if (rawPreload is null) return MakeString(ctx, "metadata");
        return MakeString(ctx, rawPreload.Trim().ToLowerInvariant() switch
        {
            "none" => "none",
            "auto" => "auto",
            _ => "metadata",
        });
    }

    private static bool SetMediaPreload(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return false;
        var normalized = NormalizePreload(ToManagedString(ctx, value) ?? "auto");
        var ok = Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "preload", normalized));
        if (ok) target.Bindings.GetOrCreateMediaState(target.Node).Preload = normalized;
        return ok;
    }

    // Element duration from either presentation: the attached MSE
    // source's duration, else the src-path probe's (slice B). NaN
    // when nothing is proven.
    private static double ElementDuration(MediaElementState st) =>
        st.AttachedSource?.Duration ?? st.ProvenDuration;

    private static IntPtr GetMediaBuffered(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        // HTML buffered: fresh static object each access. Time ranges
        // come from decode proofs (slice 3b); with nothing proven the
        // element reports empty per MSE 10.2.
        var bst = target.Bindings.GetOrCreateMediaState(target.Node);
        if (bst.AttachedSource is { } bms)
        {
            var bend = double.NaN;
            foreach (var sb in bms.SourceBuffers)
            {
                if (sb.Removed || double.IsNaN(sb.ProvenDuration)) continue;
                if (double.IsNaN(bend) || sb.ProvenDuration > bend) bend = sb.ProvenDuration;
            }
            if (!double.IsNaN(bend) && bend > 0) return target.Bindings.MakeTimeRanges([(0, bend)]);
        }
        else if (!double.IsNaN(bst.ProvenDuration) && bst.ProvenDuration > 0)
        {
            // Slice B: the fetched src presentation buffers end to end.
            return target.Bindings.MakeTimeRanges([(0, bst.ProvenDuration)]);
        }
        return target.Bindings.MakeTimeRanges([]);
    }

    private static IntPtr GetMediaReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeNumber(ctx, st.ReadyState) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaSeeking(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeBoolean(ctx, st.Seeking) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaCurrentTime(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return JSValueMakeUndefined(ctx);
        // Slice A: while playing, the getter reads the adapter's real
        // clock; while paused (or sessionless) it returns the frozen
        // stored position. The pipeline is never state-paused: pausing
        // it wedges position queries and resume (slice A notes), so
        // the element freezes the snapshot and re-seeks on resume.
        if (!st.Paused && st.Playback is { } pb)
        {
            var live = pb.PositionSeconds;
            if (live >= 0)
            {
                st.Position = Math.Min(live, pb.DurationSeconds);
                return JSValueMakeNumber(ctx, st.Position);
            }
        }
        return JSValueMakeNumber(ctx, st.Position);
    }

    private static bool SetMediaCurrentTime(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return false;
        var time = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(time)) time = 0;
        if (time < 0) time = 0;
        // WHATWG 4.8.11.6: at HAVE_NOTHING the setter stores the
        // default playback start position and returns (seek step 2).
        // With proven metadata (slice 3b) it seeks: clamp to the
        // duration, set Seeking around a task, fire seeking/seeked.
        var edur = ElementDuration(st);
        if (!double.IsNaN(edur) && !double.IsInfinity(edur) && st.ReadyState >= 1)
        {
            var clamped = Math.Min(Math.Max(time, 0), edur);
            if (st.Position != clamped)
            {
                // Slice A: a live session seeks the adapter (flush),
                // otherwise the position only stores.
                st.Playback?.Seek(clamped, st.PlaybackRate);
                st.Position = clamped;
                st.Seeking = true;
                var bindings = TargetOf(obj)!.Bindings;
                bindings.DispatchEvent(st.Node, "seeking");
                var gen = st.Generation;
                bindings.scheduler.Post(() =>
                {
                    if (bindings.MediaStale(st, gen)) return;
                    st.Seeking = false;
                    bindings.DispatchEvent(st.Node, "seeked");
                });
            }
            return true;
        }
        st.Position = time;
        return true;
    }

    private static IntPtr GetMediaDuration(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st
            ? JSValueMakeNumber(ctx, ElementDuration(st))
            : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaPaused(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeBoolean(ctx, st.Paused) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaDefaultPlaybackRate(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeNumber(ctx, st.DefaultPlaybackRate) : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaDefaultPlaybackRate(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return false;
        var rate = JSValueToNumber(ctx, value, out _);
        if (st.DefaultPlaybackRate != rate)
        {
            st.DefaultPlaybackRate = rate;
            TargetOf(obj)!.Bindings.DispatchEvent(st.Node, "ratechange");
        }
        return true;
    }

    private static IntPtr GetMediaPlaybackRate(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeNumber(ctx, st.PlaybackRate) : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaPlaybackRate(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return false;
        var rate = JSValueToNumber(ctx, value, out _);
        if (st.PlaybackRate != rate)
        {
            st.PlaybackRate = rate;
            // A live session re-rates via flush seek at the position.
            if (st.Playback is not null) st.Playback.Seek(st.Position, rate);
            TargetOf(obj)!.Bindings.DispatchEvent(st.Node, "ratechange");
        }
        return true;
    }

    private static IntPtr GetMediaPreservesPitch(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeBoolean(ctx, st.PreservesPitch) : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaPreservesPitch(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return false;
        st.PreservesPitch = JSValueToBoolean(ctx, value);
        return true;
    }

    private static IntPtr GetMediaPlayed(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        return target is not null && IsMediaElement(target.Node)
            ? target.Bindings.MakeTimeRanges([]) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaSeekable(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        // MSE 10.1: NaN duration -> empty; a finite proven duration is
        // seekable end to end (slice 3b).
        var sst = target.Bindings.GetOrCreateMediaState(target.Node);
        var sd = ElementDuration(sst);
        if (!double.IsNaN(sd) && !double.IsInfinity(sd) && sd > 0)
            return target.Bindings.MakeTimeRanges([(0, sd)]);
        return target.Bindings.MakeTimeRanges([]);
    }

    private static IntPtr GetMediaEnded(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeBoolean(ctx, false) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaBoolAttr(IntPtr ctx, IntPtr obj, string name, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        return JSValueMakeBoolean(ctx, target.Node.GetAttribute(name) is not null);
    }

    private static bool SetMediaBoolAttr(IntPtr ctx, IntPtr obj, string name, IntPtr value, out IntPtr exception, Action<MediaElementState, bool>? sync = null)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return false;
        var on = JSValueToBoolean(ctx, value);
        var ok = Guard(ctx, ref exception, () =>
        {
            if (on) target.Bindings.document.SetAttribute(target.Node, name, "");
            else target.Bindings.document.RemoveAttribute(target.Node, name);
        });
        if (ok && sync is not null) sync(target.Bindings.GetOrCreateMediaState(target.Node), on);
        return ok;
    }

    private static IntPtr GetMediaAutoplay(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetMediaBoolAttr(ctx, obj, "autoplay", out exception);
    private static bool SetMediaAutoplay(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetMediaBoolAttr(ctx, obj, "autoplay", value, out exception, (st, on) => st.Autoplay = on);
    private static IntPtr GetMediaLoop(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetMediaBoolAttr(ctx, obj, "loop", out exception);
    private static bool SetMediaLoop(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetMediaBoolAttr(ctx, obj, "loop", value, out exception, (st, on) => st.Loop = on);
    private static IntPtr GetMediaControls(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetMediaBoolAttr(ctx, obj, "controls", out exception);
    private static bool SetMediaControls(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetMediaBoolAttr(ctx, obj, "controls", value, out exception, (st, on) => st.Controls = on);

    private static IntPtr GetMediaVolume(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeNumber(ctx, st.Volume) : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaVolume(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return false;
        var volume = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(volume) || volume < 0 || volume > 1)
        {
            exception = MakeNamedErrorStatic(ctx, "IndexSizeError", "The volume must be between 0.0 and 1.0.");
            return true;
        }
        if (st.Volume != volume)
        {
            st.Volume = volume;
            st.Playback?.SetVolume(st.Volume, st.Muted);
            TargetOf(obj)!.Bindings.DispatchEvent(st.Node, "volumechange");
        }
        return true;
    }

    private static IntPtr GetMediaMuted(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaTargetOf(obj) is { } st ? JSValueMakeBoolean(ctx, st.Muted) : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaMuted(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is not { } st) return false;
        var muted = JSValueToBoolean(ctx, value);
        if (st.Muted != muted)
        {
            st.Muted = muted;
            st.Playback?.SetVolume(st.Volume, st.Muted);
            TargetOf(obj)!.Bindings.DispatchEvent(st.Node, "volumechange");
        }
        return true;
    }

    private static IntPtr GetMediaDefaultMuted(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetMediaBoolAttr(ctx, obj, "muted", out exception);
    private static bool SetMediaDefaultMuted(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetMediaBoolAttr(ctx, obj, "muted", value, out exception, (st, on) => st.DefaultMuted = on);

    private static IntPtr GetMediaLoading(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Node.GetAttribute("loading")?.ToLowerInvariant() is "lazy" ? "lazy" : "eager");
    }

    private static bool SetMediaLoading(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return false;
        var text = (ToManagedString(ctx, value) ?? "eager").Trim().ToLowerInvariant();
        var normalized = text is "eager" or "lazy" ? text : "eager";
        var ok = Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "loading", normalized));
        return ok;
    }

    private static IntPtr GetMediaVideoWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        // WHATWG 4.8.8: no decoded frames behind the null backend -> 0;
        // proven dims (slice 3b) report the first video track's size.
        if (target is null || !IsVideoElement(target.Node)) return JSValueMakeUndefined(ctx);
        return JSValueMakeNumber(ctx, ProvenDims(target.Bindings, target.Node).Width);
    }

    private static IntPtr GetMediaVideoHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return JSValueMakeUndefined(ctx);
        return JSValueMakeNumber(ctx, ProvenDims(target.Bindings, target.Node).Height);
    }

    private static (int Width, int Height) ProvenDims(DomBindings bindings, BrowserDocument.Node node)
    {
        // MediaElementState is keyed by node id on the same bindings.
        foreach (var st in bindings.mediaStates.Values)
        {
            if (st.Node.Id != node.Id) continue;
            if (st.AttachedSource is { } ms)
            {
                foreach (var sb in ms.SourceBuffers)
                    if (!sb.Removed && sb.ProvenWidth > 0) return (sb.ProvenWidth, sb.ProvenHeight);
            }
            else if (st.SrcWidth > 0) return (st.SrcWidth, st.SrcHeight);
        }
        return (0, 0);
    }

    private static IntPtr GetMediaPoster(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, target.Node.GetAttribute("poster") ?? "");
    }

    private static bool SetMediaPoster(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return false;
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "poster", ToManagedString(ctx, value)));
    }

    private static IntPtr GetMediaPlaysInline(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetMediaBoolAttr(ctx, obj, "playsinline", out exception);
    private static bool SetMediaPlaysInline(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception) =>
        SetMediaBoolAttr(ctx, obj, "playsinline", value, out exception);

    private static IntPtr GetMediaWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Node.GetAttribute("width") is { } w && uint.TryParse(w, out var parsed)
            ? JSValueMakeNumber(ctx, parsed) : JSValueMakeNumber(ctx, 0);
    }

    private static bool SetMediaWidth(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return false;
        var number = (uint)Math.Max(0, JSValueToNumber(ctx, value, out _));
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "width", number.ToString(CultureInfo.InvariantCulture)));
    }

    private static IntPtr GetMediaHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Node.GetAttribute("height") is { } h && uint.TryParse(h, out var parsed)
            ? JSValueMakeNumber(ctx, parsed) : JSValueMakeNumber(ctx, 0);
    }

    private static bool SetMediaHeight(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsVideoElement(target.Node)) return false;
        var number = (uint)Math.Max(0, JSValueToNumber(ctx, value, out _));
        return Guard(ctx, ref exception, () => target.Bindings.document.SetAttribute(target.Node, "height", number.ToString(CultureInfo.InvariantCulture)));
    }

    private static IntPtr GetMediaSrcObject(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // MediaStream/Blob providers and MediaSourceHandle assignment
        // (MSE 10.3) are out of scope: always null (checklist 4, 21).
        return TargetOf(obj) is not null && IsMediaElement(TargetOf(obj)!.Node)
            ? JSValueMakeNull(ctx) : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaSrcObject(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is null) return false;
        if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value)) return true;
        exception = MakeNamedErrorStatic(ctx, "TypeError", "srcObject providers are not supported by the null backend.");
        return true;
    }

    private static IntPtr GetMediaConst(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(obj) is null) return JSValueMakeUndefined(ctx);
        return FromName(propertyName) switch
        {
            "NETWORK_EMPTY" => JSValueMakeNumber(ctx, 0),
            "NETWORK_IDLE" => JSValueMakeNumber(ctx, 1),
            "NETWORK_LOADING" => JSValueMakeNumber(ctx, 2),
            "NETWORK_NO_SOURCE" => JSValueMakeNumber(ctx, 3),
            "HAVE_NOTHING" => JSValueMakeNumber(ctx, 0),
            "HAVE_METADATA" => JSValueMakeNumber(ctx, 1),
            "HAVE_CURRENT_DATA" => JSValueMakeNumber(ctx, 2),
            "HAVE_FUTURE_DATA" => JSValueMakeNumber(ctx, 3),
            "HAVE_ENOUGH_DATA" => JSValueMakeNumber(ctx, 4),
            _ => JSValueMakeUndefined(ctx),
        };
    }

    // ---- element methods ---------------------------------------------------
    // WHATWG 4.8.11 IDL.

    private static IntPtr CallMediaLoad(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        target.Bindings.RunMediaLoadAlgorithm(target.Node);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaPlay(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        var st = target.Bindings.GetOrCreateMediaState(target.Node);
        // 4.8.11.8 play(): allowed-to-play is always true here (no
        // autoplay policy blocks script-initiated playback).
        if (st.ErrorCode == 4)
            return RejectPromiseWith(ctx, MakeNamedErrorStatic(ctx, "NotSupportedError", "The media could not be loaded because the format is not supported."));
        var promise = target.Bindings.MakePendingMediaPromise(st, ctx);
        target.Bindings.InternalPlaySteps(st);
        return promise;
    }

    private static IntPtr CallMediaPause(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        var st = target.Bindings.GetOrCreateMediaState(target.Node);
        if (st.NetworkState == 0) target.Bindings.RunResourceSelection(st.Node, st);
        target.Bindings.InternalPauseSteps(st);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaCanPlayType(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaTargetOf(thisObject) is null) return JSValueMakeUndefined(ctx);
        // 4.8.11.3: derived from the backend's reported capabilities.
        var type = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) ?? "" : "";
        return MakeString(ctx, TargetOf(thisObject)!.Bindings.mediaBackend.CanPlayType(type));
    }

    private static IntPtr CallMediaFastSeek(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        // 4.8.11.9: no-op when the resource is not loaded (always, here).
        return MediaTargetOf(thisObject) is null ? JSValueMakeUndefined(ctx) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaGetStartDate(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Bindings.EvaluateFunction("new Date(NaN)");
    }

    private static IntPtr CallMediaAddTextTrack(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(thisObject);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        var kind = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) ?? "" : "";
        if (kind is not ("subtitles" or "captions" or "descriptions" or "chapters" or "metadata"))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "addTextTrack requires a valid TextTrackKind.");
            return JSValueMakeUndefined(ctx);
        }
        var label = count >= 2 && !JSValueIsUndefined(ctx, ReadArg(arguments, 1)) ? ToManagedString(ctx, ReadArg(arguments, 1)) ?? "" : "";
        var language = count >= 3 && !JSValueIsUndefined(ctx, ReadArg(arguments, 2)) ? ToManagedString(ctx, ReadArg(arguments, 2)) ?? "" : "";
        return target.Bindings.AddMediaTextTrack(target.Bindings.GetOrCreateMediaState(target.Node), kind, label, language);
    }

    // ---- load algorithm + resource selection (WHATWG 4.8.11.5) -------------

    internal void RunMediaLoadAlgorithm(BrowserDocument.Node node)
    {
        if (disposed || !IsMediaElement(node)) return;
        var st = GetOrCreateMediaState(node);
        // 4.8.11.5 load step 2 (abort running selection) happens in
        // RunResourceSelection's bump; gen is re-read after it so the
        // tasks below share the selection's generation (closures read late).
        var gen = st.Generation;
        var wasActive = st.NetworkState is 1 or 2;
        var wasEmpty = st.NetworkState == 0;
        var wasPaused = st.Paused;
        var positionChanged = st.Position != 0;
        DetachMediaSource(st);
        DisposePlayback(st); // any live session dies with the presentation
        st.SrcBytes = null; // src-path presentation dies with the load
        st.SrcProof = null;
        st.SrcWidth = 0;
        st.SrcHeight = 0;
        st.ProvenDuration = double.NaN;
        st.LastFramePts = -1;
        frames?.ClearVideoFrame(st.Node.Id);
        if (st.ErrorWrapper != IntPtr.Zero) { JSValueUnprotect(context, st.ErrorWrapper); st.ErrorWrapper = IntPtr.Zero; }
        st.ErrorCode = null;
        st.NetworkState = 0;
        st.ReadyState = 0;
        st.Paused = true;
        st.Seeking = false;
        st.Position = 0;
        st.CurrentSrc = "";
        st.PlaybackRate = st.DefaultPlaybackRate; // load step 8
        if (st.PendingPlay.Count > 0)
        {
            if (!wasPaused) RejectMediaPromises(st, "AbortError", "The play() request was interrupted by a new load.");
            else ResolveMediaPromises(st);
        }
        if (wasActive) scheduler.Post(() => { if (!MediaStale(st, gen)) DispatchEvent(node, "abort"); });
        if (!wasEmpty) scheduler.Post(() => { if (!MediaStale(st, gen)) DispatchEvent(node, "emptied"); });
        if (positionChanged) scheduler.Post(() => { if (!MediaStale(st, gen)) DispatchEvent(node, "timeupdate"); });
        // Selection owns the generation bump below (aborts any
        // already-running instance); gen is captured after, so these
        // tasks and the selection share it (closures read it late).
        RunResourceSelection(node, st);
        gen = st.Generation;
    }

    private bool MediaStale(MediaElementState st, int gen) =>
        disposed || !mediaStates.TryGetValue(st.Node.Id, out var cur) || cur != st || st.Generation != gen;

    private void RunResourceSelection(BrowserDocument.Node node, MediaElementState st)
    {
        st.Generation++; // aborts any already-running selection (load step 2)
        var gen = st.Generation;
        st.SelectionRun = true;
        scheduler.Post(() =>
        {
            if (MediaStale(st, gen)) return;
            st.NetworkState = 3; // sel step 1: NETWORK_NO_SOURCE
            // show-poster flag: stays true (no rendering effect in Core).
            var srcAttr = node.GetAttribute("src");
            var sourceChild = FirstSourceChild(node);
            if (srcAttr is null && sourceChild is null)
            {
                st.NetworkState = 0; // sel step 11: NETWORK_EMPTY
                return;
            }
            st.NetworkState = 2; // sel step 12: NETWORK_LOADING
            DispatchEvent(node, "loadstart"); // sel step 13 (in this task)
            if (srcAttr is not null)
            {
                if (string.IsNullOrEmpty(srcAttr))
                {
                    scheduler.Post(() => { if (!MediaStale(st, gen)) DedicatedMediaFailure(st); });
                }
                else if (TryResolveMediaSource(srcAttr, node, out var attached))
                {
                    st.CurrentSrc = "";
                    scheduler.Post(() => AttachMediaSource(st, gen, attached!));
                }
                else
                {
                    st.CurrentSrc = ResolveMediaUrl(srcAttr, node) ?? srcAttr;
                    var resolved = ResolveMediaUrl(srcAttr, node);
                    if (resolved is null || !ProvingBackend(out _) || network is null)
                    {
                        // sel attribute mode step 5: without a resolving
                        // URL, a transport, or a proving backend the fetch
                        // fails -> failure steps (the §287 path, unchanged).
                        scheduler.Post(() => { if (!MediaStale(st, gen)) DedicatedMediaFailure(st); });
                    }
                    else
                    {
                        // Slice B: fetch the candidate through the checked
                        // transport; success installs a src presentation.
                        var list = new List<(string Url, BrowserDocument.Node? Candidate)> { (resolved, null) };
                        scheduler.Post(() => { if (!MediaStale(st, gen)) FetchSrcCandidates(st, gen, list, attributeMode: true); });
                    }
                }
            }
            else
            {
                scheduler.Post(() => RunChildrenSelection(st, gen));
            }
        });
    }

    private static BrowserDocument.Node? FirstSourceChild(BrowserDocument.Node node)
    {
        foreach (var child in node.Children)
            if (child.Kind == BrowserNodeKind.Element && child.Name is not null &&
                child.Name.Equals("source", StringComparison.OrdinalIgnoreCase))
                return child;
        return null;
    }

    private void RunChildrenSelection(MediaElementState st, int gen)
    {
        if (MediaStale(st, gen)) return;
        // sel children mode: process candidates in tree order.
        var viable = new List<(string Url, BrowserDocument.Node? Candidate)>();
        foreach (var child in st.Node.Children)
        {
            if (child.Kind != BrowserNodeKind.Element || child.Name is null ||
                !child.Name.Equals("source", StringComparison.OrdinalIgnoreCase))
                continue;
            var src = child.GetAttribute("src");
            if (string.IsNullOrEmpty(src)) continue; // process-candidate: no src
            if (child.GetAttribute("media") is { } media && !string.IsNullOrWhiteSpace(media) &&
                !media.Trim().Equals("all", StringComparison.OrdinalIgnoreCase))
                continue; // media query mismatch (subset: only all/empty match)
            if (ResolveMediaUrl(src, st.Node) is not { } resolved) continue; // unparseable URL
            if (child.GetAttribute("type") is { } type && !string.IsNullOrEmpty(type) &&
                mediaBackend.CanPlayType(type) == "")
                continue; // known-unrenderable type skip (sel step 6)
            viable.Add((resolved, child));
        }
        if (viable.Count > 0 && ProvingBackend(out _) && network is not null)
        {
            // Slice B: fetch the viable candidates in order through the
            // checked transport; the first that proves wins.
            FetchSrcCandidates(st, gen, viable, attributeMode: false);
            return;
        }
        foreach (var (_, candidate) in viable)
        {
            // Candidate selected: the fetch fails (no backend), so fire
            // error at the candidate and move on (sel step 10).
            DispatchMediaCandidateError(candidate!);
        }
        // sel waiting step: NO_SOURCE, poster, no element error event.
        if (!MediaStale(st, gen)) st.NetworkState = 3;
    }

    // Slice B: src-path resource selection over the checked transport.
    // Candidates run in selection order; the first whose bytes fetch
    // and prove installs the src presentation, the rest are skipped
    // with an error at their source element. Exhaustion parks at
    // NO_SOURCE with no element error (children mode) or takes the
    // failure steps (attribute mode).

    private bool ProvingBackend(out GStreamerMediaBackend gst)
    {
        if (mediaBackend is GStreamerMediaBackend g && GStreamerMediaBackend.IsAvailable)
        {
            gst = g;
            return true;
        }
        gst = null!;
        return false;
    }

    private void FetchSrcCandidates(MediaElementState st, int gen, List<(string Url, BrowserDocument.Node? Candidate)> remaining, bool attributeMode)
    {
        if (MediaStale(st, gen) || remaining.Count == 0) return;
        var (url, candidate) = remaining[0];
        var rest = remaining.GetRange(1, remaining.Count - 1);
        // Media fetch mode from the crossorigin content attribute:
        // absent is no-cors; otherwise cors with the attribute's
        // credentials rule. Same-origin URLs never evaluate CORS at
        // the bridge; opaque results fail below like any unusable body.
        var cross = st.Node.GetAttribute("crossorigin");
        var mode = cross is null ? "no-cors" : "cors";
        var creds = string.Equals(cross, "use-credentials", StringComparison.OrdinalIgnoreCase) ? "include" : "same-origin";
        network!.Fetch(new PageFetchRequest(url, "GET", [], null, null, creds, mode),
            (result, failure) => OnSrcFetch(st, gen, candidate, rest, attributeMode, result, failure));
    }

    private void OnSrcFetch(MediaElementState st, int gen, BrowserDocument.Node? candidate, List<(string Url, BrowserDocument.Node? Candidate)> rest, bool attributeMode, PageFetchResult? result, PageFetchFailure? failure)
    {
        // The bridge invokes the completion on the engine task queue.
        if (MediaStale(st, gen)) return;
        if (failure is null && result is not null && result.Status >= 200 && result.Status < 300)
        {
            MediaDecodeProof? proof = null;
            if (ProvingBackend(out var gst) && result.Bytes.Length > 0)
                proof = gst.ProbeContainer(result.Bytes);
            if (proof is not null && proof.DurationSeconds > 0 && !double.IsNaN(proof.DurationSeconds))
            {
                st.SrcBytes = result.Bytes;
                st.SrcProof = proof;
                st.ProvenDuration = proof.DurationSeconds;
                if (proof.VideoFound && proof.Width > 0) { st.SrcWidth = proof.Width; st.SrcHeight = proof.Height; }
                st.CurrentSrc = result.FinalUrl;
                st.NetworkState = 1; // NETWORK_IDLE: fetch done
                if (st.ReadyState == 0)
                {
                    st.ReadyState = 1; // HAVE_METADATA: duration (+dims) known
                    DispatchEvent(st.Node, "durationchange");
                    DispatchEvent(st.Node, "loadedmetadata");
                }
                return;
            }
        }
        // Fetch or proof failure: error at the candidate, then the
        // next candidate, else the mode's terminal step.
        var networkError = failure is not null || result is null || result.Status < 200 || result.Status >= 300;
        if (candidate is not null) DispatchMediaCandidateError(candidate);
        if (rest.Count > 0)
        {
            FetchSrcCandidates(st, gen, rest, attributeMode);
            return;
        }
        if (attributeMode) DedicatedMediaFailure(st, networkError ? 2 : 4);
        else if (!MediaStale(st, gen)) st.NetworkState = 3; // waiting step: NO_SOURCE, no element error
    }

    // The dedicated media source failure steps (4.8.11.5): the exact
    // error path every real page's <video> takes with the null backend.
    // MEDIA_ERR_NETWORK (2) when the fetch itself failed; the default
    // MEDIA_ERR_SRC_NOT_SUPPORTED (4) when bytes fetched but prove nothing.
    private void DedicatedMediaFailure(MediaElementState st, int code = 4)
    {
        st.ErrorCode = code;
        if (st.ErrorWrapper != IntPtr.Zero) { JSValueUnprotect(context, st.ErrorWrapper); st.ErrorWrapper = IntPtr.Zero; }
        st.NetworkState = 3; // NETWORK_NO_SOURCE
        DispatchEvent(st.Node, "error");
        if (st.PendingPlay.Count > 0)
            RejectMediaPromises(st, "NotSupportedError", "The media format is not supported.");
    }

    private void InternalPlaySteps(MediaElementState st)
    {
        if (st.NetworkState == 0) RunResourceSelection(st.Node, st);
        var gen = st.Generation;
        if (st.Paused)
        {
            // Slice A: proven MSE data opens (or refreshes) the adapter
            // session. Ended-forward restarts at the earliest (4.8.11.8).
            // Resume re-seeks the snapshot: the pipeline was never
            // state-paused, so it ran on or idled at EOS meanwhile.
            var hadSession = st.Playback is not null;
            if (st.ReadyState >= 1 && EnsurePlaybackSession(st))
            {
                if (st.Position >= ElementDuration(st) && !st.Loop)
                {
                    st.Playback!.Seek(0, st.PlaybackRate);
                    st.Position = 0;
                }
                else if (hadSession && st.Position > 0.01)
                {
                    st.Playback!.Seek(st.Position, st.PlaybackRate);
                }
            }
            st.Paused = false;
            scheduler.Post(() => { if (!MediaStale(st, gen)) DispatchEvent(st.Node, "play"); });
            if (st.ReadyState <= 2)
                scheduler.Post(() => { if (!MediaStale(st, gen)) DispatchEvent(st.Node, "waiting"); });
            else
            {
                NotifyMediaPlaying(st, gen);
                StartPlaybackTick(st, gen);
            }
        }
        else if (st.ReadyState >= 3)
        {
            var taken = TakeMediaPromises(st);
            scheduler.Post(() => ResolveTakenMediaPromises(taken));
        }
    }

    private void InternalPauseSteps(MediaElementState st)
    {
        if (st.Paused) return;
        // Freeze the snapshot from the live clock first: the getter
        // serves the stored value while paused.
        if (st.Playback is { } pb)
        {
            var live = pb.PositionSeconds;
            if (live >= 0) st.Position = Math.Min(live, pb.DurationSeconds);
        }
        st.Paused = true;
        var taken = TakeMediaPromises(st);
        scheduler.Post(() =>
        {
            // Events are dropped when superseded (stale); taken
            // promises still settle exactly once.
            if (!disposed && mediaStates.TryGetValue(st.Node.Id, out var cur) && cur == st)
            {
                DispatchEvent(st.Node, "timeupdate");
                DispatchEvent(st.Node, "pause");
            }
            ResolveTakenMediaPromises(taken);
        });
    }

    private void NotifyMediaPlaying(MediaElementState st, int gen)
    {
        var taken = TakeMediaPromises(st);
        scheduler.Post(() =>
        {
            if (MediaStale(st, gen)) { ResolveTakenMediaPromises(taken); return; }
            DispatchEvent(st.Node, "playing");
            ResolveTakenMediaPromises(taken);
        });
    }

    private bool EnsurePlaybackSession(MediaElementState st)
    {
        // Proven bytes (MSE first, else the src-path fetch) + finite
        // duration only. The null backend (and unproven data) never
        // opens a session, so §287 stands.
        var dur = ElementDuration(st);
        if (double.IsNaN(dur) || double.IsInfinity(dur) || dur <= 0) return false;
        byte[]? bytes = null;
        MediaDecodeProof? proof = null;
        var isSrc = false;
        if (st.AttachedSource is { } ms)
        {
            foreach (var sb in ms.SourceBuffers)
            {
                if (sb.Removed || sb.AppendProof is null || sb.AppendedBytes.Length == 0) continue;
                bytes = sb.AppendedBytes;
                proof = sb.AppendProof;
                break;
            }
        }
        else if (st.SrcBytes is { } sbytes && st.SrcProof is { } sproof && sbytes.Length > 0)
        {
            // Slice B: the fetched src presentation plays through the
            // same session machinery as MSE appends.
            bytes = sbytes;
            proof = sproof;
            isSrc = true;
        }
        if (bytes is null || proof is null) return false;
        if (st.Playback is not null && bytes.Length == st.PlaybackBytes && st.PlaybackIsSrc == isSrc) return true;
        st.Playback?.Dispose();
        st.Playback = null;
        st.PlaybackBytes = -1;
        st.PlaybackIsSrc = false;
        var session = mediaBackend.OpenPlayback(bytes, proof.DurationSeconds, proof.VideoFound, proof.AudioFound,
            proof.VideoFound ? proof.Width : 0, proof.VideoFound ? proof.Height : 0);
        if (session is null) return false;
        session.SetVolume(st.Volume, st.Muted);
        st.Playback = session;
        st.PlaybackBytes = bytes.Length;
        st.PlaybackIsSrc = isSrc;
        st.EverPlayed = true;
        if (st.ReadyState < 3)
        {
            st.ReadyState = 3; // HAVE_FUTURE_DATA: paced flow started
            var gen = st.Generation;
            scheduler.Post(() => { if (!MediaStale(st, gen)) DispatchEvent(st.Node, "canplay"); });
        }
        return true;
    }

    private void StartPlaybackTick(MediaElementState st, int gen)
    {
        st.TickGen++;
        var tick = st.TickGen;
        scheduler.Post(() => PlaybackTick(st, gen, tick));
    }

    private void PlaybackTick(MediaElementState st, int gen, int tick)
    {
        if (disposed || MediaStale(st, gen) || tick != st.TickGen) return;
        if (st.Paused || st.Playback is not { } pb) return; // pause ends the chain; resume starts a new one
        var pos = pb.PositionSeconds;
        if (pos < 0) { scheduler.Post(() => PlaybackTick(st, gen, tick)); return; }
        var dur = ElementDuration(st);
        if (!double.IsNaN(dur) && pos >= dur - 0.005)
        {
            if (st.Loop)
            {
                pb.Seek(0, st.PlaybackRate);
                st.Position = 0;
                DispatchEvent(st.Node, "seeking");
                DispatchEvent(st.Node, "seeked");
                scheduler.Post(() => PlaybackTick(st, gen, tick));
                return;
            }
            // Checklist end-of-resource: position at end, paused,
            // pause event, AbortError reject, ended event.
            st.Position = dur;
            st.Paused = true;
            pb.SetPaused(true);
            DispatchEvent(st.Node, "timeupdate");
            DispatchEvent(st.Node, "pause");
            RejectMediaPromises(st, "AbortError", "Playback reached the end of the media.");
            DispatchEvent(st.Node, "ended");
            return; // replay starts a fresh chain
        }
        // Slice C: present the newest decoded frame while playing,
        // but only on paint demand: a playing element nobody paints
        // costs no pull, copy, or encode. Peek first and consume only
        // on a successful pull, so a momentarily empty appsink
        // (post-seek flush) never eats a paint's demand — the demand
        // survives until a frame actually lands. Destructive pull
        // (each frame handed out once); only a new PTS publishes, so
        // repeats and re-pulls never repaint. The bridge bumps the
        // image revision, committing a new generation per frame, and
        // pause keeps the last frame painted.
        if (frames is not null && frames.PeekVideoFrameDemand(st.Node.Id)
            && pb.TryTakeVideoFrame(out var frgba, out var fw, out var fh)
            && frames.TakeVideoFrameDemand(st.Node.Id))
        {
            st.LastFramePts += 1;
            frames.PublishVideoFrame(st.Node.Id, frgba, fw, fh);
        }
        if (pos != st.Position)
        {
            st.Position = pos;
            if (st.ReadyState == 3)
            {
                st.ReadyState = 4; // HAVE_ENOUGH_DATA on first advance
                DispatchEvent(st.Node, "canplaythrough");
            }
            var wall = (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;
            if (wall - st.LastTimeupdateWall >= 0.25)
            {
                st.LastTimeupdateWall = wall;
                DispatchEvent(st.Node, "timeupdate");
            }
        }
        scheduler.Post(() => PlaybackTick(st, gen, tick));
    }

    private void DisposePlayback(MediaElementState st)
    {
        st.Playback?.Dispose();
        st.Playback = null;
        st.PlaybackBytes = -1;
        st.PlaybackIsSrc = false;
    }

    // ---- pending play promises (4.8.11.8) ----------------------------------

    private IntPtr MakePendingMediaPromise(MediaElementState st, IntPtr ctx)
    {
        var promise = JSObjectMakeDeferredPromise(ctx, out var resolve, out var reject, out var ex);
        if (ex != IntPtr.Zero || promise == IntPtr.Zero) return JSValueMakeUndefined(ctx);
        JSValueProtect(ctx, resolve);
        JSValueProtect(ctx, reject);
        st.PendingPlay.Add((resolve, reject));
        mediaPending.Add((resolve, reject));
        return promise;
    }

    private List<(IntPtr Resolve, IntPtr Reject)> TakeMediaPromises(MediaElementState st)
    {
        var taken = st.PendingPlay.ToList();
        st.PendingPlay.Clear();
        foreach (var pair in taken) mediaPending.Remove(pair);
        return taken;
    }

    private void SettleTakenMediaPromises(List<(IntPtr Resolve, IntPtr Reject)> taken, bool reject, string? errorName, string? message)
    {
        foreach (var (resolve, rejectFn) in taken)
        {
            CallWithOneArg(reject ? rejectFn : resolve,
                reject ? MakeNamedError(errorName!, message!) : JSValueMakeUndefined(context));
            JSValueUnprotect(context, resolve);
            JSValueUnprotect(context, rejectFn);
        }
    }

    private void ResolveTakenMediaPromises(List<(IntPtr Resolve, IntPtr Reject)> taken) =>
        SettleTakenMediaPromises(taken, reject: false, null, null);

    private void ResolveMediaPromises(MediaElementState st) =>
        SettleTakenMediaPromises(TakeMediaPromises(st), reject: false, null, null);

    private void RejectMediaPromises(MediaElementState st, string errorName, string message) =>
        SettleTakenMediaPromises(TakeMediaPromises(st), reject: true, errorName, message);

    // ---- src triggers ------------------------------------------------------

    internal void MediaSrcAttributeSet(BrowserDocument.Node node)
    {
        // WHATWG 4.8.11 attribute-change steps: setting src (non-null)
        // invokes the media element load algorithm.
        if (IsMediaElement(node)) RunMediaLoadAlgorithm(node);
    }

    internal void ScanMediaElementsForSelection()
    {
        if (disposed) return;
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (!IsMediaElement(node)) continue;
            var st = GetOrCreateMediaState(node);
            if (st.SelectionRun) continue;
            if (node.GetAttribute("src") is not null || FirstSourceChild(node) is not null)
                RunResourceSelection(node, st);
            else st.SelectionRun = true;
        }
    }

    // ---- media-object wrappers + events ------------------------------------
    // Non-node objects (MSE, tracks, TimeRanges, MediaError, TrackEvent)
    // are class instances carrying an IMediaObjectState; instanceof is
    // answered from that tag (cf. InterfaceHasInstance).

    private IntPtr WrapMediaObject(IntPtr jsClass, IMediaObjectState state)
    {
        var obj = JSObjectMake(context, jsClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        JSValueProtect(context, obj);
        mediaWrappers.Add(obj);
        state.Wrapper = obj;
        return obj;
    }

    private void FireMediaEvent(IMediaObjectState target, string type)
    {
        if (disposed) return;
        var state = new EventState { Type = type, Bindings = this, Bubbles = true, Cancelable = true };
        var obj = JSObjectMake(context, eventClass, GCHandle.ToIntPtr(GCHandle.Alloc(state)));
        FireMediaEventObject(target, type, obj);
    }

    private void FireMediaEventObject(IMediaObjectState target, string type, IntPtr eventObject)
    {
        if (disposed) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, eventObject);
            if (target.Events.Listeners.TryGetValue(type, out var list))
            {
                foreach (var fn in list.ToArray())
                {
                    JSObjectCallAsFunction(context, fn, target.Wrapper, 1, buffer, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                }
            }
            if (target.Events.OnSlots.TryGetValue(type, out var slot) && slot != IntPtr.Zero &&
                JSObjectIsFunction(context, slot))
            {
                JSObjectCallAsFunction(context, slot, target.Wrapper, 1, buffer, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void FireTrackEvent(MediaListState list, string type, TextTrackState track)
    {
        if (disposed) return;
        FireMediaEventObject(list, type, WrapTrackEvent(type, track));
    }

    private static string MediaHandlerEvent(IntPtr propertyName)
    {
        var raw = (FromName(propertyName) ?? "").ToLowerInvariant();
        return raw.StartsWith("on", StringComparison.Ordinal) ? raw[2..] : raw;
    }

    private static IntPtr GetMediaHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(obj) is not { } state) return JSValueMakeUndefined(ctx);
        var type = MediaHandlerEvent(propertyName);
        return state.Events.OnSlots.TryGetValue(type, out var fn) && fn != IntPtr.Zero
            ? fn : JSValueMakeUndefined(ctx);
    }

    private static bool SetMediaHandler(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(obj) is not { } state) return false;
        var type = MediaHandlerEvent(propertyName);
        if (state.Events.OnSlots.TryGetValue(type, out var old) && old != IntPtr.Zero)
        {
            JSValueUnprotect(ctx, old);
            state.Events.OnSlots.Remove(type);
        }
        if (JSObjectIsFunction(ctx, value))
        {
            JSValueProtect(ctx, value);
            state.Events.OnSlots[type] = value;
        }
        return true;
    }

    internal bool MediaInstanceOf(IntPtr obj, string name)
    {
        if (MediaStateOf(obj) is { } state) return state.MediaInterface == name;
        // Array-backed live lists carry an interface tag (cf. NodeList).
        if (JSValueIsObject(context, obj))
        {
            var tag = GetNamedProp(context, obj, "__nctMediaIface");
            if (!JSValueIsUndefined(context, tag) && JSValueIsString(context, tag))
                return ToManagedString(context, tag) == name;
        }
        return false;
    }

    // ---- MediaSource object URLs (MSE 3.15.1 + File API) --------------------

    private string MintMediaObjectUrl(MediaSourceState ms)
    {
        var origin = "null";
        if (navigation?.CurrentUrl is { } current && UrlState.TryParse(current, null) is { } parsed)
            origin = parsed.Origin;
        var url = $"blob:{origin}/{Guid.NewGuid():N}";
        mediaObjectUrls[url] = ms;
        return url;
    }

    private string? ResolveMediaUrl(string attr, BrowserDocument.Node node)
    {
        string? baseUrl = navigation?.CurrentUrl;
        if (baseUrl is not null && Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) &&
            Uri.TryCreate(baseUri, attr, out var resolved))
            return resolved.AbsoluteUri;
        return Uri.TryCreate(attr, UriKind.Absolute, out _) ? attr : null;
    }

    private bool TryResolveMediaSource(string attr, BrowserDocument.Node node, out MediaSourceState? ms)
    {
        ms = null;
        var resolved = ResolveMediaUrl(attr, node);
        if (resolved is not null && mediaObjectUrls.TryGetValue(resolved, out ms)) return true;
        return mediaObjectUrls.TryGetValue(attr, out ms);
    }

    internal IntPtr MediaCreateObjectUrl(IntPtr ctx, IntPtr[] args, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (args.Length >= 1 && MediaStateOf(args[0]) is MediaSourceState ms && ms.Wrapper != IntPtr.Zero)
            return MakeString(ctx, MintMediaObjectUrl(ms));
        return JSValueMakeUndefined(ctx); // not a MediaSource: caller falls through
    }

    internal bool MediaRevokeObjectUrl(string url) => mediaObjectUrls.Remove(url);

    // ---- constructors ------------------------------------------------------

    private IntPtr ConstructAudioFromHost(IntPtr ctx, IntPtr[] args)
    {
        BrowserDocument.Node? created = null;
        try { created = document.CreateElement("audio"); }
        catch { return JSValueMakeUndefined(ctx); }
        if (created is null) return JSValueMakeUndefined(ctx);
        if (args.Length >= 1 && !JSValueIsUndefined(ctx, args[0]))
        {
            var src = ToManagedString(ctx, args[0]);
            try { document.SetAttribute(created, "src", src ?? ""); }
            catch { return JSValueMakeUndefined(ctx); }
            RunMediaLoadAlgorithm(created);
        }
        return WrapElement(created);
    }

    private IntPtr ConstructMediaElementFromHost(IntPtr ctx, IntPtr[] args)
    {
        var tag = args.Length >= 1 ? ToManagedString(ctx, args[0]) ?? "video" : "video";
        if (tag is not ("video" or "audio")) tag = "video";
        BrowserDocument.Node? created = null;
        try { created = document.CreateElement(tag); }
        catch { return JSValueMakeUndefined(ctx); }
        return created is null ? JSValueMakeUndefined(ctx) : WrapElement(created);
    }

    private IntPtr ConstructMediaSourceFromHost(IntPtr ctx, IntPtr[] args)
    {
        var ms = new MediaSourceState(this);
        var wrapper = WrapMediaObject(mediaSourceClass, ms);
        var sbList = NewMediaListState("SourceBufferList", mediaSource: ms);
        ms.SourceBuffersList = sbList;
        ms.SourceBuffersWrapper = MakeMediaList("SourceBufferList", sbList, []);
        var activeList = NewMediaListState("SourceBufferList", mediaSource: ms, active: true);
        ms.ActiveList = activeList;
        ms.ActiveSourceBuffersWrapper = MakeMediaList("SourceBufferList", activeList, []);
        return wrapper;
    }

    private IntPtr ConstructTrackEventFromHost(IntPtr ctx, IntPtr[] args)
    {
        var type = args.Length >= 1 ? ToManagedString(ctx, args[0]) ?? "" : "";
        IMediaObjectState? track = null;
        if (args.Length >= 2 && JSValueIsObject(ctx, args[1]))
        {
            var initTrack = GetNamedProp(ctx, args[1], "track");
            if (!JSValueIsUndefined(ctx, initTrack) && !JSValueIsNull(ctx, initTrack) &&
                MediaStateOf(initTrack) is { } t && t.MediaInterface == "TextTrack")
                track = t;
        }
        return WrapTrackEvent(type, track);
    }

    private IntPtr WrapTrackEvent(string type, IMediaObjectState? track)
    {
        var state = new TrackEventState(this, type, track);
        return WrapMediaObject(trackEventClass, state);
    }

    // ---- array-backed live lists -------------------------------------------
    // WebIDL getters demand indexed access (list[0]), so the track and
    // buffer lists are real JS arrays kept in sync with managed mirrors
    // (cf. MakeNodeList, which is static). instanceof answers from the
    // __nctMediaIface tag (cf. __nctNodeList).

    private static readonly CallAsFunctionCallback callMediaAddListener = CallMediaAddListener;
    private static readonly CallAsFunctionCallback callMediaRemoveListener = CallMediaRemoveListener;
    private static readonly CallAsFunctionCallback callMediaDispatchEvent = CallMediaDispatchEvent;
    private static readonly GetPropertyCallback getMediaHandler = GetMediaHandler;
    private static readonly SetPropertyCallback setMediaHandler = SetMediaHandler;

    private MediaListState NewMediaListState(string iface, MediaElementState? element = null,
        SourceBufferState? source = null, MediaSourceState? mediaSource = null, bool active = false)
    {
        return new MediaListState(this, iface) { Element = element, Source = source, MediaSource = mediaSource, Active = active };
    }

    private IntPtr MakeMediaList(string iface, MediaListState state, List<IntPtr> items)
    {
        var buffer = Marshal.AllocHGlobal(IntPtr.Size * Math.Max(items.Count, 1));
        try
        {
            Marshal.Copy(items.ToArray(), 0, buffer, items.Count);
            var array = JSObjectMakeArray(context, (nuint)items.Count, buffer, out _);
            JSValueProtect(context, array);
            mediaWrappers.Add(array);
            state.Wrapper = array;
            SetHiddenProp(array, "__nctMediaIface", MakeString(context, iface));
            SetHiddenProp(array, "addEventListener", MakeHostFunction("mediaAddEventListener", state));
            SetHiddenProp(array, "removeEventListener", MakeHostFunction("mediaRemoveEventListener", state));
            SetHiddenProp(array, "dispatchEvent", MakeHostFunction("mediaDispatchEvent", state));
            SetHiddenProp(array, "item", MakeHostFunction("mediaListItem", state));
            if (iface is "TextTrackList" or "AudioTrackList" or "VideoTrackList")
                SetHiddenProp(array, "getTrackById", MakeHostFunction("mediaGetTrackById", state));
            if (iface == "TextTrackCueList")
            {
                SetHiddenProp(array, "getCueById", MakeHostFunction("mediaCueGetById", state));
                SetHiddenProp(array, "item", MakeHostFunction("mediaCueItem", state));
            }
            if (iface == "TextTrackList")
            {
                InstallMediaHandlerAccessor(array, state, "onchange");
                InstallMediaHandlerAccessor(array, state, "onaddtrack");
                InstallMediaHandlerAccessor(array, state, "onremovetrack");
            }
            if (iface == "SourceBufferList")
            {
                InstallMediaHandlerAccessor(array, state, "onaddsourcebuffer");
                InstallMediaHandlerAccessor(array, state, "onremovesourcebuffer");
            }
            return array;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void SyncMediaListArray(MediaListState state, List<IntPtr> items)
    {
        if (state.Wrapper == IntPtr.Zero) return;
        for (var i = 0; i < items.Count; i++)
        {
            var name = JSStringCreateWithUTF8CString(i.ToString(CultureInfo.InvariantCulture));
            try { JSObjectSetProperty(context, state.Wrapper, name, items[i], 0, out _); }
            finally { JSStringRelease(name); }
        }
        SetProp(state.Wrapper, "length", JSValueMakeNumber(context, items.Count));
    }

    private void InstallMediaHandlerAccessor(IntPtr obj, MediaListState state, string name)
    {
        var descriptor = JSObjectMake(context, IntPtr.Zero, IntPtr.Zero);
        SetProp(descriptor, "get", MakeHostFunction("mediaHandlerGet", new MediaHandlerRef(state, name)));
        SetProp(descriptor, "set", MakeHostFunction("mediaHandlerSet", new MediaHandlerRef(state, name)));
        SetProp(descriptor, "enumerable", JSValueMakeBoolean(context, true));
        SetProp(descriptor, "configurable", JSValueMakeBoolean(context, true));
        var objectCtor = GetGlobalProp("Object");
        var defineProperty = GetNamedProp(context, objectCtor, "defineProperty");
        var args = Marshal.AllocHGlobal(IntPtr.Size * 3);
        try
        {
            Marshal.WriteIntPtr(args, 0, obj);
            Marshal.WriteIntPtr(args, IntPtr.Size, MakeString(context, name));
            Marshal.WriteIntPtr(args, IntPtr.Size * 2, descriptor);
            JSObjectCallAsFunction(context, defineProperty, objectCtor, 3, args, out _);
        }
        finally { Marshal.FreeHGlobal(args); }
    }

    private sealed class MediaHandlerRef(MediaListState state, string name)
    {
        public MediaListState State = state;
        public string Name = name;
    }

    // Shared EventTarget core: class instances resolve their state
    // from the wrapper's private data; array-backed lists resolve it
    // from the host-function closure.
    private static void MediaListenAdd(DomBindings bindings, MediaEventTarget events, IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return;
        var type = ToManagedString(ctx, args[0]) ?? "";
        if (string.IsNullOrEmpty(type) || !JSObjectIsFunction(ctx, args[1])) return;
        JSValueProtect(ctx, args[1]);
        if (!events.Listeners.TryGetValue(type, out var list))
            events.Listeners[type] = list = [];
        list.Add(args[1]);
    }

    private static void MediaListenRemove(DomBindings bindings, MediaEventTarget events, IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 2) return;
        if (events.Listeners.TryGetValue(ToManagedString(ctx, args[0]) ?? "", out var list))
        {
            var index = list.IndexOf(args[1]);
            if (index >= 0)
            {
                list.RemoveAt(index);
                JSValueUnprotect(ctx, args[1]);
            }
        }
    }

    private static bool MediaDispatchCore(DomBindings bindings, MediaEventTarget events, IntPtr thisObj, IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 1) return true;
        string? type = null;
        if (EventStateOf(args[0]) is not null)
            type = ToManagedString(ctx, GetNamedProp(ctx, args[0], "type"));
        else if (MediaStateOf(args[0]) is TrackEventState)
            type = ToManagedString(ctx, GetNamedProp(ctx, args[0], "type"));
        if (type is null) return true;
        bindings.FireMediaTargetEvent(events, thisObj, type, args[0]);
        return true;
    }

    private void FireMediaTargetEvent(MediaEventTarget events, IntPtr thisObj, string type, IntPtr eventObject)
    {
        if (disposed) return;
        var buffer = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(buffer, eventObject);
            if (events.Listeners.TryGetValue(type, out var list))
            {
                foreach (var fn in list.ToArray())
                {
                    JSObjectCallAsFunction(context, fn, thisObj, 1, buffer, out var ex);
                    if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
                }
            }
            if (events.OnSlots.TryGetValue(type, out var slot) && slot != IntPtr.Zero &&
                JSObjectIsFunction(context, slot))
            {
                JSObjectCallAsFunction(context, slot, thisObj, 1, buffer, out var ex);
                if (ex != IntPtr.Zero) DispatchErrors.Add(ToManagedString(context, ex));
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private void FireMediaEventOnList(MediaListState list, string type, IntPtr eventObject) =>
        FireMediaTargetEvent(list.Events, list.Wrapper, type, eventObject);

    private static IntPtr[] ReadArgs(IntPtr arguments, nuint count)
    {
        var args = new IntPtr[count];
        for (nuint i = 0; i < count; i++) args[i] = Marshal.ReadIntPtr(arguments, (int)i * IntPtr.Size);
        return args;
    }

    // Class-instance EventTarget entries (thisObject carries the state).
    private static IntPtr CallMediaObjectAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(thisObject) is { } state)
            MediaListenAdd(state.Bindings, state.Events, ctx, ReadArgs(arguments, count));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaObjectRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(thisObject) is { } state)
            MediaListenRemove(state.Bindings, state.Events, ctx, ReadArgs(arguments, count));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaObjectDispatchEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(thisObject) is { } state)
            return JSValueMakeBoolean(ctx, MediaDispatchCore(state.Bindings, state.Events, thisObject, ctx, ReadArgs(arguments, count)));
        return JSValueMakeBoolean(ctx, true);
    }

    // Array-list EventTarget entries (state rides the host closure).
    private static IntPtr CallMediaAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var host = HostOf(function);
        if (host?.State is MediaListState list)
            MediaListenAdd(host.Bindings, list.Events, ctx, ReadArgs(arguments, count));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var host = HostOf(function);
        if (host?.State is MediaListState list)
            MediaListenRemove(host.Bindings, list.Events, ctx, ReadArgs(arguments, count));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaDispatchEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var host = HostOf(function);
        if (host?.State is MediaListState list)
            return JSValueMakeBoolean(ctx, MediaDispatchCore(host.Bindings, list.Events, list.Wrapper, ctx, ReadArgs(arguments, count)));
        return JSValueMakeBoolean(ctx, true);
    }

    private static HostFunction? HostOf(IntPtr function)
    {
        var priv = JSObjectGetPrivate(function);
        return priv == IntPtr.Zero ? null : (HostFunction)GCHandle.FromIntPtr(priv).Target!;
    }

    // ---- MediaSource (MSE 3) -------------------------------------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaSourceValues() =>
    [
        ("sourceBuffers", getMediaSourceBuffers, null, 2),
        ("activeSourceBuffers", getMediaActiveSourceBuffers, null, 2),
        ("readyState", getMediaSourceReadyState, null, 0),
        ("duration", getMediaSourceDuration, setMediaSourceDuration, 0),
        ("onsourceopen", getMediaHandler, setMediaHandler, 0),
        ("onsourceended", getMediaHandler, setMediaHandler, 0),
        ("onsourceclose", getMediaHandler, setMediaHandler, 0),
    ];

    private (string, CallAsFunctionCallback, uint)[] MediaSourceFunctions() =>
    [
        ("addSourceBuffer", callMediaAddSourceBuffer, 0),
        ("removeSourceBuffer", callMediaRemoveSourceBuffer, 0),
        ("endOfStream", callMediaEndOfStream, 0),
        ("setLiveSeekableRange", callMediaSetLiveSeekableRange, 0),
        ("clearLiveSeekableRange", callMediaClearLiveSeekableRange, 0),
        ("addEventListener", callMediaSourceAddListener, 0),
        ("removeEventListener", callMediaSourceRemoveListener, 0),
        ("dispatchEvent", callMediaSourceDispatchEvent, 0),
    ];

    private static readonly GetPropertyCallback getMediaSourceBuffers = GetMediaSourceBuffers;
    private static readonly GetPropertyCallback getMediaActiveSourceBuffers = GetMediaActiveSourceBuffers;
    private static readonly GetPropertyCallback getMediaSourceReadyState = GetMediaSourceReadyState;
    private static readonly GetPropertyCallback getMediaSourceDuration = GetMediaSourceDuration;
    private static readonly SetPropertyCallback setMediaSourceDuration = SetMediaSourceDuration;
    private static readonly CallAsFunctionCallback callMediaAddSourceBuffer = CallMediaAddSourceBuffer;
    private static readonly CallAsFunctionCallback callMediaRemoveSourceBuffer = CallMediaRemoveSourceBuffer;
    private static readonly CallAsFunctionCallback callMediaEndOfStream = CallMediaEndOfStream;
    private static readonly CallAsFunctionCallback callMediaSetLiveSeekableRange = CallMediaSetLiveSeekableRange;
    private static readonly CallAsFunctionCallback callMediaClearLiveSeekableRange = CallMediaClearLiveSeekableRange;
    private static readonly CallAsFunctionCallback callMediaSourceAddListener = CallMediaSourceAddListener;
    private static readonly CallAsFunctionCallback callMediaSourceRemoveListener = CallMediaSourceRemoveListener;
    private static readonly CallAsFunctionCallback callMediaSourceDispatchEvent = CallMediaSourceDispatchEvent;

    private static MediaSourceState? MediaSourceTargetOf(IntPtr obj) =>
        MediaStateOf(obj) as MediaSourceState;

    private static IntPtr GetMediaSourceBuffers(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaSourceTargetOf(obj) is { } ms ? ms.Bindings.SourceBuffersArray(ms) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaActiveSourceBuffers(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaSourceTargetOf(obj) is { } ms ? ms.Bindings.ActiveSourceBuffersArray(ms) : JSValueMakeUndefined(ctx);
    }

    private IntPtr SourceBuffersArray(MediaSourceState ms)
    {
        if (ms.SourceBuffersWrapper == IntPtr.Zero)
        {
            var state = NewMediaListState("SourceBufferList", mediaSource: ms);
            ms.SourceBuffersList = state;
            ms.SourceBuffersWrapper = MakeMediaList("SourceBufferList", state, ms.SourceBuffers.Select(s => s.Wrapper).ToList());
        }
        return ms.SourceBuffersWrapper;
    }

    private void SyncSourceBuffersArray(MediaSourceState ms)
    {
        if (ms.SourceBuffersList is { } state)
            SyncMediaListArray(state, ms.SourceBuffers.Where(s => !s.Removed).Select(s => s.Wrapper).ToList());
    }

    private IntPtr ActiveSourceBuffersArray(MediaSourceState ms)
    {
        if (ms.ActiveSourceBuffersWrapper == IntPtr.Zero)
        {
            var state = NewMediaListState("SourceBufferList", mediaSource: ms, active: true);
            ms.ActiveList = state;
            ms.ActiveSourceBuffersWrapper = MakeMediaList("SourceBufferList", state, []);
        }
        return ms.ActiveSourceBuffersWrapper;
    }

    private static IntPtr GetMediaSourceReadyState(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaSourceTargetOf(obj) is { } ms ? MakeString(ctx, ms.ReadyState) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaSourceDuration(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(obj) is not { } ms) return JSValueMakeUndefined(ctx);
        // MSE 3.5 get: closed -> NaN.
        return JSValueMakeNumber(ctx, ms.ReadyState == "closed" ? double.NaN : ms.Duration);
    }

    private static bool SetMediaSourceDuration(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(obj) is not { } ms) return false;
        var duration = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(duration) || duration < 0)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "MediaSource duration must not be negative or NaN.");
            return true;
        }
        if (ms.ReadyState != "open")
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "MediaSource duration can only be set while open.");
            return true;
        }
        if (ms.SourceBuffers.Any(s => s.Updating && !s.Removed))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "MediaSource duration cannot be set while updating.");
            return true;
        }
        ms.Bindings.SetMediaSourceDuration(ms, duration);
        return true;
    }

    private void SetMediaSourceDuration(MediaSourceState ms, double duration)
    {
        var highest = HighestBufferedEnd(ms);
        if (highest > duration) duration = highest; // MSE 3.15.6 adjust
        if (ms.Duration != duration)
        {
            ms.Duration = duration;
            if (AttachedElementOf(ms) is { } el) DispatchEvent(el.Node, "durationchange");
        }
    }

    private static double HighestBufferedEnd(MediaSourceState ms)
    {
        // Proven time ranges live on a seconds scale, byte extents on a
        // bytes scale: never max across the two. Any proof wins.
        var highest = 0.0;
        var proven = false;
        foreach (var sb in ms.SourceBuffers)
        {
            if (sb.Removed) continue;
            if (!double.IsNaN(sb.ProvenDuration))
            {
                proven = true;
                if (sb.ProvenDuration > highest) highest = sb.ProvenDuration;
            }
            else if (!proven)
            {
                foreach (var range in sb.Ranges)
                if (range.End > highest) highest = range.End;
            }
        }
        return highest;
    }

    private void MaybeProveAppend(SourceBufferState sb)
    {
        // Slice 3b: element-level time answers from real parse data.
        // Only the element's own GStreamer backend probes; the null
        // backend (and unparseable bytes) keep the surface byte-extent
        // fiction, so §287 is unchanged.
        if (mediaBackend is not GStreamerMediaBackend gst || !GStreamerMediaBackend.IsAvailable) return;
        if (sb.AppendedBytes.Length == 0) return;
        var proof = gst.ProbeContainer(sb.AppendedBytes);
        if (proof is null || proof.DurationSeconds <= 0) return;
        sb.AppendProof = proof;
        sb.ProvenDuration = proof.DurationSeconds;
        if (proof.VideoFound && proof.Width > 0) { sb.ProvenWidth = proof.Width; sb.ProvenHeight = proof.Height; }
        if (double.IsNaN(sb.Parent.Duration)) SetMediaSourceDuration(sb.Parent, proof.DurationSeconds);
        if (AttachedElementOf(sb.Parent) is { } el && el.ReadyState == 0)
        {
            el.ReadyState = 1; // HAVE_METADATA: duration (+dims) known
            var gen = el.Generation;
            scheduler.Post(() => { if (!MediaStale(el, gen)) DispatchEvent(el.Node, "loadedmetadata"); });
        }
    }

    private MediaElementState? AttachedElementOf(MediaSourceState ms)
    {
        foreach (var st in mediaStates.Values)
            if (st.AttachedSource == ms) return st;
        return null;
    }

    private static IntPtr CallMediaAddSourceBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(thisObject) is not { } ms) return JSValueMakeUndefined(ctx);
        var type = count >= 1 ? ToManagedString(ctx, ReadArg(arguments, 0)) ?? "" : "";
        if (string.IsNullOrEmpty(type))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "addSourceBuffer requires a MIME type.");
            return JSValueMakeUndefined(ctx);
        }
        if (ms.ReadyState != "open")
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "addSourceBuffer requires an open MediaSource.");
            return JSValueMakeUndefined(ctx);
        }
        // Checklist D2: the null backend accepts any non-empty syntactic
        // type into the byte store (decodes nothing); capability honesty
        // lives in canPlayType/isTypeSupported, which stay negative.
        var sb = new SourceBufferState(ms.Bindings, ms, type);
        ms.SourceBuffers.Add(sb);
        var wrapper = ms.Bindings.WrapMediaObject(ms.Bindings.sourceBufferClass, sb);
        ms.Bindings.SyncSourceBuffersArray(ms);
        if (ms.SourceBuffersList is { } listState)
            ms.Bindings.FireMediaEventOnList(listState, "addsourcebuffer", wrapper);
        return wrapper;
    }

    private static IntPtr CallMediaRemoveSourceBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(thisObject) is not { } ms) return JSValueMakeUndefined(ctx);
        if (count < 1 || MediaStateOf(ReadArg(arguments, 0)) is not SourceBufferState sb || sb.Parent != ms)
        {
            exception = MakeNamedErrorStatic(ctx, "NotFoundError", "The SourceBuffer is not in this MediaSource.");
            return JSValueMakeUndefined(ctx);
        }
        ms.Bindings.RemoveMediaSourceBuffer(ms, sb);
        return JSValueMakeUndefined(ctx);
    }

    private void RemoveMediaSourceBuffer(MediaSourceState ms, SourceBufferState sb)
    {
        // MSE 3.8: updating -> abort-append sequence, then list removal.
        if (sb.Updating)
        {
            sb.AppendGeneration++;
            sb.Updating = false;
            sb.AppendQueued = false;
            scheduler.Post(() => FireMediaEvent(sb, "abort"));
            scheduler.Post(() => FireMediaEvent(sb, "updateend"));
        }
        sb.Removed = true;
        ms.SourceBuffers.Remove(sb);
        // No track cascades: the null backend creates no tracks (MSE 3.8
        // steps 3-5 are vacuous here).
        SyncSourceBuffersArray(ms);
        if (ms.SourceBuffersList is { } listState)
            scheduler.Post(() => FireMediaEventOnList(listState, "removesourcebuffer", sb.Wrapper));
        if (ms.ActiveList is { } activeState)
            scheduler.Post(() => FireMediaEventOnList(activeState, "removesourcebuffer", sb.Wrapper));
    }

    private static IntPtr CallMediaEndOfStream(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(thisObject) is not { } ms) return JSValueMakeUndefined(ctx);
        string? error = null;
        if (count >= 1 && !JSValueIsUndefined(ctx, ReadArg(arguments, 0)))
        {
            error = ToManagedString(ctx, ReadArg(arguments, 0));
            if (error is not ("network" or "decode"))
            {
                exception = MakeNamedErrorStatic(ctx, "TypeError", "endOfStream requires 'network', 'decode', or no error.");
                return JSValueMakeUndefined(ctx);
            }
        }
        if (ms.ReadyState != "open")
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "endOfStream requires an open MediaSource.");
            return JSValueMakeUndefined(ctx);
        }
        if (ms.SourceBuffers.Any(s => s.Updating && !s.Removed))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "endOfStream cannot run while updating.");
            return JSValueMakeUndefined(ctx);
        }
        ms.Bindings.RunEndOfStream(ms, error);
        return JSValueMakeUndefined(ctx);
    }

    private void RunEndOfStream(MediaSourceState ms, string? error)
    {
        // MSE 3.15.7 (null-backend projection: no coded frames exist).
        ms.ReadyState = "ended";
        scheduler.Post(() => FireMediaEvent(ms, "sourceended"));
        if (error is null)
        {
            SetMediaSourceDuration(ms, ms.Duration); // duration-change vs buffered extents
            // "Notify the media element that it has all of the media
            // data": with no demuxed metadata the element stays at
            // HAVE_NOTHING (honest: nothing became renderable).
        }
        else if (AttachedElementOf(ms) is { } el)
        {
            // Conservative mapping of the HTML failure steps (checklist):
            // decode -> MEDIA_ERR_DECODE, network -> MEDIA_ERR_NETWORK.
            el.ErrorCode = error == "decode" ? 3 : 2;
            if (el.ErrorWrapper != IntPtr.Zero) { JSValueUnprotect(context, el.ErrorWrapper); el.ErrorWrapper = IntPtr.Zero; }
            el.NetworkState = 3;
            scheduler.Post(() => DispatchEvent(el.Node, "error"));
            if (el.PendingPlay.Count > 0)
                RejectMediaPromises(el, "NotSupportedError", "The media could not be loaded.");
        }
    }

    private static IntPtr CallMediaSetLiveSeekableRange(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(thisObject) is not { } ms) return JSValueMakeUndefined(ctx);
        var start = count >= 1 ? JSValueToNumber(ctx, ReadArg(arguments, 0), out _) : 0;
        var end = count >= 2 ? JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : 0;
        if (ms.ReadyState != "open")
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "setLiveSeekableRange requires an open MediaSource.");
            return JSValueMakeUndefined(ctx);
        }
        if (start < 0 || start > end)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Invalid live seekable range.");
            return JSValueMakeUndefined(ctx);
        }
        ms.LiveSeekableRange = (start, end);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaClearLiveSeekableRange(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaSourceTargetOf(thisObject) is not { } ms) return JSValueMakeUndefined(ctx);
        if (ms.ReadyState != "open")
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "clearLiveSeekableRange requires an open MediaSource.");
            return JSValueMakeUndefined(ctx);
        }
        ms.LiveSeekableRange = null;
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaSourceAddListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(thisObject) is { } state)
            MediaListenAdd(state.Bindings, state.Events, ctx, ReadArgs(arguments, count));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaSourceRemoveListener(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(thisObject) is { } state)
            MediaListenRemove(state.Bindings, state.Events, ctx, ReadArgs(arguments, count));
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallMediaSourceDispatchEvent(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(thisObject) is { } state)
            return JSValueMakeBoolean(ctx, MediaDispatchCore(state.Bindings, state.Events, thisObject, ctx, ReadArgs(arguments, count)));
        return JSValueMakeBoolean(ctx, true);
    }

    // ---- MSE attach / detach (MSE 3.15.1-3.15.2) -----------------------------

    private void AttachMediaSource(MediaElementState st, int gen, MediaSourceState ms)
    {
        if (MediaStale(st, gen)) return;
        if (ms.ReadyState != "closed")
        {
            // MSE 3.15.1: attaching an already-open source fails the fetch.
            DedicatedMediaFailure(st);
            return;
        }
        ms.HasEverBeenAttached = true;
        ms.ReadyState = "open";
        st.AttachedSource = ms;
        scheduler.Post(() => { if (!MediaStale(st, gen)) FireMediaEvent(ms, "sourceopen"); });
        // Local-mode fetch: appends are the download (MSE 3.15.1). The
        // null backend never yields metadata: networkState stays LOADING,
        // readyState stays HAVE_NOTHING, pending play promises pend.
    }

    private void DetachMediaSource(MediaElementState st)
    {
        if (st.AttachedSource is not { } ms) return;
        DisposePlayback(st); // the session's bytes die with the source
        st.AttachedSource = null;
        ms.ReadyState = "closed"; // MSE 3.15.2 detach
        ms.Duration = double.NaN;
        foreach (var sb in ms.SourceBuffers.ToArray())
        {
            sb.Removed = true;
            sb.Updating = false;
        }
        ms.SourceBuffers.Clear();
        SyncSourceBuffersArray(ms);
        if (ms.SourceBuffersList is { } listState)
            scheduler.Post(() => FireMediaEventOnList(listState, "removesourcebuffer", JSValueMakeNull(context)));
        if (ms.ActiveList is { } activeState)
            scheduler.Post(() => FireMediaEventOnList(activeState, "removesourcebuffer", JSValueMakeNull(context)));
        scheduler.Post(() => FireMediaEvent(ms, "sourceclose"));
    }

    // ---- SourceBuffer (MSE 5) --------------------------------------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] SourceBufferValues() =>
    [
        ("mode", getSourceBufferMode, setSourceBufferMode, 0),
        ("updating", getSourceBufferUpdating, null, 0),
        ("buffered", getSourceBufferBuffered, null, 2),
        ("timestampOffset", getSourceBufferTimestampOffset, setSourceBufferTimestampOffset, 0),
        ("audioTracks", getSourceBufferAudioTracks, null, 2),
        ("videoTracks", getSourceBufferVideoTracks, null, 2),
        ("textTracks", getSourceBufferTextTracks, null, 2),
        ("appendWindowStart", getSourceBufferAppendWindowStart, setSourceBufferAppendWindowStart, 0),
        ("appendWindowEnd", getSourceBufferAppendWindowEnd, setSourceBufferAppendWindowEnd, 0),
        ("onupdatestart", getMediaHandler, setMediaHandler, 0),
        ("onupdate", getMediaHandler, setMediaHandler, 0),
        ("onupdateend", getMediaHandler, setMediaHandler, 0),
        ("onerror", getMediaHandler, setMediaHandler, 0),
        ("onabort", getMediaHandler, setMediaHandler, 0),
    ];

    private (string, CallAsFunctionCallback, uint)[] SourceBufferFunctions() =>
    [
        ("appendBuffer", callSourceBufferAppendBuffer, 0),
        ("abort", callSourceBufferAbort, 0),
        ("changeType", callSourceBufferChangeType, 0),
        ("remove", callSourceBufferRemove, 0),
        ("addEventListener", callMediaSourceAddListener, 0),
        ("removeEventListener", callMediaSourceRemoveListener, 0),
        ("dispatchEvent", callMediaSourceDispatchEvent, 0),
    ];

    private static readonly GetPropertyCallback getSourceBufferMode = GetSourceBufferMode;
    private static readonly SetPropertyCallback setSourceBufferMode = SetSourceBufferMode;
    private static readonly GetPropertyCallback getSourceBufferUpdating = GetSourceBufferUpdating;
    private static readonly GetPropertyCallback getSourceBufferBuffered = GetSourceBufferBuffered;
    private static readonly GetPropertyCallback getSourceBufferTimestampOffset = GetSourceBufferTimestampOffset;
    private static readonly SetPropertyCallback setSourceBufferTimestampOffset = SetSourceBufferTimestampOffset;
    private static readonly GetPropertyCallback getSourceBufferAudioTracks = GetSourceBufferAudioTracks;
    private static readonly GetPropertyCallback getSourceBufferVideoTracks = GetSourceBufferVideoTracks;
    private static readonly GetPropertyCallback getSourceBufferTextTracks = GetSourceBufferTextTracks;
    private static readonly GetPropertyCallback getSourceBufferAppendWindowStart = GetSourceBufferAppendWindowStart;
    private static readonly SetPropertyCallback setSourceBufferAppendWindowStart = SetSourceBufferAppendWindowStart;
    private static readonly GetPropertyCallback getSourceBufferAppendWindowEnd = GetSourceBufferAppendWindowEnd;
    private static readonly SetPropertyCallback setSourceBufferAppendWindowEnd = SetSourceBufferAppendWindowEnd;
    private static readonly CallAsFunctionCallback callSourceBufferAppendBuffer = CallSourceBufferAppendBuffer;
    private static readonly CallAsFunctionCallback callSourceBufferAbort = CallSourceBufferAbort;
    private static readonly CallAsFunctionCallback callSourceBufferChangeType = CallSourceBufferChangeType;
    private static readonly CallAsFunctionCallback callSourceBufferRemove = CallSourceBufferRemove;

    private static SourceBufferState? SourceBufferTargetOf(IntPtr obj) =>
        MediaStateOf(obj) as SourceBufferState;

    private static IntPtr GetSourceBufferMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SourceBufferTargetOf(obj) is { } sb ? MakeString(ctx, sb.Mode) : JSValueMakeUndefined(ctx);
    }

    private static bool SetSourceBufferMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(obj) is not { } sb) return false;
        var mode = ToManagedString(ctx, value) ?? "";
        if (mode is not ("segments" or "sequence"))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "SourceBuffer mode must be 'segments' or 'sequence'.");
            return true;
        }
        if (sb.Removed || sb.Parent.SourceBuffers.Contains(sb) == false)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return true;
        }
        if (sb.Updating)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "SourceBuffer mode cannot change while updating.");
            return true;
        }
        if (sb.Parent.ReadyState == "ended")
        {
            sb.Parent.ReadyState = "open";
            sb.Bindings.scheduler.Post(() => sb.Bindings.FireMediaEvent(sb.Parent, "sourceopen"));
        }
        sb.Mode = mode; // [[group start timestamp]] bookkeeping: no parser, no effect.
        return true;
    }

    private static IntPtr GetSourceBufferUpdating(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SourceBufferTargetOf(obj) is { } sb ? JSValueMakeBoolean(ctx, sb.Updating) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetSourceBufferBuffered(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(obj) is not { } sb) return JSValueMakeUndefined(ctx);
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return JSValueMakeUndefined(ctx);
        }
        // MSE 5.1: intersection of track ranges over one synthetic
        // track whose ranges are the appended byte extents (checklist D3).
        return sb.Bindings.MakeTimeRanges(sb.Ranges.Select(r => (r.Start, r.End)).ToList());
    }

    private static IntPtr GetSourceBufferTimestampOffset(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SourceBufferTargetOf(obj) is { } sb ? JSValueMakeNumber(ctx, sb.TimestampOffset) : JSValueMakeUndefined(ctx);
    }

    private static bool SetSourceBufferTimestampOffset(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(obj) is not { } sb) return false;
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return true;
        }
        if (sb.Updating)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "timestampOffset cannot change while updating.");
            return true;
        }
        if (sb.Parent.ReadyState == "ended")
        {
            sb.Parent.ReadyState = "open";
            sb.Bindings.scheduler.Post(() => sb.Bindings.FireMediaEvent(sb.Parent, "sourceopen"));
        }
        sb.TimestampOffset = JSValueToNumber(ctx, value, out _);
        return true;
    }

    private static IntPtr GetSourceBufferTrackList(IntPtr ctx, IntPtr obj, string iface, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(obj) is not { } sb) return JSValueMakeUndefined(ctx);
        return sb.Bindings.EmptyTrackList(sb, iface);
    }

    private static IntPtr GetSourceBufferAudioTracks(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetSourceBufferTrackList(ctx, obj, "AudioTrackList", out exception);
    private static IntPtr GetSourceBufferVideoTracks(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetSourceBufferTrackList(ctx, obj, "VideoTrackList", out exception);
    private static IntPtr GetSourceBufferTextTracks(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception) =>
        GetSourceBufferTrackList(ctx, obj, "TextTrackList", out exception);

    private IntPtr EmptyTrackList(SourceBufferState sb, string iface)
    {
        if (iface == "AudioTrackList")
        {
            if (sb.AudioTracksWrapper == IntPtr.Zero)
                sb.AudioTracksWrapper = MakeMediaList(iface, NewMediaListState(iface, source: sb), []);
            return sb.AudioTracksWrapper;
        }
        if (iface == "VideoTrackList")
        {
            if (sb.VideoTracksWrapper == IntPtr.Zero)
                sb.VideoTracksWrapper = MakeMediaList(iface, NewMediaListState(iface, source: sb), []);
            return sb.VideoTracksWrapper;
        }
        if (sb.TextTracksWrapper == IntPtr.Zero)
            sb.TextTracksWrapper = MakeMediaList(iface, NewMediaListState(iface, source: sb), []);
        return sb.TextTracksWrapper;
    }

    private static IntPtr GetSourceBufferAppendWindowStart(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SourceBufferTargetOf(obj) is { } sb ? JSValueMakeNumber(ctx, sb.AppendWindowStart) : JSValueMakeUndefined(ctx);
    }

    private static bool SetSourceBufferAppendWindowStart(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(obj) is not { } sb) return false;
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return true;
        }
        if (sb.Updating)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "appendWindowStart cannot change while updating.");
            return true;
        }
        var start = JSValueToNumber(ctx, value, out _);
        if (start < 0 || start >= sb.AppendWindowEnd)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Invalid appendWindowStart.");
            return true;
        }
        sb.AppendWindowStart = start;
        return true;
    }

    private static IntPtr GetSourceBufferAppendWindowEnd(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return SourceBufferTargetOf(obj) is { } sb ? JSValueMakeNumber(ctx, sb.AppendWindowEnd) : JSValueMakeUndefined(ctx);
    }

    private static bool SetSourceBufferAppendWindowEnd(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(obj) is not { } sb) return false;
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return true;
        }
        if (sb.Updating)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "appendWindowEnd cannot change while updating.");
            return true;
        }
        var end = JSValueToNumber(ctx, value, out _);
        if (double.IsNaN(end) || end <= sb.AppendWindowStart)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Invalid appendWindowEnd.");
            return true;
        }
        sb.AppendWindowEnd = end;
        return true;
    }

    private static IntPtr CallSourceBufferAppendBuffer(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(thisObject) is not { } sb) return JSValueMakeUndefined(ctx);
        if (count < 1 || !JSValueIsObject(ctx, ReadArg(arguments, 0)))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "appendBuffer requires a BufferSource.");
            return JSValueMakeUndefined(ctx);
        }
        // MSE 5.5.4 prepare-append (null-backend projection).
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Updating)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer is updating.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Bindings.AttachedElementOf(sb.Parent) is { } el && el.ErrorCode is not null)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The media element has an error.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Parent.ReadyState == "ended")
        {
            sb.Parent.ReadyState = "open";
            sb.Bindings.scheduler.Post(() => sb.Bindings.FireMediaEvent(sb.Parent, "sourceopen"));
        }
        var data = sb.Bindings.ReadBufferSource(ctx, ReadArg(arguments, 0));
        sb.AppendGeneration++;
        var appendGen = sb.AppendGeneration;
        sb.QueuedBytes = data;
        sb.AppendQueued = true;
        sb.Updating = true;
        sb.Bindings.scheduler.Post(() => { if (!sb.Bindings.disposed) sb.Bindings.FireMediaEvent(sb, "updatestart"); });
        // MSE 5.5.5 buffer-append (null-backend projection): the segment
        // parser loop is the future adapter's seam, so bytes land in the
        // surface store unparsed (decode-dependent branches skipped).
        sb.Bindings.scheduler.Post(() =>
        {
            if (sb.Bindings.disposed || appendGen != sb.AppendGeneration || !sb.AppendQueued) return;
            sb.AppendQueued = false;
            var start = sb.Ranges.Count > 0 ? sb.Ranges[^1].End : 0;
            var end = start + sb.QueuedBytes.Length;
            var fresh = sb.QueuedBytes;
            sb.QueuedBytes = [];
            sb.AppendedBytes = [.. sb.AppendedBytes, .. fresh];
            sb.Ranges.Clear();
            sb.Ranges.Add((0, end)); // normalized single extent (checklist D3)
            sb.Bindings.MaybeProveAppend(sb);
            sb.Updating = false;
            sb.Bindings.FireMediaEvent(sb, "update");
            sb.Bindings.FireMediaEvent(sb, "updateend");
        });
        return JSValueMakeUndefined(ctx);
    }

    private byte[] ReadBufferSource(IntPtr ctx, IntPtr value)
    {
        var kind = JSValueGetTypedArrayType(ctx, value);
        IntPtr ptr;
        long length;
        if (kind == 9)
        {
            ptr = JSObjectGetArrayBufferBytesPtr(ctx, value, out _);
            length = (long)JSObjectGetArrayBufferByteLength(ctx, value);
        }
        else
        {
            ptr = JSObjectGetTypedArrayBytesPtr(ctx, value, out _);
            length = (long)JSObjectGetTypedArrayByteLength(ctx, value);
        }
        if (ptr == IntPtr.Zero || length <= 0 || length > 256 * 1024 * 1024) return [];
        var data = new byte[length];
        Marshal.Copy(ptr, data, 0, (int)length);
        return data;
    }

    private static IntPtr CallSourceBufferAbort(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(thisObject) is not { } sb) return JSValueMakeUndefined(ctx);
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Parent.ReadyState != "open")
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "abort requires an open MediaSource.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Updating)
        {
            sb.AppendGeneration++;
            sb.AppendQueued = false;
            sb.Updating = false;
            sb.Bindings.scheduler.Post(() => sb.Bindings.FireMediaEvent(sb, "abort"));
            sb.Bindings.scheduler.Post(() => sb.Bindings.FireMediaEvent(sb, "updateend"));
        }
        sb.AppendWindowStart = 0; // reset parser state (MSE 5.2 steps 5-7)
        sb.AppendWindowEnd = double.PositiveInfinity;
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSourceBufferChangeType(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(thisObject) is not { } sb) return JSValueMakeUndefined(ctx);
        // Deferred (checklist 20): no type is validated in this slice, so
        // no type can be changed to; the parser owns this seam.
        exception = MakeNamedErrorStatic(ctx, "NotSupportedError", "changeType is not supported by the null backend.");
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallSourceBufferRemove(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (SourceBufferTargetOf(thisObject) is not { } sb) return JSValueMakeUndefined(ctx);
        var start = count >= 1 ? JSValueToNumber(ctx, ReadArg(arguments, 0), out _) : double.NaN;
        var end = count >= 2 ? JSValueToNumber(ctx, ReadArg(arguments, 1), out _) : double.NaN;
        if (sb.Removed || !sb.Parent.SourceBuffers.Contains(sb))
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer has been removed.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Updating)
        {
            exception = MakeNamedErrorStatic(ctx, "InvalidStateError", "The SourceBuffer is updating.");
            return JSValueMakeUndefined(ctx);
        }
        if (double.IsNaN(sb.Parent.Duration))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "remove requires a finite MediaSource duration.");
            return JSValueMakeUndefined(ctx);
        }
        if (double.IsNaN(start) || start < 0 || start > sb.Parent.Duration)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Invalid remove start.");
            return JSValueMakeUndefined(ctx);
        }
        if (double.IsNaN(end) || end <= start)
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "Invalid remove end.");
            return JSValueMakeUndefined(ctx);
        }
        if (sb.Parent.ReadyState == "ended")
        {
            sb.Parent.ReadyState = "open";
            sb.Bindings.scheduler.Post(() => sb.Bindings.FireMediaEvent(sb.Parent, "sourceopen"));
        }
        sb.AppendGeneration++;
        var removeGen = sb.AppendGeneration;
        sb.Updating = true;
        sb.Bindings.scheduler.Post(() => { if (!sb.Bindings.disposed) sb.Bindings.FireMediaEvent(sb, "updatestart"); });
        sb.Bindings.scheduler.Post(() =>
        {
            if (sb.Bindings.disposed || removeGen != sb.AppendGeneration) return;
            // Range removal over byte extents (no frames to remove).
            var kept = new List<(double Start, double End)>();
            foreach (var (rs, re) in sb.Ranges)
            {
                if (re <= start || rs >= end) { kept.Add((rs, re)); continue; }
                if (rs < start) kept.Add((rs, start));
                if (re > end) kept.Add((end, re));
            }
            sb.Ranges.Clear();
            sb.Ranges.AddRange(NormalizeRanges(kept));
            // The trimmed head may hold the container headers, so the
            // accumulated bytes no longer parse as a stream: restart
            // the time map (byte extents above keep checklist D3).
            sb.AppendedBytes = [];
            sb.AppendProof = null;
            sb.ProvenDuration = double.NaN;
            sb.ProvenWidth = 0; sb.ProvenHeight = 0;
            sb.Updating = false;
            sb.Bindings.FireMediaEvent(sb, "update");
            sb.Bindings.FireMediaEvent(sb, "updateend");
        });
        return JSValueMakeUndefined(ctx);
    }

    private static List<(double Start, double End)> NormalizeRanges(List<(double Start, double End)> ranges)
    {
        var ordered = ranges.Where(r => r.End > r.Start).OrderBy(r => r.Start).ToList();
        var merged = new List<(double Start, double End)>();
        foreach (var (s, e) in ordered)
        {
            if (merged.Count > 0 && s <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, e));
            else merged.Add((s, e));
        }
        return merged;
    }

    // ---- element track lists (WHATWG 4.8.11.10-11) ----------------------------

    private static IntPtr GetMediaAudioTracks(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Bindings.ElementAudioTracks(target.Bindings.GetOrCreateMediaState(target.Node));
    }

    private static IntPtr GetMediaVideoTracks(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Bindings.ElementVideoTracks(target.Bindings.GetOrCreateMediaState(target.Node));
    }

    private static IntPtr GetMediaTextTracks(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsMediaElement(target.Node)) return JSValueMakeUndefined(ctx);
        return target.Bindings.ElementTextTracks(target.Bindings.GetOrCreateMediaState(target.Node));
    }

    private IntPtr ElementAudioTracks(MediaElementState st)
    {
        if (st.AudioTracksWrapper == IntPtr.Zero)
            st.AudioTracksWrapper = MakeMediaList("AudioTrackList", NewMediaListState("AudioTrackList", element: st), []);
        return st.AudioTracksWrapper;
    }

    private IntPtr ElementVideoTracks(MediaElementState st)
    {
        if (st.VideoTracksWrapper == IntPtr.Zero)
            st.VideoTracksWrapper = MakeMediaList("VideoTrackList", NewMediaListState("VideoTrackList", element: st), []);
        return st.VideoTracksWrapper;
    }

    private IntPtr ElementTextTracks(MediaElementState st)
    {
        if (st.TextTracksWrapper == IntPtr.Zero)
        {
            var list = NewMediaListState("TextTrackList", element: st);
            st.TextTracksList = list;
            st.TextTracksWrapper = MakeMediaList("TextTrackList", list, st.TextTracks.Select(t => t.Wrapper).ToList());
        }
        return st.TextTracksWrapper;
    }

    private IntPtr AddMediaTextTrack(MediaElementState st, string kind, string label, string language)
    {
        var track = new TextTrackState(this)
        {
            Element = st,
            Kind = kind,
            Label = label,
            Language = language,
            Mode = "hidden", // 4.8.11.11.5: hidden on creation
        };
        st.TextTracks.Add(track);
        var wrapper = WrapMediaObject(mediaTextTrackClass, track);
        var cueList = NewMediaListState("TextTrackCueList", element: st);
        cueList.CueOwner = track;
        track.CuesWrapper = MakeMediaList("TextTrackCueList", cueList, []);
        var activeList = NewMediaListState("TextTrackCueList", element: st);
        activeList.CueOwner = track;
        track.ActiveCuesWrapper = MakeMediaList("TextTrackCueList", activeList, []);
        if (st.TextTracksWrapper != IntPtr.Zero && st.TextTracksList is { } list)
            SyncMediaListArray(list, st.TextTracks.Select(t => t.Wrapper).ToList());
        else ElementTextTracks(st);
        scheduler.Post(() =>
        {
            if (!disposed && st.TextTracksList is { } live) FireTrackEvent(live, "addtrack", track);
        });
        return wrapper;
    }

    // ---- TextTrack (WHATWG 4.8.11.11.5) ----------------------------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] TextTrackValues() =>
    [
        ("kind", getTextTrackKind, null, 0),
        ("label", getTextTrackLabel, null, 0),
        ("language", getTextTrackLanguage, null, 0),
        ("id", getTextTrackId, null, 0),
        ("inBandMetadataTrackDispatchType", getTextTrackInBand, null, 0),
        ("mode", getTextTrackMode, setTextTrackMode, 0),
        ("cues", getTextTrackCues, null, 2),
        ("activeCues", getTextTrackActiveCues, null, 2),
        ("oncuechange", getMediaHandler, setMediaHandler, 0),
    ];

    private (string, CallAsFunctionCallback, uint)[] TextTrackFunctions() =>
    [
        ("addCue", callTextTrackAddCue, 0),
        ("removeCue", callTextTrackRemoveCue, 0),
        ("addEventListener", callMediaSourceAddListener, 0),
        ("removeEventListener", callMediaSourceRemoveListener, 0),
        ("dispatchEvent", callMediaSourceDispatchEvent, 0),
    ];

    private static readonly GetPropertyCallback getTextTrackKind = GetTextTrackKind;
    private static readonly GetPropertyCallback getTextTrackLabel = GetTextTrackLabel;
    private static readonly GetPropertyCallback getTextTrackLanguage = GetTextTrackLanguage;
    private static readonly GetPropertyCallback getTextTrackId = GetTextTrackId;
    private static readonly GetPropertyCallback getTextTrackInBand = GetTextTrackInBand;
    private static readonly GetPropertyCallback getTextTrackMode = GetTextTrackMode;
    private static readonly SetPropertyCallback setTextTrackMode = SetTextTrackMode;
    private static readonly GetPropertyCallback getTextTrackCues = GetTextTrackCues;
    private static readonly GetPropertyCallback getTextTrackActiveCues = GetTextTrackActiveCues;
    private static readonly CallAsFunctionCallback callTextTrackAddCue = CallTextTrackAddCue;
    private static readonly CallAsFunctionCallback callTextTrackRemoveCue = CallTextTrackRemoveCue;

    private static TextTrackState? TextTrackTargetOf(IntPtr obj) =>
        MediaStateOf(obj) as TextTrackState;

    private static IntPtr GetTextTrackKind(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TextTrackTargetOf(obj) is { } t ? MakeString(ctx, t.Kind) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetTextTrackLabel(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TextTrackTargetOf(obj) is { } t ? MakeString(ctx, t.Label) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetTextTrackLanguage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TextTrackTargetOf(obj) is { } t ? MakeString(ctx, t.Language) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetTextTrackId(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TextTrackTargetOf(obj) is { } t ? MakeString(ctx, t.Id) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetTextTrackInBand(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TextTrackTargetOf(obj) is { } ? MakeString(ctx, "") : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetTextTrackMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TextTrackTargetOf(obj) is { } t ? MakeString(ctx, t.Mode) : JSValueMakeUndefined(ctx);
    }

    private static bool SetTextTrackMode(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (TextTrackTargetOf(obj) is not { } t) return false;
        var mode = ToManagedString(ctx, value) ?? "";
        if (mode is not ("disabled" or "hidden" or "showing"))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "TextTrack mode must be 'disabled', 'hidden', or 'showing'.");
            return true;
        }
        if (t.Mode != mode)
        {
            t.Mode = mode;
            if (t.Element?.TextTracksList is { } list)
                t.Bindings.scheduler.Post(() =>
                {
                    if (!t.Bindings.disposed) t.Bindings.FireMediaEventOnList(list, "change", t.Wrapper);
                });
        }
        return true;
    }

    private static IntPtr GetTextTrackCues(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (TextTrackTargetOf(obj) is not { } t) return JSValueMakeUndefined(ctx);
        if (t.Mode == "disabled") return JSValueMakeNull(ctx); // 4.8.11.11.5
        return t.CuesWrapper;
    }

    private static IntPtr GetTextTrackActiveCues(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (TextTrackTargetOf(obj) is not { } t) return JSValueMakeUndefined(ctx);
        if (t.Mode == "disabled") return JSValueMakeNull(ctx);
        // No media clock ticks behind the null backend: nothing is active.
        return t.ActiveCuesWrapper;
    }

    private static IntPtr CallTextTrackAddCue(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (TextTrackTargetOf(thisObject) is not { } t) return JSValueMakeUndefined(ctx);
        if (count < 1 || !JSValueIsObject(ctx, ReadArg(arguments, 0)))
        {
            exception = MakeNamedErrorStatic(ctx, "TypeError", "addCue requires a TextTrackCue.");
            return JSValueMakeUndefined(ctx);
        }
        var cue = ReadArg(arguments, 0);
        // Move between lists (4.8.11.11.5 addCue step 4): cues are opaque
        // objects tracked by the bindings (no VTTCue constructor shipped).
        t.Bindings.MoveMediaCue(cue, t);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr CallTextTrackRemoveCue(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (TextTrackTargetOf(thisObject) is not { } t) return JSValueMakeUndefined(ctx);
        if (count < 1 || !t.Cues.Contains(ReadArg(arguments, 0)))
        {
            exception = MakeNamedErrorStatic(ctx, "NotFoundError", "The cue is not in this track.");
            return JSValueMakeUndefined(ctx);
        }
        t.Bindings.RemoveMediaCue(t, ReadArg(arguments, 0));
        return JSValueMakeUndefined(ctx);
    }

    private void MoveMediaCue(IntPtr cue, TextTrackState owner)
    {
        foreach (var st in mediaStates.Values)
            foreach (var track in st.TextTracks)
                if (!ReferenceEquals(track, owner) && track.Cues.Remove(cue))
                    SyncCueArray(track);
        if (!owner.Cues.Contains(cue))
        {
            JSValueProtect(context, cue);
            mediaCues.Add(cue);
            owner.Cues.Add(cue);
            SyncCueArray(owner);
        }
    }

    private void RemoveMediaCue(TextTrackState owner, IntPtr cue)
    {
        if (owner.Cues.Remove(cue))
        {
            JSValueUnprotect(context, cue);
            mediaCues.Remove(cue);
            SyncCueArray(owner);
        }
    }

    private void SyncCueArray(TextTrackState track)
    {
        // The cue list array mirrors the track's cue handles.
        var array = track.CuesWrapper;
        if (array == IntPtr.Zero) return;
        for (var i = 0; i < track.Cues.Count; i++)
        {
            var name = JSStringCreateWithUTF8CString(i.ToString(CultureInfo.InvariantCulture));
            try { JSObjectSetProperty(context, array, name, track.Cues[i], 0, out _); }
            finally { JSStringRelease(name); }
        }
        SetProp(array, "length", JSValueMakeNumber(context, track.Cues.Count));
    }

    // ---- cue lists / TimeRanges / MediaError / TrackEvent ----------------------

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] TimeRangesValues() =>
    [
        ("length", getTimeRangesLength, null, 2),
    ];

    private (string, CallAsFunctionCallback, uint)[] TimeRangesFunctions() =>
    [
        ("start", callTimeRangesStart, 0),
        ("end", callTimeRangesEnd, 0),
    ];

    private static readonly GetPropertyCallback getTimeRangesLength = GetTimeRangesLength;
    private static readonly CallAsFunctionCallback callTimeRangesStart = CallTimeRangesStart;
    private static readonly CallAsFunctionCallback callTimeRangesEnd = CallTimeRangesEnd;

    private IntPtr MakeTimeRanges(List<(double Start, double End)> ranges)
    {
        var state = new TimeRangesState(this, NormalizeRanges(ranges));
        var obj = WrapMediaObject(timeRangesClass, state);
        return obj;
    }

    private static IntPtr GetTimeRangesLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaStateOf(obj) is TimeRangesState s ? JSValueMakeNumber(ctx, s.Ranges.Count) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr TimeRangesBound(IntPtr ctx, IntPtr obj, IntPtr[] args, bool start, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(obj) is not TimeRangesState s || args.Length < 1)
            return JSValueMakeUndefined(ctx);
        var index = (int)JSValueToNumber(ctx, args[0], out _);
        if (index < 0 || index >= s.Ranges.Count)
        {
            exception = MakeNamedErrorStatic(ctx, "IndexSizeError", "TimeRanges index out of range.");
            return JSValueMakeUndefined(ctx);
        }
        return JSValueMakeNumber(ctx, start ? s.Ranges[index].Start : s.Ranges[index].End);
    }

    private static IntPtr CallTimeRangesStart(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TimeRangesBound(ctx, thisObject, ReadArgs(arguments, count), start: true, out exception);
    }

    private static IntPtr CallTimeRangesEnd(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return TimeRangesBound(ctx, thisObject, ReadArgs(arguments, count), start: false, out exception);
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] MediaErrorValues() =>
    [
        ("code", getMediaErrorCode, null, 2),
        ("message", getMediaErrorMessage, null, 2),
    ];

    private static readonly GetPropertyCallback getMediaErrorCode = GetMediaErrorCode;
    private static readonly GetPropertyCallback getMediaErrorMessage = GetMediaErrorMessage;

    private IntPtr MakeMediaError(int code)
    {
        var state = new MediaErrorState(this, code);
        return WrapMediaObject(mediaErrorClass, state);
    }

    private static IntPtr GetMediaErrorCode(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaStateOf(obj) is MediaErrorState s ? JSValueMakeNumber(ctx, s.Code) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetMediaErrorMessage(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        if (MediaStateOf(obj) is not MediaErrorState s) return JSValueMakeUndefined(ctx);
        return MakeString(ctx, s.Code switch
        {
            1 => "The fetching process for the media resource was aborted by the user agent at the user's request.",
            2 => "A network error caused the media download to fail.",
            3 => "An error occurred in decoding the media resource.",
            4 => "The media resource is not supported.",
            _ => "",
        });
    }

    private (string, GetPropertyCallback?, SetPropertyCallback?, uint)[] TrackEventValues() =>
    [
        ("type", getTrackEventType, null, 2),
        ("track", getTrackEventTrack, null, 2),
    ];

    private static readonly GetPropertyCallback getTrackEventType = GetTrackEventType;
    private static readonly GetPropertyCallback getTrackEventTrack = GetTrackEventTrack;

    private static IntPtr GetTrackEventType(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaStateOf(obj) is TrackEventState s ? MakeString(ctx, s.Type) : JSValueMakeUndefined(ctx);
    }

    private static IntPtr GetTrackEventTrack(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return MediaStateOf(obj) is TrackEventState s && s.Track is { } t ? t.Wrapper : JSValueMakeNull(ctx);
    }

    // ---- media host-function dispatch ------------------------------------------

    private IntPtr MediaHostDispatch(IntPtr ctx, HostFunction host, IntPtr thisObject, IntPtr[] args)
    {
        return host.Name switch
        {
            "mediaConstructElement" => ConstructMediaElementFromHost(ctx, args),
            "mediaConstructSource" => ConstructMediaSourceFromHost(ctx, args),
            "mediaConstructTrackEvent" => ConstructTrackEventFromHost(ctx, args),
            "mediaConstructAudio" => ConstructAudioFromHost(ctx, args),
            "mediaIsTypeSupported" => MediaIsTypeSupportedValue(ctx, args),
            "mediaAddEventListener" when host.State is MediaListState list => AddListenerOnList(list, ctx, args),
            "mediaRemoveEventListener" when host.State is MediaListState list => RemoveListenerOnList(list, ctx, args),
            "mediaDispatchEvent" when host.State is MediaListState list => DispatchOnList(list, ctx, args),
            "mediaListItem" when host.State is MediaListState list => ListItemOnList(list, ctx, args),
            "mediaCueItem" => CueItemOnArray(ctx, thisObject, args),
            "mediaCueGetById" => CueGetByIdOnArray(ctx, thisObject, args),
            "mediaGetTrackById" when host.State is MediaListState list => GetTrackByIdOnList(list, ctx, args),
            "mediaHandlerGet" when host.State is MediaHandlerRef href => GetHandlerOnList(href, ctx),
            "mediaHandlerSet" when host.State is MediaHandlerRef href => SetHandlerOnList(href, ctx, args),
            _ => JSValueMakeUndefined(ctx),
        };
    }

    private IntPtr MediaIsTypeSupportedValue(IntPtr ctx, IntPtr[] args)
    {
        // MSE 3.12: derived from the backend; false for every input here.
        var type = args.Length >= 1 ? ToManagedString(ctx, args[0]) ?? "" : "";
        return JSValueMakeBoolean(ctx, mediaBackend.IsTypeSupported(type));
    }

    private static IntPtr ListItemOnList(MediaListState list, IntPtr ctx, IntPtr[] args)
    {
        if (args.Length < 1) return JSValueMakeUndefined(ctx);
        var index = (int)JSValueToNumber(ctx, args[0], out _);
        if (index < 0) return JSValueMakeUndefined(ctx);
        var value = JSObjectGetPropertyAtIndex(ctx, list.Wrapper, (uint)index, out _);
        return value == IntPtr.Zero ? JSValueMakeUndefined(ctx) : value;
    }

    private static IntPtr CueItemOnArray(IntPtr ctx, IntPtr thisObject, IntPtr[] args)
    {
        if (args.Length < 1 || !JSValueIsObject(ctx, thisObject)) return JSValueMakeUndefined(ctx);
        var index = (int)JSValueToNumber(ctx, args[0], out _);
        if (index < 0) return JSValueMakeUndefined(ctx);
        var value = JSObjectGetPropertyAtIndex(ctx, thisObject, (uint)index, out _);
        return value == IntPtr.Zero ? JSValueMakeUndefined(ctx) : value;
    }

    private static IntPtr CueGetByIdOnArray(IntPtr ctx, IntPtr thisObject, IntPtr[] args)
    {
        // Opaque cues: identifier read from the cue's id property.
        if (args.Length < 1 || !JSValueIsObject(ctx, thisObject)) return JSValueMakeNull(ctx);
        var id = ToManagedString(ctx, args[0]) ?? "";
        if (string.IsNullOrEmpty(id)) return JSValueMakeNull(ctx);
        var length = (int)JSValueToNumber(ctx, GetNamedProp(ctx, thisObject, "length"), out _);
        for (uint i = 0; i < length; i++)
        {
            var cue = JSObjectGetPropertyAtIndex(ctx, thisObject, i, out _);
            if (cue == IntPtr.Zero || !JSValueIsObject(ctx, cue)) continue;
            var cueId = GetNamedProp(ctx, cue, "id");
            if (!JSValueIsUndefined(ctx, cueId) && JSValueIsString(ctx, cueId) &&
                ToManagedString(ctx, cueId) == id)
                return cue;
        }
        return JSValueMakeNull(ctx);
    }

    private static IntPtr AddListenerOnList(MediaListState list, IntPtr ctx, IntPtr[] args)
    {
        MediaListenAdd(list.Bindings, list.Events, ctx, args);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr RemoveListenerOnList(MediaListState list, IntPtr ctx, IntPtr[] args)
    {
        MediaListenRemove(list.Bindings, list.Events, ctx, args);
        return JSValueMakeUndefined(ctx);
    }

    private static IntPtr DispatchOnList(MediaListState list, IntPtr ctx, IntPtr[] args)
    {
        return JSValueMakeBoolean(ctx, MediaDispatchCore(list.Bindings, list.Events, list.Wrapper, ctx, args));
    }

    private static IntPtr GetTrackByIdOnList(MediaListState list, IntPtr ctx, IntPtr[] args)
    {
        if (args.Length >= 1)
        {
            var id = ToManagedString(ctx, args[0]) ?? "";
            if (!string.IsNullOrEmpty(id))
                foreach (var track in list.Tracks)
                    if (track.Wrapper != IntPtr.Zero && track.Id == id) return track.Wrapper;
        }
        return JSValueMakeNull(ctx);
    }

    private IntPtr GetHandlerOnList(MediaHandlerRef href, IntPtr ctx)
    {
        var raw = href.Name;
        var type = raw.StartsWith("on", StringComparison.Ordinal) ? raw[2..] : raw;
        return href.State.Events.OnSlots.TryGetValue(type, out var fn) && fn != IntPtr.Zero
            ? fn : JSValueMakeUndefined(ctx);
    }

    private IntPtr SetHandlerOnList(MediaHandlerRef href, IntPtr ctx, IntPtr[] args)
    {
        var raw = href.Name;
        var type = raw.StartsWith("on", StringComparison.Ordinal) ? raw[2..] : raw;
        var value = args.Length >= 1 ? args[0] : JSValueMakeUndefined(ctx);
        if (href.State.Events.OnSlots.TryGetValue(type, out var old) && old != IntPtr.Zero)
        {
            JSValueUnprotect(ctx, old);
            href.State.Events.OnSlots.Remove(type);
        }
        if (JSObjectIsFunction(ctx, value))
        {
            JSValueProtect(ctx, value);
            href.State.Events.OnSlots[type] = value;
        }
        return JSValueMakeUndefined(ctx);
    }

}


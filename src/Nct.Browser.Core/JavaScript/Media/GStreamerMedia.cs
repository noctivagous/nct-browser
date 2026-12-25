// Tranche 1 — GStreamer adapter.
//
// Slice 1: lifecycle (explicit native preload, init, version),
// opt-in selection, empty capability set.
// Slice 2: shipping-path decode proof + per-format flips for MP4
// (H.264 + AAC). Slice 3: same for WebM (VP9 + Opus). Capability
// answers derive from LIVE element presence (registry lookup);
// the Checks decode proof on known fixture bytes validates that
// presence means what we claim.

using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Nct.Browser.Core.JavaScript;

/// <summary>Selects the media backend. Default is the null backend;
/// `NCT_MEDIA_BACKEND=gstreamer` opts into GStreamer when available,
/// otherwise falls back to null (never throws).</summary>
public static class MediaBackendFactory
{
    public static IMediaPipelineBackend Create()
    {
        var want = Environment.GetEnvironmentVariable("NCT_MEDIA_BACKEND");
        if (string.Equals(want, "gstreamer", StringComparison.OrdinalIgnoreCase)
            && GStreamerMediaBackend.IsAvailable)
            return new GStreamerMediaBackend();
        return new NullMediaBackend();
    }
}

/// <summary>Result of a shipping-path decode probe over container bytes.</summary>
public sealed record MediaDecodeProof(
    bool VideoFound, int Width, int Height, int VideoFrames,
    bool AudioFound, int AudioRate, int AudioChannels, long AudioSamples,
    double DurationSeconds);

/// <summary>GStreamer-backed codec pipeline (Tranche 1).</summary>
public sealed class GStreamerMediaBackend : IMediaPipelineBackend
{
    public string Name => "gstreamer";

    public IMediaPlaybackSession? OpenPlayback(byte[] data, double durationSeconds, bool hasVideo, bool hasAudio, int frameWidth, int frameHeight)
    {
        // Single source of truth: the append-time proof (duration and
        // branch presence) is passed in, never re-probed — two probes
        // of the same bytes can disagree by milliseconds, which wedges
        // end-of-stream detection. Video keeps its paced clock branch
        // (fakesink sync=true) and tees decoded frames to an RGBA
        // appsink for presentation (slice C). Audio renders through
        // the OS sink (slice D) with a volume element.
        if (durationSeconds <= 0 || (!hasVideo && !hasAudio)) return null;
        var container = Sniff(data);
        if (container is null || !Pipes.TryGetValue(container, out var p)) return null;
        var audioSink = AudioOutSink();
        string desc = $"appsrc name=src ! {p.demux} name=d "
            + (hasVideo ? PlayVideoBranch(p.video) + " " : "")
            + (hasAudio ? PlayAudioBranch(p.audio, audioSink) + " " : "");
        return GstPlaybackSession.Open(data, desc, durationSeconds, audioSink, hasVideo ? frameWidth : 0, hasVideo ? frameHeight : 0);
    }

    private static string PlayVideoBranch(string decodeBranch)
    {
        // Clock branch untouched (paced fakesink, the adapter clock);
        // frames tee off post-decode to an RGBA appsink. Newest-only
        // (max-buffers + drop) so a paused element never grows the
        // queue; the resume takes the current frame.
        const string marker = " ! videoconvert ! video/x-raw,format=I420 ! appsink name=vsink sync=false";
        if (!decodeBranch.EndsWith(marker, StringComparison.Ordinal))
            return decodeBranch.Replace("appsink", "fakesink").Replace("sync=false", "sync=true");
        var head = decodeBranch[..^marker.Length];
        return head + " ! videoconvert ! tee name=vt ! queue ! fakesink name=vsink sync=true"
            + " vt. ! queue ! videoconvert ! video/x-raw,format=RGBA ! appsink name=vframe sync=false";
    }

    private static string PlayAudioBranch(string decodeBranch, string sink)
    {
        // OS audio path (slice D): decode -> convert -> resample ->
        // volume -> hardware sink. The fakesink form keeps pipeline
        // shape (and the position query) where no device plays.
        const string suffix = " ! audioconvert ! audio/x-raw,format=F32LE ! appsink name=asink sync=false";
        var head = decodeBranch.EndsWith(suffix, StringComparison.Ordinal)
            ? decodeBranch[..^suffix.Length]
            : decodeBranch;
        var tail = sink == "wasapisink"
            ? "! audioconvert ! audioresample ! volume name=vol ! wasapisink name=asink"
            : "! audioconvert ! audioresample ! fakesink name=asink sync=true";
        return head + " " + tail;
    }

    // Whether the OS audio sink plays on this machine, probed once:
    // a short tone through the real sink must reach PLAYING. Silent
    // render is still presentation (the clock runs at rate); a
    // machine with no device keeps the fakesink shape instead.
    private static readonly Lazy<bool> audioOutOk = new(() =>
    {
        if (!IsAvailable) return false;
        try
        {
            IntPtr err = IntPtr.Zero;
            var pipe = GstNative.gst_parse_launch(
                "audiotestsrc wave=sine freq=440 num-buffers=10 ! audioconvert ! audioresample ! wasapisink", ref err);
            if (pipe == IntPtr.Zero) return false;
            try
            {
                GstNative.gst_element_set_state(pipe, 4 /* PLAYING */);
                var rc = GstNative.gst_element_get_state(pipe, out int st, out _, 2_000_000_000);
                return rc == 1 /* SUCCESS */ && st == 4 /* PLAYING */;
            }
            finally
            {
                GstNative.gst_element_set_state(pipe, 1 /* NULL */);
                GstNative.gst_object_unref(pipe);
            }
        }
        catch { return false; }
    }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

    private static string AudioOutSink()
    {
        try { return audioOutOk.Value ? "wasapisink" : "fakesink"; }
        catch { return "fakesink"; }
    }

    private static readonly Lazy<State> init = new(Init);
    public static bool IsAvailable => init.Value.Ok;
    public static string Version => init.Value.Version;

    // Codec families proven per container by rig decode + live element presence.
    private static readonly Dictionary<string, string[]> Families = new(StringComparer.Ordinal)
    {
        ["avc1"] = ["avdec_h264", "d3d12h264dec", "openh264dec"],
        ["mp4a"] = ["avdec_aac", "faad"],
        ["vp9"] = ["avdec_vp9", "vp9dec", "d3d12vp9dec"],
        ["vp09"] = ["avdec_vp9", "vp9dec", "d3d12vp9dec"],
        ["opus"] = ["opusdec"],
    };
    private static readonly Dictionary<string, string> Demuxers = new(StringComparer.Ordinal)
    {
        ["video/mp4"] = "qtdemux",
        ["video/webm"] = "matroskademux",
    };

    public string CanPlayType(string mimeType) =>
        IsSupportedType(mimeType) ? "maybe" : "";

    public bool IsTypeSupported(string mimeType) => IsSupportedType(mimeType);

    public IMediaPipeline OpenPipeline(string mimeType) => new NullMediaPipeline();

    /// <summary>Pushes container bytes through parsebin/decodebin in-process
    /// and reports what decoded. Never throws; null means unproven.</summary>
    public MediaDecodeProof? ProbeContainer(byte[] data)
    {
        if (!IsAvailable || data is null || data.Length == 0) return null;
        try { return Probe(data); }
        catch { return null; }
    }

    internal static string Norm(string s) => s.Trim().ToLowerInvariant();

    private static bool IsSupportedType(string? mimeType)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(mimeType)) return false;
        var parts = mimeType.Split(';', 2);
        if (!Demuxers.TryGetValue(Norm(parts[0]), out var demuxer)) return false;
        if (!init.Value.Has(demuxer)) return false;
        if (parts.Length < 2) return true; // bare container: demuxable
        var m = Regex.Match(parts[1], @"codecs\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase);
        if (!m.Success) return true;
        var codecs = m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (codecs.Length == 0) return true;
        foreach (var c in codecs)
        {
            var family = Norm(c).Split('.')[0];
            if (!Families.TryGetValue(family, out var elements)) return false;
            if (!elements.Any(init.Value.Has)) return false;
        }
        return true;
    }

    private sealed class State
    {
        public bool Ok;
        public string Version = "";
        private HashSet<string>? features;
        public bool Has(string feature) => features?.Contains(feature) == true;
        public void SetFeatures(HashSet<string> f) => features = f;
    }

    private static State Init()
    {
        var st = new State();
        try
        {
            var root = Environment.GetEnvironmentVariable("GSTREAMER_1_0_ROOT_MSVC_X86_64");
            var bin = string.IsNullOrEmpty(root)
                ? @"C:\Program Files\gstreamer\1.0\msvc_x86_64\bin"
                : System.IO.Path.Combine(root, "bin");
            string[] head = ["intl-8.dll", "pcre2-8-0.dll", "ffi-7.dll",
                "glib-2.0-0.dll", "gmodule-2.0-0.dll", "gobject-2.0-0.dll",
                "gio-2.0-0.dll"];
            foreach (var lib in head)
                if (!NativeLibrary.TryLoad(System.IO.Path.Combine(bin, lib), out _))
                    return st;
            // Fixpoint preload of the whole bin closure (gst libs and
            // third-party codec libs alike) so plugin DLL imports resolve
            // to already-loaded modules (no PATH dependence). Skips are
            // tolerated; the required set below is enforced.
            var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool progress;
            do
            {
                progress = false;
                foreach (var path in System.IO.Directory.EnumerateFiles(bin, "*.dll"))
                {
                    var name = System.IO.Path.GetFileName(path);
                    if (loaded.Contains(name)) continue;
                    try
                    {
                        if (NativeLibrary.TryLoad(path, out _)) { loaded.Add(name); progress = true; }
                    }
                    catch { /* retry next pass; persistent failures skipped */ }
                }
            } while (progress);
            foreach (var need in new[] { "gstreamer-1.0-0.dll", "gstbase-1.0-0.dll", "gstapp-1.0-0.dll", "gstaudio-1.0-0.dll", "gstvideo-1.0-0.dll" })
                if (!loaded.Contains(need))
                    return st;
            int argc = 0; IntPtr argv = IntPtr.Zero;
            GstNative.gst_init(ref argc, ref argv);
            GstNative.gst_version(out uint major, out uint minor, out uint micro, out _);
            st.Version = $"{major}.{minor}.{micro}";
            var reg = GstNative.gst_registry_get();
            var found = new HashSet<string>(StringComparer.Ordinal);
            var wanted = new HashSet<string>(Demuxers.Values, StringComparer.Ordinal);
            foreach (var set in Families.Values) foreach (var e in set) wanted.Add(e);
            foreach (var name in wanted)
            {
                var f = GstNative.gst_registry_lookup_feature(reg, name);
                if (f != IntPtr.Zero) { found.Add(name); GstNative.gst_object_unref(f); }
            }
            st.SetFeatures(found);
            // Product policy (Tranche 1): software decode only. The probe
            // pins avdec_*/faad explicitly (named demuxer pads), so no
            // GPU decoder can enter the path. Tranche 2 may revisit with
            // measurements (GPU sink vs download then convert).
            st.Ok = true;
            return st;
        }
        catch { return st; }
    }

    // Branch fragments per container: pinned software decoders only.
    // Deterministic, no autoplug lottery.
    private static readonly Dictionary<string, (string demux, string video, string audio)> Pipes =
        new(StringComparer.Ordinal)
        {
            ["video/mp4"] = ("qtdemux",
                "d.video_0 ! queue ! h264parse ! avdec_h264 ! videoconvert ! video/x-raw,format=I420 ! appsink name=vsink sync=false",
                "d.audio_0 ! queue ! aacparse ! avdec_aac ! audioconvert ! audio/x-raw,format=F32LE ! appsink name=asink sync=false"),
            ["video/webm"] = ("matroskademux",
                "d.video_0 ! queue ! vp9parse ! avdec_vp9 ! videoconvert ! video/x-raw,format=I420 ! appsink name=vsink sync=false",
                "d.audio_0 ! queue ! opusparse ! opusdec ! audioconvert ! audio/x-raw,format=F32LE ! appsink name=asink sync=false"),
        };

    private static MediaDecodeProof? Probe(byte[] data)
    {
        // Two phases. Detect: expose demuxer pads on a throwaway
        // pipeline (unlinked branches never preroll, so a fixed
        // two-branch decode pipeline would starve PLAYING on
        // single-stream files). Decode: build only present branches,
        // so every appsink terminates via real EOS.
        var container = Sniff(data);
        if (container is null || !Pipes.TryGetValue(container, out var p)) return null;
        var (hasVideo, hasAudio) = DetectStreams(data, p.demux);
        if (!hasVideo && !hasAudio) return null;
        string desc = $"appsrc name=src ! {p.demux} name=d "
            + (hasVideo ? p.video + " " : "")
            + (hasAudio ? p.audio + " " : "");
        IntPtr err = IntPtr.Zero;
        var pipe = GstNative.gst_parse_launch(desc, ref err);
        if (pipe == IntPtr.Zero) return null;
        try
        {
            var asrc = GstNative.gst_bin_get_by_name(pipe, "src");
            var vsink = hasVideo ? GstNative.gst_bin_get_by_name(pipe, "vsink") : IntPtr.Zero;
            var asink = hasAudio ? GstNative.gst_bin_get_by_name(pipe, "asink") : IntPtr.Zero;
            try
            {
                if (asrc == IntPtr.Zero) return null;
                GstNative.gst_element_set_state(pipe, 4 /* PLAYING */);
                PushAll(asrc, data);
                GstNative.gst_app_src_end_of_stream(asrc);
                var (vframes, vcaps) = hasVideo ? Pull(vsink) : (0, "");
                var (aframes, acaps) = hasAudio ? Pull(asink) : (0, "");
                double dur = 0;
                if (GstNative.gst_element_query_duration(pipe, 3 /* TIME */, out long ns) && ns > 0)
                    dur = ns / 1e9;
                if (vframes == 0 && aframes == 0) return null;
                return new MediaDecodeProof(
                    vframes > 0, Dim(vcaps, "width"), Dim(vcaps, "height"), vframes,
                    aframes > 0, Dim(acaps, "rate"), Dim(acaps, "channels"), aframes, dur);
            }
            finally
            {
                GstNative.gst_object_unref(asrc);
                if (vsink != IntPtr.Zero) GstNative.gst_object_unref(vsink);
                if (asink != IntPtr.Zero) GstNative.gst_object_unref(asink);
                GstNative.gst_element_set_state(pipe, 1 /* NULL */);
            }
        }
        finally
        {
            GstNative.gst_object_unref(pipe);
        }
    }

    private static void PushAll(IntPtr asrc, byte[] data)
    {
        int off = 0;
        while (off < data.Length)
        {
            int n = Math.Min(65536, data.Length - off);
            var buf = GstNative.gst_buffer_new_allocate(IntPtr.Zero, (UIntPtr)n, IntPtr.Zero);
            var seg = new byte[n];
            Buffer.BlockCopy(data, off, seg, 0, n);
            GstNative.gst_buffer_fill(buf, UIntPtr.Zero, seg, (UIntPtr)n);
            if (GstNative.gst_app_src_push_buffer(asrc, buf) != 0) return;
            off += n;
        }
    }

    private static (bool video, bool audio) DetectStreams(byte[] data, string demux)
    {
        IntPtr err = IntPtr.Zero;
        var pipe = GstNative.gst_parse_launch($"appsrc name=src ! {demux} name=d fakesink name=fs sync=false", ref err);
        if (pipe == IntPtr.Zero) return (false, false);
        try
        {
            var asrc = GstNative.gst_bin_get_by_name(pipe, "src");
            var d = GstNative.gst_bin_get_by_name(pipe, "d");
            try
            {
                if (asrc == IntPtr.Zero || d == IntPtr.Zero) return (false, false);
                GstNative.gst_element_set_state(pipe, 4 /* PLAYING */);
                PushAll(asrc, data);
                GstNative.gst_app_src_end_of_stream(asrc);
                bool v = false, a = false;
                for (int i = 0; i < 10 && !(v && a); i++)
                {
                    if (!v) v = TakePad(d, "video_0");
                    if (!a) a = TakePad(d, "audio_0");
                    if (!(v && a)) Thread.Sleep(100);
                }
                return (v, a);
            }
            finally
            {
                GstNative.gst_object_unref(asrc);
                GstNative.gst_object_unref(d);
                GstNative.gst_element_set_state(pipe, 1 /* NULL */);
            }
        }
        finally
        {
            GstNative.gst_object_unref(pipe);
        }
    }

    private static (int frames, string caps) Pull(IntPtr sink)
    {
        int frames = 0; string caps = "";
        var t0 = DateTime.UtcNow;
        while ((DateTime.UtcNow - t0).TotalSeconds < 60)
        {
            var s = GstNative.gst_app_sink_try_pull_sample(sink, 5 * GstNative.SECOND);
            if (s == IntPtr.Zero) break;
            frames++;
            if (caps == "")
            {
                var sc = GstNative.gst_sample_get_caps(s);
                if (sc != IntPtr.Zero)
                {
                    var str = GstNative.gst_caps_to_string(sc);
                    if (str != IntPtr.Zero)
                        caps = Marshal.PtrToStringAnsi(str) ?? "";
                }
                if (caps == "")
                {
                    var c = GstNative.gst_app_sink_get_caps(sink);
                    if (c != IntPtr.Zero)
                    {
                        var str2 = GstNative.gst_caps_to_string(c);
                        if (str2 != IntPtr.Zero)
                            caps = Marshal.PtrToStringAnsi(str2) ?? "";
                        GstNative.gst_mini_object_unref(c);
                    }
                }
            }
            GstNative.gst_mini_object_unref(s);
        }
        return (frames, caps);
    }

    private static bool TakePad(IntPtr elem, string name)
    {
        var pad = GstNative.gst_element_get_static_pad(elem, name);
        if (pad == IntPtr.Zero) return false;
        GstNative.gst_object_unref(pad);
        return true;
    }

    private static string? Sniff(byte[] data)
    {
        if (data.Length > 12 && data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3)
            return "video/webm"; // EBML head
        if (data.Length > 12 && data[4] == (byte)'f' && data[5] == (byte)'t' && data[6] == (byte)'y' && data[7] == (byte)'p')
            return "video/mp4"; // ISO BMFF box
        return null;
    }

    private static int Dim(string caps, string field)
    {
        var m = Regex.Match(caps, field + @"=\(int\)(\d+)");
        return m.Success && int.TryParse(m.Groups[1].Value, out var v) ? v : 0;
    }
}

internal static class GstNative
{
    public const ulong SECOND = 1_000_000_000;

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern void gst_init(ref int argc, ref IntPtr argv);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern void gst_version(out uint major, out uint minor, out uint micro, out uint nano);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_registry_get();

    [DllImport("gstreamer-1.0-0.dll", CharSet = CharSet.Ansi)]
    internal static extern IntPtr gst_registry_lookup_feature(IntPtr registry, string name);

    [DllImport("gstreamer-1.0-0.dll", CharSet = CharSet.Ansi)]
    internal static extern IntPtr gst_parse_launch(string desc, ref IntPtr error);

    [DllImport("gstreamer-1.0-0.dll", CharSet = CharSet.Ansi)]
    internal static extern IntPtr gst_bin_get_by_name(IntPtr bin, string name);

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_bin_add(IntPtr bin, IntPtr element);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern int gst_element_set_state(IntPtr elem, int state);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_element_get_bus(IntPtr elem);

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_element_query_duration(IntPtr elem, int format, out long duration);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern void gst_mini_object_unref(IntPtr obj);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern void gst_object_unref(IntPtr obj);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_buffer_new_allocate(IntPtr allocator, UIntPtr size, IntPtr parms);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern UIntPtr gst_buffer_fill(IntPtr buffer, UIntPtr offset, byte[] src, UIntPtr size);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_caps_to_string(IntPtr caps);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_sample_get_caps(IntPtr sample);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern IntPtr gst_app_src_push_buffer(IntPtr src, IntPtr buffer);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern int gst_app_src_end_of_stream(IntPtr src);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern IntPtr gst_app_sink_try_pull_sample(IntPtr sink, ulong timeout);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern int gst_app_sink_is_eos(IntPtr sink);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern IntPtr gst_app_sink_get_caps(IntPtr sink);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern void gst_app_sink_set_max_buffers(IntPtr sink, uint max);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern void gst_app_sink_set_drop(IntPtr sink, [MarshalAs(UnmanagedType.Bool)] bool drop);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_sample_get_buffer(IntPtr sample);

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_buffer_map(IntPtr buffer, ref GstMapInfo info, int flags);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern void gst_buffer_unmap(IntPtr buffer, ref GstMapInfo info);

    [DllImport("gobject-2.0-0.dll", CharSet = CharSet.Ansi, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void g_object_set(IntPtr obj, string name, __arglist);

    [StructLayout(LayoutKind.Sequential)]
    internal struct GstMapInfo
    {
        internal IntPtr memory;
        internal int flags;
        internal IntPtr data;
        internal UIntPtr size;
        internal UIntPtr maxsize;
    }

    [DllImport("gstreamer-1.0-0.dll", CharSet = CharSet.Ansi)]
    internal static extern IntPtr gst_element_get_static_pad(IntPtr elem, string name);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_event_new_eos();

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_element_send_event(IntPtr elem, IntPtr evt);

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_element_query_position(IntPtr elem, int format, out long position);

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_element_seek(IntPtr elem, double rate, int format, int flags, int startType, long start, int stopType, long stop);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern int gst_element_get_state(IntPtr elem, out int state, out int pending, ulong timeout);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern void gst_app_src_set_stream_type(IntPtr src, int streamType);

    [DllImport("gstapp-1.0-0.dll")]
    internal static extern void gst_app_src_set_size(IntPtr src, long size);

    [DllImport("gobject-2.0-0.dll", CharSet = CharSet.Ansi)]
    internal static extern ulong g_signal_connect_data(IntPtr instance, string signal, IntPtr handler, IntPtr userData, IntPtr destroyData, int connectFlags);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate bool SeekDataHandler(IntPtr src, ulong offset, IntPtr userData);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void NeedDataHandler(IntPtr src, uint length, IntPtr userData);
}

/// <summary>Live playback session (Tranche 2 slice A): a paced
/// decode pipeline over proven container bytes. Branches end in
/// realtime fakesinks (sync=true), so the pipeline paces itself to
/// timestamps with no pull plumbing; PositionSeconds is the
/// pipeline position query — the adapter's real clock. Frame
/// presentation swaps the sinks (slice C).</summary>
public sealed class GstPlaybackSession : IMediaPlaybackSession
{
    private IntPtr pipe;
    private IntPtr vsink;
    private IntPtr asink;
    private IntPtr vframe; // RGBA appsink (slice C), else zero
    private IntPtr vol; // volume element (slice D), else zero
    internal IntPtr demux;
    private bool disposed;
    // Kept alive for the pipeline lifetime: the pull callbacks.
    private GstNative.SeekDataHandler? seekHandler;
    private GstNative.NeedDataHandler? needHandler;
    private readonly object pullLock = new();
    private long pullOffset; // next byte the demux wants
    private bool eosSent; // EOS delivered once the demux asks past EOF
    private int frameWidth; // expected RGBA frame size, else 0
    private int frameHeight;

    private GstPlaybackSession(IntPtr pipe) => this.pipe = pipe;

    public double DurationSeconds { get; private set; }

    public string AudioSink { get; private set; } = "";

    private static double QueryClock(IntPtr h)
    {
        if (h == IntPtr.Zero) return -1;
        return GstNative.gst_element_query_position(h, 3 /* TIME */, out long ns) && ns >= 0
            ? ns / 1e9 : -1;
    }

    public double VideoPositionSeconds => disposed || pipe == IntPtr.Zero ? -1 : QueryClock(vsink);

    public double AudioPositionSeconds => disposed || pipe == IntPtr.Zero ? -1 : QueryClock(asink);

    public double PositionSeconds
    {
        get
        {
            if (disposed || pipe == IntPtr.Zero) return -1;
            // Per-sink queries: bin-level aggregation can refuse while
            // paused even though every sink answers. Take the max.
            double best = -1;
            var trace = Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1";
            // Sinks only: the demux answers its parse frontier (reads
            // ahead of consumption), not the presentation position.
            foreach (var (name, h) in new[] { ("vsink", vsink), ("asink", asink) })
            {
                if (h == IntPtr.Zero) continue;
                var ok = GstNative.gst_element_query_position(h, 3 /* TIME */, out long ns);
                if (trace) Console.Error.WriteLine($"[sess] {name} query ok={ok} ns={ns}");
                if (ok && ns >= 0 && ns / 1e9 > best) best = ns / 1e9;
            }
            return best;
        }
    }

    /// <summary>Take the newest decoded RGBA frame, if the appsink
    /// holds one. Non-blocking; each pull hands out a new frame
    /// (the queue is newest-only), so every success is presentable.
    /// Identity comes from the destructive pull itself: the appsink
    /// never hands out the same buffer twice.</summary>
    public bool TryTakeVideoFrame(out byte[] rgba, out int width, out int height)
    {
        rgba = [];
        width = 0;
        height = 0;
        if (disposed || pipe == IntPtr.Zero || vframe == IntPtr.Zero)
        {
            if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
                Console.Error.WriteLine($"[frame] no sink (disposed={disposed} pipe={pipe:X} vframe={vframe:X})");
            return false;
        }
        var sample = GstNative.gst_app_sink_try_pull_sample(vframe, 0);
        if (sample == IntPtr.Zero)
        {
            if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
                Console.Error.WriteLine($"[frame] pull empty eos={GstNative.gst_app_sink_is_eos(vframe)}");
        }
        if (sample == IntPtr.Zero)
        {
            if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
                Console.Error.WriteLine("[frame] pull empty");
            return false;
        }
        try
        {
            var buffer = GstNative.gst_sample_get_buffer(sample);
            if (buffer == IntPtr.Zero)
            {
                if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
                    Console.Error.WriteLine($"[frame] sample {sample:X} has no buffer");
                return false;
            }
            var info = new GstNative.GstMapInfo();
            if (!GstNative.gst_buffer_map(buffer, ref info, 1 /* READ */))
            {
                if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
                    Console.Error.WriteLine($"[frame] map failed (buffer={buffer:X})");
                return false;
            }
            try
            {
                var size = (long)info.size;
                // RGBA system memory has no row padding: the frame is
                // exactly w*h*4. Anything else is a negotiation miss —
                // never hand out a mis-strided frame.
                if (frameWidth <= 0 || frameHeight <= 0 || size != 4L * frameWidth * frameHeight)
                {
                    if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
                        Console.Error.WriteLine($"[frame] size miss ({size} vs {frameWidth}x{frameHeight})");
                    return false;
                }
                rgba = new byte[size];
                System.Runtime.InteropServices.Marshal.Copy(info.data, rgba, 0, (int)size);
                width = frameWidth;
                height = frameHeight;
                return true;
            }
            finally { GstNative.gst_buffer_unmap(buffer, ref info); }
        }
        finally { GstNative.gst_mini_object_unref(sample); }
    }

    /// <summary>Route element volume/mute into the audio branch.
    /// No-op without a volume element (fakesink audio).</summary>
    public void SetVolume(double volume, bool muted)
    {
        if (disposed || pipe == IntPtr.Zero || vol == IntPtr.Zero) return;
        try
        {
            var v = Math.Clamp(double.IsNaN(volume) ? 1 : volume, 0, 1);
            GstNative.g_object_set(vol, "volume", __arglist(v, IntPtr.Zero));
            GstNative.g_object_set(vol, "mute", __arglist(muted ? 1 : 0, IntPtr.Zero));
        }
        catch { /* a failed set leaves the previous level in force */ }
    }

    public void SetPaused(bool paused)
    {
        if (disposed || pipe == IntPtr.Zero) return;
        var rc = GstNative.gst_element_set_state(pipe, paused ? 3 /* PAUSED */ : 4 /* PLAYING */);
        GstNative.gst_element_get_state(pipe, out int st, out int pend, 0);
        if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
            Console.Error.WriteLine($"[sess] set {(paused ? "PAUSED" : "PLAYING")} rc={rc} state={st} pending={pend} pipe={pipe:X}");
    }

    public bool Seek(double seconds, double rate)
    {
        if (disposed || pipe == IntPtr.Zero) return false;
        if (double.IsNaN(seconds) || rate == 0) return false;
        // A flush seek starts a new downstream segment: the demux will
        // re-read to EOF, so a fresh EOS may follow. Upstream re-reads
        // (index hops) never reset this — only real flushes do.
        lock (pullLock) eosSent = false;
        long ns = Math.Max(0, (long)(seconds * 1e9));
        // A flush seek always intends flow (resume, element seek,
        // re-rate, loop, replay): unpark a pipe the endgame parked
        // first, so the seek lands on a PLAYING pipe and flow resumes.
        // No-op when already playing. Pausing never parks (the element
        // freezes the snapshot; the pipeline runs on or idles at EOS).
        GstNative.gst_element_set_state(pipe, 4 /* PLAYING */);
        // FLUSH|ACCURATE, SET..NONE: reposition (and re-rate) the paced flow.
        var ok = GstNative.gst_element_seek(pipe, rate, 3 /* TIME */, 1 | 2, 1 /* SET */, ns, 0 /* NONE */, -1);
        if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
        {
            GstNative.gst_element_get_state(pipe, out int st, out int pend, 0);
            Console.Error.WriteLine($"[sess] seek({seconds}, {rate}) rc={ok} state={st} pending={pend} pipe={pipe:X}");
        }
        return ok;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (vsink != IntPtr.Zero) { GstNative.gst_object_unref(vsink); vsink = IntPtr.Zero; }
        if (asink != IntPtr.Zero) { GstNative.gst_object_unref(asink); asink = IntPtr.Zero; }
        if (vframe != IntPtr.Zero) { GstNative.gst_object_unref(vframe); vframe = IntPtr.Zero; }
        if (vol != IntPtr.Zero) { GstNative.gst_object_unref(vol); vol = IntPtr.Zero; }
        if (demux != IntPtr.Zero) { GstNative.gst_object_unref(demux); demux = IntPtr.Zero; }
        if (pipe != IntPtr.Zero)
        {
            GstNative.gst_element_set_state(pipe, 1 /* NULL */);
            GstNative.gst_object_unref(pipe);
            pipe = IntPtr.Zero;
        }
    }

    internal static GstPlaybackSession? Open(byte[] data, string desc, double duration, string audioSink, int frameWidth = 0, int frameHeight = 0)
    {
        IntPtr err = IntPtr.Zero;
        var pipe = GstNative.gst_parse_launch(desc, ref err);
        if (pipe == IntPtr.Zero) return null;
        var session = new GstPlaybackSession(pipe)
        {
            DurationSeconds = duration,
            AudioSink = string.IsNullOrEmpty(audioSink) ? "fakesink" : audioSink,
            frameWidth = frameWidth,
            frameHeight = frameHeight,
        };
        try
        {
            session.vsink = GstNative.gst_bin_get_by_name(pipe, "vsink");
            session.asink = GstNative.gst_bin_get_by_name(pipe, "asink");
            session.vframe = GstNative.gst_bin_get_by_name(pipe, "vframe");
            session.vol = GstNative.gst_bin_get_by_name(pipe, "vol");
            session.demux = GstNative.gst_bin_get_by_name(pipe, "d");
            if (session.vframe != IntPtr.Zero)
            {
                // Newest-only frame queue (slice C): a paused element
                // never grows it; the resume takes the current frame.
                GstNative.gst_app_sink_set_max_buffers(session.vframe, 3);
                GstNative.gst_app_sink_set_drop(session.vframe, true);
            }
            if (Environment.GetEnvironmentVariable("NCT_GST_TRACE") == "1")
            {
                foreach (var h in new[] { ("pipe", pipe), ("vsink", session.vsink), ("asink", session.asink), ("demux", session.demux) })
                {
                    var ok = GstNative.gst_element_query_position(h.Item2, 3, out long ns);
                    Console.Error.WriteLine($"[sess] preplay {h.Item1} ok={ok} ns={ns}");
                }
            }
            var asrc = GstNative.gst_bin_get_by_name(pipe, "src");
            if (asrc == IntPtr.Zero) { session.Dispose(); return null; }
            try
            {
                // Seekable appsrc: the demux repositions by byte offset
                // (index lookups), served straight from memory. Without
                // this every flush seek is rejected (push-mode default).
                GstNative.gst_app_src_set_stream_type(asrc, 1 /* SEEKABLE */);
                GstNative.gst_app_src_set_size(asrc, data.Length);
                // Pull model: the demux reads on demand (initial headers,
                // post-seek repositioning, post-pause re-pull). Pushing
                // everything upfront starves any re-pull after the queue
                // drains (pause wedged the pipeline exactly this way);
                // serving every need-data from the recorded offset cannot
                // run dry. seek-data only repositions (pushing inside it
                // races the flush).
                session.seekHandler = (_, offset, _) =>
                {
                    lock (session.pullLock)
                    {
                        session.pullOffset = offset > (ulong)data.Length ? data.Length : (long)offset;
                    }
                    return true;
                };
                session.needHandler = (src, _, _) =>
                {
                    long o;
                    lock (session.pullLock) o = session.pullOffset;
                    try
                    {
                        // EOS only once, and only when the demux asks at
                        // or past EOF: during preroll the demux hops
                        // (index lookups) and a serve run can reach EOF
                        // long before the stream is consumed. An early
                        // EOS followed by more buffers poisons adapters
                        // that terminate on EOS (the appsink stops
                        // pulling); asking past EOF means the demux has
                        // truly consumed to the end.
                        if (o >= data.Length)
                        {
                            lock (session.pullLock)
                            {
                                if (!session.eosSent)
                                {
                                    session.eosSent = true;
                                    GstNative.gst_app_src_end_of_stream(src);
                                }
                            }
                            return;
                        }
                        while (o < data.Length)
                        {
                            int n = (int)Math.Min(65536, data.Length - o);
                            var buf = GstNative.gst_buffer_new_allocate(IntPtr.Zero, (UIntPtr)n, IntPtr.Zero);
                            var seg = new byte[n];
                            Buffer.BlockCopy(data, (int)o, seg, 0, n);
                            GstNative.gst_buffer_fill(buf, UIntPtr.Zero, seg, (UIntPtr)n);
                            if (GstNative.gst_app_src_push_buffer(src, buf) != 0) return;
                            o += n;
                            lock (session.pullLock) session.pullOffset = o;
                            if (n == 65536) break; // one quantum per signal; more follows
                        }
                    }
                    catch { }
                };
                GstNative.g_signal_connect_data(asrc, "seek-data",
                    Marshal.GetFunctionPointerForDelegate(session.seekHandler),
                    IntPtr.Zero, IntPtr.Zero, 0);
                GstNative.g_signal_connect_data(asrc, "need-data",
                    Marshal.GetFunctionPointerForDelegate(session.needHandler),
                    IntPtr.Zero, IntPtr.Zero, 0);
                GstNative.gst_element_set_state(pipe, 4 /* PLAYING */);
                // No upfront push: the pull callbacks above serve every
                // read (initial, seeks, re-pulls). Pushing here would
                // race the demux's pull-mode probing at startup.
            }
            finally { GstNative.gst_object_unref(asrc); }
        }
        catch { session.Dispose(); return null; }
        return session;
    }
}

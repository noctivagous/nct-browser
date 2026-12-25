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

    [DllImport("gstreamer-1.0-0.dll", CharSet = CharSet.Ansi)]
    internal static extern IntPtr gst_element_get_static_pad(IntPtr elem, string name);

    [DllImport("gstreamer-1.0-0.dll")]
    internal static extern IntPtr gst_event_new_eos();

    [DllImport("gstreamer-1.0-0.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool gst_element_send_event(IntPtr elem, IntPtr evt);
}

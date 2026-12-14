using System.Runtime.InteropServices;

namespace Nct.Browser.Core.Lexbor;

/// <summary>Managed side of the production streaming import session
/// (Stage 4 Step 3, nct_stream_* in nctlexbor.dll). The driver feeds
/// decoded bytes in boundary-preserving segments, the native parser
/// records script boundaries synchronously during each feed, and the
/// managed side snapshots the live native tree for mirror
/// synchronization. No native pointer escapes except through the
/// session handle, which must be disposed.</summary>
public sealed class LexborStreamingParser
{
    private const string Lib = "nctlexbor";

    private static readonly Lazy<bool> available = new(() =>
        NativeLibrary.TryLoad(Lib, typeof(LexborStreamingParser).Assembly, null, out _));
    public static bool IsAvailable => available.Value;

    /// <summary>Decode raw import bytes exactly as the one-shot path
    /// does, for drivers that feed a session themselves.</summary>
    public static byte[] DecodeInput(ReadOnlyMemory<byte> bytes, string? encodingOverride) =>
        LexborHtmlParser.Prepare(bytes, encodingOverride);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int ScriptCallback(IntPtr ctx, UIntPtr node);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NodeCallback(IntPtr ctx, UIntPtr id, UIntPtr parent, int kind, IntPtr name, IntPtr text, int ns);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int AttrCallback(IntPtr ctx, UIntPtr id, IntPtr name, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ChangeCallback(IntPtr ctx, int kind, UIntPtr node, UIntPtr parent, UIntPtr reference,
        int nodeKind, int ns, IntPtr name, UIntPtr nameLength, IntPtr value, UIntPtr valueLength);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr nct_stream_begin(ScriptCallback cb, IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void nct_stream_dispose(IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_finish(IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_feed(IntPtr handle, byte[] data, UIntPtr length);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_snapshot(IntPtr handle, NodeCallback node, AttrCallback attr, IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_journal_enable(IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_journal_drain(IntPtr handle, ChangeCallback change, IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_journal_disable(IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_compat_mode(IntPtr handle);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_live_sessions();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern int nct_stream_live_documents();

    public sealed record SnapshotNode(ulong Id, ulong Parent, int Kind, string Name, string Text, int Ns, List<(string Name, string Value)> Attrs);
    public enum StreamChangeKind { Insert = 1, Remove = 2, Attributes = 3, Text = 4, Destroy = 5, Create = 6, AttributeRemove = 7 }
    /// <summary>A parser-side dirty identity captured during Feed. Insert
    /// and Remove include the affected parent and next-sibling reference;
    /// Attributes and AttributeRemove carry an opaque attribute identity in
    /// Reference; Text identifies the changed node. Create and Destroy
    /// report instrumented lifecycle operations; a template fragment's
    /// Create names its host as parent. Coverage is not yet proven complete.
    /// Ids are opaque, can be reused, and must not be dereferenced after
    /// native nodes are removed. Name and value bytes are copied during tree
    /// construction so they remain valid even when a native node is freed.</summary>
    public readonly record struct StreamChange(StreamChangeKind Kind, ulong Node, ulong Parent, ulong Reference,
        int NodeKind, int Namespace, byte[] Name, byte[] Value);

    public sealed class Session : IDisposable
    {
        private readonly ScriptCallback callback;
        private readonly List<ulong> recorded = [];
        private IntPtr handle;
        private bool disposed;

        public Session()
        {
            if (!IsAvailable)
                throw new NotSupportedException("The Lexbor native library (nctlexbor.dll) is not present in this build.");
            callback = OnScript;
            handle = nct_stream_begin(callback, IntPtr.Zero);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Lexbor streaming session failed to begin.");
        }

        private int OnScript(IntPtr ctx, UIntPtr node)
        {
            recorded.Add(node.ToUInt64());
            return 0;
        }

        /// <summary>Boundary node ids recorded since the last drain,
        /// in feed order.</summary>
        public IReadOnlyList<ulong> Recorded => recorded;

        public void ClearRecorded() => recorded.Clear();

        /// <summary>Enable the experimental feed journal before the first
        /// feed. A full snapshot is still required after Finish.</summary>
        public void EnableJournal()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int rc = nct_stream_journal_enable(handle);
            if (rc != 0) throw new InvalidOperationException($"Lexbor streaming journal could not be enabled (native code {rc}).");
        }

        /// <summary>Drain buffered parser changes after a feed. No managed
        /// change callback executes while native tree construction runs.</summary>
        public List<StreamChange> DrainJournal()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var changes = new List<StreamChange>();
            Exception? callbackError = null;
            static byte[] CopyBytes(IntPtr pointer, UIntPtr length)
            {
                int count = checked((int)length.ToUInt64());
                if (count == 0) return [];
                if (pointer == IntPtr.Zero) throw new InvalidOperationException("Native journal payload is missing.");
                var bytes = new byte[count];
                Marshal.Copy(pointer, bytes, 0, count);
                return bytes;
            }
            ChangeCallback onChange = (ctx, kind, node, parent, reference, nodeKind, ns, name, nameLength, value, valueLength) =>
            {
                try
                {
                    changes.Add(new StreamChange((StreamChangeKind)kind, node.ToUInt64(), parent.ToUInt64(), reference.ToUInt64(),
                        nodeKind, ns, CopyBytes(name, nameLength), CopyBytes(value, valueLength)));
                    return 0;
                }
                catch (Exception ex) { callbackError = ex; return 1; }
            };
            int rc = nct_stream_journal_drain(handle, onChange, IntPtr.Zero);
            GC.KeepAlive(onChange);
            if (callbackError is not null) throw new InvalidOperationException("Lexbor streaming journal callback failed; the batch was retained.", callbackError);
            if (rc != 0) throw new InvalidOperationException($"Lexbor streaming journal drain failed (native code {rc}).");
            return changes;
        }

        /// <summary>Stop collecting a feed journal after abandoning delta
        /// reconciliation. A started session cannot re-enable it.</summary>
        public void DisableJournal()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int rc = nct_stream_journal_disable(handle);
            if (rc != 0) throw new InvalidOperationException($"Lexbor streaming journal could not be disabled (native code {rc}).");
        }

        public void Feed(byte[] data, int offset, int length)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(data);
            if (offset < 0 || length < 0 || offset + length > data.Length) throw new ArgumentOutOfRangeException();
            byte[] slice;
            if (offset == 0 && length == data.Length) slice = data;
            else { slice = new byte[length]; Array.Copy(data, offset, slice, 0, length); }
            int rc = nct_stream_feed(handle, slice, (UIntPtr)length);
            if (rc != 0) throw new InvalidOperationException($"Lexbor streaming feed failed (native code {rc}).");
        }

        public List<SnapshotNode> Snapshot()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var nodes = new Dictionary<ulong, SnapshotNode>();
            NodeCallback onNode = (ctx, id, parent, kind, name, text, ns) =>
            {
                ulong key = id.ToUInt64();
                if (!nodes.TryGetValue(key, out var existing))
                {
                    existing = new SnapshotNode(key, parent.ToUInt64(), kind,
                        Marshal.PtrToStringUTF8(name) ?? "", Marshal.PtrToStringUTF8(text) ?? "", ns, []);
                    nodes[key] = existing;
                }
                return 0;
            };
            AttrCallback onAttr = (ctx, id, name, value) =>
            {
                if (nodes.TryGetValue(id.ToUInt64(), out var n))
                    n.Attrs.Add((Marshal.PtrToStringUTF8(name) ?? "", Marshal.PtrToStringUTF8(value) ?? ""));
                return 0;
            };
            int rc = nct_stream_snapshot(handle, onNode, onAttr, IntPtr.Zero);
            GC.KeepAlive(onNode);
            GC.KeepAlive(onAttr);
            if (rc != 0) throw new InvalidOperationException($"Lexbor streaming snapshot failed (native code {rc}).");
            return [.. nodes.Values];
        }

        public int CompatMode()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int rc = nct_stream_compat_mode(handle);
            if (rc < 0) throw new InvalidOperationException("Lexbor streaming compat query failed.");
            return rc;
        }

        public void Finish()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int rc = nct_stream_finish(handle);
            if (rc != 0) throw new InvalidOperationException($"Lexbor streaming finish failed (native code {rc}).");
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (handle != IntPtr.Zero) { nct_stream_dispose(handle); handle = IntPtr.Zero; }
            GC.KeepAlive(callback);
        }
    }

    public static int LiveSessions() => nct_stream_live_sessions();
    public static int LiveDocuments() => nct_stream_live_documents();

    /// <summary>Boundary-preserving segmentation (Phase 0(2) decision):
    /// no segment contains a complete script end except at its end, so a
    /// feed never submits bytes past an unhandled script boundary. False
    /// positives only add a harmless extra pause. Operates on decoded
    /// bytes; ASCII case-insensitive.</summary>
    public static List<(int Offset, int Length)> SplitSegments(byte[] bytes, int cap = 65536)
    {
        var segments = new List<(int, int)>();
        int start = 0;
        int i = 0;
        while (i < bytes.Length)
        {
            if (IsScriptEndAt(bytes, i))
            {
                int end = i;
                while (end < bytes.Length && bytes[end] != (byte)'>') end++;
                if (end < bytes.Length) end++;
                segments.Add((start, end - start));
                start = end;
                i = end;
                continue;
            }
            if (i - start >= cap)
            {
                segments.Add((start, i - start));
                start = i;
                continue;
            }
            i++;
        }
        if (start < bytes.Length) segments.Add((start, bytes.Length - start));
        return segments;
    }

    private static ReadOnlySpan<byte> ScriptEnd => "</script"u8;

    private static bool IsScriptEndAt(byte[] bytes, int i)
    {
        if (i + ScriptEnd.Length > bytes.Length) return false;
        for (int k = 0; k < ScriptEnd.Length; k++)
        {
            byte b = bytes[i + k];
            if (b >= (byte)'A' && b <= (byte)'Z') b = (byte)(b + 32);
            if (b != ScriptEnd[k]) return false;
        }
        return true;
    }
}

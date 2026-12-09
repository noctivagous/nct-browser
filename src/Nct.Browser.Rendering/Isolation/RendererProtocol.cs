// Renderer IPC contract (process-isolation slice, Phase 2).
//
// Decided by docs/process-isolation-design.md: messages are data, never
// handles or delegates; length-prefixed frames; a versioned schema; either
// side rejects unknown versions by refusing the connection, not by guessing.
// This file is the schema. Both ends (RendererHost, IsolatedPageView)
// speak exactly this and nothing else.
//
// Transport: two simplex named pipes. The shell creates both servers and
// passes their names on the renderer command line; the renderer connects
// as client. Pipe "cmd" carries shell->renderer command frames; pipe "evt"
// carries renderer->shell event frames. The first frame on each pipe is a
// hello carrying the schema version; a version mismatch closes the pipe.
//
// Ownership note: layout, script, and paint stay renderer-local, so the
// script-thread fence (EnsureComplete) never crosses this contract.

using System.Text.Json;

namespace Nct.Browser.Rendering.Isolation;

/// <summary>Schema version. Bump on any breaking change; both ends
/// refuse the connection on mismatch.</summary>
public static class RendererProtocol
{
    public const int Version = 1;
}

/// <summary>Length-prefixed framing: 4-byte little-endian length,
/// then UTF-8 JSON. Max frame 256 MB (a full-surface PNG fits
/// comfortably; anything larger is a bug).</summary>
public static class IpcFraming
{
    public const int MaxFrameBytes = 256 * 1024 * 1024;

    public static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken cancellationToken = default)
    {
        if (payload.Length > MaxFrameBytes) throw new InvalidOperationException($"frame too large: {payload.Length}");
        var len = BitConverter.GetBytes(payload.Length);
        await stream.WriteAsync(len, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<byte[]> ReadFrameAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var lenBuf = new byte[4];
        await ReadExactAsync(stream, lenBuf, cancellationToken);
        var len = BitConverter.ToInt32(lenBuf, 0);
        if (len < 0 || len > MaxFrameBytes) throw new InvalidOperationException($"bad frame length: {len}");
        var buf = new byte[len];
        await ReadExactAsync(stream, buf, cancellationToken);
        return buf;
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buf, CancellationToken cancellationToken)
    {
        var off = 0;
        while (off < buf.Length)
        {
            var n = await stream.ReadAsync(buf.AsMemory(off), cancellationToken);
            if (n == 0) throw new EndOfStreamException("pipe closed mid-frame");
            off += n;
        }
    }

    public static byte[] Encode<T>(T message) => JsonSerializer.SerializeToUtf8Bytes(message);
    public static T Decode<T>(byte[] frame) => JsonSerializer.Deserialize<T>(frame)
        ?? throw new InvalidOperationException($"empty {typeof(T).Name} frame");
}

/// <summary>Shell -&gt; renderer. Every command carries the schema
/// version and a shell-chosen sequence number; the renderer's
/// reply echoes the sequence.</summary>
public sealed class RendererCommand
{
    public int V { get; set; } = RendererProtocol.Version;
    public long Seq { get; set; }
    public string Type { get; set; } = "";
    public JsonElement Payload { get; set; }
}

/// <summary>Renderer -&gt; shell.</summary>
public sealed class RendererEvent
{
    public int V { get; set; } = RendererProtocol.Version;
    public long Seq { get; set; }
    public string Type { get; set; } = "";
    public JsonElement Payload { get; set; }
}

// Command payloads (shell -> renderer).

public sealed class NavigatePayload
{
    public string Url { get; set; } = "";
    public string Initiator { get; set; } = "user"; // user | script
    public double ViewportW { get; set; } = 1024;
    public double ViewportH { get; set; } = 768;
    public string[] Grants { get; set; } = ["network"];
    // Fixture stub routes: URL -> canned response. Null in production;
    // the renderer then uses its real (checked) transport.
    public Dictionary<string, StubRoute>? Stubs { get; set; }
}

public sealed class StubRoute
{
    public string ContentType { get; set; } = "text/html";
    public string? Charset { get; set; } = "utf-8";
    public string BodyB64 { get; set; } = "";
}

public sealed class PumpPayload { public int MaxTasks { get; set; } = 64; }
public sealed class ClickPayload { public double X { get; set; } public double Y { get; set; } }
public sealed class KeyPayload { public string Key { get; set; } = ""; }
public sealed class RelayoutPayload { public double W { get; set; } public double H { get; set; } }
public sealed class EvalPayload { public string Script { get; set; } = ""; }
public sealed class GetFramePngPayload { public double W { get; set; } = 1024; }

// Event payloads (renderer -> shell).

public sealed class AckPayload { public bool Ok { get; set; } public string? Error { get; set; } }
public sealed class NavigatedPayload
{
    public string[] Diags { get; set; } = [];
    public string Uri { get; set; } = "";
    public string? Error { get; set; }
}
public sealed class ScriptsRanPayload { public string[] Diags { get; set; } = []; }
public sealed class PumpedPayload { public int Count { get; set; } }
public sealed class ClickedPayload { public bool Handled { get; set; } }
public sealed class KeyedPayload { public bool Handled { get; set; } }
public sealed class LayoutDonePayload { public double ContentW { get; set; } public double ContentH { get; set; } }
public sealed class EvalResultPayload { public string? Value { get; set; } }
public sealed class FramePayload
{
    public string Mmf { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public int Stride { get; set; }
    public int Generation { get; set; }
}
public sealed class FramePngPayload { public string PngB64 { get; set; } = ""; }
public sealed class ScriptNavRequestPayload { public string Url { get; set; } = ""; }

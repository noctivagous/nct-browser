// IsolatedPageView: the shell side of the renderer boundary. Spawns one
// renderer process, owns its pipes and its job object, and exposes the
// slice's round trip (navigate / script / paint / input) as awaitable
// calls. Killing the renderer never takes the shell down: the shell keeps
// the last published URL and can respawn and reload (RSP-18's escape in
// its minimal form).
//
// This is product code for the opt-in slice (flag NCT_RENDERER_PROCESS),
// not a test helper. The default in-process path is untouched: nothing
// here is referenced unless the flag is on.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace Nct.Browser.Rendering.Isolation;

public sealed class IsolatedPageView : IDisposable
{
    private readonly string hostExePath;
    private readonly string pipeBase = "nct-renderer-" + Guid.NewGuid().ToString("N");
    private NamedPipeServerStream? cmdPipe;
    private NamedPipeServerStream? evtPipe;
    private Process? process;
    private Task? readerTask;
    private readonly CancellationTokenSource lifetime = new();
    private long seq;
    private readonly ConcurrentDictionary<long, PendingReply> pending = new();
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private string? lastUrl;
    private bool disposed;

    private sealed record PendingReply(string Type, TaskCompletionSource<JsonElement> Tcs);

    public event Action<Process>? Exited;
    public event Action<string>? ScriptNavigationRequested;

    public IsolatedPageView(string hostExePath) => this.hostExePath = hostExePath;

    public bool IsRunning => process is { HasExited: false };

    public string? LastUrl => lastUrl;

    /// <summary>Spawns the renderer and completes the hello exchange.
    /// Throws on schema-version mismatch (refuse, don't guess).</summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        cmdPipe = new NamedPipeServerStream(pipeBase + "-cmd", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        evtPipe = new NamedPipeServerStream(pipeBase + "-evt", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = hostExePath,
                Arguments = $"--cmdPipe {pipeBase}-cmd --evtPipe {pipeBase}-evt",
                UseShellExecute = false,
                RedirectStandardError = true,
                CreateNoWindow = true,
            },
            EnableRaisingEvents = true,
        };
        var stderr = new StringBuilderSink();
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.Append(e.Data); };
        process.Exited += (_, _) => Exited?.Invoke(process);
        if (!process.Start()) throw new InvalidOperationException("renderer did not start");
        process.BeginErrorReadLine();
        RendererJob.Assign(process);
        await cmdPipe.WaitForConnectionAsync(cancellationToken);
        await evtPipe.WaitForConnectionAsync(cancellationToken);
        // Hello exchange on both pipes.
        await IpcFraming.WriteFrameAsync(cmdPipe, IpcFraming.Encode(new RendererCommand { Seq = 0, Type = "hello", Payload = JsonDocument.Parse("{\"v\":1}").RootElement }), cancellationToken);
        var hello = IpcFraming.Decode<RendererEvent>(await IpcFraming.ReadFrameAsync(evtPipe, cancellationToken));
        if (hello.Type != "hello" || hello.V != RendererProtocol.Version)
            throw new InvalidOperationException($"renderer schema mismatch (got v{hello.V}, want v{RendererProtocol.Version})");
        readerTask = ReadLoopAsync(lifetime.Token);
    }

    public async Task<NavigatedPayload> NavigateAsync(string url, string initiator, double viewportW, double viewportH, string[] grants, Dictionary<string, StubRoute>? stubs, CancellationToken cancellationToken = default)
    {
        lastUrl = url;
        var el = await CommandAsync("navigate",
            JsonDocument.Parse(JsonSerializer.Serialize(new NavigatePayload
            {
                Url = url, Initiator = initiator, ViewportW = viewportW, ViewportH = viewportH,
                Grants = grants, Stubs = stubs
            })).RootElement, "navigated", cancellationToken);
        return el.Deserialize<NavigatedPayload>()!;
    }

    public async Task<string[]> RunScriptsAsync(CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("runScripts", JsonDocument.Parse("{}").RootElement, "scriptsRan", cancellationToken);
        return el.Deserialize<ScriptsRanPayload>()!.Diags;
    }

    public async Task<int> PumpAsync(int maxTasks = 64, CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("pump", JsonDocument.Parse(JsonSerializer.Serialize(new PumpPayload { MaxTasks = maxTasks })).RootElement, "pumped", cancellationToken);
        return el.Deserialize<PumpedPayload>()!.Count;
    }

    public async Task<bool> ClickAsync(double x, double y, CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("click", JsonDocument.Parse(JsonSerializer.Serialize(new ClickPayload { X = x, Y = y })).RootElement, "clicked", cancellationToken);
        return el.Deserialize<ClickedPayload>()!.Handled;
    }

    public async Task<bool> KeyAsync(string key, CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("key", JsonDocument.Parse(JsonSerializer.Serialize(new KeyPayload { Key = key })).RootElement, "keyed", cancellationToken);
        return el.Deserialize<KeyedPayload>()!.Handled;
    }

    public async Task<(double W, double H)> RelayoutAsync(double w, double h, CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("relayout", JsonDocument.Parse(JsonSerializer.Serialize(new RelayoutPayload { W = w, H = h })).RootElement, "layoutDone", cancellationToken);
        var done = el.Deserialize<LayoutDonePayload>()!;
        return (done.ContentW, done.ContentH);
    }

    public async Task<string?> EvalAsync(string script, CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("eval", JsonDocument.Parse(JsonSerializer.Serialize(new EvalPayload { Script = script })).RootElement, "evalResult", cancellationToken);
        return el.Deserialize<EvalResultPayload>()!.Value;
    }

    public async Task<FramePayload> GetFrameAsync(CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("frame", JsonDocument.Parse("{}").RootElement, "frame", cancellationToken);
        return el.Deserialize<FramePayload>()!;
    }

    public async Task<byte[]> GetFramePngAsync(double w, CancellationToken cancellationToken = default)
    {
        var el = await CommandAsync("getFramePng", JsonDocument.Parse(JsonSerializer.Serialize(new GetFramePngPayload { W = w })).RootElement, "framePng", cancellationToken);
        return Convert.FromBase64String(el.Deserialize<FramePngPayload>()!.PngB64);
    }

    /// <summary>Liveness probe. False when the renderer's command loop
    /// does not answer in time (e.g. an infinite script loop holds it).</summary>
    public async Task<bool> PingAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await CommandAsync("ping", JsonDocument.Parse("{}").RootElement, "ack", cts.Token);
            return true;
        }
        catch (OperationCanceledException) { return false; }
    }

    public void Kill()
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch { }
        FailAllPending(new InvalidOperationException("renderer killed"));
    }

    public async Task ShutdownAsync()
    {
        if (!IsRunning) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await CommandAsync("shutdown", JsonDocument.Parse("{}").RootElement, "ack", cts.Token); } catch { }
        try { process?.WaitForExit(5000); } catch { }
    }

    private async Task<JsonElement> CommandAsync(string type, JsonElement payload, string replyType, CancellationToken cancellationToken)
    {
        if (!IsRunning) throw new InvalidOperationException("renderer is not running");
        var id = Interlocked.Increment(ref seq);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = new PendingReply(replyType, tcs);
        try
        {
            await writeGate.WaitAsync(cancellationToken);
            try { await IpcFraming.WriteFrameAsync(cmdPipe!, IpcFraming.Encode(new RendererCommand { Seq = id, Type = type, Payload = payload }), cancellationToken); }
            finally { writeGate.Release(); }
            using var reg = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
            return await tcs.Task;
        }
        finally { pending.TryRemove(id, out _); }
    }

    private async Task ReadLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            RendererEvent msg;
            try { msg = IpcFraming.Decode<RendererEvent>(await IpcFraming.ReadFrameAsync(evtPipe!, token)); }
            catch { FailAllPending(new InvalidOperationException("renderer pipe closed")); return; }
            if (msg.V != RendererProtocol.Version) { FailAllPending(new InvalidOperationException("renderer schema mismatch")); return; }
            // An ack answers any outstanding command with this
            // sequence (commands whose dedicated event never comes --
            // ping, shutdown, and any failed command -- all complete
            // as acks).
            if (msg.Type == "ack" && pending.TryGetValue(msg.Seq, out var ackWait))
            {
                var ack = msg.Payload.Deserialize<AckPayload>()!;
                if (ack.Ok) ackWait.Tcs.TrySetResult(msg.Payload);
                else ackWait.Tcs.TrySetException(new InvalidOperationException("renderer: " + ack.Error));
                continue;
            }
            if (pending.TryGetValue(msg.Seq, out var wait) && wait.Type == msg.Type)
            {
                if (msg.Type == "navigated" && msg.Payload.Deserialize<NavigatedPayload>() is { Error: string err } nav && err is not null)
                    wait.Tcs.TrySetException(new InvalidOperationException("renderer navigate: " + err));
                else if (msg.Payload.ValueKind != JsonValueKind.Undefined)
                    wait.Tcs.TrySetResult(msg.Payload);
                else
                    wait.Tcs.TrySetException(new InvalidOperationException("empty " + msg.Type));
                continue;
            }
            if (msg.Type == "scriptNavRequest")
            {
                var req = msg.Payload.Deserialize<ScriptNavRequestPayload>();
                if (req is not null) ScriptNavigationRequested?.Invoke(req.Url);
            }
        }
    }

    private void FailAllPending(Exception ex)
    {
        foreach (var kv in pending) kv.Value.Tcs.TrySetException(ex);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        try { process?.Kill(entireProcessTree: true); } catch { }
        try { readerTask?.Wait(2000); } catch { }
        cmdPipe?.Dispose();
        evtPipe?.Dispose();
        process?.Dispose();
        lifetime.Dispose();
        writeGate.Dispose();
    }

    private sealed class StringBuilderSink
    {
        private readonly object gate = new();
        private System.Text.StringBuilder sb = new();
        public void Append(string s) { lock (gate) sb.AppendLine(s); }
        public override string ToString() { lock (gate) return sb.ToString(); }
    }
}

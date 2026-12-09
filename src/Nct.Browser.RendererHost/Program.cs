// RendererHost: the out-of-process page. Owns exactly one BrowserPageView
// pipeline (contexts, JS realm, layout, paint) and speaks the versioned
// RendererProtocol to the shell over two named pipes. It holds no UI, no
// history, and no persistence of its own; policy inputs (capability grants)
// arrive per navigation. Filesystem access: none of its own code paths read
// it (page bytes come from the transport or the fixture stub table).
//
// Usage: Nct.Browser.RendererHost --cmdPipe NAME --evtPipe NAME

using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Browser.Rendering.Isolation;
using SkiaSharp;

string cmdPipe = Arg("--cmdPipe");
string evtPipe = Arg("--evtPipe");

using var cmd = new NamedPipeClientStream(".", cmdPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
using var evt = new NamedPipeClientStream(".", evtPipe, PipeDirection.InOut, PipeOptions.Asynchronous);
await cmd.ConnectAsync(30000);
await evt.ConnectAsync(30000);

var hello = IpcFraming.Decode<RendererEvent>(await IpcFraming.ReadFrameAsync(cmd));
if (hello.Type != "hello" || hello.V != RendererProtocol.Version) return 2;
await IpcFraming.WriteFrameAsync(evt, IpcFraming.Encode(new RendererEvent { Seq = 0, Type = "hello", Payload = JsonDocument.Parse("{\"v\":1}").RootElement }));

var driver = new RendererDriver(msg => IpcFraming.WriteFrameAsync(evt, IpcFraming.Encode(msg)));
await driver.RunAsync(cmd);
return 0;

static string Arg(string name)
{
    var args = Environment.GetCommandLineArgs();
    for (var i = 0; i + 1 < args.Length; i++) if (args[i] == name) return args[i + 1];
    Console.Error.WriteLine($"missing {name}");
    Environment.Exit(2);
    throw new UnreachableException();
}

/// <summary>Executes shell commands against one live view. One command
/// loop, commands run to completion in order: a script that never
/// returns blocks the loop, which is exactly what the shell's
/// loop-termination fixture observes (ping goes unanswered).</summary>
sealed class RendererDriver(Func<RendererEvent, Task> emit)
{
    private BrowserPageView? view;
    private StubPageFetcher? fetcher;
    private double viewportW = 1024, viewportH = 768;
    private int frameSeq;

    public async Task RunAsync(NamedPipeClientStream cmd)
    {
        while (true)
        {
            byte[] frame;
            try { frame = await IpcFraming.ReadFrameAsync(cmd); }
            catch (EndOfStreamException) { return; }
            var msg = IpcFraming.Decode<RendererCommand>(frame);
            if (msg.V != RendererProtocol.Version) return;
            if (msg.Type == "shutdown")
            {
                await emit(new RendererEvent { Seq = msg.Seq, Type = "ack", Payload = Ack(true, null) });
                return;
            }
            try { await ExecuteAsync(msg); }
            catch (Exception ex)
            {
                await emit(new RendererEvent { Seq = msg.Seq, Type = "ack", Payload = Ack(false, ex.GetType().Name + ": " + ex.Message) });
            }
        }
    }

    private async Task ExecuteAsync(RendererCommand msg)
    {
        switch (msg.Type)
        {
            case "navigate":
                {
                    var p = Payload<NavigatePayload>(msg);
                    viewportW = p.ViewportW; viewportH = p.ViewportH;
                    view?.Dispose();
                    fetcher = new StubPageFetcher(p.Stubs);
                    var caps = new PageCapabilities(p.Grants.Select(ParseGrant).ToArray());
                    view = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher), fetcher, pageCapabilities: caps);
                    string? error = null;
                    IReadOnlyList<string> diags = [];
                    try { diags = await view.NavigateAsync(new Uri(p.Url)); }
                    catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; }
                    await emit(new RendererEvent
                    {
                        Seq = msg.Seq,
                        Type = "navigated",
                        Payload = El(new NavigatedPayload { Diags = [.. diags], Uri = view.CurrentUri?.ToString() ?? "", Error = error })
                    });
                    break;
                }
            case "runScripts":
                {
                    var diags = view is null ? [] : await view.RunScriptsAsync();
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "scriptsRan", Payload = El(new ScriptsRanPayload { Diags = [.. diags] }) });
                    break;
                }
            case "pump":
                {
                    var p = Payload<PumpPayload>(msg);
                    var n = view?.PumpScriptTasks(p.MaxTasks) ?? 0;
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "pumped", Payload = El(new PumpedPayload { Count = n }) });
                    break;
                }
            case "click":
                {
                    var p = Payload<ClickPayload>(msg);
                    var handled = view?.DispatchClick(p.X, p.Y) ?? false;
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "clicked", Payload = El(new ClickedPayload { Handled = handled }) });
                    break;
                }
            case "key":
                {
                    var p = Payload<KeyPayload>(msg);
                    var handled = view?.SendKey(p.Key) ?? false;
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "keyed", Payload = El(new KeyedPayload { Handled = handled }) });
                    break;
                }
            case "relayout":
                {
                    var p = Payload<RelayoutPayload>(msg);
                    viewportW = p.W; viewportH = p.H;
                    var layout = view?.Relayout(p.W, p.H);
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "layoutDone", Payload = El(new LayoutDonePayload { ContentW = p.W, ContentH = layout?.ContentHeight ?? 0 }) });
                    break;
                }
            case "eval":
                {
                    var p = Payload<EvalPayload>(msg);
                    object? value = null;
                    try { value = view?.Evaluate(p.Script); } catch (Exception ex) { value = "<threw: " + ex.Message + ">"; }
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "evalResult", Payload = El(new EvalResultPayload { Value = value?.ToString() }) });
                    break;
                }
            case "frame":
                {
                    // Shared surface: paint the current snapshot into a
                    // named memory-mapped BGRA bitmap the shell opens.
                    // PNG fallback (getFramePng) exists if mapping fails.
                    var w = Math.Max(1, (int)Math.Ceiling(viewportW));
                    var h = Math.Max(1, (int)Math.Ceiling(viewportH));
                    var stride = w * 4;
                    var name = $"nct-frame-{Environment.ProcessId}-{frameSeq++}";
                    string? mmfError = null;
                    MemoryMappedFile? mmf = null;
                    try
                    {
                        mmf = MemoryMappedFile.CreateNew(name, (long)stride * h);
                        using (var accessor = mmf.CreateViewAccessor())
                        {
                            unsafe
                            {
                                byte* ptr = null;
                                accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
                                try
                                {
                                    var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
                                    using var bitmap = new SKBitmap();
                                    if (!bitmap.InstallPixels(info, (IntPtr)ptr, stride)) throw new InvalidOperationException("InstallPixels failed");
                                    using var canvas = new SKCanvas(bitmap);
                                    canvas.Clear(SKColors.White);
                                    view?.Paint(canvas, viewportW);
                                    canvas.Flush();
                                }
                                finally { accessor.SafeMemoryMappedViewHandle.ReleasePointer(); }
                            }
                        }
                        // Keep the mapping alive across the message: the
                        // shell opens it by name while this accessor's
                        // file mapping persists for the process lifetime.
                        // Named mappings survive handle close on Windows
                        // while any handle is open; the shell opens its
                        // own handle before we release, so retain one
                        // mapping per published frame (bounded: latest 2).
                        Retain(mmf);
                        mmf = null; // Retain owns the mapping until it is evicted.
                    }
                    catch (Exception ex) { mmfError = ex.Message; mmfError ??= "frame failed"; }
                    finally { mmf?.Dispose(); }
                    if (mmfError is not null)
                    {
                        await emit(new RendererEvent { Seq = msg.Seq, Type = "ack", Payload = Ack(false, mmfError) });
                        break;
                    }
                    await emit(new RendererEvent
                    {
                        Seq = msg.Seq,
                        Type = "frame",
                        Payload = El(new FramePayload
                        {
                            Mmf = name,
                            Width = w,
                            Height = h,
                            Stride = stride,
                            Generation = view?.CurrentContext?.Generation ?? -1
                        })
                    });
                    break;
                }
            case "getFramePng":
                {
                    var p = Payload<GetFramePngPayload>(msg);
                    var png = view?.RenderPng(p.W) ?? [];
                    await emit(new RendererEvent { Seq = msg.Seq, Type = "framePng", Payload = El(new FramePngPayload { PngB64 = Convert.ToBase64String(png) }) });
                    break;
                }
            case "ping":
                await emit(new RendererEvent { Seq = msg.Seq, Type = "ack", Payload = Ack(true, null) });
                break;
            default:
                await emit(new RendererEvent { Seq = msg.Seq, Type = "ack", Payload = Ack(false, "unknown command: " + msg.Type) });
                break;
        }
    }

    // Latest two frame mappings, so the shell's open-by-name always
    // lands while the renderer still holds a handle.
    private readonly Queue<MemoryMappedFile> retained = new();
    private void Retain(MemoryMappedFile mmf)
    {
        retained.Enqueue(mmf);
        while (retained.Count > 2) retained.Dequeue().Dispose();
    }

    private static T Payload<T>(RendererCommand msg) =>
        msg.Payload.ValueKind == JsonValueKind.Undefined ? Activator.CreateInstance<T>() : msg.Payload.Deserialize<T>()!;

    private static JsonElement El<T>(T value) => JsonDocument.Parse(JsonSerializer.Serialize(value)).RootElement;
    private static JsonElement Ack(bool ok, string? error) => El(new AckPayload { Ok = ok, Error = error });

    private static PageCapability ParseGrant(string name) => name.ToLowerInvariant() switch
    {
        "network" => PageCapability.Network,
        "storage" => PageCapability.Storage,
        "filesystem" => PageCapability.FileSystem,
        "clipboard" => PageCapability.Clipboard,
        "debug" => PageCapability.Debug,
        "shell" => PageCapability.Shell,
        _ => throw new InvalidOperationException("unknown grant: " + name),
    };
}

/// <summary>Fixture stub routes over the real checked transport:
/// canned URL -&gt; bytes when the navigate message carries a stub
/// table, real fetch otherwise. Production navigations carry no
/// table and ride the checked transport exactly as in-process.</summary>
sealed class StubPageFetcher(Dictionary<string, StubRoute>? stubs) : PageFetcher
{
    public override Task<FetchedPage> FetchCheckedAsync(Uri uri, Action<Uri> check, CancellationToken cancellationToken = default, Uri? cookieInitiator = null, CookieJar.RequestKind cookieKind = CookieJar.RequestKind.Subresource)
    {
        if (stubs is not null && stubs.ContainsKey(uri.ToString()))
        {
            check(uri);
            return FetchAsync(uri, cancellationToken);
        }
        return base.FetchCheckedAsync(uri, check, cancellationToken, cookieInitiator, cookieKind);
    }

    public override Task<FetchedPage> FetchAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        if (stubs is not null && stubs.TryGetValue(uri.ToString(), out var stub))
            return Task.FromResult(new FetchedPage(uri, 200, stub.ContentType, stub.Charset, Convert.FromBase64String(stub.BodyB64)));
        return base.FetchAsync(uri, cancellationToken);
    }
}

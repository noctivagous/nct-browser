using Nct.Browser.Core.Debug;
using SkiaSharp;

namespace Nct.Browser.Rendering;

/// <summary>Paint-surface abstraction (G1, decision 3 minimal form): the
/// view paints into an IPageSurface, never a raw SKCanvas, so the GPU and
/// CPU rungs share the paint code. CpuSurface wraps any existing canvas
/// (Checks, screenshots, RenderPng). GpuSurface owns a Ganesh GRContext
/// plus a GPU-backed SKSurface. The CPU rung is always complete; a GPU
/// failure falls back to CPU without a failed paint.</summary>
public interface IPageSurface : IDisposable
{
    SKCanvas Canvas { get; }
    bool IsGpu { get; }
    void Flush();
}

/// <summary>The CPU rung: wraps a canvas the caller owns (no disposal).
/// Flush is a no-op; a CPU surface never presents on its own.</summary>
public sealed class CpuSurface(SKCanvas canvas) : IPageSurface
{
    public SKCanvas Canvas { get; } = canvas ?? throw new ArgumentNullException(nameof(canvas));
    public bool IsGpu => false;
    public void Flush() { }
    public void Dispose() { }
}

/// <summary>The GPU rung over the vendored ANGLE EGL display (headless),
/// or wrapping a shell-owned GPU surface (SKGLView). Headless creation
/// reuses the bridge's page-surface context: one pbuffer context per
/// size, re-made current before every submit (EGL currentness is
/// per-thread and Checks continuations hop threads). Snapshot reads
/// back through the GPU image; on context loss the surface reports
/// invalid and the caller repaints on the CPU rung.</summary>
public sealed class GpuSurface : IPageSurface
{
    private GRRecordingContext? context;
    private GRContext? direct;
    private SKSurface? surface;
    private readonly AngleGlBridge? bridge;
    private readonly bool ownsContext;
    private bool disposed;
    private bool lost;

    /// <summary>Which GPU form backs this surface: "framebuffer" (FBO 0
    /// of the page drawable — the displayable form), "texture"
    /// (texture-backed fallback), or "wrapped" (shell view-owned).</summary>
    public string Kind { get; }

    private GpuSurface(GRRecordingContext context, GRContext? direct, SKSurface surface, AngleGlBridge? bridge, bool ownsContext, string kind)
    {
        this.context = context;
        this.direct = direct;
        this.surface = surface;
        this.bridge = bridge;
        this.ownsContext = ownsContext;
        Kind = kind;
    }

    /// <summary>Wraps a shell-owned GPU surface (SKGLView): the view owns
    /// the GRContext, so this wrapper never disposes it.</summary>
    public static GpuSurface Wrap(SKSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        var ctx = surface.Context ?? throw new InvalidOperationException("wrapped surface has no GRContext");
        return new GpuSurface(ctx, null, surface, null, false, "wrapped");
    }

    /// <summary>Creates the Ganesh GRContext (plus its GRGlInterface)
    /// over the bridge's current EGL context. The caller makes its
    /// surface current first; TryCreate below does so at the page
    /// size. One context per surface: contexts are never shared
    /// across views (sharing one GRContext across EGL siblings
    /// corrupts snapshots and faults flushes — G2 evidence).</summary>
    internal static bool TryCreateContext(AngleGlBridge gl, out GRContext? ctx, out GRGlInterface? iface, out string? error)
    {
        ctx = null;
        iface = null;
        error = null;
        ArgumentNullException.ThrowIfNull(gl);
        try { iface = GRGlInterface.Create(name => gl.GetGlProcAddress(name)); }
        catch (Exception ex) { error = "GRGlInterface.Create threw: " + ex.Message; }
        if (iface is null) { error ??= "GRGlInterface.Create returned null"; return false; }
        try { ctx = GRContext.CreateGl(iface); }
        catch (Exception ex) { error = "GRContext.CreateGl threw: " + ex.Message; }
        if (ctx is null)
        {
            iface.Dispose();
            iface = null;
            error ??= "GRContext.CreateGl returned null";
            return false;
        }
        return true;
    }

    /// <summary>Creates a headless GPU surface of the given size. Fails
    /// (with the reason) when EGL, the GRContext, or the surface cannot
    /// be established — the G1 stop condition, never a silent fallback
    /// inside this method.</summary>
    public static bool TryCreate(int width, int height, AngleGlBridge gl, out GpuSurface? created, out string? error)
    {
        created = null;
        error = null;
        ArgumentNullException.ThrowIfNull(gl);
        if (!gl.EnsurePageSurfaceCurrent(width, height, out error)) return false;
        if (!TryCreateContext(gl, out GRContext? ctx, out GRGlInterface? iface, out error)) return false;
        if (ctx is null || iface is null)
        {
            ctx?.Dispose();
            iface?.Dispose();
            error ??= "GPU context missing after creation";
            return false;
        }
        string? kind = null;
        SKSurface? sk = null;
        var target = new GRBackendRenderTarget(width, height, 0, 0, new GRGlFramebufferInfo(0));
        try { sk = SKSurface.Create(ctx, target, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888); }
        catch (Exception ex) { error = "SKSurface.Create (framebuffer) threw: " + ex.Message; }
        if (sk is not null) kind = "framebuffer";
        else
        {
            // Recorded fallback, not a silent swap: the drawable-bound
            // form failed on this rig (see error), so use a
            // texture-backed Ganesh surface, which paints and reads back
            // identically. Kind is asserted by the pins.
            BrowserDebugLog.Log("gpu", $"framebuffer surface refused ({gl.GetPageSurfaceInfo()}): trying texture-backed");
            try { sk = SKSurface.Create(ctx, true, new SKImageInfo(width, height)); }
            catch (Exception ex) { error = (error is null ? "" : error + " / ") + "SKSurface.Create (texture) threw: " + ex.Message; }
            if (sk is not null) kind = "texture";
        }
        if (sk is null)
        {
            ctx.Dispose();
            iface.Dispose();
            error = (error ?? "SKSurface.Create returned null") + $" [{gl.GetPageSurfaceInfo()}]";
            return false;
        }
        created = new GpuSurface(ctx, ctx, sk, gl, true, kind!);
        return true;
    }

    public SKCanvas Canvas => surface?.Canvas ?? throw new ObjectDisposedException(nameof(GpuSurface));
    public bool IsGpu => true;

    /// <summary>False once the GL context is lost or the surface is
    /// disposed. Paints into a lost surface still record (never throw);
    /// only submit and readback consult validity.</summary>
    public bool IsValid => !disposed && !lost && surface is not null && context is not null && !context.IsAbandoned;

    /// <summary>Submits recorded work. Re-makes the page context current
    /// first (headless mode); a no-op once invalid.</summary>
    public void Flush()
    {
        if (!IsValid) return;
        bridge?.MakePageSurfaceCurrent();
        surface!.Canvas.Flush();
        direct?.Flush();
    }

    /// <summary>Submits and returns the presented image (GPU-backed), or
    /// null once invalid. The caller owns the image.</summary>
    public SKImage? Snapshot()
    {
        if (!IsValid) return null;
        Flush();
        return surface!.Snapshot();
    }

    private readonly Dictionary<SKImage, SKImage> textures = new(ReferenceEqualityComparer.Instance);

    /// <summary>Image uploads performed by this surface (pins and
    /// the trace read these; the GPU rung uploads once per CPU
    /// image, then paints the resident texture many times).</summary>
    public int TextureUploads { get; private set; }
    public int TextureHits { get; private set; }

    private readonly Dictionary<string, (long epoch, SKImage texture)> canvasTextures = new(StringComparer.Ordinal);

    /// <summary>Canvas texture uploads and hits (G4, read by the
    /// pins and the trace; keyed by canvas node id plus the
    /// store's mutation epoch, so a canvas repaint re-uploads
    /// exactly once).</summary>
    public int CanvasTextureUploads { get; private set; }
    public int CanvasTextureHits { get; private set; }

    private readonly Dictionary<string, SKImage> webglWraps = new(StringComparer.Ordinal);

    /// <summary>The GPU-resident copy of a collected image for
    /// this surface (G3): upload once, paint many times. Null
    /// when the image cannot be resided — a shell-wrapped surface
    /// owns no upload context, a lost surface resides nothing, a
    /// failed upload leaves no half-state — and the caller then
    /// paints the CPU image (Skia uploads per draw inside, with
    /// identical pixels). Textures die with the surface, so a
    /// texture never outlives its context.</summary>
    public SKImage? TextureFor(SKImage cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        lock (textures)
        {
            if (!IsValid || direct is null) return null;
            if (textures.TryGetValue(cpu, out var hit)) { TextureHits++; return hit; }
            SKImage? snap = null;
            try
            {
                bridge?.MakePageSurfaceCurrent();
                using var backing = SKSurface.Create(direct, false, new SKImageInfo(cpu.Width, cpu.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
                if (backing is not null)
                {
                    backing.Canvas.DrawImage(cpu, 0, 0);
                    backing.Canvas.Flush();
                    direct.Flush();
                    snap = backing.Snapshot();
                }
            }
            catch { snap = null; }
            if (snap is null) return null;
            textures[cpu] = snap;
            TextureUploads++;
            BrowserDebugLog.Log("gpu", $"upload image {cpu.Width}x{cpu.Height} uploads={TextureUploads}");
            return snap;
        }
    }

    /// <summary>The GPU-resident copy of a canvas backing store for
    /// this surface (G4): one texture per canvas node, versioned by
    /// the store's mutation epoch. An epoch match paints the
    /// resident texture; a mismatch disposes the stale texture and
    /// uploads the current bitmap once. Null when the surface
    /// cannot reside (same fallback contract as TextureFor), and
    /// the caller then paints the CPU snapshot. Textures die with
    /// the surface, so a canvas texture never outlives its
    /// context.</summary>
    public SKImage? TextureForCanvas(string nodeId, long epoch, SKImage cpu)
    {
        ArgumentNullException.ThrowIfNull(nodeId);
        ArgumentNullException.ThrowIfNull(cpu);
        lock (textures)
        {
            if (!IsValid || direct is null) return null;
            if (canvasTextures.TryGetValue(nodeId, out var slot))
            {
                if (slot.epoch == epoch) { CanvasTextureHits++; return slot.texture; }
                try { slot.texture.Dispose(); } catch { }
                canvasTextures.Remove(nodeId);
            }
            SKImage? snap = null;
            try
            {
                bridge?.MakePageSurfaceCurrent();
                using var backing = SKSurface.Create(direct, false, new SKImageInfo(cpu.Width, cpu.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
                if (backing is not null)
                {
                    backing.Canvas.DrawImage(cpu, 0, 0);
                    backing.Canvas.Flush();
                    direct.Flush();
                    snap = backing.Snapshot();
                }
            }
            catch { snap = null; }
            if (snap is null) return null;
            canvasTextures[nodeId] = (epoch, snap);
            CanvasTextureUploads++;
            BrowserDebugLog.Log("gpu", $"upload canvas {nodeId} {cpu.Width}x{cpu.Height} epoch={epoch} uploads={CanvasTextureUploads}");
            return snap;
        }
    }

    /// <summary>Wraps a share-group texture (G4 no-readback WebGL
    /// presentation) as a page-context image. The GL texture stays
    /// owned by its canvas context (this wrapper never deletes
    /// it); the wrapper is cached per canvas node and replaced on
    /// re-wrap, dying with the surface. Null when the surface
    /// cannot wrap (same fallback contract as TextureFor).</summary>
    public SKImage? WrapSharedTexture(string nodeId, uint textureId, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(nodeId);
        lock (textures)
        {
            if (!IsValid || direct is null || textureId == 0 || width <= 0 || height <= 0) return null;
            // The default (format-less) backend info does not wrap on
            // this rig (proven by the probe: it returns null); the
            // explicit RGBA8 form wraps the copied texture.
            SKImage? wrapped = null;
            try
            {
                bridge?.MakePageSurfaceCurrent();
                using (var backend = new GRBackendTexture(width, height, false, new GRGlTextureInfo(0x0DE1, textureId, 0x8058)))
                    wrapped = SKImage.FromTexture(direct, backend, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888, SKAlphaType.Premul);
            }
            catch { wrapped = null; }
            if (wrapped is null) return null;
            if (webglWraps.TryGetValue(nodeId, out var old))
            {
                webglWraps.Remove(nodeId);
                try { old.Dispose(); } catch { }
            }
            webglWraps[nodeId] = wrapped;
            BrowserDebugLog.Log("gpu", $"wrap webgl {nodeId} tex={textureId} {width}x{height}");
            return wrapped;
        }
    }

    /// <summary>Submits and reads back to a CPU bitmap, or null once
    /// invalid. This is the readback rung the corpus toolchain
    /// consumes; per-backend pixel bands apply to the comparison, and
    /// are recorded by the caller, never loosened here.</summary>
    public SKBitmap? Readback()
    {
        using var image = Snapshot();
        if (image is null) return null;
        try { return SKBitmap.FromImage(image); }
        catch { return null; }
    }

    /// <summary>Simulates device loss for the fallback pin: abandons the
    /// Ganesh context (drops GL state without cleanup) and destroys the
    /// EGL drawable, exactly like a dead GPU would present.</summary>
    public void SimulateDeviceLoss()
    {
        // Context loss and dispose share the fallback (§12.3): mark the
        // surface lost, release what this rung owns, and destroy the
        // EGL drawable. Paints still record; submit and readback stop.
        lost = true;
        if (ownsContext)
        {
            try { direct?.Dispose(); } catch { }
            bridge?.DestroyPageSurface();
        }
        direct = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lock (textures)
        {
            foreach (var texture in textures.Values)
                try { texture.Dispose(); } catch { }
            textures.Clear();
            foreach (var slot in canvasTextures.Values)
                try { slot.texture.Dispose(); } catch { }
            canvasTextures.Clear();
            foreach (var wrapped in webglWraps.Values)
                try { wrapped.Dispose(); } catch { }
            webglWraps.Clear();
        }
        // Shell-wrapped surfaces are owned by the view: never dispose
        // a context we do not own.
        if (ownsContext)
        {
            try { surface?.Dispose(); } catch { }
            try { direct?.Dispose(); } catch { }
        }
        surface = null;
        context = null;
        direct = null;
    }
}

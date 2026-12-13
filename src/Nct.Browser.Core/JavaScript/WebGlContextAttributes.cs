namespace Nct.Browser.Core.JavaScript;

/// <summary>WebGLContextAttributes in managed form, with the spec
/// defaults (alpha, depth, antialias and premultipliedAlpha true;
/// stencil, preserveDrawingBuffer, failIfMajorPerformanceCaveat and
/// desynchronized false; powerPreference "default"). Parsed by the
/// bindings from the getContext options object and consumed by the GL
/// bridge. A canvas that cannot satisfy every attribute still gets a
/// context: per spec the attributes are a request, and
/// getContextAttributes reports what was actually given.</summary>
public sealed class WebGlContextAttributes
{
    public bool Alpha = true;
    public bool Depth = true;
    public bool Stencil;
    public bool Antialias = true;
    public bool PremultipliedAlpha = true;
    public bool PreserveDrawingBuffer;
    public string PowerPreference = "default";
    public bool FailIfMajorPerformanceCaveat;
    public bool Desynchronized;

    /// <summary>A fresh copy of the spec defaults.</summary>
    public static WebGlContextAttributes Defaults() => new();
}

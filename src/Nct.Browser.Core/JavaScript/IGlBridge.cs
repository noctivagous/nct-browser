namespace Nct.Browser.Core.JavaScript;

/// <summary>Version and limit strings read back from a live GL
/// context. All members are plain managed data; no native GL types
/// cross the seam.</summary>
public sealed record class GlVersionInfo(
    string Vendor,
    string Renderer,
    string Version,
    string SlVersion,
    int MaxTextureSize);

/// <summary>The neutral GL bridge: the one native backend behind the
/// WebGL bindings. The bindings own the per-context objects; the
/// implementation lives in the rendering layer (as CanvasStore does
/// for ICanvasBridge). No native GL types appear above the seam:
/// contexts are named by string id, pixels cross as RGBA bytes.
/// Presentation in v1 is readback of the drawing buffer into the
/// paint stage, the canvas bridge shape (GetPixels/ToPng).</summary>
public interface IGlBridge
{
    /// <summary>True when the native backend is loaded and able to
    /// create contexts on this rig.</summary>
    bool IsAvailable { get; }

    /// <summary>Creates the backing GL surface for a canvas context
    /// id at the given drawing-buffer size. False when no backend is
    /// available or creation fails; the caller then takes the spec
    /// failure path (null plus webglcontextcreationerror).</summary>
    bool TryCreateContext(string contextId, int width, int height, WebGlContextAttributes attributes, int minMajorVersion = 2);

    /// <summary>Destroys a context created by TryCreateContext.</summary>
    void DestroyContext(string contextId);

    /// <summary>Live version strings for a created context; null
    /// when the id is unknown.</summary>
    GlVersionInfo? GetVersionInfo(string contextId);

    /// <summary>Backend extension strings re-queried from a live
    /// context. The getSupportedExtensions allowlist is the
    /// intersection of this list with the static evidence-backed
    /// list, never the static list alone.</summary>
    IReadOnlyList<string> GetExtensions(string contextId);

    /// <summary>Reads back RGBA bytes of the drawing buffer for
    /// presentation and readPixels; null when the id is unknown.</summary>
    byte[]? ReadPixels(string contextId, int x, int y, int width, int height);

    /// <summary>Drawing-buffer size for a created context id (G4:
    /// the presentation hook sizes its readback from this); false
    /// when the id is unknown.</summary>
    bool TryGetContextSize(string contextId, out int width, out int height);

    /// <summary>Creates one GL object of the given kind; 0 when the
    /// backend cannot create it. Handles are per-context ids owned by
    /// the bridge and never cross the seam as GL types.</summary>
    int CreateObject(string contextId, GlObjectKind kind);

    /// <summary>Creates one shader of the given type
    /// (FRAGMENT_SHADER or VERTEX_SHADER); 0 on failure.</summary>
    int CreateShader(string contextId, int shaderType);

    /// <summary>Deletes a created object; unknown handles are
    /// ignored, matching the spec delete behavior.</summary>
    void DeleteObject(string contextId, GlObjectKind kind, int handle);

    /// <summary>Deletes a created shader; unknown handles ignored.</summary>
    void DeleteShader(string contextId, int handle);

    /// <summary>True when the handle names a live object of the
    /// given kind in this context.</summary>
    bool IsObject(string contextId, GlObjectKind kind, int handle);

    /// <summary>True when the handle names a live shader.</summary>
    bool IsShader(string contextId, int handle);

    /// <summary>Drains one GL error; NO_ERROR when the queue and the
    /// managed sticky error are both empty. Managed sticky errors
    /// are recorded bindings-side; the bridge reports only GL ones.</summary>
    int GetError(string contextId);

    /// <summary>Queries one parameter; null when the pname is not
    /// known to the backend (the caller then raises INVALID_ENUM).
    /// Strings come from the live context record, never invented.</summary>
    GlValue? GetParameter(string contextId, int pname);

    /// <summary>Enables or disables one capability.</summary>
    void SetEnabled(string contextId, int cap, bool enabled);

    /// <summary>True when the capability is enabled.</summary>
    bool IsEnabled(string contextId, int cap);

    void BlendColor(string contextId, float r, float g, float b, float a);
    void BlendEquation(string contextId, int mode);
    void BlendEquationSeparate(string contextId, int rgb, int alpha);
    void BlendFunc(string contextId, int s, int d);
    void BlendFuncSeparate(string contextId, int srcRgb, int dstRgb, int srcAlpha, int dstAlpha);
    void Clear(string contextId, int mask);
    void ClearColor(string contextId, float r, float g, float b, float a);
    void ClearDepth(string contextId, float depth);
    void ClearStencil(string contextId, int s);
    void ColorMask(string contextId, bool r, bool g, bool b, bool a);
    void DepthMask(string contextId, bool flag);
    void DepthFunc(string contextId, int func);
    void DepthRange(string contextId, float near, float far);
    void StencilFunc(string contextId, int func, int reference, int mask);
    void StencilFuncSeparate(string contextId, int face, int func, int reference, int mask);
    void StencilMask(string contextId, int mask);
    void StencilMaskSeparate(string contextId, int face, int mask);
    void StencilOp(string contextId, int fail, int zfail, int zpass);
    void StencilOpSeparate(string contextId, int face, int fail, int zfail, int zpass);
    void CullFace(string contextId, int mode);
    void FrontFace(string contextId, int mode);
    void LineWidth(string contextId, float width);
    void PolygonOffset(string contextId, float factor, float units);
    void SampleCoverage(string contextId, float value, bool invert);
    void Hint(string contextId, int target, int mode);
    void Scissor(string contextId, int x, int y, int width, int height);
    void Viewport(string contextId, int x, int y, int width, int height);
    void Finish(string contextId);
    void Flush(string contextId);

    /// <summary>Binds a buffer object (0 unbinds) to a buffer target.</summary>
    void BindBuffer(string contextId, int target, int handle);

    /// <summary>Uploads buffer data. Null data allocates size bytes
    /// without initializing; otherwise data is uploaded in full.</summary>
    void BufferData(string contextId, int target, byte[]? data, long size, int usage);

    /// <summary>Replaces part of a bound buffer; the caller validates
    /// the range against BUFFER_SIZE.</summary>
    void BufferSubData(string contextId, int target, long offset, byte[] data);

    /// <summary>Queries BUFFER_SIZE or BUFFER_USAGE for the buffer
    /// bound to the target.</summary>
    int GetBufferParameter(string contextId, int target, int pname);

    void EnableVertexAttribArray(string contextId, int index);
    void DisableVertexAttribArray(string contextId, int index);

    /// <summary>Points one attribute at the bound ARRAY_BUFFER. The
    /// offset is a byte offset, not a pointer; no client-side arrays
    /// exist, so the caller requires a bound buffer.</summary>
    void VertexAttribPointer(string contextId, int index, int size, int type, bool normalized, int stride, long offset);

    /// <summary>Sets one generic attribute value; count selects the
    /// 1f/2f/3f/4f form.</summary>
    void VertexAttrib(string contextId, int index, float x, float y, float z, float w, int count);

    /// <summary>Sets one generic attribute value from floats; the
    /// length selects the 1fv/2fv/3fv/4fv form.</summary>
    void VertexAttribV(string contextId, int index, float[] values);

    /// <summary>Queries one vertex-attribute value: CURRENT_VERTEX_
    /// ATTRIB reads back four floats, ENABLED/NORMALIZED read back
    /// booleans, the rest read back ints.</summary>
    GlValue? GetVertexAttrib(string contextId, int index, int pname);

    void BindFramebuffer(string contextId, int target, int handle);
    void BindRenderbuffer(string contextId, int target, int handle);

    /// <summary>Completeness of the bound-or-default framebuffer.
    /// Unlike buffer calls this is legal with nothing bound.</summary>
    int CheckFramebufferStatus(string contextId, int target);

    void FramebufferTexture2D(string contextId, int target, int attachment, int textarget, int texture, int level);
    void FramebufferRenderbuffer(string contextId, int target, int attachment, int renderbuffertarget, int handle);
    int GetFramebufferAttachmentParameter(string contextId, int target, int attachment, int pname);
    void RenderbufferStorage(string contextId, int target, int internalformat, int width, int height);
    int GetRenderbufferParameter(string contextId, int target, int pname);

    void ActiveTexture(string contextId, int texture);
    void TexParameter(string contextId, int target, int pname, int param);
    int GetTexParameter(string contextId, int target, int pname);

    /// <summary>Defines a texture image. Null data allocates without
    /// initializing. The caller validates sizes against the unpack
    /// alignment and converts TexImageSource uploads to RGBA first,
    /// so the bridge uploads exactly what it is given.</summary>
    void TexImage2D(string contextId, int target, int level, int internalformat, int width, int height, int border, int format, int type, byte[]? data);

    void TexSubImage2D(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int format, int type, byte[] data);
    void CopyTexImage2D(string contextId, int target, int level, int internalformat, int x, int y, int width, int height, int border);
    void CopyTexSubImage2D(string contextId, int target, int level, int xoffset, int yoffset, int x, int y, int width, int height);
    void GenerateMipmap(string contextId, int target);
    void BindTexture(string contextId, int target, int handle);
    void DrawArrays(string contextId, int mode, int first, int count);
    void DrawElements(string contextId, int mode, int count, int type, long offset);
    void DrawBuffers(string contextId, int[] buffers);

    /// <summary>Bottom-up readback (GL coordinates) for readPixels:
    /// row zero is the bottom row, matching the spec layout.</summary>
    byte[]? ReadPixelsBottomUp(string contextId, int x, int y, int width, int height);

    void DrawArraysInstanced(string contextId, int mode, int first, int count, int primcount);
    void DrawElementsInstanced(string contextId, int mode, int count, int type, long offset, int primcount);
    void DrawRangeElements(string contextId, int mode, int start, int end, int count, int type, long offset);
    void VertexAttribDivisor(string contextId, int index, int divisor);
    void VertexAttribIPointer(string contextId, int index, int size, int type, int stride, long offset);
    void VertexAttribI4(string contextId, int index, int x, int y, int z, int w);
    void VertexAttribI4v(string contextId, int index, int[] values);
    void VertexAttribUI4(string contextId, int index, uint x, uint y, uint z, uint w);
    void VertexAttribUI4v(string contextId, int index, uint[] values);
    void ReadBuffer(string contextId, int src);
    void ClearBufferfv(string contextId, int buffer, int drawbuffer, float[] values);
    void ClearBufferiv(string contextId, int buffer, int drawbuffer, int[] values);
    void ClearBufferuiv(string contextId, int buffer, int drawbuffer, uint[] values);
    void ClearBufferfi(string contextId, int buffer, int drawbuffer, float depth, int stencil);
    void CopyBufferSubData(string contextId, int readTarget, int writeTarget, long readOffset, long writeOffset, long size);
    byte[]? GetBufferSubData(string contextId, int target, long srcOffset, int length);
    void BlitFramebuffer(string contextId, int sx0, int sy0, int sx1, int sy1, int dx0, int dy0, int dx1, int dy1, int mask, int filter);
    void FramebufferTextureLayer(string contextId, int target, int attachment, int texture, int level, int layer);
    void InvalidateFramebuffer(string contextId, int target, int[] attachments);
    void InvalidateSubFramebuffer(string contextId, int target, int[] attachments, int x, int y, int width, int height);
    int[] GetInternalformatParameter(string contextId, int target, int internalformat, int pname);
    void RenderbufferStorageMultisample(string contextId, int target, int samples, int internalformat, int width, int height);
    void TexStorage2D(string contextId, int target, int levels, int internalformat, int width, int height);
    void TexStorage3D(string contextId, int target, int levels, int internalformat, int width, int height, int depth);

    /// <summary>Pixel-unpack-buffer forms: the data pointer is a byte
    /// offset into the bound PIXEL_UNPACK_BUFFER, not client memory.</summary>
    void TexImage2DOffset(string contextId, int target, int level, int internalformat, int width, int height, int border, int format, int type, long offset);
    void TexSubImage2DOffset(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int format, int type, long offset);

    /// <summary>3D texture uploads. The managed layer sets the exact
    /// unpack pixel-store state around these calls and restores the
    /// defaults after; the bridge never forces alignment here.</summary>
    void TexImage3D(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int format, int type, byte[]? data);
    void TexImage3DOffset(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int format, int type, long offset);
    void TexSubImage3D(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int format, int type, byte[] data);
    void TexSubImage3DOffset(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int format, int type, long offset);
    void CopyTexSubImage3D(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int x, int y, int width, int height);

    /// <summary>Sets one pixel-store parameter on the driver. The
    /// managed layer owns the page-visible state and restores the
    /// defaults after each strided transfer.</summary>
    void PixelStore(string contextId, int pname, int param);

    /// <summary>Block-compressed 3D uploads. The managed layer
    /// validates the exact block size; the bridge passes it through
    /// with the driver error left for the managed drain.</summary>
    void CompressedTexImage3D(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int imageSize, byte[]? data);
    void CompressedTexImage3DOffset(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int imageSize, long offset);
    void CompressedTexSubImage3D(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int imageSize, byte[] data);
    void CompressedTexSubImage3DOffset(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int imageSize, long offset);
    void CompressedTexImage2D(string contextId, int target, int level, int internalformat, int width, int height, int border, int imageSize, byte[]? data);
    void CompressedTexImage2DOffset(string contextId, int target, int level, int internalformat, int width, int height, int border, int imageSize, long offset);
    void CompressedTexSubImage2D(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int imageSize, byte[] data);
    void CompressedTexSubImage2DOffset(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int imageSize, long offset);

    int GetFragDataLocation(string contextId, int program, string name);
    void UniformU(string contextId, int location, uint[] values);
    long FenceSync(string contextId, int condition, int flags);
    void DeleteSync(string contextId, long sync);
    bool IsSync(string contextId, long sync);
    uint ClientWaitSync(string contextId, long sync, int flags, ulong timeout);
    void WaitSync(string contextId, long sync, int flags, long timeout);
    long GetSyncParameter(string contextId, long sync, int pname);
    void BindBufferBase(string contextId, int target, int index, int buffer);
    void BindBufferRange(string contextId, int target, int index, int buffer, long offset, long size);
    long GetIndexedParameter(string contextId, int target, int index);
    int[] GetActiveUniforms(string contextId, int program, uint[] indices, int pname);
    uint[] GetUniformIndices(string contextId, int program, string[] names);
    uint GetUniformBlockIndex(string contextId, int program, string name);
    int GetActiveUniformBlockParameter(string contextId, int program, int block, int pname);
    int[] GetActiveUniformBlockIndices(string contextId, int program, int block, int count);
    string? GetActiveUniformBlockName(string contextId, int program, int block);
    void UniformBlockBinding(string contextId, int program, int block, int binding);
    void TransformFeedbackVaryings(string contextId, int program, string[] varyings, int bufferMode);
    GlActiveInfo? GetTransformFeedbackVarying(string contextId, int program, int index);
    void BeginQuery(string contextId, int target, int query);
    void EndQuery(string contextId, int target);
    uint GetQueryObjectuiv(string contextId, int query, int pname);
    void BindSampler(string contextId, int unit, int sampler);
    void SamplerParameterf(string contextId, int sampler, int pname, float value);
    void SamplerParameteri(string contextId, int sampler, int pname, int value);
    GlValue? GetSamplerParameter(string contextId, int sampler, int pname);
    void BindTransformFeedback(string contextId, int target, int handle);
    void BeginTransformFeedback(string contextId, int mode);
    void EndTransformFeedback(string contextId);
    void PauseTransformFeedback(string contextId);
    void ResumeTransformFeedback(string contextId);
    void BindVertexArray(string contextId, int handle);

    void ShaderSource(string contextId, int shader, string source);
    void CompileShader(string contextId, int shader);
    int GetShaderParameter(string contextId, int shader, int pname);

    /// <summary>Verbatim driver log; empty when there is none. A
    /// managed pre-pass failure never reaches the driver: the
    /// bindings answer from the stored message instead.</summary>
    string GetShaderInfoLog(string contextId, int shader);

    void AttachShader(string contextId, int program, int shader);
    void DetachShader(string contextId, int program, int shader);
    void LinkProgram(string contextId, int program);
    void ValidateProgram(string contextId, int program);
    void UseProgram(string contextId, int program);
    int GetProgramParameter(string contextId, int program, int pname);
    string GetProgramInfoLog(string contextId, int program);
    GlActiveInfo? GetActiveInfo(string contextId, int program, bool uniform, int index);
    int GetAttribLocation(string contextId, int program, string name);
    int GetUniformLocation(string contextId, int program, string name);
    GlValue? GetUniform(string contextId, int program, int location);
    void Uniform(string contextId, int location, float[] values);
    void UniformI(string contextId, int location, int[] values);
    void UniformMatrix(string contextId, int location, float[] values, int dim, bool transpose);
    void UniformMatrixRect(string contextId, int location, float[] values, int cols, int rows, bool transpose);
    void BindAttribLocation(string contextId, int program, int index, string name);
    float[]? GetShaderPrecisionFormat(string contextId, int shaderType, int precisionType);
}

/// <summary>One active attribute or uniform: element count, GL type,
/// and name.</summary>
public sealed record class GlActiveInfo(int Size, int Type, string Name);

/// <summary>WebGL object kinds created through the bridge. Shaders
/// travel separately (CreateShader) since they take a type.</summary>
public enum GlObjectKind
{
    Buffer,
    Framebuffer,
    Renderbuffer,
    Texture,
    Program,
    VertexArray,
    Query,
    Sampler,
    Sync,
    TransformFeedback,
}

/// <summary>Shape of one queried parameter value.</summary>
public enum GlValueKind
{
    Bool,
    Int,
    UInt,
    Float,
    String,
    BoolArray,
    IntArray,
    UIntArray,
    FloatArray,
}

/// <summary>One queried parameter value in managed form.</summary>
public sealed record class GlValue(
    GlValueKind Kind,
    long Int = 0,
    double Float = 0,
    string Text = "",
    bool[]? Bools = null,
    int[]? Ints = null,
    uint[]? UInts = null,
    float[]? Floats = null);

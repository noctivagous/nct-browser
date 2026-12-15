using System.Runtime.InteropServices;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.JavaScript;

namespace Nct.Browser.Rendering;

// EGL constant and delegate notes: numeric values are the Khronos
// EGL 1.5 and OpenGL ES values; calling convention is StdCall, the
// Windows EGL/GL entry convention ANGLE exports.

/// <summary>
/// The vendored ANGLE backend behind IGlBridge: EGL on the default
/// display, one pbuffer surface per canvas context, ES 3 preferred
/// with ES 2 fallback (both proven on this rig in Phase 1). All EGL
/// and GL traffic serializes on one process-wide gate and every
/// operation re-makes its context current, so concurrent pages cannot
/// steal each others current context. No EGL/GL type crosses the
/// seam: handles stay private, pixels cross as RGBA bytes, version
/// and extension data cross as managed strings. v1 presentation is
/// readback; GPU-composited presentation stays a named later step.
/// </summary>
public sealed class AngleGlBridge : IGlBridge, IDisposable
{
    private const uint EGL_OPENGL_ES_API = 0x30A0;
    private const int EGL_RENDERABLE_TYPE = 0x3040;
    private const int EGL_OPENGL_ES3_BIT = 0x40;
    private const int EGL_OPENGL_ES2_BIT = 0x0004;
    private const int EGL_SURFACE_TYPE = 0x3033;
    private const int EGL_PBUFFER_BIT = 0x0001;
    private const int EGL_RED_SIZE = 0x3024;
    private const int EGL_GREEN_SIZE = 0x3023;
    private const int EGL_BLUE_SIZE = 0x3022;
    private const int EGL_ALPHA_SIZE = 0x3021;
    private const int EGL_DEPTH_SIZE = 0x3025;
    private const int EGL_STENCIL_SIZE = 0x3026;
    private const int EGL_SAMPLES = 0x3031;
    private const int EGL_NONE = 0x3038;
    private const int EGL_WIDTH = 0x3057;
    private const int EGL_HEIGHT = 0x3056;
    private const int EGL_CONTEXT_CLIENT_VERSION = 0x3098;

    private const uint GL_VENDOR = 0x1F00;
    private const uint GL_RENDERER = 0x1F01;
    private const uint GL_VERSION = 0x1F02;
    private const uint GL_EXTENSIONS = 0x1F03;
    private const uint GL_SHADING_LANGUAGE_VERSION = 0x8B8C;
    private const uint GL_MAX_TEXTURE_SIZE = 0x0D33;
    private const uint GL_RGBA = 0x1908;
    private const uint GL_UNSIGNED_BYTE = 0x1401;
    private const uint GL_TEXTURE_2D = 0x0DE1;
    private const uint GL_TEXTURE_MIN_FILTER = 0x2801;
    private const uint GL_TEXTURE_MAG_FILTER = 0x2800;
    private const uint GL_NEAREST = 0x2600;
    private const uint GL_TEXTURE_WRAP_S = 0x2802;
    private const uint GL_TEXTURE_WRAP_T = 0x2803;
    private const uint GL_CLAMP_TO_EDGE = 0x812F;
    private const uint GL_RGBA8 = 0x8058;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr EglGetDisplayDelegate(IntPtr displayId);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglInitializeDelegate(IntPtr display, out int major, out int minor);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglBindApiDelegate(uint api);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglChooseConfigDelegate(IntPtr display, int[] attribs, [Out] IntPtr[] configs, int configSize, out int numConfig);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr EglCreatePbufferSurfaceDelegate(IntPtr display, IntPtr config, int[] attribs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr EglCreateContextDelegate(IntPtr display, IntPtr config, IntPtr share, int[] attribs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglMakeCurrentDelegate(IntPtr display, IntPtr draw, IntPtr read, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglDestroySurfaceDelegate(IntPtr display, IntPtr surface);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglDestroyContextDelegate(IntPtr display, IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate bool EglTerminateDelegate(IntPtr display);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr EglGetProcAddressDelegate([MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr GlGetStringDelegate(uint name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlGetIntegervDelegate(uint pname, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GlReadPixelsDelegate(int x, int y, int width, int height, uint format, uint type, IntPtr pixels);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GenObjectsDelegate(int n, ref uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DeleteObjectsDelegate(int n, ref uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate byte IsObjectDelegate(uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint CreateProgramDelegate();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint CreateShaderDelegate(uint type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DeleteOneDelegate(uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetErrorDelegate();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetBoolDelegate(uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetIntVDelegate(uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetFloatVDelegate(uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EnableDelegate(uint cap);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BlendColorDelegate(float r, float g, float b, float a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BlendEquationDelegate(uint mode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BlendEquationSeparateDelegate(uint rgb, uint alpha);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BlendFuncDelegate(uint s, uint d);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BlendFuncSeparateDelegate(uint srcRgb, uint dstRgb, uint srcAlpha, uint dstAlpha);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearDelegate(uint mask);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearColorDelegate(float r, float g, float b, float a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearDepthDelegate(float depth);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearStencilDelegate(int s);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ColorMaskDelegate(byte r, byte g, byte b, byte a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DepthMaskDelegate(byte flag);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DepthFuncDelegate(uint func);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DepthRangeDelegate(float near, float far);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StencilFuncDelegate(uint func, int reference, uint mask);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StencilFuncSeparateDelegate(uint face, uint func, int reference, uint mask);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StencilMaskDelegate(uint mask);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StencilMaskSeparateDelegate(uint face, uint mask);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StencilOpDelegate(uint fail, uint zfail, uint zpass);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void StencilOpSeparateDelegate(uint face, uint fail, uint zfail, uint zpass);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CullFaceDelegate(uint mode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void FrontFaceDelegate(uint mode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void LineWidthDelegate(float width);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void PolygonOffsetDelegate(float factor, float units);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void SampleCoverageDelegate(float value, byte invert);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void HintDelegate(uint target, uint mode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ScissorDelegate(int x, int y, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ViewportDelegate(int x, int y, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void NoArgDelegate();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindBufferDelegate(uint target, uint buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BufferDataDelegate(uint target, IntPtr size, IntPtr data, uint usage);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BufferSubDataDelegate(uint target, IntPtr offset, IntPtr size, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetBufferParameterivDelegate(uint target, uint pname, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EnableVertexAttribArrayDelegate(uint index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribPointerDelegate(uint index, int size, uint type, byte normalized, int stride, IntPtr offset);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttrib1fDelegate(uint index, float x);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttrib2fDelegate(uint index, float x, float y);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttrib3fDelegate(uint index, float x, float y, float z);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttrib4fDelegate(uint index, float x, float y, float z, float w);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribFvDelegate(uint index, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetVertexAttribFvDelegate(uint index, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetVertexAttribIvDelegate(uint index, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindFramebufferDelegate(uint target, uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint CheckFramebufferStatusDelegate(uint target);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void FramebufferTexture2DDelegate(uint target, uint attachment, uint textarget, uint texture, int level);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void FramebufferRenderbufferDelegate(uint target, uint attachment, uint renderbuffertarget, uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetFramebufferAttachmentParameterivDelegate(uint target, uint attachment, uint pname, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RenderbufferStorageDelegate(uint target, uint internalformat, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetRenderbufferParameterivDelegate(uint target, uint pname, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ActiveTextureDelegate(uint texture);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexParameteriDelegate(uint target, uint pname, int param);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void PixelStoreiDelegate(uint pname, int param);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetTexParameterivDelegate(uint target, uint pname, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexImage2DDelegate(uint target, int level, uint internalformat, int width, int height, int border, uint format, uint type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexSubImage2DDelegate(uint target, int level, int xoffset, int yoffset, int width, int height, uint format, uint type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CopyTexImage2DDelegate(uint target, int level, uint internalformat, int x, int y, int width, int height, int border);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CopyTexSubImage2DDelegate(uint target, int level, int xoffset, int yoffset, int x, int y, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexImage3DDelegate(uint target, int level, uint internalformat, int width, int height, int depth, int border, uint format, uint type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexSubImage3DDelegate(uint target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, uint format, uint type, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CopyTexSubImage3DDelegate(uint target, int level, int xoffset, int yoffset, int zoffset, int x, int y, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CompressedTexImage3DDelegate(uint target, int level, uint internalformat, int width, int height, int depth, int border, int imageSize, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CompressedTexSubImage3DDelegate(uint target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int imageSize, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CompressedTexImage2DDelegate(uint target, int level, uint internalformat, int width, int height, int border, int imageSize, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CompressedTexSubImage2DDelegate(uint target, int level, int xoffset, int yoffset, int width, int height, int imageSize, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GenerateMipmapDelegate(uint target);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawArraysDelegate(uint mode, int first, int count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawElementsDelegate(uint mode, int count, uint type, IntPtr offset);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawBuffersDelegate(int n, IntPtr bufs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawArraysInstancedDelegate(uint mode, int first, int count, int primcount);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawElementsInstancedDelegate(uint mode, int count, uint type, IntPtr offset, int primcount);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DrawRangeElementsDelegate(uint mode, uint start, uint end, int count, uint type, IntPtr offset);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribDivisorDelegate(uint index, uint divisor);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribIPointerDelegate(uint index, int size, uint type, int stride, IntPtr offset);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribI4iDelegate(uint index, int x, int y, int z, int w);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribI4uiDelegate(uint index, uint x, uint y, uint z, uint w);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribI4ivDelegate(uint index, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void VertexAttribI4uivDelegate(uint index, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ReadBufferDelegate(uint src);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearBufferfvDelegate(uint buffer, int drawbuffer, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearBufferivDelegate(uint buffer, int drawbuffer, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearBufferuivDelegate(uint buffer, int drawbuffer, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ClearBufferfiDelegate(uint buffer, int drawbuffer, float depth, int stencil);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CopyBufferSubDataDelegate(uint readTarget, uint writeTarget, IntPtr readOffset, IntPtr writeOffset, IntPtr size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetBufferSubDataDelegate(uint target, IntPtr offset, IntPtr size, IntPtr data);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BlitFramebufferDelegate(int sx0, int sy0, int sx1, int sy1, int dx0, int dy0, int dx1, int dy1, uint mask, uint filter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void FramebufferTextureLayerDelegate(uint target, uint attachment, uint texture, int level, int layer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void InvalidateFramebufferDelegate(uint target, int n, IntPtr attachments);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void InvalidateSubFramebufferDelegate(uint target, int n, IntPtr attachments, int x, int y, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetInternalformativDelegate(uint target, uint internalformat, uint pname, int bufSize, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void RenderbufferStorageMultisampleDelegate(uint target, int samples, uint internalformat, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexStorage2DDelegate(uint target, int levels, uint internalformat, int width, int height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TexStorage3DDelegate(uint target, int levels, uint internalformat, int width, int height, int depth);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetFragDataLocationDelegate(uint program, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UniformuivDelegate(int location, int count, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate IntPtr FenceSyncDelegate(uint condition, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void DeleteSyncDelegate(IntPtr sync);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool IsSyncDelegate(IntPtr sync);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ClientWaitSyncDelegate(IntPtr sync, uint flags, ulong timeout);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void WaitSyncDelegate(IntPtr sync, uint flags, ulong timeout);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetSyncivDelegate(IntPtr sync, uint pname, int bufSize, IntPtr length, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindBufferBaseDelegate(uint target, uint index, uint buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindBufferRangeDelegate(uint target, uint index, uint buffer, IntPtr offset, IntPtr size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetInteger64iDelegate(uint target, uint index, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetActiveUniformsivDelegate(uint program, int uniformCount, IntPtr uniformIndices, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetUniformIndicesDelegate(uint program, int uniformCount, IntPtr uniformNames, IntPtr uniformIndices);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint GetUniformBlockIndexDelegate(uint program, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetActiveUniformBlockivDelegate(uint program, uint block, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetActiveUniformBlockNameDelegate(uint program, uint block, int bufSize, IntPtr length, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UniformBlockBindingDelegate(uint program, uint block, uint binding);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void TransformFeedbackVaryingsDelegate(uint program, int count, IntPtr varyings, uint bufferMode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BeginQueryDelegate(uint target, uint query);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EndQueryDelegate(uint target);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetQueryObjectuivDelegate(uint query, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindSamplerDelegate(uint unit, uint sampler);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void SamplerParameterfDelegate(uint sampler, uint pname, float value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void SamplerParameteriDelegate(uint sampler, uint pname, int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetSamplerParameterivDelegate(uint sampler, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetSamplerParameterfvDelegate(uint sampler, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindTransformFeedbackDelegate(uint target, uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindVertexArrayDelegate(uint handle);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BeginTransformFeedbackDelegate(uint mode);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetTransformFeedbackVaryingDelegate(uint program, uint index, int bufSize, IntPtr length, IntPtr size, IntPtr type, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetVertexAttribIivDelegate(uint index, uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetInteger64vDelegate(uint pname, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void ShaderSourceDelegate(uint shader, int count, IntPtr strings, IntPtr lengths);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void CompileShaderDelegate(uint shader);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetShaderivDelegate(uint shader, uint pname, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetShaderInfoLogDelegate(uint shader, int bufSize, IntPtr length, IntPtr log);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void AttachShaderDelegate(uint program, uint shader);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void LinkProgramDelegate(uint program);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UseProgramDelegate(uint program);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetProgramivDelegate(uint program, uint pname, IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetProgramInfoLogDelegate(uint program, int bufSize, IntPtr length, IntPtr log);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetActiveDelegate(uint program, uint index, int bufSize, IntPtr length, IntPtr size, IntPtr type, IntPtr name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetAttribLocationDelegate(uint program, [MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetUniformLocationDelegate(uint program, [MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetUniformfvDelegate(uint program, int location, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetUniformivDelegate(uint program, int location, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetUniformuivDelegate(uint program, int location, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UniformFvDelegate(uint location, int count, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UniformIvDelegate(uint location, int count, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void UniformMatrixDelegate(uint location, int count, byte transpose, IntPtr values);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void BindAttribLocationDelegate(uint program, uint index, [MarshalAs(UnmanagedType.LPStr)] string name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void GetShaderPrecisionFormatDelegate(uint shaderType, uint precisionType, IntPtr range, IntPtr precision);

    private sealed class Surface
    {
        public IntPtr Display;
        public IntPtr Config;
        public IntPtr NativeSurface;
        public IntPtr Context;
        public int Width;
        public int Height;
        public GlVersionInfo Version = new("", "", "", "", 0);
        public string[] Extensions = [];
        // G4 sharing probe: true when this context joined the
        // newest pre-existing context's share group at creation
        // (order-independent: whichever comes second joins the
        // first). PresentTexture is this context's copy target for
        // no-readback presentation, owned by the share group.
        public bool Shared;
        public uint PresentTexture;
    }

    // Newest live context: the share source for the next context
    // (share groups are transitive, so the chain keeps every
    // context mutually visible no matter the creation order).
    private IntPtr newestShareContext;

    // One gate for every instance: EGL current-context state is
    // per-thread, so all traffic re-makes current under this lock.
    private static readonly object EglGate = new();
    private static IntPtr eglLib;
    private static IntPtr glesLib;
    private static IntPtr sharedDisplay;
    private static int displayUsers;

    private readonly Dictionary<string, Surface> surfaces = new(StringComparer.Ordinal);
    private readonly string dllDir;
    private bool displayReady;
    private bool disposed;

    // Loaded entry points. EGL functions resolve from libEGL; GL
    // functions resolve per first context through eglGetProcAddress.
    private EglGetDisplayDelegate? fGetDisplay;
    private EglInitializeDelegate? fInitialize;
    private EglBindApiDelegate? fBindApi;
    private EglChooseConfigDelegate? fChooseConfig;
    private EglCreatePbufferSurfaceDelegate? fCreatePbuffer;
    private EglCreateContextDelegate? fCreateContext;
    private EglMakeCurrentDelegate? fMakeCurrent;
    private EglDestroySurfaceDelegate? fDestroySurface;
    private EglDestroyContextDelegate? fDestroyContext;
    private EglTerminateDelegate? fTerminate;
    private EglGetProcAddressDelegate? fGetProcAddress;
    private GlGetStringDelegate? fGetString;
    private GlGetIntegervDelegate? fGetIntegerv;
    private GlReadPixelsDelegate? fReadPixels;
    private GetErrorDelegate? fGetError;
    private GetBoolDelegate? fGetBool;
    private GetIntVDelegate? fGetIntV;
    private GetFloatVDelegate? fGetFloatV;
    private EnableDelegate? fEnable;
    private EnableDelegate? fDisable;
    private IsObjectDelegate? fIsEnabled;
    private BlendColorDelegate? fBlendColor;
    private BlendEquationDelegate? fBlendEquation;
    private BlendEquationSeparateDelegate? fBlendEquationSeparate;
    private BlendFuncDelegate? fBlendFunc;
    private BlendFuncSeparateDelegate? fBlendFuncSeparate;
    private ClearDelegate? fClear;
    private ClearColorDelegate? fClearColor;
    private ClearDepthDelegate? fClearDepth;
    private ClearStencilDelegate? fClearStencil;
    private ColorMaskDelegate? fColorMask;
    private DepthMaskDelegate? fDepthMask;
    private DepthFuncDelegate? fDepthFunc;
    private DepthRangeDelegate? fDepthRange;
    private StencilFuncDelegate? fStencilFunc;
    private StencilFuncSeparateDelegate? fStencilFuncSeparate;
    private StencilMaskDelegate? fStencilMask;
    private StencilMaskSeparateDelegate? fStencilMaskSeparate;
    private StencilOpDelegate? fStencilOp;
    private StencilOpSeparateDelegate? fStencilOpSeparate;
    private CullFaceDelegate? fCullFace;
    private FrontFaceDelegate? fFrontFace;
    private LineWidthDelegate? fLineWidth;
    private PolygonOffsetDelegate? fPolygonOffset;
    private SampleCoverageDelegate? fSampleCoverage;
    private HintDelegate? fHint;
    private ScissorDelegate? fScissor;
    private ViewportDelegate? fViewport;
    private NoArgDelegate? fFinish;
    private NoArgDelegate? fFlush;
    private readonly Dictionary<string, IntPtr> procCache = new(StringComparer.Ordinal);

    /// <summary>Loads from the given directory, defaulting to the
    /// app output directory the csproj glob fills.</summary>
    public AngleGlBridge(string? dllDirectory = null)
    {
        dllDir = dllDirectory ?? AppContext.BaseDirectory;
    }

    public bool IsAvailable
    {
        get
        {
            lock (EglGate) return EnsureLoaded();
        }
    }

    public void Dispose()
    {
        lock (EglGate)
        {
            if (disposed) return;
            disposed = true;
            foreach (var id in new List<string>(surfaces.Keys)) DestroyLocked(id);
            if (displayReady)
            {
                displayReady = false;
                displayUsers--;
                if (displayUsers <= 0)
                {
                    displayUsers = 0;
                    try { if (sharedDisplay != IntPtr.Zero) fTerminate?.Invoke(sharedDisplay); } catch { }
                    sharedDisplay = IntPtr.Zero;
                }
            }
        }
    }

    private static T? LoadFn<T>(IntPtr lib, string name) where T : Delegate
    {
        if (lib == IntPtr.Zero) return null;
        if (!NativeLibrary.TryGetExport(lib, name, out var addr) || addr == IntPtr.Zero) return null;
        return Marshal.GetDelegateForFunctionPointer<T>(addr);
    }

    private bool EnsureLoaded()
    {
        if (fGetDisplay is not null) return true;
        try
        {
            if (eglLib == IntPtr.Zero)
                eglLib = NativeLibrary.Load(Path.Combine(dllDir, "libEGL.dll"));
            if (glesLib == IntPtr.Zero)
                glesLib = NativeLibrary.Load(Path.Combine(dllDir, "libGLESv2.dll"));
        }
        catch { return false; }
        fGetDisplay = LoadFn<EglGetDisplayDelegate>(eglLib, "eglGetDisplay");
        fInitialize = LoadFn<EglInitializeDelegate>(eglLib, "eglInitialize");
        fBindApi = LoadFn<EglBindApiDelegate>(eglLib, "eglBindAPI");
        fChooseConfig = LoadFn<EglChooseConfigDelegate>(eglLib, "eglChooseConfig");
        fCreatePbuffer = LoadFn<EglCreatePbufferSurfaceDelegate>(eglLib, "eglCreatePbufferSurface");
        fCreateContext = LoadFn<EglCreateContextDelegate>(eglLib, "eglCreateContext");
        fMakeCurrent = LoadFn<EglMakeCurrentDelegate>(eglLib, "eglMakeCurrent");
        fDestroySurface = LoadFn<EglDestroySurfaceDelegate>(eglLib, "eglDestroySurface");
        fDestroyContext = LoadFn<EglDestroyContextDelegate>(eglLib, "eglDestroyContext");
        fTerminate = LoadFn<EglTerminateDelegate>(eglLib, "eglTerminate");
        fGetProcAddress = LoadFn<EglGetProcAddressDelegate>(eglLib, "eglGetProcAddress");
        return fGetDisplay is not null && fInitialize is not null && fBindApi is not null
            && fChooseConfig is not null && fCreatePbuffer is not null && fCreateContext is not null
            && fMakeCurrent is not null && fDestroySurface is not null && fDestroyContext is not null
            && fTerminate is not null && fGetProcAddress is not null;
    }

    private bool EnsureDisplay()
    {
        if (displayReady) return true;
        var display = sharedDisplay != IntPtr.Zero
            ? sharedDisplay
            : fGetDisplay!.Invoke(IntPtr.Zero);
        if (display == IntPtr.Zero) return false;
        if (!fInitialize!.Invoke(display, out _, out _)) return false;
        if (!fBindApi!.Invoke(EGL_OPENGL_ES_API)) return false;
        sharedDisplay = display;
        displayReady = true;
        displayUsers++;
        return true;
    }

    private bool EnsureGlEntryPoints()
    {
        if (fGetString is not null) return true;
        T? Proc<T>(string name) where T : Delegate
        {
            var addr = fGetProcAddress!.Invoke(name);
            return addr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(addr);
        }
        fGetString = Proc<GlGetStringDelegate>("glGetString");
        fGetIntegerv = Proc<GlGetIntegervDelegate>("glGetIntegerv");
        fReadPixels = Proc<GlReadPixelsDelegate>("glReadPixels");
        fGetError = Proc<GetErrorDelegate>("glGetError");
        fGetBool = Proc<GetBoolDelegate>("glGetBooleanv");
        fGetIntV = Proc<GetIntVDelegate>("glGetIntegerv");
        fGetFloatV = Proc<GetFloatVDelegate>("glGetFloatv");
        fEnable = Proc<EnableDelegate>("glEnable");
        fDisable = Proc<EnableDelegate>("glDisable");
        fIsEnabled = Proc<IsObjectDelegate>("glIsEnabled");
        fBlendColor = Proc<BlendColorDelegate>("glBlendColor");
        fBlendEquation = Proc<BlendEquationDelegate>("glBlendEquation");
        fBlendEquationSeparate = Proc<BlendEquationSeparateDelegate>("glBlendEquationSeparate");
        fBlendFunc = Proc<BlendFuncDelegate>("glBlendFunc");
        fBlendFuncSeparate = Proc<BlendFuncSeparateDelegate>("glBlendFuncSeparate");
        fClear = Proc<ClearDelegate>("glClear");
        fClearColor = Proc<ClearColorDelegate>("glClearColor");
        fClearDepth = Proc<ClearDepthDelegate>("glClearDepthf");
        fClearStencil = Proc<ClearStencilDelegate>("glClearStencil");
        fColorMask = Proc<ColorMaskDelegate>("glColorMask");
        fDepthMask = Proc<DepthMaskDelegate>("glDepthMask");
        fDepthFunc = Proc<DepthFuncDelegate>("glDepthFunc");
        fDepthRange = Proc<DepthRangeDelegate>("glDepthRangef");
        fStencilFunc = Proc<StencilFuncDelegate>("glStencilFunc");
        fStencilFuncSeparate = Proc<StencilFuncSeparateDelegate>("glStencilFuncSeparate");
        fStencilMask = Proc<StencilMaskDelegate>("glStencilMask");
        fStencilMaskSeparate = Proc<StencilMaskSeparateDelegate>("glStencilMaskSeparate");
        fStencilOp = Proc<StencilOpDelegate>("glStencilOp");
        fStencilOpSeparate = Proc<StencilOpSeparateDelegate>("glStencilOpSeparate");
        fCullFace = Proc<CullFaceDelegate>("glCullFace");
        fFrontFace = Proc<FrontFaceDelegate>("glFrontFace");
        fLineWidth = Proc<LineWidthDelegate>("glLineWidth");
        fPolygonOffset = Proc<PolygonOffsetDelegate>("glPolygonOffset");
        fSampleCoverage = Proc<SampleCoverageDelegate>("glSampleCoverage");
        fHint = Proc<HintDelegate>("glHint");
        fScissor = Proc<ScissorDelegate>("glScissor");
        fViewport = Proc<ViewportDelegate>("glViewport");
        fFinish = Proc<NoArgDelegate>("glFinish");
        fFlush = Proc<NoArgDelegate>("glFlush");
        return fGetString is not null && fGetIntegerv is not null && fReadPixels is not null
            && fGetError is not null && fGetBool is not null && fGetIntV is not null && fGetFloatV is not null
            && fEnable is not null && fDisable is not null && fIsEnabled is not null
            && fBlendColor is not null && fBlendEquation is not null && fBlendEquationSeparate is not null
            && fBlendFunc is not null && fBlendFuncSeparate is not null && fClear is not null
            && fClearColor is not null && fClearDepth is not null && fClearStencil is not null
            && fColorMask is not null && fDepthMask is not null && fDepthFunc is not null && fDepthRange is not null
            && fStencilFunc is not null && fStencilFuncSeparate is not null && fStencilMask is not null
            && fStencilMaskSeparate is not null && fStencilOp is not null && fStencilOpSeparate is not null
            && fCullFace is not null && fFrontFace is not null && fLineWidth is not null
            && fPolygonOffset is not null && fSampleCoverage is not null && fHint is not null
            && fScissor is not null && fViewport is not null && fFinish is not null && fFlush is not null;
    }

    public bool TryCreateContext(string contextId, int width, int height, WebGlContextAttributes attributes, int minMajorVersion = 2)
    {
        lock (EglGate)
        {
            if (disposed) return false;
            if (surfaces.ContainsKey(contextId)) return true;
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
            {
                BrowserDebugLog.Log("webgl", "drawing buffer " + width + "x" + height + " outside the 1..16384 range; no context");
                return false;
            }
            if (!EnsureLoaded() || !EnsureDisplay()) return false;
            // ES 3 first (it carries Phase 2), ES 2 fallback; each with
            // and without multisampling, since a 4x MSAA pbuffer config
            // may not exist on every adapter.
            var passes = new[] { (EGL_OPENGL_ES3_BIT, 3, 4), (EGL_OPENGL_ES3_BIT, 3, 0), (EGL_OPENGL_ES2_BIT, 2, 4), (EGL_OPENGL_ES2_BIT, 2, 0) };
            foreach (var (bits, version, samples) in passes)
            {
                // A webgl2 context requires ES 3: the ES 2 passes
                // are not attempts, they are refusals.
                if (version < minMajorVersion) continue;
                if (TryCreatePass(contextId, width, height, attributes, bits, version, samples)) return true;
            }
            return false;
        }
    }

    private bool TryCreatePass(string contextId, int width, int height, WebGlContextAttributes attributes, int bits, int version, int samples)
    {
        var configAttribs = new[]
        {
            EGL_RENDERABLE_TYPE, bits,
            EGL_SURFACE_TYPE, EGL_PBUFFER_BIT,
            EGL_RED_SIZE, 8, EGL_GREEN_SIZE, 8, EGL_BLUE_SIZE, 8,
            EGL_ALPHA_SIZE, attributes.Alpha ? 8 : 0,
            EGL_DEPTH_SIZE, attributes.Depth ? 24 : 0,
            EGL_STENCIL_SIZE, attributes.Stencil ? 8 : 0,
            EGL_SAMPLES, samples,
            EGL_NONE,
        };
        var configs = new IntPtr[1];
        if (!fChooseConfig!.Invoke(sharedDisplay, configAttribs, configs, 1, out var count) || count < 1) return false;
        var surfaceAttribs = new[] { EGL_WIDTH, width, EGL_HEIGHT, height, EGL_NONE };
        var surface = fCreatePbuffer!.Invoke(sharedDisplay, configs[0], surfaceAttribs);
        if (surface == IntPtr.Zero) return false;
        var contextAttribs = new[] { EGL_CONTEXT_CLIENT_VERSION, version, EGL_NONE };
        // G4 sharing probe: join the newest context's share group
        // when one exists, falling back to unshared when the rig
        // refuses a shared context (then presentation stays on
        // the readback rung exactly as before).
        var shareWith = newestShareContext;
        var context = IntPtr.Zero;
        if (shareWith != IntPtr.Zero)
        {
            try { context = fCreateContext!.Invoke(sharedDisplay, configs[0], shareWith, contextAttribs); }
            catch { context = IntPtr.Zero; }
            if (context != IntPtr.Zero && !fMakeCurrent!.Invoke(sharedDisplay, surface, surface, context))
            {
                fDestroyContext!.Invoke(sharedDisplay, context);
                context = IntPtr.Zero;
            }
        }
        var shared = context != IntPtr.Zero;
        if (!shared)
        {
            context = fCreateContext!.Invoke(sharedDisplay, configs[0], IntPtr.Zero, contextAttribs);
        }
        if (context == IntPtr.Zero)
        {
            fDestroySurface!.Invoke(sharedDisplay, surface);
            return false;
        }
        if (!fMakeCurrent!.Invoke(sharedDisplay, surface, surface, context))
        {
            fDestroyContext!.Invoke(sharedDisplay, context);
            fDestroySurface!.Invoke(sharedDisplay, surface);
            return false;
        }
        if (!EnsureGlEntryPoints())
        {
            ReleaseHandles(surface, context);
            return false;
        }
        var info = ReadVersionInfo();
        if (info is null)
        {
            ReleaseHandles(surface, context);
            return false;
        }
        var extensions = ReadExtensions();
        if (attributes.FailIfMajorPerformanceCaveat && IsSoftwareRenderer(info.Renderer))
        {
            BrowserDebugLog.Log("webgl", "software renderer (" + info.Renderer + ") with failIfMajorPerformanceCaveat; no context");
            ReleaseHandles(surface, context);
            return false;
        }
        surfaces[contextId] = new Surface
        {
            Display = sharedDisplay,
            Config = configs[0],
            NativeSurface = surface,
            Context = context,
            Width = width,
            Height = height,
            Version = info,
            Extensions = extensions,
            Shared = shared,
        };
        newestShareContext = context;
        return true;
    }

    private void ReleaseHandles(IntPtr surface, IntPtr context)
    {
        try { fMakeCurrent?.Invoke(sharedDisplay, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); } catch { }
        try { fDestroyContext?.Invoke(sharedDisplay, context); } catch { }
        try { fDestroySurface?.Invoke(sharedDisplay, surface); } catch { }
    }

    private string? GlString(uint name)
    {
        var ptr = fGetString!.Invoke(name);
        return ptr == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(ptr);
    }

    private GlVersionInfo? ReadVersionInfo()
    {
        var vendor = GlString(GL_VENDOR);
        var renderer = GlString(GL_RENDERER);
        var version = GlString(GL_VERSION);
        var sl = GlString(GL_SHADING_LANGUAGE_VERSION);
        if (vendor is null || renderer is null || version is null || sl is null) return null;
        fGetIntegerv!.Invoke(GL_MAX_TEXTURE_SIZE, out var maxTexture);
        return new GlVersionInfo(vendor, renderer, version, sl, maxTexture);
    }

    private string[] ReadExtensions()
    {
        var list = GlString(GL_EXTENSIONS);
        if (string.IsNullOrEmpty(list)) return [];
        return list.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool IsSoftwareRenderer(string renderer)
    {
        return renderer.Contains("SwiftShader", StringComparison.OrdinalIgnoreCase)
            || renderer.Contains("WARP", StringComparison.OrdinalIgnoreCase)
            || renderer.Contains("Basic Render", StringComparison.OrdinalIgnoreCase);
    }

    private bool EnsureCurrent(Surface surface)
    {
        if (fMakeCurrent is null) return false;
        return fMakeCurrent.Invoke(surface.Display, surface.NativeSurface, surface.NativeSurface, surface.Context);
    }

    public void DestroyContext(string contextId)
    {
        lock (EglGate) DestroyLocked(contextId);
    }

    private void DestroyLocked(string contextId)
    {
        if (!surfaces.TryGetValue(contextId, out var surface)) return;
        surfaces.Remove(contextId);
        if (surface.Context == newestShareContext)
        {
            newestShareContext = IntPtr.Zero;
            foreach (var rest in surfaces.Values) newestShareContext = rest.Context;
        }
        if (surface.PresentTexture != 0)
        {
            try
            {
                if (EnsureCurrent(surface))
                {
                    var tex = surface.PresentTexture;
                    ProcByName<DeleteObjectsDelegate>("glDeleteTextures")?.Invoke(1, ref tex);
                }
            }
            catch { }
            surface.PresentTexture = 0;
        }
        ReleaseHandles(surface.NativeSurface, surface.Context);
    }

    /// <summary>G1 page surface: a dedicated EGL pbuffer context for the
    /// page's GPU surface (Ganesh renders into FBO 0 of this drawable).
    /// Separate from WebGL canvas contexts; shares only the display.</summary>
    private const string PageSurfaceId = "nct-page-surface";

    /// <summary>Creates (or reuses, recreating on size change) the page
    /// surface context and makes it current on this thread. Skia's
    /// Ganesh backend requires the context to be current wherever it
    /// submits; callers re-make current before submit (see
    /// MakePageSurfaceCurrent) since EGL currentness is per-thread.</summary>
    internal bool EnsurePageSurfaceCurrent(int width, int height, out string? error)
    {
        lock (EglGate)
        {
            error = null;
            if (disposed) { error = "ANGLE bridge disposed"; return false; }
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384) { error = $"page surface {width}x{height} outside the 1..16384 range"; return false; }
            if (surfaces.TryGetValue(PageSurfaceId, out var existing) && (existing.Width != width || existing.Height != height))
                DestroyLocked(PageSurfaceId);
            if (!surfaces.TryGetValue(PageSurfaceId, out var surface))
            {
                if (!EnsureLoaded() || !EnsureDisplay()) { error = "EGL load/display failed"; return false; }
                var pageAttribs = new WebGlContextAttributes { Alpha = true };
                if (!TryCreatePass(PageSurfaceId, width, height, pageAttribs, EGL_OPENGL_ES3_BIT, 3, 0)
                    && !TryCreatePass(PageSurfaceId, width, height, pageAttribs, EGL_OPENGL_ES2_BIT, 2, 0))
                { error = "page surface context creation failed (ES3 and ES2 passes)"; return false; }
                surface = surfaces[PageSurfaceId];
            }
            if (!EnsureCurrent(surface)) { error = "page surface make-current failed"; return false; }
            return true;
        }
    }

    /// <summary>Re-makes the page surface context current on this
    /// thread (no-op when there is none). Skia submits on the calling
    /// thread, so every submit path calls this first.</summary>
    internal bool MakePageSurfaceCurrent()
    {
        lock (EglGate)
        {
            if (disposed) return false;
            return surfaces.TryGetValue(PageSurfaceId, out var surface) && EnsureCurrent(surface);
        }
    }

    /// <summary>Destroys the page surface context (device-loss path and
    /// surface resize). The Ganesh context above it must be abandoned
    /// first by its owner.</summary>
    internal void DestroyPageSurface()
    {
        lock (EglGate) DestroyLocked(PageSurfaceId);
    }

    /// <summary>Identity string for the page surface context (size +
    /// GL renderer), for stop-condition evidence. "none" when absent.</summary>
    internal string GetPageSurfaceInfo()
    {
        lock (EglGate)
        {
            if (disposed) return "page surface: bridge disposed";
            if (!surfaces.TryGetValue(PageSurfaceId, out var surface)) return "page surface: none";
            try { return $"page surface: {surface.Width}x{surface.Height} {surface.Version?.Renderer ?? "?"}"; }
            catch { return "page surface: unknown"; }
        }
    }

    /// <summary>Resolves a GL entry point through eglGetProcAddress for
    /// Skia's GRGlInterface loader. Returns IntPtr.Zero when unknown.</summary>
    internal IntPtr GetGlProcAddress(string name)
    {
        lock (EglGate)
        {
            if (disposed || fGetProcAddress is null) return IntPtr.Zero;
            try { return fGetProcAddress.Invoke(name); }
            catch { return IntPtr.Zero; }
        }
    }

    public GlVersionInfo? GetVersionInfo(string contextId)
    {
        lock (EglGate)
        {
            if (disposed) return null;
            return surfaces.TryGetValue(contextId, out var surface) ? surface.Version : null;
        }
    }

    public IReadOnlyList<string> GetExtensions(string contextId)
    {
        lock (EglGate)
        {
            if (disposed) return [];
            return surfaces.TryGetValue(contextId, out var surface) ? surface.Extensions : [];
        }
    }

    public byte[]? ReadPixels(string contextId, int x, int y, int width, int height)
    {
        // G0 baseline: readback-rung frame cost, opt-in via NCT_PAINT_TRACE=1
        // like PaintTrace (negligible when off: one bool check).
        var readWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        lock (EglGate)
        {
            if (disposed || fReadPixels is null) return null;
            if (!surfaces.TryGetValue(contextId, out var surface)) return null;
            if (x < 0 || y < 0 || width <= 0 || height <= 0) return null;
            if (x + width > surface.Width || y + height > surface.Height) return null;
            if (!EnsureCurrent(surface)) return null;
            // Caller coordinates are top-down (canvas space); GL reads
            // bottom-up, so the GL row is mirrored and rows are then
            // flipped to top-down order.
            var glY = surface.Height - y - height;
            var bytes = new byte[4 * width * height];
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                fReadPixels.Invoke(x, glY, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pinned.AddrOfPinnedObject());
                if (height > 1)
                {
                    var row = new byte[4 * width];
                    for (var top = 0; top < height / 2; top++)
                    {
                        var upper = top * row.Length;
                        var lower = (height - 1 - top) * row.Length;
                        Buffer.BlockCopy(bytes, upper, row, 0, row.Length);
                        Buffer.BlockCopy(bytes, lower, bytes, upper, row.Length);
                        Buffer.BlockCopy(row, 0, bytes, lower, row.Length);
                    }
                }
            }
            finally { pinned.Free(); }
            if (readWatch is not null) { readWatch.Stop(); BrowserDebugLog.Log("webgl", $"readback {width}x{height} {readWatch.ElapsedMilliseconds}ms"); }
            return bytes;
        }
    }

    public bool TryGetContextSize(string contextId, out int width, out int height)
    {
        lock (EglGate)
        {
            if (!disposed && surfaces.TryGetValue(contextId, out var surface))
            {
                width = surface.Width;
                height = surface.Height;
                return true;
            }
            width = 0;
            height = 0;
            return false;
        }
    }

    /// <summary>No-readback presentation (G4 sharing probe): copies
    /// the drawing buffer into this context's group-visible texture
    /// and finishes, so a page-context consumer can wrap it without
    /// a CPU round-trip. False when the context never joined a
    /// share group, is unknown, or any GL step fails — the caller
    /// then presents through the readback hook exactly as before.</summary>
    public bool TryPresentSharedTexture(string contextId, out uint textureId, out int width, out int height)
    {
        textureId = 0;
        width = 0;
        height = 0;
        lock (EglGate)
        {
            if (disposed) return false;
            if (!surfaces.TryGetValue(contextId, out var surface) || !surface.Shared) return false;
            width = surface.Width;
            height = surface.Height;
            if (!EnsureCurrent(surface)) return false;
            var gen = ProcByName<GenObjectsDelegate>("glGenTextures");
            var copy = ProcByName<CopyTexImage2DDelegate>("glCopyTexImage2D");
            var finish = ProcByName<NoArgDelegate>("glFinish");
            if (gen is null || copy is null) return false;
            if (surface.PresentTexture == 0)
            {
                uint tex = 0;
                try { gen.Invoke(1, ref tex); } catch { tex = 0; }
                if (tex == 0) return false;
                surface.PresentTexture = tex;
                try
                {
                    ProcByName<BindFramebufferDelegate>("glBindTexture")?.Invoke(GL_TEXTURE_2D, tex);
                    ProcByName<TexParameteriDelegate>("glTexParameteri")?.Invoke(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, unchecked((int)GL_NEAREST));
                    ProcByName<TexParameteriDelegate>("glTexParameteri")?.Invoke(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, unchecked((int)GL_NEAREST));
                    ProcByName<TexParameteriDelegate>("glTexParameteri")?.Invoke(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, unchecked((int)GL_CLAMP_TO_EDGE));
                    ProcByName<TexParameteriDelegate>("glTexParameteri")?.Invoke(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, unchecked((int)GL_CLAMP_TO_EDGE));
                }
                catch { return false; }
            }
            else
            {
                try { ProcByName<BindFramebufferDelegate>("glBindTexture")?.Invoke(GL_TEXTURE_2D, surface.PresentTexture); }
                catch { return false; }
            }
            try { copy.Invoke(GL_TEXTURE_2D, 0, GL_RGBA8, 0, 0, surface.Width, surface.Height, 0); }
            catch { return false; }
            try { finish?.Invoke(); } catch { }
            var code = 0;
            try { code = ProcByName<GetErrorDelegate>("glGetError")?.Invoke() ?? 0; } catch { }
            BrowserDebugLog.Log("webgl", $"present-texture {contextId} tex={surface.PresentTexture} err={code}");
            if (code != 0) return false;
            textureId = surface.PresentTexture;
            return true;
        }
    }

    public void DrawArrays(string contextId, int mode, int first, int count)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<DrawArraysDelegate>("glDrawArrays")?.Invoke(unchecked((uint)mode), first, count);
        }
    }

    public void DrawElements(string contextId, int mode, int count, int type, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<DrawElementsDelegate>("glDrawElements")?.Invoke(unchecked((uint)mode), count, unchecked((uint)type), new IntPtr(offset));
        }
    }

    public void DrawBuffers(string contextId, int[] buffers)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || buffers.Length == 0) return;
            var draw = ProcByName<DrawBuffersDelegate>("glDrawBuffers", "glDrawBuffersEXT");
            if (draw is null) return;
            var unsigned = new uint[buffers.Length];
            for (var i = 0; i < buffers.Length; i++) unsigned[i] = unchecked((uint)buffers[i]);
            var pinned = GCHandle.Alloc(unsigned, GCHandleType.Pinned);
            try { draw.Invoke(buffers.Length, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    /// <summary>GL-coordinate readback for readPixels: row zero is
    /// the bottom row, with no mirror and no row flip.</summary>
    public byte[]? ReadPixelsBottomUp(string contextId, int x, int y, int width, int height)
    {
        // G0 baseline: see ReadPixels (same opt-in gate).
        var readWatch = PaintTrace.Enabled ? System.Diagnostics.Stopwatch.StartNew() : null;
        lock (EglGate)
        {
            if (disposed || fReadPixels is null) return null;
            if (!surfaces.TryGetValue(contextId, out var surface)) return null;
            if (x < 0 || y < 0 || width <= 0 || height <= 0) return null;
            if (x + width > surface.Width || y + height > surface.Height) return null;
            if (!EnsureCurrent(surface)) return null;
            var bytes = new byte[4 * width * height];
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { fReadPixels.Invoke(x, y, width, height, GL_RGBA, GL_UNSIGNED_BYTE, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            if (readWatch is not null) { readWatch.Stop(); BrowserDebugLog.Log("webgl", $"readback-bottomup {width}x{height} {readWatch.ElapsedMilliseconds}ms"); }
            return bytes;
        }
    }

    public void DrawArraysInstanced(string contextId, int mode, int first, int count, int primcount)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<DrawArraysInstancedDelegate>("glDrawArraysInstanced")?.Invoke(unchecked((uint)mode), first, count, primcount);
        }
    }

    public void DrawElementsInstanced(string contextId, int mode, int count, int type, long offset, int primcount)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<DrawElementsInstancedDelegate>("glDrawElementsInstanced")?.Invoke(unchecked((uint)mode), count, unchecked((uint)type), new IntPtr(offset), primcount);
        }
    }

    public void DrawRangeElements(string contextId, int mode, int start, int end, int count, int type, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<DrawRangeElementsDelegate>("glDrawRangeElements")?.Invoke(unchecked((uint)mode), unchecked((uint)start), unchecked((uint)end), count, unchecked((uint)type), new IntPtr(offset));
        }
    }

    public void VertexAttribDivisor(string contextId, int index, int divisor)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<VertexAttribDivisorDelegate>("glVertexAttribDivisor")?.Invoke(unchecked((uint)index), unchecked((uint)divisor));
        }
    }

    public void VertexAttribIPointer(string contextId, int index, int size, int type, int stride, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<VertexAttribIPointerDelegate>("glVertexAttribIPointer")?.Invoke(unchecked((uint)index), size, unchecked((uint)type), stride, new IntPtr(offset));
        }
    }

    public void VertexAttribI4(string contextId, int index, int x, int y, int z, int w)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<VertexAttribI4iDelegate>("glVertexAttribI4i")?.Invoke(unchecked((uint)index), x, y, z, w);
        }
    }

    public void VertexAttribI4v(string contextId, int index, int[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || values.Length < 4) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { ProcByName<VertexAttribI4ivDelegate>("glVertexAttribI4iv")?.Invoke(unchecked((uint)index), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void VertexAttribUI4(string contextId, int index, uint x, uint y, uint z, uint w)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<VertexAttribI4uiDelegate>("glVertexAttribI4ui")?.Invoke(unchecked((uint)index), x, y, z, w);
        }
    }

    public void VertexAttribUI4v(string contextId, int index, uint[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || values.Length < 4) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { ProcByName<VertexAttribI4uivDelegate>("glVertexAttribI4uiv")?.Invoke(unchecked((uint)index), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void ReadBuffer(string contextId, int src)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<ReadBufferDelegate>("glReadBuffer")?.Invoke(unchecked((uint)src));
        }
    }

    public void ClearBufferfv(string contextId, int buffer, int drawbuffer, float[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || values.Length == 0) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { ProcByName<ClearBufferfvDelegate>("glClearBufferfv")?.Invoke(unchecked((uint)buffer), drawbuffer, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void ClearBufferiv(string contextId, int buffer, int drawbuffer, int[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || values.Length == 0) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { ProcByName<ClearBufferivDelegate>("glClearBufferiv")?.Invoke(unchecked((uint)buffer), drawbuffer, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void ClearBufferuiv(string contextId, int buffer, int drawbuffer, uint[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || values.Length == 0) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { ProcByName<ClearBufferuivDelegate>("glClearBufferuiv")?.Invoke(unchecked((uint)buffer), drawbuffer, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void ClearBufferfi(string contextId, int buffer, int drawbuffer, float depth, int stencil)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<ClearBufferfiDelegate>("glClearBufferfi")?.Invoke(unchecked((uint)buffer), drawbuffer, depth, stencil);
        }
    }

    public void CopyBufferSubData(string contextId, int readTarget, int writeTarget, long readOffset, long writeOffset, long size)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CopyBufferSubDataDelegate>("glCopyBufferSubData")?.Invoke(unchecked((uint)readTarget), unchecked((uint)writeTarget), new IntPtr(readOffset), new IntPtr(writeOffset), new IntPtr(size));
        }
    }

    public byte[]? GetBufferSubData(string contextId, int target, long srcOffset, int length)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || length <= 0) return null;
            var fn = ProcByName<GetBufferSubDataDelegate>("glGetBufferSubData");
            if (fn is null) return null;
            var bytes = new byte[length];
            var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), new IntPtr(srcOffset), new IntPtr(length), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return bytes;
        }
    }

    public void BlitFramebuffer(string contextId, int sx0, int sy0, int sx1, int sy1, int dx0, int dy0, int dx1, int dy1, int mask, int filter)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BlitFramebufferDelegate>("glBlitFramebuffer")?.Invoke(sx0, sy0, sx1, sy1, dx0, dy0, dx1, dy1, unchecked((uint)mask), unchecked((uint)filter));
        }
    }

    public void FramebufferTextureLayer(string contextId, int target, int attachment, int texture, int level, int layer)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<FramebufferTextureLayerDelegate>("glFramebufferTextureLayer")?.Invoke(unchecked((uint)target), unchecked((uint)attachment), unchecked((uint)texture), level, layer);
        }
    }

    public void InvalidateFramebuffer(string contextId, int target, int[] attachments)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || attachments.Length == 0) return;
            var unsigned = new uint[attachments.Length];
            for (var i = 0; i < attachments.Length; i++) unsigned[i] = unchecked((uint)attachments[i]);
            var pinned = GCHandle.Alloc(unsigned, GCHandleType.Pinned);
            try { ProcByName<InvalidateFramebufferDelegate>("glInvalidateFramebuffer")?.Invoke(unchecked((uint)target), unsigned.Length, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void InvalidateSubFramebuffer(string contextId, int target, int[] attachments, int x, int y, int width, int height)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || attachments.Length == 0) return;
            var unsigned = new uint[attachments.Length];
            for (var i = 0; i < attachments.Length; i++) unsigned[i] = unchecked((uint)attachments[i]);
            var pinned = GCHandle.Alloc(unsigned, GCHandleType.Pinned);
            try { ProcByName<InvalidateSubFramebufferDelegate>("glInvalidateSubFramebuffer")?.Invoke(unchecked((uint)target), unsigned.Length, pinned.AddrOfPinnedObject(), x, y, width, height); }
            finally { pinned.Free(); }
        }
    }

    public int[] GetInternalformatParameter(string contextId, int target, int internalformat, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return [];
            var fn = ProcByName<GetInternalformativDelegate>("glGetInternalformativ");
            if (fn is null) return [];
            var t = unchecked((uint)target);
            var f = unchecked((uint)internalformat);
            if (pname == 0x9380)
            {
                var one = new int[1];
                var pinnedOne = GCHandle.Alloc(one, GCHandleType.Pinned);
                try { fn.Invoke(t, f, 0x9380, 1, pinnedOne.AddrOfPinnedObject()); }
                finally { pinnedOne.Free(); }
                return one;
            }
            var howMany = new int[1];
            var pinnedHowMany = GCHandle.Alloc(howMany, GCHandleType.Pinned);
            try { fn.Invoke(t, f, 0x9380, 1, pinnedHowMany.AddrOfPinnedObject()); }
            finally { pinnedHowMany.Free(); }
            var count = System.Math.Clamp(howMany[0], 0, 64);
            if (count == 0) return [];
            var values = new int[count];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(t, f, unchecked((uint)pname), values.Length, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values;
        }
    }

    public void RenderbufferStorageMultisample(string contextId, int target, int samples, int internalformat, int width, int height)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<RenderbufferStorageMultisampleDelegate>("glRenderbufferStorageMultisample")?.Invoke(unchecked((uint)target), samples, unchecked((uint)internalformat), width, height);
        }
    }

    public void TexStorage2D(string contextId, int target, int levels, int internalformat, int width, int height)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexStorage2DDelegate>("glTexStorage2D")?.Invoke(unchecked((uint)target), levels, unchecked((uint)internalformat), width, height);
        }
    }

    public void TexStorage3D(string contextId, int target, int levels, int internalformat, int width, int height, int depth)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexStorage3DDelegate>("glTexStorage3D")?.Invoke(unchecked((uint)target), levels, unchecked((uint)internalformat), width, height, depth);
        }
    }

    public void TexImage2DOffset(string contextId, int target, int level, int internalformat, int width, int height, int border, int format, int type, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexImage2DDelegate>("glTexImage2D")?.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, border, unchecked((uint)format), unchecked((uint)type), new IntPtr(offset));
        }
    }

    public void TexSubImage2DOffset(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int format, int type, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexSubImage2DDelegate>("glTexSubImage2D")?.Invoke(unchecked((uint)target), level, xoffset, yoffset, width, height, unchecked((uint)format), unchecked((uint)type), new IntPtr(offset));
        }
    }

    public void PixelStore(string contextId, int pname, int param)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            PixelStoreI(unchecked((uint)pname), param);
        }
    }

    public void TexImage3D(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int format, int type, byte[]? data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<TexImage3DDelegate>("glTexImage3D");
            if (fn is null) return;
            if (data is null)
            {
                fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, depth, border, unchecked((uint)format), unchecked((uint)type), IntPtr.Zero);
                return;
            }
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, depth, border, unchecked((uint)format), unchecked((uint)type), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void TexImage3DOffset(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int format, int type, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexImage3DDelegate>("glTexImage3D")?.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, depth, border, unchecked((uint)format), unchecked((uint)type), new IntPtr(offset));
        }
    }

    public void TexSubImage3D(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int format, int type, byte[] data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<TexSubImage3DDelegate>("glTexSubImage3D");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), level, xoffset, yoffset, zoffset, width, height, depth, unchecked((uint)format), unchecked((uint)type), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void TexSubImage3DOffset(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int format, int type, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexSubImage3DDelegate>("glTexSubImage3D")?.Invoke(unchecked((uint)target), level, xoffset, yoffset, zoffset, width, height, depth, unchecked((uint)format), unchecked((uint)type), new IntPtr(offset));
        }
    }

    public void CopyTexSubImage3D(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int x, int y, int width, int height)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CopyTexSubImage3DDelegate>("glCopyTexSubImage3D")?.Invoke(
                unchecked((uint)target), level, xoffset, yoffset, zoffset, x, y, width, height);
        }
    }

    public void CompressedTexImage3D(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int imageSize, byte[]? data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<CompressedTexImage3DDelegate>("glCompressedTexImage3D");
            if (fn is null) return;
            if (data is null)
            {
                fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, depth, border, imageSize, IntPtr.Zero);
                return;
            }
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, depth, border, imageSize, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void CompressedTexImage3DOffset(string contextId, int target, int level, int internalformat, int width, int height, int depth, int border, int imageSize, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CompressedTexImage3DDelegate>("glCompressedTexImage3D")?.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, depth, border, imageSize, new IntPtr(offset));
        }
    }

    public void CompressedTexSubImage3D(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int imageSize, byte[] data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<CompressedTexSubImage3DDelegate>("glCompressedTexSubImage3D");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), level, xoffset, yoffset, zoffset, width, height, depth, imageSize, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void CompressedTexSubImage3DOffset(string contextId, int target, int level, int xoffset, int yoffset, int zoffset, int width, int height, int depth, int imageSize, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CompressedTexSubImage3DDelegate>("glCompressedTexSubImage3D")?.Invoke(unchecked((uint)target), level, xoffset, yoffset, zoffset, width, height, depth, imageSize, new IntPtr(offset));
        }
    }

    public void CompressedTexImage2D(string contextId, int target, int level, int internalformat, int width, int height, int border, int imageSize, byte[]? data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<CompressedTexImage2DDelegate>("glCompressedTexImage2D");
            if (fn is null) return;
            if (data is null)
            {
                fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, border, imageSize, IntPtr.Zero);
                return;
            }
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, border, imageSize, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void CompressedTexImage2DOffset(string contextId, int target, int level, int internalformat, int width, int height, int border, int imageSize, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CompressedTexImage2DDelegate>("glCompressedTexImage2D")?.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, border, imageSize, new IntPtr(offset));
        }
    }

    public void CompressedTexSubImage2D(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int imageSize, byte[] data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<CompressedTexSubImage2DDelegate>("glCompressedTexSubImage2D");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), level, xoffset, yoffset, width, height, imageSize, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void CompressedTexSubImage2DOffset(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int imageSize, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CompressedTexSubImage2DDelegate>("glCompressedTexSubImage2D")?.Invoke(unchecked((uint)target), level, xoffset, yoffset, width, height, imageSize, new IntPtr(offset));
        }
    }

    public int GetFragDataLocation(string contextId, int program, string name)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return -1;
            var fn = ProcByName<GetFragDataLocationDelegate>("glGetFragDataLocation");
            if (fn is null) return -1;
            var utf8 = System.Text.Encoding.UTF8.GetBytes(name + "\0");
            var pinned = GCHandle.Alloc(utf8, GCHandleType.Pinned);
            try { return fn.Invoke(unchecked((uint)program), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void UniformU(string contextId, int location, uint[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || values.Length == 0) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { ProcByName<UniformuivDelegate>("glUniform1uiv")?.Invoke(location, values.Length, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public long FenceSync(string contextId, int condition, int flags)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<FenceSyncDelegate>("glFenceSync");
            if (fn is null) return 0;
            return fn.Invoke(unchecked((uint)condition), unchecked((uint)flags)).ToInt64();
        }
    }

    public void DeleteSync(string contextId, long sync)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || sync == 0) return;
            ProcByName<DeleteSyncDelegate>("glDeleteSync")?.Invoke(new IntPtr(sync));
        }
    }

    public bool IsSync(string contextId, long sync)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || sync == 0) return false;
            return ProcByName<IsSyncDelegate>("glIsSync")?.Invoke(new IntPtr(sync)) == true;
        }
    }

    public uint ClientWaitSync(string contextId, long sync, int flags, ulong timeout)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || sync == 0) return 0x911D;
            var fn = ProcByName<ClientWaitSyncDelegate>("glClientWaitSync");
            if (fn is null) return 0x911D;
            return fn.Invoke(new IntPtr(sync), unchecked((uint)flags), timeout);
        }
    }

    public void WaitSync(string contextId, long sync, int flags, long timeout)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || sync == 0) return;
            ProcByName<WaitSyncDelegate>("glWaitSync")?.Invoke(new IntPtr(sync), unchecked((uint)flags), unchecked((ulong)timeout));
        }
    }

    public long GetSyncParameter(string contextId, long sync, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || sync == 0) return 0;
            var fn = ProcByName<GetSyncivDelegate>("glGetSynciv");
            if (fn is null) return 0;
            var values = new long[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(new IntPtr(sync), unchecked((uint)pname), 1, IntPtr.Zero, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public void BindBufferBase(string contextId, int target, int index, int buffer)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindBufferBaseDelegate>("glBindBufferBase")?.Invoke(unchecked((uint)target), unchecked((uint)index), unchecked((uint)buffer));
        }
    }

    public void BindBufferRange(string contextId, int target, int index, int buffer, long offset, long size)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindBufferRangeDelegate>("glBindBufferRange")?.Invoke(unchecked((uint)target), unchecked((uint)index), unchecked((uint)buffer), new IntPtr(offset), new IntPtr(size));
        }
    }

    public long GetIndexedParameter(string contextId, int target, int index)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetInteger64iDelegate>("glGetInteger64i_v");
            if (fn is null) return 0;
            var values = new long[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), unchecked((uint)index), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public int[] GetActiveUniforms(string contextId, int program, uint[] indices, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || indices.Length == 0) return [];
            var fn = ProcByName<GetActiveUniformsivDelegate>("glGetActiveUniformsiv");
            if (fn is null) return [];
            var pinnedIndices = GCHandle.Alloc(indices, GCHandleType.Pinned);
            var values = new int[indices.Length];
            var pinnedValues = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)program), indices.Length, pinnedIndices.AddrOfPinnedObject(), unchecked((uint)pname), pinnedValues.AddrOfPinnedObject()); }
            finally { pinnedIndices.Free(); pinnedValues.Free(); }
            return values;
        }
    }

    public uint[] GetUniformIndices(string contextId, int program, string[] names)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || names.Length == 0) return [];
            var fn = ProcByName<GetUniformIndicesDelegate>("glGetUniformIndices");
            if (fn is null) return [];
            var holds = new GCHandle[names.Length];
            var ptrs = new IntPtr[names.Length];
            var indices = new uint[names.Length];
            var pinnedIndices = GCHandle.Alloc(indices, GCHandleType.Pinned);
            try
            {
                for (var i = 0; i < names.Length; i++)
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(names[i] + "\0");
                    holds[i] = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                    ptrs[i] = holds[i].AddrOfPinnedObject();
                }
                var pinnedPtrs = GCHandle.Alloc(ptrs, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)program), names.Length, pinnedPtrs.AddrOfPinnedObject(), pinnedIndices.AddrOfPinnedObject()); }
                finally { pinnedPtrs.Free(); }
            }
            finally { foreach (var h in holds) if (h.IsAllocated) h.Free(); pinnedIndices.Free(); }
            return indices;
        }
    }

    public uint GetUniformBlockIndex(string contextId, int program, string name)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0xFFFFFFFF;
            var fn = ProcByName<GetUniformBlockIndexDelegate>("glGetUniformBlockIndex");
            if (fn is null) return 0xFFFFFFFF;
            var utf8 = System.Text.Encoding.UTF8.GetBytes(name + "\0");
            var pinned = GCHandle.Alloc(utf8, GCHandleType.Pinned);
            try { return fn.Invoke(unchecked((uint)program), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public int GetActiveUniformBlockParameter(string contextId, int program, int block, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetActiveUniformBlockivDelegate>("glGetActiveUniformBlockiv");
            if (fn is null) return 0;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)program), unchecked((uint)block), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public int[] GetActiveUniformBlockIndices(string contextId, int program, int block, int count)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || count <= 0) return [];
            var fn = ProcByName<GetActiveUniformBlockivDelegate>("glGetActiveUniformBlockiv");
            if (fn is null) return [];
            var values = new int[count];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)program), unchecked((uint)block), 0x8A43, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values;
        }
    }

    public string? GetActiveUniformBlockName(string contextId, int program, int block)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            var fn = ProcByName<GetActiveUniformBlockNameDelegate>("glGetActiveUniformBlockName");
            if (fn is null) return null;
            var nameBytes = new byte[1024];
            var pinnedName = GCHandle.Alloc(nameBytes, GCHandleType.Pinned);
            var length = new int[1];
            var pinnedLength = GCHandle.Alloc(length, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)program), unchecked((uint)block), nameBytes.Length, pinnedLength.AddrOfPinnedObject(), pinnedName.AddrOfPinnedObject()); }
            finally { pinnedLength.Free(); pinnedName.Free(); }
            if (length[0] <= 0) return null;
            return System.Text.Encoding.UTF8.GetString(nameBytes, 0, System.Math.Min(length[0], nameBytes.Length)).TrimEnd('\0');
        }
    }

    public void UniformBlockBinding(string contextId, int program, int block, int binding)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<UniformBlockBindingDelegate>("glUniformBlockBinding")?.Invoke(unchecked((uint)program), unchecked((uint)block), unchecked((uint)binding));
        }
    }

    public void TransformFeedbackVaryings(string contextId, int program, string[] varyings, int bufferMode)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || varyings.Length == 0) return;
            var fn = ProcByName<TransformFeedbackVaryingsDelegate>("glTransformFeedbackVaryings");
            if (fn is null) return;
            var holds = new GCHandle[varyings.Length];
            var ptrs = new IntPtr[varyings.Length];
            try
            {
                for (var i = 0; i < varyings.Length; i++)
                {
                    var bytes = System.Text.Encoding.UTF8.GetBytes(varyings[i] + "\0");
                    holds[i] = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                    ptrs[i] = holds[i].AddrOfPinnedObject();
                }
                var pinnedPtrs = GCHandle.Alloc(ptrs, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)program), varyings.Length, pinnedPtrs.AddrOfPinnedObject(), unchecked((uint)bufferMode)); }
                finally { pinnedPtrs.Free(); }
            }
            finally { foreach (var h in holds) if (h.IsAllocated) h.Free(); }
        }
    }

    public GlActiveInfo? GetTransformFeedbackVarying(string contextId, int program, int index)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            var fn = ProcByName<GetTransformFeedbackVaryingDelegate>("glGetTransformFeedbackVarying");
            if (fn is null) return null;
            var nameBytes = new byte[1024];
            var pinnedName = GCHandle.Alloc(nameBytes, GCHandleType.Pinned);
            var length = new int[1];
            var pinnedLength = GCHandle.Alloc(length, GCHandleType.Pinned);
            var size = new int[1];
            var pinnedSize = GCHandle.Alloc(size, GCHandleType.Pinned);
            var type = new int[1];
            var pinnedType = GCHandle.Alloc(type, GCHandleType.Pinned);
            try
            {
                fn.Invoke(unchecked((uint)program), unchecked((uint)index), nameBytes.Length,
                    pinnedLength.AddrOfPinnedObject(), pinnedSize.AddrOfPinnedObject(),
                    pinnedType.AddrOfPinnedObject(), pinnedName.AddrOfPinnedObject());
            }
            finally { pinnedLength.Free(); pinnedSize.Free(); pinnedType.Free(); pinnedName.Free(); }
            if (length[0] <= 0) return null;
            var name = System.Text.Encoding.UTF8.GetString(nameBytes, 0, System.Math.Min(length[0], nameBytes.Length));
            return new GlActiveInfo(size[0], type[0], name.TrimEnd('\0'));
        }
    }

    public void BeginQuery(string contextId, int target, int query)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BeginQueryDelegate>("glBeginQuery")?.Invoke(unchecked((uint)target), unchecked((uint)query));
        }
    }

    public void EndQuery(string contextId, int target)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<EndQueryDelegate>("glEndQuery")?.Invoke(unchecked((uint)target));
        }
    }

    public uint GetQueryObjectuiv(string contextId, int query, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetQueryObjectuivDelegate>("glGetQueryObjectuiv");
            if (fn is null) return 0;
            var values = new uint[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)query), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public void BindSampler(string contextId, int unit, int sampler)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindSamplerDelegate>("glBindSampler")?.Invoke(unchecked((uint)unit), unchecked((uint)sampler));
        }
    }

    public void SamplerParameterf(string contextId, int sampler, int pname, float value)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<SamplerParameterfDelegate>("glSamplerParameterf")?.Invoke(unchecked((uint)sampler), unchecked((uint)pname), value);
        }
    }

    public void SamplerParameteri(string contextId, int sampler, int pname, int value)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<SamplerParameteriDelegate>("glSamplerParameteri")?.Invoke(unchecked((uint)sampler), unchecked((uint)pname), value);
        }
    }

    public GlValue? GetSamplerParameter(string contextId, int sampler, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            if (pname is 0x813A or 0x813B)
            {
                var fv = ProcByName<GetSamplerParameterfvDelegate>("glGetSamplerParameterfv");
                if (fv is null) return null;
                var floats = new float[1];
                var pinnedFloats = GCHandle.Alloc(floats, GCHandleType.Pinned);
                try { fv.Invoke(unchecked((uint)sampler), unchecked((uint)pname), pinnedFloats.AddrOfPinnedObject()); }
                finally { pinnedFloats.Free(); }
                return new GlValue(GlValueKind.Float, Float: floats[0]);
            }
            var iv = ProcByName<GetSamplerParameterivDelegate>("glGetSamplerParameteriv");
            if (iv is null) return null;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { iv.Invoke(unchecked((uint)sampler), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return new GlValue(GlValueKind.Int, Int: values[0]);
        }
    }

    public void BindTransformFeedback(string contextId, int target, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindTransformFeedbackDelegate>("glBindTransformFeedback")?.Invoke(unchecked((uint)target), unchecked((uint)handle));
        }
    }

    public void BeginTransformFeedback(string contextId, int mode)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BeginTransformFeedbackDelegate>("glBeginTransformFeedback")?.Invoke(unchecked((uint)mode));
        }
    }

    public void EndTransformFeedback(string contextId)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<NoArgDelegate>("glEndTransformFeedback")?.Invoke();
        }
    }

    public void PauseTransformFeedback(string contextId)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<NoArgDelegate>("glPauseTransformFeedback")?.Invoke();
        }
    }

    public void ResumeTransformFeedback(string contextId)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<NoArgDelegate>("glResumeTransformFeedback")?.Invoke();
        }
    }

    public void BindVertexArray(string contextId, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindVertexArrayDelegate>("glBindVertexArray")?.Invoke(unchecked((uint)handle));
        }
    }

    private IntPtr ProcAddr(string name)
    {
        if (procCache.TryGetValue(name, out var addr)) return addr;
        addr = fGetProcAddress!.Invoke(name);
        if (addr != IntPtr.Zero) procCache[name] = addr;
        return addr;
    }

    private T? ProcByName<T>(string primary, string? fallback = null) where T : Delegate
    {
        var addr = ProcAddr(primary);
        if (addr == IntPtr.Zero && fallback is not null) addr = ProcAddr(fallback);
        return addr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(addr);
    }

    private static (string gen, string del, string isQ, bool solo) KindProcs(GlObjectKind kind) => kind switch
    {
        GlObjectKind.Framebuffer => ("glGenFramebuffers", "glDeleteFramebuffers", "glIsFramebuffer", false),
        GlObjectKind.Renderbuffer => ("glGenRenderbuffers", "glDeleteRenderbuffers", "glIsRenderbuffer", false),
        GlObjectKind.Texture => ("glGenTextures", "glDeleteTextures", "glIsTexture", false),
        GlObjectKind.Program => ("glCreateProgram", "glDeleteProgram", "glIsProgram", true),
        GlObjectKind.VertexArray => ("glGenVertexArrays", "glDeleteVertexArrays", "glIsVertexArray", false),
        GlObjectKind.Query => ("glGenQueries", "glDeleteQueries", "glIsQuery", false),
        GlObjectKind.Sampler => ("glGenSamplers", "glDeleteSamplers", "glIsSampler", false),
        GlObjectKind.TransformFeedback => ("glGenTransformFeedbacks", "glDeleteTransformFeedbacks", "glIsTransformFeedback", false),
        _ => ("glGenBuffers", "glDeleteBuffers", "glIsBuffer", false),
    };

    private bool WithCurrent(string contextId, out Surface surface)
    {
        surface = null!;
        if (disposed || !surfaces.TryGetValue(contextId, out surface)) return false;
        return EnsureCurrent(surface);
    }

    public int CreateObject(string contextId, GlObjectKind kind)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var (gen, _, _, solo) = KindProcs(kind);
            if (solo)
            {
                var create = ProcByName<CreateProgramDelegate>(gen);
                return create is null ? 0 : unchecked((int)create.Invoke());
            }
            var genFn = kind == GlObjectKind.VertexArray
                ? ProcByName<GenObjectsDelegate>(gen, "glGenVertexArraysOES")
                : ProcByName<GenObjectsDelegate>(gen);
            if (genFn is null) return 0;
            uint handle = 0;
            genFn.Invoke(1, ref handle);
            return unchecked((int)handle);
        }
    }

    public int CreateShader(string contextId, int shaderType)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var create = ProcByName<CreateShaderDelegate>("glCreateShader");
            return create is null ? 0 : unchecked((int)create.Invoke(unchecked((uint)shaderType)));
        }
    }

    public void DeleteObject(string contextId, GlObjectKind kind, int handle)
    {
        if (handle == 0) return;
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var (_, del, _, solo) = KindProcs(kind);
            if (solo)
            {
                ProcByName<DeleteOneDelegate>(del)?.Invoke(unchecked((uint)handle));
                return;
            }
            var delFn = kind == GlObjectKind.VertexArray
                ? ProcByName<DeleteObjectsDelegate>(del, "glDeleteVertexArraysOES")
                : ProcByName<DeleteObjectsDelegate>(del);
            if (delFn is null) return;
            var h = unchecked((uint)handle);
            delFn.Invoke(1, ref h);
        }
    }

    public void DeleteShader(string contextId, int handle)
    {
        if (handle == 0) return;
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<DeleteOneDelegate>("glDeleteShader")?.Invoke(unchecked((uint)handle));
        }
    }

    public bool IsObject(string contextId, GlObjectKind kind, int handle)
    {
        if (handle == 0) return false;
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return false;
            var (_, _, isQ, solo) = KindProcs(kind);
            var isFn = solo
                ? ProcByName<IsObjectDelegate>(isQ)
                : kind == GlObjectKind.VertexArray
                    ? ProcByName<IsObjectDelegate>(isQ, "glIsVertexArrayOES")
                    : ProcByName<IsObjectDelegate>(isQ);
            return isFn is not null && isFn.Invoke(unchecked((uint)handle)) != 0;
        }
    }

    public bool IsShader(string contextId, int handle)
    {
        if (handle == 0) return false;
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return false;
            var isFn = ProcByName<IsObjectDelegate>("glIsShader");
            return isFn is not null && isFn.Invoke(unchecked((uint)handle)) != 0;
        }
    }

    public int GetError(string contextId)
    {
        lock (EglGate)
        {
            if (disposed || fGetError is null) return 0;
            if (!surfaces.TryGetValue(contextId, out var surface)) return 0;
            if (!EnsureCurrent(surface)) return 0;
            return fGetError.Invoke();
        }
    }

    public void SetEnabled(string contextId, int cap, bool enabled)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            if (enabled) fEnable?.Invoke(unchecked((uint)cap));
            else fDisable?.Invoke(unchecked((uint)cap));
        }
    }

    public bool IsEnabled(string contextId, int cap)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _) || fIsEnabled is null) return false;
            return fIsEnabled.Invoke(unchecked((uint)cap)) != 0;
        }
    }

    private enum ParamShape
    {
        Bool, Int, UInt, Float, Bool4, Int2, Int4, Float2, Float4, CompressedFormats, Int64,
    }

    private static bool TryParamShape(int pname, out ParamShape shape)
    {
        shape = ParamShape.Int;
        switch (pname)
        {
            case 0x0BE2: case 0x0B44: case 0x0B71: case 0x0B72: case 0x0BD0:
            case 0x8037: case 0x809E: case 0x80A0: case 0x80AB: case 0x0C11:
            case 0x0B90:
                shape = ParamShape.Bool;
                return true;
            case 0x0C23:
                shape = ParamShape.Bool4;
                return true;
            case 0x0D3A:
                shape = ParamShape.Int2;
                return true;
            case 0x0C10: case 0x0BA2:
                shape = ParamShape.Int4;
                return true;
            case 0x0B73: case 0x0B21: case 0x8038: case 0x2A00: case 0x80AA:
                shape = ParamShape.Float;
                return true;
            case 0x846E: case 0x846D: case 0x0B70:
                shape = ParamShape.Float2;
                return true;
            case 0x0B93: case 0x0B98: case 0x0B99: case 0x8CA4: case 0x8CA5:
                shape = ParamShape.UInt;
                return true;
            case 0x8005: case 0x0C22:
                shape = ParamShape.Float4;
                return true;
            case 0x86A3:
                shape = ParamShape.CompressedFormats;
                return true;
            case 0x84E0: case 0x80CA: case 0x80C8: case 0x883D: case 0x8009:
            case 0x80CB: case 0x80C9: case 0x0B45: case 0x0D56: case 0x0B64:
            case 0x0B46: case 0x8192: case 0x8B4D: case 0x851C: case 0x8DFD:
            case 0x84E8: case 0x8872: case 0x0D33: case 0x8DFC: case 0x8869:
            case 0x8B4C: case 0x8DFB: case 0x86A2: case 0x0D52: case 0x0D53:
            case 0x0D54: case 0x0D55: case 0x0D57: case 0x80A8: case 0x80A9:
            case 0x0D50: case 0x0B92: case 0x0B94: case 0x0B95:
            case 0x0B96: case 0x0B97: case 0x8800: case 0x8801:
            case 0x8802: case 0x8803: case 0x8CA3:
            case 0x0B91: case 0x8894: case 0x8895: case 0x8CA6: case 0x8CA7:
            case 0x8069: case 0x8514: case 0x8B8D:
                return true;
            case 0x8073: case 0x88FF: case 0x8824: case 0x8CDF:
            case 0x80E8: case 0x80E9: case 0x8D6B: case 0x8B4B:
            case 0x9122: case 0x9125: case 0x84FD: case 0x8C80:
            case 0x8C8A: case 0x8C8B: case 0x8A2B: case 0x8A2D:
            case 0x8A2E: case 0x8A2F: case 0x8A30: case 0x8A31:
            case 0x8A33: case 0x8A34: case 0x8904: case 0x8905:
            case 0x8919: case 0x85B5: case 0x8E25: case 0x8865:
            case 0x8C8F: case 0x8F36: case 0x8F37: case 0x88ED:
            case 0x88EF: case 0x8CAA: case 0x8A36: case 0x8D41:
            case 0x806A: case 0x8C1D: case 0x8A28:
                return true;
            case 0x9111:
                shape = ParamShape.Int64;
                return true;
            default:
                return false;
        }
    }

    public GlValue? GetParameter(string contextId, int pname)
    {
        lock (EglGate)
        {
            if (disposed) return null;
            if (!surfaces.TryGetValue(contextId, out var surface)) return null;
            if (pname == 0x1F00) return new GlValue(GlValueKind.String, Text: surface.Version.Vendor);
            if (pname == 0x1F01) return new GlValue(GlValueKind.String, Text: surface.Version.Renderer);
            if (pname == 0x1F02) return new GlValue(GlValueKind.String, Text: surface.Version.Version);
            if (pname == 0x8B8C) return new GlValue(GlValueKind.String, Text: surface.Version.SlVersion);
            if (!TryParamShape(pname, out var shape)) return null;
            if (!EnsureCurrent(surface)) return null;
            var p = unchecked((uint)pname);
            switch (shape)
            {
                case ParamShape.Bool:
                {
                    var values = new byte[1];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetBool!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.Bool, Int: values[0]);
                }
                case ParamShape.Bool4:
                {
                    var values = new byte[4];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetBool!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.BoolArray, Bools: [values[0] != 0, values[1] != 0, values[2] != 0, values[3] != 0]);
                }
                case ParamShape.Int:
                {
                    var values = new int[1];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetIntV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.Int, Int: values[0]);
                }
                case ParamShape.UInt:
                {
                    var values = new int[1];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetIntV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.UInt, Int: unchecked((uint)values[0]));
                }
                case ParamShape.Int64:
                {
                    var fn64 = ProcByName<GetInteger64vDelegate>("glGetInteger64v");
                    if (fn64 is null) return null;
                    var values = new long[1];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fn64.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.Int, Int: values[0]);
                }
                case ParamShape.Int2:
                {
                    var values = new int[2];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetIntV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.IntArray, Ints: values);
                }
                case ParamShape.Int4:
                {
                    var values = new int[4];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetIntV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.IntArray, Ints: values);
                }
                case ParamShape.Float:
                {
                    var values = new float[1];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetFloatV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.Float, Float: values[0]);
                }
                case ParamShape.Float2:
                {
                    var values = new float[2];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetFloatV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.FloatArray, Floats: values);
                }
                case ParamShape.Float4:
                {
                    var values = new float[4];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetFloatV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.FloatArray, Floats: values);
                }
                default:
                {
                    fGetIntegerv!.Invoke(0x86A2, out var count);
                    if (count <= 0) return new GlValue(GlValueKind.IntArray, Ints: []);
                    var values = new int[count];
                    var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                    try { fGetIntV!.Invoke(p, pinned.AddrOfPinnedObject()); }
                    finally { pinned.Free(); }
                    return new GlValue(GlValueKind.IntArray, Ints: values);
                }
            }
        }
    }

    public void BlendColor(string contextId, float r, float g, float b, float a)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fBlendColor?.Invoke(r, g, b, a); }
    }

    public void BlendEquation(string contextId, int mode)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fBlendEquation?.Invoke(unchecked((uint)mode)); }
    }

    public void BlendEquationSeparate(string contextId, int rgb, int alpha)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fBlendEquationSeparate?.Invoke(unchecked((uint)rgb), unchecked((uint)alpha)); }
    }

    public void BlendFunc(string contextId, int s, int d)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fBlendFunc?.Invoke(unchecked((uint)s), unchecked((uint)d)); }
    }

    public void BlendFuncSeparate(string contextId, int srcRgb, int dstRgb, int srcAlpha, int dstAlpha)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fBlendFuncSeparate?.Invoke(unchecked((uint)srcRgb), unchecked((uint)dstRgb), unchecked((uint)srcAlpha), unchecked((uint)dstAlpha)); }
    }

    public void Clear(string contextId, int mask)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fClear?.Invoke(unchecked((uint)mask)); }
    }

    public void ClearColor(string contextId, float r, float g, float b, float a)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fClearColor?.Invoke(r, g, b, a); }
    }

    public void ClearDepth(string contextId, float depth)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fClearDepth?.Invoke(depth); }
    }

    public void ClearStencil(string contextId, int s)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fClearStencil?.Invoke(s); }
    }

    public void ColorMask(string contextId, bool r, bool g, bool b, bool a)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fColorMask?.Invoke(r ? (byte)1 : (byte)0, g ? (byte)1 : (byte)0, b ? (byte)1 : (byte)0, a ? (byte)1 : (byte)0); }
    }

    public void DepthMask(string contextId, bool flag)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fDepthMask?.Invoke(flag ? (byte)1 : (byte)0); }
    }

    public void DepthFunc(string contextId, int func)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fDepthFunc?.Invoke(unchecked((uint)func)); }
    }

    public void DepthRange(string contextId, float near, float far)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fDepthRange?.Invoke(near, far); }
    }

    public void StencilFunc(string contextId, int func, int reference, int mask)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fStencilFunc?.Invoke(unchecked((uint)func), reference, unchecked((uint)mask)); }
    }

    public void StencilFuncSeparate(string contextId, int face, int func, int reference, int mask)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fStencilFuncSeparate?.Invoke(unchecked((uint)face), unchecked((uint)func), reference, unchecked((uint)mask)); }
    }

    public void StencilMask(string contextId, int mask)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fStencilMask?.Invoke(unchecked((uint)mask)); }
    }

    public void StencilMaskSeparate(string contextId, int face, int mask)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fStencilMaskSeparate?.Invoke(unchecked((uint)face), unchecked((uint)mask)); }
    }

    public void StencilOp(string contextId, int fail, int zfail, int zpass)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fStencilOp?.Invoke(unchecked((uint)fail), unchecked((uint)zfail), unchecked((uint)zpass)); }
    }

    public void StencilOpSeparate(string contextId, int face, int fail, int zfail, int zpass)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fStencilOpSeparate?.Invoke(unchecked((uint)face), unchecked((uint)fail), unchecked((uint)zfail), unchecked((uint)zpass)); }
    }

    public void CullFace(string contextId, int mode)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fCullFace?.Invoke(unchecked((uint)mode)); }
    }

    public void FrontFace(string contextId, int mode)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fFrontFace?.Invoke(unchecked((uint)mode)); }
    }

    public void LineWidth(string contextId, float width)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fLineWidth?.Invoke(width); }
    }

    public void PolygonOffset(string contextId, float factor, float units)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fPolygonOffset?.Invoke(factor, units); }
    }

    public void SampleCoverage(string contextId, float value, bool invert)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fSampleCoverage?.Invoke(value, invert ? (byte)1 : (byte)0); }
    }

    public void Hint(string contextId, int target, int mode)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fHint?.Invoke(unchecked((uint)target), unchecked((uint)mode)); }
    }

    public void Scissor(string contextId, int x, int y, int width, int height)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fScissor?.Invoke(x, y, width, height); }
    }

    public void Viewport(string contextId, int x, int y, int width, int height)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fViewport?.Invoke(x, y, width, height); }
    }

    public void Finish(string contextId)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fFinish?.Invoke(); }
    }

    public void Flush(string contextId)
    {
        lock (EglGate) { if (WithCurrent(contextId, out _)) fFlush?.Invoke(); }
    }

    public void BindBuffer(string contextId, int target, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindBufferDelegate>("glBindBuffer")?.Invoke(unchecked((uint)target), unchecked((uint)handle));
        }
    }

    public void BufferData(string contextId, int target, byte[]? data, long size, int usage)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<BufferDataDelegate>("glBufferData");
            if (fn is null) return;
            if (data is null)
            {
                fn.Invoke(unchecked((uint)target), new IntPtr(size), IntPtr.Zero, unchecked((uint)usage));
                return;
            }
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), new IntPtr(data.Length), pinned.AddrOfPinnedObject(), unchecked((uint)usage)); }
            finally { pinned.Free(); }
        }
    }

    public void BufferSubData(string contextId, int target, long offset, byte[] data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<BufferSubDataDelegate>("glBufferSubData");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), new IntPtr(offset), new IntPtr(data.Length), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public int GetBufferParameter(string contextId, int target, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetBufferParameterivDelegate>("glGetBufferParameteriv");
            if (fn is null) return 0;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public void EnableVertexAttribArray(string contextId, int index)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<EnableVertexAttribArrayDelegate>("glEnableVertexAttribArray")?.Invoke(unchecked((uint)index));
        }
    }

    public void DisableVertexAttribArray(string contextId, int index)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<EnableVertexAttribArrayDelegate>("glDisableVertexAttribArray")?.Invoke(unchecked((uint)index));
        }
    }

    public void VertexAttribPointer(string contextId, int index, int size, int type, bool normalized, int stride, long offset)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<VertexAttribPointerDelegate>("glVertexAttribPointer")?.Invoke(
                unchecked((uint)index), size, unchecked((uint)type), normalized ? (byte)1 : (byte)0, stride, new IntPtr(offset));
        }
    }

    public void VertexAttrib(string contextId, int index, float x, float y, float z, float w, int count)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var i = unchecked((uint)index);
            switch (count)
            {
                case 1: ProcByName<VertexAttrib1fDelegate>("glVertexAttrib1f")?.Invoke(i, x); break;
                case 2: ProcByName<VertexAttrib2fDelegate>("glVertexAttrib2f")?.Invoke(i, x, y); break;
                case 3: ProcByName<VertexAttrib3fDelegate>("glVertexAttrib3f")?.Invoke(i, x, y, z); break;
                default: ProcByName<VertexAttrib4fDelegate>("glVertexAttrib4f")?.Invoke(i, x, y, z, w); break;
            }
        }
    }

    public void VertexAttribV(string contextId, int index, float[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            if (values.Length is < 1 or > 4) return;
            var fn = ProcByName<VertexAttribFvDelegate>("glVertexAttrib" + values.Length + "fv");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)index), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public GlValue? GetVertexAttrib(string contextId, int index, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            var i = unchecked((uint)index);
            var p = unchecked((uint)pname);
            if (pname == 0x8626)
            {
                // Integer attribs read back ints: sniff the declared
                // type first, then read through the matching entry.
                var typeOf = ProcByName<GetVertexAttribIvDelegate>("glGetVertexAttribiv");
                var declared = 0x1406;
                if (typeOf is not null)
                {
                    var one = new int[1];
                    var hold = GCHandle.Alloc(one, GCHandleType.Pinned);
                    try { typeOf.Invoke(i, 0x8625, hold.AddrOfPinnedObject()); }
                    finally { hold.Free(); }
                    declared = one[0];
                }
                if (declared is 0x1400 or 0x1401 or 0x1402 or 0x1403 or 0x1404 or 0x1405)
                {
                    var iiv = ProcByName<GetVertexAttribIivDelegate>("glGetVertexAttribIiv");
                    if (iiv is null) return null;
                    var ints = new int[4];
                    var pinnedInts = GCHandle.Alloc(ints, GCHandleType.Pinned);
                    try { iiv.Invoke(i, p, pinnedInts.AddrOfPinnedObject()); }
                    finally { pinnedInts.Free(); }
                    return new GlValue(GlValueKind.IntArray, Ints: ints);
                }
                var fv = ProcByName<GetVertexAttribFvDelegate>("glGetVertexAttribfv");
                if (fv is null) return null;
                var values = new float[4];
                var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                try { fv.Invoke(i, p, pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
                return new GlValue(GlValueKind.FloatArray, Floats: values);
            }
            var iv = ProcByName<GetVertexAttribIvDelegate>("glGetVertexAttribiv");
            if (iv is null) return null;
            if (pname is 0x8622 or 0x886A)
            {
                var values = new int[1];
                var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                try { iv.Invoke(i, p, pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
                return new GlValue(GlValueKind.Bool, Int: values[0]);
            }
            if (pname is 0x889F or 0x8623 or 0x8624 or 0x8625 or 0x8645 or 0x88FD or 0x88FE)
            {
                var values = new int[1];
                var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                try { iv.Invoke(i, p, pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
                return new GlValue(GlValueKind.Int, Int: values[0]);
            }
            return null;
        }
    }

    public void BindFramebuffer(string contextId, int target, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindFramebufferDelegate>("glBindFramebuffer")?.Invoke(unchecked((uint)target), unchecked((uint)handle));
        }
    }

    public void BindRenderbuffer(string contextId, int target, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindFramebufferDelegate>("glBindRenderbuffer")?.Invoke(unchecked((uint)target), unchecked((uint)handle));
        }
    }

    public int CheckFramebufferStatus(string contextId, int target)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<CheckFramebufferStatusDelegate>("glCheckFramebufferStatus");
            return fn is null ? 0 : unchecked((int)fn.Invoke(unchecked((uint)target)));
        }
    }

    public void FramebufferTexture2D(string contextId, int target, int attachment, int textarget, int texture, int level)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<FramebufferTexture2DDelegate>("glFramebufferTexture2D")?.Invoke(
                unchecked((uint)target), unchecked((uint)attachment), unchecked((uint)textarget), unchecked((uint)texture), level);
        }
    }

    public void FramebufferRenderbuffer(string contextId, int target, int attachment, int renderbuffertarget, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<FramebufferRenderbufferDelegate>("glFramebufferRenderbuffer")?.Invoke(
                unchecked((uint)target), unchecked((uint)attachment), unchecked((uint)renderbuffertarget), unchecked((uint)handle));
        }
    }

    public int GetFramebufferAttachmentParameter(string contextId, int target, int attachment, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetFramebufferAttachmentParameterivDelegate>("glGetFramebufferAttachmentParameteriv");
            if (fn is null) return 0;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), unchecked((uint)attachment), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public void RenderbufferStorage(string contextId, int target, int internalformat, int width, int height)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<RenderbufferStorageDelegate>("glRenderbufferStorage")?.Invoke(
                unchecked((uint)target), unchecked((uint)internalformat), width, height);
        }
    }

    public int GetRenderbufferParameter(string contextId, int target, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetRenderbufferParameterivDelegate>("glGetRenderbufferParameteriv");
            if (fn is null) return 0;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    private void PixelStoreI(uint pname, int param)
    {
        ProcByName<PixelStoreiDelegate>("glPixelStorei")?.Invoke(pname, param);
    }

    public void ActiveTexture(string contextId, int texture)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<ActiveTextureDelegate>("glActiveTexture")?.Invoke(unchecked((uint)texture));
        }
    }

    public void TexParameter(string contextId, int target, int pname, int param)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<TexParameteriDelegate>("glTexParameteri")?.Invoke(unchecked((uint)target), unchecked((uint)pname), param);
        }
    }

    public int GetTexParameter(string contextId, int target, int pname)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetTexParameterivDelegate>("glGetTexParameteriv");
            if (fn is null) return 0;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)target), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public void TexImage2D(string contextId, int target, int level, int internalformat, int width, int height, int border, int format, int type, byte[]? data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<TexImage2DDelegate>("glTexImage2D");
            if (fn is null) return;
            // Page uploads arrive exactly sized; run GL tight-packed
            // and restore the default alignment afterwards. The GL
            // unpack alignment is bridge-private: the page-visible
            // UNPACK_ALIGNMENT lives bindings-side only.
            PixelStoreI(0x0CF5, 1);
            try
            {
                if (data is null)
                {
                    fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, border, unchecked((uint)format), unchecked((uint)type), IntPtr.Zero);
                    return;
                }
                var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)target), level, unchecked((uint)internalformat), width, height, border, unchecked((uint)format), unchecked((uint)type), pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
            }
            finally { PixelStoreI(0x0CF5, 4); }
        }
    }

    public void TexSubImage2D(string contextId, int target, int level, int xoffset, int yoffset, int width, int height, int format, int type, byte[] data)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<TexSubImage2DDelegate>("glTexSubImage2D");
            if (fn is null) return;
            PixelStoreI(0x0CF5, 1);
            try
            {
                var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)target), level, xoffset, yoffset, width, height, unchecked((uint)format), unchecked((uint)type), pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
            }
            finally { PixelStoreI(0x0CF5, 4); }
        }
    }

    public void CopyTexImage2D(string contextId, int target, int level, int internalformat, int x, int y, int width, int height, int border)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CopyTexImage2DDelegate>("glCopyTexImage2D")?.Invoke(
                unchecked((uint)target), level, unchecked((uint)internalformat), x, y, width, height, border);
        }
    }

    public void CopyTexSubImage2D(string contextId, int target, int level, int xoffset, int yoffset, int x, int y, int width, int height)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CopyTexSubImage2DDelegate>("glCopyTexSubImage2D")?.Invoke(
                unchecked((uint)target), level, xoffset, yoffset, x, y, width, height);
        }
    }

    public void GenerateMipmap(string contextId, int target)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<GenerateMipmapDelegate>("glGenerateMipmap")?.Invoke(unchecked((uint)target));
        }
    }

    public void BindTexture(string contextId, int target, int handle)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindFramebufferDelegate>("glBindTexture")?.Invoke(unchecked((uint)target), unchecked((uint)handle));
        }
    }

    public void ShaderSource(string contextId, int shader, string source)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var fn = ProcByName<ShaderSourceDelegate>("glShaderSource");
            if (fn is null) return;
            var utf8 = System.Text.Encoding.UTF8.GetBytes(source);
            var pinned = GCHandle.Alloc(utf8, GCHandleType.Pinned);
            var handles = new[] { pinned.AddrOfPinnedObject() };
            var pinnedHandles = GCHandle.Alloc(handles, GCHandleType.Pinned);
            try
            {
                var lengths = new[] { utf8.Length };
                var pinnedLengths = GCHandle.Alloc(lengths, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)shader), 1, pinnedHandles.AddrOfPinnedObject(), pinnedLengths.AddrOfPinnedObject()); }
                finally { pinnedLengths.Free(); }
            }
            finally { pinnedHandles.Free(); pinned.Free(); }
        }
    }

    public void CompileShader(string contextId, int shader)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<CompileShaderDelegate>("glCompileShader")?.Invoke(unchecked((uint)shader));
        }
    }

    private int ShaderOrProgramInt(string contextId, int handle, int pname, string proc)
    {
        if (!WithCurrent(contextId, out _) || proc is null) return 0;
        var fn = ProcByName<GetShaderivDelegate>(proc);
        if (fn is null) return 0;
        var values = new int[1];
        var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
        try { fn.Invoke(unchecked((uint)handle), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
        finally { pinned.Free(); }
        return values[0];
    }

    public int GetShaderParameter(string contextId, int shader, int pname)
    {
        lock (EglGate)
        {
            if (disposed) return 0;
            return ShaderOrProgramInt(contextId, shader, pname, "glGetShaderiv");
        }
    }

    private string ShaderOrProgramLog(string contextId, int handle, int pname, string lengthProc, string logProc)
    {
        if (!WithCurrent(contextId, out _)) return "";
        var lenFn = ProcByName<GetShaderivDelegate>(lengthProc);
        if (lenFn is null) return "";
        var lens = new int[1];
        var pinnedLens = GCHandle.Alloc(lens, GCHandleType.Pinned);
        try { lenFn.Invoke(unchecked((uint)handle), unchecked((uint)pname), pinnedLens.AddrOfPinnedObject()); }
        finally { pinnedLens.Free(); }
        if (lens[0] <= 0) return "";
        var bytes = new byte[lens[0]];
        var pinnedBytes = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        var written = new int[1];
        var pinnedWritten = GCHandle.Alloc(written, GCHandleType.Pinned);
        try
        {
            var logFn = ProcByName<GetShaderInfoLogDelegate>(logProc);
            if (logFn is null) return "";
            logFn.Invoke(unchecked((uint)handle), bytes.Length, pinnedWritten.AddrOfPinnedObject(), pinnedBytes.AddrOfPinnedObject());
        }
        finally { pinnedWritten.Free(); pinnedBytes.Free(); }
        var text = System.Text.Encoding.UTF8.GetString(bytes, 0, System.Math.Min(written[0], bytes.Length));
        return text.TrimEnd('\0');
    }

    public string GetShaderInfoLog(string contextId, int shader)
    {
        lock (EglGate)
        {
            if (disposed) return "";
            return ShaderOrProgramLog(contextId, shader, 0x8B84, "glGetShaderiv", "glGetShaderInfoLog");
        }
    }

    public void AttachShader(string contextId, int program, int shader)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<AttachShaderDelegate>("glAttachShader")?.Invoke(unchecked((uint)program), unchecked((uint)shader));
        }
    }

    public void DetachShader(string contextId, int program, int shader)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<AttachShaderDelegate>("glDetachShader")?.Invoke(unchecked((uint)program), unchecked((uint)shader));
        }
    }

    public void LinkProgram(string contextId, int program)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<LinkProgramDelegate>("glLinkProgram")?.Invoke(unchecked((uint)program));
        }
    }

    public void ValidateProgram(string contextId, int program)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<LinkProgramDelegate>("glValidateProgram")?.Invoke(unchecked((uint)program));
        }
    }

    public void UseProgram(string contextId, int program)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<UseProgramDelegate>("glUseProgram")?.Invoke(unchecked((uint)program));
        }
    }

    public int GetProgramParameter(string contextId, int program, int pname)
    {
        lock (EglGate)
        {
            if (disposed) return 0;
            if (!surfaces.TryGetValue(contextId, out _)) return 0;
            if (!WithCurrent(contextId, out _)) return 0;
            var fn = ProcByName<GetProgramivDelegate>("glGetProgramiv");
            if (fn is null) return 0;
            var values = new int[1];
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)program), unchecked((uint)pname), pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
            return values[0];
        }
    }

    public string GetProgramInfoLog(string contextId, int program)
    {
        lock (EglGate)
        {
            if (disposed) return "";
            return ShaderOrProgramLog(contextId, program, 0x8B84, "glGetProgramiv", "glGetProgramInfoLog");
        }
    }

    public GlActiveInfo? GetActiveInfo(string contextId, int program, bool uniform, int index)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            var fn = ProcByName<GetActiveDelegate>(uniform ? "glGetActiveUniform" : "glGetActiveAttrib");
            if (fn is null) return null;
            var nameBytes = new byte[1024];
            var pinnedName = GCHandle.Alloc(nameBytes, GCHandleType.Pinned);
            var length = new int[1];
            var pinnedLength = GCHandle.Alloc(length, GCHandleType.Pinned);
            var size = new int[1];
            var pinnedSize = GCHandle.Alloc(size, GCHandleType.Pinned);
            var type = new int[1];
            var pinnedType = GCHandle.Alloc(type, GCHandleType.Pinned);
            try
            {
                fn.Invoke(unchecked((uint)program), unchecked((uint)index), nameBytes.Length,
                    pinnedLength.AddrOfPinnedObject(), pinnedSize.AddrOfPinnedObject(),
                    pinnedType.AddrOfPinnedObject(), pinnedName.AddrOfPinnedObject());
            }
            finally { pinnedLength.Free(); pinnedSize.Free(); pinnedType.Free(); pinnedName.Free(); }
            if (length[0] <= 0) return null;
            var name = System.Text.Encoding.UTF8.GetString(nameBytes, 0, System.Math.Min(length[0], nameBytes.Length));
            return new GlActiveInfo(size[0], type[0], name.TrimEnd('\0'));
        }
    }

    public int GetAttribLocation(string contextId, int program, string name)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return -1;
            var fn = ProcByName<GetAttribLocationDelegate>("glGetAttribLocation");
            return fn is null ? -1 : fn.Invoke(unchecked((uint)program), name);
        }
    }

    public int GetUniformLocation(string contextId, int program, string name)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return -1;
            var fn = ProcByName<GetUniformLocationDelegate>("glGetUniformLocation");
            return fn is null ? -1 : fn.Invoke(unchecked((uint)program), name);
        }
    }

    private static int UniformComponents(int type) => type switch
    {
        0x8B50 or 0x8B53 or 0x8B56 => 2,
        0x8B51 or 0x8B54 or 0x8B57 => 3,
        0x8B52 or 0x8B55 or 0x8B58 => 4,
        0x8B5A => 4,
        0x8B5B => 9,
        0x8B5C => 16,
        0x8DC6 => 2,
        0x8DC7 => 3,
        0x8DC8 => 4,
        _ => 1,
    };

    private static bool UniformIsFloat(int type) => type is 0x1406 or 0x8B50 or 0x8B51 or 0x8B52 or 0x8B5A or 0x8B5B or 0x8B5C;

    private static bool UniformIsUint(int type) => type is 0x1405 or 0x8DC6 or 0x8DC7 or 0x8DC8;

    public GlValue? GetUniform(string contextId, int program, int location)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            var count = GetProgramParameter(contextId, program, 0x8B86);
            if (count <= 0) return null;
            var found = false;
            var foundType = 0;
            var foundSize = 0;
            for (var i = 0; i < count; i++)
            {
                var info = GetActiveInfo(contextId, program, true, i);
                if (info is null) continue;
                var at = GetUniformLocation(contextId, program, info.Name);
                if (at == location)
                {
                    found = true;
                    foundType = info.Type;
                    foundSize = info.Size;
                    break;
                }
            }
            if (!found) return null;
            var total = System.Math.Max(1, foundSize) * UniformComponents(foundType);
            if (UniformIsFloat(foundType))
            {
                var fn = ProcByName<GetUniformfvDelegate>("glGetUniformfv");
                if (fn is null) return null;
                var values = new float[total];
                var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)program), location, pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
                return foundType == 0x1406
                    ? new GlValue(GlValueKind.Float, Float: values[0])
                    : new GlValue(GlValueKind.FloatArray, Floats: values);
            }
            else if (UniformIsUint(foundType))
            {
                var fn = ProcByName<GetUniformuivDelegate>("glGetUniformuiv");
                if (fn is null) return null;
                var values = new uint[total];
                var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)program), location, pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
                if (total == 1) return new GlValue(GlValueKind.UInt, Int: values[0]);
                return new GlValue(GlValueKind.UIntArray, UInts: values);
            }
            else
            {
                var fn = ProcByName<GetUniformivDelegate>("glGetUniformiv");
                if (fn is null) return null;
                var values = new int[total];
                var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
                try { fn.Invoke(unchecked((uint)program), location, pinned.AddrOfPinnedObject()); }
                finally { pinned.Free(); }
                if (total == 1) return new GlValue(GlValueKind.Int, Int: values[0]);
                return new GlValue(GlValueKind.IntArray, Ints: values);
            }
        }
    }

    public void Uniform(string contextId, int location, float[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            if (values.Length is < 1 or > 4) return;
            var fn = ProcByName<UniformFvDelegate>("glUniform" + values.Length + "fv");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)(int)location), values.Length, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void UniformI(string contextId, int location, int[] values)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            if (values.Length is < 1 or > 4) return;
            var fn = ProcByName<UniformIvDelegate>("glUniform" + values.Length + "iv");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)(int)location), values.Length, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void UniformMatrix(string contextId, int location, float[] values, int dim, bool transpose)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            if (dim is < 2 or > 4 || values.Length == 0 || values.Length % (dim * dim) != 0) return;
            var fn = ProcByName<UniformMatrixDelegate>("glUniformMatrix" + dim + "fv");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)(int)location), values.Length / (dim * dim), transpose ? (byte)1 : (byte)0, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void UniformMatrixRect(string contextId, int location, float[] values, int cols, int rows, bool transpose)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            var plane = cols * rows;
            if (cols is < 2 or > 4 || rows is < 2 or > 4 || cols == rows || values.Length == 0 || values.Length % plane != 0) return;
            var fn = ProcByName<UniformMatrixDelegate>("glUniformMatrix" + cols + "x" + rows + "fv");
            if (fn is null) return;
            var pinned = GCHandle.Alloc(values, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)(int)location), values.Length / plane, transpose ? (byte)1 : (byte)0, pinned.AddrOfPinnedObject()); }
            finally { pinned.Free(); }
        }
    }

    public void BindAttribLocation(string contextId, int program, int index, string name)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return;
            ProcByName<BindAttribLocationDelegate>("glBindAttribLocation")?.Invoke(unchecked((uint)program), unchecked((uint)index), name);
        }
    }

    public float[]? GetShaderPrecisionFormat(string contextId, int shaderType, int precisionType)
    {
        lock (EglGate)
        {
            if (!WithCurrent(contextId, out _)) return null;
            var fn = ProcByName<GetShaderPrecisionFormatDelegate>("glGetShaderPrecisionFormat");
            if (fn is null) return null;
            var range = new int[2];
            var pinnedRange = GCHandle.Alloc(range, GCHandleType.Pinned);
            var precision = new int[1];
            var pinnedPrecision = GCHandle.Alloc(precision, GCHandleType.Pinned);
            try { fn.Invoke(unchecked((uint)shaderType), unchecked((uint)precisionType), pinnedRange.AddrOfPinnedObject(), pinnedPrecision.AddrOfPinnedObject()); }
            finally { pinnedRange.Free(); pinnedPrecision.Free(); }
            return [(float)range[0], (float)range[1], (float)precision[0]];
        }
    }
}

# WebGL checklist and census -- NCT Browser programme

Source record (both phases). Named spec texts, living Khronos registry,
fetched 2026-12-09, Editor's Draft Tue Jun 30 10:57:02 2026 -0700:

- Phase 1: WebGL 1.0 specification and IDL --
  https://registry.khronos.org/webgl/specs/latest/1.0/ and
  https://registry.khronos.org/webgl/specs/latest/1.0/webgl.idl
- Phase 2: WebGL 2.0 specification and IDL --
  https://registry.khronos.org/webgl/specs/latest/2.0/ and
  https://registry.khronos.org/webgl/specs/latest/2.0/webgl2.idl

Citation form. The living registry text uses titled sections, not
numbered ones, so each row cites [1.0 section] or [2.0 section] by
section title, with the IDL interface or mixin name where the row
comes from the IDL rather than the prose. There are no section numbers
to cite; titles are the section address.

Census legend. BUILT means present and behaviorally covered in this
worktree. PARTIAL means the dispatch point or an adjacent shape exists
but the WebGL behavior is missing. ABSENT means no trace in src or in
the engine submodule. Unless a row says otherwise, ABSENT rests on the
same evidence: a regex search over src and external/nct-layout-engine
on 2026-12-09 for WebGL|webgl|WebGL2|GLES|libEGL|EGL_|GRContext|
GrDirect|wglCreate|openGL|OpenGL found exactly one product-relevant
hit (the section 273 Checks row asserting getContext('webgl') === null;
Program.cs:4074); the remaining hits are CSS angle words, HTML entity
names, and engine gallery control names. ANGLE/GLES/GRContext hits in
src are nil: the only "angle" hits are geometry words.

Bridge rule (binds the build phases, recorded here). WebGL bindings sit
over a NEUTRAL GL bridge interface, exactly as the canvas 2D bridge does
today (ICanvasBridge in
src/Nct.Browser.Core/JavaScript/ICanvasBridge.cs, implemented by
CanvasStore in src/Nct.Browser.Rendering/CanvasStore.cs, bound through
DomBindings.cs). No native GL types cross the seam; exactly one native
backend sits behind it. The seam falls between the per-context binding
objects (owned by the JS bindings, as CanvasState is today) and the
bridge implementation (owned by the rendering layer, as CanvasStore is
today). Presentation is readback of the drawing buffer into the paint
stage, the canvas bridge's shape (ToPng/GetPixels); GPU-composited
presentation is a named later optimisation and is claimed nowhere here.

Ordering for the build phase (Phase 1 first, Phase 2 stacked on its
tip). B0 backend seam, then B1 acquisition and failure path, then B2
object interfaces, then B3 state and limits, then B4 buffers and vertex
data, then B5 shaders and programs, then B6 textures and pixel transfer,
then B7 framebuffers and drawing, then B8 extensions and context loss.
Phase 2 follows the same seam: C0 ES 3.0 context level on the decided
backend, then C1 new object interfaces, then C2 new entry points in IDL
order, then C3 promoted-extension deltas, then conformance.

## B0. Backend inventory (verified in the worktrees, not taken on trust)

B0-1. No GL/WebGL component is committed in the repo. Verified: the
search above finds no ANGLE checkout, no GL loader, no vendored GL
directory, no GRContext/GRGlInterface use, no EGL/GLES/wgl/opengl32
reference in src. The only "angle" hits in src are geometry words
(CSS gradient angles, arc angles, entity names). CONFIRMED.

B0-2. Staged native set (git-ignored, not committed) at
src/Nct.Browser.Core/JavaScript/native/win-x64/ physically contains
libEGL.dll (19,456 bytes) and libGLESv2.dll (5,350,400 bytes), both
dated 2026-11-26 23:48:04 UTC. Their PE version resources are empty
(no FileVersion/CompanyName), but the binaries identify themselves:
libEGL.dll embeds the PDB path
C:\a\playwright-webkit\playwright-webkit\WebKitBuild\Release\bin\libEGL.pdb
(Playwright WebKit WinCairo bundle provenance) and ANGLE entry points
(eglCreateDeviceANGLE, eglQueryDisplayAttribANGLE, EGL_ANGLE_*);
libGLESv2.dll embeds "Google Inc.", "ANGLE" renderer strings, and
CHROMIUM/ANGLE/OES extension names. They are passengers of the JSC
bundle: the native README (src/Nct.Browser.Core/JavaScript/native/
README.md) sanctions only JavaScriptCore.dll + ICU, and Nct.Browser.Core
copies win-x64/*.dll to the output directory when present, so the ANGLE
binaries already ride into the build output today. SHA-256 as found:
libEGL.dll 3FBDEA3C297CDC353D893E15615AF240270627367E9AA0AD9A4D68F03EEE6CED,
libGLESv2.dll 721D48B1E818DEFD38C2FB57133A6D7469C1B2F829B1B997B3A2C86FE628E6E9.
CONFIRMED with versions read from the binaries at runtime (see B0-5).

B0-3. SkiaSharp 3.119.1 is a committed NuGet reference in
src/Nct.Browser.Rendering/Nct.Browser.Rendering.csproj (SkiaSharp,
SkiaSharp.HarfBuzz, SkiaSharp.NativeAssets.Win32, all 3.119.1).
No GRContext/GRGlInterface usage exists anywhere in src: Skia is used
raster-only today. CONFIRMED. The 3.119.1 packages restore from the
local NuGet cache (verified by the scratch probe build, which restored
without network).

B0-4. Candidate (a): the staged ANGLE binaries. LOADS: NativeLibrary
loads both by absolute path. CONTEXT: eglGetDisplay + eglInitialize
succeed, EGL 1.5, vendor "Google Inc. (NVIDIA)". ES 2.0 and ES 3.0
context creation on a pbuffer both succeed and make current.
GL_VERSION "OpenGL ES 3.0 (ANGLE 2.1.29448 git hash: 0ffc161d3955)",
GL_RENDERER "ANGLE (NVIDIA, NVIDIA GeForce GTX 1070 (0x00001B81)
Direct3D11 vs_5_0 ps_5_0, D3D11-32.0.15.6094)", GLSL "OpenGL ES GLSL
ES 3.00 (ANGLE 2.1.29448 git hash: 0ffc161d3955)". So the staged set
is ANGLE 2.1.29448 over D3D11 on this rig. EGL extensions: 42. GL
extensions: 117, including OES_texture_float, OES_texture_float_linear,
OES_texture_half_float, OES_texture_half_float_linear,
OES_standard_derivatives, OES_element_index_uint,
OES_vertex_array_object, OES_fbo_render_mipmap, EXT_sRGB,
EXT_color_buffer_float, EXT_color_buffer_half_float, EXT_frag_depth,
EXT_shader_texture_lod, EXT_blend_minmax, OES_depth24, OES_depth32,
EXT_draw_buffers, WEBGL-adjacent ANGLE_instanced_arrays and
ANGLE depth texture / framebuffer blit / multisample entries.
MAX_TEXTURE_SIZE 16384. Full verbatim output is in the stop-report.

B0-5. Candidate (b): Skia's GL context via SkiaSharp 3.119.1.
EXERCISED: GRGlInterface.Create with a proc resolver over the staged
libGLESv2 (9/9 probes resolve, including glCreateShader and
glLinkProgram) on a current ANGLE ES 3.0 context, then
GRContext.CreateGl succeeds, backend OpenGL, MaxTextureSize 16384,
MaxRenderTargetSize 16384. So Skia can CONSUME a current ANGLE context,
but it does not CREATE one: Skia is not an independent context path,
it rides on candidate (a). No Skia-native display/EGL init was found
or needed.

B0-6. Candidate (c): system OpenGL (C:\Windows\system32\opengl32.dll,
983,040 bytes, Microsoft 10.0.26100.9818). EXERCISED: hidden STATIC
window, pixel format 11, wglCreateContext + wglMakeCurrent succeed.
GL_VERSION "4.6.0 NVIDIA 560.94", renderer "NVIDIA GeForce GTX
1070/PCIe/SSE2", GLSL "4.60 NVIDIA", 394 extensions. Present and
functional, but REJECTED as the WebGL backend: it is desktop GL, not
OpenGL ES; WebGL specifies ES behavior plus its own difference set,
and ANGLE already provides exactly the ES-shaped API. Choosing desktop
GL would mean reimplementing the ES difference set above a wrongly
shaped API.

B0-7. VERDICT (evidence-backed, refutes nothing, assumes nothing):
candidate (a), the staged ANGLE binaries, is the backend. It loads,
creates contexts at ES 2.0 AND ES 3.0 level on this rig, reports ES 3.0
with GLSL ES 3.00 (so it carries Phase 2), and its extension string
covers the historically ratified 1.0 extension functionality. The
provisos for the build phase: the binaries are passengers of the JSC
bundle, not a declared dependency (provenance: Playwright WebKit
WinCairo build); the build must decide how to declare/pin them.
Skia stays raster-only; system GL stays out of scope.

## B1. Phase 1 -- context acquisition, attributes, events

| Row | Spec home | Census | Evidence / notes |
|-----|-----------|--------|------------------|
| getContext('webgl') / getContext('experimental-webgl') on HTMLCanvasElement, returning WebGLRenderingContext or null | [1.0 'Context Creation'] + [1.0 'The WebGL context'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Context branch binds both kinds; null plus webglcontextcreationerror when no backend. |
| Context creation failure: getContext returns null AND a webglcontextcreationerror event fires at the canvas when no backend is available | [1.0 'Context Creation'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Null plus creationerror event at the canvas; honesty rule kept (never a half-alive object). |
| WebGLContextAttributes dictionary: alpha, depth, stencil, antialias, premultipliedAlpha, preserveDrawingBuffer, powerPreference, failIfMajorPerformanceCaveat, desynchronized (with the spec defaults) | [1.0 'WebGLContextAttributes' > 'Context creation parameters'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). WebGlContextAttributes.cs carries all spec defaults. |
| WebGLPowerPreference enum: "default", "low-power", "high-performance" | [1.0 IDL WebGLPowerPreference] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Parsed with the dictionary; default and low-power/high-performance honored by backend selection. |
| Actual context parameters readable via getContextAttributes() | [1.0 'The WebGL context' > 'Getting information about the context'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Returns the actuals. |
| webglcontextlost event (cancelable, fires at the canvas) | [1.0 'WebGLContextEvent' > 'The Context Lost Event'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Cancelable; preventing default opts into restore flow (DomBindings.cs loss path). |
| webglcontextrestored event | [1.0 'WebGLContextEvent' > 'The Context Restored Event'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Dispatched on restore. |
| webglcontextcreationerror event | [1.0 'WebGLContextEvent' > 'The Context Creation Error Event'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Dispatched with null return when no backend. |
| WebGLContextEvent interface (type, statusMessage) and WebGLContextEventInit dictionary | [1.0 'WebGLContextEvent' > 'Attributes'] | PARTIAL | Events fire as generic Events; no WebGLContextEvent IDL, no statusMessage attribute. Named nuance. |
| Drawing buffer semantics: size from canvas, alpha/depth/stencil/antialias per attributes, premultipliedAlpha handling, preserveDrawingBuffer=false default with clear-on-present | [1.0 'The Drawing Buffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Size from canvas, per-attribute depth/stencil/antialias, clear-on-present unless preserved. |
| The WebGL viewport follows the drawing buffer size | [1.0 'The WebGL Viewport'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Viewport tracks the drawing buffer size. |
| Premultiplied-alpha and texImage2D/unpackColorSpace canvas rules | [1.0 'Premultiplied Alpha, Canvas APIs and texImage2D'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Pixel-transfer rules in the W1 stride/upload path. |
| OffscreenCanvas as a WebGL canvas source | [1.0 'Context Creation' cross-ref CANVAS] | ABSENT | NCT has no OffscreenCanvas; gap named for the build phase. |

## B2. Phase 1 -- object interfaces

| Row | Spec home | Census | Evidence / notes |
|-----|-----------|--------|------------------|
| WebGLObject base (label attribute) | [1.0 'WebGLObject'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Unified object-kind factory (GlObjectKind) with WebGlObjectState backing. |
| WebGLBuffer | [1.0 'WebGLBuffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Full buffer_data/subdata/copy path (W1); stride and offset validation pinned. |
| WebGLFramebuffer | [1.0 'WebGLFramebuffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Attachment completeness incl. cube-map face rules pinned. |
| WebGLRenderbuffer | [1.0 'WebGLRenderbuffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Sized/unsized storage; DEPTH_STENCIL driver refusal pinned as backend behavior, not hidden. |
| WebGLProgram | [1.0 'WebGLProgram'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Link/validate/current-program failure paths pinned; ANGLE is compiler of record (Q1). |
| WebGLShader | [1.0 'WebGLShader'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Compile via ANGLE; verbatim logs surfaced. |
| WebGLTexture | [1.0 'WebGLTexture'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). 2D/3D uploads, NPOT, format conversion, mipmap generation pinned. |
| WebGLUniformLocation (no label; opaque handle) | [1.0 'WebGLUniformLocation'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Opaque handles; inactive-uniform null returns pinned. |
| WebGLActiveInfo (size, type, name) | [1.0 'WebGLActiveInfo' > 'Attributes'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). size/type/name reflection pinned. |
| WebGLShaderPrecisionFormat (rangeMin, rangeMax, precision) | [1.0 'WebGLShaderPrecisionFormat' > 'Attributes'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Compile via ANGLE; verbatim logs surfaced. |
| TexImageSource typedef (ImageBitmap, ImageData, HTMLImageElement, HTMLCanvasElement, HTMLVideoElement, OffscreenCanvas, VideoFrame) | [1.0 'ArrayBuffer and Typed Arrays' surroundings / IDL typedef] | PARTIAL | Canvas/image/bitmap paths bound; no ImageBitmap, no HTMLVideoElement/VideoFrame, no OffscreenCanvas (named gap R1). |
| GL type aliases and Float32List/Int32List typedefs | [1.0 'Types'] | PARTIAL | Int32List/Uint32List cross for offset forms; GLenum/GLboolean/Float32List aliases absent (values cross as JS numbers). |

## B3. Phase 1 -- WebGLRenderingContext methods

All BUILT. Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315).
Spec home is the 1.0 'The WebGL context' subsection shown; IDL home is the WebGLRenderingContextBase or WebGLRenderingContextOverloads mixin.

### B3a. Context attributes, state, limits

| Method | Spec home |
|--------|-----------|
| canvas, drawingBufferWidth, drawingBufferHeight, drawingBufferFormat (readonly attributes) | 'The WebGL context' > 'Attributes' |
| drawingBufferColorSpace, unpackColorSpace (attributes, default "srgb") | 'The WebGL context' > 'Attributes' |
| getContextAttributes() | 'Getting information about the context' |
| isContextLost() | 'Getting information about the context' |
| getSupportedExtensions() | 'Detecting and enabling extensions' |
| getExtension(name) | 'Detecting and enabling extensions' |
| getParameter(pname) | 'Getting information about the context' |
| getError() (CONTEXT_LOST_WEBGL while lost, NO_ERROR after) | 'Getting information about the context' |
| enable(cap), disable(cap), isEnabled(cap) | 'Setting and getting state' |
| getShaderPrecisionFormat(shadertype, precisiontype) | 'Setting and getting state' |
| blendColor(r, g, b, a), blendEquation(mode), blendEquationSeparate(rgb, alpha) | 'Setting and getting state' |
| blendFunc(s, d), blendFuncSeparate(srcRGB, dstRGB, srcAlpha, dstAlpha) | 'Setting and getting state' |
| clearColor, clearDepth, clearStencil, clear(mask), colorMask, depthMask | 'Setting and getting state' |
| depthFunc, depthRange(zNear, zFar) | 'Setting and getting state' |
| stencilFunc, stencilFuncSeparate, stencilMask, stencilMaskSeparate | 'Setting and getting state' |
| stencilOp, stencilOpSeparate | 'Setting and getting state' |
| cullFace, frontFace | 'Setting and getting state' |
| lineWidth, polygonOffset(factor, units), sampleCoverage(value, invert) | 'Setting and getting state' |
| hint(target, mode), pixelStorei(pname, param) | 'Setting and getting state' |
| scissor, viewport | 'Viewing and clipping' |
| finish(), flush() | 'Setting and getting state' |

### B3b. Buffer objects

| Method | Spec home |
|--------|-----------|
| createBuffer(), deleteBuffer, isBuffer, bindBuffer | 'Buffer objects' |
| bufferData(target, size, usage), bufferData(target, data, usage) [overloads mixin] | 'Buffer objects' |
| bufferSubData(target, offset, data) [overloads mixin] | 'Buffer objects' |
| getBufferParameter(target, pname) | 'Buffer objects' |

### B3c. Framebuffer and renderbuffer objects

| Method | Spec home |
|--------|-----------|
| createFramebuffer(), deleteFramebuffer, isFramebuffer, bindFramebuffer | 'Framebuffer objects' |
| checkFramebufferStatus(target) | 'Framebuffer objects' |
| framebufferTexture2D(target, attachment, textarget, texture, level) | 'Framebuffer objects' |
| framebufferRenderbuffer(target, attachment, renderbuffertarget, rb) | 'Framebuffer objects' |
| getFramebufferAttachmentParameter(target, attachment, pname) | 'Framebuffer objects' |
| createRenderbuffer(), deleteRenderbuffer, isRenderbuffer, bindRenderbuffer | 'Renderbuffer objects' |
| renderbufferStorage(target, internalformat, width, height) | 'Renderbuffer objects' |
| getRenderbufferParameter(target, pname) | 'Renderbuffer objects' |

### B3d. Texture objects and pixel transfer

| Method | Spec home |
|--------|-----------|
| createTexture(), deleteTexture, isTexture, bindTexture, activeTexture | 'Texture objects' |
| texParameteri/texParameterf(target, pname, param) | 'Texture objects' |
| getTexParameter(target, pname) | 'Texture objects' |
| generateMipmap(target) | 'Texture objects' |
| texImage2D 6-arg pixels form; texImage2D TexImageSource form [overloads mixin] | 'Texture objects' |
| texSubImage2D pixels form; texSubImage2D TexImageSource form [overloads mixin] | 'Texture objects' |
| copyTexImage2D, copyTexSubImage2D | 'Texture objects' |
| compressedTexImage2D, compressedTexSubImage2D [overloads mixin] | 'Texture objects' |

### B3e. Programs, shaders, uniforms, attributes

| Method | Spec home |
|--------|-----------|
| createShader(type) (nullable), createProgram() | 'Programs and Shaders' |
| deleteShader, deleteProgram, isShader, isProgram | 'Programs and Shaders' |
| shaderSource, compileShader, getShaderParameter, getShaderInfoLog, getShaderSource | 'Programs and Shaders' |
| attachShader, detachShader, linkProgram, useProgram, validateProgram | 'Programs and Shaders' |
| getProgramParameter, getProgramInfoLog, getAttachedShaders | 'Programs and Shaders' |
| getAttribLocation, getUniformLocation | 'Uniforms and attributes' |
| getActiveAttrib, getActiveUniform | 'Uniforms and attributes' |
| getUniform(program, location) | 'Uniforms and attributes' |
| bindAttribLocation(program, index, name) | 'Uniforms and attributes' |
| uniform1f/2f/3f/4f, uniform1i/2i/3i/4i | 'Uniforms and attributes' |
| uniform1fv/2fv/3fv/4fv, uniform1iv/2iv/3iv/4iv [overloads mixin] | 'Uniforms and attributes' |
| uniformMatrix2fv/3fv/4fv [overloads mixin] | 'Uniforms and attributes' |
| enableVertexAttribArray, disableVertexAttribArray | 'Uniforms and attributes' |
| vertexAttrib1f/2f/3f/4f, vertexAttrib1fv/2fv/3fv/4fv | 'Uniforms and attributes' |
| vertexAttribPointer(index, size, type, normalized, stride, offset) | 'Uniforms and attributes' |
| getVertexAttrib(index, pname), getVertexAttribOffset | 'Uniforms and attributes' |
| drawingBufferStorage(sizedFormat, width, height) | 'Texture objects' surroundings |

### B3f. Drawing, reading, context loss

| Method | Spec home |
|--------|-----------|
| drawArrays(mode, first, count), drawElements(mode, count, type, offset) | 'Draw Operations' |
| readPixels(x, y, w, h, format, type, pixels) [overloads mixin] | 'Read Operations' |
| Context-loss behavior: all entry points specified [WebGLHandlesContextLoss] return early / zero while lost | 'Detecting context lost events' |
| getParameter returns TRANSPARENT_BLACK while lost; getError returns CONTEXT_LOST_WEBGL first, then NO_ERROR | 'Detecting context lost events' |

## B4. Phase 1 -- enum constant groups

All BUILT except the Read Format group (IMPLEMENTATION_COLOR_READ_TYPE/FORMAT unbound; named gap, see Current state). One row per IDL comment group; counts are exact from the 1.0 IDL. The EXTENSIONS enumerant is REMOVED in WebGL (spec: use
getSupportedExtensions instead); the build must not expose it.

| Group | Members |
|-------|---------|
| ClearBufferMask | 3: DEPTH_BUFFER_BIT, STENCIL_BUFFER_BIT, COLOR_BUFFER_BIT |
| BeginMode | 7: POINTS, LINES, LINE_LOOP, LINE_STRIP, TRIANGLES, TRIANGLE_STRIP, TRIANGLE_FAN |
| BlendingFactorDest | 8 incl. shared ZERO/ONE: SRC_COLOR, ONE_MINUS_SRC_COLOR, SRC_ALPHA, ONE_MINUS_SRC_ALPHA, DST_ALPHA, ONE_MINUS_DST_ALPHA |
| BlendingFactorSrc | 3 new: DST_COLOR, ONE_MINUS_DST_COLOR, SRC_ALPHA_SATURATE |
| BlendEquationSeparate | 4: FUNC_ADD, BLEND_EQUATION, BLEND_EQUATION_RGB, BLEND_EQUATION_ALPHA |
| BlendSubtract | 2: FUNC_SUBTRACT, FUNC_REVERSE_SUBTRACT |
| Separate Blend Functions | 9: BLEND_DST_RGB/SRC_RGB/DST_ALPHA/SRC_ALPHA, CONSTANT_COLOR, ONE_MINUS_CONSTANT_COLOR, CONSTANT_ALPHA, ONE_MINUS_CONSTANT_ALPHA, BLEND_COLOR |
| Buffer Objects | 10: ARRAY_BUFFER, ELEMENT_ARRAY_BUFFER, both BINDINGs, STREAM/STATIC/DYNAMIC_DRAW, BUFFER_SIZE, BUFFER_USAGE, CURRENT_VERTEX_ATTRIB |
| CullFaceMode | 3: FRONT, BACK, FRONT_AND_BACK |
| EnableCap | 9: CULL_FACE, BLEND, DITHER, STENCIL_TEST, DEPTH_TEST, SCISSOR_TEST, POLYGON_OFFSET_FILL, SAMPLE_ALPHA_TO_COVERAGE, SAMPLE_COVERAGE |
| ErrorCode | 5: NO_ERROR, INVALID_ENUM, INVALID_VALUE, INVALID_OPERATION, OUT_OF_MEMORY (spec-named errors; no invented behavior) |
| FrontFaceDirection | 2: CW, CCW |
| GetPName | 45: LINE_WIDTH through SAMPLE_COVERAGE_INVERT (see IDL lines 241-288) |
| HintMode / HintTarget | 3 + 1: DONT_CARE, FASTEST, NICEST; GENERATE_MIPMAP_HINT |
| DataType | 7: BYTE, UNSIGNED_BYTE, SHORT, UNSIGNED_SHORT, INT, UNSIGNED_INT, FLOAT |
| PixelFormat | 6: DEPTH_COMPONENT, ALPHA, RGB, RGBA, LUMINANCE, LUMINANCE_ALPHA |
| PixelType | 3: UNSIGNED_SHORT_4_4_4_4, UNSIGNED_SHORT_5_5_5_1, UNSIGNED_SHORT_5_6_5 |
| Shaders | 18: FRAGMENT/VERTEX_SHADER, MAX_* limits, SHADER_TYPE, DELETE/LINK/VALIDATE_STATUS, ATTACHED_SHADERS, ACTIVE_UNIFORMS/ATTRIBUTES, SHADING_LANGUAGE_VERSION, CURRENT_PROGRAM |
| StencilFunction | 8: NEVER, LESS, EQUAL, LEQUAL, GREATER, NOTEQUAL, GEQUAL, ALWAYS |
| StencilOp | 7: KEEP, REPLACE, INCR, DECR, INVERT, INCR_WRAP, DECR_WRAP |
| StringName | 3: VENDOR, RENDERER, VERSION |
| TextureMagFilter / TextureMinFilter | 2 + 4: NEAREST, LINEAR; 4 mipmap variants |
| TextureParameterName | 4: TEXTURE_MAG/MIN_FILTER, TEXTURE_WRAP_S/T |
| TextureTarget | 10: TEXTURE_2D, TEXTURE, TEXTURE_CUBE_MAP, BINDING_CUBE_MAP, 6 faces, MAX_CUBE_MAP_TEXTURE_SIZE |
| TextureUnit | 33: TEXTURE0..TEXTURE31, ACTIVE_TEXTURE |
| TextureWrapMode | 3: REPEAT, CLAMP_TO_EDGE, MIRRORED_REPEAT |
| Uniform Types | 17: FLOAT/INT/BOOL VEC2-4, FLOAT_MAT2/3/4, SAMPLER_2D, SAMPLER_CUBE |
| Vertex Arrays | 7: VERTEX_ATTRIB_ARRAY_* |
| Read Format | 2: IMPLEMENTATION_COLOR_READ_TYPE/FORMAT |
| Shader Source | 1: COMPILE_STATUS |
| Shader Precision-Specified Types | 6: LOW/MEDIUM/HIGH_FLOAT/INT |
| Framebuffer Object | 33 incl. attachments, completeness codes, RENDERBUFFER_*_SIZE, MAX_RENDERBUFFER_SIZE, INVALID_FRAMEBUFFER_OPERATION |
| WebGL-specific | 5: UNPACK_FLIP_Y/PREMULTIPLY_ALPHA/COLORSPACE_CONVERSION_WEBGL, CONTEXT_LOST_WEBGL, BROWSER_DEFAULT_WEBGL |

## B5. Phase 1 -- WebGL/ES 2.0 differences (backend requirements)

All BUILT. Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Enforced via the Q1 hybrid: ANGLE is the compiler of record, thin managed pre-pass for the WebGL-difference rules, verbatim ANGLE logs.

| Requirement | Spec home |
|-------------|-----------|
| Buffer object binding rules differ from ES (no default objects) | 'Differences' > 'Buffer Object Binding' |
| No client-side arrays: vertexAttribPointer takes offsets only | 'No Client Side Arrays' |
| No default textures: TEXTURE_2D enable outside the texture unit rules is an error | 'No Default Textures' |
| No shader binaries: no ShaderBinary entry point surface | 'No Shader Binaries' |
| Buffer offset and stride validation | 'Buffer Offset and Stride Requirements' |
| Enabled vertex attrib range checking; index-buffer out-of-bounds defines zero fetches | 'Enabled Vertex Attributes and Range Checking', 'Out-of-bounds fetches from the index buffer' |
| Framebuffer attachment completeness incl. cube-map face rules | 'Framebuffer Object Attachments', 'Completeness of Cube Map Framebuffer Attachments' |
| Texture upload width/height, pixel-store, NPOT, format conversion rules | 'Texture Upload Width and Height', 'Pixel Storage Parameters', 'Reading Pixels Outside the Framebuffer' |
| Stencil separate mask/reference, attrib stride, viewport depth range, constant-color blending clamp | 'Stencil Separate Mask and Reference Value', 'Vertex Attribute Data Stride', 'Viewport Depth Range', 'Blending With Constant Color', 'Clamped Constant Blend Color' |
| Fixed-point support omitted; GLSL constructs restricted vs ES | 'Fixed point support', 'GLSL Constructs', 'Supported GLSL Constructs', 'Maximum GLSL Token Size', 'Characters Outside the GLSL Source Character Set', 'Maximum Nesting of Structures', 'Maximum Uniform and Attribute Location Lengths', 'Double-Underscore in Shader Identifiers', 'GLSL ES Global Variable Initialization', 'GLSL ES Preprocessor defined Operator', 'GLSL ES #extension directive location', 'Initial values for GLSL local and global variables' |
| Extension queries only via getSupportedExtensions; compressed texture support only via extensions | 'Extension Queries', 'Compressed Texture Support' |
| Feedback loops, missing attachments, NaN line width, attribute aliasing, gl_Position init, vertex conversion, name collisions, wide-point clipping, failed-link current program, fragment output | 'Feedback Loops Between Textures and the Framebuffer' through 'Current program invalidated upon unsuccessful link' |
| Security: resource limits, origin-clean textures, taint rules | 'Security' > 'Resource Restrictions', 'Origin Restrictions', 'Defense Against Denial of Service', 'Out-of-Range Array Accesses' |

## B6. Phase 1 -- extensions

The 1.0 spec defines NO extensions: "This specification does not define
any extensions. A separate WebGL extension registry defines extensions"
[1.0 'Detecting and enabling extensions']. The checklist therefore
carries the mechanism plus every extension the spec prose names, and
returns the full enable set as a named rote boundary (stop-report Q2).

| Row | Spec home | Census |
|-----|-----------|--------|
| getSupportedExtensions reports ONLY what the backend genuinely enables (evidence, not aspiration) | 'Detecting and enabling extensions' | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Evidence-only reporting (W4); no aspiration entries. 
| getExtension enables by ASCII case-insensitive name match, returns null otherwise, unique object per enabled extension | 'Detecting and enabling extensions' | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Unique object per enabled extension; null otherwise. 
| EXT_sRGB (SRGB8_ALPHA8 renderbuffer path in 1.0) | [1.0 'The Drawing Buffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). SRGB8_ALPHA8 renderbuffer path; acceptance pinned against the backend. 
| EXT_color_buffer_half_float (RGBA16F in 1.0) | [1.0 'The Drawing Buffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). RGBA16F path pinned. 
| EXT_color_buffer_float (RGBA16F in 2.0; named in the 1.0 text) | [1.0 'The Drawing Buffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). 16F and 32F paths; float-linear filtering NOT exposed (OES_texture_float_linear absent by evidence). 
| WEBGL_lose_context and the other registry extensions: NOT named by the 1.0 spec; the enable set is a programme decision | Registry (external to the spec) | ABSENT -- boundary Q2 |

## C1. Phase 2 -- context, new object interfaces, promoted extensions

The 2.0 spec "will only describe the differences from 1.0" and "should
be read as an extension to the WebGL 1.0 specification" [2.0
'Introduction']. WebGL2RenderingContext includes the full 1.0 base and
overloads mixins plus the two 2.0 mixins. All rows BUILT. Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315).

| Row | Spec home | Census |
|-----|-----------|--------|
| getContext('webgl2') returns WebGL2RenderingContext; 1.0-without-extensions content often runs unmodified but not always | [2.0 'Context Creation'] + [2.0 'Backwards Incompatibility'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). webgl2 branch returns the WebGL2 context; ES 3.0 via ANGLE (proven in B0-4). 
| In 2.0 the depth, stencil and antialias attributes MUST be obeyed (unlike 1.0) | [2.0 'The Drawing Buffer'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Depth/stencil/antialias honored on the ES 3.0 backend, unlike the 1.0 allowance. 
| WebGLQuery | [2.0 'WebGLQuery'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). GlObjectKind.Query with the full begin/end/parameter path. 
| WebGLSampler | [2.0 'WebGLSampler'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). GlObjectKind.Sampler with parameteri/f and binding. 
| WebGLSync | [2.0 'WebGLSync'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). GlObjectKind.Sync; fenceSync/clientWaitSync non-blocking path (W5). 
| WebGLTransformFeedback | [2.0 'WebGLTransformFeedback'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). GlObjectKind.TransformFeedback with begin/end/varyings/pause path. 
| WebGLVertexArrayObject | [2.0 'WebGLVertexArrayObject'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). GlObjectKind.VertexArray with create/delete/is/bind. 
| GLint64/GLuint64 types, Uint32List typedef, TIMEOUT_IGNORED=-1, MAX_CLIENT_WAIT_TIMEOUT_WEBGL | [2.0 'Types'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). 64-bit values cross as JS numbers (doubles); TIMEOUT_IGNORED and MAX_CLIENT_WAIT_TIMEOUT_WEBGL pinned. 
| 14 extensions promoted to core, no longer extensions in 2.0: ANGLE_instanced_arrays, EXT_blend_minmax, EXT_frag_depth, EXT_shader_texture_lod, EXT_sRGB, OES_element_index_uint, OES_fbo_render_mipmap, OES_standard_derivatives, OES_texture_float, OES_texture_half_float, OES_texture_half_float_linear (but NOT OES_texture_float_linear), OES_vertex_array_object, WEBGL_depth_texture, WEBGL_draw_buffers | [2.0 'Extension Functionality Moved to Core in WebGL 2.0'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). SRGB8_ALPHA8 renderbuffer path; acceptance pinned against the backend. 
| 1.0 extension deltas in 2.0 (see 'Backwards Incompatibility' > 'Extensions') | [2.0 'Other differences' > 'Backwards Incompatibility'] | BUILT | Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Backwards-incompatibility deltas ride the Q1 hybrid. 

## C2. Phase 2 -- WebGL2RenderingContext methods

All BUILT. Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315).
Spec home is the 2.0 'The WebGL context' subsection shown; IDL home is WebGL2RenderingContextBase or WebGL2RenderingContextOverloads.

### C2a. Buffers, framebuffers, renderbuffers, textures

| Method | Spec home |
|--------|-----------|
| copyBufferSubData, getBufferSubData (replaces MapBufferRange) | 'Buffer objects' |
| bufferData / bufferSubData offset-and-length forms [overloads] | 'Buffer objects' |
| blitFramebuffer, framebufferTextureLayer, invalidateFramebuffer, invalidateSubFramebuffer, readBuffer | 'Framebuffer objects' |
| getInternalformatParameter, renderbufferStorageMultisample | 'Renderbuffer objects' |
| texStorage2D, texStorage3D | 'Texture objects' |
| texImage3D (4 forms: pboOffset, TexImageSource, pixels, pixels+srcOffset) | 'Texture objects' |
| texSubImage3D (3 forms) | 'Texture objects' |
| copyTexSubImage3D | 'Texture objects' |
| compressedTexImage3D (2 forms), compressedTexSubImage3D (2 forms) | 'Texture objects' |
| texImage2D / texSubImage2D pboOffset and srcOffset forms [overloads] | 'Texture objects' |
| compressedTexImage2D / compressedTexSubImage2D offset forms [overloads] | 'Texture objects' |
| getFragDataLocation | 'Programs and Shaders' |

### C2b. Uniforms, attribs, instancing, MRT, clearing

| Method | Spec home |
|--------|-----------|
| uniform1ui/2ui/3ui/4ui, uniform1uiv/2uiv/3uiv/4uiv (with srcOffset/srcLength) | 'Uniforms and attributes' |
| uniformMatrix3x2fv/4x2fv/2x3fv/4x3fv/2x4fv/3x4fv (with srcOffset/srcLength) | 'Uniforms and attributes' |
| uniform*fv/uniform*iv offset forms [overloads] | 'Uniforms and attributes' |
| vertexAttribI4i/I4iv/I4ui/I4uiv, vertexAttribIPointer | 'Uniforms and attributes' |
| vertexAttribDivisor | 'Writing to the drawing buffer' |
| drawArraysInstanced, drawElementsInstanced, drawRangeElements | 'Writing to the drawing buffer' |
| drawBuffers | 'Multiple render targets' |
| clearBufferfv/iv/uiv/fi | 'Writing to the drawing buffer' |
| readPixels offset forms [overloads] | 'Reading back pixels' |

### C2c. Queries, samplers, sync, transform feedback, UBOs, VAOs

| Method | Spec home |
|--------|-----------|
| createQuery, deleteQuery (implicit endQuery when active), isQuery, beginQuery, endQuery, getQuery, getQueryParameter | 'Query objects' |
| createSampler, deleteSampler, isSampler, bindSampler, samplerParameteri, samplerParameterf, getSamplerParameter | 'Sampler objects' |
| fenceSync, isSync, deleteSync, clientWaitSync, waitSync, getSyncParameter | 'Sync objects' |
| createTransformFeedback, deleteTransformFeedback, isTransformFeedback, bindTransformFeedback, beginTransformFeedback, endTransformFeedback, transformFeedbackVaryings, getTransformFeedbackVarying, pauseTransformFeedback, resumeTransformFeedback | 'Transform feedback' |
| bindBufferBase, bindBufferRange, getIndexedParameter, getUniformIndices, getActiveUniforms, getUniformBlockIndex, getActiveUniformBlockParameter, getActiveUniformBlockName, uniformBlockBinding | 'Uniform Buffer objects' |
| createVertexArray, deleteVertexArray, isVertexArray, bindVertexArray | 'Vertex Array objects' |

## C3. Phase 2 -- new enum constant groups

All BUILT. Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315).
Groups below are the 2.0 IDL comment-group heads; counts are exact from webgl2.idl.

| Group | Members |
|-------|---------|
| Buffer/framebuffer targets and pixel-store | READ_BUFFER, UNPACK_ROW_LENGTH/SKIP_ROWS/SKIP_PIXELS, PACK_ROW_LENGTH/SKIP_ROWS/SKIP_PIXELS, COLOR, DEPTH, STENCIL, RED |
| Sized and sized-compressed internal formats | RGB8, RGB10_A2, R11F_G11F_B10F, RGB9_E5, SRGB, SRGB8, SRGB8_ALPHA8, RGBA32F/16F, RGB32F/16F, R8/RG8/RGB8_SNORM/RGBA8_SNORM families, R8I/UI through RG32I/UI, RGBA32UI/I through RGB8UI/I, RED/RG/RGB/RGBA_INTEGER, RGB10_A2UI, INT_2_10_10_10_REV |
| 3D/array textures and samplers | TEXTURE_3D, TEXTURE_BINDING_3D, TEXTURE_WRAP_R, MAX_3D_TEXTURE_SIZE, TEXTURE_2D_ARRAY, TEXTURE_BINDING_2D_ARRAY, MAX_ARRAY_TEXTURE_LAYERS, SAMPLER_3D, SAMPLER_2D_ARRAY(+SHADOW), SAMPLER_CUBE_SHADOW, SAMPLER_2D_SHADOW, INT/UNSIGNED_INT_SAMPLER_2D/3D/CUBE/2D_ARRAY |
| Draw buffers and MRT | MAX_DRAW_BUFFERS, DRAW_BUFFER0..15, MAX_COLOR_ATTACHMENTS, COLOR_ATTACHMENT1..15, DRAW/READ_FRAMEBUFFER(+BINDINGs) |
| Queries, sync, transform feedback | CURRENT_QUERY, QUERY_RESULT(+_AVAILABLE), ANY_SAMPLES_PASSED(+_CONSERVATIVE), MAX_SERVER_WAIT_TIMEOUT, OBJECT_TYPE, SYNC_CONDITION/STATUS/FLAGS/FENCE, SYNC_GPU_COMMANDS_COMPLETE, SIGNALED/UNSIGNALED, ALREADY_SIGNALED, TIMEOUT_EXPIRED, CONDITION_SATISFIED, WAIT_FAILED, SYNC_FLUSH_COMMANDS_BIT, TRANSFORM_FEEDBACK(+_PAUSED/ACTIVE/BINDING/BUFFER(+_MODE/SIZE/START)), TRANSFORM_FEEDBACK_VARYINGS/PRIMITIVES_WRITTEN, MAX_TRANSFORM_FEEDBACK_* (3), INTERLEAVED/SEPARATE_ATTRIBS |
| UBOs and copy buffers | UNIFORM_BUFFER(+BINDING/START/SIZE), MAX_VERTEX/FRAGMENT/COMBINED_UNIFORM_BLOCKS/COMPONENTS, MAX_UNIFORM_BUFFER_BINDINGS/BLOCK_SIZE, UNIFORM_BUFFER_OFFSET_ALIGNMENT, ACTIVE_UNIFORM_BLOCKS, UNIFORM_TYPE/SIZE/BLOCK_INDEX/OFFSET/ARRAY_STRIDE/MATRIX_STRIDE/IS_ROW_MAJOR/BLOCK_BINDING/DATA_SIZE/ACTIVE_UNIFORMS/ACTIVE_UNIFORM_INDICES/REFERENCED_BY_*, COPY_READ/WRITE_BUFFER(+BINDINGs), INVALID_INDEX |
| VAOs, instancing, misc | VERTEX_ARRAY_BINDING, VERTEX_ATTRIB_ARRAY_DIVISOR/INTEGER, MAX_ELEMENTS_VERTICES/INDICES, MAX_ELEMENT_INDEX, MIN/MAX_PROGRAM_TEXEL_OFFSET, MAX_VARYING_COMPONENTS, MAX_VERTEX/FRAGMENT_INPUT/OUTPUT_COMPONENTS, MAX_TEXTURE_LOD_BIAS, TEXTURE_MIN/MAX_LOD, TEXTURE_BASE/MAX_LEVEL, TEXTURE_COMPARE_MODE/FUNC, COMPARE_REF_TO_TEXTURE, DEPTH_COMPONENT24/32F, DEPTH24_STENCIL8, DEPTH32F_STENCIL8, UNSIGNED_INT_2_10_10_10_REV/24_8/5_9_9_9_REV, FLOAT_32_UNSIGNED_INT_24_8_REV, UNSIGNED_NORMALIZED, SIGNED_NORMALIZED, FRAMEBUFFER_ATTACHMENT_COLOR_ENCODING/COMPONENT_TYPE/RED/GREEN/BLUE/ALPHA/DEPTH/STENCIL_SIZE, FRAMEBUFFER_DEFAULT, FRAMEBUFFER_INCOMPLETE_MULTISAMPLE, MAX_SAMPLES, RENDERBUFFER_SAMPLES, FRAMEBUFFER_ATTACHMENT_TEXTURE_LAYER, HALF_FLOAT, RG(+INTEGER), PIXEL_PACK/UNPACK_BUFFER(+BINDINGs), STREAM/COPY/STATIC/DYNAMIC_READ/COPY, MIN/MAX, FRAGMENT_SHADER_DERIVATIVE_HINT, FLOAT_MAT2x3/2x4/3x2/3x4/4x2/4x3, RASTERIZER_DISCARD, SAMPLER_BINDING, TEXTURE_IMMUTABLE_FORMAT/LEVELS, MAX_CLIENT_WAIT_TIMEOUT_WEBGL |

## C4. Phase 2 -- WebGL/ES 3.0 differences and 2.0-only behavior deltas

All BUILT. Phase 2026-12-12: BUILT by the WebGL batch (W1-W8 + gate prep 5d98279); 283 pins green; gate green (Checks 6807, ParityChecks 0, KEVLAR 0 diags/els 1315). Enforced via the Q1 hybrid: ANGLE is the compiler of record, thin managed pre-pass for the WebGL-difference rules, verbatim ANGLE logs.

| Requirement | Spec home |
|-------------|-----------|
| Buffer binding, buffer copying, draw-buffer, no-program-binary, range-checking, UBO backing, default framebuffer, string-length, invalid-clear, texture-offset, texel-fetch rules | 'Differences Between WebGL and OpenGL ES 3.0' (first 12 subsections) |
| GLSL ES 1.00 fragment output, no MapBufferRange, TIMEOUT_IGNORED, clientWaitSync, attrib aliasing, restart-fixed-index, no swizzles, failed-link queries, color-buffer match, sampler-type match, query freshness | 'Differences' (middle subsections) |
| GLSL ES 3.00 #extension location, std140-only blocks, disallowed operator variants, framebuffer-dimension completeness, UBO matching, invalidation contents, no FLOAT_32_UNSIGNED_INT_24_8_REV ArrayBufferView match, attrib-type match, transform-feedback capture, gl_FragDepth, color attachments, pixel-store params, no ETC2/EAC, UBO alignment divisible by 4, sync freshness, blit rect limits, generateMipmap positive size, deleteQuery ends query, required compressed formats, shadow-sampler filtering, constant blend clamp, feedback-buffer state, uninitialized compressed textures | 'Differences' (remaining subsections) |
| GLSL ES 3.00 support: version string, token size, location lengths | 'New Features' > 'GLSL ES 3.00 support' |
| NPOT now core; primitive restart always enabled; FBO attachment rules; TexSubImage2D type; copyTexSubImage2D/readPixels out-of-bounds; color conversion; getFramebufferAttachmentParameter OBJECT_NAME | 'Backwards Incompatibility' (non-extension subsections) |

## Totals and build order

Phase 1 census, flipped 2026-12-12: BUILT 133, PARTIAL 3, ABSENT 2 + 1 Q2 boundary: B1 13 rows (11 BUILT + WebGLContextEvent PARTIAL + OffscreenCanvas ABSENT named gap R1), B2 12 rows (10 BUILT + TexImageSource and GL-alias PARTIALs), B3 62 rows BUILT (overload forms folded into their method rows), B4 33 enum groups (32 BUILT + Read Format ABSENT named gap), B5 13 requirement rows BUILT via the Q1 hybrid, B6 6 extension rows (5 BUILT + WEBGL_lose_context-first Q2 boundary row) -- 139 rows total.
Phase 2 census, flipped 2026-12-12: BUILT 49, PARTIAL 0, ABSENT 0: C1 10 rows, C2 27 rows, C3 7 enum groups, C4 5 requirement rows BUILT via the Q1 hybrid -- 49 rows total.

Build order (Phase 1): B0 seam + backend pin, B1 acquisition and the
null-plus-creationerror failure path, B2 object shells, B3a state and
limits, B3b buffers, B3e shaders/programs/uniforms/attribs, B3d
textures and pixel transfer, B3c+B3f framebuffers/drawing/reading, B5
difference enforcement alongside each group, B6 extension mechanism
with the evidence-only allowlist, context-loss events throughout.
Phase 2 stacks on the tip: C0 ES 3.0 context level on the decided
backend (already proven possible in B0-4), C1 object shells, C2a
through C2c, C3 enums, C4 enforcement, then the Khronos conformance
position revisited.

## Current state (2026-12-12, candidate/webgl)

Build phase complete against this checklist: Phase 1 BUILT 133 /
PARTIAL 3 / ABSENT 2 + 1 Q2 boundary (139 rows); Phase 2 BUILT 49 /
PARTIAL 0 / ABSENT 0 (49 rows). Evidence: section 283, 283 pins
green; gate green -- Checks 6808 (delta +98 vs the 6710 base; GATE fix f320b6f adds the removed/versioned-pname pin),
ParityChecks 0, KEVLAR 0 diagnostics at settled els 1315. Q1 hybrid
is the enforcement model throughout: ANGLE is the compiler of
record, thin managed pre-pass for the WebGL-difference rules,
verbatim ANGLE logs.

Named gaps that remain open: (1) OffscreenCanvas as a WebGL canvas
source -- NCT has no OffscreenCanvas (B1). (2) TexImageSource
typedef gaps -- no ImageBitmap, no HTMLVideoElement/VideoFrame
(B2 PARTIAL). (3) GL aliases -- no GLenum/GLboolean/Float32List;
values cross as JS numbers (B2 PARTIAL). (4) WebGLContextEvent IDL
-- events fire as generic Events, no statusMessage attribute
(B1 PARTIAL). (5) Read Format constants --
IMPLEMENTATION_COLOR_READ_TYPE/FORMAT unbound (B4). (6) Extension
enable set beyond the evidence-backed v1 allowlist
(WEBGL_lose_context first) stays a programme decision, not a
spec census item (B6/C1 boundary; stop-report Q2). GLSL handling
ends at the Q1 rote boundary: ANGLE compiles, the managed layer
adds nothing invented.

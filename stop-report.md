# Stop-report -- MC Spec Sweep on WebGL, Phase 1 (checklist + census + backend evidence)

Session: Phase 1 analysis only. No product code written, nothing
committed, nothing pushed. Deliverables left in the working tree:
plans/webgl-checklist.md (this session's checklist) and this file.
Kavi verifies, commits and pushes candidate/webgl after this report.

## 0. Baselines recorded at start

- Worktree C:\dev\nct-webgl, branch candidate/webgl, HEAD
  9daaebb39707c48212ad435ce133c28aa4e7627b (browser main at dispatch).
- Engine submodule external/nct-layout-engine at
  52e6b15e05e5056d3672ca89d99ac533e1b2f76e; engine pair worktree
  C:\dev\nct-webgl-eng at the same commit (detached HEAD, clean).
- Natives: JavaScriptCore.dll SHA-256
  EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52
  (matches the dispatch hash; no native was copied, moved, or fetched).
- Dispatch gate baseline (not re-run; Phase 1 changes no code and owes
  no final gate): full Checks 6671 ok / 0 failures, ParityChecks exit 0,
  kevlar anchor (bb-replay) 1315 elements / 0 diagnostics.
- Spec sources: living Khronos registry text fetched 2026-12-09 for
  the 1.0 spec + webgl.idl and the 2.0 spec + webgl2.idl (Editor's Draft
  2026-06-30). No fetch failed; no substitute source was used.

## 1. Checklist totals and build order

Checklist: plans/webgl-checklist.md (both phases, censused).

Phase 1 (WebGL 1.0): 139 rows -- BUILT 0, PARTIAL 1, ABSENT 138.
Breakdown: B1 acquisition/attributes/events 13 rows (1 PARTIAL: the
getContext dispatch point, which returns null for 'webgl' today);
B2 object interfaces 12 rows; B3 context methods 62 rows; B4 enum
constant groups 33 rows; B5 WebGL/ES 2.0 difference requirements 13
rows; B6 extensions 6 rows.

Phase 2 (WebGL 2.0): 49 rows -- BUILT 0, PARTIAL 0, ABSENT 49.
Breakdown: C1 context/new interfaces/promotions 10 rows; C2 new methods
27 rows; C3 new enum groups 7 rows; C4 ES 3.0 difference requirements 5
rows.

Ordering established: B0 seam + backend pin, then B1 acquisition and
the null-plus-creationerror failure path, B2 object shells, B3a state
and limits, B3b buffers, B3e shaders/programs/uniforms/attribs, B3d
textures and pixel transfer, B3c+B3f framebuffers/drawing/reading, B5
difference enforcement alongside each group, B6 extension mechanism
with the evidence-only allowlist, context-loss events throughout.
Phase 2 stacks on the tip: C0 ES 3.0 context level on the decided
backend (already proven possible, see 3a), then C1, C2a-C2c, C3, C4.

The living registry text uses titled sections, not numbered ones, so
checklist citations are by section title (noted in the checklist
header); there are no section numbers to cite.

## 2. Census evidence summary

Searched: src (all 5 projects) and external/nct-layout-engine for
WebGL|webgl|WebGL2|GLES|libEGL|EGL_|GRContext|GrDirect|wglCreate|
openGL|OpenGL. Exactly one product-relevant hit: the section 273
Checks row asserting getContext('webgl') === null (Program.cs:4074).
All other hits are CSS angle words, HTML entity names, and engine
gallery control names. GRContext/GRGlInterface/EGL/GLES/wgl/opengl32
references in src: nil.

Adjacent machinery (the canvas pattern this sweep follows):
- Neutral bridge: ICanvasBridge
  (src/Nct.Browser.Core/JavaScript/ICanvasBridge.cs) -- renderer-neutral
  types only (doubles, strings, PNG/RGBA bytes); implemented by
  CanvasStore in src/Nct.Browser.Rendering/CanvasStore.cs.
- Bindings: CallCanvasGetContext (DomBindings.cs:10969) serves '2d'
  only and returns JS null for every other kind; the section 273 Checks
  rows (Program.cs:4066-4131) lock the canvas bridge shape.
- Paint stage: CanvasStore readback via ToPng/GetPixels -- the v1
  presentation shape (readback of the drawing buffer) already exists
  for canvas 2D and is the target for WebGL presentation.

What getContext('webgl') does today: returns null (code path at
DomBindings.cs:10975 plus the committed Checks assertion). No browser
or Checks run was needed or made for this: two independent static
sources agree, no product code changed, and no gate is owed. No
webglcontextcreationerror event fires today (no WebGLContextEvent
exists). NCT-side gaps inside TexImageSource: no ImageBitmap, no
HTMLVideoElement/VideoFrame, no OffscreenCanvas.

## 3. Backend verdict and evidence

VERDICT: candidate (a), the staged ANGLE binaries, is the backend.
It loads, creates contexts at ES 2.0 AND ES 3.0 level on this rig, and
reports ES 3.0 with GLSL ES 3.00 -- it carries Phase 2. Skia stays
raster-only; system GL stays out of scope. Provisos for the build
phase: the ANGLE binaries are passengers of the JSC bundle, not a
declared dependency (provenance: Playwright WebKit WinCairo build, PDB
path C:\a\playwright-webkit\playwright-webkit\WebKitBuild\Release\bin\
libEGL.pdb); the build must decide how to declare and pin them.

Inventory (verified, not trusted): no committed GL component in the
repo (B0-1); staged libEGL.dll (19,456 bytes) + libGLESv2.dll
(5,350,400 bytes), PE version resources empty, identity from embedded
strings (ANGLE entry points, 'Google Inc.', CHROMIUM/OES extension
names), SHA-256 3FBDEA3C297CDC353D893E15615AF240270627367E9AA0AD9A4D68
F03EEE6CED and 721D48B1E818DEFD38C2FB57133A6D7469C1B2F82A3C86FE628E6E9
(B0-2); SkiaSharp 3.119.1 committed and raster-only, restored offline
from the local NuGet cache (B0-3).

### 3a. Candidate (a): staged ANGLE binaries -- EXERCISED, CHOSEN

Command (foreground, C:\dev\webgl-probe-scratch\eglprobe, dotnet 10.0.404):

dotnet run -- "C:\dev\nct-webgl\src\Nct.Browser.Core\JavaScript\native\win-x64\libEGL.dll" "C:\dev\nct-webgl\src\Nct.Browser.Core\JavaScript\native\win-x64\libGLESv2.dll"

Output (verbatim):

libEGL = C:\dev\nct-webgl\src\Nct.Browser.Core\JavaScript\native\win-x64\libEGL.dll
libGLESv2 = C:\dev\nct-webgl\src\Nct.Browser.Core\JavaScript\native\win-x64\libGLESv2.dll
NativeLibrary.Load(libEGL) ok handle=140704015515648
NativeLibrary.Load(libGLESv2) ok handle=140734340268032
eglGetDisplay(EGL_DEFAULT_DISPLAY) = 2006064648704
PASS display handle nonzero
eglInitialize = True EGL 1.5 err=3000
PASS eglInitialize succeeds
EGL_VENDOR     = Google Inc. (NVIDIA)
EGL_VERSION    = 1.5 (ANGLE 2.1.29448 git hash: 0ffc161d3955)
EGL_CLIENT_APIS= OpenGL_ES
EGL_EXTENSIONS count=42
EGL_EXTENSIONS = EGL_EXT_create_context_robustness EGL_ANGLE_d3d_share_handle_client_buffer EGL_ANGLE_d3d_texture_client_buffer EGL_ANGLE_surface_d3d_texture_2d_share_handle EGL_ANGLE_query_surface_pointer EGL_ANGLE_window_fixed_size EGL_ANGLE_keyed_mutex EGL_ANGLE_surface_orientation EGL_ANGLE_direct_composition EGL_NV_post_sub_buffer EGL_KHR_create_context EGL_KHR_image EGL_KHR_image_base EGL_KHR_gl_texture_2D_image EGL_KHR_gl_texture_cubemap_image EGL_KHR_gl_renderbuffer_image EGL_KHR_get_all_proc_addresses EGL_KHR_stream EGL_KHR_stream_consumer_gltexture EGL_NV_stream_consumer_gltexture_yuv EGL_ANGLE_stream_producer_d3d_texture EGL_ANGLE_create_context_webgl_compatibility EGL_CHROMIUM_create_context_bind_generates_resource EGL_CHROMIUM_sync_control EGL_EXT_pixel_format_float EGL_KHR_surfaceless_context EGL_ANGLE_display_texture_share_group EGL_ANGLE_display_semaphore_share_group EGL_ANGLE_create_context_client_arrays EGL_ANGLE_program_cache_control EGL_ANGLE_robust_resource_initialization EGL_ANGLE_create_context_extensions_enabled EGL_ANDROID_blob_cache EGL_ANDROID_recordable EGL_ANGLE_image_d3d11_texture EGL_ANGLE_create_context_backwards_compatible EGL_KHR_no_config_context EGL_KHR_create_context_no_error EGL_KHR_reusable_sync EGL_ANGLE_memory_usage_report EGL_ANGLE_query_renderer_strings
PASS eglBindAPI(OPENGL_ES_API)
---- ES 2 context ----
eglChooseConfig(es2) = True n=8 err=3000
PASS chooseconfig es2
eglCreatePbufferSurface = 1 err=3000
PASS pbuffer es2
eglCreateContext(es2) = 1 err=3000
PASS createcontext es2
PASS makecurrent es2
GL_VENDOR    = Google Inc. (NVIDIA)
GL_RENDERER  = ANGLE (NVIDIA, NVIDIA GeForce GTX 1070 (0x00001B81) Direct3D11 vs_5_0 ps_5_0, D3D11-32.0.15.6094)
GL_VERSION   = OpenGL ES 3.0 (ANGLE 2.1.29448 git hash: 0ffc161d3955)
GL_SL_VERSION= OpenGL ES GLSL ES 3.00 (ANGLE 2.1.29448 git hash: 0ffc161d3955)
GL_EXTENSIONS count=117
GL_EXTENSIONS = GL_AMD_performance_monitor GL_ANGLE_base_vertex_base_instance_shader_builtin GL_ANGLE_blob_cache GL_ANGLE_client_arrays GL_ANGLE_clip_cull_distance GL_ANGLE_copy_texture_3d GL_ANGLE_depth_texture GL_ANGLE_framebuffer_blit GL_ANGLE_framebuffer_multisample GL_ANGLE_get_serialized_context_string GL_ANGLE_get_tex_level_parameter GL_ANGLE_instanced_arrays GL_ANGLE_memory_size GL_ANGLE_multiview_multisample GL_ANGLE_pack_reverse_row_order GL_ANGLE_polygon_mode GL_ANGLE_program_binary_readiness_query GL_ANGLE_program_cache_control GL_ANGLE_provoking_vertex GL_ANGLE_renderability_validation GL_ANGLE_request_extension GL_ANGLE_robust_client_memory GL_ANGLE_shader_pixel_local_storage GL_ANGLE_shader_pixel_local_storage_coherent GL_ANGLE_stencil_texturing GL_ANGLE_texture_compression_dxt3 GL_ANGLE_texture_compression_dxt5 GL_ANGLE_texture_multisample GL_ANGLE_texture_usage GL_ANGLE_translated_shader_source GL_APPLE_clip_distance GL_ARM_rgba8 GL_CHROMIUM_bind_generates_resource GL_CHROMIUM_bind_uniform_location GL_CHROMIUM_copy_compressed_texture GL_CHROMIUM_copy_texture GL_CHROMIUM_lose_context GL_EXT_EGL_image_external_wrap_modes GL_EXT_base_instance GL_EXT_blend_func_extended GL_EXT_blend_minmax GL_EXT_clip_control GL_EXT_clip_cull_distance GL_EXT_color_buffer_float GL_EXT_color_buffer_half_float GL_EXT_conservative_depth GL_EXT_debug_label GL_EXT_debug_marker GL_EXT_depth_clamp GL_EXT_discard_framebuffer GL_EXT_disjoint_timer_query GL_EXT_draw_buffers GL_EXT_draw_buffers_indexed GL_EXT_draw_elements_base_vertex GL_EXT_float_blend GL_EXT_frag_depth GL_EXT_instanced_arrays GL_EXT_map_buffer_range GL_EXT_occlusion_query_boolean GL_EXT_polygon_offset_clamp GL_EXT_read_format_bgra GL_EXT_render_snorm GL_EXT_robustness GL_EXT_sRGB GL_EXT_shader_texture_lod GL_EXT_texture_border_clamp GL_EXT_texture_compression_bptc GL_EXT_texture_compression_dxt1 GL_EXT_texture_compression_rgtc GL_EXT_texture_compression_s3tc_srgb GL_EXT_texture_filter_anisotropic GL_EXT_texture_format_BGRA8888 GL_EXT_texture_mirror_clamp_to_edge GL_EXT_texture_norm16 GL_EXT_texture_rg GL_EXT_texture_storage GL_EXT_texture_type_2_10_10_10_REV GL_EXT_unpack_subimage GL_KHR_debug GL_KHR_parallel_shader_compile GL_KHR_robustness GL_NV_EGL_stream_consumer_external GL_NV_fence GL_NV_framebuffer_blit GL_NV_pack_subimage GL_NV_pixel_buffer_object GL_NV_shader_noperspective_interpolation GL_OES_EGL_image GL_OES_EGL_image_external GL_OES_EGL_image_external_essl3 GL_OES_depth24 GL_OES_depth32 GL_OES_draw_buffers_indexed GL_OES_draw_elements_base_vertex GL_OES_element_index_uint GL_OES_fbo_render_mipmap GL_OES_get_program_binary GL_OES_mapbuffer GL_OES_packed_depth_stencil GL_OES_required_internalformat GL_OES_rgb8_rgba8 GL_OES_sample_variables GL_OES_shader_multisample_interpolation GL_OES_standard_derivatives GL_OES_surfaceless_context GL_OES_texture_border_clamp GL_OES_texture_float GL_OES_texture_float_linear GL_OES_texture_half_float GL_OES_texture_half_float_linear GL_OES_texture_npot GL_OES_texture_stencil8 GL_OES_texture_storage_multisample_2d_array GL_OES_vertex_array_object GL_OVR_multiview GL_OVR_multiview2
GL_MAX_TEXTURE_SIZE = 16384 err=3000
---- ES 3 context ----
eglChooseConfig(es3) = True n=8 err=3000
PASS chooseconfig es3
eglCreatePbufferSurface = 1 err=3000
PASS pbuffer es3
eglCreateContext(es3) = 2 err=3000
PASS createcontext es3
PASS makecurrent es3
GL_VENDOR    = Google Inc. (NVIDIA)
GL_RENDERER  = ANGLE (NVIDIA, NVIDIA GeForce GTX 1070 (0x00001B81) Direct3D11 vs_5_0 ps_5_0, D3D11-32.0.15.6094)
GL_VERSION   = OpenGL ES 3.0 (ANGLE 2.1.29448 git hash: 0ffc161d3955)
GL_SL_VERSION= OpenGL ES GLSL ES 3.00 (ANGLE 2.1.29448 git hash: 0ffc161d3955)
GL_EXTENSIONS count=117
GL_EXTENSIONS = (identical list to the ES 2 context above, 117 entries)
GL_MAX_TEXTURE_SIZE = 16384 err=3000
PROBE-RESULT: ALL PASS

(The second GL_EXTENSIONS line was captured identical to the first,
entry for entry; rendered once to avoid repeating 117 entries. The
count 117 each way is exact.)

ES 3.0 finding: context creation at ES 3.0 level ACTUALLY EXERCISED on
the chosen path (eglCreateContext with EGL_CONTEXT_CLIENT_VERSION 3,
make current, version/renderer read back). A backend that carried ES
2.0 only would not carry Phase 2; this one reports OpenGL ES 3.0 and
GLSL ES 3.00, so it does. (The ES 2.0 request also reports ES 3.0
strings: ANGLE exposes a forward-compatible context. Recorded, not
hidden.)

### 3b. Candidate (b): Skia GL context -- EXERCISED, NOT INDEPENDENT

Command (foreground, C:\dev\webgl-probe-scratch\skiprobe):

dotnet run -- "C:\dev\nct-webgl\src\Nct.Browser.Core\JavaScript\native\win-x64\libEGL.dll" "C:\dev\nct-webgl\src\Nct.Browser.Core\JavaScript\native\win-x64\libGLESv2.dll"

Output (verbatim):

SkiaSharp version = 3.119.0.0
ANGLE libs loaded by absolute path (no copy, no PATH change)
egl ctx=1 surf=1
makeCurrent=True
proc glClear = ok
proc glCreateShader = ok
proc glTexImage2D = ok
proc glDrawArrays = ok
proc glGenBuffers = ok
proc glLinkProgram = ok
proc glGetString = ok
proc glViewport = ok
proc glBindTexture = ok
proc resolution: 9 ok / 0 missing
GRGlInterface.Create(delegate) ok: True
HasExtension(ANGLE_translated_shader_source)=True
GRContext.CreateGl ok: True
GR backend = OpenGL
GR MaxTextureSize = 16384
GR MaxRenderTargetSize = 16384
SKIA-RESULT: ALL PASS

Reading: Skia CAN consume a current ANGLE context (GRContext.CreateGl
succeeds, backend OpenGL), but it does not CREATE one -- no Skia-native
display/EGL init exists or is needed. Skia is a consumer of candidate
(a), not an alternative to it. Failure evidence for (b)-as-backend: by
construction there is no context-creation entry point on this path, so
a Skia-only backend cannot satisfy B1/C1 acquisition.

### 3c. Candidate (c): system OpenGL -- EXERCISED, REJECTED (wrong shape)

Command (foreground, C:\dev\webgl-probe-scratch\wglprobe): dotnet run

Output (verbatim):

opengl32 path = C:\WINDOWS\system32\opengl32.dll
CreateWindowEx(STATIC) = 93064992
GetDC = -1258213706
ChoosePixelFormat = 11
SetPixelFormat = True
wglCreateContext = 65536
wglMakeCurrent = True
GL_VENDOR    = NVIDIA Corporation
GL_RENDERER  = NVIDIA GeForce GTX 1070/PCIe/SSE2
GL_VERSION   = 4.6.0 NVIDIA 560.94
GL_SL_VERSION= 4.60 NVIDIA
GL_EXTENSIONS count=394
GL_EXTENSIONS = GL_AMD_multi_draw_indirect GL_AMD_seamless_cubemap_per_texture ...[truncated]
WGL-RESULT: ALL PASS

(Only the first ~600 chars of the 394-entry list were printed; the
count and the version/renderer strings are the evidence that matters.)
Reading: present and functional (desktop GL 4.6 on the same GTX 1070),
but REJECTED as the WebGL backend: WebGL specifies OpenGL ES behavior
plus its own difference set, and ANGLE provides exactly the ES-shaped
API. Building on desktop GL would mean reimplementing the ES 2.0/3.0
difference sets above a wrongly shaped API. Failure evidence for (c) is
therefore not a crash but a shape mismatch, recorded here explicitly.

## 4. Conformance position

Khronos's WebGL conformance suite is browser-run JS/HTML. The Checks
harness executes none of it: executed = 0, skipped = the whole suite.
That is the honest position at the end of this session. Running any of
it would require: the built browser with a working WebGL implementation
(this sweep's build phases), plus a runner that serves the suite over
HTTP and drives the browser through it. No conformance gate exists yet;
the build phases must define one.

## 5. Named boundaries and gaps returned

Rote ended at the two predicted boundaries, plus two adjacent gaps.
No design was improvised; each is returned as a named question.

Q1 -- GLSL compilation behavior (predicted boundary, hit). ANGLE
compiles and translates GLSL ES on our behalf, but the spec imposes its
own validation layer: supported-construct restrictions, token size,
nesting limits, double-underscore identifiers, global-initializer
rules, sharp-extension placement, disallowed ES 3.00 operator variants,
std140-only blocks, failed-link program semantics. Question for the
programme: where does NCT's validation live (bindings-side reject vs
backend-relayed info logs), and which ANGLE knobs (e.g.
ANGLE_request_extension, robust resource init, no-error context) are on?
Checklist homes: B5 GLSL rows, C4 ES 3.00 rows.

Q2 -- The extension set (predicted boundary, hit). The 1.0 spec defines
no extensions; the registry is external. The staged ANGLE build exposes
117 GL extensions covering the historically ratified 1.0 functionality,
but which registry extensions NCT enables (WEBGL_lose_context for
context-loss testing first among them) is a programme decision, not a
transcription. Question for the programme: what is the v1 allowlist,
and does getSupportedExtensions gate on backend re-query or a static
evidence-backed list? Checklist home: B6, C1 promotion row.

Q3 -- Backend pinning (adjacent gap). The ANGLE binaries ride with the
JSC bundle as undeclared passengers. Question: declare them as a pinned
dependency (with the hashes in B0-2 and the ANGLE version 2.1.29448
recorded here) or vendor them as a named component? Until decided, the
build phases must not copy natives from any other checkout.

Q4 -- TexImageSource gaps (adjacent gap). No ImageBitmap, no
HTMLVideoElement/VideoFrame, no OffscreenCanvas in NCT. Question: stub
these TexImageSource arms as errors per spec, or queue the missing DOM
features first? Checklist home: B2 typedef row.

## 6. ASCII verification

Byte scan of both authored files (any byte > 126 fails):

plans/webgl-checklist.md: ASCII-clean, 0 non-ASCII bytes.
stop-report.md: ASCII-clean, 0 non-ASCII bytes.

(Scan command: Get-Content -AsByteStream piped through a >126 test;
run before finishing; result recorded here.)

## 7. Files written

- plans/webgl-checklist.md (new): both phases, censused, with the
  backend inventory as its first backend section. Total 188 rows:
  Phase 1 139 (0 BUILT / 1 PARTIAL / 138 ABSENT), Phase 2 49
  (0 / 0 / 49).
- stop-report.md (new, this file).

No product code was written: src, the engine submodule, tools, and all
gates are untouched. Scratch probes live outside the repo at
C:\dev\webgl-probe-scratch (eglprobe, skiprobe, wglprobe) and are
never committed. Nothing was committed or pushed; both files are left
in the working tree for Kavi to verify, commit and push.

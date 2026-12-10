# WebGPU Spec Sweep -- Phase 1 Checklist (census + build order)

Scope: Phase 1 analysis only. No product code. This file lands on
candidate/webgpu when Kavi commits it after verification.

## 0. Named spec texts (source of record)

- WebGPU, living Editor's Draft, fetched 2026-12-10 from
  https://gpuweb.github.io/gpuweb/ -- Editor's Draft dated
  8 December 2026, source commit e868a14
  (spec/index.bs at github.com/gpuweb/gpuweb). The dated
  /TR/ snapshot (https://www.w3.org/TR/webgpu/) is NOT the
  source of record. Both texts fetched live; no third-party
  digest substituted.
- WGSL, living Editor's Draft, fetched 2026-12-10 from
  https://gpuweb.github.io/gpuweb/wgsl/ -- Editor's Draft
  dated 8 December 2026, same source commit e868a14
  (wgsl/index.bs). The dated snapshot
  (https://www.w3.org/TR/WGSL/) is NOT the source of record.

Section numbers below are the living drafts' own numbering.
Rows from the IDL name the interface, mixin, dictionary or
enum; all other rows cite prose sections.

## 1. Conformance position (up front, per the commission)

WebGPU CTS (https://github.com/gpuweb/cts) is browser-run
JS/HTML. The Checks harness executes none of it: executed = 0,
skipped = all. Running any of it would require a document
loader that serves the CTS HTML harness inside NCT Browser
plus working WebGPU bindings underneath; neither exists.
This line stands until the build phase revisits it.

## 2. Standing rules recorded for the build phase

- Bridge rule: bindings sit over a NEUTRAL bridge interface
  (the ICanvasBridge pattern of Checks section 273); no
  native WebGPU types above the seam; exactly one native
  backend behind it. Ordering notes below mark where the
  seam falls: every "create" row crosses it.
- Presentation rule: v1 is readback of the rendered result
  into the paint stage (the canvas bridge's shape).
  GPU-composited presentation is a named later optimisation
  and is NOT claimed in this sweep.
- Honesty rules: spec-named errors only; adapter/device
  acquisition fails per spec (requestAdapter resolves null,
  promises reject with the spec's named errors) with no
  half-alive device; supportedFeatures and limits report
  only what the backend genuinely reports.

## 3. Census key

- BUILT: present in NCT Browser with file + symbol evidence.
- PARTIAL: present in part, with what is missing named.
- ABSENT: not present; evidence is the failed search
  recorded in section 17.

Starting expectation confirmed: every WebGPU row is ABSENT.
Adjacent non-WebGPU machinery is recorded PRESENT with its
own evidence in section 11, not as BUILT rows.

## 4. Group A -- Initialization (WebGPU section 4)

Build order 1. Everything else hangs off the device.

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| A1 | 4.1 | `navigator.gpu`: the GPU provider on Navigator | ABSENT |
| A2 | 4.2 | `GPU` interface: `requestAdapter`, `getPreferredCanvasFormat`, `wgslLanguageFeatures` | ABSENT |
| A3 | 4.2.2 + `GPURequestAdapterOptions` | Adapter selection: `powerPreference`, `forceFallbackAdapter`, `featureLevel` | ABSENT |
| A4 | 4.3 | `GPUAdapter` interface: `features`, `limits`, `info`, `requestDevice`, `requestAdapterInfo` | ABSENT |
| A5 | 4.3.1 | `GPUDeviceDescriptor` dictionary | ABSENT |
| A6 | 4.4 | `GPUDevice` interface: `features`, `limits`, `adapterInfo`, `queue`, `destroy`, `lost`, error-scope and uncaptured-error methods, all `create*` methods | ABSENT |
| A7 | 4.4 | Device loss: `lost` promise, `GPUDeviceLostInfo`, `GPUDeviceLostReason` | ABSENT |

Note: all `create*` methods on GPUDevice (buffer, texture,
sampler, bind group, pipeline, shader, command encoder,
query set, etc.) are enumerated again under their own
groups; A6 records the interface itself.

## 5. Group B -- Buffers (WebGPU section 5)

Build order 5 (after shader modules; buffers back bindings).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| B1 | 5.1 + `GPUBufferDescriptor` | `GPUBuffer` interface and its descriptor | ABSENT |
| B2 | 5.1.2 + `GPUBufferUsage` | Buffer usage flags | ABSENT |
| B3 | 5.1.3 / 5.1.4 | Buffer creation and destruction | ABSENT |
| B4 | 5.2 + `GPUMapMode` | Buffer mapping: `mapAsync`, `getMappedRange`, `unmap` | ABSENT |

## 6. Group C -- Textures and texture views (WebGPU section 6)

Build order 6.

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| C1 | 6.1 + `GPUTextureDescriptor` | `GPUTexture` interface and its descriptor | ABSENT |
| C2 | 6.1.2 + `GPUTextureUsage` | Texture usage flags | ABSENT |
| C3 | 6.1.3 / 6.1.4 | Texture creation and destruction | ABSENT |
| C4 | 6.2 | `GPUTextureView` interface and view creation | ABSENT |
| C5 | 6.3 + 26.1 + `GPUTextureFormat` | Texture formats enum and format capabilities table | ABSENT |
| C6 | 6.4 + `GPUExternalTexture` | External textures and import | ABSENT |
| C7 | 6.5 | Sampling external texture bindings | ABSENT |

## 7. Group D -- Samplers (WebGPU section 7)

Build order 6 (with textures).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| D1 | 7.1 + `GPUSamplerDescriptor` | `GPUSampler` interface and its descriptor | ABSENT |
| D2 | 7.1.2 | Sampler creation | ABSENT |

## 8. Group E -- Resource binding (WebGPU section 8)

Build order 7. Bind-group validation (layout compatibility,
8.1.2) is a NAMED BOUNDARY: rote ends where the decision
lives about where layout compatibility is checked. The rows
exist; the placement decision is deferred (section 13).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| E1 | 8.1 | `GPUBindGroupLayout` interface and layout creation | ABSENT |
| E2 | 8.1.2 | Bind group layout compatibility rule | ABSENT |
| E3 | 8.2 | `GPUBindGroup` interface and creation | ABSENT |
| E4 | 8.3 | `GPUPipelineLayout` interface and creation | ABSENT |

## 9. Group F -- Shader modules (WebGPU section 9)

Build order 4. WGSL compilation (where shader compilation
and validation live) is a NAMED BOUNDARY; the
shader-compiler design section is deferred (section 13).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| F1 | 9.1.1 + `GPUShaderModuleDescriptor` | `GPUShaderModule` creation | ABSENT |
| F2 | 9.1.1.1 | Shader module compilation hints | ABSENT |
| F3 | 9.1.2 + `GPUCompilationInfo`, `GPUCompilationMessage`, `GPUCompilationMessageType` | Compilation information | ABSENT |

## 10. Group G -- Pipelines (WebGPU section 10)

Build order 8.

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| G1 | 10.1 + `GPUProgrammableStage` | Base pipeline, default layout, programmable stage | ABSENT |
| G2 | 10.2 | `GPUComputePipeline` interface and creation | ABSENT |
| G3 | 10.3 | `GPURenderPipeline` interface and creation | ABSENT |
| G4 | 10.3.2 / 10.3.3 / 10.3.5 incl. blend / 10.3.6 / 10.3.7 | Primitive, multisample, fragment/color-target, depth/stencil, vertex state (`GPUPrimitiveState`, `GPUMultisampleState`, `GPUFragmentState`, `GPUColorTargetState`, `GPUBlendState`, `GPUDepthStencilState`, `GPUVertexState`) | ABSENT |
| G5 | 10.3.7.1 + `GPUVertexFormat` | Vertex formats | ABSENT |

## 11. Group H -- Commands, passes, queues, queries (WebGPU sections 11-20)

Build order 9. Sub-groups keep the spec's shape.

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| H1 | 11 | Copies: buffer copies, texel copies (`GPUTexelCopyBufferLayout/Info`, `GPUTexelCopyTextureInfo`, `GPUCopyExternalImageDestInfo/SourceInfo`) | ABSENT |
| H2 | 12 + `GPUCommandBuffer` | Command buffers and creation | ABSENT |
| H3 | 13 + `GPUCommandsMixin`, `GPUCommandEncoder` | Command encoding: encoder creation, copy commands, query commands, finalization | ABSENT |
| H4 | 14 | Programmable passes: bind groups, immediate data | ABSENT |
| H5 | 15 | Debug markers: `pushDebugGroup`, `popDebugGroup`, `insertDebugMarker` | ABSENT |
| H6 | 16 + `GPUComputePassEncoder` | Compute passes: creation, dispatch, finalization | ABSENT |
| H7 | 17 + `GPURenderPassEncoder`, `GPURenderCommandsMixin` | Render passes: creation, attachments, load/store ops, drawing, rasterization state, queries, bundles | ABSENT |
| H8 | 18 + `GPURenderBundleEncoder`, `GPURenderBundle` | Render bundles: creation, encoding, finalization | ABSENT |
| H9 | 19 + `GPUQueue` | Queues: `submit`, `onSubmittedWorkDone`, `writeBuffer`, `writeTexture`, `copyExternalImageToTexture` | ABSENT |
| H10 | 20 + `GPUQuerySet`, `GPUQueryType` | Query sets: creation, destruction, occlusion and timestamp queries | ABSENT |

## 12. Group I -- Canvas rendering (WebGPU section 21)

Build order 3 (right after the error model, before shaders:
the canvas context is the visible seam; v1 presentation is
readback through it).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| I1 | 21.1 | `HTMLCanvasElement.getContext("webgpu")` mode | ABSENT |
| I2 | 21.2 + `GPUCanvasContext` | Canvas context: `configure`, `unconfigure`, `getCurrentTexture` | ABSENT |
| I3 | 21.4 + `GPUCanvasConfiguration` | Canvas configuration dictionary | ABSENT |
| I4 | 21.5 + `GPUCanvasAlphaMode` | Canvas alpha modes | ABSENT |
| I5 | 21.3 | HTML specification hooks | ABSENT (no hook surface in this codebase) |

Adjacent fact (PRESENT, not a WebGPU row): getContext today
returns a 2d context only for kind "2d" and null for every
other kind, so getContext("webgpu") returns null
(DomBindings.cs CallCanvasGetContext). Checks section 273
pilot asserts getContext('webgl') === null on the same path.

## 13. Group J -- Errors and debugging (WebGPU section 22)

Build order 2 (spec-named errors from the start; the device
cannot fail per spec without them).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| J1 | 22.1 | Fatal errors | ABSENT |
| J2 | 22.2 + `GPUError`, `GPUValidationError`, `GPUOutOfMemoryError`, `GPUInternalError` | Error family | ABSENT |
| J3 | 22.3 + `GPUErrorFilter` | Error scopes: `pushErrorScope`, `popErrorScope` | ABSENT |
| J4 | 22.2/22.3 + `GPUUncapturedErrorEvent` | Uncaptured-error events (`uncapturederror`) | ABSENT |
| J5 | 22.4 | Telemetry | ABSENT (informative; no bindings) |

## 14. Group K -- No-binding sections (WebGPU sections 3, 23, 24)

Sections 3 (Fundamentals: conventions, asynchrony,
coordinate systems, programming model, internal objects,
optional capabilities, color spaces), 23 (Detailed
Operations: computing and rendering algorithms) and 24
(Type Definitions: colors and vectors) define behavior, not
bindings. They constrain the build (invalidity contagion
3.2.1, promise ordering 3.2.2, resource usages 3.4.3) but
contribute no checklist rows of their own. Recorded here so
the sweep can show it read them.

## 15. Group L -- Feature index (WebGPU section 25)

Build order 10 (last; gated on the deferred
feature-negotiation design, section 16).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| L1 | 25.1 | `core-features-and-limits` | ABSENT |
| L2 | 25.2 | `depth-clip-control` | ABSENT |
| L3 | 25.3 | `depth32float-stencil8` | ABSENT |
| L4 | 25.4 | `texture-compression-bc` | ABSENT |
| L5 | 25.5 | `texture-compression-bc-sliced-3d` | ABSENT |
| L6 | 25.6 | `texture-compression-etc2` | ABSENT |
| L7 | 25.7 | `texture-compression-astc` | ABSENT |
| L8 | 25.8 | `texture-compression-astc-sliced-3d` | ABSENT |
| L9 | 25.9 | `timestamp-query` | ABSENT |
| L10 | 25.10 | `indirect-first-instance` | ABSENT |
| L11 | 25.11 | `shader-f16` | ABSENT |
| L12 | 25.12 | `rg11b10ufloat-renderable` | ABSENT |
| L13 | 25.13 | `bgra8unorm-storage` | ABSENT |
| L14 | 25.14 | `float32-filterable` | ABSENT |
| L15 | 25.15 | `float32-blendable` | ABSENT |
| L16 | 25.16 | `clip-distances` | ABSENT |
| L17 | 25.17 | `dual-source-blending` | ABSENT |
| L18 | 25.18 | `subgroups` | ABSENT |
| L19 | 25.19 | `texture-formats-tier1` | ABSENT |
| L20 | 25.20 | `texture-formats-tier2` | ABSENT |
| L21 | 25.21 | `primitive-index` | ABSENT |
| L22 | 25.22 | `texture-component-swizzle` | ABSENT |
| L23 | 25.23 | `subgroup-size-control` | ABSENT |
| L24 | 25.24 | `texture-compression-unaligned` | ABSENT |
| L25 | 25.25 | `atomic-vec2u-min-max` | ABSENT |

Also ABSENT with the same gate: `GPUFeatureName` enum
(3.6.1.1), `GPUSupportedFeatures` (3.6.2.2),
`GPUSupportedLimits` (3.6.2.1), `GPUAdapterInfo` (3.6.2.4),
`WGSLLanguageFeatures` (3.6.2.3), limits table (3.6.2).

## 16. WGSL enumeration (checklist depth)

The full WGSL text (sections 1-17) is compiler-internal.
The checklist carries what the build order depends on; the
rest is deferred to the shader-compiler design (section 18).

| Row | Spec ref | Item | State |
|-----|----------|------|-------|
| W1 | WGSL 2.1-2.4 as exposed by WebGPU 9.1 | Shader lifecycle, module errors, diagnostics, limits -- via createShaderModule / getCompilationInfo only | ABSENT |
| W2 | WGSL 13 + 12.16 | Entry points: `vertex`, `fragment`, `compute` stages, entry-point declaration, shader interface | ABSENT |
| W3 | WGSL 14.3 | Address spaces: `function`, `private`, `workgroup`, `uniform`, `storage`, `handle` | ABSENT |
| W4 | WGSL 13.3.1.1 | Built-in inputs/outputs (20 values: position, vertex_index, front_facing, frag_depth, global/local invocation ids, num_workgroups, workgroup_id, sample_index/mask, primitive_index, clip_distances, subgroup values, and the rest as the text enumerates) | ABSENT |
| W5 | WGSL 17 (groups 17.1-17.14) | Built-in functions by group: constructors, bit reinterpretation, logical, array, numeric, derivative, texture, atomic, packing, sync, subgroup, quad, buffer-view | ABSENT |
| W6 | WGSL 4.1 + WebGPU 3.6.2.3 | Language extensions (`enable` directives) and `WGSLLanguageFeatures` | ABSENT (gated on feature negotiation, section 19) |
| W7 | WGSL 6-12, 14-15 | Types, declarations, expressions, statements, functions, attributes, memory model, execution semantics -- compiler-internal, no direct bindings | ABSENT (deferred to section 18) |

## 17. Census totals

Binding rows (A-J, L, W1-W6): 7 + 4 + 7 + 2 + 4 + 3 + 5 +
10 + 5 + 5 + 25 + 6 = 83 rows: BUILT 0, PARTIAL 0,
ABSENT 83. Informative/no-binding records (K, W7, J5-counted-
above): no state owed. Deferred design sections: 2 (below).

Evidence for every ABSENT: case-insensitive search of
src/Nct.Browser.* and external/nct-layout-engine
(csharp, web) for webgpu, navigator.gpu, GPUAdapter, dawn,
wgpu and graphite returns no source hit; DomBindings.cs
carries no `gpu` member (NctNavigator exposes exactly
language, languages, cookieEnabled, userAgent, appVersion,
platform); CallCanvasGetContext returns null for any kind
other than "2d".

## 18. DEFERRED D1 -- Shader-compiler section (named, not answered)

Pending the WebGL sweep's Q1 (GLSL validation placement).
The build phase must decide, and this session does not:

- Q-SC1: Where does WGSL compilation and validation live --
  in the bindings (managed), behind the neutral seam (the
  backend compiles), or split (managed validation, backend
  compilation)? The bridge rule says no native WebGPU types
  above the seam; a WGSL text string is not a native type,
  so both placements satisfy the letter. Placement is open.
- Q-SC2: Where do compilation-info messages
  (GPUCompilationMessage, F3) originate, and what validates
  the compilation-hints (F2)?
- Q-SC3: Does the seam carry WGSL source text, an
  intermediate form, or a compiled backend module? Each
  choice moves the seam and changes what the backend must be.

## 19. DEFERRED D2 -- Feature-negotiation section (named, not answered)

Pending the WebGL sweep's Q2 (the extension allowlist
return). The build phase must decide, and this session does
not:

- Q-FN1: Which features (Group L) would a build request or
  require on each adapter, and which are refused by policy?
- Q-FN2: What is the adapter-selection policy
  (high-performance vs low-power vs fallback, section 4.2.2)
  given no backend is decided yet?
- Q-FN3: What do `supportedFeatures` and `limits` report
  before a backend exists -- the spec's failure mode is
  requestAdapter resolving null, and the honesty rule keeps
  it that way; the open point is only what the selection
  policy becomes once candidate (c) resolves to a real
  backend (see stop-report).

## 20. Build order (for the programme)

1. A (initialization) with J (error model) from the start.
2. I (canvas context; readback presentation).
3. F + W1-W5 (shader modules; WGSL surface) -- gated on D1.
4. B, C, D (buffers, textures, samplers).
5. E (binding) -- validation placement is the E2 boundary.
6. G (pipelines), then H (encoding, passes, queues, queries).
7. L + W6 (features) -- gated on D2. CTS stays at 0 until a
   backend exists; no CTS row is scheduled before one does.

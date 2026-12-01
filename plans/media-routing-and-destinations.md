# Media routing, rendering, and editing

## Goal and scope

Provide a browser-local framework that identifies a resource's media type and routes it to an appropriate viewer, editor, previewer, or exporter. Start with usable built-in destinations for plain text, Markdown, JSON, and YAML. Design interfaces so other NCT applications can potentially reuse them, but do not build the full NCT Platform or claim third-party extension support before it exists.

## Resources, activities, and pipelines

```text
Open or receive a resource → resolve its type → select an activity/destination
                           → document session → viewer/editor/preview/exporter
                           → appropriate parser, renderer or host adapter
```

Routing chooses a destination; that destination and its adapters perform decoding, rendering or editing. A PDF viewer and Markdown preview both support viewing but have different pipelines. Editing source, rendering a preview, saving the original and exporting a different format are distinct activities with separate capabilities.

Top-level resources (such as opening a PDF or SVG document) can be routed to a media destination. Web-page subresources—images, scripts, fonts and stylesheets—remain governed by the browser's resource-loading and security rules. Those paths may share lower-level decoders or SVG/Skia components where semantics and lifetime allow. Inline SVG remains part of the HTML rendering pipeline.

## Directory and runtime registry

Provide a navigable MIME-oriented directory tree. The following is illustrative; use valid portable names and existing project conventions. Each MIME entry documents its registered destinations, implementation/library, status and platform availability, tests and limitations. Where a MIME type has aliases or several types use one destination, use shared implementations and explicit registrations rather than duplicated code.

```text
Media/
  Registry/          # type resolution, registration, destination selection
  Documents/         # document sessions and save contracts
  Mime/
    application/json/
    application/pdf/
    image/png/
    image/svg+xml/
    text/plain/
    text/markdown/
    ...              # YAML types/aliases verified before registration
```

The runtime registry resolves MIME type plus requested activity to compatible destinations. Each destination has a stable ID, supported media types and extensions, supported actions (view, preview, edit, export), read-only/writable capabilities, host/library requirements, availability, settings schema and a factory or host adapter. MIME entries point to these registrations; the registry itself is independent of Skia or a PDF library.

Examples: standalone SVG → SVG viewing adapter → Skia, or SVG source editor; PDF → chosen PDF rendering adapter when available; JSON → source editor or future structured viewer. An unsupported destination must be reported as unavailable, not represented as a working placeholder.

## Documents, editing and saving

A document session owns the source bytes or text, resource identity, encoding and line endings, dirty state and lifecycle. Editors and previews can share a session; the source remains authoritative. Markdown preview is derived from the current source. Invalid JSON or YAML must still open as editable source with diagnostics. Preserve original source and comments where applicable; structured round-trip editing requires its own guarantees and tests.

Loading, editing, saving and exporting are separate operations. Save needs a writable destination, clear encoding and line-ending behavior, dirty-state handling, cancellation and error reporting. View-only handlers do not imply write access. Users can override a default, such as opening JSON as text or inspecting HTML source.

## User settings and extensibility

Settings should let a person choose default viewer and editor separately for each media type, inspect other compatible destinations, select Open With for a single resource, and configure destination-specific options such as theme, indentation, zoom, background or rendering quality. Destinations can publish a validated settings schema that the Settings UI or Inspector renders. Store preferences separately from built-in registrations; validate unavailable or removed destination IDs and fall back predictably without discarding the user's intent.

The design should permit built-in destinations, installed extensions, external applications, and user-created destinations. Define a versioned extension interface, capability and platform declarations, lifecycle and diagnostics. Third-party code loading, installation, sandboxing/permissions, compatibility and updates require a separate design and must not be implied by the registry or exposed as working features prematurely. External app handoff must follow host permissions and clearly distinguish viewing from write-back.

## Type resolution and web policy

Resolve local files and HTTP responses with explicit, separately documented policies: declared content type, file extension, explicit user choice, and unknown or misleading types may conflict. Follow applicable MIME sniffing, navigation and subresource standards where relevant; avoid arbitrary extension guesses overriding web security requirements. Define safe fallback, diagnostics and Open With behavior. Apply encoding detection and size/cancellation limits; do not execute source just because it is opened. Markdown embedded HTML, scripts and remote resources need explicit preview policies.

## Ordered task list

Work through the tasks in order. Inspect current browser, layout-engine, and GUI code before adding abstractions; reuse proven paths. Record tests, commands, platform, results and unresolved gaps. Preserve unrelated edits and keep the geometry kernel independent of media or browser-specific policy.

### 1. Inventory and contracts

- [ ] Read repository instructions and current navigation, fetch, image/SVG, controls, document/editor, settings and platform code. Record commits, working trees and existing extension or MIME mechanisms.
- [ ] Define `MediaResource`, media-type resolution, document session, action and destination contracts, including asynchronous lifecycle, cancellation, errors, availability, ownership and source identity. Document navigation vs local file vs subresource policy and the first-slice scope.
- [ ] Specify deterministic type precedence, aliases, unknown/mismatched types, explicit user overrides, fallback behavior and platform-safe MIME directory naming. Reference applicable standards and add a design decision for Markdown HTML/remote resource handling.
- [ ] Define a versioned destination descriptor and settings schema contract, and choose persistence boundaries; do not implement speculative plugin loading as a prerequisite for built-in support.

### 2. Registry and plain-text vertical slice

- [ ] Implement a browser-local registry with stable IDs, validation, deterministic selection, multiple destinations, availability checks and built-in registration; expose resolution diagnostics and a read-only fallback. Add MIME directory documentation and representative registrations.
- [ ] Implement a shared plain-text document session, read-only viewer, editable source destination and host integration. Support explicit open/view/edit actions, dirty state and save errors, encoding and line-ending policy; do not silently write files.
- [ ] Add meaningful tests for registration, duplicate IDs, resolution precedence, unsupported types, unavailable destinations, fallback, cancellation, malformed input, encoding, edits and save failures. Exercise an end-to-end open → edit → save/reopen flow using temporary files.

### 3. Markdown, JSON and YAML

- [ ] Register text/Markdown viewing and source editing; add a live derived preview using a selected maintained parser, with explicit sanitization and external-resource policy. Preserve source and handle invalid content without data loss.
- [ ] Register JSON and YAML source viewing/editing, aliases and extensions based on verified media type handling. Add parse diagnostics and optional structured views only when their dependencies and round-trip constraints are understood. Confirm invalid input remains editable.
- [ ] Test selection by declared type, extension and user override; malformed data, Unicode/encodings, line endings, unsaved changes and preview updates. Record library versions, licensing and platform availability.

### 4. Settings and extensibility seam

- [ ] Implement per-type default viewer/editor and Open With selection using compatible available destinations. Persist choices independently of registrations, support deterministic fallback and retain unavailable preferences for later recovery.
- [ ] Implement destination settings schema validation and a minimal Settings/Inspector UI for built-in destinations. Test configuration persistence, incompatible options and missing destinations.
- [ ] Document and test the extension adapter contract for built-in implementations; record design and outstanding security/platform work for user-created plugins and external apps. Do not load arbitrary third-party code until permissions, isolation, compatibility and update policy are designed and implemented.

### 5. Extend and verify

- [ ] Inventory existing image and SVG renderers and connect a standalone SVG/image viewer to their adapters without changing inline SVG behavior. Add PDF registration and documentation only when a real compatible viewer/library is selected and available; do not claim PDF editing exists.
- [ ] Run unit and integration suites, browser navigation and subresource regressions, and relevant platform tests. On the Windows rig, verify actual UI, persistence, rendering and editing paths. Record pass/fail/skips and any unavailable dependencies.
- [ ] Update each implemented MIME directory and user-facing documentation with destinations, library, tested platform and limits. Leave the work reviewable; commit or push only when authorized by the user or existing instructions.

## Product goal: a browser and document host

NCT Browser should make everyday files useful without requiring the user to find an extension merely to view common formats such as Markdown (`.md` and `.markdown`). It should also open code files in a code-aware editor rather than presenting every file as undifferentiated plain text. People should be able to edit supported files on disk and save them like regular editors, and install media/editor packs for additional formats and specialized workflows.

A **media extension** can provide any combination of the following distinct capabilities. A renderer does not automatically provide an editor, and each capability must have its own availability and permissions:

| Extension capability | Destination | Example |
| --- | --- | --- |
| Rendering | Embedded in a page or another document | SVG in a web page or a Markdown preview in a project view. |
| Viewing | A separate viewport for inspecting a resource | Open an image, PDF, Markdown document, DOCX or spreadsheet in a tab. |
| Editing | A separate viewport that can modify a resource and save it when authorized | Edit Markdown, source code, JSON, YAML, DOCX or XLSX. |

A single extension may implement one or all three. Built-in common-format support and user-installed editor packs use the same destination interfaces and registry. Users can select and configure defaults for each capability and use Open With to choose another destination.

Code files are a first-class category: determine a likely language using filename, extension, media type and explicit user selection; provide syntax-aware editing when available, with plain text as a safe fallback. Detection is a hint, not a guarantee.

The disk document session owns the selected file's identity, source and save state. Provide Save and Save As, preserve encoding and line endings according to a documented policy, report failures and detect external modifications where possible; request an explicit conflict decision before overwriting a changed file. Page scripts do not gain filesystem authority merely because a local document is open. Permissions, extension trust and any sandboxing for user-supplied code must be designed and implemented, not assumed.

For rich formats such as DOCX and XLSX, stage built-in viewing separately from editing. Do not claim lossless editing or overwrite an original silently unless supported content preservation and round-trip tests justify that claim; communicate unsupported features and allow a safe Save As path. PDF, image and video renderers/editors follow the same explicit capability model.

## Additional product-goal tasks

These tasks supplement the ordered implementation list above; perform the inventory and contracts before adding format-specific dependencies.

- [ ] Define separate embedded-rendering, standalone-viewing and standalone-editing extension capabilities, interfaces and host permissions. Specify whether a destination can read, edit, save, export or access external resources; test that capabilities are not inferred from each other.
- [ ] Include `.md` and `.markdown` in the built-in Markdown route, and provide a code-aware editor for common filename/extension cases with explicit language override and plain-text fallback. Test both routes without requiring extension-store installation.
- [ ] Implement disk document sessions with Save, Save As, dirty state, encoding/line-ending preservation policy, failure handling and external-change conflict detection; verify changes survive reopen and no external changes are overwritten without an explicit decision.
- [ ] Inventory and choose suitable libraries and tested platforms for built-in DOCX/XLSX viewing. Document unsupported rendering and choose safe behavior for unavailable handlers; test representative documents before claiming built-in support.
- [ ] Design editable DOCX/XLSX round-trip preservation and diagnostics before enabling overwrite of originals. Add test documents with styles, tables, formulas and other features according to the supported subset, and offer safe Save As behavior for incomplete coverage.
- [ ] Specify an installable media/editor-pack extension type with versioned descriptors, per-capability permissions, lifecycle, configuration, compatibility and removal/fallback behavior. Add a built-in adapter proof first; do not load arbitrary third-party code until installation, trust and isolation controls are implemented and tested.

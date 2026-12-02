# Custom JavaScriptCore build

NCT Browser runs its own JavaScriptCore build. The stock WinCairo-family
DLLs expose no module support through the plain-C API (the API global
object's module-loader slots are null), so the browser builds JavaScriptCore
from source with a small module shim patched in. Classic scripts and native
ES modules then share one context, one global object and the existing DOM
bindings, and module source reaches the engine only through the host —
never the file system.

## Pin

- WebKit main @ `e037ae114683216e720af2f82f08b27a4bd2e516`
  (2026-11-26T23:47Z, the last main commit before Playwright's WebKit
  roll 2403; the roll itself has no public source mapping, so this is the
  plan's documented fallback pin.)
- Port: `JSCOnly`. Compiler: clang-cl (WebKit's Windows CMake requires
  the clang builtins). Build type: Release. Dependencies via vcpkg
  (WebKitForWindows registry): ICU 77.1.
- Unpatched DLL: 34,803,712 bytes, SHA-256
  739D1212471BE9BA7BF00DCC8F2B887FD52522665B6BD3620B790009AC3E16AE —
  verified against the browser's full Checks gate (778 assertions) before
  the shim was applied.

## The shim

`module-shim.patch` (one file, `Source/JavaScriptCore/API/JSAPIGlobalObject.cpp`,
+157/−4):

- Fills the method table's `moduleLoaderImportModule`, `moduleLoaderResolve`,
  `moduleLoaderFetch` and `moduleLoaderCreateImportMetaProperties` slots
  (the class already declared these statics; only the ObjC build
  implemented them). `moduleLoaderEvaluate` stays null.
- Resolve: absolute URLs are their own key; other specifiers resolve
  against the referrer with ordinary URL rules; with no usable referrer
  the specifier itself is the key.
- Fetch: forwards to a host-registered callback exported from the DLL as
  `NCTJSCSetModuleFetchCallback`. The callback receives the requesting
  `JSGlobalContextRef` (so the host routes per page), the resolved key
  and the referrer as UTF-16, and returns a malloc'd UTF-16 source
  string (the engine frees it) or null to fail the fetch. There is no
  file-system or network access in the engine.
- `import.meta` carries `url` (the resolved key).

Proven by a standalone harness (cyclic two-module graph sharing a global
with a classic script, live bindings across the cycle, `import.meta.url`,
top-level await, and rejections for a missing module, a missing export
and a syntax error — all expectations met, 2026-12-02).

## Recipe (Windows rig)

1. Fetch the pin: `git fetch --depth 1 origin e037ae114683216e720af2f82f08b27a4bd2e516`
   in a WebKit clone; check out FETCH_HEAD.
2. Apply `module-shim.patch`.
3. Toolchain: Visual Studio with the NativeDesktop workload and the
   C++ Clang component, Windows SDK 10.0.26100, Ruby on PATH (offline
   assembler generation), Git's Perl. vcpkg from the VS installation
   (`VCPKG_ROOT`), WebKit's `vcpkg.json` supplies ICU.
4. Configure with the vcpkg toolchain file, `-DPORT=JSCOnly`,
   `-DCMAKE_C_COMPILER=clang-cl -DCMAKE_CXX_COMPILER=clang-cl`,
   `-DCMAKE_BUILD_TYPE=Release`, Ninja generator, inside a vcvarsall
   x64 environment.
5. Build the `JavaScriptCore` target. Outputs land in `build/bin`:
   `JavaScriptCore.dll` plus the ICU 77 DLLs.
6. Copy those DLLs into `src/Nct.Browser.Core/JavaScript/native/win-x64/`
   (gitignored; see that folder's README).

## Rollback

The Playwright r2403 bundle described in git history runs classic scripts
identically (the Checks gate passes against either DLL) but has no module
shim export; the browser treats the missing export as "native modules
unavailable" and module scripts fail with a diagnostic.

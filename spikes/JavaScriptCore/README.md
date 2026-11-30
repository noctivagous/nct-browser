# S0 spike: JavaScriptCore from C# — PASS (2026-11-30)

Question: can C# drive JavaScriptCore's flat C API from a WinCairo-family
Windows build, well enough to stand behind `IJsEngine`?

Setup: Playwright's WebKit bundle for Windows (revision 2403,
`webkit-win64.zip`, 66 MB) extracted on the Windows rig; its root carries
`JavaScriptCore.dll` (~35 MB) plus dependency DLLs. The spike ran with the
bundle directory on PATH.

Gates, all green on the rig:
- `JSEvaluateScript("1 + 2")` → number 3
- string concatenation → "abcdef" via JSValueToStringCopy
- a C# delegate installed as the global function `nctAdd` → `nctAdd(20, 22)` = 42
- `JSValueProtect` + forced .NET GC + `JSGarbageCollect` → value still readable
- `throw new Error('boom')` → exception surfaces as "Error: boom"

One API correction found by the spike: the global object accessor is
`JSContextGetGlobalObject`, not `JSGlobalContextGetGlobalObject` (the latter
is not exported).

Verdict: GO. The production binding is `JavaScriptCoreEngine` in
`src/Nct.Browser.Core/JavaScript`, same P/Invoke surface. Run the spike with
`run-jsc-spike.ps1` on the rig (expects the bundle at C:\dev\spikes\jsc).

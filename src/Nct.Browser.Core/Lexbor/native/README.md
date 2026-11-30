# Native Lexbor binding

`nctlexbor.dll` is the HTML parser behind `LexborHtmlParser`. It is built from
two sources:

- `nct_lexbor_shim.c` (committed): a flat event-stream API over the lexbor DOM.
  It parses bytes with `lxb_html_document_parse`, walks the native tree once,
  and reports elements, attributes, text, comments and the doctype as events.
  The native document is destroyed before the call returns; no native pointers
  escape, per the `IHtmlByteParser` contract.
- `lexbor_html.h` (not committed): the lexbor single-file amalgamation,
  generated from **lexbor v2.7.0** with modules=html and port=windows_nt via
  https://lexbor.com/generate/amalgamation (Apache License 2.0).

Build with `build-native.ps1` (downloads the amalgamation when missing, then
compiles with the Visual Studio C++ toolchain). The resulting
`win-x64/nctlexbor.dll` is committed so the browser runs without a C++
toolchain; `Nct.Browser.Core.csproj` copies it to the output directory when
present, and `LexborHtmlParser.IsAvailable` reports false when it is not.

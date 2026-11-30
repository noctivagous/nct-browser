using Nct.Layout.Browser;

namespace Nct.Browser.Core.Lexbor;

/// <summary>
/// Lexbor HTML parser binding. The native library is not configured yet, so Parse
/// throws NotSupportedException: the browser must never silently fall back to a
/// different parser. When the binding lands it will P/Invoke lxb_html_document_parse,
/// walk the native tree once into ParsedHtml records, and destroy the native
/// document before returning — no native pointers escape, per IHtmlByteParser.
/// </summary>
public sealed class LexborHtmlParser : IHtmlByteParser
{
    public static bool IsAvailable => false;
    public ParsedHtml Parse(ReadOnlyMemory<byte> bytes, string? encodingOverride) =>
        throw new NotSupportedException("The Lexbor native library is not configured in this build. See docs/ARCHITECTURE.md.");
}

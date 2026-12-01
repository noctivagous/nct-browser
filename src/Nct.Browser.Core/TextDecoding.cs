using System.Text;

namespace Nct.Browser.Core;

/// <summary>
/// The shared byte-to-text boundary for fetched web text (stylesheets,
/// scripts, fetch() bodies). The encoding comes from the transport's
/// declared charset; an undeclared or unknown charset falls back to
/// UTF-8, and a leading byte-order mark never survives into the text.
/// The code-pages provider is registered here, by the decoding type
/// itself, so a declared windows-1252 (or similar) decodes correctly
/// regardless of which parser the host happens to use — previously
/// that depended on the lexbor parser's static constructor having
/// run. HTML import is separate: the lexbor path transcodes to UTF-8
/// bytes for the native parser and keeps its own rules.
/// </summary>
public static class TextDecoding
{
    static TextDecoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string DecodeBytes(byte[] bytes, string? characterSet)
    {
        if (characterSet is { Length: > 0 } charset)
        {
            try { return StripBom(Encoding.GetEncoding(charset).GetString(bytes)); }
            catch (ArgumentException) { /* unknown charset: fall through to UTF-8 */ }
        }
        return StripBom(Encoding.UTF8.GetString(bytes));
    }

    private static string StripBom(string text) => text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
}

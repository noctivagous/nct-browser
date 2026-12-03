using System.Text;

namespace Nct.Browser.Core;

/// <summary>
/// The shared byte-to-text boundary for fetched web text (stylesheets,
/// scripts, fetch() bodies). The encoding comes from the transport's
/// declared charset, resolved through the WHATWG label table shared
/// with TextDecoder; an undeclared or unknown charset falls back to
/// UTF-8, and a leading byte-order mark never survives into the text.
/// The code-pages provider is registered by the decoding types
/// themselves, so a declared windows-1252 (or similar) decodes
/// correctly regardless of which parser the host happens to use.
/// HTML import is separate: the lexbor path transcodes to UTF-8
/// bytes for the native parser and keeps its own rules.
/// </summary>
public static class TextDecoding
{
    static TextDecoding() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string DecodeBytes(byte[] bytes, string? characterSet)
    {
        if (characterSet is { Length: > 0 } charset
            && TextEncodings.TryResolveLabel(charset, out var info))
        {
            if (info.Kind == TextEncodings.Kind.Replacement)
                return bytes.Length == 0 ? "" : "\uFFFD";
            return StripBom(new IncrementalDecoder(info, fatal: false, ignoreBom: false).Decode(bytes, stream: false));
        }
        return StripBom(Encoding.UTF8.GetString(bytes));
    }

    private static string StripBom(string text) => text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
}

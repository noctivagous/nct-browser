using System.Text;

namespace Nct.Browser.Core;

// F5: WHATWG Encoding Standard encoders for the two census
// legacy clusters (big5, iso-2022-jp), driven by the standard
// index tables (Big5Table/Jis0208Table, generated). Only the
// anchor query path uses them, with the document encoding; the
// TextEncoder binding stays UTF-8-only per spec. Error
// behaviour follows the recorded WPT assertions: an
// unencodable code point surfaces as its numeric character
// reference (big5), except iso-2022-jp's U+000E/U+000F/U+001B
// (and U+FFFD itself), which report U+FFFD -- the caller NCRs
// the reported code point and percent-encodes the NCR.
internal static class LegacyQueryEncoders
{
    // Big5, Encoding Standard "big5 encoder": ASCII passes
    // through; otherwise the highest-pointer index entry wins
    // (last-wins table build); a null pointer or a lead below
    // 0xA1 is an error with the code point.
    internal static bool TryEncodeBig5(int codePoint, List<byte> output)
    {
        if (codePoint <= 0x7F)
        {
            output.Add((byte)codePoint);
            return true;
        }
        if (!LegacyEncodingTables.Big5Encode.TryGetValue(codePoint, out var pointer))
            return false;
        var lead = pointer / 157 + 0x81;
        if (lead < 0xA1)
            return false;
        var trail = pointer % 157;
        output.Add((byte)lead);
        output.Add((byte)(trail + (trail < 0x3F ? 0x40 : 0x62)));
        return true;
    }

    internal sealed class Iso2022JpEncoder
    {
        private enum State { Ascii, Roman, Jis0208 }
        private State state = State.Ascii;

        // Encodes one code point. True: bytes appended. False:
        // encoder error with errorCodePoint (NCR it): U+FFFD for
        // U+000E/U+000F/U+0001B and for unmapped input (U+FFFD
        // itself is unmapped), else the input code point. An
        // error in jis0208 state first returns to ASCII
        // (ESC ( B); other states are untouched.
        internal bool EncodeCodePoint(int codePoint, List<byte> output, out int errorCodePoint)
        {
            errorCodePoint = 0;
            if (codePoint is 0x0E or 0x0F or 0x1B)
            {
                // The controls report U+FFFD, through the same
                // jis0208-exit transition as every other error.
                Error(output, 0xFFFD, out errorCodePoint);
                return false;
            }
            if (codePoint <= 0x7F)
            {
                if (state == State.Jis0208)
                {
                    output.AddRange([0x1B, 0x28, 0x42]);
                    state = State.Ascii;
                }
                else if (state == State.Roman && (codePoint == 0x5C || codePoint == 0x7E))
                {
                    // 0x5C/0x7E read as yen/overline in Roman
                    // state, so ASCII input returns to ASCII
                    // first; every other ASCII byte is shared.
                    output.AddRange([0x1B, 0x28, 0x42]);
                    state = State.Ascii;
                }
                output.Add((byte)codePoint);
                return true;
            }
            if (codePoint is 0xA5 or 0x203E)
            {
                if (state != State.Roman)
                {
                    output.AddRange([0x1B, 0x28, 0x4A]);
                    state = State.Roman;
                }
                output.Add(codePoint == 0xA5 ? (byte)0x5C : (byte)0x7E);
                return true;
            }
            var lookup = codePoint;
            if (codePoint is >= 0xFF61 and <= 0xFF9F)
            {
                // Halfwidth katakana fold to their fullwidth
                // counterparts before the index lookup (U+FF61
                // -> U+3002 at pointer 2, U+FF90 -> U+30DF).
                var folded = char.ConvertFromUtf32(codePoint).Normalize(System.Text.NormalizationForm.FormKC);
                lookup = char.ConvertToUtf32(folded, 0);
            }
            if (!LegacyEncodingTables.Jis0208Encode.TryGetValue(lookup, out var pointer))
            {
                Error(output, codePoint, out errorCodePoint);
                return false;
            }
            if (state != State.Jis0208)
            {
                output.AddRange([0x1B, 0x24, 0x42]);
                state = State.Jis0208;
            }
            output.Add((byte)(pointer / 94 + 0x21));
            output.Add((byte)(pointer % 94 + 0x21));
            return true;
        }

        internal void Flush(List<byte> output)
        {
            if (state != State.Ascii)
            {
                output.AddRange([0x1B, 0x28, 0x42]);
                state = State.Ascii;
            }
        }

        private void Error(List<byte> output, int codePoint, out int errorCodePoint)
        {
            if (state == State.Jis0208)
            {
                output.AddRange([0x1B, 0x28, 0x42]);
                state = State.Ascii;
            }
            errorCodePoint = codePoint;
        }
    }

    // Query percent-encoding of encoder output bytes: ASCII
    // bytes outside the query percent-encode set stay raw
    // (notably 0x25 %, 0x50 P and the ASCII lead/trail bytes the
    // legacy encoders emit), C0/space/DQUOTE/#/</>/DEL go %XX
    // uppercase, every non-ASCII byte goes %XX uppercase.
    internal static void AppendQueryBytes(StringBuilder sb, IEnumerable<byte> bytes)
    {
        foreach (var b in bytes)
        {
            if (b > 0x7F || (b <= 0x20 || b is 0x22 or 0x23 or 0x3C or 0x3E or 0x7F))
                sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            else
                sb.Append((char)b);
        }
    }

    // NCR percent-encoding (the encoder-error surface): '&',
    // '#' and ';' encode, alphanumerics stay raw.
    internal static void AppendNcr(StringBuilder sb, int codePoint)
    {
        foreach (var c in $"&#{codePoint};")
        {
            if (c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z')
                sb.Append(c);
            else
                sb.Append('%').Append(((int)c).ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
    }
}

using System.Net;

namespace Nct.Browser.Core.Network;

/// <summary>The WHATWG URL Standard's IPv4 parser
/// (https://url.spec.whatwg.org/#ipv4-parser), transcribed: an IPv4
/// address is 1–4 dot-separated numbers, each decimal, octal
/// (leading 0) or hex (leading 0x); the last number fills the
/// remaining bytes and must fit them, earlier numbers must fit one
/// byte. This exists because neither System.Uri nor IPAddress
/// implements these rules: "0x7f.1", "2130706433" and "0177.0.0.1"
/// are all 127.0.0.1 to a web browser, and any policy that
/// classifies addresses (the private-network gate) or compares
/// origins must see them the same way, or the difference is a
/// bypass shaped like a URL.</summary>
public static class WebIpv4Parser
{
    /// <summary>The URL Standard's ends-in-a-number check, used to
    /// decide whether a host is an IPv4 form at all (and therefore
    /// must parse as one, or be invalid — never fall back to DNS):
    /// the last dot-part is empty, a decimal number, or a number in
    /// any of the parser's bases.</summary>
    public static bool LooksLikeIpv4(string host)
    {
        if (host.Length == 0) return false;
        var parts = host.Split('.');
        var last = parts[^1];
        if (last.Length == 0)
        {
            if (parts.Length == 1) return false;
            last = parts[^2];
        }
        if (last.Length == 0) return false;
        if (last.All(char.IsAsciiDigit)) return true;
        // The URL Standard's ends-in-a-number check counts a bare
        // 0x/0X, or a 0x-prefixed hex run, as a number even when
        // the IPv4 parser itself will reject it (overflow), so
        // those hosts fail instead of falling back to DNS
        // ("foo.0x", "https://0x100000000/"). A bare prefix that
        // does parse means zero ("0x.0x.0" is 0.0.0.0).
        if (last is "0x" or "0X") return true;
        if (last.Length >= 2 && (last.StartsWith("0x") || last.StartsWith("0X")))
            return last[2..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');
        return TryParseNumber(last, out _);
    }

    /// <summary>Parses a host as a WHATWG IPv4 address. Returns
    /// false for anything that is not a valid IPv4 form (including
    /// 5+ parts, a non-last part above 255, or a last part that
    /// overflows the bytes it must fill).</summary>
    public static bool TryParse(string host, out IPAddress address)
    {
        address = IPAddress.None;
        var parts = host.Split('.');
        if (parts.Length > 1 && parts[^1].Length == 0) parts = parts[..^1];
        if (parts.Length > 4) return false;
        var numbers = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!TryParseNumber(parts[i], out numbers[i])) return false;
        }
        for (var i = 0; i < numbers.Length - 1; i++)
            if (numbers[i] > 255) return false;
        var last = numbers[^1];
        if (last >= Math.Pow(256, 5 - numbers.Length)) return false;
        long value = last;
        for (var i = 0; i < numbers.Length - 1; i++)
            value += numbers[i] << (8 * (3 - i));
        address = new IPAddress(new[]
        {
            (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value,
        });
        return true;
    }

    /// <summary>One IPv4 number part: 0x/0X prefix is hex, a
    /// leading 0 with more digits is octal, otherwise decimal. A
    /// bare prefix still means zero (urltestdata "0x.0x.0" is
    /// 0.0.0.0); a fully empty part or any foreign digit fails.
    /// Overflow beyond 2^32-1 fails (the caller's range checks
    /// depend on it).</summary>
    private static bool TryParseNumber(string part, out long value)
    {
        value = 0;
        if (part.Length == 0) return false;
        var radix = 10;
        var digits = part;
        if (part.Length >= 2 && (part.StartsWith("0x") || part.StartsWith("0X"))) { radix = 16; digits = part[2..]; }
        else if (part.Length >= 2 && part[0] == '0') { radix = 8; digits = part[1..]; }
        if (digits.Length == 0) return true;
        foreach (var c in digits)
        {
            var d = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => -1,
            };
            if (d < 0 || d >= radix) return false;
            value = value * radix + d;
            if (value > 4294967295L) return false;
        }
        return true;
    }
}

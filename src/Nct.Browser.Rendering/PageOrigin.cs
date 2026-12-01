using Nct.Browser.Core.Network;

namespace Nct.Browser.Rendering;

/// <summary>An explicit page origin — (scheme, host, effective port) —
/// and the same-origin test the script-fetch policy (same-origin
/// classification + CORS) is built on. Origins can only be
/// established for absolute HTTP(S) URLs with a host; anything else
/// (data:, about:, file:, a byte-loaded page with no URL) has NO
/// origin, and policies built on this type fail closed for it.
///
/// Host normalization follows the URL Standard's host parser, not
/// raw System.Uri (the section-35 audit records where they
/// differed): the ASCII (punycode) form — DnsSafeHost alone keeps
/// a Unicode host in Unicode, so IDN goes through IdnMapping —
/// making a Unicode name and its punycode form one host; percent-encoded
/// host bytes are decoded; case is folded; ONE trailing dot is
/// dropped (the spec removes a single trailing empty label); and
/// an IPv4-form host is canonicalized by the WHATWG IPv4 parser —
/// "0x7f.1", "2130706433", "0177.0.0.1" and "127.0.0.1" are the
/// same host, and an IPv4 form that fails the parser establishes
/// NO origin (a browser fails the whole URL). The effective port
/// is the explicit port or the scheme's default, so http://h/ and
/// http://h:80/ are the same origin while http://h:8080/ is not.
/// Origins govern script-readable fetch responses; cross-origin
/// scripts, stylesheets, images, form submissions and top-level
/// navigation follow different web rules.</summary>
public static class PageOrigin
{
    /// <summary>The origin of a URL, or null when none can be
    /// established (relative, non-HTTP(S), hostless, or an invalid
    /// IPv4-form host).</summary>
    public static (string Scheme, string Host, int Port)? Of(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.HostNameType == UriHostNameType.IPv6)
            return (uri.Scheme, "[" + uri.DnsSafeHost.Trim('[', ']') + "]", uri.Port);
        var host = uri.DnsSafeHost;
        if (host.Length == 0) return null;
        if (host.Contains('%')) host = Uri.UnescapeDataString(host);
        // DnsSafeHost does NOT canonicalize a Unicode host to
        // punycode (it returns the Unicode form), so IDN equality
        // needs the explicit mapping the URL Standard's
        // domain-to-ASCII performs. An unmappable name establishes
        // no origin.
        if (host.Any(c => c > 127))
        {
            try { host = new System.Globalization.IdnMapping().GetAscii(host); }
            catch (ArgumentException) { return null; }
        }
        host = host.ToLowerInvariant();
        if (host.EndsWith('.')) host = host[..^1];
        if (host.Length == 0) return null;
        if (WebIpv4Parser.LooksLikeIpv4(host))
        {
            if (!WebIpv4Parser.TryParse(host, out var ipv4)) return null;
            host = ipv4.ToString();
        }
        return (uri.Scheme, host, uri.Port);
    }

    /// <summary>True only when both URLs establish origins and all
    /// three components match. A URL without an origin is never
    /// same-origin with anything, including itself.</summary>
    public static bool SameOrigin(Uri? pageUri, Uri target)
    {
        var page = Of(pageUri);
        var other = Of(target);
        return page is not null && other is not null && page.Value == other.Value;
    }

    /// <summary>The serialized origin (the URL Standard's ASCII
    /// serialization: scheme "://" host, with ":port" only when the
    /// port is not the scheme's default, and no trailing slash) —
    /// the value an Origin header carries and an
    /// Access-Control-Allow-Origin must exactly match. Null when
    /// the URL establishes no origin.</summary>
    public static string? Serialize(Uri? uri)
    {
        if (Of(uri) is not { } origin) return null;
        var defaultPort = origin.Scheme == Uri.UriSchemeHttps ? 443 : 80;
        return origin.Port == defaultPort
            ? $"{origin.Scheme}://{origin.Host}"
            : $"{origin.Scheme}://{origin.Host}:{origin.Port}";
    }
}

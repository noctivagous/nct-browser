namespace Nct.Browser.Rendering;

/// <summary>An explicit page origin — (scheme, host, effective port) —
/// and the conservative same-origin test the script-fetch subset
/// enforces. Origins can only be established for absolute HTTP(S)
/// URLs with a host; anything else (data:, about:, file:, a byte-
/// loaded page with no URL) has NO origin, and policies built on
/// this type fail closed for it. Host comparison uses the URI's
/// ASCII (punycode) form, case-insensitively, with a single trailing
/// dot ignored, so "EXAMPLE.com.", "example.com" and the punycode
/// form of a Unicode name name the same host. The effective port is
/// the explicit port or the scheme's default, so http://h/ and
/// http://h:80/ are the same origin while http://h:8080/ is not.
/// This type is deliberately specific to script-readable fetch
/// responses: cross-origin scripts, stylesheets, images, form
/// submissions and top-level navigation follow different web rules
/// and are NOT governed by it.</summary>
public static class PageOrigin
{
    /// <summary>The origin of a URL, or null when none can be
    /// established (relative, non-HTTP(S), or hostless).</summary>
    public static (string Scheme, string Host, int Port)? Of(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        var host = uri.Host;
        if (host.Length == 0) return null;
        if (!host.StartsWith('[')) host = host.TrimEnd('.');
        return (uri.Scheme, host.ToLowerInvariant(), uri.Port);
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

    /// <summary>The fetch gate: throws unless the target is
    /// same-origin with the page. A page without an establishable
    /// origin fails closed — script fetch is unavailable to it.</summary>
    public static void CheckSameOrigin(Uri? pageUri, Uri target)
    {
        if (Of(pageUri) is null)
            throw new UnauthorizedAccessException("Script fetch is unavailable: the page has no establishable origin.");
        if (!SameOrigin(pageUri, target))
            throw new UnauthorizedAccessException("Cross-origin fetch is blocked: this subset is same-origin only (CORS is not implemented).");
    }
}

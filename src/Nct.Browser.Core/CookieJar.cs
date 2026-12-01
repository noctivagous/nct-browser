using System.Net;

namespace Nct.Browser.Core;

/// <summary>
/// The browser's cookie store: a thin seam over .NET's CookieContainer,
/// which implements the RFC 6265 domain/path/expiry matching. One jar
/// belongs to one PageFetcher (one browsing session): its container is
/// wired into the fetcher's HTTP handlers, so response Set-Cookie
/// headers are stored and matching cookies are sent without the
/// fetcher interpreting anything. The script-facing view
/// (document.cookie) hides HttpOnly cookies, per the HTML rules.
/// Persistence across launches is deliberately not implemented yet:
/// the jar is in-memory, so a controlled session starts signed-out
/// and cookieless, which the first-flight scenario relies on.
/// </summary>
public sealed class CookieJar
{
    public CookieContainer Container { get; } = new();

    /// <summary>The Cookie header value for a request to this URL ("" when none).</summary>
    public string GetCookieHeader(Uri uri) => Container.GetCookieHeader(uri);

    /// <summary>Stores cookies from a response's Set-Cookie header value(s).</summary>
    public void SetCookies(Uri uri, string setCookieHeader) => Container.SetCookies(uri, setCookieHeader);

    /// <summary>What document.cookie returns for a page at this URL:
    /// name=value pairs joined with "; ", HttpOnly cookies excluded.</summary>
    public string GetDocumentCookie(Uri uri)
    {
        var pairs = new List<string>();
        foreach (Cookie cookie in Container.GetCookies(uri))
            if (!cookie.HttpOnly) pairs.Add($"{cookie.Name}={cookie.Value}");
        return string.Join("; ", pairs);
    }

    /// <summary>What a document.cookie assignment stores: a single
    /// cookie (with any path/domain/expiry attributes) for this URL.</summary>
    public void SetDocumentCookie(Uri uri, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        try { Container.SetCookies(uri, value); }
        catch (CookieException) { /* a malformed assignment is ignored, per spec */ }
    }
}

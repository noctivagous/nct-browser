using System.Net;

namespace Nct.Browser.Core;

/// <summary>
/// The browser's cookie store: a seam over .NET's CookieContainer,
/// which implements the RFC 6265 domain/path/expiry matching. One jar
/// belongs to one PageFetcher (one browsing session). The NAVIGATION
/// client wires the container into its handler, so user-navigation
/// responses store and send automatically. The CHECKED transport
/// (subresources, form submissions, script fetch, script-initiated
/// navigation) manages cookies manually through this jar instead —
/// per hop, with the request's initiator and kind known — because
/// that is where SameSite is enforced:
///
///   SameSite is computed on the schemeful site (scheme +
///   registrable domain; the registrable domain is the last two
///   DNS labels — a documented heuristic, no public-suffix list;
///   an IP literal is its own site). Cross-site requests exclude
///   Strict cookies entirely, and Lax cookies — including the
///   Lax DEFAULT for cookies with no SameSite attribute — except
///   on top-level requests with a safe method (GET/HEAD).
///   SameSite=None is honoured only with Secure; a None cookie
///   without Secure is rejected at storage time on the checked
///   path. The navigation client's handler-stored cookies are not
///   storage-screened and their SameSite attribute is not recorded
///   (recorded residual); when later sent over the checked
///   transport they read as Unspecified → Lax default.
///
/// The script-facing view (document.cookie) hides HttpOnly cookies,
/// per the HTML rules. Persistence across launches is deliberately
/// not implemented yet: the jar is in-memory, so a controlled
/// session starts signed-out and cookieless, which the
/// first-flight scenario relies on.
/// </summary>
/// <summary>A cookie's SameSite mode as recorded by CookieJar
/// (System.Net.Cookie does not carry the attribute, so the jar
/// tracks it itself; see the jar's remarks).</summary>
public enum CookieSameSite { Unspecified, Lax, Strict, None }

public sealed class CookieJar
{
    public CookieContainer Container { get; } = new();

    // SameSite modes by cookie identity (name, domain, path as the
    // CONTAINER reports them after storage). .NET's Cookie has no
    // SameSite property, so the jar records the mode itself on
    // every store it mediates. Cookies stored by the navigation
    // client's handler bypass mediation and are absent here —
    // Unspecified, i.e. the Lax default when sent checked.
    private readonly Dictionary<(string Name, string Domain, string Path), CookieSameSite> sameSiteByCookie = new();
    private readonly object sameSiteLock = new();

    /// <summary>Expires all cookies currently in the jar, including HttpOnly cookies.</summary>
    public void ClearAll()
    {
        foreach (Cookie cookie in Container.GetAllCookies()) cookie.Expired = true;
        lock (sameSiteLock) sameSiteByCookie.Clear();
    }

    /// <summary>Cookies that the host could receive, including cookies on other paths and secure cookies.</summary>
    private IReadOnlyList<Cookie> CookiesForHost(Uri site)
    {
        var matches = new List<Cookie>();
        foreach (Cookie cookie in Container.GetAllCookies())
        {
            try
            {
                // Probe the cookie's own path on HTTPS so that path-specific
                // and Secure cookies are included without guessing whether
                // a cookie is host-only or domain-scoped.
                var probe = new UriBuilder(Uri.UriSchemeHttps, site.Host) { Path = cookie.Path }.Uri;
                if (Container.GetCookies(probe).Cast<Cookie>().Any(candidate => ReferenceEquals(candidate, cookie))) matches.Add(cookie);
            }
            catch (Exception ex) when (ex is UriFormatException or CookieException) { }
        }
        return matches;
    }

    public int CountForHost(Uri site) => CookiesForHost(site).Count;

    /// <summary>Expires matching cookies; domain cookies may also be used by related hosts.</summary>
    public void ClearForHost(Uri site)
    {
        var cookies = CookiesForHost(site);
        foreach (var cookie in cookies) cookie.Expired = true;
        lock (sameSiteLock)
            foreach (var cookie in cookies) sameSiteByCookie.Remove((cookie.Name, cookie.Domain, cookie.Path));
    }

    /// <summary>Parses a Set-Cookie value's SameSite attribute.</summary>
    private static CookieSameSite ParseSameSite(string setCookieHeader)
    {
        foreach (var part in setCookieHeader.Split(';').Skip(1))
        {
            var attribute = part.Trim();
            if (attribute.Equals("samesite=strict", StringComparison.OrdinalIgnoreCase)) return CookieSameSite.Strict;
            if (attribute.Equals("samesite=lax", StringComparison.OrdinalIgnoreCase)) return CookieSameSite.Lax;
            if (attribute.Equals("samesite=none", StringComparison.OrdinalIgnoreCase)) return CookieSameSite.None;
        }
        return CookieSameSite.Unspecified;
    }

    /// <summary>Records the SameSite mode of a just-stored cookie,
    /// keyed by the identity the container reports for it.</summary>
    private void RecordSameSite(Uri uri, string setCookieHeader)
    {
        var mode = ParseSameSite(setCookieHeader);
        // Parse the stored cookie's complete identity, including a Path that
        // does not match the response URL. Updating every same-name cookie
        // would change the policy of unrelated paths or domains.
        var parsed = new CookieContainer();
        parsed.SetCookies(uri, setCookieHeader);
        foreach (Cookie cookie in parsed.GetAllCookies())
            lock (sameSiteLock) sameSiteByCookie[(cookie.Name, cookie.Domain, cookie.Path)] = mode;
    }

    /// <summary>The recorded SameSite mode of a stored cookie
    /// (Unspecified when the jar did not mediate its storage).</summary>
    public CookieSameSite SameSiteOf(Cookie cookie)
    {
        lock (sameSiteLock)
            return sameSiteByCookie.TryGetValue((cookie.Name, cookie.Domain, cookie.Path), out var mode) ? mode : CookieSameSite.Unspecified;
    }

    /// <summary>The Cookie header value for a request to this URL ("" when none).</summary>
    public string GetCookieHeader(Uri uri) => Container.GetCookieHeader(uri);

    /// <summary>The kind of request cookies are being composed for:
    /// SameSite's Lax exception applies only to top-level requests.</summary>
    public enum RequestKind { Subresource, TopLevel }

    /// <summary>The schemeful site of a URI: scheme + registrable
    /// domain (last two DNS labels; an IP literal or a single-label
    /// host is its own registrable domain).</summary>
    public static string SiteOf(Uri uri)
    {
        var host = uri.Host;
        string registrable;
        if (System.Net.IPAddress.TryParse(host, out _) || !host.Contains('.'))
            registrable = host;
        else
        {
            var labels = host.Split('.');
            registrable = labels.Length <= 2 ? host : $"{labels[^2]}.{labels[^1]}";
        }
        return $"{uri.Scheme}://{registrable}";
    }

    /// <summary>The Cookie header for a checked-transport request:
    /// the container's domain/path/expiry/secure matching, filtered
    /// by SameSite against the initiator. A null initiator means the
    /// request has no page initiator (browser-initiated) and is
    /// treated as same-site. Returns "" when nothing may be sent.</summary>
    public string GetCheckedCookieHeader(Uri target, Uri? initiator, RequestKind kind, string method)
    {
        var sameSite = initiator is null || SiteOf(initiator) == SiteOf(target);
        var pairs = new List<string>();
        foreach (Cookie cookie in Container.GetCookies(target))
        {
            if (!sameSite)
            {
                var mode = SameSiteOf(cookie);
                if (mode == CookieSameSite.Strict) continue;
                if (mode == CookieSameSite.None)
                {
                    if (!cookie.Secure) continue; // None without Secure is never sent cross-site (and is storage-rejected on the checked path)
                }
                else // Lax, or Unspecified under the Lax default
                {
                    var topLevelSafe = kind == RequestKind.TopLevel
                        && (method.Equals("GET", StringComparison.OrdinalIgnoreCase) || method.Equals("HEAD", StringComparison.OrdinalIgnoreCase));
                    if (!topLevelSafe) continue;
                }
            }
            pairs.Add($"{cookie.Name}={cookie.Value}");
        }
        return string.Join("; ", pairs);
    }

    /// <summary>Stores one checked-transport Set-Cookie value,
    /// applying the storage rule the handler path cannot: a
    /// SameSite=None cookie without Secure is rejected outright
    /// (the modern storage rule) and never reaches the container.
    /// Other values go to the container as usual.</summary>
    public void SetCheckedCookies(Uri uri, string setCookieHeader)
    {
        var attributes = setCookieHeader.Split(';').Skip(1).Select(p => p.Trim());
        var sameSiteNone = attributes.Any(p => p.Equals("samesite=none", StringComparison.OrdinalIgnoreCase));
        var hasSecure = attributes.Any(p => p.Equals("secure", StringComparison.OrdinalIgnoreCase));
        if (sameSiteNone && !hasSecure) return;
        Container.SetCookies(uri, setCookieHeader);
        RecordSameSite(uri, setCookieHeader);
    }

    /// <summary>Stores cookies from a response's Set-Cookie header value(s).</summary>
    public void SetCookies(Uri uri, string setCookieHeader)
    {
        Container.SetCookies(uri, setCookieHeader);
        RecordSameSite(uri, setCookieHeader);
    }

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
        try { Container.SetCookies(uri, value); RecordSameSite(uri, value); }
        catch (CookieException) { /* a malformed assignment is ignored, per spec */ }
    }
}

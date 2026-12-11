namespace Nct.Browser.Core.JavaScript;

/// <summary>The Fetch CORS-preflight cache (§4.9), session-scoped (one
/// per PageFetcher — the codebase has no network partition keys, so
/// one slot stands in for the key; recorded on the surface-3
/// checklist). Entries are keyed by the serialised request origin,
/// the full current URL and the credentials flag, and carry method
/// and header-name grants with max-age expiry. A successful
/// preflight stores its allow-list grants; a failed one clears the
/// (origin, URL) entries.</summary>
internal sealed class CorsPreflightCache
{
    /// <summary>The imposed cap on Access-Control-Max-Age (§4.8 "an
    /// imposed limit on max-age" — implementation-defined; named on
    /// the surface-3 checklist).</summary>
    public const int ImposedMaxAgeSeconds = 86400;

    /// <summary>The default max-age when the preflight response
    /// carries no parseable Access-Control-Max-Age (§4.8: 5).</summary>
    public const int DefaultMaxAgeSeconds = 5;

    private sealed record Entry(string Origin, string Url, bool Credentials,
        string? Method, string? HeaderName, DateTimeOffset Expires);
    private readonly List<Entry> entries = new();
    private readonly object gate = new();

    /// <summary>Whether a method cache entry matches (Fetch §4.9:
    /// the entry's method is the method or `*`). An
    /// `include`-credentials request matches only `include`
    /// entries. The caller combines this with the safelisted-method
    /// rule (Fetch §4.4).</summary>
    public bool CoversMethod(string origin, string url, bool includeCredentials, string method)
    {
        lock (gate)
        {
            EvictExpiredLocked(DateTimeOffset.UtcNow);
            return entries.Any(e => EntryMatches(e, origin, url, includeCredentials)
                && e.Method is not null && (e.Method == "*" || e.Method == method));
        }
    }

    /// <summary>Whether a header-name cache entry matches (Fetch
    /// §4.9: a case-insensitive name match, or `*` for names other
    /// than the CORS non-wildcard ones). An
    /// `include`-credentials request matches only `include`
    /// entries.</summary>
    public bool CoversHeader(string origin, string url, bool includeCredentials, string headerName)
    {
        lock (gate)
        {
            EvictExpiredLocked(DateTimeOffset.UtcNow);
            return entries.Any(e => EntryMatches(e, origin, url, includeCredentials) && e.HeaderName is not null
                && (e.HeaderName.Equals(headerName, StringComparison.OrdinalIgnoreCase)
                    || (e.HeaderName == "*" && !FetchHeaderRules.IsCorsNonWildcardRequestHeaderName(headerName))));
        }
    }

    private static bool EntryMatches(Entry e, string origin, string url, bool includeCredentials) =>
        e.Origin == origin && e.Url == url && (e.Credentials || !includeCredentials);

    /// <summary>Stores the allow-list grants of a successful
    /// preflight (one entry per method and per header name).</summary>
    public void Store(string origin, string url, bool includeCredentials,
        IEnumerable<string> methods, IEnumerable<string> headerNames, int maxAgeSeconds, DateTimeOffset? now = null)
    {
        var expires = (now ?? DateTimeOffset.UtcNow).AddSeconds(Math.Max(0, Math.Min(maxAgeSeconds, ImposedMaxAgeSeconds)));
        lock (gate)
        {
            foreach (var method in methods)
            {
                var match = entries.FirstOrDefault(e => e.Origin == origin && e.Url == url
                    && e.Credentials == includeCredentials && e.Method == method && e.HeaderName is null);
                if (match is not null) entries.Remove(match);
                entries.Add(new(origin, url, includeCredentials, method, null, expires));
            }
            foreach (var name in headerNames)
            {
                var match = entries.FirstOrDefault(e => e.Origin == origin && e.Url == url
                    && e.Credentials == includeCredentials && e.Method is null && e.HeaderName == name);
                if (match is not null) entries.Remove(match);
                entries.Add(new(origin, url, includeCredentials, null, name, expires));
            }
        }
    }

    /// <summary>Removes every entry for an (origin, URL) pair (§4.8
    /// "clear cache entries").</summary>
    public void Clear(string origin, string url)
    {
        lock (gate) entries.RemoveAll(e => e.Origin == origin && e.Url == url);
    }

    /// <summary>Parses Access-Control-Max-Age (§4.8): the first
    /// extracted value as seconds, or the 5-second default when
    /// absent or unparseable.</summary>
    public static int ParseMaxAge(IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        var raw = headers.Where(h => h.Key.Equals("Access-Control-Max-Age", StringComparison.OrdinalIgnoreCase))
            .SelectMany(h => h.Value.Split(',')).Select(v => v.Trim())
            .FirstOrDefault(v => v.Length > 0);
        return raw is not null && int.TryParse(raw, out var seconds)
            ? seconds : DefaultMaxAgeSeconds;
    }

    private void EvictExpiredLocked(DateTimeOffset now) =>
        entries.RemoveAll(e => e.Expires <= now);
}

namespace Nct.Browser.Core;

/// <summary>The Cache Storage host store (Workers Remainder surface 1):
/// the origin-scoped, in-memory name-to-cache map both the service-worker
/// realm and the window realm bind against. One instance belongs to one
/// <c>ServiceWorkerRegistry</c> (view lifetime, dies with the process);
/// neither realm ever names an origin — each realm passes its own
/// (the SW script origin, the bound document origin) and the store keys
/// on that string. All operations are short synchronous in-memory map/list
/// work under a leaf gate: callers never hold a realm lock while calling
/// in, and no network I/O ever happens under the gate. Snapshots are
/// copied at both edges — in on put/commit, out on match/query — so no
/// realm ever observes another realm's mutation.
/// Quota, eviction, persistence and cross-process sharing are explicitly
/// absent (named remainder for the storage programme); there are no quota
/// hooks or size counters here by design.</summary>
public sealed class CacheStore
{
    /// <summary>A cache entry's request side: absolute URL, upper-cased
    /// method, header list (names lower-cased; order and duplicates kept —
    /// duplicates matter for the combined value).</summary>
    public sealed record RequestSnapshot(string Url, string Method, List<KeyValuePair<string, string>> Headers);

    /// <summary>A cache entry's response side: status, status text, header
    /// list (same form as the request side), fully-buffered body bytes,
    /// and the response's final URL (for information; matching never
    /// consults it).</summary>
    public sealed record ResponseSnapshot(int Status, string StatusText, List<KeyValuePair<string, string>> Headers, byte[] Body, string ResponseUrl);

    /// <summary>The match/query options both realms normalize their
    /// option dictionaries into.</summary>
    public sealed record CacheMatchOptions(bool IgnoreSearch, bool IgnoreMethod, bool IgnoreVary, string? CacheName = null)
    {
        public static readonly CacheMatchOptions None = new(false, false, false);
    }

    /// <summary>A cache operation refusal, in page-visible terms (the
    /// DOMException name the bindings raise).</summary>
    public sealed class CacheStoreException(string errorName, string message) : Exception(message)
    {
        public string ErrorName { get; } = errorName;
    }

    /// <summary>The opaque handle a Cache wrapper holds. It references
    /// the entry LIST, not the (origin, name) pair: after
    /// <c>CacheStorage.delete</c> removes the name, existing wrappers keep
    /// working against their detached list (spec §5.5.4 note). All entry
    /// access still goes through gated store methods that copy.</summary>
    public sealed class CacheHandle
    {
        internal List<CachedEntry> Entries;
        internal CacheHandle(List<CachedEntry> entries) { Entries = entries; }
    }

    internal sealed class CachedEntry
    {
        public RequestSnapshot Request;
        public ResponseSnapshot Response;
        public CachedEntry(RequestSnapshot request, ResponseSnapshot response)
        {
            Request = request;
            Response = response;
        }
    }

    private readonly object gate = new();
    private readonly Dictionary<string, OriginCaches> origins = new(StringComparer.Ordinal);

    private sealed class OriginCaches
    {
        public readonly List<string> Order = [];
        public readonly Dictionary<string, List<CachedEntry>> Map = new(StringComparer.Ordinal);
    }

    private OriginCaches ForOrigin(string origin)
    {
        if (!origins.TryGetValue(origin, out var caches))
        {
            caches = new OriginCaches();
            origins[origin] = caches;
        }
        return caches;
    }

    /// <summary>Opens the named cache for the origin, creating it at the
    /// end of the creation order when absent. Re-opening an existing name
    /// keeps its position.</summary>
    public CacheHandle OpenCache(string origin, string name)
    {
        lock (gate)
        {
            var caches = ForOrigin(origin);
            if (!caches.Map.TryGetValue(name, out var entries))
            {
                entries = [];
                caches.Map[name] = entries;
                caches.Order.Add(name);
            }
            return new CacheHandle(entries);
        }
    }

    public bool HasCache(string origin, string name)
    {
        lock (gate)
            return origins.TryGetValue(origin, out var caches) && caches.Map.ContainsKey(name);
    }

    /// <summary>Removes the whole named cache. True when a cache was
    /// removed; existing wrappers keep their detached list.</summary>
    public bool DeleteCache(string origin, string name)
    {
        lock (gate)
        {
            if (!origins.TryGetValue(origin, out var caches)) return false;
            if (!caches.Map.Remove(name)) return false;
            caches.Order.Remove(name);
            return true;
        }
    }

    /// <summary>Cache names for the origin in creation order.</summary>
    public List<string> CacheKeys(string origin)
    {
        lock (gate)
            return origins.TryGetValue(origin, out var caches) ? [.. caches.Order] : [];
    }

    /// <summary>Single-entry put: validates (scheme, GET, 206, Vary:*),
    /// then replaces same-URL prior hits (a no-options query) and appends.
    /// One gate hold: validation precedes all mutation.</summary>
    public void Put(CacheHandle handle, RequestSnapshot request, ResponseSnapshot response)
    {
        lock (gate)
        {
            ValidatePut(request, response, added: null);
            ApplyPut(handle.Entries, CloneRequest(request), CloneResponse(response));
        }
    }

    /// <summary>Multi-entry commit for addAll: validates every pair first
    /// (put rules plus the within-batch duplicate rule), then applies all.
    /// One failure stores nothing.</summary>
    public void CommitAdd(CacheHandle handle, IReadOnlyList<(RequestSnapshot Request, ResponseSnapshot Response)> pairs)
    {
        lock (gate)
        {
            var added = new List<(RequestSnapshot Request, ResponseSnapshot Response)>();
            foreach (var pair in pairs)
                ValidatePut(pair.Request, pair.Response, added);
            foreach (var pair in pairs)
                ApplyPut(handle.Entries, CloneRequest(pair.Request), CloneResponse(pair.Response));
        }
    }

    /// <summary>Batch delete with options. True when anything was removed.</summary>
    public bool DeleteEntries(CacheHandle handle, RequestSnapshot query, CacheMatchOptions options)
    {
        lock (gate)
        {
            var hits = QueryIndices(handle.Entries, query, options);
            if (hits.Count == 0) return false;
            for (var i = hits.Count - 1; i >= 0; i--)
                handle.Entries.RemoveAt(hits[i]);
            return true;
        }
    }

    /// <summary>Request snapshots for keys(): all entries when the query
    /// is null, else the query hits — in insertion order, freshly copied.</summary>
    public List<RequestSnapshot> MatchRequests(CacheHandle handle, RequestSnapshot? query, CacheMatchOptions options)
    {
        lock (gate)
        {
            var result = new List<RequestSnapshot>();
            for (var i = 0; i < handle.Entries.Count; i++)
            {
                if (query is null || RequestMatches(query, handle.Entries[i], options))
                    result.Add(CloneRequest(handle.Entries[i].Request));
            }
            return result;
        }
    }

    /// <summary>Response snapshots for matchAll(): all entries when the
    /// query is null, else the query hits — in insertion order, freshly
    /// copied (never a shared reference).</summary>
    public List<ResponseSnapshot> MatchResponses(CacheHandle handle, RequestSnapshot? query, CacheMatchOptions options)
    {
        lock (gate)
        {
            var result = new List<ResponseSnapshot>();
            for (var i = 0; i < handle.Entries.Count; i++)
            {
                if (query is null || RequestMatches(query, handle.Entries[i], options))
                    result.Add(CloneResponse(handle.Entries[i].Response));
            }
            return result;
        }
    }

    /// <summary>First hit for match(), or null.</summary>
    public ResponseSnapshot? MatchFirst(CacheHandle handle, RequestSnapshot query, CacheMatchOptions options)
    {
        lock (gate)
        {
            foreach (var entry in handle.Entries)
                if (RequestMatches(query, entry, options))
                    return CloneResponse(entry.Response);
            return null;
        }
    }

    /// <summary>CacheStorage.match(): with a cache name, that cache only
    /// (null when absent); otherwise the caches in creation order, first
    /// win.</summary>
    public ResponseSnapshot? MatchAcrossCaches(string origin, RequestSnapshot query, CacheMatchOptions options)
    {
        lock (gate)
        {
            if (!origins.TryGetValue(origin, out var caches)) return null;
            if (options.CacheName is { } name)
            {
                if (!caches.Map.TryGetValue(name, out var single)) return null;
                foreach (var entry in single)
                    if (RequestMatches(query, entry, options))
                        return CloneResponse(entry.Response);
                return null;
            }
            foreach (var cacheName in caches.Order)
            {
                foreach (var entry in caches.Map[cacheName])
                    if (RequestMatches(query, entry, options))
                        return CloneResponse(entry.Response);
            }
            return null;
        }
    }

    private static void ValidatePut(RequestSnapshot request, ResponseSnapshot response, List<(RequestSnapshot Request, ResponseSnapshot Response)>? added)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new CacheStoreException("TypeError", "Cache request URL must be an http(s) URL.");
        if (request.Method != "GET")
            throw new CacheStoreException("TypeError", "Cache requests must use GET.");
        if (response.Status == 206)
            throw new CacheStoreException("TypeError", "Cache responses must not have status 206.");
        if (HasVaryStar(response))
            throw new CacheStoreException("TypeError", "Cache responses must not vary on all headers ('Vary: *').");
        if (added is not null)
        {
            // The spec's within-batch duplicate rule, implemented
            // literally: the new request queries against each item added
            // earlier in this batch (the added item is the cached side,
            // with its own response for Vary). A duplicate URL in one
            // addAll therefore rejects (nothing is stored).
            foreach (var prior in added)
                if (RequestMatches(request, new CachedEntry(prior.Request, prior.Response), CacheMatchOptions.None))
                    throw new CacheStoreException("InvalidStateError", "The batch adds the same request twice.");
            added.Add((request, response));
        }
    }

    private static void ApplyPut(List<CachedEntry> entries, RequestSnapshot request, ResponseSnapshot response)
    {
        // Replace-semantics: remove prior hits of a no-options query
        // (fragment-insensitive same-URL replacement), then append.
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            var entry = entries[i];
            if (UrlEquals(request.Url, entry.Request.Url, ignoreSearch: false))
                entries.RemoveAt(i);
        }
        entries.Add(new CachedEntry(request, response));
    }

    private static List<int> QueryIndices(List<CachedEntry> entries, RequestSnapshot query, CacheMatchOptions options)
    {
        var hits = new List<int>();
        // Non-GET query with ignoreMethod == false matches nothing (the
        // entry side is always GET — put enforces it — so gating the query
        // is the observable behavior).
        if (query.Method != "GET" && !options.IgnoreMethod) return hits;
        for (var i = 0; i < entries.Count; i++)
            if (RequestMatches(query, entries[i], options))
                hits.Add(i);
        return hits;
    }

    internal static bool RequestMatches(RequestSnapshot query, CachedEntry entry, CacheMatchOptions options)
    {
        if (query.Method != "GET" && !options.IgnoreMethod) return false;
        if (!UrlEquals(query.Url, entry.Request.Url, options.IgnoreSearch)) return false;
        if (options.IgnoreVary) return true;
        if (!HasHeader(entry.Response.Headers, "vary")) return true;
        foreach (var field in CombinedValue(entry.Response.Headers, "vary").Split(','))
        {
            var name = field.Trim().ToLowerInvariant();
            if (name.Length == 0) continue;
            // A stored entry can never carry Vary:* through the public
            // surface (put/addAll both reject it); the match-time branch
            // is still implemented: it never matches.
            if (name == "*") return false;
            if (CombinedValue(entry.Request.Headers, name) != CombinedValue(query.Headers, name))
                return false;
        }
        return true;
    }

    internal static bool UrlEquals(string a, string b, bool ignoreSearch)
    {
        var left = StripFragment(a);
        var right = StripFragment(b);
        if (ignoreSearch)
        {
            left = StripQuery(left);
            right = StripQuery(right);
        }
        return string.Equals(left, right, StringComparison.Ordinal);
    }

    private static string StripFragment(string url)
    {
        var i = url.IndexOf('#');
        return i < 0 ? url : url[..i];
    }

    private static string StripQuery(string url)
    {
        var i = url.IndexOf('?');
        return i < 0 ? url : url[..i];
    }

    internal static string CombinedValue(List<KeyValuePair<string, string>> headers, string lowerName)
    {
        string? combined = null;
        foreach (var header in headers)
        {
            if (header.Key != lowerName) continue;
            combined = combined is null ? header.Value : combined + ", " + header.Value;
        }
        return combined ?? "";
    }

    private static bool HasHeader(List<KeyValuePair<string, string>> headers, string lowerName)
    {
        foreach (var header in headers)
            if (header.Key == lowerName) return true;
        return false;
    }

    private static bool HasVaryStar(ResponseSnapshot response)
    {
        if (!HasHeader(response.Headers, "vary")) return false;
        foreach (var field in CombinedValue(response.Headers, "vary").Split(','))
            if (field.Trim().ToLowerInvariant() == "*") return true;
        return false;
    }

    internal static RequestSnapshot CloneRequest(RequestSnapshot request) =>
        request with { Headers = new List<KeyValuePair<string, string>>(request.Headers) };

    internal static ResponseSnapshot CloneResponse(ResponseSnapshot response) =>
        response with { Headers = new List<KeyValuePair<string, string>>(response.Headers), Body = (byte[])response.Body.Clone() };
}

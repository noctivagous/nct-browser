namespace Nct.Browser.Rendering;

/// <summary>CORS evaluation for script fetch, per docs/cors-design.md
/// and the Fetch Standard's CORS check
/// (https://fetch.spec.whatwg.org/#cors-check). The binding's
/// surface (P3): any method, author headers and string bodies, with
/// credentials modes omit / same-origin / include. A cross-origin
/// request that is not CORS-safelisted ("simple") is preceded by a
/// preflight whose response is evaluated here before the actual
/// request is sent; the actual response is then evaluated with
/// Allows in the mode it was actually fetched under — credentials
/// only when the mode is include, since same-origin/omit requests
/// reach a cross-origin response (directly or by redirect) without
/// credentials.
///
/// CORS protects READING, not sending: a blocked response was
/// received in full and is discarded here, never exposed to
/// script. That is the deliberate inverse of the same-origin
/// subset's pre-send denial, which this policy replaces.</summary>
public static class CorsPolicy
{
    /// <summary>The CORS-safelisted response header names: always
    /// script-visible on an allowed cross-origin response.</summary>
    private static readonly HashSet<string> SafelistedResponseHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache-Control", "Content-Language", "Content-Length", "Content-Type",
        "Expires", "Last-Modified", "Pragma",
    };

    public static IReadOnlyList<KeyValuePair<string, string>> ScriptVisibleHeaders(IReadOnlyList<KeyValuePair<string, string>> headers) =>
        headers.Where(h => !h.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase)
            && !h.Key.Equals("Set-Cookie2", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Evaluates the final response's CORS grant for a
    /// cross-origin fetch. Blocked when: no
    /// Access-Control-Allow-Origin; more than one DISTINCT value
    /// across the (possibly combined) ACAO headers — no
    /// first-wins; a value that is neither "*" nor exactly the
    /// serialized page origin; "*" under credentials; or, under
    /// credentials, a missing Access-Control-Allow-Credentials:
    /// true.</summary>
    public static bool Allows(IReadOnlyList<KeyValuePair<string, string>> headers, string serializedOrigin, bool credentials)
    {
        var values = HeaderValues(headers, "Access-Control-Allow-Origin")
            .SelectMany(v => v.Split(','), (_, v) => v.Trim())
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (values.Count != 1) return false;
        var acao = values[0];
        if (acao == "*")
        {
            if (credentials) return false;
        }
        else if (!string.Equals(acao, serializedOrigin, StringComparison.Ordinal)) return false;
        if (credentials)
        {
            var acac = HeaderValues(headers, "Access-Control-Allow-Credentials").FirstOrDefault()?.Trim();
            if (!string.Equals(acac, "true", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>The script-visible header set of an ALLOWED
    /// cross-origin response: the CORS-safelisted response headers
    /// plus the names in Access-Control-Expose-Headers ("*" exposes
    /// all, and is honoured only without credentials, as the Fetch
    /// Standard provides). Everything else is filtered out — a
    /// cross-origin response's other headers never reach script.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ExposedHeaders(
        IReadOnlyList<KeyValuePair<string, string>> headers, bool credentials)
    {
        var exposed = new HashSet<string>(SafelistedResponseHeaders, StringComparer.OrdinalIgnoreCase);
        var exposeAll = false;
        foreach (var value in HeaderValues(headers, "Access-Control-Expose-Headers"))
        {
            foreach (var name in value.Split(','))
            {
                var trimmed = name.Trim();
                if (trimmed == "*" && !credentials) exposeAll = true;
                else if (trimmed.Length > 0) exposed.Add(trimmed);
            }
        }
        // Forbidden response-header names are never exposed to script, even
        // when the server explicitly exposes them or uses a wildcard.
        return ScriptVisibleHeaders(headers).Where(h => exposeAll || exposed.Contains(h.Key)).ToList();
    }

    private static IEnumerable<string> HeaderValues(IReadOnlyList<KeyValuePair<string, string>> headers, string name) =>
        headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);

    // ---- Preflight (the CORS-preflight check) --------------------

    /// <summary>The content types a request may carry and stay
    /// CORS-safelisted.</summary>
    private static readonly HashSet<string> SafelistedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/x-www-form-urlencoded", "multipart/form-data", "text/plain",
    };

    /// <summary>Whether one author header is CORS-safelisted:
    /// Accept, Accept-Language and Content-Language always;
    /// Content-Type only with a safelisted media type. Range is
    /// NOT treated as safelisted in this slice (the Fetch
    /// Standard's simple-range carve-out is not implemented), so a
    /// Range header makes the request preflight — the safe side.</summary>
    public static bool IsSafelistedHeader(string name, string value)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(value) > 128) return false;
        if (name.Equals("Accept-Language", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Content-Language", StringComparison.OrdinalIgnoreCase))
            return value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' or '*' or ',' or '-' or '.' or ';' or '=');
        bool hasUnsafeByte = value.Any(c => (c < 0x20 && c != '\t') || c == 0x7f || "\"():<>?@[\\]{}".Contains(c));
        if (name.Equals("Accept", StringComparison.OrdinalIgnoreCase)) return !hasUnsafeByte;
        if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
        {
            if (hasUnsafeByte) return false;
            var mediaType = value.Split(';')[0].Trim();
            return SafelistedContentTypes.Contains(mediaType);
        }
        return false;
    }

    /// <summary>A request is CORS-safelisted ("simple") — and so
    /// needs no preflight — when its method is GET, HEAD or POST
    /// and every author header is safelisted. The header list
    /// includes the effective Content-Type (an author-set one, or
    /// the string-body default).</summary>
    public static bool IsSimpleRequest(string method, IReadOnlyList<KeyValuePair<string, string>> headers)
    {
        if (!method.Equals("GET", StringComparison.OrdinalIgnoreCase)
            && !method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)
            && !method.Equals("POST", StringComparison.OrdinalIgnoreCase))
            return false;
        return headers.All(h => IsSafelistedHeader(h.Key, h.Value));
    }

    /// <summary>The lowercased names of the author headers that are
    /// not CORS-safelisted — the set a preflight must ask about in
    /// Access-Control-Request-Headers.</summary>
    public static IReadOnlyList<string> NonSafelistedHeaderNames(IReadOnlyList<KeyValuePair<string, string>> headers) =>
        headers.Where(h => !IsSafelistedHeader(h.Key, h.Value))
            .Select(h => h.Key.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>Evaluates a preflight response: the CORS check on
    /// Access-Control-Allow-Origin (and Allow-Credentials under
    /// credentials), plus Access-Control-Allow-Methods covering the
    /// request method and Access-Control-Allow-Headers covering
    /// every non-safelisted author header. A "*" in the allow lists
    /// counts only without credentials. Returns a page-shaped
    /// reason when the preflight fails.</summary>
    public static (bool Ok, string Reason) EvaluatePreflight(
        IReadOnlyList<KeyValuePair<string, string>> headers, string serializedOrigin,
        string method, IReadOnlyList<string> nonSafelistedHeaderNames, bool credentials)
    {
        if (!Allows(headers, serializedOrigin, credentials))
            return (false, "the preflight response carries no Access-Control-Allow-Origin grant for this origin");
        var methods = HeaderValues(headers, "Access-Control-Allow-Methods")
            .SelectMany(v => v.Split(','), (_, v) => v.Trim())
            .Where(v => v.Length > 0)
            .ToList();
        if (!methods.Any(m => m.Equals(method, StringComparison.OrdinalIgnoreCase))
            && !(methods.Contains("*") && !credentials))
            return (false, $"the preflight response does not allow the method {method}");
        var allowedHeaders = HeaderValues(headers, "Access-Control-Allow-Headers")
            .SelectMany(v => v.Split(','), (_, v) => v.Trim())
            .Where(v => v.Length > 0)
            .ToList();
        var wildcardHeaders = allowedHeaders.Contains("*") && !credentials;
        foreach (var name in nonSafelistedHeaderNames)
        {
            if ((!wildcardHeaders || name.Equals("authorization", StringComparison.OrdinalIgnoreCase))
                && !allowedHeaders.Any(h => h.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return (false, $"the preflight response does not allow the header {name}");
        }
        return (true, "");
    }
}

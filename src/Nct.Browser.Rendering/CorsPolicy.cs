namespace Nct.Browser.Rendering;

/// <summary>CORS evaluation for script fetch, per docs/cors-design.md
/// and the Fetch Standard's CORS check
/// (https://fetch.spec.whatwg.org/#cors-check). This slice covers
/// the binding's actual surface: GET only, no author headers, so
/// every request it can issue is a CORS-safelisted ("simple")
/// request and no preflight exists. Cross-origin requests are sent
/// WITHOUT credentials (the binding has no credentials option; the
/// transport's cross-origin hops use the cookieless client), so
/// evaluation runs in the no-credentials mode unless a caller
/// explicitly passes credentials: true — which no current caller
/// does, and which then fails closed without
/// Access-Control-Allow-Credentials.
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
        return headers.Where(h => exposeAll || exposed.Contains(h.Key)).ToList();
    }

    private static IEnumerable<string> HeaderValues(IReadOnlyList<KeyValuePair<string, string>> headers, string name) =>
        headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);
}

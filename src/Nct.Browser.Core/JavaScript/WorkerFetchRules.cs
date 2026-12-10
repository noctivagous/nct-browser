using System.Text;

namespace Nct.Browser.Core.JavaScript;

/// <summary>The Fetch Standard's header-list and method rules for the
/// worker realms (DedicatedWorkerGlobalScope and the service-worker
/// global). Pure string/list operations; the WorkerScope callbacks add
/// conversion and error construction around the same outcomes.
///
/// Every rule below matches the Fetch sweep's reference implementation
/// (candidate/fetch-api @ f212048) exactly: FetchHeaderRules
/// (IsHeaderName, NormalizeHeaderValue, IsHeaderValue,
/// IsForbiddenHeaderName, IsForbiddenMethod, IsForbiddenRequestHeader,
/// SplitHeaderValue, IsForbiddenResponseHeaderName, GetCombined,
/// SortAndCombine) and DomBindings.NormalizeFetchMethod plus the
/// null-body status set its response construction enforces. The worker
/// port carries no other Fetch state: no request-no-cors guard (the
/// worker call site has no no-cors mode — mode stays "cors"), no CORS
/// safelisting tables (the transport evaluates those upstream), and no
/// stream machinery (whole byte[] bodies, as the reference).</summary>
internal static class WorkerFetchRules
{
    /// <summary>A Fetch header name: a non-empty HTTP field-name token.</summary>
    public static bool IsHeaderName(string name) =>
        name.Length > 0 && name.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
            or '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or '-' or '.' or '^' or '_' or '`' or '|' or '~');

    /// <summary>Fetch "normalize": strip leading and trailing HTTP
    /// whitespace bytes (HT, LF, CR, SP).</summary>
    public static string NormalizeHeaderValue(string value) => value.Trim(' ', '\t', '\r', '\n');

    /// <summary>Fetch "header value" on an already-normalized value: no
    /// NUL and no HTTP newlines anywhere.</summary>
    public static bool IsHeaderValue(string normalizedValue) =>
        !normalizedValue.Any(c => c is '\0' or '\r' or '\n');

    /// <summary>The Fetch forbidden header names (lowercased in).
    /// The X-HTTP-Method-* family is value-conditional and lives in
    /// IsForbiddenRequestHeader, not here.</summary>
    public static bool IsForbiddenHeaderName(string lowerName) =>
        lowerName is "accept-charset" or "accept-encoding" or "access-control-request-headers"
            or "access-control-request-method" or "connection" or "content-length" or "cookie" or "cookie2"
            or "date" or "dnt" or "expect" or "host" or "keep-alive" or "origin" or "referer"
            or "set-cookie" or "te" or "trailer" or "transfer-encoding" or "upgrade" or "via"
            || lowerName.StartsWith("proxy-", StringComparison.Ordinal)
            || lowerName.StartsWith("sec-", StringComparison.Ordinal);

    /// <summary>The Fetch forbidden methods (byte-case-insensitive).</summary>
    public static bool IsForbiddenMethod(string method) =>
        method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase)
            || method.Equals("TRACE", StringComparison.OrdinalIgnoreCase)
            || method.Equals("TRACK", StringComparison.OrdinalIgnoreCase);

    /// <summary>A Fetch forbidden request-header (name AND value): a
    /// forbidden header name, or X-HTTP-Method(-Override)/X-Method-Override
    /// whose get-decode-split values name a forbidden method.</summary>
    public static bool IsForbiddenRequestHeader(string name, string value)
    {
        var lower = name.ToLowerInvariant();
        if (IsForbiddenHeaderName(lower)) return true;
        if (lower is "x-http-method" or "x-http-method-override" or "x-method-override")
            foreach (var method in SplitHeaderValue(value))
                if (IsForbiddenMethod(method)) return true;
        return false;
    }

    /// <summary>Splits a header value the way Fetch "get, decode, and
    /// split" does: commas outside double-quoted sections separate;
    /// quoted sections are copied VERBATIM (quote characters and
    /// backslash escapes retained); each item is trimmed of HTTP
    /// tab/space at both ends. Sole consumer: the forbidden-method test.</summary>
    public static List<string> SplitHeaderValue(string value)
    {
        var items = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (quoted)
            {
                current.Append(c);
                if (c == '\\' && i + 1 < value.Length) { current.Append(value[i + 1]); i++; }
                else if (c == '"') quoted = false;
            }
            else if (c == '"') { quoted = true; current.Append(c); }
            else if (c == ',') { items.Add(current.ToString().Trim(' ', '\t')); current.Clear(); }
            else current.Append(c);
        }
        items.Add(current.ToString().Trim(' ', '\t'));
        return items;
    }

    /// <summary>The Fetch forbidden response-header names (lowercased in).</summary>
    public static bool IsForbiddenResponseHeaderName(string lowerName) =>
        lowerName is "set-cookie" or "set-cookie2";

    /// <summary>Fetch "To get name from list": the values of every match,
    /// joined with ", ", or null when absent.</summary>
    public static string? GetCombined(IEnumerable<KeyValuePair<string, string>> list, string name)
    {
        string? combined = null;
        foreach (var h in list)
            if (h.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                combined = combined is null ? h.Value : combined + ", " + h.Value;
        return combined;
    }

    /// <summary>Fetch "To sort and combine": one entry per
    /// byte-lowercased name in byte order, values combined — except
    /// set-cookie, which stays one entry per value in order.</summary>
    public static List<KeyValuePair<string, string>> SortAndCombine(IEnumerable<KeyValuePair<string, string>> entries)
    {
        var materialized = entries.ToList();
        var names = materialized.Select(h => h.Key.ToLowerInvariant()).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
        var result = new List<KeyValuePair<string, string>>(materialized.Count);
        foreach (var name in names)
        {
            if (name == "set-cookie")
            {
                foreach (var h in materialized)
                    if (h.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                        result.Add(new(name, h.Value));
            }
            else result.Add(new(name, GetCombined(materialized, name)!));
        }
        return result;
    }

    /// <summary>The Fetch method normalisation the reference pins:
    /// DELETE/GET/HEAD/OPTIONS/POST/PUT uppercase; every other method —
    /// including PATCH — keeps its case.</summary>
    public static string NormalizeFetchMethod(string method) =>
        method.ToUpperInvariant() is { } upper && upper is "DELETE" or "GET" or "HEAD" or "OPTIONS" or "POST" or "PUT"
            ? upper : method;

    /// <summary>Fetch "null body status": a response with one of these
    /// statuses cannot carry a body (reference row F3).</summary>
    public static bool IsNullBodyStatus(int status) => status is 101 or 103 or 204 or 205 or 304;
}

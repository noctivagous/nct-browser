using System.Text;

namespace Nct.Browser.Core.JavaScript;

/// <summary>The Fetch Standard's header-list rules (fetch.spec.whatwg.org,
/// "Headers" section 2.2.2 and the Headers class section 5.1), as pure string/list
/// operations shared by the JS bridge (DomBindings) and Checks section 290.
/// Guard plumbing lives here in list form; the JS callbacks in DomBindings
/// add conversion and error construction around the same outcomes.</summary>
internal static class FetchHeaderRules
{
    /// <summary>A Fetch header name: a non-empty HTTP field-name token.
    /// Byte-lowercasing maps A-Z to a-z, so callers validate either case.</summary>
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
    /// backslash escapes retained -- "collect an HTTP quoted string"
    /// without the extract-value flag returns positionStart..position
    /// inclusive); each item is trimmed of HTTP tab/space at both ends.
    /// Sole consumer: the X-HTTP-Method-* forbidden-method test.</summary>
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

    /// <summary>The no-CORS-safelisted request-header names (section 2.2.2).</summary>
    public static bool IsNoCorsSafelistedRequestHeaderName(string name) =>
        name.ToLowerInvariant() is "accept" or "accept-language" or "content-language" or "content-type";

    /// <summary>The privileged no-CORS request-header names (section 2.2.2):
    /// settable by privileged APIs, removed when unprivileged code
    /// mutates a request-no-cors list.</summary>
    public static bool IsPrivilegedNoCorsRequestHeaderName(string name) =>
        name.ToLowerInvariant() is "range";

    /// <summary>The CORS-safelisted response-header names (section 2.2.2).</summary>
    public static bool IsCorsSafelistedResponseHeaderName(string name) =>
        name.ToLowerInvariant() is "cache-control" or "content-language" or "content-length"
            or "content-type" or "expires" or "last-modified" or "pragma";

    /// <summary>A CORS-unsafe request-header byte (section 2.2.2).</summary>
    public static bool IsCorsUnsafeRequestHeaderByte(char c) =>
        (c < 0x20 && c != '\t')
            || c is '"' or '(' or ')' or ':' or '<' or '>' or '?' or '@'
                or '[' or '\\' or ']' or '{' or '}' or '\x7f';

    /// <summary>Whether (name, value) is a CORS-safelisted
    /// request-header (section 2.2.2). Values over 128 chars never qualify.</summary>
    public static bool IsCorsSafelistedRequestHeader(string name, string value)
    {
        if (value.Length > 128) return false;
        switch (name.ToLowerInvariant())
        {
            case "accept":
                return !value.Any(IsCorsUnsafeRequestHeaderByte);
            case "accept-language":
            case "content-language":
                return value.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z'
                    or ' ' or '*' or ',' or '-' or '.' or ';' or '=');
            case "content-type":
                return !value.Any(IsCorsUnsafeRequestHeaderByte)
                    && MimeEssence(value) is "application/x-www-form-urlencoded" or "multipart/form-data" or "text/plain";
            case "range":
                return IsSingleFirstBytePosRange(value);
            default:
                return false;
        }
    }

    /// <summary>Whether (name, value) is a no-CORS-safelisted
    /// request-header (section 2.2.2): a safelisted name AND a CORS-safelisted
    /// (name, value) pair.</summary>
    public static bool IsNoCorsSafelistedRequestHeader(string name, string value) =>
        IsNoCorsSafelistedRequestHeaderName(name) && IsCorsSafelistedRequestHeader(name, value);

    /// <summary>A CORS-safelisted method (§2.2.1): ` GET `, ` HEAD `,
    /// or ` POST `. Surface 1 row C12 mapped this predicate to
    /// surface 3; it drives the no-cors constructor bar and the
    /// preflight method rule.</summary>
    public static bool IsCorsSafelistedMethod(string method) =>
        method.Equals("GET", StringComparison.Ordinal)
            || method.Equals("HEAD", StringComparison.Ordinal)
            || method.Equals("POST", StringComparison.Ordinal);

    /// <summary>A CORS non-wildcard request-header name (§2.2.2): `
    /// Authorization `. A preflight `*` never covers it, and a
    /// cross-origin redirect always strips it.</summary>
    public static bool IsCorsNonWildcardRequestHeaderName(string name) =>
        name.Equals("authorization", StringComparison.OrdinalIgnoreCase);

    /// <summary>The Fetch request-body-header names (§2.2.2): deleted
    /// from the header list on a 301/302-POST or 303 method rewrite
    /// during a redirect. Surface 1 row C11 mapped this list here.</summary>
    public static bool IsRequestBodyHeaderName(string name) =>
        name.ToLowerInvariant() is "content-encoding" or "content-language" or "content-location" or "content-type";

    /// <summary>The Fetch "CORS-unsafe request-header names" for a
    /// header list (§2.2.2): every header that is not a
    /// CORS-safelisted (name, value) pair, plus — when the combined
    /// value length of the safelisted pairs exceeds 1024 — those too.
    /// Returned as a sorted lowercase set, which is the
    /// Access-Control-Request-Headers wire order.</summary>
    public static IReadOnlyList<string> CorsUnsafeRequestHeaderNames(IEnumerable<KeyValuePair<string, string>> headers)
    {
        var unsafeNames = new List<string>();
        var potentiallyUnsafe = new List<string>();
        var safelistValueSize = 0;
        foreach (var h in headers)
        {
            if (IsCorsSafelistedRequestHeader(h.Key, h.Value))
            {
                potentiallyUnsafe.Add(h.Key.ToLowerInvariant());
                safelistValueSize += h.Value.Length;
            }
            else unsafeNames.Add(h.Key.ToLowerInvariant());
        }
        if (safelistValueSize > 1024) unsafeNames.AddRange(potentiallyUnsafe);
        return unsafeNames.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    private static string MimeEssence(string value)
    {
        var cut = value.IndexOf(';');
        return (cut < 0 ? value : value.Substring(0, cut)).Trim(' ', '\t', '\r', '\n').ToLowerInvariant();
    }

    /// <summary>Conservative single-range check for the CORS-safelisted
    /// `Range` condition: `bytes=first-last` with first present, one item.
    /// Full RFC range-set semantics are not modelled (checklist R4).</summary>
    private static bool IsSingleFirstBytePosRange(string value)
    {
        if (!value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
        var spec = value.Substring("bytes=".Length);
        if (spec.Contains(',') || spec.Contains('"')) return false;
        var dash = spec.IndexOf('-');
        if (dash <= 0) return false;
        var first = spec.Substring(0, dash);
        var last = spec.Substring(dash + 1);
        if (first.Length == 0 || !first.All(c => c is >= '0' and <= '9')) return false;
        return last.Length == 0 || last.All(c => c is >= '0' and <= '9');
    }

    /// <summary>Fetch "To get name from list": the values of every match,
    /// joined with ", ", or null when absent. Matches case-insensitively;
    /// set-cookie included (only sort-and-combine separates it).</summary>
    public static string? GetCombined(IEnumerable<KeyValuePair<string, string>> list, string name)
    {
        string? combined = null;
        foreach (var h in list)
            if (h.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
                combined = combined is null ? h.Value : combined + ", " + h.Value;
        return combined;
    }

    /// <summary>Fetch "To sort and combine": one entry per
    /// byte-lowercased name in byte order, values combined -- except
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

    /// <summary>Fetch "To remove privileged no-CORS request-headers".</summary>
    public static void RemovePrivilegedNoCorsRequestHeaders(List<KeyValuePair<string, string>> list) =>
        list.RemoveAll(h => IsPrivilegedNoCorsRequestHeaderName(h.Key));

    /// <summary>Outcome of a guard-parameterised Headers mutation, so the
    /// JS bridge and Checks share the exact decision (messages stay with
    /// the bridge). Applied and Ignored both mean "no throw".</summary>
    internal enum HeaderMutation { Applied, Ignored, InvalidName, InvalidValue, Immutable }

    /// <summary>Fetch "append a header" over a raw list: normalize the
    /// value, validate, apply the guard (request-no-cors tests the
    /// combined temporary value), append, drop privileged no-CORS names.</summary>
    internal static HeaderMutation TryAppend(string guard, List<KeyValuePair<string, string>> list, string name, string value)
    {
        var normalized = NormalizeHeaderValue(value);
        if (!IsHeaderName(name)) return HeaderMutation.InvalidName;
        if (!IsHeaderValue(normalized)) return HeaderMutation.InvalidValue;
        if (guard == "immutable") return HeaderMutation.Immutable;
        var lower = name.ToLowerInvariant();
        if (guard == "request" && IsForbiddenRequestHeader(name, normalized)) return HeaderMutation.Ignored;
        if (guard == "response" && IsForbiddenResponseHeaderName(lower)) return HeaderMutation.Ignored;
        if (guard == "request-no-cors")
        {
            var temporary = GetCombined(list, lower);
            temporary = temporary is null ? normalized : temporary + ", " + normalized;
            if (!IsNoCorsSafelistedRequestHeader(name, temporary)) return HeaderMutation.Ignored;
        }
        list.Add(new(lower, normalized));
        if (guard == "request-no-cors") RemovePrivilegedNoCorsRequestHeaders(list);
        return HeaderMutation.Applied;
    }

    /// <summary>Fetch "set a header" over a raw list: normalize,
    /// validate, apply the guard, replace-first-and-remove-rest, drop
    /// privileged no-CORS names.</summary>
    internal static HeaderMutation TrySet(string guard, List<KeyValuePair<string, string>> list, string name, string value)
    {
        var normalized = NormalizeHeaderValue(value);
        if (!IsHeaderName(name)) return HeaderMutation.InvalidName;
        if (!IsHeaderValue(normalized)) return HeaderMutation.InvalidValue;
        if (guard == "immutable") return HeaderMutation.Immutable;
        var lower = name.ToLowerInvariant();
        if (guard == "request" && IsForbiddenRequestHeader(name, normalized)) return HeaderMutation.Ignored;
        if (guard == "response" && IsForbiddenResponseHeaderName(lower)) return HeaderMutation.Ignored;
        if (guard == "request-no-cors" && !IsNoCorsSafelistedRequestHeader(name, normalized)) return HeaderMutation.Ignored;
        list.RemoveAll(h => h.Key == lower);
        list.Add(new(lower, normalized));
        if (guard == "request-no-cors") RemovePrivilegedNoCorsRequestHeaders(list);
        return HeaderMutation.Applied;
    }

    /// <summary>Fetch "delete a header" over a raw list: validate
    /// (name, ""), apply the guard, remove, drop privileged no-CORS
    /// names.</summary>
    internal static HeaderMutation TryDelete(string guard, List<KeyValuePair<string, string>> list, string name)
    {
        if (!IsHeaderName(name)) return HeaderMutation.InvalidName;
        if (guard == "immutable") return HeaderMutation.Immutable;
        var lower = name.ToLowerInvariant();
        if (guard == "request" && IsForbiddenRequestHeader(name, "")) return HeaderMutation.Ignored;
        if (guard == "response" && IsForbiddenResponseHeaderName(lower)) return HeaderMutation.Ignored;
        if (guard == "request-no-cors"
            && !IsNoCorsSafelistedRequestHeaderName(lower)
            && !IsPrivilegedNoCorsRequestHeaderName(lower)) return HeaderMutation.Ignored;
        list.RemoveAll(h => h.Key == lower);
        if (guard == "request-no-cors") RemovePrivilegedNoCorsRequestHeaders(list);
        return HeaderMutation.Applied;
    }
}

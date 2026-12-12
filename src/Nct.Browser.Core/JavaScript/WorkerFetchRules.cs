namespace Nct.Browser.Core.JavaScript;

/// <summary>Worker-realm fetch helpers. Header-list rules delegate to the
/// same implementation as the page Fetch and CORS paths, so the two realms
/// cannot diverge as those shared rules change.</summary>
internal static class WorkerFetchRules
{
    public static bool IsHeaderName(string name) => FetchHeaderRules.IsHeaderName(name);
    public static string NormalizeHeaderValue(string value) => FetchHeaderRules.NormalizeHeaderValue(value);
    public static bool IsHeaderValue(string value) => FetchHeaderRules.IsHeaderValue(value);
    public static bool IsForbiddenHeaderName(string name) => FetchHeaderRules.IsForbiddenHeaderName(name);
    public static bool IsForbiddenMethod(string method) => FetchHeaderRules.IsForbiddenMethod(method);
    public static bool IsForbiddenRequestHeader(string name, string value) => FetchHeaderRules.IsForbiddenRequestHeader(name, value);
    public static List<string> SplitHeaderValue(string value) => FetchHeaderRules.SplitHeaderValue(value);
    public static bool IsForbiddenResponseHeaderName(string name) => FetchHeaderRules.IsForbiddenResponseHeaderName(name);
    public static string? GetCombined(IEnumerable<KeyValuePair<string, string>> list, string name) => FetchHeaderRules.GetCombined(list, name);
    public static List<KeyValuePair<string, string>> SortAndCombine(IEnumerable<KeyValuePair<string, string>> entries) => FetchHeaderRules.SortAndCombine(entries);
    public static string NormalizeFetchMethod(string method) =>
        method.ToUpperInvariant() is { } upper && upper is "DELETE" or "GET" or "HEAD" or "OPTIONS" or "POST" or "PUT"
            ? upper : method;
    public static bool IsNullBodyStatus(int status) => status is 101 or 103 or 204 or 205 or 304;
}

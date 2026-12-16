using System.Globalization;
using System.Text;
using Nct.Browser.Core.Network;

namespace Nct.Browser.Core.JavaScript;

/// <summary>The pair list behind URLSearchParams, and behind a URL's
/// query (a URL owns one of these; mutations through either surface
/// are the same list). Parsing and serialization follow the
/// application/x-www-form-urlencoded rules: '+' is a space when
/// parsing; serialization percent-encodes everything outside
/// [A-Za-z0-9*-._] with space as '+'. (DomBindings hosts the
/// JavaScript classes; this file is the pure model.)</summary>
internal sealed class UrlSearchParamsState
{
    public List<(string Name, string Value)> Pairs { get; } = [];

    /// <summary>The owning URL when this list is a URL's query;
    /// mutations mark the owner's query present.</summary>
    public UrlState? Owner { get; set; }

    /// <summary>The lazily created JS wrapper (DomBindings),
    /// protected for the page context's lifetime.</summary>
    public IntPtr Wrapper;

    public static UrlSearchParamsState Parse(string query)
    {
        var state = new UrlSearchParamsState();
        state.ReplaceWith(query);
        return state;
    }

    public void ReplaceWith(string query)
    {
        Pairs.Clear();
        if (query.Length == 0) return;
        foreach (var piece in query.Split('&'))
        {
            if (piece.Length == 0) continue;
            var eq = piece.IndexOf('=');
            var name = eq < 0 ? piece : piece[..eq];
            var value = eq < 0 ? "" : piece[(eq + 1)..];
            Pairs.Add((Decode(name), Decode(value)));
        }
    }

    public string Serialize()
    {
        var sb = new StringBuilder();
        foreach (var (name, value) in Pairs)
        {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(Encode(name)).Append('=').Append(Encode(value));
        }
        return sb.ToString();
    }

    private void Touch() { if (Owner is not null) Owner.QueryPresent = true; }

    public void Append(string name, string value) { Pairs.Add((name, value)); Touch(); }

    public void Set(string name, string value)
    {
        var first = Pairs.FindIndex(p => p.Name == name);
        if (first < 0) { Append(name, value); return; }
        Pairs[first] = (name, value);
        for (var i = Pairs.Count - 1; i > first; i--)
            if (Pairs[i].Name == name) Pairs.RemoveAt(i);
        Touch();
    }

    public void Delete(string name, string? value = null)
    {
        Pairs.RemoveAll(p => p.Name == name && (value is null || p.Value == value));
        Touch();
    }

    public string? Get(string name)
    {
        var i = Pairs.FindIndex(p => p.Name == name);
        return i < 0 ? null : Pairs[i].Value;
    }

    public List<string> GetAll(string name) => Pairs.Where(p => p.Name == name).Select(p => p.Value).ToList();

    public bool Has(string name, string? value = null) => Pairs.Any(p => p.Name == name && (value is null || p.Value == value));

    public void Sort()
    {
        // Stable sort by name (List.Sort is not stable; OrderBy is).
        var sorted = Pairs.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        Pairs.Clear();
        Pairs.AddRange(sorted);
        Touch();
    }

    internal static string Decode(string text)
    {
        if (!text.Contains('+') && !text.Contains('%')) return text;
        var bytes = new List<byte>();
        var sb = new StringBuilder();
        void FlushBytes()
        {
            if (bytes.Count == 0) return;
            sb.Append(Encoding.UTF8.GetString(bytes.ToArray()));
            bytes.Clear();
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '+') { FlushBytes(); sb.Append(' '); }
            else if (c == '%' && i + 2 < text.Length && IsHex(text[i + 1]) && IsHex(text[i + 2]))
            {
                bytes.Add((byte)(Hex(text[i + 1]) * 16 + Hex(text[i + 2])));
                i += 2;
            }
            else { FlushBytes(); sb.Append(c); }
        }
        FlushBytes();
        return sb.ToString();
    }

    internal static string Encode(string text)
    {
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(text))
        {
            var c = (char)b;
            if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '*' or '-' or '.' or '_')
                sb.Append(c);
            else if (c == ' ') sb.Append('+');
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
    private static int Hex(char c) => c switch { >= '0' and <= '9' => c - '0', >= 'a' and <= 'f' => c - 'a' + 10, _ => c - 'A' + 10 };
}

/// <summary>A parsed URL as mutable components. Parsing leans on
/// System.Uri for absolute and base-relative resolution (the web's
/// common cases); serialization follows the WHATWG shape — default
/// ports elided, an authority with an empty path serializes with
/// "/", the query derives from the owned UrlSearchParamsState.
/// Known limits against the full WHATWG parser: exotic scheme forms
/// Uri rejects or reshapes, IDN handling is Uri's, and opaque-path
/// schemes are carried as Uri decomposes them.</summary>
internal sealed class UrlState
{
    public string Scheme = "";
    public string Username = "";
    public string Password = "";
    public string? Host;              // null: no authority (opaque path)
    public int? Port;                 // explicit, non-default only
    public string Path = "";
    public bool QueryPresent;
    public UrlSearchParamsState Params = new();
    public string? Fragment;          // null: no '#'; "": trailing '#'

    /// <summary>The bindings that created this URL (the searchParams
    /// getter needs them to build the wrapper).</summary>
    public DomBindings? Bindings;

    public UrlState() { Params.Owner = this; }

    public static int? DefaultPort(string scheme) => scheme switch
    {
        "http" or "ws" => 80,
        "https" or "wss" => 443,
        "ftp" => 21,
        _ => null,
    };

    // T3: one component read, shared by the URL getters and the
    // hyperlink-utils getters (anchors/areas). Null for an
    // unknown part name; every known part serializes exactly as
    // the URL surface always has.
    public string? GetPart(string name) => name switch
    {
        "href" => Href,
        "protocol" => Scheme + ":",
        "username" => Username,
        "password" => Password,
        "host" => Host is null ? "" : Host + (Port is { } p && p != DefaultPort(Scheme) ? ":" + p : ""),
        "hostname" => Host ?? "",
        "port" => Port is { } p && p != DefaultPort(Scheme) ? p.ToString(CultureInfo.InvariantCulture) : "",
        "pathname" => Host is not null && Path.Length == 0 ? "/" : Path,
        "search" => Params.Serialize() is { Length: > 0 } s ? "?" + s : "",
        "hash" => Fragment is { Length: > 0 } f ? "#" + f : "",
        "origin" => Origin,
        _ => null,
    };

    // T3: one component write, shared by the URL setters and the
    // hyperlink-utils setters. Mutates in place; false when the
    // part is unknown or the mutation does not apply (bad href).
    public bool TrySetPart(string name, string text)
    {
        switch (name)
        {
            case "href": return TrySetHref(text);
            case "protocol":
                var scheme = text.TrimEnd(':').ToLowerInvariant();
                if (scheme.Length > 0 && char.IsLetter(scheme[0]) && scheme.All(c => char.IsLetterOrDigit(c) || c is '+' or '-' or '.')) Scheme = scheme;
                return true;
            case "username": Username = text; return true;
            case "password": Password = text; return true;
            case "host":
                if (Host is not null && TryParse(Scheme + "://" + text + "/", null) is { } hostParsed)
                { Host = hostParsed.Host; Port = hostParsed.Port; }
                return true;
            case "hostname":
                if (Host is not null && TryParse(Scheme + "://" + text + "/", null) is { } nameParsed) Host = nameParsed.Host;
                return true;
            case "port":
                text = text.Trim();
                if (text.Length == 0) Port = null;
                else if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port <= 65535)
                    Port = port == DefaultPort(Scheme) ? null : port;
                return true;
            case "pathname":
                if (Host is not null) Path = text.StartsWith('/') ? text : "/" + text;
                return true;
            case "search":
                var query = text.StartsWith('?') ? text[1..] : text;
                if (query.Length == 0) { Params.ReplaceWith(""); QueryPresent = false; }
                else { Params.ReplaceWith(query); QueryPresent = true; }
                return true;
            case "hash":
                Fragment = text.Length == 0 ? null : text.StartsWith('#') ? text[1..] : text;
                return true;
            default: return false;
        }
    }

    public string Href
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append(Scheme).Append(':');
            if (Host is not null)
            {
                sb.Append("//");
                if (Username.Length > 0 || Password.Length > 0)
                {
                    sb.Append(Username);
                    if (Password.Length > 0) sb.Append(':').Append(Password);
                    sb.Append('@');
                }
                sb.Append(Host);
                if (Port is { } port && port != DefaultPort(Scheme)) sb.Append(':').Append(port);
                sb.Append(Path.Length == 0 ? "/" : Path);
            }
            else sb.Append(Path);
            if (QueryPresent || Params.Pairs.Count > 0) sb.Append('?').Append(Params.Serialize());
            if (Fragment is not null) sb.Append('#').Append(Fragment);
            return sb.ToString();
        }
    }

    // Serialized origin: the tuple form for the special schemes
    // (those with a default port); the inner URL's origin for blob:;
    // an opaque origin ("null") for everything else, file included.
    public string Origin
    {
        get
        {
            if (Scheme == "blob" && Host is null)
                return TryParse(Path, null)?.Origin ?? "null";
            return Host is not null && DefaultPort(Scheme) is not null
                ? $"{Scheme}://{Host}{(Port is { } p && p != DefaultPort(Scheme) ? ":" + p : "")}"
                : "null";
        }
    }

    public static bool IsSpecialScheme(string scheme) => scheme.ToLowerInvariant() switch
    {
        "http" or "https" or "ws" or "wss" or "ftp" or "file" => true,
        _ => false,
    };

    private static string SchemeGuess(string input)
    {
        var end = input.IndexOfAny([':', '/', '?', '#']);
        return end < 0 ? "" : input[..end];
    }

    private static string? OwnScheme(string input)
    {
        var colon = input.IndexOf(':');
        if (colon <= 0) return null;
        var cand = input[..colon];
        return cand.Length > 0 && char.IsLetter(cand[0])
            && cand.All(c => char.IsLetterOrDigit(c) || c is '+' or '-' or '.')
            ? cand : null;
    }

    public static UrlState? TryParse(string input, string? baseHref)
    {
        // WHATWG input processing: strip leading/trailing C0
        // controls and spaces, drop tabs and newlines anywhere, and
        // treat a backslash as a slash for the special schemes (an
        // absolute input answers for itself; a relative one follows
        // its base).
        var start = 0;
        while (start < input.Length && input[start] <= ' ') start++;
        var stop = input.Length;
        while (stop > start && input[stop - 1] <= ' ') stop--;
        input = input[start..stop].Replace("\t", "").Replace("\n", "").Replace("\r", "");
        var own = OwnScheme(input);
        // T3: a non-special scheme without "//" is an opaque path
        // (mailto:addr must round-trip verbatim); .NET Uri accepts
        // some of these and reshapes them into hierarchical form,
        // so never let Uri see them.
        if (own is not null && !IsSpecialScheme(own) && !input[(own.Length + 1)..].StartsWith("//"))
            return OpaqueFallback(input, own);
        var forSpecial = own is not null
            ? IsSpecialScheme(own)
            : baseHref is not null && IsSpecialScheme(SchemeGuess(baseHref));
        // A5: a relative reference cannot resolve against a
        // cannot-be-a-base URL (about:, data:, mailto: -- a
        // non-special scheme with no "//"): only a fragment-only
        // input inherits such a base (.NET would otherwise join
        // them into an "about:rel/path" shape the URL Standard
        // rejects). Detached about:blank documents reach this
        // path, so their relative hrefs read back verbatim.
        if (own is null && !input.StartsWith('#') && baseHref is not null
            && OwnScheme(baseHref) is { } baseScheme && !IsSpecialScheme(baseScheme)
            && !baseHref[(baseScheme.Length + 1)..].StartsWith("//"))
            return null;
        if (forSpecial) input = input.Replace('\\', '/');
        Uri? uri;
        if (Uri.TryCreate(input, UriKind.Absolute, out var absolute)) uri = absolute;
        else if (baseHref is not null && Uri.TryCreate(baseHref, UriKind.Absolute, out var baseUri)
                 && Uri.TryCreate(baseUri, input, out var resolved)) uri = resolved;
        else if (own is not null && !IsSpecialScheme(own)) return OpaqueFallback(input, own);
        else return null;
        return FromUri(uri, input);
    }

    /// <summary>Absolute non-special URLs Uri rejects outright (a
    /// backslash in the opaque path, which the URL Standard keeps,
    /// is the common one): decompose scheme ':' rest manually and
    /// keep the path verbatim, percent-encoding only the C0
    /// controls, spaces and non-ASCII bytes every WHATWG encode set
    /// agrees on. Exotic encode-set characters stay raw — recorded
    /// in the standards backlog.</summary>
    private static UrlState? OpaqueFallback(string input, string scheme)
    {
        var rest = input[(scheme.Length + 1)..];
        string? fragment = null;
        var hash = rest.IndexOf('#');
        if (hash >= 0) { fragment = EncodeOpaque(rest[(hash + 1)..]); rest = rest[..hash]; }
        var state = new UrlState { Scheme = scheme.ToLowerInvariant(), Fragment = fragment };
        var query = rest.IndexOf('?');
        if (query >= 0)
        {
            state.QueryPresent = true;
            state.Params.ReplaceWith(EncodeOpaque(rest[(query + 1)..]));
            rest = rest[..query];
        }
        else if (input.Contains('#') && fragment is null) state.Fragment = "";
        state.Path = EncodeOpaque(rest);
        return state;
    }

    private static string EncodeOpaque(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c <= ' ' || c == 0x7F) sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else if (c < 0x80) sb.Append(c);
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static UrlState? FromUri(Uri uri, string originalInput)
    {
        var state = new UrlState { Scheme = uri.Scheme.ToLowerInvariant() };
        if (state.Scheme == "blob")
        {
            // Opaque blob path: keep the creation text verbatim so
            // the URL round-trips and parses back to its inner URL.
            state.Host = null;
            var colon = originalInput.IndexOf(':');
            state.Path = colon >= 0 ? originalInput[(colon + 1)..] : "";
            ReadQueryAndFragment(uri, originalInput, state);
            return state;
        }
        var special = IsSpecialScheme(state.Scheme);
        if (uri.IsUnc || uri.Authority.Length > 0 || uri.Scheme == "file")
        {
            string host;
            if (uri.HostNameType == UriHostNameType.IPv6)
            {
                // Uri expands the address; the URL Standard keeps the
                // compressed serialization.
                var inner = uri.Host.Trim('[', ']');
                host = "[" + (System.Net.IPAddress.TryParse(inner, out var ip) ? ip.ToString() : inner) + "]";
            }
            else
            {
                host = uri.Host;
                if (host.Length == 0 && state.Scheme != "file") return null;
                // The URL Standard's domain-to-ASCII (shared with the
                // origin audit): Unicode hosts serialize as punycode.
                if (!HostCanonicalization.TryToAscii(host, out host)) return null;
                // WHATWG IPv4 parsing for special schemes (shared with
                // the origin audit): an IPv4-form host canonicalizes,
                // and one the parser rejects fails the whole URL.
                if (special && WebIpv4Parser.LooksLikeIpv4(host))
                {
                    if (!WebIpv4Parser.TryParse(host, out var ipv4)) return null;
                    host = ipv4.ToString();
                }
            }
            state.Host = host;
            // Explicit port: Uri reports the scheme default even when
            // the text carried none, so read the authority text.
            var authority = ExtractAuthority(originalInput, uri);
            var colon = authority.LastIndexOf(':');
            if (colon > authority.LastIndexOf(']') && colon + 1 < authority.Length
                && int.TryParse(authority[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var explicitPort))
                state.Port = explicitPort == DefaultPort(state.Scheme) ? null : explicitPort;
            if (uri.UserInfo.Length > 0)
            {
                var at = uri.UserInfo;
                var split = at.IndexOf(':');
                state.Username = split < 0 ? at : at[..split];
                state.Password = split < 0 ? "" : at[(split + 1)..];
            }
            state.Path = uri.AbsolutePath;
        }
        else
        {
            // Opaque path (data:, mailto:, ...): AbsolutePath is
            // the path text as Uri decomposes it.
            state.Host = null;
            state.Path = uri.AbsolutePath;
        }
        ReadQueryAndFragment(uri, originalInput, state);
        RestoreRawEscapes(uri, originalInput, state);
        return state;
    }

    /// <summary>Uri unescapes unreserved %XX triplets (turning "/%41"
    /// into "/A" and "#%41" into "#A) while the URL Standard keeps
    /// them. When the input is absolute and the raw section decodes
    /// to exactly Uri's section, the raw text wins. Query strings
    /// are exempt: the form layer legitimately normalizes them.</summary>
    private static void RestoreRawEscapes(Uri uri, string originalInput, UrlState state)
    {
        var schemeEnd = originalInput.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return;
        var rest = originalInput[(schemeEnd + 3)..];
        var pathEnd = rest.IndexOfAny(['?', '#']);
        var authorityEnd = rest.IndexOf('/');
        string rawPath;
        if (authorityEnd >= 0 && (pathEnd < 0 || authorityEnd < pathEnd)) rawPath = pathEnd < 0 ? rest[authorityEnd..] : rest[authorityEnd..pathEnd];
        else rawPath = "";
        if (DecodePercent(rawPath) == state.Path) state.Path = rawPath;
        var hash = rest.IndexOf('#');
        if (hash >= 0 && state.Fragment is not null)
        {
            var rawFrag = rest[(hash + 1)..];
            if (DecodePercent(rawFrag) == state.Fragment) state.Fragment = rawFrag;
        }
    }

    private static string? DecodePercent(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%')
            {
                if (i + 2 >= text.Length || !IsHex(text[i + 1]) || !IsHex(text[i + 2])) return null;
                sb.Append((char)(HexVal(text[i + 1]) * 16 + HexVal(text[i + 2])));
                i += 2;
            }
            else sb.Append(text[i]);
        }
        return sb.ToString();
    }

    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
    private static int HexVal(char c) => c switch { >= '0' and <= '9' => c - '0', >= 'a' and <= 'f' => c - 'a' + 10, _ => c - 'A' + 10 };

    private static void ReadQueryAndFragment(Uri uri, string originalInput, UrlState state)
    {
        var query = uri.Query;
        if (query.Length > 0)
        {
            state.QueryPresent = true;
            state.Params.ReplaceWith(query[1..]);
        }
        if (uri.Fragment.Length > 0) state.Fragment = uri.Fragment[1..];
        else if (originalInput.Contains('#')) state.Fragment = "";
    }

    private static string ExtractAuthority(string input, Uri uri)
    {
        // Prefer the text after "://" in the caller's input; fall
        // back to Uri's authority for base-resolved relative input.
        var schemeEnd = input.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return uri.Authority;
        var rest = input[(schemeEnd + 3)..];
        var end = rest.IndexOfAny(['/', '?', '#']);
        var authority = end < 0 ? rest : rest[..end];
        var at = authority.LastIndexOf('@');
        return at < 0 ? authority : authority[(at + 1)..];
    }

    /// <summary>Replaces the components from a fresh parse of
    /// <paramref name="href"/> (the href setter); false leaves the
    /// state untouched.</summary>
    public bool TrySetHref(string href)
    {
        if (TryParse(href, null) is not { } parsed) return false;
        Scheme = parsed.Scheme; Username = parsed.Username; Password = parsed.Password;
        Host = parsed.Host; Port = parsed.Port; Path = parsed.Path;
        QueryPresent = parsed.QueryPresent;
        Params.Pairs.Clear();
        Params.Pairs.AddRange(parsed.Params.Pairs);
        Fragment = parsed.Fragment;
        return true;
    }
}

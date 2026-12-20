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

    private void Touch()
    {
        if (Owner is not null) Owner.QueryPresent = true;
        RawQuery = Serialize();
    }

    public void Append(string name, string value) { Pairs.Add((name, value)); Touch(); }

    // F1: the owning URL's raw query text (without '?'). The URL
    // Standard stores the query as a string: "?query" stays
    // "?query" on the URL even though the shared pair list holds
    // ("query", "") and the urlencoded serializer would write
    // "query=" (urltestdata opaque/bare-query entries; the
    // failure.html href class). Pair-list mutations write back
    // through Touch, so the two views cannot drift.
    public string RawQuery = "";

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
        "pathname" => Host is not null && Path.Length == 0 && IsSpecialScheme(Scheme) ? "/" : Path,
        "search" => Params.RawQuery.Length > 0 ? "?" + Params.RawQuery : "",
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
                // F1: an empty setter clears the query (QueryPresent
                // false drops the '?'); any other text, including a
                // bare '?', leaves it present with the serialized
                // pairs as the raw text.
                if (text.Length == 0) { Params.ReplaceWith(""); Params.RawQuery = ""; QueryPresent = false; }
                else { Params.ReplaceWith(text.StartsWith('?') ? text[1..] : text); QueryPresent = true; Params.RawQuery = Params.Serialize(); }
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
                // G1: the trailing slash pads only for the special
                // schemes (and file); a non-special empty path stays
                // empty ("git://host?q#h", "foo://").
                if (Path.Length == 0) { if (IsSpecialScheme(Scheme)) sb.Append('/'); }
                else sb.Append(Path);
            }
            else
            {
                // G1: no authority on the wire with a slash-led path
                // takes "/." first so the path cannot read as
                // authority ("non-spec:/.//path", pathname "//path").
                if (!IsSpecialScheme(Scheme) && Path.StartsWith("//")) sb.Append("/.");
                sb.Append(Path);
            }
            if (QueryPresent || Params.Pairs.Count > 0) sb.Append('?').Append(Params.RawQuery);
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
        // F1: the base is itself a URL that must parse (the
        // failure.html base-argument class: new URL("about:blank",
        // invalid) throws even though the input is absolute). This
        // runs before every parse path, including the opaque
        // fast path below. A relative-only default still applies
        // when no base is passed at all.
        if (baseHref is not null && TryParse(baseHref, null) is null)
            return null;
        // G1: an empty input inherits the base minus its fragment,
        // and a bare special "scheme:" with a same-scheme base
        // resolves to the base itself (urltestdata "http:",
        // "file:" entries); .NET would keep the fragment.
        if (baseHref is not null && TryParse(baseHref, null) is { } baseState
            && (input.Length == 0
                || (own is not null && input.Length == own.Length + 1 && IsSpecialScheme(own)
                    && string.Equals(own, baseState.Scheme, StringComparison.OrdinalIgnoreCase))))
        {
            baseState.Fragment = null;
            return baseState;
        }
        // G1: a special "scheme:rest" whose base shares the scheme
        // resolves as a relative reference ("file:C:/" keeps its
        // file base's host, "http:example.com/" its http one).
        // This runs before the relative hooks so the stripped rest
        // flows through them; the authority-taking rewrite for a
        // foreign base stays below with normalization.
        if (own is not null && IsSpecialScheme(own) && baseHref is not null)
        {
            var sharedRest = input[(own.Length + 1)..];
            var sharedWith = OwnScheme(baseHref) ?? SchemeGuess(baseHref);
            if (!sharedRest.StartsWith("//")
                && string.Equals(sharedWith, own, StringComparison.OrdinalIgnoreCase))
            {
                input = sharedRest;
                own = null;
            }
        }
        // G1: a non-special absolute input with a slash-led rest
        // is hierarchical (one slash: no authority; "//" takes
        // one); a slashless rest stays an opaque path
        // (mailto:addr round-trips verbatim, and .NET would
        // reshape it, so it never sees Uri either way).
        if (own is not null && !IsSpecialScheme(own))
        {
            if (input[(own.Length + 1)..].StartsWith('/'))
                return NonSpecialAbsolute(input, own);
            return OpaqueFallback(input, own);
        }
        var forSpecial = own is not null
            ? IsSpecialScheme(own)
            : baseHref is not null && IsSpecialScheme(SchemeGuess(baseHref));
        // F1: a bare special scheme ("http:") never parses (the
        // a-element "Parsing: <http:>" class); a bare "file:"
        // always parses to "file:///" (FileAbsolute owns it).
        if (own is not null && IsSpecialScheme(own)
            && !string.Equals(own, "file", StringComparison.OrdinalIgnoreCase)
            && input.Length == own.Length + 1)
            return null;
        // G1: relative resolution against a hierarchical
        // non-special base is own work (.NET mangles the slashes:
        // "../i" against "sc:///pa/pa" must keep "///"). Opaque
        // bases (no authority, no '/' in path) keep the A5
        // behavior below; opaque-stored but slash-led bases
        // ("sc:/pa/pa") resolve here.
        if (own is null && baseHref is not null && TryParse(baseHref, null) is { } relBase
            && !IsSpecialScheme(relBase.Scheme)
            && (relBase.Host is not null
                || (relBase.Host is null && relBase.Path.StartsWith('/'))))
            return ResolveNonSpecial(input, relBase);
        // G1: relative resolution against a file: base is file
        // work (.NET drops the host and mangles drive paths);
        // every other base falls through to the .NET path below.
        if (own is null && baseHref is not null && TryParse(baseHref, null) is { } fileBase
            && string.Equals(fileBase.Scheme, "file", StringComparison.OrdinalIgnoreCase))
            return ResolveFile(input, fileBase);
        // A5/G1: a relative reference cannot resolve against a
        // cannot-be-a-base URL (about:, data:, mailto: -- a
        // non-special scheme with no "//"): only a fragment-only
        // input inherits such a base (.NET would otherwise join
        // them into an "about:rel/path" shape the URL Standard
        // rejects, and mangles even the fragment: "#x" against
        // "mailto:x@x.com" must stay "mailto:x@x.com#x").
        // Detached about:blank documents reach this path, so
        // their relative hrefs read back verbatim.
        if (own is null && baseHref is not null
            && OwnScheme(baseHref) is { } baseScheme && !IsSpecialScheme(baseScheme)
            && !baseHref[(baseScheme.Length + 1)..].StartsWith("//"))
        {
            if (input.StartsWith('#') && TryParse(baseHref, null) is { } opaqueBase)
            {
                opaqueBase.Fragment = EncodeFragment(input[1..]);
                return opaqueBase;
            }
            if (!input.StartsWith('#')) return null;
        }
        // G1: backslash handling is positional, not global (a
        // helper because the file-relative hook below returns
        // before this point and must apply the same step).
        if (forSpecial) input = NormalizeSlashes(input, own);
        // G1: a special non-file scheme whose rest is not an
        // authority takes one when the base does not share the
        // scheme ("ftp:example.com/" -> "ftp://example.com/").
        // A shared scheme already rewrote to relative above; a
        // slashless or single-slash file: rest never takes an
        // authority of its own (FileAbsolute owns those).
        if (own is not null && IsSpecialScheme(own)
            && !string.Equals(own, "file", StringComparison.OrdinalIgnoreCase))
        {
            var rest = input[(own.Length + 1)..];
            if (!rest.StartsWith("//"))
            {
                if (rest.StartsWith('/'))
                    input = own + "://" + rest[1..];
                else
                    input = own + "://" + rest;
            }
        }
        // G1: absolute file: URLs never reach .NET (it drops the
        // host, mangles drives and misreads authorities). Shared-
        // scheme file: inputs already rewrote to relative above.
        if (own is not null && string.Equals(own, "file", StringComparison.OrdinalIgnoreCase))
            return FileAbsolute(input, own, baseHref);
        // G1: own authority pre-parse for special schemes (.NET
        // rejects or mangles userinfo with encoded chars, decoded
        // IDN hosts, hex/octal IPv4 and dot hosts). Split the
        // authority ourselves, encode the userinfo, canonicalize
        // the host, and feed .NET a safe absolute form; the
        // userinfo fixup after FromUri then sticks. Dot hosts
        // (".", "..") bypass .NET entirely (it normalizes them
        // away: "http://../" keeps host "..").
        string? ownUser = null;
        string? ownPass = null;
        (string user, string pass, string host, int? port, bool dot)? sanAuth = null;
        string? sanScheme = null;
        var authScheme = own;
        if (authScheme is null && input.StartsWith("//") && baseHref is not null)
        {
            var baseSchemeName = OwnScheme(baseHref) ?? SchemeGuess(baseHref);
            if (IsSpecialScheme(baseSchemeName)) authScheme = baseSchemeName;
        }
        if (authScheme is not null && IsSpecialScheme(authScheme)
            && !string.Equals(authScheme, "file", StringComparison.OrdinalIgnoreCase))
        {
            var rest = authScheme == own ? input[(own!.Length + 1)..] : input;
            if (rest.StartsWith("//"))
            {
                // G1: special schemes ignore every slash after the
                // opener before the authority ("///test" against an
                // http base takes host "test"); file and non-special
                // keep the remainder as path ("file:////foo" keeps
                // "//foo", handled by their own parsers).
                var authText = rest[2..];
                while (authText.StartsWith('/')) authText = authText[1..];
                var auth = SplitAuthority(authScheme, authText);
                if (auth is null) return null;
                var afterAuthText = authText[AuthorityLength(authText)..];
                if (auth.Value.dot)
                    return OwnSpecialState(authScheme, auth.Value, afterAuthText);
                ownUser = auth.Value.user;
                ownPass = auth.Value.pass;
                sanAuth = auth.Value;
                sanScheme = authScheme;
                // G1: a dot segment spelled with '%2e' ("..",
                // ".%2e", "%2e.", "%2e%2e" in any case) decodes
                // under .NET, which then shortens the decoded
                // dots; own-parse it so "%2e.bar" survives while
                // "%2e." still pops.
                if (HasEncodedDotSegment(afterAuthText))
                    return OwnSpecialState(authScheme, auth.Value, afterAuthText);
                var safe = authScheme.ToLowerInvariant() + "://"
                    + (auth.Value.user.Length > 0 || auth.Value.pass.Length > 0
                        ? auth.Value.user + (auth.Value.pass.Length > 0 ? ":" + auth.Value.pass : "") + "@" : "")
                    + auth.Value.host
                    + (auth.Value.port is { } p ? ":" + p : "")
                    + afterAuthText;
                input = safe;
            }
        }
        // F1: WHATWG authority pre-validation on the raw text.
        // System.Uri accepts authorities the URL Standard rejects,
        // so the failure.html/auth-anchor classes are gated here,
        // before Uri ever sees the input.
        if (!AuthorityValid(own, input, baseHref))
            return null;
        Uri? uri;
        // G1: a schemeless "//" input is protocol-relative; .NET
        // would accept it as absolute (UNC/file) and shadow the
        // base, so it resolves against the base only.
        if (!(own is null && input.StartsWith("//")) && Uri.TryCreate(input, UriKind.Absolute, out var absolute)) uri = absolute;
        else if (baseHref is not null && Uri.TryCreate(baseHref, UriKind.Absolute, out var baseUri)
                 && Uri.TryCreate(baseUri, input, out var resolved)) uri = resolved;
        else if (own is not null && !IsSpecialScheme(own)) return OpaqueFallback(input, own);
        // G1: .NET throws on some sanitizer-clean hosts (trailing
        // dots, '!"$...' specials); construct those directly from
        // the sanitizer parts instead of failing.
        else if (sanAuth is not null && sanScheme is not null)
        {
            var afterAt = input.IndexOf("://", StringComparison.Ordinal);
            var afterAuth = afterAt < 0 ? "" : input[(afterAt + 3 + AuthorityLength(input[(afterAt + 3)..]))..];
            return OwnSpecialState(sanScheme, sanAuth.Value, afterAuth);
        }
        else return null;
        var parsed = FromUri(uri, input);
        // G1: the sanitizer's userinfo split wins over .NET's (it
        // encodes ':' and '@' the URL Standard encodes, which
        // .NET keeps raw or rejects).
        if (parsed is not null && ownUser is not null) { parsed.Username = ownUser; parsed.Password = ownPass!; }
        return parsed;
    }

    /// <summary>WHATWG authority pre-validation on the raw input
    /// text (F1). System.Uri accepts authorities the URL Standard
    /// rejects, so the failure.html and failure-anchor classes are
    /// gated here before Uri sees the input: forbidden host code
    /// points, unclosed or zoned IPv6, non-hex '%' in opaque hosts
    /// and any '%' in special hosts, non-numeric or out-of-range
    /// ports, empty hosts with an explicit port or userinfo (any
    /// scheme) or with a special scheme, and any port or
    /// credentials on file:. IDN hosts map through the shared
    /// ASCII step and the mapped form must be a clean domain.
    /// Returns true when there is no "//" authority to gate.
    /// </summary>
    private static bool AuthorityValid(string? own, string input, string? baseHref)
    {
        string rest;
        string? scheme;
        if (own is not null && input.StartsWith(own + ":", StringComparison.OrdinalIgnoreCase))
        {
            rest = input[(own.Length + 1)..];
            scheme = own;
        }
        else if (own is null)
        {
            // Protocol-relative (or schemeless) input: the base, if
            // any, lends the scheme for the special/file rules.
            rest = input;
            scheme = baseHref is null ? null : OwnScheme(baseHref) ?? SchemeGuess(baseHref);
        }
        else return true; // Single-slash rewrite: a relative reference now.
        if (!rest.StartsWith("//", StringComparison.Ordinal)) return true;
        var afterSlashes = rest[2..];
        var end = afterSlashes.IndexOfAny(['/', '?', '#']);
        var authority = end < 0 ? afterSlashes : afterSlashes[..end];
        var at = authority.LastIndexOf('@');
        var hostPort = at < 0 ? authority : authority[(at + 1)..];
        var special = scheme is not null && IsSpecialScheme(scheme);
        var isFile = string.Equals(scheme, "file", StringComparison.OrdinalIgnoreCase);
        string host;
        string port;
        if (hostPort.StartsWith('['))
        {
            // Bracketed IPv6: must close, and carries no zone (the
            // URL Standard omits zone IDs entirely).
            var close = hostPort.IndexOf(']');
            if (close < 0) return false;
            host = hostPort[..(close + 1)];
            if (host.Contains('%')) return false;
            var after = hostPort[(close + 1)..];
            if (after.Length == 0) port = "";
            else if (!after.StartsWith(':')) return false;
            else port = after[1..];
        }
        else
        {
            var colon = hostPort.IndexOf(':');
            host = colon < 0 ? hostPort : hostPort[..colon];
            port = colon < 0 ? "" : hostPort[(colon + 1)..];
            // A second colon outside brackets is an unbracketed
            // IPv6 form, which never parses.
            if (colon >= 0 && hostPort.IndexOf(':', colon + 1) >= 0) return false;
            foreach (var c in host)
            {
                if (c <= ' ' || c == 0x7F || c is '<' or '>' or '[' or '\\' or ']' or '^' or '|') return false;
                if (c == '%' && special) return false;
            }
            if (!special)
            {
                // Opaque hosts allow '%' only as a valid escape.
                for (var i = 0; i < host.Length; i++)
                    if (host[i] == '%' && (i + 2 >= host.Length || !Uri.IsHexDigit(host[i + 1]) || !Uri.IsHexDigit(host[i + 2])))
                        return false;
            }
        }
        if (host.Length == 0)
        {
            // file:/// is the only empty host with slashes that
            // stays valid: any userinfo or port text fails every
            // scheme, and a special scheme never has an empty host.
            if (at >= 0 || hostPort.Contains(':')) return false;
            if (special && !isFile) return false;
        }
        else if (special && !host.StartsWith('[') && !IsCleanHost(host)) return false;
        if (port.Length > 0)
        {
            if (!port.All(char.IsAsciiDigit)) return false;
            if (!int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 65535) return false;
        }
        // A URL cannot have a username, password or port when its
        // scheme is file.
        if (isFile && (at >= 0 || port.Length > 0)) return false;
        return true;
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
            var raw = EncodeOpaque(rest[(query + 1)..]);
            state.Params.RawQuery = raw;
            state.Params.ReplaceWith(raw);
            rest = rest[..query];
        }
        else if (input.Contains('#') && fragment is null) state.Fragment = "";
        state.Path = EncodeOpaquePath(rest);
        return state;
    }

    private static string EncodeOpaque(string text)
    {
        // G1: opaque query/fragment text also encodes '"', '<',
        // '>' and the backtick (urltestdata
        // "data:text/plain,test#<foo>..."); ';' stays raw here,
        // unlike in hierarchical fragments.
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c <= ' ' || c == 0x7F || c is '"' or '<' or '>' or '`') sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else if (c < 0x80) sb.Append(c);
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>Opaque-path encoding (F1): the WHATWG opaque-path
    /// state keeps spaces raw except a space immediately before
    /// '?', '#' or the end (the input-level strip guarantees a
    /// trailing space here is before a terminator), which encodes
    /// as %20. C0/DEL and non-ASCII keep the EncodeOpaque
    /// behaviour (only the space rule is urltestdata-evidenced).
    /// </summary>
    private static string EncodeOpaquePath(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == ' ' && i == text.Length - 1) sb.Append("%20");
            else if (c == ' ') sb.Append(' ');
            else if (c <= ' ' || c == 0x7F) sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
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
                // F1: the URL Standard's compressed lowercase
                // serialization (longest zero run, never the
                // dotted tail .NET's ToString renders).
                var inner = uri.Host.Trim('[', ']');
                host = "[" + (System.Net.IPAddress.TryParse(inner, out var ip) ? SerializeIpv6(ip) : inner) + "]";
            }
            else
            {
                host = uri.Host;
                // F1: file://localhost/ is file:/// (the localhost
                // host empties; urltestdata file entries).
                if (state.Scheme == "file" && string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                    host = "";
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
            // F1: hierarchical paths serialize slash-led (the URL
            // Standard's path is a list; .NET strips the leading
            // slash from file drive paths, producing file://C:/
            // instead of file:///C:/).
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
            if (state.Path.Length > 0 && !state.Path.StartsWith('/'))
                state.Path = "/" + state.Path;
            // G1: .NET reports "/" for an empty non-special path
            // ("foo://", "sc://ho"); the URL Standard keeps it
            // empty. Only an absolute input with no path text after
            // its authority qualifies — a relative reference keeps
            // whatever the base resolution produced.
            if (!special && state.Path == "/" && IsEmptyAbsolutePath(originalInput))
                state.Path = "";
        }
        else
        {
            // Opaque path (data:, mailto:, ...): AbsolutePath is
            // the path text as Uri decomposes it.
            state.Host = null;
            state.Path = uri.AbsolutePath;
        }
        ReadQueryAndFragment(uri, originalInput, state);
        return state;
    }

    /// <summary>G1: an absolute input carries no path text when the
    /// section after its authority is empty or opens with '?'
    /// or '#' ("foo://", "sc://ho?q"). Relative references never
    /// qualify here; their "/" comes from base resolution.</summary>
    private static bool IsEmptyAbsolutePath(string input)
    {
        var schemeEnd = input.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return false;
        var after = input[(schemeEnd + 3)..];
        var end = after.IndexOfAny(['/', '?', '#']);
        return end < 0 || after[end] != '/';
    }

    /// <summary>G1: positional backslash handling for special
    /// schemes. A leading run of slashes (of either kind)
    /// collapses: two or more open an authority ("\\x\\hello"
    /// becomes "//x/hello"), one is a path ("\\x\hello" becomes
    /// "/x/hello"). Other backslashes become slashes, except
    /// inside the fragment (which never converts: "#\\" stays
    /// raw).</summary>
    private static string NormalizeSlashes(string input, string? own)
    {
        var fragAt = input.IndexOf('#');
        var preFrag = fragAt < 0 ? input : input[..fragAt];
        var frag = fragAt < 0 ? null : input[(fragAt + 1)..];
        var queryAt = preFrag.IndexOf('?');
        var conv = queryAt < 0 ? preFrag : preFrag[..queryAt];
        var query = queryAt < 0 ? null : preFrag[queryAt..];
        var schemeEnd = own is not null ? own.Length + 1 : 0;
        var leadStart = schemeEnd;
        while (leadStart < conv.Length && (conv[leadStart] == '/' || conv[leadStart] == '\\')) leadStart++;
        var leadLen = leadStart - schemeEnd;
        // G1: the authority opener collapses to exactly two
        // slashes; anything past the first two is path text and
        // stays ("file:////foo" keeps path "//foo").
        var convCore = conv[..schemeEnd]
            + (leadLen >= 2 ? "//" + conv[(schemeEnd + 2)..].Replace('\\', '/')
            : leadLen == 1 ? "/" + conv[leadStart..].Replace('\\', '/')
            : conv[schemeEnd..].Replace('\\', '/'));
        return convCore + (query ?? "") + (frag is null ? "" : "#" + frag);
    }

    /// <summary>G1: the length of the authority section (up to
    /// the first '/', '?' or '#') of a post-"//" rest.</summary>
    private static int AuthorityLength(string rest)
    {
        var end = rest.IndexOfAny(['/', '?', '#']);
        return end < 0 ? rest.Length : end;
    }

    /// <summary>G1: an absolute hierarchical non-special URL
    /// (one slash: no authority; "//": authority; the path
    /// dot-shortens: "non-spec:/a/..//" has pathname "//").</summary>
    private static UrlState? NonSpecialAbsolute(string input, string scheme)
    {
        var rest = input[(scheme.Length + 1)..];
        string? host = null;
        var user = "";
        var pass = "";
        int? port = null;
        string after;
        if (rest.StartsWith("//"))
        {
            var auth = SplitAuthority(scheme, rest[2..]);
            if (auth is null) return null;
            user = auth.Value.user;
            pass = auth.Value.pass;
            host = auth.Value.host;
            port = auth.Value.port;
            after = rest[(2 + AuthorityLength(rest[2..]))..];
        }
        else after = rest;
        var (path, hasQuery, query, hasFrag, frag) = SplitRef(after);
        var state = new UrlState
        {
            Scheme = scheme.ToLowerInvariant(),
            Username = user,
            Password = pass,
            Host = host,
            Port = port,
            Path = ShortenPath(path),
            QueryPresent = hasQuery,
            Fragment = hasFrag ? EncodeFragment(frag) : null,
        };
        state.Params = MakeParams(state, hasQuery, query);
        return state;
    }

    /// <summary>G1: relative resolution against a hierarchical
    /// non-special base: '#' and '?' inherit, "//" takes a new
    /// authority, '/' replaces the path, anything else merges
    /// with the base directory; dot segments shorten.</summary>
    private static UrlState? ResolveNonSpecial(string input, UrlState baseState)
    {
        var copy = CopyState(baseState);
        if (input.StartsWith('#'))
        {
            copy.Fragment = EncodeFragment(input[1..]);
            return copy;
        }
        if (input.StartsWith('?'))
        {
            var (query, hasFrag, frag) = SplitQueryRef(input[1..], special: false);
            copy.QueryPresent = true;
            copy.Params = MakeParams(copy, true, query);
            copy.Fragment = hasFrag ? EncodeFragment(frag) : null;
            return copy;
        }
        if (input.StartsWith("//"))
        {
            var auth = SplitAuthority(baseState.Scheme, input[2..]);
            if (auth is null) return null;
            copy.Username = auth.Value.user;
            copy.Password = auth.Value.pass;
            copy.Host = auth.Value.host;
            copy.Port = auth.Value.port;
            var (path, hasQuery, query, hasFrag, frag) = SplitRef(input[(2 + AuthorityLength(input[2..]))..]);
            copy.Path = ShortenPath(path);
            copy.QueryPresent = hasQuery;
            copy.Params = MakeParams(copy, hasQuery, query);
            copy.Fragment = hasFrag ? EncodeFragment(frag) : null;
            return copy;
        }
        if (input.StartsWith('/'))
        {
            var (path, hasQuery, query, hasFrag, frag) = SplitRef(input);
            copy.Path = ShortenPath(path);
            copy.QueryPresent = hasQuery;
            copy.Params = MakeParams(copy, hasQuery, query);
            copy.Fragment = hasFrag ? EncodeFragment(frag) : null;
            return copy;
        }
        {
            var (relPath, hasQuery, query, hasFrag, frag) = SplitRef(input);
            string merged;
            if (baseState.Host is not null && baseState.Path.Length == 0)
                merged = "/" + relPath;
            else
            {
                var slash = baseState.Path.LastIndexOf('/');
                merged = (slash < 0 ? "" : baseState.Path[..(slash + 1)]) + relPath;
            }
            copy.Path = ShortenPath(merged);
            copy.QueryPresent = hasQuery;
            copy.Params = MakeParams(copy, hasQuery, query);
            copy.Fragment = hasFrag ? EncodeFragment(frag) : null;
            return copy;
        }
    }

    /// <summary>G1: split a post-authority reference into encoded
    /// path text, the query (with presence) and the fragment
    /// (with presence).</summary>
    private static (string path, bool hasQuery, string query, bool hasFrag, string frag) SplitRef(string text)
    {
        var h = text.IndexOf('#');
        var noFrag = h < 0 ? text : text[..h];
        var frag = h < 0 ? "" : text[(h + 1)..];
        var (query, hasQuery) = SplitQuery(noFrag);
        string path;
        if (hasQuery)
        {
            var q = noFrag.IndexOf('?');
            path = noFrag[..q];
        }
        else path = noFrag;
        return (EncodePath(path), hasQuery, EncodeQuery(query, special: false), h >= 0, frag);
    }

    /// <summary>G1: split a post-'?' reference (no path) into the
    /// query and the fragment (with presence).</summary>
    private static (string query, bool hasFrag, string frag) SplitQueryRef(string text, bool special)
    {
        var h = text.IndexOf('#');
        if (h < 0) return (EncodeQuery(text, special), false, "");
        return (EncodeQuery(text[..h], special), true, text[(h + 1)..]);
    }

    /// <summary>G1: split a fragment-free section into the query
    /// text and whether '?' was present at all.</summary>
    private static (string query, bool hasQuery) SplitQuery(string text)
    {
        var q = text.IndexOf('?');
        if (q < 0) return ("", false);
        return (text[(q + 1)..], true);
    }

    /// <summary>G1: the WHATWG path shortener over the raw text
    /// ('.' drops, '..' pops when something can pop, a trailing
    /// dot segment leaves the slash). Dot detection decodes a
    /// '%2e' (any case) but nothing else, so "%2e." pops while
    /// "%2e.bar" stays. A file drive ("C:") never pops: ".."
    /// above a drive root stays ("file:///C:/.." is "C:/").</summary>
    private static string ShortenPath(string path, bool fileDrive = false)
    {
        if (path.Length == 0) return "";
        var segs = path.Split('/');
        var output = new List<string>();
        for (var i = 1; i < segs.Length; i++)
        {
            if (IsDotSeg(segs[i])) continue;
            else if (IsDotDotSeg(segs[i]))
            {
                if (output.Count > 0 && !(fileDrive && output.Count == 1 && IsDriveSeg(output[0])))
                    output.RemoveAt(output.Count - 1);
            }
            else output.Add(segs[i]);
        }
        if (segs.Length > 0 && (IsDotSeg(segs[^1]) || IsDotDotSeg(segs[^1]))) output.Add("");
        return "/" + string.Join('/', output);
    }

    /// <summary>G1: a path section (up to '?' or '#') holding a
    /// dot segment spelled with an escape ("%2e.", ".%2e",
    /// "%2e%2e", "%2e" in any ASCII case) that .NET would decode
    /// before shortening.</summary>
    private static bool HasEncodedDotSegment(string after)
    {
        var end = after.IndexOfAny(['?', '#']);
        var path = end < 0 ? after : after[..end];
        foreach (var seg in path.Split('/'))
        {
            if (!seg.Contains('%')) continue;
            if (IsDotSeg(seg) || IsDotDotSeg(seg)) return true;
        }
        return false;
    }

    /// <summary>G1: single-dot detection with '%2e' decoded (any
    /// ASCII case); any other escape (including a bare '%') is a
    /// plain segment.</summary>
    private static bool IsDotSeg(string seg) =>
        seg == "." || string.Equals(seg, "%2e", StringComparison.OrdinalIgnoreCase);

    /// <summary>G1: double-dot detection over the same decoding:
    /// "..", ".%2e", "%2e." and "%2e%2e" in any ASCII case.</summary>
    private static bool IsDotDotSeg(string seg) =>
        seg == ".." || string.Equals(seg, ".%2e", StringComparison.OrdinalIgnoreCase)
        || string.Equals(seg, "%2e.", StringComparison.OrdinalIgnoreCase)
        || string.Equals(seg, "%2e%2e", StringComparison.OrdinalIgnoreCase);

    /// <summary>G1: a Windows drive segment (a single ASCII letter
    /// plus a colon) that a file: ".." never pops.</summary>
    private static bool IsDriveSeg(string seg) =>
        seg.Length == 2 && seg[1] == ':' && seg[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

    /// <summary>G1: a fresh state with the base's components (the
    /// query params reattach to their new owner).</summary>
    private static UrlState CopyState(UrlState baseState)
    {
        var copy = new UrlState
        {
            Scheme = baseState.Scheme,
            Username = baseState.Username,
            Password = baseState.Password,
            Host = baseState.Host,
            Port = baseState.Port,
            Path = baseState.Path,
            QueryPresent = baseState.QueryPresent,
            Fragment = baseState.Fragment,
        };
        copy.Params.RawQuery = baseState.Params.RawQuery;
        copy.Params.ReplaceWith(baseState.Params.RawQuery);
        return copy;
    }

    /// <summary>G1: query params for an own-parsed state, owned
    /// by that state (the search-params layer writes through).</summary>
    private static UrlSearchParamsState MakeParams(UrlState owner, bool present, string rawQuery)
    {
        var p = new UrlSearchParamsState { RawQuery = present ? rawQuery : "" };
        p.ReplaceWith(present ? rawQuery : "");
        p.Owner = owner;
        return p;
    }

    /// <summary>G1: a single ASCII letter plus ':' or '|' at the
    /// front of file path text, where the bar becomes a colon
    /// only at the end or before '/', '\', '?' or '#' ("C|#"
    /// is "C:#" but "C|a" and "C||/m/" keep the bar).</summary>
    private static string NormalizeDrivePipe(string text)
    {
        // A leading slash belongs to the path, not the segment.
        var prefix = "";
        if (text.StartsWith('/')) { prefix = "/"; text = text[1..]; }
        if (text.Length >= 2 && text[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
            && text[1] is ':' or '|'
            && (text.Length == 2 || text[2] is '/' or '\\' or '?' or '#'))
            return prefix + text[0] + ":" + text[2..];
        return prefix + text;
    }

    /// <summary>G1: a drive where file authority parsing expects a
    /// host ("//C|/foo", "//d:"): the letter plus the normalized
    /// colon, with the rest of the section behind it. Null when
    /// the section is a genuine authority.</summary>
    private static (char letter, string rest)? DriveAuthorityPrefix(string afterSlashes)
    {
        if (afterSlashes.Length >= 2
            && afterSlashes[0] is >= 'a' and <= 'z' or >= 'A' and <= 'Z'
            && afterSlashes[1] is ':' or '|'
            && (afterSlashes.Length == 2 || afterSlashes[2] is '/' or '?' or '#'))
            return (afterSlashes[0], afterSlashes[2..]);
        return null;
    }

    /// <summary>G1: an absolute file: URL. After fragment/query
    /// split and drive normalization: "//" takes an authority
    /// (empty, drive, or host — localhost empties, userinfo and
    /// ports fail); one slash is a bare path; anything else is a
    /// drive-or-path ("file:c:/x" is "/c:/x", "file:a" is "/a").
    /// </summary>
    private static UrlState? FileAbsolute(string input, string scheme, string? baseHref)
    {
        var rest = input[(scheme.Length + 1)..];
        var (pathText, hasQuery, query, hasFrag, frag) = SplitFileRef(rest);
        string? host;
        string? user = null;
        string? pass = null;
        int? port = null;
        string path;
        if (pathText.StartsWith("//"))
        {
            // A drive where the host goes ("file://C|/" is
            // hostless with path "/C:/").
            if (DriveAuthorityPrefix(pathText[2..]) is { } drive)
            {
                host = "";
                var (dpath, dhasQuery, dquery, dhasFrag, dfrag) = SplitFileRef(drive.rest);
                path = "/" + drive.letter + ":" + dpath;
                hasQuery = dhasQuery;
                query = dquery;
                hasFrag = dhasFrag;
                frag = dfrag;
            }
            else
            {
                var auth = SplitAuthority(scheme, pathText[2..]);
                if (auth is null) return null;
                if (auth.Value.user.Length > 0 || auth.Value.pass.Length > 0 || auth.Value.port is not null)
                    return null;
                host = auth.Value.host;
                if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) host = "";
                path = pathText[(2 + AuthorityLength(pathText[2..]))..];
            }
        }
        else if (pathText.StartsWith('/'))
        {
            host = "";
            path = pathText;
        }
        else
        {
            host = "";
            path = pathText.Length == 0 ? "" : "/" + pathText;
        }
        return FinishFileState(scheme, baseHref, host, user, pass, port, ShortenPath(EncodePath(path), fileDrive: true),
            hasQuery, EncodeQuery(query, special: true), hasFrag, frag);
    }

    /// <summary>G1: resolution against a file: base. '#' and '?'
    /// inherit, "//" takes a file authority (drive hosts become
    /// paths, localhost empties), '/' replaces the path keeping
    /// the base host, anything else merges with the base
    /// directory — except a bare drive, which resets to the root
    /// ("C|" against "file://host/D:/..." is "file://host/C:").
    /// A base drive persists across non-drive replacements ("/"
    /// against "file:///C:/a/b" is "file:///C:/").</summary>
    private static UrlState? ResolveFile(string input, UrlState baseState)
    {
        input = NormalizeSlashes(input, null);
        if (input.StartsWith('#'))
        {
            var copy = CopyState(baseState);
            copy.Fragment = EncodeFragment(input[1..]);
            return copy;
        }
        if (input.StartsWith('?'))
        {
            var copy = CopyState(baseState);
            var (query, hasFrag, frag) = SplitQueryRef(input[1..], special: true);
            copy.QueryPresent = true;
            copy.Params = MakeParams(copy, true, query);
            copy.Fragment = hasFrag ? EncodeFragment(frag) : null;
            return copy;
        }
        if (input.StartsWith("//"))
        {
            // A drive where the host goes ("//C|/foo" is hostless
            // with path "/C:/foo", "//d:" is hostless "/d:").
            if (DriveAuthorityPrefix(input[2..]) is { } drive)
            {
                var (dpath, dhasQuery, dquery, dhasFrag, dfrag) = SplitFileRef(drive.rest);
                return FinishFileState(baseState.Scheme, null, "", null, null, null,
                    ShortenPath(EncodePath("/" + drive.letter + ":" + dpath), fileDrive: true),
                    dhasQuery, EncodeQuery(dquery, special: true), dhasFrag, dfrag);
            }
            var auth = SplitAuthority(baseState.Scheme, input[2..]);
            if (auth is null) return null;
            if (auth.Value.user.Length > 0 || auth.Value.pass.Length > 0 || auth.Value.port is not null)
                return null;
            var host = auth.Value.host;
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) host = "";
            var after = SplitFileRef(input[(2 + AuthorityLength(input[2..]))..]);
            return FinishFileState(baseState.Scheme, null, host, null, null, null,
                ShortenPath(EncodePath(PrependDrive(after.path, baseState)), fileDrive: true),
                after.hasQuery, EncodeQuery(after.query, special: true), after.hasFrag, after.frag);
        }
        if (input.StartsWith('/'))
        {
            var after = SplitFileRef(input);
            return FinishFileState(baseState.Scheme, null, baseState.Host, baseState.Username, baseState.Password, baseState.Port,
                ShortenPath(EncodePath(PrependDrive(after.path, baseState)), fileDrive: true),
                after.hasQuery, EncodeQuery(after.query, special: true), after.hasFrag, after.frag);
        }
        {
            var after = SplitFileRef(input);
            var norm = NormalizeDrivePipe(after.path);
            string path;
            if (IsDriveSeg(norm) || (norm.Length > 2 && norm[2] == '/' && IsDriveSeg(norm[..2])))
                path = "/" + norm;
            else
            {
                var slash = baseState.Path.LastIndexOf('/');
                var merged = (slash < 0 ? "" : baseState.Path[..(slash + 1)]) + norm;
                path = PrependDrive(merged, baseState);
            }
            return FinishFileState(baseState.Scheme, null, baseState.Host, baseState.Username, baseState.Password, baseState.Port,
                ShortenPath(EncodePath(path), fileDrive: true),
                after.hasQuery, EncodeQuery(after.query, special: true), after.hasFrag, after.frag);
        }
    }

    /// <summary>G1: split file path text into the drive-normalized
    /// path plus encoded query/fragment presence.</summary>
    private static (string path, bool hasQuery, string query, bool hasFrag, string frag) SplitFileRef(string text)
    {
        var h = text.IndexOf('#');
        var noFrag = h < 0 ? text : text[..h];
        var frag = h < 0 ? "" : text[(h + 1)..];
        var q = noFrag.IndexOf('?');
        string path;
        string query;
        bool hasQuery;
        if (q < 0) { path = noFrag; query = ""; hasQuery = false; }
        else { path = noFrag[..q]; query = noFrag[(q + 1)..]; hasQuery = true; }
        return (NormalizeDrivePipe(path), hasQuery, query, h >= 0, frag);
    }

    /// <summary>G1: a file: replacement path keeps the base drive
    /// when it names none ("/" against "file:///C:/a/b" stays on
    /// "C:/"); absolute file inputs (no base) never prepend.</summary>
    private static string PrependDrive(string path, UrlState baseState)
    {
        // G1: a file: replacement keeps the base drive when it
        // names none ("/" against "file:///C:/a/b" stays on
        // "C:/"). A genuinely empty path stays empty (its query
        // or fragment refs inherit the whole base path anyway);
        // an already-driven or drive-less-base path passes
        // through.
        if (path.Length == 0) return path;
        if (!path.StartsWith('/')) path = "/" + path;
        var first = path[1..];
        var slash = first.IndexOf('/');
        var seg = slash < 0 ? first : first[..slash];
        if (IsDriveSeg(seg)) return path;
        var basePath = baseState.Path;
        if (!basePath.StartsWith('/')) return path;
        var baseFirst = basePath[1..];
        var baseSlash = baseFirst.IndexOf('/');
        var baseSeg = baseSlash < 0 ? baseFirst : baseFirst[..baseSlash];
        if (IsDriveSeg(baseSeg)) return "/" + baseSeg + path;
        return path;
    }

    /// <summary>G1: assemble a file: state, inheriting the base
    /// host for drive-form absolute inputs ("file:C:/" against
    /// "file://host/" keeps "host").</summary>
    private static UrlState FinishFileState(string scheme, string? baseHref, string? host,
        string? user, string? pass, int? port, string path,
        bool hasQuery, string query, bool hasFrag, string frag)
    {
        if (host is not null && host.Length == 0 && baseHref is not null
            && TryParse(baseHref, null) is { } fileBase
            && string.Equals(fileBase.Scheme, "file", StringComparison.OrdinalIgnoreCase)
            && path.Length > 0 && IsDriveSeg(path[1..].Split('/')[0]))
            host = fileBase.Host;
        var state = new UrlState
        {
            Scheme = scheme.ToLowerInvariant(),
            Username = user ?? "",
            Password = pass ?? "",
            Host = host,
            Port = port,
            Path = path,
            QueryPresent = hasQuery,
            Fragment = hasFrag ? EncodeFragment(frag) : null,
        };
        state.Params = MakeParams(state, hasQuery, query);
        return state;
    }

    /// <summary>G1: WHATWG authority decomposition shared by the
    /// special-scheme sanitizer and the non-special/file parsers:
    /// userinfo splits at the last '@' and encodes, the host
    /// decodes and canonicalizes (IDN, IPv4, dot hosts kept raw),
    /// the port must be numeric. Null when the authority fails.
    /// </summary>
    private static (string user, string pass, string host, int? port, bool dot)?
        SplitAuthority(string scheme, string rest)
    {
        var isFile = string.Equals(scheme, "file", StringComparison.OrdinalIgnoreCase);
        var isSpecial = IsSpecialScheme(scheme);
        var authority = rest[..AuthorityLength(rest)];
        var at = authority.LastIndexOf('@');
        var user = "";
        var pass = "";
        if (at >= 0)
        {
            if (isFile) return null;
            // G1: the user/password split is the first RAW colon
            // ("http://&a:foo(b]c@d:2/" keeps the colon in the
            // username); each side encodes separately so the
            // separator itself is never encoded.
            var rawInfo = authority[..at];
            var split = rawInfo.IndexOf(':');
            var rawUser = split < 0 ? rawInfo : rawInfo[..split];
            var rawPass = split < 0 ? "" : rawInfo[(split + 1)..];
            user = EncodeUserinfo(rawUser);
            pass = split < 0 ? "" : EncodeUserinfo(rawPass);
        }
        var hostPort = at < 0 ? authority : authority[(at + 1)..];
        string host;
        int? port = null;
        if (hostPort.StartsWith('['))
        {
            // Bracketed IPv6 must close, carry no zone, and parse
            // (compressed form sticks, so every path agrees:
            // "[0:0:...:1]" serializes "[::1]").
            var close = hostPort.IndexOf(']');
            if (close < 0 || hostPort.Contains('%')) return null;
            if (!System.Net.IPAddress.TryParse(hostPort[1..close], out var ip)
                || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
                return null;
            host = "[" + SerializeIpv6(ip) + "]";
            var after = hostPort[(close + 1)..];
            if (after.Length > 0)
            {
                if (!after.StartsWith(':')) return null;
                if (!ParsePort(after[1..], out var p)) return null;
                port = p;
            }
            if (isFile) return null;
            return (user, pass, host, port, false);
        }
        var colon = hostPort.IndexOf(':');
        var rawHost = colon < 0 ? hostPort : hostPort[..colon];
        if (colon >= 0)
        {
            if (hostPort.IndexOf(':', colon + 1) >= 0) return null;
            if (!ParsePort(hostPort[(colon + 1)..], out var p)) return null;
            port = p;
            if (isFile) return null;
        }
        else if (isFile && at >= 0) return null;
        if (rawHost is "." or "..") return (user, pass, rawHost, port, true);
        if (!isSpecial)
        {
            // Opaque hosts keep '%' (even bare); C0 and DEL
            // percent-encode, non-ASCII becomes UTF-8 — but a
            // SPACE fails the host outright (urltestdata
            // "sc://a b/" is failure:true, pinned by 362;
            // "http://a b/" likewise). Control-heavy hosts like
            // "sc://<C0s>!..." still parse with %01-style
            // encoding (a separate urltestdata entry).
            if (rawHost.Contains(' ')) return null;
            host = EncodeHost(rawHost);
        }
        else
        {
            var decoded = DecodePercentUtf8(rawHost);
            if (decoded is null) return null;
            foreach (var c in decoded)
                if (c <= ' ' || c == 0x7F || c is ':' or '/' or '?' or '#' or '@'
                    or '[' or '\\' or ']' or '^' or '|' or '<' or '>') return null;
            if (decoded is "." or "..") return (user, pass, decoded, port, true);
            if (WebIpv4Parser.LooksLikeIpv4(decoded))
            {
                if (!WebIpv4Parser.TryParse(decoded, out var ipv4)) return null;
                host = ipv4.ToString();
            }
            else
            {
                // Compatibility fold (a UTS46 slice): NFKC maps
                // the styled alphanumerics ("loC𝐀𝐋host" becomes
                // "localhost") and the fullwidth forms before IDN.
                // SOFT HYPHEN maps to nothing and folds first.
                decoded = decoded.Replace("\u00AD", "").Normalize(System.Text.NormalizationForm.FormKC);
                if (!HostCanonicalization.TryToAscii(decoded, out var ascii)) return null;
                if (!IsCleanHost(ascii)) return null;
                host = ascii;
            }
        }
        if (host.Length == 0 && (at >= 0 || hostPort.Contains(':') || (isSpecial && !isFile)))
        {
            // An empty host with userinfo, a port, or a special
            // (non-file) scheme never parses ("data://:443",
            // "http://?q"); file:/// stays valid.
            return null;
        }
        return (user, pass, host, port, false);
    }

    /// <summary>G1: the WHATWG forbidden host code points: C0,
    /// space, DEL and '#', '%', '/', ':', '&lt;', '&gt;', '?',
    /// '@', '[', '\', ']', '^', '|'. Everything else (including
    /// '!', '"', backtick, '{', '}', '_', '~') rides through.
    /// </summary>
    private static bool IsCleanHost(string host)
    {
        foreach (var c in host)
            if (c <= ' ' || c == 0x7F || c is '#' or '%' or '/' or ':' or '<' or '>' or '?'
                or '@' or '[' or '\\' or ']' or '^' or '|')
                return false;
        return true;
    }

    /// <summary>G1: a numeric port (empty means absent); overlong
    /// or out-of-range ports fail the URL.</summary>
    private static bool ParsePort(string text, out int? port)
    {
        port = null;
        if (text.Length == 0) return true;
        if (!text.All(char.IsAsciiDigit)) return false;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n > 65535) return false;
        port = n;
        return true;
    }

    /// <summary>G1: a directly constructed special-scheme state
    /// from sanitizer parts (dot hosts .NET would normalize away,
    /// clean hosts .NET still throws on); the post-authority text
    /// splits and encodes here, and the path dot-shortens.</summary>
    private static UrlState OwnSpecialState(string scheme,
        (string user, string pass, string host, int? port, bool dot) auth, string after)
    {
        var state = new UrlState
        {
            Scheme = scheme.ToLowerInvariant(),
            Username = auth.user,
            Password = auth.pass,
            Host = auth.host,
            Port = auth.port,
        };
        var hash = after.IndexOf('#');
        if (hash >= 0) { state.Fragment = EncodeFragment(after[(hash + 1)..]); after = after[..hash]; }
        var query = after.IndexOf('?');
        if (query >= 0)
        {
            state.QueryPresent = true;
            var raw = EncodeQuery(after[(query + 1)..], special: true);
            state.Params.RawQuery = raw;
            state.Params.ReplaceWith(raw);
            after = after[..query];
        }
        else if (after.Contains('#') && state.Fragment is null) state.Fragment = "";
        state.Path = ShortenPath(EncodePath(after));
        state.Params.Owner = state;
        return state;
    }

    /// <summary>G1: WHATWG userinfo percent-encode set (the path
    /// set plus '/', ':', ';', '=', '@', '[', '\', ']', '^',
    /// '|'): everything outside the raw set encodes, '%' rides
    /// through, non-ASCII becomes UTF-8.</summary>
    private static string EncodeUserinfo(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
                or '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ','
                or '-' or '.' or '_' or '~' or '%') sb.Append(c);
            else if (c < 0x80) sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>G1: the WHATWG path percent-encode set (the query
    /// set plus '?', '^', backtick, '{', '}'): specials outside
    /// it ('|', '[', backslash, ']' and quotes) stay raw, '%'
    /// rides through. (A bare ';' also stays raw: the one
    /// corpus entry encoding it has no uniform rule behind it
    /// and is recorded as a known anomaly in the G1 report.)
    /// </summary>
    private static string EncodePath(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c <= ' ' || c == 0x7F || c is '"' or '<' or '>' or '^' or '`' or '{' or '}')
                sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else if (c < 0x80) sb.Append(c);
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>G1: the WHATWG query set (C0, space, '"', '#',
    /// '&lt;', '&gt;'), plus '\'' for the special schemes
    /// (urltestdata "wss://host/dir/?...'" vs "foo://..." twins,
    /// where ';' stays raw in both): '%' rides through,
    /// non-ASCII is UTF-8.</summary>
    private static string EncodeQuery(string text, bool special)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c <= ' ' || c == 0x7F || c is '"' or '<' or '>'
                || (special && c is '\''))
                sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else if (c < 0x80) sb.Append(c);
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>G1: the WHATWG fragment set (C0, space, '"',
    /// '&lt;', '&gt;', backtick): the backslash, '\'' and ';'
    /// stay raw (no corpus fragment encodes ';'), '%' rides
    /// through, non-ASCII is UTF-8.</summary>
    private static string EncodeFragment(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c <= ' ' || c == 0x7F || c is '"' or '<' or '>' or '`')
                sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else if (c < 0x80) sb.Append(c);
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>G1: host encoder for opaque (non-special) hosts:
    /// non-ASCII becomes UTF-8, everything else (including a
    /// bare '%') stays raw. C0/space/DEL never reach it (the
    /// caller fails the host first).</summary>
    private static string EncodeHost(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c <= ' ' || c == 0x7F)
                sb.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else if (c < 0x80) sb.Append(c);
            else foreach (var b in Encoding.UTF8.GetBytes([c])) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>G1: percent-decoding to a UTF-8 string for special
    /// hosts (so %e2%98%83 becomes the snowman before IDN);
    /// null on a malformed escape. Literal runs encode as whole
    /// strings so astral characters survive as pairs (encoding
    /// lone surrogates one by one yields U+FFFD mush).</summary>
    private static string? DecodePercentUtf8(string text)
    {
        var bytes = new List<byte>(text.Length);
        var run = new StringBuilder();
        void FlushRun()
        {
            if (run.Length == 0) return;
            foreach (var b in Encoding.UTF8.GetBytes(run.ToString())) bytes.Add(b);
            run.Clear();
        }
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '%')
            {
                if (i + 2 >= text.Length || !IsHex(text[i + 1]) || !IsHex(text[i + 2])) return null;
                FlushRun();
                bytes.Add((byte)(HexVal(text[i + 1]) * 16 + HexVal(text[i + 2])));
                i += 2;
            }
            else if (text[i] < 0x80) { FlushRun(); bytes.Add((byte)text[i]); }
            else run.Append(text[i]);
        }
        FlushRun();
        try { return new UTF8Encoding(false, true).GetString([.. bytes]); }
        catch (DecoderFallbackException) { return null; }
    }

    /// <summary>WHATWG IPv6 address serializer (F1): eight
    /// lowercase hex pieces, the longest zero run (two or more,
    /// first wins) compressed to "::". Never the dotted-quad tail
    /// System.Net renders for a zero high prefix.</summary>
    private static string SerializeIpv6(System.Net.IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        if (bytes.Length != 16) return ip.ToString();
        var pieces = new int[8];
        for (var i = 0; i < 8; i++) pieces[i] = (bytes[2 * i] << 8) | bytes[2 * i + 1];
        var bestStart = -1;
        var bestLen = 0;
        for (var i = 0; i < 8;)
        {
            if (pieces[i] != 0) { i++; continue; }
            var j = i;
            while (j < 8 && pieces[j] == 0) j++;
            if (j - i > bestLen) { bestLen = j - i; bestStart = i; }
            i = j;
        }
        var sb = new StringBuilder();
        var k = 0;
        var first = true;
        while (k < 8)
        {
            if (k == bestStart && bestLen >= 2)
            {
                sb.Append("::");
                k += bestLen;
                first = true;
                continue;
            }
            if (!first) sb.Append(':');
            sb.Append(pieces[k].ToString("x", CultureInfo.InvariantCulture));
            first = false;
            k++;
        }
        return sb.ToString();
    }

    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
    private static int HexVal(char c) => c switch { >= '0' and <= '9' => c - '0', >= 'a' and <= 'f' => c - 'a' + 10, _ => c - 'A' + 10 };

    private static void ReadQueryAndFragment(Uri uri, string originalInput, UrlState state)
    {
        // G1: the query, fragment and (for absolute inputs) path
        // recompute from the raw input text (.NET decodes "%41"
        // to "A", escapes a raw backslash to "%5C" and escapes a
        // bare "%", while the URL Standard keeps all three). The
        // input text at this point is verbatim in every section
        // (every rewrite above preserves them); inherited sections
        // only arrive with no '?'/'#' in the text, where .NET's
        // answer stands. The blob path stays verbatim (its text
        // is an inner URL, not a path).
        var schemeAt = originalInput.IndexOf("://", StringComparison.Ordinal);
        if (schemeAt >= 0 && state.Scheme != "blob")
        {
            var restAbs = originalInput[(schemeAt + 3)..];
            var pathEndAbs = restAbs.IndexOfAny(['?', '#']);
            var authEndAbs = restAbs.IndexOf('/');
            state.Path = (authEndAbs >= 0 && (pathEndAbs < 0 || authEndAbs < pathEndAbs))
                ? ShortenPath(EncodePath(pathEndAbs < 0 ? restAbs[authEndAbs..] : restAbs[authEndAbs..pathEndAbs]))
                : "";
        }
        var hashAt = originalInput.IndexOf('#');
        var qAt = originalInput.IndexOf('?');
        if (qAt >= 0 && (hashAt < 0 || qAt < hashAt))
        {
            state.QueryPresent = true;
            var rawQ = hashAt < 0 ? originalInput[(qAt + 1)..] : originalInput[(qAt + 1)..hashAt];
            var encQ = EncodeQuery(rawQ, IsSpecialScheme(state.Scheme));
            state.Params.RawQuery = encQ;
            state.Params.ReplaceWith(encQ);
        }
        else if (uri.Query.Length > 0)
        {
            state.QueryPresent = true;
            state.Params.RawQuery = uri.Query[1..];
            state.Params.ReplaceWith(uri.Query[1..]);
        }
        if (hashAt >= 0) state.Fragment = EncodeFragment(originalInput[(hashAt + 1)..]);
        else state.Fragment = null;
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
        Params.RawQuery = parsed.Params.RawQuery;
        Fragment = parsed.Fragment;
        return true;
    }
}

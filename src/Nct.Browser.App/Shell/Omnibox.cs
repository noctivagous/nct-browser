using System.Net;
using System.Text.RegularExpressions;

namespace Nct.Browser.App.Shell;

internal enum OmniboxAction { Navigate, Search }
internal enum OmniboxScope { Web, Bookmarks, Site }

/// <summary>Address display parts: the registrable domain renders at
/// full strength, everything else is dimmed.</summary>
internal sealed record OmniboxUrlParts(string Prefix, string Domain, string Suffix);
internal sealed record OmniboxPrefix(OmniboxScope Scope, string? Host, string Query);
internal sealed record OmniboxDecision(OmniboxAction Action, Uri? Target, bool SuggestSearch = false, OmniboxScope Scope = OmniboxScope.Web, string? ScopeHost = null);

/// <summary>Deterministic URL-or-search classification, using IANA's TLD list.</summary>
internal sealed class Omnibox
{
    private static readonly Regex Scheme = new(@"^[A-Za-z][A-Za-z0-9+.-]*:", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Tlds = LoadTlds();
    private readonly Func<string, Task<bool>> knownHost;
    private BrowserSettings settings;

    public Omnibox(BrowserSettings settings, Func<string, Task<bool>> knownHost)
    {
        this.settings = settings;
        this.knownHost = knownHost;
    }

    public void UpdateSettings(BrowserSettings value)
    {
        if (!SettingsStore.IsValid(value)) throw new ArgumentException("Invalid browser settings.", nameof(value));
        settings = value;
    }

    private static HashSet<string> LoadTlds()
    {
        // Snapshot of https://data.iana.org/TLD/tlds-alpha-by-domain.txt;
        // its first line records the upstream version and update time.
        using var stream = typeof(Omnibox).Assembly.GetManifestResourceStream("Nct.Browser.App.iana-tlds.txt")
            ?? throw new InvalidOperationException("IANA TLD list is missing.");
        using var reader = new StreamReader(stream);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#') result.Add(line.Trim());
        return result;
    }

    /// <summary>Splits an address into dimmed prefix, full-strength
    /// registrable domain, and dimmed suffix. Non-URL input renders
    /// whole. The registrable domain is the last two host labels,
    /// or three when the middle label looks like a second-level
    /// suffix (co.uk, com.au); without a public-suffix list this is
    /// a heuristic, and it errs toward a longer domain.</summary>
    public static OmniboxUrlParts SplitDisplayDomain(string input)
    {
        var text = (input ?? "").Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            return new("", text, "");
        var host = uri.IdnHost.TrimEnd('.');
        var labels = host.Split('.');
        var domainLabels = 2;
        if (labels.Length > 2 && labels[^2].Length <= 3) domainLabels = 3;
        domainLabels = Math.Min(domainLabels, labels.Length);
        var sub = labels.Length > domainLabels ? string.Join('.', labels[..^domainLabels]) + "." : "";
        var hostAt = text.IndexOf(host, StringComparison.OrdinalIgnoreCase);
        if (hostAt < 0 || hostAt + host.Length > text.Length) return new("", text, "");
        var hostText = text.Substring(hostAt, host.Length);
        var textLabels = hostText.Split('.');
        var domain = textLabels.Length >= domainLabels ? string.Join('.', textLabels[^domainLabels..]) : hostText;
        var prefix = text[..hostAt] + sub;
        var suffix = text[(prefix.Length + domain.Length)..];
        return new(prefix, domain, suffix);
    }

    /// <summary>Splits a leading bm: or site: prefix from the typed input.</summary>
    public static OmniboxPrefix ParsePrefix(string input)
    {
        var text = input.Trim();
        if (text.StartsWith("bm:", StringComparison.OrdinalIgnoreCase))
            return new(OmniboxScope.Bookmarks, null, text["bm:".Length..].TrimStart());
        if (text.StartsWith("site:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = text["site:".Length..].TrimStart();
            var end = rest.IndexOfAny([' ', '\t']);
            var host = end < 0 ? rest : rest[..end];
            if (host.Length == 0 || host.Contains('/') || host.Contains(':')) return new(OmniboxScope.Site, null, rest);
            return new(OmniboxScope.Site, host, end < 0 ? "" : rest[(end + 1)..].TrimStart());
        }
        return new(OmniboxScope.Web, null, text);
    }

    public async Task<OmniboxDecision> ClassifyAsync(string input)
    {
        var text = input.Trim();
        if (text.Length == 0) throw new ArgumentException("Input must not be empty.", nameof(input));
        var prefix = ParsePrefix(text);
        if (prefix.Scope != OmniboxScope.Web)
        {
            var scopedQuery = prefix.Scope == OmniboxScope.Site && prefix.Host is not null
                ? $"site:{prefix.Host} {prefix.Query}".TrimEnd()
                : prefix.Query;
            var scopedTemplate = SettingsStore.IsValid(settings) ? settings.SearchUrlTemplate : new BrowserSettings().SearchUrlTemplate;
            var scopedTarget = scopedQuery.Length == 0 ? null
                : new Uri(scopedTemplate.Replace("{query}", Uri.EscapeDataString(scopedQuery), StringComparison.Ordinal));
            return new(OmniboxAction.Search, scopedTarget, false, prefix.Scope, prefix.Host);
        }
        var hasWhitespace = text.Any(char.IsWhiteSpace);
        var candidate = !hasWhitespace && Uri.TryCreate("https://" + text, UriKind.Absolute, out var parsed) ? parsed : null;
        var host = candidate?.IdnHost.TrimEnd('.');
        var hasKnownHost = host is not null && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(host.Trim('[', ']'), out _) || (host.Contains('.') && Tlds.Contains(host[(host.LastIndexOf('.') + 1)..])));
        // A host with a port can look like an absolute URI with a scheme.
        if (hasKnownHost && !text.Contains("://", StringComparison.Ordinal)) return new(OmniboxAction.Navigate, candidate);
        if (Scheme.IsMatch(text) && !text.StartsWith("site:", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("bm:", StringComparison.OrdinalIgnoreCase))
            return new(OmniboxAction.Navigate, Uri.TryCreate(text, UriKind.Absolute, out var absolute) ? absolute : null);
        if (!hasWhitespace && candidate is not null && !text.Contains('/') && !text.Contains(':') && await knownHost(host!))
            return new(OmniboxAction.Navigate, candidate, true);
        var template = SettingsStore.IsValid(settings) ? settings.SearchUrlTemplate : new BrowserSettings().SearchUrlTemplate;
        return new(OmniboxAction.Search, new Uri(template.Replace("{query}", Uri.EscapeDataString(text), StringComparison.Ordinal)));
    }
}

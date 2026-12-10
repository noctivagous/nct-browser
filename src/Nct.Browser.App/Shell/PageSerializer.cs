using Nct.Layout.Browser;
using Node = Nct.Layout.Browser.BrowserDocument.Node;

namespace Nct.Browser.App.Shell;

/// <summary>Serializes the live document back to HTML and collects the
/// subresources a saved copy needs. The serializer never mutates the
/// document: URL rewrites are applied to the output only.</summary>
internal static class PageSerializer
{
    private static readonly HashSet<string> VoidElements = new(StringComparer.OrdinalIgnoreCase)
        { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr" };
    private static readonly HashSet<string> RawTextElements = new(StringComparer.OrdinalIgnoreCase) { "script", "style" };

    public static string Serialize(Node root, Uri baseUri, IReadOnlyDictionary<string, string>? rewrites = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(baseUri);
        var html = new System.Text.StringBuilder();
        if (root.Kind == BrowserNodeKind.Document) html.Append("<!DOCTYPE html>\n");
        baseUri = DocumentBase(root, baseUri);
        var scope = root.Kind == BrowserNodeKind.Document ? root.Children : new[] { root };
        foreach (var child in scope) AppendNode(html, child, baseUri, rewrites, raw: false);
        return html.ToString();
    }

    /// <summary>Absolute HTTP(S) subresource URLs in document order, deduplicated.</summary>
    public static IReadOnlyList<string> CollectResourceUrls(Node root, Uri baseUri)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(baseUri);
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var effectiveBase = DocumentBase(root, baseUri);
        void Walk(Node node)
        {
            if (node.Kind == BrowserNodeKind.Element)
            {
                if (node.Name is not null)
                    foreach (var attribute in CandidateAttributes(node))
                        if (Resolve(effectiveBase, attribute) is { } absolute && seen.Add(absolute)) urls.Add(absolute);
                foreach (var child in node.Children) Walk(child);
            }
            else if (node.Kind == BrowserNodeKind.Document)
            {
                foreach (var child in node.Children) Walk(child);
            }
        }
        Walk(root);
        return urls;
    }

    private static IEnumerable<string> CandidateAttributes(Node element)
    {
        var name = element.Name!;
        if (name.Equals("img", StringComparison.OrdinalIgnoreCase) && element.GetAttribute("src") is { Length: > 0 } src) yield return src;
        else if (name.Equals("script", StringComparison.OrdinalIgnoreCase) && element.GetAttribute("src") is { Length: > 0 } script) yield return script;
        else if (name.Equals("link", StringComparison.OrdinalIgnoreCase) && element.GetAttribute("href") is { Length: > 0 } href &&
            (element.GetAttribute("rel") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(part => part.Equals("stylesheet", StringComparison.OrdinalIgnoreCase) || part.Equals("icon", StringComparison.OrdinalIgnoreCase))) yield return href;
        else if ((name.Equals("video", StringComparison.OrdinalIgnoreCase) || name.Equals("audio", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("source", StringComparison.OrdinalIgnoreCase)) && element.GetAttribute("src") is { Length: > 0 } media) yield return media;
    }

    private static string? Resolve(Uri baseUri, string value)
    {
        if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || value.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) return null;
        return Uri.TryCreate(baseUri, value, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps) ? absolute.AbsoluteUri : null;
    }

    /// <summary>First usable base href in document order, else the page URL.</summary>
    internal static Uri DocumentBase(Node root, Uri pageUri)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(pageUri);
        var pending = new Stack<Node>();
        pending.Push(root);
        while (pending.TryPop(out var node))
        {
            if (node.Kind == BrowserNodeKind.Element && node.Name?.Equals("base", StringComparison.OrdinalIgnoreCase) == true &&
                node.GetAttribute("href") is { Length: > 0 } href && Uri.TryCreate(pageUri, href, out var resolved)) return resolved;
            foreach (var child in node.Children.Reverse()) pending.Push(child);
        }
        return pageUri;
    }

    private static void AppendNode(System.Text.StringBuilder html, Node node, Uri baseUri, IReadOnlyDictionary<string, string>? rewrites, bool raw)
    {
        switch (node.Kind)
        {
            case BrowserNodeKind.Text:
                html.Append(raw ? node.Text : EscapeText(node.Text));
                break;
            case BrowserNodeKind.Comment:
                html.Append("<!--").Append(node.Text.Replace("--", "- -")).Append("-->");
                break;
            case BrowserNodeKind.Document:
                foreach (var child in node.Children) AppendNode(html, child, baseUri, rewrites, raw: false);
                break;
            case BrowserNodeKind.Element when node.Name is { } name:
            {
                html.Append('<').Append(name);
                foreach (var (key, value) in node.Attributes)
                {
                    html.Append(' ').Append(key).Append("=\"").Append(EscapeAttribute(RewriteAttribute(node, key, value, baseUri, rewrites))).Append('"');
                }
                if (VoidElements.Contains(name)) { html.Append('>'); break; }
                html.Append('>');
                var childRaw = RawTextElements.Contains(name);
                foreach (var child in node.Children) AppendNode(html, child, baseUri, rewrites, childRaw);
                html.Append("</").Append(name).Append('>');
                break;
            }
        }
    }

    private static string RewriteAttribute(Node element, string key, string value, Uri rewriteBase, IReadOnlyDictionary<string, string>? rewrites)
    {
        if (rewrites is null || rewrites.Count == 0) return value;
        var name = element.Name!;
        var candidate = (name.Equals("img", StringComparison.OrdinalIgnoreCase) && key.Equals("src", StringComparison.Ordinal)) ||
            (name.Equals("script", StringComparison.OrdinalIgnoreCase) && key.Equals("src", StringComparison.Ordinal)) ||
            (name.Equals("link", StringComparison.OrdinalIgnoreCase) && key.Equals("href", StringComparison.Ordinal)) ||
            ((name.Equals("video", StringComparison.OrdinalIgnoreCase) || name.Equals("audio", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("source", StringComparison.OrdinalIgnoreCase)) && key.Equals("src", StringComparison.Ordinal))
            ? Resolve(rewriteBase, value) : null;
        return candidate is not null && rewrites.TryGetValue(candidate, out var replacement) ? replacement : value;
    }

    private static string EscapeText(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string EscapeAttribute(string value) => value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");
}

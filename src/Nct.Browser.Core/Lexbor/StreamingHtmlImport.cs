using Nct.Layout.Browser;

namespace Nct.Browser.Core.Lexbor;

/// <summary>Streaming production import (Stage 4 Step 3). Decodes once,
/// feeds the native chunk session in boundary-preserving segments, and
/// builds the final managed document from the end-of-input snapshot
/// through the same HtmlImport mapping as the one-shot path. Unit 2
/// scope: script boundaries are recorded and drained without executing
/// scripts mid-import, so script timing is exactly today's post-import
/// pass and the final document must equal the one-shot result. (Unit 3
/// adds per-boundary execution, document.write, and prefix
/// presentation on top of this driver.)</summary>
public static class StreamingHtmlImport
{
    private const string HtmlNamespace = "http://www.w3.org/1999/xhtml";
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string MathMlNamespace = "http://www.w3.org/1998/Math/MathML";

    /// <summary>True when the streaming path can run: same native
    /// library as the one-shot parser, plus no diagnostic override.
    /// </summary>
    public static bool IsAvailable =>
        LexborStreamingParser.IsAvailable
        && Environment.GetEnvironmentVariable("NCT_ONE_SHOT_IMPORT") != "1";

    /// <summary>Production import entry: streams only when the session
    /// parser offers the streaming capability (the Lexbor production
    /// parser); test parsers keep their one-shot path untouched. The
    /// probe keeps the one-shot path so its scoping measurements stay
    /// comparable.</summary>
    public static HtmlImportResult Parse(IHtmlByteParser parser, ReadOnlyMemory<byte> bytes, string? encodingOverride = null)
    {
        ArgumentNullException.ThrowIfNull(parser);
        if (IsAvailable && !Debug.ImportProbe.Enabled && parser is IStreamingHtmlParser streaming)
            return HtmlImport.ImportParsed(streaming.ParseStreaming(bytes, encodingOverride));
        return HtmlImport.Parse(parser, bytes, encodingOverride);
    }

    internal static ParsedHtml ToParsedHtml(List<LexborStreamingParser.SnapshotNode> nodes, int compat)
    {
        var byId = new Dictionary<ulong, LexborStreamingParser.SnapshotNode>();
        var children = new Dictionary<ulong, List<ulong>>();
        foreach (var n in nodes)
        {
            byId[n.Id] = n;
            if (!children.TryGetValue(n.Parent, out var list)) children[n.Parent] = list = [];
            list.Add(n.Id);
        }
        // The root (#document, parent 0) anchors the top-level nodes.
        List<ImportedHtmlNode> BuildChildren(ulong parent)
        {
            var result = new List<ImportedHtmlNode>();
            if (!children.TryGetValue(parent, out var kids)) return result;
            foreach (var id in kids)
            {
                var built = Build(byId[id]);
                if (built is not null) result.Add(built);
            }
            return result;
        }
        ImportedHtmlNode? Build(LexborStreamingParser.SnapshotNode n)
        {
            switch (n.Kind)
            {
                case 0:
                    return null;
                case 1:
                case 2:
                {
                    bool template = n.Kind == 2;
                    List<ImportedHtmlNode> kids;
                    if (template)
                    {
                        // Template children live in the kind-11 content
                        // fragment, mirroring ImportSubtree's routing.
                        kids = [];
                        if (children.TryGetValue(n.Id, out var direct))
                            foreach (var contentId in direct)
                                if (byId[contentId].Kind == 11 && children.TryGetValue(contentId, out var contentKids))
                                    foreach (var contentChild in contentKids)
                                    {
                                        var built = Build(byId[contentChild]);
                                        if (built is not null) kids.Add(built);
                                    }
                    }
                    else kids = BuildChildren(n.Id);
                    string name = n.Ns == 1 ? n.Name.ToLowerInvariant() : n.Name;
                    string? ns = n.Ns switch { 1 => HtmlNamespace, 2 => SvgNamespace, 3 => MathMlNamespace, _ => null };
                    var attrs = n.Attrs.Select(a => new ImportedHtmlAttribute(a.Name, a.Value)).ToList();
                    return new ImportedHtmlNode(template ? ImportedHtmlKind.Template : ImportedHtmlKind.Element, name, ns, "", attrs, kids);
                }
                case 3:
                    return new ImportedHtmlNode(ImportedHtmlKind.Text, Text: n.Text);
                case 4:
                    return new ImportedHtmlNode(ImportedHtmlKind.Comment, Text: n.Text);
                case 5:
                    return new ImportedHtmlNode(ImportedHtmlKind.Doctype);
                default:
                    return null;
            }
        }
        ulong root = nodes.Count == 0 ? 0 : nodes.First(n => n.Parent == 0).Id;
        var top = children.TryGetValue(root, out var topKids)
            ? topKids.Select(id => Build(byId[id])).Where(n => n is not null).Select(n => n!).ToList()
            : [];
        var mode = compat switch { 1 => HtmlCompatMode.Quirks, 2 => HtmlCompatMode.LimitedQuirks, _ => HtmlCompatMode.NoQuirks };
        return new ParsedHtml(top, [], mode);
    }
}

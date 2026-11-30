using System.Text;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;

namespace Nct.Browser.App;

/// <summary>
/// Collectors that turn the live page view's state into readable text. The
/// debug window and the debug HTTP server share these, so both faces always
/// agree. As new subsystems land in the browser, their state joins here —
/// the debug system grows with the browser.
/// </summary>
public static class DebugInfo
{
    public static string StateText(BrowserPageView? view)
    {
        var b = new StringBuilder();
        b.AppendLine($"url: {view?.CurrentUri?.ToString() ?? "(none)"}");
        b.AppendLine($"status: {DebugBridge.Current.StatusText}");
        b.AppendLine($"lexbor available: {LexborHtmlParser.IsAvailable}");
        b.AppendLine($"javascriptcore available: {JavaScriptCoreEngine.IsAvailable}");
        b.AppendLine($"debug log file: {BrowserDebugLog.FilePath}");
        b.AppendLine($"debug server: http://127.0.0.1:8797/");
        if (DebugBridge.Current.SurfaceSize is { } surface) b.AppendLine($"paint surface (device px): {surface()}");
        if (view is null) { b.AppendLine("no page view yet"); return b.ToString(); }
        var document = view.Document;
        b.AppendLine($"document: {(document is null ? "(none)" : $"version {document.Version}, structural {document.StructuralVersion}, journal base {document.JournalBaseVersion}")}");
        b.AppendLine($"last viewport: {view.LastViewportWidth} x {view.LastViewportHeight}");
        b.AppendLine($"layout: {(view.Layout is null ? "(none)" : $"{view.Layout.Fragments.Count} fragments, content height {view.Layout.ContentHeight:F1}")}");
        b.AppendLine($"author sheets: {view.AuthorSheetCount}, images: {view.ImageCount}, svgs: {view.SvgCount}");
        b.AppendLine($"page context generation: {view.CurrentGeneration}, layout snapshot: {view.LayoutSnapshotInfo}");
        if (view.LastNavigationError is { } navError) b.AppendLine($"last navigation error: {navError}");
        return b.ToString();
    }

    public static string DomDump(BrowserPageView? view)
    {
        if (view?.Document is not { } document) return "(no document)";
        var b = new StringBuilder();
        DumpNode(document.DocumentNode, 0, b);
        return b.ToString();
    }

    private static void DumpNode(BrowserDocument.Node node, int depth, StringBuilder b)
    {
        var pad = new string(' ', depth * 2);
        switch (node.Kind)
        {
            case BrowserNodeKind.Document:
                b.AppendLine($"{pad}#document [{node.Id}]");
                break;
            case BrowserNodeKind.Element:
                var attrs = new StringBuilder();
                foreach (var name in new[] { "id", "class", "href", "src", "rel", "style", "lang", "dir" })
                    if (node.GetAttribute(name) is { } value) attrs.Append($" {name}=\"{value}\"");
                b.AppendLine($"{pad}<{node.Name}{attrs}> [{node.Id}]{(node.IsConnected ? "" : " (detached)")}");
                break;
            case BrowserNodeKind.Text:
                var text = node.Text.Replace("\n", "\\n");
                b.AppendLine($"{pad}\"{(text.Length > 80 ? text[..80] + "…" : text)}\" [{node.Id}]");
                break;
            default:
                b.AppendLine($"{pad}<!-- {node.Text} --> [{node.Id}]");
                break;
        }
        foreach (var child in node.Children) DumpNode(child, depth + 1, b);
    }

    public static string FragmentDump(BrowserPageView? view)
    {
        if (view?.Layout is not { } layout) return "(no layout)";
        var b = new StringBuilder();
        b.AppendLine($"{layout.Fragments.Count} fragments, content height {layout.ContentHeight:F1}");
        foreach (var f in layout.Fragments)
            b.AppendLine($"box={f.BoxId} node={f.SourceNodeId ?? "-"} border=({f.BorderBox.X:F0},{f.BorderBox.Y:F0},{f.BorderBox.Width:F0}x{f.BorderBox.Height:F0}) content=({f.ContentBox.X:F0},{f.ContentBox.Y:F0},{f.ContentBox.Width:F0}x{f.ContentBox.Height:F0})" +
                (f.Text is null ? "" : $" text=\"{(f.Text.Length > 40 ? f.Text[..40] + "…" : f.Text)}\" font={f.FontSize:F0} color={f.Color ?? "-"}"));
        return b.ToString();
    }

    public static string StylesDump(BrowserPageView? view)
    {
        if (view?.Styles is not { } styles) return "(no computed styles)";
        if (view.Document is not { } document) return "(no document)";
        var b = new StringBuilder();
        var shown = 0;
        foreach (var node in document.Descendants(document.DocumentNode))
        {
            if (node.Kind != BrowserNodeKind.Element) continue;
            if (!styles.TryGetValue(node.Id, out var style) || style.Values.Count == 0) continue;
            b.AppendLine($"<{node.Name}> [{node.Id}]: " + string.Join("; ", style.Values.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}")));
            if (++shown >= 60) { b.AppendLine("… (truncated at 60 elements)"); break; }
        }
        return shown == 0 ? "(no element has computed values)" : b.ToString();
    }

    public static string DiagnosticsText(BrowserPageView? view)
    {
        var b = new StringBuilder();
        b.AppendLine("— stylesheet —");
        if (view is not null) foreach (var d in view.StyleDiagnostics) b.AppendLine(d);
        b.AppendLine("— images —");
        if (view is not null) foreach (var d in view.ImageDiagnostics) b.AppendLine(d);
        b.AppendLine("— scripts (last run) —");
        if (view is not null) foreach (var d2 in view.ScriptDiagnostics) b.AppendLine(d2);
        b.AppendLine("— layout —");
        if (view?.Layout is not null) foreach (var d in view.Layout.Diagnostics) b.AppendLine(d);
        b.AppendLine("— import + navigation (from the log) —");
        foreach (var line in BrowserDebugLog.Tail(400))
            if (line.Contains("[import]") || line.Contains("[nav]")) b.AppendLine(line);
        return b.ToString();
    }

    public static string LogText() => string.Join(Environment.NewLine, BrowserDebugLog.Tail(400));
}

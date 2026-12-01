using System.Text;
using System.Text.Json;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;
using Nct.Layout;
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
        b.AppendLine($"bidi (ICU ubidi): {Nct.Browser.Core.Bidi.IcuBidiResolver.IsAvailable}");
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
            b.AppendLine($"box={f.BoxId} node={f.SourceNodeId ?? "-"} border=({f.BorderBox.X:F2},{f.BorderBox.Y:F2},{f.BorderBox.Width:F2}x{f.BorderBox.Height:F2}) content=({f.ContentBox.X:F2},{f.ContentBox.Y:F2},{f.ContentBox.Width:F2}x{f.ContentBox.Height:F2})" +
                (f.Text is null ? "" : $" text=\"{(f.Text.Length > 40 ? f.Text[..40] + "…" : f.Text)}\" font={f.FontSize:F2} face={f.FontFamily ?? "-"} color={f.Color ?? "-"}"));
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

    /// <summary>
    /// Line-level layout data as JSON, for the text-measurement comparison
    /// tool (tools/compare/linediff.py). Per text block: the DOM path, the
    /// content width the lines were broken against, the block's typography
    /// as computed, and per line the bounds, baseline, available interval
    /// and word fragments — each fragment with its placed width, the width
    /// of the word alone, the trailing-space advance the layout accounted
    /// for it, and the typeface the face resolution actually selected.
    /// </summary>
    /// <summary>The page's form controls as the control host contract
    /// exposes them: kind, role and accessible name, current value,
    /// focus, and the laid-out box. The same records an accessibility
    /// tree would consume.</summary>
    public static string ControlsJson(BrowserPageView? view)
    {
        if (view is null) return "{\"controls\":[]}";
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        if (view.Document is { } document) BuildPaths(document.DocumentNode, "", paths);
        return JsonSerializer.Serialize(new
        {
            focused = view.FocusedControlId,
            popup = view.GetPopup() is { } popup ? new { nodeId = popup.NodeId, kind = popup.Kind, form = popup.Form, highlight = popup.Highlight, options = popup.Options, cursor = popup.Cursor } : null,
            controls = view.GetControls().Select(c => new
            {
                nodeId = c.NodeId,
                path = paths.TryGetValue(c.NodeId, out var p) ? p : null,
                kind = c.Kind,
                role = c.Role,
                name = c.Name,
                value = c.Value,
                checkedState = c.Checked,
                selectedIndex = c.SelectedIndex,
                focused = c.Focused,
                box = c.Box is { } b ? new { x = b.X, y = b.Y, width = b.Width, height = b.Height } : null,
            }).ToArray(),
        });
    }

    public static string LinesJson(BrowserPageView? view)
    {
        if (view?.Layout is not { } layout || view.Document is not { } document)
            return "{\"blocks\":[]}";
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        BuildPaths(document.DocumentNode, "", paths);

        var blocks = new List<object>();
        foreach (var group in layout.Lines.Where(l => l.BlockSourceNodeId is not null).GroupBy(l => l.BlockSourceNodeId!))
        {
            var blockId = group.Key;
            var first = group.First();
            var style = view.Styles is not null && view.Styles.TryGetValue(blockId, out var s) ? s : null;
            // The resolved size layout actually used (the declared value
            // may be relative, e.g. .875em): take it from a fragment.
            double fontSize = group.SelectMany(l => l.Fragments).Select(f => f.FontSize).FirstOrDefault();
            if (fontSize <= 0) fontSize = 16;
            string? lineHeight = style?.Get("line-height");
            double? lineHeightPx = null;
            if (lineHeight is not null && lineHeight != "normal")
            {
                if (double.TryParse(lineHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var factor)) lineHeightPx = factor * fontSize;
                else if (lineHeight.EndsWith("px") && double.TryParse(lineHeight[..^2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lhpx)) lineHeightPx = lhpx;
            }
            var contentWidth = layout.Fragments.FirstOrDefault(f => f.SourceNodeId == blockId)?.ContentBox.Width ?? first.AvailableWidth;

            var lines = new List<object>();
            foreach (var line in group.OrderBy(l => l.Index))
            {
                var fragments = new List<object>();
                foreach (var f in line.Fragments)
                {
                    var face = new FontFace(f.FontFamily, f.FontWeight, f.FontItalic);
                    // The engine records the fragment's hanging advance
                    // (a trailing space, or an ideographic space at the
                    // segment's end): that part of the rect is the space
                    // after the word, not the word. Only when the record
                    // carries no hang does the split need re-measuring.
                    var spaceAfter = f.TrailingHang > 0
                        ? f.TrailingHang
                        : Math.Max(0, f.Rect.Width - view.MeasureText(f.Text, f.FontSize, face).Size.Width);
                    var wordOnly = f.Rect.Width - spaceAfter;
                    fragments.Add(new
                    {
                        text = f.Text,
                        x = R(f.Rect.X), y = R(f.Rect.Y), width = R(f.Rect.Width), height = R(f.Rect.Height),
                        wordWidth = R(wordOnly),
                        spaceAfter = R(spaceAfter),
                        fontSize = R(f.FontSize), fontFamily = f.FontFamily, fontWeight = f.FontWeight, fontItalic = f.FontItalic,
                        resolvedFace = FontFallback.FaceNameFor(f.Text, face),
                        sourceOffset = f.SourceOffset, bidiLevel = f.BidiLevel, glyphOffsetX = R(f.GlyphOffsetX),
                    });
                }
                lines.Add(new
                {
                    index = line.Index,
                    text = line.Text,
                    x = R(line.Bounds.X), y = R(line.Bounds.Y), width = R(line.Bounds.Width), height = R(line.Bounds.Height),
                    baseline = R(line.Baseline),
                    availableLeft = R(line.AvailableLeft), availableRight = R(line.AvailableRight), availableWidth = R(line.AvailableWidth),
                    fragments,
                });
            }
            blocks.Add(new
            {
                path = paths.GetValueOrDefault(blockId, "?"),
                contentWidth = R(contentWidth),
                typography = new
                {
                    fontFamily = style?.Get("font-family"),
                    fontSize = style?.Get("font-size"),
                    fontSizePx = R(fontSize),
                    fontWeight = style?.Get("font-weight"),
                    fontStyle = style?.Get("font-style"),
                    lineHeight,
                    lineHeightPx = lineHeightPx is { } lh ? (double?)R(lh) : null,
                    letterSpacing = style?.Get("letter-spacing"),
                    wordSpacing = style?.Get("word-spacing"),
                },
                lines,
            });
        }
        return JsonSerializer.Serialize(new
        {
            url = view.CurrentUri?.ToString(),
            viewport = new { width = view.LastViewportWidth, height = view.LastViewportHeight },
            blocks,
        });
    }

    private static double R(double v) => Math.Round(v, 2);

    /// <summary>DOM paths in the compare harness's scheme: /tag[i] with i the
    /// index among same-tag element siblings, from the document root.</summary>
    private static void BuildPaths(BrowserDocument.Node node, string parentPath, Dictionary<string, string> paths)
    {
        var counters = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var child in node.Children)
        {
            if (child.Kind != BrowserNodeKind.Element) { BuildPaths(child, parentPath, paths); continue; }
            var tag = child.Name ?? "?";
            counters.TryGetValue(tag, out var i);
            counters[tag] = i + 1;
            var path = $"{parentPath}/{tag}[{i}]";
            paths[child.Id] = path;
            BuildPaths(child, path, paths);
        }
    }
}

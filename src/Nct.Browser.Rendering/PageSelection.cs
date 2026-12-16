using Nct.Layout;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

/// <summary>One end of a page selection: a character offset in a
/// text node, in the same offset space the layout records on its
/// fragments (Fragment.SourceOffset), so a position means the same
/// thing to hit testing, painting and extraction, and survives
/// relayout because it names the document, not the geometry.</summary>
public sealed record TextPosition(string NodeId, int Offset);

/// <summary>The page-level selection state: an anchor and a focus
/// (the moving end). Control text selection is a separate mechanism
/// and never touches this.</summary>
public sealed class PageSelectionState
{
    public required TextPosition Anchor { get; set; }
    public required TextPosition Focus { get; set; }
    public bool Dragging { get; set; }
    public bool Collapsed => Anchor == Focus;
}

/// <summary>
/// The selection geometry: everything derives from one layout
/// snapshot — the word fragments the layout emitted (each carries
/// its source node, its offset in that node, and the face it was
/// measured with) plus the line records for bidi levels and line
/// extents. Character x positions come from the same shaped
/// advances the painter uses (FontFallback.ShapeClusters), so the
/// highlight, the hit test and the extracted text cannot disagree.
/// </summary>
public static class SelectionGeometry
{
    /// <summary>One selectable word: a text fragment with a source
    /// offset.</summary>
    public sealed record Unit(Fragment Fragment, int BidiLevel)
    {
        public string NodeId => Fragment.SourceNodeId!;
        public string Text => Fragment.Text!;
        public int Start => Fragment.SourceOffset;
        public int End => Fragment.SourceOffset + Fragment.Text!.Length;
        public Rect Rect => Fragment.BorderBox;
    }

    public static IReadOnlyList<Unit> Units(LayoutResult layout)
    {
        var levels = new Dictionary<(string, int), int>();
        foreach (var line in layout.Lines)
            foreach (var f in line.Fragments)
                if (f.SourceNodeId is not null && f.SourceOffset >= 0)
                    levels[(f.SourceNodeId, f.SourceOffset)] = f.BidiLevel;
        var units = new List<Unit>();
        foreach (var fragment in layout.Fragments)
            if (fragment.Text is not null && fragment.SourceNodeId is not null && fragment.SourceOffset >= 0)
                units.Add(new(fragment, levels.TryGetValue((fragment.SourceNodeId, fragment.SourceOffset), out var level) ? level : 0));
        return units;
    }

    /// <summary>Document order for nodes: the index in a pre-order
    /// walk. Positions compare by (node order, offset).</summary>
    public static Dictionary<string, int> NodeOrder(BrowserDocument document)
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        int i = 0;
        foreach (var node in document.Descendants(document.DocumentNode)) order[node.Id] = i++;
        return order;
    }

    public static (TextPosition Start, TextPosition End) Ordered(PageSelectionState state, IReadOnlyDictionary<string, int> order)
    {
        int cmp = Compare(state.Anchor, state.Focus, order);
        return cmp <= 0 ? (state.Anchor, state.Focus) : (state.Focus, state.Anchor);
    }

    public static int Compare(TextPosition a, TextPosition b, IReadOnlyDictionary<string, int> order)
    {
        int na = order.TryGetValue(a.NodeId, out var x) ? x : int.MaxValue;
        int nb = order.TryGetValue(b.NodeId, out var y) ? y : int.MaxValue;
        return na != nb ? na.CompareTo(nb) : a.Offset.CompareTo(b.Offset);
    }

    /// <summary>Per-character advances of a unit's text, in logical
    /// order, shaped exactly as the painter shapes it.</summary>
    private static double[] CharAdvances(Unit unit)
    {
        var fragment = unit.Fragment;
        double fontSize = fragment.FontSize > 0 ? fragment.FontSize : 16;
        var face = new FontFace(fragment.FontFamily, fragment.FontWeight, fragment.FontItalic,
            fragment.LetterSpacing, 0, fragment.WordSpacing, 0);
        var advances = new double[unit.Text.Length];
        int pos = 0;
        foreach (var segment in FontFallback.SegmentText(unit.Text, face))
        {
            var seg = FontFallback.ShapeClusters(segment.Text, segment.Typeface, fontSize, face.LetterSpacingAt(fontSize), face.WordSpacingAt(fontSize));
            Array.Copy(seg, 0, advances, pos, Math.Min(seg.Length, advances.Length - pos));
            pos += seg.Length;
        }
        return advances;
    }

    /// <summary>The x of the caret boundary before logical character
    /// `offset` of a unit. RTL runs (odd bidi level) run right to
    /// left: logical character 0 sits at the run's right edge.</summary>
    private static double CaretX(Unit unit, double[] advances, int offset)
    {
        double prefix = 0;
        for (int i = 0; i < offset && i < advances.Length; i++) prefix += advances[i];
        double runStart = unit.Rect.X + unit.Fragment.GlyphOffsetX;
        if (unit.BidiLevel % 2 == 0) return runStart + prefix;
        double total = 0;
        foreach (var a in advances) total += a;
        return runStart + (total - prefix);
    }

    /// <summary>The nearest text position to a point: the closest
    /// insertion boundary of the closest line's closest unit.
    /// Points in the space between two words of one node land on a
    /// word edge of that node (the space itself is between the two
    /// offsets and selects when the range spans it).</summary>
    public static TextPosition? PositionAtPoint(LayoutResult layout, double x, double y)
    {
        var units = Units(layout);
        if (units.Count == 0) return null;
        // The unit whose vertical band is closest, then the units
        // sharing its band (its line, near enough: same fragment
        // height range overlap).
        Unit? best = null;
        double bestDy = double.MaxValue;
        foreach (var unit in units)
        {
            double dy = y < unit.Rect.Y ? unit.Rect.Y - y : y > unit.Rect.Y + unit.Rect.Height ? y - (unit.Rect.Y + unit.Rect.Height) : 0;
            if (dy < bestDy) { bestDy = dy; best = unit; }
        }
        if (best is null) return null;
        var lineUnits = units.Where(u => u.Rect.Y < best.Rect.Y + best.Rect.Height && u.Rect.Y + u.Rect.Height > best.Rect.Y)
            .OrderBy(u => u.Rect.X).ToList();
        foreach (var unit in lineUnits)
        {
            if (x < unit.Rect.X)
            {
                // In the gap before this unit: the nearer of the
                // previous unit's end and this unit's start.
                int idx = lineUnits.IndexOf(unit);
                if (idx == 0) return new(unit.NodeId, unit.Start);
                var prev = lineUnits[idx - 1];
                double prevEndX = prev.Rect.X + prev.Rect.Width;
                return x - prevEndX <= unit.Rect.X - x
                    ? new(prev.NodeId, prev.End)
                    : new(unit.NodeId, unit.Start);
            }
            if (x <= unit.Rect.X + unit.Rect.Width)
            {
                var advances = CharAdvances(unit);
                int bestOffset = 0;
                double bestDx = double.MaxValue;
                for (int o = 0; o <= unit.Text.Length; o++)
                {
                    double dx = Math.Abs(x - CaretX(unit, advances, o));
                    if (dx < bestDx) { bestDx = dx; bestOffset = o; }
                }
                return new(unit.NodeId, unit.Start + bestOffset);
            }
        }
        var last = lineUnits[^1];
        return new(last.NodeId, last.End);
    }

    /// <summary>The selected character range of one unit, in the
    /// unit's local offsets, or null when it is outside the
    /// selection.</summary>
    private static (int Start, int End)? LocalRange(Unit unit, TextPosition start, TextPosition end, IReadOnlyDictionary<string, int> order)
    {
        if (Compare(new(unit.NodeId, unit.End), start, order) <= 0) return null;
        if (Compare(new(unit.NodeId, unit.Start), end, order) >= 0) return null;
        int s = unit.NodeId == start.NodeId ? Math.Max(0, start.Offset - unit.Start) : 0;
        int e = unit.NodeId == end.NodeId ? Math.Min(unit.Text.Length, end.Offset - unit.Start) : unit.Text.Length;
        return s < e ? (s, e) : null;
    }

    /// <summary>Find-match highlight rectangles per fragment
    /// (reference-keyed: two fragments may be value-equal). Each
    /// match keeps its identity so the active match can render
    /// distinctly. Empty and stale ranges are skipped.</summary>
    public static Dictionary<Fragment, List<(Rect Rect, bool Active)>> FindRects(
        LayoutResult layout, BrowserDocument document,
        IReadOnlyList<(string NodeId, int Start, int End)> matches, int activeIndex)
    {
        var rects = new Dictionary<Fragment, List<(Rect Rect, bool Active)>>(ReferenceEqualityComparer.Instance);
        if (matches.Count == 0) return rects;
        var order = NodeOrder(document);
        var units = Units(layout);
        for (int i = 0; i < matches.Count; i++)
        {
            var (nodeId, start, end) = matches[i];
            if (start > end) (start, end) = (end, start);
            if (start == end) continue;
            var from = new TextPosition(nodeId, start);
            var to = new TextPosition(nodeId, end);
            foreach (var unit in units)
            {
                if (LocalRange(unit, from, to, order) is not { } range) continue;
                var (s, e) = range;
                var advances = CharAdvances(unit);
                double xa = CaretX(unit, advances, s), xb = CaretX(unit, advances, e);
                var rect = new Rect(Math.Min(xa, xb), unit.Rect.Y, Math.Abs(xb - xa), unit.Rect.Height);
                if (!rects.TryGetValue(unit.Fragment, out var list)) rects[unit.Fragment] = list = [];
                list.Add((rect, i == activeIndex));
            }
        }
        return rects;
    }

    /// <summary>Highlight rectangles per fragment (reference-keyed:
    /// two fragments may be value-equal).</summary>
    public static Dictionary<Fragment, Rect> SelectionRects(LayoutResult layout, BrowserDocument document, PageSelectionState state)
    {
        var rects = new Dictionary<Fragment, Rect>(ReferenceEqualityComparer.Instance);
        if (state.Collapsed) return rects;
        var order = NodeOrder(document);
        var (start, end) = Ordered(state, order);
        foreach (var unit in Units(layout))
        {
            if (LocalRange(unit, start, end, order) is not { } range) continue;
            var (s, e) = range;
            var advances = CharAdvances(unit);
            double xa = CaretX(unit, advances, s), xb = CaretX(unit, advances, e);
            rects[unit.Fragment] = new Rect(Math.Min(xa, xb), unit.Rect.Y, Math.Abs(xb - xa), unit.Rect.Height);
        }
        return rects;
    }

    /// <summary>The selected text: unit substrings in document
    /// order; gaps inside one node come from the node's own text
    /// (the spaces between words); crossing into another node joins
    /// with a space inside one block and a newline across blocks,
    /// unless the visible text already carries whitespace there.</summary>
    public static string SelectedText(LayoutResult layout, BrowserDocument document, PageSelectionState state)
    {
        if (state.Collapsed) return "";
        var order = NodeOrder(document);
        var (start, end) = Ordered(state, order);
        var nodes = document.Descendants(document.DocumentNode).ToDictionary(n => n.Id);
        var boxOwners = new HashSet<string>(layout.Fragments.Where(f => f.Text is null && f.SourceNodeId is not null).Select(f => f.SourceNodeId!));
        string BlockKey(string nodeId)
        {
            for (var n = nodes.GetValueOrDefault(nodeId); n is not null; n = n.Parent)
                if (boxOwners.Contains(n.Id)) return n.Id;
            return nodeId;
        }
        var picked = new List<(Unit Unit, int S, int E)>();
        foreach (var unit in Units(layout))
            if (LocalRange(unit, start, end, order) is { } range)
                picked.Add((unit, range.Start, range.End));
        picked.Sort((a, b) =>
        {
            int na = order.GetValueOrDefault(a.Unit.NodeId, int.MaxValue), nb = order.GetValueOrDefault(b.Unit.NodeId, int.MaxValue);
            return na != nb ? na.CompareTo(nb) : a.Unit.Start.CompareTo(b.Unit.Start);
        });
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < picked.Count; i++)
        {
            var (unit, s, e) = picked[i];
            if (i > 0)
            {
                var (prev, _, prevE) = picked[i - 1];
                if (prev.NodeId == unit.NodeId)
                {
                    // The node's own characters between the words.
                    if (nodes.TryGetValue(unit.NodeId, out var node) && node.Text is { } raw)
                    {
                        int gapStart = prev.Start + prevE, gapEnd = unit.Start + s;
                        if (gapEnd > gapStart && gapStart >= 0 && gapEnd <= raw.Length)
                            text.Append(raw.AsSpan(gapStart, gapEnd - gapStart));
                    }
                }
                else
                {
                    bool wsAround = text.Length > 0 && char.IsWhiteSpace(text[^1]);
                    if (!wsAround)
                        text.Append(BlockKey(prev.NodeId) != BlockKey(unit.NodeId) ? "\n" : " ");
                }
            }
            text.Append(unit.Text.AsSpan(s, e - s));
        }
        return text.ToString();
    }

    /// <summary>Moves a position by `delta` characters in document
    /// order, crossing unit (and node) boundaries; clamps at the
    /// ends of the laid-out text. The walk runs in a global
    /// boundary space: every unit contributes its characters, and
    /// two units of one node contribute the node's own characters
    /// between them (the spaces), so one step always moves one
    /// document character, and crossing into the next unit lands
    /// on its start.</summary>
    public static TextPosition Step(LayoutResult layout, BrowserDocument document, TextPosition position, int delta)
    {
        var order = NodeOrder(document);
        var units = Units(layout).OrderBy(u => order.GetValueOrDefault(u.NodeId, int.MaxValue)).ThenBy(u => u.Start).ToList();
        if (units.Count == 0) return position;
        var globalStart = new int[units.Count];
        int g = 0;
        for (int i = 0; i < units.Count; i++)
        {
            if (i > 0 && units[i].NodeId == units[i - 1].NodeId)
                g += Math.Max(0, units[i].Start - units[i - 1].End);
            globalStart[i] = g;
            g += units[i].Text.Length;
        }
        int total = g;
        // The position's global boundary.
        int? at = null;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u.NodeId != position.NodeId) continue;
            if (position.Offset <= u.End) { at = globalStart[i] + Math.Max(0, position.Offset - u.Start); break; }
            at = globalStart[i] + u.Text.Length + Math.Max(0, position.Offset - u.End); // inside the following gap
        }
        if (at is null) return position;
        int moved = Math.Clamp(at.Value + delta, 0, total);
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            int unitEnd = globalStart[i] + u.Text.Length;
            if (moved <= unitEnd) return new(u.NodeId, u.Start + Math.Max(0, moved - globalStart[i]));
            if (i + 1 < units.Count && units[i + 1].NodeId == u.NodeId)
            {
                int gapEnd = globalStart[i + 1];
                if (moved <= gapEnd) return new(u.NodeId, u.End + (moved - unitEnd));
            }
        }
        var lastUnit = units[^1];
        return new(lastUnit.NodeId, lastUnit.End);
    }

    /// <summary>The start and end positions of the line a position
    /// sits on (for Shift+Home / Shift+End), from the line records;
    /// falls back to the node's first and last units.</summary>
    public static (TextPosition Start, TextPosition End) LineExtent(LayoutResult layout, TextPosition position)
    {
        foreach (var line in layout.Lines)
            foreach (var f in line.Fragments)
                if (f.SourceNodeId == position.NodeId && f.SourceOffset >= 0
                    && position.Offset >= f.SourceOffset && position.Offset <= f.SourceOffset + f.Text.Length)
                {
                    var first = line.Fragments.First(g => g.SourceNodeId is not null && g.SourceOffset >= 0);
                    var last = line.Fragments.Last(g => g.SourceNodeId is not null && g.SourceOffset >= 0);
                    return (new(first.SourceNodeId!, first.SourceOffset),
                            new(last.SourceNodeId!, last.SourceOffset + last.Text.Length));
                }
        var units = Units(layout).Where(u => u.NodeId == position.NodeId).OrderBy(u => u.Start).ToList();
        return units.Count == 0
            ? (position, position)
            : (new(position.NodeId, units[0].Start), new(position.NodeId, units[^1].End));
    }
}

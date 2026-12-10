namespace Nct.Browser.App.Shell;

internal sealed record FindUnit(string NodeId, string Text, int Start, double X, double Y, double Width, double Height);
internal sealed record FindMatch(string NodeId, int Start, int End, double X, double Y, double Width, double Height);

/// <summary>Case-insensitive in-page search over laid-out text.
/// Matches are gated on layout geometry: text without a laid-out
/// fragment (display:none, not yet laid out) cannot be scrolled to,
/// so it is not counted. Multi-word queries may span fragments of
/// the same text node only where the node text itself contains them.</summary>
internal static class FindInPage
{
    public static IReadOnlyList<FindMatch> Search(
        IReadOnlyList<(string NodeId, string Text)> nodes,
        IReadOnlyList<FindUnit> units,
        string query)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(units);
        if (string.IsNullOrEmpty(query)) return [];
        var matches = new List<FindMatch>();
        var byNode = units.GroupBy(unit => unit.NodeId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(unit => unit.Start).ToArray(), StringComparer.Ordinal);
        foreach (var (nodeId, text) in nodes)
        {
            if (string.IsNullOrEmpty(text) || !byNode.TryGetValue(nodeId, out var nodeUnits)) continue;
            var from = 0;
            while (true)
            {
                var at = text.IndexOf(query, from, StringComparison.OrdinalIgnoreCase);
                if (at < 0) break;
                var end = at + query.Length;
                var overlapping = nodeUnits.Where(unit => unit.Start < end && unit.Start + unit.Text.Length > at).ToArray();
                if (overlapping.Length > 0)
                {
                    var left = overlapping.Min(unit => unit.X);
                    var top = overlapping.Min(unit => unit.Y);
                    var right = overlapping.Max(unit => unit.X + unit.Width);
                    var bottom = overlapping.Max(unit => unit.Y + unit.Height);
                    matches.Add(new(nodeId, at, end, left, top, right - left, bottom - top));
                }
                from = end;
            }
        }
        return matches.OrderBy(match => match.Y).ThenBy(match => match.X).ToArray();
    }
}

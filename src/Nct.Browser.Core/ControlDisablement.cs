using Nct.Layout.Browser;

namespace Nct.Browser.Core;

/// <summary>The HTML disablement rule, resolved against the live
/// document: a form control is disabled when it carries the disabled
/// attribute itself, or when any ancestor fieldset carries one —
/// unless the control is a descendant of that fieldset's first
/// legend element child, which exempts it from THAT fieldset (an
/// outer disabled fieldset still applies). Resolved on demand, so
/// toggling a fieldset's attribute, moving a legend, or reparenting
/// a control takes effect without bookkeeping. The layout engine's
/// selector matching applies the same rule for :disabled / :enabled
/// (its own copy — the engine cannot depend on this library).</summary>
public static class ControlDisablement
{
    private static bool TagIs(BrowserDocument.Node node, string tag) =>
        node.Kind == BrowserNodeKind.Element && string.Equals(node.Name, tag, StringComparison.OrdinalIgnoreCase);

    /// <summary>The fieldset's first legend element child, if any.</summary>
    public static BrowserDocument.Node? FirstLegendChild(BrowserDocument.Node fieldset)
    {
        foreach (var child in fieldset.Children)
            if (TagIs(child, "legend")) return child;
        return null;
    }

    public static bool IsDisabled(BrowserDocument.Node node)
    {
        if (node.GetAttribute("disabled") is not null) return true;
        for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (!TagIs(ancestor, "fieldset") || ancestor.GetAttribute("disabled") is null) continue;
            var legend = FirstLegendChild(ancestor);
            bool inLegend = false;
            if (legend is not null)
                for (var walk = node; walk is not null; walk = walk.Parent)
                    if (walk == legend) { inLegend = true; break; }
            if (!inLegend) return true;
        }
        return false;
    }
}

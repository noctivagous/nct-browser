using System.Text;
using Nct.Layout.Browser;
using Node = Nct.Layout.Browser.BrowserDocument.Node;

namespace Nct.Browser.Core;

/// <summary>
/// &lt;label&gt; association (HTML). A label's labeled control is its
/// `for` target when the attribute is present — the first element in
/// tree order with that id, when it is labelable; an unresolvable
/// `for` means NO labeled control, never an implicit fallback — else
/// its first labelable descendant in tree order, skipping subtrees
/// rooted at nested labels. Resolution always reads the live
/// document, so dynamic for/id changes and disconnection take effect
/// without bookkeeping. Shared by the control host (activation,
/// accessible name) and the script bindings (label.control,
/// control.labels).
/// </summary>
public static class LabelAssociation
{
    public static bool IsLabel(Node node) =>
        node.Kind == BrowserNodeKind.Element && string.Equals(node.Name, "label", StringComparison.OrdinalIgnoreCase);

    public static bool IsLabelable(Node node)
    {
        if (node.Kind != BrowserNodeKind.Element || node.Name is not { } name) return false;
        return name.ToLowerInvariant() switch
        {
            "button" or "meter" or "output" or "progress" or "select" or "textarea" => true,
            "input" => !string.Equals(node.GetAttribute("type") ?? "", "hidden", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    public static Node? LabeledControl(BrowserDocument document, Node label)
    {
        if (label.GetAttribute("for") is { } forId)
        {
            if (forId.Length == 0) return null;
            var target = document.Descendants(document.DocumentNode)
                .FirstOrDefault(n => n.Kind == BrowserNodeKind.Element && n.GetAttribute("id") == forId);
            return target is not null && IsLabelable(target) ? target : null;
        }
        foreach (var descendant in ImplicitCandidates(label))
            if (IsLabelable(descendant)) return descendant;
        return null;
    }

    /// <summary>Tree-order descendants, never descending into a nested label.</summary>
    private static IEnumerable<Node> ImplicitCandidates(Node label)
    {
        foreach (var child in label.Children)
        {
            if (IsLabel(child)) continue;
            yield return child;
            foreach (var deeper in ImplicitCandidates(child)) yield return deeper;
        }
    }

    /// <summary>Every label whose labeled control is the given node, in tree order.</summary>
    public static IReadOnlyList<Node> LabelsFor(BrowserDocument document, Node control)
    {
        var result = new List<Node>();
        foreach (var candidate in document.Descendants(document.DocumentNode))
            if (IsLabel(candidate) && LabeledControl(document, candidate) is { } labeled && labeled.Id == control.Id)
                result.Add(candidate);
        return result;
    }

    /// <summary>The nearest label at or above the node, if any.</summary>
    public static Node? EnclosingLabel(Node node)
    {
        for (var current = node; current is not null; current = current.Parent)
            if (IsLabel(current)) return current;
        return null;
    }

    /// <summary>
    /// Text content with one subtree skipped: a label's own control
    /// contributes no text to the label's accessible name.
    /// </summary>
    public static string TextOf(Node node, Node? exclude)
    {
        var builder = new StringBuilder();
        Append(node, exclude, builder);
        return builder.ToString();

        static void Append(Node current, Node? exclude, StringBuilder builder)
        {
            if (exclude is not null && current.Id == exclude.Id) return;
            if (current.Kind == BrowserNodeKind.Text) builder.Append(current.Text);
            foreach (var child in current.Children) Append(child, exclude, builder);
        }
    }

    /// <summary>Accessible-name whitespace: collapse runs, trim the ends.</summary>
    public static string Normalize(string text) =>
        string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

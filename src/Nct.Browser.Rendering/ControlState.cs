using Nct.Layout;
using Nct.Layout.Browser;

namespace Nct.Browser.Rendering;

/// <summary>
/// One form control's host-side state, owned by the page's PageContext
/// and keyed by source node id. The control host contract in one place:
/// box generation classified the element and took its intrinsic size
/// from the view's metrics; this record carries everything stateful
/// the rest of the pipeline needs — the current value and caret for
/// editing, the label for painting, the font the metrics were taken
/// at (painting uses the same), and the data the accessibility
/// snapshot is built from. Submission and validation are NOT part of
/// the contract yet: a button's activation is its click event, and
/// nothing in this slice submits a form or validates a value.
/// </summary>
public sealed class ControlState
{
    public required string NodeId { get; init; }
    public required ControlKind Kind { get; init; }

    /// <summary>The control's current value: for a text input, the
    /// (possibly edited) text, initialised from the value attribute.</summary>
    public string Value { get; set; } = "";

    /// <summary>Caret index into Value (UTF-16 units), text inputs.</summary>
    public int Caret { get; set; }

    public string? Placeholder { get; init; }

    /// <summary>The label a button paints: a button element's text
    /// content, or an input button's value attribute (or its default).</summary>
    public string Label { get; init; } = "";

    /// <summary>The resolved font the metrics were taken at; painting
    /// uses the same so the painted text matches the measured box.</summary>
    public double FontSize { get; set; } = 16;
    public FontFace Face { get; set; } = FontFace.Default;
}

/// <summary>What the painter needs for one control fragment.</summary>
public sealed record ControlPaintInfo(ControlKind Kind, string Text, string? Placeholder, string Label, bool Focused, int Caret, double FontSize, FontFace Face);

/// <summary>One control as outside consumers see it — the debug tools
/// today, an accessibility tree next: kind, ARIA role, accessible name,
/// current value, focus, and its laid-out border box when layout has run.</summary>
public sealed record ControlInfo(string NodeId, string Kind, string Role, string Name, string Value, bool Focused, Rect? Box);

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
/// snapshot is built from. The contract now covers the full control
/// set (text, button, checkbox, radio, textarea, select, range,
/// color, file, image button, hidden), constraint validation, form
/// submission and reset, text selection, control popups (a select's
/// drop-down, a color palette), and the page side of IME
/// composition. Still outside it: multipart encoding, the form
/// attribute's out-of-tree association, form.submit()'s
/// validation bypass, a native file-picker dialog, the platform
/// IME hookup, and date/time picker UI.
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

    /// <summary>Checked state, checkbox and radio controls;
    /// initialised from the checked attribute.</summary>
    public bool Checked { get; set; }

    /// <summary>Selected option index, select controls.</summary>
    public int SelectedIndex { get; set; } = -1;

    /// <summary>Whether the control is disabled (the disabled
    /// attribute): not focusable, not activatable, excluded from
    /// submission, painted grayed.</summary>
    public bool Disabled { get; set; }

    /// <summary>The selection's fixed end in a text-editable control;
    /// the caret is its moving end. Equal when there is no selection.</summary>
    public int SelectionAnchor { get; set; }

    /// <summary>The chosen file's name, file controls (the host never
    /// holds the file's contents; submission sends the name).</summary>
    public string FileName { get; set; } = "";

    /// <summary>A custom validity message set from script; non-empty
    /// makes the control invalid with this as its message.</summary>
    public string CustomValidity { get; set; } = "";

    /// <summary>The in-progress IME composition string, while one is
    /// active on this control; null when not composing. The value does
    /// not contain it until the composition commits — painting shows
    /// it in place of the range it will replace
    /// ([CompositionStart, CompositionEnd) of the current value).</summary>
    public string? ComposingText { get; set; }
    public int CompositionStart { get; set; }
    public int CompositionEnd { get; set; }

    public string? Placeholder { get; set; }

    /// <summary>The label a button paints: a button element's text
    /// content, or an input button's value attribute (or its default).</summary>
    public string Label { get; set; } = "";

    /// <summary>The resolved font the metrics were taken at; painting
    /// uses the same so the painted text matches the measured box.</summary>
    public double FontSize { get; set; } = 16;
    public FontFace Face { get; set; } = FontFace.Default;
}

/// <summary>What the painter needs for one control fragment.</summary>
public sealed record ControlPaintInfo(ControlKind Kind, string Text, string? Placeholder, string Label, bool Focused, int Caret, double FontSize, FontFace Face, bool Checked = false, bool Disabled = false, int SelectionAnchor = -1, string FileName = "", double RangeMin = 0, double RangeMax = 100, string? ComposingText = null, int CompositionStart = 0, int CompositionEnd = 0);

/// <summary>An open control popup (a select's drop-down list, a
/// color control's palette), owned by the page context. The anchor
/// and options are derived from the layout and document when the
/// popup is painted or hit; only the target control and the
/// highlighted entry live here.</summary>
public sealed record PopupState(string NodeId, ControlKind Kind, int Highlight);

/// <summary>What the painter needs for an open popup.</summary>
public sealed record PopupPaintInfo(string NodeId, ControlKind Kind, Rect Anchor, IReadOnlyList<string> Options, int Highlight, int SelectedIndex, double FontSize, FontFace Face);

/// <summary>What debug consumers see of an open popup.</summary>
public sealed record PopupInfo(string NodeId, string Kind, int Highlight, IReadOnlyList<string> Options);

/// <summary>The color palette a color control's popup offers: the
/// sixteen basic CSS colors, in specification order.</summary>
public static class ColorPalette
{
    public static readonly IReadOnlyList<string> Basic16 =
    [
        "#000000", "#c0c0c0", "#808080", "#ffffff",
        "#800000", "#ff0000", "#800080", "#ff00ff",
        "#008000", "#00ff00", "#808000", "#ffff00",
        "#000080", "#0000ff", "#008080", "#00ffff",
    ];
}

/// <summary>One control as outside consumers see it — the debug tools
/// today, an accessibility tree next: kind, ARIA role, accessible name,
/// current value, focus, and its laid-out border box when layout has run.</summary>
public sealed record ControlInfo(string NodeId, string Kind, string Role, string Name, string Value, bool Focused, Rect? Box, bool? Checked = null, int? SelectedIndex = null, bool Disabled = false);

namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// The script bindings' path to the host's form-control state. The
/// bindings live in Core; control state lives with the page (its
/// PageContext, owned by the view). element.value, element.focus()
/// and document.activeElement go through this bridge so scripts, the
/// painter, and the shell all act on the one state. A binding without
/// a bridge (the CLI's bare jsdom runs) falls back to the value
/// attribute and no focus.
/// </summary>
public interface IControlBridge
{
    string? GetControlValue(string nodeId);
    void SetControlValue(string nodeId, string value);

    /// <summary>The checked state of a checkbox or radio; null when the
    /// control has no checked facet (the bindings then read the
    /// checked attribute).</summary>
    bool? GetControlChecked(string nodeId);
    void SetControlChecked(string nodeId, bool value);

    /// <summary>The complete set of live-checked input ids in the
    /// given document, for :checked selector matching (render-fixes
    /// tranche 2026-12-13, cluster F): script queries must agree
    /// with the style cascade, which answers from the same snapshot
    /// through InteractionState. Null when the host keeps no live
    /// snapshot for that document (the bindings then match on the
    /// checked attribute, as before). Default: no snapshot.</summary>
    IReadOnlySet<string>? GetLiveCheckedIds(Nct.Layout.Browser.BrowserDocument document) => null;

    /// <summary>The selected option index of a select; null when the
    /// control is not a select.</summary>
    int? GetControlSelectedIndex(string nodeId);
    void SetControlSelectedIndex(string nodeId, int index);

    /// <summary>The control's constraint-validation state; null when
    /// the node is not a control (a form has checkValidity but no
    /// validity of its own).</summary>
    ControlValidityState? GetValidity(string nodeId);

    /// <summary>Runs constraint validation for a control, or for every
    /// control associated with a form: fires the invalid event on each
    /// failing control and returns whether everything passed.</summary>
    bool CheckValidity(string nodeId);

    /// <summary>CheckValidity plus the interactive part: the first
    /// failing control takes focus.</summary>
    bool ReportValidity(string nodeId);

    string? GetValidationMessage(string nodeId);
    void SetCustomValidity(string nodeId, string message);

    /// <summary>form.requestSubmit(): validation, the submit event,
    /// and submission, with no submitter.</summary>
    void RequestSubmit(string nodeId);

    /// <summary>form.submit(): submits without validation and
    /// without the submit event.</summary>
    void SubmitForm(string nodeId);

    /// <summary>A text control's selection as (anchor, caret): the
    /// selection runs between them, the caret is its moving end.
    /// Null for controls without text selection.</summary>
    (int Anchor, int Caret)? GetSelection(string nodeId);
    void SetSelection(string nodeId, int anchor, int caret);

    string? FocusedControlId { get; }
    void FocusControl(string nodeId);

    /// <summary>Clears the host focus when the named node holds it
    /// (element.blur()); a no-op when another node holds it.</summary>
    void BlurControl(string nodeId);

    /// <summary>The page-level text selection (never a control's
    /// internal selection), or null when there is none.</summary>
    PageSelectionInfo? GetPageSelection();
    void ClearPageSelection();
}

/// <summary>A snapshot of the page selection for script: the
/// anchor and focus ends as (text node id, character offset in
/// that node — the layout's offset space), and the extracted
/// text. This backs a deliberately small getSelection() surface;
/// it is not a Selection API implementation (no Ranges).</summary>
public sealed record PageSelectionInfo(
    string AnchorNodeId, int AnchorOffset, string FocusNodeId, int FocusOffset, bool Collapsed, string Text);

/// <summary>One control's constraint-validation result, mirroring the
/// DOM ValidityState flags. CustomError carries a message set through
/// setCustomValidity. Message is the user-facing text for the first
/// failing flag (or the custom message).</summary>
public sealed record ControlValidityState(
    bool ValueMissing, bool TypeMismatch, bool PatternMismatch, bool TooLong, bool TooShort,
    bool RangeUnderflow, bool RangeOverflow, bool StepMismatch, bool CustomError, string Message)
{
    public bool Valid => !(ValueMissing || TypeMismatch || PatternMismatch || TooLong || TooShort
        || RangeUnderflow || RangeOverflow || StepMismatch || CustomError);
    public static readonly ControlValidityState AllValid = new(false, false, false, false, false, false, false, false, false, "");
}

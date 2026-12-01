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
    string? FocusedControlId { get; }
    void FocusControl(string nodeId);
}

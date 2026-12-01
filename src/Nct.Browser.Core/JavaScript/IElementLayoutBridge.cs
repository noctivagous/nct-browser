namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// Layout answers for script, supplied by the host when it binds a
/// document: the border-box size of an element in the page's current
/// layout snapshot (the union of its fragments — an element's own
/// fragment for blocks, the union fragment for inline elements).
/// Backs the offsetWidth / offsetHeight element properties. Without
/// a bridge, or for an element with no laid-out fragments, those
/// properties read as 0 — the same answer a display:none element
/// gives in a browser.
/// </summary>
public interface IElementLayoutBridge
{
    (double Width, double Height)? GetOffsetSize(string nodeId);
}

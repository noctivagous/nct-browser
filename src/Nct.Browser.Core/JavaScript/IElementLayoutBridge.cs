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

    /// <summary>SVG-internal geometry (GEOMETRY-CONTRACT class 2): the
    /// element's getBBox() bounds in its local SVG coordinate space,
    /// answered by the host's paint-layer geometry service — SVG
    /// children have no layout fragments, so the offset path above can
    /// only ever answer 0 for them. Null when the element has no SVG
    /// geometry (not an SVG element, or a kind the paint layer does
    /// not evaluate); script reads that as the contract's defined
    /// zero rect.</summary>
    (double X, double Y, double Width, double Height)? GetSvgBBox(string nodeId) => null;

    /// <summary>The element's border-box rect in document
    /// coordinates (the union of its fragments), or null when it
    /// has no laid-out fragments. Backs getBoundingClientRect and
    /// the layout observers.</summary>
    (double X, double Y, double Width, double Height)? GetBorderBoxRect(string nodeId) => null;

    /// <summary>The viewport in document coordinates: the scroll
    /// offset and the last laid-out viewport size. The default is
    /// the unscrolled 1024x768 fallback the view itself uses.</summary>
    (double X, double Y, double Width, double Height) GetViewportRect() => (0, 0, 1024, 768);
}

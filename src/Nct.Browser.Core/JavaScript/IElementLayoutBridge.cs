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
    /// <summary>Synchronously publish a complete, current layout before a geometry read.</summary>
    void EnsureComplete();

    (double Width, double Height)? GetOffsetSize(string nodeId);

    /// <summary>The element's padding-box size (the border box minus
    /// the border edges) in the current layout snapshot: backs
    /// clientWidth / clientHeight. The default answers the offset
    /// size, which is exact for borderless boxes; hosts with real
    /// fragment geometry override it. NCT's layout reserves no
    /// scrollbar space inside element boxes, so no scrollbar width
    /// is deducted (a browser with classic scrollbars deducts it).</summary>
    (double Width, double Height)? GetClientSize(string nodeId) => GetOffsetSize(nodeId);

    /// <summary>The element's padding-box origin relative to its
    /// border-box origin (the used border-left / border-top widths):
    /// backs clientLeft / clientTop.</summary>
    (double X, double Y) GetClientOffset(string nodeId) => (0, 0);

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
    /// has no laid-out fragments. Backs the layout observers and
    /// the offset path; script measurement of the painted box
    /// goes through GetTransformedBorderBoxRect below.</summary>
    (double X, double Y, double Width, double Height)? GetBorderBoxRect(string nodeId) => null;

    /// <summary>The element's border box mapped through the
    /// composed transform map (the axis-aligned bound of the
    /// transformed boxes): backs getBoundingClientRect,
    /// getClientRects and elementFromPoint. CSS Transforms 1
    /// measures the painted box, which the paint layer already
    /// uses; the default answers the plain border box, which is
    /// exact for hosts with no transform map.</summary>
    (double X, double Y, double Width, double Height)? GetTransformedBorderBoxRect(string nodeId) => GetBorderBoxRect(nodeId);

    /// <summary>The viewport in document coordinates: the scroll
    /// offset and the last laid-out viewport size. The default is
    /// the unscrolled 1024x768 fallback the view itself uses.</summary>
    (double X, double Y, double Width, double Height) GetViewportRect() => (0, 0, 1024, 768);

    /// <summary>Whether the host currently holds an engaged provisional
    /// (prefix) layout over the committed generation. Layout observers
    /// follow complete publication only: while this is true, queued
    /// observer notifications are dropped without delivery and without
    /// arming the dedup state, so the complete checkpoint still
    /// notifies. The default (hosts with no prefix machinery) never
    /// engages, preserving unconditional delivery.</summary>
    bool IsProvisionalEngaged => false;
}

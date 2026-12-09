using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

// ---- Browsing-context bridge (iframes block-out) ----------------------
//
// Renderer-neutral child-context bridge. The iframe DOM surface talks
// only to these types; no view, pipeline, or engine-realm type appears
// at or above this interface. A future shared-context-group realm plugs
// in as a second IBrowsingContextBridge implementation. The only
// implementations shipped in this slice are the null backend (no
// children, every navigation refused) and the pilot backend (in
// Nct.Browser.Rendering: same-origin loads through the parent's checked
// transport, cross-origin refused with a diagnostic, no script realm).
//
// Child-context model (shaped by the pilot, not by any realm design):
// a child context is created by storing a loaded child document under
// its iframe's node id, navigated by replacing that record, and ends
// when the record is removed or the page is discarded. The bridge owns
// the navigation policy, the record lifecycle, and the diagnostics; the
// transport that fetches the bytes stays with the view's pipeline,
// which reports through the bridge.

/// <summary>Child-context creation, navigation policy, and lifecycle
/// for iframe content navigables. Realm-free by construction: no member
/// mentions a script engine, context group, or live cross-realm object.
/// The surface resolves a child through TryGetChildDocument; everything
/// a future realm backend will need plugs in behind this same shape.</summary>
public interface IBrowsingContextBridge
{
    string Name { get; }
    /// <summary>The pilot's navigation policy for an iframe target:
    /// true when the child may be loaded, else false with the
    /// diagnostic the pilot records for the refused child.</summary>
    bool PermitsNavigation(Uri baseUri, Uri target, out string? refusalReason);
    /// <summary>Creates (or replaces, on re-navigation) the child
    /// record for an iframe: its final URI, parsed document, and
    /// author sheets in document order.</summary>
    void StoreChild(string iframeNodeId, Uri uri, BrowserDocument document, List<CssStylesheet> sheets);
    /// <summary>The loaded child document for an iframe, if any.</summary>
    bool TryGetChildDocument(string iframeNodeId, out BrowserDocument? document);
    /// <summary>The child's recorded URI (its fetch's final URI, or
    /// the parent URI for srcdoc children recorded under it): the
    /// base URL the surface resolves child-relative URLs against.
    /// False when no child is loaded.</summary>
    bool TryGetChildUri(string iframeNodeId, out Uri? uri);
    /// <summary>Ends one child context (its iframe left the document
    /// or was re-navigated elsewhere). True when a record existed.</summary>
    bool RemoveChild(string iframeNodeId);
    /// <summary>Ends every child context. The page's teardown calls
    /// this; a navigation supersede does not need to (records die
    /// with the context that owns them).</summary>
    void DiscardChildren();
    /// <summary>Records a child-loading diagnostic (refusals and
    /// load failures travel here, on the cross-origin precedent:
    /// diagnosed, never thrown into the page).</summary>
    void Diagnose(string message);
    int ChildCount { get; }
    IReadOnlyList<string> Diagnostics { get; }
}

/// <summary>The null backend: no child contexts, every navigation
/// refused. DomBindings defaults to this when no view injects a pilot
/// backend, so contentDocument reads null exactly like the pilot's
/// pre-bridge behaviour (both accessors null, no realm).</summary>
public sealed class NullBrowsingContextBackend : IBrowsingContextBridge
{
    public string Name => "null";
    public bool PermitsNavigation(Uri baseUri, Uri target, out string? refusalReason)
    {
        refusalReason = "iframe not loaded (no browsing-context backend).";
        return false;
    }
    public void StoreChild(string iframeNodeId, Uri uri, BrowserDocument document, List<CssStylesheet> sheets) { }
    public bool TryGetChildDocument(string iframeNodeId, out BrowserDocument? document)
    {
        document = null;
        return false;
    }
    public bool TryGetChildUri(string iframeNodeId, out Uri? uri)
    {
        uri = null;
        return false;
    }
    public bool RemoveChild(string iframeNodeId) => false;
    public void DiscardChildren() { }
    public void Diagnose(string message) { }
    public int ChildCount => 0;
    public IReadOnlyList<string> Diagnostics => [];
}

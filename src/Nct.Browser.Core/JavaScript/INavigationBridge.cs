namespace Nct.Browser.Core.JavaScript;

/// <summary>
/// The host side of script-initiated navigation (the window.location
/// surface). The bindings never navigate on their own: they ask the
/// bridge, which resolves relative URLs against the page's final
/// URL and ignores requests from a superseded page context. A null
/// bridge (the CLI) leaves location uninstalled, like fetch without
/// a network bridge.
/// </summary>
public interface INavigationBridge
{
    /// <summary>The page's current (final, post-redirect) URL, or null.</summary>
    string? CurrentUrl { get; }

    /// <summary>Navigate to a possibly-relative URL. Fire-and-forget:
    /// the current script keeps running; the document is replaced
    /// when the navigation publishes.</summary>
    void Navigate(string url);

    /// <summary>The number of session-history entries in this
    /// browsing context (the view owns the list; documents and
    /// same-document pushState entries share it).</summary>
    int HistoryLength { get; }

    /// <summary>The current entry's history state, serialized with
    /// JSON.stringify by the bindings that stored it, or null when
    /// the entry carries no state. State crosses document
    /// replacement in this serialized form — the structured-clone
    /// subset this browser supports (see the API programme record).</summary>
    string? HistoryStateJson { get; }

    /// <summary>Appends a same-document history entry. The URL, when
    /// given, resolves against the current entry's URL and must be
    /// same-origin with it; violations throw HistoryBridgeException
    /// with the SecurityError name.</summary>
    void PushHistoryState(string? stateJson, string? url);

    /// <summary>Replaces the current entry's state and URL, under
    /// the same rules as PushHistoryState.</summary>
    void ReplaceHistoryState(string? stateJson, string? url);

    /// <summary>Traverses session history by delta (back is -1).
    /// Fire-and-forget like Navigate: same-document traversals are
    /// queued onto the page's task queue; cross-document traversals
    /// run the navigation pipeline and restore the target entry.</summary>
    void TraverseHistory(int delta);
}

/// <summary>A history operation the bridge refused, carrying the
/// DOMException name the bindings should raise (SecurityError for
/// cross-origin state URLs).</summary>
public sealed class HistoryBridgeException(string errorName, string message) : Exception(message)
{
    public string ErrorName { get; } = errorName;
}

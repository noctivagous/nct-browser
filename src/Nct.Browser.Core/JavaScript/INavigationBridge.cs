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
}

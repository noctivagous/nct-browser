namespace Nct.Browser.App.Shell;

internal enum InternalPage { History, Bookmarks, Downloads, Settings, Diagnostics, Projects }

/// <summary>Recognizes shell-owned pages before any web navigation is started.
/// about:settings is the one exception: it opens the Settings overlay on the
/// Secondary Layer (§2.6) rather than a native page.</summary>
internal static class InternalPageRouter
{
    public static bool IsOverlay(InternalPage page) => page == InternalPage.Settings;

    public static InternalPage? Resolve(Uri uri)
    {
        if (!uri.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return null;
        return uri.AbsolutePath.ToLowerInvariant() switch
        {
            "history" => InternalPage.History,
            "bookmarks" => InternalPage.Bookmarks,
            "downloads" => InternalPage.Downloads,
            "settings" => InternalPage.Settings,
            "diagnostics" => InternalPage.Diagnostics,
            "projects" => InternalPage.Projects,
            _ => null
        };
    }
}

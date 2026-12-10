namespace Nct.Browser.App.Shell;

/// <summary>Paths belonging to one local browser profile.</summary>
internal sealed class ProfileStore
{
    public string Root { get; }
    public string SessionPath => Path.Combine(Root, "session.json");
    public string WebStoragePath => Path.Combine(Root, "storage.json");
    public string HistoryPath => Path.Combine(Root, "history.db");
    public string SettingsPath => Path.Combine(Root, "settings.json");
    public string BookmarksPath => Path.Combine(Root, "bookmarks.json");

    public ProfileStore(string? root = null)
    {
        Root = Path.GetFullPath(root ?? Environment.GetEnvironmentVariable("NCT_PROFILE_DIR") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NctBrowser"));
    }
}

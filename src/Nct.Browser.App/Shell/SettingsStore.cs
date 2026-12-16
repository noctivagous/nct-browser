using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App.Shell;

internal sealed record SearchEngineEntry(string Name, string Template);

internal sealed record BrowserSettings(
    string SearchUrlTemplate = "https://duckduckgo.com/?q={query}",
    string StartupBehavior = "restore",
    string Appearance = "system",
    string DownloadFolder = "",
    string MenuBarLayout = "vertical",
    string MenuBarOrientation = "vertical",
    string TabStripLayout = "vertical",
    string TabStripOrientation = "vertical",
    string ToolbarDensity = "compact",
    bool BookmarksBarVisible = true,
    List<SearchEngineEntry>? SearchEngines = null,
    string Homepage = "",
    string RiskyFileBehavior = "block",
    string SettingsLayout = "cards")
{
    public bool Equals(BrowserSettings? other) =>
        other is not null &&
        SearchUrlTemplate == other.SearchUrlTemplate &&
        StartupBehavior == other.StartupBehavior &&
        Appearance == other.Appearance &&
        DownloadFolder == other.DownloadFolder &&
        MenuBarLayout == other.MenuBarLayout &&
        MenuBarOrientation == other.MenuBarOrientation &&
        TabStripLayout == other.TabStripLayout &&
        TabStripOrientation == other.TabStripOrientation &&
        ToolbarDensity == other.ToolbarDensity &&
        BookmarksBarVisible == other.BookmarksBarVisible &&
        Homepage == other.Homepage &&
        RiskyFileBehavior == other.RiskyFileBehavior &&
        SettingsLayout == other.SettingsLayout &&
        (SearchEngines is null ? other.SearchEngines is null :
            other.SearchEngines is not null && SearchEngines.SequenceEqual(other.SearchEngines));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SearchUrlTemplate, StringComparer.Ordinal);
        hash.Add(StartupBehavior, StringComparer.Ordinal);
        hash.Add(Appearance, StringComparer.Ordinal);
        hash.Add(DownloadFolder, StringComparer.Ordinal);
        hash.Add(MenuBarLayout, StringComparer.Ordinal);
        hash.Add(MenuBarOrientation, StringComparer.Ordinal);
        hash.Add(TabStripLayout, StringComparer.Ordinal);
        hash.Add(TabStripOrientation, StringComparer.Ordinal);
        hash.Add(ToolbarDensity, StringComparer.Ordinal);
        hash.Add(BookmarksBarVisible);
        hash.Add(Homepage, StringComparer.Ordinal);
        hash.Add(RiskyFileBehavior, StringComparer.Ordinal);
        hash.Add(SettingsLayout, StringComparer.Ordinal);
        if (SearchEngines is not null)
            foreach (var engine in SearchEngines)
                hash.Add(engine);
        return hash.ToHashCode();
    }
}

internal sealed class SettingsStore(ProfileStore profile)
{
    public static IReadOnlyList<SearchEngineEntry> DefaultEngines() =>
    [
        new("DuckDuckGo", "https://duckduckgo.com/?q={query}"),
        new("Google", "https://www.google.com/search?q={query}"),
        new("Bing", "https://www.bing.com/search?q={query}"),
    ];

    public BrowserSettings Read()
    {
        try
        {
            if (!File.Exists(profile.SettingsPath)) return WithDefaults(new BrowserSettings());
            var settings = JsonSerializer.Deserialize<BrowserSettings>(File.ReadAllText(profile.SettingsPath));
            return settings is not null && IsValid(settings) ? WithDefaults(settings) : WithDefaults(new BrowserSettings());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            BrowserDebugLog.LogException("settings", ex);
            return WithDefaults(new BrowserSettings());
        }
    }

    public static bool IsValid(BrowserSettings settings) =>
        IsSearchTemplate(settings.SearchUrlTemplate) &&
        settings.StartupBehavior is "restore" or "new-tab" &&
        settings.Appearance is "system" or "light" or "dark" &&
        settings.DownloadFolder is { } folder && (folder.Length == 0 || Path.IsPathFullyQualified(folder)) &&
        settings.MenuBarLayout is "horizontal" or "vertical" &&
        settings.MenuBarOrientation is "horizontal" or "vertical" &&
        settings.TabStripLayout is "horizontal" or "vertical" &&
        settings.TabStripOrientation is "horizontal" or "vertical" &&
        settings.ToolbarDensity is "comfortable" or "compact" &&
        settings.Homepage is { } homepage && (homepage.Length == 0 || IsWebUrl(homepage)) &&
        settings.RiskyFileBehavior is "block" or "allow" &&
        settings.SettingsLayout is "cards" or "rows" &&
        (settings.SearchEngines is null || settings.SearchEngines.All(entry =>
            entry is { Name: { Length: > 0 }, Template: not null } && IsSearchTemplate(entry.Template)));

    public static bool IsSearchTemplate(string? template) =>
        template is not null && template.Contains("{query}", StringComparison.Ordinal) &&
        Uri.TryCreate(template.Replace("{query}", "test", StringComparison.Ordinal), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    public static bool IsWebUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static BrowserSettings WithDefaults(BrowserSettings settings) =>
        settings.SearchEngines is null ? settings with { SearchEngines = [.. DefaultEngines()] } : settings;

    public void Write(BrowserSettings settings)
    {
        settings = WithDefaults(settings);
        if (!IsValid(settings)) throw new ArgumentException("Settings contain an unknown or malformed value.", nameof(settings));
        Directory.CreateDirectory(profile.Root);
        var temporary = profile.SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            File.Move(temporary, profile.SettingsPath, true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

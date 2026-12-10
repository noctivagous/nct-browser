using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App.Shell;

internal sealed record BrowserSettings(
    string SearchUrlTemplate = "https://duckduckgo.com/?q={query}",
    string StartupBehavior = "restore",
    string Appearance = "system",
    string DownloadFolder = "");

internal sealed class SettingsStore(ProfileStore profile)
{
    public BrowserSettings Read()
    {
        try
        {
            if (!File.Exists(profile.SettingsPath)) return new BrowserSettings();
            var settings = JsonSerializer.Deserialize<BrowserSettings>(File.ReadAllText(profile.SettingsPath));
            return settings is not null && IsValid(settings) ? settings : new BrowserSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            BrowserDebugLog.LogException("settings", ex);
            return new BrowserSettings();
        }
    }

    public static bool IsValid(BrowserSettings settings) =>
        settings.SearchUrlTemplate is { } template && template.Contains("{query}", StringComparison.Ordinal) &&
        Uri.TryCreate(template.Replace("{query}", "test", StringComparison.Ordinal), UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
        settings.StartupBehavior is "restore" or "new-tab" &&
        settings.Appearance is "system" or "light" or "dark" &&
        settings.DownloadFolder is { } folder && (folder.Length == 0 || Path.IsPathFullyQualified(folder));

    public void Write(BrowserSettings settings)
    {
        if (!IsValid(settings)) throw new ArgumentException("Search URL must be HTTP(S) and contain {query}.", nameof(settings));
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

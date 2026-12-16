namespace Nct.Browser.App.Shell;

/// <summary>A Settings hierarchy entry. Placeholder sections are named,
/// placed, and visibly marked — they carry no controls that pretend
/// to work.</summary>
internal sealed record SettingsSection(string Id, string Title, string? Description, bool IsPlaceholder, IReadOnlyList<SettingsSection>? Children = null);

/// <summary>The settled Settings hierarchy (Phase 2.5). The overlay
/// renders this; later phases fill their own sections in place.</summary>
internal static class SettingsCatalog
{
    public static IReadOnlyList<SettingsSection> Sections { get; } =
    [
        new("interface", "User Interface", null, false,
        [
            new("menu-bar", "App Menu Bar", "Horizontal (conventional) or vertical down the left edge; vertical text flows upright, never rotated.", false),
            new("tabs-layout", "Tabs", "Top strip or vertical tabs down the left edge; vertical text flows upright, never rotated.", false),
            new("appearance", "Appearance", null, false),
        ]),
        new("browsing", "Browsing", null, false),
        new("privacy", "Privacy & Data", "Synthetic-default privacy (§7) is not built yet; its sections below are reserved.", false,
        [
            new("fingerprint", "Fingerprint posture", "Fixed persona vs per-session noise. Not built (§7.1).", true),
            new("location", "Preset location", "City-level preset used for synthetic geolocation. Not built (§7.1).", true),
            new("pinned", "Pinned-site list", "Origins with persistent storage and real devices. Not built (§7.3).", true),
            new("recent-access", "Recent-access record", "Which sites requested which devices, and when. Not built (§7.2).", true),
            new("cookies", "Cookie and storage policy", "Beyond clearing data below: no per-site policy UI yet.", true),
        ]),
        new("downloads", "Downloads & Files", null, false),
        new("accessibility", "Accessibility & Language", "Only English is available; the rows below are reserved.", false,
        [
            new("language", "UI and content language", "English is the only language available.", true),
            new("spellcheck", "Spell check", "No spell checker is integrated.", true),
            new("fonts", "Font substitution", "Serif/sans-serif/monospace defaults and minimum size. No font preferences exist yet.", true),
            new("contrast", "Forced colours / high contrast", "Follows the OS; no in-browser override.", true),
            new("motion", "Reduce motion", "No animation toggle exists yet.", true),
        ]),
        new("system", "System & Advanced", null, false,
        [
            new("proxy", "Proxy and network", "Uses direct connections; no proxy or certificate UI.", true),
            new("certificates", "Certificates", "No certificate manager yet.", true),
            new("flags", "Flags and experiments", "No experimental flags yet.", true),
        ]),
        new("ai", "AI Service Providers + Keys", "No providers are configured. Nothing here sends data anywhere.", true),
        new("bimodal", "Bimodal", "Converted-tool surfaces. Neither is built.", true,
        [
            new("keypilot", "KeyPilot", "Converted KeyPilot features. Not built.", true),
            new("overlaygrid", "OverlayGrid", "Converted NPSurfer features. Not built.", true),
        ]),
        new("file-rendering", "File Rendering", "A file viewer registry: binaries for rendering, binaries or scripts for viewers/editors. No format renders yet — this registry only records entries, by category, as Renderers | Viewers | Editors.", false,
        [
            new("renderers", "Renderers", "Render the file extension in the page. None registered.", true),
            new("viewers", "Viewers", "View the file in a separate tab; switch between viewers and choose a default.", true),
            new("editors", "Editors", "Edit the file in a separate tab.", true),
        ]),
        new("runners", "Script Runners", null, false,
        [
            new("javascript", "JavaScript (<script>)", "JavaScriptCore: the engine's runner.", false),
            new("python", "Python (<python>)", "No Python runtime is integrated.", true),
            new("lua", "Lua (<lua>)", "No Lua runtime is integrated.", true),
        ]),
    ];

    public static SettingsSection? Find(string id)
    {
        foreach (var section in Sections)
        {
            if (section.Id == id) return section;
            var child = section.Children?.FirstOrDefault(child => child.Id == id);
            if (child is not null) return child;
        }
        return null;
    }
}

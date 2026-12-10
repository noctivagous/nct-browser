namespace Nct.Browser.App.Shell;

internal sealed record ClearDataSelection(bool History, bool Omnibox, bool SiteData);

/// <summary>Settings as a Viewport-Bound Secondary Layer overlay:
/// master-detail over the live page. Live sections edit a draft and
/// save through the profile store; placeholder sections are named
/// and marked, with no working controls.</summary>
internal sealed class SettingsOverlay : ContentView
{
    private readonly SettingsStore store;
    private readonly FileRendererStore renderers;
    private readonly Action<BrowserSettings> changed;
    private readonly Func<ClearDataSelection, Task> clearData;
    private readonly Func<Task> openDiagnostics;
    private readonly Action close;
    private readonly string versionText;
    private readonly bool javaScriptAvailable;
    private BrowserSettings draft;
    private string selectedId = "interface";
    private readonly CollectionView categories = new()
    {
        SelectionMode = SelectionMode.Single,
        ItemTemplate = new DataTemplate(() =>
        {
            var label = new Label { VerticalOptions = LayoutOptions.Center, Padding = new Thickness(8, 10) };
            label.SetBinding(Label.TextProperty, "Title");
            return label;
        }),
    };
    private readonly VerticalStackLayout detailBody = new() { Spacing = 10 };
    private readonly Label status = new();
    private readonly Button saveButton = new() { Text = "Save settings" };

    public SettingsOverlay(SettingsStore store, FileRendererStore renderers, BrowserSettings current,
        Action<BrowserSettings> changed, Func<ClearDataSelection, Task> clearData, Func<Task> openDiagnostics,
        Action close, string versionText, bool javaScriptAvailable)
    {
        this.store = store;
        this.renderers = renderers;
        this.changed = changed;
        this.clearData = clearData;
        this.openDiagnostics = openDiagnostics;
        this.close = close;
        this.versionText = versionText;
        this.javaScriptAvailable = javaScriptAvailable;
        draft = current;
        categories.ItemsSource = SettingsCatalog.Sections;
        categories.SelectionChanged += (_, _) =>
        {
            if (categories.SelectedItem is SettingsSection section) { selectedId = section.Id; RenderDetail(); }
        };
        var closeButton = new Button { Text = "Close" };
        closeButton.Clicked += (_, _) => close();
        saveButton.Clicked += (_, _) => SaveDraft();
        var detail = new Grid
        {
            RowDefinitions = new RowDefinitionCollection { new() { Height = GridLength.Star }, new() { Height = GridLength.Auto } },
            Children = { new ScrollView { Content = detailBody, Padding = new Thickness(4, 0, 12, 0) } },
        };
        detail.SetRow(detail.Children[0], 0);
        var saveBar = new HorizontalStackLayout
        {
            Spacing = 12, Padding = new Thickness(0, 8, 0, 0),
            Children = { saveButton, status },
        };
        detail.Children.Add(saveBar);
        detail.SetRow(saveBar, 1);
        var panes = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection { new() { Width = new GridLength(200) }, new() { Width = GridLength.Star } },
            ColumnSpacing = 16,
            Children = { categories, detail },
        };
        panes.SetColumn(detail, 1);
        Content = new Grid
        {
            Padding = 20,
            RowDefinitions = new RowDefinitionCollection { new() { Height = GridLength.Auto }, new() { Height = GridLength.Star } },
            Children =
            {
                new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Settings", FontSize = 24 }, closeButton } },
                panes,
            },
        };
        ((Grid)Content).SetRow(panes, 1);
        RenderDetail();
    }

    public void Refresh(BrowserSettings current) { draft = current; RenderDetail(); }

    internal static string DefaultDownloadFolder() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private void SaveDraft()
    {
        try
        {
            store.Write(draft);
            changed(draft);
            status.Text = "Settings saved.";
        }
        catch (Exception ex) { status.Text = $"Settings not saved: {ex.Message}"; }
    }

    private static Label Heading(string text) => new() { Text = text, FontSize = 20 };
    private static Label Note(string text) => new() { Text = text, FontSize = 12, TextColor = Colors.Grey };

    private static View PlaceholderRow(string title, string description) => new VerticalStackLayout
    {
        Spacing = 2,
        Children =
        {
            new Label { Text = title, FontAttributes = FontAttributes.Bold },
            new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new Label { Text = "Not yet active", FontSize = 12, TextColor = Colors.DarkOrange },
                    new Label { Text = description, FontSize = 12, TextColor = Colors.Grey },
                }
            },
        }
    };

    private Picker EnumPicker(string title, string[] options, int selected, Action<int> onChange)
    {
        var picker = new Picker { Title = title, ItemsSource = options, SelectedIndex = selected };
        picker.SelectedIndexChanged += (_, _) => { if (picker.SelectedIndex >= 0) onChange(picker.SelectedIndex); };
        return picker;
    }

    private void RenderDetail()
    {
        detailBody.Children.Clear();
        status.Text = "";
        var section = SettingsCatalog.Find(selectedId) ?? SettingsCatalog.Sections[0];
        detailBody.Children.Add(Heading(section.Title));
        if (section.Description is not null) detailBody.Children.Add(Note(section.Description));
        switch (section.Id)
        {
            case "interface": RenderInterface(); break;
            case "browsing": RenderBrowsing(); break;
            case "privacy": RenderPrivacy(); break;
            case "downloads": RenderDownloads(); break;
            case "system": RenderSystem(); break;
            case "ai": detailBody.Children.Add(PlaceholderRow("AI providers", "No providers are configured. Nothing here sends data anywhere.")); break;
            case "bimodal":
                detailBody.Children.Add(PlaceholderRow("KeyPilot", "Converted KeyPilot features. Not built."));
                detailBody.Children.Add(PlaceholderRow("OverlayGrid", "Converted NPSurfer features. Not built."));
                break;
            case "file-rendering": RenderFileRendering(); break;
            case "runners": RenderRunners(); break;
            default:
                if (section.IsPlaceholder) detailBody.Children.Add(PlaceholderRow(section.Title, section.Description ?? "Not built yet."));
                else if ((section.Children ?? []).Count == 0) detailBody.Children.Add(Note("No settings here yet."));
                break;
        }
        // Sections that render their own content inline are excluded;
        // everywhere else, children are reserved placeholders.
        if (section.Id is not ("interface" or "runners"))
            foreach (var child in section.Children ?? [])
                detailBody.Children.Add(PlaceholderRow(child.Title, child.Description ?? "Not built yet."));
    }

    private void RenderInterface()
    {
        detailBody.Children.Add(Heading("App Menu Bar"));
        detailBody.Children.Add(EnumPicker("Layout", ["Horizontal (conventional)", "Vertical"], draft.MenuBarLayout == "vertical" ? 1 : 0,
            index => draft = draft with { MenuBarLayout = index == 1 ? "vertical" : "horizontal" }));
        if (draft.MenuBarLayout == "vertical")
            detailBody.Children.Add(Note("A vertical menu bar is not implemented yet; the bar stays horizontal."));
        detailBody.Children.Add(EnumPicker("Text flow (for a vertical bar)", ["Horizontal", "Vertical"], draft.MenuBarOrientation == "vertical" ? 1 : 0,
            index => draft = draft with { MenuBarOrientation = index == 1 ? "vertical" : "horizontal" }));
        detailBody.Children.Add(Heading("Tabs"));
        detailBody.Children.Add(EnumPicker("Layout", ["Horizontal", "Vertical"], draft.TabStripLayout == "vertical" ? 1 : 0,
            index => draft = draft with { TabStripLayout = index == 1 ? "vertical" : "horizontal" }));
        if (draft.TabStripLayout == "vertical")
            detailBody.Children.Add(Note("Vertical tabs are not implemented yet; the strip stays horizontal."));
        detailBody.Children.Add(EnumPicker("Text flow (for vertical tabs)", ["Horizontal", "Vertical"], draft.TabStripOrientation == "vertical" ? 1 : 0,
            index => draft = draft with { TabStripOrientation = index == 1 ? "vertical" : "horizontal" }));
        detailBody.Children.Add(Heading("Appearance"));
        detailBody.Children.Add(EnumPicker("Theme", ["System", "Light", "Dark"], draft.Appearance switch { "light" => 1, "dark" => 2, _ => 0 },
            index => draft = draft with { Appearance = index == 1 ? "light" : index == 2 ? "dark" : "system" }));
        detailBody.Children.Add(EnumPicker("Toolbar density", ["Comfortable", "Compact"], draft.ToolbarDensity == "compact" ? 1 : 0,
            index => draft = draft with { ToolbarDensity = index == 1 ? "compact" : "comfortable" }));
        var bar = new CheckBox { IsChecked = draft.BookmarksBarVisible };
        bar.CheckedChanged += (_, _) => draft = draft with { BookmarksBarVisible = bar.IsChecked };
        detailBody.Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { bar, new Label { Text = "Show bookmarks bar", VerticalOptions = LayoutOptions.Center } } });
        detailBody.Children.Add(PlaceholderRow("Default page font size", "No page font-size setting exists yet."));
    }

    private void RenderBrowsing()
    {
        detailBody.Children.Add(Heading("Search engines"));
        detailBody.Children.Add(Note("The default engine answers the omnibox and the new-tab box. Order is the picker order."));
        var engines = draft.SearchEngines ?? [];
        for (int i = 0; i < engines.Count; i++)
        {
            var entry = engines[i];
            var line = new Label
            {
                Text = (entry.Template == draft.SearchUrlTemplate ? "● " : "○ ") + $"{entry.Name} — {entry.Template}",
                VerticalOptions = LayoutOptions.Center,
            };
            var makeDefault = new Button { Text = "Default", Padding = new Thickness(8, 2) };
            makeDefault.Clicked += (_, _) =>
            {
                draft = draft with { SearchUrlTemplate = entry.Template };
                RenderDetail();
            };
            var row = new HorizontalStackLayout { Spacing = 8, Children = { line, makeDefault } };
            if (i > 0)
            {
                var up = new Button { Text = "↑", Padding = new Thickness(8, 2) };
                var at = i;
                up.Clicked += (_, _) =>
                {
                    var list = draft.SearchEngines?.ToList() ?? [];
                    (list[at], list[at - 1]) = (list[at - 1], list[at]);
                    draft = draft with { SearchEngines = list };
                    RenderDetail();
                };
                row.Children.Add(up);
            }
            if (engines.Count > 1)
            {
                var remove = new Button { Text = "Remove", Padding = new Thickness(8, 2) };
                remove.Clicked += (_, _) =>
                {
                    var list = draft.SearchEngines?.ToList() ?? [];
                    list.RemoveAll(candidate => candidate.Name == entry.Name && candidate.Template == entry.Template);
                    var nextDefault = draft.SearchUrlTemplate == entry.Template
                        ? list.FirstOrDefault()?.Template ?? draft.SearchUrlTemplate
                        : draft.SearchUrlTemplate;
                    draft = draft with { SearchEngines = list, SearchUrlTemplate = nextDefault };
                    RenderDetail();
                };
                row.Children.Add(remove);
            }
            detailBody.Children.Add(row);
        }
        var nameEntry = new Entry { Placeholder = "Engine name", WidthRequest = 140 };
        var templateEntry = new Entry { Placeholder = "https://example.com/search?q={query}", WidthRequest = 260, Keyboard = Keyboard.Url };
        var add = new Button { Text = "Add engine" };
        add.Clicked += (_, _) =>
        {
            var name = nameEntry.Text?.Trim() ?? "";
            var template = templateEntry.Text?.Trim() ?? "";
            if (name.Length == 0 || !SettingsStore.IsSearchTemplate(template)) { status.Text = "A name and a search URL with {query} are required."; return; }
            var list = draft.SearchEngines?.ToList() ?? [];
            if (list.Any(candidate => candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { status.Text = "That engine name already exists."; return; }
            list.Add(new SearchEngineEntry(name, template));
            draft = draft with { SearchEngines = list };
            status.Text = "";
            RenderDetail();
        };
        detailBody.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { nameEntry, templateEntry, add } });
        detailBody.Children.Add(Heading("Startup and homepage"));
        detailBody.Children.Add(EnumPicker("Startup", ["Restore previous session", "Open a new tab"], draft.StartupBehavior == "new-tab" ? 1 : 0,
            index => draft = draft with { StartupBehavior = index == 1 ? "new-tab" : "restore" }));
        var homepage = new Entry { Text = draft.Homepage, Placeholder = "Homepage (empty = built-in new-tab page)", Keyboard = Keyboard.Url };
        homepage.TextChanged += (_, _) => draft = draft with { Homepage = homepage.Text?.Trim() ?? "" };
        detailBody.Children.Add(new Label { Text = "Homepage" });
        detailBody.Children.Add(homepage);
    }

    private void RenderPrivacy()
    {
        detailBody.Children.Add(Heading("Clear browsing data"));
        var history = new CheckBox();
        var omnibox = new CheckBox();
        var siteData = new CheckBox();
        var clear = new Button { Text = "Clear selected data" };
        clear.Clicked += async (_, _) =>
        {
            var selection = new ClearDataSelection(history.IsChecked, omnibox.IsChecked, siteData.IsChecked);
            if (!selection.History && !selection.Omnibox && !selection.SiteData) { status.Text = "Select data to clear."; return; }
            try
            {
                clear.IsEnabled = false;
                await clearData(selection);
                history.IsChecked = omnibox.IsChecked = siteData.IsChecked = false;
                status.Text = "Selected data cleared.";
            }
            catch (Exception ex) { status.Text = $"Some data could not be cleared: {ex.Message}"; }
            finally { clear.IsEnabled = true; }
        };
        detailBody.Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { history, new Label { Text = "Browsing history", VerticalOptions = LayoutOptions.Center } } });
        detailBody.Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { omnibox, new Label { Text = "Omnibox recent entries", VerticalOptions = LayoutOptions.Center } } });
        detailBody.Children.Add(new HorizontalStackLayout { Spacing = 6, Children = { siteData, new Label { Text = "Cookies and web storage", VerticalOptions = LayoutOptions.Center } } });
        detailBody.Children.Add(clear);
    }

    private void RenderDownloads()
    {
        detailBody.Children.Add(Heading("Downloads folder"));
        var folder = new Entry { Text = string.IsNullOrEmpty(draft.DownloadFolder) ? DefaultDownloadFolder() : draft.DownloadFolder };
        folder.TextChanged += (_, _) => draft = draft with { DownloadFolder = folder.Text?.Trim() ?? "" };
        var choose = new Button { Text = "Choose folder" };
        choose.Clicked += async (_, _) =>
        {
            try
            {
                if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native) throw new InvalidOperationException("Window is unavailable.");
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(native));
                var selected = await picker.PickSingleFolderAsync();
                if (selected is not null) { folder.Text = selected.Path; draft = draft with { DownloadFolder = selected.Path }; }
            }
            catch (Exception ex) { status.Text = $"Could not select folder: {ex.Message}"; }
        };
        detailBody.Children.Add(folder);
        detailBody.Children.Add(choose);
        detailBody.Children.Add(Heading("Download behaviour"));
        detailBody.Children.Add(EnumPicker("Risky file types", ["Block and ask (Keep to override)", "Allow"], draft.RiskyFileBehavior == "allow" ? 1 : 0,
            index => draft = draft with { RiskyFileBehavior = index == 1 ? "allow" : "block" }));
    }

    private void RenderSystem()
    {
        var diagnostics = new Button { Text = "Open diagnostics (about:diagnostics)" };
        diagnostics.Clicked += (_, _) => _ = openDiagnostics();
        detailBody.Children.Add(diagnostics);
        var reset = new Button { Text = "Reset all settings to defaults" };
        reset.Clicked += (_, _) =>
        {
            try
            {
                draft = new BrowserSettings();
                store.Write(draft);
                changed(draft);
                RenderDetail();
                status.Text = "Settings reset to defaults.";
            }
            catch (Exception ex) { status.Text = $"Settings could not be reset: {ex.Message}"; }
        };
        detailBody.Children.Add(reset);
        detailBody.Children.Add(Heading("About"));
        detailBody.Children.Add(new Label { Text = versionText });
        detailBody.Children.Add(Note("No updater in this build; fetch updates from the repository."));
    }

    private void RenderRunners()
    {
        var state = new Label
        {
            Text = javaScriptAvailable ? "JavaScript (<script>) — JavaScriptCore: enabled" : "JavaScript (<script>) — JavaScriptCore: unavailable in this build",
            FontAttributes = FontAttributes.Bold,
        };
        detailBody.Children.Add(state);
        detailBody.Children.Add(PlaceholderRow("Python (<python>)", "No Python runtime is integrated; disabled."));
        detailBody.Children.Add(PlaceholderRow("Lua (<lua>)", "No Lua runtime is integrated; disabled."));
    }

    private void RenderFileRendering()
    {
        IReadOnlyList<FileRendererEntry> entries;
        try { entries = renderers.Read(); }
        catch (Exception ex) { status.Text = $"Registry unavailable: {ex.Message}"; return; }
        foreach (var group in FileRendererStore.Categories)
        {
            var groupEntries = entries.Where(entry => entry.Category == group).ToArray();
            detailBody.Children.Add(Heading(char.ToUpperInvariant(group[0]) + group[1..]));
            var viewers = groupEntries.Where(entry => entry.Role == "Viewer").ToArray();
            if (viewers.Length > 0)
            {
                detailBody.Children.Add(new Label { Text = "Default viewer" });
                var defaults = new Picker { ItemsSource = viewers.Select(entry => entry.Name).ToArray() };
                defaults.SelectedIndex = Math.Max(0, Array.FindIndex(viewers, entry => entry.DefaultViewer));
                defaults.SelectedIndexChanged += (_, _) =>
                {
                    if (defaults.SelectedIndex < 0) return;
                    try { renderers.SetDefaultViewer(group, viewers[defaults.SelectedIndex].Id); status.Text = ""; }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                detailBody.Children.Add(defaults);
            }
            foreach (var entry in groupEntries)
            {
                var item = entry;
                var line = new Label
                {
                    Text = $"{item.Role}: {item.Name} — {item.Command}" + (item.DefaultViewer ? " (default)" : ""),
                    VerticalOptions = LayoutOptions.Center,
                };
                var remove = new Button { Text = "Remove", Padding = new Thickness(8, 2) };
                remove.Clicked += (_, _) =>
                {
                    try { renderers.Remove(item.Id); status.Text = ""; RenderDetail(); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                detailBody.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { line, remove } });
            }
            if (groupEntries.Length == 0) detailBody.Children.Add(Note("Nothing registered."));
        }
        detailBody.Children.Add(Heading("Register a renderer, viewer, or editor"));
        detailBody.Children.Add(Note("Entries are recorded only. Nothing here executes a renderer yet."));
        var category = new Picker { Title = "Category", ItemsSource = FileRendererStore.Categories.ToArray() };
        category.SelectedIndex = 1;
        var role = new Picker { Title = "Role", ItemsSource = FileRendererStore.Roles.ToArray() };
        role.SelectedIndex = 1;
        var nameEntry = new Entry { Placeholder = "Name", WidthRequest = 140 };
        var commandEntry = new Entry { Placeholder = "Binary or script path", WidthRequest = 260 };
        var add = new Button { Text = "Add entry" };
        add.Clicked += (_, _) =>
        {
            try
            {
                renderers.Add(
                    FileRendererStore.Categories[Math.Max(0, category.SelectedIndex)],
                    FileRendererStore.Roles[Math.Max(0, role.SelectedIndex)],
                    nameEntry.Text?.Trim() ?? "",
                    commandEntry.Text?.Trim() ?? "");
                status.Text = "";
                RenderDetail();
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        detailBody.Children.Add(category);
        detailBody.Children.Add(role);
        detailBody.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { nameEntry, commandEntry, add } });
    }
}

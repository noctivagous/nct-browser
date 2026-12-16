namespace Nct.Browser.App.Shell;

internal sealed record ClearDataSelection(bool History, bool Omnibox, bool SiteData);

/// <summary>Settings as a Viewport-Bound Secondary Layer overlay (10pt inset
/// on every side, over the live page): master–detail, detail pages as shaded
/// group-panel cards with green-square mono-cap headings flowing in multiple
/// columns, and a segmented control switching the detail pages between Cards
/// (default) and Rows. Live sections edit a draft that commits through the
/// profile store; placeholder sections are named and marked, with no working
/// controls.</summary>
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
    private readonly VerticalStackLayout categories = new() { Spacing = 2 };
    private readonly FlexLayout cards = new()
    {
        Direction = Microsoft.Maui.Layouts.FlexDirection.Row,
        Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap,
        AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Start,
        JustifyContent = Microsoft.Maui.Layouts.FlexJustify.Start,
    };
    private readonly Label status = new();
    private readonly Button saveButton = new() { Text = "Save settings" };
    private string layoutMode = "cards";

    public string LayoutMode
    {
        get => layoutMode;
        set
        {
            layoutMode = value == "rows" ? "rows" : "cards";
            PaintLayoutMode();
        }
    }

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
        layoutMode = current.SettingsLayout == "rows" ? "rows" : "cards";
        NctSkin.ApplyButton(saveButton, primary: true);
        var closeButton = new Button { Text = "✕ Close" };
        NctSkin.ApplyButton(closeButton);
        closeButton.Clicked += (_, _) => close();
        saveButton.Clicked += (_, _) => CommitDraft("Settings saved.");
        status.FontSize = 12;
        status.TextColor = NctSkin.Muted;
        var heading = new HorizontalStackLayout { Spacing = 9, Padding = new Thickness(8, 2, 8, 10) };
        heading.Children.Add(new BoxView { WidthRequest = 9, HeightRequest = 9, Color = NctSkin.Green, VerticalOptions = LayoutOptions.Center });
        heading.Children.Add(new Label
        {
            Text = "SETTINGS", FontFamily = NctSkin.FontDisplay, FontSize = 13,
            FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink,
        });
        var side = new VerticalStackLayout { Spacing = 2 };
        side.Children.Add(heading);
        side.Children.Add(categories);
        var sideScroll = new ScrollView { Content = side, WidthRequest = 218 };
        var detail = new Grid
        {
            RowDefinitions = new RowDefinitionCollection { new() { Height = GridLength.Star }, new() { Height = GridLength.Auto } },
            ColumnSpacing = 0,
        };
        var detailScroll = new ScrollView { Padding = new Thickness(18, 18, 20, 18) };
        detailScroll.Content = cards;
        detail.Children.Add(detailScroll);
        detail.SetRow(detailScroll, 0);
        var saveBar = new HorizontalStackLayout
        {
            Spacing = 12, Padding = new Thickness(18, 8, 18, 0),
            Children = { saveButton, status },
        };
        detail.Children.Add(saveBar);
        detail.SetRow(saveBar, 1);
        var panes = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection { new() { Width = 218 }, new() { Width = GridLength.Star } },
            ColumnSpacing = 0,
            Children = { sideScroll, detail },
        };
        panes.SetColumn(detail, 1);
        var shell = new Border
        {
            Content = panes,
            Background = NctSkin.B("NctWindowBrush"),
            Stroke = Colors.Black,
            StrokeThickness = 2,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
        };
        Content = shell;
        RenderCategories();
        RenderDetail();
    }

    public void Refresh(BrowserSettings current)
    {
        draft = current;
        layoutMode = current.SettingsLayout == "rows" ? "rows" : "cards";
        RenderDetail();
    }

    public void ShowCategory(string id)
    {
        if (SettingsCatalog.Find(id) is not null) selectedId = id;
        RenderCategories();
        RenderDetail();
    }

    internal static string DefaultDownloadFolder() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private void CommitDraft(string message)
    {
        try
        {
            store.Write(draft);
            changed(draft);
            layoutMode = draft.SettingsLayout == "rows" ? "rows" : "cards";
            status.Text = message;
            RenderCategories();
            RenderDetail();
        }
        catch (Exception ex) { status.Text = $"Settings not saved: {ex.Message}"; }
    }

    private static HorizontalStackLayout Kicker(string text)
    {
        var row = new HorizontalStackLayout { Spacing = 8 };
        row.Children.Add(new BoxView { WidthRequest = 6, HeightRequest = 6, Color = NctSkin.Green, VerticalOptions = LayoutOptions.Center });
        row.Children.Add(new Label
        {
            Text = text.ToUpperInvariant(), FontFamily = NctSkin.FontMono, FontSize = 10,
            TextColor = NctSkin.Muted,
        });
        return row;
    }

    private static Label Heading(string text) => new()
    {
        Text = text, FontFamily = NctSkin.FontDisplay, FontSize = 19,
        FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink,
    };

    private static Label Note(string text) => new() { Text = text, FontSize = 12, TextColor = NctSkin.Muted };

    private static View PlaceholderRow(string title, string description) => new VerticalStackLayout
    {
        Spacing = 2, Padding = new Thickness(0, 8),
        Children =
        {
            new Label { Text = title, FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink, FontFamily = NctSkin.FontUi, FontSize = 13 },
            new HorizontalStackLayout
            {
                Spacing = 6,
                Children =
                {
                    new Label { Text = "SOON", FontSize = 9.5, FontFamily = NctSkin.FontMono, TextColor = NctSkin.Muted, Background = NctSkin.C("NctChrome2"), Padding = new Thickness(7, 2) },
                    new Label { Text = description, FontSize = 12, TextColor = NctSkin.Muted },
                }
            },
        }
    };

    private static View SoonPill() => new Label
    {
        Text = "SOON", FontSize = 9.5, FontFamily = NctSkin.FontMono,
        TextColor = NctSkin.Muted, Background = NctSkin.C("NctChrome2"), Padding = new Thickness(7, 2),
    };

    private View Seg(string label, string description, IReadOnlyList<(string Value, string Label)> options, string current, Action<string> onChange)
    {
        var seg = new NctSegmented();
        seg.Setup(label, options, current);
        seg.Selected += value =>
        {
            onChange(value);
            CommitDraft("Settings saved.");
        };
        var row = new VerticalStackLayout { Spacing = 4, Padding = new Thickness(0, 8) };
        row.Children.Add(new Label { Text = label, FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink, FontFamily = NctSkin.FontUi, FontSize = 13 });
        if (description.Length > 0)
            row.Children.Add(new Label { Text = description, FontSize = 12, TextColor = NctSkin.Muted });
        row.Children.Add(seg);
        return row;
    }

    private Border GroupCard(string heading, params View[] body)
    {
        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.Children.Add(Kicker(heading));
        foreach (var child in body) stack.Children.Add(child);
        var card = NctSkin.Panel();
        card.Padding = 12;
        card.Content = stack;
        FlexLayout.SetBasis(card, new Microsoft.Maui.Layouts.FlexBasis(0.5f, true));
        FlexLayout.SetGrow(card, 1);
        card.MinimumWidthRequest = 300;
        return card;
    }

    private readonly List<Border> groupCards = [];

    private void AddGroup(string heading, params View[] body)
    {
        var card = GroupCard(heading, body);
        groupCards.Add(card);
        cards.Children.Add(card);
    }

    private void PaintLayoutMode()
    {
        // One set of group panels serves both layouts: Cards flow two-up,
        // Rows stack full-width (the artifact's rows-mode keeps the shaded
        // panels, stacked).
        foreach (var card in groupCards)
        {
            FlexLayout.SetBasis(card, new Microsoft.Maui.Layouts.FlexBasis(layoutMode == "rows" ? 1f : 0.5f, true));
            FlexLayout.SetGrow(card, 1);
        }
    }

    private void RenderCategories()
    {
        categories.Children.Clear();
        foreach (var section in SettingsCatalog.Sections)
        {
            var button = new NctRailButton { Vertical = false, Selected = section.Id == selectedId };
            button.Label = section.Title + (section.IsPlaceholder ? "   SOON" : "");
            var captured = section.Id;
            button.Clicked += (_, _) => { selectedId = captured; RenderCategories(); RenderDetail(); };
            button.Refresh();
            categories.Children.Add(button);
        }
    }

    private void RenderDetail()
    {
        cards.Children.Clear();
        groupCards.Clear();
        status.Text = "";
        var section = SettingsCatalog.Find(selectedId) ?? SettingsCatalog.Sections[0];
        var title = Heading(section.Title);
        var sub = section.Description is not null ? Note(section.Description) : null;
        var headCard = new VerticalStackLayout { Spacing = 4 };
        headCard.Children.Add(title);
        if (sub is not null) headCard.Children.Add(sub);
        var head = new ContentView { Content = headCard };
        FlexLayout.SetBasis(head, new Microsoft.Maui.Layouts.FlexBasis(1f, true));
        FlexLayout.SetGrow(head, 1);
        cards.Children.Add(head);
        switch (section.Id)
        {
            case "interface": RenderInterface(); break;
            case "browsing": RenderBrowsing(); break;
            case "privacy": RenderPrivacy(); break;
            case "downloads": RenderDownloads(); break;
            case "system": RenderSystem(); break;
            case "ai": AddGroup("Providers", PlaceholderRow("Providers", "Add a provider, set its endpoint and model list."), PlaceholderRow("Keys", "Stored in the profile, never synced by default.")); break;
            case "bimodal": AddGroup("Converted features", PlaceholderRow("KeyPilot", "Converted KeyPilot features. Not built."), PlaceholderRow("OverlayGrid", "Converted NPSurfer features. Not built.")); break;
            case "file-rendering": RenderFileRendering(); break;
            case "runners": RenderRunners(); break;
            default:
                if (section.IsPlaceholder) AddGroup(section.Title, PlaceholderRow(section.Title, section.Description ?? "Not built yet."));
                else if ((section.Children ?? []).Count == 0) AddGroup(section.Title, Note("No settings here yet."));
                break;
        }
        if (section.Id is not ("interface" or "runners"))
            foreach (var child in section.Children ?? [])
                AddGroup(child.Title, PlaceholderRow(child.Title, child.Description ?? "Not built yet."));
        PaintLayoutMode();
    }

    private void RenderInterface()
    {
        var menuSeg = Seg("Position", "Horizontal is conventional. Vertical puts the bar down the left edge.",
            [("top", "Horizontal"), ("left", "Vertical")], draft.MenuBarLayout,
            value => draft = draft with { MenuBarLayout = value });
        var menuText = Seg("Vertical bar text", "Only applies when the bar is vertical.",
            [("horizontal", "Horizontal"), ("vertical", "Vertical")], draft.MenuBarOrientation,
            value => draft = draft with { MenuBarOrientation = value });
        AddGroup("App menu bar", menuSeg, menuText);
        var tabSeg = Seg("Position", "Top, or vertical tabs down the left edge.",
            [("top", "Horizontal"), ("left", "Vertical tabs")], draft.TabStripLayout,
            value => draft = draft with { TabStripLayout = value });
        var tabText = Seg("Vertical tab text", "Horizontal keeps labels readable; vertical narrows the rail to 52px.",
            [("horizontal", "Horizontal"), ("vertical", "Vertical")], draft.TabStripOrientation,
            value => draft = draft with { TabStripOrientation = value });
        AddGroup("Tabs", tabSeg, tabText);
        var theme = Seg("Theme", "Shell chrome only — page content is unaffected.",
            [("system", "System"), ("light", "Light"), ("dark", "Dark")],
            draft.Appearance is "light" or "dark" ? draft.Appearance : "system",
            value => draft = draft with { Appearance = value });
        var density = Seg("Toolbar density", "Compact tightens chrome padding; hit areas stay ≥ 36px.",
            [("comfortable", "Comfortable"), ("compact", "Compact")], draft.ToolbarDensity,
            value => draft = draft with { ToolbarDensity = value });
        var bar = Seg("Bookmarks bar", "Show the bookmarks bar under the toolbar.",
            [("shown", "Shown"), ("hidden", "Hidden")], draft.BookmarksBarVisible ? "shown" : "hidden",
            value => draft = draft with { BookmarksBarVisible = value == "shown" });
        AddGroup("Appearance", theme, density, bar);
        var layout = Seg("Detail page layout", "Layout of settings detail pages.",
            [("cards", "Cards"), ("rows", "Rows")], layoutMode,
            value => draft = draft with { SettingsLayout = value });
        AddGroup("Settings window", layout);
    }

    private void RenderBrowsing()
    {
        var engines = draft.SearchEngines ?? [];
        var engineRows = new VerticalStackLayout { Spacing = 8 };
        foreach (var (entry, i) in engines.Select((entry, i) => (entry, i)))
        {
            var line = new Label
            {
                Text = (entry.Template == draft.SearchUrlTemplate ? "● " : "○ ") + $"{entry.Name} — {entry.Template}",
                VerticalOptions = LayoutOptions.Center, TextColor = NctSkin.Ink, FontSize = 13,
            };
            var makeDefault = new Button { Text = "Default", Padding = new Thickness(8, 2), MinimumHeightRequest = 30 };
            NctSkin.ApplyButton(makeDefault);
            makeDefault.Clicked += (_, _) =>
            {
                draft = draft with { SearchUrlTemplate = entry.Template };
                CommitDraft("Settings saved.");
            };
            var row = new HorizontalStackLayout { Spacing = 8, Children = { line, makeDefault } };
            if (i > 0)
            {
                var up = new Button { Text = "↑", Padding = new Thickness(8, 2), MinimumHeightRequest = 30 };
                NctSkin.ApplyButton(up);
                var at = i;
                up.Clicked += (_, _) =>
                {
                    var list = draft.SearchEngines?.ToList() ?? [];
                    (list[at], list[at - 1]) = (list[at - 1], list[at]);
                    draft = draft with { SearchEngines = list };
                    CommitDraft("Settings saved.");
                };
                row.Children.Add(up);
            }
            if (engines.Count > 1)
            {
                var remove = new Button { Text = "Remove", Padding = new Thickness(8, 2), MinimumHeightRequest = 30 };
                NctSkin.ApplyButton(remove);
                remove.Clicked += (_, _) =>
                {
                    var list = draft.SearchEngines?.ToList() ?? [];
                    list.RemoveAll(candidate => candidate.Name == entry.Name && candidate.Template == entry.Template);
                    var nextDefault = draft.SearchUrlTemplate == entry.Template
                        ? list.FirstOrDefault()?.Template ?? draft.SearchUrlTemplate
                        : draft.SearchUrlTemplate;
                    draft = draft with { SearchEngines = list, SearchUrlTemplate = nextDefault };
                    CommitDraft("Settings saved.");
                };
                row.Children.Add(remove);
            }
            engineRows.Children.Add(row);
        }
        var nameEntry = new Entry { Placeholder = "Engine name", WidthRequest = 140 };
        NctSkin.ApplyField(nameEntry);
        var templateEntry = new Entry { Placeholder = "https://example.com/search?q={query}", WidthRequest = 260, Keyboard = Keyboard.Url };
        NctSkin.ApplyField(templateEntry);
        var add = new Button { Text = "Add engine", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(add);
        add.Clicked += (_, _) =>
        {
            var name = nameEntry.Text?.Trim() ?? "";
            var template = templateEntry.Text?.Trim() ?? "";
            if (name.Length == 0 || !SettingsStore.IsSearchTemplate(template)) { status.Text = "A name and a search URL with {query} are required."; return; }
            var list = draft.SearchEngines?.ToList() ?? [];
            if (list.Any(candidate => candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { status.Text = "That engine name already exists."; return; }
            list.Add(new SearchEngineEntry(name, template));
            draft = draft with { SearchEngines = list };
            CommitDraft("Settings saved.");
        };
        engineRows.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { nameEntry, templateEntry, add } });
        AddGroup("Search", Note("The default engine answers the omnibox and the new-tab box. Order is the picker order."), engineRows);
        var startup = Seg("On startup", "",
            [("new-tab", "New tab"), ("restore", "Restore tabs")], draft.StartupBehavior,
            value => draft = draft with { StartupBehavior = value });
        var homepage = new Entry { Text = draft.Homepage, Placeholder = "Homepage (empty = built-in new-tab page)", Keyboard = Keyboard.Url };
        NctSkin.ApplyField(homepage);
        homepage.Completed += (_, _) =>
        {
            draft = draft with { Homepage = homepage.Text?.Trim() ?? "" };
            CommitDraft("Settings saved.");
        };
        AddGroup("Startup", startup, new Label { Text = "Homepage", FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink }, homepage);
    }

    private void RenderPrivacy()
    {
        var history = new CheckBox();
        var omnibox = new CheckBox();
        var siteData = new CheckBox();
        var clear = new Button { Text = "Clear selected data", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(clear);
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
        AddGroup("Posture",
            PlaceholderRow("Fingerprint posture", "Fixed persona for string fields, per-session noise for pixels."),
            PlaceholderRow("Preset location", "Synthetic location given to sites: town centre, ~500 m accuracy."),
            PlaceholderRow("Pinned sites", "Sites whose storage persists across sessions."),
            PlaceholderRow("Recent access", "Record of camera, mic and location requests — all answered synthetically."));
        AddGroup("Data",
            Note("Third-party cookies are session-scoped; nothing persists unpinned."),
            new HorizontalStackLayout { Spacing = 6, Children = { history, new Label { Text = "Browsing history", VerticalOptions = LayoutOptions.Center, TextColor = NctSkin.Ink } } },
            new HorizontalStackLayout { Spacing = 6, Children = { omnibox, new Label { Text = "Omnibox recent entries", VerticalOptions = LayoutOptions.Center, TextColor = NctSkin.Ink } } },
            new HorizontalStackLayout { Spacing = 6, Children = { siteData, new Label { Text = "Cookies and web storage", VerticalOptions = LayoutOptions.Center, TextColor = NctSkin.Ink } } },
            clear);
    }

    private void RenderDownloads()
    {
        var folder = new Entry { Text = string.IsNullOrEmpty(draft.DownloadFolder) ? DefaultDownloadFolder() : draft.DownloadFolder };
        NctSkin.ApplyField(folder);
        folder.Completed += (_, _) =>
        {
            draft = draft with { DownloadFolder = folder.Text?.Trim() ?? "" };
            CommitDraft("Settings saved.");
        };
        var choose = new Button { Text = "Choose folder", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(choose);
        choose.Clicked += async (_, _) =>
        {
            try
            {
                if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native) throw new InvalidOperationException("Window is unavailable.");
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(native));
                var selected = await picker.PickSingleFolderAsync();
                if (selected is not null) { folder.Text = selected.Path; draft = draft with { DownloadFolder = selected.Path }; CommitDraft("Settings saved."); }
            }
            catch (Exception ex) { status.Text = $"Could not select folder: {ex.Message}"; }
        };
        AddGroup("Downloads", new Label { Text = "Download folder", FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink }, folder, choose);
        var risky = Seg("Risky file types", "", [("block", "Block and ask"), ("allow", "Allow")],
            draft.RiskyFileBehavior == "allow" ? "allow" : "block",
            value => draft = draft with { RiskyFileBehavior = value });
        AddGroup("Download behaviour", risky);
        var registry = new Button { Text = "Open registry", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(registry);
        registry.Clicked += (_, _) => ShowCategory("file-rendering");
        AddGroup("File rendering", Note("Renderers, viewers and editors by file type."), registry);
    }

    private void RenderSystem()
    {
        var diagnostics = new Button { Text = "Open diagnostics (about:diagnostics)", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(diagnostics);
        diagnostics.Clicked += (_, _) => _ = openDiagnostics();
        AddGroup("System", diagnostics,
            PlaceholderRow("Proxy and network", "Uses direct connections; no proxy or certificate UI."),
            PlaceholderRow("Flags and experiments", "No experimental flags yet."));
        var reset = new Button { Text = "Reset all settings to defaults", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(reset);
        reset.Clicked += (_, _) =>
        {
            try
            {
                draft = new BrowserSettings();
                store.Write(draft);
                changed(draft);
                layoutMode = draft.SettingsLayout == "rows" ? "rows" : "cards";
                RenderCategories();
                RenderDetail();
                status.Text = "Settings reset to defaults.";
            }
            catch (Exception ex) { status.Text = $"Settings could not be reset: {ex.Message}"; }
        };
        AddGroup("Reset", reset);
        AddGroup("About", new Label { Text = versionText, TextColor = NctSkin.Ink }, Note("No updater in this build; fetch updates from the repository."));
    }

    private void RenderRunners()
    {
        var state = new Label
        {
            Text = javaScriptAvailable ? "JavaScript (<script>) — JavaScriptCore: enabled" : "JavaScript (<script>) — JavaScriptCore: unavailable in this build",
            FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink,
        };
        AddGroup("Runners", state,
            PlaceholderRow("Python (<python>)", "No Python runtime is integrated; disabled."),
            PlaceholderRow("Lua (<lua>)", "No Lua runtime is integrated; disabled."));
    }

    private void RenderFileRendering()
    {
        IReadOnlyList<FileRendererEntry> entries;
        try { entries = renderers.Read(); }
        catch (Exception ex) { status.Text = $"Registry unavailable: {ex.Message}"; return; }
        foreach (var group in FileRendererStore.Categories)
        {
            var groupEntries = entries.Where(entry => entry.Category == group).ToArray();
            var body = new VerticalStackLayout { Spacing = 8 };
            body.Children.Add(new Label { Text = "Default viewer", FontAttributes = FontAttributes.Bold, TextColor = NctSkin.Ink });
            var viewers = groupEntries.Where(entry => entry.Role == "Viewer").ToArray();
            if (viewers.Length > 0)
            {
                var defaults = new Picker { ItemsSource = viewers.Select(entry => entry.Name).ToArray() };
                defaults.SelectedIndex = Math.Max(0, Array.FindIndex(viewers, entry => entry.DefaultViewer));
                defaults.SelectedIndexChanged += (_, _) =>
                {
                    if (defaults.SelectedIndex < 0) return;
                    try { renderers.SetDefaultViewer(group, viewers[defaults.SelectedIndex].Id); status.Text = ""; }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                body.Children.Add(defaults);
            }
            foreach (var entry in groupEntries)
            {
                var item = entry;
                var line = new Label
                {
                    Text = $"{item.Role}: {item.Name} — {item.Command}" + (item.DefaultViewer ? " (default)" : ""),
                    VerticalOptions = LayoutOptions.Center, TextColor = NctSkin.Ink, FontSize = 13,
                };
                var remove = new Button { Text = "Remove", Padding = new Thickness(8, 2), MinimumHeightRequest = 30 };
                NctSkin.ApplyButton(remove);
                remove.Clicked += (_, _) =>
                {
                    try { renderers.Remove(item.Id); status.Text = ""; RenderDetail(); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                body.Children.Add(new HorizontalStackLayout { Spacing = 8, Children = { line, remove } });
            }
            if (groupEntries.Length == 0) body.Children.Add(Note("Nothing registered."));
            AddGroup(char.ToUpperInvariant(group[0]) + group[1..], body);
        }
        var category = new Picker { Title = "Category", ItemsSource = FileRendererStore.Categories.ToArray() };
        category.SelectedIndex = 1;
        var role = new Picker { Title = "Role", ItemsSource = FileRendererStore.Roles.ToArray() };
        role.SelectedIndex = 1;
        var nameEntry = new Entry { Placeholder = "Name", WidthRequest = 140 };
        NctSkin.ApplyField(nameEntry);
        var commandEntry = new Entry { Placeholder = "Binary or script path", WidthRequest = 260 };
        NctSkin.ApplyField(commandEntry);
        var add = new Button { Text = "Add entry", MinimumHeightRequest = 36 };
        NctSkin.ApplyButton(add);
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
        AddGroup("Register a renderer, viewer, or editor",
            Note("Entries are recorded only. Nothing here executes a renderer yet."),
            category, role,
            new HorizontalStackLayout { Spacing = 8, Children = { nameEntry, commandEntry, add } });
    }
}

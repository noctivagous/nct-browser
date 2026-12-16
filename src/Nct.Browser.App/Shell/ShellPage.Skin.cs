using Mux = Microsoft.UI.Xaml.Controls;
using MuxPrimitives = Microsoft.UI.Xaml.Controls.Primitives;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App.Shell;

/// <summary>Skin-side shell behaviour: token application, menu-bar and tab
/// layout, split-button menus, winbar, drawers, and the transient chip.
/// The pre-existing navigation/session logic stays in ShellPage.xaml.cs.</summary>
public partial class ShellPage : ContentPage
{
    private bool skinReady;
    private string drawerShown = "";
    private int chipSerial;
    private readonly List<NctRailButton> menuButtons = [];

    private void ApplySkin()
    {
        if (skinReady) return;
        skinReady = true;
        SetupSplits();
        BuildMenuBar();
        SetupWinBar();
        ApplySkinResources();
        ApplyShellLayout();
    }

    private void SetupSplits()
    {
        BackSplit.Main.Text = "←";
        BackSplit.Segment.Text = "▾";
        BackSplit.Main.Clicked += (_, _) => _ = commands.ExecuteAsync("Nav.Back");
        BackSplit.Segment.Clicked += (_, _) => ShowHistoryMenu(BackSplit, -1);
        SemanticProperties.SetDescription(BackSplit.Main, "Back");
        SemanticProperties.SetDescription(BackSplit.Segment, "Back history");
        FwdSplit.Main.Text = "→";
        FwdSplit.Segment.Text = "▾";
        FwdSplit.Main.Clicked += (_, _) => _ = commands.ExecuteAsync("Nav.Forward");
        FwdSplit.Segment.Clicked += (_, _) => ShowHistoryMenu(FwdSplit, 1);
        SemanticProperties.SetDescription(FwdSplit.Main, "Forward");
        SemanticProperties.SetDescription(FwdSplit.Segment, "Forward history");
        BmSplit.Main.Text = "\U0001F516";
        BmSplit.Segment.Text = "▾";
        BmSplit.Main.FontFamily = NctSkin.FontSymbol;
        BmSplit.Main.Clicked += (_, _) => _ = commands.ExecuteAsync("View.ToggleBookmarksBar");
        BmSplit.Segment.Clicked += (_, _) => ShowBookmarksMenu();
        SemanticProperties.SetDescription(BmSplit.Main, "Bookmarks — show or hide the bookmarks bar");
        SemanticProperties.SetDescription(BmSplit.Segment, "Bookmarks menu");
    }

    private void ApplySkinResources()
    {
        NctSkin.Compact = settings.ToolbarDensity == "compact";
        Root.Background = NctSkin.B("NctWindowBrush");
        WinBar.Background = NctSkin.B("NctTitlebarBrush");
        WinBar.Padding = new Thickness(0, 0, 6, 0);
        WinBar.HeightRequest = 34;
        WinMark.Background = NctSkin.Green;
        WinTitle.FontFamily = NctSkin.FontMono;
        WinTitle.FontSize = 11.5;
        WinTitle.TextColor = NctSkin.Muted;
        foreach (var control in new[] { MinButton, MaxButton, CloseButton })
        {
            control.FontFamily = NctSkin.FontSymbol;
            control.FontSize = 11;
            control.TextColor = NctSkin.Muted;
            control.Background = NctSkin.B("NctBtnBrush");
            control.BorderColor = Colors.Black;
            control.BorderWidth = 1;
            control.CornerRadius = 3;
            control.WidthRequest = 26;
            control.HeightRequest = 22;
            control.Padding = new Thickness(0);
        }
        AutomationProperties.SetName(MinButton, "Minimise");
        AutomationProperties.SetName(MaxButton, "Maximise or restore");
        AutomationProperties.SetName(CloseButton, "Close");
        MenuTop.Background = NctSkin.B("NctMenubarBrush");
        MenuTop.Padding = new Thickness(3, 3, 3, 3);
        TabsTopWrap.Background = NctSkin.B("NctStripBrush");
        TabsTopWrap.Padding = new Thickness(8, 6, 8, 0);
        NctSkin.ApplyButton(NewTabButton);
        NewTabButton.WidthRequest = 36;
        NctSkin.ApplyButton(TabListButton);
        TabListButton.WidthRequest = 36;
        MenuSideScroll.Background = NctSkin.B("NctMenubarBrush");
        MenuSideRail.Padding = new Thickness(4, 6);
        TabsSideScroll.Background = NctSkin.B("NctRailBrush");
        RefreshMenuButtons();
        Toolbar.Background = NctSkin.B("NctBarBrush");
        Toolbar.Padding = new Thickness(8, NctSkin.BarPadding);
        Toolbar.ColumnSpacing = NctSkin.BarSpacing;
        NctSkin.ApplyButton(ReloadButton);
        NctSkin.ApplyButton(SiteIndicator);
        NctSkin.ApplyButton(ZoomIndicator);
        NctSkin.ApplyButton(BookmarkStar);
        ReloadButton.FontFamily = NctSkin.FontSymbol;
        SiteIndicator.FontFamily = NctSkin.FontSymbol;
        BookmarkStar.FontFamily = NctSkin.FontSymbol;
        BackSplit.Main.FontFamily = NctSkin.FontSymbol;
        FwdSplit.Main.FontFamily = NctSkin.FontSymbol;
        NctSkin.ApplyButton(AvatarButton);
        SemanticProperties.SetDescription(AvatarButton, "Profile");
        AvatarButton.CornerRadius = 15;
        AvatarButton.WidthRequest = 30;
        AvatarButton.HeightRequest = 30;
        AvatarButton.BorderColor = NctSkin.Green;
        AvatarButton.BorderWidth = 1;
        AvatarButton.FontFamily = NctSkin.FontDisplay;
        AvatarButton.FontAttributes = FontAttributes.Bold;
        OmniFrame.Background = NctSkin.B("NctFieldBrush");
        OmniFrame.Stroke = Colors.Black;
        OmniFrame.StrokeThickness = 1;
        OmniFrame.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 };
        OmniFrame.Padding = new Thickness(5, 3);
        UrlDisplay.FontFamily = NctSkin.FontMono;
        UrlDisplay.FontSize = 12.5;
        NctSkin.ApplyField(UrlEntry);
        NctSkin.ApplyField(FindEntry);
        PendingActionLabel.FontFamily = NctSkin.FontMono;
        PendingActionLabel.FontSize = 10.5;
        PendingActionLabel.FontAttributes = FontAttributes.Bold;
        PendingActionLabel.TextColor = NctSkin.GreenT;
        PendingActionLabel.Background = NctSkin.B("NctPrimaryBrush");
        PendingActionLabel.Padding = new Thickness(8, 3);
        OmniChip.FontFamily = NctSkin.FontMono;
        OmniChip.FontSize = 10.5;
        OmniChip.TextColor = NctSkin.GreenT;
        OmniChip.Background = NctSkin.B("NctPrimaryBrush");
        OmniChip.Padding = new Thickness(8, 3);
        BookmarksBarItems.Background = NctSkin.B("NctBmbarBrush");
        BookmarksBar.Padding = new Thickness(10, 5);
        InfoBar.Background = NctSkin.IsDark
            ? Color.FromArgb("#3A3013") : Color.FromArgb("#FDF6DD");
        InfoBar.Padding = new Thickness(12, 9);
        InfoBarText.TextColor = NctSkin.IsDark ? NctSkin.Amber : Color.FromArgb("#5C4300");
        NctSkin.ApplyPopover(SuggestionPopup);
        SuggestionPopup.Padding = 5;
        FindBar.Background = NctSkin.B("NctPopBrush");
        FindCount.FontFamily = NctSkin.FontMono;
        FindCount.FontSize = 11.5;
        FindCount.TextColor = NctSkin.Muted;
        ProgressLabel.FontSize = 12;
        ProgressLabel.TextColor = NctSkin.Muted;
        NctSkin.ApplyButton(StopButton);
        StatusBar.Background = NctSkin.IsDark
            ? new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1),
                GradientStops = new GradientStopCollection { new(Color.FromArgb("#2A2A2A"), 0), new(Color.FromArgb("#202020"), 1) },
            }
            : new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1),
                GradientStops = new GradientStopCollection { new(Color.FromArgb("#E8E8E8"), 0), new(Color.FromArgb("#D8D8D8"), 1) },
            };
        StatusBar.Padding = new Thickness(10, 5);
        StatusBar.ColumnSpacing = 10;
        foreach (var label in new[] { StatusText, PostureText, TabCountText })
        {
            label.FontFamily = NctSkin.FontMono;
            label.FontSize = 10.5;
            label.TextColor = NctSkin.Muted;
        }
        ZoomStatus.FontFamily = NctSkin.FontMono;
        ZoomStatus.FontSize = 10.5;
        ZoomStatus.TextColor = NctSkin.Muted;
        ZoomStatus.Background = Brush.Transparent;
        ZoomStatus.BorderWidth = 0;
        ZoomStatus.Padding = new Thickness(4, 0);
        NewTabSurface.Background = NctSkin.B("NctContentBrush");
        NewTabStack.Padding = new Thickness(36);
        NewTabHeading.FontFamily = NctSkin.FontDisplay;
        NewTabHeading.FontSize = 28;
        NewTabHeading.FontAttributes = FontAttributes.Bold;
        NewTabHeading.TextColor = NctSkin.Ink;
        StyleSidePanel(ActivityDrawer, "Page activity");
        StyleSidePanel(AboutPanel, "About this build");
        DrawerRow.Background = NctSkin.B("NctRailBrush");
        DrawerRow.Padding = new Thickness(14, 10);
        DrawerTitle.FontFamily = NctSkin.FontMono;
        DrawerTitle.FontSize = 10;
        DrawerTitle.TextColor = NctSkin.Muted;
        AboutText.FontSize = 12;
        AboutText.TextColor = NctSkin.Ink;
    }

    private void StyleSidePanel(Grid panel, string heading)
    {
        panel.Background = NctSkin.B("NctRailBrush");
        panel.Padding = new Thickness(12);
        foreach (var child in panel.Children.OfType<Label>())
        {
            child.TextColor = NctSkin.Ink;
            child.FontSize = 12;
        }
    }

    private void ApplyShellLayout()
    {
        bool menuSide = settings.MenuBarLayout == "vertical";
        bool menuVerticalText = settings.MenuBarOrientation == "vertical";
        bool tabsSide = settings.TabStripLayout == "vertical";
        bool tabsVerticalText = settings.TabStripOrientation == "vertical";
        MenuTop.IsVisible = !menuSide;
        TabsTopWrap.IsVisible = !tabsSide;
        MenuSideScroll.IsVisible = menuSide;
        TabsSideScroll.IsVisible = tabsSide;
        MenuSideScroll.WidthRequest = menuVerticalText ? NctSkin.MenuRailNarrowWidth : 140;
        TabsSideScroll.WidthRequest = tabsSide
            ? (tabsVerticalText ? NctSkin.RailNarrowWidth : 228)
            : 0;
        VerticalTabs.Padding = tabsVerticalText ? new Thickness(5, 8, 0, 8) : new Thickness(8);
        RefreshMenuButtons();
        RenderTabs();
        RenderBookmarksBar();
    }

    // ---------- App menu bar ----------

    private static readonly (string Id, string Title)[] MenuIds =
    [
        ("File", "File"), ("Edit", "Edit"), ("View", "View"),
        ("Tabs", "Tabs"), ("History", "History"), ("Help", "Help"),
    ];

    private void BuildMenuBar()
    {
        RefreshMenuButtons();
    }

    private void RefreshMenuButtons()
    {
        menuButtons.Clear();
        MenuTopRow.Children.Clear();
        MenuSideRail.Children.Clear();
        bool side = settings.MenuBarLayout == "vertical";
        bool verticalText = settings.MenuBarOrientation == "vertical";
        var brand = MakeBrandButton(!side || !verticalText);
        if (!side) MenuTopRow.Children.Add(brand);
        else MenuSideRail.Children.Add(brand);
        menuButtons.Add(brand);
        foreach (var (id, title) in MenuIds)
        {
            var button = new NctRailButton { Vertical = side && verticalText };
            button.Label = title;
            var captured = id;
            button.Clicked += (_, _) => ShowAppMenu(button, captured);
            button.Refresh();
            menuButtons.Add(button);
            if (!side) MenuTopRow.Children.Add(button);
            else MenuSideRail.Children.Add(button);
        }
        foreach (var button in menuButtons) button.Refresh();
    }

    private NctRailButton MakeBrandButton(bool horizontal)
    {
        var brand = new NctRailButton { Brand = true, Vertical = !horizontal };
        brand.Label = "NCT";
        brand.Clicked += (_, _) => ShowAppMenu(brand, "NCT");
        brand.Refresh();
        return brand;
    }

    private void ShowAppMenu(NctRailButton anchor, string menu)
    {
        BrowserDebugLog.Log("skin", $"app menu {menu}: handler={anchor.Handler is null}");
        if (anchor.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var flyout = new Mux.MenuFlyout();
        if (settings.MenuBarLayout == "vertical") flyout.Placement = MuxPrimitives.FlyoutPlacementMode.Right;
        foreach (var entry in MenuEntries(menu))
        {
            if (entry is null) { flyout.Items.Add(new Mux.MenuFlyoutSeparator()); continue; }
            var item = new Mux.MenuFlyoutItem { Text = entry.Text };
            var run = entry.Run;
            item.Click += (_, _) => _ = run();
            flyout.Items.Add(item);
        }
        flyout.ShowAt(native);
    }

    private sealed record MenuEntry(string Text, string? Kbd, Func<Task> Run);

    private IEnumerable<MenuEntry?> MenuEntries(string menu)
    {
        MenuEntry Item(string text, string command, string? kbd = null)
            => new(text, kbd, () => commands.ExecuteAsync(command));
        MenuEntry Closed(string title)
        {
            var target = tabs.ClosedTabs.Select(entry => entry.Tab)
                .FirstOrDefault(tab => TabTitle(tab) == title);
            return new MenuEntry(title, null, () =>
            {
                if (target is not null) _ = ReopenSpecificAsync(target);
                return Task.CompletedTask;
            });
        }
        return menu switch
        {
            "NCT" =>
            [
                Item("About NCT Browser", "Info.About"),
                Item("Check for updates…", "Nct.CheckUpdates"),
                null,
                Item("Settings", "Settings.Open", "Ctrl+,"),
                Item("Keyboard shortcuts", "Help.Shortcuts", "?"),
                null,
                Item("Command palette", "Palette.Open", "Ctrl+Shift+P"),
                Item("Projects panel", "Projects.Toggle"),
                Item("Diagnostics", "Debug.Open"),
                null,
                Item("Quit NCT Browser", "App.Quit", "Ctrl+Q"),
            ],
            "File" =>
            [
                Item("New tab", "Tab.New", "Ctrl+T"),
                Item("Close tab", "Tab.Close", "Ctrl+W"),
                null,
                Item("Save page as…", "Page.Save", "Ctrl+S"),
                Item("Print…", "Page.Print", "Ctrl+P"),
            ],
            "Edit" =>
            [
                Item("Find in page", "Find.Open", "Ctrl+F"),
            ],
            "View" =>
            [
                Item("Settings", "Settings.Open"),
                Item("Toggle bookmarks bar", "View.ToggleBookmarksBar", "Ctrl+Shift+B"),
                Item("Projects panel", "Projects.Toggle"),
                Item("Page activity", "Activity.Toggle"),
                Item("Debug drawer", "Debug.Toggle"),
                null,
                Item("Zoom in", "View.ZoomIn", "Ctrl++"),
                Item("Zoom out", "View.ZoomOut", "Ctrl+−"),
                Item("Reset zoom", "View.ZoomReset", "Ctrl+0"),
                Item("Downloads", "Downloads.Open"),
            ],
            "Tabs" =>
            [
                Item("New tab", "Tab.New", "Ctrl+T"),
                Item("Reopen closed tab", "Tab.ReopenClosed", "Ctrl+Shift+T"),
                Item("Tab switcher", "Tab.Search", "Ctrl+Shift+A"),
                null,
                Item(tabs.ActiveTab.IsPinned ? "Unpin tab" : "Pin tab", "Tab.TogglePinActive"),
                Item(tabs.ActiveTab.IsMuted ? "Unmute tab" : "Mute tab", "Tab.ToggleMuteActive", "Ctrl+M"),
            ],
            "History" =>
            [
                Item("History page", "History.OpenPage"),
                ..tabs.ClosedTabs.ToArray().Take(8).Select(entry => (MenuEntry?)Closed(TabTitle(entry.Tab))),
                null,
                Item("Clear browsing data…", "Data.ClearDialog"),
            ],
            "Help" =>
            [
                Item("Keyboard shortcuts", "Help.Shortcuts", "?"),
                Item("Diagnostics", "Debug.Open"),
                Item("About NCT Browser", "Info.About"),
            ],
            _ => [],
        };
    }

    // ---------- Split-button menus ----------

    private void ShowBookmarksMenu()
    {
        BrowserDebugLog.Log("skin", $"bookmarks menu: handler={BmSplit.Handler is null}");
        if (BmSplit.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Mux.MenuFlyout { Placement = MuxPrimitives.FlyoutPlacementMode.Bottom };
        void Add(string text, string? kbd, Func<Task> action)
        {
            var item = new Mux.MenuFlyoutItem { Text = text };
            item.Click += (_, _) => _ = action();
            menu.Items.Add(item);
            _ = kbd;
        }
        Add("Bookmark this page", "Ctrl+D", () => commands.ExecuteAsync("Bookmark.Add"));
        Add("Bookmarks manager", null, () => NavigateToAsync(new Uri("about:bookmarks")));
        menu.Items.Add(new Mux.MenuFlyoutSeparator());
        Add(settings.BookmarksBarVisible ? "Hide bookmarks bar" : "Show bookmarks bar", "Ctrl+Shift+B",
            () => commands.ExecuteAsync("View.ToggleBookmarksBar"));
        Add("Import bookmarks…", null, () => commands.ExecuteAsync("Bookmark.Manager"));
        menu.ShowAt(native);
    }

    private void ShowHistoryMenu(NctSplitButton anchor, int direction)
    {
        BrowserDebugLog.Log("skin", $"history menu: handler={anchor.Handler is null} dir={direction}");
        if (anchor.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        BrowserDebugLog.Log("skin", "history menu: showing");
        var snapshot = view.CaptureSessionHistory();
        var menu = new Mux.MenuFlyout { Placement = MuxPrimitives.FlyoutPlacementMode.Bottom };
        var positions = new List<int>();
        if (direction < 0) for (var i = snapshot.Index - 1; i >= 0; i--) positions.Add(i);
        else for (var i = snapshot.Index + 1; i < snapshot.Entries.Count; i++) positions.Add(i);
        if (positions.Count == 0)
        {
            menu.Items.Add(new Mux.MenuFlyoutItem { Text = "No history in this direction", IsEnabled = false });
        }
        foreach (var position in positions)
        {
            var entry = snapshot.Entries[position];
            var item = new Mux.MenuFlyoutItem { Text = HistoryEntryTitle(entry.Url) };
            var delta = position - snapshot.Index;
            item.Click += (_, _) => _ = TraverseAsync(delta);
            menu.Items.Add(item);
        }
        menu.ShowAt(native);
    }

    private static string HistoryEntryTitle(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return string.IsNullOrEmpty(uri.Host) ? url : uri.Host + uri.PathAndQuery;
        return url;
    }

    private void ShowAvatarMenu()
    {
        if (AvatarButton.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Mux.MenuFlyout { Placement = MuxPrimitives.FlyoutPlacementMode.Bottom };
        menu.Items.Add(new Mux.MenuFlyoutItem { Text = "Profile: Default", IsEnabled = false });
        menu.Items.Add(new Mux.MenuFlyoutItem { Text = "Guest mode and profiles arrive in Phase 3", IsEnabled = false });
        menu.ShowAt(native);
    }

    private void OnAvatar(object? sender, EventArgs e) => ShowAvatarMenu();

    // ---------- Vertical tabs ----------

    private static string TabTitle(BrowserTab tab)
    {
        var label = tab.View.CurrentUri?.Host;
        if (string.IsNullOrEmpty(label)) label = tab.View.CurrentUri?.ToString() ?? "New tab";
        return label;
    }

    private void RenderVerticalTabs()
    {
        VerticalTabs.Children.Clear();
        VerticalTabs.Children.Add(NctSkin.RailLabel($"Tabs · {tabs.Tabs.Count} open"));
        var renderedGroups = new HashSet<Guid>();
        foreach (var tab in tabs.Tabs)
        {
            if (tab.GroupId is { } groupId && tabs.Groups.FirstOrDefault(group => group.Id == groupId) is { } group)
            {
                if (renderedGroups.Add(groupId)) RenderVerticalGroupHeader(group);
                if (group.Collapsed) continue;
            }
            RenderVerticalTab(tab);
        }
        var add = new Button { Text = "+" };
        NctSkin.ApplyButton(add);
        add.Clicked += (_, _) => _ = commands.ExecuteAsync("Tab.New");
        SemanticProperties.SetDescription(add, "New tab");
        VerticalTabs.Children.Add(add);
    }

    private void RenderVerticalGroupHeader(TabGroup group)
    {
        var count = tabs.Tabs.Count(tab => tab.GroupId == group.Id);
        var chip = new BoxView { WidthRequest = 9, HeightRequest = 9, Color = Color.FromArgb(group.Color), VerticalOptions = LayoutOptions.Center };
        var chev = new Label
        {
            Text = (group.Collapsed ? "▸" : "▾") + $" {count}",
            FontSize = 11,
            TextColor = NctSkin.Muted,
            VerticalOptions = LayoutOptions.Center,
        };
        var row = new HorizontalStackLayout { Spacing = 6, Padding = new Thickness(6, 2), HorizontalOptions = LayoutOptions.Center };
        row.Children.Add(chip);
        row.Children.Add(chev);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => _ = commands.ExecuteAsync("Group.ToggleCollapsed", group.Id);
        row.GestureRecognizers.Add(tap);
        AutomationProperties.SetName(row, $"Group {group.Name}, {count} tabs");
        ToolTipProperties.SetText(row, group.Name);
        VerticalTabs.Children.Add(row);
    }

    private void RenderVerticalTab(BrowserTab tab)
    {
        var control = new NctVerticalTab
        {
            Title = TabTitle(tab),
            IsActive = ReferenceEquals(tab, tabs.ActiveTab),
            IsPinned = tab.IsPinned,
            IsMuted = tab.IsMuted,
            Led = TabLed(tab),
        };
        control.Selected += (_, _) => _ = commands.ExecuteAsync("Tab.Select", tab);
        control.Closed += (_, _) => _ = commands.ExecuteAsync("Tab.CloseTarget", tab);
        control.ContextRequested += (_, _) =>
        {
            if (control.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native)
            {
                var menu = BuildTabContextMenu(tab);
                menu.ShowAt(native);
            }
        };
        control.HandlerChanged += (_, _) =>
        {
            if (control.Handler?.PlatformView is Microsoft.UI.Xaml.FrameworkElement native
                && native.ContextFlyout is null)
                native.ContextFlyout = BuildTabContextMenu(tab);
        };
        var drag = new DragGestureRecognizer { CanDrag = true };
        drag.DragStarting += (_, e) => e.Data.Text = tab.Id.ToString();
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.Drop += async (_, e) =>
        {
            var value = await e.Data.GetTextAsync();
            if (!Guid.TryParse(value, out var id) || tabs.Tabs.FirstOrDefault(t => t.Id == id) is not { } source) return;
            var point = e.GetPosition(control);
            _ = commands.ExecuteAsync("Tab.Move", (source, tab, point is { } p && p.Y > control.Height / 2));
        };
        control.GestureRecognizers.Add(drag);
        control.GestureRecognizers.Add(drop);
        var state = $"{(tab.IsPinned ? "pinned " : "")}{(tab.IsMuted ? "muted " : "")}{(control.IsActive ? "active" : "")}tab";
        control.Refresh($"{TabTitle(tab)}, {state}");
        VerticalTabs.Children.Add(control);
    }

    private SkiaSharp.SKColor TabLed(BrowserTab tab)
    {
        if (tab.Status.StartsWith("Failed", StringComparison.Ordinal)
            || tab.Status.StartsWith("Restore failed", StringComparison.Ordinal))
            return new SkiaSharp.SKColor(0xE0, 0x5A, 0x4E);
        if (tab.NavigationCts is not null && !tab.NavigationCts.IsCancellationRequested)
            return new SkiaSharp.SKColor(0xE8, 0xB1, 0x3C);
        if (tab.View.CurrentUri is not null)
            return new SkiaSharp.SKColor(0x5C, 0xB8, 0x5C);
        return SkiaSharp.SKColors.Transparent;
    }

    internal Mux.MenuFlyout BuildTabContextMenu(BrowserTab tab)
    {
        var menu = new Mux.MenuFlyout();
        void Add(string text, Func<Task> action)
        {
            var item = new Mux.MenuFlyoutItem { Text = text };
            item.Click += (_, _) => _ = action();
            menu.Items.Add(item);
        }
        Add("Close tab", () => commands.ExecuteAsync("Tab.CloseTarget", tab));
        Add("Close other tabs", () => commands.ExecuteAsync("Tab.CloseOthers", tab));
        Add(tab.IsMuted ? "Unmute tab    Ctrl+M" : "Mute tab    Ctrl+M", () => commands.ExecuteAsync("Tab.ToggleMute", tab));
        Add(tab.IsPinned ? "Unpin tab" : "Pin tab", () => commands.ExecuteAsync("Tab.TogglePin", tab));
        Add("Add tab to group…", () => commands.ExecuteAsync("Tab.GroupNew", tab));
        return menu;
    }

    private void UpdateTabCount()
    {
        var index = tabs.Tabs.ToList().IndexOf(tabs.ActiveTab) + 1;
        TabCountText.Text = $"TAB {Math.Max(index, 1)} / {tabs.Tabs.Count}";
        StatusText.FontFamily = NctSkin.FontMono;
    }

    private Task ReopenSpecificAsync(BrowserTab target)
    {
        for (var guard = 0; guard < 100; guard++)
        {
            if (tabs.ClosedTabs.All(entry => !ReferenceEquals(entry.Tab, target))) return Task.CompletedTask;
            ReopenTab();
            if (ReferenceEquals(tabs.ActiveTab, target)) return Task.CompletedTask;
        }
        return Task.CompletedTask;
    }

    // ---------- Window title bar ----------

    private void SetupWinBar()
    {
        CloseButton.HandlerChanged += (_, _) =>
        {
            if (CloseButton.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
            native.PointerEntered += (_, _) => CloseButton.Background = Color.FromArgb("#4A0000");
            native.PointerExited += (_, _) => CloseButton.Background = NctSkin.B("NctBtnBrush");
        };
        WinBar.SizeChanged += (_, _) => UpdateDragRegion();
        RefreshWinTitle();
        WatchTitleBar();
    }

    private void SetupTitleBarExtension()
    {
        // The extension is (re)asserted from the WinBar's SizeChanged path
        // and from window activation; both call ReassertTitleBar.
        ReassertTitleBar();
    }

    public void ReassertTitleBar() => UpdateDragRegion();

    private bool titleBarLogged;
    private Windows.Graphics.RectInt32 lastDragRect;

    private void WatchTitleBar()
    {
        Dispatcher.StartTimer(TimeSpan.FromSeconds(2), () =>
        {
            try { ReassertTitleBar(); }
            catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); }
            return true;
        });
    }

    private Microsoft.UI.Windowing.AppWindow? TryGetAppWindow()
    {
        try
        {
            if (Window is null) { BrowserDebugLog.Log("skin", "titlebar: Page.Window is null"); return null; }
            if (Window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
            {
                BrowserDebugLog.Log("skin", $"titlebar: no native window (handler={Window.Handler is null})");
                return null;
            }
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
            var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
            if (appWindow is null) BrowserDebugLog.Log("skin", "titlebar: GetFromWindowId returned null");
            return appWindow;
        }
        catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); return null; }
    }

    private void UpdateDragRegion()
    {
        try
        {
            var appWindow = TryGetAppWindow();
            if (appWindow is null) return;
            if (!titleBarLogged)
            {
                titleBarLogged = true;
                BrowserDebugLog.Log("skin", $"titlebar: extends={appWindow.TitleBar.ExtendsContentIntoTitleBar} presenter={appWindow.Presenter?.Kind}");
            }
            if (!appWindow.TitleBar.ExtendsContentIntoTitleBar)
                appWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            if (!appWindow.TitleBar.ExtendsContentIntoTitleBar) return;
            if (WinTitle.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement title
                || title.XamlRoot is not { } root) return;
            if (Window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native) return;
            var transform = title.TransformToVisual(native.Content);
            var bounds = transform.TransformBounds(new Windows.Foundation.Rect(0, 0, title.ActualWidth, title.ActualHeight));
            double scale = root.RasterizationScale;
            var rect = new Windows.Graphics.RectInt32(
                (int)(bounds.X * scale), (int)(bounds.Y * scale),
                Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale)));
            // Re-setting drag rectangles can disturb open popups, so only
            // write them when the title area actually moved or resized.
            if (rect.Equals(lastDragRect)) return;
            lastDragRect = rect;
            appWindow.TitleBar.SetDragRectangles([rect]);
        }
        catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); }
    }

    private void RefreshWinTitle()
    {
        var tab = tabs.ActiveTab;
        var label = tab.View.CurrentUri?.Host;
        if (string.IsNullOrEmpty(label)) label = tab.View.CurrentUri?.ToString() ?? "New tab";
        WinTitle.Text = $"NCT Browser — {label}";
        if (Window is not null) Window.Title = WinTitle.Text;
    }

    private void OnMinimize(object? sender, EventArgs e)
    {
        try
        {
            if (TryGetAppWindow()?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
                presenter.Minimize();
        }
        catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); }
    }

    private void OnMaximizeRestore(object? sender, EventArgs e)
    {
        try
        {
            if (TryGetAppWindow()?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
            {
                if (presenter.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized) presenter.Restore();
                else presenter.Maximize();
            }
        }
        catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); }
    }

    private void OnCloseWindow(object? sender, EventArgs e)
    {
        try { if (Window is not null) Application.Current?.CloseWindow(Window); }
        catch (Exception ex) { BrowserDebugLog.LogException("skin", ex); }
    }

    // ---------- Drawers, chip, misc ----------

    private void ToggleDrawer(string which)
    {
        if (drawerShown == which && DrawerRow.IsVisible)
        {
            DrawerRow.IsVisible = false;
            drawerShown = "";
            return;
        }
        drawerShown = which;
        DrawerBody.Children.Clear();
        if (which == "projects")
        {
            DrawerTitle.Text = "PROJECTS";
            DrawerBody.Children.Add(new Label
            {
                Text = "No projects registered.",
                FontAttributes = FontAttributes.Bold,
                TextColor = NctSkin.Ink,
            });
            DrawerBody.Children.Add(new Label
            {
                Text = "Dev-server detection and process management (§6) are not built yet. Bound tabs will show their project and HMR state here.",
                FontSize = 12,
                TextColor = NctSkin.Muted,
            });
        }
        else
        {
            DrawerTitle.Text = "DEBUG DRAWER";
            DrawerBody.Children.Add(new Label
            {
                Text = DebugInfo.BuildText(),
                FontFamily = NctSkin.FontMono,
                FontSize = 11.5,
                TextColor = NctSkin.Muted,
            });
        }
        DrawerRow.IsVisible = true;
    }

    private void OnCloseDrawer(object? sender, EventArgs e)
    {
        DrawerRow.IsVisible = false;
        drawerShown = "";
    }

    private void ShowChip(string text)
    {
        var serial = ++chipSerial;
        OmniChip.Text = text;
        OmniChip.IsVisible = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(5), () =>
        {
            if (serial == chipSerial) OmniChip.IsVisible = false;
        });
    }

    private void HideChip()
    {
        chipSerial++;
        OmniChip.IsVisible = false;
    }

    private Task ToggleBookmarksBarAsync()
    {
        settings = settings with { BookmarksBarVisible = !settings.BookmarksBarVisible };
        try
        {
            settingsStore.Write(settings);
            ApplySettings(settings);
        }
        catch (Exception ex) { SetStatus($"Bookmarks bar could not be toggled: {ex.Message}"); }
        return Task.CompletedTask;
    }

    private Task TogglePinActiveAsync()
    {
        _ = commands.ExecuteAsync("Tab.TogglePin", tabs.ActiveTab);
        return Task.CompletedTask;
    }

    private Task ShowShortcutsAsync()
    {
        return DisplayAlertAsync("Keyboard shortcuts",
            "Ctrl+T new tab · Ctrl+W close tab · Ctrl+Shift+T reopen closed tab\n" +
            "Ctrl+L address bar · Ctrl+D bookmark this page\n" +
            "Ctrl+F find in page · Ctrl+S save page · Ctrl+P print\n" +
            "Ctrl+Shift+A tab switcher · Ctrl+Shift+P command palette\n" +
            "Ctrl+M mute tab · Ctrl+Shift+B bookmarks bar\n" +
            "Ctrl++ / Ctrl+− / Ctrl+0 zoom · Ctrl+R / F5 reload\n" +
            "Alt+Left / Alt+Right back / forward · Esc close menus",
            "Close");
    }

    private Task CheckUpdatesAsync()
    {
        SetStatus("No updater in this build; fetch updates from the repository.");
        return Task.CompletedTask;
    }

    private Task QuitAsync()
    {
        Application.Current?.Quit();
        return Task.CompletedTask;
    }

    private Task OpenSettingsAtAsync(string category)
    {
        OpenSettingsAsync();
        settingsOverlay?.ShowCategory(category);
        return Task.CompletedTask;
    }
}

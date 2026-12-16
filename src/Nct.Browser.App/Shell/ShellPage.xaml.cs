using Nct.Browser.Core;
using Nct.Browser.Core.Debug;
using Nct.Browser.Rendering;
using SkiaSharp.Views.Maui;

namespace Nct.Browser.App.Shell;

/// <summary>
/// The shell: a URL bar with back/forward over a scrollable Skia surface. All
/// page state lives in BrowserPageView (Core session + Rendering pipeline);
/// this page only routes navigation in, paint out, and taps back into click
/// dispatch and link navigation. History is a plain list plus an index: Go
/// and link taps push (truncating the forward entries), Back/Forward just
/// move the index. The canvas is as tall as the laid-out page, so the
/// ScrollView provides scrolling with no input plumbing of our own. A tap
/// first dispatches a DOM click through the page's scripts; only when no
/// listener prevents the default does an enclosing link navigate.
/// </summary>
public partial class ShellPage : ContentPage
{
    private readonly TabManager tabs;
    private readonly CommandRegistry commands = new();
    private readonly SessionStore sessionStore;
    private readonly HistoryStore historyStore;
    private readonly ReadingStore readingStore;
    private readonly BookmarkStore bookmarkStore;
    private readonly FileRendererStore fileRendererStore;
    private readonly SecondaryLayerRegistry secondaryRegistry = new();
    private readonly SecondaryLayerHost secondaryHost;
    private SettingsOverlay? settingsOverlay;
    private readonly SettingsStore settingsStore;
    private readonly DownloadManager downloadManager;
    private readonly HashSet<Guid> announcedDownloads = [];
    private int infoSerial;
    private BrowserSettings settings;
    private readonly Omnibox omnibox;
    private readonly List<OmniboxRow> omniboxRows = [];
    private readonly List<Border> omniboxButtons = [];
    private int selectedSuggestion = -1;
    private int suggestionSerial;
    private int newTabSerial;
    private bool updatingNewTabInput;
    private bool updatingAddress;
    private sealed record OmniboxRow(string Title, string Detail, string Source, Uri? Target, bool SuggestSearch, string Input, bool IsRecent = false);
    private bool sessionDirty;
    private BrowserPageView view => tabs.ActiveTab.View;
    private double appliedContentHeight = -1;
    private double appliedSurfaceHeight = -1;

    /// <summary>The surface is viewport-sized: it covers the visible band
    /// (or the whole document when the document is shorter). The host grid
    /// carries the document height so the ScrollView scrolls the full
    /// extent; the surface sticks to the viewport via TranslationY.</summary>
    // Conditional scrollbar visibility (scrolling programme, 2026-12-03):
    // a bar is shown exactly when the corresponding scroll range is
    // nonzero — MAUI's ScrollBarVisibility.Always would show one even
    // when the content fits, so visibility is driven from the measured
    // overflow and refreshed whenever the layout or the viewport
    // changes. Horizontal overflow is the widest fragment's right edge
    // (the layout result carries no content width), recomputed only
    // when the layout object changes.
    private object? scrollBarLayoutSeen;
    private double contentWidthDips;

    private void UpdateScrollBarVisibility()
    {
        if (view.Layout is not { } layout) return;
        if (!ReferenceEquals(scrollBarLayoutSeen, layout))
        {
            scrollBarLayoutSeen = layout;
            // Horizontal overflow is the layout's SCROLLABLE overflow
            // rect (main's MainPage pattern): ink overflow (shadows,
            // outlines) cannot create a scroll range. Layouts that
            // predate the field fall back to the widest fragment's
            // right edge, as the branch did. Zoom-aware either way.
            if (layout.ScrollableOverflow.Width > 0)
            {
                contentWidthDips = ZoomGeometry.ToDips(layout.ScrollableOverflow.Width, Density, tabs.ActiveTab.Zoom);
            }
            else
            {
                double maxRight = 0;
                foreach (var fragment in layout.Fragments)
                {
                    var right = fragment.BorderBox.X + fragment.BorderBox.Width;
                    if (right > maxRight) maxRight = right;
                }
                contentWidthDips = ZoomGeometry.ToDips(maxRight, Density, tabs.ActiveTab.Zoom);
            }
        }
        var wantV = ZoomGeometry.ToDips(layout.ContentHeight, Density, tabs.ActiveTab.Zoom) > Scroller.Height + 1 ? ScrollBarVisibility.Always : ScrollBarVisibility.Never;
        var wantH = contentWidthDips > Scroller.Width + 1 ? ScrollBarVisibility.Always : ScrollBarVisibility.Never;
        if (Scroller.VerticalScrollBarVisibility != wantV || Scroller.HorizontalScrollBarVisibility != wantH)
        {
            // Scrollbar transitions are logged (scrolling programme,
            // 2026-12-03): the incident investigation found this path
            // logged nothing, which made a whole class of feedback
            // mechanisms unobservable. Transitions are rare.
            BrowserDebugLog.Log("scrollbar", $"visibility {Scroller.VerticalScrollBarVisibility}/{Scroller.HorizontalScrollBarVisibility} -> {wantV}/{wantH} contentH={layout.ContentHeight / Density:F0} contentW={contentWidthDips:F0} viewport={Scroller.Width:F0}x{Scroller.Height:F0} gen={view.CurrentGeneration}");
            Scroller.VerticalScrollBarVisibility = wantV;
            Scroller.HorizontalScrollBarVisibility = wantH;
        }
    }

    private bool ApplySurfaceHeight(string reason = "paint")
    {
        double viewport = Scroller.Height > 0 ? Scroller.Height : 600;
        double want = appliedContentHeight > 0 ? Math.Min(viewport, appliedContentHeight) : viewport;
        if (Math.Abs(want - appliedSurfaceHeight) > 1)
        {
            // Surface size changes are logged with their call site
            // (scrolling programme, 2026-12-03): requested size, the
            // viewport and document extents it was derived from, and
            // the rendering generation.
            BrowserDebugLog.Log("surface", $"surface height {appliedSurfaceHeight:F0} -> {want:F0} dips reason={reason} viewport={viewport:F0} content={appliedContentHeight:F0} gen={view.CurrentGeneration}");
            appliedSurfaceHeight = want;
            Surface.HeightRequest = want;
            return true;
        }
        return false;
    }
    private bool autoLoaded;
    private bool paintFailed;
    private double lastPaintWidth, lastPaintHeight;
    private int lastAllocWidth, lastAllocHeight;
    private string? imeHostNodeId;
    private bool imeSyncing;
    private string activityContents = "";
    private readonly HashSet<string> expandedActivityGroups = new(StringComparer.Ordinal);
    private TraceSnapshot? activitySnapshot;
    private bool restoringTabScroll;
    private int tabScrollRestoreSerial;

    /// <summary>The live shell page, for the debug server's IME-host
    /// endpoint.</summary>
    public static ShellPage? Current { get; private set; }

    public ShellPage()
    {
        var profile = new ProfileStore();
        tabs = new TabManager(profile);
        sessionStore = new SessionStore(profile.SessionPath);
        historyStore = new HistoryStore(profile);
        readingStore = new ReadingStore(profile);
        bookmarkStore = new BookmarkStore(profile);
        fileRendererStore = new FileRendererStore(profile);
        settingsStore = new SettingsStore(profile);
        settings = settingsStore.Read();
        omnibox = new Omnibox(settings, KnownHistoryHostAsync);
        downloadManager = new DownloadManager(new DownloadStore(profile), tabs.Fetcher,
            () => string.IsNullOrWhiteSpace(settings.DownloadFolder) ? SettingsOverlay.DefaultDownloadFolder() : settings.DownloadFolder,
            () => settings.RiskyFileBehavior);
        tabs.Fetcher.NavigationDownload = downloadManager.AcceptNavigation;
        InitializeComponent();
        secondaryHost = new SecondaryLayerHost(SecondaryLayerContainer);
        secondaryRegistry.Register("Settings", SecondaryBoundsMode.ViewportBound, () =>
        {
            settingsOverlay = new SettingsOverlay(settingsStore, fileRendererStore, settings, ApplySettings,
                selection => commands.ExecuteAsync("Data.Clear", selection),
                () => commands.ExecuteAsync("Debug.Open"),
                () => _ = commands.ExecuteAsync("Settings.Close"),
                $"NCT Browser {Microsoft.Maui.ApplicationModel.AppInfo.Current.VersionString} ({Microsoft.Maui.ApplicationModel.AppInfo.Current.BuildString})",
                Nct.Browser.Core.JavaScript.JavaScriptCoreEngine.IsAvailable);
            return settingsOverlay;
        });
        ApplySettings(settings);
        ApplySkin();
        if (LaunchOptions.Current.Url is { } initialUrl) UrlEntry.Text = initialUrl.AbsoluteUri;
        UpdateUrlDisplay();
        Current = this;
        // The private-network gate's development override must
        // never be silent: when it is active, every rig transcript
        // and debug log shows it (docs/private-network-access-plan.md).
        if (PrivateNetworkGate.OverrideActive)
            BrowserDebugLog.Log("network", "NCT_ALLOW_PRIVATE_NETWORK=1: the private-network gate's denial is DISABLED for this session (development override)");
        commands.Register("Nav.Back", () => TraverseAsync(-1));
        commands.Register("Nav.Forward", () => TraverseAsync(1));
        commands.Register("Nav.Reload", ReloadAsync);
        commands.Register("View.ZoomIn", () => { SetZoom(ZoomGeometry.Step(tabs.ActiveTab.Zoom, 1)); return Task.CompletedTask; });
        commands.Register("View.ZoomOut", () => { SetZoom(ZoomGeometry.Step(tabs.ActiveTab.Zoom, -1)); return Task.CompletedTask; });
        commands.Register("View.ZoomReset", () => { SetZoom(1); return Task.CompletedTask; });
        commands.Register("View.ZoomMenu", () => { ShowZoomMenu(); return Task.CompletedTask; });
        commands.Register("Tab.New", () => { NewTab(); return Task.CompletedTask; });
        commands.Register("Tab.Close", () => { CloseTab(tabs.ActiveTab); return Task.CompletedTask; });
        commands.Register<BrowserTab>("Tab.CloseTarget", tab => { CloseTab(tab); return Task.CompletedTask; });
        commands.Register<BrowserTab>("Tab.Select", tab => { SelectTab(tab); return Task.CompletedTask; });
        commands.Register<BrowserTab>("Tab.TogglePin", tab => { tabs.SetPinned(tab, !tab.IsPinned); sessionDirty = true; RenderTabs(); return Task.CompletedTask; });
        commands.Register<BrowserTab>("Tab.ToggleMute", tab => { tab.IsMuted = !tab.IsMuted; sessionDirty = true; RenderTabs(); return Task.CompletedTask; });
        commands.Register<BrowserTab>("Tab.CloseOthers", tab =>
        {
            foreach (var other in tabs.Tabs.Where(t => !ReferenceEquals(t, tab)).ToArray()) CloseTab(other);
            return Task.CompletedTask;
        });
        commands.Register("Tab.ToggleMuteActive", () => commands.ExecuteAsync("Tab.ToggleMute", tabs.ActiveTab));
        commands.Register<BrowserTab>("Tab.GroupNew", GroupNewAsync, "Move the tab into a new colour-coded group");
        commands.Register<(BrowserTab Tab, Guid? GroupId)>("Tab.SetGroup", move =>
        {
            tabs.SetTabGroup(move.Tab, move.GroupId);
            sessionDirty = true;
            RenderTabs();
            return Task.CompletedTask;
        });
        commands.Register<Guid>("Group.ToggleCollapsed", id => { tabs.UpdateGroup(id, collapsed: !tabs.Groups.First(group => group.Id == id).Collapsed); sessionDirty = true; RenderTabs(); return Task.CompletedTask; });
        commands.Register<Guid>("Group.Rename", GroupRenameAsync);
        commands.Register<Guid>("Group.NextColor", id =>
        {
            var current = tabs.Groups.First(group => group.Id == id).Color;
            tabs.UpdateGroup(id, color: TabManager.NextGroupColor(current));
            sessionDirty = true;
            RenderTabs();
            return Task.CompletedTask;
        });
        commands.Register<Guid>("Group.Remove", id => { tabs.RemoveGroup(id); sessionDirty = true; RenderTabs(); return Task.CompletedTask; });
        commands.Register("Debug.Open", () => { OnDebug(this, EventArgs.Empty); return Task.CompletedTask; });
        commands.Register<(BrowserTab Tab, BrowserTab Destination, bool After)>("Tab.Move", move =>
        {
            if (tabs.Move(move.Tab, move.Destination, move.After)) { sessionDirty = true; RenderTabs(); }
            return Task.CompletedTask;
        });
        commands.Register("Tab.ReopenClosed", () => { ReopenTab(); return Task.CompletedTask; });
        commands.Register("Tab.ShowList", () => { ShowTabList(); return Task.CompletedTask; });
        commands.Register("Bookmark.Add", OpenBookmarkEditorAsync);
        commands.Register("Bookmark.Manager", OpenBookmarkManagerAsync);
        commands.Register("History.OpenPage", OpenHistoryAsync);
        commands.Register<Uri>("History.Open", uri => NavigateToAsync(uri));
        commands.Register("Reading.OpenPage", OpenReadingAsync, "Show the read-later list");
        commands.Register("Reading.AddPage", AddReadingAsync, "Save the current page to the reading list");
        commands.Register<Uri>("Reading.Open", uri => NavigateToAsync(uri));
        commands.Register("Tab.Search", OpenTabSwitcherAsync, "Search and switch tabs");
        commands.Register("Palette.Open", OpenPaletteAsync, "Show the command palette");
        commands.Register("Find.Open", () => { OpenFind(); return Task.CompletedTask; }, "Find in page");
        commands.Register("Page.Save", SavePageChoiceAsync, "Save this page (complete, HTML, text, or PDF)");
        commands.Register("Page.SaveComplete", () => SavePageAsync(PageSaveKind.Complete), "Save this page complete with its resources");
        commands.Register("Page.SaveHtml", () => SavePageAsync(PageSaveKind.Html), "Save this page as HTML");
        commands.Register("Page.SaveText", () => SavePageAsync(PageSaveKind.Text), "Save this page as text");
        commands.Register("Page.SavePdf", () => SavePageAsync(PageSaveKind.Pdf), "Save this page as PDF");
        commands.Register("Page.Print", PrintPageAsync, "Print this page");
        commands.Register("Find.Next", () => { StepFind(1); return Task.CompletedTask; });
        commands.Register("Find.Prev", () => { StepFind(-1); return Task.CompletedTask; });
        commands.Register("Find.Close", () => { CloseFind(); return Task.CompletedTask; });
        commands.Register("Settings.Open", OpenSettingsAsync, "Open Settings on the Secondary Layer");
        commands.Register("Settings.Close", CloseSettingsAsync);
        commands.Register("View.ToggleBookmarksBar", ToggleBookmarksBarAsync, "Show or hide the bookmarks bar");
        commands.Register("Tab.TogglePinActive", TogglePinActiveAsync, "Pin or unpin the active tab");
        commands.Register("Projects.Toggle", () => { ToggleDrawer("projects"); return Task.CompletedTask; }, "Show the projects drawer");
        commands.Register("Activity.Toggle", () => { OnActivity(this, EventArgs.Empty); return Task.CompletedTask; }, "Show the page activity drawer");
        commands.Register("Debug.Toggle", () => { ToggleDrawer("debug"); return Task.CompletedTask; }, "Show the debug drawer");
        commands.Register("App.Quit", QuitAsync, "Quit NCT Browser");
        commands.Register("Help.Shortcuts", ShowShortcutsAsync, "Show keyboard shortcuts");
        commands.Register("Nct.CheckUpdates", CheckUpdatesAsync, "Check for updates");
        commands.Register<BrowserTab>("History.ReopenSpecific", tab => ReopenSpecificAsync(tab));
        commands.Register("Data.ClearDialog", () => OpenSettingsAtAsync("privacy"), "Open clearing of browsing data");
        commands.Register("Info.About", () => { ToggleAbout(); return Task.CompletedTask; }, "Show build information");
        commands.Register("Site.Info", () => { ShowSiteInfo(); return Task.CompletedTask; });
        commands.Register<Uri>("Site.ClearData", uri => { ClearSiteData(uri); return Task.CompletedTask; });
        commands.Register<ClearDataSelection>("Data.Clear", ClearBrowsingDataAsync);
        commands.Register("Downloads.Open", OpenDownloadsAsync);
        commands.Register<(Uri Uri, string? Name)>("Download.Start", start => StartDownloadAsync(start.Uri, start.Name));
        commands.Register<Guid>("Download.Cancel", id => { downloadManager.Cancel(id); return Task.CompletedTask; });
        commands.Register<Guid>("Download.Resume", downloadManager.ResumeAsync);
        commands.Register<Guid>("Download.Keep", id => { downloadManager.KeepBlocked(id); return Task.CompletedTask; });
        commands.Register<Guid>("Download.ShowFolder", id => { ShowDownloadFolder(id); return Task.CompletedTask; });
        commands.Register<BookmarkItem>("Bookmark.Open", OpenBookmarkAsync);
        commands.Register("Nav.SubmitInput", SubmitOmniboxAsync);
        commands.Register("NewTab.Search", SubmitNewTabSearchAsync);
        commands.Register<Uri>("NewTab.Open", uri => NavigateToAsync(uri));
        commands.Register<int>("Omnibox.AcceptSuggestion", AcceptSuggestionAsync);
        commands.Register<int>("Omnibox.MoveSelection", delta => { MoveSuggestionSelection(delta); return Task.CompletedTask; });
        commands.Register("Omnibox.Cancel", () => { CancelOmnibox(); return Task.CompletedTask; });
        commands.Register("Omnibox.DeleteRecent", DeleteSelectedRecentAsync);
        commands.Register("Nav.FocusAddress", () => { FocusAddressEntry(); UrlEntry.CursorPosition = 0; UrlEntry.SelectionLength = UrlEntry.Text?.Length ?? 0; return Task.CompletedTask; });
        // Progressive presentation: the surface repaints when a page
        // publishes and again as its images arrive, rather than only
        // when the whole navigation task settles. The events fire on
        // pipeline/collector threads; marshal to the UI thread.
        AttachTab(tabs.ActiveTab);
        downloadManager.Changed += record => MainThread.BeginInvokeOnMainThread(() => OnDownloadChanged(record));
        RenderTabs();
        RenderBookmarksBar();
        var tap = new TapGestureRecognizer();
        tap.Tapped += OnSurfaceTapped;
        Surface.GestureRecognizers.Add(tap);
        // Pointer state feeds the dynamic pseudo-classes (:hover,
        // :active): the view hit-tests the position and re-runs the
        // cascade when the hovered or pressed element changes.
        var pointer = new PointerGestureRecognizer();
        pointer.PointerMoved += (_, e) => { if (e.GetPosition(Surface) is { } p && view.PointerMoved(ZoomGeometry.ToLayout(p.X, Density, tabs.ActiveTab.Zoom), ZoomGeometry.ToLayout(p.Y + Scroller.ScrollY, Density, tabs.ActiveTab.Zoom))) Surface.InvalidateSurface(); };
        pointer.PointerPressed += (_, e) => { if (e.GetPosition(Surface) is { } p && view.PointerPressed(ZoomGeometry.ToLayout(p.X, Density, tabs.ActiveTab.Zoom), ZoomGeometry.ToLayout(p.Y + Scroller.ScrollY, Density, tabs.ActiveTab.Zoom))) Surface.InvalidateSurface(); };
        pointer.PointerReleased += (_, _) => { if (view.PointerReleased()) Surface.InvalidateSurface(); };
        pointer.PointerExited += (_, _) => { if (view.PointerExited()) Surface.InvalidateSurface(); };
        Surface.GestureRecognizers.Add(pointer);
        DebugBridge.Current.View = view;
        DebugBridge.Current.Navigate = uri => NavigateToAsync(uri);
        DebugBridge.Current.SurfaceSize = () => (lastPaintWidth, lastPaintHeight);
        ImeEntry.TextChanged += OnImeHostTextChanged;
        ImeEditor.TextChanged += OnImeHostTextChanged;
        ImeEntry.Completed += (_, _) => { if (view.SendKey("Enter")) Surface.InvalidateSurface(); };
        ImeEntry.Unfocused += (_, _) => HideImeHost();
        ImeEditor.Unfocused += (_, _) => HideImeHost();
        Scroller.Scrolled += (_, e) => { WheelTrace.Log($"scrolled y={e.ScrollY:F1} x={e.ScrollX:F1}"); HideImeHost(); Surface.TranslationY = e.ScrollY; if (!restoringTabScroll) { tabs.ActiveTab.ScrollX = e.ScrollX; tabs.ActiveTab.ScrollY = e.ScrollY; sessionDirty = true; } view.SetScrollOffset(ZoomGeometry.ToLayout(e.ScrollX, Density, tabs.ActiveTab.Zoom), ZoomGeometry.ToLayout(e.ScrollY, Density, tabs.ActiveTab.Zoom)); Surface.InvalidateSurface(); };
        Scroller.SizeChanged += (_, _) => { UpdateScrollBarVisibility(); if (ApplySurfaceHeight("scroller-resize")) Surface.InvalidateSurface(); };
        AttachKeyboardCapture();
        AttachShellShortcuts();
        AttachOmniboxKeyboard();
        UrlEntry.Unfocused += (_, _) => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () =>
        {
            if (!UrlEntry.IsFocused) CloseSuggestions();
        });
        BrowserDebugLog.Log("shell", "main page created; debug bridge registered");
        WheelTrace.Log("ui thread (main page ctor)");
    }

    private void AttachTab(BrowserTab tab)
    {
        tab.View.PagePublished += () => MainThread.BeginInvokeOnMainThread(() =>
        {
            tab.IsNewTab = false;
            RenderTabs();
            if (ReferenceEquals(tab, tabs.ActiveTab)) { UpdateNewTabSurface(); Surface.InvalidateSurface(); RefreshWinTitle(); }
        });
        tab.View.ContentChanged += () => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (ReferenceEquals(tab, tabs.ActiveTab))
            {
                if (FindBar.IsVisible) RefreshFindMatches();
                Surface.InvalidateSurface();
            }
        });
        tab.View.HistoryChanged += () =>
        {
            var visitedUri = tab.View.CurrentUri;
            var restoring = tab.PendingHistory is not null;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                sessionDirty = true;
                if (!restoring && visitedUri is { Scheme: "http" or "https" } && visitedUri.AbsoluteUri != tab.LastRecordedUri)
                {
                    tab.LastRecordedUri = visitedUri.AbsoluteUri;
                    _ = RecordHistoryAsync(visitedUri);
                }
                RenderTabs();
                if (ReferenceEquals(tab, tabs.ActiveTab)) { UpdateHistoryUi(); UpdateBookmarkStar(); UpdateSiteIndicator(); }
            });
        };
        tab.View.NavigationProgress += info => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (ReferenceEquals(tab, tabs.ActiveTab)) OnNavigationProgress(info);
        });
    }

    private async Task RecordHistoryAsync(Uri uri)
    {
        try
        {
            await historyStore.RecordAsync(new HistoryVisit(uri.AbsoluteUri, uri.Host, DateTimeOffset.UtcNow));
            if (tabs.ActiveTab.IsNewTab) _ = RefreshNewTabAsync(tabs.ActiveTab);
        }
        catch (Exception ex) { BrowserDebugLog.LogException("history", ex); }
    }

    private void OnBookmark(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Bookmark.Add");

    private async Task OpenBookmarkEditorAsync()
    {
        if (view.CurrentUri is not { Scheme: "http" or "https" } uri) return;
        try
        {
            var existing = bookmarkStore.FindUrl(uri.AbsoluteUri);
            var editor = new BookmarkEditorPage(bookmarkStore, uri, existing, () =>
            {
                RenderBookmarksBar();
                UpdateBookmarkStar();
            });
            await Navigation.PushModalAsync(editor);
        }
        catch (Exception ex) { SetStatus($"Bookmarks unavailable: {ex.Message}"); BrowserDebugLog.LogException("bookmarks", ex); }
    }

    private async Task OpenBookmarkManagerAsync()
    {
        try
        {
            await Navigation.PushModalAsync(new BookmarkManagerPage(bookmarkStore,
                bookmark => commands.ExecuteAsync("Bookmark.Open", bookmark), () => { RenderBookmarksBar(); UpdateBookmarkStar(); }));
        }
        catch (Exception ex) { SetStatus($"Bookmarks unavailable: {ex.Message}"); BrowserDebugLog.LogException("bookmarks", ex); }
    }

    private async Task OpenHistoryAsync()
    {
        try { await Navigation.PushModalAsync(new HistoryPage(historyStore, uri => commands.ExecuteAsync("History.Open", uri))); }
        catch (Exception ex) { SetStatus($"History unavailable: {ex.Message}"); BrowserDebugLog.LogException("history", ex); }
    }

    private async Task OpenReadingAsync()
    {
        try { await Navigation.PushModalAsync(new ReadingPage(readingStore, uri => commands.ExecuteAsync("Reading.Open", uri))); }
        catch (Exception ex) { SetStatus($"Reading list unavailable: {ex.Message}"); BrowserDebugLog.LogException("reading", ex); }
    }

    private Task AddReadingAsync()
    {
        if (view.CurrentUri is not { Scheme: "http" or "https" } uri) { SetStatus("Only web pages can be saved to the reading list."); return Task.CompletedTask; }
        try { readingStore.Add(uri.AbsoluteUri, uri.Host); SetStatus("Saved to the reading list."); }
        catch (Exception ex) { SetStatus($"Reading list unavailable: {ex.Message}"); BrowserDebugLog.LogException("reading", ex); }
        return Task.CompletedTask;
    }

    private async Task OpenTabSwitcherAsync()
    {
        try { await Navigation.PushModalAsync(new TabSwitcherPage(tabs.Tabs, tab => { SelectTab(tab); return Task.CompletedTask; })); }
        catch (Exception ex) { SetStatus($"Tab search unavailable: {ex.Message}"); BrowserDebugLog.LogException("tabs", ex); }
    }

    private async Task OpenPaletteAsync()
    {
        try { await Navigation.PushModalAsync(new CommandPalettePage(commands)); }
        catch (Exception ex) { SetStatus($"Command palette unavailable: {ex.Message}"); BrowserDebugLog.LogException("palette", ex); }
    }

    private IReadOnlyList<FindMatch> findMatches = [];
    private int findIndex = -1;

    private void OpenFind()
    {
        if (view.CurrentUri is null && view.Layout is null) { SetStatus("Nothing to search yet."); return; }
        FindBar.IsVisible = true;
        FindEntry.Focus();
        RefreshFindMatches();
    }

    private void CloseFind()
    {
        FindBar.IsVisible = false;
        findMatches = [];
        findIndex = -1;
        FindCount.Text = "";
        FocusCanvasForKeys();
        try { view.ClearFindHighlights(); } catch (Exception ex) { BrowserDebugLog.LogException("find", ex); }
        Surface.InvalidateSurface();
    }

    private void PushFindHighlights()
    {
        try
        {
            if (findMatches.Count == 0 || findIndex < 0 || findIndex >= findMatches.Count) view.ClearFindHighlights();
            else view.SetFindHighlights(findMatches.Select(match => (match.NodeId, match.Start, match.End)).ToArray(), findIndex);
        }
        catch (Exception ex) { BrowserDebugLog.LogException("find", ex); }
    }

    private void OnFindTextChanged(object? sender, TextChangedEventArgs e) => RefreshFindMatches();

    private void OnFindNext(object? sender, EventArgs e) => StepFind(1);

    private void OnFindPrev(object? sender, EventArgs e) => StepFind(-1);

    private void OnFindClose(object? sender, EventArgs e) => CloseFind();

    private void RefreshFindMatches()
    {
        if (!FindBar.IsVisible) return;
        var query = FindEntry.Text ?? "";
        findMatches = CollectFindMatches(query);
        findIndex = findMatches.Count == 0 ? -1 : 0;
        UpdateFindCount();
        PushFindHighlights();
        if (findIndex >= 0) ScrollToFindMatch();
        else Surface.InvalidateSurface();
    }

    private void StepFind(int delta)
    {
        if (!FindBar.IsVisible) { OpenFind(); return; }
        RefreshFindMatchesQuiet();
        if (findMatches.Count == 0) return;
        findIndex = (findIndex + delta + findMatches.Count) % findMatches.Count;
        UpdateFindCount();
        PushFindHighlights();
        ScrollToFindMatch();
        Surface.InvalidateSurface();
    }

    private void RefreshFindMatchesQuiet()
    {
        var query = FindEntry.Text ?? "";
        var fresh = CollectFindMatches(query);
        if (!fresh.SequenceEqual(findMatches))
        {
            findMatches = fresh;
            findIndex = findMatches.Count == 0 ? -1 : 0;
            UpdateFindCount();
        }
    }

    private IReadOnlyList<FindMatch> CollectFindMatches(string query)
    {
        try
        {
            if (string.IsNullOrEmpty(query) || view.Document is not { } document || view.Layout is not { } layout) return [];
            var nodes = document.Descendants(document.DocumentNode)
                .Where(node => node.Kind == Nct.Layout.Browser.BrowserNodeKind.Text && node.Id is not null && !string.IsNullOrEmpty(node.Text))
                .Select(node => (node.Id!, node.Text!)).ToArray();
            var units = Nct.Browser.Rendering.SelectionGeometry.Units(layout)
                .Select(unit => new FindUnit(unit.NodeId, unit.Text, unit.Start, unit.Rect.X, unit.Rect.Y, unit.Rect.Width, unit.Rect.Height)).ToArray();
            return FindInPage.Search(nodes, units, query);
        }
        catch (Exception ex) { BrowserDebugLog.LogException("find", ex); return []; }
    }

    private void UpdateFindCount() => FindCount.Text = findMatches.Count == 0
        ? ((FindEntry.Text ?? "").Length == 0 ? "" : "No matches")
        : $"{findIndex + 1} of {findMatches.Count}";

    private void ScrollToFindMatch()
    {
        if (findIndex < 0 || findIndex >= findMatches.Count) return;
        var match = findMatches[findIndex];
        var zoom = tabs.ActiveTab.Zoom;
        var targetY = Math.Max(0, ZoomGeometry.ToDips(match.Y + match.Height / 2, Density, zoom) - Scroller.Height / 2);
        _ = Scroller.ScrollToAsync(Scroller.ScrollX, targetY, false);
    }

    private enum PageSaveKind { Html, Text, Pdf, Complete }

    private async Task SavePageChoiceAsync()
    {
        var choice = await DisplayActionSheetAsync("Save this page", "Cancel", null, "Complete", "HTML only", "Text only", "PDF");
        try
        {
            await (choice switch
            {
                "Complete" => SavePageAsync(PageSaveKind.Complete),
                "HTML only" => SavePageAsync(PageSaveKind.Html),
                "Text only" => SavePageAsync(PageSaveKind.Text),
                "PDF" => SavePageAsync(PageSaveKind.Pdf),
                _ => Task.CompletedTask,
            });
        }
        catch (Exception ex) { SetStatus($"Page could not be saved: {ex.Message}"); BrowserDebugLog.LogException("save", ex); }
    }

    private string SaveFolder() => string.IsNullOrWhiteSpace(settings.DownloadFolder)
        ? SettingsOverlay.DefaultDownloadFolder() : settings.DownloadFolder;

    private static string AvailableSavePath(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        for (var i = 1; File.Exists(path); i++)
            path = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        return path;
    }

    private async Task SavePageAsync(PageSaveKind kind)
    {
        if (view.CurrentUri is not { Scheme: "http" or "https" } uri || view.Layout is not { } layout)
        {
            SetStatus("Nothing to save yet.");
            return;
        }
        try
        {
            var directory = Path.GetFullPath(SaveFolder());
            Directory.CreateDirectory(directory);
            switch (kind)
            {
                case PageSaveKind.Html:
                {
                    var page = await tabs.Fetcher.FetchAsync(uri);
                    var path = AvailableSavePath(directory, PageSaver.FileNameFor(uri, ".html"));
                    await File.WriteAllBytesAsync(path, page.Bytes);
                    SetStatus($"Saved HTML to {path}.");
                    break;
                }
                case PageSaveKind.Text:
                {
                    if (view.Document is not { } document) { SetStatus("Nothing to save yet."); return; }
                    var text = PageSaver.BuildText(document.Descendants(document.DocumentNode)
                        .Where(node => node.Kind == Nct.Layout.Browser.BrowserNodeKind.Text && node.Text is not null)
                        .Select(node => (node.Id ?? "", node.Text!)));
                    var path = AvailableSavePath(directory, PageSaver.FileNameFor(uri, ".txt"));
                    await File.WriteAllTextAsync(path, text);
                    SetStatus($"Saved text to {path}.");
                    break;
                }
                case PageSaveKind.Complete:
                {
                    if (view.Document is not { } document) { SetStatus("Nothing to save yet."); return; }
                    var result = await SaveCompleteAsync(document, uri, directory);
                    SetStatus(result);
                    break;
                }
                default:
                {
                    var path = AvailableSavePath(directory, PageSaver.FileNameFor(uri, ".pdf"));
                    await RenderPdfWithoutFindAsync(path, layout);
                    SetStatus($"Saved PDF to {path}.");
                    break;
                }
            }
        }
        catch (Exception ex) { SetStatus($"Page could not be saved: {ex.Message}"); BrowserDebugLog.LogException("save", ex); }
    }

    private async Task<string> SaveCompleteAsync(Nct.Layout.Browser.BrowserDocument document, Uri uri, string directory)
    {
        var urls = PageSerializer.CollectResourceUrls(document.DocumentNode, uri).Take(200).ToArray();
        var stem = Path.GetFileNameWithoutExtension(PageSaver.FileNameFor(uri, ".html"));
        var folderName = DownloadManager.SafeFileName(stem + "_files");
        if (folderName.Length == 0) folderName = "page_files";
        var folder = Path.Combine(directory, folderName);
        for (var i = 2; Directory.Exists(folder); i++) folder = Path.Combine(directory, $"{folderName} ({i})");
        Directory.CreateDirectory(folder);
        var rewrites = new Dictionary<string, string>(StringComparer.Ordinal);
        var saved = 0;
        for (var i = 0; i < urls.Length; i++)
        {
            try
            {
                if (!Uri.TryCreate(urls[i], UriKind.Absolute, out var resource)) continue;
                var page = await tabs.Fetcher.FetchAsync(resource);
                if (page.Bytes.Length is 0 or > 25 * 1024 * 1024) continue;
                var leaf = Path.GetFileName(resource.LocalPath.TrimEnd('/'));
                if (string.IsNullOrEmpty(Path.GetExtension(leaf))) leaf += ".bin";
                var fileName = DownloadManager.SafeFileName($"{i:000}-{leaf}");
                await File.WriteAllBytesAsync(Path.Combine(folder, fileName), page.Bytes);
                rewrites[urls[i]] = $"{Path.GetFileName(folder)}/{fileName}";
                saved++;
            }
            catch (Exception ex) { BrowserDebugLog.LogException("save", ex); }
        }
        var html = PageSerializer.Serialize(document.DocumentNode, uri, rewrites);
        var path = AvailableSavePath(directory, PageSaver.FileNameFor(uri, ".html"));
        await File.WriteAllTextAsync(path, html);
        return saved == urls.Length
            ? $"Saved complete page to {path}."
            : $"Saved page to {path} with {saved} of {urls.Length} resources; the rest were skipped.";
    }

    /// <summary>Renders a PDF without find highlights: printed
    /// pages never carry them, so the engine highlights are
    /// suspended for the render and restored after.</summary>
    private async Task RenderPdfWithoutFindAsync(string path, Nct.Layout.Browser.LayoutResult layout)
    {
        var matches = findMatches.Select(match => (match.NodeId, match.Start, match.End)).ToArray();
        var index = findIndex;
        try { view.ClearFindHighlights(); } catch (Exception ex) { BrowserDebugLog.LogException("print", ex); }
        try { await Task.Run(() => RenderPdf(path, layout)); }
        finally
        {
            if (FindBar.IsVisible && matches.Length > 0 && index >= 0 && index < matches.Length)
            {
                try { view.SetFindHighlights(matches, index); } catch (Exception ex) { BrowserDebugLog.LogException("print", ex); }
            }
        }
    }

    private void RenderPdf(string path, Nct.Layout.Browser.LayoutResult layout)
    {
        var contentWidth = 0.0;
        foreach (var fragment in layout.Fragments)
        {
            var right = fragment.BorderBox.X + fragment.BorderBox.Width;
            if (right > contentWidth) contentWidth = right;
        }
        if (contentWidth <= 0 || layout.ContentHeight <= 0) throw new InvalidOperationException("The page has no laid-out content to print.");
        const double pageWidthPoints = 595;
        var scale = pageWidthPoints / contentWidth;
        if (layout.ContentHeight * scale > 14000) scale = 14000 / layout.ContentHeight;
        using var stream = File.OpenWrite(path);
        try
        {
            using var document = SkiaSharp.SKDocument.CreatePdf(stream);
            using var canvas = document.BeginPage((float)(contentWidth * scale), (float)(layout.ContentHeight * scale));
            canvas.Scale((float)scale);
            view.Paint(canvas, contentWidth, new SkiaSharp.SKRect(0, 0, (float)contentWidth, (float)layout.ContentHeight), layout.ContentHeight);
            document.EndPage();
            document.Close();
        }
        catch
        {
            try { File.Delete(path); } catch (IOException) { }
            throw;
        }
    }

    private async Task PrintPageAsync()
    {
        if (view.CurrentUri is not { Scheme: "http" or "https" } || view.Layout is null)
        {
            SetStatus("Nothing to print yet.");
            return;
        }
        try
        {
            var directory = Path.GetFullPath(SaveFolder());
            Directory.CreateDirectory(directory);
            var path = AvailableSavePath(directory, PageSaver.FileNameFor(view.CurrentUri, ".pdf"));
            await RenderPdfWithoutFindAsync(path, view.Layout);
            SetStatus($"Opened {path} for printing.");
            await Microsoft.Maui.ApplicationModel.Launcher.OpenAsync(new Microsoft.Maui.ApplicationModel.OpenFileRequest("Print page", new Microsoft.Maui.Storage.ReadOnlyFile(path)));
        }
        catch (Exception ex) { SetStatus($"Page could not be printed: {ex.Message}"); BrowserDebugLog.LogException("print", ex); }
    }

    private void OnSettings(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Settings.Open");

    private void OnAppMenu(object? sender, EventArgs e)
    {
        if (sender is not Button button || button.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        void Add(string text, string command)
        {
            var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = text };
            item.Click += (_, _) => _ = commands.ExecuteAsync(command);
            menu.Items.Add(item);
        }
        Add("New tab", "Tab.New");
        Add("History", "History.OpenPage");
        Add("Downloads", "Downloads.Open");
        Add("Reading list", "Reading.OpenPage");
        Add("Bookmarks", "Bookmark.Manager");
        Add("Find in page", "Find.Open");
        Add("Save page", "Page.Save");
        Add("Settings", "Settings.Open");
        Add("About", "Info.About");
        menu.ShowAt(native);
    }

    private void OnSiteInfo(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Site.Info");

    private void UpdateSiteIndicator()
    {
        if (SiteIndicator is null) return;
        var uri = view.CurrentUri;
        SiteIndicator.IsEnabled = uri is { Scheme: "http" or "https" };
        SiteIndicator.Text = uri?.Scheme switch { "https" => "🔒", "http" => "Not secure", _ => "?" };
        SemanticProperties.SetDescription(SiteIndicator, uri?.Scheme switch
        {
            "https" => "HTTPS connection; open site information",
            "http" => "Not secure; open site information",
            _ => "No site information available"
        });
    }

    private void ShowSiteInfo()
    {
        if (view.CurrentUri is not { Scheme: "http" or "https" } uri || SiteIndicator.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        try
        {
            var data = tabs.GetSiteData(uri);
            var flyout = new Microsoft.UI.Xaml.Controls.Flyout();
            var panel = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 8, MaxWidth = 360 };
            void AddText(string value) => panel.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock { Text = value, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap });
            AddText(uri.GetLeftPart(UriPartial.Authority));
            AddText(uri.Scheme == "https" ? "HTTPS connection. Certificate details are not available in this view." : "Not secure: this connection uses HTTP.");
            AddText($"Cookies accessible to this host: {data.Cookies}. Local storage entries for this origin: {data.LocalStorageEntries}. Session storage entries in open or recently closed tabs: {data.SessionStorageEntries}.");
            AddText("Cookies may be shared with related hosts. Site reputation checks and synthetic-device controls are not yet available.");
            var clear = new Microsoft.UI.Xaml.Controls.Button { Content = "Clear data for this site" };
            clear.Click += async (_, _) =>
            {
                flyout.Hide();
                if (!await DisplayAlertAsync("Clear site data", $"Clear cookies accessible to {uri.Host} and this origin's web storage? Shared cookies may also affect related sites.", "Clear", "Cancel")) return;
                try { await commands.ExecuteAsync("Site.ClearData", uri); }
                catch (Exception ex) { SetStatus($"Site data could not be fully cleared: {ex.Message}"); BrowserDebugLog.LogException("site-data", ex); }
            };
            panel.Children.Add(clear);
            flyout.Content = panel;
            flyout.ShowAt(native);
        }
        catch (Exception ex) { SetStatus($"Site information unavailable: {ex.Message}"); BrowserDebugLog.LogException("site-data", ex); }
    }

    private void ClearSiteData(Uri uri)
    {
        if (!tabs.ClearSiteData(uri)) throw new IOException("Cookies and in-memory storage were cleared, but local storage could not be saved.");
        SetStatus($"Site data cleared for {uri.Host}.");
    }

    private void OnDownloads(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Downloads.Open");
    private void OnDismissInfo(object? sender, EventArgs e) { infoSerial++; InfoBar.IsVisible = false; }

    private async Task OpenDownloadsAsync()
    {
        try { await Navigation.PushModalAsync(new DownloadsPage(downloadManager, (name, id) => commands.ExecuteAsync(name, id))); }
        catch (Exception ex) { SetStatus($"Downloads unavailable: {ex.Message}"); BrowserDebugLog.LogException("downloads", ex); }
    }

    private async Task StartDownloadAsync(Uri uri, string? name)
    {
        try { await downloadManager.StartAsync(uri, name); }
        catch (Exception ex) { ShowInfo($"Download failed: {ex.Message}", false); BrowserDebugLog.LogException("downloads", ex); }
    }

    private void OnDownloadChanged(DownloadRecord record)
    {
        if (record.State == DownloadState.Active && announcedDownloads.Add(record.Id))
            ShowChip($"Download started: {Path.GetFileName(record.FilePath)}");
        else if (record.State == DownloadState.Blocked)
            ShowInfo($"Blocked potentially unsafe file: {Path.GetFileName(record.FilePath)}", false);
        else if (record.State == DownloadState.Failed)
            ShowInfo($"Download failed: {Path.GetFileName(record.FilePath)}", false);
    }

    private void ShowInfo(string message, bool temporary)
    {
        var serial = ++infoSerial;
        InfoBarText.Text = message;
        InfoBar.IsVisible = true;
        if (temporary) Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(5), () => { if (serial == infoSerial) InfoBar.IsVisible = false; });
    }

    private void ShowDownloadFolder(Guid id)
    {
        var record = downloadManager.Records.FirstOrDefault(item => item.Id == id) ?? throw new InvalidOperationException("Download no longer exists.");
        var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = true };
        if (record.State == DownloadState.Completed && File.Exists(record.FilePath))
        {
            start.ArgumentList.Add("/select,");
            start.ArgumentList.Add(record.FilePath);
        }
        else start.ArgumentList.Add(Path.GetDirectoryName(record.FilePath)!);
        System.Diagnostics.Process.Start(start);
    }

    private Task OpenSettingsAsync()
    {
        try
        {
            if (settingsOverlay is null || !secondaryHost.IsShowing) secondaryHost.Show(secondaryRegistry.Get("Settings"));
            settingsOverlay?.Refresh(settings);
        }
        catch (Exception ex) { SetStatus($"Settings unavailable: {ex.Message}"); BrowserDebugLog.LogException("settings", ex); }
        return Task.CompletedTask;
    }

    private Task CloseSettingsAsync()
    {
        secondaryHost.Hide();
        settingsOverlay = null;
        FocusCanvasForKeys();
        return Task.CompletedTask;
    }

    private void ApplySettings(BrowserSettings value)
    {
        settings = value;
        omnibox.UpdateSettings(value);
        if (Application.Current is { } app)
            app.UserAppTheme = value.Appearance switch { "light" => AppTheme.Light, "dark" => AppTheme.Dark, _ => AppTheme.Unspecified };
        Toolbar.Padding = value.ToolbarDensity == "compact" ? new Thickness(8, 2) : new Thickness(8);
        Toolbar.ColumnSpacing = value.ToolbarDensity == "compact" ? 4 : 8;
        if (skinReady)
        {
            ApplySkinResources();
            ApplyShellLayout();
            if (settingsOverlay is not null) settingsOverlay.LayoutMode = value.SettingsLayout;
        }
        else RenderBookmarksBar();
    }

    private async Task ClearBrowsingDataAsync(ClearDataSelection selection)
    {
        if (selection.History) await historyStore.ClearAsync();
        if (selection.Omnibox) await historyStore.DeleteOmniboxEntryAsync();
        if (selection.SiteData && !tabs.ClearSiteData())
            throw new IOException("Web storage was cleared in memory but could not be written to the profile.");
        CloseSuggestions();
    }

    private Task OpenBookmarkAsync(BookmarkItem bookmark)
    {
        if (bookmark.Url is null || !Uri.TryCreate(bookmark.Url, UriKind.Absolute, out var uri)) return Task.CompletedTask;
        return NavigateToAsync(uri);
    }

    private void UpdateBookmarkStar()
    {
        if (BookmarkStar is null) return;
        var uri = view.CurrentUri;
        BookmarkStar.IsVisible = uri is { Scheme: "http" or "https" } && !(SuggestionPopup?.IsVisible ?? false);
        if (!BookmarkStar.IsVisible || uri is null) return;
        try { var marked = bookmarkStore.FindUrl(uri.AbsoluteUri) is not null; BookmarkStar.Text = "★"; BookmarkStar.TextColor = marked ? NctSkin.GreenT : NctSkin.Muted; }
        catch (Exception ex) { BookmarkStar.IsVisible = false; BrowserDebugLog.LogException("bookmarks", ex); }
    }

    private void RenderBookmarksBar()
    {
        try
        {
            var items = bookmarkStore.Read();
            BookmarksBarItems.Children.Clear();
            var manager = new Button { Text = "Bookmarks", Padding = new Thickness(10, 2) };
            NctSkin.ApplyButton(manager);
            manager.MinimumHeightRequest = 30;
            manager.Clicked += (_, _) => _ = commands.ExecuteAsync("Bookmark.Manager");
            BookmarksBarItems.Children.Add(manager);
            foreach (var item in items.Where(item => item.ParentId is null))
            {
                var button = new Button { Text = item.Url is null ? $"📁 {item.Title}" : item.Title, Padding = new Thickness(10, 2) };
                NctSkin.ApplyButton(button);
                button.MinimumHeightRequest = 30;
                if (item.Url is null) button.Clicked += (_, _) => ShowBookmarkFolder(button, item, items);
                else button.Clicked += (_, _) => _ = commands.ExecuteAsync("Bookmark.Open", item);
                BookmarksBarItems.Children.Add(button);
            }
            BookmarksBar.IsVisible = settings.BookmarksBarVisible && BookmarksBarItems.Children.Count > 0;
        }
        catch (Exception ex) { BookmarksBar.IsVisible = false; BrowserDebugLog.LogException("bookmarks", ex); }
    }

    private void ShowBookmarkFolder(Button button, BookmarkItem folder, IReadOnlyList<BookmarkItem> items)
    {
        if (button.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        void AddChildren(Guid parent, IList<Microsoft.UI.Xaml.Controls.MenuFlyoutItemBase> destination)
        {
            foreach (var child in items.Where(item => item.ParentId == parent))
            {
                if (child.Url is null)
                {
                    var submenu = new Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem { Text = child.Title };
                    AddChildren(child.Id, submenu.Items);
                    destination.Add(submenu);
                }
                else
                {
                    var link = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = child.Title };
                    link.Click += (_, _) => _ = commands.ExecuteAsync("Bookmark.Open", child);
                    destination.Add(link);
                }
            }
        }
        AddChildren(folder.Id, menu.Items);
        if (menu.Items.Count == 0) menu.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "Empty folder", IsEnabled = false });
        menu.ShowAt(native);
    }

    private IReadOnlyList<BookmarkItem> SearchBookmarks(string text)
    {
        try { return bookmarkStore.Search(text); }
        catch (Exception ex) { BrowserDebugLog.LogException("bookmarks", ex); return []; }
    }

    private void RenderTabs()
    {
        if (settings.TabStripLayout == "vertical" && settings.TabStripOrientation == "vertical")
        {
            TabStrip.Children.Clear();
            RenderVerticalTabs();
        }
        else if (settings.TabStripLayout == "vertical")
        {
            TabStrip.Children.Clear();
            RenderTabRowsInto(VerticalTabs);
        }
        else
        {
            VerticalTabs.Children.Clear();
            RenderTabRowsInto(TabStrip);
        }
        UpdateTabCount();
    }

    private void RenderTabRowsInto(Microsoft.Maui.Controls.Layout parent)
    {
        parent.Children.Clear();
        var renderedGroups = new HashSet<Guid>();
        foreach (var tab in tabs.Tabs)
        {
            if (tab.GroupId is { } groupId && tabs.Groups.FirstOrDefault(group => group.Id == groupId) is { } group)
            {
                if (renderedGroups.Add(groupId)) RenderGroupHeader(group, parent);
                if (group.Collapsed) continue;
            }
            RenderTabRow(tab, parent);
        }
    }

    private void RenderGroupHeader(TabGroup group, Microsoft.Maui.Controls.Layout parent)
    {
        var count = tabs.Tabs.Count(tab => tab.GroupId == group.Id);
        var toggle = new Button
        {
            Text = $"{(group.Collapsed ? "▸" : "▾")} ? {group.Name} ({count})",
            TextColor = Color.FromArgb(group.Color),
            MaximumWidthRequest = 220,
            FontFamily = NctSkin.FontUi,
            FontSize = 12.5,
            FontAttributes = FontAttributes.Bold,
            Padding = new Thickness(8, 2),
            Background = NctSkin.B("NctTabBrush"),
            BorderColor = Colors.Black,
            BorderWidth = 1,
            CornerRadius = 3,
        };
        toggle.Clicked += (_, _) => _ = commands.ExecuteAsync("Group.ToggleCollapsed", group.Id);
        toggle.HandlerChanged += (_, _) =>
        {
            if (toggle.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
            var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
            var rename = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "Rename group" };
            rename.Click += (_, _) => _ = commands.ExecuteAsync("Group.Rename", group.Id);
            var color = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "Next color" };
            color.Click += (_, _) => _ = commands.ExecuteAsync("Group.NextColor", group.Id);
            var remove = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = "Remove group (keeps tabs)" };
            remove.Click += (_, _) => _ = commands.ExecuteAsync("Group.Remove", group.Id);
            menu.Items.Add(rename);
            menu.Items.Add(color);
            menu.Items.Add(remove);
            native.ContextFlyout = menu;
        };
        TabStrip.Children.Add(toggle);
    }

    private void RenderTabRow(BrowserTab tab, Microsoft.Maui.Controls.Layout parent)
    {
            var row = new HorizontalStackLayout { Spacing = 4 };
            var label = tab.View.CurrentUri?.Host;
            if (string.IsNullOrEmpty(label)) label = tab.View.CurrentUri?.ToString() ?? "New tab";
            var active = ReferenceEquals(tab, tabs.ActiveTab);
            var led = TabLed(tab);
            if (led != SkiaSharp.SKColors.Transparent)
            {
                var dot = new Border
                {
                    WidthRequest = 7, HeightRequest = 7,
                    Background = Color.FromRgb(led.Red, led.Green, led.Blue),
                    StrokeThickness = 0,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 3.5 },
                    VerticalOptions = LayoutOptions.Center,
                };
                row.Children.Add(dot);
            }
            var select = new Button { Text = (tab.IsPinned ? "📌 " : "") + (tab.IsMuted ? "🔇 " : "") + label, MaximumWidthRequest = 200,
                FontAttributes = active ? FontAttributes.Bold : FontAttributes.None,
                FontFamily = NctSkin.FontUi, FontSize = 12.5,
                TextColor = active ? NctSkin.GreenT : NctSkin.Ink,
                Background = NctSkin.B(active ? "NctTabActiveBrush" : "NctTabBrush"),
                BorderColor = Colors.Black, BorderWidth = 1, CornerRadius = 3,
                Padding = new Thickness(10, 7) };
            select.Clicked += (_, _) => _ = commands.ExecuteAsync("Tab.Select", tab);
            select.HandlerChanged += (_, _) =>
            {
                if (select.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
                native.ContextFlyout = BuildTabContextMenu(tab);
                native.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent,
                    new Microsoft.UI.Xaml.Input.PointerEventHandler((sender, e) =>
                    {
                        if (!e.GetCurrentPoint(native).Properties.IsMiddleButtonPressed) return;
                        e.Handled = true;
                        _ = commands.ExecuteAsync("Tab.CloseTarget", tab);
                    }), true);
            };
            var drag = new DragGestureRecognizer { CanDrag = true };
            drag.DragStarting += (_, e) => e.Data.Text = tab.Id.ToString();
            var drop = new DropGestureRecognizer { AllowDrop = true };
            drop.Drop += async (_, e) =>
            {
                var value = await e.Data.GetTextAsync();
                if (!Guid.TryParse(value, out var id) || tabs.Tabs.FirstOrDefault(t => t.Id == id) is not { } source) return;
                var point = e.GetPosition(row);
                _ = commands.ExecuteAsync("Tab.Move", (source, tab, point is { } p && p.X > row.Width / 2));
            };
            row.GestureRecognizers.Add(drag);
            row.GestureRecognizers.Add(drop);
            var close = new Button { Text = "×", Padding = new Thickness(8, 4),
                TextColor = NctSkin.Muted, Background = Brush.Transparent, FontSize = 14 };
            SemanticProperties.SetDescription(close, "Close tab");
            close.Clicked += (_, _) => _ = commands.ExecuteAsync("Tab.CloseTarget", tab);
            row.Children.Add(select);
            row.Children.Add(close);
            parent.Children.Add(row);
    }

    private void SelectTab(BrowserTab tab)
    {
        if (ReferenceEquals(tab, tabs.ActiveTab)) return;
        if (!restoringTabScroll) { tabs.ActiveTab.ScrollX = Scroller.ScrollX; tabs.ActiveTab.ScrollY = Scroller.ScrollY; }
        HideImeHost();
        tabs.Select(tab);
        sessionDirty = true;
        PresentActiveTab();
    }

    private void PresentActiveTab()
    {
        var tab = tabs.ActiveTab;
        DebugBridge.Current.View = tab.View;
        EndProgress();
        if (tab.NavigationCts is not null) BeginProgress(resuming: true);
        SetAddressText(tab.View.CurrentUri?.ToString() ?? "");
        SetStatus(tab.Status);
        UpdateHistoryUi();
        UpdateBookmarkStar();
        UpdateSiteIndicator();
        UpdateNewTabSurface();
        UpdateZoomIndicator();
        HideChip();
        RenderTabs();
        RefreshWinTitle();
        UpdateTabCount();
        paintFailed = false;
        appliedContentHeight = -1;
        appliedSurfaceHeight = -1;
        scrollBarLayoutSeen = null;
        Surface.InvalidateSurface();
        RestoreTabScroll(tab);
    }

    private void RestoreTabScroll(BrowserTab tab)
    {
        restoringTabScroll = true;
        var restoreSerial = ++tabScrollRestoreSerial;
        void Attempt(int retries)
        {
            if (restoreSerial != tabScrollRestoreSerial) return;
            if (!ReferenceEquals(tab, tabs.ActiveTab)) return;
            // A restored tab has no layout until its document publishes. Do
            // not replace its saved scroll offset with the blank viewport's.
            if (tab.PendingHistory is not null && tab.View.CurrentUri is null) { restoringTabScroll = false; return; }
            var expectedWidth = lastPaintWidth / tab.Zoom;
            if (!tab.IsNewTab && retries > 0 && (appliedContentHeight < 0 || tab.View.Layout is null || expectedWidth <= 0 || Math.Abs(tab.View.LastViewportWidth - expectedWidth) > 1))
            {
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100), () => Attempt(retries - 1));
                return;
            }
            _ = Scroller.ScrollToAsync(tab.ScrollX, tab.ScrollY, false);
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () =>
            {
                if (restoreSerial == tabScrollRestoreSerial && ReferenceEquals(tab, tabs.ActiveTab))
                {
                    tab.ScrollX = Scroller.ScrollX;
                    tab.ScrollY = Scroller.ScrollY;
                    view.SetScrollOffset(ZoomGeometry.ToLayout(tab.ScrollX, Density, tab.Zoom), ZoomGeometry.ToLayout(tab.ScrollY, Density, tab.Zoom));
                    restoringTabScroll = false;
                }
            });
        }
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(100), () => Attempt(20));
    }

    private void NewTab()
    {
        var tab = tabs.Create();
        sessionDirty = true;
        AttachTab(tab);
        SelectTab(tab);
        if (Uri.TryCreate(settings.Homepage, UriKind.Absolute, out var home) &&
            (home.Scheme == Uri.UriSchemeHttp || home.Scheme == Uri.UriSchemeHttps))
        {
            _ = NavigateToAsync(home);
            return;
        }
        NewTabSearch.Focus();
    }

    private void OnNewTab(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Tab.New");

    private void OnZoomMenu(object? sender, EventArgs e) => _ = commands.ExecuteAsync("View.ZoomMenu");

    private void UpdateZoomIndicator()
    {
        ZoomIndicator.Text = $"{tabs.ActiveTab.Zoom * 100:0}%";
        ZoomStatus.Text = $"ZOOM {tabs.ActiveTab.Zoom * 100:0}%";
    }

    private void SetZoom(double value)
    {
        if (!ZoomGeometry.Valid(value)) throw new ArgumentOutOfRangeException(nameof(value));
        var tab = tabs.ActiveTab;
        var old = tab.Zoom;
        if (Math.Abs(old - value) < 0.0001) return;
        var scrollX = restoringTabScroll ? tab.ScrollX : Scroller.ScrollX;
        var scrollY = restoringTabScroll ? tab.ScrollY : Scroller.ScrollY;
        tab.Zoom = value;
        tab.ScrollX = scrollX * value / old;
        tab.ScrollY = scrollY * value / old;
        sessionDirty = true;
        HideImeHost();
        appliedContentHeight = -1;
        appliedSurfaceHeight = -1;
        scrollBarLayoutSeen = null;
        UpdateZoomIndicator();
        view.SetScrollOffset(ZoomGeometry.ToLayout(tab.ScrollX, Density, value), ZoomGeometry.ToLayout(tab.ScrollY, Density, value));
        Surface.InvalidateSurface();
        RestoreTabScroll(tab);
    }

    private void ShowZoomMenu()
    {
        if (ZoomIndicator.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        void Add(string text, string command)
        {
            var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = text };
            item.Click += (_, _) => _ = commands.ExecuteAsync(command);
            menu.Items.Add(item);
        }
        Add("Zoom out", "View.ZoomOut");
        Add($"Reset to 100% (currently {tabs.ActiveTab.Zoom * 100:0}%)", "View.ZoomReset");
        Add("Zoom in", "View.ZoomIn");
        menu.ShowAt(native);
    }

    private void OnTabList(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Tab.ShowList");

    private void ShowTabList()
    {
        if (TabListButton.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement native) return;
        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        foreach (var tab in tabs.Tabs)
        {
            var title = tab.View.CurrentUri?.ToString() ?? "New tab";
            var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = (tab.IsPinned ? "📌 " : "") + title };
            item.Click += (_, _) => _ = commands.ExecuteAsync("Tab.Select", tab);
            menu.Items.Add(item);
        }
        menu.ShowAt(native);
    }

    private async Task GroupNewAsync(BrowserTab tab)
    {
        var name = await DisplayPromptAsync("New tab group", "Group name:", initialValue: "Group");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            var group = tabs.CreateGroup(name);
            tabs.SetTabGroup(tab, group.Id);
            sessionDirty = true;
            RenderTabs();
        }
        catch (Exception ex) { SetStatus($"Tab group unavailable: {ex.Message}"); BrowserDebugLog.LogException("tabs", ex); }
    }

    private async Task GroupRenameAsync(Guid id)
    {
        var current = tabs.Groups.FirstOrDefault(group => group.Id == id)?.Name ?? "";
        var name = await DisplayPromptAsync("Rename tab group", "Group name:", initialValue: current);
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            tabs.UpdateGroup(id, name: name);
            sessionDirty = true;
            RenderTabs();
        }
        catch (Exception ex) { SetStatus($"Tab group unavailable: {ex.Message}"); BrowserDebugLog.LogException("tabs", ex); }
    }

    private void CloseTab(BrowserTab tab)
    {
        var active = ReferenceEquals(tab, tabs.ActiveTab);
        var known = tabs.Tabs.ToHashSet();
        tabs.Close(tab);
        sessionDirty = true;
        foreach (var created in tabs.Tabs.Where(t => !known.Contains(t))) AttachTab(created);
        if (active) PresentActiveTab();
        else RenderTabs();
    }

    private void ReopenTab()
    {
        var tab = tabs.Reopen();
        if (tab is not null)
        {
            sessionDirty = true;
            SelectTab(tab);
            if (tab.PendingHistory is not null && tab.RestoreTask is null) tab.RestoreTask = RestoreTabAsync(tab);
        }
    }

    private void OnNewTabSearch(object? sender, EventArgs e) => _ = commands.ExecuteAsync("NewTab.Search");

    private void OnNewTabSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (!updatingNewTabInput && tabs?.ActiveTab is { } tab) tab.NewTabInput = e.NewTextValue ?? "";
    }

    private Task SubmitNewTabSearchAsync()
    {
        var text = NewTabSearch.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return Task.CompletedTask;
        SetAddressText(text);
        return commands.ExecuteAsync("Nav.SubmitInput");
    }

    private void UpdateNewTabSurface()
    {
        var tab = tabs.ActiveTab;
        NewTabSurface.IsVisible = tab.IsNewTab;
        if (tab.IsNewTab)
        {
            updatingNewTabInput = true;
            try { NewTabSearch.Text = tab.NewTabInput; }
            finally { updatingNewTabInput = false; }
            _ = RefreshNewTabAsync(tab);
        }
        else newTabSerial++;
    }

    private async Task RefreshNewTabAsync(BrowserTab tab)
    {
        var serial = ++newTabSerial;
        try
        {
            var top = await historyStore.TopSitesAsync(8);
            var recent = await historyStore.SearchAsync("", 12);
            if (serial != newTabSerial || !ReferenceEquals(tab, tabs.ActiveTab) || !tab.IsNewTab) return;
            Populate(NewTabTopSites, top);
            Populate(NewTabRecent, recent.DistinctBy(item => item.Url).Take(8));
        }
        catch (Exception ex) { BrowserDebugLog.LogException("new-tab", ex); }

        void Populate(VerticalStackLayout target, IEnumerable<HistoryVisit> visits)
        {
            target.Children.Clear();
            foreach (var visit in visits)
            {
                if (!Uri.TryCreate(visit.Url, UriKind.Absolute, out var uri)) continue;
                var button = new Button { Text = $"{visit.Title}   {visit.Url}", HorizontalOptions = LayoutOptions.Fill };
                button.Clicked += (_, _) => _ = commands.ExecuteAsync("NewTab.Open", uri);
                target.Children.Add(button);
            }
            if (target.Children.Count == 0) target.Children.Add(new Label { Text = "No sites yet." });
        }
    }

    private async Task<bool> KnownHistoryHostAsync(string host)
    {
        try { if (await Task.Run(() => bookmarkStore.HasHost(host))) return true; }
        catch (Exception ex) { BrowserDebugLog.LogException("bookmarks", ex); }
        try { return await historyStore.HasHostAsync(host); }
        catch (Exception ex) { BrowserDebugLog.LogException("history", ex); return false; }
    }

    private void SetAddressText(string text)
    {
        CloseSuggestions();
        updatingAddress = true;
        try { UrlEntry.Text = text; }
        finally { updatingAddress = false; }
        UpdateUrlDisplay();
    }

    /// <summary>Display mode shows the address with the registrable
    /// domain at full strength; focusing swaps in the editable entry.</summary>
    private void UpdateUrlDisplay()
    {
        if (UrlEntry.IsFocused)
        {
            UrlEntry.IsVisible = true;
            UrlDisplay.IsVisible = false;
            return;
        }
        UrlEntry.IsVisible = false;
        UrlDisplay.IsVisible = true;
        var text = UrlEntry.Text?.Trim() ?? "";
        UrlDisplay.FormattedText = null;
        UrlDisplay.Text = null;
        if (text.Length == 0)
        {
            UrlDisplay.Text = "Search or enter address";
            UrlDisplay.TextColor = NctSkin.Muted;
            return;
        }
        var parts = Omnibox.SplitDisplayDomain(text);
        if (parts.Domain.Length == 0 || (parts.Prefix.Length == 0 && parts.Suffix.Length == 0))
        {
            UrlDisplay.Text = text;
            UrlDisplay.TextColor = NctSkin.Ink;
            return;
        }
        UrlDisplay.FormattedText = new FormattedString
        {
            Spans =
            {
                new Span { Text = parts.Prefix, TextColor = NctSkin.Muted, FontFamily = NctSkin.FontMono },
                new Span { Text = parts.Domain, TextColor = NctSkin.Ink, FontAttributes = FontAttributes.Bold, FontFamily = NctSkin.FontMono },
                new Span { Text = parts.Suffix, TextColor = NctSkin.Muted, FontFamily = NctSkin.FontMono },
            }
        };
    }

    private void OnUrlFocused(object? sender, FocusEventArgs e) => UpdateUrlDisplay();

    private void OnUrlUnfocused(object? sender, FocusEventArgs e) => UpdateUrlDisplay();

    /// <summary>Focus path into the editable entry: the entry is
    /// collapsed while the display label shows, and a collapsed control
    /// cannot take focus, so the swap has to happen before Focus —
    /// both the display tap and Nav.FocusAddress come through here.</summary>
    private void FocusAddressEntry()
    {
        UrlEntry.IsVisible = true;
        UrlDisplay.IsVisible = false;
        UrlEntry.Focus();
    }

    private void OnUrlDisplayTapped(object? sender, TappedEventArgs e) => FocusAddressEntry();

    private void OnOmniboxTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (updatingAddress || UrlEntry is null || !UrlEntry.IsFocused) return;
        var text = e.NewTextValue?.Trim() ?? "";
        if (text.Length == 0) { CloseSuggestions(); return; }
        BookmarkStar.IsVisible = false;
        _ = RefreshSuggestionsAsync(text, false);
    }

    private async Task RefreshSuggestionsAsync(string text, bool includeEmpty)
    {
        var serial = ++suggestionSerial;
        try
        {
            await Task.Delay(120);
            if (serial != suggestionSerial) return;
            var decision = text.Length == 0 ? null : await omnibox.ClassifyAsync(text);
            var prefix = Omnibox.ParsePrefix(text);
            var filter = prefix.Query;
            var bookmarks = await Task.Run(() => SearchBookmarks(filter));
            var history = await historyStore.SearchAsync(prefix.Scope == OmniboxScope.Site && prefix.Host is not null && filter.Length == 0 ? prefix.Host : filter, 8);
            if (prefix.Scope == OmniboxScope.Site && prefix.Host is not null)
                history = history.Where(visit => Uri.TryCreate(visit.Url, UriKind.Absolute, out var scoped) && scoped.IdnHost.Equals(prefix.Host, StringComparison.OrdinalIgnoreCase)).ToArray();
            var recent = text.Length == 0 ? await historyStore.GetOmniboxEntriesAsync() : [];
            if (serial != suggestionSerial || !UrlEntry.IsFocused || (UrlEntry.Text?.Trim() ?? "") != text) return;
            var oldIndex = selectedSuggestion;
            var previous = oldIndex >= 0 && oldIndex < omniboxRows.Count ? omniboxRows[oldIndex].Input : null;
            omniboxRows.Clear();
            if (decision is not null)
            {
                PendingActionLabel.Text = "↵ " + (decision.Action == OmniboxAction.Navigate ? "Go to" : decision.Scope switch
                {
                    OmniboxScope.Bookmarks => "Search bookmarks",
                    OmniboxScope.Site => decision.ScopeHost is not null ? $"Search {decision.ScopeHost}" : "Search site",
                    _ => "Search"
                });
                PendingActionLabel.IsVisible = true;
                omniboxRows.Add(new OmniboxRow($"{PendingActionLabel.Text}: {text}", text, decision.Action == OmniboxAction.Navigate ? "GO TO" : "SEARCH", decision.Target, decision.SuggestSearch, text));
            }
            else PendingActionLabel.IsVisible = false;
            if (prefix.Scope != OmniboxScope.Site)
                foreach (var entry in recent) omniboxRows.Add(new OmniboxRow(entry, entry, "RECENT", null, false, entry, true));
            foreach (var bookmark in bookmarks.Take(8))
                if (Uri.TryCreate(bookmark.Url, UriKind.Absolute, out var bookmarkedUri))
                    omniboxRows.Add(new OmniboxRow(bookmark.Title, bookmark.Url!, "BOOKMARK", bookmarkedUri, false, bookmark.Url!));
            if (prefix.Scope != OmniboxScope.Bookmarks)
                foreach (var visit in history.DistinctBy(h => h.Url))
                    if (!bookmarks.Any(bookmark => bookmark.Url == visit.Url) && Uri.TryCreate(visit.Url, UriKind.Absolute, out var uri))
                        omniboxRows.Add(new OmniboxRow(visit.Title, visit.Url, "HISTORY", uri, false, visit.Url));
            var matching = previous is null ? -1 : omniboxRows.FindIndex(row => row.Input == previous);
            selectedSuggestion = oldIndex < 0 || omniboxRows.Count == 0 ? -1 : matching >= 0 ? matching : Math.Min(oldIndex, omniboxRows.Count - 1);
            RenderSuggestions();
            SuggestionPopup.IsVisible = omniboxRows.Count > 0 && (text.Length > 0 || includeEmpty);
        }
        catch (Exception ex) { BrowserDebugLog.LogException("omnibox", ex); }
    }

    private void RenderSuggestions()
    {
        SuggestionRows.Children.Clear();
        omniboxButtons.Clear();
        for (var i = 0; i < omniboxRows.Count; i++)
        {
            var index = i;
            var entry = omniboxRows[i];
            var title = new Label
            {
                Text = entry.Title, FontSize = 12.5, FontFamily = NctSkin.FontUi,
                TextColor = NctSkin.Ink, LineBreakMode = LineBreakMode.TailTruncation,
            };
            var detail = new Label
            {
                Text = entry.Detail, FontSize = 11.5, FontFamily = NctSkin.FontMono,
                TextColor = NctSkin.Muted, LineBreakMode = LineBreakMode.TailTruncation,
            };
            var marker = new Label
            {
                Text = entry.Source, FontSize = 9.5, FontFamily = NctSkin.FontMono,
                TextColor = NctSkin.Muted, Background = NctSkin.B("NctChrome2"),
                Padding = new Thickness(6, 2),
            };
            var text = new VerticalStackLayout { Spacing = 0 };
            text.Children.Add(title);
            text.Children.Add(detail);
            var grid = new Grid { ColumnSpacing = 10, Padding = new Thickness(9, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Star });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Add(text, 0, 0);
            grid.Add(marker, 1, 0);
            var row = new Border { Content = grid, Padding = 0 };
            NctSkin.ApplySuggestionRow(row, false);
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => _ = commands.ExecuteAsync("Omnibox.AcceptSuggestion", index);
            row.GestureRecognizers.Add(tap);
            var pointer = new PointerGestureRecognizer();
            pointer.PointerEntered += (_, _) => { selectedSuggestion = index; UpdateSuggestionSelection(); };
            row.GestureRecognizers.Add(pointer);
            omniboxButtons.Add(row);
            SuggestionRows.Children.Add(row);
        }
        UpdateSuggestionSelection();
    }

    private void UpdateSuggestionSelection()
    {
        for (var i = 0; i < omniboxButtons.Count; i++)
            NctSkin.ApplySuggestionRow(omniboxButtons[i], i == selectedSuggestion);
    }

    private void MoveSuggestionSelection(int delta)
    {
        if (!SuggestionPopup.IsVisible)
        {
            _ = RefreshSuggestionsAsync(UrlEntry.Text?.Trim() ?? "", true);
            return;
        }
        var count = omniboxRows.Count;
        if (count == 0) return;
        selectedSuggestion = delta > 0
            ? (selectedSuggestion + 2) % (count + 1) - 1
            : (selectedSuggestion + count + 1) % (count + 1) - 1;
        UpdateSuggestionSelection();
    }

    private void CloseSuggestions()
    {
        suggestionSerial++;
        if (SuggestionPopup is not null) SuggestionPopup.IsVisible = false;
        if (PendingActionLabel is not null) PendingActionLabel.IsVisible = false;
        if (BookmarkStar is not null) UpdateBookmarkStar();
        selectedSuggestion = -1;
    }

    private void CancelOmnibox()
    {
        if (SuggestionPopup.IsVisible || PendingActionLabel.IsVisible)
            SetAddressText(view.CurrentUri?.ToString() ?? "");
        else FocusCanvasForKeys();
    }

    private async Task AcceptSuggestionAsync(int index)
    {
        if (index < 0 || index >= omniboxRows.Count) return;
        var row = omniboxRows[index];
        var tab = tabs.ActiveTab;
        var decision = row.IsRecent ? await omnibox.ClassifyAsync(row.Input) : null;
        if (!ReferenceEquals(tab, tabs.ActiveTab)) return;
        var target = decision?.Target ?? row.Target;
        if (target is null) { SetStatus("Invalid address."); CloseSuggestions(); return; }
        _ = RecordSubmissionAsync(row.Input);
        SetAddressText(target.ToString());
        await NavigateToAsync(target);
        if ((decision?.SuggestSearch ?? row.SuggestSearch) && ReferenceEquals(tab, tabs.ActiveTab))
        {
            ShowChip("Did you mean to search?");
            SetStatus("Did you mean to search?");
        }
    }

    private async Task RecordSubmissionAsync(string input)
    {
        try { await historyStore.RecordOmniboxEntryAsync(input); }
        catch (Exception ex) { BrowserDebugLog.LogException("omnibox", ex); }
    }

    private async Task DeleteSelectedRecentAsync()
    {
        if (selectedSuggestion < 0 || selectedSuggestion >= omniboxRows.Count || !omniboxRows[selectedSuggestion].IsRecent) return;
        try
        {
            await historyStore.DeleteOmniboxEntryAsync(omniboxRows[selectedSuggestion].Input);
            await RefreshSuggestionsAsync(UrlEntry.Text?.Trim() ?? "", true);
        }
        catch (Exception ex) { BrowserDebugLog.LogException("omnibox", ex); }
    }

    private async Task SubmitOmniboxAsync()
    {
        if (SuggestionPopup.IsVisible && selectedSuggestion >= 0)
        {
            await AcceptSuggestionAsync(selectedSuggestion);
            return;
        }
        var text = UrlEntry.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        var tab = tabs.ActiveTab;
        try
        {
            var decision = await omnibox.ClassifyAsync(text);
            if (!ReferenceEquals(tab, tabs.ActiveTab) || (UrlEntry.Text?.Trim() ?? "") != text) return;
            if (decision.Target is null) { SetStatus("Invalid address."); CloseSuggestions(); return; }
            _ = RecordSubmissionAsync(text);
            SetAddressText(decision.Target.ToString());
            await NavigateToAsync(decision.Target);
            if (decision.SuggestSearch && ReferenceEquals(tab, tabs.ActiveTab)) SetStatus("Did you mean to search?");
        }
        catch (Exception ex) { SetStatus($"Address error: {ex.Message}"); BrowserDebugLog.LogException("omnibox", ex); }
    }

    private void AttachOmniboxKeyboard()
    {
        UrlEntry.HandlerChanged += (_, _) =>
        {
            if (UrlEntry.Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement native) return;
            native.KeyDown += (sender, e) =>
            {
                switch (e.Key)
                {
                    case Windows.System.VirtualKey.Down: _ = commands.ExecuteAsync("Omnibox.MoveSelection", 1); e.Handled = true; break;
                    case Windows.System.VirtualKey.Up: _ = commands.ExecuteAsync("Omnibox.MoveSelection", -1); e.Handled = true; break;
                    case Windows.System.VirtualKey.Tab when SuggestionPopup.IsVisible: _ = commands.ExecuteAsync("Omnibox.MoveSelection", 1); e.Handled = true; break;
                    case Windows.System.VirtualKey.Delete when SuggestionPopup.IsVisible && selectedSuggestion >= 0 && selectedSuggestion < omniboxRows.Count && omniboxRows[selectedSuggestion].IsRecent: _ = commands.ExecuteAsync("Omnibox.DeleteRecent"); e.Handled = true; break;
                    case Windows.System.VirtualKey.Escape: _ = commands.ExecuteAsync("Omnibox.Cancel"); e.Handled = true; break;
                }
            };
        };
    }

    // Physical keyboard for form controls: the canvas's native element
    // takes keyboard focus when a control is focused (see the tap
    // handler); editing keys arrive as KeyDown, characters as
    // CharacterReceived, and both route into the view's control host —
    // the same SendKey/InsertText the debug endpoints drive.
    private void AttachKeyboardCapture()
    {
        Surface.HandlerChanged += (_, _) =>
        {
            if (Surface.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            {
                element.IsTabStop = true;
                element.KeyDown += OnNativeKeyDown;
                element.CharacterReceived += OnNativeCharacterReceived;
            }
        };
    }

    private void AttachShellShortcuts()
    {
        HandlerChanged += (_, _) =>
        {
            if (Handler?.PlatformView is not Microsoft.UI.Xaml.UIElement element) return;
            void Bind(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers modifiers, string command)
            {
                var accelerator = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = modifiers };
                accelerator.Invoked += (sender, args) => { _ = commands.ExecuteAsync(command); args.Handled = true; };
                element.KeyboardAccelerators.Add(accelerator);
            }
            Bind(Windows.System.VirtualKey.T, Windows.System.VirtualKeyModifiers.Control, "Tab.New");
            Bind(Windows.System.VirtualKey.W, Windows.System.VirtualKeyModifiers.Control, "Tab.Close");
            Bind(Windows.System.VirtualKey.B, Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, "View.ToggleBookmarksBar");
            Bind(Windows.System.VirtualKey.M, Windows.System.VirtualKeyModifiers.Control, "Tab.ToggleMuteActive");
            Bind(Windows.System.VirtualKey.A, Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, "Tab.Search");
            Bind(Windows.System.VirtualKey.Tab, Windows.System.VirtualKeyModifiers.Control, "Tab.Search");
            Bind(Windows.System.VirtualKey.P, Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, "Palette.Open");
            Bind(Windows.System.VirtualKey.F, Windows.System.VirtualKeyModifiers.Control, "Find.Open");
            Bind(Windows.System.VirtualKey.S, Windows.System.VirtualKeyModifiers.Control, "Page.Save");
            Bind(Windows.System.VirtualKey.P, Windows.System.VirtualKeyModifiers.Control, "Page.Print");
            Bind(Windows.System.VirtualKey.T, Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, "Tab.ReopenClosed");
            Bind(Windows.System.VirtualKey.L, Windows.System.VirtualKeyModifiers.Control, "Nav.FocusAddress");
            Bind(Windows.System.VirtualKey.D, Windows.System.VirtualKeyModifiers.Control, "Bookmark.Add");
            // Win32 VK_OEM_PLUS / VK_OEM_MINUS are not named in Windows.System.VirtualKey.
            Bind((Windows.System.VirtualKey)0xBB, Windows.System.VirtualKeyModifiers.Control, "View.ZoomIn");
            Bind((Windows.System.VirtualKey)0xBB, Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, "View.ZoomIn");
            Bind(Windows.System.VirtualKey.Add, Windows.System.VirtualKeyModifiers.Control, "View.ZoomIn");
            Bind((Windows.System.VirtualKey)0xBD, Windows.System.VirtualKeyModifiers.Control, "View.ZoomOut");
            Bind(Windows.System.VirtualKey.Subtract, Windows.System.VirtualKeyModifiers.Control, "View.ZoomOut");
            Bind(Windows.System.VirtualKey.Number0, Windows.System.VirtualKeyModifiers.Control, "View.ZoomReset");
            Bind(Windows.System.VirtualKey.R, Windows.System.VirtualKeyModifiers.Control, "Nav.Reload");
            Bind(Windows.System.VirtualKey.F5, Windows.System.VirtualKeyModifiers.None, "Nav.Reload");
            Bind(Windows.System.VirtualKey.Left, Windows.System.VirtualKeyModifiers.Menu, "Nav.Back");
            Bind(Windows.System.VirtualKey.Right, Windows.System.VirtualKeyModifiers.Menu, "Nav.Forward");
        };
    }

    private void OnNativeKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        bool shift = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift) & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;
        var key = e.Key switch
        {
            Windows.System.VirtualKey.Back => "Backspace",
            Windows.System.VirtualKey.Delete => "Delete",
            Windows.System.VirtualKey.Left => shift ? "Shift+ArrowLeft" : "ArrowLeft",
            Windows.System.VirtualKey.Right => shift ? "Shift+ArrowRight" : "ArrowRight",
            Windows.System.VirtualKey.Home => shift ? "Shift+Home" : "Home",
            Windows.System.VirtualKey.End => shift ? "Shift+End" : "End",
            Windows.System.VirtualKey.Escape => "Escape",
            Windows.System.VirtualKey.Enter => "Enter",
            // Space reaches a text input as a character (below); here it
            // only activates a focused button.
            Windows.System.VirtualKey.Space when !view.FocusedIsTextInput => " ",
            _ => null,
        };
        if (key is not null && view.SendKey(key)) { e.Handled = true; Surface.InvalidateSurface(); }
    }

    private void OnNativeCharacterReceived(object sender, Microsoft.UI.Xaml.Input.CharacterReceivedRoutedEventArgs e)
    {
        var ch = e.Character;
        if (ch >= ' ' && ch != '' && view.InsertText(ch.ToString())) Surface.InvalidateSurface();
    }

    private void FocusCanvasForKeys()
    {
        if (Surface.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            element.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        SetupTitleBarExtension();
        if (autoLoaded) return;
        autoLoaded = true;
        // Pump the page's script tasks (timers) while the shell is up; a
        // task that changed the document makes the next paint relayout.
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                foreach (var tab in tabs.Tabs)
                    if ((BrowserPageView.SnapshotPaintEnabled ? tab.View.PumpScriptTasksNonBlocking() : tab.View.PumpScriptTasks()) > 0 && ReferenceEquals(tab, tabs.ActiveTab))
                        Surface.InvalidateSurface();
            }
            catch (Exception ex) { BrowserDebugLog.LogException("shell", ex); }
            return true;
        });
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(500), () =>
        {
            if (ActivityDrawer.IsVisible) RefreshActivity();
            return true;
        });
        Dispatcher.StartTimer(TimeSpan.FromSeconds(2), () =>
        {
            if (sessionDirty) { sessionDirty = false; _ = SaveSessionAsync(); }
            return true;
        });
        if (LaunchOptions.Current.Url is null && settings.StartupBehavior == "restore" && sessionStore.Read() is { } saved)
        {
            RestoreSession(saved);
            return;
        }
        if (LaunchOptions.Current.Url is null)
        {
            SetAddressText("");
            SetStatus("New tab");
            UpdateNewTabSurface();
            return;
        }
        var text = UrlEntry.Text?.Trim();
        if (!string.IsNullOrEmpty(text) && Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            BrowserDebugLog.Log("shell", $"auto-loading start page {uri}");
            _ = NavigateToAsync(uri);
        }
    }

    private async Task SaveSessionAsync()
    {
        SavedTab Capture(BrowserTab tab)
        {
            var history = tab.PendingHistory ?? tab.View.CaptureSessionHistory();
            // Local files must still be explicitly supplied at launch; never
            // turn a saved session file into authority to read a local file.
            if (history.Entries.Count == 0 || history.Entries.Any(e =>
                !Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))) history = null;
            return new SavedTab(history, tab.ScrollX, tab.ScrollY, tab.IsPinned, tab.Zoom, tab.IsMuted, tab.GroupId);
        }
        var savedTabs = tabs.Tabs.Select(Capture).ToList();
        var closedTabs = tabs.ClosedTabs.Take(100).Select(entry => new SavedClosedTab(Capture(entry.Tab), entry.Index)).ToList();
        var savedGroups = tabs.Groups.Select(group => new SavedGroup(group.Id, group.Name, group.Color, group.Collapsed)).ToList();
        var saved = new SavedSession(1, tabs.Tabs.ToList().IndexOf(tabs.ActiveTab), savedTabs, closedTabs, savedGroups);
        try { await sessionStore.WriteAsync(saved); }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("session", ex);
            sessionDirty = true;
        }
    }

    private void RestoreSession(SavedSession saved)
    {
        foreach (var group in saved.Groups ?? [])
        {
            try { tabs.RestoreGroup(new TabGroup(group.Id, group.Name, group.Color, group.Collapsed)); }
            catch (Exception ex) { BrowserDebugLog.LogException("session", ex); }
        }
        var knownGroups = tabs.Groups.Select(group => group.Id).ToHashSet();
        var restored = new List<BrowserTab> { tabs.ActiveTab };
        while (restored.Count < saved.Tabs.Count)
        {
            var tab = tabs.Create();
            AttachTab(tab);
            restored.Add(tab);
        }
        for (var i = 0; i < restored.Count; i++)
        {
            var tab = restored[i];
            var state = saved.Tabs[i];
            tab.ScrollX = state.ScrollX;
            tab.ScrollY = state.ScrollY;
            tab.IsPinned = state.IsPinned;
            tab.Zoom = state.Zoom;
            tab.IsMuted = state.IsMuted;
            tab.GroupId = state.GroupId is { } groupId && knownGroups.Contains(groupId) ? groupId : null;
            tab.PendingHistory = state.History;
        }
        foreach (var closed in (saved.ClosedTabs ?? []).AsEnumerable().Reverse())
        {
            var tab = tabs.CreateDetached();
            AttachTab(tab);
            tab.ScrollX = closed.Tab.ScrollX;
            tab.ScrollY = closed.Tab.ScrollY;
            tab.IsPinned = closed.Tab.IsPinned;
            tab.Zoom = closed.Tab.Zoom;
            tab.IsMuted = closed.Tab.IsMuted;
            tab.GroupId = closed.Tab.GroupId is { } groupId && knownGroups.Contains(groupId) ? groupId : null;
            tab.PendingHistory = closed.Tab.History;
            tabs.RestoreClosed(tab, closed.Index);
        }
        tabs.Select(restored[saved.ActiveTab]);
        PresentActiveTab();
        foreach (var tab in restored)
            if (tab.PendingHistory is not null) tab.RestoreTask = RestoreTabAsync(tab);
    }

    private async Task RestoreTabAsync(BrowserTab tab)
    {
        var history = tab.PendingHistory!;
        using var cts = new CancellationTokenSource();
        tab.NavigationCts = cts;
        tab.Status = "Restoring tab…";
        if (ReferenceEquals(tab, tabs.ActiveTab)) { SetStatus(tab.Status); BeginProgress(); }
        try
        {
            await Task.Run(() => tab.View.RestoreSessionHistoryAsync(history, cts.Token));
            tab.PendingHistory = null;
            tab.LastRecordedUri = tab.View.CurrentUri?.AbsoluteUri;
            tab.Status = tab.View.CurrentUri?.ToString() ?? "Ready";
        }
        catch (OperationCanceledException) { tab.Status = "Restore stopped."; }
        catch (Exception ex) { tab.Status = $"Restore failed: {ex.Message}"; BrowserDebugLog.LogException("session", ex); }
        finally
        {
            if (ReferenceEquals(tab.NavigationCts, cts)) tab.NavigationCts = null;
            if (ReferenceEquals(tab, tabs.ActiveTab)) PresentActiveTab();
            sessionDirty = true;
        }
    }

    private void SetStatus(string text)
    {
        tabs.ActiveTab.Status = text;
        StatusText.Text = text;
        DebugBridge.Current.StatusText = text;
    }

    // ---- Navigation progress (responsiveness programme) ----
    // The progress row under the address bar is driven by the
    // view's NavigationProgress reports: the stage in flight, its
    // counted detail, and elapsed time from the navigation's own
    // clock. A 250 ms ticker keeps the elapsed reading current
    // while a stage runs long, and marks the stage stalled when
    // no report has arrived for five seconds — the honest state
    // for work that is still running but not reporting.

    private string progressStage = "";
    private string progressDetail = "";
    private long progressElapsedMs;
    private DateTimeOffset progressLastReport = DateTimeOffset.MinValue;
    private bool progressActive;
    private int minimumProgressGeneration;

    private void BeginProgress(bool resuming = false)
    {
        minimumProgressGeneration = view.LatestNavigationGeneration + (resuming ? 0 : 1);
        progressActive = true;
        progressStage = "Connecting";
        progressDetail = "";
        progressElapsedMs = 0;
        progressLastReport = DateTimeOffset.Now;
        ProgressRow.IsVisible = true;
        ProgressSpinner.IsRunning = true;
        UpdateProgressLabel();
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(250), () =>
        {
            if (!progressActive) return false;
            UpdateProgressLabel();
            return true;
        });
    }

    private void OnNavigationProgress(NavigationProgressInfo info)
    {
        if (!progressActive || info.Generation < minimumProgressGeneration || info.Generation != view.LatestNavigationGeneration) return;
        progressStage = info.Stage;
        progressDetail = info.Detail;
        progressElapsedMs = info.ElapsedMs;
        progressLastReport = DateTimeOffset.Now;
        if (info.Stage == "Complete") { EndProgress(); return; }
        UpdateProgressLabel();
    }

    private void UpdateProgressLabel()
    {
        var seconds = progressElapsedMs / 1000.0 + (DateTimeOffset.Now - progressLastReport).TotalSeconds;
        var stalled = progressActive && (DateTimeOffset.Now - progressLastReport).TotalSeconds >= 5;
        var detail = string.IsNullOrEmpty(progressDetail) ? "" : $" — {progressDetail}";
        ProgressLabel.Text = stalled
            ? $"{progressStage}{detail} — still working ({seconds:F0}s, no recent progress report)"
            : $"{progressStage}{detail} ({seconds:F0}s)";
    }

    private void EndProgress()
    {
        progressActive = false;
        ProgressSpinner.IsRunning = false;
        ProgressRow.IsVisible = false;
    }

    private void OnStop(object? sender, EventArgs e)
    {
        // The escape path: cancelling the navigation token aborts
        // the in-flight fetch and every stage that observes it;
        // beginning a new navigation supersedes it the same way.
        // The displayed page is untouched either way.
        tabs.ActiveTab.NavigationCts?.Cancel();
    }

    private void RefreshActivity()
    {
        activitySnapshot = view.GetPipelineTrace();
        activityContents = DebugInfo.BuildText() + Environment.NewLine + (activitySnapshot?.ToText() ?? "No navigation trace yet.");
        RenderActivityTree();
    }

    private void RenderActivityTree()
    {
        ActivityTree.Children.Clear();
        if (activitySnapshot is null)
        {
            ActivityTree.Children.Add(new Label { Text = "No activity recorded yet.", TextColor = Colors.White });
            return;
        }
        var snapshot = activitySnapshot;
        var children = snapshot.Entries.GroupBy(entry => entry.ParentId ?? 0).ToDictionary(group => group.Key, group => group.ToArray());
        void AddNodes(int parent, int depth)
        {
            if (!children.TryGetValue(parent, out var nodes)) return;
            foreach (var node in nodes)
            {
                var key = $"{snapshot.Generation}:{node.Id}";
                var hasChildren = children.ContainsKey(node.Id);
                var expanded = expandedActivityGroups.Contains(key);
                var label = $"{(hasChildren ? (expanded ? "?" : "?") : "·")} {node.Name}  [{node.State}]  {node.DurationMs} ms" + (node.Detail is null ? "" : $" — {node.Detail}");
                if (hasChildren)
                {
                    var button = new Button { Text = label, Margin = new Thickness(depth * 12, 0, 0, 0) };
                    button.Clicked += (_, _) => { if (!expandedActivityGroups.Add(key)) expandedActivityGroups.Remove(key); RenderActivityTree(); };
                    ActivityTree.Children.Add(button);
                }
                else ActivityTree.Children.Add(new Label { Text = label, TextColor = Color.FromArgb("#E7EDF5"), FontSize = 12, Margin = new Thickness(depth * 12, 2, 0, 4) });
                if (hasChildren && expanded) AddNodes(node.Id, depth + 1);
            }
        }
        AddNodes(0, 0);
        if (snapshot.Dropped > 0) ActivityTree.Children.Add(new Label { Text = $"{snapshot.Dropped} operations omitted (trace limit).", TextColor = Colors.White });
    }

    private void OnActivity(object? sender, EventArgs e)
    {
        ActivityDrawer.IsVisible = !ActivityDrawer.IsVisible;
        if (ActivityDrawer.IsVisible) { AboutPanel.IsVisible = false; RefreshActivity(); }
    }

    /// <summary>The About / Build Info panel: this executable's
    /// baked-in provenance (DebugInfo.BuildText) and its own path,
    /// so what is running is identifiable from the app itself —
    /// see docs/builds-and-shortcuts.md.</summary>
    private void OnAbout(object? sender, EventArgs e) => ToggleAbout();

    private void ToggleAbout()
    {
        AboutPanel.IsVisible = !AboutPanel.IsVisible;
        if (AboutPanel.IsVisible)
        {
            ActivityDrawer.IsVisible = false;
            AboutText.Text = DebugInfo.BuildText() + $"executable: {Environment.ProcessPath}";
        }
    }

    private async void OnCopyActivity(object? sender, EventArgs e)
    {
        try
        {
            RefreshActivity();
            await Clipboard.Default.SetTextAsync(activityContents);
            ActivityStatus.Text = "Copied · latest navigation";
        }
        catch (Exception ex)
        {
            ActivityStatus.Text = "Copy failed";
            BrowserDebugLog.LogException("activity", ex);
        }
    }

    private void OnDebug(object? sender, EventArgs e)
    {
        if (DebugBridge.Current.DebugWindow is { } existing)
        {
            Application.Current?.ActivateWindow(existing);
            return;
        }
        var window = new Window(new DebugPage()) { Title = "NCT Browser — Debug", Width = 900, Height = 700 };
        window.Destroying += (_, _) => DebugBridge.Current.DebugWindow = null;
        DebugBridge.Current.DebugWindow = window;
        Application.Current?.OpenWindow(window);
        BrowserDebugLog.Log("shell", "debug window opened");
    }

    private static double Density
    {
        get
        {
            var density = DeviceDisplay.Current.MainDisplayInfo.Density;
            return density > 0 ? density : 1;
        }
    }

    private void OnGo(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Nav.SubmitInput");

    private void OnBack(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Nav.Back");

    private void OnForward(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Nav.Forward");

    private async Task TraverseAsync(int delta)
    {
        await view.TraverseHistoryAsync(delta);
        UpdateHistoryUi();
    }

    /// <summary>Reflects the view's session history: back/forward
    /// availability and the address bar (pushState changes the URL
    /// without a navigation, and the bar follows it).</summary>
    private void UpdateHistoryUi()
    {
        var canBack = view.SessionHistoryIndex > 0;
        var canForward = view.SessionHistoryIndex < view.SessionHistoryCount - 1;
        BackSplit.IsEnabled = canBack;
        FwdSplit.IsEnabled = canForward;
        if ((!UrlEntry.IsFocused || !SuggestionPopup.IsVisible) && view.CurrentUri is { } uri && UrlEntry.Text != uri.ToString()) SetAddressText(uri.ToString());
    }

    private void OnReload(object? sender, EventArgs e) => _ = commands.ExecuteAsync("Nav.Reload");

    private async Task ReloadAsync()
    {
        // The shell's reload: the same pipeline as a navigation, but
        // the view replaces the current history entry in place
        // instead of appending one.
        var label = view.CurrentUri?.ToString() ?? UrlEntry.Text?.Trim() ?? "";
        await RunPipelineAsync($"Reloading {label}…",
            (view, token) => view.ReloadAsync(token),
            finalUri: view.CurrentUri);
    }

    private async Task NavigateToAsync(Uri uri)
    {
        var tab = tabs.ActiveTab;
        if (uri.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase))
        {
            SetAddressText(view.CurrentUri?.ToString() ?? "");
            switch (InternalPageRouter.Resolve(uri))
            {
                case InternalPage.Bookmarks: await commands.ExecuteAsync("Bookmark.Manager"); break;
                case InternalPage.Settings: await commands.ExecuteAsync("Settings.Open"); break;
                case InternalPage.Downloads: await commands.ExecuteAsync("Downloads.Open"); break;
                case InternalPage.Diagnostics: await commands.ExecuteAsync("Debug.Open"); break;
                case InternalPage.History: await commands.ExecuteAsync("History.OpenPage"); break;
                case InternalPage.Projects:
                    SetStatus($"Internal page {uri} is not available yet."); break;
                default: SetStatus($"Internal page {uri} is not available yet."); break;
            }
            return;
        }
        if (tab.RestoreTask is { IsCompleted: false } restore)
        {
            tab.NavigationCts?.Cancel();
            await restore;
            if (!ReferenceEquals(tab, tabs.ActiveTab)) return;
        }
        tab.PendingHistory = null;
        if (uri.IsFile && uri != LaunchOptions.Current.Url)
        {
            SetStatus($"Failed: Local files can only be opened when specified at launch.");
            return;
        }
        var file = uri.IsFile;
        await RunPipelineAsync($"Loading {uri}…",
            async (view, token) => file
                ? await view.LoadBytesAsync(await File.ReadAllBytesAsync(uri.LocalPath))
                : await view.NavigateAsync(uri, token),
            finalUri: file ? uri : null);
    }

    private async Task RunPipelineAsync(string status, Func<Rendering.BrowserPageView, CancellationToken, Task<IReadOnlyList<string>>> start, Uri? finalUri)
    {
        var tab = tabs.ActiveTab;
        var target = tab.View;
        paintFailed = false;
        HideImeHost();
        SetStatus(status);
        tab.NavigationCts?.Cancel();
        using var cts = new CancellationTokenSource();
        tab.NavigationCts = cts;
        BeginProgress();
        var downloadStarted = false;
        try
        {
            // The pipeline runs OFF the UI thread: fetch, parse,
            // cascade, layout and script evaluation are CPU- and
            // I/O-heavy, and every continuation that resumed here
            // blocked window messages for their duration — the
            // "not responding" freeze on heavy pages. The view is
            // built for cross-thread use (its events marshal back
            // here; painting reads published snapshots), so the
            // shell's job is only to start the work and report it.
            var diagnostics = await Task.Run(async () => await start(target, cts.Token));
            if (!ReferenceEquals(tab.NavigationCts, cts)) return;
            var notes = diagnostics.Count + target.StyleDiagnostics.Count + target.ImageDiagnostics.Count + target.ScriptDiagnostics.Count;
            tab.Status = notes > 0 ? $"{target.CurrentUri} — {notes} diagnostic(s)" : $"{target.CurrentUri}";
            if (ReferenceEquals(tab, tabs.ActiveTab))
            {
                SetStatus(tab.Status);
                if ((target.CurrentUri ?? finalUri) is { } shownUri) SetAddressText(shownUri.ToString());
            }
        }
        catch (DownloadStartedException)
        {
            if (!ReferenceEquals(tab.NavigationCts, cts)) return;
            downloadStarted = true;
            tab.Status = "Download started.";
            if (ReferenceEquals(tab, tabs.ActiveTab)) { SetStatus(tab.Status); SetAddressText(target.CurrentUri?.ToString() ?? ""); }
        }
        catch (OperationCanceledException)
        {
            if (!ReferenceEquals(tab.NavigationCts, cts)) return;
            tab.Status = "Navigation stopped. The previous page is still shown.";
            if (ReferenceEquals(tab, tabs.ActiveTab)) SetStatus(tab.Status);
            BrowserDebugLog.Log("shell", "navigation cancelled by user or superseded");
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(tab.NavigationCts, cts)) return;
            tab.Status = $"Failed: {ex.Message}";
            if (ReferenceEquals(tab, tabs.ActiveTab)) SetStatus(tab.Status);
            BrowserDebugLog.LogException("shell", ex);
        }
        finally
        {
            // Only the latest navigation owns the progress row: a
            // superseded navigation settling late must not hide the
            // row its replacement is reporting into.
            if (ReferenceEquals(tab.NavigationCts, cts))
            {
                tab.NavigationCts = null;
                if (ReferenceEquals(tab, tabs.ActiveTab)) EndProgress();
            }
        }
        RenderTabs();
        if (!ReferenceEquals(tab, tabs.ActiveTab)) return;
        if (downloadStarted) return;
        UpdateHistoryUi();
        appliedContentHeight = -1;
        appliedSurfaceHeight = -1;
        scrollBarLayoutSeen = null;
        // Invalidate FIRST and scroll unawaited: ScrollToAsync(0, 0) never
        // completes when the view is already at the origin (observed live —
        // the await parked here, the surface was never invalidated, and
        // navigated pages kept the previous paint / no paint at all).
        BrowserDebugLog.Log("shell", $"navigation settled; invalidating surface (hostHeightRequest={SurfaceHost.HeightRequest})");
        Surface.InvalidateSurface();
        _ = Scroller.ScrollToAsync(0, 0, false);
    }

    private void OnPaintSurface(object? sender, SKPaintSurfaceEventArgs e)
    {
        WheelTrace.Log($"paintSurface enter scrollY={Scroller.ScrollY:F1} size={e.Info.Width}x{e.Info.Height}");
        if (paintFailed) { e.Surface.Canvas.Clear(SkiaSharp.SKColors.White); return; }
        try
        {
            lastPaintWidth = e.Info.Width;
            lastPaintHeight = e.Info.Height;
            if (e.Info.Width != lastAllocWidth || e.Info.Height != lastAllocHeight)
            {
                BrowserDebugLog.Log("surface", $"allocated {e.Info.Width}x{e.Info.Height}px (was {lastAllocWidth}x{lastAllocHeight}) requested {Surface.Width:F0}x{Surface.Height:F0} dips gen={view.CurrentGeneration} scrollY={Scroller.ScrollY:F1}");
                lastAllocWidth = e.Info.Width; lastAllocHeight = e.Info.Height;
            }
            var clipBounds = e.Surface.Canvas.DeviceClipBounds;
            var paintWatch = System.Diagnostics.Stopwatch.StartNew();
            // The surface is viewport-sized and stuck to the visible band
            // (see the Scrolled handler): paint document coordinates by
            // translating the canvas, and let the painter cull everything
            // outside the band.
            var zoom = tabs.ActiveTab.Zoom;
            float scrollYPx = (float)ZoomGeometry.ToLayout(Scroller.ScrollY, Density, zoom);
            e.Surface.Canvas.Scale((float)zoom);
            e.Surface.Canvas.Translate(0, -scrollYPx);
            var visibleRect = new SkiaSharp.SKRect(0, scrollYPx, (float)(e.Info.Width / zoom), scrollYPx + (float)(e.Info.Height / zoom));
            var viewportHeight = Scroller.Height > 0 ? ZoomGeometry.ToLayout(Scroller.Height, Density, zoom) : e.Info.Height / zoom;
            view.Paint(e.Surface.Canvas, e.Info.Width / zoom, visibleRect, viewportHeight);
            paintWatch.Stop();
            if (paintWatch.ElapsedMilliseconds >= 16)
                BrowserDebugLog.Log("paint", $"paint took {paintWatch.ElapsedMilliseconds}ms surface {e.Info.Width}x{e.Info.Height} clip {clipBounds.Left:F0},{clipBounds.Top:F0}-{clipBounds.Right:F0},{clipBounds.Bottom:F0}");
            if (view.Layout is { } layout)
            {
                // The window area around the canvas takes the page's own
                // background, so a short page doesn't sit on white.
                var bg = view.PageBackground();
                var mauiBg = new Color(bg.Red / 255f, bg.Green / 255f, bg.Blue / 255f, bg.Alpha / 255f);
                if (BackgroundColor != mauiBg) BackgroundColor = mauiBg;
                if (Scroller.BackgroundColor != mauiBg) Scroller.BackgroundColor = mauiBg;
                SetStatus($"{view.CurrentUri} — {layout.Fragments.Count} fragments, content height {(int)Math.Ceiling(layout.ContentHeight)}px");
                BrowserDebugLog.Log("paint", $"surface {e.Info.Width}x{e.Info.Height} dips {Surface.Width:F0}x{Surface.Height:F0} fragments={layout.Fragments.Count} contentHeight={layout.ContentHeight:F1}");
                var heightDips = Math.Ceiling(ZoomGeometry.ToDips(layout.ContentHeight, Density, zoom));
                if (Math.Abs(heightDips - appliedContentHeight) > 1)
                {
                    BrowserDebugLog.Log("surface", $"host height {appliedContentHeight:F0} -> {heightDips:F0} dips reason=content gen={view.CurrentGeneration} viewport={Scroller.Height:F0}");
                    appliedContentHeight = heightDips;
                    SurfaceHost.HeightRequest = heightDips;
                    ApplySurfaceHeight("content-height");
                }
                UpdateScrollBarVisibility();
            }
            else BrowserDebugLog.Log("paint", $"surface {e.Info.Width}x{e.Info.Height} — no layout yet");
            WheelTrace.Log("paintSurface exit");
        }
        catch (Exception ex)
        {
            paintFailed = true;
            BrowserDebugLog.LogException("paint", ex);
            SetStatus($"Page rendering stopped: {ex.Message}. Navigate or reload to retry.");
        }
    }

    private void OnSurfaceTapped(object? sender, TappedEventArgs e)
    {
        var position = e.GetPosition(Surface);
        if (position is null) return;
        double x = ZoomGeometry.ToLayout(position.Value.X, Density, tabs.ActiveTab.Zoom),
            y = ZoomGeometry.ToLayout(position.Value.Y + Scroller.ScrollY, Density, tabs.ActiveTab.Zoom);
        if (view.DispatchClick(x, y))
        {
            Surface.InvalidateSurface();
            return; // a listener prevented the default action
        }
        if (view.FocusedControlId is { } focusedId
            && view.GetControls().FirstOrDefault(c => c.NodeId == focusedId) is { Kind: "File" })
        {
            // A file control's activation is the platform picker; the
            // host holds the chosen name only, never the contents.
            _ = PickFileAsync(focusedId);
            Surface.InvalidateSurface();
            return;
        }
        if (view.FocusedIsTextInput)
        {
            // A text control has the page's focus: the native edit
            // host takes the keyboard (and the IME) over it.
            ShowImeHostForFocused();
            Surface.InvalidateSurface();
            return;
        }
        if (view.FocusedControlId is not null)
        {
            // The tap landed on a control: it has the page's focus, so
            // give the canvas the keyboard.
            HideImeHost();
            FocusCanvasForKeys();
            Surface.InvalidateSurface();
            return;
        }
        HideImeHost();
        if (view.HitTestLinkInfo(x, y) is { } link && Uri.TryCreate(link.Url, UriKind.Absolute, out var uri))
        {
            if (link.Download) _ = commands.ExecuteAsync("Download.Start", (uri, link.SuggestedFileName));
            else { SetAddressText(link.Url); _ = NavigateToAsync(uri); }
        }
        else Surface.InvalidateSurface();
    }

    // ---- The platform IME host -----------------------------------
    // A real native edit control laid over the focused page control:
    // the OS input method composes into IT (its candidate window
    // anchors at the host's caret, which sits on the page control),
    // and its text mirrors back into the page through
    // SyncTextFromHost. Composition arrives as text changes; the
    // page-side composition event sequence is the view's own state
    // machine (driven by the debug endpoint), not this path.

    /// <summary>Shows the native edit host over the focused text
    /// control, seeded with its value and caret. Called from the
    /// tap handler and the debug server.</summary>
    public void ShowImeHostForFocused()
    {
        if (view.FocusedControlId is not { } id) { HideImeHost(); return; }
        var control = view.GetControls().FirstOrDefault(c => c.NodeId == id);
        if (control is not { Kind: "TextInput" or "TextArea" } || control.Box is not { } box || control.Disabled) { HideImeHost(); return; }
        imeHostNodeId = id;
        var zoom = tabs.ActiveTab.Zoom;
        double x = ZoomGeometry.ToDips(box.X, Density, zoom) - Scroller.ScrollX;
        double y = ZoomGeometry.ToDips(box.Y, Density, zoom) - Scroller.ScrollY;
        double w = Math.Max(40, ZoomGeometry.ToDips(box.Width, Density, zoom)), h = Math.Max(24, ZoomGeometry.ToDips(box.Height, Density, zoom));
        int caret = control.Caret >= 0 ? control.Caret : control.Value.Length;
        imeSyncing = true;
        if (control.Kind == "TextArea")
        {
            ImeEntry.IsVisible = false;
            ImeEditor.Text = control.Value;
            ImeEditor.WidthRequest = w; ImeEditor.HeightRequest = h;
            ImeEditor.TranslationX = x; ImeEditor.TranslationY = y;
            ImeEditor.CursorPosition = Math.Min(caret, control.Value.Length);
            ImeEditor.IsVisible = true;
            ImeEditor.Focus();
        }
        else
        {
            ImeEditor.IsVisible = false;
            ImeEntry.Text = control.Value;
            ImeEntry.WidthRequest = w; ImeEntry.HeightRequest = h;
            ImeEntry.TranslationX = x; ImeEntry.TranslationY = y;
            ImeEntry.CursorPosition = Math.Min(caret, control.Value.Length);
            ImeEntry.IsVisible = true;
            ImeEntry.Focus();
        }
        imeSyncing = false;
    }

    public void HideImeHost()
    {
        imeHostNodeId = null;
        ImeEntry.IsVisible = false;
        ImeEditor.IsVisible = false;
    }

    private void OnImeHostTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (imeSyncing || imeHostNodeId is not { } id) return;
        string text; int caret;
        if (sender == ImeEditor) { text = ImeEditor.Text ?? ""; caret = ImeEditor.CursorPosition; }
        else { text = ImeEntry.Text ?? ""; caret = ImeEntry.CursorPosition; }
        if (view.SyncTextFromHost(id, text, caret)) Surface.InvalidateSurface();
    }

    private static string? MediaTypeFor(string fileName) => System.IO.Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".txt" or ".md" => "text/plain",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".pdf" => "application/pdf",
        ".html" or ".htm" => "text/html",
        ".json" => "application/json",
        _ => null,
    };

    private async Task PickFileAsync(string nodeId)
    {
        try
        {
            var picked = await Microsoft.Maui.Storage.FilePicker.Default.PickAsync();
            if (picked is null) return;
            byte[]? bytes = null;
            try
            {
                using var stream = await picked.OpenReadAsync();
                if (stream.CanSeek && stream.Length <= 10 * 1024 * 1024)
                {
                    using var memory = new System.IO.MemoryStream();
                    await stream.CopyToAsync(memory);
                    bytes = memory.ToArray();
                }
            }
            catch (Exception ex) { BrowserDebugLog.LogException("filepicker-read", ex); }
            if (view.SetControlFile(nodeId, picked.FileName, bytes, MediaTypeFor(picked.FileName)))
                Surface.InvalidateSurface();
        }
        catch (Exception ex)
        {
            BrowserDebugLog.LogException("filepicker", ex);
        }
    }
}

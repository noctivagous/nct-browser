using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Nct.Browser.App;
using Nct.Browser.App.Shell;
using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Network;
using Nct.Browser.Rendering;
using Nct.Layout.Browser;
using SkiaSharp;

internal partial class Program
{
    // ---- 342. Second-shell selection function (A7a seam) ----
    // The selection itself lands in A7a; the shell it selects in
    // A7b. Default is light, --shell skin or NCT_SHELL=skin
    // selects the skin host, the option wins over the env var,
    // and anything else fails loudly.
    internal static void Section342()
    {
        Check(LaunchOptions.ResolveShell(null, null) == "light", "342: no selection means the light shell");
        Check(LaunchOptions.ResolveShell("skin", null) == "skin", "342: --shell skin selects the skin host");
        Check(LaunchOptions.ResolveShell("SKIN", null) == "skin", "342: the shell option is case-insensitive");
        Check(LaunchOptions.ResolveShell(null, "skin") == "skin", "342: NCT_SHELL=skin selects the skin host");
        Check(LaunchOptions.ResolveShell("skin", "light") == "skin", "342: the explicit option wins over NCT_SHELL");
        Check(LaunchOptions.ResolveShell(null, "") == "light", "342: an empty NCT_SHELL keeps the default");
        Check(ThrowsSync<ArgumentException>(() => LaunchOptions.ResolveShell("dark", null)), "342: an unknown shell option throws");
        Check(ThrowsSync<ArgumentException>(() => LaunchOptions.ResolveShell(null, "dark")), "342: an unknown NCT_SHELL value throws");
        Check(LaunchOptions.Parse([]).Shell == "light", "342: parsing without --shell keeps the default");
        Check(LaunchOptions.Parse(["--shell", "skin"]).Shell == "skin", "342: parsing --shell skin selects the skin host");
        Check(ThrowsSync<ArgumentException>(() => LaunchOptions.Parse(["--shell", "dark"])), "342: parsing an unknown shell throws");
        Console.WriteLine("A7a shell-selection checks passed");
    }

    internal static bool ThrowsSync<TException>(Func<object?> action) where TException : Exception
    {
        try { action(); return false; }
        catch (TException) { return true; }
    }

    // ---- 343. Shell command registry (A7a service) ----
    internal static async Task Section343()
    {
        var shellCommands = new CommandRegistry();
        var invoked = false;
        shellCommands.Register("test", () => { invoked = true; return Task.CompletedTask; });
        await shellCommands.ExecuteAsync("test");
        Check(invoked, "shell command registry dispatches named commands");
        var receivedCommandValue = 0;
        shellCommands.Register<int>("test.argument", value => { receivedCommandValue = value; return Task.CompletedTask; });
        await shellCommands.ExecuteAsync("test.argument", 42);
        Check(receivedCommandValue == 42, "shell command registry passes typed action context");
        shellCommands.Register("test.listed", () => Task.CompletedTask, "A listed command");
        var listedCommands = shellCommands.List();
        Check(listedCommands.Any(info => info.Name == "test.listed" && info.Description == "A listed command" && !info.RequiresArgument) &&
            listedCommands.Any(info => info.Name == "test.argument" && info.RequiresArgument) &&
            listedCommands.SequenceEqual(listedCommands.OrderBy(info => info.Name, StringComparer.Ordinal)),
            "command registry lists commands with descriptions and argument requirements");
        Console.WriteLine("A7a command-registry checks passed");
    }

    // ---- 344. Shell tabs (A7a service) ----
    internal static void Section344()
    {
        Check(TabManager.FuzzyScore("example.com/docs", "exd") is { } && TabManager.FuzzyScore("example.com/docs", "zzz") is null &&
            TabManager.FuzzyScore("anything", "") == 0 && TabManager.FuzzyScore("Example.COM", "example") is not null &&
            TabManager.FuzzyScore("docs archive", "docs") > TabManager.FuzzyScore("example.com/docs", "exd"),
            "tab fuzzy search matches subsequences case-insensitively and prefers closer matches");
        Check(ZoomGeometry.Step(1, 1) == 1.1 && ZoomGeometry.Step(1, -1) == 0.9 && ZoomGeometry.Step(5, 1) == 5 && ZoomGeometry.Step(0.25, -1) == 0.25,
            "zoom steps stay within the supported range");
        Check(Math.Abs(ZoomGeometry.ToDips(ZoomGeometry.ToLayout(120, 1.5, 1.25), 1.5, 1.25) - 120) < 0.0001,
            "zoom converts screen and renderer coordinates consistently");
        var shellTabs = new TabManager();
        try
        {
            var firstShellTab = shellTabs.ActiveTab;
            var secondShellTab = shellTabs.Create();
            shellTabs.Select(secondShellTab);
            shellTabs.Close(secondShellTab);
            Check(ReferenceEquals(shellTabs.ActiveTab, firstShellTab) && shellTabs.Tabs.Count == 1, "closing active tab selects a surviving tab");
            Check(ReferenceEquals(shellTabs.Reopen(), secondShellTab) && shellTabs.Tabs.Count == 2, "reopening restores the closed tab");
            var thirdShellTab = shellTabs.Create();
            shellTabs.SetPinned(secondShellTab, true);
            Check(ReferenceEquals(shellTabs.Tabs[0], secondShellTab) && secondShellTab.IsPinned, "pinning moves the tab to the pinned partition");
            Check(!shellTabs.Move(firstShellTab, secondShellTab, false), "reordering cannot cross the pinned partition");
            Check(shellTabs.Move(thirdShellTab, firstShellTab, false) && ReferenceEquals(shellTabs.Tabs[1], thirdShellTab), "tabs can be reordered within a partition");
            shellTabs.Close(secondShellTab);
            Check(ReferenceEquals(shellTabs.Reopen(), secondShellTab) && ReferenceEquals(shellTabs.Tabs[0], secondShellTab), "reopening preserves the pinned partition");
            var shellGroup = shellTabs.CreateGroup("Work");
            Check(shellGroup.Color == TabManager.GroupColors[0] && !shellGroup.Collapsed, "new groups take the next palette color and start expanded");
            shellTabs.SetTabGroup(thirdShellTab, shellGroup.Id);
            Check(thirdShellTab.GroupId == shellGroup.Id, "tabs can join a group");
            shellTabs.UpdateGroup(shellGroup.Id, collapsed: true);
            Check(shellTabs.Groups.Single().Collapsed, "groups can collapse");
            shellTabs.RemoveGroup(shellGroup.Id);
            Check(shellTabs.Groups.Count == 0 && thirdShellTab.GroupId is null, "removing a group keeps its tabs ungrouped");
            try { shellTabs.SetTabGroup(thirdShellTab, Guid.NewGuid()); throw new Exception("unknown group accepted"); }
            catch (ArgumentException) { }
            Check(thirdShellTab.GroupId is null, "assigning an unknown group leaves the tab unchanged");
            Check(TabManager.NextGroupColor(TabManager.GroupColors[0]) == TabManager.GroupColors[1] &&
                TabManager.NextGroupColor("unknown") == TabManager.GroupColors[0] &&
                TabManager.NextGroupColor(TabManager.GroupColors[^1]) == TabManager.GroupColors[0],
                "group colors cycle through the palette and restart on unknown colors");
            firstShellTab.IsMuted = true;
            Check(firstShellTab.IsMuted, "tabs carry a mute flag independent of pin state");
        }
        finally
        {
            foreach (var tab in shellTabs.Tabs) tab.View.Dispose();
        }
        Console.WriteLine("A7a tab checks passed");
    }

    // ---- 345. Shell session store (A7a service) ----
    internal static async Task Section345()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-session-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var sessionPath = Path.Combine(shellTestDirectory, "session.json");
            var shellStore = new SessionStore(sessionPath);
            var savedHistory = new SessionHistorySnapshot([new SessionHistoryItem("https://example.test/", null)], 0);
            await shellStore.WriteAsync(new SavedSession(1, 0, [new SavedTab(savedHistory, 10, 20, true, 1.5)], [new SavedClosedTab(new SavedTab(savedHistory, 0, 0), 0)]));
            var loadedSession = shellStore.Read();
            Check(loadedSession?.Tabs[0].ScrollY == 20 && loadedSession.Tabs[0].IsPinned && loadedSession.Tabs[0].Zoom == 1.5 && loadedSession.ClosedTabs?.Count == 1, "session store round-trips tabs, pins, zoom, scroll and closed stack");
            await shellStore.WriteAsync(new SavedSession(1, 0, [new SavedTab(savedHistory, 0, 0, false, 1, true)]));
            Check(shellStore.Read()?.Tabs[0].IsMuted == true, "session store round-trips tab mute");
            var savedGroupId = Guid.NewGuid();
            await shellStore.WriteAsync(new SavedSession(1, 0, [new SavedTab(savedHistory, 0, 0, false, 1, false, savedGroupId)], null,
                [new SavedGroup(savedGroupId, "Work", TabManager.GroupColors[0], true)]));
            var loadedGroups = shellStore.Read();
            Check(loadedGroups?.Tabs[0].GroupId == savedGroupId && loadedGroups.Groups?.Single().Collapsed == true, "session store round-trips tab groups and collapse state");
            await shellStore.WriteAsync(new SavedSession(1, 0, [new SavedTab(savedHistory, 0, 0, false, 1, false, Guid.NewGuid())]));
            Check(shellStore.Read() is null, "session rejects tabs pointing at unknown groups");
            await shellStore.WriteAsync(new SavedSession(1, 0, [new SavedTab(savedHistory, 10, 20, true, 1.5)], [new SavedClosedTab(new SavedTab(savedHistory, 0, 0), 0)]));
            await File.WriteAllTextAsync(sessionPath, "{\"Version\":1,\"ActiveTab\":0,\"Tabs\":[{\"History\":null,\"ScrollX\":0,\"ScrollY\":0}]}");
            Check(shellStore.Read()?.Tabs[0].Zoom == 1, "older sessions default to 100 percent zoom");
            await File.WriteAllTextAsync(sessionPath, "{\"Version\":1,\"ActiveTab\":0,\"Tabs\":[{\"History\":null,\"ScrollX\":0,\"ScrollY\":0,\"Zoom\":0}]}");
            Check(shellStore.Read() is null, "invalid persisted zoom is rejected before coordinate conversion");
            await File.WriteAllTextAsync(sessionPath, "{broken");
            Check(shellStore.Read() is null, "session store ignores corrupted JSON");
            await shellStore.WriteAsync(new SavedSession(1, 0, [new SavedTab(new SessionHistorySnapshot([new SessionHistoryItem("file:///secret", null)], 0), 0, 0)]));
            Check(shellStore.Read() is null, "session restore cannot authorize local file access");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a session-store checks passed");
    }

    // ---- 346. Shell history store (A7a service) ----
    internal static async Task Section346()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-history-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var history = new HistoryStore(new ProfileStore(Path.Combine(shellTestDirectory, "profile")));
            var before = DateTimeOffset.UtcNow.AddSeconds(-1);
            await history.RecordAsync(new HistoryVisit("https://example.test/one", "First page", before));
            await history.RecordAsync(new HistoryVisit("https://example.test/two", "Second page", before.AddMilliseconds(100)));
            await history.RecordAsync(new HistoryVisit("https://intranet/", "Intranet", before.AddMilliseconds(200)));
            await history.RecordAsync(new HistoryVisit("file:///secret", "Local", before));
            var matches = await history.SearchAsync("PAGE");
            Check(matches.Count == 2 && matches[0].Title == "Second page", "SQLite history searches case-insensitively in visit order");
            var topSites = await history.TopSitesAsync();
            Check(topSites.Count == 2 && topSites[0].Url == "https://example.test/two", "top sites rank hosts by visit count and retain the latest page");
            Check((await history.SearchAsync("%_")).Count == 0, "SQLite history treats search punctuation literally");
            Check(await history.HasHostAsync("INTRANET") && !await history.HasHostAsync("tranet"), "history host lookup requires an exact host");
            var listed = await history.ListAsync(null);
            Check(listed.Count == 3 && listed[0].Id > 0 && listed[0].Title == "Intranet", "history lists visits newest-first with stable ids");
            Check((await history.ListAsync("second")).Single().Url == "https://example.test/two", "history listing filters by text");
            Check(await history.DeleteVisitAsync(listed[2].Id) && (await history.ListAsync(null)).Count == 2, "history deletes a single visit by id");
            Check(!await history.DeleteVisitAsync(-1), "history delete reports an unknown visit");
            var groupDay = HistoryStore.GroupEntries([
                new HistoryEntry(1, "https://a.test/x", "A", new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero)),
                new HistoryEntry(2, "https://b.test/y", "B", new DateTimeOffset(2026, 12, 10, 9, 10, 0, TimeSpan.Zero)),
                new HistoryEntry(3, "https://a.test/z", "C", new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero))],
                HistoryStore.HistoryGrouping.Day);
            Check(groupDay.Count == 2 && groupDay[0].Entries.Count == 2, "history groups visits by day");
            var groupSite = HistoryStore.GroupEntries([
                new HistoryEntry(1, "https://a.test/x", "A", new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero)),
                new HistoryEntry(2, "https://b.test/y", "B", new DateTimeOffset(2026, 12, 9, 8, 0, 0, TimeSpan.Zero)),
                new HistoryEntry(3, "https://a.test/z", "C", new DateTimeOffset(2026, 12, 10, 9, 10, 0, TimeSpan.Zero))],
                HistoryStore.HistoryGrouping.Site);
            Check(groupSite.Count == 2 && groupSite[0].Title == "a.test" && groupSite[0].Entries.Count == 2, "history groups visits by site");
            var groupSession = HistoryStore.GroupEntries([
                new HistoryEntry(1, "https://a.test/x", "A", new DateTimeOffset(2026, 12, 10, 9, 50, 0, TimeSpan.Zero)),
                new HistoryEntry(2, "https://b.test/y", "B", new DateTimeOffset(2026, 12, 10, 9, 40, 0, TimeSpan.Zero)),
                new HistoryEntry(3, "https://a.test/z", "C", new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero))],
                HistoryStore.HistoryGrouping.Session);
            Check(groupSession.Count == 2 && groupSession[0].Entries.Count == 2 && groupSession[1].Entries.Count == 1, "history splits sessions on a thirty-minute gap");
            await history.RecordOmniboxEntryAsync("first search");
            await history.RecordOmniboxEntryAsync("second search");
            await history.RecordOmniboxEntryAsync("first search");
            Check((await history.GetOmniboxEntriesAsync()).SequenceEqual(["first search", "second search"]), "omnibox entries are deduplicated and ordered by last submission");
            await history.ClearAsync();
            Check((await history.SearchAsync("")).Count == 0, "SQLite history clearing removes recorded visits");
            Check((await history.GetOmniboxEntriesAsync()).Count == 2, "clearing history preserves omnibox entries");
            await history.DeleteOmniboxEntryAsync("first search");
            Check((await history.GetOmniboxEntriesAsync()).SequenceEqual(["second search"]), "an omnibox entry can be deleted independently");
            await history.DeleteOmniboxEntryAsync();
            Check((await history.GetOmniboxEntriesAsync()).Count == 0, "omnibox entries can be cleared independently");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a history checks passed");
    }

    // ---- 347. Shell settings store (A7a service; the overlay UI is A7b) ----
    internal static async Task Section347()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-settings-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var settings = new SettingsStore(new ProfileStore(Path.Combine(shellTestDirectory, "profile")));
            // The branch pins shared one temp dir where HistoryStore had
            // already created profile/; isolated sections mkdir it here.
            Directory.CreateDirectory(Path.Combine(shellTestDirectory, "profile"));
            await File.WriteAllTextAsync(new ProfileStore(Path.Combine(shellTestDirectory, "profile")).SettingsPath, "{\"SearchUrlTemplate\":\"https://search.example/?q={query}\"}");
            Check(settings.Read().StartupBehavior == "restore" && settings.Read().Appearance == "system", "older settings files receive new defaults");
            settings.Write(new BrowserSettings("https://search.example/?q={query}"));
            var configured = new BrowserSettings("https://other.example/?q={query}", "new-tab", "dark", shellTestDirectory);
            settings.Write(configured);
            Check(settings.Read() == configured with { SearchEngines = [.. SettingsStore.DefaultEngines()] }, "settings persist search, startup, appearance and download folder");
            var extended = new BrowserSettings("https://other.example/?q={query}", "new-tab", "dark", shellTestDirectory,
                "vertical", "vertical", "horizontal", "horizontal", "compact", false,
                [new SearchEngineEntry("Custom", "https://custom.example/?q={query}")],
                "https://home.example/", "allow");
            settings.Write(extended);
            var loaded = settings.Read();
            Check(loaded == extended && loaded.SearchEngines is [{ Name: "Custom" }] && loaded.Homepage == "https://home.example/" &&
                loaded.MenuBarLayout == "vertical" && loaded.ToolbarDensity == "compact" && !loaded.BookmarksBarVisible &&
                loaded.RiskyFileBehavior == "allow",
                "settings round-trip menu, tabs, density, bookmarks bar, engines, homepage, and download behaviour");
            try { settings.Write(extended with { MenuBarLayout = "diagonal" }); Check(false, "settings reject unknown menu layouts"); }
            catch (ArgumentException) { Check(settings.Read().MenuBarLayout == "vertical", "settings reject unknown menu layouts"); }
            try { settings.Write(extended with { SearchUrlTemplate = "https://no-query.example/" }); Check(false, "settings reject search templates without a query slot"); }
            catch (ArgumentException) { Check(settings.Read().SearchUrlTemplate == extended.SearchUrlTemplate, "settings reject search templates without a query slot"); }
            // The branch flow rewrote configured here (its omnibox
            // re-check setup); the invalid-write pin needs that state.
            settings.Write(configured);
            try { settings.Write(configured with { Appearance = "unknown" }); throw new Exception("invalid settings accepted"); }
            catch (ArgumentException) { }
            Check(settings.Read() == configured with { SearchEngines = [.. SettingsStore.DefaultEngines()] }, "invalid settings leave the existing file unchanged");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a settings checks passed");
    }

    // ---- 348. Shell internal-page router (A7a service) ----
    internal static void Section348()
    {
        Check(InternalPageRouter.Resolve(new Uri("about:bookmarks")) == InternalPage.Bookmarks && InternalPageRouter.Resolve(new Uri("https://example.test/about:bookmarks")) is null,
            "internal page router recognizes shell pages without intercepting web URLs");
        Check(InternalPageRouter.Resolve(new Uri("about:settings")) == InternalPage.Settings && InternalPageRouter.IsOverlay(InternalPage.Settings) &&
            !InternalPageRouter.IsOverlay(InternalPage.History) && !InternalPageRouter.IsOverlay(InternalPage.Downloads),
            "about:settings resolves and is the router's only overlay exception");
        Console.WriteLine("A7a router checks passed");
    }

    // ---- 349. Shell bookmark store (A7a service) ----
    internal static void Section349()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-bookmark-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var bookmarkProfile = new ProfileStore(Path.Combine(shellTestDirectory, "bookmarks"));
            var bookmarks = new BookmarkStore(bookmarkProfile);
            var folder = bookmarks.Add(null, "Research & work", null);
            var bookmark = bookmarks.Add(folder.Id, "Page <one>", "https://example.test/?a=1&b=2");
            Check(bookmarks.HasHost("EXAMPLE.TEST") && bookmarks.Search("<one>").Single().Id == bookmark.Id, "bookmarks search titles and match exact hosts");
            var other = bookmarks.Add(null, "Other", null);
            bookmarks.Update(bookmark.Id, other.Id, "Moved", bookmark.Url);
            Check(bookmarks.Read().Single(item => item.Id == bookmark.Id).ParentId == other.Id, "bookmarks can move between folders");
            try { bookmarks.Update(other.Id, other.Id, other.Title, null); throw new Exception("bookmark cycle accepted"); }
            catch (InvalidDataException) { }
            Check(bookmarks.Read().Single(item => item.Id == other.Id).ParentId is null, "invalid bookmark cycles do not change stored data");
            if (LexborHtmlParser.IsAvailable)
            {
                var imported = new BookmarkStore(new ProfileStore(Path.Combine(shellTestDirectory, "imported")));
                Check(imported.ImportHtml(Encoding.UTF8.GetBytes(bookmarks.ExportHtml())) == bookmarks.Read().Count, "bookmark HTML import and export preserve entries");
                var moved = imported.Search("Moved").Single();
                Check(imported.Read().Single(item => item.Id == moved.ParentId).Title == "Other" && moved.Url == bookmark.Url,
                    "bookmark HTML round-trip preserves folder placement and escaped URLs");
            }
            bookmarks.Remove(other.Id);
            Check(bookmarks.FindUrl(bookmark.Url!) is null && bookmarks.Read().Any(item => item.Id == folder.Id), "deleting a folder removes its descendants only");
            var damagedProfile = new ProfileStore(Path.Combine(shellTestDirectory, "damaged"));
            Directory.CreateDirectory(damagedProfile.Root);
            File.WriteAllText(damagedProfile.BookmarksPath, "{invalid");
            try { new BookmarkStore(damagedProfile).Add(null, "New", "https://example.test/"); throw new Exception("damaged bookmarks accepted"); }
            catch (InvalidDataException) { }
            Check(File.ReadAllText(damagedProfile.BookmarksPath) == "{invalid", "damaged bookmark data is not silently overwritten");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a bookmark checks passed");
    }

    // ---- 350. Shell reading store (A7a service) ----
    internal static void Section350()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-reading-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var reading = new ReadingStore(new ProfileStore(Path.Combine(shellTestDirectory, "reading-profile")));
            var saved = reading.Add("https://example.test/article", "An article");
            Check(reading.Add("https://example.test/article", "An article").Id == saved.Id && reading.Read().Count == 1, "reading list deduplicates by URL");
            Check(!reading.Read().Single().Read, "reading list entries start unread");
            reading.MarkRead(saved.Id, true);
            Check(reading.Read().Single().Read, "reading list entries can be marked read");
            reading.MarkRead(saved.Id, false);
            reading.Remove(saved.Id);
            Check(reading.Read().Count == 0, "reading list entries can be removed");
            try { reading.Add("not a url", "Bad"); throw new Exception("invalid reading URL accepted"); }
            catch (ArgumentException) { }
            Check(reading.Read().Count == 0, "invalid reading list URLs leave stored data unchanged");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a reading checks passed");
    }

    // ---- 351. Shell file-renderer registry (A7a service) ----
    internal static void Section351()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-renderers-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var renderers = new FileRendererStore(new ProfileStore(Path.Combine(shellTestDirectory, "renderers-profile")));
            var viewer = renderers.Add("text", "Viewer", "TextView", "textview.exe");
            var editor = renderers.Add("text", "Editor", "TextEdit", "textedit.exe");
            renderers.SetDefaultViewer("text", viewer.Id);
            Check(renderers.Read().First(entry => entry.Id == viewer.Id).DefaultViewer &&
                !renderers.Read().First(entry => entry.Id == editor.Id).DefaultViewer,
                "file renderer registry tracks one default viewer per category");
            renderers.Remove(viewer.Id);
            renderers.Remove(editor.Id);
            Check(renderers.Read().Count == 0, "file renderer entries can be removed");
            try { renderers.Add("audio", "Viewer", "X", "x.exe"); } catch (ArgumentException) { }
            Check(renderers.Read().Count == 0, "file renderer registry rejects unknown categories");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a renderer checks passed");
    }

    // ---- 352. Shared-store clearing (CookieJar + WebStorage, A7a core) ----
    internal static void Section352()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-clearing-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var storagePath = Path.Combine(shellTestDirectory, "storage", "storage.json");
            var clearStorage = new WebStorage(storagePath);
            clearStorage.SetItem("https://first.test", "x", "1");
            clearStorage.SetItem("https://second.test", "y", "2");
            var mutations = 0;
            clearStorage.Mutated += _ => mutations++;
            Check(clearStorage.ClearAll() && mutations == 2 && new WebStorage(storagePath).Count("https://first.test") == 0 &&
                new WebStorage(storagePath).Count("https://second.test") == 0, "clearing web storage persists all origins and notifies documents");
            var clearJar = new CookieJar();
            var cookieUri = new Uri("https://example.test/");
            clearJar.SetCookies(cookieUri, "secret=1; HttpOnly; Path=/");
            clearJar.SetCookies(cookieUri, "visible=2; Path=/");
            clearJar.ClearAll();
            Check(clearJar.GetCookieHeader(cookieUri) == "", "clearing cookies removes HttpOnly and ordinary cookies");
            var siteJar = new CookieJar();
            var parentSite = new Uri("https://example.test/");
            var childSite = new Uri("https://sub.example.test/");
            var unrelatedSite = new Uri("https://unrelated.test/");
            siteJar.SetCookies(parentSite, "parentonly=1; Path=/");
            siteJar.SetCookies(parentSite, "shared=1; Domain=example.test; Path=/");
            siteJar.SetCookies(childSite, "child=1; Path=/private; Secure; HttpOnly");
            siteJar.SetCookies(unrelatedSite, "unrelated=1; Path=/");
            Check(siteJar.CountForHost(childSite) == 2, "site cookie count includes domain and path-specific cookies without parent host-only cookies");
            siteJar.ClearForHost(childSite);
            Check(siteJar.GetCookieHeader(parentSite).Contains("parentonly=1") && !siteJar.GetCookieHeader(parentSite).Contains("shared=1") &&
                siteJar.GetCookieHeader(new Uri("https://sub.example.test/private")).Length == 0 && siteJar.GetCookieHeader(unrelatedSite).Contains("unrelated=1"),
                "clearing a site's cookies preserves unrelated and parent host-only cookies");
            clearStorage.SetItem("https://first.test", "x", "1");
            clearStorage.SetItem("https://second.test", "y", "2");
            Check(clearStorage.ClearOrigin("https://first.test") && new WebStorage(storagePath).Count("https://first.test") == 0 &&
                new WebStorage(storagePath).Count("https://second.test") == 1, "per-origin web storage clearing persists without clearing other origins");
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a store-clearing checks passed");
    }

    // ---- 353. Shell page serializer (A7a service) ----
    internal static void Section353()
    {
        var saveDoc = new BrowserDocument();
        var saveHtml = saveDoc.CreateElement("html");
        saveDoc.Insert(saveDoc.DocumentNode, saveHtml);
        var saveHead = saveDoc.CreateElement("head");
        saveDoc.Insert(saveHtml, saveHead);
        var saveLink = saveDoc.CreateElement("link");
        saveDoc.SetAttribute(saveLink, "rel", "stylesheet");
        saveDoc.SetAttribute(saveLink, "href", "/app.css");
        saveDoc.Insert(saveHead, saveLink);
        var saveBody = saveDoc.CreateElement("body");
        saveDoc.Insert(saveHtml, saveBody);
        var saveImage = saveDoc.CreateElement("img");
        saveDoc.SetAttribute(saveImage, "src", "pic.png");
        saveDoc.SetAttribute(saveImage, "alt", "a \"quoted\" pic");
        saveDoc.Insert(saveBody, saveImage);
        var savePara = saveDoc.CreateElement("p");
        saveDoc.Insert(saveBody, savePara);
        saveDoc.Insert(savePara, saveDoc.CreateText("Fish & chips <done>"));
        var saveScript = saveDoc.CreateElement("script");
        saveDoc.SetAttribute(saveScript, "src", "https://cdn.test/lib.js");
        saveDoc.Insert(saveBody, saveScript);
        saveDoc.Insert(saveScript, saveDoc.CreateText("if (a < b) { x && y; }"));
        var pageBase = new Uri("https://example.test/docs/page");
        var serialized = PageSerializer.Serialize(saveDoc.DocumentNode, pageBase);
        Check(serialized.StartsWith("<!DOCTYPE html>", StringComparison.Ordinal) && serialized.Contains("<img src=\"pic.png\" alt=\"a &quot;quoted&quot; pic\">") &&
            !serialized.Contains("</img>") && serialized.Contains("Fish &amp; chips &lt;done&gt;") && serialized.Contains("if (a < b) { x && y; }"),
            "page serializer escapes text and attributes and keeps void and raw-text elements");
        var resourceUrls = PageSerializer.CollectResourceUrls(saveDoc.DocumentNode, pageBase);
        Check(resourceUrls.SequenceEqual(["https://example.test/app.css", "https://example.test/docs/pic.png", "https://cdn.test/lib.js"]),
            "page serializer collects subresources in document order as absolute URLs");
        var rewrites = new Dictionary<string, string> { ["https://example.test/docs/pic.png"] = "page_files/000-pic.png" };
        Check(PageSerializer.Serialize(saveDoc.DocumentNode, pageBase, rewrites).Contains("src=\"page_files/000-pic.png\"") &&
            PageSerializer.Serialize(saveDoc.DocumentNode, pageBase, rewrites).Contains("href=\"/app.css\""),
            "page serializer rewrites only downloaded subresource URLs");
        if (LexborHtmlParser.IsAvailable)
        {
            var roundSource = "<html><head><link rel=\"stylesheet\" href=\"/a.css\"><title>T</title></head><body><p class=\"x\" id=\"y\">Fish &amp; chips</p><img src=\"p.png\" alt=\"q\"><script>if (a < b) { c(); }</script></body></html>";
            var roundFirst = HtmlImport.Parse(new LexborHtmlParser(), Encoding.UTF8.GetBytes(roundSource));
            var roundHtml = PageSerializer.Serialize(roundFirst.Document.DocumentNode, new Uri("https://example.test/"));
            var roundSecond = HtmlImport.Parse(new LexborHtmlParser(), Encoding.UTF8.GetBytes(roundHtml));
            Check(SameLiveTree(roundFirst.Document.DocumentNode, roundSecond.Document.DocumentNode),
                "page serializer round-trips through parse, serialize, and re-parse");
        }
        Console.WriteLine("A7a page-serializer checks passed");
    }

    internal static bool SameLiveTree(BrowserDocument.Node a, BrowserDocument.Node b)
    {
        if (a.Kind != b.Kind || a.Name != b.Name || a.Text != b.Text) return false;
        var aAttributes = a.Attributes.OrderBy(attribute => attribute.Key, StringComparer.Ordinal).ToArray();
        var bAttributes = b.Attributes.OrderBy(attribute => attribute.Key, StringComparer.Ordinal).ToArray();
        if (!aAttributes.SequenceEqual(bAttributes)) return false;
        if (a.Children.Count != b.Children.Count) return false;
        return a.Children.Zip(b.Children).All(pair => SameLiveTree(pair.First, pair.Second));
    }

    // ---- 354. Viewport-height paint (A7a core: layout uses the supplied height) ----
    internal static async Task Section354()
    {
        using var viewportView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()));
        using var surface = SKSurface.Create(new SKImageInfo(300, 200));
        {
            await viewportView.NavigateAsync(new Uri("https://b.test/"));
            viewportView.Paint(surface.Canvas, 300, new SKRect(0, 0, 300, 200), viewportHeight: 200);
            Check(viewportView.LastViewportWidth == 300 && viewportView.LastViewportHeight == 200, "paint uses the supplied zoom-adjusted viewport dimensions");
        }
        Console.WriteLine("A7a viewport checks passed");
    }

    // ---- 355. Session-history capture and restore (A7a core) ----
    internal static async Task Section355()
    {
        using var restoredView = new BrowserPageView(new BrowserSession(new FakeParser(), new FakeFetcher()), pageCapabilities: networkGrant);
        {
            var snapshot = new SessionHistorySnapshot([
                new SessionHistoryItem("https://b.test/", null),
                new SessionHistoryItem("https://d.test/", "{\"answer\":42}")], 1);
            await restoredView.RestoreSessionHistoryAsync(snapshot);
            Check(restoredView.CurrentUri?.Host == "d.test" && restoredView.SessionHistoryCount == 2 && restoredView.SessionHistoryIndex == 1,
                "session restore loads the selected entry without adding a history entry");
            Check(restoredView.CaptureSessionHistory().Entries[1].StateJson == "{\"answer\":42}", "session restore preserves history state");
            await restoredView.TraverseHistoryAsync(-1);
            Check(restoredView.CurrentUri?.Host == "b.test" && restoredView.SessionHistoryIndex == 0 && restoredView.SessionHistoryCount == 2,
                "restored back navigation preserves forward history");
            await restoredView.TraverseHistoryAsync(1);
            Check(restoredView.CurrentUri?.Host == "d.test" && restoredView.SessionHistoryIndex == 1, "restored forward navigation works");
            Check(await ThrowsAsync<InvalidOperationException>(restoredView.RestoreSessionHistoryAsync(snapshot)), "restore rejects a populated view");
        }
        Console.WriteLine("A7a session-restore checks passed");
    }

    // ---- 356. Find-in-page highlights (A7a core; branch section 42b) ----
    internal static async Task Section356()
    {
        if (!LexborHtmlParser.IsAvailable)
        {
            Console.WriteLine("Browser find-highlight checks skipped (lexbor unavailable)");
            return;
        }
        const string findPage = """<p id="p1">Alpha bravo charlie</p><p id="p2">bravo again here</p>""";
        using var fView = new BrowserPageView(new BrowserSession(new LexborHtmlParser()));
        await fView.LoadBytesAsync(Encoding.UTF8.GetBytes(findPage));
        fView.Relayout(800, 600);
        var fDoc = fView.Document!;
        var p1Text = fDoc.Descendants(fDoc.DocumentNode).First(n => n.GetAttribute("id") == "p1").Children[0];
        var p2Text = fDoc.Descendants(fDoc.DocumentNode).First(n => n.GetAttribute("id") == "p2").Children[0];
        var one = SelectionGeometry.FindRects(fView.Layout!, fDoc, [(p1Text.Id, 6, 11)], 0);
        Check(one.Count == 1 && one.Values.Single() is [{ Active: true, Rect: { Width: > 0, Height: > 0 } }],
            "find: one text range maps to one active highlight box");
        var two = SelectionGeometry.FindRects(fView.Layout!, fDoc, [(p1Text.Id, 6, 11), (p2Text.Id, 0, 5)], 1);
        var flat = two.Values.SelectMany(list => list).ToArray();
        Check(flat.Length == 2 && flat.Count(match => match.Active) == 1 && flat.Any(match => !match.Active),
            "find: two matches keep their identity with only the active one marked");
        Check(SelectionGeometry.FindRects(fView.Layout!, fDoc, [(p1Text.Id, 3, 3)], 0).Count == 0,
            "find: empty ranges paint nothing");
        fView.SetFindHighlights([(p1Text.Id, 6, 11)], 0);
        Check(fView.GetSelectedText() == "", "find: highlights are never reported as a selection");
        try { fView.SetFindHighlights([("", 0, 1)], 0); throw new Exception("empty node id accepted"); }
        catch (ArgumentException) { }
        try { fView.SetFindHighlights([(p1Text.Id, -1, 1)], 0); throw new Exception("negative offset accepted"); }
        catch (ArgumentOutOfRangeException) { }
        try { fView.SetFindHighlights([(p1Text.Id, 0, 1)], 2); throw new Exception("out-of-range active index accepted"); }
        catch (ArgumentOutOfRangeException) { }
        Check(true, "find: the highlight API rejects bad ranges and indices");
        static byte[] Shot(BrowserPageView target)
        {
            using var bitmap = new SKBitmap(800, 600);
            using var canvas = new SKCanvas(bitmap);
            target.Paint(canvas, 800, null, 600);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
        fView.ClearFindHighlights();
        var plain = Shot(fView);
        fView.SetFindHighlights([(p1Text.Id, 6, 11)], 0);
        var highlighted = Shot(fView);
        Check(!plain.SequenceEqual(highlighted), "find: highlights change the painted output");
        fView.ClearFindHighlights();
        Check(Shot(fView).SequenceEqual(plain), "find: clearing highlights restores the plain paint");
        var findNodes = new List<(string NodeId, string Text)> { ("a", "Hello brave new world"), ("b", "Nothing here") };
        var findUnits = new List<FindUnit>
        {
            new("a", "Hello", 0, 0, 0, 40, 16), new("a", "brave", 6, 44, 0, 40, 16),
            new("a", "new", 12, 88, 0, 30, 16), new("a", "world", 16, 122, 0, 40, 16),
        };
        var findMatches = FindInPage.Search(findNodes, findUnits, "new world");
        Check(findMatches.Count == 1 && findMatches[0].NodeId == "a" && findMatches[0].Start == 12 && findMatches[0].End == 21,
            "find in page matches phrases spanning fragments of one text node");
        Check(FindInPage.Search(findNodes, findUnits, "HELLO").Count == 1, "find in page matches case-insensitively");
        Check(FindInPage.Search(findNodes, findUnits, "missing").Count == 0, "find in page reports no matches for absent text");
        Check(FindInPage.Search(findNodes, findUnits, "").Count == 0, "find in page needs a query");
        Check(FindInPage.Search([("unlaid", "hello there")], findUnits, "hello").Count == 0, "find in page skips text without layout geometry");
        Console.WriteLine("Browser find-highlight checks passed");
    }

    // ---- 357. Shell downloads (A7a service + PageFetcher pipeline) ----
    internal static async Task Section357()
    {
        var shellTestDirectory = Path.Combine(Path.GetTempPath(), "nct-download-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(shellTestDirectory);
        try
        {
            var downloadHandler = new DownloadCheckHandler();
            var downloadFetcher = new PageFetcher(new HttpClient(downloadHandler));
            var downloadDirectory = Path.Combine(shellTestDirectory, "downloads");
            Directory.CreateDirectory(downloadDirectory);
            await File.WriteAllTextAsync(Path.Combine(downloadDirectory, "report.txt"), "existing");
            var downloadStore = new DownloadStore(new ProfileStore(Path.Combine(shellTestDirectory, "download-profile")));
            var downloads = new DownloadManager(downloadStore, downloadFetcher, () => downloadDirectory);
            await downloads.StartAsync(new Uri("https://download.test/slow"), "report.txt");
            var slowDownload = downloads.Records.Single();
            await downloadHandler.SecondRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
            downloads.Cancel(slowDownload.Id);
            var canceledDownload = await WaitForDownloadAsync(downloads, slowDownload.Id, DownloadState.Canceled);
            Check(canceledDownload.Received > 0 && canceledDownload.CanResume, "cancel keeps a resumable partial download");
            await downloads.ResumeAsync(slowDownload.Id);
            var completedDownload = await WaitForDownloadAsync(downloads, slowDownload.Id, DownloadState.Completed);
            Check((await File.ReadAllBytesAsync(completedDownload.FilePath)).SequenceEqual(downloadHandler.Payload) && downloadHandler.SawValidRange &&
                await File.ReadAllTextAsync(Path.Combine(downloadDirectory, "report.txt")) == "existing",
                "resume uses a validator and range without corrupting the downloaded file");
            await downloads.StartAsync(new Uri("https://download.test/setup.exe"), "../../setup.exe");
            var blockedId = downloads.Records.First(item => item.SourceUrl.EndsWith("setup.exe", StringComparison.Ordinal)).Id;
            var blocked = await WaitForDownloadAsync(downloads, blockedId, DownloadState.Blocked);
            Check(File.Exists(blocked.TemporaryPath) && !File.Exists(blocked.FilePath) && Path.GetFileName(blocked.FilePath) == "setup.exe",
                "risky downloads stay in an inert partial file with a sanitized filename");
            downloads.KeepBlocked(blockedId);
            Check(downloads.Records.Single(item => item.Id == blockedId).State == DownloadState.Completed && File.Exists(blocked.FilePath), "keeping a blocked file moves it into place");
            downloadFetcher.NavigationDownload = downloads.AcceptNavigation;
            Check(await ThrowsAsync<DownloadStartedException>(downloadFetcher.FetchAsync(new Uri("https://download.test/attachment"))), "attachment navigation hands the response to downloads");
            var attachmentId = downloads.Records.First(item => item.SourceUrl.EndsWith("attachment", StringComparison.Ordinal)).Id;
            var attachment = await WaitForDownloadAsync(downloads, attachmentId, DownloadState.Completed);
            Check((await File.ReadAllBytesAsync(attachment.FilePath)).SequenceEqual(downloadHandler.Payload) && downloadStore.Read().Count == 3 && downloadHandler.AttachmentRequests == 1,
                "attachment bytes and download records persist without a second fetch");
            using (var attachmentView = new BrowserPageView(new BrowserSession(new FakeParser(), downloadFetcher)))
            {
                await attachmentView.NavigateAsync(new Uri("https://download.test/html"));
                Check(await ThrowsAsync<DownloadStartedException>(attachmentView.NavigateAsync(new Uri("https://download.test/attachment"))) &&
                    attachmentView.CurrentUri?.AbsolutePath == "/html" && attachmentView.LastNavigationError is null,
                    "attachment navigation preserves the current document without recording a navigation failure");
                var nextAttachment = downloads.Records.First(item => item.SourceUrl.EndsWith("attachment", StringComparison.Ordinal) && item.Id != attachmentId);
                await WaitForDownloadAsync(downloads, nextAttachment.Id, DownloadState.Completed);
            }
            var refusingHandler = new DownloadCheckHandler { RejectRange = true };
            var refusingFetcher = new PageFetcher(new HttpClient(refusingHandler));
            var refusing = new DownloadManager(new DownloadStore(new ProfileStore(Path.Combine(shellTestDirectory, "refusing-profile"))), refusingFetcher,
                () => Path.Combine(shellTestDirectory, "refusing-downloads"));
            await refusing.StartAsync(new Uri("https://download.test/slow"), "partial.txt");
            var refusingId = refusing.Records.Single().Id;
            await refusingHandler.SecondRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
            refusing.Cancel(refusingId);
            var beforeResume = await WaitForDownloadAsync(refusing, refusingId, DownloadState.Canceled);
            var partialBytes = await File.ReadAllBytesAsync(beforeResume.TemporaryPath);
            await refusing.ResumeAsync(refusingId);
            var refused = await WaitForDownloadAsync(refusing, refusingId, DownloadState.Failed);
            Check((await File.ReadAllBytesAsync(refused.TemporaryPath)).SequenceEqual(partialBytes) && !File.Exists(refused.FilePath),
                "a server that ignores range cannot corrupt or publish the partial file");
            var rawHandler = new DownloadCheckHandler();
            var rawFetcher = new PageFetcher(new HttpClient(rawHandler), rawResponses: true);
            var rawDownloads = new DownloadManager(new DownloadStore(new ProfileStore(Path.Combine(shellTestDirectory, "raw-profile"))), rawFetcher,
                () => Path.Combine(shellTestDirectory, "raw-downloads"));
            rawFetcher.NavigationDownload = rawDownloads.AcceptNavigation;
            var decodedPage = await rawFetcher.FetchAsync(new Uri("https://download.test/gzip-page"));
            Check(decodedPage.Bytes.SequenceEqual(rawHandler.Payload) && !decodedPage.Headers.Any(h => h.Key.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase)),
                "raw navigation transport decodes compressed pages before parsing");
            Check(await ThrowsAsync<DownloadStartedException>(rawFetcher.FetchAsync(new Uri("https://download.test/attachment-slow"))), "ordinary attachment navigation transfers a raw response");
            var rawId = rawDownloads.Records.Single().Id;
            await rawHandler.SecondRead.Task.WaitAsync(TimeSpan.FromSeconds(10));
            rawDownloads.Cancel(rawId);
            Check((await WaitForDownloadAsync(rawDownloads, rawId, DownloadState.Canceled)).CanResume, "ordinary identity attachment navigation is resumable");
            await rawDownloads.ResumeAsync(rawId);
            var resumedNavigation = await WaitForDownloadAsync(rawDownloads, rawId, DownloadState.Completed);
            Check((await File.ReadAllBytesAsync(resumedNavigation.FilePath)).SequenceEqual(rawHandler.Payload), "ordinary attachment navigation resumes without changing bytes");
            Check(await ThrowsAsync<DownloadStartedException>(rawFetcher.FetchAsync(new Uri("https://download.test/gzip-attachment"))), "encoded attachments are handed off");
            var encodedId = rawDownloads.Records.First(item => item.SourceUrl.EndsWith("gzip-attachment", StringComparison.Ordinal)).Id;
            var encoded = await WaitForDownloadAsync(rawDownloads, encodedId, DownloadState.Completed);
            Check(!encoded.CanResume && (await File.ReadAllBytesAsync(encoded.FilePath)).SequenceEqual(rawHandler.Payload), "encoded attachments are decoded and not resumed against mismatched bytes");
            var checkedHandler = new DownloadCheckHandler();
            var checkedClientForDownloads = new HttpClient(checkedHandler);
            var checkedDownloadFetcher = new PageFetcher(checkedClientForDownloads, checkedClientForDownloads);
            var checkedDownloads = new DownloadManager(new DownloadStore(new ProfileStore(Path.Combine(shellTestDirectory, "checked-profile"))), checkedDownloadFetcher,
                () => Path.Combine(shellTestDirectory, "checked-downloads"));
            checkedDownloadFetcher.NavigationDownload = checkedDownloads.AcceptNavigation;
            var policyChecks = 0;
            Check(await ThrowsAsync<DownloadStartedException>(checkedDownloadFetcher.FetchCheckedAsync(new Uri("https://download.test/attachment"), _ => policyChecks++, cookieKind: CookieJar.RequestKind.TopLevel)) && policyChecks == 1,
                "checked top-level navigation hands off attachments only after the network policy check");
            var checkedId = checkedDownloads.Records.Single().Id;
            Check(!(await WaitForDownloadAsync(checkedDownloads, checkedId, DownloadState.Completed)).CanResume, "checked navigation does not bypass its policy on resume");
            var beforeSubresource = checkedDownloads.Records.Count;
            await checkedDownloadFetcher.FetchCheckedAsync(new Uri("https://download.test/attachment"), _ => { }, cookieKind: CookieJar.RequestKind.Subresource);
            Check(checkedDownloads.Records.Count == beforeSubresource, "attachment headers on subresources do not start downloads");
            var beforeDenied = checkedHandler.AttachmentRequests;
            Check(await ThrowsAsync<UnauthorizedAccessException>(checkedDownloadFetcher.FetchCheckedAsync(new Uri("https://download.test/attachment"), _ => throw new UnauthorizedAccessException(), cookieKind: CookieJar.RequestKind.TopLevel)) &&
                checkedHandler.AttachmentRequests == beforeDenied,
                "denied checked navigation does not send or start a download");
            var redirectDownloadHandler = new DownloadRedirectCheckHandler();
            var redirectDownloadClient = new HttpClient(redirectDownloadHandler);
            var redirectDownloadFetcher = new PageFetcher(redirectDownloadClient, redirectDownloadClient);
            var redirectedDownloadStarted = false;
            redirectDownloadFetcher.NavigationDownload = (_, _, _) => { redirectedDownloadStarted = true; return true; };
            using (PageFetcher.BeginAddressGate((uri, _) => uri.Host == "denied.test"
                ? Task.FromException<IPAddress[]>(new UnauthorizedAccessException("address gate denied redirect"))
                : Task.FromResult(new[] { IPAddress.Loopback })))
            {
                Check(await ThrowsAsync<UnauthorizedAccessException>(redirectDownloadFetcher.FetchCheckedAsync(new Uri("https://allowed.test/start"), _ => { }, cookieKind: CookieJar.RequestKind.TopLevel)) &&
                    redirectDownloadHandler.Requests == 1 && !redirectedDownloadStarted,
                    "checked download redirects reapply the address gate before the next hop");
            }
            using (var rawNavigationServer = new MiniHttpServer(path => path == "/set"
                ? (200, "Content-Type: text/html\r\nSet-Cookie: session=abc; Path=/", "first")
                : (200, "Content-Type: text/html", "second")))
            {
                var realRawFetcher = new PageFetcher { NavigationDownload = (_, _, _) => false };
                await realRawFetcher.FetchAsync(new Uri($"http://127.0.0.1:{rawNavigationServer.Port}/set"));
                var secondPage = await realRawFetcher.FetchAsync(new Uri($"http://127.0.0.1:{rawNavigationServer.Port}/read"));
                var requests = rawNavigationServer.Requests;
                Check(Encoding.UTF8.GetString(secondPage.Bytes) == "second" && requests.Count == 2 && requests[1].Cookie?.Contains("session=abc") == true &&
                    requests[1].Headers.TryGetValue("Accept-Encoding", out var encoding) && encoding == "identity",
                    "raw navigation uses identity encoding and retains the shared cookie session");
            }
        }
        finally { Directory.Delete(shellTestDirectory, true); }
        Console.WriteLine("A7a download checks passed");
    }

    internal static async Task<DownloadRecord> WaitForDownloadAsync(DownloadManager manager, Guid id, DownloadState state)
    {
        var completion = new TaskCompletionSource<DownloadRecord>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(DownloadRecord record) { if (record.Id == id && record.State == state) completion.TrySetResult(record); }
        manager.Changed += Observe;
        try
        {
            var current = manager.Records.FirstOrDefault(record => record.Id == id);
            if (current is not null) Observe(current);
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { manager.Changed -= Observe; }
    }
}

internal sealed class DownloadRedirectCheckHandler : HttpMessageHandler
{
    public int Requests { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri("https://denied.test/attachment");
        return Task.FromResult(response);
    }
}

internal sealed class DownloadCheckHandler : HttpMessageHandler
{
    public byte[] Payload { get; } = Encoding.UTF8.GetBytes("download-payload-for-resume");
    public TaskCompletionSource SecondRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool SawValidRange { get; private set; }
    public bool RejectRange { get; set; }
    public int AttachmentRequests { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var range = request.Headers.Range?.Ranges.FirstOrDefault();
        var response = new HttpResponseMessage(range is null || RejectRange ? HttpStatusCode.OK : HttpStatusCode.PartialContent);
        response.Headers.ETag = new EntityTagHeaderValue("\"download-v1\"");
        if (range?.From is { } offset && !RejectRange)
        {
            SawValidRange = offset > 0 && request.Headers.IfRange?.EntityTag?.Tag == "\"download-v1\"";
            response.Content = new ByteArrayContent(Payload[(int)offset..]);
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, Payload.Length - 1, Payload.Length);
        }
        else if (range is null && request.RequestUri?.AbsolutePath is "/slow" or "/attachment-slow")
        {
            response.Content = new StreamContent(new DownloadCheckStream(Payload, SecondRead));
            response.Content.Headers.ContentLength = Payload.Length;
        }
        else if (request.RequestUri?.AbsolutePath is "/gzip-page" or "/gzip-attachment")
        {
            using var compressed = new MemoryStream();
            using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(Payload);
            response.Content = new ByteArrayContent(compressed.ToArray());
            response.Content.Headers.ContentEncoding.Add("gzip");
        }
        else response.Content = new ByteArrayContent(Payload);
        if (request.RequestUri?.AbsolutePath is "/attachment" or "/attachment-slow" or "/gzip-attachment")
        {
            AttachmentRequests++;
            response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "nav.txt" };
        }
        return Task.FromResult(response);
    }
}

internal sealed class DownloadCheckStream(byte[] data, TaskCompletionSource secondRead) : Stream
{
    private bool first = true;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (first)
        {
            first = false;
            var count = Math.Min(8, Math.Min(buffer.Length, data.Length));
            data.AsMemory(0, count).CopyTo(buffer);
            return count;
        }
        secondRead.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

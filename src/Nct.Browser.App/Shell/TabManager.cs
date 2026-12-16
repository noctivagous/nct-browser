using Nct.Browser.Core;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Rendering;

namespace Nct.Browser.App.Shell;

internal sealed record SiteDataState(int Cookies, int LocalStorageEntries, int SessionStorageEntries);
internal sealed record TabGroup(Guid Id, string Name, string Color, bool Collapsed);

/// <summary>Owns the browsing contexts in a window and their shared profile transport.</summary>
internal sealed class TabManager
{
    private readonly List<BrowserTab> tabs = [];
    private readonly List<TabGroup> groups = [];
    private readonly Stack<(BrowserTab Tab, int Index)> closed = new();
    private readonly PageFetcher fetcher;
    private readonly PageCapabilities capabilities = Environment.GetEnvironmentVariable("NCT_ALLOW_PAGE_NETWORK") == "0"
        ? PageCapabilities.None : new PageCapabilities(new[] { PageCapability.Network });

    public IReadOnlyList<BrowserTab> Tabs => tabs;
    public IReadOnlyList<TabGroup> Groups => groups;
    public IReadOnlyList<(BrowserTab Tab, int Index)> ClosedTabs => closed.ToArray();

    public static readonly IReadOnlyList<string> GroupColors =
        ["#E57373", "#F06292", "#BA68C8", "#7986CB", "#64B5F6", "#4DB6AC", "#81C784", "#FFD54F", "#FF8A65", "#A1887F"];

    public static string NextGroupColor(string current)
    {
        for (var index = 0; index < GroupColors.Count; index++)
            if (GroupColors[index].Equals(current, StringComparison.Ordinal))
                return GroupColors[(index + 1) % GroupColors.Count];
        return GroupColors[0];
    }

    public TabGroup CreateGroup(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Group name must not be empty.", nameof(name));
        var group = new TabGroup(Guid.NewGuid(), name.Trim(), GroupColors[groups.Count % GroupColors.Count], false);
        groups.Add(group);
        return group;
    }

    public void RestoreGroup(TabGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (groups.Any(existing => existing.Id == group.Id)) return;
        if (string.IsNullOrWhiteSpace(group.Name)) throw new ArgumentException("Group name must not be empty.", nameof(group));
        groups.Add(group);
    }

    public void SetTabGroup(BrowserTab tab, Guid? groupId)
    {
        if (!tabs.Contains(tab)) throw new ArgumentException("Tab is not in this window.", nameof(tab));
        if (groupId is not null && groups.All(group => group.Id != groupId)) throw new ArgumentException("Tab group does not exist.", nameof(groupId));
        tab.GroupId = groupId;
    }

    public void UpdateGroup(Guid id, string? name = null, string? color = null, bool? collapsed = null)
    {
        var index = groups.FindIndex(group => group.Id == id);
        if (index < 0) throw new ArgumentException("Tab group does not exist.", nameof(id));
        var current = groups[index];
        var nextName = name?.Trim() ?? current.Name;
        if (string.IsNullOrWhiteSpace(nextName)) throw new ArgumentException("Group name must not be empty.", nameof(name));
        var nextColor = color ?? current.Color;
        if (string.IsNullOrWhiteSpace(nextColor)) throw new ArgumentException("Group color must not be empty.", nameof(color));
        groups[index] = current with { Name = nextName, Color = nextColor, Collapsed = collapsed ?? current.Collapsed };
    }

    public void RemoveGroup(Guid id)
    {
        var index = groups.FindIndex(group => group.Id == id);
        if (index < 0) return;
        groups.RemoveAt(index);
        foreach (var tab in tabs.Concat(closed.Select(entry => entry.Tab)).Where(tab => tab.GroupId == id)) tab.GroupId = null;
    }
    public BrowserTab ActiveTab { get; private set; }
    public PageFetcher Fetcher => fetcher;

    public TabManager(ProfileStore? profile = null)
    {
        profile ??= new ProfileStore();
        fetcher = new PageFetcher { Storage = new WebStorage(profile.WebStoragePath) };
        ActiveTab = Create();
    }

    public BrowserTab Create()
    {
        var tab = CreateDetached();
        tabs.Add(tab);
        return tab;
    }

    public BrowserTab CreateDetached() => new(new BrowserPageView(new BrowserSession(new LexborHtmlParser(), fetcher),
        pageCapabilities: capabilities));

    public void SetPinned(BrowserTab tab, bool pinned)
    {
        if (tab.IsPinned == pinned && tabs.Contains(tab)) return;
        if (!tabs.Remove(tab)) throw new ArgumentException("Tab is not in this window.", nameof(tab));
        tab.IsPinned = pinned;
        tabs.Insert(tabs.Count(t => t.IsPinned), tab);
    }

    /// <summary>Move a tab beside the destination, within its pinned partition.</summary>
    public bool Move(BrowserTab tab, BrowserTab destination, bool after)
    {
        if (!tabs.Contains(tab) || !tabs.Contains(destination) || tab.IsPinned != destination.IsPinned || ReferenceEquals(tab, destination)) return false;
        tabs.Remove(tab);
        tabs.Insert(tabs.IndexOf(destination) + (after ? 1 : 0), tab);
        return true;
    }

    public void RestoreClosed(BrowserTab tab, int index) => closed.Push((tab, index));

    public void Select(BrowserTab tab)
    {
        if (!tabs.Contains(tab)) throw new ArgumentException("Tab is not in this window.", nameof(tab));
        ActiveTab = tab;
    }

    public void Close(BrowserTab tab)
    {
        var index = tabs.IndexOf(tab);
        if (index < 0) return;
        tab.NavigationCts?.Cancel();
        tabs.RemoveAt(index);
        closed.Push((tab, index));
        if (tabs.Count == 0) Create();
        if (ReferenceEquals(ActiveTab, tab)) ActiveTab = tabs[Math.Min(index, tabs.Count - 1)];
    }

    /// <summary>Subsequence fuzzy score: higher is better, null when the query is not a subsequence.</summary>
    public static int? FuzzyScore(string text, string query)
    {
        if (string.IsNullOrEmpty(query)) return 0;
        if (string.IsNullOrEmpty(text)) return null;
        var lower = text.ToLowerInvariant();
        var pattern = query.ToLowerInvariant();
        var score = 0;
        var index = -1;
        var previous = -2;
        foreach (var ch in pattern)
        {
            index = lower.IndexOf(ch, index + 1);
            if (index < 0) return null;
            score -= index == previous + 1 ? 2 : index;
            if (index == 0 || lower[index - 1] is '/' or '.' or '-' or '_' or ' ') score += 4;
            previous = index;
        }
        return score;
    }

    public BrowserTab? Reopen()
    {
        if (!closed.TryPop(out var entry)) return null;
        var pinnedCount = tabs.Count(t => t.IsPinned);
        var index = entry.Tab.IsPinned ? Math.Min(entry.Index, pinnedCount) : Math.Clamp(entry.Index, pinnedCount, tabs.Count);
        tabs.Insert(index, entry.Tab);
        return entry.Tab;
    }

    public bool ClearSiteData()
    {
        fetcher.Cookies.ClearAll();
        var persisted = fetcher.Storage.ClearAll();
        foreach (var tab in tabs.Concat(closed.Select(entry => entry.Tab))) tab.View.ClearSessionStorage();
        return persisted;
    }

    private static string StorageOrigin(Uri uri) => $"{uri.Scheme}://{uri.Authority}";

    public SiteDataState GetSiteData(Uri uri)
    {
        var origin = StorageOrigin(uri);
        return new SiteDataState(fetcher.Cookies.CountForHost(uri), fetcher.Storage.Count(origin),
            tabs.Concat(closed.Select(entry => entry.Tab)).Sum(tab => tab.View.SessionStorageCount(origin)));
    }

    public bool ClearSiteData(Uri uri)
    {
        var origin = StorageOrigin(uri);
        fetcher.Cookies.ClearForHost(uri);
        var persisted = fetcher.Storage.ClearOrigin(origin);
        foreach (var tab in tabs.Concat(closed.Select(entry => entry.Tab))) tab.View.ClearSessionStorage(origin);
        return persisted;
    }
}

internal sealed class BrowserTab(BrowserPageView view)
{
    public BrowserPageView View { get; } = view;
    public CancellationTokenSource? NavigationCts { get; set; }
    public double ScrollX { get; set; }
    public double ScrollY { get; set; }
    public string Status { get; set; } = "Ready";
    public SessionHistorySnapshot? PendingHistory { get; set; }
    public Task? RestoreTask { get; set; }
    public bool IsPinned { get; set; }
    public bool IsMuted { get; set; }
    public Guid? GroupId { get; set; }
    public Guid Id { get; } = Guid.NewGuid();
    public string? LastRecordedUri { get; set; }
    public bool IsNewTab { get; set; } = true;
    public string NewTabInput { get; set; } = "";
    public double Zoom { get; set; } = 1;
}

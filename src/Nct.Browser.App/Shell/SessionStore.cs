using System.Text.Json;
using Nct.Browser.Rendering;

namespace Nct.Browser.App.Shell;

internal sealed record SavedTab(SessionHistorySnapshot? History, double ScrollX, double ScrollY, bool IsPinned = false, double Zoom = 1, bool IsMuted = false, Guid? GroupId = null);
internal sealed record SavedClosedTab(SavedTab Tab, int Index);
internal sealed record SavedGroup(Guid Id, string Name, string Color, bool Collapsed);
internal sealed record SavedSession(int Version, int ActiveTab, List<SavedTab> Tabs, List<SavedClosedTab>? ClosedTabs = null, List<SavedGroup>? Groups = null);

/// <summary>Durable, atomically replaced snapshots of the window session.</summary>
internal sealed class SessionStore
{
    private readonly string path;
    private readonly SemaphoreSlim writeLock = new(1, 1);

    public SessionStore(string? path = null) => this.path = path ?? new ProfileStore().SessionPath;

    public SavedSession? Read()
    {
        try
        {
            if (!File.Exists(path)) return null;
            var session = JsonSerializer.Deserialize<SavedSession>(File.ReadAllText(path));
            if (session is null || session.Version != 1 || session.Tabs is null || session.Tabs.Count is 0 or > 100 ||
                session.ActiveTab < 0 || session.ActiveTab >= session.Tabs.Count) return null;
            if (session.ClosedTabs is { Count: > 100 }) return null;
            if (session.ClosedTabs?.Any(c => c is null || c.Tab is null || c.Index < 0 || c.Index > 100) == true) return null;
            if (session.Tabs.SkipWhile(t => t is not null && t.IsPinned).Any(t => t is not null && t.IsPinned)) return null;
            if (session.Groups is { Count: > 100 }) return null;
            var groupIds = new HashSet<Guid>();
            foreach (var group in session.Groups ?? [])
            {
                if (group is null || group.Id == Guid.Empty || string.IsNullOrWhiteSpace(group.Name) ||
                    string.IsNullOrWhiteSpace(group.Color) || !groupIds.Add(group.Id)) return null;
            }
            foreach (var tab in session.Tabs.Concat(session.ClosedTabs?.Select(c => c.Tab) ?? []))
            {
                if (tab is null || !double.IsFinite(tab.ScrollX) || !double.IsFinite(tab.ScrollY) || tab.ScrollX < 0 || tab.ScrollY < 0 || !ZoomGeometry.Valid(tab.Zoom)) return null;
                if (tab.GroupId is { } groupId && groupId != Guid.Empty && !groupIds.Contains(groupId)) return null;
                if (tab.History is not { } history) continue;
                if (history.Entries is null || history.Entries.Count is 0 or > 500 || history.Index < 0 || history.Index >= history.Entries.Count ||
                    history.Entries.Any(e => e is null || !Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))) return null;
            }
            return session;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            Nct.Browser.Core.Debug.BrowserDebugLog.LogException("session", ex);
            return null;
        }
    }

    public async Task WriteAsync(SavedSession session)
    {
        var json = JsonSerializer.Serialize(session);
        await writeLock.WaitAsync();
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllTextAsync(temporary, json);
            File.Move(temporary, path, true);
            temporary = null;
        }
        finally
        {
            try
            {
                if (temporary is not null)
                    try { File.Delete(temporary); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            finally { writeLock.Release(); }
        }
    }
}

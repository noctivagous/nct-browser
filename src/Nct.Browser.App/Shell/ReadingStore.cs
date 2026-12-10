using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.App.Shell;

internal sealed record ReadingItem(Guid Id, string Url, string Title, DateTimeOffset AddedAt, bool Read);
internal sealed record ReadingFile(int Version, List<ReadingItem> Items);

/// <summary>Read-later list, separate from bookmarks, stored in the profile.</summary>
internal sealed class ReadingStore(ProfileStore profile)
{
    private readonly object gate = new();

    public IReadOnlyList<ReadingItem> Read()
    {
        lock (gate) return Load().OrderByDescending(item => item.AddedAt).ToArray();
    }

    public ReadingItem Add(string url, string title)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new ArgumentException("Reading list entries must be HTTP(S) addresses.", nameof(url));
        lock (gate)
        {
            var items = Load();
            var existing = items.FirstOrDefault(item => item.Url == uri.AbsoluteUri);
            if (existing is not null) return existing;
            var item = new ReadingItem(Guid.NewGuid(), uri.AbsoluteUri, title.Trim().Length == 0 ? uri.Host : title.Trim(), DateTimeOffset.UtcNow, false);
            items.Add(item);
            Save(items);
            return item;
        }
    }

    public void MarkRead(Guid id, bool read)
    {
        lock (gate)
        {
            var items = Load();
            var index = items.FindIndex(item => item.Id == id);
            if (index < 0) throw new ArgumentException("Reading list entry no longer exists.", nameof(id));
            items[index] = items[index] with { Read = read };
            Save(items);
        }
    }

    public void Remove(Guid id)
    {
        lock (gate)
        {
            var items = Load();
            if (items.RemoveAll(item => item.Id == id) == 0) return;
            Save(items);
        }
    }

    private List<ReadingItem> Load()
    {
        var path = Path.Combine(profile.Root, "reading.json");
        if (!File.Exists(path)) return [];
        try
        {
            var file = JsonSerializer.Deserialize<ReadingFile>(File.ReadAllText(path));
            if (file is null || file.Version != 1 || file.Items is null) throw new InvalidDataException("Unrecognized reading list file.");
            foreach (var item in file.Items)
                if (item is null || item.Id == Guid.Empty || !Uri.TryCreate(item.Url, UriKind.Absolute, out _)) throw new InvalidDataException("Invalid reading list entry.");
            return file.Items;
        }
        catch (JsonException ex) { throw new InvalidDataException("Reading list file is unreadable; it was left unchanged.", ex); }
    }

    private void Save(List<ReadingItem> items)
    {
        var path = Path.Combine(profile.Root, "reading.json");
        Directory.CreateDirectory(profile.Root);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new ReadingFile(1, items)));
            File.Move(temp, path, true);
        }
        finally { try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { BrowserDebugLog.LogException("reading", ex); } }
    }
}

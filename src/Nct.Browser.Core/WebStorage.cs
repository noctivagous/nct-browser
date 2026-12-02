using System.Text.Json;
using Nct.Browser.Core.Debug;

namespace Nct.Browser.Core;

/// <summary>Raised by WebStorage.SetItem when the origin's quota
/// would be exceeded; the bindings surface it to script as a
/// QuotaExceededError.</summary>
public sealed class WebStorageQuotaException(string origin)
    : Exception($"The storage quota for {origin} would be exceeded.") { public string Origin { get; } = origin; }

/// <summary>
/// The Web Storage (localStorage) backing store: one string-to-string
/// area per origin, shared by every document of that origin in the
/// session. The policy (docs/page-network-access.md, Web Storage
/// section): origins are isolated exactly; an origin may hold at
/// most QuotaChars of text counted over keys and values together;
/// mutations write through to the backing file when one is
/// configured (the app supplies %LOCALAPPDATA%\NctBrowser\
/// storage.json; tests and the CLI run in-memory). A failed write
/// leaves the in-memory store working; a corrupt file starts the
/// store empty. Key order is insertion order, which is what key(n)
/// and property enumeration report. All operations are locked —
/// several page contexts share one store.
/// </summary>
public sealed class WebStorage
{
    public const int QuotaChars = 5 * 1024 * 1024;

    private sealed class Area
    {
        public readonly List<string> Order = [];
        public readonly Dictionary<string, string> Map = new(StringComparer.Ordinal);
        public long Chars;
    }

    private readonly Dictionary<string, Area> areas = new(StringComparer.Ordinal);
    private readonly object gate = new();
    private readonly string? filePath;

    /// <summary>A completed mutation: the origin area, the key
    /// (null for a clear), the values before and after (null when
    /// absent), and the source the mutator passed — the bindings
    /// instance that made the change, so it can skip its own echo;
    /// null from non-bindings callers, which every subscriber
    /// hears about.</summary>
    public sealed record StorageMutation(string Origin, string? Key, string? OldValue, string? NewValue, object? Source);

    /// <summary>Raised after a mutation lands (never under the
    /// store's lock). The bindings turn this into storage events
    /// for the OTHER documents sharing the store.</summary>
    public event Action<StorageMutation>? Mutated;

    public WebStorage(string? filePath = null)
    {
        this.filePath = filePath;
        if (filePath is null || !File.Exists(filePath)) return;
        try
        {
            var json = File.ReadAllText(filePath);
            var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
            if (data is null) return;
            foreach (var (origin, entries) in data)
            {
                var area = new Area();
                foreach (var (key, value) in entries)
                {
                    area.Order.Add(key);
                    area.Map[key] = value;
                    area.Chars += key.Length + value.Length;
                }
                areas[origin] = area;
            }
        }
        catch (Exception ex)
        {
            areas.Clear();
            BrowserDebugLog.Log("storage", $"storage file unreadable, starting empty: {ex.Message}");
        }
    }

    public string? GetItem(string origin, string key)
    {
        lock (gate) return areas.TryGetValue(origin, out var area) && area.Map.TryGetValue(key, out var value) ? value : null;
    }

    public void SetItem(string origin, string key, string value, object? source = null)
    {
        string? old;
        lock (gate)
        {
            if (!areas.TryGetValue(origin, out var area)) areas[origin] = area = new Area();
            long delta = key.Length + value.Length;
            if (area.Map.TryGetValue(key, out var existing)) delta -= key.Length + existing.Length;
            if (area.Chars + delta > QuotaChars) throw new WebStorageQuotaException(origin);
            old = existing;
            if (existing is null) area.Order.Add(key);
            area.Map[key] = value;
            area.Chars += delta;
            Save();
        }
        Mutated?.Invoke(new(origin, key, old, value, source));
    }

    public bool RemoveItem(string origin, string key, object? source = null)
    {
        string old;
        lock (gate)
        {
            if (!areas.TryGetValue(origin, out var area) || !area.Map.TryGetValue(key, out var existing)) return false;
            old = existing;
            area.Map.Remove(key);
            area.Order.Remove(key);
            area.Chars -= key.Length + existing.Length;
            Save();
        }
        Mutated?.Invoke(new(origin, key, old, null, source));
        return true;
    }

    public void Clear(string origin, object? source = null)
    {
        bool existed;
        lock (gate)
        {
            existed = areas.Remove(origin);
            if (existed) Save();
        }
        if (existed) Mutated?.Invoke(new(origin, null, null, null, source));
    }

    public int Count(string origin)
    {
        lock (gate) return areas.TryGetValue(origin, out var area) ? area.Map.Count : 0;
    }

    public string? Key(string origin, int index)
    {
        lock (gate) return areas.TryGetValue(origin, out var area) && index >= 0 && index < area.Order.Count ? area.Order[index] : null;
    }

    public IReadOnlyList<string> Keys(string origin)
    {
        lock (gate) return areas.TryGetValue(origin, out var area) ? area.Order.ToArray() : [];
    }

    /// <summary>Write-through persistence: serialize every area and
    /// atomically replace the file. Called with the gate held, after
    /// a mutation. Failures are logged, never thrown — the in-memory
    /// store remains authoritative for the session.</summary>
    private void Save()
    {
        if (filePath is null) return;
        try
        {
            var data = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (var (origin, area) in areas)
            {
                var entries = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var key in area.Order) entries[key] = area.Map[key];
                data[origin] = entries;
            }
            var temp = filePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(data));
            File.Move(temp, filePath, overwrite: true);
        }
        catch (Exception ex) { BrowserDebugLog.Log("storage", $"storage write failed: {ex.Message}"); }
    }
}

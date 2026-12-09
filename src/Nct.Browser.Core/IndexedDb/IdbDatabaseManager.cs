// Per-origin IndexedDB storage manager: one SQLite database
// (file) per origin, durable under the browser's data directory
// next to the §272 storage.json file; in-memory when no directory
// is configured (tests, CLI, shells that never set one).
//
// The manager owns the stores (one open connection each) and the
// open-connection registry the versionchange protocol reads: every
// IDBDatabase connection registers here, so deleteDatabase and
// higher-version open() see the connections that must close
// first. Connection records are manager-side only; the JS-visible
// versionchange/blocked events fire from the bindings, which read
// this registry.
using System.Text;

namespace Nct.Browser.Core.IndexedDb;

public sealed class IdbDatabaseManager : IDisposable
{
    private readonly string? directory;
    private readonly object gate = new();
    private readonly Dictionary<string, SqliteIdbStore> stores = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, IdbConnectionRecord> connections = [];
    private bool disposed;

    /// <param name="directory">Durable directory holding one
    /// <c>&lt;escaped-origin&gt;.db</c> file per origin, or null for
    /// process-lifetime in-memory storage.</param>
    public IdbDatabaseManager(string? directory = null)
    {
        if (directory is not null) Directory.CreateDirectory(directory);
        this.directory = directory;
    }

    public bool IsDurable => directory is not null;

    /// <summary>The file backing an origin (null when in-memory).
    /// Escaped so any serialized origin is a safe file name.</summary>
    public string? PathForOrigin(string origin)
    {
        if (directory is null) return null;
        var escaped = Uri.EscapeDataString(origin);
        if (escaped.Length > 180) escaped = escaped[..180];
        return Path.Combine(directory, escaped + ".db");
    }

    public IIdbStore GetStore(string origin)
    {
        ArgumentException.ThrowIfNullOrEmpty(origin);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (stores.TryGetValue(origin, out var store)) return store;
            string path = PathForOrigin(origin) ?? ":memory:";
            var created = new SqliteIdbStore(path);
            stores[origin] = created;
            return created;
        }
    }

    public IdbConnectionRecord RegisterConnection(string origin, string dbName, ulong version)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var record = new IdbConnectionRecord(Guid.NewGuid(), origin, dbName, version);
            connections[record.Id] = record;
            return record;
        }
    }

    public void UnregisterConnection(Guid id)
    {
        lock (gate) { connections.Remove(id); }
    }

    public IReadOnlyList<IdbConnectionRecord> OpenConnections(string origin, string dbName)
    {
        lock (gate)
        {
            return connections.Values
                .Where(c => !c.Closed && c.Origin == origin && c.DbName == dbName)
                .ToList();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            foreach (var store in stores.Values) store.Dispose();
            stores.Clear();
            connections.Clear();
        }
        GC.SuppressFinalize(this);
    }

    public override string ToString()
    {
        var builder = new StringBuilder("IdbDatabaseManager(");
        builder.Append(directory ?? ":memory:");
        builder.Append(')');
        return builder.ToString();
    }
}

/// <summary>One open IDBDatabase connection's manager-side record.
/// CloseRequested is set when a versionchange (or delete) asks
/// this connection to close; Closed when it does.</summary>
public sealed class IdbConnectionRecord(Guid id, string origin, string dbName, ulong version)
{
    public Guid Id { get; } = id;
    public string Origin { get; } = origin;
    public string DbName { get; } = dbName;
    public ulong Version { get; } = version;
    public bool CloseRequested { get; set; }
    public bool Closed { get; set; }
}

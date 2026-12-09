// SQLite-backed IndexedDB storage behind IIdbStore (the
// canvas/media-bridge pattern: the IDB surface speaks to this
// interface, never to SQLite directly).
//
// Layout: ONE database (file) PER ORIGIN, durable under the
// browser's data directory next to the §272 storage.json file
// (see IdbDatabaseManager for the file naming). Each file holds
// every database NAME of that origin. PRAGMA journal_mode=DELETE
// + synchronous=FULL: crash-safe at the cost of write speed,
// which matches a correctness-first store. One connection per
// store object, FULLMUTEX inside SQLite, one C# gate per store,
// IMMEDIATE transactions around multi-statement mutations, and a
// 5 s busy timeout for the versionchange protocol's two
// connections on one file.
//
// Key ordering is the layer's, not SQLite's: every key is stored
// with its memcmp-ordered sort blob (IdbKey.ToSortBlob) and every
// ordered query is ORDER BY key_blob. SQLite's BLOB comparison is
// memcmp, which is exactly the blob's order. Range bounds are
// strict/weak blob comparisons chosen from the open flags.
// Equality of blobs implies equality of keys (the encoding is
// injective: -0 normalizes at key creation, strings are exact
// UTF-16BE, doubles exact bits).
using System.Text;

namespace Nct.Browser.Core.IndexedDb;

public sealed record IdbStoreInfo(long Id, string DbName, string Name, string? KeyPathJson, bool AutoIncrement, long LastKey);
public sealed record IdbIndexInfo(long Id, long StoreId, string Name, string KeyPathJson, bool Unique, bool MultiEntry);

/// <summary>The storage seam: everything the IDB surface needs,
// behind which sits SQLite (or a test double).</summary>
public interface IIdbStore : IDisposable
{
    long GetDatabaseVersion(string dbName);
    void CreateDatabase(string dbName, ulong version);
    void SetDatabaseVersion(string dbName, ulong version);
    void DeleteDatabase(string dbName);
    IReadOnlyList<(string Name, ulong Version)> ListDatabases();
    IdbStoreInfo CreateStore(string dbName, string storeName, string? keyPathJson, bool autoIncrement);
    void DeleteStore(string dbName, string storeName);
    void RenameStore(string dbName, string oldName, string newName);
    IReadOnlyList<IdbStoreInfo> ListStores(string dbName);
    long AllocateKey(string dbName, string storeName);
    void RevertKeyAllocation(string dbName, string storeName, long value);
    IdbIndexInfo CreateIndex(long storeId, string indexName, string keyPathJson, bool unique, bool multiEntry);
    void DeleteIndex(long storeId, string indexName);
    void RenameIndex(long storeId, string oldName, string newName);
    IReadOnlyList<IdbIndexInfo> ListIndexes(long storeId);
    bool PutRecord(long storeId, byte[] keyBlob, string keyJson, string valueJson);
    (byte[] KeyBlob, string KeyJson, string ValueJson)? GetRecord(long storeId, byte[] keyBlob);
    bool DeleteRecord(long storeId, byte[] keyBlob);
    long DeleteRange(long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen);
    long CountRange(long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen);
    void ClearStore(long storeId);
    IReadOnlyList<(byte[] KeyBlob, string KeyJson, string ValueJson)> IterateRange(
        long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen, bool descending, long limit);
    void ReplaceIndexEntries(long indexId, byte[] primaryKeyBlob, string primaryKeyJson,
        IReadOnlyList<(byte[] IndexKeyBlob, string IndexKeyJson)> entries);
    void DeleteIndexEntriesForPrimary(long indexId, byte[] primaryKeyBlob);
    void DeleteIndexEntriesForStore(long storeId);
    IReadOnlyList<(byte[] IndexKeyBlob, string IndexKeyJson, byte[] PrimaryKeyBlob, string PrimaryKeyJson, string ValueJson)> IterateIndexRange(
        long indexId, long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen, bool descending, long limit);
    long CountIndexRange(long indexId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen);
    void BeginImmediate();
    void Commit();
    void Rollback();
}

public sealed class SqliteIdbStore : IIdbStore
{
    private readonly Winsqlite.Database db;
    private readonly object gate = new();
    private bool disposed;

    public SqliteIdbStore(string path)
    {
        db = new Winsqlite.Database(path);
        lock (gate)
        {
            db.Exec("PRAGMA journal_mode=DELETE;");
            db.Exec("PRAGMA synchronous=FULL;");
            db.Exec("CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT NOT NULL);");
            db.Exec("INSERT OR IGNORE INTO meta(k, v) VALUES('schema_version', '1');");
            db.Exec("CREATE TABLE IF NOT EXISTS databases(name TEXT PRIMARY KEY, version INTEGER NOT NULL);");
            db.Exec("CREATE TABLE IF NOT EXISTS stores(id INTEGER PRIMARY KEY, db_name TEXT NOT NULL, name TEXT NOT NULL, key_path TEXT, auto_increment INTEGER NOT NULL, last_key INTEGER NOT NULL DEFAULT 0, UNIQUE(db_name, name));");
            db.Exec("CREATE TABLE IF NOT EXISTS indexes(id INTEGER PRIMARY KEY, store_id INTEGER NOT NULL, name TEXT NOT NULL, key_path TEXT NOT NULL, unique_flag INTEGER NOT NULL, multi_entry INTEGER NOT NULL, UNIQUE(store_id, name));");
            db.Exec("CREATE TABLE IF NOT EXISTS records(store_id INTEGER NOT NULL, key_blob BLOB NOT NULL, key_json TEXT NOT NULL, value_json TEXT NOT NULL, PRIMARY KEY(store_id, key_blob));");
            db.Exec("CREATE TABLE IF NOT EXISTS index_entries(index_id INTEGER NOT NULL, index_key_blob BLOB NOT NULL, index_key_json TEXT NOT NULL, primary_key_blob BLOB NOT NULL, primary_key_json TEXT NOT NULL, PRIMARY KEY(index_id, index_key_blob, primary_key_blob));");
            db.Exec("CREATE INDEX IF NOT EXISTS idx_records_store ON records(store_id);");
            db.Exec("CREATE INDEX IF NOT EXISTS idx_entries_index ON index_entries(index_id);");
            using var version = db.Prepare("SELECT v FROM meta WHERE k = 'schema_version';");
            if (!version.Step() || version.ColumnText(0) != "1")
                throw new InvalidOperationException("IndexedDB store has an unknown schema version.");
        }
    }

    public long GetDatabaseVersion(string dbName)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("SELECT version FROM databases WHERE name = ?;");
            stmt.BindText(1, dbName);
            return stmt.Step() ? stmt.ColumnInt64(0) : -1;
        }
    }

    public void CreateDatabase(string dbName, ulong version)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("INSERT INTO databases(name, version) VALUES(?, ?);");
            stmt.BindText(1, dbName);
            stmt.BindInt64(2, (long)version);
            stmt.Step();
        }
    }

    public void SetDatabaseVersion(string dbName, ulong version)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("UPDATE databases SET version = ? WHERE name = ?;");
            stmt.BindInt64(1, (long)version);
            stmt.BindText(2, dbName);
            stmt.Step();
        }
    }

    public void DeleteDatabase(string dbName)
    {
        lock (gate)
        {
            // The upgrade transaction already holds an IMMEDIATE
            // transaction on this connection: join it instead of
            // nesting a second BEGIN (which SQLite rejects).
            bool began = db.Autocommit;
            if (began) BeginImmediateLocked();
            try
            {
                using (var delEntries = db.Prepare("DELETE FROM index_entries WHERE index_id IN (SELECT i.id FROM indexes i JOIN stores s ON s.id = i.store_id WHERE s.db_name = ?);"))
                { delEntries.BindText(1, dbName); delEntries.Step(); }
                using (var delRecords = db.Prepare("DELETE FROM records WHERE store_id IN (SELECT id FROM stores WHERE db_name = ?);"))
                { delRecords.BindText(1, dbName); delRecords.Step(); }
                using (var delIndexes = db.Prepare("DELETE FROM indexes WHERE store_id IN (SELECT id FROM stores WHERE db_name = ?);"))
                { delIndexes.BindText(1, dbName); delIndexes.Step(); }
                using (var delStores = db.Prepare("DELETE FROM stores WHERE db_name = ?;"))
                { delStores.BindText(1, dbName); delStores.Step(); }
                using (var delDb = db.Prepare("DELETE FROM databases WHERE name = ?;"))
                { delDb.BindText(1, dbName); delDb.Step(); }
                if (began) CommitLocked();
            }
            catch { if (began) RollbackLocked(); throw; }
        }
    }

    public IReadOnlyList<(string Name, ulong Version)> ListDatabases()
    {
        lock (gate)
        {
            using var stmt = db.Prepare("SELECT name, version FROM databases ORDER BY name;");
            var result = new List<(string, ulong)>();
            while (stmt.Step()) result.Add((stmt.ColumnText(0), (ulong)stmt.ColumnInt64(1)));
            return result;
        }
    }

    public IdbStoreInfo CreateStore(string dbName, string storeName, string? keyPathJson, bool autoIncrement)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("INSERT INTO stores(db_name, name, key_path, auto_increment, last_key) VALUES(?, ?, ?, ?, 0);");
            stmt.BindText(1, dbName);
            stmt.BindText(2, storeName);
            if (keyPathJson is null) stmt.BindNull(3); else stmt.BindText(3, keyPathJson);
            stmt.BindInt64(4, autoIncrement ? 1 : 0);
            try { stmt.Step(); }
            catch (SqliteException ex) { throw new IdbConstraintException($"An object store named '{storeName}' already exists.", ex); }
            return new IdbStoreInfo(db.LastInsertRowId(), dbName, storeName, keyPathJson, autoIncrement, 0);
        }
    }

    public void DeleteStore(string dbName, string storeName)
    {
        lock (gate)
        {
            // Join an enclosing transaction when one is open (upgrade).
            bool began = db.Autocommit;
            if (began) BeginImmediateLocked();
            try
            {
                var info = FindStoreLocked(dbName, storeName) ?? throw new IdbNotFoundException($"No object store named '{storeName}'.");
                using (var delEntries = db.Prepare("DELETE FROM index_entries WHERE index_id IN (SELECT id FROM indexes WHERE store_id = ?);"))
                { delEntries.BindInt64(1, info.Id); delEntries.Step(); }
                using (var delRecords = db.Prepare("DELETE FROM records WHERE store_id = ?;"))
                { delRecords.BindInt64(1, info.Id); delRecords.Step(); }
                using (var delIndexes = db.Prepare("DELETE FROM indexes WHERE store_id = ?;"))
                { delIndexes.BindInt64(1, info.Id); delIndexes.Step(); }
                using (var delStore = db.Prepare("DELETE FROM stores WHERE id = ?;"))
                { delStore.BindInt64(1, info.Id); delStore.Step(); }
                if (began) CommitLocked();
            }
            catch { if (began) RollbackLocked(); throw; }
        }
    }

    public void RenameStore(string dbName, string oldName, string newName)
    {
        lock (gate)
        {
            var info = FindStoreLocked(dbName, oldName) ?? throw new IdbNotFoundException($"No object store named '{oldName}'.");
            using var stmt = db.Prepare("UPDATE stores SET name = ? WHERE id = ?;");
            stmt.BindText(1, newName);
            stmt.BindInt64(2, info.Id);
            try { stmt.Step(); }
            catch (SqliteException ex) { throw new IdbConstraintException($"An object store named '{newName}' already exists.", ex); }
        }
    }

    public IReadOnlyList<IdbStoreInfo> ListStores(string dbName)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("SELECT id, name, key_path, auto_increment, last_key FROM stores WHERE db_name = ? ORDER BY name;");
            stmt.BindText(1, dbName);
            var result = new List<IdbStoreInfo>();
            while (stmt.Step())
            {
                var keyPath = stmt.ColumnType(2) == Winsqlite.SQLITE_NULL ? null : stmt.ColumnText(2);
                result.Add(new IdbStoreInfo(stmt.ColumnInt64(0), dbName, stmt.ColumnText(1), keyPath, stmt.ColumnInt64(3) != 0, stmt.ColumnInt64(4)));
            }
            return result;
        }
    }

    public long AllocateKey(string dbName, string storeName)
    {
        lock (gate)
        {
            var info = FindStoreLocked(dbName, storeName) ?? throw new IdbNotFoundException($"No object store named '{storeName}'.");
            long next = info.LastKey + 1;
            using var stmt = db.Prepare("UPDATE stores SET last_key = ? WHERE id = ?;");
            stmt.BindInt64(1, next);
            stmt.BindInt64(2, info.Id);
            stmt.Step();
            return next;
        }
    }

    public void RevertKeyAllocation(string dbName, string storeName, long value)
    {
        lock (gate)
        {
            var info = FindStoreLocked(dbName, storeName);
            if (info is null || info.LastKey < value) return;
            using var stmt = db.Prepare("UPDATE stores SET last_key = ? WHERE id = ?;");
            stmt.BindInt64(1, value - 1);
            stmt.BindInt64(2, info.Id);
            stmt.Step();
        }
    }

    public IdbIndexInfo CreateIndex(long storeId, string indexName, string keyPathJson, bool unique, bool multiEntry)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("INSERT INTO indexes(store_id, name, key_path, unique_flag, multi_entry) VALUES(?, ?, ?, ?, ?);");
            stmt.BindInt64(1, storeId);
            stmt.BindText(2, indexName);
            stmt.BindText(3, keyPathJson);
            stmt.BindInt64(4, unique ? 1 : 0);
            stmt.BindInt64(5, multiEntry ? 1 : 0);
            try { stmt.Step(); }
            catch (SqliteException ex) { throw new IdbConstraintException($"An index named '{indexName}' already exists.", ex); }
            return new IdbIndexInfo(db.LastInsertRowId(), storeId, indexName, keyPathJson, unique, multiEntry);
        }
    }

    public void DeleteIndex(long storeId, string indexName)
    {
        lock (gate)
        {
            // Join an enclosing transaction when one is open (upgrade).
            bool began = db.Autocommit;
            if (began) BeginImmediateLocked();
            try
            {
                var info = FindIndexLocked(storeId, indexName) ?? throw new IdbNotFoundException($"No index named '{indexName}'.");
                using (var delEntries = db.Prepare("DELETE FROM index_entries WHERE index_id = ?;"))
                { delEntries.BindInt64(1, info.Id); delEntries.Step(); }
                using (var delIndex = db.Prepare("DELETE FROM indexes WHERE id = ?;"))
                { delIndex.BindInt64(1, info.Id); delIndex.Step(); }
                if (began) CommitLocked();
            }
            catch { if (began) RollbackLocked(); throw; }
        }
    }

    public void RenameIndex(long storeId, string oldName, string newName)
    {
        lock (gate)
        {
            var info = FindIndexLocked(storeId, oldName) ?? throw new IdbNotFoundException($"No index named '{oldName}'.");
            using var stmt = db.Prepare("UPDATE indexes SET name = ? WHERE id = ?;");
            stmt.BindText(1, newName);
            stmt.BindInt64(2, info.Id);
            try { stmt.Step(); }
            catch (SqliteException ex) { throw new IdbConstraintException($"An index named '{newName}' already exists.", ex); }
        }
    }

    public IReadOnlyList<IdbIndexInfo> ListIndexes(long storeId)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("SELECT id, name, key_path, unique_flag, multi_entry FROM indexes WHERE store_id = ? ORDER BY name;");
            stmt.BindInt64(1, storeId);
            var result = new List<IdbIndexInfo>();
            while (stmt.Step())
                result.Add(new IdbIndexInfo(stmt.ColumnInt64(0), storeId, stmt.ColumnText(1), stmt.ColumnText(2), stmt.ColumnInt64(3) != 0, stmt.ColumnInt64(4) != 0));
            return result;
        }
    }

    public bool PutRecord(long storeId, byte[] keyBlob, string keyJson, string valueJson)
    {
        lock (gate)
        {
            using var find = db.Prepare("SELECT 1 FROM records WHERE store_id = ? AND key_blob = ?;");
            find.BindInt64(1, storeId);
            find.BindBlob(2, keyBlob);
            bool exists = find.Step();
            if (exists)
            {
                using var update = db.Prepare("UPDATE records SET key_json = ?, value_json = ? WHERE store_id = ? AND key_blob = ?;");
                update.BindText(1, keyJson);
                update.BindText(2, valueJson);
                update.BindInt64(3, storeId);
                update.BindBlob(4, keyBlob);
                update.Step();
            }
            else
            {
                using var insert = db.Prepare("INSERT INTO records(store_id, key_blob, key_json, value_json) VALUES(?, ?, ?, ?);");
                insert.BindInt64(1, storeId);
                insert.BindBlob(2, keyBlob);
                insert.BindText(3, keyJson);
                insert.BindText(4, valueJson);
                insert.Step();
            }
            return exists;
        }
    }

    public (byte[] KeyBlob, string KeyJson, string ValueJson)? GetRecord(long storeId, byte[] keyBlob)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("SELECT key_blob, key_json, value_json FROM records WHERE store_id = ? AND key_blob = ?;");
            stmt.BindInt64(1, storeId);
            stmt.BindBlob(2, keyBlob);
            if (!stmt.Step()) return null;
            return (stmt.ColumnBlob(0), stmt.ColumnText(1), stmt.ColumnText(2));
        }
    }

    public bool DeleteRecord(long storeId, byte[] keyBlob)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("DELETE FROM records WHERE store_id = ? AND key_blob = ?;");
            stmt.BindInt64(1, storeId);
            stmt.BindBlob(2, keyBlob);
            stmt.Step();
            return db.Changes() > 0;
        }
    }

    public long DeleteRange(long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen)
    {
        lock (gate)
        {
            var (where, args) = RangeWhere("key_blob", lowerBlob, lowerOpen, upperBlob, upperOpen);
            using var stmt = db.Prepare($"DELETE FROM records WHERE store_id = ?{where};");
            stmt.BindInt64(1, storeId);
            BindBlobs(stmt, 2, args);
            stmt.Step();
            return db.Changes();
        }
    }

    public long CountRange(long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen)
    {
        lock (gate)
        {
            var (where, args) = RangeWhere("key_blob", lowerBlob, lowerOpen, upperBlob, upperOpen);
            using var stmt = db.Prepare($"SELECT COUNT(*) FROM records WHERE store_id = ?{where};");
            stmt.BindInt64(1, storeId);
            BindBlobs(stmt, 2, args);
            stmt.Step();
            return stmt.ColumnInt64(0);
        }
    }

    public void ClearStore(long storeId)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("DELETE FROM records WHERE store_id = ?;");
            stmt.BindInt64(1, storeId);
            stmt.Step();
        }
    }

    public IReadOnlyList<(byte[] KeyBlob, string KeyJson, string ValueJson)> IterateRange(
        long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen, bool descending, long limit)
    {
        lock (gate)
        {
            var (where, args) = RangeWhere("key_blob", lowerBlob, lowerOpen, upperBlob, upperOpen);
            string order = descending ? "DESC" : "ASC";
            using var stmt = db.Prepare(
                $"SELECT key_blob, key_json, value_json FROM records WHERE store_id = ?{where} ORDER BY key_blob {order} LIMIT ?;");
            stmt.BindInt64(1, storeId);
            int index = BindBlobs(stmt, 2, args);
            stmt.BindInt64(index, limit);
            var result = new List<(byte[], string, string)>();
            while (stmt.Step()) result.Add((stmt.ColumnBlob(0), stmt.ColumnText(1), stmt.ColumnText(2)));
            return result;
        }
    }

    public void ReplaceIndexEntries(long indexId, byte[] primaryKeyBlob, string primaryKeyJson,
        IReadOnlyList<(byte[] IndexKeyBlob, string IndexKeyJson)> entries)
    {
        lock (gate)
        {
            using (var del = db.Prepare("DELETE FROM index_entries WHERE index_id = ? AND primary_key_blob = ?;"))
            {
                del.BindInt64(1, indexId);
                del.BindBlob(2, primaryKeyBlob);
                del.Step();
            }
            foreach (var (indexKeyBlob, indexKeyJson) in entries)
            {
                using var ins = db.Prepare("INSERT INTO index_entries(index_id, index_key_blob, index_key_json, primary_key_blob, primary_key_json) VALUES(?, ?, ?, ?, ?);");
                ins.BindInt64(1, indexId);
                ins.BindBlob(2, indexKeyBlob);
                ins.BindText(3, indexKeyJson);
                ins.BindBlob(4, primaryKeyBlob);
                ins.BindText(5, primaryKeyJson);
                ins.Step();
            }
        }
    }

    public void DeleteIndexEntriesForPrimary(long indexId, byte[] primaryKeyBlob)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("DELETE FROM index_entries WHERE index_id = ? AND primary_key_blob = ?;");
            stmt.BindInt64(1, indexId);
            stmt.BindBlob(2, primaryKeyBlob);
            stmt.Step();
        }
    }

    public void DeleteIndexEntriesForStore(long storeId)
    {
        lock (gate)
        {
            using var stmt = db.Prepare("DELETE FROM index_entries WHERE index_id IN (SELECT id FROM indexes WHERE store_id = ?);");
            stmt.BindInt64(1, storeId);
            stmt.Step();
        }
    }

    public IReadOnlyList<(byte[] IndexKeyBlob, string IndexKeyJson, byte[] PrimaryKeyBlob, string PrimaryKeyJson, string ValueJson)> IterateIndexRange(
        long indexId, long storeId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen, bool descending, long limit)
    {
        lock (gate)
        {
            var (where, args) = RangeWhere("e.index_key_blob", lowerBlob, lowerOpen, upperBlob, upperOpen);
            string order = descending ? "DESC" : "ASC";
            using var stmt = db.Prepare(
                $"SELECT e.index_key_blob, e.index_key_json, e.primary_key_blob, e.primary_key_json, r.value_json " +
                $"FROM index_entries e JOIN records r ON r.store_id = ? AND r.key_blob = e.primary_key_blob " +
                $"WHERE e.index_id = ?{where} ORDER BY e.index_key_blob {order}, e.primary_key_blob {order} LIMIT ?;");
            stmt.BindInt64(1, storeId);
            stmt.BindInt64(2, indexId);
            int index = BindBlobs(stmt, 3, args);
            stmt.BindInt64(index, limit);
            var result = new List<(byte[], string, byte[], string, string)>();
            while (stmt.Step())
                result.Add((stmt.ColumnBlob(0), stmt.ColumnText(1), stmt.ColumnBlob(2), stmt.ColumnText(3), stmt.ColumnText(4)));
            return result;
        }
    }

    public long CountIndexRange(long indexId, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen)
    {
        lock (gate)
        {
            var (where, args) = RangeWhere("index_key_blob", lowerBlob, lowerOpen, upperBlob, upperOpen);
            using var stmt = db.Prepare($"SELECT COUNT(*) FROM index_entries WHERE index_id = ?{where};");
            stmt.BindInt64(1, indexId);
            BindBlobs(stmt, 2, args);
            stmt.Step();
            return stmt.ColumnInt64(0);
        }
    }

    public void BeginImmediate()
    {
        lock (gate) { BeginImmediateLocked(); }
    }

    public void Commit()
    {
        lock (gate) { CommitLocked(); }
    }

    public void Rollback()
    {
        lock (gate) { RollbackLocked(); }
    }

    private void BeginImmediateLocked() => db.Exec("BEGIN IMMEDIATE;");
    private void CommitLocked() => db.Exec("COMMIT;");
    private void RollbackLocked()
    {
        try { db.Exec("ROLLBACK;"); } catch (SqliteException) { }
    }

    private IdbStoreInfo? FindStoreLocked(string dbName, string storeName)
    {
        using var stmt = db.Prepare("SELECT id, key_path, auto_increment, last_key FROM stores WHERE db_name = ? AND name = ?;");
        stmt.BindText(1, dbName);
        stmt.BindText(2, storeName);
        if (!stmt.Step()) return null;
        var keyPath = stmt.ColumnType(1) == 0 ? null : stmt.ColumnText(1);
        return new IdbStoreInfo(stmt.ColumnInt64(0), dbName, storeName, keyPath, stmt.ColumnInt64(2) != 0, stmt.ColumnInt64(3));
    }

    private IdbIndexInfo? FindIndexLocked(long storeId, string indexName)
    {
        using var stmt = db.Prepare("SELECT id, key_path, unique_flag, multi_entry FROM indexes WHERE store_id = ? AND name = ?;");
        stmt.BindInt64(1, storeId);
        stmt.BindText(2, indexName);
        if (!stmt.Step()) return null;
        return new IdbIndexInfo(stmt.ColumnInt64(0), storeId, indexName, stmt.ColumnText(1), stmt.ColumnInt64(2) != 0, stmt.ColumnInt64(3) != 0);
    }

    private static (string Where, byte[][] Args) RangeWhere(string column, byte[]? lowerBlob, bool lowerOpen, byte[]? upperBlob, bool upperOpen)
    {
        var where = new StringBuilder();
        var args = new List<byte[]>();
        if (lowerBlob is not null)
        {
            where.Append($" AND {column} {(lowerOpen ? ">" : ">=")} ?");
            args.Add(lowerBlob);
        }
        if (upperBlob is not null)
        {
            where.Append($" AND {column} {(upperOpen ? "<" : "<=")} ?");
            args.Add(upperBlob);
        }
        return (where.ToString(), [.. args]);
    }

    private static int BindBlobs(Winsqlite.Statement stmt, int start, byte[][] args)
    {
        int index = start;
        foreach (var blob in args) stmt.BindBlob(index++, blob);
        return index;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        db.Dispose();
        GC.SuppressFinalize(this);
    }
}

public sealed class IdbConstraintException(string message, Exception? inner = null) : Exception(message, inner);
public sealed class IdbNotFoundException(string message) : Exception(message);
